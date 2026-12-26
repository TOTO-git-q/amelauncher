#pragma once

// ============================================================================
// AME-ZERO v7.0 — Native Zero-CRT Unified ame.json Parser
// ============================================================================
// Single Source of Truth: reads config/ame.json directly inside ame_kernel.dll!
// Eliminates ephemeral ame_exo.ini and ame_pulse.map forever.
// ============================================================================

#include "ame_win32.h"
#include "ame_pulse.h"

extern "C" void* __cdecl memset(void* dst, int val, size_t count);
extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count);

// ame.json has two more readers, runtime/AmeRuntimeConfig.cs and launcher/LauncherConfig.cs. The kernel takes only
// what it acts on; tests/ConfigContractChecks.py fails when a key read here is unknown there or has another default.
struct AmeUnifiedConfig {
    bool     loaded;

    // Paths
    wchar_t  rootDir[520];        // AME_ROOT_DIR (AmeLauncher folder)
    wchar_t  configPath[520];     // AME_CONFIG_PATH (config/ame.json)
    wchar_t  cartridgePath[520];  // SDEZ Package dir (or exe dir)

    // Network & ALL.Net / AimeDB
    bool     offlineMode;         // network.mode == "offline"
    char     serverHost[160];     // network.server (e.g. "play.mumur.net")
    char     aimeDbHost[160];     // network.aimeDb host (e.g. "aime.mumur.net")
    uint16_t aimeDbPort;          // network.aimeDb port (default 22345)
    bool     useHttps;            // network.useHttps
    char     keychip[32];         // network.keychip (e.g. "A63E-01E88888888")
    char     platformId[32];      // network.platformId (e.g. "ACA2-99A00000206")
    int32_t  regionCode;          // network.regionCode (1 = Japan)

    // Aime
    char     activeCard[32];      // aime.activeCard (20-digit access code)
    char     secondCard[32];      // aime.secondCard: the card player 2's card key swipes with display.dualSide; empty = none

    // Gameplay
    int32_t  lockCredits;         // gameplay.lockCredits (default 22, Freedom-mode safe)
    bool     freePlay;            // gameplay.freePlay (default false)

    // Display / Exoskeleton
    char     pacer[32];           // singularity / waitable / scanline / native
    bool     singularityTearing;
    bool     singularityQueueAhead;
    bool     rotateFlip180;
    bool     rtBoost;
    bool     dualSide;            // display.dualSide: two players, who may part on the song select page
    int32_t  monitorIndex;        // display.monitorIndex: 1-based screen index for player 1 (0 = unmanaged/offscreen)
    wchar_t  targetDisplay[32];
    wchar_t  secondDisplay[32];   // display.secondDisplay: player 2's screen ("", device name, "same", or "offscreen")
    int32_t  secondMonitorIndex;  // display.secondMonitorIndex: 1-based screen index for player 2 when secondDisplay is unset
    uint32_t selfHealOrient;
    uint32_t selfHealW;
    uint32_t selfHealH;
    uint32_t selfHealHz;

    // Audio
    char     audioMode[32];       // exclusive / raw_shared / off
    int32_t  audioBufferMs;

    // PULSE
    char     pulseSerialTouchPort[32];
    uint32_t pulseSerialTouchBaud;
    char     pulseSerialLedPort[32];
    uint32_t pulseSerialLedBaud;
    bool     pulsePolarTouch;
    bool     pulseKeyboardMatrix;
    uint32_t customRuleCount;
    AmeBitRule customRules[32];
};

static AmeUnifiedConfig g_ameCfg = {};
static HMODULE g_ameConfigSelfMod = nullptr;

// ----------------------------------------------------------------------------
// Tiny zero-CRT JSON scanner helpers (scoped section extraction)
// ----------------------------------------------------------------------------
static bool AmeJsonIsSpace(char c) {
    return c == ' ' || c == '\t' || c == '\r' || c == '\n';
}

static bool AmeJsonEqA(const char* a, size_t alen, const char* b) {
    size_t i = 0;
    while (i < alen && b[i]) {
        if (a[i] != b[i]) return false;
        i++;
    }
    return i == alen && b[i] == 0;
}

