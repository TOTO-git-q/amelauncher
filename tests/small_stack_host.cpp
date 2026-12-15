// Minimal 4 KiB initial-stack-commit x64 host (identical PE stack commit to stock Sinmai.exe!)
// Proves:
//   1. Online AmeAllsInit() + AmeAllsPowerOnThread NEVER crashes with 0xC0000005 on 4 KiB stack commit.
//   2. Backup_saveRecord() on an unwritable saves path returns isDone=1, isSucceeded=0, status!=0
//      for BOTH synchronous (Backup_setAsync(0)) AND asynchronous (Backup_setAsync(1)) modes!

#include "../native/ame_win32.h"

extern "C" __declspec(dllimport) void WINAPI ExitProcess(UINT uExitCode);

struct NativeBackupRec {
    void*   address;
    size_t  size;
    int32_t device;
    int32_t pad;
};

typedef void    (WINAPI* PFN_Void)();
typedef uint8_t (WINAPI* PFN_Bool)();
typedef void    (WINAPI* PFN_SetBool)(uint8_t);
typedef int32_t (WINAPI* PFN_IntFromInt)(int32_t);
typedef uint8_t (WINAPI* PFN_BoolFromPtr)(void*);
typedef void*   (WINAPI* PFN_BackupSetup)(const NativeBackupRec*, int32_t, const wchar_t*);
typedef void*   (WINAPI* PFN_BackupSave)(int32_t);

extern "C" void* __cdecl memset(void* dst, int val, size_t count) {
    unsigned char* p = (unsigned char*)dst;
    while (count--) *p++ = (unsigned char)val;
    return dst;
}

extern "C" void WINAPI mainCRTStartup() {
    wchar_t dllPath[520] = {};
    if (GetEnvironmentVariableW(L"AME_TEST_KERNEL_DLL", dllPath, 519) == 0) ExitProcess(10);

    HMODULE h = LoadLibraryW(dllPath);
    if (!h) ExitProcess(11);

    auto fnInit     = (PFN_Void)GetProcAddress(h, "AmeAllsInit");
    auto fnExec     = (PFN_Void)GetProcAddress(h, "Core_execute");
    auto fnSetup    = (PFN_BackupSetup)GetProcAddress(h, "Backup_setupRecords");
    auto fnSave     = (PFN_BackupSave)GetProcAddress(h, "Backup_saveRecord");
    auto fnSetAsync = (PFN_SetBool)GetProcAddress(h, "Backup_setAsync");
    auto fnIsBusy   = (PFN_Bool)GetProcAddress(h, "Backup_isBusy");
    auto fnStatus   = (PFN_IntFromInt)GetProcAddress(h, "Backup_getRecordStatus");
    auto fnDone     = (PFN_BoolFromPtr)GetProcAddress(h, "RequestState_isDone");
    auto fnOk       = (PFN_BoolFromPtr)GetProcAddress(h, "RequestState_isSucceeded");
    if (!fnInit || !fnExec || !fnSetup || !fnSave || !fnSetAsync || !fnIsBusy || !fnStatus || !fnDone || !fnOk) {
        ExitProcess(12);
    }

    // 1) Online AmeAllsInit() spawns AmeAllsPowerOnThread (pointing at unreachable localhost port).
    //    If stack probe / heap scratch were broken, this crashes immediately with 0xC0000005!
    fnInit();
    Sleep(350);
    fnExec();

    // 2) Negative Backup test: AME_ROOT_DIR\saves is pre-created as a regular FILE so writes MUST fail!
    uint8_t buf[64];
    for (int i = 0; i < 64; i++) buf[i] = (uint8_t)(0x5A ^ i);
    NativeBackupRec rec = { buf, sizeof(buf), 1, 0 };
    fnSetup(&rec, 1, L"SDEZ_FAIL");

    // 2a) Synchronous mode (Backup_setAsync(0))
    // A save is committed by the next Core_execute (AMDaemon.NET syncs the buffer in Core.PreExecute).
    fnSetAsync(0);
    void* stSync = fnSave(0);
    fnExec();
    if (!stSync || fnDone(stSync) != 1) ExitProcess(21);
    if (fnOk(stSync) != 0) ExitProcess(22);        // MUST report failed (0)!
    if (fnStatus(0) == 0) ExitProcess(23);         // MUST NOT report Valid(0)!

    // 2b) Asynchronous mode (Backup_setAsync(1))
    fnSetAsync(1);
    void* stAsync = fnSave(0);
    if (!stAsync) ExitProcess(31);
    int spins = 0;
    while ((fnIsBusy() != 0 || fnDone(stAsync) == 0) && spins++ < 500) { fnExec(); Sleep(5); }
    if (fnIsBusy() != 0 || fnDone(stAsync) != 1) ExitProcess(32);
    if (fnOk(stAsync) != 0) ExitProcess(33);       // MUST report failed (0)!
    if (fnStatus(0) == 0) ExitProcess(34);         // MUST NOT report Valid(0)!

    ExitProcess(0);
}
