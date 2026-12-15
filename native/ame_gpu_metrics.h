#pragma once
// Optional D3D11 timestamp pair and DXGI local-segment telemetry. Query
// creation and support checks are per swap chain, never per frame.
static int64_t g_videoSample=0;
static uint64_t g_videoUsed=0, g_videoBudget=0;
static uint32_t g_inSong=0;
struct AmeGpuMetrics {
    struct QueryDesc { UINT type, flags; };
    struct Disjoint { uint64_t frequency; BOOL disjoint; UINT padding; };
    struct Usage { UINT64 budget, used, reservationAvailable, reserved; };
    using Make = HRESULT (WINAPI*)(void*,const QueryDesc*,IUnknownExact**);
    using Mark = void (WINAPI*)(void*,IUnknownExact*);
    using Read = HRESULT (WINAPI*)(void*,IUnknownExact*,void*,UINT,UINT);
    using Adapter = HRESULT (WINAPI*)(void*,IUnknownExact**);
    using GetUsage = HRESULT (WINAPI*)(void*,UINT,UINT,Usage*);

    IUnknownExact *adapter=nullptr, *window=nullptr, *a=nullptr, *b=nullptr;
    uint32_t frame=0;
    bool pending=false, recording=false, failed=false;

    void setup(IUnknownExact* device) {
        if (!device) return;
        static constexpr GUID iid={0x645967A4,0x1392,0x4310,{0xA7,0x98,0x80,0x53,0xCE,0x3E,0x93,0xFD}};
        IUnknownExact *dxgi=nullptr, *base=nullptr;
        if (device->QueryInterface(IID_IDXGIDevice,(void**)&dxgi)==S_OK && dxgi) {
            if (((Adapter)GetVTable(dxgi)[7])(dxgi,&base)==S_OK && base) {
                if (base->QueryInterface(iid,(void**)&adapter)!=S_OK) adapter=nullptr;
                base->Release();
            }
            dxgi->Release();
        }
        // ID3D11Device::CreateQuery. Timestamp = 2, timestamp-disjoint = 3.
        auto make=(Make)GetVTable(device)[24];
        const QueryDesc interval={3,0}, stamp={2,0};
        if (make(device,&interval,&window)!=S_OK || !window ||
            make(device,&stamp,&a)!=S_OK || !a || make(device,&stamp,&b)!=S_OK || !b) failed=true;
    }

    void release() {
        IUnknownExact** list[]={&adapter,&window,&a,&b};
        for (IUnknownExact** p : list) if (*p) { (*p)->Release(); *p=nullptr; }
        __atomic_store_n(&g_videoSample,0,__ATOMIC_RELEASE);
    }

    void budget(uint32_t id) {
        if (!adapter || id%120!=1 || __atomic_load_n(&g_inSong,__ATOMIC_RELAXED)) return;
        Usage local={};
        auto get=(GetUsage)GetVTable(adapter)[14]; // IDXGIAdapter3::QueryVideoMemoryInfo
        if (get(adapter,0,0,&local)==S_OK && local.budget) {
            __atomic_store_n(&g_videoBudget,local.budget,__ATOMIC_RELAXED);
            __atomic_store_n(&g_videoUsed,local.used,__ATOMIC_RELAXED);
            __atomic_store_n(&g_videoSample,AmeNowQpc(),__ATOMIC_RELEASE);
        }
    }

    void begin(IUnknownExact* ctx,uint32_t id,bool detailed) {
        if (failed || !window) return;
        void** vt=GetVTable(ctx);
        if (pending) {
            auto read=(Read)vt[29]; // GetData with DONOTFLUSH. Never wait.
            Disjoint d={};
            uint64_t start=0, stop=0;
            HRESULT hr=read(ctx,window,&d,sizeof(d),1);
            if (hr==S_OK && !d.disjoint && d.frequency) {
                hr=read(ctx,a,&start,sizeof(start),1);
                if (hr==S_OK) hr=read(ctx,b,&stop,sizeof(stop),1);
                if (hr==S_OK && stop>=start)
                    AmeRecord(AmeGpu,AmeNowQpc(),0,frame,(uint32_t)AmeUnitsToUs(stop-start,d.frequency));
            }
            if (hr==S_FALSE) return;
            pending=false;
            if (FAILED(hr)) { failed=true; return; }
        }
        if (id % (detailed ? 8u : 64u) != 1u) return;
        frame=id;
        ((Mark)vt[27])(ctx,window);  // Begin disjoint interval
        ((Mark)vt[28])(ctx,a);       // End timestamp
        recording=true;
    }

    void end(IUnknownExact* ctx) {
        if (!recording) return;
        auto mark=(Mark)GetVTable(ctx)[28];
        mark(ctx,b);
        mark(ctx,window);
        recording=false;
        pending=true;
    }
};
