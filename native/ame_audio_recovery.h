#pragma once

// Used only after the selected 48 kHz stereo polling stream loses its device.
// Healthy streams still write directly to WASAPI. One bounded queue per lost
// stream, never a second audio clock for the game. The producer and worker
// never hold a lock while calling Windows audio APIs.
struct AmeAudioQueue {
    static constexpr UINT limit = 4096;
    UINT capacity, stride, head, frames, deviceFrames;
    int64_t last;
    bool connected, running;
    UINT generation;
    BYTE pending[limit*8], data[limit*8];

    void init(UINT n, UINT bytes, bool play) {
        capacity=n; stride=bytes; running=play;
        generation=0;
        route(false);
    }
    void route(bool ready) {
        connected=ready;
        head=frames=deviceFrames=0;
        last=0;
        ++generation;
    }
    // While unplugged, let the producer advance in real time without
    // retaining a backlog of music to replay when the endpoint returns.
    void advance(int64_t now) {
        if (connected || !running || !frames || !last || now<=last) return;
        int64_t elapsed=now-last;
        UINT used=elapsed>=g_qpcFreq ? frames : (UINT)(elapsed*48000/g_qpcFreq);
        if (used>=frames) { frames=0; last=0; }
        else { frames-=used; last+=(int64_t)used*g_qpcFreq/48000; }
    }
    UINT padding(int64_t now) {
        advance(now);
        UINT total=frames+deviceFrames;
        return total<capacity ? total : capacity;
    }
    bool push(UINT n, bool silent, int64_t now) {
        advance(now);
        if (n>capacity-frames) return false;
        if (connected) {
            const UINT start=(head+frames)%capacity;
            for (UINT i=0;i<n;++i) {
                BYTE* dst=data+((start+i)%capacity)*stride;
                for (UINT j=0;j<stride;++j) dst[j]=silent?0:pending[i*stride+j];
            }
        } else if (!frames) last=now;
        frames+=n;
        return true;
    }
    void pop(BYTE* dst, UINT n) {
        for (UINT i=0;i<n;++i) {
            const BYTE* src=data+((head+i)%capacity)*stride;
            for (UINT j=0;j<stride;++j) dst[i*stride+j]=src[j];
        }
        head=(head+n)%capacity;
        frames-=n;
        deviceFrames+=n;
    }
};


// The COM objects below are opened, used and released on the recovery thread.
// The device ID is copied at successful setup. Never switch to another output
// behind the user's back (in particular, headphones -> speakers).
struct AmeAudioApartment {
    using Init = HRESULT(WINAPI*)(void*,DWORD);
    using Uninit = void(WINAPI*)();
    using Create = HRESULT(WINAPI*)(REFIID,void*,DWORD,REFIID,void**);
    using GetDevice = HRESULT(WINAPI*)(void*,const wchar_t*,IUnknownExact**);
    Uninit uninit=nullptr;
    Create create=nullptr;
    bool open() {
        HMODULE ole=GetModuleHandleW(L"ole32.dll");
        if (!ole) return false;
        auto init=(Init)GetProcAddress(ole,"CoInitializeEx");
        auto close=(Uninit)GetProcAddress(ole,"CoUninitialize");
        create=(Create)GetProcAddress(ole,"CoCreateInstance");
        if (!init || !close || !create || FAILED(init(nullptr,0))) return false;
        uninit=close;
        return true;
    }
    ~AmeAudioApartment() { if (uninit) uninit(); }

    IAudioClientExact* endpoint(const wchar_t* id) {
        IUnknownExact* devices=nullptr;
        if (FAILED(create(CLSID_MMDeviceEnumerator,nullptr,23,IID_IMMDeviceEnumerator,(void**)&devices)) || !devices)
            return nullptr;
        IUnknownExact* device=nullptr;
        HRESULT hr=((GetDevice)GetVTable(devices)[5])(devices,id,&device);
        devices->Release();
        if (FAILED(hr) || !device) return nullptr;
        IAudioClientExact* result=nullptr;
        if (g_origMMDeviceActivate)
            g_origMMDeviceActivate(device,IID_IAudioClient,23,nullptr,(void**)&result);
        device->Release();
        return result;
    }
};

