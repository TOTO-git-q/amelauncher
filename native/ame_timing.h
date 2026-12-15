#pragma once
#include "ame_win32.h"

// All process-local times below use Windows performance-counter ticks. No timer
// is adjusted, and none of the observations feeds back into chart judgement.
static int64_t g_qpcFreq = 10000000;

static int64_t AmeNowQpc() {
    LARGE_INTEGER q = {};
    QueryPerformanceCounter(&q);
    return q.QuadPart;
}

static uint32_t AmeElapsedUs(int64_t first, int64_t last, int64_t hz) {
    if (first <= 0 || first >= last || hz <= 0) return 0;
    const uint64_t delta = (uint64_t)(last-first);
    if (delta > UINT64_MAX/1000000u) return UINT32_MAX;
    const uint64_t us = delta * 1000000u / (uint64_t)hz;
    return us > UINT32_MAX ? UINT32_MAX : (uint32_t)us;
}

#include "ame_trace.h"

// Appended to the existing 64/96 byte status prefixes. A legacy reader gets
// exactly its original prefix. Stamps identify observations, not photons, DAC
// output, raw electrical contacts or a claim of hardware independent flip.
struct AmeTimeline {
    uint32_t version, bytes;
    int64_t sample, frequency;
    int64_t hidReport, buttonRead, touchRead, audioWrite, frameSubmit, displaySample;
    uint32_t buttonSamples, buttonUs, touchSamples, touchUs;
    uint32_t inputOver16, inputOver33, hidAdded, hidRemoved;
    uint32_t audioLost, audioRecovered, audioActive, audioErrors;
    uint32_t displayValid, displayStale, displayBreaks, displayFrames;
    uint32_t displayRefreshes, displayExtra, displayLag, displayLead;
    uint32_t presentFallbacks, displayRecoveries;
};
static_assert(sizeof(AmeTimeline) == 160, "status layout");
static AmeTimeline g_timeline = {};

// The first pending edge in a batch owns the stamp until its channel is read.
// A peek, an idle poll, or another channel's read must not steal the sample.
struct AmeEdgeTime {
    int64_t pending;
    void observe(int64_t when) {
        if (when > 0 && (!pending || when < pending)) pending = when;
    }
    void consume(int64_t now, int64_t& last, uint32_t& count, uint32_t& total) {
        if (!pending || now < pending) return;
        const uint32_t us = AmeElapsedUs(pending, now, g_qpcFreq);
        pending = 0;
        __atomic_store_n(&last, now, __ATOMIC_RELEASE);
        __atomic_fetch_add(&count, 1u, __ATOMIC_RELAXED);
        __atomic_fetch_add(&total, us, __ATOMIC_RELAXED);
        if (us > 16000) __atomic_fetch_add(&g_timeline.inputOver16, 1u, __ATOMIC_RELAXED);
        if (us > 33000) __atomic_fetch_add(&g_timeline.inputOver33, 1u, __ATOMIC_RELAXED);
    }
};

// Bound comparisons to a single continuous swap chain. A stale sample gives
// no information about intermediate frames. Never infer dropped frames here.
// Adjacent samples reveal single refresh intervals at the same base
// query rate as taking one isolated sample in eight. A missed submission
// gets two extra observations to allow for asynchronous completion.
struct AmeRefreshWindow {
    uint32_t remaining=0;
    bool sample(uint32_t frame, uint32_t intervalUs, uint32_t periodUs) {
        if (periodUs && intervalUs > periodUs+periodUs/2) remaining=3;
        if (remaining) { --remaining; return true; }
        return (frame & 15u)<2u;
    }
};
static bool AmeNearDeadline(uint32_t age, uint32_t period) {
    return period>=1000 && period<=50000 && age>=period-period/25 && age<4*period;
}


// Samples describe delivery, not a mode change. On a 120 Hz panel for
// example, a run of 16.7 ms submissions is half speed. Never feed those
// intervals back into the target or allow a sequence to walk it there.
// The display binding, not the moving estimate, resets the reference.
static int64_t AmeTrackPeriod(int64_t mode, int64_t estimate, int64_t interval) {
    if (mode<1000 || mode>50000) return estimate;
    const int64_t band=mode/8;
    if (estimate<mode-band || estimate>mode+band) estimate=mode;
    if (interval<mode-band || interval>mode+band) return estimate;
    return (estimate*15+interval+8)/16;
}

