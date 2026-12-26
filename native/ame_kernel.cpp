#include "ame_win32.h"
#include "ame_timing.h"
#include "ame_gpu_metrics.h"
#include "ame_display.h"
#include "ame_mono.h"
#include "ame_audio.h"
#include "ame_pulse.h"
#include "ame_config.h"
#include "ame_cake.h"
#include "ame_alls.h"

// ============================================================================
// EXOSKELETON-0 v5.3 鈥?powered by antigravity
// Layer-1 System-Boundary Real-Time Translator (Zero CRT | Zero Layer-2/3)
// ============================================================================

#pragma pack(push, 4)
struct ExoskeletonState {
    UINT32 abi_version;         // 1
    UINT32 flags;               // bit0=ACTIVE, bit1=VIDEO_PACED, bit2=SINGULARITY_ACTIVE,
                                // bit3=AUDIO_ARMED, bit4=AUDIO_EXCL_LOCKED,
                                // bit5=RT_BOOST, bit6=TEARING_ACTIVE
    UINT32 pacer_mode;          // 0=singularity, 1=scanline, 2=waitable, 3=native
    UINT32 present_count;       // live present count
    UINT32 last_jit_us;         // last adaptive JIT wait (us)
    UINT32 audio_buffer_frames; // e.g. 192
    UINT32 audio_sample_rate;   // e.g. 48000
    UINT32 audio_bits;          // e.g. 16
    UINT32 audio_channels;      // e.g. 2
    UINT32 last_audio_us;       // last SSE2 transcode duration (us)
    UINT32 reserved[6];
};
#pragma pack(pop)

static constexpr UINT32 EXO_FLAG_ACTIVE            = 1u << 0;
static constexpr UINT32 EXO_FLAG_VIDEO_PACED       = 1u << 1;
static constexpr UINT32 EXO_FLAG_SINGULARITY       = 1u << 2;
static constexpr UINT32 EXO_FLAG_AUDIO_ARMED       = 1u << 3;
static constexpr UINT32 EXO_FLAG_AUDIO_EXCL_LOCKED = 1u << 4;
static constexpr UINT32 EXO_FLAG_RT_BOOST          = 1u << 5;
static constexpr UINT32 EXO_FLAG_TEARING_ACTIVE    = 1u << 6;
static constexpr UINT32 EXO_FLAG_DUAL_SCREEN       = 1u << 7;

static volatile LONG   g_exoVideoActive       = 0;
static volatile LONG   g_exoSingularityActive = 0;
static volatile LONG   g_exoTearingActive     = 0;
static volatile LONG   g_exoDualScreenActive  = 0;
static volatile LONG   g_dualCanvasLocked     = 0;
static volatile UINT32 g_exoPresentCount      = 0;
static volatile UINT32 g_exoLastJitUs         = 0;
// Monotonic counters, sampled by the managed layer only at phase boundaries.
// No file IO, allocations, DXGI statistics or locks added to the normal Present path.
static volatile UINT32 g_intervalCount = 0, g_intervalOver20 = 0, g_intervalOver25 = 0;
static volatile UINT32 g_intervalOver30 = 0, g_intervalOver50 = 0, g_presentErrors = 0;
static volatile LONG   g_exoBootHold          = 0;
static volatile LONG   g_exoBootReleased      = 0;

extern "C" int _fltused = 0;

// Real Windows x64 stack-probe helper (replaces -mno-stack-arg-probe so 4 KiB stack-commit hosts like Sinmai.exe
// NEVER skip a guard page and crash with 0xC0000005 on any frame >= 4 KiB!)
extern "C" __attribute__((naked, used)) void __chkstk() {
    __asm__ volatile(
        "sub rsp, 16\n\t"
        "mov qword ptr [rsp], r10\n\t"
        "mov qword ptr [rsp + 8], r11\n\t"
        "xor r11, r11\n\t"
        "lea r10, [rsp + 24]\n\t"
        "sub r10, rax\n\t"
        "cmovb r10, r11\n\t"
        "mov r11, qword ptr gs:[0x10]\n\t"
        "cmp r10, r11\n\t"
        "jae .Lchkstk_done\n\t"
        "and r10, -4096\n\t"
        ".Lchkstk_loop:\n\t"
        "lea r11, [r11 - 4096]\n\t"
        "test byte ptr [r11], 0\n\t"
        "cmp r10, r11\n\t"
        "jne .Lchkstk_loop\n\t"
        ".Lchkstk_done:\n\t"
        "mov r10, qword ptr [rsp]\n\t"
        "mov r11, qword ptr [rsp + 8]\n\t"
        "add rsp, 16\n\t"
        "ret\n\t"
    );
}

extern "C" void* __cdecl memset(void* dst, int val, size_t count) {
    unsigned char* p = (unsigned char*)dst;
    while (count--) *p++ = (unsigned char)val;
    return dst;
}

extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count) {
    unsigned char* d = (unsigned char*)dst;
    const unsigned char* s = (const unsigned char*)src;
    while (count--) *d++ = *s++;
    return dst;
}

static void* AllocMem(size_t sz) { return HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sz); }
static void  FreeMem(void* p)    { if (p) HeapFree(GetProcessHeap(), 0, p); }

void* operator new(size_t sz) noexcept { return AllocMem(sz); }
void  operator delete(void* p) noexcept { FreeMem(p); }
void  operator delete(void* p, size_t) noexcept { FreeMem(p); }

// ----------------------------------------------------------------------------
// Globals, Dynamic OS APIs & Configuration
// ----------------------------------------------------------------------------
static HMODULE g_hSelf = nullptr;
static HMODULE g_hRealDxgi = nullptr;
static CRITICAL_SECTION g_cs;
static volatile LONG g_initialized = 0;

static HANDLE  g_hLog = (HANDLE)(intptr_t)-1;
static int64_t g_qpcStart = 0;

static PFN_D3DKMTOpenAdapterFromGdiDisplayName g_fnKmtOpen = nullptr;
static PFN_D3DKMTCloseAdapter                  g_fnKmtClose = nullptr;
static PFN_D3DKMTWaitForVerticalBlankEvent     g_fnKmtWaitVB = nullptr;
static PFN_D3DKMTGetScanLine                   g_fnKmtGetSL = nullptr;
static PFN_NtSetTimerResolution                g_fnNtSetTimerRes = nullptr;
static PFN_AvSetMmThreadCharacteristicsW       g_fnAvSetMm = nullptr;
static PFN_AvSetMmThreadPriority               g_fnAvSetPrio = nullptr;
static PFN_DwmGetWindowAttribute               g_fnDwmGetAttr = nullptr;
static bool g_rtBoostApplied = false;
static bool g_isSinmaiExe = false;

// Singularity Display Orientation Backup & Unity HWND Shield
static volatile LONG g_displayRotatedByUs = 0; // 0 = idle/restored, 1 = rotated by us, 2 = restore in progress
static volatile LONG g_shieldActive = 0;
static volatile LONG g_shieldTransitioning = 0;
static UINT          g_shieldOrigW = 0;
static UINT          g_shieldOrigH = 0;
static wchar_t       g_savedDevName[32] = {};
static DEVMODEW      g_savedDm = {};
static UINT64        g_savedMonitorKey=0;
static UINT64        g_portalMissingSince=0; // accessed only on the portal window thread
static HWND          g_shieldedUnityHwnd = nullptr;
static PFN_WndProc   g_origUnityWndProc = nullptr;
static volatile HWND g_portalHwndLive = nullptr;
static UINT64        g_lastZHealLogMs = 0;

enum PacerMode {
    PACER_SINGULARITY = 0, // Twin-HWND Zero-Rotation Direct-Scanout Portal (rot=4 -> rot=1 -> Hardware: Independent Flip!)
    PACER_SCANLINE    = 1, // Direct D3DKMT VBlank + ALLOW_TEARING on Unity HWND
    PACER_WAITABLE    = 2, // Classic Flip-Model + WaitableObject + Present(sync_override, 0)
    PACER_NATIVE      = 3, // Flip-Model following game sync interval
    PACER_VBLANK      = 4  // Pace on selected output, let the compositor take the latest frame
};

struct FlipConfig {
    bool      enableFlip;
    bool      logOnly;
    PacerMode pacer;
    int       syncOverride;
    int       bufferCount;
    int       maxLatency;
    bool      useWaitable;
    bool      drainInitialToken;
    bool      allowTearing;
    bool      preRotate;
    bool      rotateFlip180;
    bool      scalingNone;
    bool      topmost;
    bool      rtBoost;
    bool      singularityTearing;     // 1 = D3DKMT VBlank + Present(0, ALLOW_TEARING) (~0.5ms); 0 = Present(1,0) + Waitable
    int       singularityDelayFrames; // Wait N frames after boot before switching rot=4 -> rot=1 (default 90)
    int       jitMarginMs;
    int       jitMaxDelayMs;
    int       scanlineOffsetUs;
    ExoAudioMode audioMode;           // Layer-1 COM-boundary WASAPI transcoder (auto_excl / raw_shared / off)
    int          audioBufferMs;       // Target Exclusive DMA buffer in ms (3..20, default 4)
    bool      debugStats;             // 0 = ZERO render-thread log/COM/Win32 I/O during gameplay! 1 = verbose 5s stats
    bool      anyProcess;
    wchar_t   targetDisplay[32];      // Optional GDI device name for startup self-heal (e.g. \\.\DISPLAY2)
    UINT      selfHealOrient;         // Saved portrait DMDO_* (1 or 3)
    UINT      selfHealW;              // Saved portrait width
    UINT      selfHealH;              // Saved portrait height
    UINT      selfHealHz;             // Saved portrait refresh rate
};

static FlipConfig g_cfg = {
    true,              // enableFlip
    false,             // logOnly
    PACER_SINGULARITY, // pacer
    1,                 // syncOverride
    3,                 // bufferCount
    1,                 // maxLatency
    true,              // useWaitable
    true,              // drainInitialToken
    true,              // allowTearing
    false,             // preRotate
    false,             // rotateFlip180
    true,              // scalingNone
    true,              // topmost
    true,              // rtBoost
    false,             // singularityTearing (0 = Present(1,0) + Waitable(MaxLatency=1) zero-jitter Hardware Independent Flip)
    90,                // singularityDelayFrames
    0,                 // jitMarginMs (0 = disabled: full 16.67ms headroom, zero deltaTime rubber-band jitter)
    0,                 // jitMaxDelayMs
    0,                 // scanlineOffsetUs
    EXO_AUDIO_AUTO_EXCL, // audioMode
    4,                 // audioBufferMs
    false,             // debugStats
    false,             // anyProcess
    {},                // targetDisplay
    0,                 // selfHealOrient
    0,                 // selfHealW
    0,                 // selfHealH
    60                 // selfHealHz
};

static bool g_targetProcess = false;

// Original System32\dxgi.dll exports (Ordinals 1..20)
extern "C" {
    void* g_orig_ApplyCompatResolutionQuirking = nullptr;
    void* g_orig_CompatString = nullptr;
    void* g_orig_CompatValue = nullptr;
    void* g_orig_DXGIDumpJournal = nullptr;
    void* g_orig_PIXBeginCapture = nullptr;
    void* g_orig_PIXEndCapture = nullptr;
    void* g_orig_PIXGetCaptureState = nullptr;
    void* g_orig_SetAppCompatStringPointer = nullptr;
    void* g_orig_UpdateHMDEmulationStatus = nullptr;
    void* g_orig_CreateDXGIFactory = nullptr;
    void* g_orig_CreateDXGIFactory1 = nullptr;
    void* g_orig_CreateDXGIFactory2 = nullptr;
    void* g_orig_DXGID3D10CreateDevice = nullptr;
    void* g_orig_DXGID3D10CreateLayeredDevice = nullptr;
    void* g_orig_DXGID3D10GetLayeredDeviceSize = nullptr;
    void* g_orig_DXGID3D10RegisterLayers = nullptr;
    void* g_orig_DXGIDeclareAdapterRemovalSupport = nullptr;
    void* g_orig_DXGIDisableVBlankVirtualization = nullptr;
    void* g_orig_DXGIGetDebugInterface1 = nullptr;
    void* g_orig_DXGIReportAdapterConfiguration = nullptr;
}

static PFN_CreateSwapChain        g_origCreateSwapChain = nullptr;
static PFN_CreateSwapChainForHwnd g_origCreateSwapChainForHwnd = nullptr;
static volatile DWORD             g_inOurCreateTid = 0;

// ----------------------------------------------------------------------------
// Tiny string / logging helpers (zero CRT, minimal stack)
// ----------------------------------------------------------------------------
static size_t StrLenW(const wchar_t* s) {
    size_t n = 0;
    while (s && s[n]) n++;
    return n;
}
static bool EndsWithNoCaseW(const wchar_t* str, const wchar_t* suffix) {
    size_t ls = StrLenW(str), lf = StrLenW(suffix);
    if (ls < lf) return false;
    const wchar_t* p = str + (ls - lf);
    for (size_t i = 0; i < lf; i++) {
        wchar_t a = p[i], b = suffix[i];
        if (a >= L'A' && a <= L'Z') a += 32;
        if (b >= L'A' && b <= L'Z') b += 32;
        if (a != b) return false;
    }
    return true;
}
static bool StrEqNoCaseW(const wchar_t* a, const wchar_t* b) {
    while (*a && *b) {
        wchar_t ca = *a++, cb = *b++;
        if (ca >= L'A' && ca <= L'Z') ca += 32;
        if (cb >= L'A' && cb <= L'Z') cb += 32;
        if (ca != cb) return false;
    }
    return *a == 0 && *b == 0;
}
static void CopyStrW(wchar_t* dst, size_t cap, const wchar_t* src) {
    size_t i = 0;
    if (!cap) return;
    while (src && src[i] && i + 1 < cap) { dst[i] = src[i]; i++; }
    dst[i] = 0;
}
static void WideToAscii(const wchar_t* src, char* dst, size_t maxDst) {
    size_t i = 0;
    if (!maxDst) return;
    while (src && src[i] && i + 1 < maxDst) {
        wchar_t c = src[i];
        dst[i] = (c >= 32 && c < 127) ? (char)c : '?';
        i++;
    }
    dst[i] = '\0';
}

static char g_logLineBuf[1024];

static void LogRaw(const char* line) {
    if (g_hLog == (HANDLE)(intptr_t)-1) return;
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    int64_t us = ((now.QuadPart - g_qpcStart) * 1000000LL) / (g_qpcFreq ? g_qpcFreq : 1);
    int sec = (int)(us / 1000000LL);
    int ms  = (int)((us % 1000000LL) / 1000LL);

    EnterCriticalSection(&g_cs);
    int n = wsprintfA(g_logLineBuf, "[%04d.%03d][T:%u] %s\r\n", sec, ms, (UINT)GetCurrentThreadId(), line);
    if (n > 0) {
        DWORD written = 0;
        WriteFile(g_hLog, g_logLineBuf, (DWORD)n, &written, nullptr);
    }
    LeaveCriticalSection(&g_cs);
}

static void LogFlush(const char* line) {
    LogRaw(line);
    if (g_hLog != (HANDLE)(intptr_t)-1) {
        EnterCriticalSection(&g_cs);
        if (g_hLog != (HANDLE)(intptr_t)-1) FlushFileBuffers(g_hLog);
        LeaveCriticalSection(&g_cs);
    }
}

static const char* FormatName(DXGI_FORMAT fmt) {
    switch (fmt) {
        case DXGI_FORMAT_UNKNOWN:             return "UNKNOWN";
        case DXGI_FORMAT_R16G16B16A16_FLOAT:  return "R16G16B16A16_FLOAT";
        case DXGI_FORMAT_R10G10B10A2_UNORM:   return "R10G10B10A2_UNORM";
        case DXGI_FORMAT_R8G8B8A8_UNORM:      return "R8G8B8A8_UNORM";
        case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB: return "R8G8B8A8_UNORM_SRGB";
        case DXGI_FORMAT_B8G8R8A8_UNORM:      return "B8G8R8A8_UNORM";
        case DXGI_FORMAT_B8G8R8X8_UNORM:      return "B8G8R8X8_UNORM";
        case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB: return "B8G8R8A8_UNORM_SRGB";
        case DXGI_FORMAT_B8G8R8X8_UNORM_SRGB: return "B8G8R8X8_UNORM_SRGB";
        default:                              return "OTHER";
    }
}

static const char* SwapEffectName(UINT se) {
    switch (se) {
        case DXGI_SWAP_EFFECT_DISCARD:         return "DISCARD(BitBlt)";
        case DXGI_SWAP_EFFECT_SEQUENTIAL:      return "SEQUENTIAL(BitBlt)";
        case DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL: return "FLIP_SEQUENTIAL";
        case DXGI_SWAP_EFFECT_FLIP_DISCARD:    return "FLIP_DISCARD";
        default:                               return "OTHER";
    }
}

static const char* PacerName(PacerMode p) {
    switch (p) {
        case PACER_SINGULARITY: return "singularity";
        case PACER_SCANLINE:    return "scanline";
        case PACER_VBLANK:      return "vblank";
        case PACER_WAITABLE:    return "waitable";
        default:                return "native";
    }
}

static DXGI_FORMAT ToFlipCompatibleFormat(DXGI_FORMAT fmt) {
    switch (fmt) {
        case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB: return DXGI_FORMAT_R8G8B8A8_UNORM;
        case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB: return DXGI_FORMAT_B8G8R8A8_UNORM;
        case DXGI_FORMAT_B8G8R8X8_UNORM_SRGB: return DXGI_FORMAT_B8G8R8A8_UNORM;
        case DXGI_FORMAT_B8G8R8X8_UNORM:      return DXGI_FORMAT_B8G8R8A8_UNORM;
        case DXGI_FORMAT_UNKNOWN:             return DXGI_FORMAT_R8G8B8A8_UNORM;
        default:                              return fmt;
    }
}

static void GetDirOfModule(HMODULE hMod, wchar_t* outDir, size_t cap) {
    DWORD len = GetModuleFileNameW(hMod, outDir, (DWORD)cap);
    if (len == 0 || len >= cap) { outDir[0] = 0; return; }
    while (len > 0 && outDir[len - 1] != L'\\' && outDir[len - 1] != L'/') len--;
    outDir[len] = 0;
}

static void AppendStrW(wchar_t* dst, size_t cap, const wchar_t* src) {
    size_t d = StrLenW(dst);
    size_t i = 0;
    while (src[i] && d + 1 < cap) dst[d++] = src[i++];
    dst[d] = 0;
}

static AmeDisplayState ReadOwnedDisplay(DEVMODEW& now) {
    now.dmSize=sizeof(now);
    if (!EnumDisplaySettingsW(g_savedDevName,(DWORD)-1,&now)) return AmeDisplayState::Missing;
    return AmeCheckDisplay(g_savedMonitorKey,AmeMonitorKey(g_savedDevName),now,
        g_savedDm.dmDisplayOrientation,g_savedDm.dmPelsWidth,g_savedDm.dmPelsHeight,g_savedDm.dmDisplayFrequency);
}

static void RestoreDisplayOrientationOnce(const char* reason) {
    // CAS 1 -> 2 (in-progress) so we only consume the flag to 0 AFTER ChangeDisplaySettingsExW succeeds!
    if (__sync_val_compare_and_swap(&g_displayRotatedByUs, 1, 2) != 1) return;
    if (g_savedDevName[0] == 0) {
        g_displayRotatedByUs = 0;
        return;
    }

    DEVMODEW dm = g_savedDm;
    dm.dmFields = 0x00000080u | 0x00080000u | 0x00100000u | 0x00400000u; // ORIENTATION | PELSWIDTH | PELSHEIGHT | FREQUENCY
    LONG rc = -1;
    for (int attempt = 0; attempt < 3; attempt++) {
        DEVMODEW current={};
        const auto state=ReadOwnedDisplay(current);
        if (state==AmeDisplayState::Original) { rc=0; break; }
        if (state==AmeDisplayState::Changed) {
            LogRaw("Singularity: monitor or mode changed externally, preserving current desktop");
            g_displayRotatedByUs=0;
            return;
        }
        if (state==AmeDisplayState::Missing) { Sleep(80); continue; }
        rc = ChangeDisplaySettingsExW(g_savedDevName, &dm, nullptr, 0, nullptr);
        if (rc == 0) break;
        Sleep(80);
    }
    char devA[32], msg[220];
    WideToAscii(g_savedDevName, devA, sizeof(devA));
    wsprintfA(msg, "SINGULARITY RESTORE(%s): %s -> %ux%u@%uHz orient=%u rc=%d",
              reason, devA, (UINT)dm.dmPelsWidth, (UINT)dm.dmPelsHeight,
              (UINT)dm.dmDisplayFrequency, (UINT)dm.dmDisplayOrientation, (int)rc);
    LogRaw(msg);
    g_displayRotatedByUs = (rc == 0) ? 0 : 1;
}

struct DualDisplayPlan {
    bool    dualScreen;
    bool    offscreen;
    wchar_t mon1Dev[32];
    wchar_t mon2Dev[32];
    RECT    mon1Rect;
    RECT    mon2Rect;
};
static DualDisplayPlan g_dualPlan = {};
static volatile HWND   g_secondPortalHwndLive = nullptr;

struct DualMonEnumCtx {
    struct Entry {
        wchar_t dev[32];
        RECT    rc;
        bool    primary;
        bool    portrait;
    } list[16];
    int count;
};

static BOOL WINAPI EnumDualMonitorsCb(HMONITOR hm, HANDLE, RECT*, intptr_t ctxPtr) {
    auto* ctx = (DualMonEnumCtx*)ctxPtr;
    if (!ctx || ctx->count >= 16) return FALSE;
    MONITORINFOEXW mi = {};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(hm, &mi)) return TRUE;
    DEVMODEW dm = {};
    dm.dmSize = sizeof(dm);
    RECT rc = mi.rcMonitor;
    if (EnumDisplaySettingsW(mi.szDevice, (DWORD)-1, &dm) && dm.dmPelsWidth > 0 && dm.dmPelsHeight > 0) {
        rc.left = dm.dmPositionX;
        rc.top = dm.dmPositionY;
        rc.right = dm.dmPositionX + (LONG)dm.dmPelsWidth;
        rc.bottom = dm.dmPositionY + (LONG)dm.dmPelsHeight;
    }
    auto& e = ctx->list[ctx->count++];
    CopyStrW(e.dev, 32, mi.szDevice);
    e.rc = rc;
    e.primary = (mi.dwFlags & 1u) != 0;
    e.portrait = (rc.bottom - rc.top) > (rc.right - rc.left);
    return TRUE;
}

static void ResolveDualDisplayPlan() {
    memset(&g_dualPlan, 0, sizeof(g_dualPlan));
    g_exoDualScreenActive = 0;
    if (!g_ameCfg.dualSide) return;

    if (g_ameCfg.monitorIndex <= 0 && !g_ameCfg.targetDisplay[0]) {
        if (StrEqNoCaseW(g_ameCfg.secondDisplay, L"offscreen")) {
            g_dualPlan.dualScreen = true;
            g_dualPlan.offscreen = true;
            CopyStrW(g_dualPlan.mon1Dev, 32, L"OFFSCREEN_1P");
            CopyStrW(g_dualPlan.mon2Dev, 32, L"OFFSCREEN_2P");
            g_dualPlan.mon1Rect = { -4200, 40, -4200 + 1080, 40 + 1920 };
            g_dualPlan.mon2Rect = { -6400, 40, -6400 + 1080, 40 + 1920 };
            g_exoDualScreenActive = 1;
        }
        return;
    }
    if (StrEqNoCaseW(g_ameCfg.secondDisplay, L"same") ||
        StrEqNoCaseW(g_ameCfg.secondDisplay, L"none") ||
        StrEqNoCaseW(g_ameCfg.secondDisplay, L"single")) {
        return;
    }

    using EnumMonitors = BOOL (WINAPI*)(HANDLE, RECT*, BOOL (WINAPI*)(HMONITOR, HANDLE, RECT*, intptr_t), intptr_t);
    auto enumerate = (EnumMonitors)GetProcAddress(GetModuleHandleW(L"user32.dll"), "EnumDisplayMonitors");
    DualMonEnumCtx raw = {};
    if (!enumerate || !enumerate(nullptr, nullptr, EnumDualMonitorsCb, (intptr_t)&raw) || raw.count < 2) return;

    // Order primary first to match AmeLauncher TopologyProbe indexing.
    DualMonEnumCtx ordered = {};
    for (int pass = 0; pass < 2; pass++) {
        for (int i = 0; i < raw.count; i++) {
            if (raw.list[i].primary == (pass == 0)) ordered.list[ordered.count++] = raw.list[i];
        }
    }

    int idx1 = -1;
    if (g_ameCfg.targetDisplay[0]) {
        for (int i = 0; i < ordered.count; i++)
            if (StrEqNoCaseW(ordered.list[i].dev, g_ameCfg.targetDisplay)) { idx1 = i; break; }
    }
    if (idx1 < 0) {
        for (int i = 0; i < ordered.count; i++) if (ordered.list[i].portrait) { idx1 = i; break; }
    }
    if (idx1 < 0 && g_ameCfg.monitorIndex > 0 && g_ameCfg.monitorIndex <= ordered.count)
        idx1 = g_ameCfg.monitorIndex - 1;
    if (idx1 < 0) idx1 = 0;

    int idx2 = -1;
    if (g_ameCfg.secondDisplay[0]) {
        for (int i = 0; i < ordered.count; i++)
            if (i != idx1 && StrEqNoCaseW(ordered.list[i].dev, g_ameCfg.secondDisplay)) { idx2 = i; break; }
    } else if (g_ameCfg.secondMonitorIndex > 0 && g_ameCfg.secondMonitorIndex <= ordered.count &&
               (g_ameCfg.secondMonitorIndex - 1) != idx1) {
        idx2 = g_ameCfg.secondMonitorIndex - 1;
    } else {
        for (int i = 0; i < ordered.count; i++)
            if (i != idx1 && ordered.list[i].portrait) { idx2 = i; break; }
        if (idx2 < 0) {
            INT64 bestArea = -1;
            for (int i = 0; i < ordered.count; i++) {
                if (i == idx1) continue;
                INT64 area = (INT64)(ordered.list[i].rc.right - ordered.list[i].rc.left) *
                             (INT64)(ordered.list[i].rc.bottom - ordered.list[i].rc.top);
                if (area > bestArea) { bestArea = area; idx2 = i; }
            }
        }
    }
    if (idx2 < 0 || idx2 == idx1) return;

    g_dualPlan.dualScreen = true;
    g_dualPlan.offscreen = false;
    CopyStrW(g_dualPlan.mon1Dev, 32, ordered.list[idx1].dev);
    CopyStrW(g_dualPlan.mon2Dev, 32, ordered.list[idx2].dev);
    g_dualPlan.mon1Rect = ordered.list[idx1].rc;
    g_dualPlan.mon2Rect = ordered.list[idx2].rc;
    if (!g_cfg.targetDisplay[0]) CopyStrW(g_cfg.targetDisplay, 31, ordered.list[idx1].dev);
    g_exoDualScreenActive = 1;
}

