#include "ame_win32.h"
#include "ame_display.h"

// Wait on the inherited process handle (or the legacy PID when unavailable).
// Arguments: H:<handle> | <pid>, then orientation, width, height, Hz, GDI name
// and transient monitor key. This helper never changes another monitor.

extern "C" int _fltused = 0;
extern "C" void* __cdecl memset(void* dst, int val, size_t count) {
    unsigned char* p = (unsigned char*)dst;
    while (count--) *p++ = (unsigned char)val;
    return dst;
}
extern "C" {
    LPWSTR WINAPI GetCommandLineW();
    void   WINAPI ExitProcess(UINT);
}

static const wchar_t* SkipSpaces(const wchar_t* s) {
    while (*s == L' ' || *s == L'\t') s++;
    return s;
}
static const wchar_t* SkipExe(const wchar_t* s) {
    s = SkipSpaces(s);
    if (*s == L'"') {
        s++;
        while (*s && *s != L'"') s++;
        if (*s == L'"') s++;
    } else {
        while (*s && *s != L' ' && *s != L'\t') s++;
    }
    return SkipSpaces(s);
}
static UINT64 ParseU64(const wchar_t*& s) {
    s = SkipSpaces(s);
    UINT64 v = 0;
    while (*s >= L'0' && *s <= L'9') { v = v * 10 + (UINT64)(*s - L'0'); s++; }
    return v;
}
static UINT ParseUint(const wchar_t*& s) {
    return (UINT)ParseU64(s);
}

extern "C" void WINAPI mainCRTStartup() {
    const wchar_t* p = SkipExe(GetCommandLineW());
    p = SkipSpaces(p);

    bool useInheritedHandle = false;
    UINT64 targetVal = 0;
    if ((p[0] == L'H' || p[0] == L'h') && p[1] == L':') {
        useInheritedHandle = true;
        p += 2;
        targetVal = ParseU64(p);
    } else {
        targetVal = ParseU64(p);
    }

    UINT orient = ParseUint(p);
    UINT w      = ParseUint(p);
    UINT h      = ParseUint(p);
    UINT hz     = ParseUint(p);
    p = SkipSpaces(p);

    wchar_t dev[32] = {};
    int i = 0;
    while (*p && *p != L' ' && *p != L'\t' && i < 31) dev[i++] = *p++;
    dev[i] = 0;

    const UINT64 monitor=ParseU64(p);
    if (!targetVal || !w || !h || !hz || !monitor || !dev[0] ||
        (orient!=1 && orient!=3) || w>=h) ExitProcess(1);

    if (useInheritedHandle) {
        HANDLE hProc = (HANDLE)(uintptr_t)targetVal;
        DWORD wr = WaitForSingleObjectEx(hProc, 0xFFFFFFFFu /* INFINITE */, FALSE);
        CloseHandle(hProc);
        // Only restore if target genuinely terminated (WAIT_OBJECT_0 == 0).
        // If handle was invalid / WAIT_FAILED, abort rather than sabotaging an active session!
        if (wr != 0) ExitProcess(2);
    } else {
        HANDLE hProc = OpenProcess(0x00100000u /* SYNCHRONIZE */, FALSE, (DWORD)targetVal);
        if (hProc) {
            DWORD wr = WaitForSingleObjectEx(hProc, 0xFFFFFFFFu /* INFINITE */, FALSE);
            CloseHandle(hProc);
            if (wr != 0) ExitProcess(2);
        } else {
            // ERROR_INVALID_PARAMETER (87) means the PID has already exited;
            // ERROR_ACCESS_DENIED (5) or anything else means process may STILL be running -> ABORT!
            DWORD err = GetLastError();
            if (err != 87u) ExitProcess(3);
        }
    }

    // Small settle delay so DXGI finishes releasing the swapchain
    Sleep(150);

    // Retry display restoration up to 5 times in case WDDM/DWM is momentarily busy during exit
    for (int attempt = 0; attempt < 5; attempt++) {
        DEVMODEW cur = {};
        cur.dmSize = sizeof(cur);
        if (EnumDisplaySettingsW(dev, (DWORD)-1, &cur)) {
            auto state=AmeCheckDisplay(monitor,AmeMonitorKey(dev),cur,orient,w,h,hz);
            if (state==AmeDisplayState::Original) ExitProcess(0);
            if (state==AmeDisplayState::Changed) ExitProcess(5);
            if (state==AmeDisplayState::Missing) { Sleep(200); continue; }
            cur.dmDisplayOrientation = orient;
            cur.dmPelsWidth          = w;
            cur.dmPelsHeight         = h;
            cur.dmDisplayFrequency   = hz ? hz : 60;
            cur.dmFields = 0x00000080u | 0x00080000u | 0x00100000u | 0x00400000u;
            LONG rc = ChangeDisplaySettingsExW(dev, &cur, nullptr, 0, nullptr);
            if (rc == 0) ExitProcess(0);
        }
        Sleep(200);
    }
    ExitProcess(4);
}
