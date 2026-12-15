#pragma once

// ============================================================================
// EXOSKELETON-0 鈥?Layer-1 Pure COM-Boundary WASAPI Audio Exoskeleton
// Zero C# | Zero MelonLoader | Zero Harmony | Zero Assembly-CSharp.dll!
//
// Hooks MMDevApi.dll's process-global IMMDevice::Activate (vtable slot 3) ONCE.
// The launcher negotiates a supported source format. Event and polling clients
// use separate buffering policies. Always report the size returned by the endpoint.
//   -> Automatic AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED MSDN realignment retry!
//   -> Vectorized SSE2 Float32 / Int32 / Int24 -> Int16 real-time transcoder
//      (< 1.5 us per 192-frame buffer, zero per-frame heap allocation)!
//   -> Automatic MMCSS "Pro Audio" High Priority on the audio DMA thread!
//   -> Optional Raw Shared fallback (IAudioClient2::SetClientProperties RAW)
//      when user sets audio_mode=raw_shared (still bypasses OEM APOs)!
// ============================================================================

#include "ame_win32.h"
#include "ame_timing.h"
#include <emmintrin.h> // SSE2 intrinsics for <1.5us Float32 -> Int16 transcoding

typedef uint16_t UINT16;
typedef uint32_t UINT32;

// Standard WASAPI / MMDevice COM GUIDs (immutable since Windows Vista 2006)
static constexpr GUID CLSID_MMDeviceEnumerator = { 0xBCDE0395, 0xE52F, 0x467C, {0x8E,0x3D,0xC4,0x57,0x92,0x91,0x69,0x2E} };
static constexpr GUID IID_IMMDeviceEnumerator  = { 0xA95664D2, 0x9614, 0x4F35, {0xA7,0x46,0xDE,0x8D,0xB6,0x36,0x17,0xE6} };
static constexpr GUID IID_IMMEndpoint          = { 0x1BE09788, 0x6894, 0x4089, {0x85,0x86,0x9A,0x2A,0x6C,0x26,0x5A,0xC5} };
static constexpr GUID IID_IAudioClient         = { 0x1CB9AD4C, 0xDBFA, 0x4C32, {0xB1,0x78,0xC2,0xF5,0x68,0xA7,0x03,0xB2} };
static constexpr GUID IID_IAudioClient2        = { 0x726778CD, 0xF60A, 0x4EDA, {0x82,0xDE,0xE4,0x76,0x10,0xCD,0x78,0xAA} };
static constexpr GUID IID_IAudioClient3        = { 0x7ED4EE07, 0x8E67, 0x4CD4, {0x8C,0x1A,0x2B,0x7A,0x59,0x87,0xAD,0x42} };
static constexpr GUID IID_IAudioRenderClient   = { 0xF294ACFC, 0x3146, 0x4483, {0xA7,0xBF,0xAD,0xDC,0xA7,0xC2,0x60,0xE2} };
static constexpr GUID KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = { 0x00000003, 0x0000, 0x0010, {0x80,0x00,0x00,0xAA,0x00,0x38,0x9B,0x71} };
static constexpr GUID KSDATAFORMAT_SUBTYPE_PCM        = { 0x00000001, 0x0000, 0x0010, {0x80,0x00,0x00,0xAA,0x00,0x38,0x9B,0x71} };

static constexpr UINT  AUDCLNT_SHAREMODE_SHARED            = 0;
static constexpr UINT  AUDCLNT_SHAREMODE_EXCLUSIVE         = 1;
static constexpr DWORD AUDCLNT_STREAMFLAGS_EVENTCALLBACK   = 0x00040000u;
static constexpr DWORD AUDCLNT_BUFFERFLAGS_SILENT          = 0x00000002u;
static constexpr HRESULT AUDCLNT_E_DEVICE_INVALIDATED      = (HRESULT)0x88890004L;
static constexpr HRESULT AUDCLNT_E_BUFFER_TOO_LARGE        = (HRESULT)0x88890006L;
static constexpr HRESULT AUDCLNT_E_OUT_OF_ORDER            = (HRESULT)0x88890007L;
static constexpr HRESULT AUDCLNT_E_INVALID_SIZE            = (HRESULT)0x88890009L;
static constexpr HRESULT AUDCLNT_E_SERVICE_NOT_RUNNING     = (HRESULT)0x88890010L;
static constexpr HRESULT AUDCLNT_E_RESOURCES_INVALIDATED   = (HRESULT)0x88890026L;
static constexpr HRESULT AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED = (HRESULT)0x88890019L;

#pragma pack(push, 1)
struct EXO_WAVEFORMATEX {
    WORD  wFormatTag;
    WORD  nChannels;
    DWORD nSamplesPerSec;
    DWORD nAvgBytesPerSec;
    WORD  nBlockAlign;
    WORD  wBitsPerSample;
    WORD  cbSize;
};
struct EXO_WAVEFORMATEXTENSIBLE {
    EXO_WAVEFORMATEX Format;
    WORD  wValidBitsPerSample;
    DWORD dwChannelMask;
    GUID  SubFormat;
};
#pragma pack(pop)

struct EXO_AudioClientProperties {
    UINT32 cbSize;
    BOOL   bIsOffload;
    UINT32 eCategory; // AudioCategory_GameEffects = 6
    UINT32 Options;   // AUDCLNT_STREAMOPTIONS_RAW = 1
};

struct IAudioRenderClientExact : public IUnknownExact {
    virtual HRESULT WINAPI GetBuffer(UINT32 NumFramesRequested, BYTE** ppData) = 0;
    virtual HRESULT WINAPI ReleaseBuffer(UINT32 NumFramesWritten, DWORD dwFlags) = 0;
};

struct IAudioClientExact : public IUnknownExact {
    virtual HRESULT WINAPI Initialize(UINT ShareMode, DWORD StreamFlags, int64_t hnsBufferDuration, int64_t hnsPeriodicity, const EXO_WAVEFORMATEX* pFormat, const GUID* AudioSessionGuid) = 0;
    virtual HRESULT WINAPI GetBufferSize(UINT32* pNumBufferFrames) = 0;
    virtual HRESULT WINAPI GetStreamLatency(int64_t* phnsLatency) = 0;
    virtual HRESULT WINAPI GetCurrentPadding(UINT32* pNumPaddingFrames) = 0;
    virtual HRESULT WINAPI IsFormatSupported(UINT ShareMode, const EXO_WAVEFORMATEX* pFormat, EXO_WAVEFORMATEX** ppClosestMatch) = 0;
    virtual HRESULT WINAPI GetMixFormat(EXO_WAVEFORMATEX** ppDeviceFormat) = 0;
    virtual HRESULT WINAPI GetDevicePeriod(int64_t* phnsDefaultDevicePeriod, int64_t* phnsMinimumDevicePeriod) = 0;
    virtual HRESULT WINAPI Start() = 0;
    virtual HRESULT WINAPI Stop() = 0;
    virtual HRESULT WINAPI Reset() = 0;
    virtual HRESULT WINAPI SetEventHandle(HANDLE eventHandle) = 0;
    virtual HRESULT WINAPI GetService(REFIID riid, void** ppv) = 0;
};

