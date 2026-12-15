// Standalone test of the exact state machine used by the worker. No driver,
// DLL or controller is needed. Exit status identifies the failed invariant.
#include "../native/ame_input_edges.h"
using Wide = unsigned long long;

template<class T>
static bool tapTests(T bit) {
    AmeInputEdges<T> input = {};
    // A tap can start and finish between two polls.
    if (!input.commit(0, input.rising(0, bit) | input.rising(bit, 0))) return false;
    if (input.read(false) != bit || input.read(false) != bit) return false;
    if (input.read(true) != bit || input.read(true) != 0) return false;
    // Repeated reports of the current held value are not new presses.
    if (!input.commit(bit, 0)) return false;
    for (int i = 0; i < 17; ++i) {
        if (input.commit(bit, input.rising(bit, bit))) return false;
        if (input.read(true) != bit) return false;
    }
    if (!input.commit(0, input.rising(bit, 0)) || input.read(true) != 0) return false;
    // A second tap after exactly one low game sample is distinguishable.
    input.commit(bit, bit);
    return input.read(true) == bit;
}

static int exhaustive() {
    // 8 samples. At each boundary: queue, publish+peek, or publish+consume.
    // The oracle tracks transitions without using masks or production helpers.
    for (int data = 0; data < 256; ++data) {
        for (int schedule = 0; schedule < 6561; ++schedule) {
            AmeInputEdges<unsigned> e = {};
            unsigned prev = 0, rises = 0;
            bool wasDown = false, owesTap = false;
            int plan = schedule;
            for (int i = 0; i < 8; ++i) {
                const unsigned bit = (data >> i) & 1u;
                if (bit && !wasDown) owesTap = true;
                wasDown = bit != 0;
                rises |= e.rising(prev, bit);
                prev = bit;
                const int action = plan % 3;
                plan /= 3;
                if (!action) continue;
                e.commit(bit, rises);
                rises = 0;
                if (e.read(action == 2) != unsigned(wasDown || owesTap)) return 10;
                if (action == 2) owesTap = false;
            }
            e.commit(prev, rises);
            if (e.read(true) != unsigned(wasDown || owesTap)) return 11;
            if (e.read(true) != unsigned(wasDown)) return 12;
        }
    }
    return 0;
}

extern "C" int checkEdges() {
    for (int i = 0; i < 34; ++i) if (!tapTests(1ull << i)) return 1;
    for (int i = 0; i < 8; ++i) if (!tapTests(1u << i)) return 2;
    AmeInputEdges<Wide> touch = {};
    AmeInputEdges<unsigned> keys = {};
    touch.commit(1, 1);
    keys.commit(0, 128);
    if (keys.read(true) != 128 || touch.read(false) != 1) return 3;
    if (touch.read(true) != 1 || keys.read(true) != 0) return 4;
    // Slide from zone to zone without leaving a ghost in the previous zone.
    for (unsigned i = 1; i < 34; ++i) {
        const Wide dst = 1ull << i;
        touch.commit(dst, touch.rising(dst >> 1, dst));
        if (touch.read(true) != dst) return 5;
    }
    // Compare the former OR-with-held policy and the new one, same reports.
    unsigned before = 0, after = 0, held = 0;
    for (unsigned n = 0; n < 3; ++n) {
        unsigned level = (n != 1);
        held |= level;
        before = before * 2 + held;
        held = level;
        keys.commit(level, 0);
        after = after * 2 + keys.read(true);
    }
    if (before != 7 || after != 5) return 6;
    return exhaustive();
}
