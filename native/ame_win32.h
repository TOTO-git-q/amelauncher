#pragma once

#include <stdint.h>
#include <stddef.h>

// Minimal zero-SDK Win32 + COM + DXGI 1.0..1.5 + D3D11 definitions for x64 Windows.
// Every vtable slot and struct layout matches the official Windows 10/11 ABI byte-for-byte.

typedef int                 BOOL;
typedef unsigned char       BYTE;
typedef unsigned short      WORD;
typedef unsigned long       DWORD;
typedef long                LONG;
typedef unsigned int        UINT;
typedef int                 INT;
typedef long                HRESULT;
typedef uint64_t            UINT64;
typedef int64_t             INT64;
typedef uintptr_t           ULONG_PTR;
typedef uintptr_t           SIZE_T;
typedef void*               HANDLE;
typedef void*               HWND;
typedef void*               HMODULE;
typedef void*               HMONITOR;
typedef void*               HDC;
typedef const char*         LPCSTR;
typedef char*               LPSTR;
typedef const wchar_t*      LPCWSTR;
typedef wchar_t*            LPWSTR;

#define TRUE 1
#define FALSE 0
#define S_OK ((HRESULT)0L)
#define S_FALSE ((HRESULT)1L)
#define E_NOTIMPL ((HRESULT)0x80004001L)
#define E_NOINTERFACE ((HRESULT)0x80004002L)
#define E_POINTER ((HRESULT)0x80004003L)
#define E_FAIL ((HRESULT)0x80004005L)
#define E_INVALIDARG ((HRESULT)0x80070057L)
#define DXGI_STATUS_OCCLUDED ((HRESULT)0x087A0001L)
#define DXGI_ERROR_WAS_STILL_DRAWING ((HRESULT)0x887A000AL)
#define SUCCEEDED(hr) (((HRESULT)(hr)) >= 0)
#define FAILED(hr) (((HRESULT)(hr)) < 0)

#define WINAPI __stdcall

struct GUID {
    uint32_t Data1;
    uint16_t Data2;
    uint16_t Data3;
    uint8_t  Data4[8];
};
typedef const GUID& REFIID;

inline bool GuidEq(const GUID& a, const GUID& b) {
    const uint64_t* pa = (const uint64_t*)&a;
    const uint64_t* pb = (const uint64_t*)&b;
    return pa[0] == pb[0] && pa[1] == pb[1];
}

struct LUID {
    DWORD LowPart;
    LONG  HighPart;
};

struct LARGE_INTEGER {
    int64_t QuadPart;
};

struct RECT {
    LONG left, top, right, bottom;
};

struct POINT {
    LONG x, y;
};

struct MONITORINFOEXW {
    DWORD   cbSize;
    RECT    rcMonitor;
    RECT    rcWork;
    DWORD   dwFlags;
    wchar_t szDevice[32];
};

struct CRITICAL_SECTION {
    void*     DebugInfo;
    LONG      LockCount;
    LONG      RecursionCount;
    HANDLE    OwningThread;
    HANDLE    LockSemaphore;
    ULONG_PTR SpinCount;
};

// Standard COM / DXGI / D3D11 IIDs (verified against Windows SDK dxgi*.h & d3d11.h)
static constexpr GUID IID_IUnknown            = { 0x00000000, 0x0000, 0x0000, {0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46} };
static constexpr GUID IID_IDXGIObject         = { 0xaec22fb8, 0x76f3, 0x4639, {0x9b,0xe0,0x28,0xeb,0x43,0xa6,0x7a,0x2e} };
static constexpr GUID IID_IDXGIDeviceSubObject= { 0x3d3e0379, 0xf9de, 0x4d58, {0xbb,0x6c,0x18,0xd6,0x29,0x92,0xf1,0xa6} };
static constexpr GUID IID_IDXGISwapChain      = { 0x310d36a0, 0xd2e7, 0x4c0a, {0xaa,0x04,0x6a,0x9d,0x23,0xb8,0x88,0x6a} };
static constexpr GUID IID_IDXGISwapChain1     = { 0x790a45f7, 0x0d42, 0x4876, {0x98,0x3a,0x0a,0x55,0xcf,0xe6,0xf4,0xaa} };
static constexpr GUID IID_IDXGISwapChain2     = { 0xa8be2ac4, 0x199f, 0x4946, {0xb3,0x31,0x79,0x59,0x9f,0xb9,0x8d,0xe7} };
static constexpr GUID IID_IDXGISwapChain3     = { 0x94d99bdb, 0xf1f8, 0x4ab0, {0xb2,0x36,0x7d,0xa0,0x17,0x0e,0xda,0xb1} };
static constexpr GUID IID_IDXGIFactory        = { 0x7b7166ec, 0x21c7, 0x44ae, {0xb2,0x1a,0xc9,0xae,0x32,0x1a,0xe3,0x69} };
static constexpr GUID IID_IDXGIFactory1       = { 0x770aae78, 0xf26f, 0x4dba, {0xa8,0x29,0x25,0x3c,0x83,0xd1,0xb3,0x87} };
static constexpr GUID IID_IDXGIFactory2       = { 0x50c83a1c, 0xe072, 0x4c48, {0x87,0xb0,0x36,0x30,0xfa,0x36,0xa6,0xd0} };
static constexpr GUID IID_IDXGIFactory5       = { 0x7632e1f5, 0xee65, 0x4dca, {0x87,0xfd,0x84,0xcd,0x75,0xf8,0x83,0x8d} };
static constexpr GUID IID_ID3D11Device        = { 0xdb6f6ddb, 0xac77, 0x4e88, {0x82,0x53,0x81,0x9d,0xf9,0xbb,0xf1,0x40} };
static constexpr GUID IID_IDXGIDevice         = { 0x54ec77fa, 0x1377, 0x44e6, {0x8c,0x32,0x88,0xfd,0x5f,0x44,0xc8,0x4c} };
static constexpr GUID IID_IDXGIDevice1        = { 0x77db970f, 0x6276, 0x48ba, {0xba,0x28,0x07,0x01,0x43,0xb4,0x39,0x2c} };
static constexpr GUID IID_ID3D11Texture2D     = { 0x6f15aaf2, 0xd208, 0x4e89, {0x9a,0xb4,0x48,0x95,0x35,0xd3,0x4f,0x9c} };

