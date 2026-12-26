using System;
using Ame.Api;
using Ame.Api.Unity;
using HarmonyLib;
using UnityEngine;

namespace AmeHud
{
    public sealed class AmeHudPlugin : IPlugin
    {
        private const float ConfigPollInterval = 1.5f;

        private IPluginContext _host;
        private IKernelStatus _kernel;
        private INoteJudgements _judgements;
        private IVisitContext _visits;

        private Harmony _harmony;
        private float _nextConfigPoll;

        public void OnLoad(IPluginContext host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _kernel = host as IKernelStatus;
            _judgements = host as INoteJudgements;
            _visits = host as IVisitContext;
        }

        public void OnEnable()
        {
            if (_host == null) return;

            var cfg = HudConfig.Read(_host, _kernel);

            _harmony = new Harmony("amelauncher.mod." + _host.Id);
            _host.Own(new HarmonyLease(_harmony));

            TimingDisplayController.Install(_harmony, _host, _judgements, cfg.TimingBar);
            CenterReticleController.Install(_harmony, _host, _judgements,
                cfg.CenterReticle, cfg.CenterDisplayMode, cfg.PixelFastLate);
            MaskVisibilityController.Install(_harmony, cfg.DisableMask);

            _host.Own(_host.OnFrame(OnUpdate, Frame.Update));

            if (_visits != null)
                _host.Own(_visits.OnVisit(OnVisit));

            _nextConfigPoll = 0f;
        }

        public void OnDisable()
        {
            MaskVisibilityController.Shutdown();
            CenterReticleController.Shutdown();
            TimingDisplayController.Shutdown();
            TimingArt.DisposeAll();

            if (_harmony != null)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
            }
        }

        private void OnVisit(Visit visit, VisitChange change)
        {
            if (change == VisitChange.Released && visit.Phase == Phase.Result)
            {
                TimingDisplayController.HideInactiveResults();
                return;
            }
            if (change != VisitChange.Ready) return;
            RefreshVisualSettings();
            MaskVisibilityController.Sync();
        }

        private void OnUpdate()
        {
            if (_host.Phase != Phase.Game && Time.unscaledTime >= _nextConfigPoll)
            {
                _nextConfigPoll = Time.unscaledTime + ConfigPollInterval;
                RefreshVisualSettings();
            }
        }

        private void RefreshVisualSettings()
        {
            var cfg = HudConfig.Read(_host, _kernel);
            TimingDisplayController.SetEnabled(cfg.TimingBar);
            CenterReticleController.ApplySettings(cfg.CenterReticle, cfg.CenterDisplayMode, cfg.PixelFastLate);
            MaskVisibilityController.SetDisableMask(cfg.DisableMask);
        }

        private sealed class HarmonyLease : IDisposable
        {
            private Harmony _instance;
            internal HarmonyLease(Harmony instance) => _instance = instance;
            public void Dispose()
            {
                var h = _instance;
                _instance = null;
                if (h != null)
                {
                    try { h.UnpatchSelf(); } catch { }
                }
            }
        }
    }
}
