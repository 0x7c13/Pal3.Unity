// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using Script;
    using Script.Waiter;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        // These are controlled production-host/component tests. No OS mouse,
        // touch, GameView focus or natural M06/119 route is claimed here.
        private static EncampSession EncampNativeSession(MiniGameScreen screen) => (EncampSession)screen.Tick.Target;

        private static MiniGameButton EncampNativeButton(MiniGameScreen screen, string name) =>
            screen.Root.GetComponentsInChildren<MiniGameButton>(true).Single(button => button.name == name);

        private static GameObject EncampNativeActorRoot(MiniGameScreen screen, int actor)
        {
            object stage = Field(EncampNativeSession(screen), "_stage");
            var actors = (MiniGameModelStage.Character[])Field(stage, "_actors");
            GameObject root = actors[actor].Root;
            Assert.That(root, Is.Not.Null);
            Assert.That(root.GetComponentsInChildren<MeshFilter>(true).Any(filter => filter.sharedMesh != null), Is.True);
            return root;
        }

        private static IEnumerator EncampNativeFrame(MiniGameScreen screen, float delta = 0, MiniGameInput input = default)
        {
            yield return null;
            Assert.That(screen.IsOpen, Is.True);
            screen.Advance(delta, input);
        }

        private static void EncampNativePress(MiniGameButton button, int pointer = 711)
        {
            var data = new PointerEventData(EventSystem.current)
            {
                pointerId = pointer,
                button = PointerEventData.InputButton.Left,
            };
            button.OnPointerDown(data);
            button.OnPointerUp(data);
            button.OnPointerClick(data);
        }

        private static HashSet<Guid> EncampNativeLockers() => (HashSet<Guid>)Field(Get<GameStateManager>(), "_gamePlayStateLockers");

        private sealed class EncampNativeLease : IDisposable
        {
            private Action _release;

            internal EncampNativeLease(Action release) => _release = release;

            public void Dispose()
            {
                Action release = _release;
                _release = null;
                release?.Invoke();
            }
        }

        private sealed class EncampNativeScope : IDisposable
        {
            private readonly MiniGameHost _host = Get<MiniGameHost>();
            private readonly MiniGameContext _context;
            private readonly TeamManager _team = Get<TeamManager>();
            private readonly PlayerProgressManager _progress = Get<PlayerProgressManager>();
            private readonly FavorManager _favor = Get<FavorManager>();
            private readonly InventoryManager _inventory = Get<InventoryManager>();
            private readonly UserVariableManager _variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            private readonly Dictionary<int, int> _formation;
            private readonly Dictionary<int, PlayerProgressManager.ActorProgress> _actors;
            private readonly Dictionary<int, int> _favors;
            private readonly Dictionary<int, int> _items;
            private readonly Dictionary<ushort, int> _globals;
            private readonly int _money;
            private readonly int _lastFlag;
            private readonly MiniGameRandom _random;
            private readonly Action<string> _sound;
            private readonly Func<string, IDisposable> _loop, _music;
            private readonly Func<uint> _uiClock, _seedClock;
            private readonly FieldInfo[] _optionFields;
            private readonly object[] _optionValues;
            private readonly uint _crt;
            private readonly GameState _state;
            internal uint Milliseconds = 1000;
            internal readonly List<string> Events = new();

            internal EncampNativeScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Assert.That(_host.Current, Is.Null);
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                _context = _host.Runtime.Context;
                _formation = _team.GetActorsInTeam().ToDictionary(actor => (int)actor, actor => (int)_team.GetFormationPosition(actor));
                _actors = _progress.CaptureProgress();
                _favors = new Dictionary<int, int>(_favor.GetAllActorFavorInfo());
                _items = _inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                _globals = _variables.ToDictionary(pair => pair.Key, pair => pair.Value);
                _money = _inventory.GetTotalMoney();
                _lastFlag = (int)Field(Get<EncampMiniGame>(), "_lastFlag");
                _random = _host.Runtime.Random;
                _state = Get<GameStateManager>().GetCurrentState();
                _crt = NativeType17Random.State;
                _sound = _context.PlaySound;
                _loop = _context.LoopSound;
                _music = _context.Music;
                _uiClock = _context.EncampUiMilliseconds;
                _seedClock = _context.EncampSeedMilliseconds;
                _optionFields = typeof(MiniGameOptions).GetFields(BindingFlags.Instance | BindingFlags.Public);
                _optionValues = _optionFields.Select(field => field.GetValue(_context.Options)).ToArray();
                Assert.That(_context.EncampSeed, Is.Not.Null);
                Assert.That(_context.EncampNext, Is.Not.Null);
                _context.Options.EncampSpeedScale = 1;
                _context.EncampUiMilliseconds = () => Milliseconds;
                _context.EncampSeedMilliseconds = () => 1977;
                _context.PlaySound = name => Events.Add("sound:" + name);
                _context.LoopSound = name =>
                {
                    Events.Add("loop.begin:" + name);
                    return new EncampNativeLease(() => Events.Add("loop.end:" + name));
                };
                _context.Music = name =>
                {
                    Events.Add("music.begin:" + name);
                    return new EncampNativeLease(() => Events.Add("music.end:" + name));
                };
            }

            internal void SetOnlyMember(int actor)
            {
                // Controlled real service fixture, not a native story/party claim.
                _team.RestoreFormation(new Dictionary<int, int> { [actor] = (int)ElementPosition.AllyWater });
                for (int attribute = 0; attribute < 3; attribute++)
                    _progress.Execute(new ActorSetAttributeValueCommand(actor, attribute, 1));
                CollectionAssert.AreEqual(new[] { actor }, _context.Party.Members);
            }

            public void Dispose()
            {
                var failures = new List<Exception>();
                void Release(Action action)
                {
                    try
                    {
                        action();
                    }
                    catch (Exception error) { failures.Add(error); }
                }
                Release(() => _host.Current?.Dispose());
                Release(() => _context.PlaySound = _sound);
                Release(() => _context.LoopSound = _loop);
                Release(() => _context.Music = _music);
                Release(() => _context.EncampUiMilliseconds = _uiClock);
                Release(() => _context.EncampSeedMilliseconds = _seedClock);
                Release(() => _host.Runtime.Random = _random);
                Release(() => typeof(EncampMiniGame).GetField("_lastFlag", Members).SetValue(Get<EncampMiniGame>(), _lastFlag));
                Release(() =>
                {
                    for (int index = 0; index < _optionFields.Length; index++)
                        _optionFields[index].SetValue(_context.Options, _optionValues[index]);
                });
                Release(() => _team.RestoreFormation(_formation));
                Release(() => _progress.RestoreProgress(_actors));
                Release(() => _favor.RestoreFavor(_favors));
                Release(() => _inventory.RestoreInventory(_money, _items));
                Release(() => _variables.RestoreGlobals(_globals));
                Release(() => NativeType17Random.Restore(_crt));
                Release(() => Get<GameStateManager>().TryGoToState(_state));
                if (failures.Count > 0)
                    throw new AggregateException("Encampment QA scope restoration failed.", failures);
            }
        }

        private sealed class EncampNativeOwner : IDisposable, ICommandExecutor<ScriptVarAddValueCommand>
        {
            private const uint Id = 60106;
            internal const ushort Tail = 0xF6C6;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            internal readonly PalScriptRunner Runner;
            internal int TailDispatches;

            public void Execute(ScriptVarAddValueCommand command)
            {
                if (command.Variable == Tail)
                    TailDispatches++;
            }

            internal EncampNativeOwner(int flag)
            {
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                Get<IUserVariableStore<ushort, int>>().Set(Tail, 0);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)106);
                writer.Write((ushort)0);
                writer.Write(flag);
                writer.Write((ushort)14);
                writer.Write((ushort)1);
                writer.Write(1);
                writer.Write(Tail);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
                try
                {
                    _file.ScriptBlocks.Add(Id, new SceScriptBlock
                    {
                        Id = Id,
                        Description = "Controlled production opcode106 and additive caller tail, not natural M06/119",
                        ScriptData = stream.ToArray(),
                        UserVariables = Array.Empty<SceUserVarInfo>(),
                    });
                    Assert.That(_scripts.TryAddScript(Id, false, out Runner), Is.True);
                }
                catch
                {
                    _file.ScriptBlocks.Remove(Id);
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    throw;
                }
            }

            public void Dispose()
            {
                try
                {
                    Call(_scripts, "ClearScripts");
                    _file.ScriptBlocks.Remove(Id);
                }
                finally { CommandExecutorRegistry<ICommand>.Instance.UnRegister(this); }
            }
        }

        private static void EncampNativeAssertOwner(EncampNativeOwner owner, IScriptRunnerWaiter waiter)
        {
            var host = Get<MiniGameHost>();
            Assert.That(owner.Runner.IsWaitingFor(waiter), Is.True);
            Assert.That(waiter.ShouldWait(), Is.True);
            Assert.That(Get<IUserVariableStore<ushort, int>>().Get(EncampNativeOwner.Tail), Is.Zero);
            Assert.That(owner.TailDispatches, Is.Zero);
            Assert.That(EncampNativeLockers().Contains((Guid)Field(host, "_locker")), Is.True);
        }

        private static IEnumerator EncampNativeReachWheel(MiniGameScreen screen, EncampNativeScope scope)
        {
            EncampRoundState state = EncampNativeSession(screen).State;
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Instructions));
            string remarks = screen.Root.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(label => label.name == "Encampment remarks").text;
            Assert.That(remarks, Does.StartWith("天地东、南、西、北之地"));
            Assert.That(remarks, Does.EndWith("多寡天定。"));
            Assert.That(remarks, Does.Not.Contain("Begin,sec1"));
            Assert.That(remarks, Does.Not.Contain("EncampRemark"));
            Assert.That(remarks, Does.Not.Contain("$"));
            EncampNativePress(EncampNativeButton(screen, "Read encampment instructions"));
            yield return EncampNativeFrame(screen);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Prompt));
            yield return EncampNativeFrame(screen); // First native600ms timer arm.
            scope.Milliseconds += 600;
            yield return EncampNativeFrame(screen, .5f);
            Assert.That(state.DialogAdmitted, Is.False, "Exactly600ms is not admitted.");
            var prompt = EncampNativeButton(screen, "Acknowledge encampment prompt");
            var held = new PointerEventData(EventSystem.current)
            {
                pointerId = 712,
                button = PointerEventData.InputButton.Left,
            };
            prompt.OnPointerDown(held); // Rejected before the gate, but consumes this press.
            scope.Milliseconds++;
            yield return EncampNativeFrame(screen);
            Assert.That(state.DialogAdmitted, Is.True);
            prompt.OnPointerUp(held);
            prompt.OnPointerClick(held);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Prompt), "A held-before/admitted-after release is not a fresh edge.");
            EncampNativePress(prompt, 713);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Prompt), "Parent consumes the child message on its next callback.");
            yield return EncampNativeFrame(screen, 1);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(state.PointerAngle, Is.EqualTo(359));
            Assert.That(scope.Events.Count(value => value == "loop.begin:wa033"), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator EncampWideTouchActionsKeepAllFiveMembersVisibleAfterResize()
        {
            yield return BootAndEnter();
            using var scope = new EncampNativeScope();
            using var devices = FieldInputScope.Begin();
            devices.AddDevice<Touchscreen>();
            var wide = new Vector2Int(1560, 720);
            Action restore = SetRenderSize(wide);
            try
            {
                yield return WaitForRenderSize(wide);
                var host = Get<MiniGameHost>();
                var positions = new[] { ElementPosition.AllyWater, ElementPosition.AllyFire,
                    ElementPosition.AllyWind, ElementPosition.AllyThunder, ElementPosition.AllyEarth };
                Get<TeamManager>().RestoreFormation(Enumerable.Range(0, 5).ToDictionary(i => i, i => (int)positions[i]));
                Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
                using var owner = new EncampNativeOwner(0);
                yield return Wait(() => host.Current is { IsReady: true }, "encampment open");
                MiniGameScreen screen = host.Current;
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                EncampRoundState state = EncampNativeSession(screen).State;
                yield return EncampNativeFrame(screen);
                yield return Activate(EncampNativeButton(screen, "Read encampment instructions"), "touch");
                yield return EncampNativeFrame(screen);
                yield return EncampNativeFrame(screen, .5f);
                var prompt = screen.Root.GetComponentsInChildren<TextMeshProUGUI>()
                    .Single(label => label.name == "Encampment prompt text");
                Assert.That(prompt.text, Does.Contain("轻触"));
                devices.AddDevice<Gamepad>();
                yield return EncampNativeFrame(screen);
                Assert.That(prompt.text, Does.Contain("手柄下方键"));
                devices.AddDevice<Keyboard>();
                scope.Milliseconds += 601;
                yield return EncampNativeFrame(screen);
                Assert.That(prompt.text, Does.Contain("空格"));
                yield return Activate(EncampNativeButton(screen, "Acknowledge encampment prompt"), "touch");
                yield return EncampNativeFrame(screen, 1);
                yield return EncampNativeFrame(screen, 1);
                var action = EncampNativeButton(screen, "Encampment action");
                yield return Activate(action, "touch");
                Assert.That(state.IsStopping, Is.True);
                Assert.That(action.interactable, Is.False);
                yield return EncampNativeFrame(screen);
                yield return EncampNativeFrame(screen, 2);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Result));
                scope.Milliseconds += 601;
                yield return EncampNativeFrame(screen);
                yield return null;
                yield return Activate(EncampNativeButton(screen, "Confirm encampment result"), "touch");
                yield return EncampNativeFrame(screen);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Statistics));
                Assert.That(action.interactable, Is.False);
                for (int frame = 0; frame < 40 && !state.CanExitStatistics; frame++)
                    yield return EncampNativeFrame(screen, .125f);
                yield return null;
                AssertLayout(wide);
                var compact = new Vector2Int(800, 600);
                Action restoreWide = SetRenderSize(compact);
                try
                {
                    yield return WaitForRenderSize(compact);
                    yield return EncampNativeFrame(screen);
                    yield return null;
                    AssertLayout(compact);
                    yield return Activate(action, "touch");
                    yield return EncampNativeFrame(screen);
                    yield return Wait(() => owner.Runner.IsCompleted, "encampment exit");
                    Assert.That(state.SettlementCount, Is.EqualTo(1));
                }
                finally
                {
                    restoreWide();
                }

                void AssertLayout(Vector2Int size)
                {
                    Canvas.ForceUpdateCanvases();
                    var view = screen.Root.GetComponentsInChildren<RawImage>().Single(image => image.name == "Game view");
                    Assert.That(new Vector2Int(view.texture.width, view.texture.height), Is.EqualTo(size));
                    var corners = new Vector3[4];
                    view.rectTransform.GetWorldCorners(corners);
                    Assert.That(Vector2.Distance(RectTransformUtility.WorldToScreenPoint(null, corners[0]), Vector2.zero), Is.LessThan(1));
                    Assert.That(Vector2.Distance(RectTransformUtility.WorldToScreenPoint(null, corners[2]), size), Is.LessThan(1));
                    var cards = screen.Root.GetComponentsInChildren<RectTransform>()
                        .Where(rect => rect.name.StartsWith("Encampment member ", StringComparison.Ordinal)).ToArray();
                    Assert.That(cards.Length, Is.EqualTo(5));
                    foreach (var card in cards)
                    {
                        WorldMapNativeAssertInsideSafeArea(card);
                        foreach (var label in card.GetComponentsInChildren<TextMeshProUGUI>())
                            Assert.That(label.isTextOverflowing || label.isTextTruncated, Is.False, label.text);
                    }
                    WorldMapNativeAssertInsideSafeArea((RectTransform)action.transform);
                    Assert.That(action.interactable, Is.True);
                }
            }
            finally
            {
                restore();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampControlled106KeepsItsOwnerThroughNativePhasesAndCommitsActualPartyExactlyOnce()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false; // Existing Boot helper is the only relaxed boot boundary.
            using var scope = new EncampNativeScope();
            using var scriptedSounds = new OperationFeedbackSoundProbe();
            var host = Get<MiniGameHost>();
            var progress = Get<PlayerProgressManager>();
            var favor = Get<FavorManager>();
            Func<bool> suspend = Get<ScriptManager>().SuspendUpdates;
            foreach (int actor in new[] { 0, 1 })
            {
                scope.SetOnlyMember(actor);
                scope.Events.Clear();
                scope.Milliseconds = 1000;
                Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
                using var owner = new EncampNativeOwner(actor == 0 ? 0 : 3);
                yield return Wait(() => host.Current is { IsReady: true }, "controlled original opcode106 creates its ordinary Host");
                MiniGameScreen screen = host.Current;
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                GameObject actorRoot = EncampNativeActorRoot(screen, actor);
                Assert.That(screen.IsManual, Is.False);
                Assert.That(Get<ScriptManager>().SuspendUpdates, Is.SameAs(suspend));
                var waiter = (IScriptRunnerWaiter)Field(host, "_waiter");
                EncampNativeAssertOwner(owner, waiter);
                int[][] before = Enumerable.Range(0, 5).Select(progress.GetCurrentAttributes).ToArray();
                int[][] maxima = Enumerable.Range(0, 5).Select(progress.GetMaximumAttributes).ToArray();
                int favorBefore = favor.GetFavorByActor(1);
                CollectionAssert.AreEqual(new[] { "music.begin:", "sound:wa032" }, scope.Events);
                yield return EncampNativeReachWheel(screen, scope);
                CaptureAllUiCanvases("Overlay-Encamp-wheel-actor" + actor);
                EncampRoundState state = EncampNativeSession(screen).State;
                yield return EncampNativeFrame(screen, 1); // Native acceleration cap5, child angle354.
                Assert.That(state.Speed, Is.EqualTo(5));
                for (int callback = 0; callback < 36; callback++)
                    yield return EncampNativeFrame(screen);
                Assert.That(state.PointerAngle, Is.EqualTo(174));
                screen.Primary(); // Component input, not Finish or state mutation.
                yield return EncampNativeFrame(screen);
                Assert.That(state.PointerAngle, Is.EqualTo(169));
                int dispatches = state.DispatchCount;
                yield return EncampNativeFrame(screen, 2); // Decelerates to0; uses the OLD169-degree child angle.
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Result));
                Assert.That(state.DispatchCount, Is.EqualTo(dispatches + 2));
                Assert.That(state.SettlementCount, Is.EqualTo(1));
                CollectionAssert.AreEqual(Enumerable.Repeat(actor, 4), state.Portraits);
                EncampNativeAssertOwner(owner, waiter);
                int healing = maxima[actor][0] * 30 / 100; // Native independent sector:360-169=191 ->30%.
                if (actor == 0)
                {
                    CollectionAssert.AreEqual(maxima[0].Take(3), progress.GetCurrentAttributes(0).Take(3));
                    Assert.That(favor.GetFavorByActor(1), Is.EqualTo(favorBefore));
                }
                else
                {
                    Assert.That(progress.GetCurrentAttributes(1)[0], Is.EqualTo(Math.Min(maxima[1][0], before[1][0] + 2 * healing)));
                    CollectionAssert.AreEqual(before[1].Skip(1), progress.GetCurrentAttributes(1).Skip(1));
                    Assert.That(favor.GetFavorByActor(1), Is.EqualTo(favorBefore + 10));
                    CollectionAssert.DoesNotContain(scriptedSounds.Names(), "wa010",
                        "The four-portrait bonus must not layer the script's +10 favor cue over wa009.");
                }
                foreach (int outside in Enumerable.Range(0, 5).Where(value => value != actor))
                    CollectionAssert.AreEqual(before[outside], progress.GetCurrentAttributes(outside), "Nonparty actor " + outside);
                string special = actor == 0 ? "sound:wd003" : "sound:wa009";
                CollectionAssert.AreEqual(new[] { "music.begin:", "sound:wa032", "loop.begin:wa033", "loop.end:wa033", special }
                    .Concat(Enumerable.Repeat("sound:wd001", 5)), scope.Events);
                int[][] settled = Enumerable.Range(0, 5).Select(progress.GetCurrentAttributes).ToArray();
                int settledFavor = favor.GetFavorByActor(1);
                CaptureAllUiCanvases("Overlay-Encamp-result-actor" + actor);
                var result = EncampNativeButton(screen, "Confirm encampment result");
                Button.ButtonClickedEvent staleResult = result.onClick;
                scope.Milliseconds += 600;
                yield return EncampNativeFrame(screen);
                Assert.That(state.DialogAdmitted, Is.False);
                result.onClick.Invoke();
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Result));
                scope.Milliseconds++;
                yield return EncampNativeFrame(screen);
                Assert.That(state.DialogAdmitted, Is.True);
                EncampNativePress(result);
                yield return EncampNativeFrame(screen);
                Assert.That(state.Phase, Is.EqualTo(EncampPhase.Statistics));
                Assert.That(state.CanExitStatistics, Is.False);
                staleResult.Invoke();
                EncampNativeAssertOwner(owner, waiter);
                bool observedEqualityBeforeParent = false;
                for (int callback = 0; callback < 40 && !state.CanExitStatistics; callback++)
                {
                    screen.Primary(); // Still locked until a native Jing bar is reported complete.
                    yield return EncampNativeFrame(screen, 1f / 8);
                    if (state.Statistics.Any(member => member.Jing.Reached) && !state.CanExitStatistics)
                        observedEqualityBeforeParent = true;
                    EncampNativeAssertOwner(owner, waiter);
                }
                Assert.That(observedEqualityBeforeParent, Is.True);
                foreach (var label in screen.Root.GetComponentsInChildren<TextMeshProUGUI>()
                    .Where(label => label.name is "Jing current/max" or "Shen current/max"))
                {
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextOverflowing || label.isTextTruncated, Is.False, label.text);
                }
                CaptureAllUiCanvases("Overlay-Encamp-statistics-actor" + actor);
                Assert.That(state.CanExitStatistics, Is.True);
                Assert.That(state.SettlementCount, Is.EqualTo(1));
                for (int member = 0; member < 5; member++)
                    CollectionAssert.AreEqual(settled[member], progress.GetCurrentAttributes(member));
                Assert.That(favor.GetFavorByActor(1), Is.EqualTo(settledFavor));
                Assert.That(scope.Events.Count(value => value == "sound:wa001"), Is.EqualTo(1));
                EncampNativePress(EncampNativeButton(screen, "Stop or continue encampment"));
                yield return null;
                screen.Advance(0, default);
                yield return Wait(() => owner.Runner.IsCompleted && Get<ScriptManager>().GetNumberOfRunningScripts() == 0,
                    "the actual106 caller resumes only after statistics exit");
                Assert.That(host.Current, Is.Null);
                Assert.That(actorRoot == null, Is.True, "Normal exit destroys its actual loaded actor owner.");
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(EncampNativeLockers().Contains((Guid)Field(host, "_locker")), Is.False);
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(EncampNativeOwner.Tail), Is.EqualTo(1));
                Assert.That(owner.TailDispatches, Is.EqualTo(1));
                int eventCount = scope.Events.Count;
                staleResult.Invoke();
                screen.Primary();
                screen.Advance(20, new MiniGameInput { Primary = true });
                Assert.That(owner.TailDispatches, Is.EqualTo(1));
                Assert.That(scope.Events.Count, Is.EqualTo(eventCount));
                Assert.That(scope.Events.Count(value => value == "loop.end:wa033"), Is.EqualTo(1));
                Assert.That(scope.Events.Count(value => value == "music.end:"), Is.EqualTo(1));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampResetRetiresItsCallerAndOldButtonsCannotReachTheNextHost()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            using var scope = new EncampNativeScope();
            var host = Get<MiniGameHost>();
            scope.SetOnlyMember(0);
            MiniGameScreen oldScreen;
            Button.ButtonClickedEvent oldButton;
            Action oldPrimary;
            EncampRoundState oldState;
            GameObject oldActorRoot;
            using (var owner = new EncampNativeOwner(2))
            {
                yield return Wait(() => host.Current is { IsReady: true }, "controlled106 before actual reset");
                oldScreen = host.Current;
                oldScreen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                oldActorRoot = EncampNativeActorRoot(oldScreen, 0);
                yield return EncampNativeReachWheel(oldScreen, scope);
                oldState = EncampNativeSession(oldScreen).State;
                oldButton = EncampNativeButton(oldScreen, "Stop or continue encampment").onClick;
                oldPrimary = oldScreen.Primary;
                var waiter = (IScriptRunnerWaiter)Field(host, "_waiter");
                EncampNativeAssertOwner(owner, waiter);
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(host.Current, Is.Null);
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(EncampNativeLockers().Contains((Guid)Field(host, "_locker")), Is.False);
                Assert.That(oldState.Phase, Is.EqualTo(EncampPhase.Closed));
                Assert.That(oldState.SettlementCount, Is.Zero);
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(owner.TailDispatches, Is.Zero);
                Assert.That(scope.Events.Count(value => value == "loop.end:wa033"), Is.EqualTo(1));
            }
            yield return null;
            Assert.That(oldActorRoot == null, Is.True, "Reset releases the actual loaded actor, not merely its UI flag.");
            // Reset removed the old world. Reenter through the existing real
            // boot/SceneLoad fixture, rather than opening against a null scene.
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            scope.SetOnlyMember(0);
            scope.Events.Clear();
            using var next = new EncampNativeOwner(1);
            yield return Wait(() => host.Current is { IsReady: true }, "new formal106 after real world reentry");
            MiniGameScreen current = host.Current;
            current.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            Assert.That(current, Is.Not.SameAs(oldScreen));
            var nextWaiter = (IScriptRunnerWaiter)Field(host, "_waiter");
            int events = scope.Events.Count;
            oldButton.Invoke();
            oldPrimary();
            oldScreen.Advance(10, new MiniGameInput { Primary = true });
            yield return EncampNativeFrame(current);
            Assert.That(host.Current, Is.SameAs(current));
            Assert.That(EncampNativeSession(current).State.Phase, Is.EqualTo(EncampPhase.Instructions));
            Assert.That(scope.Events.Count, Is.EqualTo(events));
            Assert.That(oldState.SettlementCount, Is.Zero);
            EncampNativeAssertOwner(next, nextWaiter);
            current.Dispose();
            Assert.That(host.Current, Is.Null);
            Assert.That(nextWaiter.ShouldWait(), Is.False);
            Assert.That(next.TailDispatches, Is.Zero, "Interrupted callers do not run their success tail.");
        }
    }
}
#endif