struct AmeAudioSink {
    IAudioClientExact* client=nullptr;
    IAudioRenderClientExact* render=nullptr;
    UINT frames=0;
    bool started=false;
    void close() {
        if (started) client->Stop();
        if (render) render->Release();
        if (client) client->Release();
        render=nullptr; client=nullptr; started=false;
    }
    ~AmeAudioSink() { close(); }
    bool open(IAudioClientExact* output,const EXO_WAVEFORMATEX& format,UINT n) {
        client=output;
        if (!client) return false;
        if (FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,0x80000000u /* AUTOCONVERTPCM */,
                                      10000000LL*n/48000,0,&format,nullptr)) ||
            FAILED(client->GetBufferSize(&frames)) || !frames ||
            FAILED(client->GetService(IID_IAudioRenderClient,(void**)&render)) || !render) {
            close(); return false;
        }
        return true;
    }
};

static int64_t AmeAudioSubmitted(UINT n) {
    const int64_t stamp=AmeNowQpc();
    __atomic_store_n(&g_timeline.audioWrite,stamp,__ATOMIC_RELEASE);
    __sync_fetch_and_add(&g_audioSubmitted,n);
    __sync_fetch_and_add(&g_audioWrites,1);
    return stamp;
}

static void AmeAudioActive(bool& was,bool active) {
    if (was==active) return;
    was=active;
    if (active) __atomic_fetch_add(&g_timeline.audioActive,1u,__ATOMIC_RELAXED);
    else __atomic_fetch_sub(&g_timeline.audioActive,1u,__ATOMIC_RELAXED);
}

struct AmeAudioRecovery {
    AmeAudioQueue queue;
    CRITICAL_SECTION cs;
    EXO_WAVEFORMATEXTENSIBLE fmt;
    wchar_t id[256];
    volatile LONG refs=1;
    bool closing=false, live=false, needsRecovery=true;
    AmeAudioRecovery() { InitializeCriticalSection(&cs); }
    ~AmeAudioRecovery() { DeleteCriticalSection(&cs); }
    void release() { if (!AtomicDec(&refs)) delete this; }
    void shutdown() {
        EnterCriticalSection(&cs);
        closing=true;
        AmeAudioActive(live,false);
        LeaveCriticalSection(&cs);
        release();
    }
    void setPlay(bool value, bool reset=false) {
        EnterCriticalSection(&cs);
        if (queue.running!=value || reset) {
            queue.running=value;
            if (!value) { queue.route(false); AmeAudioActive(live,false); }
            else queue.last=AmeNowQpc();
        }
        LeaveCriticalSection(&cs);
    }
    UINT padding() {
        EnterCriticalSection(&cs);
        UINT n=queue.padding(AmeNowQpc());
        LeaveCriticalSection(&cs);
        return n;
    }
    // All render services acquired from one client share one pending packet.
    // An old packet may finish after a reset or reconnect. Discard it rather
    // than inserting it into the next stream.
    bool reserved=false;
    UINT packetEpoch=0;
    HRESULT acquire(UINT n, BYTE** data) {
        *data=nullptr;
        EnterCriticalSection(&cs);
        HRESULT hr=S_OK;
        if (reserved) hr=AUDCLNT_E_OUT_OF_ORDER;
        else if (n>queue.capacity-queue.padding(AmeNowQpc())) hr=AUDCLNT_E_BUFFER_TOO_LARGE;
        else if (n) {
            reserved=true;
            packetEpoch=queue.generation;
            *data=queue.pending;
        }
        LeaveCriticalSection(&cs);
        return hr;
    }
    HRESULT write(UINT n, bool silent) {
        EnterCriticalSection(&cs);
        HRESULT hr=S_OK;
        if (!reserved) hr=AUDCLNT_E_OUT_OF_ORDER;
        else if (n && packetEpoch==queue.generation && !queue.push(n,silent,AmeNowQpc()))
            hr=AUDCLNT_E_INVALID_SIZE;
        reserved=false;
        LeaveCriticalSection(&cs);
        return hr;
    }
    // One pass may submit at most the number of frames currently available.
    // A stop/reset invalidates in-flight packets before the next play request.
    bool pump(AmeAudioSink& sink, UINT epoch) {
        UINT used=0;
        if (FAILED(sink.client->GetCurrentPadding(&used)) || used>sink.frames) return false;
        EnterCriticalSection(&cs);
        const bool valid=!closing && queue.generation==epoch && queue.running;
        UINT n=queue.frames;
        if (valid) queue.deviceFrames=used;
        LeaveCriticalSection(&cs);
        if (!valid) return false;
        if (n>sink.frames-used) n=sink.frames-used;
        if (!n) return true;
        BYTE* dst=nullptr;
        if (FAILED(sink.render->GetBuffer(n,&dst)) || !dst) return false;
        EnterCriticalSection(&cs);
        const bool send=!closing && queue.generation==epoch && queue.running;
        if (send) queue.pop(dst,n);
        LeaveCriticalSection(&cs);
        if (FAILED(sink.render->ReleaseBuffer(send?n:0,0)) || !send) return false;
        if (!sink.started && FAILED(sink.client->Start())) return false;
        sink.started=true;
        EnterCriticalSection(&cs);
        if (!closing && queue.generation==epoch) {
            if (needsRecovery) {
                __atomic_fetch_add(&g_timeline.audioRecovered,1u,__ATOMIC_RELAXED);
                needsRecovery=false;
            }
            AmeAudioActive(live,true);
            AmeAudioSubmitted(n);
        }
        LeaveCriticalSection(&cs);
        return true;
    }