static bool AmeJsonEqNoCaseA(const char* a, const char* b) {
    if (!a || !b) return false;
    while (*a && *b) {
        char ca = *a++, cb = *b++;
        if (ca >= 'A' && ca <= 'Z') ca = (char)(ca + 32);
        if (cb >= 'A' && cb <= 'Z') cb = (char)(cb + 32);
        if (ca != cb) return false;
    }
    return *a == 0 && *b == 0;
}

static const char* AmeJsonSkipWs(const char* p, const char* end) {
    while (p < end && AmeJsonIsSpace(*p)) p++;
    return p;
}

static const char* AmeJsonSkipString(const char* p, const char* end) {
    if (p >= end || *p != '"') return p;
    p++;
    while (p < end) {
        if (*p == '\\' && p + 1 < end) { p += 2; continue; }
        if (*p == '"') return p + 1;
        p++;
    }
    return end;
}

static const char* AmeJsonSkipValue(const char* p, const char* end) {
    p = AmeJsonSkipWs(p, end);
    if (p >= end) return end;
    if (*p == '"') return AmeJsonSkipString(p, end);
    if (*p == '{' || *p == '[') {
        char open = *p, close = (open == '{') ? '}' : ']';
        int depth = 0;
        while (p < end) {
            if (*p == '"') { p = AmeJsonSkipString(p, end); continue; }
            if (*p == open) depth++;
            else if (*p == close) { depth--; if (depth == 0) return p + 1; }
            p++;
        }
        return end;
    }
    while (p < end && *p != ',' && *p != '}' && *p != ']' && !AmeJsonIsSpace(*p)) p++;
    return p;
}

// Find value slice [outVal, outValEnd) for key inside a JSON object slice [objStart, objEnd)
static bool AmeJsonFindKey(const char* objStart, const char* objEnd, const char* key,
                           const char** outVal, const char** outValEnd)
{
    const char* p = AmeJsonSkipWs(objStart, objEnd);
    if (p >= objEnd || *p != '{') return false;
    p++;
    while (p < objEnd) {
        p = AmeJsonSkipWs(p, objEnd);
        if (p >= objEnd || *p == '}') return false;
        if (*p == ',') { p++; continue; }
        if (*p != '"') return false;
        const char* ks = p + 1;
        const char* ke = AmeJsonSkipString(p, objEnd);
        if (ke <= ks || ke[-1] != '"') return false;
        size_t klen = (size_t)((ke - 1) - ks);
        p = AmeJsonSkipWs(ke, objEnd);
        if (p >= objEnd || *p != ':') return false;
        p = AmeJsonSkipWs(p + 1, objEnd);
        const char* vs = p;
        const char* ve = AmeJsonSkipValue(p, objEnd);
        if (AmeJsonEqA(ks, klen, key)) {
            if (outVal) *outVal = vs;
            if (outValEnd) *outValEnd = ve;
            return true;
        }
        p = ve;
    }
    return false;
}

static bool AmeJsonReadString(const char* objStart, const char* objEnd, const char* key, char* out, size_t outCap) {
    const char* vs = nullptr, *ve = nullptr;
    if (!AmeJsonFindKey(objStart, objEnd, key, &vs, &ve)) return false;
    if (!vs || vs >= ve || *vs != '"') return false;
    vs++;
    const char* strEnd = ve;
    if (strEnd > vs && strEnd[-1] == '"') strEnd--;
    size_t n = 0;
    while (vs < strEnd && n + 1 < outCap) {
        if (*vs == '\\' && vs + 1 < strEnd) {
            vs++;
            char esc = *vs++;
            if (esc == 'n') out[n++] = '\n';
            else if (esc == 'r') out[n++] = '\r';
            else if (esc == 't') out[n++] = '\t';
            else out[n++] = esc;
        } else {
            out[n++] = *vs++;
        }
    }
    out[n] = 0;
    return true;
}

static bool AmeJsonReadBool(const char* objStart, const char* objEnd, const char* key, bool* out) {
    const char* vs = nullptr, *ve = nullptr;
    if (!AmeJsonFindKey(objStart, objEnd, key, &vs, &ve)) return false;
    if (!vs || vs >= ve) return false;
    if (*vs == 't' || *vs == 'T' || *vs == '1') { *out = true; return true; }
    if (*vs == 'f' || *vs == 'F' || *vs == '0') { *out = false; return true; }
    return false;
}

