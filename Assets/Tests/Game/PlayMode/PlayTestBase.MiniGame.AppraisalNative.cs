// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using MiniGames;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
        private protected static AppraisalSession AppraisalNativeSession(MiniGameScreen screen) => (AppraisalSession)screen.Tick.Target;

        private protected static AppraisalPresentation AppraisalNativeView(MiniGameScreen screen) =>
            (AppraisalPresentation)Field(AppraisalNativeSession(screen), "_view");

        private protected static IEnumerator AppraisalNativeUiReady()
        {
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
        }

        private protected static IEnumerator AppraisalNativeNaturalMouseStep(MiniGameScreen screen)
        {
            // Natural route: actual production driver/clock and real native controls; never inspect CorrectSide.
            yield return AppraisalNativeUiReady();
            if (!screen.IsOpen)
                yield break;
            AppraisalState state = AppraisalNativeSession(screen).State;
            AppraisalPresentation view = AppraisalNativeView(screen);
            var target = state.Mode switch
            {
                AppraisalMode.Study => state.StudyZoomed ? "_start" : "_study",
                AppraisalMode.Comparing => state.SelectedSide < 0 ? "_compare" : "_confirm",
                AppraisalMode.MagnifierArmed => "_compare",
                AppraisalMode.Magnified => "_back",
                AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement => "_ack",
                AppraisalMode.Result => "_prizeDialog",
                _ => throw new InvalidOperationException()
            };
            var control = target == "_prizeDialog"
                ? (UnityEngine.UIElements.VisualElement)Field(Field(view, target), "_first")
                : (UnityEngine.UIElements.VisualElement)Field(view, target);
            if (target == "_study" || target == "_compare")
                control = control[0];
            Vector2 point = control.worldBound.center * screen.Hud.Scale;
            yield return ActivatePoint(new Vector2(point.x, Screen.height - point.y), "mouse");
        }
    }
}
#endif