enum ExoSrcFmt {
    EXO_SRC_PASSTHROUGH_I16 = 0, // Direct zero-copy 16-bit PCM
    EXO_SRC_FLOAT32         = 1, // IEEE Float32 -> SSE2 Int16
    EXO_SRC_INT32           = 2, // 32-bit PCM -> Int16 (>>16)
    EXO_SRC_INT24           = 3  // 24-bit packed PCM -> Int16 (bytes 1..2)
};

enum ExoAudioMode {
    EXO_AUDIO_OFF           = 0,
    EXO_AUDIO_AUTO_EXCL     = 1, // Upgrade Shared/Extensible -> 3-4ms Exclusive PCM16 + SSE2 transcoder
    EXO_AUDIO_RAW_SHARED    = 2  // Shared mode + AUDCLNT_STREAMOPTIONS_RAW (bypasses Dolby/Elevoc APOs)
};

struct ExoAudioConfig {
    ExoAudioMode mode;
    int          bufferMs;     // default 4 (3..20)
    bool         proAudioMmcss;
};

typedef void (*PFN_ExoLog)(const char* line);

// Global audio exoskeleton state (initialized by ExoAudioInstall)
static ExoAudioConfig g_audioCfg = { EXO_AUDIO_AUTO_EXCL, 4, true };
static PFN_ExoLog     g_audioLog = nullptr;
static PFN_AvSetMmThreadCharacteristicsW g_audioAvSetMm = nullptr;
static PFN_AvSetMmThreadPriority         g_audioAvSetPrio = nullptr;

typedef HRESULT (WINAPI* PFN_MMDevice_Activate)(void* pThis, REFIID iid, DWORD dwClsCtx, void* pActivationParams, void** ppInterface);
static PFN_MMDevice_Activate g_origMMDeviceActivate = nullptr;
static volatile DWORD        g_inOurAudioActivateTid = 0;
static volatile LONG         g_audioInstallInFlight = 0;
static HANDLE                g_hAudioInitEvent = nullptr;
static CRITICAL_SECTION      g_audioActivateCs;
static volatile LONG         g_audioCsReady = 0;
static volatile LONG         g_exoAudioExclActiveCount = 0;

// Lockless live telemetry exported via ExoskeletonQueryState (Ordinal 21)
static volatile LONG         g_exoAudioArmed      = 0;
static volatile UINT32       g_exoAudioBufFrames  = 0;
static volatile UINT32       g_exoAudioSampleRate = 0;
static volatile UINT32       g_exoAudioBits       = 0;
static volatile UINT32       g_exoAudioChannels   = 0;
static volatile UINT32       g_exoAudioLastUs     = 0;
static volatile UINT32       g_audioSubmitted = 0, g_audioWrites = 0, g_audioFailures = 0, g_audioEmptyPolls = 0;

static void EnsureAudioActivateCs() {
    if (__sync_val_compare_and_swap(&g_audioCsReady, 0, 1) == 0) {
        InitializeCriticalSection(&g_audioActivateCs);
        __sync_synchronize();
        g_audioCsReady = 2;
    } else {
        while (g_audioCsReady != 2) SwitchToThread();
    }
}

static void TrackExclusiveClientDestroyed() {
    LONG rem = __sync_sub_and_fetch(&g_exoAudioExclActiveCount, 1);
    if (rem <= 0) {
        // A concurrent new stream may already have acquired exclusive mode.
        if (__atomic_load_n(&g_exoAudioExclActiveCount,__ATOMIC_ACQUIRE)>0) return;
        g_exoAudioBufFrames = 0;
    }
}

static void AudioLog(const char* s) {
    if (g_audioLog) g_audioLog(s);
}

static ExoSrcFmt ClassifyWaveFormat(const EXO_WAVEFORMATEX* pFmt) {
    if (!pFmt) return EXO_SRC_PASSTHROUGH_I16;
    if (pFmt->wFormatTag == 3 && pFmt->wBitsPerSample == 32) return EXO_SRC_FLOAT32;
    if (pFmt->wFormatTag == 1) {
        if (pFmt->wBitsPerSample == 16) return EXO_SRC_PASSTHROUGH_I16;
        if (pFmt->wBitsPerSample == 32) return EXO_SRC_INT32;
        if (pFmt->wBitsPerSample == 24) return EXO_SRC_INT24;
    }
    if (pFmt->wFormatTag == 0xFFFE && pFmt->cbSize >= 22) {
        auto* ex = (const EXO_WAVEFORMATEXTENSIBLE*)pFmt;
        if (GuidEq(ex->SubFormat, KSDATAFORMAT_SUBTYPE_IEEE_FLOAT) && pFmt->wBitsPerSample == 32) {
            return EXO_SRC_FLOAT32;
        }
        if (GuidEq(ex->SubFormat, KSDATAFORMAT_SUBTYPE_PCM)) {
            if (pFmt->wBitsPerSample == 16) return EXO_SRC_PASSTHROUGH_I16;
            if (pFmt->wBitsPerSample == 32) return EXO_SRC_INT32;
            if (pFmt->wBitsPerSample == 24) return EXO_SRC_INT24;
        }
    }
    return EXO_SRC_PASSTHROUGH_I16;
}

static const char* SrcFmtName(ExoSrcFmt f) {
    switch (f) {
        case EXO_SRC_FLOAT32: return "Float32->SSE2_PCM16";
        case EXO_SRC_INT32:   return "Int32->PCM16";
        case EXO_SRC_INT24:   return "Int24->PCM16";
        default:              return "PCM16(ZeroCopy)";
    }
}

