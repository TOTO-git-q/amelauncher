#pragma once

// ============================================================================
// AME-ZERO v7.0 — Native Silicon-Boundary ALLS Hypervisor (amdaemon_api)
// ============================================================================
// Bound directly beneath 100% STOCK AMDaemon.NET.dll via mono_dllmap_insert!
//   - Zero amdaemon.exe, zero C# AMDaemon clone, zero Mono.Cecil IL rewriting
//   - Real WinHTTP ALL.Net PowerOn + Real Winsock2/AES-128 AimeDB
//   - Real Atomic Saves in AME_ROOT_DIR\saves\ (0 bytes written to SDEZ!)
//   - Real Read-Only Option Pack Scanner (<sdez>\option\A*)
//   - Directly Fused with AME_PULSE Universal Peripheral Manifold
// ============================================================================

#include "ame_win32.h"
#include "ame_config.h"
#include "ame_pulse.h"
#include "ame_alls_net.h"

extern "C" void* __cdecl memset(void* dst, int val, size_t count);
extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count);

// ----------------------------------------------------------------------------
// Internal Helpers (Zero-CRT Wide Strings, Timestamps, Handles)
// ----------------------------------------------------------------------------
static uint64_t AmeAllsNowUs() {
    FILETIME ft = {};
    GetSystemTimeAsFileTime(&ft);
    uint64_t ft64 = ((uint64_t)ft.dwHighDateTime << 32) | (uint64_t)ft.dwLowDateTime;
    // .NET DateTime(1601-01-01).Ticks / 10 == 50491123200000000 microseconds
    return (ft64 / 10ULL) + 50491123200000000ULL;
}

static size_t AmeAllsLenW(const wchar_t* s) {
    size_t n = 0; while (s && s[n]) n++; return n;
}

static void AmeAllsCopyW(wchar_t* dst, size_t cap, const wchar_t* src) {
    if (!dst || !cap) return;
    size_t i = 0;
    while (src && src[i] && i + 1 < cap) { dst[i] = src[i]; i++; }
    dst[i] = 0;
}

static void AmeAllsAppendW(wchar_t* dst, size_t cap, const wchar_t* src) {
    size_t d = AmeAllsLenW(dst), i = 0;
    while (src && src[i] && d + 1 < cap) dst[d++] = src[i++];
    if (cap) dst[d] = 0;
}

static bool AmeAllsEqNoCaseW(const wchar_t* a, const wchar_t* b) {
    if (!a || !b) return false;
    while (*a && *b) {
        wchar_t ca = *a++, cb = *b++;
        if (ca >= L'A' && ca <= L'Z') ca += 32;
        if (cb >= L'A' && cb <= L'Z') cb += 32;
        if (ca != cb) return false;
    }
    return *a == 0 && *b == 0;
}

static void AmeAllsFmtUintW(wchar_t* dst, size_t cap, uint32_t v, int minDigits) {
    char tmp[16];
    int n = 0;
    do { tmp[n++] = (char)('0' + (v % 10u)); v /= 10u; } while (v > 0 && n < 15);
    while (n < minDigits && n < 15) tmp[n++] = '0';
    size_t o = 0;
    while (n > 0 && o + 1 < cap) dst[o++] = (wchar_t)tmp[--n];
    if (cap) dst[o] = 0;
}

static void AmeAllsMkdirRecursiveW(const wchar_t* dir) {
    if (!dir || !dir[0]) return;
    wchar_t buf[520];
    AmeAllsCopyW(buf, 519, dir);
    for (size_t i = 3; buf[i]; i++) {
        if (buf[i] == L'\\' || buf[i] == L'/') {
            wchar_t saved = buf[i];
            buf[i] = 0;
            CreateDirectoryW(buf, nullptr);
            buf[i] = saved;
        }
    }
    CreateDirectoryW(buf, nullptr);
}

// ----------------------------------------------------------------------------
// Core Persistent State Objects (Stable Addresses for IntPtr Handles!)
// ----------------------------------------------------------------------------
struct AmeAllsSerialId {
    wchar_t full[32];
    wchar_t shortId[24];
    char    shortA[24];
};

struct AmeAllsResolution {
    int32_t width;
    int32_t height;
};

struct AmeAllsOptionInfo {
    wchar_t  name[32];
    uint64_t creationTimeUs;
};

struct AmeAllsBackupRecord {
    void*   address;
    size_t  size;
    int32_t device;
    int32_t _pad;
};

struct AmeAllsAimeUnitState {
    int32_t  index;
    volatile LONG isBusy;
    int32_t  busyCommand;      // 0=ScanOffline, 1=Scan
    int32_t  confirm;          // 0=None, 1=FeliCaDB, 2=AimeDB
    uint8_t  hasResult;
    uint8_t  hasError;
    int32_t  errId;
    int32_t  errCat;
    int32_t  ledStatus;
    uint8_t  ledR, ledG, ledB;
    uint32_t aimeId;
    uint8_t  accessCode[10];
    uint8_t  offlineId[17];    // byte0=type (1=AccessCode, 2=FeliCa), bytes[1..16]=data (17 bytes total!)
    uint8_t  resultValid;
    volatile LONG scanGen;
    volatile LONG resolving;
};

struct AmeAllsCreditUnitState {
    int32_t  playerIndex;
    uint32_t credit;
    uint32_t remain;
    wchar_t  textBuf[32];
};

struct AmeAllsInputUnitHandle {
    int32_t kind; // -1 = system, 0 = player0, 1 = player1
};

struct AmeAllsOutputUnitHandle {
    int32_t kind; // -1 = system, 0 = player0, 1 = player1
};

struct AmeAllsRequestState {
    uint8_t isDone;
    uint8_t isSent;
    uint8_t isSucceeded;
};

static volatile LONG      g_allsInitialized = 0; // 0=uninit, 1=initing, 2=ready (3-state CAS)
static CRITICAL_SECTION   g_allsCs;
static CRITICAL_SECTION   g_allsBackupIoCs;
static volatile LONG      g_allsBackupPending = 0;
static volatile LONG      g_allsBackupSetupGen = 0;
static volatile LONG      g_allsBackupSeq = 0;
static wchar_t            g_allsServerUriOutW[256]  = {};
static wchar_t            g_allsServerHostOutW[160] = {};
static uint8_t            g_allsDummyHandle = 1;
static AmeAllsRequestState g_allsReqOk        = { 1, 1, 1 };
static AmeAllsRequestState g_allsReqFail      = { 1, 1, 0 };

// Identity & Paths
static wchar_t            g_allsGameIdW[16]     = L"SDEZ";
static char               g_allsGameIdA[16]     = "SDEZ";
static wchar_t            g_allsAppRootW[520]   = L".\\";
static wchar_t            g_allsOptionRootW[520]= L".\\option";
static wchar_t            g_allsSavesDirW[520]  = L".\\saves";
static wchar_t            g_allsLanguageW[16]   = L"ja";
static AmeAllsSerialId    g_allsKeychip         = {};
static AmeAllsSerialId    g_allsBoardId         = {};
static AmeAllsResolution  g_allsRes[2]          = { { 1080, 1920 }, { 1080, 1920 } };
static uint32_t           g_allsAppVersion      = (1u << 16) | (70u << 8) | 0u; // 1.70.00
static uint64_t           g_allsBootTimeUs      = 0;
static uint8_t            g_allsExited          = 0;

// Option packs
static AmeAllsOptionInfo  g_allsOptions[64]     = {};
static int32_t            g_allsOptionCount     = 0;
static wchar_t            g_allsOptionMountTmp[560] = {};

// ALL.Net Auth
static volatile LONG      g_allsAuthStarted     = 0;
static volatile LONG      g_allsAuthGood        = 0;
static uint64_t           g_allsAuthTimeUs      = 0;
static wchar_t            g_allsServerUriW[256] = L"http://play.mumur.net/Maimai2Servlet/";
static wchar_t            g_allsServerHostW[160]= L"play.mumur.net";
static uint32_t           g_allsLocationId      = 1;
static wchar_t            g_allsLocationNameW[128] = L"AmeArcade";
static wchar_t            g_allsLocNickW[2][128]= { L"Ame", L"Arcade" };
static int32_t            g_allsRegionCode      = 1;
static wchar_t            g_allsRegionNameW[4][128] = { L"Tokyo", L"", L"", L"" };
static wchar_t            g_allsCountryCodeW[16]= L"JPN";

// Aime
static AmeAllsAimeUnitState g_allsAimeUnits[2]  = {};
static char               g_allsActiveCardA[32] = "00000000000000000001";
static volatile LONG      g_allsManualScanReq   = 0;

// Credit & Sequence
static AmeAllsCreditUnitState g_allsCreditUnits[2] = {};
static uint32_t           g_allsGameCosts[8]    = { 1, 2, 1, 1, 1, 1, 1, 1 };
static uint8_t            g_allsCoinInIgnored   = 0;
static uint8_t            g_allsSeqPlaying[2]   = { 0, 0 };
static uint32_t           g_allsSeqAimeId[2]    = { 0, 0 };
static uint8_t            g_allsSeqTest         = 0;

// Backup (64 records matches stock AMDaemon Backup.MaxRecordCount)
static constexpr int32_t  AME_BACKUP_MAX_RECORDS = 64;
static AmeAllsBackupRecord g_allsBackupRecs[AME_BACKUP_MAX_RECORDS] = {};
static int32_t            g_allsBackupStatus[AME_BACKUP_MAX_RECORDS] = {};
static int32_t            g_allsBackupCount     = 0;
static uint8_t            g_allsBackupSetupOk   = 0;
static uint8_t            g_allsBackupAsync     = 1;
static wchar_t            g_allsBackupGameIdW[32] = L"SDEZ";

// Input / Output (Fused with AME_PULSE!)
static AmeAllsInputUnitHandle  g_allsInSys = { -1 };
static AmeAllsInputUnitHandle  g_allsInP0  = { 0 };
static AmeAllsInputUnitHandle  g_allsInP1  = { 1 };
static AmeAllsOutputUnitHandle g_allsOutSys= { -1 };
static AmeAllsOutputUnitHandle g_allsOutP0 = { 0 };
static AmeAllsOutputUnitHandle g_allsOutP1 = { 1 };
static uint32_t           g_allsPrevBtnMask[AME_PLAYERS] = {};
static uint32_t           g_allsCurrBtnMask[AME_PLAYERS] = {};
static uint32_t           g_allsTapSeq[AME_PLAYERS] = {};   // aime_seq of each slot's last tap handed to a scan (each tap is read once)
static volatile LONG      g_allsPreferredReader = 0;        // who gets a tap on the shared reader when both sides ask for a card
static volatile LONG      g_allsSharedReader = 0;           // both players on one credit: every card answers reader 0
static uint64_t           g_allsGeneralOutBits  = 0;
static uint8_t            g_allsPwmDuties[64]   = {};
static uint16_t           g_allsBoardLedBits    = 0;

// String formatting scratch buffers
static wchar_t            g_allsVersionStrW[32] = {};
static wchar_t            g_allsAccessStrW[64]  = {};
static wchar_t            g_allsOfflineStrW[64] = {};
static wchar_t            g_allsFelicaStrW[64]  = {};

// ----------------------------------------------------------------------------
// SerialId / AccessCode / Option Scanner Helpers
// ----------------------------------------------------------------------------
static void AmeAllsInitSerial(AmeAllsSerialId* s, const char* raw) {
    memset(s, 0, sizeof(*s));
    if (!raw || !raw[0]) raw = "A63E-01E88888888";
    AmeUtf8ToWide(raw, s->full, 31);
    // Short form = remove '-' and take up to 11 chars (SEGA ALLS standard: A63E01E8888)
    size_t j = 0;
    for (size_t i = 0; raw[i] && j < 11; i++) {
        if (raw[i] == '-') continue;
        s->shortA[j] = raw[i];
        s->shortId[j] = (wchar_t)(unsigned char)raw[i];
        j++;
    }
    s->shortA[j] = 0;
    s->shortId[j] = 0;
}

static void AmeAllsScanOptions() {
    g_allsOptionCount = 0;
    wchar_t pattern[540];
    AmeAllsCopyW(pattern, 539, g_allsOptionRootW);
    AmeAllsAppendW(pattern, 539, L"\\*");

    WIN32_FIND_DATAW fd = {};
    HANDLE hFind = FindFirstFileW(pattern, &fd);
    if (hFind == (HANDLE)(intptr_t)-1) return;
    do {
        if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY_VAL) &&
            fd.cFileName[0] != L'.' && g_allsOptionCount < 64) {
            AmeAllsCopyW(g_allsOptions[g_allsOptionCount].name, 31, fd.cFileName);
            uint64_t ft64 = ((uint64_t)fd.ftCreationTime.dwHighDateTime << 32) | (uint64_t)fd.ftCreationTime.dwLowDateTime;
            g_allsOptions[g_allsOptionCount].creationTimeUs = ft64 ? ((ft64 / 10ULL) + 50491123200000000ULL) : g_allsBootTimeUs;
            g_allsOptionCount++;
        }
    } while (FindNextFileW(hFind, &fd));
    FindClose(hFind);
}

static bool AmeAllsEncodeAccessCode(const char* digits20, uint8_t out10[10]) {
    memset(out10, 0, 10);
    if (!digits20) return false;
    uint8_t d[20];
    int cnt = 0;
    for (size_t i = 0; digits20[i] && cnt < 20; i++) {
        if (digits20[i] >= '0' && digits20[i] <= '9') d[cnt++] = (uint8_t)(digits20[i] - '0');
    }
    if (cnt == 0) return false;
    // Right-align if shorter than 20 digits
    uint8_t padded[20];
    memset(padded, 0, 20);
    int off = 20 - cnt;
    for (int i = 0; i < cnt; i++) padded[off + i] = d[i];
    for (int i = 0; i < 10; i++) out10[i] = (uint8_t)((padded[i * 2] << 4) | padded[i * 2 + 1]);
    return true;
}

static void AmeAllsDecodeAccessCodeA(const uint8_t in10[10], char out21[21]) {
    for (int i = 0; i < 10; i++) {
        out21[i * 2]     = (char)('0' + ((in10[i] >> 4) & 0x0F));
        out21[i * 2 + 1] = (char)('0' + (in10[i] & 0x0F));
    }
    out21[20] = 0;
}

// ----------------------------------------------------------------------------
// Background ALL.Net PowerOn Thread
// ----------------------------------------------------------------------------
// Kernel log sink (ame_kernel.log), set by the kernel before AmeAllsInit. Network outcomes go here so a failed
// login can be told apart from a server refusal; keychip, card numbers and Aime IDs are never written.
static void (*g_allsLog)(const char* line) = nullptr;
static void AmeAllsLog(const char* line) { if (g_allsLog) g_allsLog(line); }

