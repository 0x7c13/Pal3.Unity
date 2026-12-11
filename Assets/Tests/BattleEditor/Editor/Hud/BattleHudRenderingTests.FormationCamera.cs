// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Linq;
    using Battle;
    using NUnit.Framework;
    using UnityEngine;

    public sealed partial class BattleHudRenderingTests
    {
        [Test]
        public void NativeFormationCameraUsesRealMechanicalSequenceAndReturnsWithoutRepaintRestarts()
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            BattleCameraDirector actual = editor.Preview.Camera;
            Assert.That(actual.Controller.CurrentList, Is.EqualTo(6));
            long version = actual.ListVersion;
            BattleCameraPose initial = actual.Controller.Pose;
            var center = editor.Data.Layout.AllyFormationConfig.CenterGameBoxPosition;
            var reference = new BattleCameraDirector(editor.Data, initial,
                index => index == -1 ? new BattleMovementPoint(center.X, center.Y, center.Z) : default, (_, _, _) => { }, actual.Controller.FieldOfView);
            Assert.That(reference.StartList(6), Is.True);
            double start = actual.Controller.ScaledTime;
            double absolute = actual.Controller.AbsoluteTime;
            using var canvas = new Canvas(editor) { Area = new Rect(20, 35, 1280, 850), DrawWorld = true };
            editor.Preview.View.LimitToDisplayRefreshRate = false;
            var renderedCamera = (Camera)typeof(ResourceBrowser.ResourceModelPreview).GetField("_camera",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(editor.Preview.View);
            Assert.That(renderedCamera, Is.Not.Null);
            bool moved = false;
            for (int tick = 1; tick <= 2200; tick++)
            {
                actual.AdvanceAt(start + tick * .02, absolute + tick * .02, .02, .02);
                reference.AdvanceAt(start + tick * .02, absolute + tick * .02, .02, .02);
                if (tick % 50 == 0)
                {
                    Assert.That(actual.Controller.Pose, Is.EqualTo(reference.Controller.Pose));
                    Assert.That(actual.Controller.CurrentTask, Is.EqualTo(reference.Controller.CurrentTask));
                    moved |= !actual.Controller.Pose.Equals(initial);
                    canvas.Paint();
                    AssertFormation20RenderedCamera(renderedCamera, actual.Controller.Pose);
                    Assert.That(actual.ListVersion, Is.EqualTo(version), "A real HUD repaint must not restart list6.");
                }
            }
            Assert.That(moved, Is.True);
            Assert.That(actual.Controller.IsRunning, Is.False, "The four original mechanical tasks finish after their authored durations and transition frames.");
            Assert.That(editor.Battle.EndFormation(actor), Is.True);
            Assert.That(actual.Controller.CurrentList, Is.EqualTo(7));
            Assert.That(reference.StartList(7), Is.True);
            for (int tick = 2201; tick <= 2260; tick++)
            {
                actual.AdvanceAt(start + tick * .02, absolute + tick * .02, .02, .02);
                reference.AdvanceAt(start + tick * .02, absolute + tick * .02, .02, .02);
            }
            Assert.That(actual.Controller.Pose, Is.EqualTo(reference.Controller.Pose));
            Assert.That(actual.Controller.IsRunning, Is.False);
            canvas.Paint();
            AssertFormation20RenderedCamera(renderedCamera, actual.Controller.Pose);
        }

        private static void AssertFormation20RenderedCamera(Camera renderedCamera, BattleCameraPose pose)
        {
            Vector3 forward = new(-pose.Forward.X, pose.Forward.Y, pose.Forward.Z);
            Vector3 up = new(-pose.Up.X, pose.Up.Y, pose.Up.Z);
            Assert.That(Vector3.Distance(renderedCamera.transform.position, BattleAnimationCatalog.UnityPosition(pose.Position)),
                Is.LessThan(.001f), "The actual rendered camera must follow the native director position.");
            Assert.That(Quaternion.Angle(renderedCamera.transform.rotation, Quaternion.LookRotation(forward, up)),
                Is.LessThan(.01f), "The actual rendered camera must follow the native director orientation.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeFormationCameraEffectPortPreemptionSurvivesNormalAndForcedClose(bool forced)
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            Assert.That(editor.Preview.Effects.Camera, Is.SameAs(editor.Preview.Camera));
            Assert.That(editor.Preview.Effects.Camera.StartList(0), Is.True);
            long version = editor.Preview.Camera.ListVersion;
            if (forced)
            {
                typeof(BattleSession).GetMethod("RandomizeOriginalFormation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(editor.Battle, new object[] { NativeFormationActor20(editor.Battle, actor), 999L });
                Assert.That(editor.Battle.ActiveFormationController, Is.Null);
            }
            else
                Assert.That(editor.Battle.EndFormation(actor), Is.True);
            Assert.That(editor.Preview.Camera.ListVersion, Is.EqualTo(version));
            Assert.That(editor.Preview.Camera.Controller.CurrentList, Is.EqualTo(0), "Formation close must not overwrite a later effect's camera request.");
        }

        private static object NativeFormationActor20(BattleSession battle, string id) =>
            ((System.Collections.IDictionary)typeof(BattleSession).GetField("_byId", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(battle))[id];

        [Test]
        public void NativeFormationCameraControllerInvalidationReturnsThroughTheNativeExitList()
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            typeof(BattleSession).GetMethod("ApplyState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(editor.Battle, new object[] { NativeFormationActor20(editor.Battle, actor), BattleState.Paralysis, false, null, false, null, 0L, false });
            editor.StepBattle();
            Assert.That(editor.Battle.ActiveFormationController, Is.Null);
            Assert.That(editor.Preview.Camera.Controller.CurrentList, Is.EqualTo(7));
        }

        [Test]
        public void NativeFormationCameraKeepsAnAuthoredOverrideOnReentry()
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            Assert.That(editor.Battle.EndFormation(actor), Is.True);
            var scenario = (BattleScenario)typeof(BattlePreview).GetField("_scenario", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(editor.Preview);
            scenario.Camera.Override = true;
            long version = editor.Preview.Camera.ListVersion;
            Assert.That(editor.Battle.BeginFormation(actor), Is.True);
            Assert.That(editor.Battle.EndFormation(actor), Is.True);
            Assert.That(editor.Preview.Camera.ListVersion, Is.EqualTo(version));
        }

        [Test]
        public void NativeFormationCameraDisposalUnsubscribesItsSessionObserver()
        {
            using var editor = new BattleEditorSession();
            string actor = StartFormation20(editor);
            BattleCameraDirector camera = editor.Preview.Camera;
            long version = camera.ListVersion;
            editor.Preview.Dispose();
            Assert.That(editor.Battle.EndFormation(actor), Is.True);
            Assert.That(camera.ListVersion, Is.EqualTo(version));
        }
    }
}