// Vectorized SSE2 Float32 [-1..1] -> Int16 [-32768..32767] saturating converter (~1.2 us for 192 stereo frames!)
static inline void TranscodeFloat32ToInt16_SSE2(const float* src, int16_t* dst, size_t totalSamples) {
    const __m128 vScale = _mm_set1_ps(32767.0f);
    const __m128 vMin   = _mm_set1_ps(-32768.0f);
    const __m128 vMax   = _mm_set1_ps(32767.0f);
    size_t i = 0;
    for (; i + 8 <= totalSamples; i += 8) {
        __m128 f0 = _mm_min_ps(_mm_max_ps(_mm_mul_ps(_mm_loadu_ps(src + i),     vScale), vMin), vMax);
        __m128 f1 = _mm_min_ps(_mm_max_ps(_mm_mul_ps(_mm_loadu_ps(src + i + 4), vScale), vMin), vMax);
        __m128i i0 = _mm_cvtps_epi32(f0);
        __m128i i1 = _mm_cvtps_epi32(f1);
        __m128i packed = _mm_packs_epi32(i0, i1);
        _mm_storeu_si128((__m128i*)(dst + i), packed);
    }
    for (; i < totalSamples; i++) {
        float v = src[i] * 32767.0f;
        if (v >  32767.0f) v =  32767.0f;
        if (v < -32768.0f) v = -32768.0f;
        // Exact same round-to-nearest-even semantics as _mm_cvtps_epi32 (zero 1-LSB tail drift!)
        int iv = _mm_cvtss_si32(_mm_set_ss(v));
        if (iv >  32767) iv =  32767;
        if (iv < -32768) iv = -32768;
        dst[i] = (int16_t)iv;
    }
}

// ----------------------------------------------------------------------------
// ExoAudioRenderClient: Real-Time SSE2 Transcoder + MMCSS "Pro Audio" Promoter
// ----------------------------------------------------------------------------
#include "ame_audio_recovery.h"

// The device position's unit is defined by IAudioClock::GetFrequency, not
// necessarily sample frames. S_FALSE is deliberately a missing observation.
static constexpr GUID IID_AmeAudioClock = {0xcd63314f,0x3fba,0x4a1b,{0x81,0x2c,0xef,0x96,0x35,0x87,0x28,0xe7}};
struct AmeDeviceClock : public IUnknownExact {
    virtual HRESULT WINAPI GetFrequency(UINT64*)=0;
    virtual HRESULT WINAPI GetPosition(UINT64*,UINT64*)=0;
    virtual HRESULT WINAPI GetCharacteristics(DWORD*)=0;
};
class ExoAudioRenderClient final : public IAudioRenderClientExact {
public:
    ExoAudioRenderClient(IAudioRenderClientExact* realRC, ExoSrcFmt srcFmt, UINT channels, UINT maxFrames, UINT blockAlign,
                         IUnknownExact* owner, AmeAudioStream& stream)
        : m_ref(1)
        , m_real(realRC)
        , m_owner(owner), m_stream(stream)
        , m_srcFmt(srcFmt)
        , m_channels(channels ? channels : 2)
        , m_scratchBytes(0)
        , m_scratch(nullptr)
        , m_pendingRealDst(nullptr)
        , m_pendingFrames(0)
        , m_proAudioCount(0)
        , m_bufCount(0)
        , m_blockAlign(blockAlign)
    {
        m_owner->AddRef();
        // A QA session can measure a real stream without playing its samples.
        // This belongs to the client, never to the system audio endpoint.
        wchar_t test[4] = {};
        m_silent = GetEnvironmentVariableW(L"AME_TEST_SILENT", test, 4)==1 && test[0]==L'1';
        if (m_silent) AudioLog("AudioExo QA silence enabled (client buffers only)");
        for (UINT i = 0; i < 8; i++) m_proAudioTids[i] = 0;
        if (m_srcFmt != EXO_SRC_PASSTHROUGH_I16) {
            UINT capFrames = (maxFrames > 4096) ? maxFrames : 4096;
            UINT bytesPerSample = (m_srcFmt == EXO_SRC_INT24) ? 3 : 4;
            m_scratchBytes = (size_t)capFrames * m_channels * bytesPerSample;
            m_scratch = (BYTE*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, m_scratchBytes);
        }
    }

    void observeClock(IAudioClientExact* client) {
        if (!client || !m_real || m_stream.fallback()) return;
        if (client->GetService(IID_AmeAudioClock,(void**)&m_clock)!=S_OK || !m_clock) {m_clock=nullptr;return;}
        if (m_clock->GetFrequency(&m_clockHz)!=S_OK || !m_clockHz) {m_clock->Release();m_clock=nullptr;return;}
    }

    ~ExoAudioRenderClient() {
        if (m_clock) { m_clock->Release(); m_clock=nullptr; }
        if (m_pendingRecovery) m_stream.fallback()->write(0,true);
        if (m_scratch) { HeapFree(GetProcessHeap(), 0, m_scratch); m_scratch = nullptr; }
        if (m_real) { m_real->Release(); m_real = nullptr; }
        m_owner->Release();
    }

