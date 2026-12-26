// Link exactly the kernel's implementations into a separate, zero-CRT test
// process. No game, injection, physical controller, screen or account needed.
#include "../native/ame_kernel.cpp"

#define REQUIRE(x) do { if (!(x)) return __LINE__; } while (0)
static int displayChecks() {
    DEVMODEW dm={};
    for (UINT orientation=1;orientation<=3;orientation+=2) {
        auto check=[&](UINT64 id) { return AmeCheckDisplay(17,id,dm,orientation,2160,3840,60); };
        dm.dmDisplayFrequency=60;
        dm.dmPelsWidth=2160; dm.dmPelsHeight=3840;
        dm.dmDisplayOrientation=orientation;
        REQUIRE(check(17)==AmeDisplayState::Original);
        dm.dmPelsWidth=3840; dm.dmPelsHeight=2160;
        dm.dmDisplayOrientation=0;
        REQUIRE(check(0)==AmeDisplayState::Missing);
        REQUIRE(check(17)==AmeDisplayState::Temporary);
        REQUIRE(check(18)==AmeDisplayState::Changed);
        dm.dmDisplayFrequency=120;
        REQUIRE(check(17)==AmeDisplayState::Changed);
        dm.dmDisplayFrequency=60;
        dm.dmPelsWidth=1920;
        REQUIRE(check(17)==AmeDisplayState::Changed);
        dm.dmPelsWidth=3840;
        dm.dmDisplayOrientation=2;
        REQUIRE(check(17)==AmeDisplayState::Changed);
    }
    wchar_t target[32]={};
    DWORD count=GetEnvironmentVariableW(L"AME_CHECK_DISPLAY",target,32);
    if (count && count<32) {
        UINT64 key=AmeMonitorKey(target);
        REQUIRE(key && key==AmeMonitorKey(target));
    }
    return 0;
}

static int stateChecks() {
    alignas(8) BYTE buf[280];
    for (UINT n=0;n<=264;++n) {
        memset(buf,0x5a,sizeof(buf));
        // Make the extension deliberately 4-byte, not 8-byte aligned.
        auto* status=(ExoskeletonState*)(buf+4);
        REQUIRE(!!ExoskeletonQueryState(status,n)==(n>=64));
        const UINT limit=n>=256?256:n>=96?96:n>=64?64:0;
        for (UINT i=limit+4;i<sizeof(buf);++i) REQUIRE(buf[i]==0x5a);
        REQUIRE(buf[3]==0x5a);
        if (n>=64) REQUIRE(status->abi_version==1 && !status->flags);
        if (n>=256) {
            AmeTimeline clock;
            memcpy(&clock,buf+100,sizeof(clock));
            REQUIRE(clock.bytes==160 && clock.version==1 && clock.sample>0 && clock.frequency>0);
        }
    }
    REQUIRE(!g_pulseThread && !g_pulseShm && !g_audioInstallInFlight && !g_hAudioInitEvent);
    REQUIRE(!ExoskeletonQueryState(nullptr,256));
    AmePortalOcclusion occlusion;
    unsigned posted=0;
    const UINT streaks[]={98,91,150};
    for (UINT frames:streaks) {
        REQUIRE(!occlusion.needsRaise(DXGI_STATUS_OCCLUDED,true));
        REQUIRE(occlusion.needsRaise(DXGI_STATUS_OCCLUDED,false)); // unsuccessful post
        for (UINT i=0;i<frames;++i) {
            if (occlusion.needsRaise(DXGI_STATUS_OCCLUDED,false)) {
                ++posted;
                occlusion.posted=true;
            }
        }
        REQUIRE(!occlusion.needsRaise(S_OK,false));
    }
    REQUIRE(posted==3);
    REQUIRE(!occlusion.needsRaise(E_FAIL,false) && occlusion.needsRaise(DXGI_STATUS_OCCLUDED,false));
    occlusion.posted=true;
    REQUIRE(!occlusion.needsRaise(DXGI_STATUS_OCCLUDED,true) && occlusion.needsRaise(DXGI_STATUS_OCCLUDED,false));
    AmeRefreshWindow windows={};
    for (UINT i=0;i<320;++i)
        REQUIRE(windows.sample(i,16666,16666)==(i%16<2));
    REQUIRE(windows.sample(325,33333,16666));
    REQUIRE(windows.sample(326,16666,16666) && windows.sample(327,16666,16666));
    REQUIRE(!windows.sample(328,16666,16666));
    REQUIRE(!AmeNearDeadline(15999,16666) && AmeNearDeadline(16000,16666));
    REQUIRE(AmeNearDeadline(4001,4167) && !AmeNearDeadline(33332,8333));
    REQUIRE(!AmeNearDeadline(0,0) && !AmeNearDeadline(3300,0xffffffffu));
    const UINT rates[]={24,30,45,50,59,60,75,90,100,120,144,165,180,240,360,480,600};
    for (UINT hz:rates) {
        const int64_t mode=1000000/hz;
        int64_t period=mode;
        for (int j=0;j<240;++j) period=AmeTrackPeriod(mode,period,mode*2);
        REQUIRE(period==mode && AmeSlowFrame((UINT)(mode*2),(UINT)mode));
        for (int j=0;j<360;++j) period=AmeTrackPeriod(mode,period,mode+mode*j/180);
        REQUIRE(period<=mode+mode/8);
        for (int j=0;j<128;++j) period=AmeTrackPeriod(mode,period,mode);
        REQUIRE(period>=mode-8 && period<=mode+8);
        REQUIRE(AmeTrackPeriod(mode,mode*2,mode*4)==mode);
        REQUIRE(AmeTrackPeriod(mode,mode,-1)==mode);
    }
    REQUIRE(!AmeSlowFrame(16800,16666) && AmeSlowFrame(16666,8333));
    AmeRefreshTrace trace={};
    AmeTimeline counters={};
    trace.observe(true,1,1,200,counters);
    trace.observe(true,1,1,220,counters);
    auto delta=trace.observe(true,9,10,280,counters);
    REQUIRE(delta.presents==8 && delta.refreshes==9 && counters.displayStale==1);
    REQUIRE(counters.displayLag==1 && !counters.displayExtra && counters.displayValid==1);
    trace.observe(false,0,0,0,counters);
    trace.observe(true,900,920,400,counters);
    trace.observe(true,901,923,410,counters);
    trace.observe(true,2,1,430,counters);
    trace.observe(true,10,7,440,counters);
    trace.observe(true,50,47,100,counters);
    REQUIRE(counters.displayExtra==2 && counters.displayValid==3 && counters.displayLead==2);
    REQUIRE(counters.displayBreaks==3 && counters.displayFrames==17 && counters.displayRefreshes==18);
    const int64_t freq=g_qpcFreq;
    g_qpcFreq=1000000;
    AmeEdgeTime span={};
    span.observe(20); span.observe(30);
    span.consume(10,counters.buttonRead,counters.buttonSamples,counters.buttonUs);
    REQUIRE(!counters.buttonSamples);
    span.consume(34030,counters.buttonRead,counters.buttonSamples,counters.buttonUs);
    span.consume(60000,counters.buttonRead,counters.buttonSamples,counters.buttonUs);
    REQUIRE(counters.buttonSamples==1 && counters.buttonUs==34010 && counters.buttonRead==34030);
    REQUIRE(g_timeline.inputOver16==1 && g_timeline.inputOver33==1);
    g_qpcFreq=freq;
    return 0;
}