// DXGI enums & structs
typedef UINT DXGI_FORMAT;
static constexpr DXGI_FORMAT DXGI_FORMAT_UNKNOWN              = 0;
static constexpr DXGI_FORMAT DXGI_FORMAT_R16G16B16A16_FLOAT   = 10;
static constexpr DXGI_FORMAT DXGI_FORMAT_R10G10B10A2_UNORM    = 24;
static constexpr DXGI_FORMAT DXGI_FORMAT_R8G8B8A8_UNORM       = 28;
static constexpr DXGI_FORMAT DXGI_FORMAT_R8G8B8A8_UNORM_SRGB  = 29;
static constexpr DXGI_FORMAT DXGI_FORMAT_B8G8R8A8_UNORM       = 87;
static constexpr DXGI_FORMAT DXGI_FORMAT_B8G8R8X8_UNORM       = 88;
static constexpr DXGI_FORMAT DXGI_FORMAT_B8G8R8A8_UNORM_SRGB  = 91;
static constexpr DXGI_FORMAT DXGI_FORMAT_B8G8R8X8_UNORM_SRGB  = 93;

static constexpr UINT DXGI_SWAP_EFFECT_DISCARD         = 0;
static constexpr UINT DXGI_SWAP_EFFECT_SEQUENTIAL      = 1;
static constexpr UINT DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL = 3;
static constexpr UINT DXGI_SWAP_EFFECT_FLIP_DISCARD    = 4;

static constexpr UINT DXGI_SCALING_STRETCH             = 0;
static constexpr UINT DXGI_SCALING_NONE                = 1;
static constexpr UINT DXGI_SCALING_ASPECT_RATIO_STRETCH= 2;

static constexpr UINT DXGI_ALPHA_MODE_UNSPECIFIED      = 0;
static constexpr UINT DXGI_ALPHA_MODE_PREMULTIPLIED    = 1;
static constexpr UINT DXGI_ALPHA_MODE_STRAIGHT         = 2;
static constexpr UINT DXGI_ALPHA_MODE_IGNORE           = 3;

static constexpr UINT DXGI_USAGE_SHADER_INPUT          = 0x00000010u;
static constexpr UINT DXGI_USAGE_RENDER_TARGET_OUTPUT  = 0x00000020u;

static constexpr UINT DXGI_SWAP_CHAIN_FLAG_NONPREROTATED                  = 1;
static constexpr UINT DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH              = 2;
static constexpr UINT DXGI_SWAP_CHAIN_FLAG_GDI_COMPATIBLE                 = 4;
static constexpr UINT DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT  = 64;
static constexpr UINT DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING                  = 2048;

static constexpr UINT DXGI_PRESENT_TEST          = 0x00000001u;
static constexpr UINT DXGI_PRESENT_ALLOW_TEARING = 0x00000200u;

static constexpr UINT DXGI_FEATURE_PRESENT_ALLOW_TEARING = 0;

static constexpr UINT DXGI_MODE_ROTATION_UNSPECIFIED = 0;
static constexpr UINT DXGI_MODE_ROTATION_IDENTITY    = 1;
static constexpr UINT DXGI_MODE_ROTATION_ROTATE90    = 2;
static constexpr UINT DXGI_MODE_ROTATION_ROTATE180   = 3;
static constexpr UINT DXGI_MODE_ROTATION_ROTATE270   = 4;

static constexpr UINT D3D11_USAGE_DEFAULT = 0;
static constexpr UINT D3D11_BIND_SHADER_RESOURCE = 0x8u;
static constexpr UINT D3D11_BIND_RENDER_TARGET   = 0x20u;
static constexpr UINT D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST = 4;

struct D3D11_VIEWPORT {
    float TopLeftX;
    float TopLeftY;
    float Width;
    float Height;
    float MinDepth;
    float MaxDepth;
};

struct DEVMODEW {
    wchar_t dmDeviceName[32];
    WORD    dmSpecVersion;
    WORD    dmDriverVersion;
    WORD    dmSize;
    WORD    dmDriverExtra;
    DWORD   dmFields;
    LONG    dmPositionX;
    LONG    dmPositionY;
    DWORD   dmDisplayOrientation;
    DWORD   dmDisplayFixedOutput;
    short   dmColor;
    short   dmDuplex;
    short   dmYResolution;
    short   dmTTOption;
    short   dmCollate;
    wchar_t dmFormName[32];
    WORD    dmLogPixels;
    DWORD   dmBitsPerPel;
    DWORD   dmPelsWidth;
    DWORD   dmPelsHeight;
    DWORD   dmDisplayFlags;
    DWORD   dmDisplayFrequency;
    DWORD   dmICMMethod;
    DWORD   dmICMIntent;
    DWORD   dmMediaType;
    DWORD   dmDitherType;
    DWORD   dmReserved1;
    DWORD   dmReserved2;
    DWORD   dmPanningWidth;
    DWORD   dmPanningHeight;
};

struct DXGI_RATIONAL {
    UINT Numerator;
    UINT Denominator;
};

struct DXGI_SAMPLE_DESC {
    UINT Count;
    UINT Quality;
};

struct DXGI_MODE_DESC {
    UINT Width;
    UINT Height;
    DXGI_RATIONAL RefreshRate;
    DXGI_FORMAT Format;
    UINT ScanlineOrdering;
    UINT Scaling;
};

struct DXGI_SWAP_CHAIN_DESC {
    DXGI_MODE_DESC   BufferDesc;
    DXGI_SAMPLE_DESC SampleDesc;
    UINT             BufferUsage;
    UINT             BufferCount;
    HWND             OutputWindow;
    BOOL             Windowed;
    UINT             SwapEffect;
    UINT             Flags;
};

struct DXGI_SWAP_CHAIN_DESC1 {
    UINT             Width;
    UINT             Height;
    DXGI_FORMAT      Format;
    BOOL             Stereo;
    DXGI_SAMPLE_DESC SampleDesc;
    UINT             BufferUsage;
    UINT             BufferCount;
    UINT             Scaling;
    UINT             SwapEffect;
    UINT             AlphaMode;
    UINT             Flags;
};

struct DXGI_SWAP_CHAIN_FULLSCREEN_DESC {
    DXGI_RATIONAL RefreshRate;
    UINT          ScanlineOrdering;
    UINT          Scaling;
    BOOL          Windowed;
};

