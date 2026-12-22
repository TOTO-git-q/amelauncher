using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// On-screen state of the score uploads (as SinMod's ScoreAutoSave tip): saving while the queue works, then
    /// saved or failed for a few seconds. Hidden while a song is playing. Main thread only.
    /// </summary>
    internal static class ScoreSaveTip
    {
        private static string _text, _done;
        private static bool _busy;
        private static float _until;
        private static GUIStyle _style;
        private static Texture2D _back;

        internal static void Saving(string text, string done)
        {
            _busy = true;
            _text = text;
            if (done != null) _done = done;
        }

        internal static void Settled(bool ok)
        {
            if (!_busy) return;
            _busy = false;
            _text = ok ? _done ?? "成绩已保存" : "成绩保存失败，下次登录会自动补传";
            _done = null;
            _until = Time.unscaledTime + (ok ? 4f : 10f);
        }

        private static volatile string _notice;

        /// <summary>A short note from any thread (the card reader), shown for a few seconds from the next frame.</summary>
        internal static void Notice(string text) => _notice = text;

        internal static void Hide()
        {
            _busy = false;
            _text = _done = null;
        }

        internal static void Draw(float top)
        {
            string notice = _notice;
            if (notice != null && !_busy) { _notice = null; _text = notice; _until = Time.unscaledTime + 6f; }
            if (_text == null || Event.current.type != EventType.Repaint) return;
            if (!_busy && Time.unscaledTime > _until) { _text = null; return; }
            if (ModHost.AmePluginHost.Lifecycle?.CurrentPhase == SinMod.Api.GamePhase.Game) return;
            if (_style == null)
            {
                _back = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _back.SetPixel(0, 0, new Color(0.11f, 0.09f, 0.17f, 0.86f));
                _back.Apply();
                _style = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 16,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(10, 10, 3, 3)
                };
                _style.normal.background = _back;
                _style.normal.textColor = new Color(0.98f, 0.96f, 1.0f, 1f);
            }
            GUI.Box(new Rect(14, top, 360, 28), _text, _style);
        }
    }
}