static int audioChecks() {
    auto* stream=new AmeAudioRecovery;
    auto& q=stream->queue;
    for (UINT stride=4;stride<=8;stride+=4) {
        q.init(1024,stride,true);
        REQUIRE(q.push(960,false,1));
        REQUIRE(q.padding(1+g_qpcFreq/100)==480);
        REQUIRE(q.padding(1+g_qpcFreq*30)==0);
        REQUIRE(!q.push(1025,true,1));
        REQUIRE(q.push(128,false,1));
        q.route(true);
        REQUIRE(!q.padding(5)); // never replay a disconnected buffer
        BYTE* output=(BYTE*)HeapAlloc(GetProcessHeap(),0,1024*stride);
        for (UINT i=0;i<1024*stride;i++) q.pending[i]=(BYTE)(i*13+1);
        REQUIRE(q.push(900,false,0));
        q.pop(output,768);
        REQUIRE(q.padding(1)==900);
        q.deviceFrames=0;
        REQUIRE(q.push(800,true,2));
        REQUIRE(!q.push(93,true,2));
        q.pop(output,932);
        for (UINT i=0;i<132*stride;++i) REQUIRE(output[i]==q.pending[768*stride+i]);
        for (UINT i=132*stride;i<932*stride;i++) REQUIRE(output[i]==0);
        q.route(false);
        REQUIRE(!q.frames && !q.deviceFrames);
        HeapFree(GetProcessHeap(),0,output);
    }
    // Refuse overlap even when two different render services ask the
    // same stream for a packet. Bound total padding, including the device.
    q.init(1024,4,false);
    q.route(true);
    q.deviceFrames=768;
    BYTE* first=nullptr;
    BYTE* other=nullptr;
    REQUIRE(stream->acquire(257,&first)==AUDCLNT_E_BUFFER_TOO_LARGE && !first);
    REQUIRE(SUCCEEDED(stream->acquire(256,&first)) && first);
    REQUIRE(stream->acquire(1,&other)==AUDCLNT_E_OUT_OF_ORDER && !other);
    REQUIRE(SUCCEEDED(stream->write(256,true)) && stream->padding()==1024);
    REQUIRE(stream->write(1,true)==AUDCLNT_E_OUT_OF_ORDER);
    q.route(false);
    REQUIRE(SUCCEEDED(stream->acquire(32,&first)));
    q.route(true);
    REQUIRE(SUCCEEDED(stream->write(32,true)) && stream->padding()==0);
    stream->shutdown();
    {
        AmeAudioStream a,b;
        a.exclusive.store(true); b.exclusive.store(true);
        g_exoAudioExclActiveCount=2;
        a.play(true); a.play(true); b.play(true);
        REQUIRE(g_timeline.audioActive==2);
        REQUIRE(!a.error(E_INVALIDARG) && !a.lost);
        REQUIRE(!a.error(AUDCLNT_E_DEVICE_INVALIDATED));
        REQUIRE(!a.error(AUDCLNT_E_RESOURCES_INVALIDATED));
        REQUIRE(a.lost && !a.active && b.active && g_timeline.audioLost==1 && !g_timeline.audioRecovered);
        REQUIRE(g_exoAudioExclActiveCount==1 && g_timeline.audioActive==1);
        REQUIRE(!b.error(AUDCLNT_E_SERVICE_NOT_RUNNING));
        REQUIRE(!g_exoAudioExclActiveCount && !g_timeline.audioActive);
    }
    REQUIRE(!g_exoAudioExclActiveCount && !g_timeline.audioActive && !g_audioWrites);
    return 0;
}