struct DXGI_FRAME_STATISTICS {
    UINT          PresentCount;
    UINT          PresentRefreshCount;
    UINT          SyncRefreshCount;
    LARGE_INTEGER SyncQPCTime;
    LARGE_INTEGER SyncGPUTime;
};

struct DXGI_OUTPUT_DESC {
    wchar_t  DeviceName[32];
    RECT     DesktopCoordinates;
    BOOL     AttachedToDesktop;
    UINT     Rotation;
    HMONITOR Monitor;
};

struct DXGI_RGBA {
    float r, g, b, a;
};

struct DXGI_MATRIX_3X2_F {
    float _11, _12, _21, _22, _31, _32;
};

struct DXGI_PRESENT_PARAMETERS {
    UINT  DirtyRectsCount;
    RECT* pDirtyRects;
    RECT* pScrollRect;
    POINT* pScrollOffset;
};

struct D3D11_TEXTURE2D_DESC {
    UINT             Width;
    UINT             Height;
    UINT             MipLevels;
    UINT             ArraySize;
    DXGI_FORMAT      Format;
    DXGI_SAMPLE_DESC SampleDesc;
    UINT             Usage;
    UINT             BindFlags;
    UINT             CPUAccessFlags;
    UINT             MiscFlags;
};

// Abstract COM base interfaces (exact ABI vtable order)
struct IUnknown {
    virtual HRESULT WINAPI QueryInterface(REFIID riid, void** ppvObject) = 0;
    virtual ULONG_PTR WINAPI AddRef() = 0; // returns ULONG (32-bit in RAX)
    virtual ULONG_PTR WINAPI Release() = 0;
};

// Note: On Windows x64, ULONG is 32-bit unsigned long. Let's use exact DWORD/unsigned long!
#undef AddRef
struct IUnknownExact {
    virtual HRESULT WINAPI QueryInterface(REFIID riid, void** ppvObject) = 0;
    virtual DWORD   WINAPI AddRef() = 0;
    virtual DWORD   WINAPI Release() = 0;
};

struct IDXGIObject : public IUnknownExact {
    virtual HRESULT WINAPI SetPrivateData(REFIID Name, UINT DataSize, const void* pData) = 0;
    virtual HRESULT WINAPI SetPrivateDataInterface(REFIID Name, const IUnknownExact* pUnknown) = 0;
    virtual HRESULT WINAPI GetPrivateData(REFIID Name, UINT* pDataSize, void* pData) = 0;
    virtual HRESULT WINAPI GetParent(REFIID riid, void** ppParent) = 0;
};

struct IDXGIDeviceSubObject : public IDXGIObject {
    virtual HRESULT WINAPI GetDevice(REFIID riid, void** ppDevice) = 0;
};

struct IDXGIOutput;

struct IDXGISwapChain : public IDXGIDeviceSubObject {
    virtual HRESULT WINAPI Present(UINT SyncInterval, UINT Flags) = 0;
    virtual HRESULT WINAPI GetBuffer(UINT Buffer, REFIID riid, void** ppSurface) = 0;
    virtual HRESULT WINAPI SetFullscreenState(BOOL Fullscreen, IDXGIOutput* pTarget) = 0;
    virtual HRESULT WINAPI GetFullscreenState(BOOL* pFullscreen, IDXGIOutput** ppTarget) = 0;
    virtual HRESULT WINAPI GetDesc(DXGI_SWAP_CHAIN_DESC* pDesc) = 0;
    virtual HRESULT WINAPI ResizeBuffers(UINT BufferCount, UINT Width, UINT Height, DXGI_FORMAT NewFormat, UINT SwapChainFlags) = 0;
    virtual HRESULT WINAPI ResizeTarget(const DXGI_MODE_DESC* pNewTargetParameters) = 0;
    virtual HRESULT WINAPI GetContainingOutput(IDXGIOutput** ppOutput) = 0;
    virtual HRESULT WINAPI GetFrameStatistics(DXGI_FRAME_STATISTICS* pStats) = 0;
    virtual HRESULT WINAPI GetLastPresentCount(UINT* pLastPresentCount) = 0;
};

struct IDXGISwapChain1 : public IDXGISwapChain {
    virtual HRESULT WINAPI GetDesc1(DXGI_SWAP_CHAIN_DESC1* pDesc) = 0;
    virtual HRESULT WINAPI GetFullscreenDesc(DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pDesc) = 0;
    virtual HRESULT WINAPI GetHwnd(HWND* pHwnd) = 0;
    virtual HRESULT WINAPI GetCoreWindow(REFIID refiid, void** ppUnk) = 0;
    virtual HRESULT WINAPI Present1(UINT SyncInterval, UINT PresentFlags, const DXGI_PRESENT_PARAMETERS* pPresentParameters) = 0;
    virtual BOOL    WINAPI IsTemporaryMonoSupported() = 0;
    virtual HRESULT WINAPI GetRestrictToOutput(IDXGIOutput** ppRestrictToOutput) = 0;
    virtual HRESULT WINAPI SetBackgroundColor(const DXGI_RGBA* pColor) = 0;
    virtual HRESULT WINAPI GetBackgroundColor(DXGI_RGBA* pColor) = 0;
    virtual HRESULT WINAPI SetRotation(UINT Rotation) = 0;
    virtual HRESULT WINAPI GetRotation(UINT* pRotation) = 0;
};

struct IDXGISwapChain2 : public IDXGISwapChain1 {
    virtual HRESULT WINAPI SetSourceSize(UINT Width, UINT Height) = 0;
    virtual HRESULT WINAPI GetSourceSize(UINT* pWidth, UINT* pHeight) = 0;
    virtual HRESULT WINAPI SetMaximumFrameLatency(UINT MaxLatency) = 0;
    virtual HRESULT WINAPI GetMaximumFrameLatency(UINT* pMaxLatency) = 0;
    virtual HANDLE  WINAPI GetFrameLatencyWaitableObject() = 0;
    virtual HRESULT WINAPI SetMatrixTransform(const DXGI_MATRIX_3X2_F* pMatrix) = 0;
    virtual HRESULT WINAPI GetMatrixTransform(DXGI_MATRIX_3X2_F* pMatrix) = 0;
};

