// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using GameSystems.WorldMap;
    using Input;
    using NUnit.Framework;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
#if PAL3
    using global::Pal3.Game.MiniGames;
#endif

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class CallerConfirmationSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<PlaySfxCommand>[] _original;
            internal readonly List<PlaySfxCommand> Commands = new();

            internal CallerConfirmationSoundProbe()
            {
                _original = _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray();
                Assert.That(_original, Is.Not.Empty, "Boot registered the real sound consumers before the dispatch-only spy replaces this interface.");
                try
                {
                    foreach (var handler in _original)
                        _registry.UnRegister<PlaySfxCommand>(handler);
                    _registry.Register<PlaySfxCommand>(this);
                    Assert.That(_registry.GetRegisteredExecutors<PlaySfxCommand>().Single(), Is.SameAs(this));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(PlaySfxCommand command) => Commands.Add(command); // Never forward to an AudioSource.

            internal void AssertAcceptedAnswers(int count)
            {
#if PAL3
                Assert.That(Commands.Count, Is.EqualTo(count));
                Assert.That(Commands.All(command => command.SfxName == "wa001" && command.LoopCount == 1), Is.True);
#elif PAL3A
                Assert.That(Commands, Is.Empty, "PAL3A does not inherit the independently proven PAL3 dialog sound.");
#endif
            }

            public void Dispose()
            {
                _registry.UnRegister<PlaySfxCommand>(this);
                foreach (var handler in _original)
                    _registry.Register<PlaySfxCommand>(handler);
                CollectionAssert.AreEquivalent(_original, _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CallerConfirmationSoundsWorldMapOnlyAcceptedDualAnswersDispatchOnceAndRetiredControlsStaySilent()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            using var sounds = new CallerConfirmationSoundProbe();
            fixture.Open(2);
            int destination = fixture.OtherRegion();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(destination, 2));
            yield return WorldMapNativeSelectByMouse(fixture, destination);
            WorldMapView view = fixture.View;
            sounds.AssertAcceptedAnswers(0); // Show, focus and the region click are not an answer.
            var retiredNo = WorldMapNativeButton(view, "取消").onClick;
            var retiredYes = WorldMapNativeButton(view, "确定").onClick;
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "取消"), touch: false);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            Assert.That(fixture.Map.IsVisible(), Is.True);
            sounds.AssertAcceptedAnswers(1);
            retiredNo.Invoke();
            retiredYes.Invoke();
            sounds.AssertAcceptedAnswers(1);

            yield return WorldMapNativeSelectByMouse(fixture, destination);
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.East));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            Assert.That(view.HasDialog || view.IsFlying, Is.False, "Real UI ExitCurrentShowingMenu accepts the dialog's No semantics.");
            Assert.That(fixture.Map.IsVisible(), Is.True);
            sounds.AssertAcceptedAnswers(2);

            yield return WorldMapNativeSelectByMouse(fixture, destination);
            retiredYes = WorldMapNativeButton(view, "确定").onClick;
            Assert.That(view.DismissDialog(), Is.True); // Internal retirement is deliberately not a user answer.
            retiredYes.Invoke();
            sounds.AssertAcceptedAnswers(2);
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 1));
            yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
            Assert.That(WorldMapNativeDialog(view).GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "确定"), touch: true);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            sounds.AssertAcceptedAnswers(2);
            yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.East));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            sounds.AssertAcceptedAnswers(2);

            yield return WorldMapNativeClick(fixture, (Button)Field(view, "_exit"), touch: false);
            Assert.That(fixture.Map.IsVisible(), Is.False, "Modern Close is not the original Yes/No answer.");
            sounds.AssertAcceptedAnswers(2);
            fixture.Open(2);
            yield return WorldMapNativeSelectByMouse(fixture, destination);
            view = fixture.View;
            retiredYes = WorldMapNativeButton(view, "确定").onClick;
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "确定"), touch: false);
            sounds.AssertAcceptedAnswers(3);
            yield return Wait(() => !fixture.Map.IsVisible(), "actual map flight completes and normal arrival enqueues the suspended travel SCE");
            Assert.That(WorldMapNativeTravelRunners(destination).Length, Is.EqualTo(1));
            retiredYes.Invoke();
            yield return WorldMapNativeReady();
            sounds.AssertAcceptedAnswers(3);
            Assert.That(WorldMapNativeTravelRunners(destination).Length, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CallerConfirmationSoundsAppraisalPrimaryAndActualMouseStartOnceWithoutRepeatingOnLaterQuestions()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var sounds = new CallerConfirmationSoundProbe();
            using var devices = new AppraisalNativeDevices();
            foreach (bool actualMouse in new[] { false, true })
            {
                scope.Sounds.Clear();
                const int seed = 913;
                var answers = new System.Random(seed);
                MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, seed);
                yield return Pal3MiniGameSoundsReady(screen);
                var retiredStart = AppraisalNativeButton(screen, "Begin appraisal").onClick;
                Assert.That(scope.Sounds, Is.Empty);
                if (actualMouse)
                    yield return AppraisalNativeStart(screen, mouse: true);
                else
                {
                    yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
                    Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Study));
                    Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.True);
                    CollectionAssert.AreEqual(new[] { "wa001" }, scope.Sounds);
                    yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
                }
                Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Comparing));
                CollectionAssert.AreEqual(new[] { "wa001", "wa001" }, scope.Sounds);
                for (int question = 0; question < 2; question++)
                {
                    yield return AppraisalNativeAnswer(screen, answers.Next(0, 2));
                    Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
                    CollectionAssert.AreEqual(Enumerable.Repeat("wa001", 2 + (question + 1) * 2).ToArray(), scope.Sounds);
                    yield return AppraisalNativeAck(screen);
                    Assert.That(AppraisalNativeSession(screen).State.CurrentItem, Is.EqualTo(question + 1));
                    CollectionAssert.AreEqual(Enumerable.Repeat("wa001", 2 + (question + 1) * 2).ToArray(), scope.Sounds,
                        "Later comparisons have selection+Yes but never replay the original Begin event.");
                }
                screen.Dispose();
                int count = scope.Sounds.Count;
                retiredStart.Invoke();
                screen.Advance(0, new MiniGameInput { Primary = true });
                Assert.That(scope.Sounds.Count, Is.EqualTo(count));
                Assert.That(screen.IsOpen, Is.False);
            }
            Assert.That(sounds.Commands, Is.Empty, "The context spy never forwards appraisal sounds to AudioManager.");
            AssertQaAudioMuted();
        }
#endif
    }
}