// Blanks every case-insensitive occurrence of secret (>= 4 chars) in s with '*': some servers put the keychip
// into the game server URI they hand back, and that URI is worth logging.
static void AmeAllsMaskSecret(char* s, const char* secret) {
    if (!s || !secret) return;
    size_t n = 0; while (secret[n]) n++;
    if (n < 4) return;
    auto lower = [](char c) -> char { return (c >= 'A' && c <= 'Z') ? (char)(c + 32) : c; };
    for (size_t i = 0; s[i]; i++) {
        size_t k = 0;
        while (k < n && s[i + k] && lower(s[i + k]) == lower(secret[k])) k++;
        if (k == n) { for (k = 0; k < n; k++) s[i + k] = '*'; i += n - 1; }
    }
}

// Reader lifecycle lines for the kernel log: a scan starts once per card prompt, so these stay rare; the cap only
// guards against a caller that restarts the reader every frame.
static volatile LONG g_allsReaderLogLines = 0;
static void AmeAllsLogReader(const char* what, int32_t cmd) {
    LONG n = __sync_add_and_fetch(&g_allsReaderLogLines, 1);
    if (n > 40) return;
    char line[160];
    wsprintfA(line, "[ALLS] Aime reader %s (command %d)%s", what, (int)cmd, n == 40 ? " - further reader lines muted" : "");
    AmeAllsLog(line);
}

// AimeDB reachability, like amdaemon's DB-alive status: checked at boot, and while it is down re-checked every
// 15 s (lookups also update it). No AimeDB command is sent by the check, only a TCP connect.
static DWORD WINAPI AmeAllsAimeDbWatchThread(void*) {
    LONG reported = -1;
    for (;;) {
        if (reported == -1 || !g_allsAimeDbAlive) g_allsAimeDbAlive = AmeAllsAimeDbReachable(g_ameCfg.aimeDbHost, g_ameCfg.aimeDbPort) ? 1 : 0;
        LONG now = g_allsAimeDbAlive;
        if (now != reported) {
            char line[256];
            wsprintfA(line, now ? "[ALLS] AimeDB %s:%u reachable" : "[ALLS] AimeDB %s:%u unreachable: card login stays off, rechecking every 15 s",
                      g_ameCfg.aimeDbHost, (UINT)g_ameCfg.aimeDbPort);
            AmeAllsLog(line);
            reported = now;
        }
        Sleep(now ? 30000 : 15000);
    }
}

static void AmeAllsApplyPowerOn(const AmePowerOnResult* r, const char* verShort, uint32_t attempt);
static void AmeAllsPowerOnFailed(const AmePowerOnResult* r, const char* verShort, uint32_t attempt, DWORD retryMs);

static DWORD WINAPI AmeAllsPowerOnThread(void* param) {
    (void)param;
    if (g_ameCfg.offlineMode) {
        AmeAllsLog("[ALLS] network.mode=offline: no PowerOn, Aime IDs derived locally");
        EnterCriticalSection(&g_allsCs);
        AmeAllsCopyW(g_allsServerUriW, 255, L"http://127.0.0.1/offline/");
        AmeAllsCopyW(g_allsServerHostW, 159, L"127.0.0.1");
        g_allsLocationId = 1;
        AmeAllsCopyW(g_allsLocationNameW, 127, L"AmeZero Offline");
        AmeAllsCopyW(g_allsLocNickW[0], 127, L"AmeZero");
        AmeAllsCopyW(g_allsLocNickW[1], 127, L"Offline");
        g_allsRegionCode = g_ameCfg.regionCode > 0 ? g_ameCfg.regionCode : 1;
        AmeAllsCopyW(g_allsRegionNameW[0], 127, L"Local");
        AmeAllsCopyW(g_allsCountryCodeW, 15, L"JPN");
        g_allsAuthTimeUs = AmeAllsNowUs();
        g_allsAuthGood = 1;
        LeaveCriticalSection(&g_allsCs);
        return 0;
    }

    // Format short version "1.70"
    char verShort[16];
    wsprintfA(verShort, "%u.%02u", (UINT)((g_allsAppVersion >> 16) & 0xFF), (UINT)((g_allsAppVersion >> 8) & 0xFF));

    auto* r = (AmePowerOnResult*)HeapAlloc(GetProcessHeap(), 0, sizeof(AmePowerOnResult));
    if (!r) { AmeAllsLog("[ALLS] PowerOn not attempted: out of memory"); return 0; }

    // Like amdaemon, keep authenticating in the background until it works: a slow or briefly unreachable server
    // costs a few seconds of grey icon, not the whole session. The game polls Auth.IsGood and picks it up.
    for (uint32_t attempt = 1;; attempt++) {
        bool ok = AmeAllsPowerOnSync(g_ameCfg.serverHost, g_ameCfg.useHttps,
                                     g_allsGameIdA, verShort, g_allsKeychip.shortA, r) && r->ok;
        if (ok) { AmeAllsApplyPowerOn(r, verShort, attempt); break; }
        DWORD waitMs = attempt == 1 ? 5000 : attempt == 2 ? 10000 : attempt == 3 ? 20000 : 30000;
        AmeAllsPowerOnFailed(r, verShort, attempt, waitMs);
        Sleep(waitMs);
    }
    HeapFree(GetProcessHeap(), 0, r);
    return 0;
}

static void AmeAllsApplyPowerOn(const AmePowerOnResult* r, const char* verShort, uint32_t attempt) {
    EnterCriticalSection(&g_allsCs);
    g_allsAuthTimeUs = AmeAllsNowUs();
    {
        if (r->uri[0])  AmeUtf8ToWide(r->uri,  g_allsServerUriW, 255);
        if (r->host[0]) AmeUtf8ToWide(r->host, g_allsServerHostW, 159);
        if (r->placeId) g_allsLocationId = r->placeId;
        if (r->name[0]) AmeUtf8ToWide(r->name, g_allsLocationNameW, 127);
        if (r->nickname0[0]) AmeUtf8ToWide(r->nickname0, g_allsLocNickW[0], 127);
        if (r->nickname1[0]) AmeUtf8ToWide(r->nickname1, g_allsLocNickW[1], 127);
        if (r->regionCode) g_allsRegionCode = r->regionCode;
        for (int i = 0; i < 4; i++) {
            if (r->regionName[i][0]) AmeUtf8ToWide(r->regionName[i], g_allsRegionNameW[i], 127);
        }
        if (r->country[0]) AmeUtf8ToWide(r->country, g_allsCountryCodeW, 15);
        g_allsAuthGood = 1;
        // Game server origin only: servers put per-cabinet tokens in the URI path.
        char origin[200] = {};
        if (r->uri[0]) {
            size_t i = 0, slashes = 0;
            while (r->uri[i] && i + 1 < sizeof(origin)) {
                if (r->uri[i] == '/' && ++slashes == 3) break;
                origin[i] = r->uri[i]; i++;
            }
            origin[i] = 0;
        }
        char line[1024];
        wsprintfA(line, "[ALLS] PowerOn OK (%s, game %s %s, attempt %u): stat=%d place=%u region=%d game server %s%s",
                  g_ameCfg.serverHost, g_allsGameIdA, verShort, attempt, r->stat, r->placeId, r->regionCode,
                  r->uri[0] ? origin : "(not given, using configured)", r->uri[0] ? "/..." : "");
        char kcNoDash[32] = {};
        for (size_t i = 0, j = 0; g_ameCfg.keychip[i] && j + 1 < sizeof(kcNoDash); i++)
            if (g_ameCfg.keychip[i] != '-') kcNoDash[j++] = g_ameCfg.keychip[i];
        AmeAllsMaskSecret(line, g_ameCfg.keychip);
        AmeAllsMaskSecret(line, kcNoDash);
        AmeAllsMaskSecret(line, g_allsKeychip.shortA);
        AmeAllsLog(line);
    }
    LeaveCriticalSection(&g_allsCs);
}

static void AmeAllsPowerOnFailed(const AmePowerOnResult* r, const char* verShort, uint32_t attempt, DWORD retryMs) {
    EnterCriticalSection(&g_allsCs);
    g_allsAuthTimeUs = AmeAllsNowUs();
    // Auth stays not-good (never claim success); the game server address is the configured host until PowerOn
    // names one. The game appends "Maimai2Servlet/" itself.
    char fallbackUri[256];
    wsprintfA(fallbackUri, "%s://%s/", g_ameCfg.useHttps ? "https" : "http", g_ameCfg.serverHost);
    AmeUtf8ToWide(fallbackUri, g_allsServerUriW, 255);
    AmeUtf8ToWide(g_ameCfg.serverHost, g_allsServerHostW, 159);
    g_allsAuthGood = 0;
    LeaveCriticalSection(&g_allsCs);
    if (attempt > 5 && attempt % 10 != 0) return;   // a server down all session: one line per ~5 min, not per try
    char line[1024];
    wsprintfA(line, "[ALLS] PowerOn FAILED (%s, game %s %s, attempt %u): %s, stat=%d, http=%u; card login stays off, retrying in %u s",
              g_ameCfg.serverHost, g_allsGameIdA, verShort, attempt,
              r->failStage ? r->failStage : "unknown", r->stat, r->httpStatus, (unsigned)(retryMs / 1000));
    AmeAllsLog(line);
}

// ----------------------------------------------------------------------------
// Background AimeDB Lookup / Register Thread
// ----------------------------------------------------------------------------
struct AmeAimeJob {
    AmeAllsAimeUnitState* unit;
    LONG                  gen;
    bool                  isRegister;
    bool                  felica;       // luid and digits come from the card's IDm/PMm first
    uint8_t               idm[8];
    uint8_t               pmm[8];
    uint8_t               luid[10];
    char                  digits[24];
};

// Offline, a FeliCa card's access code is its IDm in decimal, the code ARTEMiS and Aqua hand out for it.
static void AmeAllsFelicaDecimal(const uint8_t idm[8], char out21[21]) {
    uint64_t v = 0;
    for (int i = 0; i < 8; i++) v = (v << 8) | idm[i];
    for (int i = 19; i >= 0; i--) { out21[i] = (char)('0' + (int)(v % 10u)); v /= 10u; }
    out21[20] = 0;
}

// A FeliCa card's access code: the AimeDB's, or offline its decimal IDm. Published to the unit, so the registration
// after an AimeDB confirm (AimeUnit_acceptConfirm) registers this code.
static bool AmeAllsResolveFelica(AmeAimeJob* job) {
    bool ok;
    if (g_ameCfg.offlineMode) {
        AmeAllsFelicaDecimal(job->idm, job->digits);
        ok = AmeAllsEncodeAccessCode(job->digits, job->luid);
    } else {
        int r = AmeAllsAimeFelicaLookup2Sync(g_ameCfg.aimeDbHost, g_ameCfg.aimeDbPort, g_allsGameIdA,
                                             g_allsKeychip.shortA, job->idm, job->pmm, job->luid);
        char line[200];
        wsprintfA(line, "[ALLS] AimeDB felica lookup on %s: %s", g_ameCfg.aimeDbHost,
                  r == 0 ? "access code found" : r == 1 ? "FAILED (no valid reply)" : "no access code for this card");
        AmeAllsLog(line);
        ok = r == 0;
        if (ok) AmeAllsDecodeAccessCodeA(job->luid, job->digits);
    }
    if (ok) {
        EnterCriticalSection(&g_allsCs);
        if (job->unit->scanGen == job->gen) memcpy(job->unit->accessCode, job->luid, 10);
        LeaveCriticalSection(&g_allsCs);
    }
    return ok;
}

static DWORD WINAPI AmeAllsAimeWorkerThread(void* param) {
    auto* job = (AmeAimeJob*)param;
    if (!job) return 0;

    uint32_t resolvedId = 0xFFFFFFFFu;
    bool netOk = false;

    if (job->felica && !AmeAllsResolveFelica(job)) {
        // netOk stays false: the scan ends in DBAccessFail, as for a lookup that got no answer
    } else if (g_ameCfg.offlineMode) {
        resolvedId = AmeAllsOfflineAimeId(job->digits);
        netOk = true;
    } else if (job->isRegister) {
        netOk = AmeAllsAimeRegisterSync(g_ameCfg.aimeDbHost, g_ameCfg.aimeDbPort,
                                        g_allsGameIdA, g_allsKeychip.shortA, job->luid, &resolvedId);
    } else {
        netOk = AmeAllsAimeLookup2Sync(g_ameCfg.aimeDbHost, g_ameCfg.aimeDbPort,
                                       g_allsGameIdA, g_allsKeychip.shortA, job->luid, &resolvedId);
    }

    {
        bool unreg = (resolvedId == 0xFFFFFFFFu || resolvedId == 0u);
        char line[256];
        wsprintfA(line, "[ALLS] AimeDB %s on %s: %s", job->isRegister ? "register" : "lookup",
                  g_ameCfg.offlineMode ? "(offline)" : g_ameCfg.aimeDbHost,
                  !netOk ? "FAILED (no valid reply)" : unreg ? "card not registered" : "card resolved");
        AmeAllsLog(line);
    }
    EnterCriticalSection(&g_allsCs);
    if (job->unit->scanGen == job->gen) {
        if (job->unit->isBusy) {
            bool unregistered = (resolvedId == 0xFFFFFFFFu || resolvedId == 0u);
            if (!netOk || (unregistered && job->isRegister)) {
                job->unit->hasError = 1;
                job->unit->errId = 10; // DBAccessFail
                job->unit->errCat = 2; // Network
                job->unit->isBusy = 0;
            } else if (unregistered && !job->isRegister) {
                job->unit->confirm = 2; // AimeConfirm.AimeDB -> game prompts player -> calls acceptConfirm
            } else {
                job->unit->aimeId = resolvedId;
                job->unit->resultValid = 1;
                job->unit->hasResult = 1;
                job->unit->hasError = 0;
                job->unit->confirm = 0;
                job->unit->isBusy = 0;
            }
        }
        // Only clear resolving when scanGen still matches! Prevents a stale cancelled worker from clearing a new scan's guard.
        job->unit->resolving = 0;
    }
    LeaveCriticalSection(&g_allsCs);

    HeapFree(GetProcessHeap(), 0, job);
    return 0;
}

// The running scan's answer for the card just put on the unit: ScanOffline answers at once with its offline id, Scan
// looks it up in the AimeDB on a worker thread. The caller holds u->resolving and filled proto's card fields.
static void AmeAllsDispatchResolve(AmeAllsAimeUnitState* u, const AmeAimeJob* proto) {
    if (u->busyCommand == 0 /* ScanOffline */) {
        u->aimeId = 0xFFFFFFFFu;
        u->resultValid = 1;
        u->hasResult = 1;
        u->hasError = 0;
        u->isBusy = 0;
        u->resolving = 0;
        return;
    }

    auto* job = (AmeAimeJob*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(AmeAimeJob));
    if (!job) { u->resolving = 0; return; }
    memcpy(job, proto, sizeof(AmeAimeJob));
    job->unit = u;
    job->gen = u->scanGen;
    HANDLE ht = CreateThread(nullptr, 0, &AmeAllsAimeWorkerThread, job, 0, nullptr);
    if (ht) CloseHandle(ht);
    else { u->resolving = 0; HeapFree(GetProcessHeap(), 0, job); }
}