struct IDXGISwapChain3 : public IDXGISwapChain2 {
    virtual UINT    WINAPI GetCurrentBackBufferIndex() = 0;
    virtual HRESULT WINAPI CheckColorSpaceSupport(UINT ColorSpace, UINT* pColorSpaceSupport) = 0;
    virtual HRESULT WINAPI SetColorSpace1(UINT ColorSpace) = 0;
    virtual HRESULT WINAPI ResizeBuffers1(UINT BufferCount, UINT Width, UINT Height, DXGI_FORMAT Format, UINT SwapChainFlags, const UINT* pCreationNodeMask, IUnknownExact* const* ppPresentQueue) = 0;
};

struct IDXGIOutput : public IDXGIObject {
    virtual HRESULT WINAPI GetDesc(DXGI_OUTPUT_DESC* pDesc) = 0;
};

// Raw vtable call helpers for IDXGIFactory / ID3D11Device / ID3D11DeviceContext
inline void** GetVTable(void* obj) { return *(void***)obj; }

typedef HRESULT (WINAPI* PFN_CreateSwapChain)(void* pFactory, IUnknownExact* pDevice, DXGI_SWAP_CHAIN_DESC* pDesc, IDXGISwapChain** ppSwapChain);
typedef HRESULT (WINAPI* PFN_CreateSwapChainForHwnd)(void* pFactory, IUnknownExact* pDevice, HWND hWnd, const DXGI_SWAP_CHAIN_DESC1* pDesc, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* pFullscreenDesc, IDXGIOutput* pRestrictToOutput, IDXGISwapChain1** ppSwapChain);
typedef HRESULT (WINAPI* PFN_CheckFeatureSupport)(void* pFactory5, UINT Feature, void* pFeatureSupportData, UINT FeatureSupportDataSize);

typedef HRESULT (WINAPI* PFN_D3D11CreateTexture2D)(void* pDevice, const D3D11_TEXTURE2D_DESC* pDesc, const void* pInitialData, IUnknownExact** ppTexture2D);
typedef HRESULT (WINAPI* PFN_D3D11CreateSRV)(void* pDevice, IUnknownExact* pResource, const void* pDesc, IUnknownExact** ppSRView);
typedef HRESULT (WINAPI* PFN_D3D11CreateRTV)(void* pDevice, IUnknownExact* pResource, const void* pDesc, IUnknownExact** ppRTView);
typedef HRESULT (WINAPI* PFN_D3D11CreateVS)(void* pDevice, const void* pBytecode, SIZE_T BytecodeLen, void* pClassLinkage, IUnknownExact** ppVS);
typedef HRESULT (WINAPI* PFN_D3D11CreatePS)(void* pDevice, const void* pBytecode, SIZE_T BytecodeLen, void* pClassLinkage, IUnknownExact** ppPS);
typedef void    (WINAPI* PFN_D3D11GetImmediateContext)(void* pDevice, IUnknownExact** ppImmediateContext);

typedef void    (WINAPI* PFN_D3D11PSSetSRV)(void* pCtx, UINT StartSlot, UINT NumViews, IUnknownExact* const* ppSRVs);
typedef void    (WINAPI* PFN_D3D11PSSetShader)(void* pCtx, IUnknownExact* pPS, IUnknownExact* const* ppCI, UINT NumCI);
typedef void    (WINAPI* PFN_D3D11VSSetShader)(void* pCtx, IUnknownExact* pVS, IUnknownExact* const* ppCI, UINT NumCI);
typedef void    (WINAPI* PFN_D3D11GSSetShader)(void* pCtx, IUnknownExact* pGS, IUnknownExact* const* ppCI, UINT NumCI);
typedef void    (WINAPI* PFN_D3D11Draw)(void* pCtx, UINT VertexCount, UINT StartVertexLocation);
typedef void    (WINAPI* PFN_D3D11IASetInputLayout)(void* pCtx, IUnknownExact* pIL);
typedef void    (WINAPI* PFN_D3D11IASetPrimitiveTopology)(void* pCtx, UINT Topology);
typedef void    (WINAPI* PFN_D3D11OMSetRenderTargets)(void* pCtx, UINT NumViews, IUnknownExact* const* ppRTVs, IUnknownExact* pDSV);
typedef void    (WINAPI* PFN_D3D11OMSetBlendState)(void* pCtx, IUnknownExact* pBS, const float BlendFactor[4], UINT SampleMask);
typedef void    (WINAPI* PFN_D3D11OMSetDepthStencilState)(void* pCtx, IUnknownExact* pDSS, UINT StencilRef);
typedef void    (WINAPI* PFN_D3D11RSSetState)(void* pCtx, IUnknownExact* pRS);
typedef void    (WINAPI* PFN_D3D11RSSetViewports)(void* pCtx, UINT NumViewports, const D3D11_VIEWPORT* pViewports);
typedef void    (WINAPI* PFN_D3D11RSSetScissorRects)(void* pCtx, UINT NumRects, const RECT* pRects);
typedef void    (WINAPI* PFN_D3D11HSSetShader)(void* pCtx, IUnknownExact* pHS, IUnknownExact* const* ppCI, UINT NumCI);
typedef void    (WINAPI* PFN_D3D11DSSetShader)(void* pCtx, IUnknownExact* pDS, IUnknownExact* const* ppCI, UINT NumCI);
typedef void    (WINAPI* PFN_D3D11CopyResource)(void* pCtx, IUnknownExact* pDst, IUnknownExact* pSrc);
typedef void    (WINAPI* PFN_D3D11ClearRTV)(void* pCtx, IUnknownExact* pRTV, const float ColorRGBA[4]);
typedef void    (WINAPI* PFN_D3D11ResolveSubresource)(void* pCtx, IUnknownExact* pDst, UINT DstSub, IUnknownExact* pSrc, UINT SrcSub, DXGI_FORMAT Format);
typedef void    (WINAPI* PFN_D3D11Flush)(void* pCtx);

// D3DKMT structs (exact Windows 10/11 WDDM ABI)
struct D3DKMT_OPENADAPTERFROMGDIDISPLAYNAME {
    wchar_t DeviceName[32];
    UINT    hAdapter;
    LUID    AdapterLuid;
    UINT    VidPnSourceId;
};
struct D3DKMT_CLOSEADAPTER {
    UINT    hAdapter;
};
struct D3DKMT_WAITFORVERTICALBLANKEVENT {
    UINT    hAdapter;
    UINT    hDevice;
    UINT    VidPnSourceId;
};
struct D3DKMT_GETSCANLINE {
    UINT    hAdapter;
    UINT    VidPnSourceId;
    BOOL    InVerticalBlank;
    UINT    ScanLine;
};

