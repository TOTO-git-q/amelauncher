#pragma once
// The input thread owns reads. Device discovery, LEDs, serial initialization
// and teardown run on the service thread. Preserve the 64-byte public buses.
#include "ame_win32.h"
#include "ame_input_edges.h"
#include "ame_timing.h"

extern "C" void* __cdecl memset(void* dst, int val, size_t count);
extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count);

static constexpr uint32_t AME_PULSE_MAGIC   = 0x50454D41u; // "AMEP"
static constexpr uint32_t AME_PULSE_VERSION = 1u;

// Canonical active_buses bits
static constexpr uint32_t AME_BUS_HID_ADX      = 1u << 0;
static constexpr uint32_t AME_BUS_HID_IO4      = 1u << 1;
static constexpr uint32_t AME_BUS_HID_CUSTOM   = 1u << 2;
static constexpr uint32_t AME_BUS_SERIAL_TOUCH = 1u << 3;
static constexpr uint32_t AME_BUS_SERIAL_LED   = 1u << 4;
static constexpr uint32_t AME_BUS_POLAR_TOUCH  = 1u << 5;
static constexpr uint32_t AME_BUS_SHM_IPC      = 1u << 6;
static constexpr uint32_t AME_BUS_KEYBOARD     = 1u << 7;

// Canonical btn_mask bits
static constexpr uint32_t AME_BTN_1         = 1u << 0;
static constexpr uint32_t AME_BTN_2         = 1u << 1;
static constexpr uint32_t AME_BTN_3         = 1u << 2;
static constexpr uint32_t AME_BTN_4         = 1u << 3;
static constexpr uint32_t AME_BTN_5         = 1u << 4;
static constexpr uint32_t AME_BTN_6         = 1u << 5;
static constexpr uint32_t AME_BTN_7         = 1u << 6;
static constexpr uint32_t AME_BTN_8         = 1u << 7;
static constexpr uint32_t AME_BTN_SELECT    = 1u << 8;
static constexpr uint32_t AME_BTN_TEST      = 1u << 9;
static constexpr uint32_t AME_BTN_SERVICE   = 1u << 10;
static constexpr uint32_t AME_BTN_COIN      = 1u << 11;
static constexpr uint32_t AME_BTN_AIME_SCAN = 1u << 12;

// Cache Line 0: 64 bytes exact
#pragma pack(push, 1)
struct AmePulseInput {
    uint64_t touch_mask;     // bits 0..7=A1..A8, 8..15=B1..B8, 16..17=C1..C2, 18..25=D1..D8, 26..33=E1..E8
    uint32_t btn_mask;       // bits 0..7=BTN1..8, 8=SELECT, 9=TEST, 10=SERVICE, 11=COIN, 12=AIME_SCAN
    uint32_t active_buses;   // AME_BUS_*
    uint64_t last_edge_qpc;  // QPC timestamp of most recent input edge
    uint32_t seq;            // monotonic sequence counter
    uint32_t aime_seq;       // increments whenever a new card access code arrives
    char     aime_card[24];  // 20-digit access code + NUL
    uint32_t reserved[2];
};
static_assert(sizeof(AmePulseInput) == 64, "AmePulseInput must be 64 bytes");

// Cache Line 1: 64 bytes exact
struct AmePulseOutput {
    uint8_t  btn_rgb[8][3];    // 8 buttons x RGB (24 bytes)
    uint8_t  circle_lum;       // body/circle brightness
    uint8_t  body_lum;         // cabinet body brightness
    uint8_t  side_lum;         // side brightness
    uint8_t  billboard_rgb[3]; // top billboard RGB
    uint8_t  aime_rgb[3];      // Aime reader LED RGB
    uint8_t  indicators;       // misc indicator bitmask
    uint8_t  pad0[2];
    uint32_t out_seq;          // incremented on every LED mutation
    uint32_t reserved[6];
};
static_assert(sizeof(AmePulseOutput) == 64, "AmePulseOutput must be 64 bytes");

// Declarative Universal Bit-Manifold Rule (12 bytes)
struct AmeBitRule {
    uint16_t vid;          // 0 = wildcard
    uint16_t pid;          // 0 = wildcard
    uint8_t  byte_offset;  // 0..63 inside HID report
    uint8_t  bit_mask;     // e.g. 0x01, 0x04
    uint8_t  invert;       // 1 = active-low
    uint8_t  target_kind;  // 0 = btn_mask, 1 = touch_mask
    uint8_t  target_bit;   // 0..12 (btn) or 0..33 (touch)
    uint8_t  reserved[3];
};
static_assert(sizeof(AmeBitRule) == 12, "AmeBitRule must be 12 bytes");

// Device enumeration descriptor for AmeLauncher PULSE radar
struct AmePulseDeviceInfo {
    uint16_t vid;
    uint16_t pid;
    uint16_t usage_page;
    uint16_t usage;
    uint16_t in_len;
    uint16_t out_len;
    uint32_t bus_kind;   // 1=ADX, 2=IO4, 3=CUSTOM_HID, 4=GENERIC_HID, 5=SERIAL
    uint32_t flags;      // bit0=OPEN, bit1=HAS_LED
    char     name[64];
    char     path[256];
};

// Cross-process external injection slot
struct AmePulseExt {
    uint64_t touch_mask;
    uint32_t btn_mask;
    uint32_t seq;
    uint64_t heartbeat_ms;
    char     aime_card[24];
    uint32_t aime_seq;
    uint32_t pid;
    uint32_t reserved[2];
};
static_assert(sizeof(AmePulseExt) == 64, "AmePulseExt must be 64 bytes");

// Shared Memory Page (Local\AmePulse_v1, 4096 bytes)
struct AmePulseShm {
    uint32_t       magic;
    uint32_t       version;
    uint32_t       host_pid;
    uint32_t       flags;
    uint8_t        pad_hdr[48];

    AmePulseInput  live_in;       // offset 64  (64 B)
    AmePulseOutput live_out;      // offset 128 (64 B)

    AmePulseExt    ext;           // offset 192 (64 B)

    // Live raw HID sniffer slot (offset 256, 80 B)
    uint16_t       raw_vid;
    uint16_t       raw_pid;
    uint16_t       raw_usage_page;
    uint16_t       raw_usage;
    uint32_t       raw_len;
    uint32_t       raw_seq;
    uint8_t        raw_bytes[64];

    // Player 2 of a two-sided cabinet: the same three slots again.
    uint8_t        pad_raw[48];
    AmePulseInput  live_in2;      // offset 384
    AmePulseOutput live_out2;     // offset 448
    AmePulseExt    ext2;          // offset 512
};
static_assert(sizeof(AmePulseShm) == 576, "AmePulseShm slots moved");
#pragma pack(pop)

// ============================================================================
// Pure Zero-CRT Math & Protocol Decoders (stateless, deterministic, testable!)
// ============================================================================

static inline float AmeFabs(float x) { return x < 0.0f ? -x : x; }

static inline float AmeSqrt(float x) {
    if (x <= 0.0f) return 0.0f;
    float g = x * 0.5f + 0.5f;
    for (int i = 0; i < 6; i++) g = 0.5f * (g + x / g);
    return g;
}

// Fast zero-CRT atan2 in degrees [-180, 180] (max error < 0.08 deg — plenty for 45-deg sectors!)
static inline float AmeAtan2Deg(float y, float x) {
    if (x == 0.0f && y == 0.0f) return 0.0f;
    float ax = AmeFabs(x);
    float ay = AmeFabs(y);
    float a  = (ax > ay) ? (ay / ax) : (ax / ay);
    float s  = a * a;
    // Minimax polynomial for atan(a) in radians on [0, 1]
    float r  = ((-0.0464964749f * s + 0.15931422f) * s - 0.327622764f) * s * a + a;
    if (ay > ax) r = 1.57079633f - r;
    if (x < 0.0f) r = 3.14159265f - r;
    if (y < 0.0f) r = -r;
    return r * 57.2957795f;
}

// 1) Pure Polar Multi-Touch Screen Projector:
//    nx in [-1, 1] (right positive), ny in [-1, 1] (up positive)
//    Returns exact 1-bit mask in 34-zone maimai layout (0 if outside touch circle).
static inline uint64_t AmePulseProjectPolarImpl(float nx, float ny) {
    float r = AmeSqrt(nx * nx + ny * ny);
    if (r > 1.08f) return 0ULL;
    if (r < 0.24f) {
        return (nx >= 0.0f) ? (1ULL << 16) : (1ULL << 17); // C1 (right) / C2 (left)
    }
    // Clockwise angle from 12 o'clock (+Y axis): theta in [0, 360)
    float theta = AmeAtan2Deg(nx, ny);
    if (theta < 0.0f) theta += 360.0f;
    if (theta >= 360.0f) theta -= 360.0f;

    int sector8 = (int)(theta / 45.0f) & 7;                  // 0..7 => A1..A8 / B1..B8
    float shifted = theta + 22.5f;
    if (shifted >= 360.0f) shifted -= 360.0f;
    int spoke8 = (int)(shifted / 45.0f) & 7;                 // 0..7 => D1..D8 / E1..E8
    float withinSpoke = shifted - (float)spoke8 * 45.0f;     // [0, 45)
    float distToSpoke = AmeFabs(withinSpoke - 22.5f);        // [0, 22.5]

    if (r < 0.56f) {
        return 1ULL << (8 + sector8); // B1..B8
    }
    if (r < 0.74f) {
        if (distToSpoke < 16.0f) return 1ULL << (26 + spoke8); // E1..E8
        return 1ULL << sector8;                                // A1..A8
    }
    // Outer ring [0.74, 1.08]
    if (distToSpoke < 11.0f) return 1ULL << (18 + spoke8); // D1..D8
    return 1ULL << sector8;                                // A1..A8
}

