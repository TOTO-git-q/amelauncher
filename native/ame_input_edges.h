#pragma once

// One consumer per channel. Call commit/read under the input lock. The worker
// collects rises for each device *before* discarding intermediate HID reports.
template<class Mask>
struct AmeInputEdges {
    Mask current;
    Mask pending;

    static Mask rising(Mask before, Mask after) { return after & ~before; }

    bool commit(Mask next, Mask pressed) {
        const bool changed = current != next || pressed != 0;
        pending |= rising(current, next) | pressed;
        current = next;
        return changed;
    }

    Mask read(bool consume) {
        const Mask result = current | pending;
        // Held bits are already in current. Re-latching them delays release
        // by a whole game sample and merges otherwise distinct presses.
        if (consume) pending = 0;
        return result;
    }
};