typedef LONG (WINAPI* PFN_D3DKMTOpenAdapterFromGdiDisplayName)(D3DKMT_OPENADAPTERFROMGDIDISPLAYNAME*);
typedef LONG (WINAPI* PFN_D3DKMTCloseAdapter)(const D3DKMT_CLOSEADAPTER*);
typedef LONG (WINAPI* PFN_D3DKMTWaitForVerticalBlankEvent)(const D3DKMT_WAITFORVERTICALBLANKEVENT*);
typedef LONG (WINAPI* PFN_D3DKMTGetScanLine)(D3DKMT_GETSCANLINE*);
typedef LONG (WINAPI* PFN_NtSetTimerResolution)(DWORD DesiredResolution, BYTE SetResolution, DWORD* CurrentResolution);
typedef HANDLE (WINAPI* PFN_AvSetMmThreadCharacteristicsW)(LPCWSTR TaskName, DWORD* TaskIndex);
typedef BOOL (WINAPI* PFN_AvSetMmThreadPriority)(HANDLE AvrtHandle, INT Priority);
typedef HRESULT (WINAPI* PFN_DwmGetWindowAttribute)(HWND hwnd, DWORD dwAttribute, void* pvAttribute, DWORD cbAttribute);
typedef BOOL (WINAPI* PFN_EnumWindowsProc)(HWND hwnd, intptr_t lParam);

typedef void    (WINAPI* PFN_D3D11PSGetSRV)(void* pCtx, UINT StartSlot, UINT NumViews, IUnknownExact** ppSRVs);
typedef void    (WINAPI* PFN_D3D11PSGetShader)(void* pCtx, IUnknownExact** ppPS, IUnknownExact** ppCI, UINT* pNumCI);
typedef void    (WINAPI* PFN_D3D11VSGetShader)(void* pCtx, IUnknownExact** ppVS, IUnknownExact** ppCI, UINT* pNumCI);
typedef void    (WINAPI* PFN_D3D11GSGetShader)(void* pCtx, IUnknownExact** ppGS, IUnknownExact** ppCI, UINT* pNumCI);
typedef void    (WINAPI* PFN_D3D11IAGetInputLayout)(void* pCtx, IUnknownExact** ppIL);
typedef void    (WINAPI* PFN_D3D11IAGetPrimitiveTopology)(void* pCtx, UINT* pTopology);
typedef void    (WINAPI* PFN_D3D11OMGetRenderTargets)(void* pCtx, UINT NumViews, IUnknownExact** ppRTVs, IUnknownExact** ppDSV);
typedef void    (WINAPI* PFN_D3D11OMGetBlendState)(void* pCtx, IUnknownExact** ppBS, float BlendFactor[4], UINT* pSampleMask);
typedef void    (WINAPI* PFN_D3D11OMGetDepthStencilState)(void* pCtx, IUnknownExact** ppDSS, UINT* pStencilRef);
typedef void    (WINAPI* PFN_D3D11RSGetState)(void* pCtx, IUnknownExact** ppRS);
typedef void    (WINAPI* PFN_D3D11RSGetViewports)(void* pCtx, UINT* pNumViewports, D3D11_VIEWPORT* pViewports);
typedef void    (WINAPI* PFN_D3D11RSGetScissorRects)(void* pCtx, UINT* pNumRects, RECT* pRects);
typedef void    (WINAPI* PFN_D3D11HSGetShader)(void* pCtx, IUnknownExact** ppHS, IUnknownExact** ppCI, UINT* pNumCI);
typedef void    (WINAPI* PFN_D3D11DSGetShader)(void* pCtx, IUnknownExact** ppDS, IUnknownExact** ppCI, UINT* pNumCI);

struct ID3DBlob : public IUnknownExact {
    virtual void*  WINAPI GetBufferPointer() = 0;
    virtual SIZE_T WINAPI GetBufferSize() = 0;
};

typedef HRESULT (WINAPI* PFN_D3DCompile)(
    const void* pSrcData, SIZE_T SrcDataSize, LPCSTR pSourceName,
    const void* pDefines, void* pInclude, LPCSTR pEntrypoint, LPCSTR pTarget,
    UINT Flags1, UINT Flags2, ID3DBlob** ppCode, ID3DBlob** ppErrorMsgs);

struct WNDCLASSEXW {
    UINT cbSize, style;
    intptr_t (WINAPI* lpfnWndProc)(HWND, UINT, uintptr_t, intptr_t);
    int cbClsExtra, cbWndExtra;
    HMODULE hInstance;
    HANDLE hIcon, hCursor, hbrBackground;
    LPCWSTR lpszMenuName, lpszClassName;
    HANDLE hIconSm;
};

struct WINDOWPOS {
    HWND hwnd;
    HWND hwndInsertAfter;
    int  x, y, cx, cy;
    UINT flags;
};

struct WIN32_MSG {
    HWND hwnd;
    UINT message;
    uintptr_t wParam;
    intptr_t lParam;
    DWORD time;
    POINT pt;
    DWORD lPrivate;
};

struct STARTUPINFOW {
    DWORD cb; LPWSTR lpReserved, lpDesktop, lpTitle;
    DWORD dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
    WORD wShowWindow, cbReserved2; BYTE* lpReserved2;
    HANDLE hStdInput, hStdOutput, hStdError;
};
struct PROCESS_INFORMATION {
    HANDLE hProcess, hThread;
    DWORD dwProcessId, dwThreadId;
};

typedef DWORD (WINAPI* PFN_ThreadStart)(void* lpParameter);
typedef intptr_t (WINAPI* PFN_WndProc)(HWND, UINT, uintptr_t, intptr_t);

