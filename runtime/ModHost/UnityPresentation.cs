using System;
using System.Collections.Generic;
using Ame.Api;
using Ame.Api.Unity;
using SinMod.Api.Mounts;
using UnityEngine;

namespace AmeRuntime.ModHost
{
    // Projection on the existing flow and partner hub; no registrations in the game itself.
    internal sealed partial class PluginScope : IPagePresentation, ISelectionPartners
    {
        public IDisposable OnVisual(Action<VisualMoment, Visit, object> callback) =>
            Track(AmePluginHost.Lifecycle.Visuals.Subscribe(Guard(callback)));

        public ISelectionPartner Attach(long visit, Transform parent, int player, int equippedId,
            string nameHint, SelectionPartnerLayout layout, Action<Exception> onRendererFault = null)
        {
            var page = AmePluginHost.Lifecycle.Pages.Current;
            if (_closed || Faulted || page == null || page.Id != visit ||
                page.Kind != SinMod.Api.GamePhase.MusicSelect || parent == null)
                return null;

            var request = new PartnerSlotContext(PartnerSlotKind.MusicSelect, player, equippedId,
                parent, stockObject: null, resultTierHint: null, layoutOverride: PartnerLease.ToLegacy(layout),
                nativeContext: null, partnerNameHint: nameHint,
                onRendererFault: onRendererFault == null ? null : Guard(onRendererFault));
            var handle = AmePluginHost.PartnerSlots.PublishSlot(request);
            if (!handle.HasCustomPartner || handle.PartnerRoot == null)
            {
                handle.Dispose();
                return null;
            }
            var lease = new PartnerLease(handle);
            lease.Ownership = OwnFor(Lifetime.Page, visit, new CallbackDisposable(lease.Retire));
            return lease.Root == null ? null : lease;
        }

        private sealed class PartnerLease : ISelectionPartner
        {
            internal IDisposable Ownership;
            private IPartnerSlotHostHandle _handle;
            internal PartnerLease(IPartnerSlotHostHandle handle) { _handle = handle; }
            public GameObject Root => _handle?.PartnerRoot;
            public bool CanPlay(string group) => _handle?.CanPlayTransition(group) == true;
            public bool Play(string group) => _handle?.PlayTransition(group) == true;
            public bool IsPlaying(string group) => _handle?.IsTransitionPlaying(group) == true;

            public void Notify(SelectionPartnerEvent kind, int value, string text)
            {
                if (_handle == null) return;
                PartnerSelectEventKind mapped;
                switch (kind)
                {
                    case SelectionPartnerEvent.Initial: mapped = PartnerSelectEventKind.Initial; break;
                    case SelectionPartnerEvent.CategoryChanged: mapped = PartnerSelectEventKind.CategoryChanged; break;
                    case SelectionPartnerEvent.DifficultyChanged: mapped = PartnerSelectEventKind.DifficultyChanged; break;
                    case SelectionPartnerEvent.SongObserved: mapped = PartnerSelectEventKind.SongObserved; break;
                    case SelectionPartnerEvent.SongChanged: mapped = PartnerSelectEventKind.SongChanged; break;
                    case SelectionPartnerEvent.ButtonDown: mapped = PartnerSelectEventKind.ButtonDown; break;
                    case SelectionPartnerEvent.TouchDown: mapped = PartnerSelectEventKind.TouchDown; break;
                    case SelectionPartnerEvent.SelectionConfirmed:
                        _handle.EmitSelectEvent(new PartnerSelectEvent(PartnerSelectEventKind.SelectionConfirmed, value, null, text));
                        return;
                    case SelectionPartnerEvent.SongDecided: mapped = PartnerSelectEventKind.SongDecided; break;
                    default: return;
                }
                _handle.EmitSelectEvent(new PartnerSelectEvent(mapped, value, text));
            }

            public void PhaseChanged(SelectionPartnerPhase phase)
            {
                switch (phase)
                {
                    case SelectionPartnerPhase.Music: _handle?.EmitPhaseChanged(PartnerSelectPhase.Music); break;
                    case SelectionPartnerPhase.Difficulty: _handle?.EmitPhaseChanged(PartnerSelectPhase.Difficulty); break;
                    case SelectionPartnerPhase.UtageDifficulty: _handle?.EmitPhaseChanged(PartnerSelectPhase.UtageDifficulty); break;
                    default: _handle?.EmitPhaseChanged(PartnerSelectPhase.Other); break;
                }
            }

            internal static PartnerSlotLayout ToLegacy(SelectionPartnerLayout layout) =>
                layout == null ? null : new PartnerSlotLayout {
                    CropBottom = layout.CropBottom, Height = layout.Height, BottomX = layout.BottomX,
                    BottomY = layout.BottomY, DifficultyOffsetY = layout.DifficultyOffsetY,
                    SelectTapAreas = layout.SelectTapAreas == null ? null : new List<string>(layout.SelectTapAreas)
                };

            public void LayoutChanged(SelectionPartnerLayout layout) => _handle?.EmitLayoutUpdated(ToLegacy(layout));
            public void Countdown() => _handle?.EmitCountdown();
            public void LookAt(float x, float y, float seconds) => _handle?.EmitLookAt(x, y, seconds);
            public void Nod() => _handle?.EmitNod();
            public void SongReaction() => _handle?.EmitSelectSongReaction();
            public void TouchArea(string area) => _handle?.EmitTouchArea(area);
            public void Dispose() => Ownership?.Dispose();
            internal void Retire()
            {
                var handle = _handle;
                _handle = null;
                Ownership = null;
                handle?.Dispose();
            }
        }
    }
}
