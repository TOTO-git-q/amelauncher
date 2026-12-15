namespace AmeRuntime.Patches
{
    // Domain decisions, independent from the layout and from game objects.
    internal sealed class CategoryPress
    {
        internal const double ChordMs = 70;
        private int _pending;
        private double _since;
        private int _ready;
        private bool _reached;

        // Only subtract a final connect category that actually exists.
        // Unknown data preserves the original branch.
        internal static bool KeepLast(bool freedom,bool? connect) => freedom || connect == false;

        internal void Reset() { _pending = _ready = 0; _reached = false; }
        internal void Begin(double now, bool eligible, bool rightDown, bool leftDown,
            bool rightHeld, bool leftHeld, bool touchRight, bool touchLeft)
        {
            _reached = false;
            _ready = 0;
            if (!eligible || (rightDown && leftDown) || (rightHeld && leftHeld) ||
                (_pending != 0 && now - _since <= ChordMs && (_pending > 0 ? leftDown : rightDown)))
            { Reset(); return; }
            if (touchRight || touchLeft)
            {
                _pending = 0;
                _ready = touchRight == touchLeft ? 0 : touchRight ? 1 : -1;
                return;
            }
            if (_pending != 0 && now - _since >= ChordMs)
            { _ready = _pending; _pending = 0; return; }
            if (rightDown || leftDown)
            { _pending = rightDown ? 1 : -1; _since = now; }
        }

        internal bool Resolve(bool original, int direction)
        {
            _reached = true;
            if (original) { _pending = _ready = 0; return true; }
            if (direction == 0 || _ready != direction) return false;
            _ready = 0;
            return true;
        }

        internal void End()
        {
            // A higher priority branch won, e.g. the stock chord.
            if (!_reached) Reset();
            _ready = 0;
        }
    }
}