static void ComputeCabinetViewport(UINT dstW, UINT dstH, int sliceMode, UINT rotMode, D3D11_VIEWPORT& vp, bool& needsClear) {
    if (sliceMode == 0 || dstW == 0 || dstH == 0) {
        vp = { 0.0f, 0.0f, (float)dstW, (float)dstH, 0.0f, 1.0f };
        needsClear = false;
        return;
    }
    const bool rotated = (rotMode == DXGI_MODE_ROTATION_ROTATE90 || rotMode == DXGI_MODE_ROTATION_ROTATE270);
    const UINT64 aspectW = rotated ? 16ULL : 9ULL;
    const UINT64 aspectH = rotated ? 9ULL : 16ULL;
    UINT vpW = dstW, vpH = dstH;
    if ((UINT64)dstW * aspectH <= (UINT64)dstH * aspectW) {
        vpW = dstW;
        vpH = (UINT)(((UINT64)dstW * aspectH + aspectW / 2) / aspectW);
        if (vpH > dstH) vpH = dstH;
    } else {
        vpH = dstH;
        vpW = (UINT)(((UINT64)dstH * aspectW + aspectH / 2) / aspectH);
        if (vpW > dstW) vpW = dstW;
    }
    UINT vpX = (dstW - vpW) / 2;
    UINT vpY = (dstH - vpH) / 2;
    vp = { (float)vpX, (float)vpY, (float)vpW, (float)vpH, 0.0f, 1.0f };
    needsClear = (vpW < dstW || vpH < dstH);
}

struct PortalFingerSlot {
    uint16_t id;
    uint8_t  active;
    uint8_t  player;
    uint64_t mask;
};
static PortalFingerSlot g_portalFingers[16] = {};
// The Unity, Singularity and 2P windows each pump on their own thread and share this table.
// It has its own lock and never g_cs: the render thread holds g_cs across DXGI calls that may
// SendMessage to exactly these windows. Masks are published under the lock, so two players
// touching at once can never overwrite each other's newer state with an older one.
static volatile LONG g_portalFingerLock = 0;

static void PublishPortalFingersLocked() {
    uint64_t combined[2] = {};
    for (int i = 0; i < 16; i++) {
        if (g_portalFingers[i].active && g_portalFingers[i].player < 2)
            combined[g_portalFingers[i].player] |= g_portalFingers[i].mask;
    }
    AmePulseSetPortalTouch(0, combined[0]);
    AmePulseSetPortalTouch(1, combined[1]);
}

static void LockPortalFingers() {
    while (__atomic_exchange_n(&g_portalFingerLock, 1, __ATOMIC_ACQUIRE)) SwitchToThread();
}

static void UnlockPortalFingers() {
    __atomic_store_n(&g_portalFingerLock, 0, __ATOMIC_RELEASE);
}

// A window that goes away takes its fingers with it (player < 0: every window).
static void ClearPortalFingers(int player) {
    LockPortalFingers();
    for (int i = 0; i < 16; i++) {
        if (player < 0 || g_portalFingers[i].player == (uint8_t)player) g_portalFingers[i].active = 0;
    }
    PublishPortalFingersLocked();
    UnlockPortalFingers();
}

static bool HandlePortalPointerMsg(int player, HWND hwnd, UINT msg, uintptr_t wParam, intptr_t lParam, UINT rotMode) {
    if (msg != WM_POINTERDOWN && msg != WM_POINTERUPDATE && msg != WM_POINTERUP &&
        msg != WM_POINTERLEAVE && msg != WM_POINTERCAPTURECHANGED)
        return false;
    // Only two physical screens need the kernel: one Unity window (single player, or both players
    // side by side) is projected from Unity's own touches in AmePulseBridge, exactly as before.
    if (!g_ameCfg.pulsePolarTouch || !g_dualPlan.dualScreen) return false;

    // A hovering pen or a pointer that left the window is not a press (POINTER_MESSAGE_FLAG_INCONTACT).
    const bool inContact = ((((uint32_t)wParam) >> 16) & 0x4u) != 0;
    const bool isUp = (msg == WM_POINTERUP || msg == WM_POINTERLEAVE || msg == WM_POINTERCAPTURECHANGED || !inContact);
    const uint16_t pid = (uint16_t)(wParam & 0xFFFFu);
    uint64_t zoneMask = 0ULL;
    if (!isUp && hwnd) {
        RECT wr = {};
        if (GetWindowRect(hwnd, &wr) && wr.right > wr.left && wr.bottom > wr.top) {
            const int sx = (int)(short)(lParam & 0xFFFFu);
            const int sy = (int)(short)((lParam >> 16) & 0xFFFFu);
            const float px = (float)(sx - wr.left);
            const float py = (float)(sy - wr.top);
            const UINT dstW = (UINT)(wr.right - wr.left);
            const UINT dstH = (UINT)(wr.bottom - wr.top);
            D3D11_VIEWPORT vp = {};
            bool clear = false;
            ComputeCabinetViewport(dstW, dstH, g_dualPlan.dualScreen ? (player ? 2 : 1) : 1, rotMode, vp, clear);
            const float vw = vp.Width > 1.0f ? vp.Width : 1.0f;
            const float vh = vp.Height > 1.0f ? vp.Height : 1.0f;
            const float vx = (px - vp.TopLeftX) / vw;
            const float vy = (py - vp.TopLeftY) / vh;
            float ux = vx, uy = vy;
            if (rotMode == DXGI_MODE_ROTATION_ROTATE270) { ux = vy; uy = 1.0f - vx; }
            else if (rotMode == DXGI_MODE_ROTATION_ROTATE90) { ux = 1.0f - vy; uy = vx; }
            // Bottom 9x9 square inside upright 9x16 cabinet: center=(0.5, 11.5/16), radius=(0.5, 4.5/16)
            const float nx = (ux - 0.5f) / 0.5f;
            const float ny = ((11.5f / 16.0f) - uy) / (4.5f / 16.0f);
            zoneMask = AmePulseProjectPolarImpl(nx, ny);
        }
    }

    LockPortalFingers();
    int slot = -1, freeSlot = -1;
    for (int i = 0; i < 16; i++) {
        if (g_portalFingers[i].active && g_portalFingers[i].id == pid) { slot = i; break; }
        if (!g_portalFingers[i].active && freeSlot < 0) freeSlot = i;
    }
    if (isUp) {
        if (slot >= 0) g_portalFingers[slot].active = 0;
    } else {
        int use = slot >= 0 ? slot : (freeSlot >= 0 ? freeSlot : 0);
        g_portalFingers[use].id = pid;
        g_portalFingers[use].active = 1;
        g_portalFingers[use].player = (uint8_t)(player ? 1 : 0);
        g_portalFingers[use].mask = zoneMask;
    }
    PublishPortalFingersLocked();
    UnlockPortalFingers();
    return true;
}

static intptr_t WINAPI UnityShieldWndProc(HWND hwnd, UINT msg, uintptr_t wParam, intptr_t lParam) {
    HandlePortalPointerMsg(0, hwnd, msg, wParam, lParam, DXGI_MODE_ROTATION_IDENTITY);
    if (g_dualPlan.dualScreen && msg == WM_GETMINMAXINFO && lParam) {
        auto* mmi = (MINMAXINFO*)lParam;
        mmi->ptMaxSize.x = 16384;
        mmi->ptMaxSize.y = 16384;
        mmi->ptMaxTrackSize.x = 16384;
        mmi->ptMaxTrackSize.y = 16384;
        return 0;
    }
    bool shouldRaisePortal = false;
    if (g_dualCanvasLocked) {
        if (msg == WM_DISPLAYCHANGE || msg == WM_DPICHANGED) return 0;
        if (msg == WM_SIZE || msg == WM_WINDOWPOSCHANGED) {
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }
    if (g_shieldActive) {
        if (msg == WM_DISPLAYCHANGE || msg == WM_DPICHANGED) {
            return 0; // Block OS display-change cascades while running rot=1 Singularity portal
        }
        if (msg == WM_SIZE) {
            UINT newW = (UINT)(lParam & 0xFFFFu);
            UINT newH = (UINT)((lParam >> 16) & 0xFFFFu);
            bool swappedLandscape = (g_shieldOrigW > 0 && g_shieldOrigH > 0 && newW == g_shieldOrigH && newH == g_shieldOrigW);
            if (g_shieldTransitioning || swappedLandscape) return 0;
        } else if (msg == WM_WINDOWPOSCHANGING || msg == WM_WINDOWPOSCHANGED) {
            auto* wp = (const WINDOWPOS*)lParam;
            bool swappedLandscape = (wp && g_shieldOrigW > 0 && g_shieldOrigH > 0 &&
                                     wp->cx == (int)g_shieldOrigH && wp->cy == (int)g_shieldOrigW);
            if (g_shieldTransitioning || swappedLandscape) return 0;
        }
        if ((msg == WM_ACTIVATE && (wParam & 0xFFFFu) != 0) ||
            msg == WM_SETFOCUS ||
            msg == WM_WINDOWPOSCHANGED) {
            shouldRaisePortal = true;
        }
    }
    if (msg == WM_CLOSE || msg == WM_DESTROY) {
        RestoreDisplayOrientationOnce(msg == WM_CLOSE ? "WM_CLOSE" : "WM_DESTROY");
    }
    intptr_t res = g_origUnityWndProc
        ? CallWindowProcW(g_origUnityWndProc, hwnd, msg, wParam, lParam)
        : DefWindowProcW(hwnd, msg, wParam, lParam);
    if (shouldRaisePortal) {
        HWND hPortal = g_portalHwndLive;
        if (hPortal) PostMessageW(hPortal, WM_APP_PORTAL_RAISE, 0, 0);
    }
    return res;
}

static void InstallUnityShield(HWND hwnd) {
    if (!hwnd || g_shieldedUnityHwnd == hwnd) return;
    intptr_t prev = SetWindowLongPtrW(hwnd, GWLP_WNDPROC, (intptr_t)&UnityShieldWndProc);
    if (prev) {
        g_origUnityWndProc = (PFN_WndProc)prev;
        g_shieldedUnityHwnd = hwnd;
        g_shieldActive = 1;
        char msg[160];
        wsprintfA(msg, "Singularity: Installed WM_DISPLAYCHANGE shield on Unity HWND=%p", hwnd);
        LogRaw(msg);
    }
}

static void RemoveUnityShield() {
    g_shieldActive = 0;
    if (g_shieldedUnityHwnd && g_origUnityWndProc) {
        SetWindowLongPtrW(g_shieldedUnityHwnd, GWLP_WNDPROC, (intptr_t)g_origUnityWndProc);
        g_shieldedUnityHwnd = nullptr;
        g_origUnityWndProc = nullptr;
    }
}

// ----------------------------------------------------------------------------
// Config & Dynamic OS APIs
// ----------------------------------------------------------------------------
static wchar_t g_tmpExePath[520];
static wchar_t g_tmpDir[520];
static wchar_t g_ameRuntimeDirW[520];
static wchar_t g_tmpLogPath[520];
static wchar_t g_tmpSysDir[520];

static void LoadDynamicOsApis() {
    HMODULE hGdi = LoadLibraryW(L"gdi32.dll");
    if (hGdi) {
        g_fnKmtOpen   = (PFN_D3DKMTOpenAdapterFromGdiDisplayName)GetProcAddress(hGdi, "D3DKMTOpenAdapterFromGdiDisplayName");
        g_fnKmtClose  = (PFN_D3DKMTCloseAdapter)GetProcAddress(hGdi, "D3DKMTCloseAdapter");
        g_fnKmtWaitVB = (PFN_D3DKMTWaitForVerticalBlankEvent)GetProcAddress(hGdi, "D3DKMTWaitForVerticalBlankEvent");
        g_fnKmtGetSL  = (PFN_D3DKMTGetScanLine)GetProcAddress(hGdi, "D3DKMTGetScanLine");
    }
    HMODULE hNt = LoadLibraryW(L"ntdll.dll");
    if (hNt) g_fnNtSetTimerRes = (PFN_NtSetTimerResolution)GetProcAddress(hNt, "NtSetTimerResolution");
    HMODULE hAvrt = LoadLibraryW(L"avrt.dll");
    if (hAvrt) {
        g_fnAvSetMm   = (PFN_AvSetMmThreadCharacteristicsW)GetProcAddress(hAvrt, "AvSetMmThreadCharacteristicsW");
        g_fnAvSetPrio = (PFN_AvSetMmThreadPriority)GetProcAddress(hAvrt, "AvSetMmThreadPriority");
    }
    HMODULE hDwm = LoadLibraryW(L"dwmapi.dll");
    if (hDwm) g_fnDwmGetAttr = (PFN_DwmGetWindowAttribute)GetProcAddress(hDwm, "DwmGetWindowAttribute");
}

static void ApplyProcessRtBoost() {
    if (!g_cfg.rtBoost || g_rtBoostApplied) return;
    g_rtBoostApplied = true;
    DWORD curRes = 0;
    LONG st = -1;
    if (g_fnNtSetTimerRes) st = g_fnNtSetTimerRes(5000, 1, &curRes);
    BOOL prioOk = SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS);
    char msg[220];
    wsprintfA(msg, "RTBoost: NtSetTimerResolution(5000) st=0x%08x cur=%u (0.1us) | HIGH_PRIORITY_CLASS=%d",
              (UINT)st, (UINT)curRes, prioOk ? 1 : 0);
    LogRaw(msg);
}

