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
    using System.Security.Cryptography;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Core.FileSystem;
    using Data;
    using Effect.PostProcessing;
    using Engine.Services;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnderwaterOriginalQ07FragmentsRespectWorldTickOrderAndPublicTownCheckpoint()
        {
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progressAndFiles = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var clock = new ScreenEffectClockIsolation();
            SceneStorageLoad("q07", "q07");
            var scripts = Get<ScriptManager>();
            var effects = Get<PostProcessManager>();
            var native = UnityEngine.Camera.main.GetComponent<Pal3ScreenEffects>().NativeUnderwater;
            Assert.That(native, Is.Not.Null);
            Assert.That(native.Time, Is.Zero, "Run this new Host whole in its own fresh game process, not after another mode0 consumer.");
            Assert.That(native.HasUpdated, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
            var resources = Get<GameResourceProvider>();
            string path = FileConstants.GetSceneSceFileVirtualPath("q07");
            byte[] raw = ((ICpkFileSystem)Field(resources, "_fileSystem")).ReadAllBytes(path);
            using (var sha = SHA256.Create())
                Assert.That(BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant(),
                    Is.EqualTo("82ac48442e84770ef156f7beddd49b516330cbd639cf58b4c7155e53838d5cad"));
            SceFile original = resources.GetGameResourceFile<SceFile>(path, useCache: false, data: raw);
            byte[] block = original.ScriptBlocks[1302].ScriptData;
            byte[] enable = block.Skip(914).Take(8).ToArray(), disable = block.Skip(1110).Take(8).ToArray();
            Assert.That(enable, Is.EqualTo(new byte[] { 141, 0, 0, 0, 0, 0, 0, 0 }));
            Assert.That(disable, Is.EqualTo(new byte[] { 141, 0, 0, 0, 255, 255, 255, 255 }));
            // Real original payloads + controlled markers, not the entire
            // Q07/1302 plot or a claim of its dialogue/battle route completion.
            using var timing = new UnderwaterTimingScripts(enable, disable);
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(UnderwaterTimingScripts.Marker, 0);
            Assert.That(scripts.AddScript(UnderwaterTimingScripts.EnableId), Is.True);
            bool sawEnable = false, hasUpdatedAtEnable = true;
            float timeAtEnable = -1;
            double deadline = UnityEngine.Time.realtimeSinceStartupAsDouble + 20;
            yield return new WaitUntil(() =>
            {
                if (!sawEnable && variables.Get(UnderwaterTimingScripts.Marker) == 1)
                {
                    // WaitUntil is evaluated after Update, before LateUpdate.
                    // Record at the actual script frame, not a later poll.
                    sawEnable = true;
                    hasUpdatedAtEnable = native.HasUpdated;
                    timeAtEnable = native.Time;
                }
                return sawEnable || UnityEngine.Time.realtimeSinceStartupAsDouble > deadline;
            });
            Assert.That(sawEnable, Is.True);
            Assert.That(hasUpdatedAtEnable, Is.False, "The native adapter must run BEFORE the script's first141 enable.");
            Assert.That(timeAtEnable, Is.Zero);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.Zero);
            yield return Wait(() => native.HasUpdated && native.Time > 0, "next actual world tick performs the first folded update");
            float pausedTime = native.Time;
            Func<bool> previousPause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                yield return null;
                yield return null;
                Assert.That(native.Time, Is.EqualTo(pausedTime), "Actual Pal3.Update pause gate, not a manually called adapter pretending to read pause.");
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = previousPause;
            }
            float beforeDisable = native.Time, timeAtDisable = -1;
            bool sawDisable = false;
            Assert.That(scripts.AddScript(UnderwaterTimingScripts.DisableId), Is.True);
            deadline = UnityEngine.Time.realtimeSinceStartupAsDouble + 20;
            yield return new WaitUntil(() =>
            {
                if (!sawDisable && variables.Get(UnderwaterTimingScripts.Marker) == 2)
                {
                    sawDisable = true;
                    timeAtDisable = native.Time;
                }
                return sawDisable || UnityEngine.Time.realtimeSinceStartupAsDouble > deadline;
            });
            Assert.That(sawDisable, Is.True);
            Assert.That(timeAtDisable, Is.GreaterThan(beforeDisable), "The last enabled pre-script tick must occur before the original disable command.");
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
            yield return null;
            yield return null;
            Assert.That(native.Time, Is.EqualTo(timeAtDisable));
            Pal3.Instance.Execute(new EffectSetScreenEffectCommand(0));
            yield return UnderwaterCaptureActualWorldPair("q07-original-payload", native);

            Texture2D generated = native.Texture;
            SceneStorageLoad("q01", "b");
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "legal checkpoint town after real cross-city transition");
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.Zero, "Ordinary scene leave must not invent a water-disable writer.");
            Assert.That(UnityEngine.Camera.main.GetComponent<Pal3ScreenEffects>().NativeUnderwater, Is.SameAs(native));
            Assert.That(native.Texture, Is.SameAs(generated));
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(3), Is.True);
            Pal3.Instance.Execute(new EffectSetScreenEffectCommand(1));
            Assert.That(saves.TryLoadSlot(3, saves.GetSlotCardData(3).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "public slot load restores the legal mode0 town checkpoint");
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q01", "b")));
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.Zero);
            Assert.That(native.IsDisposed, Is.False);
            Assert.That(native.Texture, Is.SameAs(generated), "Archive stores mode, not an invented bump-image/phase history.");
            yield return UnderwaterCaptureActualWorldPair("q01-public-slot-restored", native);
            float retainedAtReset = native.Time;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
            Assert.That(native.Time, Is.EqualTo(retainedAtReset));
            Assert.That(native.HasUpdated, Is.True);
            Assert.That(native.Texture, Is.SameAs(generated));
            AssertQaAudioMuted();
        }

        private static IEnumerator UnderwaterCaptureActualWorldPair(string name, UnderwaterEffect native)
        {
            var camera = UnityEngine.Camera.main;
            var effects = Get<PostProcessManager>();
            Func<bool> previousPause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                float time = native.Time;
                Color32[] active = null, neutral = null;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(camera, "underwater-" + name, pixels => active = pixels);
                Assert.That(native.Material.GetTexture("_UnderwaterBumpMap"), Is.SameAs(native.Texture));
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(-1));
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(camera, "underwater-" + name + "-neutral", pixels => neutral = pixels);
                Assert.That(active.Where((pixel, index) => Math.Abs(pixel.r - neutral[index].r) > 3 ||
                    Math.Abs(pixel.g - neutral[index].g) > 3 || Math.Abs(pixel.b - neutral[index].b) > 3).Count(), Is.GreaterThan(100));
                Assert.That(native.Time, Is.EqualTo(time));
                Debug.Log($"UNDERWATER_ACTUAL_WORLD name={name} time={time:R} phase={native.Phase:R} hasUpdated={native.HasUpdated} mode={effects.GetCurrentAppliedEffectMode()}; actual original payload/controlled timing, not full1302 plot.");
            }
            finally
            {
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(0));
                GameTimeProvider.Instance.PauseRequested = previousPause;
            }
        }

        private sealed class UnderwaterTimingScripts : IDisposable
        {
            internal const uint EnableId = 62080, DisableId = 62081;
            internal const ushort Marker = 0xF6A0;
            private readonly ScriptManager _manager = Get<ScriptManager>();
            private readonly SceFile _source;
            private readonly Dictionary<uint, byte[]> _added = new();

            internal UnderwaterTimingScripts(byte[] enable, byte[] disable)
            {
                _source = (SceFile)Field(_manager, "_currentSceFile");
                Assert.That(_manager.GetNumberOfRunningScripts(), Is.Zero);
                try
                {
                    Add(EnableId, enable, 1);
                    Add(DisableId, disable, 2);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void Add(uint id, byte[] originalCommand, int marker)
            {
                Assert.That(_source.ScriptBlocks.ContainsKey(id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                // The real runner defaults to asynchronous (one command per
                // frame). This controlled synchronous prefix keeps the original
                // 141 payload and marker in the SAME actual Execute loop.
                writer.Write((ushort)2);
                writer.Write((ushort)0);
                writer.Write(2);
                writer.Write(originalCommand);
                writer.Write((ushort)13);
                writer.Write((ushort)1);
                writer.Write(marker);
                writer.Write(Marker);
                byte[] bytes = stream.ToArray();
                _source.ScriptBlocks.Add(id, new SceScriptBlock
                {
                    Id = id,
                    Description = "Controlled original Q07/1302 fragment + timing marker",
                    ScriptData = bytes,
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                _added.Add(id, bytes);
            }

            public void Dispose()
            {
                try
                {
                    Call(_manager, "ClearScripts");
                }
                finally
                {
                    foreach (var item in _added)
                        if (_source.ScriptBlocks.TryGetValue(item.Key, out var block) && ReferenceEquals(block.ScriptData, item.Value))
                            _source.ScriptBlocks.Remove(item.Key);
                }
            }
        }
    }
}
#endif