static bool AmeJsonReadInt(const char* objStart, const char* objEnd, const char* key, int64_t* out) {
    const char* vs = nullptr, *ve = nullptr;
    if (!AmeJsonFindKey(objStart, objEnd, key, &vs, &ve)) return false;
    if (!vs || vs >= ve) return false;
    bool neg = false;
    if (*vs == '-') { neg = true; vs++; }
    if (vs >= ve || *vs < '0' || *vs > '9') return false;
    int64_t v = 0;
    while (vs < ve && *vs >= '0' && *vs <= '9') {
        v = v * 10 + (*vs - '0');
        vs++;
    }
    *out = neg ? -v : v;
    return true;
}

static void AmeUtf8ToWide(const char* src, wchar_t* dst, size_t dstCap) {
    if (!dst || dstCap == 0) return;
    dst[0] = 0;
    if (!src || !src[0]) return;
    int n = MultiByteToWideChar(CP_UTF8_VAL, 0, src, -1, dst, (int)dstCap);
    if (n <= 0) dst[0] = 0;
}

static void AmeWideToUtf8(const wchar_t* src, char* dst, size_t dstCap) {
    if (!dst || dstCap == 0) return;
    dst[0] = 0;
    if (!src || !src[0]) return;
    int n = WideCharToMultiByte(CP_UTF8_VAL, 0, src, -1, dst, (int)dstCap, nullptr, nullptr);
    if (n <= 0) dst[0] = 0;
}

static void AmeCopyA(char* dst, size_t cap, const char* src) {
    if (!dst || !cap) return;
    size_t i = 0;
    while (src && src[i] && i + 1 < cap) { dst[i] = src[i]; i++; }
    dst[i] = 0;
}

// A card named in the aime section: an access code, or the label of one in aime.cards[]. `first` receives the
// first card of the list when a label matches none.
static bool AmeConfigCard(const char* as, const char* ae, const char* key, char (&out)[32], char (&first)[32]) {
    char wanted[64] = {};
    if (!AmeJsonReadString(as, ae, key, wanted, sizeof(wanted)) || !wanted[0]) return false;
    size_t digits = 0;
    while (wanted[digits] >= '0' && wanted[digits] <= '9') digits++;
    if (!wanted[digits] && digits >= 16) { AmeCopyA(out, sizeof(out), wanted); return true; }
    const char* cs = nullptr, *ce = nullptr;
    if (!AmeJsonFindKey(as, ae, "cards", &cs, &ce) || !cs || cs >= ce || *cs != '[') return false;
    const char* cur = cs + 1;
    while (cur < ce) {
        cur = AmeJsonSkipWs(cur, ce);
        if (cur >= ce || *cur == ']') break;
        if (*cur == ',') { cur++; continue; }
        if (*cur != '{') break;
        const char* oe = AmeJsonSkipValue(cur, ce);
        char cname[64] = {}, ccode[32] = {};
        AmeJsonReadString(cur, oe, "name", cname, sizeof(cname));
        AmeJsonReadString(cur, oe, "accessCode", ccode, sizeof(ccode));
        if (ccode[0] && !first[0]) AmeCopyA(first, sizeof(first), ccode);
        if (cname[0] && ccode[0] && AmeJsonEqNoCaseA(cname, wanted)) { AmeCopyA(out, sizeof(out), ccode); return true; }
        cur = oe;
    }
    return false;
}