// 2) Maimoller ADX 8-byte USB HID Input Report Decoder
//    Exact wire format (UsagePage=0xFF41, Usage=0x4458):
//      buf[0] = ReportID
//      buf[1] = TouchA (A1..A8)
//      buf[2] = TouchB (B1..B8)
//      buf[3] = TouchC (bits 0..1 = C1..C2)
//      buf[4] = TouchD (D1..D8)
//      buf[5] = TouchE (E1..E8)
//      buf[6] = PlayerButtons (BTN1..BTN8)
//      buf[7] = SystemButtons (bit0=COIN, bit1=SERVICE, bit2=TEST, bit3=SELECT)
static inline bool AmePulseDecodeAdxImpl(const uint8_t* report, int len, uint64_t* outTouch, uint32_t* outBtn) {
    if (!report || len < 8) return false;
    uint64_t t = 0;
    t |= ((uint64_t)report[1]) << 0;               // A1..A8 (0..7)
    t |= ((uint64_t)report[2]) << 8;               // B1..B8 (8..15)
    t |= ((uint64_t)(report[3] & 0x03u)) << 16;    // C1..C2 (16..17)
    t |= ((uint64_t)report[4]) << 18;              // D1..D8 (18..25)
    t |= ((uint64_t)report[5]) << 26;              // E1..E8 (26..33)

    uint32_t b = (uint32_t)report[6];              // BTN1..BTN8 (bits 0..7)
    uint8_t sys = report[7];
    if (sys & 0x01u) b |= AME_BTN_COIN;
    if (sys & 0x02u) b |= AME_BTN_SERVICE;
    if (sys & 0x04u) b |= AME_BTN_TEST;
    if (sys & 0x08u) b |= AME_BTN_SELECT;

    if (outTouch) *outTouch = t;
    if (outBtn)   *outBtn   = b;
    return true;
}

// 3) SEGA Official IO4 USB HID Input Report Decoder (VID=0x0CA3, PID=0x0021)
//    64-byte HID report (with leading ReportID byte = 65 or 64 depending on driver):
//    Standard SEGA IO4 maimai DX 1P switch word at offset 28..29:
//      Used bits: 0,1,2,3,6,9,11,12,13,14,15 (11 bits)
//      Unused/reserved bits: 4,5,7,8,10 -> mask 0x05B0 (5 bits!)
//    On real active-low IO4 hardware (idle=0xFFFF), ALL 5 unused bits stay HIGH (1)
//    regardless of which player/system buttons are pressed!
//    polarityMode: -1 = auto (0x05B0 unused-bit invariant), 0 = active-high, 1 = active-low.
static inline bool AmePulseDecodeIo4Impl(const uint8_t* report, int len, uint32_t* outBtn, int polarityMode = -1) {
    if (!report || len < 32) return false;
    int off = (len >= 65) ? 1 : 0; // skip HID ReportID byte if present
    uint16_t sw0 = (uint16_t)report[off + 28] | ((uint16_t)report[off + 29] << 8);
    uint16_t sw1 = (uint16_t)report[off + 30] | ((uint16_t)report[off + 31] << 8);

    bool activeLow = (polarityMode == 1)
        ? true
        : (polarityMode == 0 ? false : ((sw0 & 0x05B0u) == 0x05B0u));
    uint16_t active0 = activeLow ? (uint16_t)(~sw0) : sw0;
    uint32_t b = 0;
    // Standard maimai DX IO4 1P button bits:
    // Bit 2=BTN1, 3=BTN2, 0=BTN3, 15=BTN4, 14=BTN5, 13=BTN6, 12=BTN7, 11=BTN8, 9=TEST, 6=SERVICE, 1=SELECT
    if (active0 & (1u << 2))  b |= AME_BTN_1;
    if (active0 & (1u << 3))  b |= AME_BTN_2;
    if (active0 & (1u << 0))  b |= AME_BTN_3;
    if (active0 & (1u << 15)) b |= AME_BTN_4;
    if (active0 & (1u << 14)) b |= AME_BTN_5;
    if (active0 & (1u << 13)) b |= AME_BTN_6;
    if (active0 & (1u << 12)) b |= AME_BTN_7;
    if (active0 & (1u << 11)) b |= AME_BTN_8;
    if (active0 & (1u << 9))  b |= AME_BTN_TEST;
    if (active0 & (1u << 6))  b |= AME_BTN_SERVICE;
    if (active0 & (1u << 1))  b |= AME_BTN_SELECT;
    // Active-high: bit 0 high; Active-low: bit 0 pulled low on non-zero sw1 (idle 0xFFFF -> off!)
    bool coinOn = activeLow ? ((sw1 != 0u) && ((sw1 & 1u) == 0u)) : ((sw1 & 1u) != 0u);
    if (coinOn) b |= AME_BTN_COIN;

    if (outBtn) *outBtn = b;
    return true;
}

// 4) SEGA 34-Zone Serial Touch Frame Decoder:
//    9 bytes: '(' (0x28), 7 bytes each holding 5 bits (low 5 bits, LSB first -> 35 bits total), ')' (0x29).
//    Exact 34 bits = A1..A8 (0..7), B1..B8 (8..15), C1..C2 (16..17), D1..D8 (18..25), E1..E8 (26..33).
static inline bool AmePulseDecodeSerialTouchImpl(const uint8_t* frame9, int len, uint64_t* outTouch) {
    if (!frame9 || len < 9) return false;
    if (frame9[0] != '(' || frame9[8] != ')') return false;
    uint64_t mask = 0;
    for (int i = 0; i < 7; i++) {
        uint64_t chunk = (uint64_t)(frame9[1 + i] & 0x1Fu);
        mask |= (chunk << (i * 5));
    }
    mask &= ((1ULL << 34) - 1ULL);
    if (outTouch) *outTouch = mask;
    return true;
}

// 5) Universal Declarative Bit-Manifold Evaluator (ANY controller on Earth!)
static inline void AmePulseEvalRulesImpl(
    uint16_t vid, uint16_t pid,
    const uint8_t* report, int len,
    const AmeBitRule* rules, int ruleCount,
    uint64_t* ioTouch, uint32_t* ioBtn)
{
    if (!report || len <= 0 || !rules || ruleCount <= 0) return;
    uint64_t t = ioTouch ? *ioTouch : 0ULL;
    uint32_t b = ioBtn ? *ioBtn : 0u;
    for (int i = 0; i < ruleCount; i++) {
        const AmeBitRule& r = rules[i];
        if (r.vid != 0 && r.vid != vid) continue;
        if (r.pid != 0 && r.pid != pid) continue;
        if ((int)r.byte_offset >= len) continue;
        bool pressed = (report[r.byte_offset] & r.bit_mask) != 0;
        if (r.invert) pressed = !pressed;
        if (!pressed) continue;
        if (r.target_kind == 0 && r.target_bit < 32) {
            b |= (1u << r.target_bit);
        } else if (r.target_kind == 1 && r.target_bit < 34) {
            t |= (1ULL << r.target_bit);
        }
    }
    if (ioTouch) *ioTouch = t;
    if (ioBtn)   *ioBtn   = b;
}

// 6) BD15070-4 Serial LED Frame Builder (0xE0 header + 0xD0 escaping + checksum)
static inline int AmePulseBuildBd15070Frame(const AmePulseOutput& out, uint8_t* dst, int cap) {
    if (!dst || cap < 80) return 0;
    // Command 0x33 (Multi-LED Set): dst=0x01, src=0x11, len=28, cmd=0x33, 8*RGB(24B) + circle/body/side(3B)
    uint8_t raw[32];
    raw[0] = 0x01; // dst (1P LED board)
    raw[1] = 0x11; // src (host)
    raw[2] = 28;   // payload length (cmd + 27 data bytes)
    raw[3] = 0x33; // multi-color LED update
    for (int i = 0; i < 8; i++) {
        raw[4 + i * 3 + 0] = out.btn_rgb[i][0];
        raw[4 + i * 3 + 1] = out.btn_rgb[i][1];
        raw[4 + i * 3 + 2] = out.btn_rgb[i][2];
    }
    raw[28] = out.circle_lum;
    raw[29] = out.body_lum;
    raw[30] = out.side_lum;
    uint8_t sum = 0;
    for (int i = 0; i < 31; i++) sum = (uint8_t)(sum + raw[i]);
    raw[31] = sum;

    int pos = 0;
    dst[pos++] = 0xE0; // sync byte (never escaped)
    for (int i = 0; i < 32; i++) {
        uint8_t c = raw[i];
        if (c == 0xE0 || c == 0xD0) {
            if (pos + 2 > cap) return 0;
            dst[pos++] = 0xD0;
            dst[pos++] = (uint8_t)(c - 1);
        } else {
            if (pos + 1 > cap) return 0;
            dst[pos++] = c;
        }
    }
    return pos;
}

// ============================================================================
// Dynamic Windows HID + SetupAPI Bindings (Zero Static Imports, Zero Third-Party DLLs!)
// ============================================================================

struct AME_HIDD_ATTRIBUTES {
    DWORD Size;
    WORD  VendorID;
    WORD  ProductID;
    WORD  VersionNumber;
};

struct AME_HIDP_CAPS {
    WORD Usage;
    WORD UsagePage;
    WORD InputReportByteLength;
    WORD OutputReportByteLength;
    WORD FeatureReportByteLength;
    WORD Reserved[17];
    WORD NumberLinkCollectionNodes;
    WORD NumberInputButtonCaps;
    WORD NumberInputValueCaps;
    WORD NumberInputDataIndices;
    WORD NumberOutputButtonCaps;
    WORD NumberOutputValueCaps;
    WORD NumberOutputDataIndices;
    WORD NumberFeatureButtonCaps;
    WORD NumberFeatureValueCaps;
    WORD NumberFeatureDataIndices;
};

struct AME_SP_DEVICE_INTERFACE_DATA {
    DWORD     cbSize;
    GUID      InterfaceClassGuid;
    DWORD     Flags;
    ULONG_PTR Reserved;
};

struct AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W {
    DWORD   cbSize;
    wchar_t DevicePath[1];
};

typedef void    (WINAPI* PFN_HidD_GetHidGuid)(GUID* HidGuid);
typedef BOOL    (WINAPI* PFN_HidD_GetAttributes)(HANDLE HidDeviceObject, AME_HIDD_ATTRIBUTES* Attributes);
typedef BOOL    (WINAPI* PFN_HidD_GetPreparsedData)(HANDLE HidDeviceObject, void** PreparsedData);
typedef BOOL    (WINAPI* PFN_HidD_FreePreparsedData)(void* PreparsedData);
typedef LONG    (WINAPI* PFN_HidP_GetCaps)(void* PreparsedData, AME_HIDP_CAPS* Capabilities);
typedef BOOL    (WINAPI* PFN_HidD_GetProductString)(HANDLE HidDeviceObject, void* Buffer, ULONG_PTR BufferLength);
typedef BOOL    (WINAPI* PFN_HidD_SetOutputReport)(HANDLE HidDeviceObject, void* ReportBuffer, ULONG_PTR ReportBufferLength);

