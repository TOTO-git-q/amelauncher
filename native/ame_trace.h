#pragma once
// Short-lived local diagnostic history. One mapping per process; no disk IO,
// object pointers, control IDs, raw reports, scores, network or account data.
// The producer never reads commands, indices or lengths from shared memory.
enum AmeTraceKind : uint32_t {
    AmeUpdate=1, AmeVisit=2, AmeSong=3, AmeCollection=4, AmeTick=5, AmeNoteClock=6, AmeWork=7, AmeMemory=8,
    AmePresent=10, AmeGpu=11, AmeRefresh=12, AmeRotate=13, AmeCpu=14, AmeDeadline=15, AmePortalParts=16,
    AmePosition=20, AmeStream=21, AmeEmptyAudio=22, AmeEdge=30, AmeButton=31, AmeTouch=32, AmeHidGap=33, AmeHidCounter=34
};
struct AmeTraceItem {
    uint64_t sequence;
    int64_t at, related;
    uint32_t kind, a, b, c, d, e;
};
static constexpr uint32_t AmeTraceCapacity=65536;
struct AmeTraceView {
    uint32_t magic, version, width, capacity;
    uint64_t frequency, latest, lost;
    uint32_t pid, reserved;
    uint64_t start, unused;
    AmeTraceItem items[AmeTraceCapacity];
};
static_assert(sizeof(AmeTraceItem)==48 && sizeof(AmeTraceView)==64+48*AmeTraceCapacity,"trace wire layout");
static AmeTraceView* g_traceView=nullptr;
static HANDLE g_traceHandle=nullptr;
static uint64_t g_traceIndex=0;
static void AmeTraceOpen() {
    if (g_traceHandle) return;
    const DWORD pid=GetCurrentProcessId();
    wchar_t name[64]=L"Local\\AmeFrames.";
    wchar_t suffix[16]={};
    uint32_t n=0, end=0;
    for (DWORD x=pid;x;x/=10) suffix[n++]=(wchar_t)(L'0'+x%10);
    while (name[end]) ++end;
    while(n) name[end++]=suffix[--n];
    HANDLE handle=CreateFileMappingW((HANDLE)(intptr_t)-1,nullptr,PAGE_READWRITE,0,sizeof(AmeTraceView),name);
    if (!handle) return;
    if (GetLastError()==183) { CloseHandle(handle); return; }
    auto* view=(AmeTraceView*)MapViewOfFile(handle,2,0,0,sizeof(AmeTraceView));
    if (!view) { CloseHandle(handle); return; }
    // The kernel owns this one handle/view for the lifetime of the process.
    // Do not unmap from a loader or Unity callback while workers are running.
    g_traceHandle=handle;
    view->version=1;
    view->width=sizeof(AmeTraceItem);
    view->capacity=AmeTraceCapacity;
    view->frequency=(uint64_t)g_qpcFreq;
    view->pid=pid;
    view->start=AmeNowQpc();
    __atomic_store_n(&view->magic,0x31454D41u,__ATOMIC_RELEASE);
    __atomic_store_n(&g_traceView,view,__ATOMIC_RELEASE);
}

static void AmeRecord(uint32_t kind, int64_t at, int64_t related=0,
        uint32_t a=0, uint32_t b=0, uint32_t c=0, uint32_t d=0, uint32_t e=0) {
    auto* view=__atomic_load_n(&g_traceView,__ATOMIC_ACQUIRE);
    if (!view) return;
    const uint64_t id=__atomic_add_fetch(&g_traceIndex,1ull,__ATOMIC_RELAXED);
    const uint64_t writing=1ull<<63;
    auto& item=view->items[(id-1)&(AmeTraceCapacity-1)];
    uint64_t previous=__atomic_load_n(&item.sequence,__ATOMIC_ACQUIRE);
    if (previous>=id || !__atomic_compare_exchange_n(&item.sequence,&previous,id|writing,false,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED)) {
        // A stalled writer must not cause another thread to spin or wait.
        __atomic_fetch_add(&view->lost,1ull,__ATOMIC_RELAXED);
        return;
    }
    item.at=at; item.related=related; item.kind=kind;
    item.a=a; item.b=b; item.c=c; item.d=d; item.e=e;
    __atomic_store_n(&item.sequence,id,__ATOMIC_RELEASE);
    // Publish monotonically even when an old writer was descheduled.
    uint64_t observed=__atomic_load_n(&view->latest,__ATOMIC_RELAXED);
    for (int attempt=0; attempt<4 && observed<id; ++attempt)
        if (__atomic_compare_exchange_n(&view->latest,&observed,id,false,__ATOMIC_RELEASE,__ATOMIC_RELAXED)) break;
}

static int64_t AmeHundredNsToQpc(uint64_t t, uint64_t hz) {
    if (!t || !hz || hz>10000000000ULL || t/10000000ULL > 0x7FFFFFFFFFFFFFFFULL/hz-1) return 0;
    return (int64_t)((t/10000000ULL)*hz+(t%10000000ULL)*hz/10000000ULL);
}

static uint64_t AmeUnitsToUs(uint64_t t, uint64_t hz) {
    if (!hz || hz>1000000000000ULL || t/hz>UINT64_MAX/1000000ULL-1) return 0;
    return (t/hz)*1000000ULL + (t%hz)*1000000ULL/hz;
}

// The service worker samples once per scan, never on the game thread, HID
// reader or audio callback. Counters cover this process plus system headroom.
// A page fault may be soft. The sample cannot diagnose disk traffic.
struct AmeMemoryStatus {
    DWORD length, load;
    uint64_t totalPhys, availPhys, totalCommit, availCommit, totalVirtual, availVirtual, extended;
};
struct AmeProcessMemory {
    DWORD size, faults;
    uint64_t peakWorking, working, peakPaged, paged, peakNonPaged, nonPaged, commit, peakCommit, privateBytes;
};
static_assert(sizeof(AmeMemoryStatus)==64 && sizeof(AmeProcessMemory)==80,"x64 memory counters");
static uint32_t AmeMiB(uint64_t bytes) {
    return (bytes>>20)<UINT32_MAX ? (uint32_t)(bytes>>20) : UINT32_MAX;
}
static void AmeSampleHealth() {
    if (!__atomic_load_n(&g_traceView,__ATOMIC_ACQUIRE)) return;
    HMODULE module=GetModuleHandleW(L"kernel32.dll");
    if (!module) return;
    using MemoryInfo=BOOL (WINAPI*)(AmeMemoryStatus*);
    using ProcessInfo=BOOL (WINAPI*)(HANDLE,AmeProcessMemory*,DWORD);
    auto status=(MemoryInfo)GetProcAddress(module,"GlobalMemoryStatusEx");
    auto counters=(ProcessInfo)GetProcAddress(module,"K32GetProcessMemoryInfo");
    AmeMemoryStatus m={};
    m.length=sizeof(m);
    AmeProcessMemory p={};
    p.size=sizeof(p);
    bool system=status && status(&m);
    bool process=counters && counters(GetCurrentProcess(),&p,sizeof(p));
    AmeRecord(AmeMemory,AmeNowQpc(),0,
        system ? AmeMiB(m.availPhys) : UINT32_MAX,system ? AmeMiB(m.availCommit) : UINT32_MAX,
        process ? AmeMiB(p.working) : UINT32_MAX,process ? AmeMiB(p.privateBytes) : UINT32_MAX,
        process ? p.faults : UINT32_MAX);
}
