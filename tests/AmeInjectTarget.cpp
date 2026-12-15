#include "../native/ame_win32.h"

extern "C" void WINAPI ExitProcess(UINT uExitCode);

extern "C" void WINAPI mainCRTStartup() {
    // QueueUserAPC(LoadLibraryW, ame_kernel.dll) fires inside ntdll!LdrInitializeThunk -> NtTestAlert
    // BEFORE mainCRTStartup even executes! Verify GetModuleHandleW(L"ame_kernel.dll") is ALREADY loaded!
    HMODULE hKernel = GetModuleHandleW(L"ame_kernel.dll");
    ExitProcess(hKernel != nullptr ? 0u : 42u);
}
