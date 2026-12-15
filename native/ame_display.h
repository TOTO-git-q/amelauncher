#pragma once
#include "ame_win32.h"

// A GDI display number can outlive the physical monitor. Keep only a transient
// fingerprint of the active interface path. Never log or persist the path.
static UINT64 AmeMonitorKey(const wchar_t* device) {
    struct DisplayDevice {
        DWORD size; wchar_t name[32], label[128]; DWORD state;
        wchar_t id[128], key[128];
    };
    static_assert(sizeof(DisplayDevice)==840,"DISPLAY_DEVICEW");
    using Enumerate=BOOL(WINAPI*)(const wchar_t*,DWORD,DisplayDevice*,DWORD);
    auto enumerate=(Enumerate)GetProcAddress(GetModuleHandleW(L"user32.dll"),"EnumDisplayDevicesW");
    if (!enumerate || !device || !device[0]) return 0;
    UINT64 result=0;
    for (DWORD index=0;index<16;++index) {
        DisplayDevice item={};
        item.size=sizeof(item);
        if (!enumerate(device,index,&item,1 /* EDD_GET_DEVICE_INTERFACE_NAME */)) break;
        if (!(item.state&1)) continue;
        if (result || !item.id[0] || item.id[127]) return 0; // ambiguous / clipped
        result=14695981039346656037ULL;
        for (int i=0;item.id[i];++i) {
            wchar_t c=item.id[i];
            if (c>=L'a' && c<=L'z') c-=32;
            result=(result^c)*1099511628211ULL;
        }
    }
    return result;
}

enum class AmeDisplayState { Missing, Original, Temporary, Changed };

// Normal exit and the crash watchdog must agree about what they own.
// The only mode we may undo is the exact temporary landscape mode we set.
static AmeDisplayState AmeCheckDisplay(UINT64 key, UINT64 current, const DEVMODEW& dm,
                                       UINT orientation, UINT w, UINT h, UINT hz) {
    if (!key || !current) return AmeDisplayState::Missing;
    if (current!=key || (orientation!=1 && orientation!=3) || !w || w>=h ||
        !hz || dm.dmDisplayFrequency!=hz) return AmeDisplayState::Changed;
    if (dm.dmDisplayOrientation==orientation && dm.dmPelsWidth==w && dm.dmPelsHeight==h)
        return AmeDisplayState::Original;
    if (!dm.dmDisplayOrientation && dm.dmPelsWidth==h && dm.dmPelsHeight==w)
        return AmeDisplayState::Temporary;
    return AmeDisplayState::Changed;
}
