using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ame.Api.Unity
{
    public enum VisualMoment
    {
        StartupProgress, StartupFinished, StartupObscured, TitleUpdate,
        SelectionReady, SelectionUpdate, SelectionAdvanced, SelectionCommitted
    }

    /// <summary>Opt-in visual integration for Unity skins. Call on the main thread.</summary>
    public interface IPagePresentation
    {
        // A surface is supplied only for startup progress, title update and selection.
        // Game-specific surface types are owned by that visit; do not retain one beyond its lifetime.
        // The signal describes the display, not an editable game-rule/input contract.
        IDisposable OnVisual(Action<VisualMoment, Visit, object> callback);
    }

    public enum SelectionPartnerPhase { Other, Music, Difficulty, UtageDifficulty }
    public enum SelectionPartnerEvent
    { Initial, CategoryChanged, DifficultyChanged, SongObserved, SongChanged, ButtonDown, TouchDown, SelectionConfirmed, SongDecided }

    public sealed class SelectionPartnerLayout
    {
        public float? CropBottom { get; set; }
        public float? Height { get; set; }
        public float? BottomX { get; set; }
        public float? BottomY { get; set; }
        public float? DifficultyOffsetY { get; set; }
        public IReadOnlyList<string> SelectTapAreas { get; set; }
    }

    public interface ISelectionPartners
    {
        // No renderer or stale visit means no handle. A returned handle is retired with that visit.
        ISelectionPartner Attach(long visit, Transform parent, int player, int equippedId,
            string nameHint, SelectionPartnerLayout layout, Action<Exception> onRendererFault = null);
    }

    public interface ISelectionPartner : IDisposable
    {
        GameObject Root { get; }
        bool CanPlay(string group);
        bool Play(string group);
        bool IsPlaying(string group);
        void Notify(SelectionPartnerEvent kind, int value, string text);
        void PhaseChanged(SelectionPartnerPhase phase);
        void LayoutChanged(SelectionPartnerLayout layout);
        void Countdown();
        void LookAt(float x, float y, float seconds);
        void Nod();
        void SongReaction();
        void TouchArea(string area);
    }
}
