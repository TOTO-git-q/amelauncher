using System;
using Ame.Api;

namespace HidePerfectFx
{
    public sealed class HidePerfectFxPlugin : IPlugin
    {
        private IHitFeedback _feedback;
        private IDisposable _request;

        public void OnLoad(IPluginContext host)
        {
            _feedback = host as IHitFeedback;
            if (_feedback == null) throw new NotSupportedException("Ame.Api IHitFeedback required.");
        }

        public void OnEnable()
        {
            if (_request == null) _request = _feedback.HideBursts(HitBurst.Perfect | HitBurst.Critical);
        }

        public void OnDisable()
        {
            if (_request != null) _request.Dispose();
            _request = null;
            _feedback = null;
        }
    }
}