// Win32 kernel32 / user32 imports
extern "C" {
    HMODULE WINAPI LoadLibraryW(LPCWSTR lpLibFileName);
    void*   WINAPI GetProcAddress(HMODULE hModule, LPCSTR lpProcName);
    UINT    WINAPI GetSystemDirectoryW(LPWSTR lpBuffer, UINT uSize);
    DWORD   WINAPI GetModuleFileNameW(HMODULE hModule, LPWSTR lpFilename, DWORD nSize);
    BOOL    WINAPI VirtualProtect(void* lpAddress, SIZE_T dwSize, DWORD flNewProtect, DWORD* lpflOldProtect);
    void    WINAPI InitializeCriticalSection(CRITICAL_SECTION* lpCriticalSection);
    void    WINAPI EnterCriticalSection(CRITICAL_SECTION* lpCriticalSection);
    void    WINAPI LeaveCriticalSection(CRITICAL_SECTION* lpCriticalSection);
    void    WINAPI DeleteCriticalSection(CRITICAL_SECTION* lpCriticalSection);
    HANDLE  WINAPI CreateFileW(LPCWSTR lpFileName, DWORD dwDesiredAccess, DWORD dwShareMode, void* lpSec, DWORD dwCreationDisp, DWORD dwFlags, HANDLE hTemplate);
    BOOL    WINAPI WriteFile(HANDLE hFile, const void* lpBuffer, DWORD nNumberOfBytesToWrite, DWORD* lpNumberOfBytesWritten, void* lpOverlapped);
    BOOL    WINAPI FlushFileBuffers(HANDLE hFile);
    BOOL    WINAPI CloseHandle(HANDLE hObject);
    DWORD   WINAPI WaitForSingleObjectEx(HANDLE hHandle, DWORD dwMilliseconds, BOOL bAlertable);
    DWORD   WINAPI WaitForMultipleObjects(DWORD count, const HANDLE* handles, BOOL all, DWORD milliseconds);
    HANDLE  WINAPI CreateThread(void* lpSec, SIZE_T dwStack, PFN_ThreadStart lpStart, void* lpParam, DWORD dwFlags, DWORD* lpTid);
    BOOL    WINAPI CreateProcessW(LPCWSTR lpApp, LPWSTR lpCmd, void* lpPA, void* lpTA, BOOL bInherit, DWORD dwFlags, void* lpEnv, LPCWSTR lpDir, STARTUPINFOW* lpSI, PROCESS_INFORMATION* lpPI);
    BOOL    WINAPI QueryPerformanceCounter(LARGE_INTEGER* lpPerformanceCount);
    BOOL    WINAPI QueryPerformanceFrequency(LARGE_INTEGER* lpFrequency);
    HANDLE  WINAPI GetProcessHeap();
    void*   WINAPI HeapAlloc(HANDLE hHeap, DWORD dwFlags, SIZE_T dwBytes);
    BOOL    WINAPI HeapFree(HANDLE hHeap, DWORD dwFlags, void* lpMem);
    UINT    WINAPI GetPrivateProfileIntW(LPCWSTR lpAppName, LPCWSTR lpKeyName, INT nDefault, LPCWSTR lpFileName);
    DWORD   WINAPI GetPrivateProfileStringW(LPCWSTR lpAppName, LPCWSTR lpKeyName, LPCWSTR lpDefault, LPWSTR lpReturnedString, DWORD nSize, LPCWSTR lpFileName);
    DWORD   WINAPI GetCurrentProcessId();
    DWORD   WINAPI GetCurrentThreadId();
    HANDLE  WINAPI GetCurrentProcess();
    BOOL    WINAPI SetPriorityClass(HANDLE hProcess, DWORD dwPriorityClass);
    BOOL    WINAPI SwitchToThread();
    HANDLE  WINAPI CreateWaitableTimerExW(void* lpTimerAttributes, LPCWSTR lpTimerName, DWORD dwFlags, DWORD dwDesiredAccess);
    BOOL    WINAPI SetWaitableTimer(HANDLE hTimer, const LARGE_INTEGER* lpDueTime, LONG lPeriod, void* pfnCompletionRoutine, void* lpArgToCompletionRoutine, BOOL fResume);
    HANDLE  WINAPI OpenProcess(DWORD dwDesiredAccess, BOOL bInheritHandle, DWORD dwProcessId);
    BOOL    WINAPI QueryFullProcessImageNameW(HANDLE hProcess, DWORD dwFlags, LPWSTR lpExeName, DWORD* lpdwSize);
    void    WINAPI Sleep(DWORD dwMilliseconds);
    BOOL    WINAPI DuplicateHandle(HANDLE hSrcProc, HANDLE hSrcHandle, HANDLE hDstProc, HANDLE* lpDstHandle, DWORD dwDesiredAccess, BOOL bInheritHandle, DWORD dwOptions);
    DWORD   WINAPI GetLastError();
    UINT64  WINAPI GetTickCount64();
    HANDLE  WINAPI CreateEventW(void* lpSec, BOOL bManualReset, BOOL bInitialState, LPCWSTR lpName);
    BOOL    WINAPI SetEvent(HANDLE hEvent);

    BOOL    WINAPI GetWindowRect(HWND hWnd, RECT* lpRect);
    BOOL    WINAPI GetClientRect(HWND hWnd, RECT* lpRect);
    LONG    WINAPI GetWindowLongW(HWND hWnd, int nIndex);
    intptr_t WINAPI SetWindowLongPtrW(HWND hWnd, int nIndex, intptr_t dwNewLong);
    intptr_t WINAPI CallWindowProcW(PFN_WndProc lpPrevWndFunc, HWND hWnd, UINT Msg, uintptr_t wParam, intptr_t lParam);
    HMONITOR WINAPI MonitorFromWindow(HWND hwnd, DWORD dwFlags);
    BOOL    WINAPI GetMonitorInfoW(HMONITOR hMonitor, MONITORINFOEXW* lpmi);
    BOOL    WINAPI EnumDisplaySettingsW(LPCWSTR lpszDeviceName, DWORD iModeNum, DEVMODEW* lpDevMode);
    LONG    WINAPI ChangeDisplaySettingsExW(LPCWSTR lpszDeviceName, DEVMODEW* lpDevMode, HWND hwnd, DWORD dwflags, void* lParam);
    BOOL    WINAPI EnumWindows(PFN_EnumWindowsProc lpEnumFunc, intptr_t lParam);
    BOOL    WINAPI IsWindowVisible(HWND hWnd);
    BOOL    WINAPI IsIconic(HWND hWnd);
    DWORD   WINAPI GetWindowThreadProcessId(HWND hWnd, DWORD* lpdwProcessId);
    int     WINAPI GetClassNameW(HWND hWnd, LPWSTR lpClassName, int nMaxCount);
    BOOL    WINAPI SetWindowPos(HWND hWnd, HWND hWndInsertAfter, int X, int Y, int cx, int cy, UINT uFlags);
    HWND    WINAPI GetForegroundWindow();
    WORD    WINAPI RegisterClassExW(const WNDCLASSEXW* lpwcx);
    HWND    WINAPI CreateWindowExW(DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle, int X, int Y, int nWidth, int nHeight, HWND hWndParent, HANDLE hMenu, HMODULE hInstance, void* lpParam);
    BOOL    WINAPI ShowWindow(HWND hWnd, int nCmdShow);
    BOOL    WINAPI UpdateWindow(HWND hWnd);
    BOOL    WINAPI DestroyWindow(HWND hWnd);
    BOOL    WINAPI GetMessageW(WIN32_MSG* lpMsg, HWND hWnd, UINT wMsgFilterMin, UINT wMsgFilterMax);
    BOOL    WINAPI TranslateMessage(const WIN32_MSG* lpMsg);
    intptr_t WINAPI DispatchMessageW(const WIN32_MSG* lpMsg);
    intptr_t WINAPI DefWindowProcW(HWND hWnd, UINT Msg, uintptr_t wParam, intptr_t lParam);
    BOOL    WINAPI PostMessageW(HWND hWnd, UINT Msg, uintptr_t wParam, intptr_t lParam);
    void    WINAPI PostQuitMessage(int nExitCode);
    HWND    WINAPI GetWindow(HWND hWnd, UINT uCmd);
    uintptr_t WINAPI SetTimer(HWND hWnd, uintptr_t nIDEvent, UINT uElapse, void* lpTimerFunc);
    BOOL    WINAPI KillTimer(HWND hWnd, uintptr_t uIDEvent);
    int     __cdecl wsprintfA(LPSTR lpOut, LPCSTR lpFmt, ...);
}