static void AmeAllsBeginCardResolve(AmeAllsAimeUnitState* u, const char* cardDigits, bool isRegister) {
    if (!u || !cardDigits || !cardDigits[0]) return;
    if (__sync_val_compare_and_swap(&u->resolving, 0, 1) != 0) return;

    AmeAllsEncodeAccessCode(cardDigits, u->accessCode);
    memset(u->offlineId, 0, sizeof(u->offlineId));
    u->offlineId[0] = 1; // AimeOfflineIdType.AccessCode
    memcpy(u->offlineId + 1, u->accessCode, 10);

    AmeAimeJob proto = {};
    proto.isRegister = isRegister;
    memcpy(proto.luid, u->accessCode, 10);
    AmeAllsDecodeAccessCodeA(u->accessCode, proto.digits);
    AmeAllsDispatchResolve(u, &proto);
}

// A FeliCa card: its access code is known only once the AimeDB answers (AmeAllsResolveFelica).
static void AmeAllsBeginFelicaResolve(AmeAllsAimeUnitState* u, const uint8_t idm[8]) {
    static const uint8_t kPmm[8] = { 0x00, 0xF1, 0x00, 0x00, 0x00, 0x01, 0x43, 0x00 }; // segatools' PMm for a FeliCa card
    if (!u || !idm) return;
    if (__sync_val_compare_and_swap(&u->resolving, 0, 1) != 0) return;

    memset(u->accessCode, 0, sizeof(u->accessCode));
    memset(u->offlineId, 0, sizeof(u->offlineId));
    u->offlineId[0] = 2; // AimeOfflineIdType.FeliCa: IDm then PMm
    memcpy(u->offlineId + 1, idm, 8);
    memcpy(u->offlineId + 9, kPmm, 8);

    AmeAimeJob proto = {};
    proto.felica = true;
    memcpy(proto.idm, idm, 8);
    memcpy(proto.pmm, kPmm, 8);
    AmeAllsDispatchResolve(u, &proto);
}

// "F" + 16 hex digits on the tap slot: a FeliCa card's IDm (CardReader writes it so).
static bool AmeAllsParseFelicaTap(const char* card, uint8_t idm[8]) {
    if (!card || card[0] != 'F') return false;
    for (int i = 0; i < 16; i++) {
        char c = card[1 + i];
        int v = (c >= '0' && c <= '9') ? c - '0' : (c >= 'A' && c <= 'F') ? c - 'A' + 10 : (c >= 'a' && c <= 'f') ? c - 'a' + 10 : -1;
        if (v < 0) return false;
        if (i & 1) idm[i >> 1] = (uint8_t)(idm[i >> 1] | v); else idm[i >> 1] = (uint8_t)(v << 4);
    }
    return card[17] == 0;
}

// ----------------------------------------------------------------------------
// Lifecycle Init & Control Exports
// ----------------------------------------------------------------------------
extern "C" void WINAPI AmeAllsInit() {
    if (g_allsInitialized == 2) return;
    if (__sync_val_compare_and_swap(&g_allsInitialized, 0, 1) != 0) {
        while (g_allsInitialized != 2) SwitchToThread();
        return;
    }
    if (!g_ameCfg.loaded) AmeLoadUnifiedConfig(g_ameConfigSelfMod);
    InitializeCriticalSection(&g_allsCs);
    InitializeCriticalSection(&g_allsBackupIoCs);
    g_allsBootTimeUs = AmeAllsNowUs();
    g_allsAuthTimeUs = g_allsBootTimeUs;

    // Resolve AppRootPath: if running inside Sinmai.exe use exe dir; else g_ameCfg.cartridgePath
    wchar_t exePath[520] = {};
    DWORD elen = GetModuleFileNameW(nullptr, exePath, 519);
    bool isSinmai = false;
    if (elen >= 10) {
        const wchar_t* tail = exePath + (elen - 10);
        if (AmeAllsEqNoCaseW(tail, L"Sinmai.exe")) isSinmai = true;
    }
    if (isSinmai) {
        while (elen > 0 && exePath[elen - 1] != L'\\' && exePath[elen - 1] != L'/') elen--;
        exePath[elen] = 0;
        AmeAllsCopyW(g_allsAppRootW, 519, exePath);
    } else if (g_ameCfg.cartridgePath[0]) {
        AmeAllsCopyW(g_allsAppRootW, 519, g_ameCfg.cartridgePath);
        size_t al = AmeAllsLenW(g_allsAppRootW);
        if (al > 0 && g_allsAppRootW[al - 1] != L'\\' && g_allsAppRootW[al - 1] != L'/') {
            g_allsAppRootW[al] = L'\\'; g_allsAppRootW[al + 1] = 0;
        }
    }

    AmeAllsCopyW(g_allsOptionRootW, 519, g_allsAppRootW);
    AmeAllsAppendW(g_allsOptionRootW, 519, L"option");

    if (g_ameCfg.rootDir[0]) {
        AmeAllsCopyW(g_allsSavesDirW, 519, g_ameCfg.rootDir);
        size_t sl = AmeAllsLenW(g_allsSavesDirW);
        if (sl > 0 && g_allsSavesDirW[sl - 1] != L'\\' && g_allsSavesDirW[sl - 1] != L'/') {
            g_allsSavesDirW[sl] = L'\\'; g_allsSavesDirW[sl + 1] = 0;
        }
        AmeAllsAppendW(g_allsSavesDirW, 519, L"saves");
    }

    AmeAllsInitSerial(&g_allsKeychip, g_ameCfg.keychip);
    AmeAllsInitSerial(&g_allsBoardId, g_ameCfg.platformId);
    g_allsRegionCode = g_ameCfg.regionCode > 0 ? g_ameCfg.regionCode : 1;
    AmeCopyA(g_allsActiveCardA, sizeof(g_allsActiveCardA), g_ameCfg.activeCard);

    uint32_t initCred = g_ameCfg.lockCredits > 0 ? (uint32_t)g_ameCfg.lockCredits : 22u;
    for (int i = 0; i < 2; i++) {
        g_allsAimeUnits[i].index = i;
        g_allsCreditUnits[i].playerIndex = i;
        g_allsCreditUnits[i].credit = initCred;
    }

    AmeAllsScanOptions();

    // Pre-populate default Server URI/Host before PowerOn finishes
    char initUri[256];
    wsprintfA(initUri, "%s://%s/Maimai2Servlet/", g_ameCfg.useHttps ? "https" : "http", g_ameCfg.serverHost);
    AmeUtf8ToWide(initUri, g_allsServerUriW, 255);
    AmeUtf8ToWide(g_ameCfg.serverHost, g_allsServerHostW, 159);

    // Sync unified PULSE config from ame.json before any reader starts
    AmePulseConfigure(
        g_ameCfg.pulseKeyboardMatrix ? TRUE : FALSE,
        g_ameCfg.pulsePolarTouch ? TRUE : FALSE,
        g_ameCfg.pulseSerialTouchPort, g_ameCfg.pulseSerialTouchBaud,
        g_ameCfg.pulseSerialLedPort, g_ameCfg.pulseSerialLedBaud);
    AmePulseSetPlayers(g_ameCfg.dualSide ? 2u : 1u);
    if (g_ameCfg.customRuleCount > 0) {
        AmePulseSetCustomRules(g_ameCfg.customRules, (int)g_ameCfg.customRuleCount);
    }

    __sync_synchronize();
    g_allsInitialized = 2;

    // Kick off ALL.Net PowerOn asynchronously so boot is instant
    if (__sync_val_compare_and_swap(&g_allsAuthStarted, 0, 1) == 0) {
        if (g_ameCfg.offlineMode) {
            AmeAllsPowerOnThread(nullptr);
        } else {
            HANDLE ht = CreateThread(nullptr, 0, &AmeAllsPowerOnThread, nullptr, 0, nullptr);
            if (ht) CloseHandle(ht);
            HANDLE hd = CreateThread(nullptr, 0, &AmeAllsAimeDbWatchThread, nullptr, 0, nullptr);
            if (hd) CloseHandle(hd);
        }
    }
}

extern "C" void WINAPI AmeAllsSetActiveCard(const wchar_t* accessCode20) {
    if (!accessCode20 || !accessCode20[0]) return;
    AmeAllsInit();
    EnterCriticalSection(&g_allsCs);
    AmeWideToUtf8(accessCode20, g_allsActiveCardA, sizeof(g_allsActiveCardA));
    LeaveCriticalSection(&g_allsCs);
}

extern "C" void WINAPI AmeAllsTriggerScan() {
    AmeAllsInit();
    g_allsManualScanReq = 1;
}