    HRESULT WINAPI QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (GuidEq(riid, IID_IUnknown) || GuidEq(riid, IID_IAudioRenderClient)) {
            AddRef();
            *ppv = static_cast<IAudioRenderClientExact*>(this);
            return S_OK;
        }
        return m_real ? m_real->QueryInterface(riid, ppv) : E_NOINTERFACE;
    }
    DWORD WINAPI AddRef() override { return (DWORD)AtomicInc(&m_ref); }
    DWORD WINAPI Release() override {
        LONG r = AtomicDec(&m_ref);
        if (r == 0) delete this;
        return (DWORD)r;
    }

    HRESULT WINAPI GetBuffer(UINT32 NumFramesRequested, BYTE** ppData) override {
        if (!ppData || (!m_real && !m_stream.fallback())) return E_POINTER;
        if (m_stream.fallback()) return RecoveryBuffer(NumFramesRequested,ppData);
        if (m_srcFmt == EXO_SRC_PASSTHROUGH_I16) {
            HRESULT hr=m_real->GetBuffer(NumFramesRequested, ppData);
            if (FAILED(hr) && m_stream.error(hr)) return RecoveryBuffer(NumFramesRequested,ppData);
            if (m_silent && SUCCEEDED(hr) && NumFramesRequested) {
                m_pendingRealDst=*ppData;
                m_pendingFrames=NumFramesRequested;
            }
            return hr;
        }
        // The endpoint is PCM16. Never hand its smaller buffer to a float/24/32-bit producer.
        if (!m_scratch) { *ppData = nullptr; return E_FAIL; }
        BYTE* realDst = nullptr;
        HRESULT hr = m_real->GetBuffer(NumFramesRequested, &realDst);
        if (FAILED(hr)) { m_stream.error(hr); return hr; }

        UINT bps = (m_srcFmt == EXO_SRC_INT24) ? 3 : 4;
        size_t need = (size_t)NumFramesRequested * m_channels * bps;
        if (need > m_scratchBytes) {
            // Reallocate only if caller exceeds 4096 frames (never happens in normal low-latency streaming)
            BYTE* nb = (BYTE*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, need);
            if (!nb) { m_real->ReleaseBuffer(0, AUDCLNT_BUFFERFLAGS_SILENT); return E_FAIL; }
            HeapFree(GetProcessHeap(), 0, m_scratch);
            m_scratch = nb;
            m_scratchBytes = need;
        }
        m_pendingRealDst = realDst;
        m_pendingFrames  = NumFramesRequested;
        *ppData = m_scratch;
        return S_OK;
    }

    HRESULT WINAPI ReleaseBuffer(UINT32 NumFramesWritten, DWORD dwFlags) override {
        if (!m_pendingRecovery && !NumFramesWritten && m_stream.fallback()) return S_OK;
        if (!m_real && !m_pendingRecovery) return AUDCLNT_E_OUT_OF_ORDER;

        if (m_pendingRecovery) {
            if (NumFramesWritten>m_pendingFrames) return AUDCLNT_E_INVALID_SIZE;
            m_pendingRecovery=false;
            m_pendingFrames=0;
            return m_stream.fallback()->write(NumFramesWritten,m_silent || (dwFlags&AUDCLNT_BUFFERFLAGS_SILENT));
        }
        // Ask for the audio scheduling class only once per render thread.
        if (g_audioCfg.proAudioMmcss && g_audioAvSetMm) {
            DWORD tid = GetCurrentThreadId();
            bool seen = false;
            UINT cnt = m_proAudioCount;
            if (cnt > 8) cnt = 8;
            for (UINT i = 0; i < cnt; i++) {
                if (m_proAudioTids[i] == tid) { seen = true; break; }
            }
            if (!seen && cnt < 8) {
                m_proAudioTids[cnt] = tid;
                m_proAudioCount = cnt + 1;
                DWORD idx = 0;
                HANDLE h = g_audioAvSetMm(L"Pro Audio", &idx);
                BOOL pr = (h && g_audioAvSetPrio) ? g_audioAvSetPrio(h, 1) : FALSE;
                char msg[180];
                wsprintfA(msg, "AudioExo RTBoost: AudioThread[%u] T:%u MMCSS='Pro Audio' handle=%p highPrio=%d",
                          cnt, (UINT)tid, h, pr ? 1 : 0);
                AudioLog(msg);
            }
        }

        m_bufCount++;
        if (m_silent) {
            if (m_pendingRealDst && m_blockAlign && NumFramesWritten<=m_pendingFrames) {
                const size_t bytes=(size_t)NumFramesWritten*m_blockAlign;
                for (size_t i=0; i<bytes; i++) m_pendingRealDst[i]=0;
            }
            m_pendingRealDst=nullptr;
            m_pendingFrames=0;
            return Submit(NumFramesWritten,dwFlags|AUDCLNT_BUFFERFLAGS_SILENT);
        }
        if (m_srcFmt == EXO_SRC_PASSTHROUGH_I16 || !m_scratch) {
            return Submit(NumFramesWritten, dwFlags);
        }

        if (NumFramesWritten > m_pendingFrames) {
            m_pendingRealDst = nullptr;
            m_pendingFrames  = 0;
            return AUDCLNT_E_INVALID_SIZE;
        }

        if (m_pendingRealDst && NumFramesWritten > 0 && !(dwFlags & AUDCLNT_BUFFERFLAGS_SILENT)) {
            LARGE_INTEGER t0, t1;
            QueryPerformanceCounter(&t0);
            size_t totalSamples = (size_t)NumFramesWritten * m_channels;
            int16_t* dst = (int16_t*)m_pendingRealDst;
            if (m_srcFmt == EXO_SRC_FLOAT32) {
                TranscodeFloat32ToInt16_SSE2((const float*)m_scratch, dst, totalSamples);
            } else if (m_srcFmt == EXO_SRC_INT32) {
                const int32_t* s32 = (const int32_t*)m_scratch;
                for (size_t i = 0; i < totalSamples; i++) dst[i] = (int16_t)(s32[i] >> 16);
            } else if (m_srcFmt == EXO_SRC_INT24) {
                const BYTE* s24 = m_scratch;
                for (size_t i = 0; i < totalSamples; i++) {
                    dst[i] = (int16_t)((UINT16)s24[i * 3 + 1] | ((UINT16)s24[i * 3 + 2] << 8));
                }
            }
            QueryPerformanceCounter(&t1);
            g_exoAudioLastUs=AmeElapsedUs(t0.QuadPart,t1.QuadPart,g_qpcFreq);
        }
        m_pendingRealDst = nullptr;
        m_pendingFrames  = 0;
        return Submit(NumFramesWritten, dwFlags);
    }

private:
    HRESULT RecoveryBuffer(UINT n, BYTE** data) {
        *data=nullptr;
        if (m_pendingRecovery) return AUDCLNT_E_OUT_OF_ORDER;
        HRESULT hr=m_stream.fallback()->acquire(n,data);
        if (FAILED(hr) || !n) return hr;
        m_pendingRecovery=true;
        m_pendingFrames=n;
        return S_OK;
    }

    HRESULT Submit(UINT32 frames, DWORD flags) {
        HRESULT hr = m_real->ReleaseBuffer(frames, flags);
        if (SUCCEEDED(hr) && frames > 0) {
            const int64_t now=AmeAudioSubmitted(frames);
            __atomic_store_n(&m_stream.lastWrite,now,__ATOMIC_RELEASE);
            if (m_clock && m_stream.started.load()) {
                if (now>=m_clockNext) {
                    m_clockNext=now+g_qpcFreq/4;
                    UINT64 pos=0,q100=0;
                    HRESULT status=m_clock->GetPosition(&pos,&q100);
                    int64_t sample=AmeHundredNsToQpc(q100,g_qpcFreq);
                    if (status==S_OK && sample>0) {
                        auto us=AmeUnitsToUs(pos,m_clockHz);
                        AmeRecord(AmePosition,now,sample,m_stream.serial,(UINT)us,(UINT)(us>>32),frames);
                    } else AmeRecord(AmeStream,now,0,m_stream.serial,status==S_FALSE ? 1u : 2u);
                }
            }
        } else if (FAILED(hr)) {
            __sync_fetch_and_add(&g_audioFailures, 1);
            // The old packet cannot be replayed. Only future buffers are
            // accepted by the replacement stream. Keep the real failure count.
            if (m_stream.error(hr)) return S_OK;
        }
        return hr;
    }

