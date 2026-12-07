// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Data;
    using Dev;
    using Effect;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class SkyboxUnityRandomScope : IDisposable
        {
            private readonly UnityEngine.Random.State _before = UnityEngine.Random.state;

            public void Dispose() => UnityEngine.Random.state = _before;
        }

        private sealed class SkyboxExpected
        {
            internal readonly string Sequence;
            internal readonly int Face;
            internal readonly float X, Y, Scale, Fps, Interval, Delay;

            internal SkyboxExpected(string sequence, int face, float x, float y, float scale, float fps, float interval, float delay)
            {
                Sequence = sequence;
                Face = face;
                X = x;
                Y = y;
                Scale = scale;
                Fps = fps;
                Interval = interval;
                Delay = delay;
            }

            internal void AssertCommand(SkyboxAddEffectCommand actual)
            {
                Assert.That(actual.Sequence, Is.EqualTo(Sequence));
                Assert.That(actual.Face, Is.EqualTo(Face));
                Assert.That(new[] { actual.X, actual.Y, actual.Scale, actual.Fps, actual.Interval, actual.InitialDelay },
                    Is.EqualTo(new[] { X, Y, Scale, Fps, Interval, Delay }));
            }
        }

        // Independent literals freshly decoded from all five original q02 entry
        // bodies. They are identical in order; no expected command is dispatched.
        private static readonly SkyboxExpected[] SkyboxEntryGolden =
        {
            new SkyboxExpected("L1_8", 1, -1800, -2800, 3, 20, 6, 1),
            new SkyboxExpected("L2_8", 1, -2500, -3200, .5f, 20, 7, 5),
            new SkyboxExpected("L3_8", 2, -1800, -3000, 2.5f, 20, 5, 0),
            new SkyboxExpected("L1_8", 2, -1000, -3300, .5f, 20, 4, 0),
            new SkyboxExpected("L1_8", 1, -1200, -3000, 2.8f, 20, 5.5f, 2),
            new SkyboxExpected("L2_8", 3, -1400, -2900, 3, 20, 5, 1.5f),
            new SkyboxExpected("L3_8", 3, -2400, -3200, 2.5f, 20, 7, 3),
            new SkyboxExpected("L1_8", 4, -2000, -2900, 2.7f, 20, 4.5f, 1),
            new SkyboxExpected("L3_8", 4, -3000, -3100, .7f, 20, 8, 2),
            new SkyboxExpected("L2_8", 4, 1000, -2900, 1, 20, 6.5f, 1),
            new SkyboxExpected("L3_8", 1, -1200, -2700, 3.3f, 20, 6, 0),
            new SkyboxExpected("L2_8", 1, -1700, -3200, .6f, 20, 7, 3),
            new SkyboxExpected("L2_8", 2, -1300, -2600, 3, 20, 4, .5f),
            new SkyboxExpected("L3_8", 2, -2600, -3200, .6f, 20, 5, 1),
            new SkyboxExpected("L1_8", 3, -1100, -2800, 2.8f, 20, 5, 2),
            new SkyboxExpected("L2_8", 3, -2100, -3000, 3, 20, 5, 1.5f),
            new SkyboxExpected("L3_8", 3, -2400, -3200, 2.5f, 20, 6, 1),
            new SkyboxExpected("L3_8", 4, -1300, -2900, 2.7f, 20, 4.5f, 1),
            new SkyboxExpected("L1_8", 4, -3000, -2500, 1, 20, 5, 3),
            new SkyboxExpected("L2_8", 4, -1000, -2300, 2, 20, 5.5f, 1),
        };

        private static readonly string[] SkyboxRooms = { "ql", "hl", "xl", "zl", "yl" };
        private static readonly uint[] SkyboxEntries = { 6007, 6018, 6024, 6025, 6026 };
        private static readonly string[] SkyboxSceneHashes =
        {
            "a2ab6062080a5e507dbc5cecc378709cc8720e84e3ceac350a25f847a08dc5fd",
            "576176e8a01b795a96e81037dcce0f452d5cdd4694470472db94b5a2bdd4dc03",
            "0304c1378487c8124d36df7a5fb2d3360f1f06fcc68f03298c727aa1fc38b1c4",
            "2fc4cc92f3b4669be59880a3768ff7c95167648e1f982b75ba1f52e61ac85336",
            "1e3e09226da564b2569a3c0cdc0e760c00c7abb5ca521ce1484ae268304c6fe1",
        };

        private static readonly string[] SkyboxEntryHashes =
        {
            "2ba070bd0fe2b43ab510bf837c1abb84ada8a74e52d0d5072df74174d9bdb63d",
            "a4fbe6293cfbcbcf5abad30d8713fbe2e0c73f672bda3d1626af5b61da668539",
            "684516b8ee88253193108493b6990bcbf5827188d962c6f8fa628e612f712613",
            "ae43d5c6f7383fc46e2f3a7ba800c60714c0bbe6aed7c417168cfe5428f579fc",
            "ae43d5c6f7383fc46e2f3a7ba800c60714c0bbe6aed7c417168cfe5428f579fc",
        };

        private sealed class SkyboxEntryProbe : IDisposable,
            ICommandExecutor<SkyboxAddEffectCommand>, ICommandExecutor<ScenePostLoadingNotification>,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            internal readonly List<SkyboxAddEffectCommand> Commands = new();
            internal ScenePostLoadingNotification Loaded;
            internal ScriptFinishedRunningNotification Finished;

            internal SkyboxEntryProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            internal void Begin()
            {
                Commands.Clear();
                Loaded = null;
                Finished = null;
            }

            public void Execute(SkyboxAddEffectCommand command)
            {
                if (Loaded?.SceneScript != null && ReferenceEquals(Get<ScriptManager>().GetCommandCallRoot(command), Loaded.SceneScript))
                    Commands.Add(command);
                else
                    Assert.Fail("167 must be observed inside the exact original entry runner, not a handmade or unrelated command.");
            }

            public void Execute(ScenePostLoadingNotification command) => Loaded = command;

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (Loaded?.SceneScript != null && ReferenceEquals(command.Runner, Loaded.SceneScript))
                    Finished = command;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class SkyboxSourceProof
        {
            private readonly GameResourceProvider _resources = Get<GameResourceProvider>();
            private readonly ICpkFileSystem _files;
            private readonly SceFile _source;
            private readonly string _rawHash;
            private readonly Dictionary<uint, string> _blocks;

            internal SkyboxSourceProof()
            {
                _files = (ICpkFileSystem)Field(_resources, "_fileSystem");
                _source = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("q02"));
                _rawHash = SkyboxHash(_files.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("q02")));
                Assert.That(_rawHash, Is.EqualTo("ca243cf8d10df8acbd668b2e661b962bf2a687ddfb3d89e343e267ace29b297a"));
                _blocks = _source.ScriptBlocks.ToDictionary(pair => pair.Key, pair => SkyboxHash(pair.Value.ScriptData));
                for (int index = 0; index < SkyboxEntries.Length; index++)
                {
                    Assert.That(_source.ScriptBlocks[SkyboxEntries[index]].Description, Is.EqualTo("_q02_" + SkyboxRooms[index]));
                    Assert.That(_blocks[SkyboxEntries[index]], Is.EqualTo(SkyboxEntryHashes[index]));
                }
            }

            internal void AssertUnchanged(string label)
            {
                Assert.That(SkyboxHash(_files.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("q02"))), Is.EqualTo(_rawHash));
                // ScenePreLoading retires the provider's temporary SCE cache.
                // Reacquire and bind the real current script source, rather than
                // comparing a detached instance captured before the first load.
                SceFile current = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("q02"));
                SceFile active = (SceFile)Field(Get<ScriptManager>(), "_currentSceFile");
                Assert.That(active, Is.Not.Null);
                // LoadScene fetched its source BEFORE ScenePreLoading clears
                // the old-city cache, so valid active/cache references may differ.
                foreach (SceFile source in new[] { current, active })
                {
                    Assert.That(source.ScriptBlocks.Keys.OrderBy(id => id), Is.EqualTo(_blocks.Keys.OrderBy(id => id)));
                    foreach (var pair in source.ScriptBlocks)
                        Assert.That(SkyboxHash(pair.Value.ScriptData), Is.EqualTo(_blocks[pair.Key]));
                }
                SkyboxWrite(label + "-source", new
                {
                    rawSceSHA256 = _rawHash,
                    blocks = _blocks
                });
            }
        }

        private static string SkyboxHash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static bool TryGetSkyboxOutput(string label, out string stem)
        {
            if (!PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "skybox-entry", "PAL3A"))
            {
                stem = null;
                return false;
            }

            stem = Path.Combine(folder, label + "-" + Guid.NewGuid().ToString("N"));
            return true;
        }

        private static void SkyboxWrite(string label, object value)
        {
            if (TryGetSkyboxOutput(label, out string stem))
            {
                File.WriteAllText(stem + ".json", JsonConvert.SerializeObject(value, Formatting.Indented));
            }
        }

        private static object[] SkyboxEffects(SkyboxEffectManager manager) => ((IEnumerable)Field(manager, "_effects")).Cast<object>().ToArray();

        private static T SkyboxValue<T>(object effect, string field) => (T)Field(effect, field);

        private static IEnumerator SkyboxLoadOriginal(int index, SkyboxEntryProbe probe)
        {
            // Controlled chapter, not a claim of natural plot arrival. The
            // original mode changes, conditions, goto and end remain intact.
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 20900);
            var files = (ICpkFileSystem)Field(Get<GameResourceProvider>(), "_fileSystem");
            Assert.That(SkyboxHash(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("q02", SkyboxRooms[index]))),
                Is.EqualTo(SkyboxSceneHashes[index]));
            probe.Begin();
            Pal3.Instance.Execute(new SceneLoadCommand("q02", SkyboxRooms[index]));
            yield return Wait(() => probe.Finished != null && Get<ScriptManager>().GetNumberOfRunningScripts() == 0,
                "original q02 entry " + SkyboxEntries[index] + " normal finish");
            Assert.That(probe.Loaded.SceneScriptId, Is.EqualTo(SkyboxEntries[index]));
            Assert.That(probe.Loaded.SceneScript, Is.Not.Null);
            Assert.That(probe.Finished.IsCanceled, Is.False);
            Assert.That(probe.Finished.Runner, Is.SameAs(probe.Loaded.SceneScript));
            Assert.That(probe.Commands.Count, Is.EqualTo(20));
            for (int row = 0; row < 20; row++)
                SkyboxEntryGolden[row].AssertCommand(probe.Commands[row]);
            Assert.That(Get<SkyboxEffectManager>().EffectCount, Is.EqualTo(20));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q02", SkyboxRooms[index]), Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().SkyBox, Is.EqualTo(5u));
            Assert.That((int)Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneType, Is.Zero);
            SkyboxWrite("entry-" + SkyboxEntries[index], new
            {
                story = 20900,
                scene = SkyboxRooms[index],
                entry = probe.Loaded.SceneScriptId,
                finishedCanceled = probe.Finished.IsCanceled,
                commands = probe.Commands,
            });
        }

        private static void SkyboxLegalPlayer()
        {
            // Applied ONLY after the observed original entry finished. Avoid
            // unrelated portals/auto-trigger rectangles; do not mutate SCN.
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var authored = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("q02", scene.GetSceneInfo().SceneName));
            var layer = scene.GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.DistanceToNearestObstacle > 1);
            while (spawn >= 0 && spawn < layer.Tiles.Length && authored.ObjectInfos.Any(info =>
                       !info.TileMapTriggerRect.IsEmpty && info.TileMapTriggerRect.IsPointInsideRect(spawn % layer.Width, spawn / layer.Width)))
                spawn = Array.FindIndex(layer.Tiles, spawn + 1, tile => tile.DistanceToNearestObstacle > 1);
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SkyboxOriginalFiveEntriesFinishAndDispatchTheirActualTwentyEffects()
        {
            using var unityRandom = new SkyboxUnityRandomScope();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var logs = new WorldFireLogs();
            using var probe = new SkyboxEntryProbe();
            var source = new SkyboxSourceProof();
            int count = 0;
            for (int index = 0; index < SkyboxRooms.Length; index++)
            {
                yield return SkyboxLoadOriginal(index, probe);
                count += probe.Commands.Count;
                source.AssertUnchanged("entry-" + SkyboxEntries[index]);
                if (index == 0)
                    SkyboxAssertOriginalFrames(Get<SkyboxEffectManager>());
                object[] effects = SkyboxEffects(Get<SkyboxEffectManager>());
                Assert.That(effects.Length, Is.EqualTo(20));
                for (int row = 0; row < effects.Length; row++)
                {
                    Assert.That(SkyboxValue<string>(effects[row], "Sequence"), Is.EqualTo(SkyboxEntryGolden[row].Sequence));
                    var frames = SkyboxValue<ITexture2D[]>(effects[row], "Frames");
                    Assert.That(frames.Length, Is.EqualTo(8));
                    Assert.That(frames.All(frame => frame.NativeObject is Texture2D texture && texture != null), Is.True);
                    Assert.That(SkyboxValue<MeshRenderer>(effects[row], "Renderer").sharedMaterial.shader.name, Is.EqualTo("Pal3/SkyboxEffect"));
                }
            }
            Assert.That(count, Is.EqualTo(100));
            source.AssertUnchanged("five-entry-normal-finish");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SkyboxOriginalEntryFramesRenderBehindForegroundAndRespectMenuPause()
        {
            using var unityRandom = new SkyboxUnityRandomScope();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var logs = new WorldFireLogs();
            using var probe = new SkyboxEntryProbe();
            var source = new SkyboxSourceProof();
            yield return SkyboxLoadOriginal(3, probe);
            SkyboxLegalPlayer();
            var manager = Get<SkyboxEffectManager>();
            object effect = SkyboxEffects(manager)[1];
            float beforeMenu = SkyboxValue<float>(effect, "Time");
            Get<MainMenu>().ShowMenu();
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
            for (int frame = 0; frame < 4; frame++)
                yield return null;
            Assert.That(SkyboxValue<float>(effect, "Time"), Is.EqualTo(beforeMenu));
            Get<MainMenu>().HideMenu();
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            yield return Wait(() => SkyboxValue<float>(effect, "Time") > beforeMenu, "actual world clock resumes after menu");
            using (var paused = new Native17PausedWorld())
            {
                // Real pause stops ordinary Pal3.LateUpdate. Public component
                // Update below is a separate explicitly controlled time vector.
                float held = SkyboxValue<float>(effect, "Time");
                yield return null;
                yield return null;
                Assert.That(SkyboxValue<float>(effect, "Time"), Is.EqualTo(held));
                Assert.That(held, Is.LessThan(4.9375f), "original five-second admission delay must still be available");
                manager.Update(4.9375f - held);
                Assert.That(SkyboxValue<int>(effect, "Frame"), Is.EqualTo(-1));
                Assert.That(SkyboxValue<MeshRenderer>(effect, "Renderer").enabled, Is.False);
                manager.Update(.125f); // elapsed .0625 => frame1 at original20FPS
                SkyboxAssertFrame(effect, 1);
                using (var gpu = new SkyboxGpu(manager, effect))
                {
                    foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720) })
                    {
                        Color32[] visible = gpu.Capture(size, "visible-original-L20002");
                        gpu.Renderer.forceRenderingOff = true;
                        Color32[] hidden = gpu.Capture(size, "hidden-negative");
                        gpu.Renderer.forceRenderingOff = false;
                        Assert.That(SkyboxPixelDifference(visible, hidden), Is.GreaterThan(20), "real original lightning must reach the actual owning-camera RT");
                        gpu.CreateFarOpaqueWall();
                        Color32[] covered = gpu.Capture(size, "foreground-depth");
                        gpu.Renderer.forceRenderingOff = true;
                        Color32[] wallOnly = gpu.Capture(size, "foreground-with-lightning-hidden");
                        gpu.Renderer.forceRenderingOff = false;
                        Assert.That(SkyboxPixelDifference(covered, wallOnly), Is.Zero,
                            "scene depth must cover far-plane lightning even when opaque geometry is beyond its physical cube");
                        Assert.That(SkyboxPixelDifference(covered, hidden), Is.GreaterThan(20), "opaque control must actually render");
                        gpu.RemoveWall();
                    }
                    Assert.That(SkyboxValue<float>(effect, "Time"), Is.EqualTo(5.0625f).Within(.00001f));
                }
                manager.Update(.0625f);
                SkyboxAssertFrame(effect, 2);
                manager.Update(.25f);
                SkyboxAssertFrame(effect, 7);
                manager.Update(.125f);
                Assert.That(SkyboxValue<int>(effect, "Frame"), Is.EqualTo(-1));
                Assert.That(SkyboxValue<MeshRenderer>(effect, "Renderer").enabled, Is.False);
                manager.Update(6.9625f); // absoluteTime12.4625; phase .0625 after period7.4
                SkyboxAssertFrame(effect, 1);
            }
            source.AssertUnchanged("clock-menu-depth");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SkyboxOriginalEntryLeaveResetAndProductionSlotReloadRebuildOwners()
        {
            using var unityRandom = new SkyboxUnityRandomScope();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var logs = new WorldFireLogs();
            using var probe = new SkyboxEntryProbe();
            var source = new SkyboxSourceProof();
            var manager = Get<SkyboxEffectManager>();
            yield return SkyboxLoadOriginal(0, probe);
            Object[] old = SkyboxOwnedObjects(manager);
            yield return SkyboxLoadOriginal(4, probe);
            yield return null; // real deferred Object.Destroy completes
            Assert.That(old.All(item => item == null), Is.True, "normal scene leave retires old quads, meshes and owned frames");
            Object[] second = SkyboxOwnedObjects(manager);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(manager.EffectCount, Is.Zero);
            yield return null;
            Assert.That(second.All(item => item == null), Is.True);
            // Reset legitimately clears formation. Re-establish the same
            // explicitly controlled four-member fixture as BootAndEnter.
            for (int actor = 0; actor < 4; actor++)
                Get<TeamManager>().AddActor((PlayerActorId)actor);
            yield return SkyboxLoadOriginal(3, probe);
            SkyboxLegalPlayer();
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
                Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled(), "ordinary save gates after real entry");
            var saves = Get<SaveManager>();
            Assert.That((int)Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneType, Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(saves.CanSaveWithoutShortcut(), Is.True, "ordinary nonmaze save, no NativeSystemSave permission override");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True);
            Object[] beforeTitle = SkyboxOwnedObjects(manager);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && Get<MainMenu>().IsInInitView, "actual title after q02 save");
            probe.Begin();
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, Get<MainMenu>().HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && probe.Finished != null &&
                Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "production slot reload and original entry completion");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q02", "zl"), Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(probe.Loaded.SceneScriptId, Is.EqualTo(6025u));
            Assert.That(probe.Finished.IsCanceled, Is.False);
            Assert.That(probe.Finished.Runner, Is.SameAs(probe.Loaded.SceneScript));
            Assert.That(probe.Commands.Count, Is.EqualTo(20));
            for (int row = 0; row < 20; row++)
                SkyboxEntryGolden[row].AssertCommand(probe.Commands[row]);
            yield return null;
            Assert.That(beforeTitle.All(item => item == null), Is.True);
            Assert.That(manager.EffectCount, Is.EqualTo(20));
            object replacement = SkyboxEffects(manager)[1];
            using (var paused = new Native17PausedWorld())
            {
                manager.Update(.125f);
                Assert.That(SkyboxValue<GameObject>(replacement, "Object") != null, Is.True);
                Assert.That(SkyboxValue<ITexture2D[]>(replacement, "Frames").All(frame => (Texture)frame.NativeObject != null), Is.True);
            }
            source.AssertUnchanged("normal-leave-reset-slot-title-load");
            AssertQaAudioMuted();
        }

        private static readonly string[] SkyboxFrameRawHashes =
        {
            "e9adc797bfc451e11534c4c9402daa032998ad0623bc61d5f98160b099dde064",
            "47420e6c8a738a4f9d06f08a77a4cda565e4e4cb5eede4d40fbbc75e99ea66ae",
            "4e78628e919bcb3309d7ebfbbc2069aa8fcc44838ae131e406f0bc2887f4dc1b",
            "077052c6934c6a6f1c476ce3dc1d7f065d0e27ad0918316b1e86aa786da93ebf",
            "0b7908277a5fa29e9227c591452adfe8b594d40c0f398856f0cb2ee18637f0e9",
            "3d6a019c9e563fad1355d0c8ee335d8f3f93f3c69eae0ff7a50335a3a208751c",
            "453f4f64dead1b09f7c523a887408c35216ffdb76727571174a703594c268c71",
            "7ed64adb0bab5ab70745de4f65c6330966519f2161a1a59104843da8779f5ceb",
            "9a110109886c8bd1c49ecb0ecaad0da91e10162d708a8f7dfb3da8812d1ff059",
            "19f99cedc8cf9ab2a6ccd5432758bbc61ec45cb140287c909c2af29c02289973",
            "84f241964b7f427f277a24930a04b70162c0a8a716129d189badd4b124d195c4",
            "f49fafa9ee1a50c7db7fd35346fea88cc9da86462e8dab34691a279e8c7cd3a7",
            "16b05e22db09b73237f3435eda81cad7db9e8a87cc8f2d3a71d18d80ad616e0d",
            "31a49b4ffc864ad720fa94a5c9ddb4c9c3f666fe957373fe9c61a58851ef7d14",
            "e4231b11d87e8b1880cc42282b63fad0dd0a4a0df5c0ea1832fdb98c5bc72618",
            "eb4f2347138d6c13ce789a78f6adcbad969d609b8f81b38f20ee25c5d62b983d",
            "32f42255c111bc7d2c6c4e4a9532f72172bb76af9a2a1290a2e644fa04c762bd",
            "6ee5811d84171eac497bef1282ab1a4d730f1012c438d44f7238c1c546582228",
            "374902edb46b4b68c7cb054c006a47d1c90366720180488b4926c25d12132750",
            "e744839bc21b5c47a3ba68febc2791a23c6e017414c18e40f18d0f652cda1186",
            "8aab971da19ac050a3b966b87570fce84375d99c44dbe798b07996729b7c4555",
            "4aa88414459143d3a8cbf1571ab3ec20f28e9f44f4cba6caf80dcb36cc32d190",
            "16db1664f1616ac32f69d7690fa404ac836c202f299fab3721a611167a90c1ee",
            "1e8d7dc2c56daea169ff9d29a5e05a5d1c37fff57ae02e172ad8a74212716613",
        };

        private static void SkyboxAssertOriginalFrames(SkyboxEffectManager manager)
        {
            var files = (ICpkFileSystem)Field(Get<GameResourceProvider>(), "_fileSystem");
            object[] effects = SkyboxEffects(manager);
            var evidence = new List<object>();
            for (int family = 0; family < 3; family++)
            {
                string sequence = "L" + (family + 1) + "_8";
                var frames = SkyboxValue<ITexture2D[]>(effects.First(effect => SkyboxValue<string>(effect, "Sequence") == sequence), "Frames");
                for (int index = 0; index < 8; index++)
                {
                    string path = FileConstants.EffectScnFolderVirtualPath + "skybox\\effect\\" + sequence + "\\L" +
                        (family + 1) + (index + 1).ToString("D4") + ".tga";
                    Assert.That(files.FileExists(Path.ChangeExtension(path, ".dds")), Is.False, "fresh original input is TGA, no DDS substitution");
                    byte[] raw = files.ReadAllBytes(path);
                    Assert.That(SkyboxHash(raw), Is.EqualTo(SkyboxFrameRawHashes[family * 8 + index]));
                    Assert.That(raw[0], Is.Zero);
                    Assert.That(raw[1], Is.Zero);
                    Assert.That(raw[2], Is.EqualTo(2));
                    Assert.That(raw[16], Is.EqualTo(32));
                    int width = raw[12] | raw[13] << 8;
                    int height = raw[14] | raw[15] << 8;
                    Assert.That(width, Is.EqualTo(64));
                    Assert.That(height, Is.EqualTo(256));
                    Assert.That(raw[17] & 0x30, Is.Zero, "bottom-left original TGA origin");
                    Assert.That(frames[index].Width, Is.EqualTo(width));
                    Assert.That(frames[index].Height, Is.EqualTo(height));
                    // Read through ITexture2D: World usage may upload unreadable
                    // textures, whose retained CPU reader remains the real source.
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int offset = 18 + (y * width + x) * 4;
                            var pixel = frames[index].GetPixel(x, y);
                            if (Mathf.RoundToInt(pixel.r * 255) != raw[offset + 2] || Mathf.RoundToInt(pixel.g * 255) != raw[offset + 1] ||
                                Mathf.RoundToInt(pixel.b * 255) != raw[offset] || Mathf.RoundToInt(pixel.a * 255) != raw[offset + 3])
                                Assert.Fail("Original frame pixel differs: " + path + " at " + x + "," + y);
                        }
                    }
                    evidence.Add(new
                    {
                        path,
                        sha256 = SkyboxHash(raw),
                        width,
                        height,
                        frame = index,
                        textureEntityId = ((Texture2D)frames[index].NativeObject).GetEntityId().ToString()
                    });
                }
            }
            SkyboxWrite("all24-original-texture-pixels", evidence);
        }

        private static Object[] SkyboxOwnedObjects(SkyboxEffectManager manager) => SkyboxEffects(manager)
            .SelectMany(effect => new Object[] { SkyboxValue<GameObject>(effect, "Object"), SkyboxValue<Mesh>(effect, "Mesh") }
                .Concat(SkyboxValue<ITexture2D[]>(effect, "Frames").Select(frame => (Object)frame.NativeObject))).Distinct().ToArray();

        private static void SkyboxAssertFrame(object effect, int expected)
        {
            Assert.That(SkyboxValue<int>(effect, "Frame"), Is.EqualTo(expected));
            var renderer = SkyboxValue<MeshRenderer>(effect, "Renderer");
            Assert.That(renderer.enabled, Is.True);
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            Assert.That(properties.GetTexture("_MainTex"), Is.SameAs(SkyboxValue<ITexture2D[]>(effect, "Frames")[expected].NativeObject));
        }

        private static int SkyboxPixelDifference(Color32[] left, Color32[] right) =>
            left.Zip(right, (a, b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 6 ? 1 : 0).Sum();

        // This uses the manager's actual MAIN camera. Projection/isolation is
        // controlled for visibility; this is not a natural gameplay screenshot.
        private sealed class SkyboxGpu : IDisposable
        {
            private readonly object _effect;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly float _fov, _near, _far, _aspect;
            private readonly int _mask, _layer;
            private readonly bool _hdr, _msaa, _post, _orthographic;
            private readonly CameraClearFlags _clear;
            private readonly Color _background;
            private readonly (Camera Item, bool Enabled)[] _cameras;
            private readonly (MeshRenderer Item, bool Off)[] _renderers;
            private GameObject _wall;
            private Material _wallMaterial;
            internal readonly Camera Camera;
            internal readonly MeshRenderer Renderer;

            internal SkyboxGpu(SkyboxEffectManager manager, object effect)
            {
                _effect = effect;
                Camera = ((Transform)Field(manager, "_camera")).GetComponent<Camera>();
                Assert.That(Camera, Is.Not.Null);
                Renderer = SkyboxValue<MeshRenderer>(effect, "Renderer");
                _position = Camera.transform.position;
                _rotation = Camera.transform.rotation;
                _fov = Camera.fieldOfView;
                _orthographic = Camera.orthographic;
                _near = Camera.nearClipPlane;
                _far = Camera.farClipPlane;
                _aspect = Camera.aspect;
                _mask = Camera.cullingMask;
                _hdr = Camera.allowHDR;
                _msaa = Camera.allowMSAA;
                _post = Camera.GetUniversalAdditionalCameraData().renderPostProcessing;
                _clear = Camera.clearFlags;
                _background = Camera.backgroundColor;
                _layer = Renderer.gameObject.layer;
                _cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).Select(item => (item, item.enabled)).ToArray();
                _renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include).Select(item => (item, item.forceRenderingOff)).ToArray();
                try
                {
                    foreach (var item in _cameras)
                        item.Item.enabled = false;
                    foreach (var item in _renderers)
                        item.Item.forceRenderingOff = item.Item != Renderer;
                    Renderer.gameObject.layer = 31;
                    Camera.cullingMask = 1 << 31;
                    Camera.clearFlags = CameraClearFlags.SolidColor;
                    Camera.backgroundColor = new Color(.1f, .15f, .2f, 1);
                    Camera.orthographic = false;
                    Camera.fieldOfView = 8;
                    Camera.nearClipPlane = .1f;
                    Camera.farClipPlane = 1000;
                    Camera.allowHDR = false;
                    Camera.allowMSAA = false;
                    Camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                    Vector3 direction = SkyboxValue<Mesh>(effect, "Mesh").bounds.center;
                    Camera.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
                    manager.Update(0); // follow actual owning-camera position, no age change
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal void CreateFarOpaqueWall()
            {
                Assert.That(_wall, Is.Null);
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                Assert.That(shader, Is.Not.Null);
                _wallMaterial = new Material(shader);
                _wallMaterial.SetColor("_BaseColor", new Color(.3f, .1f, .05f, 1));
                _wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _wall.name = "Controlled opaque depth beyond skybox cube";
                _wall.layer = 31;
                _wall.transform.SetPositionAndRotation(Camera.transform.position + Camera.transform.forward * 300, Camera.transform.rotation);
                _wall.transform.localScale = new Vector3(100, 100, 1);
                _wall.GetComponent<MeshRenderer>().sharedMaterial = _wallMaterial;
                Assert.That(Vector3.Distance(Camera.transform.position, Renderer.bounds.center), Is.LessThan(300));
            }

            internal void RemoveWall()
            {
                if (_wall != null)
                    _wall.GetComponent<MeshRenderer>().forceRenderingOff = true;
                Object.Destroy(_wall);
                Object.Destroy(_wallMaterial);
                _wall = null;
                _wallMaterial = null;
            }

            internal Color32[] Capture(Vector2Int size, string label)
            {
                AssertQaAudioMuted();
                var target = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var reader = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, true);
                RenderTexture previous = RenderTexture.active;
                RenderTexture oldTarget = Camera.targetTexture;
                try
                {
                    target.Create();
                    Camera.targetTexture = target;
                    Camera.aspect = (float)size.x / size.y;
                    RenderPipeline.SubmitRenderRequest(Camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    RenderTexture.active = target;
                    reader.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                    reader.Apply();
                    if (TryGetSkyboxOutput(label + "-" + size.x + "x" + size.y, out string stem))
                    {
                        File.WriteAllBytes(stem + ".png", reader.EncodeToPNG());
                        Matrix4x4 view = Camera.worldToCameraMatrix;
                        var frames = SkyboxValue<ITexture2D[]>(_effect, "Frames");
                        int frame = SkyboxValue<int>(_effect, "Frame");
                        File.WriteAllText(stem + ".json", JsonConvert.SerializeObject(new
                        {
                            label,
                            width = size.x,
                            height = size.y,
                            actualOwningMainCamera = true,
                            controlledProjectionAndRenderRequest = true,
                            normalOverlayOrHardwareCapture = false,
                            scene = Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneName,
                            entry = SkyboxEntries[Array.IndexOf(SkyboxRooms, Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneName.ToLowerInvariant())],
                            cameraPosition = new[] { Camera.transform.position.x, Camera.transform.position.y, Camera.transform.position.z },
                            cameraRotation = new[] { Camera.transform.rotation.x, Camera.transform.rotation.y, Camera.transform.rotation.z, Camera.transform.rotation.w },
                            worldToCamera = Enumerable.Range(0, 16).Select(index => view[index]).ToArray(),
                            cameraMask = Camera.cullingMask,
                            objectLayer = Renderer.gameObject.layer,
                            time = SkyboxValue<float>(_effect, "Time"),
                            frame,
                            sequence = SkyboxValue<string>(_effect, "Sequence"),
                            textureEntityId = frame >= 0 ? ((Texture2D)frames[frame].NativeObject).GetEntityId().ToString() : null,
                            expectedOriginalTexture = frame >= 0 ? FileConstants.EffectScnFolderVirtualPath + "skybox\\effect\\L2_8\\L2" + (frame + 1).ToString("D4") + ".tga" : null,
                            forceRenderingOff = Renderer.forceRenderingOff,
                            depthControl = _wall != null,
                        }, Formatting.Indented));
                    }
                    return reader.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = previous;
                    Camera.targetTexture = oldTarget;
                    target.Release();
                    Object.Destroy(target);
                    Object.Destroy(reader);
                }
            }

            public void Dispose()
            {
                RemoveWall();
                foreach (var item in _renderers)
                    if (item.Item != null)
                        item.Item.forceRenderingOff = item.Off;
                foreach (var item in _cameras)
                    if (item.Item != null)
                        item.Item.enabled = item.Enabled;
                if (Renderer != null)
                    Renderer.gameObject.layer = _layer;
                Camera.transform.SetPositionAndRotation(_position, _rotation);
                Camera.orthographic = _orthographic;
                Camera.fieldOfView = _fov;
                Camera.nearClipPlane = _near;
                Camera.farClipPlane = _far;
                Camera.aspect = _aspect;
                Camera.cullingMask = _mask;
                Camera.allowHDR = _hdr;
                Camera.allowMSAA = _msaa;
                Camera.clearFlags = _clear;
                Camera.backgroundColor = _background;
                Camera.GetUniversalAdditionalCameraData().renderPostProcessing = _post;
            }
        }
    }
}
#endif