    void run() {
        AmeAudioApartment com;
        if (!com.open()) return;
        AmeAudioSink sink;
        UINT epoch=0;
        UINT64 retry=0;
        for (;;) {
            EnterCriticalSection(&cs);
            const bool stop=closing;
            const bool play=queue.running;
            const bool reset=queue.generation!=epoch;
            LeaveCriticalSection(&cs);
            if (stop) break;
            if (reset && sink.client) sink.close();
            if (!play) { Sleep(20); continue; }
            if (!sink.client) {
                if (GetTickCount64()<retry) { Sleep(50); continue; }
                retry=GetTickCount64()+1000;
                if (!sink.open(com.endpoint(id),fmt.Format,queue.capacity)) continue;
                EnterCriticalSection(&cs);
                if (closing || !queue.running) { LeaveCriticalSection(&cs); sink.close(); continue; }
                queue.route(true);
                epoch=queue.generation;
                LeaveCriticalSection(&cs);
            }
            if (!pump(sink,epoch)) {
                EnterCriticalSection(&cs);
                if (queue.generation==epoch && !closing) {
                    if (live) {
                        __atomic_fetch_add(&g_timeline.audioLost,1u,__ATOMIC_RELAXED);
                        needsRecovery=true;
                    }
                    __atomic_fetch_add(&g_timeline.audioErrors,1u,__ATOMIC_RELAXED);
                    AmeAudioActive(live,false);
                    queue.route(false);
                }
                LeaveCriticalSection(&cs);
                sink.close();
            }
            Sleep(1);
        }
    }
    static DWORD WINAPI worker(void* context) {
        auto* self=(AmeAudioRecovery*)context;
        self->run();
        self->release();
        return 0;
    }
};


