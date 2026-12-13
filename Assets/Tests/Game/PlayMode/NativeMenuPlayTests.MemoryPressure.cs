// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.FileSystem;
    using Data;
    using Engine.Services;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureFloorChangeEvictsOnlyTheDepartedModelAndReloadsOnReturn()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var cache = (ITextureCache)Field(resources, "_textureCache");
            var textures = (IDictionary)Field(cache, "_textureCache");
            var files = (IDictionary)Field(resources, "_gameResourceFileCache");
            var first = SceneStorageLoad("m16", "1").GetSceneInfo();
            string directory = FileConstants.GetGameObjectModelFileVirtualPath(first, string.Empty);
            string nav = FileConstants.GetNavFileVirtualPath(first.CityName, first.Model).ToLower();
            bool InDirectory(string key) => key.StartsWith(directory, StringComparison.OrdinalIgnoreCase);
            string key = textures.Keys.Cast<string>().First(path => InDirectory(path) && path.EndsWith("|world", StringComparison.Ordinal));
            Assert.That(cache.TryGet(key, out var original), Is.True);
            Assert.That(((IDictionary)files[typeof(NavFile)]).Contains(nav), Is.True);
            Assert.That(((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().Any(InDirectory), Is.True);

            SceneStorageLoad("m16", "1");
            Assert.That(cache.TryGet(key, out var reused), Is.True);
            Assert.That(reused.texture, Is.SameAs(original.texture));
            SceneStorageLoad("m16", "2");
            Assert.That(cache.TryGet(key, out _), Is.False);
            Assert.That(original.texture.IsNativeObjectDisposed, Is.True);
            Assert.That(((IDictionary)files[typeof(NavFile)]).Contains(nav), Is.False);
            Assert.That(((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().Any(InDirectory), Is.False);

            SceneStorageLoad("m16", "1");
            Assert.That(cache.TryGet(key, out var reloaded), Is.True);
            Assert.That(reloaded.texture.IsNativeObjectDisposed, Is.False);
            var archives = Get<ICpkFileSystem>();
            string path = ((IDictionary)files[typeof(PolFile)]).Keys.Cast<string>().First(InDirectory);
            Assert.That(archives.FileExists(path, out string archive), Is.True);
            archives.LoadArchiveIntoMemory(archive);
            object loaded = ((IDictionary)Field(archives, "_cpkArchives"))[archive];
            Assert.That(Field(loaded, "_inMemoryArchiveData"), Is.Not.Null);
            using (var stream = archives.OpenRead(path))
            {
                Call(Pal3.Instance, "OnLowMemory");
                Assert.That(Field(loaded, "_inMemoryArchiveData"), Is.Null);
                Assert.That(files.Contains(typeof(PolFile)), Is.False);
                using var copy = new System.IO.MemoryStream();
                stream.CopyTo(copy);
                Assert.That(copy.ToArray(), Is.EqualTo(archives.ReadAllBytes(path)));
            }
            yield return null;
            Assert.That(reloaded.texture.IsNativeObjectDisposed, Is.False);
            Assert.That(cache.TryGet(key, out _), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureWhileAnimatedObjectIsHiddenKeepsItsPlaybackModel()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            var (_, target) = Native17Load(story: true);
            using var pause = new Native17PausedWorld();
            var playback = target.NativeType17Playback;
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 0));
            Assert.That(target.IsActivated, Is.False);
            Call(Pal3.Instance, "OnLowMemory");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(target.ObjectInfo.Id, 1));
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.NativeType17Playback, Is.SameAs(playback));
            Assert.That(target.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo((float)playback.RootTime));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MemoryPressureDuringBattleKeepsStartupModelsAndAllowsReentry()
        {
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            var coordinator = Get<BattleCoordinator>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                var data = (BattleData)Field(manager, "_data");
                var preload = (System.Threading.Tasks.Task)Field(data, "_environment");
                Assert.That(preload, Is.Not.Null);
                Assert.That(preload.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(data.EnvironmentData, Is.Not.Null);
                var partyModels = (IDictionary)Field(data, "_partyModels");
                Assert.That(partyModels, Is.Not.Empty);
                var prepared = partyModels.Keys.Cast<string>().ToDictionary(path => path, path => partyModels[path]);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    var session = manager.Session;
                    Assert.That(session, Is.Not.Null);
                    var view = ((BattlePreview)Field(manager, "_view")).View;
                    if (attempt == 0)
                    {
                        Assert.That(view.PreparedEnvironment, Is.SameAs(data.EnvironmentData));
                        Assert.That(view.PreparedEnvironment, Is.Not.Null);
                        Call(Pal3.Instance, "OnLowMemory");
                        Call(Pal3.Instance, "OnLowMemory");
                        Assert.That(Field(data, "_environment"), Is.Null);
                    }
                    Assert.That(view.PreparedEnvironment, Is.Null);
                    yield return null;
                    Assert.That(manager.Session, Is.SameAs(session));
                    var retained = (IDictionary)Field(Field(manager, "_data"), "_partyModels");
                    foreach (var pair in prepared)
                        Assert.That(retained[pair.Key], Is.SameAs(pair.Value), pair.Key);
                    Call(coordinator, "CancelActiveBattle", true, false);
                    states.TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                settings.IsTurnBasedCombatEnabled = combat;
                states.TryGoToState(GameState.Gameplay);
            }
        }
    }
}
