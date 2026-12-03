// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Effect.PostProcessing;
    using Effect.Runtime;
    using Engine.Services;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using Settings;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;

    [Category("LocalGameData")]
    public sealed class UnderwaterPlayTests
    {
        [UnityTest]
        public IEnumerator UnderwaterSignedDataAndPureEnabledTimeUseIndependentNonBoundaryVectors()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            ScreenEffectClockIsolation.AssertQaMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            uint crt = Scene.SceneObjects.NativeType17Random.State;
            uint battle = Scene.SceneObjects.NativeBattleRandom.State, calls = Scene.SceneObjects.NativeBattleRandom.CallCount;
            var noise = new ConstantNoise(5);
            using var fixture = new UnderwaterFixture(noise);
            UnderwaterEffect effect = fixture.Effect;
            Texture2D texture = effect.Texture;
            Assert.That((texture.width, texture.height), Is.EqualTo((256, 256)));
            Assert.That(texture.graphicsFormat, Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm), "Signed data must not be uploaded as sRGB colors.");
            Assert.That(texture.mipmapCount, Is.EqualTo(1));
            Assert.That(texture.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(texture.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
            Assert.That(noise.Calls, Is.EqualTo(256 * 256 * 2));
            Assert.That(noise.AllBoundsWere16, Is.True);
            Color32[] bytes = texture.GetPixels32();
            Assert.That(bytes.All(pixel => pixel.b == 0 && pixel.a == 255), Is.True);
            // Independently calculated source inputs with rand%16=(5,5).
            // These casts are far from integer boundaries; no full generator
            // or production helper is copied into the expected-value oracle.
            Assert.That(bytes[32 * 256 + 29], Is.EqualTo(new Color32(113, 74, 0, 255))); // Du-15,Dv-54
            Assert.That(bytes[154 * 256 + 13], Is.EqualTo(new Color32(147, 67, 0, 255))); // Du19,Dv-61
            Assert.That(bytes[44 * 256 + 83], Is.EqualTo(new Color32(155, 178, 0, 255))); // Du27,Dv50
            Assert.That(bytes.All(pixel => pixel.r > 0 && pixel.g > 0), Is.True, "The actual generated source domain excludes signed-128.");
            Assert.That(effect.Time, Is.Zero);
            Assert.That(effect.Phase, Is.Zero);
            Assert.That(effect.HasUpdated, Is.False);
            effect.Advance(0);
            Assert.That(effect.HasUpdated, Is.True, "An admitted zero tick changes ordinary initial UV into the source's folded UV.");
            Assert.That(effect.Time, Is.Zero);
            effect.Advance(1.25f);
            Assert.That(effect.Time, Is.EqualTo(.5f).Within(.000001f));
            Assert.That(effect.Phase, Is.EqualTo(.25f).Within(.000001f));
            effect.Advance(3.125f);
            Assert.That(effect.Time, Is.EqualTo(1.75f).Within(.000001f));
            effect.Advance(1.25f);
            Assert.That(effect.Time, Is.EqualTo(.25f).Within(.000001f));
            using (var large = new UnderwaterFixture(new System.Random(123), layer: 28))
            {
                large.Effect.Advance(12.5f);
                Assert.That(large.Effect.Time, Is.EqualTo(3f).Within(.000001f), "The source subtracts two once; this controlled pure tick is not a natural frame-duration claim.");
            }
            Assert.That(Scene.SceneObjects.NativeType17Random.State, Is.EqualTo(crt));
            Assert.That(Scene.SceneObjects.NativeBattleRandom.State, Is.EqualTo(battle));
            Assert.That(Scene.SceneObjects.NativeBattleRandom.CallCount, Is.EqualTo(calls));
            Texture2D ownedTexture = effect.Texture;
            Material ownedMaterial = effect.Material;
            effect.Dispose();
            Assert.That(effect.IsDisposed, Is.True);
            Assert.That(effect.IsActiveFor(fixture.Camera), Is.False);
            Assert.That(fixture.Owner.NativeUnderwater, Is.Null);
            Assert.That(fixture.Owner.Distortion, Is.False);
            yield return Frames();
            Assert.That(ownedTexture == null, Is.True);
            Assert.That(ownedMaterial == null, Is.True);
        }

        [UnityTest]
        public IEnumerator UnderwaterActualShaderPreservesSignedDirectionInitialFoldClampAndFullAspect()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            ScreenEffectClockIsolation.AssertQaMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            using var fixture = new UnderwaterFixture(new System.Random(582));
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                fixture.Resize(size.x, size.y);
                fixture.Owner.Distortion = false;
                yield return Frames();
                Color32[] plain = fixture.Read("underwater-neutral-" + size.x + "x" + size.y);
                fixture.Owner.Distortion = true;
                yield return Frames();
                Color32[] initial = fixture.Read("underwater-initial-" + size.x + "x" + size.y);
                Assert.That(Changed(plain, initial), Is.GreaterThan(100));
                Assert.That(fixture.Effect.HasUpdated, Is.False, "Rendering must not create the first simulation tick.");
                // Source-derived sign oracle at canonical (.25,.75): initial
                // bump samples (.25,.75), near +cos maximum; Du,Dv positive.
                // ReadPixels has bottom origin, so positive canonical V lowers G.
                Vector2 neutralMean = MeanPatch(plain, size.x, size.y, .25f, .75f);
                Vector2 initialMean = MeanPatch(initial, size.x, size.y, .25f, .75f);
                Assert.That(initialMean.x, Is.GreaterThan(neutralMean.x + .1f));
                Assert.That(initialMean.y, Is.LessThan(neutralMean.y - .1f));
                fixture.Effect.Advance(0);
                yield return Frames();
                Color32[] folded = fixture.Read("underwater-fold0-" + size.x + "x" + size.y);
                Vector2 foldedMean = MeanPatch(folded, size.x, size.y, .25f, .75f);
                // Actual source fold at phase0 maps this point to(.25,.5),
                // the opposite cos sign: both displacements reverse.
                Assert.That(foldedMean.x, Is.LessThan(neutralMean.x - .1f));
                Assert.That(foldedMean.y, Is.GreaterThan(neutralMean.y + .1f));
                Assert.That(Changed(initial, folded), Is.GreaterThan(100));
                Color32[] bump = fixture.Effect.Texture.GetPixels32();
                Assert.That(Enumerable.Range(64, 128).Count(y => bump[y * 256].r < 128), Is.GreaterThan(20),
                    "There are real outward-U samples at the left edge; a wrap-scene negative cannot pass vacuously.");
                for (int y = size.y / 4; y < size.y * 3 / 4; y++)
                    Assert.That(folded[y * size.x], Is.EqualTo(plain[y * size.x]), "Scene clamp keeps the left blue border, not the opposite red edge.");
                float time = fixture.Effect.Time;
                yield return Frames();
                Assert.That(fixture.Read(), Is.EqualTo(folded));
                Assert.That(fixture.Effect.Time, Is.EqualTo(time));
                fixture.Owner.Distortion = false;
                yield return Frames();
                Assert.That(fixture.Read(), Is.EqualTo(plain));
                // A new actual owner is needed for the next ratio's INITIAL
                // UV, not a private HasUpdated/phase setter.
                fixture.RecreateEffect(new System.Random(582));
            }
        }

        [UnityTest]
        public IEnumerator UnderwaterManagerModesRetentionRetirementAndTwoCamerasKeepTheirOwnState()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            ScreenEffectClockIsolation.AssertQaMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            yield return CheckFailedConstructionRollback();
            using var a = new UnderwaterFixture(manager: true, borrowedEnabled: false, borrowedDistortion: true);
            using var b = new UnderwaterFixture(manager: true, layer: 28);
            a.Manager.Execute(new EffectSetScreenEffectCommand(-1));
            a.Manager.Update(10);
            Assert.That(a.Effect.Time, Is.Zero);
            Assert.That(a.Effect.HasUpdated, Is.False);
            a.Manager.Execute(new EffectSetScreenEffectCommand(0));
            a.Manager.Update(1.25f); // controlled adapter input, not a claim that Update itself reads global pause
            float retained = a.Effect.Time;
            Texture2D retainedTexture = a.Effect.Texture;
            Assert.That(retained, Is.EqualTo(.5f).Within(.000001f));
            foreach (int mode in new[] { 1, -1 })
            {
                a.Manager.Execute(new EffectSetScreenEffectCommand(mode));
                a.Manager.Update(10);
                Assert.That(a.Effect.Time, Is.EqualTo(retained));
                Assert.That(a.Effect.HasUpdated, Is.True);
                Assert.That(a.Effect.Texture, Is.SameAs(retainedTexture));
            }
            a.Manager.Execute(new EffectSetScreenEffectCommand(0));
            a.Manager.Execute(new ResetGameStateCommand());
            a.Manager.Update(10);
            Assert.That(a.Effect.Time, Is.EqualTo(retained));
            Assert.That(a.Effect.Texture, Is.SameAs(retainedTexture));
            Assert.That(a.Owner.Distortion, Is.False);
            a.Manager.Execute(new EffectSetScreenEffectCommand(0));
            a.Owner.enabled = false;
            a.Manager.Update(10);
            Assert.That(a.Effect.Time, Is.EqualTo(retained));
            a.Owner.enabled = true;
            a.Manager.Update(.3125f);
            Assert.That(a.Effect.Time, Is.EqualTo(.625f).Within(.000001f));
            b.Manager.Execute(new EffectSetScreenEffectCommand(0));
            b.Manager.Update(3.125f);
            Assert.That(b.Effect.Time, Is.EqualTo(1.25f).Within(.000001f));
            Assert.That(ReferenceEquals(a.Effect.Material, b.Effect.Material), Is.False);
            Assert.That(ReferenceEquals(a.Effect.Texture, b.Effect.Texture), Is.False);
            yield return Frames();
            Color32[] firstA = a.Read("underwater-camera-a"), firstB = b.Read("underwater-camera-b");
            Assert.That(Changed(firstA, firstB), Is.GreaterThan(100));
            float timeA = a.Effect.Time, timeB = b.Effect.Time;
            yield return Frames();
            Assert.That(a.Read(), Is.EqualTo(firstA));
            Assert.That(b.Read(), Is.EqualTo(firstB));
            Assert.That(a.Effect.Time, Is.EqualTo(timeA));
            Assert.That(b.Effect.Time, Is.EqualTo(timeB));
            int children = a.Camera.transform.childCount;
            Assert.Throws<InvalidOperationException>(() => new PostProcessManager(a.Profile, a.Camera, a.Settings,
                () => a.SnowResources.Texture("effect\\snow.tga")));
            Assert.That(a.Camera.transform.childCount, Is.EqualTo(children));
            Assert.That(a.Owner.NativeUnderwater, Is.SameAs(a.Effect));
            Assert.That(a.Owner.Distortion, Is.True);
            Assert.That(a.Effect.Time, Is.EqualTo(timeA));
            Texture2D owned = a.Effect.Texture;
            Material ownedMaterial = a.Effect.Material;
            a.Manager.Dispose();
            Assert.That(a.Owner.NativeUnderwater, Is.Null);
            Assert.That(a.Owner.Distortion, Is.True);
            Assert.That(a.Owner.enabled, Is.False);
            Assert.That(a.Effect.IsDisposed, Is.True);
            a.Manager.Update(1);
            yield return Frames();
            Assert.That(owned == null, Is.True);
            Assert.That(ownedMaterial == null, Is.True);
            Assert.That(b.Read(), Is.EqualTo(firstB), "Retiring A must not destroy B or overwrite its per-render data.");
        }

        private static IEnumerator CheckFailedConstructionRollback()
        {
            var root = new GameObject("Controlled failed underwater construction");
            var camera = root.AddComponent<Camera>();
            camera.enabled = false;
            camera.allowHDR = false;
            var owner = root.AddComponent<Pal3ScreenEffects>();
            owner.enabled = false;
            owner.Distortion = true;
            owner.Snow = true;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            var stack = cameraData.volumeStack;
            bool postProcessing = cameraData.renderPostProcessing;
            var profile = UnityEngine.Object.Instantiate(Resources.Load<VolumeProfile>("PostProcessing/Post-processing Profile"));
            using var settings = new GameSettings(new InMemoryKeyValueStore());
            Material[] oldMaterials = Resources.FindObjectsOfTypeAll<Material>();
            Texture2D[] oldTextures = Resources.FindObjectsOfTypeAll<Texture2D>();
            Material[] createdMaterials = Array.Empty<Material>();
            Texture2D[] createdTextures = Array.Empty<Texture2D>();
            PostProcessManager unexpected = null;
            int factoryCalls = 0;
            try
            {
                var failure = Assert.Throws<InvalidOperationException>(() => unexpected = new PostProcessManager(profile, camera, settings, () =>
                {
                    factoryCalls++;
                    // This actual factory executes after native generation,
                    // before publication. Only retain this constructor's new
                    // named objects for passive lifetime observation/cleanup.
                    createdMaterials = Resources.FindObjectsOfTypeAll<Material>().Where(item => item.name == "Original underwater" &&
                        !oldMaterials.Any(old => ReferenceEquals(old, item))).ToArray();
                    createdTextures = Resources.FindObjectsOfTypeAll<Texture2D>().Where(item => item.name == "Original underwater signed bump" &&
                        !oldTextures.Any(old => ReferenceEquals(old, item))).ToArray();
                    throw new InvalidOperationException("Controlled snow factory failure after native generation");
                }));
                Assert.That(failure.Message, Is.EqualTo("Controlled snow factory failure after native generation"));
                Assert.That(factoryCalls, Is.EqualTo(1));
                Assert.That(createdMaterials.Length, Is.EqualTo(1));
                Assert.That(createdTextures.Length, Is.EqualTo(1));
                Assert.That(owner.NativeUnderwater, Is.Null);
                Assert.That(owner.ParticleSnow, Is.Null);
                Assert.That(owner.enabled, Is.False);
                Assert.That(owner.Distortion, Is.True);
                Assert.That(owner.Snow, Is.True);
                Assert.That(camera.allowHDR, Is.False);
                Assert.That(cameraData.volumeStack, Is.SameAs(stack));
                Assert.That(cameraData.renderPostProcessing, Is.EqualTo(postProcessing));
                yield return Frames();
                Assert.That(camera.transform.childCount, Is.Zero);
                Assert.That(createdMaterials.All(item => item == null), Is.True);
                Assert.That(createdTextures.All(item => item == null), Is.True);
            }
            finally
            {
                unexpected?.Dispose();
                foreach (Material item in createdMaterials)
                    if (item != null)
                        UnityEngine.Object.Destroy(item);
                foreach (Texture2D item in createdTextures)
                    if (item != null)
                        UnityEngine.Object.Destroy(item);
                UnityEngine.Object.Destroy(profile);
                UnityEngine.Object.Destroy(root);
            }
        }

        private static IEnumerator Frames()
        {
            yield return null;
            yield return null;
        }

        private static int Changed(Color32[] a, Color32[] b) => a.Where((pixel, index) =>
            Math.Abs(pixel.r - b[index].r) > 3 || Math.Abs(pixel.g - b[index].g) > 3 || Math.Abs(pixel.b - b[index].b) > 3).Count();

        private static Vector2 MeanPatch(Color32[] pixels, int width, int height, float canonicalU, float canonicalV)
        {
            int x = (int)(width * canonicalU), y = (int)(height * (1 - canonicalV));
            Vector2 sum = Vector2.zero;
            for (int dy = -8; dy <= 8; dy++)
                for (int dx = -8; dx <= 8; dx++)
                {
                    Color32 pixel = pixels[(y + dy) * width + x + dx];
                    sum += new Vector2(pixel.r, pixel.g);
                }
            return sum / (17 * 17);
        }

        private sealed class ConstantNoise : System.Random
        {
            private readonly int _value;
            internal int Calls;
            internal bool AllBoundsWere16 = true;

            internal ConstantNoise(int value) => _value = value;

            public override int Next(int maxValue)
            {
                Calls++;
                AllBoundsWere16 &= maxValue == 16;
                return _value;
            }
        }

        private sealed class UnderwaterFixture : IDisposable
        {
            internal readonly Camera Camera;
            internal readonly Pal3ScreenEffects Owner;
            internal UnderwaterEffect Effect;
            internal readonly PostProcessManager Manager;
            internal readonly VolumeProfile Profile;
            internal readonly GameSettings Settings;
            internal readonly EffectResources SnowResources;
            private readonly GameObject _surface;
            private readonly Texture2D _pattern;
            private readonly Material _sourceMaterial;
            internal RenderTexture Target;
            private bool _disposed;

            internal UnderwaterFixture(System.Random noise = null, bool manager = false, int layer = 29,
                bool borrowedEnabled = true, bool borrowedDistortion = false)
            {
                var root = new GameObject("Controlled original underwater camera");
                try
                {
                    root.layer = layer;
                    Camera = root.AddComponent<Camera>();
                    Camera.transform.position = Vector3.one * 10000;
                    Camera.clearFlags = CameraClearFlags.SolidColor;
                    Camera.backgroundColor = Color.black;
                    Camera.orthographic = true;
                    Camera.orthographicSize = 1;
                    Camera.nearClipPlane = .1f;
                    Camera.farClipPlane = 20;
                    Camera.allowHDR = false;
                    Camera.allowMSAA = false;
                    Camera.cullingMask = 1 << layer;
                    Owner = root.AddComponent<Pal3ScreenEffects>();
                    Owner.enabled = borrowedEnabled;
                    Owner.Distortion = borrowedDistortion;
                    _surface = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    _surface.layer = layer;
                    _surface.transform.SetParent(root.transform, false);
                    _surface.transform.localPosition = Vector3.forward * 3;
                    _pattern = MakePattern();
                    _sourceMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                    _sourceMaterial.SetTexture("_BaseMap", _pattern);
                    _sourceMaterial.SetColor("_BaseColor", Color.white);
                    _surface.GetComponent<MeshRenderer>().sharedMaterial = _sourceMaterial;
                    if (manager)
                    {
                        Settings = new GameSettings(new InMemoryKeyValueStore());
                        Settings.BloomEnabled = false;
                        Profile = UnityEngine.Object.Instantiate(Resources.Load<VolumeProfile>("PostProcessing/Post-processing Profile"));
                        SnowResources = SnowParticlesPlayTests.OpenResources();
                        Manager = new PostProcessManager(Profile, Camera, Settings, () => SnowResources.Texture("effect\\snow.tga"));
                        Effect = Owner.NativeUnderwater;
                    }
                    else
                    {
                        Effect = new UnderwaterEffect(Camera, Owner, noise);
                        Owner.NativeUnderwater = Effect; // explicit controlled current-owner setup, not a fake service
                        Owner.enabled = true;
                        Owner.Distortion = true;
                    }
                    Assert.That(Effect, Is.Not.Null);
                    Resize(800, 600);
                }
                catch
                {
                    Dispose();
                    if (Camera == null)
                        UnityEngine.Object.Destroy(root);
                    throw;
                }
            }

            internal void RecreateEffect(System.Random noise)
            {
                Assert.That(Manager, Is.Null);
                Effect.Dispose();
                Effect = new UnderwaterEffect(Camera, Owner, noise);
                Owner.NativeUnderwater = Effect;
                Owner.Distortion = true;
            }

            internal void Resize(int width, int height)
            {
                Camera.targetTexture = null;
                if (Target != null)
                    UnityEngine.Object.Destroy(Target);
                Target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Target.Create();
                Camera.targetTexture = Target;
                Camera.aspect = (float)width / height;
                _surface.transform.localScale = new Vector3(2 * Camera.aspect, 2, 1);
            }

            internal Color32[] Read(string name = null) => ScreenEffectsPlayTests.Read(Target, name);

            private static Texture2D MakePattern()
            {
                var texture = new Texture2D(256, 256, TextureFormat.RGBA32, false, true)
                {
                    name = "Controlled coordinate ramp and asymmetric arrow",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var pixels = new Color32[256 * 256];
                for (int y = 0; y < 256; y++)
                    for (int x = 0; x < 256; x++)
                    {
                        bool arrow = (y >= 125 && y <= 130 && x >= 80 && x <= 175) ||
                            (x >= 160 && x <= 180 && Math.Abs(y - 128) <= 180 - x);
                        var pixel = new Color32((byte)x, (byte)y, (byte)(arrow ? 0 : x % 32 < 2 || y % 32 < 2 ? 255 : 20), 255);
                        if (y < 8)
                            pixel = new Color32(0, 255, 255, 255);
                        if (y >= 248)
                            pixel = new Color32(255, 255, 0, 255);
                        if (x < 8)
                            pixel = new Color32(0, 0, 255, 255);
                        if (x >= 248)
                            pixel = new Color32(255, 0, 0, 255);
                        pixels[y * 256 + x] = pixel;
                    }
                texture.SetPixels32(pixels);
                texture.Apply();
                return texture;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                Manager?.Dispose();
                Effect?.Dispose();
                if (Camera != null)
                {
                    Camera.targetTexture = null;
                    UnityEngine.Object.Destroy(Camera.gameObject);
                }
                if (Target != null)
                    UnityEngine.Object.Destroy(Target);
                if (_sourceMaterial != null)
                    UnityEngine.Object.Destroy(_sourceMaterial);
                if (_pattern != null)
                    UnityEngine.Object.Destroy(_pattern);
                if (Profile != null)
                    UnityEngine.Object.Destroy(Profile);
                SnowResources?.Dispose();
                Settings?.Dispose();
            }
        }
    }
}
#endif