static void AmeInitDefaultConfig() {
    memset(&g_ameCfg, 0, sizeof(g_ameCfg));
    g_ameCfg.offlineMode = false;
    AmeCopyA(g_ameCfg.serverHost, sizeof(g_ameCfg.serverHost), "play.mumur.net");
    AmeCopyA(g_ameCfg.aimeDbHost, sizeof(g_ameCfg.aimeDbHost), "aime.mumur.net");
    g_ameCfg.aimeDbPort = 22345;
    g_ameCfg.useHttps = false;
    AmeCopyA(g_ameCfg.keychip, sizeof(g_ameCfg.keychip), "A63E-01E88888888");
    AmeCopyA(g_ameCfg.platformId, sizeof(g_ameCfg.platformId), "ACA2-99A00000206");
    g_ameCfg.regionCode = 1;
    AmeCopyA(g_ameCfg.activeCard, sizeof(g_ameCfg.activeCard), "00000000000000000001");
    g_ameCfg.lockCredits = 22;
    g_ameCfg.freePlay = false;
    g_ameCfg.monitorIndex = 1;
    AmeCopyA(g_ameCfg.pacer, sizeof(g_ameCfg.pacer), "singularity");
    g_ameCfg.singularityTearing = false;
    g_ameCfg.singularityQueueAhead = false;
    g_ameCfg.rotateFlip180 = false;
    g_ameCfg.rtBoost = true;
    g_ameCfg.selfHealHz = 60;
    AmeCopyA(g_ameCfg.audioMode, sizeof(g_ameCfg.audioMode), "exclusive");
    g_ameCfg.audioBufferMs = 4;
    g_ameCfg.pulseSerialTouchBaud = 115200;
    g_ameCfg.pulseSerialLedBaud = 115200;
    g_ameCfg.pulsePolarTouch = true;
    g_ameCfg.pulseKeyboardMatrix = true;
}

static void AmeParseHostPort(const char* raw, char* outHost, size_t hostCap, uint16_t* outPort) {
    if (!raw || !raw[0]) return;
    // Strip optional scheme http:// or https://
    const char* s = raw;
    for (const char* p = raw; *p; p++) {
        if (p[0] == ':' && p[1] == '/' && p[2] == '/') { s = p + 3; break; }
    }
    size_t i = 0;
    while (s[i] && s[i] != ':' && s[i] != '/' && i + 1 < hostCap) {
        outHost[i] = s[i];
        i++;
    }
    outHost[i] = 0;
    if (s[i] == ':') {
        uint32_t port = 0;
        const char* q = s + i + 1;
        while (*q >= '0' && *q <= '9') { port = port * 10u + (uint32_t)(*q - '0'); q++; }
        if (port > 0 && port <= 65535u && outPort) *outPort = (uint16_t)port;
    }
}