typedef HANDLE  (WINAPI* PFN_SetupDiGetClassDevsW)(const GUID* ClassGuid, LPCWSTR Enumerator, HWND hwndParent, DWORD Flags);
typedef BOOL    (WINAPI* PFN_SetupDiEnumDeviceInterfaces)(HANDLE DeviceInfoSet, void* DeviceInfoData, const GUID* InterfaceClassGuid, DWORD MemberIndex, AME_SP_DEVICE_INTERFACE_DATA* DeviceInterfaceData);
typedef BOOL    (WINAPI* PFN_SetupDiGetDeviceInterfaceDetailW)(HANDLE DeviceInfoSet, AME_SP_DEVICE_INTERFACE_DATA* DeviceInterfaceData, AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W* DeviceInterfaceDetailData, DWORD DeviceInterfaceDetailDataSize, DWORD* RequiredSize, void* DeviceInfoData);
typedef BOOL    (WINAPI* PFN_SetupDiDestroyDeviceInfoList)(HANDLE DeviceInfoSet);

static PFN_HidD_GetHidGuid                  g_fnHidGuid = nullptr;
static PFN_HidD_GetAttributes               g_fnHidAttr = nullptr;
static PFN_HidD_GetPreparsedData            g_fnHidPreparsed = nullptr;
static PFN_HidD_FreePreparsedData           g_fnHidFreePreparsed = nullptr;
static PFN_HidP_GetCaps                     g_fnHidCaps = nullptr;
static PFN_HidD_GetProductString            g_fnHidProduct = nullptr;
static PFN_HidD_SetOutputReport             g_fnHidSetOut = nullptr;
static PFN_SetupDiGetClassDevsW             g_fnSetupClassDevs = nullptr;
static PFN_SetupDiEnumDeviceInterfaces      g_fnSetupEnumIf = nullptr;
static PFN_SetupDiGetDeviceInterfaceDetailW g_fnSetupIfDetail = nullptr;
static PFN_SetupDiDestroyDeviceInfoList     g_fnSetupDestroy = nullptr;
static volatile LONG                        g_pulseHidApisLoaded = 0;

static bool AmePulseEnsureHidApis() {
    if (g_pulseHidApisLoaded == 2) return g_fnHidGuid != nullptr && g_fnSetupClassDevs != nullptr;
    if (__sync_val_compare_and_swap(&g_pulseHidApisLoaded, 0, 1) == 0) {
        HMODULE hHid = LoadLibraryW(L"hid.dll");
        if (hHid) {
            g_fnHidGuid          = (PFN_HidD_GetHidGuid)GetProcAddress(hHid, "HidD_GetHidGuid");
            g_fnHidAttr          = (PFN_HidD_GetAttributes)GetProcAddress(hHid, "HidD_GetAttributes");
            g_fnHidPreparsed     = (PFN_HidD_GetPreparsedData)GetProcAddress(hHid, "HidD_GetPreparsedData");
            g_fnHidFreePreparsed = (PFN_HidD_FreePreparsedData)GetProcAddress(hHid, "HidD_FreePreparsedData");
            g_fnHidCaps          = (PFN_HidP_GetCaps)GetProcAddress(hHid, "HidP_GetCaps");
            g_fnHidProduct       = (PFN_HidD_GetProductString)GetProcAddress(hHid, "HidD_GetProductString");
            g_fnHidSetOut        = (PFN_HidD_SetOutputReport)GetProcAddress(hHid, "HidD_SetOutputReport");
        }
        HMODULE hSetup = LoadLibraryW(L"setupapi.dll");
        if (hSetup) {
            g_fnSetupClassDevs = (PFN_SetupDiGetClassDevsW)GetProcAddress(hSetup, "SetupDiGetClassDevsW");
            g_fnSetupEnumIf    = (PFN_SetupDiEnumDeviceInterfaces)GetProcAddress(hSetup, "SetupDiEnumDeviceInterfaces");
            g_fnSetupIfDetail  = (PFN_SetupDiGetDeviceInterfaceDetailW)GetProcAddress(hSetup, "SetupDiGetDeviceInterfaceDetailW");
            g_fnSetupDestroy   = (PFN_SetupDiDestroyDeviceInfoList)GetProcAddress(hSetup, "SetupDiDestroyDeviceInfoList");
        }
        g_pulseHidApisLoaded = 2;
    } else {
        while (g_pulseHidApisLoaded != 2) SwitchToThread();
    }
    return g_fnHidGuid != nullptr && g_fnSetupClassDevs != nullptr;
}

// ============================================================================
// Live AME_PULSE Runtime State & MMCSS Worker
// ============================================================================

static constexpr int AME_MAX_RULES = 64;
static constexpr int AME_MAX_HID_DEVS = 4;

struct AmePulseHidSlot {
    HANDLE     hDev;
    HANDLE     hEvent;
    OVERLAPPED ov;
    bool       readPending;
    HANDLE     hTxEvent;
    OVERLAPPED txOv;
    bool       txPending;
    uint8_t    txBuf[128];
    bool       io4PolarityInited;
    bool       io4ActiveLow;
    uint16_t   vid;
    uint16_t   pid;
    uint16_t   usage_page;
    uint16_t   usage;
    uint16_t   in_len;
    uint16_t   out_len;
    uint32_t   kind;       // 1=ADX, 2=IO4, 3=CUSTOM_HID
    uint8_t    lastReportId;
    int64_t    lastReport, touchChangedAt, buttonChangedAt;
    uint8_t    rxBuf[128];
    uint64_t   touchMask;
    uint32_t   btnMask;
};

static constexpr UINT32 AME_PULSE_CONSUME_TOUCH = 1u << 0;
static constexpr UINT32 AME_PULSE_CONSUME_BTN   = 1u << 1;
static constexpr UINT32 AME_PULSE_CONSUME_ALL   = 3u;

static constexpr UINT32 AME_LED_MASK_BUTTONS    = 1u << 0;
static constexpr UINT32 AME_LED_MASK_BODY       = 1u << 1;
static constexpr UINT32 AME_LED_MASK_BILLBOARD  = 1u << 2;
static constexpr UINT32 AME_LED_MASK_AIME       = 1u << 3;
static constexpr UINT32 AME_LED_MASK_IND        = 1u << 4;
static constexpr UINT32 AME_LED_MASK_CABINET    = 0x17u; // everything except Aime RGB
static constexpr UINT32 AME_LED_MASK_ALL        = 0x1Fu;

static CRITICAL_SECTION g_pulseCs;
static volatile LONG    g_pulseCsInit = 0;
static volatile LONG    g_pulseStarted = 0;
static AmeAtomicFlag g_pulseStopReq;
static HANDLE           g_pulseThread = nullptr;
static HANDLE           g_pulseShmHandle = nullptr;
static AmePulseShm*     g_pulseShm = nullptr;

static AmeBitRule       g_pulseRules[AME_MAX_RULES];
static volatile int     g_pulseRuleCount = 0;
struct AmePulsePorts {
    wchar_t touch[32], led[32];
    DWORD touchBaud, ledBaud;
};
static AmePulsePorts g_pulsePorts={{},{},115200,115200};
static bool             g_pulseKeyboardEnabled = true;
static bool             g_pulsePolarEnabled = true;

// 1: every device plays for player 1. 2 (display.dualSide): each player has a controller, see AmePulseSeat.
static constexpr int    AME_PLAYERS = 2;
static volatile LONG    g_pulsePlayers = 1;

static AmeInputEdges<uint64_t> g_touchEdges[AME_PLAYERS] = {};
static AmeInputEdges<uint32_t> g_buttonEdges[AME_PLAYERS] = {};
static volatile uint64_t g_portalPolarTouch[AME_PLAYERS] = {};

static inline void AmePulseSetPortalTouch(int player, uint64_t mask) {
    if (player >= 0 && player < AME_PLAYERS) {
        __atomic_store_n(&g_portalPolarTouch[player], mask, __ATOMIC_RELEASE);
    }
}
static uint32_t         g_pulseActiveBuses = 0;
static uint64_t         g_pulseLastEdgeQpc = 0;
static uint32_t         g_pulseSeq = 0;
// Counts only real HID packets. Keyboard and external test input never increment these.
static int64_t g_lastHidCounter=0; // one writer, the HID reader
static volatile UINT32 g_hidReports = 0, g_hidGap8 = 0, g_hidGap16 = 0, g_hidSlowScan = 0;

static AmePulseOutput   g_pulseOutState[AME_PLAYERS] = {};
// The service owns handles, device discovery and every write. The input
// thread can borrow an Online slot until it publishes Detached. Only the
// service can then cancel pending IO and recycle that slot's buffers.
struct AmePort {
    enum { Empty, Online, Detached };
    volatile LONG state;
    LONG load() const { return __atomic_load_n(&state, __ATOMIC_ACQUIRE); }
    bool online() const { return load() == Online; }
    void publish(LONG value) { __atomic_store_n(&state, value, __ATOMIC_RELEASE); }
};
struct AmeHidPort {
    AmePort owner;
    int player;
    wchar_t path[512];
    AmePulseHidSlot io;
};

static AmeHidPort        g_hidPorts[AME_MAX_HID_DEVS];
static AmePort           g_touchPort;
static HANDLE            g_inputWake = nullptr, g_serviceWake = nullptr;
static AmeAtomicFlag g_ledOnline;
static AmeEdgeTime       g_touchTime = {}, g_buttonTime = {};
static HANDLE            g_pulseSerialTouchH = (HANDLE)(intptr_t)-1;
static HANDLE           g_pulseSerialLedH   = (HANDLE)(intptr_t)-1;
static uint64_t         g_pulseSerialTouchMask = 0;
static uint8_t          g_pulseSerialRxRing[32];
static int              g_pulseSerialRxLen = 0;

static void AmePulseEnsureCs() {
    if (g_pulseCsInit == 2) return;
    if (__sync_val_compare_and_swap(&g_pulseCsInit, 0, 1) == 0) {
        InitializeCriticalSection(&g_pulseCs);
        g_pulseCsInit = 2;
    } else {
        while (g_pulseCsInit != 2) SwitchToThread();
    }
}

static void AmePulseEnsureShm() {
    if (g_pulseShm) return;
    HANDLE hMap = CreateFileMappingW((HANDLE)(intptr_t)-1, nullptr, PAGE_READWRITE, 0, 4096, L"Local\\AmePulse_v1");
    if (!hMap) return;
    void* view = MapViewOfFile(hMap, FILE_MAP_ALL_ACCESS, 0, 0, 4096);
    if (!view) { CloseHandle(hMap); return; }
    auto* shm = (AmePulseShm*)view;
    if (shm->magic != AME_PULSE_MAGIC || shm->version != AME_PULSE_VERSION) {
        memset(shm, 0, 4096);
        shm->magic   = AME_PULSE_MAGIC;
        shm->version = AME_PULSE_VERSION;
    }
    g_pulseShmHandle = hMap;
    g_pulseShm       = shm;
}