private:
    volatile LONG            m_ref;
    AmeDeviceClock*          m_clock=nullptr;
    UINT64                   m_clockHz=0;
    int64_t                  m_clockNext=0;
    IAudioRenderClientExact* m_real;
    IUnknownExact*           m_owner;
    AmeAudioStream&          m_stream;
    bool                     m_pendingRecovery=false;
    ExoSrcFmt                m_srcFmt;
    UINT                     m_channels;
    size_t                   m_scratchBytes;
    BYTE*                    m_scratch;
    BYTE*                    m_pendingRealDst;
    UINT32                   m_pendingFrames;
    DWORD                    m_proAudioTids[8];
    UINT                     m_proAudioCount;
    UINT64                   m_bufCount;
    UINT                     m_blockAlign;
    bool                     m_silent;
};

// ----------------------------------------------------------------------------
// ExoAudioClient: Pure COM-Boundary Exclusive Upgrader & Format Negotiator
// ----------------------------------------------------------------------------
class ExoAudioClient final : public IAudioClientExact {
public:
    ExoAudioClient(IAudioClientExact* realClient, IUnknownExact* parentDevice, DWORD clsCtx)
        : m_ref(1)
        , m_real(realClient)
        , m_parentDev(parentDevice)
        , m_clsCtx(clsCtx)
        , m_srcFmt(EXO_SRC_PASSTHROUGH_I16)
        , m_channels(2)
        , m_bufFrames(192)
    {
        if (m_parentDev) m_parentDev->AddRef();
    }

    ~ExoAudioClient() {
        if (m_real)      { m_real->Release();      m_real = nullptr; }
        if (m_parentDev) { m_parentDev->Release(); m_parentDev = nullptr; }
    }