// Client and render service refer to this same session. The latter retains
// the parent so a service that outlives the caller's client reference is safe.
static uint32_t g_streamSerial=0;
struct AmeAudioStream {
    // The client can observe zero padding even without an IAudioClock.
    // Never attribute another active client's write to this stream.
    const uint32_t serial=__atomic_add_fetch(&g_streamSerial,1u,__ATOMIC_RELAXED);
    int64_t lastWrite=0;
    CRITICAL_SECTION cs;
    AmeAtomicFlag started, exclusive;
    bool active=false, lost=false;
    UINT capacity=0;
    wchar_t* endpointId=nullptr;
    EXO_WAVEFORMATEXTENSIBLE format={};
    using Free=void(WINAPI*)(void*);
    Free freeId=nullptr;
    AmeAudioRecovery* recovery=nullptr;
    AmeAudioStream() { InitializeCriticalSection(&cs); }
    ~AmeAudioStream() {
        if (recovery) recovery->shutdown();
        if (endpointId) freeId(endpointId);
        if (exclusive.load()) TrackExclusiveClientDestroyed();
        AmeAudioActive(active,false);
        DeleteCriticalSection(&cs);
    }
    void prepare(IUnknownExact* device,const EXO_WAVEFORMATEX& wave,UINT size) {
        if (!device || !size || size>AmeAudioQueue::limit || endpointId ||
            wave.nSamplesPerSec!=48000 || wave.nChannels!=2 ||
            (wave.nBlockAlign!=4 && wave.nBlockAlign!=8) || wave.nBlockAlign*4!=wave.wBitsPerSample ||
            !((wave.wFormatTag==1 && !wave.cbSize) || (wave.wFormatTag==0xfffe && wave.cbSize==22))) return;
        // Only the launcher's selected stereo source can opt in.
        wchar_t plan[16]={};
        DWORD len=GetEnvironmentVariableW(L"AME_SESSION_SOUND",plan,16);
        if (!len || len>=16) return;
        const auto match=[&](const wchar_t* p) {
            UINT i=0; while (p[i] && p[i]==plan[i]) ++i;
            return !p[i] && !plan[i];
        };
        if (!match(L"pcm16") && !match(L"ext16") && !match(L"ext24") && !match(L"shared")) return;
        using GetId=HRESULT(WINAPI*)(void*,wchar_t**);
        freeId=(Free)GetProcAddress(GetModuleHandleW(L"ole32.dll"),"CoTaskMemFree");
        if (!freeId || FAILED(((GetId)GetVTable(device)[5])(device,&endpointId)) || !endpointId) return;
        if (wave.cbSize) format=*(const EXO_WAVEFORMATEXTENSIBLE*)&wave;
        else format.Format=wave;
        capacity=size;
    }
    AmeAudioRecovery* fallback() const { return __atomic_load_n(&recovery,__ATOMIC_ACQUIRE); }
    void play(bool value) {
        EnterCriticalSection(&cs);
        started.store(value);
        if (!value) __atomic_store_n(&lastWrite,0,__ATOMIC_RELEASE);
        if (recovery) recovery->setPlay(value);
        AmeAudioActive(active,value && !lost);
        LeaveCriticalSection(&cs);
    }
    bool error(HRESULT hr) {
        if (SUCCEEDED(hr)) return false;
        __atomic_fetch_add(&g_timeline.audioErrors,1u,__ATOMIC_RELAXED);
        if (hr!=AUDCLNT_E_DEVICE_INVALIDATED && hr!=AUDCLNT_E_SERVICE_NOT_RUNNING &&
            hr!=AUDCLNT_E_RESOURCES_INVALIDATED) return false;
        EnterCriticalSection(&cs);
        if (!lost) {
            lost=true;
            __atomic_fetch_add(&g_timeline.audioLost,1u,__ATOMIC_RELAXED);
            if (exclusive.load()) { TrackExclusiveClientDestroyed(); exclusive.store(false); }
            AmeAudioActive(active,false);
            if (capacity) beginRecovery();
        }
        const bool available=recovery!=nullptr;
        LeaveCriticalSection(&cs);
        return available;
    }
private:
    void beginRecovery() {
        UINT n=0;
        while (n<256 && endpointId[n]) ++n;
        if (!n || n==256) return;
        auto* next=new AmeAudioRecovery;
        if (!next) return;
        for (UINT i=0;i<=n;++i) next->id[i]=endpointId[i];
        next->fmt=format;
        next->queue.init(capacity,format.Format.nBlockAlign,started.load());
        AtomicInc(&next->refs);
        HANDLE t=CreateThread(nullptr,0,AmeAudioRecovery::worker,next,0,nullptr);
        if (!t) { delete next; return; }
        CloseHandle(t);
        __atomic_store_n(&recovery,next,__ATOMIC_RELEASE);
    }
};