inline LONG AtomicInc(volatile LONG* p) { return __sync_add_and_fetch(p, 1); }
inline LONG AtomicDec(volatile LONG* p) { return __sync_sub_and_fetch(p, 1); }

// The kernel has no C++ standard library. Use acquire/release for flags
// shared between the control, input and audio threads.
class AmeAtomicFlag {
    bool value=false;
public:
    bool load() const { return __atomic_load_n(&value,__ATOMIC_ACQUIRE); }
    void store(bool next) { __atomic_store_n(&value,next,__ATOMIC_RELEASE); }
};

static constexpr DWORD PAGE_EXECUTE_READWRITE = 0x40;
static constexpr DWORD GENERIC_WRITE          = 0x40000000u;
static constexpr DWORD FILE_SHARE_READ        = 0x00000001u;
static constexpr DWORD FILE_SHARE_WRITE       = 0x00000002u;
static constexpr DWORD CREATE_ALWAYS          = 2;
static constexpr DWORD FILE_ATTRIBUTE_NORMAL  = 0x80;
static constexpr DWORD HEAP_ZERO_MEMORY       = 0x00000008u;
static constexpr DWORD MONITOR_DEFAULTTONEAREST = 2;
static constexpr int   GWL_STYLE              = -16;
static constexpr int   GWL_EXSTYLE            = -20;
static constexpr int   GWLP_WNDPROC           = -4;
static constexpr DWORD WS_EX_TOPMOST          = 0x00000008u;
static constexpr DWORD WS_EX_NOACTIVATE       = 0x08000000u;
static constexpr DWORD HIGH_PRIORITY_CLASS    = 0x00000080u;
static constexpr DWORD PROCESS_QUERY_LIMITED_INFORMATION = 0x1000u;
static constexpr DWORD CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002u;
static constexpr DWORD TIMER_ALL_ACCESS       = 0x001F0003u;
static constexpr UINT  SWP_NOSIZE             = 0x0001u;
static constexpr UINT  SWP_NOMOVE             = 0x0002u;
static constexpr UINT  SWP_NOACTIVATE         = 0x0010u;
static constexpr UINT  GW_HWNDPREV            = 3u;
static constexpr DWORD DWMWA_CLOAKED          = 14u;
struct MINMAXINFO {
    POINT ptReserved;
    POINT ptMaxSize;
    POINT ptMaxPosition;
    POINT ptMinTrackSize;
    POINT ptMaxTrackSize;
};

static constexpr UINT  WM_DESTROY             = 0x0002u;
static constexpr UINT  WM_SIZE                = 0x0005u;
static constexpr UINT  WM_ACTIVATE            = 0x0006u;
static constexpr UINT  WM_SETFOCUS            = 0x0007u;
static constexpr UINT  WM_CLOSE               = 0x0010u;
static constexpr UINT  WM_GETMINMAXINFO       = 0x0024u;
static constexpr UINT  WM_WINDOWPOSCHANGING   = 0x0046u;
static constexpr UINT  WM_WINDOWPOSCHANGED    = 0x0047u;
static constexpr UINT  WM_DISPLAYCHANGE       = 0x007Eu;
static constexpr UINT  WM_KEYDOWN             = 0x0100u;
static constexpr UINT  WM_KEYUP               = 0x0101u;
static constexpr UINT  WM_CHAR                = 0x0102u;
static constexpr UINT  WM_TIMER               = 0x0113u;
static constexpr UINT  WM_POINTERUPDATE       = 0x0245u;
static constexpr UINT  WM_POINTERDOWN         = 0x0246u;
static constexpr UINT  WM_POINTERUP           = 0x0247u;
static constexpr UINT  WM_POINTERLEAVE        = 0x024Au;
static constexpr UINT  WM_POINTERCAPTURECHANGED = 0x024Cu;
static constexpr UINT  WM_DPICHANGED          = 0x02E0u;
static constexpr UINT  WM_APP_PORTAL_QUIT     = 0x8001u;
static constexpr UINT  WM_APP_PORTAL_RAISE    = 0x8002u;

// Extended Win32 / PE64 / NTDLL / HID / Serial / SHM imports for AmeLauncher Zero-Footprint Kernel
struct OVERLAPPED {
    ULONG_PTR Internal;
    ULONG_PTR InternalHigh;
    DWORD     Offset;
    DWORD     OffsetHigh;
    HANDLE    hEvent;
};

struct DCB {
    DWORD DCBlength;
    DWORD BaudRate;
    DWORD Flags;
    WORD  wReserved;
    WORD  XonLim;
    WORD  XoffLim;
    BYTE  ByteSize;
    BYTE  Parity;
    BYTE  StopBits;
    char  XonChar;
    char  XoffChar;
    char  ErrorChar;
    char  EofChar;
    char  EvtChar;
    WORD  wReserved1;
};