static bool AmeSlowFrame(uint32_t us, uint32_t target) {
    return us>25000 || (target>=1000 && target<=50000 && us>target+target/4);
}

struct AmeRefreshDelta {
    uint32_t presents, refreshes, syncUs;
    bool repeated;
};
struct AmeRefreshTrace {
    uint32_t present, refresh;
    int64_t sync;
    void reset() { present=refresh=0; sync=0; }
    AmeRefreshDelta observe(bool ok, uint32_t p, uint32_t r, int64_t qpc, AmeTimeline& out) {
        AmeRefreshDelta delta={};
        if (!ok || !p || !r) {
            reset();
            __atomic_fetch_add(&out.displayBreaks,1u,__ATOMIC_RELAXED);
            return delta;
        }
        if (p==present && r==refresh) {
            __atomic_fetch_add(&out.displayStale,1u,__ATOMIC_RELAXED);
            delta.repeated=true;
            return delta;
        }
        if (present) {
            if (p>present && p-present<=300 && r>=refresh && r-refresh<=300 && (!sync || !qpc || qpc>=sync)) {
                const uint32_t dp=p-present, dr=r-refresh;
                delta.presents=dp;
                delta.refreshes=dr;
                delta.syncUs=AmeElapsedUs(sync,qpc,g_qpcFreq);
                __atomic_fetch_add(&out.displayValid,1u,__ATOMIC_RELAXED);
                __atomic_fetch_add(&out.displayFrames,dp,__ATOMIC_RELAXED);
                __atomic_fetch_add(&out.displayRefreshes,dr,__ATOMIC_RELAXED);
                if (dp==1 && dr>1) __atomic_fetch_add(&out.displayExtra,dr-1,__ATOMIC_RELAXED);
                if (dr>dp) __atomic_fetch_add(&out.displayLag,dr-dp,__ATOMIC_RELAXED);
                if (dp>dr) __atomic_fetch_add(&out.displayLead,dp-dr,__ATOMIC_RELAXED);
            } else __atomic_fetch_add(&out.displayBreaks,1u,__ATOMIC_RELAXED);
        }
        present=p;
        refresh=r;
        sync=qpc;
        if (qpc>0) __atomic_store_n(&out.displaySample,qpc,__ATOMIC_RELEASE);
        return delta;
    }
};

// The legacy public structure is only four-byte aligned. Do not cast a
// caller's extension to a struct containing aligned 64-bit members.
static AmeTimeline AmeReadTimeline() {
    AmeTimeline result={};
    result.version=1;
    result.bytes=sizeof(result);
    result.frequency=g_qpcFreq;
#define AME_SAMPLE(field) result.field=__atomic_load_n(&g_timeline.field,__ATOMIC_ACQUIRE)
    AME_SAMPLE(hidReport); AME_SAMPLE(buttonRead); AME_SAMPLE(touchRead);
    AME_SAMPLE(audioWrite); AME_SAMPLE(frameSubmit); AME_SAMPLE(displaySample);
    AME_SAMPLE(buttonSamples); AME_SAMPLE(buttonUs); AME_SAMPLE(touchSamples); AME_SAMPLE(touchUs);
    AME_SAMPLE(inputOver16); AME_SAMPLE(inputOver33); AME_SAMPLE(hidAdded); AME_SAMPLE(hidRemoved);
    AME_SAMPLE(audioLost); AME_SAMPLE(audioRecovered); AME_SAMPLE(audioActive); AME_SAMPLE(audioErrors);
    AME_SAMPLE(displayValid); AME_SAMPLE(displayStale); AME_SAMPLE(displayBreaks);
    AME_SAMPLE(displayFrames); AME_SAMPLE(displayRefreshes); AME_SAMPLE(displayExtra);
    AME_SAMPLE(displayLag); AME_SAMPLE(displayLead);
    AME_SAMPLE(presentFallbacks); AME_SAMPLE(displayRecoveries);
#undef AME_SAMPLE
    result.sample=AmeNowQpc();
    return result;
}