static void LoadConfigAndOpenLog() {
    g_tmpExePath[0] = 0;
    GetModuleFileNameW(nullptr, g_tmpExePath, 519);

    g_tmpDir[0] = 0;
    GetDirOfModule(g_hSelf, g_tmpDir, 519);

    g_ameRuntimeDirW[0] = 0;
    if (GetEnvironmentVariableW(L"AME_RUNTIME_DIR", g_ameRuntimeDirW, 515) == 0) {
        CopyStrW(g_ameRuntimeDirW, 515, g_tmpDir);
    }
    size_t rlen = StrLenW(g_ameRuntimeDirW);
    if (rlen > 0 && g_ameRuntimeDirW[rlen - 1] != L'\\' && g_ameRuntimeDirW[rlen - 1] != L'/') {
        g_ameRuntimeDirW[rlen] = L'\\'; g_ameRuntimeDirW[rlen + 1] = 0;
    }

    // Load unified config/ame.json natively (ZERO ame_exo.ini / ZERO ame_pulse.map!)
    AmeLoadUnifiedConfig(g_hSelf);

    g_cfg.enableFlip = true;
    g_cfg.logOnly    = false;
    wchar_t traceFrames[4] = {};
    g_cfg.debugStats = GetEnvironmentVariableW(L"AME_FRAME_DIAGNOSTICS", traceFrames, 4) == 1 && traceFrames[0] == L'1';
    if (AmeJsonEqNoCaseA(g_ameCfg.pacer, "waitable"))        g_cfg.pacer = PACER_WAITABLE;
    else if (AmeJsonEqNoCaseA(g_ameCfg.pacer, "native"))     g_cfg.pacer = PACER_NATIVE;
    else if (AmeJsonEqNoCaseA(g_ameCfg.pacer, "scanline"))   g_cfg.pacer = PACER_SCANLINE;
    else if (AmeJsonEqNoCaseA(g_ameCfg.pacer, "vblank"))     g_cfg.pacer = PACER_VBLANK;
    else if (AmeJsonEqNoCaseA(g_ameCfg.pacer, "singularity")) g_cfg.pacer = PACER_SINGULARITY;
    else                                                     g_cfg.pacer = PACER_WAITABLE;

    g_cfg.singularityTearing = g_ameCfg.singularityTearing;
    g_cfg.rotateFlip180      = g_ameCfg.rotateFlip180;
    g_cfg.rtBoost            = g_ameCfg.rtBoost;

    if (AmeJsonEqNoCaseA(g_ameCfg.audioMode, "off"))             g_cfg.audioMode = EXO_AUDIO_OFF;
    else if (AmeJsonEqNoCaseA(g_ameCfg.audioMode, "raw_shared")) g_cfg.audioMode = EXO_AUDIO_RAW_SHARED;
    else                                                         g_cfg.audioMode = EXO_AUDIO_AUTO_EXCL;
    wchar_t soundPlan[16] = {};
    DWORD soundLen = GetEnvironmentVariableW(L"AME_SESSION_SOUND", soundPlan, 16);
    if (soundLen > 0 && soundLen < 16 && StrEqNoCaseW(soundPlan, L"shared") && g_cfg.audioMode != EXO_AUDIO_OFF)
        g_cfg.audioMode = EXO_AUDIO_RAW_SHARED;
    g_cfg.audioBufferMs = g_ameCfg.audioBufferMs;
    if (g_cfg.audioBufferMs < 3)  g_cfg.audioBufferMs = 3;
    if (g_cfg.audioBufferMs > 20) g_cfg.audioBufferMs = 20;

    CopyStrW(g_cfg.targetDisplay, 31, g_ameCfg.targetDisplay);
    g_cfg.selfHealOrient = g_ameCfg.selfHealOrient;
    g_cfg.selfHealW      = g_ameCfg.selfHealW;
    g_cfg.selfHealH      = g_ameCfg.selfHealH;
    g_cfg.selfHealHz     = g_ameCfg.selfHealHz ? g_ameCfg.selfHealHz : 60;
    ResolveDualDisplayPlan();

    // Wire unified PULSE settings & custom rules straight from config/ame.json
    AmePulseConfigure(
        g_ameCfg.pulseKeyboardMatrix ? TRUE : FALSE,
        g_ameCfg.pulsePolarTouch ? TRUE : FALSE,
        g_ameCfg.pulseSerialTouchPort, g_ameCfg.pulseSerialTouchBaud,
        g_ameCfg.pulseSerialLedPort, g_ameCfg.pulseSerialLedBaud);
    AmePulseSetPlayers(g_ameCfg.dualSide ? 2u : 1u);
    if (g_ameCfg.customRuleCount > 0) {
        AmePulseSetCustomRules(g_ameCfg.customRules, (int)g_ameCfg.customRuleCount);
    }

    const wchar_t* modeBuf = L"flip";

    if (g_cfg.bufferCount < 2) g_cfg.bufferCount = 2;
    if (g_cfg.bufferCount > 4) g_cfg.bufferCount = 4;
    if (g_cfg.maxLatency < 1) g_cfg.maxLatency = 1;
    if (g_cfg.maxLatency > 3) g_cfg.maxLatency = 3;
    if (g_cfg.singularityDelayFrames < 30) g_cfg.singularityDelayFrames = 30;
    if (g_cfg.jitMarginMs < 0) g_cfg.jitMarginMs = 0;
    if (g_cfg.jitMarginMs > 14) g_cfg.jitMarginMs = 14;
    if (g_cfg.jitMaxDelayMs < 0) g_cfg.jitMaxDelayMs = 0;
    if (g_cfg.jitMaxDelayMs > 12) g_cfg.jitMaxDelayMs = 12;

    g_isSinmaiExe   = EndsWithNoCaseW(g_tmpExePath, L"\\Sinmai.exe");
    g_targetProcess = g_cfg.anyProcess || g_isSinmaiExe || EndsWithNoCaseW(g_tmpExePath, L"\\test_harness.exe") || EndsWithNoCaseW(g_tmpExePath, L"\\AmeInjectTarget.exe");

    if (g_targetProcess) {
        LoadDynamicOsApis();

        g_tmpLogPath[0] = 0;
        if (GetEnvironmentVariableW(L"AME_LOG_PATH", g_tmpLogPath, 518) == 0) {
            AppendStrW(g_tmpLogPath, 519, g_ameRuntimeDirW);
            AppendStrW(g_tmpLogPath, 519, L"ame_kernel.log");
        }
        g_hLog = CreateFileW(g_tmpLogPath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                             nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        char exeA[256] = {}, modeA[32] = {}, msg[448];
        WideToAscii(g_tmpExePath, exeA, sizeof(exeA));
        WideToAscii(modeBuf, modeA, sizeof(modeA));
        wsprintfA(msg, "AME-ZERO v7.0 (EXOSKELETON-0 + AME_PULSE + Silicon-Boundary ALLS/Cake | 100%% Stock SDEZ) PID=%u exe=%s", (UINT)GetCurrentProcessId(), exeA);
        LogRaw(msg);
        wsprintfA(msg, "Config: mode=%s pacer=%s sgTear=%d sgDelay=%df jitM=%dms flip180=%d rt=%d audioMode=%d audioBuf=%dms",
                  modeA, PacerName(g_cfg.pacer), g_cfg.singularityTearing ? 1 : 0, g_cfg.singularityDelayFrames,
                  g_cfg.jitMarginMs, g_cfg.rotateFlip180 ? 1 : 0, g_cfg.rtBoost ? 1 : 0,
                  (int)g_cfg.audioMode, g_cfg.audioBufferMs);
        LogRaw(msg);
        if (g_ameCfg.dualSide) {
            char d1[32], d2[32];
            WideToAscii(g_dualPlan.mon1Dev, d1, sizeof(d1));
            WideToAscii(g_dualPlan.mon2Dev, d2, sizeof(d2));
            wsprintfA(msg, "DualDisplay: dualSide=1 dualScreen=%d offscreen=%d mon1=%s[%d,%d,%d,%d] mon2=%s[%d,%d,%d,%d]",
                      g_dualPlan.dualScreen ? 1 : 0, g_dualPlan.offscreen ? 1 : 0,
                      d1, g_dualPlan.mon1Rect.left, g_dualPlan.mon1Rect.top, g_dualPlan.mon1Rect.right, g_dualPlan.mon1Rect.bottom,
                      d2, g_dualPlan.mon2Rect.left, g_dualPlan.mon2Rect.top, g_dualPlan.mon2Rect.right, g_dualPlan.mon2Rect.bottom);
            LogRaw(msg);
        }
        ApplyProcessRtBoost();

        // Arm Layer-1 Pure COM-Boundary WASAPI Audio Exoskeleton (zero C# / zero MelonLoader!)
        if (g_isSinmaiExe && g_cfg.audioMode != EXO_AUDIO_OFF) {
            ExoAudioConfig acfg = { g_cfg.audioMode, g_cfg.audioBufferMs, g_cfg.rtBoost };
            ExoAudioInstallAsync(acfg, LogRaw, g_fnAvSetMm, g_fnAvSetPrio);
        }

        // An old session preference is not proof we own a landscape monitor.
        // Only the current portal and its watchdog may undo their own change.
        if (g_isSinmaiExe && g_cfg.pacer==PACER_SINGULARITY && g_cfg.targetDisplay[0]) {
            DEVMODEW current={};
            current.dmSize=sizeof(current);
            if (!EnumDisplaySettingsW(g_cfg.targetDisplay,(DWORD)-1,&current) ||
                current.dmPelsWidth>=current.dmPelsHeight ||
                (g_cfg.selfHealW && (current.dmPelsWidth!=g_cfg.selfHealW ||
                 current.dmPelsHeight!=g_cfg.selfHealH || current.dmDisplayOrientation!=g_cfg.selfHealOrient))) {
                g_cfg.pacer=PACER_WAITABLE;
                LogRaw("Singularity: display changed since launch, keeping current orientation");
            }
        }
    }
}

extern "C" void EnsureRealDxgiLoaded() {
    if (g_initialized == 2) return;
    EnterCriticalSection(&g_cs);
    if (g_initialized != 2) {
        LARGE_INTEGER f, s;
        QueryPerformanceFrequency(&f);
        QueryPerformanceCounter(&s);
        g_qpcFreq = f.QuadPart ? f.QuadPart : 10000000;
        g_qpcStart = s.QuadPart;
        AmeTraceOpen();

        g_tmpSysDir[0] = 0;
        UINT n = GetSystemDirectoryW(g_tmpSysDir, 500);
        if (n > 0 && g_tmpSysDir[n - 1] != L'\\') { g_tmpSysDir[n++] = L'\\'; g_tmpSysDir[n] = 0; }
        AppendStrW(g_tmpSysDir, 519, L"dxgi.dll");
        g_hRealDxgi = LoadLibraryW(g_tmpSysDir);

        if (g_hRealDxgi) {
            g_orig_ApplyCompatResolutionQuirking = GetProcAddress(g_hRealDxgi, "ApplyCompatResolutionQuirking");
            g_orig_CompatString                  = GetProcAddress(g_hRealDxgi, "CompatString");
            g_orig_CompatValue                   = GetProcAddress(g_hRealDxgi, "CompatValue");
            g_orig_DXGIDumpJournal               = GetProcAddress(g_hRealDxgi, "DXGIDumpJournal");
            g_orig_PIXBeginCapture               = GetProcAddress(g_hRealDxgi, "PIXBeginCapture");
            g_orig_PIXEndCapture                 = GetProcAddress(g_hRealDxgi, "PIXEndCapture");
            g_orig_PIXGetCaptureState            = GetProcAddress(g_hRealDxgi, "PIXGetCaptureState");
            g_orig_SetAppCompatStringPointer     = GetProcAddress(g_hRealDxgi, "SetAppCompatStringPointer");
            g_orig_UpdateHMDEmulationStatus      = GetProcAddress(g_hRealDxgi, "UpdateHMDEmulationStatus");
            g_orig_CreateDXGIFactory             = GetProcAddress(g_hRealDxgi, "CreateDXGIFactory");
            g_orig_CreateDXGIFactory1            = GetProcAddress(g_hRealDxgi, "CreateDXGIFactory1");
            g_orig_CreateDXGIFactory2            = GetProcAddress(g_hRealDxgi, "CreateDXGIFactory2");
            g_orig_DXGID3D10CreateDevice         = GetProcAddress(g_hRealDxgi, "DXGID3D10CreateDevice");
            g_orig_DXGID3D10CreateLayeredDevice  = GetProcAddress(g_hRealDxgi, "DXGID3D10CreateLayeredDevice");
            g_orig_DXGID3D10GetLayeredDeviceSize = GetProcAddress(g_hRealDxgi, "DXGID3D10GetLayeredDeviceSize");
            g_orig_DXGID3D10RegisterLayers       = GetProcAddress(g_hRealDxgi, "DXGID3D10RegisterLayers");
            g_orig_DXGIDeclareAdapterRemovalSupport = GetProcAddress(g_hRealDxgi, "DXGIDeclareAdapterRemovalSupport");
            g_orig_DXGIDisableVBlankVirtualization  = GetProcAddress(g_hRealDxgi, "DXGIDisableVBlankVirtualization");
            g_orig_DXGIGetDebugInterface1        = GetProcAddress(g_hRealDxgi, "DXGIGetDebugInterface1");
            g_orig_DXGIReportAdapterConfiguration = GetProcAddress(g_hRealDxgi, "DXGIReportAdapterConfiguration");
        }

        LoadConfigAndOpenLog();
        g_initialized = 2;
    }
    LeaveCriticalSection(&g_cs);
}

// ----------------------------------------------------------------------------
// Z-Order Auditor & Monitor Helpers
// ----------------------------------------------------------------------------
struct OverlapAuditCtx {
    HWND targetHwnd;
    RECT monRect;
    bool seenTarget;
    int  zOrder;
    int  aboveCount;
};
static wchar_t g_auditClsW[128];
static wchar_t g_auditExeW[260];

static BOOL WINAPI EnumOverlapsCb(HWND hwnd, intptr_t lParam) {
    auto* ctx = (OverlapAuditCtx*)lParam;
    ctx->zOrder++;
    if (hwnd == ctx->targetHwnd) { ctx->seenTarget = true; return TRUE; }
    if (ctx->seenTarget) return FALSE;
    if (!IsWindowVisible(hwnd)) return TRUE;

    RECT r = {};
    if (!GetWindowRect(hwnd, &r) || r.right <= r.left || r.bottom <= r.top) return TRUE;
    if (r.right <= ctx->monRect.left || r.left >= ctx->monRect.right ||
        r.bottom <= ctx->monRect.top || r.top >= ctx->monRect.bottom) return TRUE;

    if (g_fnDwmGetAttr) {
        DWORD cloaked = 0;
        if (SUCCEEDED(g_fnDwmGetAttr(hwnd, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && cloaked != 0) return TRUE;
    }

    ctx->aboveCount++;
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    LONG ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
    g_auditClsW[0] = 0;
    GetClassNameW(hwnd, g_auditClsW, 127);

    const wchar_t* exeBase = L"?";
    g_auditExeW[0] = 0;
    HANDLE hp = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (hp) {
        DWORD sz = 259;
        if (QueryFullProcessImageNameW(hp, 0, g_auditExeW, &sz)) {
            exeBase = g_auditExeW;
            for (const wchar_t* p = g_auditExeW; *p; p++) if (*p == L'\\' || *p == L'/') exeBase = p + 1;
        }
        CloseHandle(hp);
    }
    char clsA[80], exeA[80], msg[320];
    WideToAscii(g_auditClsW, clsA, sizeof(clsA));
    WideToAscii(exeBase, exeA, sizeof(exeA));
    wsprintfA(msg, "Z-ABOVE[%d] hwnd=%p pid=%u exe=%s cls=%s rect=[%d,%d,%d,%d] ex=0x%08x%s",
              ctx->zOrder, hwnd, (UINT)pid, exeA, clsA,
              r.left, r.top, r.right, r.bottom, (UINT)ex,
              (ex & WS_EX_TOPMOST) ? " [TOPMOST]" : "");
    LogRaw(msg);
    return TRUE;
}

static int AuditDesktopOverlaps(HWND hwnd, const char* tag) {
    if (!hwnd) return 0;
    HMONITOR hm = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    MONITORINFOEXW mi = {};
    mi.cbSize = sizeof(mi);
    if (!hm || !GetMonitorInfoW(hm, &mi)) return 0;

    OverlapAuditCtx ctx = {};
    ctx.targetHwnd = hwnd;
    ctx.monRect = mi.rcMonitor;
    EnumWindows(EnumOverlapsCb, (intptr_t)&ctx);

    char msg[160];
    wsprintfA(msg, "Z-Audit(%s): %d visible window(s) above HWND=%p", tag, ctx.aboveCount, hwnd);
    LogRaw(msg);
    return ctx.aboveCount;
}

static int64_t DetectMonitorRefreshPeriodUs(HWND hwnd) {
    if (!hwnd) return 16683;
    HMONITOR hm = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    if (!hm) return 16683;
    MONITORINFOEXW mi = {};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(hm, &mi)) return 16683;
    DEVMODEW dm = {};
    dm.dmSize = sizeof(dm);
    if (!EnumDisplaySettingsW(mi.szDevice, (DWORD)-1, &dm)) return 16683;
    if (dm.dmDisplayFrequency >= 24 && dm.dmDisplayFrequency <= 600) {
        if (dm.dmDisplayFrequency == 59) return 16683;
        return 1000000LL / (int64_t)dm.dmDisplayFrequency;
    }
    return 16683;
}

static UINT DetectMonitorDxgiRotation(HWND hwnd, wchar_t* outDevName, size_t devCap) {
    if (outDevName && devCap) outDevName[0] = 0;
    if (!hwnd) return DXGI_MODE_ROTATION_IDENTITY;
    HMONITOR hm = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    if (!hm) return DXGI_MODE_ROTATION_IDENTITY;
    MONITORINFOEXW mi = {};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(hm, &mi)) return DXGI_MODE_ROTATION_IDENTITY;
    if (outDevName && devCap) CopyStrW(outDevName, devCap, mi.szDevice);
    DEVMODEW dm = {};
    dm.dmSize = sizeof(dm);
    if (!EnumDisplaySettingsW(mi.szDevice, (DWORD)-1, &dm)) return DXGI_MODE_ROTATION_IDENTITY;
    switch (dm.dmDisplayOrientation) {
        case 1:  return DXGI_MODE_ROTATION_ROTATE90;
        case 2:  return DXGI_MODE_ROTATION_ROTATE180;
        case 3:  return DXGI_MODE_ROTATION_ROTATE270;
        default: return DXGI_MODE_ROTATION_IDENTITY;
    }
}

// ----------------------------------------------------------------------------
// Lossless Integer-Texel + Dual-Slice Aspect-Clean Blit Shaders (0.08ms on GPU)
// ----------------------------------------------------------------------------
static const char kRotateHlsl[] =
    "Texture2D<float4> gSrc : register(t0);\n"
    "struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };\n"
    "VSOut VSMain(uint id : SV_VertexID) {\n"
    "    VSOut o;\n"
    "    float2 p = float2((id == 1) ? 3.0 : -1.0, (id == 0) ? 3.0 : -1.0);\n"
    "    o.pos = float4(p, 0.0, 1.0);\n"
    "    o.uv  = float2((p.x + 1.0) * 0.5, (1.0 - p.y) * 0.5);\n"
    "    return o;\n"
    "}\n"
    "float4 SampleClean(float2 uv) {\n"
    "    uint w, h;\n"
    "    gSrc.GetDimensions(w, h);\n"
    "    float2 tc = uv * float2(w, h) - 0.5;\n"
    "    float2 fl = floor(tc);\n"
    "    float2 f  = tc - fl;\n"
    "    int2 mx   = int2(int(w) - 1, int(h) - 1);\n"
    "    int2 i0   = clamp(int2(fl), int2(0, 0), mx);\n"
    "    int2 i1   = min(i0 + int2(1, 1), mx);\n"
    "    float4 c00 = gSrc.Load(int3(i0.x, i0.y, 0));\n"
    "    float4 c10 = gSrc.Load(int3(i1.x, i0.y, 0));\n"
    "    float4 c01 = gSrc.Load(int3(i0.x, i1.y, 0));\n"
    "    float4 c11 = gSrc.Load(int3(i1.x, i1.y, 0));\n"
    "    return lerp(lerp(c00, c10, f.x), lerp(c01, c11, f.x), f.y);\n"
    "}\n"
    "float4 PSMain270(VSOut i) : SV_Target {\n"
    "    uint w, h; gSrc.GetDimensions(w, h);\n"
    "    int2 dst = int2(i.pos.xy);\n"
    "    return gSrc.Load(int3(dst.y, int(h) - 1 - dst.x, 0));\n"
    "}\n"
    "float4 PSMain90(VSOut i) : SV_Target {\n"
    "    uint w, h; gSrc.GetDimensions(w, h);\n"
    "    int2 dst = int2(i.pos.xy);\n"
    "    return gSrc.Load(int3(int(w) - 1 - dst.y, dst.x, 0));\n"
    "}\n"
    "float4 PSLeft0(VSOut i)   : SV_Target { return SampleClean(float2(i.uv.x * 0.5, i.uv.y)); }\n"
    "float4 PSLeft270(VSOut i) : SV_Target { return SampleClean(float2(i.uv.y * 0.5, 1.0 - i.uv.x)); }\n"
    "float4 PSLeft90(VSOut i)  : SV_Target { return SampleClean(float2((1.0 - i.uv.y) * 0.5, i.uv.x)); }\n"
    "float4 PSRight0(VSOut i)  : SV_Target { return SampleClean(float2(0.5 + i.uv.x * 0.5, i.uv.y)); }\n";

struct SliceShaderBank {
    IUnknownExact* psLeft0;
    IUnknownExact* psLeft90;
    IUnknownExact* psLeft270;
    IUnknownExact* psRight0;
};

static bool CompileRotateShaders(
    IUnknownExact* d3dDev,
    IUnknownExact** outVS,
    IUnknownExact** outPS90,
    IUnknownExact** outPS270,
    SliceShaderBank* outSlice = nullptr)
{
    *outVS = *outPS90 = *outPS270 = nullptr;
    if (outSlice) memset(outSlice, 0, sizeof(*outSlice));
    static PFN_D3DCompile fnCompile = nullptr;
    if (!fnCompile) {
        HMODULE hComp = LoadLibraryW(L"d3dcompiler_47.dll");
        if (hComp) fnCompile = (PFN_D3DCompile)GetProcAddress(hComp, "D3DCompile");
    }
    if (!fnCompile) { LogRaw("RotateShaders: d3dcompiler_47.dll unavailable."); return false; }

    SIZE_T srcLen = sizeof(kRotateHlsl) - 1;
    auto compilePS = [&](const char* entry, IUnknownExact** outPS) -> bool {
        ID3DBlob *blob = nullptr, *err = nullptr;
        HRESULT hr = fnCompile(kRotateHlsl, srcLen, "SinmaiRot.hlsl", nullptr, nullptr, entry, "ps_4_0", 0, 0, &blob, &err);
        if (err) err->Release();
        bool ok = false;
        if (SUCCEEDED(hr) && blob) {
            auto fnCreatePS = (PFN_D3D11CreatePS)GetVTable(d3dDev)[15];
            ok = SUCCEEDED(fnCreatePS(d3dDev, blob->GetBufferPointer(), blob->GetBufferSize(), nullptr, outPS)) && *outPS;
        }
        if (blob) blob->Release();
        return ok;
    };

    ID3DBlob *vsBlob = nullptr, *errBlob = nullptr;
    HRESULT hr1 = fnCompile(kRotateHlsl, srcLen, "SinmaiRot.hlsl", nullptr, nullptr, "VSMain", "vs_4_0", 0, 0, &vsBlob, &errBlob);
    if (errBlob) { errBlob->Release(); errBlob = nullptr; }

    bool ok = false;
    if (SUCCEEDED(hr1) && vsBlob) {
        auto fnCreateVS = (PFN_D3D11CreateVS)GetVTable(d3dDev)[12];
        ok = SUCCEEDED(fnCreateVS(d3dDev, vsBlob->GetBufferPointer(), vsBlob->GetBufferSize(), nullptr, outVS)) && *outVS &&
             compilePS("PSMain90", outPS90) &&
             compilePS("PSMain270", outPS270);
        if (ok && outSlice) {
            ok = compilePS("PSLeft0", &outSlice->psLeft0) &&
                 compilePS("PSLeft90", &outSlice->psLeft90) &&
                 compilePS("PSLeft270", &outSlice->psLeft270) &&
                 compilePS("PSRight0", &outSlice->psRight0);
        }
    }
    if (vsBlob) vsBlob->Release();

    if (!ok) {
        if (*outVS)    { (*outVS)->Release();    *outVS = nullptr; }
        if (*outPS90)  { (*outPS90)->Release();  *outPS90 = nullptr; }
        if (*outPS270) { (*outPS270)->Release(); *outPS270 = nullptr; }
        if (outSlice) {
            if (outSlice->psLeft0)   { outSlice->psLeft0->Release();   outSlice->psLeft0 = nullptr; }
            if (outSlice->psLeft90)  { outSlice->psLeft90->Release();  outSlice->psLeft90 = nullptr; }
            if (outSlice->psLeft270) { outSlice->psLeft270->Release(); outSlice->psLeft270 = nullptr; }
            if (outSlice->psRight0)  { outSlice->psRight0->Release();  outSlice->psRight0 = nullptr; }
        }
        LogRaw("RotateShaders: compile or CreateShader failed.");
    }
    return ok;
}

// ----------------------------------------------------------------------------
// Dedicated Singularity Portal Thread (pure Win32 UI + Display Mode owner!)
// Touches ZERO D3D11/DXGI COM interfaces -> 100% zero deadlock!
// ----------------------------------------------------------------------------
struct PortalThreadParams {
    HWND          unityHwnd;
    wchar_t       devName[32];
    UINT          origRot;      // DXGI_MODE_ROTATION_ROTATE90 (2) or ROTATE270 (4)
    volatile LONG wndReady;     // 0=init, 1=ready, -1=failed
    volatile LONG cancelReq;    // 1=teardown requested before or after window creation
    volatile LONG refCount;     // refcounted lifetime (swapchain + worker thread -> zero UAF on timeout!)
    HWND          portalHwnd;
    UINT          portalW;
    UINT          portalH;
    UINT64        coveredAt;
    UINT64        switchedAt;
};

static void ReleasePortalParams(PortalThreadParams* p) {
    if (!p) return;
    if (__sync_sub_and_fetch(&p->refCount, 1) == 0) {
        delete p;
    }
}

static HWND g_portalForwardUnity = nullptr;

// Rotation can cause an app bar to re-create its topmost window a few seconds
// after the portal is visible. A covered strip forces repeated desktop composition.
// Check geometry only on the portal worker and only while the game has focus.
// Never hide, resize, activate or otherwise modify the other process's window.
static bool CoversPortalEdge(HWND other, const RECT& p) {
    if (!IsWindowVisible(other) || IsIconic(other)) return false;
    const LONG ex = GetWindowLongW(other, -20 /* GWL_EXSTYLE */);
    if ((ex & 0x88) != 0x88) return false; // WS_EX_TOPMOST | WS_EX_TOOLWINDOW
    RECT r = {};
    if (!GetWindowRect(other, &r)) return false;
    const LONG w = p.right-p.left, h = p.bottom-p.top;
    const LONG rw = r.right-r.left, rh = r.bottom-r.top;
    if (w<=0 || h<=0 || rw<=0 || rh<=0) return false;
    bool horizontal = r.left==p.left && r.right==p.right && rh<=h/6 && (r.top==p.top || r.bottom==p.bottom);
    bool vertical = r.top==p.top && r.bottom==p.bottom && rw<=w/6 && (r.left==p.left || r.right==p.right);
    return horizontal || vertical;
}

static void EnsurePortalAboveUnity(HWND hwnd, bool forceRaise) {
    if (!hwnd) return;
    if (g_portalForwardUnity && IsIconic(g_portalForwardUnity) != FALSE) return;

    bool visible = (IsWindowVisible(hwnd) != FALSE);
    bool unityAbove = false;
    bool edgeAbove = false;
    static UINT64 lastEdgeRaise = 0;
    RECT bounds = {};
    const bool checkEdges = visible && !forceRaise && AmePulseIsOurProcessForeground() &&
                            GetTickCount64()-lastEdgeRaise >= 3000 && GetWindowRect(hwnd, &bounds);
    if (g_portalForwardUnity) {
        HWND prev = GetWindow(hwnd, GW_HWNDPREV);
        for (int steps = 0; prev && steps < 64; steps++) {
            if (prev == g_portalForwardUnity) {
                unityAbove = true;
                break;
            }
            if (checkEdges && !edgeAbove && CoversPortalEdge(prev,bounds)) edgeAbove = true;
            prev = GetWindow(prev, GW_HWNDPREV);
        }
    }

    if (!visible) {
        ShowWindow(hwnd, 8 /* SW_SHOWNA */);
    }
    if (!visible || unityAbove || edgeAbove || forceRaise) {
        BOOL raised = SetWindowPos(hwnd, (HWND)(intptr_t)-1 /* HWND_TOPMOST */, 0, 0, 0, 0,
                     SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
        if (edgeAbove) {
            lastEdgeRaise = GetTickCount64();
            LogRaw(raised ? "Singularity: cleared edge bar overlap on foreground portal"
                          : "Singularity: unable to restore foreground portal order");
        }
        if (!visible || unityAbove) {
            UINT64 nowMs = GetTickCount64();
            if (nowMs - g_lastZHealLogMs >= 5000) {
                g_lastZHealLogMs = nowMs;
                LogFlush(!visible
                    ? "Singularity Z-HEAL: Portal became hidden -> restored SW_SHOWNA + TOPMOST"
                    : "Singularity Z-HEAL: Unity HWND jumped above Portal -> restored Portal TOPMOST");
            }
        }
    }
}

static void RevalidatePortal(HWND hwnd);

static UINT g_portalLiveOrigRot = DXGI_MODE_ROTATION_ROTATE270;

static intptr_t WINAPI PortalWndProc(HWND hwnd, UINT msg, uintptr_t wParam, intptr_t lParam) {
    // Taken touches stop here: DefWindowProc would promote them to mouse clicks and press-and-hold right clicks.
    if (HandlePortalPointerMsg(0, hwnd, msg, wParam, lParam, g_portalLiveOrigRot)) return 0;
    if (msg == WM_APP_PORTAL_QUIT || msg == WM_CLOSE) {
        if (msg == WM_CLOSE && g_portalForwardUnity) PostMessageW(g_portalForwardUnity, WM_CLOSE, 0, 0);
        PostQuitMessage(0); // worker restores the mode before relinquishing the surface
        return 0;
    }
    const bool resumed=msg==0x0218u /* WM_POWERBROADCAST */ && (wParam==18 || wParam==7);
    if (msg==WM_DISPLAYCHANGE || resumed) {
        RevalidatePortal(hwnd);
        return resumed ? TRUE : 0;
    }
    if (msg==WM_APP_PORTAL_RAISE || msg==WM_TIMER) {
        if (msg==WM_TIMER && g_portalMissingSince) RevalidatePortal(hwnd);
        if (!g_portalMissingSince && g_displayRotatedByUs==1) EnsurePortalAboveUnity(hwnd,false);
        return 0;
    }
    if (msg == WM_DESTROY) {
        KillTimer(hwnd, 1);
        KillTimer(hwnd,2);
        g_portalHwndLive = nullptr;
        PostQuitMessage(0);
        return 0;
    }
    if ((msg == WM_KEYDOWN || msg == WM_KEYUP || msg == WM_CHAR) && g_portalForwardUnity) {
        PostMessageW(g_portalForwardUnity, msg, wParam, lParam);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

static wchar_t g_wdCmd[640];

static void AppendU64DecW(wchar_t* dst, size_t cap, UINT64 v) {
    wchar_t tmp[24];
    int n = 0;
    if (v == 0) { tmp[n++] = L'0'; }
    else { while (v > 0 && n < 23) { tmp[n++] = (wchar_t)(L'0' + (v % 10)); v /= 10; } }
    size_t d = StrLenW(dst);
    while (n > 0 && d + 1 < cap) dst[d++] = tmp[--n];
    dst[d] = 0;
}

static bool SpawnRestoreWatchdog(const wchar_t* devName, UINT origOrient, UINT origW, UINT origH, UINT origHz) {
    EnterCriticalSection(&g_cs);
    HANDLE hInheritable = nullptr;
    BOOL dupOk = DuplicateHandle(
        GetCurrentProcess(), GetCurrentProcess(),
        GetCurrentProcess(), &hInheritable,
        0x00100000u /* SYNCHRONIZE */, TRUE /* bInheritHandle */, 0);

    g_wdCmd[0] = 0;
    AppendStrW(g_wdCmd, 639, L"\"");
    AppendStrW(g_wdCmd, 639, g_ameRuntimeDirW);
    AppendStrW(g_wdCmd, 639, L"ame_watchdog.exe\" ");
    if (dupOk && hInheritable) {
        AppendStrW(g_wdCmd, 639, L"H:");
        AppendU64DecW(g_wdCmd, 639, (UINT64)(uintptr_t)hInheritable);
        AppendStrW(g_wdCmd, 639, L" ");
    } else {
        AppendU64DecW(g_wdCmd, 639, (UINT64)GetCurrentProcessId());
        AppendStrW(g_wdCmd, 639, L" ");
    }
    char argsA[128];
    wsprintfA(argsA, "%u %u %u %u ", origOrient, origW, origH, origHz);
    wchar_t argsW[128];
    int k = 0; while (argsA[k] && k < 127) { argsW[k] = (wchar_t)argsA[k]; k++; } argsW[k] = 0;
    AppendStrW(g_wdCmd, 639, argsW);
    AppendStrW(g_wdCmd, 639, devName);
    AppendStrW(g_wdCmd,639,L" ");
    AppendU64DecW(g_wdCmd,639,g_savedMonitorKey);

    STARTUPINFOW si = {}; si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};
    BOOL ok = CreateProcessW(
        nullptr, g_wdCmd, nullptr, nullptr,
        (dupOk && hInheritable) ? TRUE : FALSE,
        0x08000000u /* CREATE_NO_WINDOW */,
        nullptr, g_ameRuntimeDirW, &si, &pi);
    if (hInheritable) CloseHandle(hInheritable);
    if (ok) {
        if (pi.hThread) CloseHandle(pi.hThread);
        if (pi.hProcess) CloseHandle(pi.hProcess);
    }
    LeaveCriticalSection(&g_cs);

    char msg[200];
    wsprintfA(msg, "Singularity Watchdog spawned ok=%d pid=%u mode=%s (armed BEFORE unrotate)",
              ok ? 1 : 0, (UINT)pi.dwProcessId, (dupOk && hInheritable) ? "INHERIT_HANDLE" : "PID");
    LogRaw(msg);
    return ok != FALSE;
}

// Use one opaque HWND from the last portrait desktop refresh through the
// first rotated frame. A second topmost window would cost independent flip.
struct PortalBounds {
    const wchar_t* name;
    RECT target, cover;
    bool matched;
};

static bool ContainsPortalRect(const RECT& outer, const RECT& inner) {
    return outer.left <= inner.left && outer.top <= inner.top &&
           outer.right >= inner.right && outer.bottom >= inner.bottom;
}

static BOOL WINAPI CheckPortalMonitor(HMONITOR hm, HANDLE, RECT*, intptr_t context) {
    auto& b = *(PortalBounds*)context;
    MONITORINFOEXW mi = {};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(hm, &mi)) return FALSE;
    const RECT& r = mi.rcMonitor;
    if (StrEqNoCaseW(b.name, mi.szDevice)) {
        if (b.matched || !ContainsPortalRect(r, b.target) || !ContainsPortalRect(b.target, r))
            return FALSE;
        b.matched = true;
        return TRUE;
    }
    return r.left >= b.cover.right || r.top >= b.cover.bottom ||
           r.right <= b.cover.left || r.bottom <= b.cover.top;
}

static bool PortalBoundsSafe(PortalBounds& b) {
    using EnumProc = BOOL (WINAPI*)(HMONITOR, HANDLE, RECT*, intptr_t);
    using EnumMonitors = BOOL (WINAPI*)(HANDLE, RECT*, EnumProc, intptr_t);
    auto enumerate = (EnumMonitors)GetProcAddress(GetModuleHandleW(L"user32.dll"), "EnumDisplayMonitors");
    b.matched = false;
    return enumerate && enumerate(nullptr, nullptr, CheckPortalMonitor, (intptr_t)&b) && b.matched;
}

static RECT ModeRect(const DEVMODEW& dm) {
    return {dm.dmPositionX, dm.dmPositionY,
            dm.dmPositionX + (LONG)dm.dmPelsWidth, dm.dmPositionY + (LONG)dm.dmPelsHeight};
}

static bool ShowPortalSurface(HWND hwnd, const RECT& r) {
    const UINT flags = SWP_NOACTIVATE | 0x0040u /* SHOWWINDOW */ | 0x0100u /* NOCOPYBITS */;
    RECT actual = {};
    if (!SetWindowPos(hwnd, (HWND)(intptr_t)-1, r.left, r.top, r.right-r.left, r.bottom-r.top, flags)
        || !UpdateWindow(hwnd) || !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, &actual)
        || !ContainsPortalRect(actual, r) || !ContainsPortalRect(r, actual)) return false;
    DWORD cloaked = 0;
    return !g_fnDwmGetAttr ||
           (SUCCEEDED(g_fnDwmGetAttr(hwnd, DWMWA_CLOAKED, &cloaked, sizeof(cloaked))) && !cloaked);
}

// Runs on the window owner only. Never enumerate monitors on the render
// thread. Do not raise an orphaned fullscreen surface over another desktop.
static void RevalidatePortal(HWND hwnd) {
    if (hwnd!=g_portalHwndLive || g_displayRotatedByUs!=1) return;
    DEVMODEW now={};
    const auto state=ReadOwnedDisplay(now);
    if (state==AmeDisplayState::Temporary) {
        const RECT r=ModeRect(now);
        PortalBounds b={g_savedDevName,r,r,false};
        RECT current={};
        if (PortalBoundsSafe(b) && GetWindowRect(hwnd,&current)) {
            const bool same=ContainsPortalRect(r,current) && ContainsPortalRect(current,r);
            if ((!g_portalMissingSince && same) || ShowPortalSurface(hwnd,r)) {
                if (g_portalMissingSince || !same) {
                    KillTimer(hwnd,2);
                    g_portalMissingSince=0;
                    __atomic_fetch_add(&g_timeline.displayRecoveries,1u,__ATOMIC_RELAXED);
                    LogRaw("Singularity: same monitor verified, portal bounds restored");
                }
                return;
            }
        }
    }
    const UINT64 time=GetTickCount64();
    if (!g_portalMissingSince) {
        g_portalMissingSince=time;
        ShowWindow(hwnd,0);
        SetTimer(hwnd,2,200,nullptr);
        LogRaw("Singularity: target unavailable, waiting for the original display");
    } else if (time-g_portalMissingSince>=3000) {
        KillTimer(hwnd,2);
        LogRaw("Singularity: target did not return, releasing portal");
        PostQuitMessage(0);
    }
}

static HWND CreatePortalCover(const RECT& r) {
    using StockProc = HANDLE (WINAPI*)(int);
    using FlushProc = HRESULT (WINAPI*)();
    auto stock = (StockProc)GetProcAddress(GetModuleHandleW(L"gdi32.dll"), "GetStockObject");
    auto flush = (FlushProc)GetProcAddress(GetModuleHandleW(L"dwmapi.dll"), "DwmFlush");
    if (!stock || !flush) return nullptr;
    WNDCLASSEXW wc = {};
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = PortalWndProc;
    wc.hInstance = g_hSelf;
    wc.hbrBackground = stock(4 /* BLACK_BRUSH */);
    wc.lpszClassName = L"SinmaiSingularityPortalClass";
    if (!wc.hbrBackground || (!RegisterClassExW(&wc) && GetLastError() != 1410 /* CLASS_ALREADY_EXISTS */))
        return nullptr;
    HWND hwnd = CreateWindowExW(WS_EX_TOPMOST | WS_EX_NOACTIVATE, wc.lpszClassName,
        L"AmeLauncher", 0x80000000u /* WS_POPUP */, r.left, r.top, r.right-r.left, r.bottom-r.top,
        nullptr, nullptr, g_hSelf, nullptr);
    if (!hwnd) return nullptr;
    if (!ShowPortalSurface(hwnd, r) || FAILED(flush())) {
        DestroyWindow(hwnd);
        return nullptr;
    }
    return hwnd;
}

static bool StartPortalSurface(PortalThreadParams* p, HWND& hwnd) {
    DEVMODEW orig = {};
    orig.dmSize = sizeof(orig);
    if (p->cancelReq || !EnumDisplaySettingsW(p->devName, (DWORD)-1, &orig) ||
        (orig.dmDisplayOrientation != 1 && orig.dmDisplayOrientation != 3) ||
        orig.dmDisplayOrientation + 1 != p->origRot || orig.dmPelsHeight <= orig.dmPelsWidth ||
        !g_cfg.targetDisplay[0] || !StrEqNoCaseW(p->devName, g_cfg.targetDisplay)) {
        LogRaw("Singularity: display changed before handoff; keeping desktop intact");
        return false;
    }
    PortalBounds bounds = {p->devName, ModeRect(orig), ModeRect(orig), false};
    // Include the future landscape area in the first paint. On a monitor left
    // of the primary, keep its right edge anchored. Never shade a neighbour.
    if (bounds.target.right <= 0) bounds.cover.left = bounds.target.right - (LONG)orig.dmPelsHeight;
    else bounds.cover.right = bounds.target.left + (LONG)orig.dmPelsHeight;
    DEVMODEW land = orig;
    land.dmDisplayOrientation = 0;
    land.dmPelsWidth = orig.dmPelsHeight;
    land.dmPelsHeight = orig.dmPelsWidth;
    land.dmFields = 0x00000080u | 0x00080000u | 0x00100000u | 0x00400000u;
    if (!PortalBoundsSafe(bounds) || ChangeDisplaySettingsExW(p->devName, &land, nullptr, 2 /* CDS_TEST */, nullptr) != 0) {
        LogRaw("Singularity: unsafe coverage or unsupported mode; leaving display alone");
        return false;
    }
    const UINT64 identity=AmeMonitorKey(p->devName);
    if (!identity) {
        LogRaw("Singularity: monitor identity is ambiguous, leaving desktop intact");
        return false;
    }
    g_savedMonitorKey=identity;
    CopyStrW(g_savedDevName, 32, p->devName);
    g_savedDm = orig;
    g_shieldOrigW = orig.dmPelsWidth;
    g_shieldOrigH = orig.dmPelsHeight;
    if (p->cancelReq || !SpawnRestoreWatchdog(p->devName, orig.dmDisplayOrientation,
            orig.dmPelsWidth, orig.dmPelsHeight, orig.dmDisplayFrequency)) {
        LogRaw("Singularity: no restore watchdog; leaving display alone");
        return false;
    }
    if (p->cancelReq) return false;
    hwnd = CreatePortalCover(bounds.cover);
    if (!hwnd) {
        LogRaw("Singularity: failed to paint cover; leaving display alone");
        return false;
    }
    p->coveredAt = GetTickCount64();
    char devA[32], msg[240];
    WideToAscii(p->devName, devA, sizeof(devA));
    wsprintfA(msg, "Singularity: cover ready %s rect=[%d,%d,%d,%d] DwmFlush=OK", devA,
              bounds.cover.left, bounds.cover.top, bounds.cover.right, bounds.cover.bottom);
    LogRaw(msg);
    if (p->cancelReq || !PortalBoundsSafe(bounds) || AmeMonitorKey(p->devName)!=identity) return false;
    g_shieldTransitioning = 1;
    InstallUnityShield(p->unityHwnd);
    if (!g_shieldActive || g_shieldedUnityHwnd != p->unityHwnd || p->cancelReq) return false;
    LONG rc = ChangeDisplaySettingsExW(p->devName, &land, nullptr, 0, nullptr);
    if (rc == 0) g_displayRotatedByUs = 1;
    p->switchedAt = GetTickCount64();
    wsprintfA(msg, "SINGULARITY UNROTATE: %s %ux%u(o=%u) -> %ux%u(o=0)@%uHz rc=%d",
              devA, (UINT)orig.dmPelsWidth, (UINT)orig.dmPelsHeight, (UINT)orig.dmDisplayOrientation,
              (UINT)land.dmPelsWidth, (UINT)land.dmPelsHeight, (UINT)land.dmDisplayFrequency, (int)rc);
    LogRaw(msg);
    if (rc != 0) return false;

    // The mode and monitor APIs can settle on different refreshes. Wait for
    // matching geometry, not a fixed sleep. The cover stays up on rollback.
    do {
        if (p->cancelReq || g_displayRotatedByUs != 1) return false;
        DEVMODEW current = {};
        current.dmSize = sizeof(current);
        if (ReadOwnedDisplay(current)==AmeDisplayState::Temporary) {
            bounds.target = ModeRect(current);
            if (ContainsPortalRect(bounds.cover, bounds.target) && PortalBoundsSafe(bounds)) {
                const RECT& r = bounds.target;
                if (!ShowPortalSurface(hwnd, r) || p->cancelReq) return false;
                p->portalW = current.dmPelsWidth;
                p->portalH = current.dmPelsHeight;
                wsprintfA(msg, "SINGULARITY PORTAL LIVE: hPortal=%p rect=[%d,%d,%d,%d] (%ux%u, rot=1) switchMs=%u",
                          hwnd, r.left, r.top, r.right, r.bottom, p->portalW, p->portalH,
                          (UINT)(GetTickCount64()-p->switchedAt));
                LogRaw(msg);
                return true;
            }
        }
        Sleep(10);
    } while (GetTickCount64()-p->switchedAt < 1200);
    LogRaw("Singularity: target geometry did not settle; restoring portrait");
    return false;
}

static DWORD WINAPI SingularityPortalThreadProc(void* lpParam) {
    auto* p = (PortalThreadParams*)lpParam;
    if (!p) return 1;
    HWND hwnd = nullptr;
    bool ready = StartPortalSurface(p, hwnd);
    g_shieldTransitioning = 0;
    if (ready && !p->cancelReq) {
        g_portalForwardUnity = p->unityHwnd;
        g_portalLiveOrigRot = p->origRot;
        g_portalMissingSince=0;
        g_portalHwndLive = hwnd;
        SetTimer(hwnd, 1, 1000, nullptr);
        p->portalHwnd = hwnd;
        __atomic_store_n(&p->wndReady, 1, __ATOMIC_SEQ_CST);
        AuditDesktopOverlaps(hwnd, "SingularityPortal");
        WIN32_MSG msg;
        while (!__atomic_load_n(&p->cancelReq, __ATOMIC_SEQ_CST) && GetMessageW(&msg, nullptr, 0, 0) > 0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    RestoreDisplayOrientationOnce(ready ? "PortalClosed" : "PortalInitFail");
    if (hwnd && (!ready || g_portalHwndLive == hwnd || !p->portalHwnd)) DestroyWindow(hwnd);
    if (g_dualPlan.dualScreen) ClearPortalFingers(0);   // a finger resting on the portal never gets its WM_POINTERUP now
    g_portalForwardUnity = nullptr;
    __atomic_store_n(&p->wndReady, -1, __ATOMIC_RELEASE);
    ReleasePortalParams(p);
    return ready ? 0 : 1;
}

// The portal window already checks its order on a timer and on focus.
// A successful post covers one uninterrupted non-minimized occlusion.
struct AmePortalOcclusion {
    bool posted=false;
    bool needsRaise(HRESULT result, bool minimized) {
        if (minimized || result!=DXGI_STATUS_OCCLUDED) {
            posted=false;
            return false;
        }
        return !posted;
    }
};

// ----------------------------------------------------------------------------
// Dedicated Dual-Screen 2P Portal Thread (pure Win32 UI owner for Monitor 2)
// ----------------------------------------------------------------------------
struct DualSecondThreadParams {
    HWND          unityHwnd;
    RECT          targetRect;
    bool          offscreen;
    volatile LONG wndReady;     // 0=init, 1=ready, -1=failed
    volatile LONG cancelReq;    // 1=teardown requested
    volatile LONG refCount;     // 2: swapchain + worker thread
    HWND          portalHwnd;
    UINT          portalW;
    UINT          portalH;
};

static void ReleaseDualSecondParams(DualSecondThreadParams* p) {
    if (!p) return;
    if (__sync_sub_and_fetch(&p->refCount, 1) == 0) delete p;
}

static HWND g_secondForwardUnity = nullptr;

static intptr_t WINAPI DualSecondWndProc(HWND hwnd, UINT msg, uintptr_t wParam, intptr_t lParam) {
    if (HandlePortalPointerMsg(1, hwnd, msg, wParam, lParam, DXGI_MODE_ROTATION_IDENTITY)) return 0;
    if (msg == WM_GETMINMAXINFO && lParam) {
        auto* mmi = (MINMAXINFO*)lParam;
        mmi->ptMaxSize.x = 16384;
        mmi->ptMaxSize.y = 16384;
        mmi->ptMaxTrackSize.x = 16384;
        mmi->ptMaxTrackSize.y = 16384;
        return 0;
    }
    if (msg == WM_APP_PORTAL_QUIT) {
        PostQuitMessage(0);
        return 0;
    }
    if (msg == WM_CLOSE) {
        if (g_secondForwardUnity) PostMessageW(g_secondForwardUnity, WM_CLOSE, 0, 0);
        PostQuitMessage(0);
        return 0;
    }
    if (msg == WM_DESTROY) {
        g_secondPortalHwndLive = nullptr;
        PostQuitMessage(0);
        return 0;
    }
    if ((msg == WM_KEYDOWN || msg == WM_KEYUP || msg == WM_CHAR) && g_secondForwardUnity) {
        PostMessageW(g_secondForwardUnity, msg, wParam, lParam);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

static DWORD WINAPI DualSecondPortalThreadProc(void* lpParam) {
    auto* p = (DualSecondThreadParams*)lpParam;
    if (!p) return 1;
    using StockProc = HANDLE (WINAPI*)(int);
    auto stock = (StockProc)GetProcAddress(GetModuleHandleW(L"gdi32.dll"), "GetStockObject");
    HWND hwnd = nullptr;
    if (!p->cancelReq && stock) {
        WNDCLASSEXW wc = {};
        wc.cbSize = sizeof(wc);
        wc.lpfnWndProc = DualSecondWndProc;
        wc.hInstance = g_hSelf;
        wc.hbrBackground = stock(4 /* BLACK_BRUSH */);
        wc.lpszClassName = L"SinmaiDualSecondPortalClass";
        if (wc.hbrBackground && (RegisterClassExW(&wc) || GetLastError() == 1410)) {
            const RECT& r = p->targetRect;
            int w = (int)(r.right - r.left), h = (int)(r.bottom - r.top);
            DWORD exStyle = WS_EX_NOACTIVATE | (p->offscreen ? 0u : WS_EX_TOPMOST);
            hwnd = CreateWindowExW(exStyle, wc.lpszClassName, L"AmeLauncher - 2P",
                                   0x80000000u /* WS_POPUP */, r.left, r.top, w, h,
                                   nullptr, nullptr, g_hSelf, nullptr);
            if (hwnd) {
                ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);
                SetWindowPos(hwnd, p->offscreen ? nullptr : (HWND)(intptr_t)-1,
                             r.left, r.top, w, h, SWP_NOACTIVATE | 0x0040u /* SHOWWINDOW */);
                UpdateWindow(hwnd);
                p->portalW = (UINT)w;
                p->portalH = (UINT)h;
            }
        }
    }
    if (hwnd && !p->cancelReq) {
        g_secondForwardUnity = p->unityHwnd;
        g_secondPortalHwndLive = hwnd;
        p->portalHwnd = hwnd;
        __atomic_store_n(&p->wndReady, 1, __ATOMIC_SEQ_CST);
        WIN32_MSG msg;
        while (!__atomic_load_n(&p->cancelReq, __ATOMIC_SEQ_CST) && GetMessageW(&msg, nullptr, 0, 0) > 0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    if (hwnd) DestroyWindow(hwnd);
    g_secondPortalHwndLive = nullptr;
    g_secondForwardUnity = nullptr;
    ClearPortalFingers(1);
    // Also after WM_CLOSE/WM_DESTROY: the render thread then releases the 2P swap chain instead of
    // presenting into a window that no longer exists.
    __atomic_store_n(&p->wndReady, -1, __ATOMIC_SEQ_CST);
    ReleaseDualSecondParams(p);
    return 0;
}

// ----------------------------------------------------------------------------
// ShadowFlipSwapChain: Project Singularity v4.0
// ----------------------------------------------------------------------------
class ShadowFlipSwapChain final : public IDXGISwapChain3 {
public:
    ShadowFlipSwapChain(
        IDXGISwapChain1* realSc,
        IUnknownExact*   d3dDevice,
        IUnknownExact*   d3dCtx,
        IUnknownExact*   shadowTex,
        IUnknownExact*   resolveTex,
        IUnknownExact*   shadowSrv,
        IUnknownExact*   rotVS,
        IUnknownExact*   rotPS90,
        IUnknownExact*   rotPS270,
        UINT             /*preRot*/,
        UINT             swapW,
        UINT             swapH,
        const DXGI_SWAP_CHAIN_DESC& origDesc,
        DXGI_FORMAT      realFormat,
        bool             tearingSupported,
        bool             useWaitable,
        HANDLE           waitableHandle)
        : m_refCount(1)
        , m_real(realSc)
        , m_real2(nullptr)
        , m_real3(nullptr)
        , m_device(d3dDevice)
        , m_ctx(d3dCtx)
        , m_shadowTex(shadowTex)
        , m_resolveTex(resolveTex)
        , m_shadowSrv(shadowSrv)
        , m_cachedBackRtv(nullptr)
        , m_rotVS(rotVS)
        , m_rotPS90(rotPS90)
        , m_rotPS270(rotPS270)
        , m_swapW(swapW)
        , m_swapH(swapH)
        , m_origDesc(origDesc)
        , m_realFormat(realFormat)
        , m_tearingSupported(tearingSupported)
        , m_useWaitable(useWaitable)
        , m_waitable(waitableHandle)
        , m_hiResTimer(nullptr)
        , m_isFullscreen(FALSE)
        , m_portalParams(nullptr)
        , m_portalThread(nullptr)
        , m_portalSc(nullptr)
        , m_portalRtv(nullptr)
        , m_portalWaitable(nullptr)
        , m_portalActive(false)
        , m_portalLaunched(false)
        , m_portalOrigRot(DXGI_MODE_ROTATION_ROTATE270)
        , m_portalBadStreak(0)
        , m_lastPortalErrLogMs(0)
        , m_kmtAdapter(0)
        , m_kmtVidPn(0)
        , m_lastKmtRefreshMs(0)
        , m_renderThreadBoostedTid(0)
        , m_frameCount(0)
        , m_lastFlipQpc(0)
        , m_lastReturnQpc(0)
        , m_modePeriodUs(DetectMonitorRefreshPeriodUs(origDesc.OutputWindow))
        , m_estPeriodUs(m_modePeriodUs)
        , m_peakWorkUs(4500)
        , m_jitCooldown(0)
        , m_winFrames(0)
        , m_sumPresentUs(0)
        , m_sumWorkUs(0)
        , m_sumJitUs(0)
        , m_sumIntervalUs(0)
        , m_maxIntervalUs(0)
        , m_gt20(0), m_gt25(0), m_gt30(0)
        , m_lastFlipSL(0), m_lastFlipInVB(0)
        , m_statSamples(0), m_statSumQpcUs(0), m_statMaxQpcUs(0)
        , m_statGt25(0), m_statRefreshSkips(0)
    {
        m_kmtDevName[0] = 0;
        InitializeCriticalSection(&m_lock);
        if (m_real) {
            m_real->QueryInterface(IID_IDXGISwapChain2, (void**)&m_real2);
            m_real->QueryInterface(IID_IDXGISwapChain3, (void**)&m_real3);
        }
        if (m_device) m_device->AddRef();
        m_metrics.setup(m_device);
        if (m_ctx) m_ctx->AddRef();

        m_hiResTimer = CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        RebuildCachedBackRtv();
        RefreshKmtMonitorBinding(m_origDesc.OutputWindow, true);

        if (m_useWaitable && m_waitable && (g_cfg.pacer == PACER_WAITABLE || g_cfg.pacer == PACER_SINGULARITY) && g_cfg.drainInitialToken) {
            for (int i = 0; i < 4; i++) {
                if (WaitForSingleObjectEx(m_waitable, 0, FALSE) != 0) break;
            }
        }
    }

    ~ShadowFlipSwapChain() {
        EnterCriticalSection(&m_lock);
        m_metrics.release();
        TeardownDualSecondPortal();
        TeardownSingularityPortal();
        g_dualCanvasLocked = 0;
        AtomicDec(&g_exoVideoActive);
        CloseKmtAdapter();
        if (m_cachedBackRtv) { m_cachedBackRtv->Release(); m_cachedBackRtv = nullptr; }
        if (m_shadowSrv)     { m_shadowSrv->Release();     m_shadowSrv = nullptr; }
        if (m_resolveTex)    { m_resolveTex->Release();    m_resolveTex = nullptr; }
        if (m_shadowTex)     { m_shadowTex->Release();     m_shadowTex = nullptr; }
        ReleaseSliceShaders();
        if (m_rotPS270)      { m_rotPS270->Release();      m_rotPS270 = nullptr; }
        if (m_rotPS90)       { m_rotPS90->Release();       m_rotPS90 = nullptr; }
        if (m_rotVS)         { m_rotVS->Release();         m_rotVS = nullptr; }
        if (m_hiResTimer)    { CloseHandle(m_hiResTimer);  m_hiResTimer = nullptr; }
        if (m_waitable)      { CloseHandle(m_waitable);    m_waitable = nullptr; }
        if (m_real3)         { m_real3->Release();         m_real3 = nullptr; }
        if (m_real2)         { m_real2->Release();         m_real2 = nullptr; }
        if (m_real)          { m_real->Release();          m_real = nullptr; }
        if (m_ctx)           { m_ctx->Release();           m_ctx = nullptr; }
        if (m_device)        { m_device->Release();        m_device = nullptr; }
        LeaveCriticalSection(&m_lock);
        DeleteCriticalSection(&m_lock);
    }

    // ---- IUnknown ----
    HRESULT WINAPI QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (GuidEq(riid, IID_IUnknown) ||
            GuidEq(riid, IID_IDXGIObject) ||
            GuidEq(riid, IID_IDXGIDeviceSubObject) ||
            GuidEq(riid, IID_IDXGISwapChain) ||
            GuidEq(riid, IID_IDXGISwapChain1) ||
            (GuidEq(riid, IID_IDXGISwapChain2) && m_real2) ||
            (GuidEq(riid, IID_IDXGISwapChain3) && m_real3)) {
            AddRef();
            *ppv = static_cast<IDXGISwapChain3*>(this);
            return S_OK;
        }
        return m_real ? m_real->QueryInterface(riid, ppv) : E_NOINTERFACE;
    }
    DWORD WINAPI AddRef() override { return (DWORD)AtomicInc(&m_refCount); }
    DWORD WINAPI Release() override {
        LONG r = AtomicDec(&m_refCount);
        if (r == 0) { LogRaw("ShadowFlipSwapChain released (refCount=0)."); delete this; }
        return (DWORD)r;
    }

    // ---- IDXGIObject / IDXGIDeviceSubObject ----
    HRESULT WINAPI SetPrivateData(REFIID Name, UINT DataSize, const void* pData) override { return m_real->SetPrivateData(Name, DataSize, pData); }
    HRESULT WINAPI SetPrivateDataInterface(REFIID Name, const IUnknownExact* pUnknown) override { return m_real->SetPrivateDataInterface(Name, pUnknown); }
    HRESULT WINAPI GetPrivateData(REFIID Name, UINT* pDataSize, void* pData) override { return m_real->GetPrivateData(Name, pDataSize, pData); }
    HRESULT WINAPI GetParent(REFIID riid, void** ppParent) override { return m_real->GetParent(riid, ppParent); }
    HRESULT WINAPI GetDevice(REFIID riid, void** ppDevice) override { return m_real->GetDevice(riid, ppDevice); }

    // ---- IDXGISwapChain ----
    HRESULT WINAPI Present(UINT SyncInterval, UINT Flags) override { return DoPresent(SyncInterval, Flags, nullptr, false); }

    HRESULT WINAPI GetBuffer(UINT Buffer, REFIID riid, void** ppSurface) override {
        if (!ppSurface) return E_POINTER;
        *ppSurface = nullptr;
        EnterCriticalSection(&m_lock);
        HRESULT hr = E_FAIL;
        if (Buffer == 0 && m_shadowTex) hr = m_shadowTex->QueryInterface(riid, ppSurface);
        else if (m_real) hr = m_real->GetBuffer(Buffer, riid, ppSurface);
        LeaveCriticalSection(&m_lock);
        return hr;
    }

    HRESULT WINAPI SetFullscreenState(BOOL Fullscreen, IDXGIOutput* pTarget) override {
        HRESULT hr = m_real->SetFullscreenState(Fullscreen, pTarget);
        if (SUCCEEDED(hr)) m_isFullscreen = Fullscreen;
        return hr;
    }
    HRESULT WINAPI GetFullscreenState(BOOL* pFullscreen, IDXGIOutput** ppTarget) override {
        HRESULT hr = m_real->GetFullscreenState(pFullscreen, ppTarget);
        if (SUCCEEDED(hr) && pFullscreen) m_isFullscreen = *pFullscreen;
        return hr;
    }
    HRESULT WINAPI GetDesc(DXGI_SWAP_CHAIN_DESC* pDesc) override {
        if (!pDesc) return E_POINTER;
        *pDesc = m_origDesc;
        pDesc->Windowed = !m_isFullscreen;
        return S_OK;
    }

    HRESULT WINAPI ResizeBuffers(UINT BufferCount, UINT Width, UINT Height, DXGI_FORMAT NewFormat, UINT SwapChainFlags) override {
        EnterCriticalSection(&m_lock);
        char msg[280];
        wsprintfA(msg, "ResizeBuffers(reqBuf=%u, %ux%u, fmt=%s(%u), flags=0x%x, portal=%d)",
                  BufferCount, Width, Height, FormatName(NewFormat), NewFormat, SwapChainFlags, m_portalActive ? 1 : 0);
        LogRaw(msg);

        // Dual-screen canvas lock: keep m_shadowTex at its locked 9:8 canvas once armed, while resizing m_real to Monitor 1's window!
        if (g_dualPlan.dualScreen && g_dualCanvasLocked &&
            (Width != m_origDesc.BufferDesc.Width || Height != m_origDesc.BufferDesc.Height)) {
            if (Width >= 64 && Height >= 64 && (Width != m_swapW || Height != m_swapH)) {
                if (m_cachedBackRtv) { m_cachedBackRtv->Release(); m_cachedBackRtv = nullptr; }
                UINT rf = (m_useWaitable ? DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT : 0u) |
                          (m_tearingSupported ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u);
                if (SUCCEEDED(m_real->ResizeBuffers((UINT)g_cfg.bufferCount, Width, Height, m_realFormat, rf))) {
                    m_swapW = Width;
                    m_swapH = Height;
                    RebuildCachedBackRtv();
                }
            }
            LeaveCriticalSection(&m_lock);
            return S_OK;
        }

        // Generic resolution-agnostic Singularity shield: ignore swapped landscape (HxW) or 0x0 auto-resize while Portal is live!
        if ((g_shieldActive || m_portalActive) &&
            ((Width == m_origDesc.BufferDesc.Height && Height == m_origDesc.BufferDesc.Width) ||
             (Width == 0 && Height == 0))) {
            LogRaw("ResizeBuffers: Singularity shield locked shadow dimensions during active portal!");
            LeaveCriticalSection(&m_lock);
            return S_OK;
        }
        // If caller genuinely changes resolution while Portal is active, cleanly tear down Portal first
        if (m_portalActive) {
            LogRaw("ResizeBuffers: genuine resolution change while Portal active -> tearing down Portal cleanly");
            TeardownSingularityPortal();
        }
        if (m_cachedBackRtv) { m_cachedBackRtv->Release(); m_cachedBackRtv = nullptr; }
        if (m_shadowSrv)     { m_shadowSrv->Release();     m_shadowSrv = nullptr; }
        if (m_resolveTex)    { m_resolveTex->Release();    m_resolveTex = nullptr; }
        if (m_shadowTex)     { m_shadowTex->Release();     m_shadowTex = nullptr; }

        DXGI_FORMAT shadowFmt = (NewFormat != DXGI_FORMAT_UNKNOWN) ? NewFormat : m_origDesc.BufferDesc.Format;
        DXGI_FORMAT realFmt   = ToFlipCompatibleFormat(shadowFmt);
        UINT realBufCount = (UINT)g_cfg.bufferCount;
        if (BufferCount > realBufCount) realBufCount = BufferCount;
        UINT realFlags = 0;
        if (m_useWaitable)      realFlags |= DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
        if (m_tearingSupported) realFlags |= DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;

        UINT reqW = Width ? Width : m_origDesc.BufferDesc.Width;
        UINT reqH = Height ? Height : m_origDesc.BufferDesc.Height;

        HRESULT hr = m_real->ResizeBuffers(realBufCount, reqW, reqH, realFmt, realFlags);
        if (FAILED(hr)) {
            realFlags &= ~DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;
            hr = m_real->ResizeBuffers(realBufCount, reqW, reqH, realFmt, realFlags);
        }
        if (SUCCEEDED(hr)) {
            DXGI_SWAP_CHAIN_DESC1 actual = {};
            m_real->GetDesc1(&actual);
            m_swapW = actual.Width;
            m_swapH = actual.Height;
            m_origDesc.BufferDesc.Width  = actual.Width;
            m_origDesc.BufferDesc.Height = actual.Height;
            m_origDesc.BufferDesc.Format = shadowFmt;
            m_realFormat = actual.Format;

            RebuildCachedBackRtv();
            HRESULT hrTex = CreateShadowTextureAndSrv(actual.Width, actual.Height, shadowFmt, m_origDesc.SampleDesc, m_origDesc.BufferUsage);
            wsprintfA(msg, "ResizeBuffers OK -> swap=%ux%u shadow=%ux%u hrTex=0x%08x", actual.Width, actual.Height, actual.Width, actual.Height, (UINT)hrTex);
            LogRaw(msg);
            if (FAILED(hrTex)) hr = hrTex;
        }
        LeaveCriticalSection(&m_lock);
        return hr;
    }

    HRESULT WINAPI ResizeTarget(const DXGI_MODE_DESC* pNewTargetParameters) override { return m_real->ResizeTarget(pNewTargetParameters); }
    HRESULT WINAPI GetContainingOutput(IDXGIOutput** ppOutput) override { return (m_portalActive && m_portalSc) ? m_portalSc->GetContainingOutput(ppOutput) : m_real->GetContainingOutput(ppOutput); }
    HRESULT WINAPI GetFrameStatistics(DXGI_FRAME_STATISTICS* pStats) override { return (m_portalActive && m_portalSc) ? m_portalSc->GetFrameStatistics(pStats) : m_real->GetFrameStatistics(pStats); }
    HRESULT WINAPI GetLastPresentCount(UINT* pLastPresentCount) override { return (m_portalActive && m_portalSc) ? m_portalSc->GetLastPresentCount(pLastPresentCount) : m_real->GetLastPresentCount(pLastPresentCount); }

    // ---- IDXGISwapChain1..3 ----
    HRESULT WINAPI GetDesc1(DXGI_SWAP_CHAIN_DESC1* pDesc) override {
        HRESULT hr = m_real->GetDesc1(pDesc);
        if (SUCCEEDED(hr) && pDesc && g_dualPlan.dualScreen && g_dualCanvasLocked) {
            pDesc->Width = m_origDesc.BufferDesc.Width;
            pDesc->Height = m_origDesc.BufferDesc.Height;
        }
        return hr;
    }
    HRESULT WINAPI GetFullscreenDesc(DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pDesc) override { return m_real->GetFullscreenDesc(pDesc); }
    HRESULT WINAPI GetHwnd(HWND* pHwnd) override { return m_real->GetHwnd(pHwnd); }
    HRESULT WINAPI GetCoreWindow(REFIID refiid, void** ppUnk) override { return m_real->GetCoreWindow(refiid, ppUnk); }
    HRESULT WINAPI Present1(UINT SyncInterval, UINT PresentFlags, const DXGI_PRESENT_PARAMETERS* pPresentParameters) override { return DoPresent(SyncInterval, PresentFlags, pPresentParameters, true); }
    BOOL    WINAPI IsTemporaryMonoSupported() override { return m_real->IsTemporaryMonoSupported(); }
    HRESULT WINAPI GetRestrictToOutput(IDXGIOutput** ppRestrictToOutput) override { return m_real->GetRestrictToOutput(ppRestrictToOutput); }
    HRESULT WINAPI SetBackgroundColor(const DXGI_RGBA* pColor) override { return m_real->SetBackgroundColor(pColor); }
    HRESULT WINAPI GetBackgroundColor(DXGI_RGBA* pColor) override { return m_real->GetBackgroundColor(pColor); }
    HRESULT WINAPI SetRotation(UINT Rotation) override { return m_real->SetRotation(Rotation); }
    HRESULT WINAPI GetRotation(UINT* pRotation) override { return m_real->GetRotation(pRotation); }
    HRESULT WINAPI SetSourceSize(UINT Width, UINT Height) override { return m_real2 ? m_real2->SetSourceSize(Width, Height) : E_NOINTERFACE; }
    HRESULT WINAPI GetSourceSize(UINT* pWidth, UINT* pHeight) override { return m_real2 ? m_real2->GetSourceSize(pWidth, pHeight) : E_NOINTERFACE; }
    HRESULT WINAPI SetMaximumFrameLatency(UINT MaxLatency) override { return m_real2 ? m_real2->SetMaximumFrameLatency(MaxLatency) : E_NOINTERFACE; }
    HRESULT WINAPI GetMaximumFrameLatency(UINT* pMaxLatency) override { return m_real2 ? m_real2->GetMaximumFrameLatency(pMaxLatency) : E_NOINTERFACE; }
    HANDLE  WINAPI GetFrameLatencyWaitableObject() override { return m_real2 ? m_real2->GetFrameLatencyWaitableObject() : nullptr; }
    HRESULT WINAPI SetMatrixTransform(const DXGI_MATRIX_3X2_F* pMatrix) override { return m_real2 ? m_real2->SetMatrixTransform(pMatrix) : E_NOINTERFACE; }
    HRESULT WINAPI GetMatrixTransform(DXGI_MATRIX_3X2_F* pMatrix) override { return m_real2 ? m_real2->GetMatrixTransform(pMatrix) : E_NOINTERFACE; }
    UINT    WINAPI GetCurrentBackBufferIndex() override { return m_real3 ? m_real3->GetCurrentBackBufferIndex() : 0; }
    HRESULT WINAPI CheckColorSpaceSupport(UINT ColorSpace, UINT* pColorSpaceSupport) override { return m_real3 ? m_real3->CheckColorSpaceSupport(ColorSpace, pColorSpaceSupport) : E_NOINTERFACE; }
    HRESULT WINAPI SetColorSpace1(UINT ColorSpace) override { return m_real3 ? m_real3->SetColorSpace1(ColorSpace) : E_NOINTERFACE; }
    HRESULT WINAPI ResizeBuffers1(UINT BufferCount, UINT Width, UINT Height, DXGI_FORMAT Format, UINT SwapChainFlags, const UINT* pCreationNodeMask, IUnknownExact* const* ppPresentQueue) override {
        (void)pCreationNodeMask; (void)ppPresentQueue;
        return ResizeBuffers(BufferCount, Width, Height, Format, SwapChainFlags);
    }

private:
    void ReleaseSliceShaders() {
        if (m_sliceShaders.psLeft0)   { m_sliceShaders.psLeft0->Release();   m_sliceShaders.psLeft0 = nullptr; }
        if (m_sliceShaders.psLeft90)  { m_sliceShaders.psLeft90->Release();  m_sliceShaders.psLeft90 = nullptr; }
        if (m_sliceShaders.psLeft270) { m_sliceShaders.psLeft270->Release(); m_sliceShaders.psLeft270 = nullptr; }
        if (m_sliceShaders.psRight0)  { m_sliceShaders.psRight0->Release();  m_sliceShaders.psRight0 = nullptr; }
    }

    bool EnsureBlitShaders() {
        if (m_rotVS && (!g_dualPlan.dualScreen || m_sliceShaders.psLeft0)) return true;
        ReleaseSliceShaders();
        if (m_rotPS270) { m_rotPS270->Release(); m_rotPS270 = nullptr; }
        if (m_rotPS90)  { m_rotPS90->Release();  m_rotPS90 = nullptr; }
        if (m_rotVS)    { m_rotVS->Release();    m_rotVS = nullptr; }
        return CompileRotateShaders(m_device, &m_rotVS, &m_rotPS90, &m_rotPS270,
                                    g_dualPlan.dualScreen ? &m_sliceShaders : nullptr);
    }

    void TeardownDualSecondPortal() {
        m_secondActive = false;
        m_secondTearing = false;
        if (m_secondRtv) { m_secondRtv->Release(); m_secondRtv = nullptr; }
        if (m_secondSc)  { m_secondSc->Release();  m_secondSc = nullptr; }
        if (m_secondParams) {
            // Store-then-load on both sides (see DualSecondPortalThreadProc): with seq_cst either the
            // worker sees the cancel before it blocks in GetMessageW, or we see it ready and post.
            __atomic_store_n(&m_secondParams->cancelReq, 1, __ATOMIC_SEQ_CST);
            if (__atomic_load_n(&m_secondParams->wndReady, __ATOMIC_SEQ_CST) == 1 && m_secondParams->portalHwnd) {
                PostMessageW(m_secondParams->portalHwnd, WM_APP_PORTAL_QUIT, 0, 0);
            }
        }
        if (m_secondThread) {
            WaitForSingleObjectEx(m_secondThread, 2000, FALSE);
            CloseHandle(m_secondThread);
            m_secondThread = nullptr;
        }
        if (m_secondParams) { ReleaseDualSecondParams(m_secondParams); m_secondParams = nullptr; }
        ClearPortalFingers(1);
    }

    void MaybeLaunchDualSecondPortal() {
        if (m_secondLaunched || !g_dualPlan.dualScreen || !g_isSinmaiExe || m_frameCount < 3) return;
        if (!EnsureBlitShaders() || !m_shadowSrv) return;
        m_secondLaunched = true;
        m_secondParams = new DualSecondThreadParams();
        m_secondParams->unityHwnd = m_origDesc.OutputWindow;
        m_secondParams->targetRect = g_dualPlan.mon2Rect;
        m_secondParams->offscreen = g_dualPlan.offscreen;
        m_secondParams->wndReady = 0;
        m_secondParams->cancelReq = 0;
        m_secondParams->refCount = 2;
        DWORD tid = 0;
        m_secondThread = CreateThread(nullptr, 0, DualSecondPortalThreadProc, m_secondParams, 0, &tid);
        if (!m_secondThread) {
            delete m_secondParams;
            m_secondParams = nullptr;
            LogRaw("DualDisplay: CreateThread for 2P portal failed");
        }
    }

    void MaybeFinalizeDualSecondSwapChain() {
        if (!m_secondParams) return;
        LONG st = __atomic_load_n(&m_secondParams->wndReady, __ATOMIC_ACQUIRE);
        if (st == 0 || (st == 1 && m_secondActive)) return;
        if (st < 0) { TeardownDualSecondPortal(); return; }

        IUnknownExact *dxgiDev = nullptr, *adapter = nullptr, *fac2 = nullptr;
        if (FAILED(m_device->QueryInterface(IID_IDXGIDevice, (void**)&dxgiDev)) || !dxgiDev) {
            TeardownDualSecondPortal(); return;
        }
        typedef HRESULT (WINAPI* PFN_GetAdapter)(void*, IUnknownExact**);
        typedef HRESULT (WINAPI* PFN_GetParent)(void*, REFIID, void**);
        if (SUCCEEDED(((PFN_GetAdapter)GetVTable(dxgiDev)[7])(dxgiDev, &adapter)) && adapter) {
            ((PFN_GetParent)GetVTable(adapter)[6])(adapter, IID_IDXGIFactory2, (void**)&fac2);
            adapter->Release();
        }
        dxgiDev->Release();
        if (!fac2) { TeardownDualSecondPortal(); return; }

        DXGI_SWAP_CHAIN_DESC1 d1 = {};
        d1.Width = m_secondParams->portalW;
        d1.Height = m_secondParams->portalH;
        d1.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        d1.SampleDesc.Count = 1;
        d1.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        d1.BufferCount = (UINT)g_cfg.bufferCount;
        d1.Scaling = DXGI_SCALING_NONE;
        d1.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        d1.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
        m_secondTearing = m_tearingSupported;
        d1.Flags = m_secondTearing ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;

        PFN_CreateSwapChainForHwnd fnCreateHwnd = g_origCreateSwapChainForHwnd
            ? g_origCreateSwapChainForHwnd : (PFN_CreateSwapChainForHwnd)GetVTable(fac2)[15];
        EnterCriticalSection(&g_cs);
        g_inOurCreateTid = GetCurrentThreadId();
        HRESULT hr = fnCreateHwnd(fac2, m_device, m_secondParams->portalHwnd, &d1, nullptr, nullptr, &m_secondSc);
        if (FAILED(hr) && m_secondTearing) {
            if (m_secondSc) { m_secondSc->Release(); m_secondSc = nullptr; }
            m_secondTearing = false;
            d1.Flags = 0u;
            hr = fnCreateHwnd(fac2, m_device, m_secondParams->portalHwnd, &d1, nullptr, nullptr, &m_secondSc);
        }
        g_inOurCreateTid = 0;
        LeaveCriticalSection(&g_cs);
        fac2->Release();
        if (FAILED(hr) || !m_secondSc) { TeardownDualSecondPortal(); return; }

        // No frame-latency call here: without FRAME_LATENCY_WAITABLE_OBJECT, IDXGISwapChain2::SetMaximumFrameLatency
        // is an invalid call. 2P never waits anyway: Present(0[, ALLOW_TEARING]) on FLIP_DISCARD.
        IUnknownExact* back0 = nullptr;
        if (SUCCEEDED(m_secondSc->GetBuffer(0, IID_ID3D11Texture2D, (void**)&back0)) && back0) {
            ((PFN_D3D11CreateRTV)GetVTable(m_device)[9])(m_device, back0, nullptr, &m_secondRtv);
            back0->Release();
        }
        if (!m_secondRtv) { TeardownDualSecondPortal(); return; }
        m_secondActive = true;
        char d2[32], msg[220];
        WideToAscii(g_dualPlan.mon2Dev, d2, sizeof(d2));
        wsprintfA(msg, ">>> DUAL-SCREEN 2P PORTAL ACTIVE! dev=%s (%ux%u) FLIP_DISCARD tear=%d offscreen=%d <<<",
                  d2, d1.Width, d1.Height, m_secondTearing ? 1 : 0, g_dualPlan.offscreen ? 1 : 0);
        LogRaw(msg);
    }

    void EnsureDualMon1BackbufferMatchesClient() {
        if (!g_dualPlan.dualScreen || !g_dualCanvasLocked || m_portalActive || !m_origDesc.OutputWindow) return;
        RECT cr = {};
        if (!GetClientRect(m_origDesc.OutputWindow, &cr)) return;
        UINT cw = (UINT)(cr.right - cr.left), ch = (UINT)(cr.bottom - cr.top);
        if (cw < 64 || ch < 64 || (cw == m_swapW && ch == m_swapH)) return;
        if (m_cachedBackRtv) { m_cachedBackRtv->Release(); m_cachedBackRtv = nullptr; }
        UINT rf = (m_useWaitable ? DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT : 0u) |
                  (m_tearingSupported ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u);
        if (SUCCEEDED(m_real->ResizeBuffers((UINT)g_cfg.bufferCount, cw, ch, m_realFormat, rf))) {
            m_swapW = cw;
            m_swapH = ch;
            RebuildCachedBackRtv();
        }
    }

    void TeardownSingularityPortal(const char* reason = "SwapChainDestroy") {
        if (m_portalActive) {
            m_refreshTrace.reset();
            m_lastFlipQpc=0;
        }
        m_portalActive = false;
        m_portalTearing = false;
        m_portalPresented = false;
        m_occlusion = {};
        g_exoSingularityActive = 0;
        g_exoTearingActive = 0;
        if (m_portalWaitable) { CloseHandle(m_portalWaitable); m_portalWaitable = nullptr; }
        if (m_portalRtv)      { m_portalRtv->Release();        m_portalRtv = nullptr; }
        if (m_portalSc)       { m_portalSc->Release();         m_portalSc = nullptr; }
        if (m_portalParams) {
            __atomic_store_n(&m_portalParams->cancelReq, 1, __ATOMIC_SEQ_CST);
            if (__atomic_load_n(&m_portalParams->wndReady, __ATOMIC_SEQ_CST) == 1 && m_portalParams->portalHwnd) {
                PostMessageW(m_portalParams->portalHwnd, WM_APP_PORTAL_QUIT, 0, 0);
            }
        }
        if (m_portalThread) {
            WaitForSingleObjectEx(m_portalThread, 2000, FALSE);
            CloseHandle(m_portalThread);
            m_portalThread = nullptr;
        }
        if (m_portalParams) { ReleasePortalParams(m_portalParams); m_portalParams = nullptr; }
        RestoreDisplayOrientationOnce(reason);
        // Two screens: the shield was installed with the swap chain, not by the portal, and still
        // carries 1P touch, the canvas lock and the 9:8 size limits. A portal that could not start
        // (e.g. 2P sits right next to the portrait 1P) or has ended must not take it along.
        if (!g_dualPlan.dualScreen) RemoveUnityShield();
    }

    void MaybeLaunchSingularityPortal() {
        if (m_portalLaunched || g_cfg.pacer != PACER_SINGULARITY || !g_isSinmaiExe) return;
        // Wait while SinMod's Win32 NativeBootWindow (washing-machine drum) is painting on top of Unity;
        // safety valve auto-releases after 5400 frames (~90s) if boot overlay never signals completion.
        if (g_exoBootHold != 0 && m_frameCount < 5400) return;
        UINT minFrames = g_exoBootReleased ? 30u : (UINT)g_cfg.singularityDelayFrames;
        if (m_frameCount < minFrames) return;
        // Unity may center on its remembered monitor before the first managed Start.
        // Give placement time to complete, including slow cartridge starts, but never
        // rotate another monitor or launch a portal minutes into a song.
        if (m_nextPortalProbe && m_frameCount < m_nextPortalProbe) return;
        UINT64 now = GetTickCount64();
        if (!m_portalDeadline) m_portalDeadline = now + 30000;
        if (now >= m_portalDeadline) {
            m_portalLaunched = true;
            LogRaw("Singularity: target not ready after 30s; using direct presentation");
            return;
        }
        wchar_t devW[32] = {};
        UINT monRot = DetectMonitorDxgiRotation(m_origDesc.OutputWindow, devW, 32);
        if (!devW[0] || (g_cfg.targetDisplay[0] && !StrEqNoCaseW(devW, g_cfg.targetDisplay)) ||
            (monRot != DXGI_MODE_ROTATION_ROTATE90 && monRot != DXGI_MODE_ROTATION_ROTATE270)) {
            if (!m_nextPortalProbe) {
                char actual[32], expected[32], msg[180];
                WideToAscii(devW, actual, sizeof(actual));
                WideToAscii(g_cfg.targetDisplay, expected, sizeof(expected));
                wsprintfA(msg, "Singularity: waiting for portrait target=%s, window=%s rot=%u", expected, actual, monRot);
                LogRaw(msg);
            }
            m_nextPortalProbe = m_frameCount + 15;
            return;
        }
        m_portalLaunched = true;
        RefreshKmtMonitorBinding(m_origDesc.OutputWindow, true);

        // Compile 0.08ms lossless integer-texel rotation shaders BEFORE unrotating!
        if (!EnsureBlitShaders()) {
            LogRaw("Singularity: rotation shader compile failed -> aborting portal");
            return;
        }

        if (!m_shadowSrv || !m_rotVS || !m_rotPS90 || !m_rotPS270) {
            LogRaw("Singularity: unavailable source or shader; keeping portrait");
            return;
        }
        m_portalOrigRot = monRot;
        m_portalParams = new PortalThreadParams();
        m_portalParams->unityHwnd = m_origDesc.OutputWindow;
        CopyStrW(m_portalParams->devName, 32, devW);
        m_portalParams->origRot = monRot;
        m_portalParams->wndReady = 0;
        m_portalParams->cancelReq = 0;
        m_portalParams->refCount = 2; // 1 for swapchain, 1 for worker thread

        DWORD tid = 0;
        m_portalThread = CreateThread(nullptr, 0, SingularityPortalThreadProc, m_portalParams, 0, &tid);
        if (!m_portalThread) {
            LogRaw("Singularity: CreateThread failed!");
            delete m_portalParams; m_portalParams = nullptr;
        } else {
            char devA[32], msg[200];
            WideToAscii(devW, devA, sizeof(devA));
            wsprintfA(msg, "Singularity: Launched PortalThread T:%u for %s (origRot=%u) at frame %u",
                      (UINT)tid, devA, monRot, m_frameCount);
            LogRaw(msg);
        }
    }

    void MaybeFinalizeSingularitySwapChain() {
        if (!m_portalParams) return;
        LONG st = __atomic_load_n(&m_portalParams->wndReady, __ATOMIC_ACQUIRE);
        if (st == 0 || (st == 1 && m_portalActive)) return;
        if (st < 0) {
            LogRaw("Singularity: PortalThread reported failure -> continuing smoothly on fallback swapchain");
            TeardownSingularityPortal();
            return;
        }

        // Portal HWND is LIVE on rot=1 3840x2160! Create native rot=1 Hardware: Independent Flip SwapChain on RenderThread!
        IUnknownExact* dxgiDev = nullptr;
        IUnknownExact* adapter = nullptr;
        IUnknownExact* fac2 = nullptr;
        if (FAILED(m_device->QueryInterface(IID_IDXGIDevice, (void**)&dxgiDev)) || !dxgiDev) {
            LogRaw("Singularity: failed to acquire IDXGIDevice -> restoring portrait");
            TeardownSingularityPortal();
            return;
        }
        typedef HRESULT (WINAPI* PFN_GetAdapter)(void*, IUnknownExact**);
        typedef HRESULT (WINAPI* PFN_GetParent)(void*, REFIID, void**);
        if (SUCCEEDED(((PFN_GetAdapter)GetVTable(dxgiDev)[7])(dxgiDev, &adapter)) && adapter) {
            ((PFN_GetParent)GetVTable(adapter)[6])(adapter, IID_IDXGIFactory2, (void**)&fac2);
            adapter->Release();
        }
        dxgiDev->Release();
        if (!fac2) { LogRaw("Singularity: failed to acquire IDXGIFactory2 from device"); TeardownSingularityPortal(); return; }

        DXGI_SWAP_CHAIN_DESC1 d1 = {};
        d1.Width       = m_portalParams->portalW;
        d1.Height      = m_portalParams->portalH;
        d1.Format      = DXGI_FORMAT_R8G8B8A8_UNORM;
        d1.Stereo      = FALSE;
        d1.SampleDesc.Count   = 1;
        d1.SampleDesc.Quality = 0;
        d1.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        d1.BufferCount = (UINT)g_cfg.bufferCount;
        d1.Scaling     = DXGI_SCALING_NONE;
        d1.SwapEffect  = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        d1.AlphaMode   = DXGI_ALPHA_MODE_IGNORE;
        m_portalTearing = g_cfg.singularityTearing && m_tearingSupported && g_fnKmtWaitVB && g_fnKmtOpen;
        d1.Flags       = m_portalTearing
            ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING
            : DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;

        PFN_CreateSwapChainForHwnd fnCreateHwnd = g_origCreateSwapChainForHwnd
            ? g_origCreateSwapChainForHwnd
            : (PFN_CreateSwapChainForHwnd)GetVTable(fac2)[15];

        EnterCriticalSection(&g_cs);
        g_inOurCreateTid = GetCurrentThreadId();
        HRESULT hr = fnCreateHwnd(fac2, m_device, m_portalParams->portalHwnd, &d1, nullptr, nullptr, &m_portalSc);
        if (m_portalTearing && (FAILED(hr) || !m_portalSc)) {
            if (m_portalSc) { m_portalSc->Release(); m_portalSc = nullptr; }
            m_portalTearing = false;
            d1.Flags = DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
            hr = fnCreateHwnd(fac2, m_device, m_portalParams->portalHwnd, &d1, nullptr, nullptr, &m_portalSc);
        }
        g_inOurCreateTid = 0;
        LeaveCriticalSection(&g_cs);
        fac2->Release();

        if (FAILED(hr) || !m_portalSc) {
            char msg[192];
            wsprintfA(msg, "Singularity: CreateSwapChainForHwnd(Portal %ux%u) FAILED hr=0x%08x -> restoring portrait",
                      d1.Width, d1.Height, (UINT)hr);
            LogRaw(msg);
            TeardownSingularityPortal();
            return;
        }

        if (!m_portalTearing) {
            IDXGISwapChain2* sc2 = nullptr;
            if (SUCCEEDED(m_portalSc->QueryInterface(IID_IDXGISwapChain2, (void**)&sc2)) && sc2) {
                sc2->SetMaximumFrameLatency((UINT)g_cfg.maxLatency);
                m_portalWaitable = sc2->GetFrameLatencyWaitableObject();
                if (m_portalWaitable && g_cfg.drainInitialToken) {
                    for (int i = 0; i < 4; i++) {
                        if (WaitForSingleObjectEx(m_portalWaitable, 0, FALSE) != 0) break;
                    }
                }
                sc2->Release();
            }
        }

        IUnknownExact* back0 = nullptr;
        if (SUCCEEDED(m_portalSc->GetBuffer(0, IID_ID3D11Texture2D, (void**)&back0)) && back0) {
            ((PFN_D3D11CreateRTV)GetVTable(m_device)[9])(m_device, back0, nullptr, &m_portalRtv);
            back0->Release();
        }

        if (!m_portalRtv) {
            LogRaw("Singularity: missing render target; restoring portrait");
            TeardownSingularityPortal("NoRenderTarget");
            return;
        }
        // Re-bind D3DKMT hardware VBlank handle on the selected display.
        CloseKmtAdapter();
        RefreshKmtMonitorBinding(m_portalParams->portalHwnd, true);

        // Reset stats cleanly so telemetry reflects pure Singularity performance!
        m_refreshTrace.reset();
        m_lastFlipQpc = 0;
        m_sumPresentUs = 0; m_sumWorkUs = 0; m_sumJitUs = 0;
        m_winFrames = 0; m_sumIntervalUs = 0; m_maxIntervalUs = 0;
        m_gt20 = 0; m_gt25 = 0; m_gt30 = 0;
        m_statSamples = 0; m_statSumQpcUs = 0; m_statMaxQpcUs = 0; m_statGt25 = 0; m_statRefreshSkips = 0;
        m_portalActive = true;

        char msg[260];
        wsprintfA(msg, ">>> PROJECT SINGULARITY ACTIVE! Portal=%ux%u(rot=1) FLIP_DISCARD+SCALING_NONE tear=%d rtv=%d kmt=0x%x <<<",
                  d1.Width, d1.Height, m_portalTearing ? 1 : 0, m_portalRtv ? 1 : 0, m_kmtAdapter);
        LogRaw(msg);
    }

    void CloseKmtAdapter() {
        if (m_kmtAdapter && g_fnKmtClose) {
            D3DKMT_CLOSEADAPTER ca = { m_kmtAdapter };
            g_fnKmtClose(&ca);
        }
        m_kmtAdapter = 0; m_kmtVidPn = 0; m_kmtDevName[0] = 0;
    }

    void RefreshKmtMonitorBinding(HWND hwnd, bool forceLog) {
        if (!g_fnKmtOpen || !hwnd) return;
        HMONITOR hm = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (!hm) return;
        MONITORINFOEXW mi = {};
        mi.cbSize = sizeof(mi);
        if (!GetMonitorInfoW(hm, &mi)) return;
        if (m_portalParams && hwnd == m_portalParams->portalHwnd &&
            !StrEqNoCaseW(m_portalParams->devName, mi.szDevice)) {
            CloseKmtAdapter();
            return;
        }
        if (m_kmtAdapter && StrEqNoCaseW(m_kmtDevName, mi.szDevice) && forceLog) return;

        CloseKmtAdapter();
        D3DKMT_OPENADAPTERFROMGDIDISPLAYNAME oa = {};
        CopyStrW(oa.DeviceName, 32, mi.szDevice);
        LONG st = g_fnKmtOpen(&oa);
        if (st == 0 && oa.hAdapter) {
            m_kmtAdapter = oa.hAdapter;
            m_kmtVidPn   = oa.VidPnSourceId;
            CopyStrW(m_kmtDevName, 32, mi.szDevice);
            m_modePeriodUs = m_estPeriodUs = DetectMonitorRefreshPeriodUs(hwnd);
            char devA[32], msg[200];
            WideToAscii(mi.szDevice, devA, sizeof(devA));
            wsprintfA(msg, "Chronos KMT LOCKED: dev=%s hAdapter=0x%x LUID=0x%x VidPn=%u periodUs=%u",
                      devA, m_kmtAdapter, (UINT)oa.AdapterLuid.LowPart, m_kmtVidPn, (UINT)m_estPeriodUs);
            LogRaw(msg);
        } else if (forceLog) {
            char devA[32], msg[200];
            WideToAscii(mi.szDevice, devA, sizeof(devA));
            wsprintfA(msg, "Chronos KMT Open(%s) failed st=0x%08x", devA, (UINT)st);
            LogRaw(msg);
        }
    }

    void RebuildCachedBackRtv() {
        if (m_cachedBackRtv) { m_cachedBackRtv->Release(); m_cachedBackRtv = nullptr; }
        if (!m_real || !m_device) return;
        IUnknownExact* back0 = nullptr;
        if (SUCCEEDED(m_real->GetBuffer(0, IID_ID3D11Texture2D, (void**)&back0)) && back0) {
            ((PFN_D3D11CreateRTV)GetVTable(m_device)[9])(m_device, back0, nullptr, &m_cachedBackRtv);
            back0->Release();
        }
    }

    void EnsureRenderThreadMmcss() {
        if (!g_cfg.rtBoost) return;
        DWORD tid = GetCurrentThreadId();
        if (m_renderThreadBoostedTid == tid) return;
        m_renderThreadBoostedTid = tid;
        if (g_fnAvSetMm) {
            DWORD taskIdx = 0;
            HANDLE hAvrt = g_fnAvSetMm(L"Games", &taskIdx);
            BOOL prOk = (hAvrt && g_fnAvSetPrio) ? g_fnAvSetPrio(hAvrt, 1) : FALSE;
            char msg[160];
            wsprintfA(msg, "RTBoost: RenderThread T:%u MMCSS='Games' handle=%p highPrio=%d", (UINT)tid, hAvrt, prOk ? 1 : 0);
            LogRaw(msg);
        }
    }

    void HighPrecisionDelayUs(int64_t delayUs) {
        if (delayUs <= 0) return;
        LARGE_INTEGER start, now;
        QueryPerformanceCounter(&start);
        int64_t targetTicks = start.QuadPart + (delayUs * g_qpcFreq) / 1000000LL;
        if (m_hiResTimer && delayUs > 800) {
            int64_t sleepUs = delayUs - 600;
            LARGE_INTEGER due;
            due.QuadPart = -(sleepUs * 10LL);
            if (SetWaitableTimer(m_hiResTimer, &due, 0, nullptr, nullptr, FALSE)) {
                WaitForSingleObjectEx(m_hiResTimer, 20, FALSE);
            }
        }
        for (;;) {
            QueryPerformanceCounter(&now);
            if (now.QuadPart >= targetTicks) break;
            if ((targetTicks - now.QuadPart) > (g_qpcFreq / 4000)) SwitchToThread();
            else __asm__ volatile("pause");
        }
    }

    HRESULT CreateShadowTextureAndSrv(UINT w, UINT h, DXGI_FORMAT fmt, DXGI_SAMPLE_DESC sample, UINT usage) {
        if (!m_device) return E_FAIL;
        D3D11_TEXTURE2D_DESC td = {};
        td.Width = w; td.Height = h; td.MipLevels = 1; td.ArraySize = 1; td.Format = fmt;
        td.SampleDesc = sample; if (td.SampleDesc.Count < 1) td.SampleDesc.Count = 1;
        td.Usage = D3D11_USAGE_DEFAULT;
        td.BindFlags = D3D11_BIND_RENDER_TARGET | (td.SampleDesc.Count == 1 ? D3D11_BIND_SHADER_RESOURCE : 0);
        (void)usage;
        HRESULT hr = ((PFN_D3D11CreateTexture2D)GetVTable(m_device)[5])(m_device, &td, nullptr, &m_shadowTex);
        if (SUCCEEDED(hr) && m_shadowTex) {
            if (td.SampleDesc.Count == 1) {
                ((PFN_D3D11CreateSRV)GetVTable(m_device)[7])(m_device, m_shadowTex, nullptr, &m_shadowSrv);
            } else {
                // Allocate single-sample resolve intermediate so MSAA scenes still work seamlessly in Singularity!
                D3D11_TEXTURE2D_DESC rd = td;
                rd.Format = ToFlipCompatibleFormat(fmt);
                rd.SampleDesc.Count = 1;
                rd.SampleDesc.Quality = 0;
                rd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
                if (SUCCEEDED(((PFN_D3D11CreateTexture2D)GetVTable(m_device)[5])(m_device, &rd, nullptr, &m_resolveTex)) && m_resolveTex) {
                    ((PFN_D3D11CreateSRV)GetVTable(m_device)[7])(m_device, m_resolveTex, nullptr, &m_shadowSrv);
                }
            }
        }
        return hr;
    }

    void BlitRotatedToRtv(IUnknownExact* targetRtv, UINT dstW, UINT dstH, UINT rotMode, int sliceMode = 0) {
        if (!targetRtv || !m_shadowSrv || !EnsureBlitShaders()) return;
        IUnknownExact* ps = nullptr;
        const bool use270 = (rotMode == DXGI_MODE_ROTATION_ROTATE270);
        const bool use90  = (rotMode == DXGI_MODE_ROTATION_ROTATE90);
        if (sliceMode == 1) ps = use270 ? m_sliceShaders.psLeft270 : (use90 ? m_sliceShaders.psLeft90 : m_sliceShaders.psLeft0);
        else if (sliceMode == 2) ps = m_sliceShaders.psRight0;
        else ps = use270 ? m_rotPS270 : m_rotPS90;
        if (!ps) return;

        void** cvt = GetVTable(m_ctx);
        if (m_resolveTex && m_shadowTex && m_origDesc.SampleDesc.Count > 1) {
            ((PFN_D3D11ResolveSubresource)cvt[57])(m_ctx, m_resolveTex, 0, m_shadowTex, 0, m_realFormat);
        }

        IUnknownExact* oldRtvs[8] = {};
        IUnknownExact* oldDsv = nullptr;
        ((PFN_D3D11OMGetRenderTargets)cvt[89])(m_ctx, 8, oldRtvs, &oldDsv);
        IUnknownExact* oldBS = nullptr; float oldBF[4] = {}; UINT oldSM = 0xFFFFFFFFu;
        ((PFN_D3D11OMGetBlendState)cvt[91])(m_ctx, &oldBS, oldBF, &oldSM);
        IUnknownExact* oldDSS = nullptr; UINT oldSR = 0;
        ((PFN_D3D11OMGetDepthStencilState)cvt[92])(m_ctx, &oldDSS, &oldSR);
        IUnknownExact* oldRS = nullptr;
        ((PFN_D3D11RSGetState)cvt[94])(m_ctx, &oldRS);
        D3D11_VIEWPORT oldVps[8] = {}; UINT numVps = 8;
        ((PFN_D3D11RSGetViewports)cvt[95])(m_ctx, &numVps, oldVps);
        RECT oldScissors[8] = {}; UINT numScissors = 8;
        ((PFN_D3D11RSGetScissorRects)cvt[96])(m_ctx, &numScissors, oldScissors);
        IUnknownExact* oldIL = nullptr; ((PFN_D3D11IAGetInputLayout)cvt[78])(m_ctx, &oldIL);
        UINT oldTopo = 0; ((PFN_D3D11IAGetPrimitiveTopology)cvt[83])(m_ctx, &oldTopo);
        IUnknownExact *oldVS = nullptr, *oldPS = nullptr, *oldGS = nullptr, *oldHS = nullptr, *oldDS = nullptr;
        UINT zero = 0;
        ((PFN_D3D11VSGetShader)cvt[76])(m_ctx, &oldVS, nullptr, &zero); zero = 0;
        ((PFN_D3D11PSGetShader)cvt[74])(m_ctx, &oldPS, nullptr, &zero); zero = 0;
        ((PFN_D3D11GSGetShader)cvt[82])(m_ctx, &oldGS, nullptr, &zero); zero = 0;
        ((PFN_D3D11HSGetShader)cvt[98])(m_ctx, &oldHS, nullptr, &zero); zero = 0;
        ((PFN_D3D11DSGetShader)cvt[102])(m_ctx, &oldDS, nullptr, &zero);
        IUnknownExact* oldSrv = nullptr; ((PFN_D3D11PSGetSRV)cvt[73])(m_ctx, 0, 1, &oldSrv);

        ((PFN_D3D11OMSetRenderTargets)cvt[33])(m_ctx, 1, &targetRtv, nullptr);
        D3D11_VIEWPORT vp = {};
        bool needsClear = false;
        ComputeCabinetViewport(dstW, dstH, sliceMode, rotMode, vp, needsClear);
        if (needsClear) {
            float black[4] = { 0.0f, 0.0f, 0.0f, 1.0f };
            ((PFN_D3D11ClearRTV)cvt[50])(m_ctx, targetRtv, black);
        }
        float blendZero[4] = { 0, 0, 0, 0 };
        ((PFN_D3D11OMSetBlendState)cvt[35])(m_ctx, nullptr, blendZero, 0xFFFFFFFFu);
        ((PFN_D3D11OMSetDepthStencilState)cvt[36])(m_ctx, nullptr, 0);
        ((PFN_D3D11RSSetState)cvt[43])(m_ctx, nullptr);
        ((PFN_D3D11RSSetViewports)cvt[44])(m_ctx, 1, &vp);
        ((PFN_D3D11RSSetScissorRects)cvt[45])(m_ctx, 0, nullptr);
        ((PFN_D3D11IASetInputLayout)cvt[17])(m_ctx, nullptr);
        ((PFN_D3D11IASetPrimitiveTopology)cvt[24])(m_ctx, D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ((PFN_D3D11VSSetShader)cvt[11])(m_ctx, m_rotVS, nullptr, 0);
        ((PFN_D3D11PSSetShader)cvt[9])(m_ctx, ps, nullptr, 0);
        ((PFN_D3D11GSSetShader)cvt[23])(m_ctx, nullptr, nullptr, 0);
        ((PFN_D3D11HSSetShader)cvt[60])(m_ctx, nullptr, nullptr, 0);
        ((PFN_D3D11DSSetShader)cvt[64])(m_ctx, nullptr, nullptr, 0);
        ((PFN_D3D11PSSetSRV)cvt[8])(m_ctx, 0, 1, &m_shadowSrv);
        ((PFN_D3D11Draw)cvt[13])(m_ctx, 3, 0);

        IUnknownExact* nullSrv = nullptr;
        ((PFN_D3D11PSSetSRV)cvt[8])(m_ctx, 0, 1, &nullSrv);
        ((PFN_D3D11OMSetRenderTargets)cvt[33])(m_ctx, 8, oldRtvs, oldDsv);
        ((PFN_D3D11PSSetSRV)cvt[8])(m_ctx, 0, 1, &oldSrv);
        ((PFN_D3D11VSSetShader)cvt[11])(m_ctx, oldVS, nullptr, 0);
        ((PFN_D3D11PSSetShader)cvt[9])(m_ctx, oldPS, nullptr, 0);
        ((PFN_D3D11GSSetShader)cvt[23])(m_ctx, oldGS, nullptr, 0);
        ((PFN_D3D11HSSetShader)cvt[60])(m_ctx, oldHS, nullptr, 0);
        ((PFN_D3D11DSSetShader)cvt[64])(m_ctx, oldDS, nullptr, 0);
        ((PFN_D3D11IASetInputLayout)cvt[17])(m_ctx, oldIL);
        ((PFN_D3D11IASetPrimitiveTopology)cvt[24])(m_ctx, oldTopo);
        ((PFN_D3D11RSSetViewports)cvt[44])(m_ctx, numVps, oldVps);
        ((PFN_D3D11RSSetScissorRects)cvt[45])(m_ctx, numScissors, oldScissors);
        ((PFN_D3D11RSSetState)cvt[43])(m_ctx, oldRS);
        ((PFN_D3D11OMSetBlendState)cvt[35])(m_ctx, oldBS, oldBF, oldSM);
        ((PFN_D3D11OMSetDepthStencilState)cvt[36])(m_ctx, oldDSS, oldSR);

        if (oldSrv) oldSrv->Release(); if (oldDS) oldDS->Release(); if (oldHS) oldHS->Release();
        if (oldGS)  oldGS->Release();  if (oldPS) oldPS->Release(); if (oldVS) oldVS->Release();
        if (oldIL)  oldIL->Release();  if (oldRS) oldRS->Release();
        if (oldDSS) oldDSS->Release(); if (oldBS) oldBS->Release(); if (oldDsv) oldDsv->Release();
        for (int i = 0; i < 8; i++) { if (oldRtvs[i]) oldRtvs[i]->Release(); }
    }

    HRESULT DoPresent(UINT syncInterval, UINT flags, const DXGI_PRESENT_PARAMETERS* pParams, bool isPresent1) {
        if (flags & DXGI_PRESENT_TEST) {
            if (m_portalActive && m_portalSc) {
                return m_portalSc->Present(0, DXGI_PRESENT_TEST);
            }
            return isPresent1 ? m_real->Present1(syncInterval, flags, pParams) : m_real->Present(syncInterval, flags);
        }

        EnsureRenderThreadMmcss();

        // Check Singularity Portal & Dual-Screen 2P Portal lifecycle cleanly on RenderThread
        MaybeLaunchSingularityPortal();
        MaybeFinalizeSingularitySwapChain();
        if (g_dualPlan.dualScreen) {
            MaybeLaunchDualSecondPortal();
            MaybeFinalizeDualSecondSwapChain();
            if (m_secondActive && m_secondSc && m_secondRtv) {
                EnterCriticalSection(&m_lock);
                BlitRotatedToRtv(m_secondRtv, m_secondParams->portalW, m_secondParams->portalH, DXGI_MODE_ROTATION_IDENTITY, 2);
                LeaveCriticalSection(&m_lock);
                m_secondSc->Present(0, m_secondTearing ? DXGI_PRESENT_ALLOW_TEARING : 0u);
            }
        }

        LARGE_INTEGER tStart;
        QueryPerformanceCounter(&tStart);
        int64_t workUs = (m_lastReturnQpc != 0)
            ? ((tStart.QuadPart - m_lastReturnQpc) * 1000000LL) / g_qpcFreq
            : 4500;
        if (workUs > 0 && workUs < 100000) {
            if (workUs > m_peakWorkUs) m_peakWorkUs = workUs;
            else m_peakWorkUs = (m_peakWorkUs * 63 + workUs) / 64;
            if (workUs > m_estPeriodUs) m_jitCooldown = 4; // Spike detected -> suppress JIT immediately!
        }

        HRESULT hr = S_OK;
        LARGE_INTEGER tFlip = tStart;
        int64_t jitAppliedUs = 0;
        int64_t callStart=0, rotationDone=0;
        int64_t flushDone=0, vblankStart=0, vblankEnd=0;
        m_metrics.budget(m_frameCount+1);
        bool portalImmediate = false;
        bool suppressed=false;

        if (m_portalActive && m_portalSc && m_portalRtv) {
            // === PROJECT SINGULARITY HOT PATH: rot=1 HARDWARE INDEPENDENT FLIP ===
            EnterCriticalSection(&m_lock);
            m_metrics.begin(m_ctx,m_frameCount+1,g_cfg.debugStats);
            BlitRotatedToRtv(m_portalRtv, m_portalParams->portalW, m_portalParams->portalH, m_portalOrigRot, g_dualPlan.dualScreen ? 1 : 0);
            m_metrics.end(m_ctx);
            rotationDone=AmeNowQpc();
            ((PFN_D3D11Flush)GetVTable(m_ctx)[111])(m_ctx);
            flushDone=AmeNowQpc();
            LeaveCriticalSection(&m_lock);

            bool minimized = (m_origDesc.OutputWindow && IsIconic(m_origDesc.OutputWindow) != FALSE);
            if (!minimized && m_portalTearing && !m_kmtAdapter) {
                UINT64 now = GetTickCount64();
                if (now - m_lastKmtRefreshMs >= 500) {
                    m_lastKmtRefreshMs = now;
                    RefreshKmtMonitorBinding(m_portalParams->portalHwnd, false);
                }
            }
            if (!minimized && m_portalTearing && m_kmtAdapter && g_fnKmtWaitVB) {
                D3DKMT_WAITFORVERTICALBLANKEVENT wvb = { m_kmtAdapter, 0, m_kmtVidPn };
                // Observe only late arrivals. The read never changes the clock
                // or turns into another pacing wait on the steady path.
                if (m_lastFlipQpc && __atomic_load_n(&g_inSong,__ATOMIC_RELAXED)) {
                    const int64_t stamp=AmeNowQpc();
                    const UINT age=AmeElapsedUs(m_lastFlipQpc,stamp,g_qpcFreq);
                    if (AmeNearDeadline(age,(UINT)m_estPeriodUs)) {
                        D3DKMT_GETSCANLINE line={m_kmtAdapter,m_kmtVidPn,0,0};
                        const bool known=g_fnKmtGetSL && g_fnKmtGetSL(&line)==0;
                        AmeRecord(AmeDeadline,stamp,m_lastFlipQpc,m_frameCount+1,age,
                            known ? line.ScanLine : 0u,known ? line.InVerticalBlank ? 2u : 1u : 0u,
                            AmeElapsedUs(stamp,AmeNowQpc(),g_qpcFreq));
                    }
                }
                // Submit a completed frame for the *upcoming* refresh, then keep
                // the same KMT clock for the producer. A late frame or background
                // session keeps the original immediate path. Never present twice.
                const int64_t ready=AmeNowQpc();
                const UINT age=AmeElapsedUs(m_lastFlipQpc,ready,g_qpcFreq);
                const bool lead=g_ameCfg.singularityQueueAhead && !m_queueBlocked &&
                    m_lastFlipQpc && m_estPeriodUs>5000 && age<(UINT)m_estPeriodUs-5000u &&
                    AmePulseIsOurProcessForeground();
                if (lead) {
                    callStart=ready;
                    hr=m_portalSc->Present(1,0);
                    if (hr!=S_OK) m_queueLag=0;
                    if (FAILED(hr)) m_queueBlocked=true;
                }
                vblankStart=AmeNowQpc();
                const bool crossed=lead && AmeElapsedUs(m_lastFlipQpc,vblankStart,g_qpcFreq)>=(UINT)m_estPeriodUs;
                LONG kmtSt = crossed ? 0 : g_fnKmtWaitVB(&wvb);
                vblankEnd=AmeNowQpc();
                if (lead) {
                    if (kmtSt!=0) CloseKmtAdapter();
                    // Several consecutive queued refreshes mean the compositor
                    // is adding latency. Fall back for the rest of this session.
                    if (hr==S_OK && (m_frameCount & 15u)==0) {
                        DXGI_FRAME_STATISTICS stats={};
                        UINT latest=0;
                        bool behind=m_portalSc->GetFrameStatistics(&stats)==S_OK &&
                            m_portalSc->GetLastPresentCount(&latest)==S_OK &&
                            latest>stats.PresentCount && latest-stats.PresentCount>=2u;
                        m_queueLag=behind ? m_queueLag+1 : 0;
                        if (m_queueLag>=4) {
                            m_queueBlocked=true;
                            LogRaw("Singularity: queued flips lagged, reverting to immediate pacing");
                        }
                    }
                } else if (kmtSt == 0) {
                    if (g_cfg.scanlineOffsetUs > 0) HighPrecisionDelayUs((int64_t)g_cfg.scanlineOffsetUs);
                    callStart=AmeNowQpc();
                    hr = m_portalSc->Present(0, DXGI_PRESENT_ALLOW_TEARING);
                    portalImmediate = hr == S_OK;
                    if (FAILED(hr)) {
                        m_portalTearing = false;
                        LogRaw("Singularity: immediate presentation rejected; using synchronized presentation");
                        callStart=AmeNowQpc();
                        hr = m_portalSc->Present(1, 0);
                    }
                } else {
                    // Display sleeping / Win+L / disconnected: rate-limit rebind & fall back to VSync + Sleep(16) (no 10k FPS spin!)
                    CloseKmtAdapter();
                    m_lastKmtRefreshMs = GetTickCount64();
                    callStart=AmeNowQpc();
                    hr = m_portalSc->Present(1, 0);
                    if (hr == DXGI_STATUS_OCCLUDED || FAILED(hr)) Sleep(16);
                }
                QueryPerformanceCounter(&tFlip);
                if (g_cfg.debugStats && g_fnKmtGetSL && m_kmtAdapter) {
                    D3DKMT_GETSCANLINE gs = { m_kmtAdapter, m_kmtVidPn, 0, 0 };
                    if (g_fnKmtGetSL(&gs) == 0) { m_lastFlipSL = gs.ScanLine; m_lastFlipInVB = gs.InVerticalBlank ? 1 : 0; }
                }
            } else {
                callStart=AmeNowQpc();
                hr = m_portalSc->Present(1, 0);
                if (hr == S_OK && !minimized && m_portalWaitable) WaitForSingleObjectEx(m_portalWaitable, 200, FALSE);
                else if (minimized || hr == DXGI_STATUS_OCCLUDED || FAILED(hr)) Sleep(16);
                QueryPerformanceCounter(&tFlip);
            }

            const bool notifyOcclusion=m_occlusion.needsRaise(hr,minimized);
            if (hr == S_OK && !m_portalPresented) {
                m_portalPresented = true;
                UINT64 now = GetTickCount64();
                char msg[196];
                wsprintfA(msg, "Singularity: first portal frame ok immediate=%u coverMs=%u switchMs=%u",
                          portalImmediate ? 1u : 0u, (UINT)(now - m_portalParams->coveredAt),
                          (UINT)(now - m_portalParams->switchedAt));
                LogRaw(msg);
            }
            if (hr != S_OK) {
                suppressed=true;
                if (m_portalBadStreak==0) __atomic_fetch_add(&g_timeline.presentFallbacks,1u,__ATOMIC_RELAXED);
                m_portalBadStreak++;
                UINT64 nowMs = GetTickCount64();
                if (m_portalBadStreak == 1 || (nowMs - m_lastPortalErrLogMs >= 2000)) {
                    m_lastPortalErrLogMs = nowMs;
                    char msg[240];
                    wsprintfA(msg, "Singularity WARN: Portal Present hr=0x%08X streak=%u min=%d tear=%d",
                              (UINT)hr, m_portalBadStreak, minimized ? 1 : 0, m_portalTearing ? 1 : 0);
                    LogFlush(msg);
                }
                if (!m_portalPresented && !minimized && nowMs - m_portalParams->switchedAt > 5000) {
                    TeardownSingularityPortal("NoFirstFrame");
                    m_portalBadStreak = 0;
                    hr = S_OK;
                } else if (!minimized && hr == DXGI_STATUS_OCCLUDED) {
                    if (notifyOcclusion && m_portalParams && m_portalParams->portalHwnd) {
                        m_occlusion.posted=PostMessageW(m_portalParams->portalHwnd, WM_APP_PORTAL_RAISE, 0, 0)!=FALSE;
                    }
                    // Keep Unity out of permanent occluded state while Portal self-heals
                    hr = S_OK;
                } else if (!minimized && FAILED(hr) && m_portalBadStreak >= 60) {
                    LogFlush("Singularity RECOVERY: Portal Present failed 60 frames -> falling back to Unity swapchain");
                    TeardownSingularityPortal("PortalPresentFailed");
                    m_portalBadStreak = 0;
                    hr = S_OK;
                }
            } else if (m_portalBadStreak > 0) {
                __atomic_fetch_add(&g_timeline.displayRecoveries,1u,__ATOMIC_RELAXED);
                char msg[160];
                wsprintfA(msg, "Singularity: Portal Present recovered after %u frame(s)", m_portalBadStreak);
                LogFlush(msg);
                m_portalBadStreak = 0;
            }

            // Track exact hardware VBlank period (supports 45 Hz .. 600 Hz!) & apply Adaptive JIT Phase Delay (<= 83 Hz only)
            if (m_lastFlipQpc != 0) {
                int64_t ivUs = ((tFlip.QuadPart - m_lastFlipQpc) * 1000000LL) / g_qpcFreq;
                m_estPeriodUs=AmeTrackPeriod(m_modePeriodUs,m_estPeriodUs,ivUs);
            }
            if (m_jitCooldown > 0) {
                m_jitCooldown--;
            } else if (hr == S_OK && !minimized && m_estPeriodUs >= 12000 && g_cfg.jitMarginMs > 0 && g_cfg.jitMaxDelayMs > 0) {
                int64_t safeBudget = m_estPeriodUs - m_peakWorkUs - (int64_t)g_cfg.jitMarginMs * 1000LL;
                int64_t maxJitUs   = (int64_t)g_cfg.jitMaxDelayMs * 1000LL;
                if (safeBudget > 500) {
                    if (safeBudget > maxJitUs) safeBudget = maxJitUs;
                    jitAppliedUs = safeBudget;
                    HighPrecisionDelayUs(jitAppliedUs);
                }
            }
        } else {
            // === PRE-SINGULARITY BOOT / FALLBACK PATH ===
            EnterCriticalSection(&m_lock);
            if (m_shadowTex && m_ctx) {
                if (g_dualPlan.dualScreen && g_dualCanvasLocked) {
                    EnsureDualMon1BackbufferMatchesClient();
                    if (!m_cachedBackRtv) RebuildCachedBackRtv();
                    if (m_cachedBackRtv) BlitRotatedToRtv(m_cachedBackRtv, m_swapW, m_swapH, DXGI_MODE_ROTATION_IDENTITY, 1);
                } else {
                    IUnknownExact* realBack = nullptr;
                    if (SUCCEEDED(m_real->GetBuffer(0, IID_ID3D11Texture2D, (void**)&realBack)) && realBack) {
                        if (m_origDesc.SampleDesc.Count > 1) {
                            ((PFN_D3D11ResolveSubresource)GetVTable(m_ctx)[57])(m_ctx, realBack, 0, m_shadowTex, 0, m_realFormat);
                        } else {
                            ((PFN_D3D11CopyResource)GetVTable(m_ctx)[47])(m_ctx, realBack, m_shadowTex);
                        }
                        realBack->Release();
                    }
                }
            }
            LeaveCriticalSection(&m_lock);

            bool minimized = (m_origDesc.OutputWindow && IsIconic(m_origDesc.OutputWindow) != FALSE);
            const bool synced = g_cfg.pacer == PACER_VBLANK ||
                (g_cfg.pacer == PACER_SINGULARITY && m_portalLaunched && !m_portalParams &&
                 (g_cfg.selfHealHz == 59 || g_cfg.selfHealHz == 60));
            if (!minimized && (synced || (g_cfg.pacer == PACER_SCANLINE && m_tearingSupported)) && !m_isFullscreen && g_fnKmtWaitVB) {
                // Pace against the actual output without rotating the desktop.
                // Only one clock owns pacing. Do not also wait on the
                // frame-latency handle or queue a second vertical sync.
                if (!m_kmtAdapter) {
                    UINT64 nowMs = GetTickCount64();
                    if (nowMs - m_lastKmtRefreshMs >= 500) {
                        m_lastKmtRefreshMs = nowMs;
                        RefreshKmtMonitorBinding(m_origDesc.OutputWindow, false);
                    }
                }
                if (m_kmtAdapter) {
                    ((PFN_D3D11Flush)GetVTable(m_ctx)[111])(m_ctx);
                    D3DKMT_WAITFORVERTICALBLANKEVENT wvb = { m_kmtAdapter, 0, m_kmtVidPn };
                    LONG kmtSt = g_fnKmtWaitVB(&wvb);
                    if (kmtSt == 0) {
                        if (synced) {
                            // A small phase offset keeps a 60 Hz portrait flip
                            // away from the compositor's refresh boundary. Keep
                            // depth one and never request tearing on this path.
                            HighPrecisionDelayUs(2000);
                            hr = isPresent1 ? m_real->Present1(0, flags & ~DXGI_PRESENT_ALLOW_TEARING, pParams)
                                            : m_real->Present(0, flags & ~DXGI_PRESENT_ALLOW_TEARING);
                        } else {
                            if (g_cfg.scanlineOffsetUs > 0) HighPrecisionDelayUs((int64_t)g_cfg.scanlineOffsetUs);
                            hr = m_real->Present(0, DXGI_PRESENT_ALLOW_TEARING);
                        }
                    } else {
                        // A disconnected or sleeping output must not keep a
                        // stale adapter spinning. Re-open at the next retry.
                        CloseKmtAdapter();
                        m_lastKmtRefreshMs = GetTickCount64();
                        hr = m_real->Present(1, 0);
                        if (hr == DXGI_STATUS_OCCLUDED || FAILED(hr)) Sleep(16);
                    }
                    QueryPerformanceCounter(&tFlip);
                    if (m_lastFlipQpc != 0) {
                        int64_t ivUs = ((tFlip.QuadPart - m_lastFlipQpc) * 1000000LL) / g_qpcFreq;
                        m_estPeriodUs=AmeTrackPeriod(m_modePeriodUs,m_estPeriodUs,ivUs);
                    }
                    if (m_jitCooldown > 0) {
                        m_jitCooldown--;
                    } else if (hr == S_OK && m_estPeriodUs >= 12000 && g_cfg.jitMarginMs > 0 && g_cfg.jitMaxDelayMs > 0) {
                        int64_t safeBudget = m_estPeriodUs - m_peakWorkUs - (int64_t)g_cfg.jitMarginMs * 1000LL;
                        int64_t maxJitUs   = (int64_t)g_cfg.jitMaxDelayMs * 1000LL;
                        if (safeBudget > 500) {
                            if (safeBudget > maxJitUs) safeBudget = maxJitUs;
                            jitAppliedUs = safeBudget;
                            HighPrecisionDelayUs(jitAppliedUs);
                        }
                    }
                } else {
                    hr = isPresent1 ? m_real->Present1(1, flags & ~DXGI_PRESENT_ALLOW_TEARING, pParams)
                                    : m_real->Present(1, flags & ~DXGI_PRESENT_ALLOW_TEARING);
                    if (hr == DXGI_STATUS_OCCLUDED || FAILED(hr)) Sleep(16);
                    QueryPerformanceCounter(&tFlip);
                }
            } else {
                UINT effSync = (g_cfg.pacer == PACER_NATIVE) ? syncInterval : (UINT)(g_cfg.syncOverride >= 0 ? g_cfg.syncOverride : (int)syncInterval);
                UINT effFlags = flags & ~DXGI_PRESENT_ALLOW_TEARING;
                if (!minimized && effSync == 0 && m_tearingSupported && !m_isFullscreen) effFlags |= DXGI_PRESENT_ALLOW_TEARING;
                hr = isPresent1 ? m_real->Present1(minimized ? 1 : effSync, effFlags, pParams) : m_real->Present(minimized ? 1 : effSync, effFlags);
                if (hr == S_OK && !minimized && m_useWaitable && m_waitable) WaitForSingleObjectEx(m_waitable, 200, FALSE);
                else if (minimized || hr == DXGI_STATUS_OCCLUDED || FAILED(hr)) Sleep(16);
                QueryPerformanceCounter(&tFlip);
            }
        }

        LARGE_INTEGER tEnd;
        QueryPerformanceCounter(&tEnd);

        m_frameCount++;
        g_exoPresentCount      = m_frameCount;
        g_exoLastJitUs         = (UINT32)(jitAppliedUs > 0 ? jitAppliedUs : 0);
        g_exoSingularityActive = m_portalActive ? 1 : 0;
        g_exoTearingActive     = ((m_portalActive && portalImmediate) ||
                                  (g_cfg.pacer == PACER_SCANLINE && m_tearingSupported && !m_isFullscreen && m_kmtAdapter != 0)) ? 1 : 0;
        if (m_frameCount == 1) {
            char msg[200];
            wsprintfA(msg, "First Present %s pacer=%s hr=0x%08x waitable=%d displayRotationRequested=%d",
                      SUCCEEDED(hr) ? "OK!" : "failed", PacerName(g_cfg.pacer), (UINT)hr,
                      m_useWaitable ? 1 : 0, g_cfg.pacer==PACER_SINGULARITY ? 1 : 0);
            LogRaw(msg);
        }

        if (FAILED(hr) || (suppressed && hr==S_OK && !m_portalActive)) ++g_presentErrors;
        const bool submitted=hr==S_OK && !suppressed;
        if (submitted) __atomic_store_n(&g_timeline.frameSubmit,tFlip.QuadPart,__ATOMIC_RELEASE);
        // Sample completions without changing which synchronization path owns
        // the wait. Rotation wall time is not a GPU timestamp measurement.
        if (rotationDone)
            AmeRecord(AmeRotate,rotationDone,tStart.QuadPart,m_frameCount,
                AmeElapsedUs(tStart.QuadPart,rotationDone,g_qpcFreq),
                AmeElapsedUs(rotationDone,callStart,g_qpcFreq),
                AmeElapsedUs(callStart,tFlip.QuadPart,g_qpcFreq),callStart ? 1u : 0u);
        const UINT interval=submitted ? AmeElapsedUs(m_lastFlipQpc,tFlip.QuadPart,g_qpcFreq) : 0;
        // These are wall intervals, not proof of GPU work. A late return
        // from the OS is indistinguishable here from a descheduled thread.
        // Record the extra breakdown only on slow frames. The tail belongs
        // to producerUs, whereas post-flip pacing precedes producerUs.
        if (rotationDone && AmeSlowFrame(interval,(UINT)m_modePeriodUs)) {
            AmeRecord(AmePortalParts,tFlip.QuadPart,vblankStart,m_frameCount,
                AmeElapsedUs(rotationDone,flushDone,g_qpcFreq),
                vblankStart ? AmeElapsedUs(vblankStart,vblankEnd,g_qpcFreq) : UINT32_MAX,
                AmeElapsedUs(m_lastFlipQpc,m_lastReturnQpc,g_qpcFreq),m_previousTailUs);
        }
        AmeRecord(AmePresent,tFlip.QuadPart,tStart.QuadPart,m_frameCount,interval,
            AmeElapsedUs(m_lastReturnQpc,tStart.QuadPart,g_qpcFreq),
            (submitted ? 1u : 0u) | (m_portalActive ? 2u : 0u) | (portalImmediate ? 4u : 0u),
            (uint32_t)m_estPeriodUs);
        if (m_lastFlipQpc != 0 && submitted) {
            int64_t ivUs = ((tFlip.QuadPart - m_lastFlipQpc) * 1000000LL) / g_qpcFreq;
            ++g_intervalCount;
            if (ivUs > 20000) ++g_intervalOver20;
            if (ivUs > 25000) ++g_intervalOver25;
            if (ivUs > 30000) ++g_intervalOver30;
            if (ivUs > 50000) ++g_intervalOver50;
            m_winFrames++;
            m_sumWorkUs += workUs;
            m_sumJitUs += jitAppliedUs;
            m_sumIntervalUs += ivUs;
            if (ivUs > m_maxIntervalUs) m_maxIntervalUs = ivUs;
            if (ivUs > 20000) m_gt20++;
            if (ivUs > 25000) m_gt25++;
            if (ivUs > 30000) m_gt30++;
        }
        m_lastFlipQpc   = submitted ? tFlip.QuadPart : 0;
        m_lastReturnQpc = tEnd.QuadPart;

        // Sample the active chain at a bounded rate. The full debug path
        // reuses the very same refresh deltas, with higher sample density.
        if (!submitted) {
            m_refreshTrace.reset();
        } else if (g_cfg.debugStats || m_refreshWindow.sample(m_frameCount,interval,(UINT)m_estPeriodUs)) {
            IDXGISwapChain1* activeSc=(m_portalActive && m_portalSc) ? m_portalSc : m_real;
            DXGI_FRAME_STATISTICS st={};
            const HRESULT stat=activeSc->GetFrameStatistics(&st);
            const auto d=m_refreshTrace.observe(stat==S_OK, st.PresentCount,
                            st.PresentRefreshCount, st.SyncQPCTime.QuadPart, g_timeline);
            AmeRecord(AmeRefresh,AmeNowQpc(),stat==S_OK ? st.SyncQPCTime.QuadPart : 0,
                m_frameCount,d.presents,d.refreshes,d.syncUs,stat!=S_OK ? 0u : d.repeated ? 1u : d.presents ? 3u : 2u);
            if (g_cfg.debugStats) {
                if (d.repeated) ++m_unchanged;
                if (d.presents) {
                    m_presentSteps+=d.presents;
                    m_refreshSteps+=d.refreshes;
                    if (d.refreshes>d.presents) m_lagSteps+=d.refreshes-d.presents;
                    if (d.refreshes<d.presents) m_leadSteps+=d.presents-d.refreshes;
                    if (d.presents==1 && d.refreshes>0) {
                        ++m_adjacentRefresh;
                        m_statRefreshSkips+=d.refreshes-1;
                    } else if (d.presents>1) ++m_nonAdjacent;
                    if (d.presents==1 && d.syncUs && d.syncUs<500000) {
                        ++m_statSamples;
                        m_statSumQpcUs+=d.syncUs;
                        if (d.syncUs>m_statMaxQpcUs) m_statMaxQpcUs=d.syncUs;
                        if (d.syncUs>25000) ++m_statGt25;
                    }
                }
            }
        }
        if (g_cfg.debugStats) {

            if (m_winFrames >= 300) {
                UINT avgIv   = (UINT)(m_sumIntervalUs / m_winFrames);
                UINT avgWork = (UINT)(m_sumWorkUs / m_winFrames);
                UINT avgJit  = (UINT)(m_sumJitUs / m_winFrames);
                UINT avgQpc  = m_statSamples ? (UINT)(m_statSumQpcUs / m_statSamples) : 0;

                char outDev[32] = "?"; UINT outRot = 0;
                IDXGIOutput* out = nullptr;
                if (SUCCEEDED(GetContainingOutput(&out)) && out) {
                    DXGI_OUTPUT_DESC od = {};
                    if (SUCCEEDED(out->GetDesc(&od))) { WideToAscii(od.DeviceName, outDev, sizeof(outDev)); outRot = od.Rotation; }
                    out->Release();
                }

                const char* pTag = m_portalActive ? (portalImmediate ? "SG-T" : "SG-V") : PacerName(g_cfg.pacer);
                char msg[544];
                wsprintfA(msg,
                    "Stats[%u f] %s out=%s(rot=%u) | flip avg=%u.%ums max=%u.%ums (>20:%u >25:%u >30:%u) | work=%u.%ums jit=%u.%ums sl=%u(vb=%u) | hwStat(n=%u) avg=%u.%ums max=%u.%ums >25:%u skips:%u",
                    m_frameCount, pTag, outDev, outRot,
                    avgIv / 1000, (avgIv % 1000) / 100,
                    (UINT)(m_maxIntervalUs / 1000), (UINT)((m_maxIntervalUs % 1000) / 100),
                    m_gt20, m_gt25, m_gt30,
                    avgWork / 1000, (avgWork % 1000) / 100,
                    avgJit / 1000, (avgJit % 1000) / 100,
                    m_lastFlipSL, m_lastFlipInVB,
                    m_statSamples, avgQpc / 1000, (avgQpc % 1000) / 100,
                    (UINT)(m_statMaxQpcUs / 1000), (UINT)((m_statMaxQpcUs % 1000) / 100),
                    m_statGt25, m_statRefreshSkips);
                size_t end = 0;
                while (end < sizeof(msg)-160 && msg[end]) ++end;
                wsprintfA(msg+end, " adjacent=%u nonadjacent=%u fg=%u stale=%u presentSteps=%u refreshSteps=%u",
                          m_adjacentRefresh,m_nonAdjacent,AmePulseIsOurProcessForeground() ? 1u : 0u,
                          m_unchanged,m_presentSteps,m_refreshSteps);
                LogRaw(msg);
                // This aggregate exists only for opt-in frame diagnostics.
                // No image, account data or HWND crosses the MCP boundary.
                wsprintfA(msg, "[Cadence] pid=%u sequence=%u samples=%u over25=%u pairs=%u gaps=%u multi=%u stale=%u lag=%u lead=%u",
                          (UINT)GetCurrentProcessId(),m_frameCount,m_winFrames,m_gt25,m_adjacentRefresh,m_statRefreshSkips,
                          m_nonAdjacent,m_unchanged,m_lagSteps,m_leadSteps);
                LogRaw(msg);

                m_winFrames = 0; m_sumPresentUs = 0; m_sumWorkUs = 0; m_sumJitUs = 0;
                m_sumIntervalUs = 0; m_maxIntervalUs = 0; m_gt20 = 0; m_gt25 = 0; m_gt30 = 0;
                m_statSamples = 0; m_statSumQpcUs = 0; m_statMaxQpcUs = 0; m_statGt25 = 0; m_statRefreshSkips = 0;
                m_adjacentRefresh = m_nonAdjacent = 0;
                m_unchanged = m_presentSteps = m_refreshSteps = 0;
                m_lagSteps = m_leadSteps = 0;
            }
        } else if (m_winFrames >= 300) {
            m_winFrames = 0; m_sumPresentUs = 0; m_sumWorkUs = 0; m_sumJitUs = 0;
            m_sumIntervalUs = 0; m_maxIntervalUs = 0; m_gt20 = 0; m_gt25 = 0; m_gt30 = 0;
        }

        m_previousTailUs=AmeElapsedUs(tEnd.QuadPart,AmeNowQpc(),g_qpcFreq);
        return hr;
    }

    volatile LONG       m_refCount;
    CRITICAL_SECTION    m_lock;
    IDXGISwapChain1*    m_real;
    IDXGISwapChain2*    m_real2;
    IDXGISwapChain3*    m_real3;
    AmeGpuMetrics       m_metrics;
    IUnknownExact*      m_device;
    IUnknownExact*      m_ctx;
    IUnknownExact*      m_shadowTex;
    IUnknownExact*      m_resolveTex;
    IUnknownExact*      m_shadowSrv;
    IUnknownExact*      m_cachedBackRtv;
    IUnknownExact*      m_rotVS;
    IUnknownExact*      m_rotPS90;
    IUnknownExact*      m_rotPS270;
    SliceShaderBank     m_sliceShaders = {};
    UINT                m_swapW;
    UINT                m_swapH;
    DXGI_SWAP_CHAIN_DESC m_origDesc;
    DXGI_FORMAT         m_realFormat;
    bool                m_tearingSupported;
    bool                m_useWaitable;
    HANDLE              m_waitable;
    HANDLE              m_hiResTimer;
    BOOL                m_isFullscreen;

    // Singularity Twin-HWND Portal state
    PortalThreadParams* m_portalParams;
    HANDLE              m_portalThread;
    IDXGISwapChain1*    m_portalSc;
    IUnknownExact*      m_portalRtv;
    HANDLE              m_portalWaitable;
    bool                m_portalActive;
    bool                m_portalTearing = false;
    bool                m_portalPresented = false;
    AmePortalOcclusion  m_occlusion;
    bool                m_portalLaunched;
    UINT                m_nextPortalProbe = 0;
    UINT64              m_portalDeadline = 0;
    UINT                m_portalOrigRot;
    UINT                m_portalBadStreak;
    UINT64              m_lastPortalErrLogMs;

    // Dual-Screen 2P Secondary Portal state
    DualSecondThreadParams* m_secondParams = nullptr;
    HANDLE                  m_secondThread = nullptr;
    IDXGISwapChain1*        m_secondSc = nullptr;
    IUnknownExact*          m_secondRtv = nullptr;
    bool                    m_secondActive = false;
    bool                    m_secondTearing = false;
    bool                    m_secondLaunched = false;

    UINT    m_kmtAdapter;
    UINT    m_kmtVidPn;
    UINT64  m_lastKmtRefreshMs;
    wchar_t m_kmtDevName[32];
    DWORD   m_renderThreadBoostedTid;

    UINT    m_frameCount;
    bool m_queueBlocked = false;
    UINT m_queueLag = 0;
    int64_t m_lastFlipQpc;
    int64_t m_lastReturnQpc;
    uint32_t m_previousTailUs=0;
    int64_t m_modePeriodUs;
    int64_t m_estPeriodUs;
    int64_t m_peakWorkUs;
    int     m_jitCooldown;
    UINT    m_winFrames;
    int64_t m_sumPresentUs;
    int64_t m_sumWorkUs;
    int64_t m_sumJitUs;
    int64_t m_sumIntervalUs;
    int64_t m_maxIntervalUs;
    UINT    m_gt20, m_gt25, m_gt30;
    UINT    m_lastFlipSL, m_lastFlipInVB;

    AmeRefreshTrace m_refreshTrace = {};
    AmeRefreshWindow m_refreshWindow = {};
    UINT    m_adjacentRefresh=0, m_nonAdjacent=0;
    UINT    m_unchanged=0, m_presentSteps=0, m_refreshSteps=0;
    UINT    m_lagSteps=0, m_leadSteps=0;
    UINT    m_statSamples;
    int64_t m_statSumQpcUs, m_statMaxQpcUs;
    UINT    m_statGt25, m_statRefreshSkips;
};

// ----------------------------------------------------------------------------
// Factory Hooks
// ----------------------------------------------------------------------------
static bool CheckTearingSupport(void* pFactory) {
    if (!g_cfg.allowTearing || !pFactory) return false;
    IUnknownExact* f5 = nullptr;
    if (SUCCEEDED(((IUnknownExact*)pFactory)->QueryInterface(IID_IDXGIFactory5, (void**)&f5)) && f5) {
        BOOL allow = FALSE;
        HRESULT hr = ((PFN_CheckFeatureSupport)GetVTable(f5)[28])(f5, DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allow, sizeof(allow));
        f5->Release();
        return SUCCEEDED(hr) && allow != FALSE;
    }
    return false;
}

static void LogWindowGeometry(HWND hwnd) {
    if (!hwnd) return;
    RECT wr = {}, cr = {}; GetWindowRect(hwnd, &wr); GetClientRect(hwnd, &cr);
    char devA[32] = "?";
    HMONITOR hm = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    MONITORINFOEXW mi = {}; mi.cbSize = sizeof(mi);
    if (hm && GetMonitorInfoW(hm, &mi)) WideToAscii(mi.szDevice, devA, sizeof(devA));
    char msg[320];
    wsprintfA(msg, "HWND=%p mon=%s(%dx%d@%d,%d) winRect=[%d,%d,%d,%d] client=%dx%d",
              hwnd, devA,
              mi.rcMonitor.right - mi.rcMonitor.left, mi.rcMonitor.bottom - mi.rcMonitor.top,
              mi.rcMonitor.left, mi.rcMonitor.top,
              wr.left, wr.top, wr.right, wr.bottom,
              cr.right - cr.left, cr.bottom - cr.top);
    LogRaw(msg);
}

static HRESULT CreateUpgradedFlipSwapChain(
    void* pFactory, IUnknownExact* pDevice, HWND hWnd,
    const DXGI_SWAP_CHAIN_DESC& origDesc, IDXGISwapChain1** ppOutWrapper)
{
    char msg[384];
    IUnknownExact *d3dDev = nullptr, *factory2 = nullptr;
    if (FAILED(pDevice->QueryInterface(IID_ID3D11Device, (void**)&d3dDev)) || !d3dDev ||
        FAILED(((IUnknownExact*)pFactory)->QueryInterface(IID_IDXGIFactory2, (void**)&factory2)) || !factory2) {
        if (d3dDev) d3dDev->Release();
        if (factory2) factory2->Release();
        return E_FAIL;
    }

    // Ensure Layer-1 WASAPI Audio Exoskeleton hook is armed BEFORE CRIWare initializes audio!
    if (g_isSinmaiExe && g_cfg.audioMode != EXO_AUDIO_OFF) {
        ExoAudioEnsureReady(150);
    }

    // Behavioral Fingerprinting: promote Unity's UI / Judge thread (CreateSwapChain caller) to MMCSS "Games" High!
    if (g_cfg.rtBoost && g_fnAvSetMm) {
        static volatile DWORD s_uiBoostedTid = 0;
        DWORD tid = GetCurrentThreadId();
        if (s_uiBoostedTid != tid) {
            s_uiBoostedTid = tid;
            DWORD idx = 0;
            HANDLE h = g_fnAvSetMm(L"Games", &idx);
            BOOL pr = (h && g_fnAvSetPrio) ? g_fnAvSetPrio(h, 1) : FALSE;
            wsprintfA(msg, "RTBoost: UI/JudgeThread T:%u MMCSS='Games' handle=%p highPrio=%d (pure Layer-1!)",
                      (UINT)tid, h, pr ? 1 : 0);
            LogRaw(msg);
        }
    }

    bool tearingOk = CheckTearingSupport(pFactory);
    DXGI_FORMAT realFmt = ToFlipCompatibleFormat(origDesc.BufferDesc.Format);
    UINT w = origDesc.BufferDesc.Width, h = origDesc.BufferDesc.Height;
    if (w == 0 || h == 0) {
        RECT cr = {};
        if (GetClientRect(hWnd, &cr)) { if (w == 0) w = (UINT)(cr.right - cr.left); if (h == 0) h = (UINT)(cr.bottom - cr.top); }
    }

    bool wantWaitable = g_cfg.useWaitable;
    DXGI_SWAP_CHAIN_DESC1 d1 = {};
    d1.Width = w; d1.Height = h; d1.Format = realFmt; d1.SampleDesc.Count = 1;
    d1.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    d1.BufferCount = (UINT)g_cfg.bufferCount;
    d1.Scaling     = DXGI_SCALING_STRETCH;
    d1.SwapEffect  = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    d1.AlphaMode   = DXGI_ALPHA_MODE_IGNORE;
    d1.Flags       = 0;
    if (wantWaitable) d1.Flags |= DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
    if (tearingOk)    d1.Flags |= DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;

    PFN_CreateSwapChainForHwnd fnCreateHwnd = g_origCreateSwapChainForHwnd
        ? g_origCreateSwapChainForHwnd : (PFN_CreateSwapChainForHwnd)GetVTable(factory2)[15];

    IDXGISwapChain1* realSc = nullptr;
    EnterCriticalSection(&g_cs);
    g_inOurCreateTid = GetCurrentThreadId();
    HRESULT hr = fnCreateHwnd(factory2, pDevice, hWnd, &d1, nullptr, nullptr, &realSc);
    if (FAILED(hr) && tearingOk) {
        tearingOk = false; d1.Flags &= ~DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;
        hr = fnCreateHwnd(factory2, pDevice, hWnd, &d1, nullptr, nullptr, &realSc);
    }
    bool waitableActive = wantWaitable;
    if (FAILED(hr) && waitableActive) {
        waitableActive = false; d1.Flags &= ~DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
        hr = fnCreateHwnd(factory2, pDevice, hWnd, &d1, nullptr, nullptr, &realSc);
    }
    g_inOurCreateTid = 0;
    LeaveCriticalSection(&g_cs);
    factory2->Release();

    if (FAILED(hr) || !realSc) { d3dDev->Release(); return hr; }

    HANDLE hWait = nullptr;
    if (waitableActive) {
        IDXGISwapChain2* sc2 = nullptr;
        if (SUCCEEDED(realSc->QueryInterface(IID_IDXGISwapChain2, (void**)&sc2)) && sc2) {
            sc2->SetMaximumFrameLatency((UINT)g_cfg.maxLatency);
            hWait = sc2->GetFrameLatencyWaitableObject();
            sc2->Release();
        }
        if (!hWait) waitableActive = false;
    }

    DXGI_SWAP_CHAIN_DESC1 actual = {};
    realSc->GetDesc1(&actual);

    IUnknownExact* d3dCtx = nullptr;
    ((PFN_D3D11GetImmediateContext)GetVTable(d3dDev)[40])(d3dDev, &d3dCtx);

    if (g_dualPlan.dualScreen && hWnd) {
        InstallUnityShield(hWnd);
    }
    if (g_dualPlan.offscreen && hWnd) {
        SetWindowPos(hWnd, nullptr, g_dualPlan.mon1Rect.left, g_dualPlan.mon1Rect.top, 0, 0,
                     SWP_NOSIZE | SWP_NOACTIVATE | 0x0004u /* SWP_NOZORDER */);
    }

    D3D11_TEXTURE2D_DESC td = {};
    td.Width = actual.Width; td.Height = actual.Height; td.MipLevels = 1; td.ArraySize = 1;
    td.Format = (origDesc.BufferDesc.Format != DXGI_FORMAT_UNKNOWN) ? origDesc.BufferDesc.Format : actual.Format;
    td.SampleDesc = origDesc.SampleDesc; if (td.SampleDesc.Count < 1) td.SampleDesc.Count = 1;
    td.Usage = D3D11_USAGE_DEFAULT;
    td.BindFlags = D3D11_BIND_RENDER_TARGET | (td.SampleDesc.Count == 1 ? D3D11_BIND_SHADER_RESOURCE : 0);

    IUnknownExact *shadowTex = nullptr, *resolveTex = nullptr, *shadowSrv = nullptr;
    HRESULT hrTex = ((PFN_D3D11CreateTexture2D)GetVTable(d3dDev)[5])(d3dDev, &td, nullptr, &shadowTex);
    if (SUCCEEDED(hrTex) && shadowTex) {
        if (td.SampleDesc.Count == 1) {
            ((PFN_D3D11CreateSRV)GetVTable(d3dDev)[7])(d3dDev, shadowTex, nullptr, &shadowSrv);
        } else {
            D3D11_TEXTURE2D_DESC rd = td;
            rd.Format = actual.Format;
            rd.SampleDesc.Count = 1;
            rd.SampleDesc.Quality = 0;
            rd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            if (SUCCEEDED(((PFN_D3D11CreateTexture2D)GetVTable(d3dDev)[5])(d3dDev, &rd, nullptr, &resolveTex)) && resolveTex) {
                ((PFN_D3D11CreateSRV)GetVTable(d3dDev)[7])(d3dDev, resolveTex, nullptr, &shadowSrv);
            }
        }
    }
    if (FAILED(hrTex) || !shadowTex || !d3dCtx) {
        if (shadowSrv) shadowSrv->Release(); if (resolveTex) resolveTex->Release(); if (shadowTex) shadowTex->Release();
        if (hWait) CloseHandle(hWait); realSc->Release();
        if (d3dCtx) d3dCtx->Release(); d3dDev->Release();
        return FAILED(hrTex) ? hrTex : E_FAIL;
    }

    DXGI_SWAP_CHAIN_DESC savedOrig = origDesc;
    savedOrig.BufferDesc.Width  = actual.Width;
    savedOrig.BufferDesc.Height = actual.Height;
    savedOrig.BufferDesc.Format = td.Format;
    savedOrig.OutputWindow      = hWnd;
    g_dualCanvasLocked = 0;

    auto* wrapper = new ShadowFlipSwapChain(
        realSc, d3dDev, d3dCtx, shadowTex, resolveTex, shadowSrv,
        nullptr, nullptr, nullptr, DXGI_MODE_ROTATION_IDENTITY, actual.Width, actual.Height,
        savedOrig, actual.Format, tearingOk, waitableActive, hWait);

    d3dCtx->Release();
    d3dDev->Release();
    *ppOutWrapper = static_cast<IDXGISwapChain1*>(wrapper);
    AtomicInc(&g_exoVideoActive);

    wsprintfA(msg, "UPGRADED v5.3 OK! bootSwap=%ux%u bufs=%u fmt=%s pacer=%s",
              actual.Width, actual.Height, actual.BufferCount, FormatName(actual.Format), PacerName(g_cfg.pacer));
    LogRaw(msg);
    return S_OK;
}

static HRESULT WINAPI Hooked_CreateSwapChain(void* pFactory, IUnknownExact* pDevice, DXGI_SWAP_CHAIN_DESC* pDesc, IDXGISwapChain** ppSwapChain) {
    if (!pDesc || !ppSwapChain || !pDevice || !g_targetProcess) return g_origCreateSwapChain(pFactory, pDevice, pDesc, ppSwapChain);
    LogWindowGeometry(pDesc->OutputWindow);
    if (!g_cfg.enableFlip || !pDesc->Windowed) return g_origCreateSwapChain(pFactory, pDevice, pDesc, ppSwapChain);
    IDXGISwapChain1* wrapper = nullptr;
    if (SUCCEEDED(CreateUpgradedFlipSwapChain(pFactory, pDevice, pDesc->OutputWindow, *pDesc, &wrapper)) && wrapper) {
        *ppSwapChain = static_cast<IDXGISwapChain*>(wrapper);
        return S_OK;
    }
    return g_origCreateSwapChain(pFactory, pDevice, pDesc, ppSwapChain);
}

static HRESULT WINAPI Hooked_CreateSwapChainForHwnd(
    void* pFactory, IUnknownExact* pDevice, HWND hWnd,
    const DXGI_SWAP_CHAIN_DESC1* pDesc, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pFullscreenDesc,
    IDXGIOutput* pRestrictToOutput, IDXGISwapChain1** ppSwapChain)
{
    if (g_inOurCreateTid == GetCurrentThreadId() || !g_targetProcess || !pDesc || !ppSwapChain || !pDevice) {
        return g_origCreateSwapChainForHwnd(pFactory, pDevice, hWnd, pDesc, pFullscreenDesc, pRestrictToOutput, ppSwapChain);
    }
    BOOL windowed = (pFullscreenDesc == nullptr || pFullscreenDesc->Windowed != FALSE) ? TRUE : FALSE;
    char msg[260];
    wsprintfA(msg, "CreateSwapChainForHwnd REQ: %ux%u fmt=%s msaa=%u win=%d eff=%s hwnd=%p",
              pDesc->Width, pDesc->Height, FormatName(pDesc->Format), pDesc->SampleDesc.Count,
              windowed, SwapEffectName(pDesc->SwapEffect), hWnd);
    LogRaw(msg);
    LogWindowGeometry(hWnd);

    if (!g_cfg.enableFlip || !windowed) {
        return g_origCreateSwapChainForHwnd(pFactory, pDevice, hWnd, pDesc, pFullscreenDesc, pRestrictToOutput, ppSwapChain);
    }
    DXGI_SWAP_CHAIN_DESC compat = {};
    compat.BufferDesc.Width = pDesc->Width; compat.BufferDesc.Height = pDesc->Height; compat.BufferDesc.Format = pDesc->Format;
    compat.SampleDesc = pDesc->SampleDesc; compat.BufferUsage = pDesc->BufferUsage; compat.BufferCount = pDesc->BufferCount;
    compat.OutputWindow = hWnd; compat.Windowed = TRUE; compat.SwapEffect = pDesc->SwapEffect; compat.Flags = pDesc->Flags;

    IDXGISwapChain1* wrapper = nullptr;
    if (SUCCEEDED(CreateUpgradedFlipSwapChain(pFactory, pDevice, hWnd, compat, &wrapper)) && wrapper) {
        *ppSwapChain = wrapper;
        return S_OK;
    }
    return g_origCreateSwapChainForHwnd(pFactory, pDevice, hWnd, pDesc, pFullscreenDesc, pRestrictToOutput, ppSwapChain);
}

static void PatchFactoryVTable(void* pFactory) {
    if (!pFactory || !g_targetProcess) return;
    EnterCriticalSection(&g_cs);
    void** vt = GetVTable(pFactory);
    if (vt && vt[10] != (void*)&Hooked_CreateSwapChain) {
        DWORD oldProt = 0;
        if (VirtualProtect(&vt[10], sizeof(void*), PAGE_EXECUTE_READWRITE, &oldProt)) {
            if (!g_origCreateSwapChain) g_origCreateSwapChain = (PFN_CreateSwapChain)vt[10];
            vt[10] = (void*)&Hooked_CreateSwapChain;
            VirtualProtect(&vt[10], sizeof(void*), oldProt, &oldProt);
        }
    }
    IUnknownExact* f2 = nullptr;
    if (SUCCEEDED(((IUnknownExact*)pFactory)->QueryInterface(IID_IDXGIFactory2, (void**)&f2)) && f2) {
        void** vt2 = GetVTable(f2);
        if (vt2 && vt2[15] != (void*)&Hooked_CreateSwapChainForHwnd) {
            DWORD oldProt = 0;
            if (VirtualProtect(&vt2[15], sizeof(void*), PAGE_EXECUTE_READWRITE, &oldProt)) {
                if (!g_origCreateSwapChainForHwnd) g_origCreateSwapChainForHwnd = (PFN_CreateSwapChainForHwnd)vt2[15];
                vt2[15] = (void*)&Hooked_CreateSwapChainForHwnd;
                VirtualProtect(&vt2[15], sizeof(void*), oldProt, &oldProt);
            }
        }
        f2->Release();
    }
    LeaveCriticalSection(&g_cs);
}

typedef HRESULT (WINAPI* PFN_CreateDXGIFactory)(REFIID riid, void** ppFactory);
typedef HRESULT (WINAPI* PFN_CreateDXGIFactory2)(UINT Flags, REFIID riid, void** ppFactory);
typedef void*   (WINAPI* PFN_GetProcAddress)(HMODULE hModule, LPCSTR lpProcName);

static PFN_GetProcAddress g_origUnityGetProcAddress = nullptr;
static void*              g_ldrCookie = nullptr;
static volatile LONG      g_unityIatPatched = 0;
static volatile LONG      g_ameKernelReady = 0;
static volatile LONG      g_ameLateInitDone = 0;

static void AmeEnsureLateInit() {
    if (g_ameLateInitDone == 2) return;
    if (__sync_val_compare_and_swap(&g_ameLateInitDone, 0, 1) != 0) {
        while (g_ameLateInitDone != 2) SwitchToThread();
        return;
    }
    EnsureRealDxgiLoaded();
    AmeInitMonoPaths(g_hSelf, LogRaw);
    g_allsLog = LogRaw;
    AmeAllsInit();
    if (g_isSinmaiExe) {
        AmePulseInput warm = {};
        AmePulseRead(&warm, (UINT32)sizeof(warm));
    }
    __sync_synchronize();
    g_ameLateInitDone = 2;
    LogFlush("AME-ZERO v7.0 late-init complete (EXOSKELETON-0 + AME_PULSE + AME_ALLS + AME_CAKE armed)");
}

static HRESULT WINAPI Ame_CreateDXGIFactory(REFIID riid, void** ppFactory) {
    AmeEnsureLateInit();
    if (!g_orig_CreateDXGIFactory) return E_FAIL;
    HRESULT hr = ((PFN_CreateDXGIFactory)g_orig_CreateDXGIFactory)(riid, ppFactory);
    if (SUCCEEDED(hr) && ppFactory && *ppFactory) PatchFactoryVTable(*ppFactory);
    return hr;
}
static HRESULT WINAPI Ame_CreateDXGIFactory1(REFIID riid, void** ppFactory) {
    AmeEnsureLateInit();
    if (!g_orig_CreateDXGIFactory1) return E_FAIL;
    HRESULT hr = ((PFN_CreateDXGIFactory)g_orig_CreateDXGIFactory1)(riid, ppFactory);
    if (SUCCEEDED(hr) && ppFactory && *ppFactory) PatchFactoryVTable(*ppFactory);
    return hr;
}
static HRESULT WINAPI Ame_CreateDXGIFactory2(UINT Flags, REFIID riid, void** ppFactory) {
    AmeEnsureLateInit();
    if (!g_orig_CreateDXGIFactory2) return E_FAIL;
    HRESULT hr = ((PFN_CreateDXGIFactory2)g_orig_CreateDXGIFactory2)(Flags, riid, ppFactory);
    if (SUCCEEDED(hr) && ppFactory && *ppFactory) PatchFactoryVTable(*ppFactory);
    return hr;
}

static void* WINAPI AmeHook_GetProcAddress(HMODULE hMod, LPCSTR lpProcName) {
    PFN_GetProcAddress realGpa = g_origUnityGetProcAddress ? g_origUnityGetProcAddress : &GetProcAddress;
    void* orig = realGpa(hMod, lpProcName);
    if (!orig || ((uintptr_t)lpProcName) <= 0xFFFFu) return orig;

    // 1) DXGI Factory Interception -> Built-in EXOSKELETON-0 v6.0 (Zero fake dxgi.dll in SDEZ!)
    if (AmeStrEqNoCaseA(lpProcName, "CreateDXGIFactory")) {
        if (!g_orig_CreateDXGIFactory) g_orig_CreateDXGIFactory = orig;
        AmeEnsureLateInit();
        return (void*)&Ame_CreateDXGIFactory;
    }
    if (AmeStrEqNoCaseA(lpProcName, "CreateDXGIFactory1")) {
        if (!g_orig_CreateDXGIFactory1) g_orig_CreateDXGIFactory1 = orig;
        AmeEnsureLateInit();
        return (void*)&Ame_CreateDXGIFactory1;
    }
    if (AmeStrEqNoCaseA(lpProcName, "CreateDXGIFactory2")) {
        if (!g_orig_CreateDXGIFactory2) g_orig_CreateDXGIFactory2 = orig;
        AmeEnsureLateInit();
        return (void*)&Ame_CreateDXGIFactory2;
    }

    // 2) Direct Mono Embedding Interception -> Zero MelonLoader / Zero version.dll / Zero Dobby!
    if (AmeStrEqNoCaseA(lpProcName, "mono_jit_init_version")) {
        AmeEnsureLateInit();
        AmeResolveMonoApis(hMod);
        g_orig_mono_jit_init_version = (PFN_mono_jit_init_version)orig;
        return (void*)&AmeHook_mono_jit_init_version;
    }

    return orig;
}

static bool PatchModuleIat(HMODULE hMod, const char* targetDll, const char* targetFunc, void* hookFn, void** outOrig) {
    if (!hMod) return false;
    BYTE* base = (BYTE*)hMod;
    if (*(WORD*)base != IMAGE_DOS_SIGNATURE_VAL) return false;
    DWORD lfanew = *(DWORD*)(base + 0x3C);
    BYTE* nt = base + lfanew;
    if (*(DWORD*)nt != IMAGE_NT_SIGNATURE_VAL) return false;
    WORD magic = *(WORD*)(nt + 24);
    if (magic != 0x20Bu) return false; // PE32+ (x64)
    DWORD importRva = *(DWORD*)(nt + 24 + 112 + 8);
    if (importRva == 0) return false;

    for (BYTE* desc = base + importRva; ; desc += 20) {
        DWORD nameRva = *(DWORD*)(desc + 12);
        DWORD firstThunkRva = *(DWORD*)(desc + 16);
        if (nameRva == 0 && firstThunkRva == 0) break;
        const char* dllName = (const char*)(base + nameRva);
        if (!AmeStrEqNoCaseA(dllName, targetDll)) continue;

        DWORD origThunkRva = *(DWORD*)(desc + 0);
        if (origThunkRva == 0) origThunkRva = firstThunkRva;
        UINT64* origThunk = (UINT64*)(base + origThunkRva);
        void**  iatThunk  = (void**)(base + firstThunkRva);

        for (int i = 0; origThunk[i] != 0; i++) {
            if (origThunk[i] & (1ULL << 63)) continue;
            const char* fnName = (const char*)(base + (DWORD)(origThunk[i] & 0x7FFFFFFFULL) + 2);
            if (AmeStrEqNoCaseA(fnName, targetFunc)) {
                if (iatThunk[i] == hookFn) return true;
                DWORD oldProt = 0;
                if (VirtualProtect(&iatThunk[i], sizeof(void*), PAGE_EXECUTE_READWRITE, &oldProt)) {
                    if (outOrig && !*outOrig) *outOrig = iatThunk[i];
                    iatThunk[i] = hookFn;
                    VirtualProtect(&iatThunk[i], sizeof(void*), oldProt, &oldProt);
                    return true;
                }
                return false;
            }
        }
    }
    return false;
}

static void TryHookUnityPlayer(HMODULE hUnity) {
    if (!hUnity || g_unityIatPatched == 2) return;
    if (__sync_val_compare_and_swap(&g_unityIatPatched, 0, 1) != 0) {
        while (g_unityIatPatched == 1) SwitchToThread();
        return;
    }
    bool ok = PatchModuleIat(hUnity, "KERNEL32.dll", "GetProcAddress", (void*)&AmeHook_GetProcAddress, (void**)&g_origUnityGetProcAddress);
    __sync_synchronize();
    g_unityIatPatched = ok ? 2 : 0;
}

static void WINAPI OnDllNotification(DWORD reason, const void* data, void* ctx) {
    (void)ctx;
    if (reason != 1u || !data) return; // LDR_DLL_NOTIFICATION_REASON_LOADED == 1
    const auto* info = (const AME_LDR_DLL_LOADED_NOTIFICATION_DATA*)data;
    if (!info->BaseDllName || !info->BaseDllName->Buffer) return;
    if (StrEqNoCaseW(info->BaseDllName->Buffer, L"UnityPlayer.dll")) {
        TryHookUnityPlayer((HMODULE)info->DllBase);
    }
}

extern "C" void WINAPI ExoskeletonLockDualCanvas(LONG lock) {
    if (!g_dualPlan.dualScreen) return;
    __atomic_store_n(&g_dualCanvasLocked, lock ? 1 : 0, __ATOMIC_RELEASE);
}

extern "C" void WINAPI ExoskeletonSetBootHold(LONG hold) {
    LONG next = hold ? 1 : 0;
    LONG prev = __sync_lock_test_and_set(&g_exoBootHold, next);
    if (prev != 0 && next == 0) g_exoBootReleased = 1;
    if (g_initialized == 2 && g_targetProcess) {
        char msg[120];
        wsprintfA(msg, "ExoskeletonSetBootHold(%d -> %d) at present=%u", (int)prev, (int)next, (UINT)g_exoPresentCount);
        LogRaw(msg);
    }
}

extern "C" void WINAPI AmeMarkFrame(UINT kind,UINT a,UINT b,UINT c,UINT d) {
    if (!kind || (kind>AmeWork && kind!=AmeCpu)) return;
    if (kind==AmeSong) __atomic_store_n(&g_inSong,a?1u:0u,__ATOMIC_RELAXED);
    AmeRecord(kind,AmeNowQpc(),0,a,b,c,d);
}
extern "C" BOOL WINAPI AmeQueryVideoBudget(uint64_t* used,uint64_t* budget) {
    if (!used || !budget) return FALSE;
    int64_t stamp=__atomic_load_n(&g_videoSample,__ATOMIC_ACQUIRE);
    if (stamp<=0 || AmeNowQpc()-stamp>g_qpcFreq*8) return FALSE;
    *used=__atomic_load_n(&g_videoUsed,__ATOMIC_RELAXED);
    *budget=__atomic_load_n(&g_videoBudget,__ATOMIC_RELAXED);
    return *budget>0 && stamp==__atomic_load_n(&g_videoSample,__ATOMIC_ACQUIRE);
}

extern "C" BOOL WINAPI ExoskeletonQueryState(ExoskeletonState* outState, UINT32 cbSize) {
    if (!outState || cbSize < sizeof(ExoskeletonState)) return FALSE;
    // Status reads must never initialize devices, touch shared memory or start a worker.
    memset(outState, 0, sizeof(ExoskeletonState));
    outState->abi_version = 1;
    UINT32 f = 0;
    if (g_targetProcess) {
        f |= EXO_FLAG_ACTIVE;
        if (g_cfg.enableFlip && g_exoVideoActive) f |= EXO_FLAG_VIDEO_PACED;
        if (g_exoSingularityActive)               f |= EXO_FLAG_SINGULARITY;
        if (g_exoAudioArmed)                      f |= EXO_FLAG_AUDIO_ARMED;
        if (__atomic_load_n(&g_exoAudioExclActiveCount,__ATOMIC_ACQUIRE)>0) f |= EXO_FLAG_AUDIO_EXCL_LOCKED;
        if (g_rtBoostApplied)                     f |= EXO_FLAG_RT_BOOST;
        if (g_exoTearingActive)                   f |= EXO_FLAG_TEARING_ACTIVE;
        if (g_exoDualScreenActive)                f |= EXO_FLAG_DUAL_SCREEN;
    }
    outState->flags               = f;
    outState->pacer_mode          = (UINT32)g_cfg.pacer;
    outState->present_count       = g_exoPresentCount;
    outState->last_jit_us         = g_exoLastJitUs;
    outState->audio_buffer_frames = g_exoAudioBufFrames;
    outState->audio_sample_rate   = g_exoAudioSampleRate;
    outState->audio_bits          = g_exoAudioBits;
    outState->audio_channels      = g_exoAudioChannels;
    outState->last_audio_us       = g_exoAudioLastUs;
    outState->reserved[0] = g_intervalCount;
    outState->reserved[1] = g_intervalOver20;
    outState->reserved[2] = g_intervalOver25;
    outState->reserved[3] = g_intervalOver30;
    outState->reserved[4] = g_intervalOver50;
    outState->reserved[5] = g_presentErrors;
    // The first 64 bytes remain the v1 ABI. A larger caller opts into per-session IO counters.
    if (cbSize >= sizeof(ExoskeletonState) + 8 * sizeof(UINT32)) {
        UINT32* io = (UINT32*)(outState + 1);
        io[0] = g_audioSubmitted; io[1] = g_audioWrites; io[2] = g_audioFailures; io[3] = g_audioEmptyPolls;
        io[4] = g_hidReports; io[5] = g_hidGap8; io[6] = g_hidGap16; io[7] = g_hidSlowScan;
        constexpr UINT32 prefix=sizeof(ExoskeletonState)+8*sizeof(UINT32);
        static_assert(prefix==96, "legacy status offsets");
        if (cbSize >= prefix + sizeof(AmeTimeline)) {
            const auto clock=AmeReadTimeline();
            memcpy((BYTE*)outState+prefix,&clock,sizeof(clock));
        }
    }
    return TRUE;
}

extern "C" UINT32 WINAPI AmeKernelVersion() {
    return 700u; // v7.0: AME-ZERO Silicon-Boundary ALLS Hypervisor + Cake + AME_PULSE + EXOSKELETON-0
}

extern "C" BOOL WINAPI AmeKernelSelfTest() {
    return g_ameKernelReady != 0 ? TRUE : FALSE;
}

extern "C" BOOL WINAPI DllMain(HMODULE hinst, DWORD reason, void* reserved) {
    if (reason == 1) {
        g_hSelf = hinst;
        g_ameConfigSelfMod = hinst;
        InitializeCriticalSection(&g_cs);
        // Loader-lock safe: ZERO LoadLibraryW calls here!
        // 1) If UnityPlayer.dll is already mapped (static import from Sinmai.exe), patch its IAT right now!
        HMODULE hUnity = GetModuleHandleW(L"UnityPlayer.dll");
        if (hUnity) TryHookUnityPlayer(hUnity);

        // 2) Also register LdrRegisterDllNotification in case UnityPlayer.dll loads dynamically later
        HMODULE hNtdll = GetModuleHandleW(L"ntdll.dll");
        if (hNtdll) {
            auto fnReg = (PFN_LdrRegisterDllNotification)GetProcAddress(hNtdll, "LdrRegisterDllNotification");
            if (fnReg) fnReg(0, &OnDllNotification, nullptr, &g_ldrCookie);
        }

        // 3) If AME_SELFTEST_MARKER env var is set (automated QueueUserAPC injection proof), write marker file!
        wchar_t markerPath[520] = {};
        if (GetEnvironmentVariableW(L"AME_SELFTEST_MARKER", markerPath, 519) > 0) {
            HANDLE hm = CreateFileW(markerPath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            if (hm != (HANDLE)(intptr_t)-1) {
                char txt[128];
                int n = wsprintfA(txt, "AME_KERNEL_V700_INJECTED PID=%u UNITY_IAT=%d\r\n",
                                  (UINT)GetCurrentProcessId(), (int)g_unityIatPatched);
                DWORD wr = 0;
                WriteFile(hm, txt, (DWORD)n, &wr, nullptr);
                FlushFileBuffers(hm);
                CloseHandle(hm);
            }
        }
        g_ameKernelReady = 1;
    } else if (reason == 0) {
        if (!reserved) {
            AmeAllsReleaseBackupRequests();
            if (g_hLog != (HANDLE)(intptr_t)-1) { FlushFileBuffers(g_hLog); CloseHandle(g_hLog); g_hLog = (HANDLE)(intptr_t)-1; }
            DeleteCriticalSection(&g_cs);
        }
    }
    return TRUE;
}