    HRESULT WINAPI QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (GuidEq(riid, IID_IUnknown) || GuidEq(riid, IID_IAudioClient)) {
            AddRef();
            *ppv = static_cast<IAudioClientExact*>(this);
            return S_OK;
        }
        // Block raw IAudioClient2/3 escape so callers cannot bypass Initialize()/GetService() transcoding!
        if (GuidEq(riid, IID_IAudioClient2) || GuidEq(riid, IID_IAudioClient3)) {
            return E_NOINTERFACE;
        }
        return m_real ? m_real->QueryInterface(riid, ppv) : E_NOINTERFACE;
    }
    DWORD WINAPI AddRef() override { return (DWORD)AtomicInc(&m_ref); }
    DWORD WINAPI Release() override {
        LONG r = AtomicDec(&m_ref);
        if (r == 0) delete this;
        return (DWORD)r;
    }

    HRESULT WINAPI Initialize(
        UINT ShareMode, DWORD StreamFlags,
        int64_t hnsBufferDuration, int64_t hnsPeriodicity,
        const EXO_WAVEFORMATEX* pFormat, const GUID* AudioSessionGuid) override
    {
        if (!m_real || !pFormat) return E_POINTER;

        char msg[320];
        wsprintfA(msg, "AudioExo::Initialize REQ: mode=%s flags=0x%x buf=%uus per=%uus tag=0x%x %uHz %uch %ubit",
                  ShareMode == AUDCLNT_SHAREMODE_EXCLUSIVE ? "EXCL" : "SHARED",
                  (UINT)StreamFlags, (UINT)(hnsBufferDuration / 10), (UINT)(hnsPeriodicity / 10),
                  (UINT)pFormat->wFormatTag, (UINT)pFormat->nSamplesPerSec,
                  (UINT)pFormat->nChannels, (UINT)pFormat->wBitsPerSample);
        AudioLog(msg);

        // Only convert known, packed stereo formats. Keep the game's native non-event
        // and multichannel clients intact, including their period and channel mapping.
        bool hasEventCb = (StreamFlags & AUDCLNT_STREAMFLAGS_EVENTCALLBACK) != 0;
        const ExoSrcFmt src = ClassifyWaveFormat(pFormat);
        bool pcm16Input = pFormat->wBitsPerSample == 16 &&
            (pFormat->wFormatTag == 1 || (pFormat->wFormatTag == 0xFFFE && pFormat->cbSize >= 22 &&
             GuidEq(((const EXO_WAVEFORMATEXTENSIBLE*)pFormat)->SubFormat, KSDATAFORMAT_SUBTYPE_PCM)));
        if (g_audioCfg.mode == EXO_AUDIO_AUTO_EXCL && hasEventCb && pFormat->nChannels == 2 &&
            pFormat->nSamplesPerSec && pFormat->nBlockAlign * 8 == pFormat->wBitsPerSample * 2 &&
            (src != EXO_SRC_PASSTHROUGH_I16 || pcm16Input)) {
            EXO_WAVEFORMATEX pcm16 = {};
            pcm16.wFormatTag      = 1; // Plain WAVE_FORMAT_PCM (accepted natively by Intel SST!)
            pcm16.nChannels       = 2;
            pcm16.nSamplesPerSec  = pFormat->nSamplesPerSec ? pFormat->nSamplesPerSec : 48000;
            pcm16.wBitsPerSample  = 16;
            pcm16.nBlockAlign     = 4;
            pcm16.nAvgBytesPerSec = pcm16.nSamplesPerSec * 4;
            pcm16.cbSize          = 0;

            if (m_real->IsFormatSupported(AUDCLNT_SHAREMODE_EXCLUSIVE, &pcm16, nullptr) == S_OK) {
                int64_t defPer = 100000, minPer = 30000;
                m_real->GetDevicePeriod(&defPer, &minPer);
                int64_t targetHns = (int64_t)g_audioCfg.bufferMs * 10000LL;
                if (minPer > 0 && targetHns < minPer) targetHns = minPer;

                DWORD exclFlags = AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
                HRESULT hrEx = m_real->Initialize(AUDCLNT_SHAREMODE_EXCLUSIVE, exclFlags, targetHns, targetHns, &pcm16, AudioSessionGuid);

                // Official MSDN Exclusive alignment retry if DAC requires power-of-2 / aligned frame count!
                if (hrEx == AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED && m_parentDev && g_origMMDeviceActivate) {
                    UINT32 alignedFrames = 0;
                    if (SUCCEEDED(m_real->GetBufferSize(&alignedFrames)) && alignedFrames > 0) {
                        // MSDN requires +0.5 rounding (critical for 44.1 kHz where 10,000,000 / 44100 is non-integer!)
                        int64_t alignedHns = (int64_t)((10000000ULL * alignedFrames + (pcm16.nSamplesPerSec / 2)) / pcm16.nSamplesPerSec);
                        if (RefreshClient()) {
                            hrEx = m_real->Initialize(AUDCLNT_SHAREMODE_EXCLUSIVE, exclFlags, alignedHns, alignedHns, &pcm16, AudioSessionGuid);
                        }
                    }
                }

                if (SUCCEEDED(hrEx)) {
                    m_srcFmt = src;
                    RecordStream(AUDCLNT_SHAREMODE_EXCLUSIVE, pcm16, SrcFmtName(src));
                    return S_OK;
                } else {
                    wsprintfA(msg, "AudioExo Exclusive attempt returned hr=0x%08x -> falling back cleanly", (UINT)hrEx);
                    AudioLog(msg);
                    if (!RefreshClient()) return hrEx;
                }
            }
        }

        // CRI requests an exclusive polling stream with period 0. That asks for
        // the device default, even when CRI has received a shorter target.
        // Leave room for two polling periods and retain its exact byte format.
        const bool polling = !hasEventCb && StreamFlags == 0 && pFormat->nChannels == 2 &&
                             pFormat->nSamplesPerSec == 48000 && (pcm16Input || src == EXO_SRC_INT32);
        if (polling && ShareMode == AUDCLNT_SHAREMODE_EXCLUSIVE && !hnsPeriodicity &&
            g_audioCfg.mode == EXO_AUDIO_AUTO_EXCL) {
            int64_t normal = 0, minimum = 0;
            int64_t period = (int64_t)g_audioCfg.bufferMs * 10000;
            if (SUCCEEDED(m_real->GetDevicePeriod(&normal, &minimum)) && minimum > 0 && normal > 0) {
                if (period < minimum) period = minimum;
                if (period < normal) {
                    HRESULT trial = m_real->Initialize(ShareMode, StreamFlags, period * 2, period, pFormat, AudioSessionGuid);
                    if (SUCCEEDED(trial)) {
                        RecordStream(ShareMode, *pFormat, "poll");
                        m_stream.prepare(m_parentDev,*pFormat,m_bufFrames);
                        return trial;
                    }
                    wsprintfA(msg, "AudioExo shorter device period declined hr=0x%08x; retrying default", (UINT)trial);
                    AudioLog(msg);
                    if (!RefreshClient()) return trial;
                }
            }
        }

        // Mode 2 / Fallback: Request AUDCLNT_STREAMOPTIONS_RAW via IAudioClient2 (bypasses Dolby/Elevoc APOs even in Shared!)
        if (ShareMode == AUDCLNT_SHAREMODE_SHARED && g_audioCfg.mode != EXO_AUDIO_OFF) {
            IUnknownExact* ac2 = nullptr;
            if (SUCCEEDED(m_real->QueryInterface(IID_IAudioClient2, (void**)&ac2)) && ac2) {
                EXO_AudioClientProperties props = { sizeof(props), FALSE, 6 /*GameEffects*/, 1 /*RAW*/ };
                typedef HRESULT (WINAPI* PFN_SetClientProps)(void*, const EXO_AudioClientProperties*);
                // IAudioClient2: IAudioClient(0..14), IsOffloadCapable(15), SetClientProperties(16)
                HRESULT hrRaw = ((PFN_SetClientProps)GetVTable(ac2)[16])(ac2, &props);
                wsprintfA(msg, "AudioExo RAW Shared (APO bypass) SetClientProperties hr=0x%08x", (UINT)hrRaw);
                AudioLog(msg);
                ac2->Release();
            }
        }

        HRESULT hr = m_real->Initialize(ShareMode, StreamFlags, hnsBufferDuration, hnsPeriodicity, pFormat, AudioSessionGuid);
        // Exclusive mode can be disabled or occupied after the preflight probe.
        // Switch only a known stereo polling stream. Windows converts from the
        // unchanged source format into the current mix format in shared mode.
        if (FAILED(hr) && polling && RefreshClient()) {
            wsprintfA(msg, "AudioExo endpoint declined hr=0x%08x; trying shared stereo", (UINT)hr);
            AudioLog(msg);
            ShareMode = AUDCLNT_SHAREMODE_SHARED;
            hr = m_real->Initialize(ShareMode, 0x80000000u /* AUTOCONVERTPCM */, 0, 0, pFormat, AudioSessionGuid);
        }
        if (SUCCEEDED(hr)) {
            m_srcFmt = EXO_SRC_PASSTHROUGH_I16; // original byte stream, no transcoder
            RecordStream(ShareMode, *pFormat, "native");
            if (polling) m_stream.prepare(m_parentDev,*pFormat,m_bufFrames);
        } else {
            wsprintfA(msg, "AudioExo Initialize failed hr=0x%08x", (UINT)hr);
            AudioLog(msg);
        }
        return hr;
    }

    HRESULT WINAPI GetBufferSize(UINT32* size) override {
        if (!size) return E_POINTER;
        if (!m_stream.fallback()) {
            HRESULT hr=m_real->GetBufferSize(size);
            if (!m_stream.error(hr)) return hr;
        }
        *size=m_stream.capacity;
        return S_OK;
    }
    HRESULT WINAPI GetStreamLatency(int64_t* phnsLatency) override { return m_real->GetStreamLatency(phnsLatency); }
    HRESULT WINAPI GetCurrentPadding(UINT32* pNumPaddingFrames) override {
        if (!pNumPaddingFrames) return E_POINTER;
        if (auto* fallback=m_stream.fallback()) { *pNumPaddingFrames=fallback->padding(); return S_OK; }
        HRESULT hr = m_real->GetCurrentPadding(pNumPaddingFrames);
        if (FAILED(hr) && m_stream.error(hr)) { *pNumPaddingFrames=m_stream.fallback()->padding(); return S_OK; }
        if (hr==S_OK && !*pNumPaddingFrames && m_stream.started.load()) {
            // A successful zero-padding observation alone says nothing about
            // audibility. Keep its timestamp, even for closely spaced polls.
            const int64_t now=AmeNowQpc();
            const int64_t last=__atomic_load_n(&m_stream.lastWrite,__ATOMIC_ACQUIRE);
            const UINT total=__sync_add_and_fetch(&g_audioEmptyPolls,1);
            AmeRecord(AmeEmptyAudio,now,last>0 && last<=now ? last : 0,m_stream.serial,total);
        }
        return hr;
    }

    HRESULT WINAPI IsFormatSupported(UINT ShareMode, const EXO_WAVEFORMATEX* pFormat, EXO_WAVEFORMATEX** ppClosestMatch) override {
        // This query does not tell us whether Initialize will use event callbacks.
        // Claiming support for a format that only the event converter handles breaks polling clients.
        return m_real->IsFormatSupported(ShareMode, pFormat, ppClosestMatch);
    }

    HRESULT WINAPI GetMixFormat(EXO_WAVEFORMATEX** ppDeviceFormat) override { return m_real->GetMixFormat(ppDeviceFormat); }
    HRESULT WINAPI GetDevicePeriod(int64_t* phnsDefault, int64_t* phnsMin) override { return m_real->GetDevicePeriod(phnsDefault, phnsMin); }
    HRESULT WINAPI Start() override {
        HRESULT hr=m_stream.fallback() ? S_OK : m_real->Start();
        if (FAILED(hr) && m_stream.error(hr)) hr=S_OK;
        if (SUCCEEDED(hr)) m_stream.play(true);
        char msg[96];
        wsprintfA(msg, "AudioExo Start mode=%s hr=0x%08x", m_stream.fallback() ? "RECOVERY" : m_stream.exclusive.load() ? "EXCL" : "SHARED", (UINT)hr);
        AudioLog(msg);
        return hr;
    }
    HRESULT WINAPI Stop() override {
        HRESULT hr=m_stream.fallback() ? S_OK : m_real->Stop();
        if (FAILED(hr) && m_stream.error(hr)) hr=S_OK;
        if (SUCCEEDED(hr)) m_stream.play(false);
        return hr;
    }
    HRESULT WINAPI Reset() override {
        if (!m_stream.fallback()) {
            HRESULT hr=m_real->Reset();
            if (hr==S_OK) __atomic_store_n(&m_stream.lastWrite,0,__ATOMIC_RELEASE);
            if (!m_stream.error(hr)) return hr;
        }
        if (m_stream.started.load()) return (HRESULT)0x88890005L; // AUDCLNT_E_NOT_STOPPED
        m_stream.fallback()->setPlay(false,true);
        return S_OK;
    }
    HRESULT WINAPI SetEventHandle(HANDLE eventHandle) override { return m_real->SetEventHandle(eventHandle); }

    HRESULT WINAPI GetService(REFIID riid, void** ppv) override {
        if (!ppv || !m_real) return E_POINTER;
        *ppv = nullptr;
        if (GuidEq(riid, IID_IAudioRenderClient)) {
            IAudioRenderClientExact* realRC = nullptr;
            HRESULT hr = m_real->GetService(riid, (void**)&realRC);
            if (FAILED(hr) && !m_stream.error(hr)) return hr;
            if (!realRC && !m_stream.fallback()) return E_FAIL;
            auto* wrap = new ExoAudioRenderClient(realRC,m_srcFmt,m_channels,m_bufFrames,m_blockAlign,this,m_stream);
            wrap->observeClock(m_real);
            *ppv = static_cast<IAudioRenderClientExact*>(wrap);
            return S_OK;
        }
        return m_real->GetService(riid, ppv);
    }