// Inject ordinary WASAPI error results into the same wrappers the player
// uses. This device has no driver or endpoint. Its packet is never played.
struct TestAudio final : IAudioClientExact, IAudioRenderClientExact, AmeDeviceClock {
    UINT padding=480;
    HRESULT paddingStatus=S_OK;
    UINT clockMode=0;
    HRESULT WINAPI GetFrequency(UINT64* hz) override { *hz=clockMode==3?0:48000; return S_OK; }
    HRESULT WINAPI GetPosition(UINT64* pos,UINT64* timestamp) override {
        *pos=120000; *timestamp=193012345;
        return clockMode==2?S_FALSE:S_OK;
    }
    HRESULT WINAPI GetCharacteristics(DWORD* flags) override { *flags=0; return S_OK; }
    enum Fault { Healthy, Service, StartStream, Padding, Acquire, Submit, Size } fault=Healthy;
    DWORD refs=1;
    BYTE packet[256*4]={};
    HRESULT WINAPI QueryInterface(REFIID,void**) override { return E_NOINTERFACE; }
    DWORD WINAPI AddRef() override { return ++refs; }
    DWORD WINAPI Release() override { return --refs; }
    HRESULT WINAPI Initialize(UINT,DWORD,int64_t,int64_t,const EXO_WAVEFORMATEX*,const GUID*) override { return S_OK; }
    HRESULT WINAPI GetBufferSize(UINT* n) override {
        if (fault==Size) return AUDCLNT_E_DEVICE_INVALIDATED;
        *n=1024; return S_OK;
    }
    HRESULT WINAPI GetStreamLatency(int64_t* t) override { *t=40000; return S_OK; }
    HRESULT WINAPI GetCurrentPadding(UINT* n) override {
        if (fault==Padding) return AUDCLNT_E_SERVICE_NOT_RUNNING;
        *n=padding; return paddingStatus;
    }
    HRESULT WINAPI IsFormatSupported(UINT,const EXO_WAVEFORMATEX*,EXO_WAVEFORMATEX**) override { return S_OK; }
    HRESULT WINAPI GetMixFormat(EXO_WAVEFORMATEX**) override { return E_NOTIMPL; }
    HRESULT WINAPI GetDevicePeriod(int64_t* normal,int64_t* minimum) override {
        *normal=100000; *minimum=30000; return S_OK;
    }
    HRESULT WINAPI Start() override { return fault==StartStream ? AUDCLNT_E_RESOURCES_INVALIDATED : S_OK; }
    HRESULT WINAPI Stop() override { return S_OK; }
    HRESULT WINAPI Reset() override { return S_OK; }
    HRESULT WINAPI SetEventHandle(HANDLE) override { return E_NOTIMPL; }
    HRESULT WINAPI GetService(REFIID id,void** out) override {
        if (clockMode && GuidEq(id,IID_AmeAudioClock)) { AddRef(); *out=static_cast<AmeDeviceClock*>(this); return S_OK; }
        if (!GuidEq(id,IID_IAudioRenderClient)) return E_NOINTERFACE;
        if (fault==Service) return AUDCLNT_E_DEVICE_INVALIDATED;
        AddRef();
        *out=static_cast<IAudioRenderClientExact*>(this); return S_OK;
    }
    HRESULT WINAPI GetBuffer(UINT n,BYTE** bytes) override {
        if (fault==Acquire) return AUDCLNT_E_DEVICE_INVALIDATED;
        if (n>256) return AUDCLNT_E_BUFFER_TOO_LARGE;
        *bytes=packet; return S_OK;
    }
    HRESULT WINAPI ReleaseBuffer(UINT,DWORD) override { return fault==Submit ? AUDCLNT_E_DEVICE_INVALIDATED : S_OK; }
};

static int clientChecks(IUnknownExact* device) {
    for (UINT step=TestAudio::Service;step<=TestAudio::Size;++step) {
        const UINT lost=g_timeline.audioLost, recovered=g_timeline.audioRecovered;
        TestAudio fake;
        auto* client=new ExoAudioClient(&fake,device,23);
        EXO_WAVEFORMATEX pcm={1,2,48000,192000,4,16,0};
        REQUIRE(SUCCEEDED(client->Initialize(1,0,120000,0,&pcm,nullptr)));
        REQUIRE(g_exoAudioExclActiveCount==1);
        fake.fault=(TestAudio::Fault)step;
        IAudioRenderClientExact* render=nullptr;
        HRESULT hr=client->GetService(IID_IAudioRenderClient,(void**)&render);
        UINT n=0;
        if (SUCCEEDED(hr)) hr=client->Start();
        if (SUCCEEDED(hr)) hr=client->GetCurrentPadding(&n);
        if (SUCCEEDED(hr)) hr=client->GetBufferSize(&n);
        BYTE* dest=nullptr;
        if (SUCCEEDED(hr)) hr=render->GetBuffer(256,&dest);
        if (SUCCEEDED(hr)) {
            REQUIRE(dest);
            memset(dest,0,1024);
            hr=render->ReleaseBuffer(256,AUDCLNT_BUFFERFLAGS_SILENT);
        }
        REQUIRE(g_timeline.audioLost==lost+1 && !g_exoAudioExclActiveCount);
        if (device) {
            REQUIRE(SUCCEEDED(hr) && n==1024);
            UINT64 end=GetTickCount64()+2500;
            while (g_timeline.audioRecovered==recovered && GetTickCount64()<end) {
                REQUIRE(SUCCEEDED(client->GetCurrentPadding(&n)) && n<=1024);
                if (n<=768) {
                    REQUIRE(SUCCEEDED(render->GetBuffer(256,&dest)) && dest);
                    memset(dest,0,1024);
                    REQUIRE(SUCCEEDED(render->ReleaseBuffer(256,AUDCLNT_BUFFERFLAGS_SILENT)));
                }
                Sleep(1);
            }
            REQUIRE(g_timeline.audioRecovered==recovered+1 && g_timeline.audioActive==1);
            REQUIRE(SUCCEEDED(client->Stop()) && SUCCEEDED(client->Reset()));
        } else REQUIRE(FAILED(hr) && g_timeline.audioRecovered==recovered);
        // Deliberately release the owner first. A retained render service
        // must keep its session alive until the last service reference drops.
        REQUIRE(client->Release()==(render?1u:0u));
        if (render) REQUIRE(!render->Release());
        REQUIRE(!fake.refs && !g_timeline.audioActive);
    }
    return 0;
}