extern "C" BOOL WINAPI AmePulseConfigure(
    BOOL keyboardEnabled, BOOL polarEnabled,
    const char* serialTouchPort, UINT32 serialTouchBaud,
    const char* serialLedPort, UINT32 serialLedBaud)
{
    AmePulseEnsureCs();
    EnterCriticalSection(&g_pulseCs);
    __atomic_store_n(&g_pulseKeyboardEnabled,keyboardEnabled!=FALSE,__ATOMIC_RELEASE);
    g_pulsePolarEnabled    = (polarEnabled != FALSE);
    g_pulsePorts.touch[0] = 0;
    if (serialTouchPort && serialTouchPort[0]) {
        int i = 0;
        while (i < 31 && serialTouchPort[i]) { g_pulsePorts.touch[i] = (wchar_t)(uint8_t)serialTouchPort[i]; i++; }
        g_pulsePorts.touch[i] = 0;
    }
    g_pulsePorts.touchBaud = (serialTouchBaud >= 9600u) ? serialTouchBaud : 115200u;

    g_pulsePorts.led[0] = 0;
    if (serialLedPort && serialLedPort[0]) {
        int i = 0;
        while (i < 31 && serialLedPort[i]) { g_pulsePorts.led[i] = (wchar_t)(uint8_t)serialLedPort[i]; i++; }
        g_pulsePorts.led[i] = 0;
    }
    g_pulsePorts.ledBaud = (serialLedBaud >= 9600u) ? serialLedBaud : 115200u;
    if (g_inputWake) SetEvent(g_inputWake);
    LeaveCriticalSection(&g_pulseCs);
    return TRUE;
}

static bool AmePulseHasCustomRulesFor(uint16_t vid, uint16_t pid) {
    AmePulseEnsureCs();
    EnterCriticalSection(&g_pulseCs);
    bool match = false;
    for (int i = 0; i < g_pulseRuleCount; i++) {
        if ((g_pulseRules[i].vid == 0 || g_pulseRules[i].vid == vid) &&
            (g_pulseRules[i].pid == 0 || g_pulseRules[i].pid == pid)) {
            match = true;
            break;
        }
    }
    LeaveCriticalSection(&g_pulseCs);
    return match;
}

// Two controllers can share VID/PID and usage. Their device paths are distinct.
static bool AmeSameHidPath(const wchar_t* a, const wchar_t* b) {
    for (int i=0; i<512; ++i) {
        if (a[i] != b[i]) return false;
        if (a[i] == 0) return true;
    }
    return false;
}

static bool AmePulseHidOnline(const wchar_t* path) {
    AmePulseEnsureCs();
    EnterCriticalSection(&g_pulseCs);
    bool found = false;
    for (auto& port : g_hidPorts) {
        if (port.owner.online() && AmeSameHidPath(port.path, path)) { found=true; break; }
    }
    LeaveCriticalSection(&g_pulseCs);
    return found;
}

// Whose controller this is. A controller keeps its player through a replug; a new one takes the first seat
// nobody is sitting on. Service thread only.
static int AmePulseSeat(const wchar_t* path) {
    static wchar_t s_seats[AME_PLAYERS][512] = {};
    const int players = (int)__atomic_load_n(&g_pulsePlayers, __ATOMIC_ACQUIRE);
    if (players < 2) return 0;
    for (int p = 0; p < players; p++) if (AmeSameHidPath(s_seats[p], path)) return p;
    for (int p = 0; p < players; p++) {
        if (s_seats[p][0] && AmePulseHidOnline(s_seats[p])) continue;
        for (int k = 0; k < 511; k++) if (!(s_seats[p][k] = path[k])) break;
        return p;
    }
    return 0;
}

static void AmePulseCloseHidSlot(AmePulseHidSlot& s) {
    if (s.hDev && s.hDev != (HANDLE)(intptr_t)-1) {
        CancelIoEx(s.hDev, nullptr);
        DWORD dummy = 0;
        if (s.readPending) {
            GetOverlappedResult(s.hDev, &s.ov, &dummy, TRUE);
            s.readPending = false;
        }
        if (s.txPending) {
            GetOverlappedResult(s.hDev, &s.txOv, &dummy, TRUE);
            s.txPending = false;
        }
        CloseHandle(s.hDev);
    }
    if (s.hEvent)   CloseHandle(s.hEvent);
    if (s.hTxEvent) CloseHandle(s.hTxEvent);
    memset(&s, 0, sizeof(s));
    s.hDev = (HANDLE)(intptr_t)-1;
}