extern "C" uint32_t WINAPI AmeAllsGetStatus() {
    AmeAllsInit();
    uint32_t st = 1u; // bit0 = ready
    if (g_allsAuthGood) st |= 2u;
    if (g_allsOptionCount > 0) st |= 4u;
    if (g_allsBackupSetupOk) st |= 8u;
    return st;
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 1: Core & RequestState
// ----------------------------------------------------------------------------
static bool AmeAllsCommitBackupSaves(bool forceSync);

static bool AmeAllsScanning(const AmeAllsAimeUnitState& u) { return u.isBusy && u.confirm == 0; }

// Which scan a tap on slot `player` answers. Slot 0 is the machine's one reader: with two sides it serves whoever is
// asking for a card, and the side the game prefers when both are.
static AmeAllsAimeUnitState* AmeAllsTapTarget(int player) {
    if (g_allsSharedReader) return &g_allsAimeUnits[0];
    if (player != 0 || !g_ameCfg.dualSide) return &g_allsAimeUnits[player];
    int first = g_allsPreferredReader == 1 ? 1 : 0;
    return &g_allsAimeUnits[AmeAllsScanning(g_allsAimeUnits[first]) || !AmeAllsScanning(g_allsAimeUnits[1 - first]) ? first : 1 - first];
}

extern "C" void WINAPI AmeAllsPreferReader(int32_t player) { g_allsPreferredReader = player == 1 ? 1 : 0; }

// 1: both players on one credit. Every card, player 2's included, answers the machine's one reader.
extern "C" void WINAPI AmeAllsShareReader(int32_t shared) { g_allsSharedReader = shared != 0 ? 1 : 0; }

static void AmeAllsPollReader(int player, const AmePulseInput& snap, bool keyDown) {
    static uint32_t s_reportedSeq[AME_PLAYERS] = {};   // one log line per ignored tap, not one per frame it stays on the slot
    static bool s_keyDown[AME_PLAYERS] = {};
    AmeAllsAimeUnitState* own = &g_allsAimeUnits[g_allsSharedReader ? 0 : player];
    bool keyEdge = keyDown && !s_keyDown[player];
    s_keyDown[player] = keyDown;

    // An external tap is one aime_seq step with the access code still on the slot: like a card held to the reader, it
    // is read by the scan running while it is there, once. The same card tapped again later is a new step, so a second
    // credit reads it again. A FeliCa card comes as 'F' + its IDm; the AimeDB gives its access code.
    AmeAllsAimeUnitState* u = AmeAllsTapTarget(player);
    bool cardOn = (snap.aime_card[0] >= '0' && snap.aime_card[0] <= '9') || snap.aime_card[0] == 'F';
    if (cardOn && snap.aime_seq != g_allsTapSeq[player]) {
        if (AmeAllsScanning(*u)) {
            char card[24] = {};
            for (int i = 0; i < 23; i++) card[i] = snap.aime_card[i];
            g_allsTapSeq[player] = snap.aime_seq;
            uint8_t idm[8];
            if (card[0] != 'F') AmeAllsBeginCardResolve(u, card, false);
            else if (AmeAllsParseFelicaTap(card, idm)) AmeAllsBeginFelicaResolve(u, idm);
            else AmeAllsLogReader("card tap ignored: malformed FeliCa id", u->busyCommand);
        } else if (snap.aime_seq != s_reportedSeq[player]) {
            s_reportedSeq[player] = snap.aime_seq;
            AmeAllsLogReader(u->isBusy ? "card tap ignored: waiting for a confirm" : "card tap ignored: reader not scanning", u->busyCommand);
        }
    }

    // The card key swipes the card chosen in the launcher, player 2's its own one: one account cannot be on both sides.
    if (player == 0 && u->isBusy && AmeAllsScanning(*u) && __sync_val_compare_and_swap(&g_allsManualScanReq, 1, 0) == 1) keyEdge = true;
    else u = own;
    if (!keyEdge) return;
    if (!AmeAllsScanning(*u)) {
        AmeAllsLogReader(u->isBusy ? "card key ignored: waiting for a confirm" : "card key ignored: reader not scanning", u->busyCommand);
        return;
    }
    char active[32];
    EnterCriticalSection(&g_allsCs);
    AmeCopyA(active, sizeof(active), player == 1 || u->index == 1 ? g_ameCfg.secondCard : g_allsActiveCardA);
    LeaveCriticalSection(&g_allsCs);
    if (active[0]) AmeAllsBeginCardResolve(u, active, false);
    else AmeAllsLogReader("card key ignored: no aime.secondCard chosen for player 2", u->busyCommand);
}

extern "C" void WINAPI Core_execute() {
    AmeAllsInit();

    // 0. Saves requested since the last frame: their buffers were synced by AMDaemon.NET's PreExecute just now.
    AmeAllsCommitBackupSaves(false);

    // 1. Sample AME_PULSE unified button manifold once per frame — consume ONLY BTN latch so Touch micro-taps are preserved!
    AmePulseInput snap[AME_PLAYERS] = {};
    const int players = g_ameCfg.dualSide ? 2 : 1;
    uint32_t system = 0;
    for (int p = 0; p < players; p++) {
        AmePulseReadPlayer((UINT32)p, &snap[p], (UINT32)sizeof(snap[p]), AME_PULSE_CONSUME_BTN);
        system |= snap[p].btn_mask & (AME_BTN_TEST | AME_BTN_SERVICE | AME_BTN_COIN);   // the machine's, on either controller
    }
    for (int p = 0; p < players; p++) {
        g_allsPrevBtnMask[p] = g_allsCurrBtnMask[p];
        g_allsCurrBtnMask[p] = snap[p].btn_mask | system;
    }

    // 2. Coin rising edge -> add credit
    uint32_t coinRising = (g_allsCurrBtnMask[0] & ~g_allsPrevBtnMask[0]) & AME_BTN_COIN;
    if (coinRising && !g_allsCoinInIgnored) {
        if (g_allsCreditUnits[0].credit < 99u) g_allsCreditUnits[0].credit++;
    }
    if (g_ameCfg.lockCredits > 0 && g_allsCreditUnits[0].credit < (uint32_t)g_ameCfg.lockCredits) {
        g_allsCreditUnits[0].credit = (uint32_t)g_ameCfg.lockCredits;
    }

    // 3. Card taps (reader / phone / launcher over the shared page, the card key, the launcher's scan button)
    bool fgEnter = AmePulseIsOurProcessForeground() && ((GetAsyncKeyState(0x0D /* VK_RETURN */) & 0x8000) != 0);
    for (int p = 0; p < players; p++)
        AmeAllsPollReader(p, snap[p], (p == 0 && fgEnter) || (g_allsCurrBtnMask[p] & AME_BTN_AIME_SCAN) != 0);
}

extern "C" uint8_t  WINAPI Core_isReady() { AmeAllsInit(); return 1; }
extern "C" uint8_t  WINAPI Core_isExited() { return g_allsExited; }
extern "C" int32_t  WINAPI Core_getPlayerCount() { return 2; }
extern "C" const wchar_t* WINAPI Core_getLanguage() { return g_allsLanguageW; }
extern "C" uint8_t  WINAPI Core_changeLanguage(const wchar_t* lang) { if (lang && lang[0]) AmeAllsCopyW(g_allsLanguageW, 15, lang); return 1; }
extern "C" const wchar_t* WINAPI Core_getLibraryVersion() { return L"AME-ZERO 7.0"; }
extern "C" void     WINAPI Core_kill(int32_t nextProcess) { (void)nextProcess; g_allsExited = 1; }
extern "C" void     WINAPI Core_reboot() { g_allsExited = 1; }
extern "C" void*    WINAPI Core_preloadDataSection() { return &g_allsReqOk; }
extern "C" void     WINAPI Core_resetExceptionHook() {}
extern "C" void*    WINAPI Core_setExceptionHook_check() { return nullptr; }
extern "C" int32_t  WINAPI Core_setExceptionHook_count() { return 0; }
extern "C" void     WINAPI Core_setExceptionHook_done(uint8_t all) { (void)all; }
extern "C" void     WINAPI Core_setExceptionHook_register() {}

extern "C" uint8_t  WINAPI RequestState_isDone(void* st) { return st ? __atomic_load_n(&((AmeAllsRequestState*)st)->isDone, __ATOMIC_ACQUIRE) : 0; }
extern "C" uint8_t  WINAPI RequestState_isSent(void* st) { return st ? ((AmeAllsRequestState*)st)->isSent : 0; }
extern "C" uint8_t  WINAPI RequestState_isSucceeded(void* st) { return st ? ((AmeAllsRequestState*)st)->isSucceeded : 0; }

// ----------------------------------------------------------------------------
// SUBSYSTEM 2: System, SerialId, Resolution, Version
// ----------------------------------------------------------------------------
extern "C" const wchar_t* WINAPI System_getAppRootPath() { AmeAllsInit(); return g_allsAppRootW; }
extern "C" void*    WINAPI System_getBoardId() { AmeAllsInit(); return &g_allsBoardId; }
extern "C" const wchar_t* WINAPI System_getGameId() { AmeAllsInit(); return g_allsGameIdW; }
extern "C" void*    WINAPI System_getKeychipId() { AmeAllsInit(); return &g_allsKeychip; }
extern "C" uint32_t WINAPI System_getModelType() { return 1; }
extern "C" int32_t  WINAPI System_getRegionCode() { AmeAllsInit(); return g_allsRegionCode; }
extern "C" void*    WINAPI System_getResolution(int32_t monitorIndex) {
    return (monitorIndex == 1) ? &g_allsRes[1] : &g_allsRes[0];
}
extern "C" uint8_t  WINAPI System_isDevelop() { return 0; }

extern "C" int32_t  WINAPI Resolution_width_get(void* res) {
    return res ? ((AmeAllsResolution*)res)->width : 1080;
}
extern "C" int32_t  WINAPI Resolution_height_get(void* res) {
    return res ? ((AmeAllsResolution*)res)->height : 1920;
}

extern "C" uint8_t  WINAPI SerialId_empty(void* sid) {
    return (!sid || ((AmeAllsSerialId*)sid)->full[0] == 0) ? 1 : 0;
}
extern "C" const wchar_t* WINAPI SerialId_id_value(void* sid) {
    return sid ? ((AmeAllsSerialId*)sid)->full : L"";
}
extern "C" const wchar_t* WINAPI SerialId_shortId_value(void* sid) {
    return sid ? ((AmeAllsSerialId*)sid)->shortId : L"";
}
extern "C" uint8_t  WINAPI SerialId_operator_equals(void* l, void* r) {
    if (l == r) return 1;
    if (!l || !r) return 0;
    return AmeAllsEqNoCaseW(((AmeAllsSerialId*)l)->full, ((AmeAllsSerialId*)r)->full) ? 1 : 0;
}
extern "C" const wchar_t* WINAPI SerialId_toString(void* sid, uint8_t useShort) {
    if (!sid) return L"";
    auto* s = (AmeAllsSerialId*)sid;
    return useShort ? s->shortId : s->full;
}

extern "C" uint32_t WINAPI Version_MajorLimit_get() { return 255u; }
extern "C" uint32_t WINAPI Version_MinorLimit_get() { return 99u; }
extern "C" uint32_t WINAPI Version_PatchLimit_get() { return 99u; }
extern "C" uint32_t WINAPI Version_major(uint32_t v) { return (v >> 16) & 0xFFu; }
extern "C" uint32_t WINAPI Version_minor(uint32_t v) { return (v >> 8) & 0xFFu; }
extern "C" uint32_t WINAPI Version_patch(uint32_t v) { return v & 0xFFu; }
extern "C" uint8_t  WINAPI Version_canMake_fromParts(uint32_t maj, uint32_t min, uint32_t pat) {
    return (maj <= 255u && min <= 99u && pat <= 99u) ? 1 : 0;
}
extern "C" uint32_t WINAPI Version_make_fromParts(uint32_t maj, uint32_t min, uint32_t pat) {
    return ((maj & 0xFFu) << 16) | ((min & 0xFFu) << 8) | (pat & 0xFFu);
}
static bool AmeParseVersionW(const wchar_t* src, uint32_t* outVal) {
    if (!src || !src[0]) return false;
    uint32_t parts[3] = { 0, 0, 0 };
    int idx = 0;
    const wchar_t* p = src;
    while (*p && idx < 3) {
        if (*p < L'0' || *p > L'9') return false;
        uint32_t v = 0;
        while (*p >= L'0' && *p <= L'9') { v = v * 10u + (uint32_t)(*p - L'0'); p++; }
        parts[idx++] = v;
        if (*p == L'.') p++;
        else if (*p != 0) return false;
    }
    if (idx < 2) return false;
    if (outVal) *outVal = Version_make_fromParts(parts[0], parts[1], parts[2]);
    return true;
}
extern "C" uint8_t  WINAPI Version_canMake_fromString(const wchar_t* src) {
    return AmeParseVersionW(src, nullptr) ? 1 : 0;
}
extern "C" uint32_t WINAPI Version_make_fromString(const wchar_t* src) {
    uint32_t v = 0;
    AmeParseVersionW(src, &v);
    return v;
}
extern "C" const wchar_t* WINAPI Version_toString(uint32_t value, uint8_t withoutPatch) {
    wchar_t a[16], b[16], c[16];
    AmeAllsFmtUintW(a, 16, Version_major(value), 1);
    AmeAllsFmtUintW(b, 16, Version_minor(value), 2);
    AmeAllsCopyW(g_allsVersionStrW, 31, a);
    AmeAllsAppendW(g_allsVersionStrW, 31, L".");
    AmeAllsAppendW(g_allsVersionStrW, 31, b);
    if (!withoutPatch) {
        AmeAllsFmtUintW(c, 16, Version_patch(value), 2);
        AmeAllsAppendW(g_allsVersionStrW, 31, L".");
        AmeAllsAppendW(g_allsVersionStrW, 31, c);
    }
    return g_allsVersionStrW;
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 3: AppImage & Option Packs (Read-Only Scanner)
// ----------------------------------------------------------------------------
extern "C" uint32_t WINAPI AppImage_getCurrentVersion() { AmeAllsInit(); return g_allsAppVersion; }
extern "C" uint64_t WINAPI AppImage_getCreationTime() { AmeAllsInit(); return g_allsBootTimeUs; }
extern "C" int32_t  WINAPI AppImage_getOptionCount() { AmeAllsInit(); return g_allsOptionCount; }
extern "C" void*    WINAPI AppImage_getOptionInfo(int32_t index) {
    AmeAllsInit();
    if (index < 0 || index >= g_allsOptionCount) return nullptr;
    return &g_allsOptions[index];
}
extern "C" void*    WINAPI AppImage_findOptionInfo(const wchar_t* name) {
    AmeAllsInit();
    if (!name) return nullptr;
    for (int i = 0; i < g_allsOptionCount; i++) {
        if (AmeAllsEqNoCaseW(g_allsOptions[i].name, name)) return &g_allsOptions[i];
    }
    return nullptr;
}
extern "C" uint8_t  WINAPI AppImage_existsOption(const wchar_t* name) {
    return AppImage_findOptionInfo(name) ? 1 : 0;
}
extern "C" const wchar_t* WINAPI AppImage_getOptionMountRootPath() { AmeAllsInit(); return g_allsOptionRootW; }
extern "C" const wchar_t* WINAPI AppImage_makeOptionMountPath(const wchar_t* name) {
    AmeAllsInit();
    AmeAllsCopyW(g_allsOptionMountTmp, 559, g_allsOptionRootW);
    if (name && name[0]) {
        AmeAllsAppendW(g_allsOptionMountTmp, 559, L"\\");
        AmeAllsAppendW(g_allsOptionMountTmp, 559, name);
    }
    return g_allsOptionMountTmp;
}
extern "C" uint64_t WINAPI OptionImageInfo_creationTime_get(void* info) {
    return info ? ((AmeAllsOptionInfo*)info)->creationTimeUs : g_allsBootTimeUs;
}
extern "C" const wchar_t* WINAPI OptionImageInfo_name_get(void* info) {
    return info ? ((AmeAllsOptionInfo*)info)->name : L"";
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 4: ALL.Net Auth
// ----------------------------------------------------------------------------
extern "C" uint8_t  WINAPI allnet_Auth_isAvailable() { AmeAllsInit(); return 1; }
extern "C" uint8_t  WINAPI allnet_Auth_isGood() { AmeAllsInit(); return g_allsAuthGood ? 1 : 0; }
extern "C" uint8_t  WINAPI allnet_Auth_isDevelop() { return 0; }
extern "C" uint64_t WINAPI allnet_Auth_getAuthTime() { AmeAllsInit(); return g_allsAuthTimeUs; }
extern "C" int32_t  WINAPI allnet_Auth_getLineType() { return 1; /* Broadband */ }
extern "C" const wchar_t* WINAPI allnet_Auth_getGameServerUri() {
    AmeAllsInit();
    EnterCriticalSection(&g_allsCs);
    AmeAllsCopyW(g_allsServerUriOutW, 255, g_allsServerUriW);
    LeaveCriticalSection(&g_allsCs);
    return g_allsServerUriOutW;
}
extern "C" const wchar_t* WINAPI allnet_Auth_getGameServerHost() {
    AmeAllsInit();
    EnterCriticalSection(&g_allsCs);
    AmeAllsCopyW(g_allsServerHostOutW, 159, g_allsServerHostW);
    LeaveCriticalSection(&g_allsCs);
    return g_allsServerHostOutW;
}
extern "C" uint32_t WINAPI allnet_Auth_getLocationId() { AmeAllsInit(); return g_allsLocationId; }
extern "C" const wchar_t* WINAPI allnet_Auth_getLocationName() { AmeAllsInit(); return g_allsLocationNameW; }
extern "C" int32_t  WINAPI allnet_Auth_getLocationNicknamePartCount() { return 2; }
extern "C" const wchar_t* WINAPI allnet_Auth_getLocationNickname(int32_t idx) {
    AmeAllsInit();
    return (idx >= 0 && idx < 2) ? g_allsLocNickW[idx] : L"";
}
extern "C" int32_t  WINAPI allnet_Auth_getRegionCode() { AmeAllsInit(); return g_allsRegionCode; }
extern "C" int32_t  WINAPI allnet_Auth_getRegionNamePartCount() { return 4; }
extern "C" const wchar_t* WINAPI allnet_Auth_getRegionName(int32_t idx) {
    AmeAllsInit();
    return (idx >= 0 && idx < 4) ? g_allsRegionNameW[idx] : L"";
}
extern "C" const wchar_t* WINAPI allnet_Auth_getCountryCode() { AmeAllsInit(); return g_allsCountryCodeW; }

// ----------------------------------------------------------------------------
// SUBSYSTEM 5: AccessCode, AimeOfflineId, FeliCaId, Aime, AimeUnit, AimeResult
// ----------------------------------------------------------------------------
extern "C" int32_t  WINAPI AccessCode_DigitCount_get() { return 20; }
extern "C" int32_t  WINAPI AccessCode_Size_get() { return 10; }
extern "C" uint8_t  WINAPI AccessCode_canMake(const wchar_t* src, const wchar_t* sep) {
    (void)sep;
    if (!src) return 0;
    int digits = 0;
    for (size_t i = 0; src[i]; i++) {
        if (src[i] >= L'0' && src[i] <= L'9') digits++;
    }
    return (digits == 20) ? 1 : 0;
}
extern "C" void WINAPI AccessCode_make(const wchar_t* src, const wchar_t* sep, uint8_t* dest, int32_t destSize) {
    (void)sep;
    if (!dest || destSize < 10) return;
    char a[32] = {};
    int n = 0;
    if (src) {
        for (size_t i = 0; src[i] && n < 20; i++) {
            if (src[i] >= L'0' && src[i] <= L'9') a[n++] = (char)src[i];
        }
    }
    AmeAllsEncodeAccessCode(a, dest);
}
extern "C" void WINAPI AccessCode_makeInvalid(uint8_t* dest, int32_t destSize) {
    if (dest && destSize > 0) memset(dest, 0xFF, (size_t)destSize);
}
extern "C" int32_t WINAPI AccessCode_getDigit(const uint8_t* src, int32_t srcSize, int32_t idx) {
    if (!src || srcSize < 10 || idx < 0 || idx >= 20) return 0;
    uint8_t b = src[idx / 2];
    return (idx & 1) ? (b & 0x0F) : ((b >> 4) & 0x0F);
}
extern "C" uint8_t WINAPI AccessCode_valid(const uint8_t* src, int32_t srcSize) {
    if (!src || srcSize < 10) return 0;
    bool allZero = true, allFF = true;
    for (int i = 0; i < 10; i++) {
        if (src[i] != 0) allZero = false;
        if (src[i] != 0xFF) allFF = false;
        if (((src[i] >> 4) & 0xF) > 9 || (src[i] & 0xF) > 9) return 0;
    }
    return (!allZero && !allFF) ? 1 : 0;
}
extern "C" uint8_t WINAPI AccessCode_operator_equals(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    if (!l || !r || ls != rs) return 0;
    for (int i = 0; i < ls; i++) if (l[i] != r[i]) return 0;
    return 1;
}
extern "C" uint8_t WINAPI AccessCode_operator_less(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    if (!l || !r) return 0;
    int m = ls < rs ? ls : rs;
    for (int i = 0; i < m; i++) { if (l[i] != r[i]) return l[i] < r[i] ? 1 : 0; }
    return ls < rs ? 1 : 0;
}
extern "C" const wchar_t* WINAPI AccessCode_toString(const uint8_t* src, int32_t srcSize, const wchar_t* sep) {
    if (!src || srcSize < 10) { g_allsAccessStrW[0] = 0; return g_allsAccessStrW; }
    size_t o = 0;
    for (int i = 0; i < 20 && o + 2 < 63; i++) {
        if (sep && sep[0] && i > 0 && (i % 4) == 0) {
            for (size_t k = 0; sep[k] && o + 2 < 63; k++) g_allsAccessStrW[o++] = sep[k];
        }
        int d = AccessCode_getDigit(src, srcSize, i);
        g_allsAccessStrW[o++] = (wchar_t)(L'0' + (d <= 9 ? d : 0));
    }
    g_allsAccessStrW[o] = 0;
    return g_allsAccessStrW;
}

extern "C" int32_t  WINAPI FeliCaId_Size_get() { return 16; }
extern "C" uint8_t  WINAPI FeliCaId_operator_equals(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    return AccessCode_operator_equals(l, ls, r, rs);
}
extern "C" uint8_t  WINAPI FeliCaId_operator_less(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    return AccessCode_operator_less(l, ls, r, rs);
}
extern "C" const wchar_t* WINAPI FeliCaId_toString(const uint8_t* src, int32_t srcSize) {
    static const wchar_t kHex[] = L"0123456789ABCDEF";
    size_t o = 0;
    if (src) {
        int n = srcSize > 16 ? 16 : srcSize;
        for (int i = 0; i < n && o + 2 < 63; i++) {
            g_allsFelicaStrW[o++] = kHex[(src[i] >> 4) & 0xF];
            g_allsFelicaStrW[o++] = kHex[src[i] & 0xF];
        }
    }
    g_allsFelicaStrW[o] = 0;
    return g_allsFelicaStrW;
}

extern "C" int32_t  WINAPI AimeOfflineId_Size_get() { return 17; }
extern "C" int32_t  WINAPI AimeOfflineId_getType(const uint8_t* src, int32_t srcSize) {
    return (src && srcSize >= 1) ? (int32_t)src[0] : 0;
}
extern "C" uint8_t  WINAPI AimeOfflineId_valid(const uint8_t* src, int32_t srcSize) {
    return (src && srcSize >= 1 && (src[0] == 1 || src[0] == 2)) ? 1 : 0;
}
extern "C" void WINAPI AimeOfflineId_make_AccessCode(const uint8_t* src, int32_t srcSize, uint8_t* dst, int32_t dstSize) {
    if (!dst || dstSize < 17) return;
    memset(dst, 0, (size_t)dstSize);
    dst[0] = 1;
    if (src && srcSize >= 10) memcpy(dst + 1, src, 10);
}
extern "C" void WINAPI AimeOfflineId_make_FeliCaId(const uint8_t* src, int32_t srcSize, uint8_t* dst, int32_t dstSize) {
    if (!dst || dstSize < 17) return;
    memset(dst, 0, (size_t)dstSize);
    dst[0] = 2;
    if (src && srcSize > 0) memcpy(dst + 1, src, (size_t)(srcSize > 16 ? 16 : srcSize));
}
extern "C" void WINAPI AimeOfflineId_getData_accessCode_get(const uint8_t* src, int32_t srcSize, uint8_t* dst, int32_t dstSize) {
    if (!dst || dstSize < 10) return;
    memset(dst, 0, (size_t)dstSize);
    if (src && srcSize >= 11) memcpy(dst, src + 1, 10);
}
extern "C" void WINAPI AimeOfflineId_getData_feliCaId_get(const uint8_t* src, int32_t srcSize, uint8_t* dst, int32_t dstSize) {
    if (!dst || dstSize < 16) return;
    memset(dst, 0, (size_t)dstSize);
    if (src && srcSize >= 17) memcpy(dst, src + 1, 16);
}
extern "C" uint8_t  WINAPI AimeOfflineId_operator_equals(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    return AccessCode_operator_equals(l, ls, r, rs);
}
extern "C" uint8_t  WINAPI AimeOfflineId_operator_less(const uint8_t* l, int32_t ls, const uint8_t* r, int32_t rs) {
    return AccessCode_operator_less(l, ls, r, rs);
}
extern "C" const wchar_t* WINAPI AimeOfflineId_toString(const uint8_t* src, int32_t srcSize) {
    if (src && srcSize >= 11 && src[0] == 1) {
        AmeAllsCopyW(g_allsOfflineStrW, 63, AccessCode_toString(src + 1, 10, nullptr));
        return g_allsOfflineStrW;
    }
    if (src && srcSize >= 17 && src[0] == 2) {
        AmeAllsCopyW(g_allsOfflineStrW, 63, FeliCaId_toString(src + 1, 16));
        return g_allsOfflineStrW;
    }
    g_allsOfflineStrW[0] = 0;
    return g_allsOfflineStrW;
}

extern "C" uint8_t  WINAPI Aime_isAvailable() { AmeAllsInit(); return 1; }
extern "C" uint8_t  WINAPI Aime_isDBAlive() { AmeAllsInit(); return (g_ameCfg.offlineMode || g_allsAimeDbAlive) ? 1 : 0; }
extern "C" uint8_t  WINAPI Aime_isFirmUpdating() { return 0; }
extern "C" float    WINAPI Aime_getFirmUpdateProgress() { return 1.0f; }
extern "C" int32_t  WINAPI Aime_getUnitCount() { AmeAllsInit(); return g_ameCfg.dualSide ? 2 : 1; }
extern "C" void*    WINAPI Aime_getUnit(int32_t idx) { AmeAllsInit(); return &g_allsAimeUnits[(idx == 1) ? 1 : 0]; }
extern "C" int32_t  WINAPI Aime_getCampaignInfoCount() { return 0; }
extern "C" void*    WINAPI Aime_getCampaignInfo(int32_t idx) { (void)idx; return nullptr; }
extern "C" int32_t  WINAPI Aime_getCampaignProgressCount(uint32_t aimeId) { (void)aimeId; return 0; }
extern "C" void*    WINAPI Aime_getCampaignProgress(uint32_t aimeId, int32_t idx) { (void)aimeId; (void)idx; return nullptr; }
extern "C" void*    WINAPI Aime_requestCampaignProgress(uint32_t aimeId) { (void)aimeId; return &g_allsReqOk; }
extern "C" void*    WINAPI Aime_requestCampaignProgress_lastResult(uint32_t aimeId) { (void)aimeId; return &g_allsReqOk; }
extern "C" void*    WINAPI Aime_sendLog(uint32_t aimeId, int32_t status, int32_t costIdx, int32_t costCnt) {
    (void)aimeId; (void)status; (void)costIdx; (void)costCnt; return &g_allsReqOk;
}
extern "C" void*    WINAPI Aime_sendLogWithCredit(uint32_t aimeId, int32_t status, uint32_t credit) {
    (void)aimeId; (void)status; (void)credit; return &g_allsReqOk;
}

static void AmeAllsPushAimeLed(AmeAllsAimeUnitState* u) {
    AmePulseOutput out = {};
    out.aime_rgb[0] = u->ledR;
    out.aime_rgb[1] = u->ledG;
    out.aime_rgb[2] = u->ledB;
    AmePulseWriteLedPlayer((UINT32)u->index, &out, (UINT32)sizeof(out), AME_LED_MASK_AIME);
}

extern "C" uint8_t  WINAPI AimeUnit_canStart(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return (u && !u->isBusy) ? 1 : 0;
}
extern "C" uint8_t  WINAPI AimeUnit_isBusy(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return (u && u->isBusy) ? 1 : 0;
}
extern "C" int32_t  WINAPI AimeUnit_getBusyCommand(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return u ? u->busyCommand : 0;
}
extern "C" uint8_t  WINAPI AimeUnit_hasConfirm(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return (u && u->confirm != 0) ? 1 : 0;
}
extern "C" int32_t  WINAPI AimeUnit_getConfirm(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return u ? u->confirm : 0;
}
extern "C" uint8_t  WINAPI AimeUnit_hasResult(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return (u && u->hasResult) ? 1 : 0;
}
extern "C" void*    WINAPI AimeUnit_getResult(void* unit) { return unit ? unit : &g_allsAimeUnits[0]; }
extern "C" uint8_t  WINAPI AimeUnit_hasError(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return (u && u->hasError) ? 1 : 0;
}
extern "C" void*    WINAPI AimeUnit_getErrorInfo(void* unit) { return unit ? unit : &g_allsAimeUnits[0]; }
extern "C" int32_t  WINAPI AimeUnit_getLedStatus(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    return u ? u->ledStatus : 0;
}
extern "C" uint8_t  WINAPI AimeUnit_setLed(void* unit, BOOL onR, BOOL onG, BOOL onB) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    if (!u) return 0;
    u->ledR = onR ? 255 : 0; u->ledG = onG ? 255 : 0; u->ledB = onB ? 255 : 0;
    AmeAllsPushAimeLed(u);
    return 1;
}
extern "C" uint8_t  WINAPI AimeUnit_setLedStatus(void* unit, int32_t st) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    if (!u) return 0;
    u->ledStatus = st;
    if (st == 1)      { u->ledR = 255; u->ledG = 255; u->ledB = 255; }
    else if (st == 2) { u->ledR = 0;   u->ledG = 128; u->ledB = 255; }
    else if (st == 3) { u->ledR = 255; u->ledG = 200; u->ledB = 0;   }
    else if (st == 4) { u->ledR = 255; u->ledG = 0;   u->ledB = 0;   }
    else              { u->ledR = 0;   u->ledG = 0;   u->ledB = 0;   }
    AmeAllsPushAimeLed(u);
    return 1;
}
extern "C" uint8_t  WINAPI AimeUnit_start(void* unit, int32_t cmd) {
    AmeAllsInit();
    auto* u = (AmeAllsAimeUnitState*)unit;
    if (!u) return 0;
    EnterCriticalSection(&g_allsCs);
    if (u->isBusy) { LeaveCriticalSection(&g_allsCs); AmeAllsLogReader("start refused: already scanning", cmd); return 0; }
    __sync_add_and_fetch(&u->scanGen, 1);
    u->busyCommand = cmd;
    u->isBusy = 1;
    u->resolving = 0;
    u->confirm = 0;
    u->hasResult = 0;
    u->hasError = 0;
    u->resultValid = 0;
    u->aimeId = 0xFFFFFFFFu;
    memset(u->accessCode, 0xFF, 10);
    memset(u->offlineId, 0, sizeof(u->offlineId));
    LeaveCriticalSection(&g_allsCs);
    AmeAllsLogReader("scanning", cmd);
    AimeUnit_setLedStatus(unit, 1);
    return 1;
}
extern "C" uint8_t  WINAPI AimeUnit_cancel(void* unit) {
    AmeAllsInit();
    auto* u = (AmeAllsAimeUnitState*)unit;
    if (!u) return 0;
    EnterCriticalSection(&g_allsCs);
    bool wasBusy = u->isBusy != 0;
    __sync_add_and_fetch(&u->scanGen, 1);
    u->isBusy = 0;
    u->resolving = 0;
    u->confirm = 0;
    LeaveCriticalSection(&g_allsCs);
    if (wasBusy) AmeAllsLogReader("scan cancelled", u->busyCommand);
    AimeUnit_setLedStatus(unit, 0);
    return 1;
}
extern "C" uint8_t  WINAPI AimeUnit_acceptConfirm(void* unit) {
    auto* u = (AmeAllsAimeUnitState*)unit;
    if (!u || !u->isBusy || u->confirm == 0) return 0;
    u->confirm = 0;
    char digits[24];
    AmeAllsDecodeAccessCodeA(u->accessCode, digits);
    AmeAllsBeginCardResolve(u, digits, true);
    return 1;
}

extern "C" uint8_t  WINAPI AimeResult_valid(void* res) { auto* u = (AmeAllsAimeUnitState*)res; return (u && u->resultValid) ? 1 : 0; }
extern "C" uint8_t  WINAPI AimeResult_isReaderDetected(void* res) { (void)res; return 1; }
extern "C" const wchar_t* WINAPI AimeResult_getHardVersion(void* res) { (void)res; return L"AME-PULSE-NFC"; }
extern "C" const wchar_t* WINAPI AimeResult_getFirmVersion(void* res) { (void)res; return L"7.00"; }
extern "C" uint8_t  WINAPI AimeResult_isMobile(void* res) { (void)res; return 0; }
extern "C" uint32_t WINAPI AimeResult_getAimeId(void* res) { auto* u = (AmeAllsAimeUnitState*)res; return u ? u->aimeId : 0xFFFFFFFFu; }
extern "C" void WINAPI AimeResult_getAccessCode(void* res, uint8_t* dst, int32_t dstSize) {
    auto* u = (AmeAllsAimeUnitState*)res;
    if (!dst || dstSize < 10) return;
    if (u) memcpy(dst, u->accessCode, 10); else memset(dst, 0xFF, 10);
}
extern "C" void WINAPI AimeResult_getOfflineId(void* res, uint8_t* dst, int32_t dstSize) {
    auto* u = (AmeAllsAimeUnitState*)res;
    if (!dst || dstSize < 17) return;
    if (u) memcpy(dst, u->offlineId, 17); else memset(dst, 0, 17);
}
extern "C" uint8_t  WINAPI AimeResult_isSegaIdRegistered(void* res) { (void)res; return 0; }
extern "C" const wchar_t* WINAPI AimeResult_getSegaIdAuthKey(void* res) { (void)res; return L""; }
extern "C" int32_t  WINAPI AimeResult_getRelatedAimeIdCount(void* res) { (void)res; return 0; }
extern "C" uint32_t WINAPI AimeResult_getRelatedAimeId(void* res, int32_t idx) { (void)res; (void)idx; return 0xFFFFFFFFu; }

extern "C" void*    WINAPI AimeErrorInfo_base(void* info) { return info; }
extern "C" int32_t  WINAPI AimeErrorInfo_getCategory(void* info) { auto* u = (AmeAllsAimeUnitState*)info; return u ? u->errCat : 0; }
extern "C" int32_t  WINAPI AimeErrorInfo_getId(void* info) { auto* u = (AmeAllsAimeUnitState*)info; return u ? u->errId : 0; }

// ----------------------------------------------------------------------------
// SUBSYSTEM 6: Credit & Sequence (Freedom-Mode Native!)
// ----------------------------------------------------------------------------
extern "C" uint8_t  WINAPI Credit_isAvailable() { AmeAllsInit(); return 1; }
extern "C" int32_t  WINAPI Credit_getPlayerCount() { return 2; }
extern "C" void*    WINAPI Credit_getPlayer(int32_t idx) { AmeAllsInit(); return &g_allsCreditUnits[(idx == 1) ? 1 : 0]; }
extern "C" void*    WINAPI Credit_getConfig() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI Credit_getBookkeeping() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI Credit_getSpecialDevice() { return &g_allsDummyHandle; }
extern "C" uint8_t  WINAPI Credit_clearBackup() { return 1; }
extern "C" uint8_t  WINAPI Credit_isCoinInIgnored() { return g_allsCoinInIgnored; }
extern "C" uint8_t  WINAPI Credit_setCoinInIgnored(uint8_t ignored) { g_allsCoinInIgnored = ignored ? 1 : 0; return 1; }
extern "C" void     WINAPI Credit_resetCoinInHook() {}
extern "C" void     WINAPI Credit_setCoinInHook_register() {}
extern "C" uint8_t  WINAPI Credit_setCoinInHook_check(int32_t* sound, void** players, int32_t* count) {
    if (sound) *sound = 0; if (players) *players = nullptr; if (count) *count = 0;
    return 0;
}
extern "C" void     WINAPI Credit_setCoinInHook_done() {}

extern "C" uint32_t WINAPI CreditConfig_bonusAdder_get(void* c) { (void)c; return 0; }
extern "C" uint32_t WINAPI CreditConfig_coinAmount_get(void* c) { (void)c; return 1; }
extern "C" uint8_t  WINAPI CreditConfig_coinChuteCommon_get(void* c) { (void)c; return 1; }
extern "C" uint32_t WINAPI CreditConfig_coinMultipliers_get(void* c, int32_t i) { (void)c; (void)i; return 1; }
extern "C" uint32_t WINAPI CreditConfig_coinToCredit_get(void* c) { (void)c; return 1; }
extern "C" uint8_t  WINAPI CreditConfig_freePlay_get(void* c) { (void)c; AmeAllsInit(); return g_ameCfg.freePlay ? 1 : 0; }
extern "C" uint32_t WINAPI CreditConfig_gameCosts_get(void* c, int32_t i) { (void)c; return (i >= 0 && i < 8) ? g_allsGameCosts[i] : 1u; }
extern "C" int32_t  WINAPI CreditConfig_MaxCoinChuteCount_get() { return 2; }
extern "C" int32_t  WINAPI CreditConfig_MaxGameCostCount_get() { return 8; }
extern "C" uint8_t  WINAPI CreditConfig_serviceCommon_get(void* c) { (void)c; return 1; }

extern "C" uint32_t WINAPI CreditUnit_getAddableCoin(void* u) { (void)u; return 99; }
extern "C" uint32_t WINAPI CreditUnit_getCoinToCredit(void* u) { (void)u; return 1; }
extern "C" uint32_t WINAPI CreditUnit_getCredit(void* u) {
    AmeAllsInit();
    auto* cu = (AmeAllsCreditUnitState*)u;
    if (!cu) return 0;
    if (g_ameCfg.lockCredits > 0 && cu->credit < (uint32_t)g_ameCfg.lockCredits) cu->credit = (uint32_t)g_ameCfg.lockCredits;
    return cu->credit;
}
extern "C" uint32_t WINAPI CreditUnit_getGameCost(void* u, int32_t idx) {
    (void)u;
    return (idx >= 0 && idx < 8) ? g_allsGameCosts[idx] : 1u;
}
extern "C" uint32_t WINAPI CreditUnit_getRemain(void* u) { auto* cu = (AmeAllsCreditUnitState*)u; return cu ? cu->remain : 0; }
extern "C" uint8_t  WINAPI CreditUnit_isFreePlay(void* u) { (void)u; AmeAllsInit(); return g_ameCfg.freePlay ? 1 : 0; }
extern "C" uint8_t  WINAPI CreditUnit_isZero(void* u) { return (CreditUnit_getCredit(u) == 0 && !g_ameCfg.freePlay) ? 1 : 0; }
extern "C" uint8_t  WINAPI CreditUnit_isGameCostEnough(void* u, int32_t idx, int32_t cnt) {
    if (g_ameCfg.freePlay) return 1;
    uint32_t need = CreditUnit_getGameCost(u, idx) * (uint32_t)(cnt > 0 ? cnt : 1);
    return (CreditUnit_getCredit(u) >= need) ? 1 : 0;
}
extern "C" uint8_t  WINAPI CreditUnit_payGameCost(void* u, int32_t idx, int32_t cnt) {
    if (g_ameCfg.freePlay) return 1;
    auto* cu = (AmeAllsCreditUnitState*)u;
    if (!cu) return 0;
    uint32_t need = CreditUnit_getGameCost(u, idx) * (uint32_t)(cnt > 0 ? cnt : 1);
    if (cu->credit < need) return 0;
    cu->credit -= need;
    if (g_ameCfg.lockCredits > 0 && cu->credit < (uint32_t)g_ameCfg.lockCredits) cu->credit = (uint32_t)g_ameCfg.lockCredits;
    return 1;
}
extern "C" const wchar_t* WINAPI CreditUnit_toString(void* u) {
    auto* cu = (AmeAllsCreditUnitState*)u;
    if (!cu) return L"0";
    if (g_ameCfg.freePlay) return L"FREE PLAY";
    AmeAllsFmtUintW(cu->textBuf, 31, CreditUnit_getCredit(u), 1);
    return cu->textBuf;
}

extern "C" int32_t  WINAPI Sequence_getPlayerCount() { return 2; }
extern "C" int32_t  WINAPI Sequence_getPlayAccountingTiming() { return 0; }
extern "C" void*    WINAPI Sequence_getBookkeeping() { return &g_allsDummyHandle; }
extern "C" uint8_t  WINAPI Sequence_clearBackup() { return 1; }
extern "C" uint8_t  WINAPI Sequence_beginTest() { g_allsSeqTest = 1; return 1; }
extern "C" uint8_t  WINAPI Sequence_endTest() { g_allsSeqTest = 0; return 1; }
extern "C" uint8_t  WINAPI Sequence_isTest() { return g_allsSeqTest; }
extern "C" uint8_t  WINAPI Sequence_isPlaying(int32_t p) { return (p >= 0 && p < 2) ? g_allsSeqPlaying[p] : 0; }
extern "C" uint8_t  WINAPI Sequence_isPlayingAny() { return (g_allsSeqPlaying[0] || g_allsSeqPlaying[1]) ? 1 : 0; }
extern "C" uint8_t  WINAPI Sequence_isAccountingPlaying(int32_t p) { return Sequence_isPlaying(p); }
extern "C" uint32_t WINAPI Sequence_getPlayingAimeId(int32_t p) { return (p >= 0 && p < 2) ? g_allsSeqAimeId[p] : 0xFFFFFFFFu; }
extern "C" uint8_t  WINAPI Sequence_beginPlay(
    int32_t p, int32_t costIdx, int32_t costCnt,
    uint8_t abv, int32_t abk, int32_t abs,
    uint8_t aev, int32_t aek, int32_t aes, int32_t aeic,
    uint32_t aimeId, int32_t* errId)
{
    (void)abv;(void)abk;(void)abs;(void)aev;(void)aek;(void)aes;(void)aeic;
    if (errId) *errId = 0;
    if (p < 0 || p >= 2) return 0;
    if (!CreditUnit_payGameCost(&g_allsCreditUnits[p], costIdx, costCnt)) { if (errId) *errId = 3; return 0; }
    g_allsSeqPlaying[p] = 1;
    g_allsSeqAimeId[p] = aimeId;
    return 1;
}
extern "C" uint8_t  WINAPI Sequence_continuePlay(
    int32_t p, int32_t costIdx, int32_t costCnt,
    uint8_t abv, int32_t abk, int32_t abs,
    uint8_t aev, int32_t aek, int32_t aes, int32_t aeic,
    int32_t* errId)
{
    (void)abv;(void)abk;(void)abs;(void)aev;(void)aek;(void)aes;(void)aeic;
    if (errId) *errId = 0;
    if (p < 0 || p >= 2) return 0;
    if (!CreditUnit_payGameCost(&g_allsCreditUnits[p], costIdx, costCnt)) { if (errId) *errId = 3; return 0; }
    g_allsSeqPlaying[p] = 1;
    return 1;
}
extern "C" uint8_t  WINAPI Sequence_endPlay(
    int32_t p,
    uint8_t abv, int32_t abk, int32_t abs,
    uint8_t aev, int32_t aek, int32_t aes, int32_t aeic,
    uint8_t cancel, int32_t* errId)
{
    (void)abv;(void)abk;(void)abs;(void)aev;(void)aek;(void)aes;(void)aeic;(void)cancel;
    if (errId) *errId = 0;
    if (p >= 0 && p < 2) { g_allsSeqPlaying[p] = 0; g_allsSeqAimeId[p] = 0; }
    return 1;
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 7: Atomic Backup Saves (Zero Bytes Written to SDEZ!)
// ----------------------------------------------------------------------------
static void AmeAllsBuildRecordPath(int32_t idx, wchar_t* outPath, size_t cap) {
    wchar_t numW[16];
    AmeAllsFmtUintW(numW, 16, (uint32_t)idx, 1);
    AmeAllsCopyW(outPath, cap, g_allsSavesDirW);
    AmeAllsAppendW(outPath, cap, L"\\");
    AmeAllsAppendW(outPath, cap, g_allsBackupGameIdW);
    AmeAllsAppendW(outPath, cap, L"_rec");
    AmeAllsAppendW(outPath, cap, numW);
    AmeAllsAppendW(outPath, cap, L".bin");
}

// One per accepted Backup_saveRecord / Backup_saveAllRecords call. AMDaemon.NET keeps only the
// returned pointer and polls it (there is no release call), so a request lives for the session:
// addresses are never reused and no request's result can overwrite another's.
struct AmeBackupRequest {
    AmeAllsRequestState st;        // first member: the handle the game polls is &st
    LONG                remaining; // queued jobs not finished yet   (guarded by g_allsBackupIoCs)
    LONG                failed;    // a job or allocation failed      (guarded by g_allsBackupIoCs)
    AmeBackupRequest*   next;      // session list, released when the kernel unloads
    int32_t             commitStart, commitEnd; // records this request saves, snapshotted at commit
    LONG                commitGen;              // setup generation the indices belong to
    AmeBackupRequest*   commitNext;             // FIFO of requests not committed yet
};

static AmeBackupRequest* g_allsBackupRequests = nullptr;
// Requests accepted by Backup_saveRecord / Backup_saveAllRecords and not yet snapshotted.
// AMDaemon.NET copies a record's managed data into its buffer (Backup.Record.SyncToBuffer) in
// Core.PreExecute, i.e. after SaveRecord(i) has returned and right before the native Core_execute.
// A snapshot taken inside Backup_saveRecord therefore held the previous contents: a fresh backup's
// clear() defaults never reached disk. Snapshots are taken in Core_execute, as stock amdaemon does.
static AmeBackupRequest* g_allsBackupCommitHead = nullptr;
static AmeBackupRequest* g_allsBackupCommitTail = nullptr;
static volatile LONG     g_allsBackupUncommitted = 0;

static AmeBackupRequest* AmeAllsNewBackupRequestLocked() {
    auto* req = (AmeBackupRequest*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(AmeBackupRequest));
    if (!req) return nullptr;
    req->st.isSent = 1;
    req->next = g_allsBackupRequests;
    g_allsBackupRequests = req;
    return req;
}

// Final result first, then isDone with release ordering: a poller that sees isDone=1 reads the final isSucceeded.
static void AmeAllsCompleteBackupRequestLocked(AmeBackupRequest* req) {
    req->st.isSucceeded = req->failed ? 0 : 1;
    __atomic_store_n(&req->st.isDone, (uint8_t)1, __ATOMIC_RELEASE);
}

// Kernel unload: finished requests are unreachable from then on; unfinished ones still belong to queued jobs.
static void AmeAllsReleaseBackupRequests() {
    if (g_allsInitialized != 2) return;
    EnterCriticalSection(&g_allsBackupIoCs);
    AmeBackupRequest** link = &g_allsBackupRequests;
    while (*link) {
        AmeBackupRequest* req = *link;
        if (req->st.isDone) { *link = req->next; HeapFree(GetProcessHeap(), 0, req); }
        else link = &req->next;
    }
    LeaveCriticalSection(&g_allsBackupIoCs);
}

struct AmeBackupJob {
    AmeBackupJob* next;
    int32_t       idx;
    LONG          setupGen;
    AmeBackupRequest* req;
    wchar_t       finalPath[560];
    wchar_t       tmpPath[560];
    size_t        size;
    uint8_t       data[1];
};

static AmeBackupJob* g_allsBackupHead   = nullptr;
static AmeBackupJob* g_allsBackupTail   = nullptr;
static HANDLE        g_allsBackupWakeEv = nullptr;
static HANDLE        g_allsBackupWorker = nullptr;

static bool AmeAllsExecuteBackupJobDisk(const AmeBackupJob* job) {
    AmeAllsMkdirRecursiveW(g_allsSavesDirW);
    HANDLE hf = CreateFileW(job->tmpPath, GENERIC_WRITE, FILE_SHARE_READ, nullptr,
                            CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (hf == (HANDLE)(intptr_t)-1) return false;
    DWORD wr = 0;
    bool ok = (WriteFile(hf, job->data, (DWORD)job->size, &wr, nullptr) != FALSE) && (wr == (DWORD)job->size);
    if (ok) ok = (FlushFileBuffers(hf) != FALSE);
    if (!CloseHandle(hf)) ok = false;
    if (ok) {
        ok = (MoveFileExW(job->tmpPath, job->finalPath, MOVEFILE_REPLACE_EXISTING_VAL) != FALSE);
    }
    if (!ok) {
        DeleteFileW(job->tmpPath);
    }
    return ok;
}

static void AmeAllsFinishBackupJobState(const AmeBackupJob* job, bool ok) {
    EnterCriticalSection(&g_allsBackupIoCs);
    if (job->setupGen == g_allsBackupSetupGen && job->idx >= 0 && job->idx < g_allsBackupCount) {
        g_allsBackupStatus[job->idx] = ok ? 0 : 2; // NEVER lie Valid(0) on disk write failure!
    }
    if (!ok) job->req->failed = 1;
    if (--job->req->remaining == 0) AmeAllsCompleteBackupRequestLocked(job->req);
    __sync_sub_and_fetch(&g_allsBackupPending, 1);
    LeaveCriticalSection(&g_allsBackupIoCs);
}

static DWORD WINAPI AmeAllsBackupQueueWorker(void* param) {
    (void)param;
    for (;;) {
        AmeBackupJob* job = nullptr;
        EnterCriticalSection(&g_allsBackupIoCs);
        if (g_allsBackupHead) {
            job = g_allsBackupHead;
            g_allsBackupHead = job->next;
            if (!g_allsBackupHead) g_allsBackupTail = nullptr;
        }
        LeaveCriticalSection(&g_allsBackupIoCs);

        if (!job) {
            if (g_allsBackupWakeEv) WaitForSingleObjectEx(g_allsBackupWakeEv, 250, FALSE);
            else Sleep(10);
            continue;
        }

        bool ok = AmeAllsExecuteBackupJobDisk(job);
        AmeAllsFinishBackupJobState(job, ok);
        HeapFree(GetProcessHeap(), 0, job);
    }
    return 0;
}

static void AmeAllsEnsureBackupWorkerLocked() {
    if (!g_allsBackupWakeEv) {
        g_allsBackupWakeEv = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    }
    if (!g_allsBackupWorker) {
        g_allsBackupWorker = CreateThread(nullptr, 0, &AmeAllsBackupQueueWorker, nullptr, 0, nullptr);
    }
}

static AmeBackupJob* AmeAllsAllocBackupJobLocked(int32_t idx, AmeBackupRequest* req) {
    if (idx < 0 || idx >= g_allsBackupCount) return nullptr;
    const auto& r = g_allsBackupRecs[idx];
    if (!r.address || r.size == 0) return nullptr;

    auto* job = (AmeBackupJob*)HeapAlloc(GetProcessHeap(), 0, sizeof(AmeBackupJob) + r.size);
    if (!job) return nullptr;
    job->next     = nullptr;
    job->idx      = idx;
    job->setupGen = g_allsBackupSetupGen;
    job->req      = req;
    job->size     = r.size;
    AmeAllsBuildRecordPath(idx, job->finalPath, 559);

    wchar_t seqW[24];
    AmeAllsFmtUintW(seqW, 24, (uint32_t)__sync_add_and_fetch(&g_allsBackupSeq, 1), 1);
    AmeAllsCopyW(job->tmpPath, 559, job->finalPath);
    AmeAllsAppendW(job->tmpPath, 559, L".");
    AmeAllsAppendW(job->tmpPath, 559, seqW);
    AmeAllsAppendW(job->tmpPath, 559, L".tmp");
    memcpy(job->data, r.address, r.size);
    return job;
}

static void AmeAllsDrainBackupQueue() {
    while (g_allsBackupPending > 0) Sleep(1);
}

// Accept a save: the request is pending (isSent=1, isDone=0) until the next Core_execute commits it.
static void* AmeAllsSaveRange(int32_t startIdx, int32_t endIdx) {
    AmeAllsInit();
    if (startIdx < 0 || endIdx <= startIdx || endIdx > g_allsBackupCount) {
        return &g_allsReqFail;
    }
    EnterCriticalSection(&g_allsBackupIoCs);
    AmeBackupRequest* req = AmeAllsNewBackupRequestLocked();
    if (req) {
        req->commitStart = startIdx;
        req->commitEnd   = endIdx;
        req->commitGen   = g_allsBackupSetupGen;
        if (g_allsBackupCommitTail) g_allsBackupCommitTail->commitNext = req;
        else g_allsBackupCommitHead = req;
        g_allsBackupCommitTail = req;
        __sync_add_and_fetch(&g_allsBackupUncommitted, 1);
    }
    LeaveCriticalSection(&g_allsBackupIoCs);
    return req ? (void*)&req->st : (void*)&g_allsReqFail;
}

// Snapshot the request's records now and write them (sync) or hand them to the worker (async).
static void AmeAllsWriteBackupRequest(AmeBackupRequest* req, bool forceSync) {
    int32_t startIdx = req->commitStart, endIdx = req->commitEnd;
    EnterCriticalSection(&g_allsBackupIoCs);
    // Backup_setupRecords ran again in between: those indices may name other buffers now.
    bool stale = req->commitGen != g_allsBackupSetupGen || endIdx > g_allsBackupCount;
    if (stale) { req->failed = 1; AmeAllsCompleteBackupRequestLocked(req); }
    LeaveCriticalSection(&g_allsBackupIoCs);
    if (stale) return;

    if (!g_allsBackupAsync || forceSync) {
        // Honor Backup_setAsync(0): drain prior async writes first so FIFO ordering is strictly preserved!
        AmeAllsDrainBackupQueue();
        for (int32_t i = startIdx; i < endIdx; i++) {
            EnterCriticalSection(&g_allsBackupIoCs);
            AmeBackupJob* job = AmeAllsAllocBackupJobLocked(i, req);
            if (!job) req->failed = 1;
            LeaveCriticalSection(&g_allsBackupIoCs);
            if (!job) continue;
            bool ok = AmeAllsExecuteBackupJobDisk(job);
            EnterCriticalSection(&g_allsBackupIoCs);
            if (job->setupGen == g_allsBackupSetupGen && job->idx >= 0 && job->idx < g_allsBackupCount) {
                g_allsBackupStatus[job->idx] = ok ? 0 : 2;
            }
            if (!ok) req->failed = 1;
            LeaveCriticalSection(&g_allsBackupIoCs);
            HeapFree(GetProcessHeap(), 0, job);
        }
        EnterCriticalSection(&g_allsBackupIoCs);
        AmeAllsCompleteBackupRequestLocked(req);
        LeaveCriticalSection(&g_allsBackupIoCs);
        return;
    }

    EnterCriticalSection(&g_allsBackupIoCs);
    for (int32_t i = startIdx; i < endIdx; i++) {
        AmeBackupJob* job = AmeAllsAllocBackupJobLocked(i, req);
        if (!job) { req->failed = 1; continue; }
        if (g_allsBackupTail) g_allsBackupTail->next = job;
        else g_allsBackupHead = job;
        g_allsBackupTail = job;
        req->remaining++;
        __sync_add_and_fetch(&g_allsBackupPending, 1);
    }
    if (req->remaining == 0) {
        AmeAllsCompleteBackupRequestLocked(req); // nothing could be queued: final (failed) right now
    } else {
        AmeAllsEnsureBackupWorkerLocked();
        if (g_allsBackupWakeEv) SetEvent(g_allsBackupWakeEv);
    }
    LeaveCriticalSection(&g_allsBackupIoCs);
}

// Commit every accepted save in FIFO order. Runs in Core_execute (after AMDaemon.NET's PreExecute
// has synced the requested records into their buffers) and in Backup_executeSave (forceSync).
// Returns false when a committed request failed (only meaningful with forceSync).
static bool AmeAllsCommitBackupSaves(bool forceSync) {
    if (!g_allsBackupCommitHead) return true; // racy peek is fine: a request queued now commits next frame
    EnterCriticalSection(&g_allsBackupIoCs);
    AmeBackupRequest* req = g_allsBackupCommitHead;
    g_allsBackupCommitHead = g_allsBackupCommitTail = nullptr;
    LeaveCriticalSection(&g_allsBackupIoCs);
    bool ok = true;
    while (req) {
        AmeBackupRequest* nextReq = req->commitNext;
        req->commitNext = nullptr;
        AmeAllsWriteBackupRequest(req, forceSync);
        if (forceSync && (!req->st.isDone || !req->st.isSucceeded)) ok = false;
        __sync_sub_and_fetch(&g_allsBackupUncommitted, 1);
        req = nextReq;
    }
    return ok;
}

extern "C" int32_t  WINAPI Backup_getMaxRecordCount() { return AME_BACKUP_MAX_RECORDS; }
extern "C" int32_t  WINAPI Backup_getRecordCount() { return g_allsBackupCount; }
extern "C" int32_t  WINAPI Backup_getRecordStatus(int32_t idx) {
    return (idx >= 0 && idx < g_allsBackupCount) ? g_allsBackupStatus[idx] : -1;
}
extern "C" uint8_t  WINAPI Backup_isAsync() { return g_allsBackupAsync; }
extern "C" void     WINAPI Backup_setAsync(uint8_t async) { g_allsBackupAsync = async ? 1 : 0; }
extern "C" uint8_t  WINAPI Backup_isBusy() { return (g_allsBackupPending > 0 || g_allsBackupUncommitted > 0) ? 1 : 0; }
extern "C" uint8_t  WINAPI Backup_isSetupSucceeded() { return g_allsBackupSetupOk; }
extern "C" void*    WINAPI Backup_setupRecords(const AmeAllsBackupRecord* recs, int32_t count, const wchar_t* gameId) {
    AmeAllsInit();
    EnterCriticalSection(&g_allsBackupIoCs);
    __sync_add_and_fetch(&g_allsBackupSetupGen, 1);
    if (gameId && gameId[0]) AmeAllsCopyW(g_allsBackupGameIdW, 31, gameId);
    if (count < 0) count = 0;
    if (count > AME_BACKUP_MAX_RECORDS) count = AME_BACKUP_MAX_RECORDS;
    g_allsBackupCount = count;
    for (int32_t i = 0; i < count; i++) {
        g_allsBackupRecs[i] = recs[i];
        g_allsBackupStatus[i] = 0; // Valid
        if (recs[i].address && recs[i].size > 0) {
            wchar_t path[560];
            AmeAllsBuildRecordPath(i, path, 559);
            HANDLE hf = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
            bool loaded = false;
            if (hf != (HANDLE)(intptr_t)-1) {
                LARGE_INTEGER fsz = {};
                if (GetFileSizeEx(hf, &fsz) && (size_t)fsz.QuadPart == recs[i].size) {
                    DWORD rd = 0;
                    if (ReadFile(hf, recs[i].address, (DWORD)recs[i].size, &rd, nullptr) && rd == (DWORD)recs[i].size) {
                        loaded = true;
                    }
                }
                CloseHandle(hf);
            }
            if (!loaded) {
                memset(recs[i].address, 0, recs[i].size);
                g_allsBackupStatus[i] = 2; // BrokenData -> triggers clean game default initialization!
            }
        }
    }
    g_allsBackupSetupOk = 1;
    LeaveCriticalSection(&g_allsBackupIoCs);
    return &g_allsReqOk;
}
extern "C" void*    WINAPI Backup_saveRecord(int32_t idx) {
    return AmeAllsSaveRange(idx, idx + 1);
}
extern "C" void*    WINAPI Backup_saveAllRecords() {
    return AmeAllsSaveRange(0, g_allsBackupCount);
}
// AMDaemon.NET's Backup.ExecuteSave(): PreExecute sync, this, PostExecute. The blocking form of the
// commit Core_execute does every frame: every accepted save is on disk when it returns.
extern "C" uint8_t  WINAPI Backup_executeSave() {
    AmeAllsInit();
    bool ok = AmeAllsCommitBackupSaves(true);
    AmeAllsDrainBackupQueue();
    return ok ? 1 : 0;
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 8: Hardware I/O Fused Directly with AME_PULSE!
// ----------------------------------------------------------------------------
static uint32_t AmeAllsMapSwitchToPulseMask(void* unit, const wchar_t* idValue) {
    if (!idValue || !idValue[0]) return 0u;
    int kind = unit ? ((AmeAllsInputUnitHandle*)unit)->kind : 0;

    if (AmeAllsEqNoCaseW(idValue, L"test"))    return AME_BTN_TEST;
    if (AmeAllsEqNoCaseW(idValue, L"service")) return AME_BTN_SERVICE;
    if (AmeAllsEqNoCaseW(idValue, L"coin"))    return AME_BTN_COIN;
    if (kind == 1 && !g_ameCfg.dualSide) return 0u; // nobody holds player 2's controller

    if (AmeAllsEqNoCaseW(idValue, L"select"))    return AME_BTN_SELECT;
    if (AmeAllsEqNoCaseW(idValue, L"button_01")) return AME_BTN_1;
    if (AmeAllsEqNoCaseW(idValue, L"button_02")) return AME_BTN_2;
    if (AmeAllsEqNoCaseW(idValue, L"button_03")) return AME_BTN_3;
    if (AmeAllsEqNoCaseW(idValue, L"button_04")) return AME_BTN_4;
    if (AmeAllsEqNoCaseW(idValue, L"button_05")) return AME_BTN_5;
    if (AmeAllsEqNoCaseW(idValue, L"button_06")) return AME_BTN_6;
    if (AmeAllsEqNoCaseW(idValue, L"button_07")) return AME_BTN_7;
    if (AmeAllsEqNoCaseW(idValue, L"button_08")) return AME_BTN_8;
    return 0u;
}

extern "C" int32_t  WINAPI Input_getPlayerCount() { return 2; }
extern "C" void*    WINAPI Input_getSystem() { return &g_allsInSys; }
extern "C" void*    WINAPI Input_getPlayer(int32_t idx) { return (idx == 1) ? &g_allsInP1 : &g_allsInP0; }

// The level a switch reports is the IO board's raw bit, as stock amdaemon passes it through
// (config_common.json: plain "usb_switch" entries, no inversion). On a maimai cabinet the eight ring
// buttons of each player are active-low: raw 1 = released. The game inverts them itself
// (DB.JvsButtonTableRecord.Invert = 1 for Button1..8 of 1P and 2P; 0 for Select/Test/Service), the
// same levels segatools' mai2 io4 reports. AME_PULSE masks mean "pressed", so they are converted here;
// reporting pressed = 1 made the game see all eight buttons held down, forever.
static bool AmeAllsSwitchActiveLow(const wchar_t* id) {
    if (!id) return false;
    static const wchar_t kPrefix[] = L"button_0";
    for (int i = 0; kPrefix[i]; i++) {
        wchar_t c = id[i];
        if (c >= L'A' && c <= L'Z') c = (wchar_t)(c - L'A' + L'a');
        if (c != kPrefix[i]) return false;
    }
    return id[8] >= L'1' && id[8] <= L'8' && id[9] == 0;
}
static bool AmeAllsSwitchLevel(void* unit, const wchar_t* id, uint32_t btnMask) {
    uint32_t mask = AmeAllsMapSwitchToPulseMask(unit, id);
    bool pressed = mask && (btnMask & mask);
    return AmeAllsSwitchActiveLow(id) ? !pressed : pressed;
}

// One player: g_allsCurrBtnMask[1] is never sampled, and the 2P unit keeps reading the 1P levels
// for TEST/SERVICE/COIN exactly as before two players existed (its own buttons stay unmapped).
static int AmeAllsUnitPlayer(void* unit) {
    return g_ameCfg.dualSide && unit && ((AmeAllsInputUnitHandle*)unit)->kind == 1 ? 1 : 0;
}

extern "C" uint8_t  WINAPI InputUnit_exists(void* unit, const wchar_t* id) {
    return (AmeAllsMapSwitchToPulseMask(unit, id) != 0u) ? 1 : 0;
}
extern "C" int64_t  WINAPI InputUnit_getValue(void* unit, const wchar_t* id) {
    return AmeAllsSwitchLevel(unit, id, g_allsCurrBtnMask[AmeAllsUnitPlayer(unit)]) ? 1 : 0;
}
extern "C" int64_t  WINAPI InputUnit_getDirectValue(void* unit, const wchar_t* id) {
    return InputUnit_getValue(unit, id);
}
extern "C" int64_t  WINAPI InputUnit_getDelta(void* unit, const wchar_t* id) {
    int64_t c = AmeAllsSwitchLevel(unit, id, g_allsCurrBtnMask[AmeAllsUnitPlayer(unit)]) ? 1 : 0;
    int64_t p = AmeAllsSwitchLevel(unit, id, g_allsPrevBtnMask[AmeAllsUnitPlayer(unit)]) ? 1 : 0;
    return c - p;
}
extern "C" int64_t  WINAPI InputUnit_getMinValue(void* unit, const wchar_t* id) { (void)unit; (void)id; return 0; }
extern "C" int64_t  WINAPI InputUnit_getMaxValue(void* unit, const wchar_t* id) { (void)unit; (void)id; return 1; }
extern "C" int32_t  WINAPI InputUnit_getSwitchFlipDelta(void* unit, const wchar_t* id, uint8_t toOn) {
    bool c = AmeAllsSwitchLevel(unit, id, g_allsCurrBtnMask[AmeAllsUnitPlayer(unit)]);
    bool p = AmeAllsSwitchLevel(unit, id, g_allsPrevBtnMask[AmeAllsUnitPlayer(unit)]);
    if (toOn) return (c && !p) ? 1 : 0;
    return (!c && p) ? 1 : 0;
}

extern "C" uint8_t  WINAPI SwitchInput_isOn(void* unit, const wchar_t* id) {
    return InputUnit_getValue(unit, id) ? 1 : 0;
}
extern "C" uint8_t  WINAPI SwitchInput_isOnNow(void* unit, const wchar_t* id) {
    return InputUnit_getSwitchFlipDelta(unit, id, 1) ? 1 : 0;
}
extern "C" uint8_t  WINAPI SwitchInput_isOffNow(void* unit, const wchar_t* id) {
    return InputUnit_getSwitchFlipDelta(unit, id, 0) ? 1 : 0;
}
extern "C" uint8_t  WINAPI SwitchInput_isFlipNow(void* unit, const wchar_t* id) {
    return (SwitchInput_isOnNow(unit, id) || SwitchInput_isOffNow(unit, id)) ? 1 : 0;
}
extern "C" uint8_t  WINAPI SwitchInput_hasOnNow(void* unit, const wchar_t* id) { return SwitchInput_isOnNow(unit, id); }
extern "C" uint8_t  WINAPI SwitchInput_hasOffNow(void* unit, const wchar_t* id) { return SwitchInput_isOffNow(unit, id); }
extern "C" uint8_t  WINAPI SwitchInput_hasFlipNow(void* unit, const wchar_t* id) { return SwitchInput_isFlipNow(unit, id); }
extern "C" int32_t  WINAPI SwitchInput_getFlipDelta(void* unit, const wchar_t* id, uint8_t toOn) {
    return InputUnit_getSwitchFlipDelta(unit, id, toOn);
}

extern "C" int32_t  WINAPI Output_getPlayerCount() { return 2; }
extern "C" void*    WINAPI Output_getSystem() { return &g_allsOutSys; }
extern "C" void*    WINAPI Output_getPlayer(int32_t idx) { return (idx == 1) ? &g_allsOutP1 : &g_allsOutP0; }
extern "C" uint8_t  WINAPI OutputUnit_exists(void* u, const wchar_t* id) { (void)u; return (id && id[0]) ? 1 : 0; }
extern "C" int64_t  WINAPI OutputUnit_getCurrentValue(void* u, const wchar_t* id) { (void)u; (void)id; return 0; }
extern "C" int64_t  WINAPI OutputUnit_getMinValue(void* u, const wchar_t* id) { (void)u; (void)id; return 0; }
extern "C" int64_t  WINAPI OutputUnit_getMaxValue(void* u, const wchar_t* id) { (void)u; (void)id; return 1; }
extern "C" void     WINAPI OutputUnit_setValue(void* u, const wchar_t* id, int64_t v, uint8_t force) { (void)u; (void)id; (void)v; (void)force; }

extern "C" uint8_t  WINAPI SwitchOutput_isCurrentOn(void* u, const wchar_t* id, int32_t bit) { (void)u; (void)id; (void)bit; return 0; }
extern "C" void     WINAPI SwitchOutput_reset(void* u, const wchar_t* id, int32_t bit, uint8_t force) { (void)u; (void)id; (void)bit; (void)force; }
extern "C" void     WINAPI SwitchOutput_set(void* u, const wchar_t* id, int32_t bit, uint8_t on, uint8_t force) { (void)u; (void)id; (void)bit; (void)on; (void)force; }

// UsbIO / Jvs / BoardIO fused with AME_PULSE
extern "C" uint8_t  WINAPI UsbIO_isAvailable() { return 1; }
extern "C" int32_t  WINAPI UsbIO_getNodeCount() { return 1; }
extern "C" void*    WINAPI UsbIO_getNode(int32_t idx) { (void)idx; return &g_allsDummyHandle; }
extern "C" void*    WINAPI UsbIONode_getAnalogInput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getGeneralOutput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getPwmOutput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getRotaryInput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getSwitchInput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getUniqueInput(void* n) { return n; }
extern "C" void*    WINAPI UsbIONode_getUniqueOutput(void* n) { return n; }
extern "C" int32_t  WINAPI UsbIOSwitchInput_getPlayerCount(void* i) { (void)i; return 2; }
extern "C" int32_t  WINAPI UsbIOSwitchInput_MaxPlayerBitCount_get() { return 16; }
extern "C" uint64_t WINAPI UsbIOSwitchInput_getPlayerBits(void* i, int32_t p) { (void)i; return (p == 0 || p == 1) ? (uint64_t)(g_allsCurrBtnMask[p] & 0xFFFFu) : 0ULL; }
extern "C" uint8_t  WINAPI UsbIOSwitchInput_isPlayerOn(void* i, int32_t p, int32_t b) { (void)i; return ((p == 0 || p == 1) && b >= 0 && b < 16 && ((g_allsCurrBtnMask[p] >> b) & 1u)) ? 1 : 0; }
extern "C" uint8_t  WINAPI UsbIOSwitchInput_getPlayerFlipCount(void* i, int32_t p, int32_t b, uint8_t toOn) {
    (void)i;
    if (p < 0 || p > 1 || b < 0 || b >= 16) return 0;
    bool c = ((g_allsCurrBtnMask[p] >> b) & 1u) != 0, pr = ((g_allsPrevBtnMask[p] >> b) & 1u) != 0;
    return toOn ? ((c && !pr) ? 1 : 0) : ((!c && pr) ? 1 : 0);
}
extern "C" uint8_t  WINAPI UsbIOSwitchInput_isTestOn(void* i) { (void)i; return (g_allsCurrBtnMask[0] & AME_BTN_TEST) ? 1 : 0; }
extern "C" uint8_t  WINAPI UsbIOSwitchInput_isTiltOn(void* i) { (void)i; return 0; }
extern "C" uint8_t  WINAPI UsbIOSwitchInput_getTestFlipCount(void* i, uint8_t toOn) { return UsbIOSwitchInput_getPlayerFlipCount(i, 0, 9, toOn); }
extern "C" uint8_t  WINAPI UsbIOSwitchInput_getTiltFlipCount(void* i, uint8_t toOn) { (void)i; (void)toOn; return 0; }
extern "C" uint64_t WINAPI UsbIOGeneralOutput_getCurrentBits(void* o) { (void)o; return g_allsGeneralOutBits; }
extern "C" int32_t  WINAPI UsbIOGeneralOutput_MaxBitCount_get() { return 64; }
extern "C" void*    WINAPI UsbIOGeneralOutput_resetBits(void* o, uint8_t f) { (void)o; (void)f; g_allsGeneralOutBits = 0; return &g_allsReqOk; }
extern "C" void*    WINAPI UsbIOGeneralOutput_setBit(void* o, int32_t b, uint8_t on, uint8_t f) {
    (void)o; (void)f;
    if (b >= 0 && b < 64) { if (on) g_allsGeneralOutBits |= (1ULL << b); else g_allsGeneralOutBits &= ~(1ULL << b); }
    return &g_allsReqOk;
}
extern "C" void*    WINAPI UsbIOGeneralOutput_setBits(void* o, uint64_t bits, uint8_t f) { (void)o; (void)f; g_allsGeneralOutBits = bits; return &g_allsReqOk; }
extern "C" int32_t  WINAPI UsbIOPwmOutput_getSlotCount(void* o) { (void)o; return 32; }
extern "C" uint8_t  WINAPI UsbIOPwmOutput_getCurrentDuty(void* o, int32_t slot) { (void)o; return (slot >= 0 && slot < 64) ? g_allsPwmDuties[slot] : 0; }
extern "C" int32_t  WINAPI UsbIOPwmOutput_getCurrentDuties(void* o, uint8_t* dst, int32_t sz) {
    (void)o; int n = sz < 32 ? sz : 32; if (dst && n > 0) memcpy(dst, g_allsPwmDuties, (size_t)n); return n;
}
extern "C" void*    WINAPI UsbIOPwmOutput_resetDuties(void* o, uint8_t f) { (void)o; (void)f; memset(g_allsPwmDuties, 0, sizeof(g_allsPwmDuties)); return &g_allsReqOk; }
extern "C" void*    WINAPI UsbIOPwmOutput_setDuty(void* o, int32_t slot, uint8_t duty, uint8_t f) {
    (void)o; (void)f; if (slot >= 0 && slot < 64) g_allsPwmDuties[slot] = duty; return &g_allsReqOk;
}
extern "C" void*    WINAPI UsbIOPwmOutput_setDuties(void* o, const uint8_t* duties, int32_t cnt, uint8_t f) {
    (void)o; (void)f; int n = cnt < 64 ? cnt : 64; if (duties && n > 0) memcpy(g_allsPwmDuties, duties, (size_t)n); return &g_allsReqOk;
}
extern "C" int32_t  WINAPI BoardIO_BoardLedCount_get() { return 8; }
extern "C" int32_t  WINAPI BoardIO_DipSwitchCount_get() { return 8; }
extern "C" int32_t  WINAPI BoardIO_PushSwitchCount_get() { return 2; }
extern "C" uint16_t WINAPI BoardIO_getCurrentLedStateBits() { return g_allsBoardLedBits; }
extern "C" uint8_t  WINAPI BoardIO_isCurrentLedStateOn(int32_t idx) { return (idx >= 0 && idx < 16 && ((g_allsBoardLedBits >> idx) & 1u)) ? 1 : 0; }
extern "C" void     WINAPI BoardIO_setLedState(int32_t idx, uint8_t on, uint8_t f) {
    (void)f; if (idx >= 0 && idx < 16) { if (on) g_allsBoardLedBits |= (uint16_t)(1u << idx); else g_allsBoardLedBits &= (uint16_t)~(1u << idx); }
}

// ----------------------------------------------------------------------------
// SUBSYSTEM 9: Network, Error, NetDelivery (Clean Healthy ALLS State)
// ----------------------------------------------------------------------------
extern "C" uint8_t  WINAPI Network_isAvailable() { return 1; }
extern "C" uint8_t  WINAPI Network_isLanAvailable() { return 1; }
extern "C" uint8_t  WINAPI Network_isLocationLanAvailable() { return 1; }
extern "C" uint8_t  WINAPI Network_isWanAvailable() { return 1; }
extern "C" uint8_t  WINAPI Network_canStartTest() { return 1; }
extern "C" uint8_t  WINAPI Network_startTest() { return 1; }
extern "C" void*    WINAPI Network_getProperty() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI Network_getPowerOnTestInfo() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI Network_getTestInfo() { return &g_allsDummyHandle; }

extern "C" uint8_t  WINAPI NetworkProperty_valid(void* p) { (void)p; return 1; }
extern "C" uint8_t  WINAPI NetworkProperty_isDhcpEnabled(void* p) { (void)p; return 1; }
extern "C" const wchar_t* WINAPI NetworkProperty_getAddress(void* p) { (void)p; return L"127.0.0.1"; }
extern "C" const wchar_t* WINAPI NetworkProperty_getSubnetMask(void* p) { (void)p; return L"255.255.255.0"; }
extern "C" const wchar_t* WINAPI NetworkProperty_getGateway(void* p) { (void)p; return L"127.0.0.1"; }
extern "C" const wchar_t* WINAPI NetworkProperty_getPrimaryDns(void* p) { (void)p; return L"127.0.0.1"; }
extern "C" const wchar_t* WINAPI NetworkProperty_getSecondaryDns(void* p) { (void)p; return L"0.0.0.0"; }

extern "C" int32_t  WINAPI NetworkTestInfo_getAvailableItemCount(void* i) { (void)i; return 7; }
extern "C" int32_t  WINAPI NetworkTestInfo_getAvailableItem(void* i, int32_t idx) { (void)i; return idx; }
extern "C" uint8_t  WINAPI NetworkTestInfo_isAvailableItem(void* i, int32_t item) { (void)i; return (item >= 0 && item <= 6) ? 1 : 0; }
extern "C" int32_t  WINAPI NetworkTestInfo_getState(void* i, int32_t item) { (void)i; (void)item; return 2; /* Done */ }
extern "C" int32_t  WINAPI NetworkTestInfo_getResult(void* i, int32_t item) { (void)i; (void)item; return 2; /* Good */ }
extern "C" uint8_t  WINAPI NetworkTestInfo_isBusy(void* i, int32_t item) { (void)i; (void)item; return 0; }
extern "C" uint8_t  WINAPI NetworkTestInfo_isDone(void* i, int32_t item) { (void)i; (void)item; return 1; }
extern "C" uint8_t  WINAPI NetworkTestInfo_isCompleted(void* i) { (void)i; return 1; }
extern "C" uint8_t  WINAPI NetworkTestInfo_isRunning(void* i) { (void)i; return 0; }
extern "C" int32_t  WINAPI NetworkTestInfo_getHops(void* i) { (void)i; return 2; }
extern "C" void*    WINAPI NetworkTestInfo_getErrorInfo(void* i) { (void)i; return &g_allsDummyHandle; }
extern "C" const wchar_t* WINAPI NetworkTestInfo_getBusyStatusText(uint8_t blink) { (void)blink; return L"CHECKING"; }
extern "C" const wchar_t* WINAPI NetworkTestInfo_getStatusText(void* i, int32_t item, uint8_t blink) { (void)i; (void)item; (void)blink; return L"GOOD"; }

extern "C" uint8_t  WINAPI Error_canReset() { return 1; }
extern "C" uint8_t  WINAPI Error_clearLog() { return 1; }
extern "C" void*    WINAPI Error_getInfo() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI Error_getLog() { return &g_allsDummyHandle; }
extern "C" uint8_t  WINAPI Error_reset() { return 1; }
extern "C" uint8_t  WINAPI Error_set(int32_t n, int32_t sn) { (void)n; (void)sn; return 1; }
extern "C" uint8_t  WINAPI ErrorInfo_isOccurred(void* i) { (void)i; return 0; }
extern "C" int32_t  WINAPI ErrorInfo_getNumber(void* i) { (void)i; return 0; }
extern "C" int32_t  WINAPI ErrorInfo_getSubNumber(void* i) { (void)i; return 0; }
extern "C" int32_t  WINAPI ErrorInfo_getResetType(void* i) { (void)i; return 0; }
extern "C" uint64_t WINAPI ErrorInfo_getTime(void* i) { (void)i; return g_allsBootTimeUs; }
extern "C" const wchar_t* WINAPI ErrorInfo_getMessage(void* i) { (void)i; return L""; }
extern "C" const wchar_t* WINAPI ErrorInfo_makeNumberString(void* i) { (void)i; return L"0000"; }
extern "C" const wchar_t* WINAPI ErrorInfo_toString(void* i) { (void)i; return L""; }

extern "C" uint8_t  WINAPI NetDelivery_isAvailable() { return 1; }
extern "C" uint8_t  WINAPI NetDelivery_existsApp() { return 0; }
extern "C" uint8_t  WINAPI NetDelivery_existsOption() { return 0; }
extern "C" uint8_t  WINAPI NetDelivery_isExitNeeded() { return 0; }
extern "C" void*    WINAPI NetDelivery_getAppImageInfo() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI NetDelivery_getAppTimeInfo() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI NetDelivery_getOptionImageInfo() { return &g_allsDummyHandle; }
extern "C" void*    WINAPI NetDelivery_getOptionTimeInfo() { return &g_allsDummyHandle; }

// Include auto-verified complete 669/669 ABI tail for remaining peripheral/payment/CAN/audit APIs
#include "ame_alls_complete.h"
