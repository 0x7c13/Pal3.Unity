// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Core.DataReader;
    using Core.DataReader.Lgt;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Color = UnityEngine.Color;

    internal sealed partial class MiniGameModelStage
    {
        private const string EncampDirectory = @"basedata.cpk\SubGame\Encampment\";
        private const string EncampScenePath = EncampDirectory + @"Encamp_scene\Encamp_scene.pol";
        private const string EncampLightPath = EncampDirectory + @"Encamp_scene\Encamp_scene.lgt";
        private const string EncampFireDirectory = @"basedata.cpk\EffectScn\Fire4\";
        private const int EncampFireFrameCount = 16;
        private const float EncampFireFrameSeconds = .1f;

        private GameObject _encampScene;
        private GameObject _encampFlag;
        private LgtFile _encampBakedLights;
        private GameObject _encampFireRoot;
        private Mesh _encampFireMesh;
        private Material _encampFireMaterial;
        private MeshRenderer _encampFireRenderer;
        private Texture2D[] _encampFireTextures;
        private int _encampFireIndex;
        private float _encampFireTime;
        private bool _encampInitialized;
        private readonly List<Material> _encampActorMaterials = new();
        private readonly List<(Renderer Renderer, Material[] Original)> _encampActorBindings = new();

        internal void InitializeEncamp(int direction)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MiniGameModelStage));
            if (!_fullViewport || _encampInitialized || _encampFireRoot != null ||
                _encampScene != null || _encampFlag != null)
                throw new InvalidOperationException("Encampment needs one unused full-viewport stage.");
            if (direction is < 0 or > 3)
                throw new ArgumentOutOfRangeException(nameof(direction));
            try
            {
                PolFile scene = _resources.GetGameResourceFile<PolFile>(EncampScenePath);
                RequireEncampPolTextures(EncampScenePath, scene, requireBaked: true);
                var lightEntry = _catalog.Find(EncampLightPath) ?? throw new FileNotFoundException(EncampLightPath);
                IFileReader<LgtFile> lightReader = new LgtFileReader();
                _encampBakedLights = lightReader.Read(_catalog.Read(lightEntry), _resources.Codepage);
                if (_encampBakedLights.LightNodes.Length == 0)
                    throw new InvalidDataException("The original encamp light file contains no lights.");
                // gbLoadLightFile marks these lights baked. Every scene section
                // has its two-stage lightmap; GetEffectOnPoint(baked) returns0.
                // Each later actor/flag Begin also clears the LGT modifier list.
                // Keep the POL's lightmap*texture stages; never add live camp lights.
                _encampScene = AddPol(EncampScenePath);
                foreach (Renderer renderer in _encampScene.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        // Native queues MXFire's priority1 before the scene's
                        // transparent objects, including their cutout first pass.
                        if (material != null && material.renderQueue >= 2450)
                            material.renderQueue = material.renderQueue > 2500 ? 3001 : 3000;
                    }
                }

                string flag = "WZ" + (7 + direction).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                string flagPath = EncampDirectory + @"EncampFlag\" + flag + "\\" + flag + ".pol";
                PolFile flagModel = _resources.GetGameResourceFile<PolFile>(flagPath);
                RequireEncampPolTextures(flagPath, flagModel, requireBaked: false);
                _encampFlag = _preview.CreateObject(flag);
                _preview.AddEncampFlag(_encampFlag, flagPath, flagModel);
                SetEncampObjectOrder(_encampFlag, 3160);

                _encampFireTextures = new Texture2D[EncampFireFrameCount];
                for (int frame = 0; frame < EncampFireFrameCount; frame++)
                {
                    string path = EncampFireDirectory + (frame + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".tga";
                    RequireEncampTexture(path);
                    Texture2D texture = _preview.GetTexture(path);
                    if (texture == null || texture == Texture2D.whiteTexture)
                        throw new InvalidDataException("Unable to load the original encamp fire texture: " + path);
                    _encampFireTextures[frame] = texture;
                }
                CreateEncampFire();
                _image.rectTransform.SetAsFirstSibling();
                _encampInitialized = true;
            }
            catch
            {
                ClearEncamp();
                throw;
            }
        }

        internal void RequireEncampCharacterTextures(string actor, string action)
        {
            string path = _resources.ActionPath(actor, action);
            Mv3File model = _resources.GetGameResourceFile<Mv3File>(path);
            string directory = EncampResourceDirectory(path);
            foreach (GameBoxMaterial material in model.Materials)
                foreach (string texture in material.TextureFileNames)
                    if (!string.IsNullOrEmpty(texture))
                        RequireEncampTexture(directory + texture);
        }

        internal void ApplyEncampActorGain(Character actor, float emissiveFactor)
        {
            Mv3File model = actor.Model;
            Mv3ModelRenderer vertexModel = actor.Root.GetComponentInChildren<Mv3ModelRenderer>();
            if (vertexModel == null || vertexModel.transform.childCount != model.Meshes.Length || model.TagNodes.Length != 0)
                throw new InvalidOperationException("The encamp seat must retain its original unarmed MV3 mesh layout.");
            for (int index = 0; index < model.Meshes.Length; index++)
            {
                // Mv3ModelRenderer.Init creates direct mesh children in the
                // model's flattened mesh order, with each mesh's material ID.
                MeshRenderer renderer = vertexModel.transform.GetChild(index).GetComponent<MeshRenderer>();
                if (renderer == null)
                    throw new InvalidOperationException("The encamp MV3 mesh renderer is missing.");
                int materialId = model.Meshes[index].Attributes[0].MaterialId;
                GameBoxMaterial source = model.Materials[materialId];
                // No LGT survives the original actor's Begin. newgeom.gbf uses
                // gfxAmbient(.2)*materialAmbient + emissive*capturedSelfIllum.
                var gain = new Color(
                    Mathf.Clamp01(.2f * source.Ambient.R + source.Emissive.R * emissiveFactor),
                    Mathf.Clamp01(.2f * source.Ambient.G + source.Emissive.G * emissiveFactor),
                    Mathf.Clamp01(.2f * source.Ambient.B + source.Emissive.B * emissiveFactor),
                    source.Diffuse.A);
                Material[] original = renderer.sharedMaterials;
                var copies = new Material[original.Length];
                for (int pass = 0; pass < copies.Length; pass++)
                {
                    if (original[pass] == null || !original[pass].HasProperty("_TintColor"))
                        throw new InvalidOperationException("The encamp actor material has no native gain input.");
                    var material = new Material(original[pass])
                    {
                        name = "Encamp " + actor.Action + " native ambient/emissive",
                        hideFlags = HideFlags.DontSave
                    };
                    _encampActorMaterials.Add(material);
                    copies[pass] = material;
                    material.SetColor("_TintColor", gain);
                }
                _encampActorBindings.Add((renderer, original));
                renderer.sharedMaterials = copies;
            }
        }

        private void RequireEncampPolTextures(string path, PolFile model, bool requireBaked)
        {
            string directory = EncampResourceDirectory(path);
            foreach (PolMesh mesh in model.Meshes)
            {
                foreach (PolTexture section in mesh.Textures)
                {
                    string[] textures = section.Material.TextureFileNames;
                    if (requireBaked && (textures.Length != 2 ||
                        string.IsNullOrEmpty(textures[0]) || string.IsNullOrEmpty(textures[1])))
                        throw new InvalidDataException("The encamp scene requires its original baked two-texture sections.");
                    foreach (string texture in textures)
                        if (!string.IsNullOrEmpty(texture))
                            RequireEncampTexture(directory + texture);
                }
            }
        }

        private void RequireEncampTexture(string path)
        {
            // ResourceModelPreview ordinarily permits a missing-art white image.
            // Camp must fail before that compatibility fallback can be selected.
            string dds = Path.ChangeExtension(path, ".dds");
            if (_catalog.Find(dds) == null && _catalog.Find(path) == null)
                throw new FileNotFoundException("Missing original encamp texture.", path);
        }

        private static string EncampResourceDirectory(string path)
        {
            int slash = path.LastIndexOf('\\');
            if (slash < 0)
                throw new InvalidDataException("An encamp resource must have its original virtual directory.");
            return path[..(slash + 1)];
        }

        private void CreateEncampFire()
        {
            Shader shader = Resources.Load<Shader>("Shaders/Pal3EncampFire");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("The encamp fire shader is unavailable.");
            _encampFireMaterial = new Material(shader)
            {
                name = "Encamp MXFire3 SrcAlpha One",
                hideFlags = HideFlags.DontSave,
                mainTexture = _encampFireTextures[0],
                renderQueue = 2990
            };
            float halfWidth = 35f.ToUnityDistance();
            float height = 80f.ToUnityDistance();
            _encampFireMesh = new Mesh
            {
                name = "Encamp MXFire3 bottom-anchored 70x80",
                hideFlags = HideFlags.DontSave,
                vertices = new[]
                {
                    new Vector3(-halfWidth, 0, 0), new Vector3(halfWidth, 0, 0),
                    new Vector3(halfWidth, height, 0), new Vector3(-halfWidth, height, 0)
                },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                triangles = new[] { 0, 1, 3, 3, 1, 2 }
            };
            // The shader rotates the quad in view space. This conservative local
            // sphere contains every camera-facing orientation before GPU culling.
            float radius = Mathf.Sqrt(halfWidth * halfWidth + height * height);
            _encampFireMesh.bounds = new Bounds(Vector3.zero, Vector3.one * (radius * 2));
            _encampFireRoot = _preview.CreateObject("Encamp MXFire3");
            _encampFireRoot.transform.localPosition = new GameBoxVector3(-2.6f, 7.8f, -237).ToUnityPosition();
            _encampFireRoot.AddComponent<MeshFilter>().sharedMesh = _encampFireMesh;
            _encampFireRenderer = _encampFireRoot.AddComponent<MeshRenderer>();
            _encampFireRenderer.sharedMaterial = _encampFireMaterial;
            _encampFireRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _encampFireRenderer.receiveShadows = false;
            _encampFireRenderer.lightProbeUsage = LightProbeUsage.Off;
            _encampFireRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        internal void SetEncampObjectOrder(GameObject model, int order)
        {
            // Native finishes the scene/fire group before each seated actor and
            // finally the flag. Queue overrides affect only this preview's owned
            // materials; retain each group's solid-before-blended material order.
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null)
                        material.renderQueue = order + (material.renderQueue > 2500 ? 1 : 0);
        }

        internal void CompleteEncampSetup() => _preview.HideFromRuntimeCameras();

        internal void AdvanceEncampFire(float delta)
        {
            if (!_encampInitialized || _disposed)
                return;
            AdvanceEncampFireClock(delta, ref _encampFireTime, ref _encampFireIndex);
        }

        // Shared by the actual owner and pure callback regression vectors.
        // The public stage entry retains its existing input/lifetime validation.
        internal static void AdvanceEncampFireClock(float delta, ref float time, ref int index)
        {
            time += delta;
            // Strict>, exactly one step per callback, including a zero-delta
            // callback with debt retained by the preceding long frame.
            if (time > EncampFireFrameSeconds)
            {
                time -= EncampFireFrameSeconds;
                index++;
            }
            if (index >= EncampFireFrameCount)
                index = 0;
        }

        internal void RenderEncamp()
        {
            if (!_encampInitialized || _disposed)
                return;
            Texture2D texture = _encampFireTextures[_encampFireIndex];
            if (texture == null)
                throw new InvalidOperationException("The encamp owner lost its original fire texture.");
            _encampFireMaterial.mainTexture = texture;

            ComputeEncampCamera(out Vector3 eye, out Vector3 forward, out Vector3 up);
            // Preserve the 4:3 framing. On wide displays give the extra space to the
            // fire and the party, keeping the unfinished left edge of the camp out of view.
            Vector2Int pixels = _resolutionSource.ViewportPixels;
            float aspect = pixels.x / (float)pixels.y;
            float vertical = Camera.HorizontalToVerticalFieldOfView(50, 4f / 3);
            float horizontal = Mathf.Clamp(Camera.VerticalToHorizontalFieldOfView(vertical, aspect), 50, 70);
            float pan = (horizontal - 50) * .5f;
            _preview.SetHorizontalCameraOrientation(eye, Quaternion.AngleAxis(pan, up) * forward, up, horizontal);
            _preview.SetClipPlanes(50f.ToUnityDistance(), 6000f.ToUnityDistance());
            _image.texture = _preview.RenderIsolated(pixels.x, pixels.y, Color.black);

            // The board is fitted to the safe area, but the scene extends behind the insets.
            RectTransform root = _resolutionSource.Root;
            float scale = root.localScale.x;
            if (!_resolutionSource.IsManual && scale > 0)
            {
                var canvas = (RectTransform)_resolutionSource.Canvas.transform;
                ResizeView(canvas.rect.size / scale, -root.anchoredPosition / scale);
            }
        }

        internal static void ComputeEncampCamera(out Vector3 eye, out Vector3 forward, out Vector3 up)
        {
            // ObjectCamera's default Eye setter overwrites the earlier At with
            // (0,20,0). Its subsequent Rotate(603,-12,0) recomputes the eye at700.
            float yaw = 603 * Mathf.Deg2Rad;
            float pitch = -12 * Mathf.Deg2Rad;
            float sinYaw = Mathf.Sin(yaw);
            float cosYaw = Mathf.Cos(yaw);
            float sinPitch = Mathf.Sin(pitch);
            float cosPitch = Mathf.Cos(pitch);
            forward = new GameBoxVector3(sinYaw * cosPitch, sinPitch, -cosPitch * cosYaw).ToUnityPosition(1);
            up = new GameBoxVector3(-sinYaw * sinPitch, cosPitch, sinPitch * cosYaw).ToUnityPosition(1);
            Vector3 target = new GameBoxVector3(0, 20, 0).ToUnityPosition();
            eye = target - forward * 700f.ToUnityDistance();
        }

        internal void ClearEncamp()
        {
            _encampInitialized = false;
            if (_encampFireRenderer != null)
            {
                _encampFireRenderer.enabled = false;
                _encampFireRenderer.sharedMaterial = null;
            }
            if (_encampFireRoot != null)
                _preview.ReleaseCompositeObject(_encampFireRoot);
            _encampFireRoot = null;
            _encampFireRenderer = null;
            MiniGameScreen.DestroyOwned(_encampFireMesh);
            MiniGameScreen.DestroyOwned(_encampFireMaterial);
            _encampFireMesh = null;
            _encampFireMaterial = null;
            // Fire textures share the preview's private cache and die only in
            // preview.Dispose, after every renderer/material has relinquished them.
            _encampFireTextures = null;
            // Restore the model's own material bindings before returning its
            // originals to the preview pool; destroy only the camp gain clones.
            foreach (var binding in _encampActorBindings)
                if (binding.Renderer != null)
                    binding.Renderer.sharedMaterials = binding.Original;
            _encampActorBindings.Clear();
            foreach (Material material in _encampActorMaterials)
                MiniGameScreen.DestroyOwned(material);
            _encampActorMaterials.Clear();
            if (_encampFlag != null)
                _preview.ReleaseCompositeObject(_encampFlag);
            if (_encampScene != null)
                _preview.ReleaseCompositeObject(_encampScene);
            _encampFlag = null;
            _encampScene = null;
            _encampFireIndex = 0;
            _encampFireTime = 0;
            _encampBakedLights = null;
        }
    }
}
#endif
