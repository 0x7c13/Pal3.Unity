// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal sealed partial class MiniGameModelStage
    {
        private const int NativeFrameShadowTextureCount = 8;
        private const string NativeFrameShadowTextureDirectory = "ui\\cg_FrameShadow\\";
        private ITexture2D[] _nativeFrameShadowTextures;
        private string[] _nativeFrameShadowRequestedPaths;
        private GameObject _nativeFrameShadowRoot;
        private Mesh _nativeFrameShadowMesh;
        private Material _nativeFrameShadowMaterial;
        private MeshRenderer _nativeFrameShadowRenderer;
        private readonly Vector3[] _nativeFrameShadowVertices = new Vector3[4];
        private readonly Color[] _nativeFrameShadowLoadedColors =
        {
            Color.white, Color.white, Color.white, Color.white
        };

        private readonly Color[] _nativeFrameShadowMissingColors =
        {
            new(1f, 1f, 1f, 0f), new(1f, 1f, 1f, 0f),
            new(1f, 1f, 1f, 0f), new(1f, 1f, 1f, 0f)
        };

        internal void StartNativeFrameShadow()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MiniGameModelStage));
            // Resources belong to this stage; index, accumulator and quad do
            // not. Repeated Use must leave the shared state owner untouched.
            ClearNativeFrameShadow();
            try
            {
                _nativeFrameShadowTextures = new ITexture2D[NativeFrameShadowTextureCount];
                _nativeFrameShadowRequestedPaths = new string[NativeFrameShadowTextureCount];
                var provider = _resources.CreateTextureResourceProvider("basedata.cpk\\", useCache: false);
                for (int index = 0; index < NativeFrameShadowTextureCount; index++)
                {
                    string path = NativeFrameShadowTextureDirectory + index + ".tga";
                    _nativeFrameShadowRequestedPaths[index] = path;
                    string fullPath = "basedata.cpk\\" + path;
                    if (!_catalog.FileSystem.FileExists(fullPath) &&
                        !_catalog.FileSystem.FileExists(fullPath[..^4] + ".dds"))
                    {
                        // Actual mounted A resources have1..8, while native
                        // requests0..7. Retain slot0; never shift or substitute8.
                        if (index == 0)
                            continue;
                        throw new FileNotFoundException("Missing native FrameShadow texture.", fullPath);
                    }
                    ITexture2D texture = provider.GetTexture(path);
                    _nativeFrameShadowTextures[index] = texture;
                    if (texture?.NativeObject is not Texture)
                        throw new InvalidDataException("Unable to load native FrameShadow texture: " + fullPath);
                }

                Shader shader = Shader.Find("Pal3/Effect");
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("Native FrameShadow URP shader is unavailable.");
                _nativeFrameShadowMaterial = new Material(shader)
                {
                    name = "Native FrameShadow texture-only alpha",
                    hideFlags = HideFlags.DontSave
                };
                _nativeFrameShadowMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                _nativeFrameShadowMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                _nativeFrameShadowMaterial.SetInt("_Cull", (int)CullMode.Off);
                _nativeFrameShadowMaterial.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                // Pal3/Effect has ZWrite Off. White vertex color makes its
                // multiply operation texture-only, independent of actor alpha.
                _nativeFrameShadowMaterial.SetFloat("_AlphaMode", 0f);
                _nativeFrameShadowMaterial.mainTexture = null;
                _nativeFrameShadowMesh = new Mesh
                {
                    name = "Native FrameShadow cached quad",
                    hideFlags = HideFlags.DontSave,
                    vertices = _nativeFrameShadowVertices,
                    uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                    colors = _nativeFrameShadowMissingColors,
                    triangles = new[] { 0, 1, 3, 3, 1, 2 }
                };
                _nativeFrameShadowMesh.MarkDynamic();
                // A preview sibling, never a child of the player model: its
                // activation and alpha do not inherit the actor's draw gates.
                _nativeFrameShadowRoot = _preview.CreateObject("Native FrameShadow");
                _nativeFrameShadowRoot.AddComponent<MeshFilter>().sharedMesh = _nativeFrameShadowMesh;
                _nativeFrameShadowRenderer = _nativeFrameShadowRoot.AddComponent<MeshRenderer>();
                _nativeFrameShadowRenderer.sharedMaterial = _nativeFrameShadowMaterial;
                _nativeFrameShadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
                _nativeFrameShadowRenderer.receiveShadows = false;
                _nativeFrameShadowRenderer.lightProbeUsage = LightProbeUsage.Off;
                _nativeFrameShadowRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                _nativeFrameShadowRenderer.enabled = false;
                _preview.HideFromRuntimeCameras();
            }
            catch
            {
                ClearNativeFrameShadow();
                throw;
            }
        }

        internal void RenderNativeFrameShadow(GhostHuntFrameShadowState state)
        {
            if (_disposed)
                return;
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (!state.Active)
            {
                if (_nativeFrameShadowRenderer != null)
                    _nativeFrameShadowRenderer.enabled = false;
                return;
            }
            if (_nativeFrameShadowRenderer == null || _nativeFrameShadowTextures == null)
                throw new InvalidOperationException("StartNativeFrameShadow must load the frame slots before drawing.");
            if (state.FrameCount != NativeFrameShadowTextureCount ||
                state.FrameIndex < 0 || state.FrameIndex >= NativeFrameShadowTextureCount)
                throw new InvalidOperationException("Native FrameShadow requires its original eight indexed slots.");

            Transform transform = _nativeFrameShadowRoot.transform;
            _nativeFrameShadowVertices[0] = transform.InverseTransformPoint(state.Point0.ToUnityPosition());
            _nativeFrameShadowVertices[1] = transform.InverseTransformPoint(state.Point1.ToUnityPosition());
            _nativeFrameShadowVertices[2] = transform.InverseTransformPoint(state.Point2.ToUnityPosition());
            _nativeFrameShadowVertices[3] = transform.InverseTransformPoint(state.Point3.ToUnityPosition());
            _nativeFrameShadowMesh.vertices = _nativeFrameShadowVertices;
            _nativeFrameShadowMesh.RecalculateBounds();
            Texture texture = _nativeFrameShadowTextures[state.FrameIndex]?.NativeObject as Texture;
            if (texture == null && state.FrameIndex != 0)
                throw new InvalidOperationException("A required native FrameShadow texture was released before drawing.");
            _nativeFrameShadowMaterial.mainTexture = texture;
            // Missing0's native backend pixels are unknown. This explicit
            // compatibility policy keeps the quad and null binding but emits
            // zero alpha instead of an unproved white/previous-frame image.
            _nativeFrameShadowMesh.colors = texture == null
                ? _nativeFrameShadowMissingColors : _nativeFrameShadowLoadedColors;
            _nativeFrameShadowRenderer.enabled = true;
        }

        internal void ClearNativeFrameShadow()
        {
            if (_nativeFrameShadowRenderer != null)
            {
                _nativeFrameShadowRenderer.enabled = false;
                _nativeFrameShadowRenderer.sharedMaterial = null;
            }
            if (_nativeFrameShadowRoot != null)
                _preview.ReleaseCompositeObject(_nativeFrameShadowRoot);
            _nativeFrameShadowRoot = null;
            _nativeFrameShadowRenderer = null;
            MiniGameScreen.DestroyOwned(_nativeFrameShadowMesh);
            MiniGameScreen.DestroyOwned(_nativeFrameShadowMaterial);
            _nativeFrameShadowMesh = null;
            _nativeFrameShadowMaterial = null;
            if (_nativeFrameShadowTextures != null)
            {
                foreach (ITexture2D texture in _nativeFrameShadowTextures)
                    texture?.Destroy();
            }
            _nativeFrameShadowTextures = null;
            _nativeFrameShadowRequestedPaths = null;
        }
    }
}
#endif