static HANDLE gate,scanning;
static void WINAPI fakeGuid(GUID*) {}
static HANDLE WINAPI slowScan(const GUID*,LPCWSTR,HWND,DWORD) {
    SetEvent(scanning);
    WaitForSingleObjectEx(gate,8000,FALSE);
    return nullptr;
}

static bool awaitInput(UINT button,UINT touch,bool online) {
    UINT64 end=GetTickCount64()+1000;
    do {
        AmePulseInput in={};
        if (AmePulseReadEx(&in,sizeof(in),0) && in.btn_mask==button && in.touch_mask==touch &&
            !!(in.active_buses&AME_BUS_HID_ADX)==online) return true;
        Sleep(1);
    } while (GetTickCount64()<end);
    return false;
}

static int inputChecks() {
    // Real OVERLAPPED Windows IO with a local pipe standing in for the USB
    // interrupt endpoint. Device discovery is deliberately blocked on a gate.
    using NewPipe=HANDLE(WINAPI*)(LPCWSTR,DWORD,DWORD,DWORD,DWORD,DWORD,DWORD,void*);
    HMODULE kernel=GetModuleHandleW(L"kernel32.dll");
    auto createPipe=(NewPipe)GetProcAddress(kernel,"CreateNamedPipeW");
    using Handles=BOOL(WINAPI*)(HANDLE,DWORD*);
    auto handles=(Handles)GetProcAddress(kernel,"GetProcessHandleCount");
    REQUIRE(createPipe && handles);
    static AmePulseShm fake={};
    g_pulseShm=&fake;
    g_pulseHidApisLoaded=2;
    g_fnHidGuid=fakeGuid;
    g_fnSetupClassDevs=slowScan;
    gate=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    scanning=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    AmePulseConfigure(0,1,nullptr,0,nullptr,0);
    DWORD startHandles=0;
    for (unsigned pass=0;pass<16;++pass) {
        ResetEvent(gate); ResetEvent(scanning);
        REQUIRE(AmePulseEnsureStarted());
        REQUIRE(!WaitForSingleObjectEx(scanning,1000,FALSE));
        auto& slot=g_hidPorts[0];
        REQUIRE(slot.owner.load()==AmePort::Empty);
        char ascii[96]={}; wchar_t name[96]={};
        wsprintfA(ascii,"\\\\.\\pipe\\ame-local-%u-%u",GetCurrentProcessId(),pass);
        for (UINT i=0;ascii[i];++i) name[i]=ascii[i];
        auto& io=slot.io;
        // Inbound, first instance, message type, local clients only.
        io.hDev=createPipe(name,1u|FILE_FLAG_OVERLAPPED|0x80000u,4u|2u|8u,1,0,4096,0,nullptr);
        REQUIRE(io.hDev!=(HANDLE)(intptr_t)-1);
        HANDLE out=CreateFileW(name,GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
        REQUIRE(out!=(HANDLE)(intptr_t)-1);
        io.hEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        io.in_len=8; io.kind=1;
        slot.owner.publish(AmePort::Online);
        SetEvent(g_inputWake);
        REQUIRE(awaitInput(0,0,true));
        AmePulseOutput colors={};
        colors.btn_rgb[1][1]=63;
        REQUIRE(AmePulseWriteLed(&colors,sizeof(colors)));
        const UINT presses=g_timeline.buttonSamples, touches=g_timeline.touchSamples;
        BYTE report[8]={1,1,0,0,0,0,1,0};
        DWORD sent=0;
        REQUIRE(WriteFile(out,report,8,&sent,nullptr) && sent==8);
        report[1]=report[6]=0;
        REQUIRE(WriteFile(out,report,8,&sent,nullptr) && sent==8);
        REQUIRE(awaitInput(1,1,true));
        UINT64 end=GetTickCount64()+1000;
        while (g_hidReports<pass*3+2 && GetTickCount64()<end) Sleep(1);
        REQUIRE(g_hidReports==pass*3+2);
        REQUIRE(g_timeline.buttonSamples==presses && g_timeline.touchSamples==touches);
        AmePulseInput in={};
        REQUIRE(AmePulseReadEx(&in,sizeof(in),AME_PULSE_CONSUME_BTN) && in.btn_mask==1);
        REQUIRE(awaitInput(0,1,true));
        REQUIRE(g_timeline.buttonSamples==presses+1 && g_timeline.touchSamples==touches);
        REQUIRE(AmePulseReadEx(&in,sizeof(in),AME_PULSE_CONSUME_TOUCH) && in.touch_mask==1);
        REQUIRE(awaitInput(0,0,true) && g_timeline.touchSamples==touches+1);
        report[1]=report[6]=2;
        REQUIRE(WriteFile(out,report,8,&sent,nullptr) && sent==8);
        REQUIRE(awaitInput(2,2,true));
        CloseHandle(out);
        REQUIRE(awaitInput(0,0,false));
        REQUIRE(slot.owner.load()==AmePort::Detached && g_timeline.hidRemoved==pass+1);
        if (pass==2) {
            REQUIRE(!AmePulseStop());
            REQUIRE(!AmePulseReadEx(&in,sizeof(in),0));
            REQUIRE(!AmePulseWriteLed(&colors,sizeof(colors)));
            SetEvent(gate);
            REQUIRE(!WaitForSingleObjectEx(g_pulseThread,1000,FALSE));
            REQUIRE(AmePulseEnsureStarted());
        } else SetEvent(gate);
        REQUIRE(AmePulseStop());
        REQUIRE(!g_pulseThread && !g_inputWake && !g_serviceWake && !fake.host_pid);
        REQUIRE(slot.owner.load()==AmePort::Empty && !g_touchTime.pending && !g_buttonTime.pending);
        DWORD count=0;
        REQUIRE(handles(GetCurrentProcess(),&count));
        if (pass==3) startHandles=count;
        if (pass>3) REQUIRE(count<=startHandles+1);
    }
    CloseHandle(gate); CloseHandle(scanning);
    REQUIRE(AmePulseStop());
    return 0;
}

static bool playerHas(UINT player,UINT button,UINT touch) {
    UINT64 end=GetTickCount64()+1000;
    do {
        AmePulseInput in={};
        if (AmePulseReadPlayer(player,&in,sizeof(in),0) && in.btn_mask==button && in.touch_mask==touch) return true;
        Sleep(1);
    } while (GetTickCount64()<end);
    return false;
}

// Two controllers, two players: seats, then real reads on two pipes.
static int seatChecks() {
    using NewPipe=HANDLE(WINAPI*)(LPCWSTR,DWORD,DWORD,DWORD,DWORD,DWORD,DWORD,void*);
    auto createPipe=(NewPipe)GetProcAddress(GetModuleHandleW(L"kernel32.dll"),"CreateNamedPipeW");
    REQUIRE(createPipe);
    const wchar_t* pads[3]={L"pad-a",L"pad-b",L"pad-c"};
    auto online=[&](int port,const wchar_t* path) {
        for (int k=0;k<511;k++) if (!(g_hidPorts[port].path[k]=path[k])) break;
        g_hidPorts[port].owner.publish(AmePort::Online);
    };
    auto gone=[](int port) { g_hidPorts[port].owner.publish(AmePort::Empty); g_hidPorts[port].path[0]=0; };
    // One player: every controller is player 1's, as before.
    REQUIRE(AmePulseSeat(pads[0])==0 && AmePulseSeat(pads[1])==0);
    AmePulseSetPlayers(2);
    REQUIRE(AmePulseSeat(pads[0])==0); online(0,pads[0]);
    REQUIRE(AmePulseSeat(pads[1])==1); online(1,pads[1]);
    // Unplugged and back in either order: same seats.
    gone(0); REQUIRE(AmePulseSeat(pads[0])==0);
    gone(1); REQUIRE(AmePulseSeat(pads[1])==1 && AmePulseSeat(pads[0])==0);
    // A different controller takes the seat that is free, not the occupied one.
    online(0,pads[0]);
    REQUIRE(AmePulseSeat(pads[2])==1);
    gone(0);

    gate=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    scanning=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    REQUIRE(AmePulseEnsureStarted());
    REQUIRE(!WaitForSingleObjectEx(scanning,1000,FALSE));
    HANDLE out[2]={};
    for (int p=0;p<2;++p) {
        char ascii[96]={}; wchar_t name[96]={};
        wsprintfA(ascii,"\\\\.\\pipe\\ame-seat-%u-%u",GetCurrentProcessId(),p);
        for (UINT i=0;ascii[i];++i) name[i]=ascii[i];
        auto& slot=g_hidPorts[p];
        slot.player=p;
        slot.io.hDev=createPipe(name,1u|FILE_FLAG_OVERLAPPED|0x80000u,4u|2u|8u,1,0,4096,0,nullptr);
        REQUIRE(slot.io.hDev!=(HANDLE)(intptr_t)-1);
        out[p]=CreateFileW(name,GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
        REQUIRE(out[p]!=(HANDLE)(intptr_t)-1);
        slot.io.hEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        slot.io.in_len=8; slot.io.kind=1;
        slot.owner.publish(AmePort::Online);
    }
    SetEvent(g_inputWake);
    auto send=[&](int p,BYTE touch,BYTE button) {
        BYTE report[8]={1,touch,0,0,0,0,button,0};
        DWORD sent=0;
        return WriteFile(out[p],report,8,&sent,nullptr) && sent==8;
    };
    AmePulseInput in={};
    // Each controller reaches its own player, also while both hold something.
    REQUIRE(send(1,2,4) && playerHas(1,4,2) && playerHas(0,0,0));
    REQUIRE(send(0,1,1) && playerHas(0,1,1) && playerHas(1,4,2));
    // One player's reads never use up the other's short tap.
    REQUIRE(send(0,0,0) && send(1,0,0));
    REQUIRE(AmePulseReadPlayer(0,&in,sizeof(in),AME_PULSE_CONSUME_ALL) && AmePulseReadPlayer(1,&in,sizeof(in),AME_PULSE_CONSUME_ALL));
    REQUIRE(playerHas(0,0,0) && playerHas(1,0,0));
    REQUIRE(send(0,0,8) && send(0,0,0) && send(1,0,16) && send(1,0,0) && playerHas(0,8,0) && playerHas(1,16,0));
    REQUIRE(AmePulseReadPlayer(1,&in,sizeof(in),AME_PULSE_CONSUME_BTN) && in.btn_mask==16);
    REQUIRE(playerHas(1,0,0) && playerHas(0,8,0));
    REQUIRE(AmePulseReadPlayer(0,&in,sizeof(in),AME_PULSE_CONSUME_BTN) && in.btn_mask==8);
    // Lights: writing 2P's leaves 1P's alone.
    AmePulseOutput a={},b={};
    a.btn_rgb[0][0]=10; b.btn_rgb[0][0]=20;
    REQUIRE(AmePulseWriteLedPlayer(0,&a,sizeof(a),AME_LED_MASK_ALL) && AmePulseWriteLedPlayer(1,&b,sizeof(b),AME_LED_MASK_ALL));
    REQUIRE(g_pulseOutState[0].btn_rgb[0][0]==10 && g_pulseOutState[1].btn_rgb[0][0]==20);
    // Pulling out 2P's controller lets go of 2P's buttons only.
    REQUIRE(send(0,0,2) && send(1,0,32) && playerHas(0,2,0) && playerHas(1,32,0));
    REQUIRE(AmePulseReadPlayer(0,&in,sizeof(in),AME_PULSE_CONSUME_ALL) && AmePulseReadPlayer(1,&in,sizeof(in),AME_PULSE_CONSUME_ALL));
    CloseHandle(out[1]);
    REQUIRE(playerHas(1,0,0) && playerHas(0,2,0));
    CloseHandle(out[0]);
    SetEvent(gate);
    REQUIRE(AmePulseStop());
    CloseHandle(gate); CloseHandle(scanning);
    AmePulseSetPlayers(1);
    return 0;
}

// Optional hardware test. Invalidate only our own test stream, never disable
// a device. The real recovery path must reopen the same ID and submit zeros.
extern "C" void WINAPI ExitProcess(UINT);
static void stage(const char* msg) {
    using Std=HANDLE(WINAPI*)(DWORD);
    auto standard=(Std)GetProcAddress(GetModuleHandleW(L"kernel32.dll"),"GetStdHandle");
    DWORD len=0,written=0;
    while (msg[len]) ++len;
    if (standard) WriteFile(standard((DWORD)-11),msg,len,&written,nullptr);
}

static int silentEndpoint() {
    REQUIRE(LoadLibraryW(L"ole32.dll"));
    AmeAudioApartment com;
    REQUIRE(com.open());
    IUnknownExact* all=nullptr;
    REQUIRE(SUCCEEDED(com.create(CLSID_MMDeviceEnumerator,nullptr,23,IID_IMMDeviceEnumerator,(void**)&all)));
    using Default=HRESULT(WINAPI*)(void*,UINT,UINT,IUnknownExact**);
    IUnknownExact* device=nullptr;
    REQUIRE(SUCCEEDED(((Default)GetVTable(all)[4])(all,0,0,&device)) && device);
    all->Release();
    g_origMMDeviceActivate=(PFN_MMDevice_Activate)GetVTable(device)[3];
    stage("Endpoint selected\n");
    int err=clientChecks(device); if (err) return err;
    stage("Recovered from six WASAPI failure points\n");
    AmeAudioRecovery* worker=nullptr;
    auto before=g_audioWrites;
    const auto recoveries=g_timeline.audioRecovered;
    {
        AmeAudioStream test;
        EXO_WAVEFORMATEX pcm={1,2,48000,192000,4,16,0};
        test.prepare(device,pcm,1024);
        device->Release();
        REQUIRE(test.capacity==1024);
        test.play(true);
        stage("Simulating loss on test stream\n");
        REQUIRE(test.error(AUDCLNT_E_DEVICE_INVALIDATED));
        auto* output=test.fallback();
        stage("Waiting for real writes\n");
        REQUIRE(output);
        UINT64 end=GetTickCount64()+5000;
        while (g_audioWrites-before<20 && GetTickCount64()<end) {
            if (output->padding()<=768) {
                BYTE* packet=nullptr;
                REQUIRE(SUCCEEDED(output->acquire(256,&packet)) && packet);
                REQUIRE(SUCCEEDED(output->write(256,true)));
            }
            Sleep(1);
        }
        REQUIRE(g_audioWrites-before>=20 && g_timeline.audioRecovered==recoveries+1);
        REQUIRE(g_timeline.audioWrite>0 && g_timeline.audioActive==1);
        stage("Real audio writes complete\n");
        test.play(false);
        REQUIRE(!g_timeline.audioActive && !output->padding());
        worker=output;
        AtomicInc(&worker->refs);
    }
    UINT64 end=GetTickCount64()+3000;
    while (__atomic_load_n(&worker->refs,__ATOMIC_ACQUIRE)!=1 && GetTickCount64()<end) Sleep(1);
    REQUIRE(worker->refs==1);
    worker->release();
    stage("Endpoint and recovery thread released\n");
    return 0;
}


static int eventChecks() {
    REQUIRE(AmeHundredNsToQpc(9000000000001234ull,10000000)==9000000000001234ll);
    REQUIRE(AmeHundredNsToQpc(20000000,3579545)==7159090);
    REQUIRE(!AmeHundredNsToQpc(1,0));
    REQUIRE(AmeUnitsToUs(96000,48000)==2000000);
    REQUIRE(AmeUnitsToUs(123000,1000000000)==123);
    REQUIRE(AmeUnitsToUs(1,0)==0);
    AmeTraceOpen();
    auto* v=g_traceView;
    REQUIRE(v && v->magic==0x31454D41 && v->pid==GetCurrentProcessId() && v->width==48);
    REQUIRE(!v->latest && !v->lost && v->start>0);
    for(UINT i=0;i<AmeTraceCapacity+3;++i) AmeRecord(AmeTick,AmeNowQpc(),0,i,5u);
    REQUIRE(v->latest==AmeTraceCapacity+3 && !v->lost);
    REQUIRE(v->items[2].sequence==v->latest && v->items[2].a==AmeTraceCapacity+2);
    AmeMarkFrame(AmePosition,100,100,100,100);
    AmeMarkFrame(AmeEmptyAudio,100,100,100,100);
    REQUIRE(v->latest==AmeTraceCapacity+3); // public marker can't forge device observations
    v->items[3].sequence=(1ull<<63)|4;
    AmeRecord(AmeTick,AmeNowQpc());
    REQUIRE(v->lost==1 && v->latest==AmeTraceCapacity+3);
    AmeRecord(AmeTick,AmeNowQpc());
    REQUIRE(v->latest==AmeTraceCapacity+5);
    v->items[3].sequence=4;
    REQUIRE(AmeMiB(1048575)==0 && AmeMiB(1048576)==1 && AmeMiB(UINT64_MAX)==UINT32_MAX);
    AmeSampleHealth();
    auto& stats=v->items[(v->latest-1)&(AmeTraceCapacity-1)];
    REQUIRE(stats.kind==AmeMemory && stats.a!=UINT32_MAX && stats.b!=UINT32_MAX);
    REQUIRE(stats.c!=UINT32_MAX && stats.d!=UINT32_MAX && stats.at>0);

    uint64_t used=0,limit=0;
    REQUIRE(!AmeQueryVideoBudget(&used,&limit));
    g_videoUsed=500;g_videoBudget=4096;g_videoSample=AmeNowQpc();
    REQUIRE(AmeQueryVideoBudget(&used,&limit) && used==500 && limit==4096);
    g_videoSample-=g_qpcFreq*9;
    REQUIRE(!AmeQueryVideoBudget(&used,&limit));
    g_videoSample=0;
    AmeMarkFrame(AmeSong,1,0,0,0);REQUIRE(g_inSong==1);
    AmeMarkFrame(AmeSong,3,0,0,0);REQUIRE(g_inSong==1);
    AmeMarkFrame(AmeSong,0,0,0,0);REQUIRE(!g_inSong);
    return 0;
}

// A timestamp may be delivered later than the frame it measures. S_FALSE,
// errors and disjoint periods must never be interpreted as fast GPU work.
struct TimestampDevice {
    void** table;
    HRESULT result;
    BOOL discontinuity;
    bool flush;
    UINT marks;
    IUnknownExact* begin;
    static void WINAPI mark(void* context,IUnknownExact*) {
        ++((TimestampDevice*)context)->marks;
    }
    static HRESULT WINAPI read(void* context,IUnknownExact* query,void* dst,UINT size,UINT flags) {
        auto* self=(TimestampDevice*)context;
        if(flags!=1) self->flush=true;
        if(self->result!=S_OK)return self->result;
        if(size==sizeof(AmeGpuMetrics::Disjoint))
            *(AmeGpuMetrics::Disjoint*)dst={1000000000ull,self->discontinuity,0};
        else if(size==sizeof(uint64_t))
            *(uint64_t*)dst=query==self->begin ? 114500ull : 237500ull;
        else return E_INVALIDARG;
        return S_OK;
    }
};

static int gpuChecks() {
    void* table[30]={};
    table[27]=(void*)TimestampDevice::mark;table[28]=(void*)TimestampDevice::mark;
    table[29]=(void*)TimestampDevice::read;
    TimestampDevice fake={table,S_FALSE,FALSE,false,0,nullptr};
    auto* ctx=(IUnknownExact*)&fake;
    AmeGpuMetrics gpu;
    gpu.window=(IUnknownExact*)&fake.table;
    gpu.a=fake.begin=(IUnknownExact*)&fake.begin;
    gpu.b=(IUnknownExact*)&fake.marks;
    auto mark=[&](UINT n){gpu.begin(ctx,n,true);gpu.end(ctx);};
    uint64_t start=g_traceView->latest;
    mark(1);mark(2);
    REQUIRE(gpu.pending && fake.marks==4 && g_traceView->latest==start);
    fake.result=S_OK; mark(3);
    REQUIRE(!gpu.pending && g_traceView->latest==start+1);
    auto& item=g_traceView->items[start&(AmeTraceCapacity-1)];
    REQUIRE(item.kind==AmeGpu && item.a==1 && item.b==123);
    fake.discontinuity=TRUE;
    mark(9);mark(10);
    REQUIRE(!gpu.pending && fake.marks==8 && g_traceView->latest==start+1);
    fake.result=E_INVALIDARG;
    mark(17);mark(18);mark(25);
    REQUIRE(gpu.failed && !fake.flush && fake.marks==12 && !gpu.pending);
    return 0;
}

static int clockChecks() {
    for(UINT step=0;step<=3;++step) {
        TestAudio fake;
        fake.clockMode=step;
        auto* client=new ExoAudioClient(&fake,nullptr,23);
        EXO_WAVEFORMATEX pcm={1,2,48000,192000,4,16,0};
        REQUIRE(SUCCEEDED(client->Initialize(1,0,120000,0,&pcm,nullptr)));
        IAudioRenderClientExact* render=nullptr;
        REQUIRE(SUCCEEDED(client->GetService(IID_IAudioRenderClient,(void**)&render)));
        UINT64 start=g_traceView->latest;
        REQUIRE(SUCCEEDED(client->Start()));
        BYTE* dst=nullptr;
        REQUIRE(SUCCEEDED(render->GetBuffer(128,&dst)) && dst);
        REQUIRE(SUCCEEDED(render->ReleaseBuffer(128,AUDCLNT_BUFFERFLAGS_SILENT)));
        if (step==0||step==3) REQUIRE(g_traceView->latest==start);
        else {
            REQUIRE(g_traceView->latest==start+1);
            auto& item=g_traceView->items[start&(AmeTraceCapacity-1)];
            if(step==1) REQUIRE(item.kind==AmePosition && item.b==2500000 && item.c==0 && item.d==128 && item.related!=0);
            else REQUIRE(item.kind==AmeStream && item.b==1);
        }
        // A missing device clock does not invalidate the client's own padding.
        UINT n=0;
        const UINT total=g_audioEmptyPolls;
        const auto before=g_traceView->latest;
        REQUIRE(client->GetCurrentPadding(&n)==S_OK && n==480 && g_traceView->latest==before);
        const auto ownStamp=g_timeline.audioWrite;
        AmeAudioSubmitted(1); // interleaved write on a different client
        fake.padding=0;
        fake.paddingStatus=S_FALSE;
        REQUIRE(client->GetCurrentPadding(&n)==S_FALSE && !n && g_traceView->latest==before);
        fake.paddingStatus=E_FAIL;
        REQUIRE(client->GetCurrentPadding(&n)==E_FAIL && g_traceView->latest==before);
        fake.paddingStatus=S_OK;
        REQUIRE(g_audioEmptyPolls==total);
        for (UINT i=1;i<=2;++i) {
            REQUIRE(client->GetCurrentPadding(&n)==S_OK && !n && g_traceView->latest==before+i);
            const auto& item=g_traceView->items[(before+i-1)&(AmeTraceCapacity-1)];
            REQUIRE(item.kind==AmeEmptyAudio && item.a && item.b==total+i && item.related==ownStamp && item.at>=ownStamp);
            if (step==1 || step==2) REQUIRE(g_traceView->items[start&(AmeTraceCapacity-1)].a==item.a);
        }
        fake.padding=32;
        REQUIRE(client->GetCurrentPadding(&n)==S_OK && n==32 && g_traceView->latest==before+2);
        fake.padding=0;
        REQUIRE(client->GetCurrentPadding(&n)==S_OK && !n && g_traceView->latest==before+3);
        REQUIRE(SUCCEEDED(client->Stop()));
        REQUIRE(client->GetCurrentPadding(&n)==S_OK && !n && g_traceView->latest==before+3);
        REQUIRE(SUCCEEDED(client->Reset()) && SUCCEEDED(client->Start()));
        REQUIRE(client->GetCurrentPadding(&n)==S_OK && !n && g_traceView->latest==before+4);
        REQUIRE(g_traceView->items[(before+3)&(AmeTraceCapacity-1)].related==0);
        REQUIRE(g_audioEmptyPolls==total+4);
        REQUIRE(SUCCEEDED(client->Stop()));
        REQUIRE(client->Release()==1u && !render->Release());
        REQUIRE(!fake.refs && !g_timeline.audioActive && !g_exoAudioExclActiveCount);
    }
    return 0;
}

static int runChecks() {
    LARGE_INTEGER freq={};
    REQUIRE(QueryPerformanceFrequency(&freq) && freq.QuadPart>0);
    g_qpcFreq=freq.QuadPart;
    int err=stateChecks(); if (err) return err;
    err=displayChecks(); if (err) return err;
    err=audioChecks(); if (err) return err;
    err=clientChecks(nullptr); if (err) return err;
    err=inputChecks(); if (err) return err;
    err=seatChecks(); if (err) return err;
    err=eventChecks(); if (err) return err;
    err=gpuChecks(); if (err) return err;
    err=clockChecks(); if (err) return err;
    wchar_t silent[4]={};
    if (GetEnvironmentVariableW(L"AME_CHECK_SILENT_ENDPOINT",silent,4)==1 && silent[0]==L'1')
        return silentEndpoint();
    return 0;
}

static DWORD WINAPI expireTest(void*) {
    Sleep(25000);
    ExitProcess(25000);
    return 0;
}

extern "C" void checkFlow() {
    HANDLE timeout=CreateThread(nullptr,0,expireTest,nullptr,0,nullptr);
    if (!timeout) ExitProcess(25001);
    CloseHandle(timeout);
    int result=runChecks();
    ExitProcess(result); // no CRT to call ExitProcess after COM enters its thread pool
}