static void AmePulseScanAndOpenHids() {
    if (!AmePulseEnsureHidApis()) return;
    GUID hidGuid = {};
    g_fnHidGuid(&hidGuid);

    // DIGCF_PRESENT (0x02) | DIGCF_DEVICEINTERFACE (0x10)
    HANDLE hSet = g_fnSetupClassDevs(&hidGuid, nullptr, nullptr, 0x12u);
    if (hSet == (HANDLE)(intptr_t)-1 || !hSet) return;

    BYTE detailBuf[1024];
    for (DWORD idx = 0; idx < 256 && !g_pulseStopReq.load(); idx++) {
        AME_SP_DEVICE_INTERFACE_DATA ifData = {};
        ifData.cbSize = sizeof(ifData);
        if (!g_fnSetupEnumIf(hSet, nullptr, &hidGuid, idx, &ifData)) break;

        DWORD reqSize = 0;
        g_fnSetupIfDetail(hSet, &ifData, nullptr, 0, &reqSize, nullptr);
        if (reqSize == 0 || reqSize > sizeof(detailBuf)) continue;

        auto* detail = (AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W*)detailBuf;
        detail->cbSize = sizeof(AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W); // 8 on x64
        if (!g_fnSetupIfDetail(hSet, &ifData, detail, reqSize, nullptr, nullptr)) continue;
        if (AmePulseHidOnline(detail->DevicePath)) continue;

        // Probe metadata with zero access first (works even on exclusive system keyboards/mice!)
        HANDLE hProbe = CreateFileW(detail->DevicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, 0, nullptr);
        if (hProbe == (HANDLE)(intptr_t)-1) continue;

        AME_HIDD_ATTRIBUTES attr = {};
        attr.Size = sizeof(attr);
        bool okAttr = g_fnHidAttr && g_fnHidAttr(hProbe, &attr);

        AME_HIDP_CAPS caps = {};
        bool okCaps = false;
        if (g_fnHidPreparsed && g_fnHidCaps && g_fnHidFreePreparsed) {
            void* ppd = nullptr;
            if (g_fnHidPreparsed(hProbe, &ppd) && ppd) {
                okCaps = (g_fnHidCaps(ppd, &caps) == 0x00110000L); // HIDP_STATUS_SUCCESS
                g_fnHidFreePreparsed(ppd);
            }
        }
        CloseHandle(hProbe);
        if (!okAttr || !okCaps) continue;

        uint32_t kind = 0;
        if (caps.UsagePage == 0xFF41u && caps.Usage == 0x4458u) kind = 1;           // Maimoller ADX
        else if (attr.VendorID == 0x0CA3u && attr.ProductID == 0x0021u) kind = 2;   // SEGA IO4
        else if (AmePulseHasCustomRulesFor(attr.VendorID, attr.ProductID)) kind = 3;// Universal Custom HID
        if (kind == 0) continue;

        // Already-open paths were skipped before probing their descriptor.
        if (!caps.InputReportByteLength || caps.InputReportByteLength > 128) continue;
        AmeHidPort* port = nullptr;
        for (auto& candidate : g_hidPorts) {
            if (candidate.owner.load() == AmePort::Empty) { port=&candidate; break; }
        }
        if (!port) break;
        bool writable = kind == 1 && caps.OutputReportByteLength >= 32 && caps.OutputReportByteLength <= 128;
        HANDLE dev = CreateFileW(detail->DevicePath, GENERIC_READ | (writable ? GENERIC_WRITE : 0),
                                 FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                                 OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (dev == (HANDLE)(intptr_t)-1 && writable) {
            writable = false;
            dev = CreateFileW(detail->DevicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                              nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        }
        if (dev == (HANDLE)(intptr_t)-1) continue;
        auto& slot = port->io;
        slot.hDev = dev;
        slot.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!slot.hEvent) { AmePulseCloseHidSlot(slot); continue; }
        if (writable) slot.hTxEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        slot.vid = attr.VendorID;
        slot.pid = attr.ProductID;
        slot.usage_page = caps.UsagePage;
        slot.usage = caps.Usage;
        slot.in_len = caps.InputReportByteLength;
        slot.out_len = slot.hTxEvent ? caps.OutputReportByteLength : 0;
        slot.kind = kind;
        slot.lastReportId = 1;
        port->player = AmePulseSeat(detail->DevicePath);
        EnterCriticalSection(&g_pulseCs);
        for (int k=0; k<511; ++k) {
            if (!(port->path[k] = detail->DevicePath[k])) break;
        }
        port->path[511]=0;
        port->owner.publish(AmePort::Online);
        LeaveCriticalSection(&g_pulseCs);
        __atomic_fetch_add(&g_timeline.hidAdded, 1u, __ATOMIC_RELAXED);
        SetEvent(g_inputWake);
    }
    g_fnSetupDestroy(hSet);
}

static HANDLE AmePulseOpenSerialPort(const wchar_t* portName, DWORD baud) {
    if (!portName || !portName[0]) return (HANDLE)(intptr_t)-1;
    wchar_t full[48] = L"\\\\.\\";
    int d = 4;
    for (int i = 0; portName[i] && d < 46; i++) full[d++] = portName[i];
    full[d] = 0;

    HANDLE h = CreateFileW(full, GENERIC_READ | GENERIC_WRITE, 0, nullptr,
                           OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (h == (HANDLE)(intptr_t)-1) return h;

    DCB dcb = {};
    dcb.DCBlength = sizeof(dcb);
    if (!GetCommState(h, &dcb)) { CloseHandle(h); return (HANDLE)(intptr_t)-1; }
    dcb.BaudRate = baud;
    dcb.ByteSize = 8;
    dcb.Parity = 0;
    dcb.StopBits = 0;
    dcb.Flags = 1;
    if (!SetCommState(h, &dcb)) { CloseHandle(h); return (HANDLE)(intptr_t)-1; }
    COMMTIMEOUTS to = {};
    to.ReadIntervalTimeout         = 0xFFFFFFFFu; // non-blocking immediate return
    to.ReadTotalTimeoutMultiplier  = 0;
    to.ReadTotalTimeoutConstant    = 0;
    to.WriteTotalTimeoutMultiplier = 0;
    to.WriteTotalTimeoutConstant   = 20;
    if (!SetCommTimeouts(h, &to)) { CloseHandle(h); return (HANDLE)(intptr_t)-1; }
    PurgeComm(h, PURGE_RXCLEAR_TXCLEAR);
    return h;
}
static bool AmePulsePollSerialTouch(uint64_t& pressedTouch) {
    uint8_t tmp[64];
    DWORD rd = 0;
    if (!ReadFile(g_pulseSerialTouchH, tmp, sizeof(tmp), &rd, nullptr)) return false;

    for (DWORD i = 0; i < rd; i++) {
        uint8_t b = tmp[i];
        if (b == '(') {
            g_pulseSerialRxLen = 0;
            g_pulseSerialRxRing[g_pulseSerialRxLen++] = b;
        } else if (g_pulseSerialRxLen > 0) {
            if (g_pulseSerialRxLen < 9) g_pulseSerialRxRing[g_pulseSerialRxLen++] = b;
            if (g_pulseSerialRxLen == 9) {
                uint64_t t = 0;
                if (AmePulseDecodeSerialTouchImpl(g_pulseSerialRxRing, 9, &t)) {
                    pressedTouch |= g_touchEdges[0].rising(g_pulseSerialTouchMask, t);
                    g_pulseSerialTouchMask = t;
                }
                g_pulseSerialRxLen = 0;
            }
        }
    }
    return true;
}

static void AmePulseHidProcessPacket(AmePulseHidSlot& s, DWORD pktLen, uint64_t& pressedTouch, uint32_t& pressedBtn) {
    const uint64_t beforeTouch = s.touchMask;
    const uint32_t beforeBtn = s.btnMask;
    if (!pktLen) return;
    const int64_t now = AmeNowQpc();
    if (s.lastReport) {
        const uint32_t delta=AmeElapsedUs(s.lastReport,now,g_qpcFreq);
        if (delta>8000) { ++g_hidGap8; AmeRecord(AmeHidGap,now,s.lastReport,delta); }
        if (delta>16000) ++g_hidGap16;
    }
    s.lastReport=now;
    __atomic_store_n(&g_timeline.hidReport,now,__ATOMIC_RELEASE);
    ++g_hidReports;
    if (!g_lastHidCounter || now-g_lastHidCounter>=g_qpcFreq) {
        g_lastHidCounter=now;
        AmeRecord(AmeHidCounter,now,0,g_hidReports);
    }
    const int rlen=(int)(pktLen>sizeof(s.rxBuf) ? sizeof(s.rxBuf) : pktLen);
    __atomic_store_n(&s.lastReportId,s.rxBuf[0],__ATOMIC_RELAXED);
    if (g_pulseShm) {
        g_pulseShm->raw_vid = s.vid;
        g_pulseShm->raw_pid = s.pid;
        g_pulseShm->raw_usage_page = s.usage_page;
        g_pulseShm->raw_usage = s.usage;
        uint32_t clen = rlen > 64 ? 64u : (uint32_t)rlen;
        memcpy(g_pulseShm->raw_bytes, s.rxBuf, clen);
        g_pulseShm->raw_len = clen;
        g_pulseShm->raw_seq++;
    }
    if (s.kind == 1) {
        AmePulseDecodeAdxImpl(s.rxBuf, rlen, &s.touchMask, &s.btnMask);
    } else if (s.kind == 2) {
        s.touchMask = 0;
        if (!s.io4PolarityInited && rlen >= 32) {
            int off = (rlen >= 65) ? 1 : 0;
            uint16_t sw0 = (uint16_t)s.rxBuf[off + 28] | ((uint16_t)s.rxBuf[off + 29] << 8);
            s.io4ActiveLow = ((sw0 & 0x05B0u) == 0x05B0u);
            s.io4PolarityInited = true;
        }
        AmePulseDecodeIo4Impl(s.rxBuf, rlen, &s.btnMask, s.io4PolarityInited ? (s.io4ActiveLow ? 1 : 0) : -1);
    } else if (s.kind == 3) {
        s.touchMask = 0;
        s.btnMask   = 0;
        EnterCriticalSection(&g_pulseCs);
        AmePulseEvalRulesImpl(s.vid, s.pid, s.rxBuf, rlen,
                              g_pulseRules, g_pulseRuleCount, &s.touchMask, &s.btnMask);
        LeaveCriticalSection(&g_pulseCs);
    }
    // Only the channel and direction, never button numbers or touch masks.
    if (beforeTouch!=s.touchMask || beforeBtn!=s.btnMask)
        AmeRecord(AmeEdge,now,0,(s.btnMask & ~beforeBtn ? 1u:0u) | (beforeBtn & ~s.btnMask ? 2u:0u) |
            (s.touchMask & ~beforeTouch ? 4u:0u) | (beforeTouch & ~s.touchMask ? 8u:0u));
    if (beforeTouch!=s.touchMask && !s.touchChangedAt) s.touchChangedAt=now;
    if (beforeBtn!=s.btnMask && !s.buttonChangedAt) s.buttonChangedAt=now;
    pressedTouch |= g_touchEdges[0].rising(beforeTouch, s.touchMask);
    pressedBtn   |= g_buttonEdges[0].rising(beforeBtn, s.btnMask);
}

// Reads every report already queued on the slot and leaves exactly one read pending.
// On failure, return the slot to the service for cancellation and reaping.
static bool AmePulseHidDrain(AmePulseHidSlot& s, uint64_t& pressedTouch, uint32_t& pressedBtn) {
    if (s.in_len == 0) return true;
    for (int guard = 0; guard < 64; guard++) {   // 64 > the 32-deep class-driver queue
        DWORD rd = 0;
        if (!s.readPending) {
            ResetEvent(s.hEvent);
            memset(&s.ov, 0, sizeof(s.ov));
            s.ov.hEvent = s.hEvent;
            if (ReadFile(s.hDev, s.rxBuf, s.in_len, &rd, &s.ov)) {
                if (!rd) return false;
                AmePulseHidProcessPacket(s, rd, pressedTouch, pressedBtn);
                continue;
            }
            if (GetLastError() != ERROR_IO_PENDING_VAL) return false;
            s.readPending = true;
        }
        if (WaitForSingleObjectEx(s.hEvent, 0, FALSE) != WAIT_OBJECT_0_VAL) return true; // queue empty
        s.readPending = false;
        if (!GetOverlappedResult(s.hDev, &s.ov, &rd, FALSE)) return false;
        if (!rd) return false;
        AmePulseHidProcessPacket(s, rd, pressedTouch, pressedBtn);
    }
    return true;
}

static bool AmePulseFlushLedsToHardware(const AmePulseOutput (&outs)[AME_PLAYERS]) {
    bool complete = true;
    // 1) Maimoller ADX: [reportId][8x RGB][circle][body][side][billboard RGB][indicators], zero-padded to
    //    the interface's 64-byte output report, sent on the interrupt OUT pipe (WriteFile) exactly like
    //    libadxhid's hid_write. HidD_SetOutputReport (control pipe SET_REPORT) is NOT supported by the
    //    Maimoller: it fails with ERROR_SEM_TIMEOUT after 5 s and froze this input thread for 5 s per LED change.
    for (auto& port : g_hidPorts) {
        if (!port.owner.online()) continue;
        AmePulseHidSlot& s=port.io;
        if (s.kind != 1 || s.out_len < 32 || !s.hTxEvent) continue;
        const AmePulseOutput& out = outs[port.player];

        uint8_t pkt[128] = {};
        uint32_t outLen = s.out_len > sizeof(pkt) ? (uint32_t)sizeof(pkt) : (uint32_t)s.out_len;
        const uint8_t reportId=__atomic_load_n(&s.lastReportId,__ATOMIC_RELAXED);
        pkt[0]=reportId ? reportId : 0x01;
        for (int k = 0; k < 8; k++) {
            pkt[1 + k * 3 + 0] = out.btn_rgb[k][0];
            pkt[1 + k * 3 + 1] = out.btn_rgb[k][1];
            pkt[1 + k * 3 + 2] = out.btn_rgb[k][2];
        }
        pkt[25] = out.circle_lum;
        pkt[26] = out.body_lum;
        pkt[27] = out.side_lum;
        pkt[28] = out.billboard_rgb[0];
        pkt[29] = out.billboard_rgb[1];
        pkt[30] = out.billboard_rgb[2];
        pkt[31] = out.indicators;

        DWORD wr = 0;
        if (s.txPending) {
            // Keep only the latest light state while the driver is busy.
            if (WaitForSingleObjectEx(s.hTxEvent, 0, FALSE) != WAIT_OBJECT_0_VAL) { complete = false; continue; }
            if (!GetOverlappedResult(s.hDev, &s.txOv, &wr, FALSE)) complete=false;
            s.txPending = false;
        }
        uint32_t txLen = outLen > sizeof(s.txBuf) ? (uint32_t)sizeof(s.txBuf) : outLen;
        memcpy(s.txBuf, pkt, txLen);
        ResetEvent(s.hTxEvent);
        memset(&s.txOv, 0, sizeof(s.txOv));
        s.txOv.hEvent = s.hTxEvent;
        BOOL ok = WriteFile(s.hDev, s.txBuf, txLen, &wr, &s.txOv);
        if (!ok && GetLastError()==ERROR_IO_PENDING_VAL) s.txPending=true;
        else if (!ok || wr!=txLen) complete=false;
    }

    // 2) BD15070-4 Serial LED board
    if (g_pulseSerialLedH != (HANDLE)(intptr_t)-1) {
        uint8_t frame[96];
        int flen = AmePulseBuildBd15070Frame(outs[0], frame, sizeof(frame));
        if (flen > 0) {
            DWORD wr = 0;
            if (!WriteFile(g_pulseSerialLedH, frame, (DWORD)flen, &wr, nullptr) || wr!=(DWORD)flen) {
                CloseHandle(g_pulseSerialLedH);
                g_pulseSerialLedH=(HANDLE)(intptr_t)-1;
                g_ledOnline.store(false);
                SetEvent(g_inputWake);
            }
        }
    }
    return complete;
}

static bool AmePulseIsOurProcessForeground() {
    HWND fg = GetForegroundWindow();
    if (!fg) return false;
    DWORD fgPid = 0;
    GetWindowThreadProcessId(fg, &fgPid);
    return fgPid == GetCurrentProcessId();
}

static uint32_t AmePulseReadRawKeyboard(int player) {
    if (!AmePulseIsOurProcessForeground()) return 0;
    if (player == 1) {
        // The number pad is player 2's ring, as in the stock key table: 8 9 6 3 2 1 4 7, * = SELECT; + = card
        static constexpr int kPad[9] = { 0x68, 0x69, 0x66, 0x63, 0x62, 0x61, 0x64, 0x67, 0x6A };
        uint32_t pad = (GetAsyncKeyState(0x6B) & 0x8000) ? AME_BTN_AIME_SCAN : 0u;
        for (int i = 0; i < 9; i++) if (GetAsyncKeyState(kPad[i]) & 0x8000) pad |= (1u << i);
        return pad;
    }
    // Direct VK codes: W,E,D,C,X,Z,A,Q -> BTN1..8; 1=TEST, 2=SERVICE, 3=SELECT, 5=COIN, Return=AIME
    // ('3' = SELECT matches stock SDEZ Alpha3; '5' = COIN avoids '3' collision!)
    static constexpr int kKeys[13] = {
        0x57, 0x45, 0x44, 0x43, 0x58, 0x5A, 0x41, 0x51, // W E D C X Z A Q
        0x33, 0x31, 0x32, 0x35, 0x0D                    // 3=SELECT 1=TEST 2=SERVICE 5=COIN Enter=AIME
    };
    uint32_t b = 0;
    for (int i = 0; i < 13; i++) {
        if (GetAsyncKeyState(kKeys[i]) & 0x8000) b |= (1u << i);
    }
    return b;
}

// Wait for the controller's completion event. No SetupAPI, endpoint opening,
// LED traffic, blocking cancellation, logging or allocation on this thread.
static DWORD WINAPI AmePulseInputThread(void*) {
    while (!g_pulseStopReq.load()) {
        HANDLE wait[1+AME_MAX_HID_DEVS] = {g_inputWake};
        DWORD count=1;
        bool retry=false, unplug=false;
        uint64_t touch[AME_PLAYERS]={}, pressedTouch[AME_PLAYERS]={};
        uint32_t buttons[AME_PLAYERS]={}, pressedBtn[AME_PLAYERS]={}, buses=0;
        AmeEdgeTime touchAt={}, buttonAt={};
        for (auto& port : g_hidPorts) {
            if (!port.owner.online()) continue;
            auto& s=port.io;
            uint64_t risenTouch=0;
            uint32_t risenBtn=0;
            s.touchChangedAt=s.buttonChangedAt=0;
            if (!AmePulseHidDrain(s, risenTouch, risenBtn)) {
                // No more reads, including reads of the event handle, after release.
                port.owner.publish(AmePort::Detached);
                __atomic_fetch_add(&g_timeline.hidRemoved, 1u, __ATOMIC_RELAXED);
                SetEvent(g_serviceWake);
                unplug=true;
                continue;
            }
            if (s.readPending) wait[count++]=s.hEvent;
            else retry=true; // hit the burst bound before posting the next read
            buses |= s.kind==1 ? AME_BUS_HID_ADX : (s.kind==2 ? AME_BUS_HID_IO4 : AME_BUS_HID_CUSTOM);
            const int player=port.player;
            touch[player] |= s.touchMask;
            buttons[player] |= s.btnMask;
            pressedTouch[player] |= risenTouch;
            pressedBtn[player] |= risenBtn;
            if (player) continue;   // the latency report follows player 1
            touchAt.observe(s.touchChangedAt);
            buttonAt.observe(s.buttonChangedAt);
        }

        // Serial touch is opened with nonblocking reads. Only an active serial
        // board requires timed polling. A disconnected board releases all zones.
        const bool serial=g_touchPort.online();
        if (serial) {
            uint64_t risen=0;
            if (AmePulsePollSerialTouch(risen)) {
                buses |= AME_BUS_SERIAL_TOUCH;
                touch[0] |= g_pulseSerialTouchMask;
                pressedTouch[0] |= risen;
            } else {
                g_pulseSerialTouchMask=0;
                g_pulseSerialRxLen=0;
                g_touchPort.publish(AmePort::Detached);
                SetEvent(g_serviceWake);
                unplug=true;
            }
        }
        if (g_ledOnline.load()) buses |= AME_BUS_SERIAL_LED;
        EnterCriticalSection(&g_pulseCs);
        if (g_pulsePolarEnabled) buses |= AME_BUS_POLAR_TOUCH;
        if (unplug) {
            // Never replay a pending press from a device that has gone away.
            for (int p=0; p<AME_PLAYERS; ++p) {
                g_touchEdges[p].pending &= touch[p]|pressedTouch[p];
                g_buttonEdges[p].pending &= buttons[p]|pressedBtn[p];
            }
            if (!g_touchEdges[0].pending) g_touchTime.pending=0;
            if (!g_buttonEdges[0].pending) g_buttonTime.pending=0;
        }
        bool t=false, b=false;
        for (int p=0; p<AME_PLAYERS; ++p) {
            t |= g_touchEdges[p].commit(touch[p],pressedTouch[p]);
            b |= g_buttonEdges[p].commit(buttons[p],pressedBtn[p]);
        }
        g_pulseActiveBuses=buses;
        if (t || b) {
            g_pulseLastEdgeQpc=(uint64_t)AmeNowQpc();
            if (t && touchAt.pending) g_touchTime.observe(touchAt.pending);
            if (b && buttonAt.pending) g_buttonTime.observe(buttonAt.pending);
            ++g_pulseSeq;
        }
        LeaveCriticalSection(&g_pulseCs);
        if (!g_pulseStopReq.load()) {
            if (retry) Sleep(1);
            else if (WaitForMultipleObjects(count, wait, FALSE, serial ? 1u : 500u)==(DWORD)-1)
                Sleep(1);
        }
    }
    return 0;
}

static bool AmePulseOpenTouchBoard(const AmePulsePorts& config) {
    HANDLE h=AmePulseOpenSerialPort(config.touch,config.touchBaud);
    if (h==(HANDLE)(intptr_t)-1) return false;
    const char* init[]={"{RSET}","{HALT}","{STAT}"};
    for (int i=0;i<3;++i) {
        if (i) Sleep(20);
        DWORD wr=0;
        if (g_pulseStopReq.load() || !WriteFile(h,init[i],6,&wr,nullptr) || wr!=6) {
            CloseHandle(h);
            return false;
        }
    }
    g_pulseSerialTouchH=h;
    g_touchPort.publish(AmePort::Online);
    SetEvent(g_inputWake);
    return true;
}

static void AmePulseRecycleDevices(bool all) {
    for (auto& port : g_hidPorts) {
        LONG state=port.owner.load();
        if (state==AmePort::Empty || (!all && state!=AmePort::Detached)) continue;
        port.owner.publish(AmePort::Empty);
        AmePulseCloseHidSlot(port.io);
    }
    if (all || g_touchPort.load()==AmePort::Detached) {
        if (g_pulseSerialTouchH!=(HANDLE)(intptr_t)-1) CloseHandle(g_pulseSerialTouchH);
        g_pulseSerialTouchH=(HANDLE)(intptr_t)-1;
        g_touchPort.publish(AmePort::Empty);
    }
}

static DWORD WINAPI AmePulseWorkerThread(void*) {
    HANDLE reader=nullptr;
    while (!g_pulseStopReq.load() && !reader) {
        reader=CreateThread(nullptr,0,AmePulseInputThread,nullptr,0,nullptr);
        if (!reader) WaitForSingleObjectEx(g_serviceWake,500,FALSE);
    }
    UINT64 nextScan=0, nextLight=0;
    uint32_t sent=0, retryMs=4;
    while (!g_pulseStopReq.load()) {
        AmePulseRecycleDevices(false);
        UINT64 now=GetTickCount64();
        if (now>=nextScan) {
            const int64_t begin=AmeNowQpc();
            AmePulseScanAndOpenHids();
            if (AmeElapsedUs(begin,AmeNowQpc(),g_qpcFreq)>8000) ++g_hidSlowScan;
            EnterCriticalSection(&g_pulseCs);
            const AmePulsePorts config=g_pulsePorts;
            LeaveCriticalSection(&g_pulseCs);
            if (config.touch[0] && g_touchPort.load()==AmePort::Empty)
                AmePulseOpenTouchBoard(config);
            if (config.led[0] && !g_ledOnline.load()) {
                g_pulseSerialLedH=AmePulseOpenSerialPort(config.led,config.ledBaud);
                g_ledOnline.store(g_pulseSerialLedH!=(HANDLE)(intptr_t)-1);
                SetEvent(g_inputWake);
            }
            now=GetTickCount64();
            nextScan=now+2000;
            AmeSampleHealth();
        }
        if (g_pulseStopReq.load()) break;
        EnterCriticalSection(&g_pulseCs);
        const AmePulseOutput out[AME_PLAYERS]={g_pulseOutState[0],g_pulseOutState[1]};
        LeaveCriticalSection(&g_pulseCs);
        const uint32_t outSeq=out[0].out_seq+out[1].out_seq;
        if (outSeq && ((sent!=outSeq && retryMs==4) || now>=nextLight)) {
            const bool ok=AmePulseFlushLedsToHardware(out);
            sent=outSeq;
            nextLight=now+(ok ? 500u : retryMs);
            retryMs=ok ? 4u : (retryMs>=128u ? 128u : retryMs*2u);
        }
        UINT64 next=(outSeq && nextLight<nextScan) ? nextLight : nextScan;
        now=GetTickCount64();
        if (now<next) WaitForSingleObjectEx(g_serviceWake,(DWORD)(next-now),FALSE);
    }

    // A slow driver may delay the service, but no buffer can be released
    // until the only reader has exited and all outstanding IO is cancelled.
    if (reader) {
        SetEvent(g_inputWake);
        WaitForSingleObjectEx(reader,(DWORD)-1,FALSE);
        CloseHandle(reader);
    }
    AmePulseRecycleDevices(true);
    if (g_ledOnline.load()) CloseHandle(g_pulseSerialLedH);
    g_pulseSerialLedH=(HANDLE)(intptr_t)-1;
    g_ledOnline.store(false);
    g_pulseSerialTouchMask=0;
    g_pulseSerialRxLen=0;
    EnterCriticalSection(&g_pulseCs);
    for (int p=0; p<AME_PLAYERS; ++p) { g_touchEdges[p]={}; g_buttonEdges[p]={}; g_pulseOutState[p]={}; }
    g_touchTime={}; g_buttonTime={};
    g_pulseActiveBuses=0;
    g_pulseLastEdgeQpc=0;
    LeaveCriticalSection(&g_pulseCs);
    return 0;
}

static void AmePulseCloseWakeEvents() {
    if (g_inputWake) CloseHandle(g_inputWake);
    if (g_serviceWake) CloseHandle(g_serviceWake);
    g_inputWake=g_serviceWake=nullptr;
}

static void AmePulseReapWorker() {
    if (g_pulseThread) CloseHandle(g_pulseThread);
    g_pulseThread=nullptr;
    AmePulseCloseWakeEvents();
    if (g_pulseShm && g_pulseShm->host_pid==GetCurrentProcessId()) {
        g_pulseShm->live_in={};
        g_pulseShm->live_out={};
        g_pulseShm->live_in2={};
        g_pulseShm->live_out2={};
        g_pulseShm->host_pid=0;
    }
    __atomic_store_n(&g_pulseStarted,0,__ATOMIC_RELEASE);
}

static bool AmePulseEnsureStarted() {
    AmePulseEnsureCs();
    if (__atomic_load_n(&g_pulseStarted,__ATOMIC_ACQUIRE)==1 && !g_pulseStopReq.load()) return true;
    EnterCriticalSection(&g_pulseCs);
    if (g_pulseStarted==1 && g_pulseStopReq.load() && g_pulseThread &&
        WaitForSingleObjectEx(g_pulseThread,0,FALSE)==WAIT_OBJECT_0_VAL) AmePulseReapWorker();
    if (g_pulseStarted==0) {
        AmePulseEnsureShm();
        g_pulseStopReq.store(false);
        g_inputWake=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        g_serviceWake=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        if (g_inputWake && g_serviceWake)
            g_pulseThread=CreateThread(nullptr,0,AmePulseWorkerThread,nullptr,0,nullptr);
        if (g_pulseThread) __atomic_store_n(&g_pulseStarted,1,__ATOMIC_RELEASE);
        else AmePulseCloseWakeEvents();
    }
    const bool running=g_pulseStarted==1 && !g_pulseStopReq.load();
    LeaveCriticalSection(&g_pulseCs);
    return running;
}

extern "C" BOOL WINAPI AmePulseStop() {
    AmePulseEnsureCs();
    EnterCriticalSection(&g_pulseCs);
    if (g_pulseStarted==2) { LeaveCriticalSection(&g_pulseCs); return FALSE; }
    __atomic_store_n(&g_pulseStarted,2,__ATOMIC_RELEASE);
    g_pulseStopReq.store(true);
    HANDLE service=g_pulseThread;
    if (service) {
        SetEvent(g_serviceWake);
        SetEvent(g_inputWake);
    }
    LeaveCriticalSection(&g_pulseCs);
    const bool done=!service || WaitForSingleObjectEx(service,2000,FALSE)==WAIT_OBJECT_0_VAL;
    EnterCriticalSection(&g_pulseCs);
    // A timed-out driver keeps its own handles until the next stop or start
    // observes termination. Never release a live OVERLAPPED or start twice.
    if (done) AmePulseReapWorker();
    else __atomic_store_n(&g_pulseStarted,1,__ATOMIC_RELEASE);
    LeaveCriticalSection(&g_pulseCs);
    return done ? TRUE : FALSE;
}

// ============================================================================
// Exported C ABI (ame_kernel.def)
// ============================================================================

extern "C" BOOL WINAPI AmePulseReadPlayer(UINT32 player, AmePulseInput* outIn, UINT32 cbSize, UINT32 consumeFlags) {
    if (!outIn || cbSize < sizeof(AmePulseInput) || player >= (UINT32)AME_PLAYERS) return FALSE;
    if (!AmePulseEnsureStarted()) return FALSE;

    uint64_t hwTouch = 0;
    uint32_t hwBtn   = 0;
    uint32_t buses   = 0;
    uint64_t edgeQpc = 0;
    uint32_t seq     = 0;

    const bool keyboard=__atomic_load_n(&g_pulseKeyboardEnabled,__ATOMIC_ACQUIRE);
    const uint32_t keys=keyboard ? AmePulseReadRawKeyboard((int)player) : 0;
    EnterCriticalSection(&g_pulseCs);
    if (g_pulseStarted!=1 || g_pulseStopReq.load()) { LeaveCriticalSection(&g_pulseCs); return FALSE; }
    // Core_execute and UpdateTouchPanel sample at different times.
    if (player==0 && (consumeFlags & AME_PULSE_CONSUME_ALL) && (g_buttonTime.pending || g_touchTime.pending)) {
        const int64_t now=AmeNowQpc();
        if ((consumeFlags & AME_PULSE_CONSUME_BTN) && g_buttonTime.pending)
            AmeRecord(AmeButton,now,g_buttonTime.pending,AmeElapsedUs(g_buttonTime.pending,now,g_qpcFreq));
        if ((consumeFlags & AME_PULSE_CONSUME_TOUCH) && g_touchTime.pending)
            AmeRecord(AmeTouch,now,g_touchTime.pending,AmeElapsedUs(g_touchTime.pending,now,g_qpcFreq));
        if (consumeFlags & AME_PULSE_CONSUME_BTN)
            g_buttonTime.consume(now,g_timeline.buttonRead,g_timeline.buttonSamples,g_timeline.buttonUs);
        if (consumeFlags & AME_PULSE_CONSUME_TOUCH)
            g_touchTime.consume(now,g_timeline.touchRead,g_timeline.touchSamples,g_timeline.touchUs);
    }
    hwTouch = g_touchEdges[player].read((consumeFlags & AME_PULSE_CONSUME_TOUCH) != 0);
    hwBtn   = g_buttonEdges[player].read((consumeFlags & AME_PULSE_CONSUME_BTN) != 0);
    buses   = g_pulseActiveBuses;
    if (__atomic_load_n(&g_pulsePolarEnabled, __ATOMIC_ACQUIRE)) {
        uint64_t pt = __atomic_load_n(&g_portalPolarTouch[player], __ATOMIC_ACQUIRE);
        if (pt) { hwTouch |= pt; buses |= AME_BUS_POLAR_TOUCH; }
    }
    edgeQpc = g_pulseLastEdgeQpc;
    seq     = g_pulseSeq;

    // Fuse Direct Raw Keyboard Matrix
    if (keyboard) {
        buses |= AME_BUS_KEYBOARD;
        hwBtn |= keys;
    }

    // Fuse Cross-Process Shared Memory External Bus (Local\AmePulse_v1)
    char aimeCard[24] = {};
    uint32_t aimeSeq  = 0;
    if (g_pulseShm) {
        const AmePulseExt& ext = player ? g_pulseShm->ext2 : g_pulseShm->ext;
        UINT64 nowMs = GetTickCount64();
        UINT64 hb    = ext.heartbeat_ms;
        if (hb != 0 && (nowMs >= hb) && (nowMs - hb) < 1500ULL) {
            buses   |= AME_BUS_SHM_IPC;
            hwTouch |= ext.touch_mask;
            hwBtn   |= ext.btn_mask;
        }
        aimeSeq = ext.aime_seq;
        memcpy(aimeCard, ext.aime_card, 24);
        aimeCard[23] = 0;
    }

    memset(outIn, 0, sizeof(AmePulseInput));
    outIn->touch_mask    = hwTouch;
    outIn->btn_mask      = hwBtn;
    outIn->active_buses  = buses;
    outIn->last_edge_qpc = edgeQpc;
    outIn->seq           = seq;
    outIn->aime_seq      = aimeSeq;
    memcpy(outIn->aime_card, aimeCard, 24);

    if (g_pulseShm) {
        g_pulseShm->host_pid=GetCurrentProcessId();
        (player ? g_pulseShm->live_in2 : g_pulseShm->live_in)=*outIn;
    }
    LeaveCriticalSection(&g_pulseCs);
    return TRUE;
}

extern "C" BOOL WINAPI AmePulseReadEx(AmePulseInput* outIn, UINT32 cbSize, UINT32 consumeFlags) {
    return AmePulseReadPlayer(0, outIn, cbSize, consumeFlags);
}

// Before the first device opens; a controller already seated keeps its player.
extern "C" void WINAPI AmePulseSetPlayers(UINT32 players) {
    __atomic_store_n(&g_pulsePlayers, players >= 2 ? 2 : 1, __ATOMIC_RELEASE);
}

extern "C" BOOL WINAPI AmePulseRead(AmePulseInput* outIn, UINT32 cbSize) {
    return AmePulseReadEx(outIn, cbSize, AME_PULSE_CONSUME_ALL);
}

extern "C" BOOL WINAPI AmePulseWriteLedPlayer(UINT32 player, const AmePulseOutput* inOut, UINT32 cbSize, UINT32 fieldMask) {
    if (!inOut || cbSize < sizeof(AmePulseOutput) || player >= (UINT32)AME_PLAYERS) return FALSE;
    if (!AmePulseEnsureStarted()) return FALSE;

    EnterCriticalSection(&g_pulseCs);
    if (g_pulseStarted!=1 || g_pulseStopReq.load()) { LeaveCriticalSection(&g_pulseCs); return FALSE; }
    AmePulseOutput& state = g_pulseOutState[player];
    AmePulseOutput merged = state;
    if (fieldMask & AME_LED_MASK_BUTTONS)   memcpy(merged.btn_rgb, inOut->btn_rgb, sizeof(merged.btn_rgb));
    if (fieldMask & AME_LED_MASK_BODY)      { merged.circle_lum = inOut->circle_lum; merged.body_lum = inOut->body_lum; merged.side_lum = inOut->side_lum; }
    if (fieldMask & AME_LED_MASK_BILLBOARD) memcpy(merged.billboard_rgb, inOut->billboard_rgb, sizeof(merged.billboard_rgb));
    if (fieldMask & AME_LED_MASK_AIME)      memcpy(merged.aime_rgb, inOut->aime_rgb, sizeof(merged.aime_rgb));
    if (fieldMask & AME_LED_MASK_IND)       merged.indicators = inOut->indicators;

    bool dirty = false;
    const uint8_t* a = (const uint8_t*)&state;
    const uint8_t* b = (const uint8_t*)&merged;
    for (int i = 0; i < 34; i++) {
        if (a[i] != b[i]) { dirty = true; break; }
    }
    if (dirty || state.out_seq == 0) {
        uint32_t nextSeq = state.out_seq + 1;
        state = merged;
        state.out_seq = nextSeq;
        if (g_pulseShm) (player ? g_pulseShm->live_out2 : g_pulseShm->live_out) = state;
        if (g_serviceWake) SetEvent(g_serviceWake);
    }
    LeaveCriticalSection(&g_pulseCs);
    return TRUE;
}

extern "C" BOOL WINAPI AmePulseWriteLedMasked(const AmePulseOutput* inOut, UINT32 cbSize, UINT32 fieldMask) {
    return AmePulseWriteLedPlayer(0, inOut, cbSize, fieldMask);
}

extern "C" BOOL WINAPI AmePulseWriteLed(const AmePulseOutput* inOut, UINT32 cbSize) {
    return AmePulseWriteLedMasked(inOut, cbSize, AME_LED_MASK_ALL);
}

extern "C" int WINAPI AmePulseEnumDevices(AmePulseDeviceInfo* outBuf, int maxCount) {
    if (!outBuf || maxCount <= 0) return 0;
    if (!AmePulseEnsureHidApis()) return 0;

    GUID hidGuid = {};
    g_fnHidGuid(&hidGuid);
    HANDLE hSet = g_fnSetupClassDevs(&hidGuid, nullptr, nullptr, 0x12u);
    if (hSet == (HANDLE)(intptr_t)-1 || !hSet) return 0;

    int count = 0;
    BYTE detailBuf[1024];
    for (DWORD idx = 0; idx < 256 && count < maxCount; idx++) {
        AME_SP_DEVICE_INTERFACE_DATA ifData = {};
        ifData.cbSize = sizeof(ifData);
        if (!g_fnSetupEnumIf(hSet, nullptr, &hidGuid, idx, &ifData)) break;

        DWORD reqSize = 0;
        g_fnSetupIfDetail(hSet, &ifData, nullptr, 0, &reqSize, nullptr);
        if (reqSize == 0 || reqSize > sizeof(detailBuf)) continue;

        auto* detail = (AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W*)detailBuf;
        detail->cbSize = sizeof(AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W);
        if (!g_fnSetupIfDetail(hSet, &ifData, detail, reqSize, nullptr, nullptr)) continue;

        HANDLE hProbe = CreateFileW(detail->DevicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                    nullptr, OPEN_EXISTING, 0, nullptr);
        if (hProbe == (HANDLE)(intptr_t)-1) continue;

        AME_HIDD_ATTRIBUTES attr = {};
        attr.Size = sizeof(attr);
        bool okAttr = g_fnHidAttr && g_fnHidAttr(hProbe, &attr);

        AME_HIDP_CAPS caps = {};
        bool okCaps = false;
        if (g_fnHidPreparsed && g_fnHidCaps && g_fnHidFreePreparsed) {
            void* ppd = nullptr;
            if (g_fnHidPreparsed(hProbe, &ppd) && ppd) {
                okCaps = (g_fnHidCaps(ppd, &caps) == 0x00110000L);
                g_fnHidFreePreparsed(ppd);
            }
        }
        wchar_t prodW[64] = {};
        if (g_fnHidProduct) g_fnHidProduct(hProbe, prodW, sizeof(prodW));
        CloseHandle(hProbe);
        if (!okAttr || !okCaps) continue;

        // Filter out standard mouse/keyboard system collections (UsagePage 1, Usage 2/6) unless custom-mapped
        uint32_t kind = 4; // GENERIC_HID
        if (caps.UsagePage == 0xFF41u && caps.Usage == 0x4458u) kind = 1;           // Maimoller ADX
        else if (attr.VendorID == 0x0CA3u && attr.ProductID == 0x0021u) kind = 2;   // SEGA IO4
        else if (AmePulseHasCustomRulesFor(attr.VendorID, attr.ProductID)) kind = 3;// Custom mapped
        else if (caps.UsagePage == 0x01u && (caps.Usage == 0x02u || caps.Usage == 0x06u)) continue;

        AmePulseDeviceInfo& d = outBuf[count++];
        memset(&d, 0, sizeof(d));
        d.vid        = attr.VendorID;
        d.pid        = attr.ProductID;
        d.usage_page = caps.UsagePage;
        d.usage      = caps.Usage;
        d.in_len     = caps.InputReportByteLength;
        d.out_len    = caps.OutputReportByteLength;
        d.bus_kind   = kind;
        if (kind == 1 && caps.OutputReportByteLength >= 32) d.flags |= 2u; // HAS_LED

        if (AmePulseHidOnline(detail->DevicePath)) d.flags |= 1u; // OPEN
        // Convert wide product/path to ASCII
        int n = 0;
        for (int i = 0; prodW[i] && n < 63; i++) d.name[n++] = (prodW[i] >= 32 && prodW[i] < 127) ? (char)prodW[i] : '?';
        if (n == 0) {
            if (kind == 1)      wsprintfA(d.name, "Maimoller ADX (0x%04X:0x%04X)", (UINT)d.vid, (UINT)d.pid);
            else if (kind == 2) wsprintfA(d.name, "SEGA Official IO4 (0x%04X:0x%04X)", (UINT)d.vid, (UINT)d.pid);
            else                wsprintfA(d.name, "USB HID 0x%04X:0x%04X (UP=0x%04X)", (UINT)d.vid, (UINT)d.pid, (UINT)d.usage_page);
        }
        int p = 0;
        for (int i = 0; detail->DevicePath[i] && p < 255; i++) {
            wchar_t c = detail->DevicePath[i];
            d.path[p++] = (c >= 32 && c < 127) ? (char)c : '?';
        }
    }
    g_fnSetupDestroy(hSet);
    return count;
}

// One-shot raw HID report capture for Auto-Learn Any Controller Wizard (timeoutMs <= 2000)
extern "C" int WINAPI AmePulseCaptureRaw(
    uint16_t vid, uint16_t pid, uint16_t usagePage,
    uint8_t* outReport, int maxLen, int timeoutMs)
{
    if (!outReport || maxLen <= 0) return -1;
    if (!AmePulseEnsureHidApis()) return -2;
    if (timeoutMs < 10) timeoutMs = 10;
    if (timeoutMs > 3000) timeoutMs = 3000;

    GUID hidGuid = {};
    g_fnHidGuid(&hidGuid);
    HANDLE hSet = g_fnSetupClassDevs(&hidGuid, nullptr, nullptr, 0x12u);
    if (hSet == (HANDLE)(intptr_t)-1 || !hSet) return -3;

    int resultLen = 0;
    BYTE detailBuf[1024];
    for (DWORD idx = 0; idx < 256; idx++) {
        AME_SP_DEVICE_INTERFACE_DATA ifData = {};
        ifData.cbSize = sizeof(ifData);
        if (!g_fnSetupEnumIf(hSet, nullptr, &hidGuid, idx, &ifData)) break;

        DWORD reqSize = 0;
        g_fnSetupIfDetail(hSet, &ifData, nullptr, 0, &reqSize, nullptr);
        if (reqSize == 0 || reqSize > sizeof(detailBuf)) continue;

        auto* detail = (AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W*)detailBuf;
        detail->cbSize = sizeof(AME_SP_DEVICE_INTERFACE_DETAIL_DATA_W);
        if (!g_fnSetupIfDetail(hSet, &ifData, detail, reqSize, nullptr, nullptr)) continue;

        HANDLE hDev = CreateFileW(detail->DevicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                  nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (hDev == (HANDLE)(intptr_t)-1) continue;

        AME_HIDD_ATTRIBUTES attr = {};
        attr.Size = sizeof(attr);
        AME_HIDP_CAPS caps = {};
        bool match = false;
        if (g_fnHidAttr && g_fnHidAttr(hDev, &attr) && attr.VendorID == vid && attr.ProductID == pid) {
            void* ppd = nullptr;
            if (g_fnHidPreparsed && g_fnHidCaps && g_fnHidFreePreparsed && g_fnHidPreparsed(hDev, &ppd) && ppd) {
                if (g_fnHidCaps(ppd, &caps) == 0x00110000L && (usagePage == 0 || caps.UsagePage == usagePage)) {
                    match = true;
                }
                g_fnHidFreePreparsed(ppd);
            }
        }
        if (!match || caps.InputReportByteLength == 0) { CloseHandle(hDev); continue; }

        int want = caps.InputReportByteLength;
        if (want > maxLen) want = maxLen;
        OVERLAPPED ov = {};
        ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        DWORD rd = 0;
        BOOL ok = ReadFile(hDev, outReport, (DWORD)want, &rd, &ov);
        if (!ok && GetLastError() == ERROR_IO_PENDING_VAL) {
            if (WaitForSingleObjectEx(ov.hEvent, (DWORD)timeoutMs, FALSE) == WAIT_OBJECT_0_VAL) {
                if (GetOverlappedResult(hDev, &ov, &rd, FALSE)) resultLen = (int)rd;
            } else {
                CancelIoEx(hDev, &ov);
                // MUST drain pending kernel IRP before stack-allocated OVERLAPPED leaves scope!
                GetOverlappedResult(hDev, &ov, &rd, TRUE);
            }
        } else if (ok) {
            resultLen = (int)rd;
        }
        CloseHandle(ov.hEvent);
        CloseHandle(hDev);
        break;
    }
    g_fnSetupDestroy(hSet);
    return resultLen;
}

extern "C" BOOL WINAPI AmePulseSetCustomRules(const AmeBitRule* rules, int count) {
    AmePulseEnsureCs();
    EnterCriticalSection(&g_pulseCs);
    if (!rules || count <= 0) {
        g_pulseRuleCount = 0;
    } else {
        if (count > AME_MAX_RULES) count = AME_MAX_RULES;
        memcpy(g_pulseRules, rules, (size_t)count * sizeof(AmeBitRule));
        g_pulseRuleCount = count;
    }
    LeaveCriticalSection(&g_pulseCs);
    return TRUE;
}

// Deterministic multi-protocol test entry point:
//   proto = 1 (ADX), 2 (IO4), 3 (CUSTOM_RULES), 4 (SERIAL_TOUCH_9B)
extern "C" BOOL WINAPI AmePulseTestDecode(
    int proto, uint16_t vid, uint16_t pid,
    const uint8_t* raw, int len,
    uint64_t* outTouch, uint32_t* outBtn)
{
    uint64_t t = 0;
    uint32_t b = 0;
    bool ok = false;
    if (proto == 1) {
        ok = AmePulseDecodeAdxImpl(raw, len, &t, &b);
    } else if (proto == 2) {
        ok = AmePulseDecodeIo4Impl(raw, len, &b);
    } else if (proto == 3) {
        AmePulseEnsureCs();
        EnterCriticalSection(&g_pulseCs);
        AmePulseEvalRulesImpl(vid, pid, raw, len, g_pulseRules, g_pulseRuleCount, &t, &b);
        LeaveCriticalSection(&g_pulseCs);
        ok = true;
    } else if (proto == 4) {
        ok = AmePulseDecodeSerialTouchImpl(raw, len, &t);
    }
    if (outTouch) *outTouch = t;
    if (outBtn)   *outBtn   = b;
    return ok ? TRUE : FALSE;
}

extern "C" uint64_t WINAPI AmePulseProjectPolar(float nx, float ny) {
    return AmePulseProjectPolarImpl(nx, ny);
}
