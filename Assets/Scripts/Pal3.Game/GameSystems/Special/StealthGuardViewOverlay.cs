// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Scene;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal readonly struct GuardViewTriangle
    {
        internal readonly Vector3 Apex;
        internal readonly Vector3 Left;
        internal readonly Vector3 Right;

        internal GuardViewTriangle(Vector3 apex, Vector3 left, Vector3 right)
        {
            Apex = apex;
            Left = left;
            Right = right;
        }
    }

    // Renders original PAL3 kind-4 guard vision cones (PAL3 Source/pal3/gamebase/role.cpp
    // Role::DrawView and scene.cpp Scene::DrawNPCView) as a single dynamic transparent mesh.
    internal sealed class StealthGuardViewOverlay : IDisposable
    {
        internal const float NativeViewRange = 500f;
        internal const float NativeVerticalOffset = 2f;
        internal const float LocalEdgeSide = 0.5f;
        internal const float LocalEdgeForward = 0.87f;

        internal static readonly float ViewRange = NativeViewRange.ToUnityDistance();
        internal static readonly float VerticalOffset = NativeVerticalOffset.ToUnityDistance();
        internal static readonly Color32 ViewColor = new(5, 200, 5, 128);

        private const string OverlayShaderResourcePath = "Shaders/Pal3Effect";
        private const string OverlayShaderName = "Pal3/Effect";

        private static readonly float EdgeLength = Mathf.Sqrt(
            LocalEdgeSide * LocalEdgeSide + LocalEdgeForward * LocalEdgeForward);

        private static readonly float NormalizedEdgeSide = LocalEdgeSide / EdgeLength;
        private static readonly float NormalizedEdgeForward = LocalEdgeForward / EdgeLength;

        private readonly List<GuardViewTriangle> _triangles = new();
        private readonly List<Vector3> _vertices = new();
        private readonly List<Color32> _colors = new();
        private readonly List<Vector2> _uvs = new();
        private readonly List<int> _indices = new();

        private GameObject _root;
        private Mesh _mesh;
        private Material _material;
        private MeshRenderer _renderer;
        private bool _loggedMissingShader;
        private bool _disposed;

        internal bool HasResources => _root != null || _mesh != null || _material != null || _renderer != null;

        internal bool IsVisible => _renderer != null && _renderer.enabled;

        internal GameObject RootObject => _root;

        internal Mesh SharedMesh => _mesh;

        internal Material SharedMaterial => _material;

        internal MeshRenderer Renderer => _renderer;

        internal static float SampleGroundHeight(Tilemap tilemap, int layerIndex, Vector3 worldPosition,
            float fallbackHeight)
        {
            if (tilemap != null &&
                layerIndex >= 0 &&
                layerIndex < tilemap.GetLayerCount() &&
                tilemap.TryGetTile(worldPosition, layerIndex, out NavTile tile))
            {
                return tile.GameBoxYPosition.ToUnityYPosition();
            }

            return fallbackHeight;
        }

        internal static GuardViewTriangle BuildTriangle(Vector3 origin, Vector3 forward,
            Tilemap tilemap, int layerIndex)
        {
            ComputeHorizontalCorners(origin, forward, out Vector3 leftCorner, out Vector3 rightCorner);
            float leftGroundY = SampleGroundHeight(tilemap, layerIndex, leftCorner, origin.y);
            float rightGroundY = SampleGroundHeight(tilemap, layerIndex, rightCorner, origin.y);
            return BuildTriangleWithGroundHeights(origin, leftCorner, rightCorner, leftGroundY, rightGroundY);
        }

        internal static GuardViewTriangle BuildTriangle(Vector3 origin, Vector3 forward,
            Func<Vector3, float> sampleGroundHeight)
        {
            ComputeHorizontalCorners(origin, forward, out Vector3 leftCorner, out Vector3 rightCorner);
            float leftGroundY = sampleGroundHeight != null ? sampleGroundHeight(leftCorner) : origin.y;
            float rightGroundY = sampleGroundHeight != null ? sampleGroundHeight(rightCorner) : origin.y;
            return BuildTriangleWithGroundHeights(origin, leftCorner, rightCorner, leftGroundY, rightGroundY);
        }

        private static void ComputeHorizontalCorners(Vector3 origin, Vector3 forward,
            out Vector3 leftCorner, out Vector3 rightCorner)
        {
            Vector3 horizontalForward = new(forward.x, 0f, forward.z);
            if (horizontalForward.sqrMagnitude < 1e-6f)
            {
                horizontalForward = Vector3.forward;
            }
            else
            {
                horizontalForward.Normalize();
            }

            Vector3 right = Vector3.Cross(Vector3.up, horizontalForward);
            Vector3 leftDirection = -NormalizedEdgeSide * right + NormalizedEdgeForward * horizontalForward;
            Vector3 rightDirection = NormalizedEdgeSide * right + NormalizedEdgeForward * horizontalForward;

            leftCorner = origin + leftDirection * ViewRange;
            rightCorner = origin + rightDirection * ViewRange;
        }

        private static GuardViewTriangle BuildTriangleWithGroundHeights(Vector3 origin,
            Vector3 leftCorner, Vector3 rightCorner, float leftGroundY, float rightGroundY)
        {
            Vector3 apex = new(origin.x, origin.y + VerticalOffset, origin.z);
            leftCorner.y = leftGroundY + VerticalOffset;
            rightCorner.y = rightGroundY + VerticalOffset;

            return new GuardViewTriangle(apex, leftCorner, rightCorner);
        }

        internal void Render(GameScene scene)
        {
            if (_disposed || scene == null)
            {
                Hide();
                return;
            }

            _triangles.Clear();
            try
            {
                Tilemap tilemap = scene.GetTilemap();

                foreach (GameActor actor in scene.GetAllActors().Values)
                {
                    if (actor.Info.Type != ActorType.Soldier)
                    {
                        continue;
                    }

                    IGameEntity guard = scene.GetActorGameEntity(actor.Id);
                    if (guard.IsNullOrDisposed())
                    {
                        continue;
                    }

                    ActorController controller = guard.GetComponent<ActorController>();
                    if (controller == null || !controller.IsActive)
                    {
                        continue;
                    }

                    ActorMovementController movement = guard.GetComponent<ActorMovementController>();
                    int layerIndex = movement != null ? movement.GetCurrentLayerIndex() : -1;
                    _triangles.Add(BuildTriangle(guard.Transform.Position, guard.Transform.Forward, tilemap, layerIndex));
                }

                RenderTriangles(_triangles);
            }
            finally
            {
                _triangles.Clear();
            }
        }

        internal void RenderTriangles(IReadOnlyList<GuardViewTriangle> triangles)
        {
            if (_disposed || triangles == null || triangles.Count == 0)
            {
                Hide();
                return;
            }

            if (!EnsureResources())
            {
                return;
            }

            _vertices.Clear();
            _colors.Clear();
            _uvs.Clear();
            _indices.Clear();

            for (int index = 0; index < triangles.Count; index++)
            {
                GuardViewTriangle triangle = triangles[index];
                int baseVertex = _vertices.Count;

                _vertices.Add(triangle.Apex);
                _vertices.Add(triangle.Left);
                _vertices.Add(triangle.Right);

                _colors.Add(ViewColor);
                _colors.Add(ViewColor);
                _colors.Add(ViewColor);

                _uvs.Add(Vector2.zero);
                _uvs.Add(Vector2.zero);
                _uvs.Add(Vector2.zero);

                _indices.Add(baseVertex);
                _indices.Add(baseVertex + 1);
                _indices.Add(baseVertex + 2);
            }

            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetTriangles(_indices, 0, true);
            _renderer.enabled = true;
        }

        internal void Hide()
        {
            if (_renderer != null)
            {
                _renderer.enabled = false;
            }

            if (_mesh != null && _mesh.vertexCount > 0)
            {
                _mesh.Clear();
            }
        }

        internal void Release()
        {
            ReleaseUnityResources();
            _triangles.Clear();
        }

        public void Dispose()
        {
            _disposed = true;
            Release();
        }

        private void ReleaseUnityResources()
        {
            if (_renderer != null)
            {
                _renderer.enabled = false;
                _renderer.sharedMaterial = null;
            }

            if (_root != null)
            {
                MeshFilter filter = _root.GetComponent<MeshFilter>();
                if (filter != null)
                {
                    filter.sharedMesh = null;
                }

                _root.SetActive(false);
                _root.Destroy();
            }

            if (_mesh != null)
            {
                _mesh.Destroy();
            }

            if (_material != null)
            {
                _material.Destroy();
            }

            _root = null;
            _mesh = null;
            _material = null;
            _renderer = null;

            _vertices.Clear();
            _colors.Clear();
            _uvs.Clear();
            _indices.Clear();
        }

        private bool EnsureResources()
        {
            if (_disposed)
            {
                return false;
            }

            if (_root != null && _mesh != null && _material != null && _renderer != null)
            {
                return true;
            }

            // Release any surviving Unity resources without clearing caller-provided triangle input.
            ReleaseUnityResources();

            Shader shader = Resources.Load<Shader>(OverlayShaderResourcePath) ?? Shader.Find(OverlayShaderName);
            if (shader == null)
            {
                if (!_loggedMissingShader)
                {
                    _loggedMissingShader = true;
                    EngineLogger.LogWarning("Pal3/Effect shader is unavailable; stealth guard views cannot be displayed.");
                }

                return false;
            }

            try
            {
                _material = new Material(shader)
                {
                    name = "Stealth Guard View Material",
                    hideFlags = HideFlags.DontSave,
                    mainTexture = Texture2D.whiteTexture
                };
                _material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                _material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                _material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                _material.SetInt("_Cull", (int)CullMode.Off);
                _material.SetFloat("_AlphaMode", 0f);

                _mesh = new Mesh
                {
                    name = "Stealth Guard Views Mesh",
                    hideFlags = HideFlags.DontSave
                };
                _mesh.MarkDynamic();

                _root = new GameObject("Stealth Guard Views")
                {
                    hideFlags = HideFlags.DontSave
                };

                int ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast");
                if (ignoreRaycastLayer >= 0)
                {
                    _root.layer = ignoreRaycastLayer;
                }

                MeshFilter filter = _root.AddComponent<MeshFilter>();
                filter.sharedMesh = _mesh;

                _renderer = _root.AddComponent<MeshRenderer>();
                _renderer.sharedMaterial = _material;
                _renderer.shadowCastingMode = ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
                _renderer.lightProbeUsage = LightProbeUsage.Off;
                _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                _renderer.enabled = false;
                return true;
            }
            catch
            {
                ReleaseUnityResources();
                throw;
            }
        }
    }
}
#endif