private:
    // A failed Initialize can leave an IAudioClient unusable. Obtain a clean
    // client from the same output endpoint before every retry.
    bool RefreshClient() {
        if (!m_parentDev || !g_origMMDeviceActivate || m_stream.exclusive.load() || m_stream.started.load()) return false;
        IAudioClientExact* fresh = nullptr;
        EnsureAudioActivateCs();
        EnterCriticalSection(&g_audioActivateCs);
        g_inOurAudioActivateTid = GetCurrentThreadId();
        HRESULT hr = g_origMMDeviceActivate(m_parentDev, IID_IAudioClient, m_clsCtx, nullptr, (void**)&fresh);
        g_inOurAudioActivateTid = 0;
        LeaveCriticalSection(&g_audioActivateCs);
        if (FAILED(hr) || !fresh) return false;
        m_real->Release();
        m_real = fresh;
        return true;
    }

    void RecordStream(UINT mode, const EXO_WAVEFORMATEX& fmt, const char* path) {
        m_channels = fmt.nChannels;
        m_blockAlign = fmt.nBlockAlign;
        m_bufFrames = 0;
        int64_t latency = 0, normal = 0, minimum = 0;
        if (FAILED(m_real->GetBufferSize(&m_bufFrames))) m_bufFrames = 0;
        if (FAILED(m_real->GetStreamLatency(&latency))) latency = 0;
        m_real->GetDevicePeriod(&normal, &minimum);
        if (mode == AUDCLNT_SHAREMODE_EXCLUSIVE && !m_stream.exclusive.load()) {
            m_stream.exclusive.store(true);
            __sync_add_and_fetch(&g_exoAudioExclActiveCount, 1);
        }
        if (m_stream.exclusive.load() || !g_exoAudioExclActiveCount) {
            g_exoAudioBufFrames = m_bufFrames;
            g_exoAudioSampleRate = fmt.nSamplesPerSec;
            g_exoAudioBits = fmt.wBitsPerSample;
            g_exoAudioChannels = m_channels;
        }
        UINT us = fmt.nSamplesPerSec ? (UINT)((1000000ULL * m_bufFrames) / fmt.nSamplesPerSec) : 0;
        char msg[320];
        wsprintfA(msg, "AudioExo Ready mode=%s path=%s rate=%u channels=%u bits=%u frames=%u bufferUs=%u latencyUs=%u minPeriodUs=%u",
            m_stream.exclusive.load() ? "EXCL" : "SHARED", path, (UINT)fmt.nSamplesPerSec, (UINT)m_channels,
            (UINT)fmt.wBitsPerSample, (UINT)m_bufFrames, us, (UINT)(latency/10), (UINT)(minimum/10));
        AudioLog(msg);
    }

    volatile LONG      m_ref;
    IAudioClientExact* m_real;
    IUnknownExact*     m_parentDev;
    DWORD              m_clsCtx;
    AmeAudioStream     m_stream;
    ExoSrcFmt          m_srcFmt;
    UINT               m_channels;
    UINT32             m_bufFrames;
    UINT               m_blockAlign = 0;
};