struct COMMTIMEOUTS {
    DWORD ReadIntervalTimeout;
    DWORD ReadTotalTimeoutMultiplier;
    DWORD ReadTotalTimeoutConstant;
    DWORD WriteTotalTimeoutMultiplier;
    DWORD WriteTotalTimeoutConstant;
};

struct FILETIME {
    DWORD dwLowDateTime;
    DWORD dwHighDateTime;
};

struct WIN32_FIND_DATAW {
    DWORD    dwFileAttributes;
    FILETIME ftCreationTime;
    FILETIME ftLastAccessTime;
    FILETIME ftLastWriteTime;
    DWORD    nFileSizeHigh;
    DWORD    nFileSizeLow;
    DWORD    dwReserved0;
    DWORD    dwReserved1;
    wchar_t  cFileName[260];
    wchar_t  cAlternateFileName[14];
};

extern "C" {
    HMODULE WINAPI GetModuleHandleW(LPCWSTR lpModuleName);
    DWORD   WINAPI GetEnvironmentVariableW(LPCWSTR lpName, LPWSTR lpBuffer, DWORD nSize);
    int     WINAPI WideCharToMultiByte(UINT CodePage, DWORD dwFlags, LPCWSTR lpWideCharStr, int cchWideChar, LPSTR lpMultiByteStr, int cbMultiByte, LPCSTR lpDefaultChar, BOOL* lpUsedDefaultChar);
    int     WINAPI MultiByteToWideChar(UINT CodePage, DWORD dwFlags, LPCSTR lpMultiByteStr, int cbMultiByte, LPWSTR lpWideCharStr, int cchWideChar);
    DWORD   WINAPI GetFileAttributesW(LPCWSTR lpFileName);
    BOOL    WINAPI CreateDirectoryW(LPCWSTR lpPathName, void* lpSecurityAttributes);
    BOOL    WINAPI MoveFileExW(LPCWSTR lpExistingFileName, LPCWSTR lpNewFileName, DWORD dwFlags);
    BOOL    WINAPI DeleteFileW(LPCWSTR lpFileName);
    HANDLE  WINAPI FindFirstFileW(LPCWSTR lpFileName, WIN32_FIND_DATAW* lpFindFileData);
    BOOL    WINAPI FindNextFileW(HANDLE hFindFile, WIN32_FIND_DATAW* lpFindFileData);
    BOOL    WINAPI FindClose(HANDLE hFindFile);
    void    WINAPI GetSystemTimeAsFileTime(FILETIME* lpSystemTimeAsFileTime);
    BOOL    WINAPI GetFileSizeEx(HANDLE hFile, LARGE_INTEGER* lpFileSize);
    BOOL    WINAPI ReadFile(HANDLE hFile, void* lpBuffer, DWORD nNumberOfBytesToRead, DWORD* lpNumberOfBytesRead, OVERLAPPED* lpOverlapped);
    BOOL    WINAPI GetOverlappedResult(HANDLE hFile, OVERLAPPED* lpOverlapped, DWORD* lpNumberOfBytesTransferred, BOOL bWait);
    BOOL    WINAPI CancelIoEx(HANDLE hFile, OVERLAPPED* lpOverlapped);
    BOOL    WINAPI ResetEvent(HANDLE hEvent);
    HANDLE  WINAPI CreateFileMappingW(HANDLE hFile, void* lpAttributes, DWORD flProtect, DWORD dwMaximumSizeHigh, DWORD dwMaximumSizeLow, LPCWSTR lpName);
    void*   WINAPI MapViewOfFile(HANDLE hFileMappingObject, DWORD dwDesiredAccess, DWORD dwFileOffsetHigh, DWORD dwFileOffsetLow, SIZE_T dwNumberOfBytesToMap);
    BOOL    WINAPI UnmapViewOfFile(const void* lpBaseAddress);
    BOOL    WINAPI GetCommState(HANDLE hFile, DCB* lpDCB);
    BOOL    WINAPI SetCommState(HANDLE hFile, DCB* lpDCB);
    BOOL    WINAPI SetCommTimeouts(HANDLE hFile, COMMTIMEOUTS* lpCommTimeouts);
    BOOL    WINAPI PurgeComm(HANDLE hFile, DWORD dwFlags);
    short   WINAPI GetAsyncKeyState(int vKey);
}

static constexpr DWORD MOVEFILE_REPLACE_EXISTING_VAL = 0x00000001u;
static constexpr DWORD FILE_ATTRIBUTE_DIRECTORY_VAL  = 0x00000010u;

static constexpr DWORD GENERIC_READ            = 0x80000000u;
static constexpr DWORD OPEN_EXISTING           = 3u;
static constexpr DWORD FILE_FLAG_OVERLAPPED    = 0x40000000u;
static constexpr DWORD PAGE_READWRITE          = 0x04u;
static constexpr DWORD FILE_MAP_ALL_ACCESS     = 0x000F001Fu;
static constexpr DWORD ERROR_IO_PENDING_VAL    = 997u;
static constexpr DWORD WAIT_OBJECT_0_VAL       = 0u;
static constexpr DWORD PURGE_RXCLEAR_TXCLEAR   = 0x000Cu;

static constexpr UINT  CP_UTF8_VAL             = 65001u;
static constexpr DWORD INVALID_FILE_ATTRS      = 0xFFFFFFFFu;
static constexpr DWORD IMAGE_DOS_SIGNATURE_VAL = 0x5A4Du;
static constexpr DWORD IMAGE_NT_SIGNATURE_VAL  = 0x00004550u;

struct AME_UNICODE_STRING {
    WORD   Length;
    WORD   MaximumLength;
    LPWSTR Buffer;
};

struct AME_LDR_DLL_LOADED_NOTIFICATION_DATA {
    DWORD                     Flags;
    const AME_UNICODE_STRING* FullDllName;
    const AME_UNICODE_STRING* BaseDllName;
    void*                     DllBase;
    DWORD                     SizeOfImage;
};

typedef void (WINAPI* PFN_LdrDllNotification)(DWORD NotificationReason, const void* NotificationData, void* Context);
typedef LONG (WINAPI* PFN_LdrRegisterDllNotification)(DWORD Flags, PFN_LdrDllNotification NotificationFunction, void* Context, void** Cookie);