static bool AmeLoadUnifiedConfig(HMODULE hSelf) {
    if (g_ameCfg.loaded) return true;
    if (!hSelf) hSelf = g_ameConfigSelfMod;
    AmeInitDefaultConfig();

    // Resolve rootDir & configPath from env vars or module directory
    if (GetEnvironmentVariableW(L"AME_ROOT_DIR", g_ameCfg.rootDir, 518) == 0) {
        wchar_t selfPath[520] = {};
        DWORD len = GetModuleFileNameW(hSelf, selfPath, 519);
        while (len > 0 && selfPath[len - 1] != L'\\' && selfPath[len - 1] != L'/') len--;
        if (len > 0) selfPath[len - 1] = 0;
        // If inside \runtime, go up one directory
        size_t sl = 0; while (selfPath[sl]) sl++;
        if (sl >= 8 &&
            (selfPath[sl - 8] == L'\\' || selfPath[sl - 8] == L'/') &&
            (selfPath[sl - 7] == L'r' || selfPath[sl - 7] == L'R') &&
            (selfPath[sl - 6] == L'u' || selfPath[sl - 6] == L'U')) {
            selfPath[sl - 8] = 0;
        }
        size_t i = 0; while (selfPath[i] && i < 518) { g_ameCfg.rootDir[i] = selfPath[i]; i++; }
        g_ameCfg.rootDir[i] = 0;
    }

    if (GetEnvironmentVariableW(L"AME_CONFIG_PATH", g_ameCfg.configPath, 518) == 0) {
        size_t d = 0;
        while (g_ameCfg.rootDir[d] && d < 490) { g_ameCfg.configPath[d] = g_ameCfg.rootDir[d]; d++; }
        if (d > 0 && g_ameCfg.configPath[d - 1] != L'\\' && g_ameCfg.configPath[d - 1] != L'/')
            g_ameCfg.configPath[d++] = L'\\';
        const wchar_t* rel = L"config\\ame.json";
        for (size_t i = 0; rel[i] && d < 518; i++) g_ameCfg.configPath[d++] = rel[i];
        g_ameCfg.configPath[d] = 0;
    }

    HANDLE hf = CreateFileW(g_ameCfg.configPath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (hf == (HANDLE)(intptr_t)-1) return false;

    LARGE_INTEGER fsz = {};
    if (!GetFileSizeEx(hf, &fsz) || fsz.QuadPart <= 0 || fsz.QuadPart > 512 * 1024) {
        CloseHandle(hf);
        return false;
    }
    DWORD sz = (DWORD)fsz.QuadPart;
    char* buf = (char*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (size_t)sz + 4);
    if (!buf) { CloseHandle(hf); return false; }

    DWORD rd = 0;
    BOOL ok = ReadFile(hf, buf, sz, &rd, nullptr);
    CloseHandle(hf);
    if (!ok || rd == 0) { HeapFree(GetProcessHeap(), 0, buf); return false; }

    const char* s = buf;
    const char* e = buf + rd;
    // Skip UTF-8 BOM if present
    if (rd >= 3 && (unsigned char)s[0] == 0xEF && (unsigned char)s[1] == 0xBB && (unsigned char)s[2] == 0xBF) s += 3;

    char tmp[520] = {};
    if (AmeJsonReadString(s, e, "cartridgePath", tmp, sizeof(tmp))) {
        AmeUtf8ToWide(tmp, g_ameCfg.cartridgePath, 519);
    }

    // network
    const char* ns = nullptr, *ne = nullptr;
    if (AmeJsonFindKey(s, e, "network", &ns, &ne)) {
        if (AmeJsonReadString(ns, ne, "mode", tmp, sizeof(tmp)))
            g_ameCfg.offlineMode = AmeJsonEqNoCaseA(tmp, "offline");
        if (AmeJsonReadString(ns, ne, "server", tmp, sizeof(tmp)) && tmp[0])
            AmeCopyA(g_ameCfg.serverHost, sizeof(g_ameCfg.serverHost), tmp);
        if (AmeJsonReadString(ns, ne, "aimeDb", tmp, sizeof(tmp)) && tmp[0])
            AmeParseHostPort(tmp, g_ameCfg.aimeDbHost, sizeof(g_ameCfg.aimeDbHost), &g_ameCfg.aimeDbPort);
        AmeJsonReadBool(ns, ne, "useHttps", &g_ameCfg.useHttps);
        if (AmeJsonReadString(ns, ne, "keychip", tmp, sizeof(tmp)) && tmp[0])
            AmeCopyA(g_ameCfg.keychip, sizeof(g_ameCfg.keychip), tmp);
        if (AmeJsonReadString(ns, ne, "platformId", tmp, sizeof(tmp)) && tmp[0])
            AmeCopyA(g_ameCfg.platformId, sizeof(g_ameCfg.platformId), tmp);
        int64_t rc = 1;
        if (AmeJsonReadInt(ns, ne, "region", &rc)) g_ameCfg.regionCode = (int32_t)rc;
        else if (AmeJsonReadInt(ns, ne, "regionCode", &rc)) g_ameCfg.regionCode = (int32_t)rc;
    }

    // aime (supports either direct 20-digit activeCard or label resolved via aime.cards[])
    const char* as = nullptr, *ae = nullptr;
    if (AmeJsonFindKey(s, e, "aime", &as, &ae)) {
        char first[32] = {};
        if (!AmeConfigCard(as, ae, "activeCard", g_ameCfg.activeCard, first) && first[0])
            AmeCopyA(g_ameCfg.activeCard, sizeof(g_ameCfg.activeCard), first);
        AmeConfigCard(as, ae, "secondCard", g_ameCfg.secondCard, first);
    }
    // Env override (hot card switch)
    wchar_t envCard[64] = {};
    if (GetEnvironmentVariableW(L"AME_ACTIVE_ACCESS_CODE", envCard, 63) > 0) {
        AmeWideToUtf8(envCard, g_ameCfg.activeCard, sizeof(g_ameCfg.activeCard));
    }

    // gameplay
    const char* gs = nullptr, *ge = nullptr;
    if (AmeJsonFindKey(s, e, "gameplay", &gs, &ge)) {
        int64_t lc = 22;
        if (AmeJsonReadInt(gs, ge, "lockCredits", &lc)) g_ameCfg.lockCredits = (int32_t)lc;
        if (!AmeJsonReadBool(gs, ge, "freeplay", &g_ameCfg.freePlay))
            AmeJsonReadBool(gs, ge, "freePlay", &g_ameCfg.freePlay);
    }

    // display
    const char* ds = nullptr, *de = nullptr;
    wchar_t sessionW[1024];
    char session[1024];
    DWORD sessionLen = GetEnvironmentVariableW(L"AME_SESSION_DISPLAY", sessionW, 1024);
    if (sessionLen && sessionLen < 1024) {
        AmeWideToUtf8(sessionW, session, sizeof(session));
        if (session[0]=='{') {
            ds = de = session;
            while (*de) ++de;
        }
    }
    if (ds || AmeJsonFindKey(s, e, "display", &ds, &de)) {
        int64_t v = 0;
        if (!AmeJsonReadString(ds, de, "pacer", g_ameCfg.pacer, sizeof(g_ameCfg.pacer))) {
            bool sing = true, exo = true;
            AmeJsonReadBool(ds, de, "singularity", &sing);
            AmeJsonReadBool(ds, de, "exoskeletonV6", &exo);
            if (!exo) AmeCopyA(g_ameCfg.pacer, sizeof(g_ameCfg.pacer), "native");
            else if (!sing) AmeCopyA(g_ameCfg.pacer, sizeof(g_ameCfg.pacer), "waitable");
            else AmeCopyA(g_ameCfg.pacer, sizeof(g_ameCfg.pacer), "singularity");
        }
        AmeJsonReadBool(ds, de, "singularityTearing", &g_ameCfg.singularityTearing);
        AmeJsonReadBool(ds, de, "singularityQueueAhead", &g_ameCfg.singularityQueueAhead);
        AmeJsonReadBool(ds, de, "rotateFlip180", &g_ameCfg.rotateFlip180);
        AmeJsonReadBool(ds, de, "rtBoost", &g_ameCfg.rtBoost);
        AmeJsonReadBool(ds, de, "dualSide", &g_ameCfg.dualSide);
        if (AmeJsonReadInt(ds, de, "monitorIndex", &v)) g_ameCfg.monitorIndex = (int32_t)v;
        if (AmeJsonReadString(ds, de, "targetDisplay", tmp, sizeof(tmp)))
            AmeUtf8ToWide(tmp, g_ameCfg.targetDisplay, 31);
        if (AmeJsonReadString(ds, de, "secondDisplay", tmp, sizeof(tmp)))
            AmeUtf8ToWide(tmp, g_ameCfg.secondDisplay, 31);
        if (AmeJsonReadInt(ds, de, "secondMonitorIndex", &v)) g_ameCfg.secondMonitorIndex = (int32_t)v;
        if (AmeJsonReadInt(ds, de, "selfHealOrient", &v)) g_ameCfg.selfHealOrient = (uint32_t)v;
        if (AmeJsonReadInt(ds, de, "selfHealW", &v)) g_ameCfg.selfHealW = (uint32_t)v;
        if (AmeJsonReadInt(ds, de, "selfHealH", &v)) g_ameCfg.selfHealH = (uint32_t)v;
        if (AmeJsonReadInt(ds, de, "selfHealHz", &v) && v > 0) g_ameCfg.selfHealHz = (uint32_t)v;
        // A cached pacer setting must not re-enable rotation on an alternate display.
        if (ds == session && AmeJsonEqNoCaseA(g_ameCfg.pacer,"singularity")) {
            bool rotate = false;
            AmeJsonReadBool(ds, de, "singularity", &rotate);
            if (!rotate || (g_ameCfg.selfHealOrient != 1 && g_ameCfg.selfHealOrient != 3))
                AmeCopyA(g_ameCfg.pacer, sizeof(g_ameCfg.pacer), "waitable");
        }
    }

    // audio
    const char* aus = nullptr, *aue = nullptr;
    if (AmeJsonFindKey(s, e, "audio", &aus, &aue)) {
        if (!AmeJsonReadString(aus, aue, "mode", g_ameCfg.audioMode, sizeof(g_ameCfg.audioMode))) {
            bool excl = true;
            if (AmeJsonReadBool(aus, aue, "exclusiveWasapi", &excl)) {
                AmeCopyA(g_ameCfg.audioMode, sizeof(g_ameCfg.audioMode), excl ? "exclusive" : "raw_shared");
            }
        }
        int64_t v = 4;
        if (AmeJsonReadInt(aus, aue, "bufferMs", &v)) g_ameCfg.audioBufferMs = (int32_t)v;
    }

    // pulse
    const char* ps = nullptr, *pe = nullptr;
    if (AmeJsonFindKey(s, e, "pulse", &ps, &pe)) {
        AmeJsonReadString(ps, pe, "serialTouchPort", g_ameCfg.pulseSerialTouchPort, sizeof(g_ameCfg.pulseSerialTouchPort));
        int64_t baud = 0;
        if (AmeJsonReadInt(ps, pe, "serialTouchBaud", &baud) && baud >= 9600) g_ameCfg.pulseSerialTouchBaud = (uint32_t)baud;
        AmeJsonReadString(ps, pe, "serialLedPort", g_ameCfg.pulseSerialLedPort, sizeof(g_ameCfg.pulseSerialLedPort));
        if (AmeJsonReadInt(ps, pe, "serialLedBaud", &baud) && baud >= 9600) g_ameCfg.pulseSerialLedBaud = (uint32_t)baud;
        AmeJsonReadBool(ps, pe, "polarTouch", &g_ameCfg.pulsePolarTouch);
        AmeJsonReadBool(ps, pe, "keyboardMatrix", &g_ameCfg.pulseKeyboardMatrix);

        const char* rs = nullptr, *re = nullptr;
        if (AmeJsonFindKey(ps, pe, "customRules", &rs, &re) && rs && rs < re && *rs == '[') {
            const char* cur = rs + 1;
            while (cur < re && g_ameCfg.customRuleCount < 32) {
                cur = AmeJsonSkipWs(cur, re);
                if (cur >= re || *cur == ']') break;
                if (*cur == ',') { cur++; continue; }
                if (*cur != '{') break;
                const char* oe = AmeJsonSkipValue(cur, re);
                AmeBitRule r = {};
                int64_t iv = 0; bool bv = false;
                char kindStr[16] = {};
                if (AmeJsonReadInt(cur, oe, "vid", &iv)) r.vid = (uint16_t)iv;
                if (AmeJsonReadInt(cur, oe, "pid", &iv)) r.pid = (uint16_t)iv;
                if (AmeJsonReadInt(cur, oe, "byteOffset", &iv)) r.byte_offset = (uint8_t)iv;
                if (AmeJsonReadInt(cur, oe, "bitMask", &iv)) r.bit_mask = (uint8_t)iv;
                if (AmeJsonReadBool(cur, oe, "invert", &bv)) r.invert = bv ? 1 : 0;
                else if (AmeJsonReadBool(cur, oe, "activeLow", &bv)) r.invert = bv ? 1 : 0;
                if (AmeJsonReadString(cur, oe, "targetKind", kindStr, sizeof(kindStr))) {
                    r.target_kind = AmeJsonEqNoCaseA(kindStr, "touch") ? 1 : 0;
                } else if (AmeJsonReadInt(cur, oe, "targetKind", &iv)) {
                    r.target_kind = (uint8_t)iv;
                }
                if (AmeJsonReadInt(cur, oe, "targetBit", &iv)) r.target_bit = (uint8_t)iv;
                else if (AmeJsonReadInt(cur, oe, "buttonIndex", &iv)) r.target_bit = (uint8_t)iv;
                if (r.vid != 0 || r.pid != 0 || r.bit_mask != 0) {
                    g_ameCfg.customRules[g_ameCfg.customRuleCount++] = r;
                }
                cur = oe;
            }
        }
    }

    HeapFree(GetProcessHeap(), 0, buf);
    g_ameCfg.loaded = true;
    return true;
}
