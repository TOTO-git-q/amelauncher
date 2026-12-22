// FeliCa card login through the kernel's AimeDB path, against tests/aimedb_mock.py (AME_CHECK_AIMEDB_PORT).
// Exit code 0 = pass, otherwise the failing line.
#include "../native/ame_kernel.cpp"

#define REQUIRE(x) do { if (!(x)) return __LINE__; } while (0)
extern "C" void WINAPI ExitProcess(UINT);

static bool same(const void* a, const void* b, int n) {
    for (int i = 0; i < n; i++) if (((const uint8_t*)a)[i] != ((const uint8_t*)b)[i]) return false;
    return true;
}

static bool waitResolved(AmeAllsAimeUnitState* u) {
    for (int i = 0; i < 500; i++) { if (!u->resolving) return true; Sleep(10); }
    return false;
}

static void freshScan(AmeAllsAimeUnitState* u, LONG gen) {
    memset(u, 0, sizeof(*u));
    u->isBusy = 1;
    u->busyCommand = 1;   // Scan
    u->scanGen = gen;
}

static int felicaChecks() {
    // The tap slot carries "F" + IDm; anything else is not a FeliCa id.
    uint8_t idm[8] = {};
    REQUIRE(AmeAllsParseFelicaTap("F012E4CD8A1B2C3D4", idm));
    REQUIRE(idm[0] == 0x01 && idm[1] == 0x2E && idm[7] == 0xD4);
    uint8_t bad[8];
    REQUIRE(!AmeAllsParseFelicaTap("F012E4CD8A1B2C3D", bad));
    REQUIRE(!AmeAllsParseFelicaTap("F012E4CD8A1B2C3D4X", bad));
    REQUIRE(!AmeAllsParseFelicaTap("F012E4CD8A1B2C3G4", bad));

    char dec[21];
    AmeAllsFelicaDecimal(idm, dec);   // 0x012E4CD8A1B2C3D4 = 85089936276112340
    REQUIRE(same(dec, "00085089936276112340", 21));
    uint8_t want[10];
    REQUIRE(AmeAllsEncodeAccessCode(dec, want));

    // Online, first tap: the AimeDB gives the card's code, the code is not registered yet -> AimeDB confirm.
    static AmeAllsAimeUnitState u;
    freshScan(&u, 1);
    AmeAllsBeginFelicaResolve(&u, idm);
    REQUIRE(waitResolved(&u));
    REQUIRE(u.isBusy && u.confirm == 2 && !u.hasError);
    REQUIRE(same(u.accessCode, want, 10));
    REQUIRE(u.offlineId[0] == 2 && same(u.offlineId + 1, idm, 8) && u.offlineId[10] == 0xF1);

    // The player accepts: that code is registered and the scan ends with its Aime id.
    REQUIRE(AimeUnit_acceptConfirm(&u));
    REQUIRE(waitResolved(&u));
    REQUIRE(!u.isBusy && u.hasResult && !u.hasError && u.aimeId == 7777u);

    // The same card again: found straight away.
    freshScan(&u, 2);
    AmeAllsBeginFelicaResolve(&u, idm);
    REQUIRE(waitResolved(&u));
    REQUIRE(!u.isBusy && u.hasResult && u.confirm == 0 && u.aimeId == 7777u);
    REQUIRE(same(u.accessCode, want, 10));

    // A scan cancelled while the lookup runs keeps its unit untouched (generation moved on).
    freshScan(&u, 3);
    AmeAllsBeginFelicaResolve(&u, idm);
    EnterCriticalSection(&g_allsCs); u.scanGen = 4; LeaveCriticalSection(&g_allsCs);
    for (int i = 0; i < 100; i++) Sleep(10);
    REQUIRE(u.isBusy && !u.hasResult && u.aimeId == 0);

    // ScanOffline answers at once with the FeliCa offline id.
    freshScan(&u, 5);
    u.busyCommand = 0;
    AmeAllsBeginFelicaResolve(&u, idm);
    REQUIRE(!u.isBusy && u.hasResult && u.offlineId[0] == 2 && u.aimeId == 0xFFFFFFFFu);

    // Offline mode: the IDm in decimal stands for the code.
    g_ameCfg.offlineMode = true;
    freshScan(&u, 6);
    AmeAllsBeginFelicaResolve(&u, idm);
    REQUIRE(waitResolved(&u));
    REQUIRE(u.hasResult && u.aimeId == AmeAllsOfflineAimeId(dec) && same(u.accessCode, want, 10));
    g_ameCfg.offlineMode = false;

    // No AimeDB answering: the scan fails as a DB access failure.
    g_ameCfg.aimeDbPort = 1;
    freshScan(&u, 7);
    AmeAllsBeginFelicaResolve(&u, idm);
    REQUIRE(waitResolved(&u));
    REQUIRE(!u.isBusy && u.hasError && u.errId == 10 && !u.hasResult);
    return 0;
}

static DWORD WINAPI expireTest(void*) {
    Sleep(25000);
    ExitProcess(25000);
    return 0;
}

extern "C" void checkFelica() {
    HANDLE timeout = CreateThread(nullptr, 0, expireTest, nullptr, 0, nullptr);
    if (!timeout) ExitProcess(25001);
    CloseHandle(timeout);
    wchar_t port[16] = {};
    if (!GetEnvironmentVariableW(L"AME_CHECK_AIMEDB_PORT", port, 16)) ExitProcess(25002);
    uint32_t p = 0;
    for (int i = 0; port[i]; i++) p = p * 10 + (uint32_t)(port[i] - L'0');
    InitializeCriticalSection(&g_allsCs);
    AmeCopyA(g_ameCfg.aimeDbHost, sizeof(g_ameCfg.aimeDbHost), "127.0.0.1");
    g_ameCfg.aimeDbPort = (uint16_t)p;
    g_ameCfg.offlineMode = false;
    ExitProcess(felicaChecks());
}