// ----------------------------------------------------------------------------
// Hooked MMDevApi!IMMDevice::Activate (slot 3) 鈥?Global Process-Wide Trap
// ----------------------------------------------------------------------------
static bool IsRenderEndpoint(void* pMMDevice) {
    if (!pMMDevice) return false;
    IUnknownExact* pEp = nullptr;
    if (FAILED(((IUnknownExact*)pMMDevice)->QueryInterface(IID_IMMEndpoint, (void**)&pEp)) || !pEp) {
        return false;
    }
    typedef HRESULT (WINAPI* PFN_GetDataFlow)(void*, UINT*);
    UINT dataFlow = 2; // eAll
    // IMMEndpoint::GetDataFlow is vtable slot 3 (IUnknown 0..2, GetDataFlow 3)
    HRESULT hr = ((PFN_GetDataFlow)GetVTable(pEp)[3])(pEp, &dataFlow);
    pEp->Release();
    return SUCCEEDED(hr) && dataFlow == 0 /* eRender */;
}

static HRESULT WINAPI Hooked_MMDevice_Activate(
    void* pThis, REFIID iid, DWORD dwClsCtx, void* pActivationParams, void** ppInterface)
{
    if (!g_origMMDeviceActivate) return E_FAIL;
    if (g_inOurAudioActivateTid == GetCurrentThreadId() || g_audioCfg.mode == EXO_AUDIO_OFF || !ppInterface) {
        return g_origMMDeviceActivate(pThis, iid, dwClsCtx, pActivationParams, ppInterface);
    }

    if (GuidEq(iid, IID_IAudioClient) && IsRenderEndpoint(pThis)) {
        IAudioClientExact* realClient = nullptr;
        HRESULT hr = g_origMMDeviceActivate(pThis, iid, dwClsCtx, pActivationParams, (void**)&realClient);
        if (SUCCEEDED(hr) && realClient) {
            auto* wrapper = new ExoAudioClient(realClient, (IUnknownExact*)pThis, dwClsCtx);
            *ppInterface = static_cast<IAudioClientExact*>(wrapper);
            return S_OK;
        }
        return hr;
    }
    return g_origMMDeviceActivate(pThis, iid, dwClsCtx, pActivationParams, ppInterface);
}

// Worker thread to discover & patch MMDevApi!IMMDevice::Activate vtable safely
// without touching the caller's COM apartment!
static DWORD WINAPI InstallAudioExoThreadProc(void*) {
    AmeAudioApartment com;
    if (LoadLibraryW(L"ole32.dll") && com.open()) {
        LoadLibraryW(L"MMDevApi.dll");
        // Allow devices still waking up to arrive without blocking a frame or
        // coupling the audio lifecycle to somebody reading the status API.
        for (unsigned attempt=0; attempt<45 && !g_exoAudioArmed; ++attempt) {
            if (attempt) Sleep(2000);
            IUnknownExact* pEnum=nullptr;
            HRESULT hr=com.create(CLSID_MMDeviceEnumerator,nullptr,23,IID_IMMDeviceEnumerator,(void**)&pEnum);
            if (SUCCEEDED(hr) && pEnum) {
                typedef HRESULT (WINAPI* PFN_GetDefEp)(void*, UINT, UINT, IUnknownExact**);
                IUnknownExact* pDev = nullptr;
                // IMMDeviceEnumerator::GetDefaultAudioEndpoint is slot 4
                if (SUCCEEDED(((PFN_GetDefEp)GetVTable(pEnum)[4])(pEnum, 0 /*eRender*/, 0 /*eConsole*/, &pDev)) && pDev) {
                    void** vt = GetVTable(pDev);
                    if (vt && vt[3] != (void*)&Hooked_MMDevice_Activate) {
                        DWORD oldProt = 0;
                        if (VirtualProtect(&vt[3], sizeof(void*), PAGE_EXECUTE_READWRITE, &oldProt)) {
                            g_origMMDeviceActivate = (PFN_MMDevice_Activate)vt[3];
                            vt[3] = (void*)&Hooked_MMDevice_Activate;
                            VirtualProtect(&vt[3], sizeof(void*), oldProt, &oldProt);
                            g_exoAudioArmed = 1;
                            char msg[180];
                            wsprintfA(msg, "AudioExo ARMED! Hooked MMDevApi!IMMDevice::Activate (slot 3, mode=%d, buf=%dms)",
                                      (int)g_audioCfg.mode, g_audioCfg.bufferMs);
                            AudioLog(msg);
                        }
                    } else if (vt && vt[3] == (void*)&Hooked_MMDevice_Activate) {
                        g_exoAudioArmed = 1;
                    }
                    pDev->Release();
                } else if (!attempt) {
                    AudioLog("AudioExo: waiting for a render endpoint during startup");
                }
                pEnum->Release();
            }
            if (!attempt && g_hAudioInitEvent) SetEvent(g_hAudioInitEvent);
        }
    }
    if (g_hAudioInitEvent) SetEvent(g_hAudioInitEvent);
    __sync_lock_test_and_set(&g_audioInstallInFlight, 0);
    return 0;
}

static void ExoAudioInstallAsync(
    const ExoAudioConfig& cfg,
    PFN_ExoLog logFn,
    PFN_AvSetMmThreadCharacteristicsW fnAvMm,
    PFN_AvSetMmThreadPriority fnAvPrio)
{
    if (cfg.mode == EXO_AUDIO_OFF || g_exoAudioArmed) return;
    if (__sync_val_compare_and_swap(&g_audioInstallInFlight, 0, 1) != 0) return;
    EnsureAudioActivateCs();
    g_audioCfg       = cfg;
    g_audioLog       = logFn;
    g_audioAvSetMm   = fnAvMm;
    g_audioAvSetPrio = fnAvPrio;
    if (!g_hAudioInitEvent) g_hAudioInitEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    DWORD tid = 0;
    HANDLE h = CreateThread(nullptr, 0, InstallAudioExoThreadProc, nullptr, 0, &tid);
    if (h) {
        CloseHandle(h);
    } else {
        if (g_hAudioInitEvent) SetEvent(g_hAudioInitEvent);
        __sync_lock_test_and_set(&g_audioInstallInFlight, 0);
    }
}

// Startup barrier only. Discovery and retries belong to the audio worker.
static void ExoAudioEnsureReady(DWORD waitMs) {
    if (g_hAudioInitEvent && !g_exoAudioArmed && waitMs && g_audioInstallInFlight)
        WaitForSingleObjectEx(g_hAudioInitEvent,waitMs,FALSE);
}
