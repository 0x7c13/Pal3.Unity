// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Engine.Services;
    using GamePlay;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    // M26 is painted on vertical cards. Keep the opaque front faces and
    // use a single translucent reverse layer to mark the edge of the path.
    internal sealed class StarForestView : MonoBehaviour
    {
        private static readonly int Tint = Shader.PropertyToID("_TintColor");
        private static readonly int Threshold = Shader.PropertyToID("_Threshold");

        private readonly List<Card> _cards = new();
        private readonly List<Vector3> _targets = new();
        private MaterialPropertyBlock _fade;
        private Mesh _ink;
        private Material _inkMaterial;
        private GameScene _scene;
        private UnityEngine.Camera _camera;
        private PlayerActorManager _players;
        private StarForestController[] _stars;

        internal void Bind(GameScene scene, UnityEngine.Camera camera, PolyModelRenderer model)
        {
            _scene = scene;
            _camera = camera;
            _players = ServiceLocator.Instance.Get<PlayerActorManager>();
            _stars = scene.GetComponentsInChildren<StarForestController>(true);
            if (_fade == null)
            {
                _fade = new MaterialPropertyBlock();
                PrepareCards(model);
            }
        }

        private void PrepareCards(PolyModelRenderer model)
        {
            var textures = new HashSet<Texture>();
            Texture border = null;
            foreach (var pair in model.SourceTextures)
            {
                if (pair.Value?.NativeObject is not Texture texture)
                    continue;
                if (pair.Key.Equals("m26-01.tga", StringComparison.OrdinalIgnoreCase))
                    border = texture;
                else if (!pair.Key.Equals("m26-06.tga", StringComparison.OrdinalIgnoreCase) &&
                         !pair.Key.Equals("m26-05.tga", StringComparison.OrdinalIgnoreCase))
                    continue;
                textures.Add(texture);
            }

            var positions = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color32>();
            var indices = new List<int>();
            var corners = new List<Vector3>(8);
            var coords = new List<Vector2>(8);
            var faces = new List<int>(6);
            foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
                    renderer.sharedMaterial == null || !textures.Contains(renderer.sharedMaterial.mainTexture))
                    continue;
                Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                if (!mesh.isReadable || mesh.vertexCount is not (4 or 8))
                    continue;

                mesh.GetVertices(corners);
                if (renderer.sharedMaterial.mainTexture == border && mesh.vertexCount == 4)
                {
                    // POL cards share the scene's local space and atlas. Draw their
                    // reverse sides together, fading the watercolour up from the roots.
                    mesh.GetUVs(0, coords);
                    mesh.GetTriangles(faces, 0);
                    // The grass sprites use the upper-right patch of m26-01.
                    bool grass = coords[0] is { x: > .62f, y: < .4f };
                    for (int i = faces.Count - 1; i >= 0; i--)
                        indices.Add(positions.Count + faces[i]);
                    foreach (var corner in corners)
                    {
                        float alpha = grass ? .62f : corner.y < mesh.bounds.center.y ? .32f : 0f;
                        colors.Add(new Color32(255, 255, 255, (byte)(255 * alpha)));
                    }
                    positions.AddRange(corners);
                    uvs.AddRange(coords);
                    if (grass)
                        continue;
                }
                _cards.Add(new Card(renderer, corners[0]));
            }

            if (positions.Count == 0)
                return;
            CreateInkLayer(border, positions, uvs, colors, indices);
        }

        private void CreateInkLayer(Texture atlas, List<Vector3> positions, List<Vector2> uvs,
            List<Color32> colors, List<int> indices)
        {
            _ink = new Mesh { name = "Star Forest ink" };
            _ink.SetVertices(positions);
            _ink.SetUVs(0, uvs);
            _ink.SetColors(colors);
            _ink.SetTriangles(indices, 0);
            _ink.UploadMeshData(true);
            _inkMaterial = new Material(Shader.Find("Pal3/Transparent")) { mainTexture = atlas };
            var ink = new GameObject(_ink.name) { layer = gameObject.layer };
            ink.transform.SetParent(transform, false);
            ink.AddComponent<MeshFilter>().sharedMesh = _ink;
            var overlay = ink.AddComponent<MeshRenderer>();
            overlay.sharedMaterial = _inkMaterial;
            overlay.shadowCastingMode = ShadowCastingMode.Off;
            overlay.receiveShadows = false;
            var properties = new MaterialPropertyBlock();
            properties.SetFloat("_GbVertexColor", 1f);
            overlay.SetPropertyBlock(properties);
        }

        private void OnDestroy()
        {
            Destroy(_ink);
            Destroy(_inkMaterial);
        }

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += BeforeCamera;

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            foreach (var card in _cards)
                card.Restore();
        }

        private void BeforeCamera(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (Rendering.WorldSnapshotRenderer.SceneCamera(camera) != _camera || _scene == null)
                return;
            var player = _scene.GetActorGameEntity(_players.GetPlayerActorId());
            Vector3 eye = camera.transform.position;
            _targets.Clear();
            if (player != null)
                _targets.Add(player.Transform.Position);
            foreach (var star in _stars)
            {
                if (star != null && star.IsEscaping)
                    _targets.Add(star.Transform.Position);
            }

            foreach (var card in _cards)
            {
                float cover = 0f;
                foreach (var target in _targets)
                    cover = Mathf.Max(cover, card.Coverage(eye, target));
                card.Fade(cover, _fade);
            }
        }

        private sealed class Card
        {
            private readonly MeshRenderer _renderer;
            private readonly Vector3 _center;
            private readonly Vector3 _axis;
            private readonly Vector3 _normal;
            private readonly float _halfWidth;
            private readonly float _halfHeight;
            private MaterialPropertyBlock _original;
            private float _fade;

            internal Card(MeshRenderer renderer, Vector3 corner)
            {
                _renderer = renderer;
                _center = renderer.bounds.center;
                _halfHeight = renderer.bounds.extents.y;
                Vector3 edge = renderer.transform.TransformPoint(corner) - _center;
                edge.y = 0;
                _halfWidth = edge.magnitude;
                _axis = edge.normalized;
                _normal = Vector3.Cross(Vector3.up, _axis);
            }

            internal float Coverage(Vector3 eye, Vector3 feet)
            {
                // Intersect the sightline with the actual upright plane, not
                // the much wider axis-aligned box of a diagonal willow.
                Vector3 from = feet - _center;
                float side = Vector3.Dot(from, _normal);
                float eyeSide = Vector3.Dot(eye - _center, _normal);
                if (side * eyeSide >= 0f)
                    return 0f;
                float t = side / (side - eyeSide);
                Vector3 hit = from + (eye - feet) * t;
                float lateral = Mathf.Abs(Vector3.Dot(hit, _axis)) - _halfWidth;
                // Leave a soft margin around the silhouette as the camera rotates.
                float above = hit.y - _halfHeight;
                return Mathf.Clamp01(1.4f - Mathf.Max(lateral, above));
            }

            internal void Fade(float cover, MaterialPropertyBlock properties)
            {
                if (_fade == cover)
                    return;
                if (cover <= 0f)
                {
                    Restore();
                    return;
                }

                // Preserve per-renderer overrides and always scale the original
                // tint, even when the camera moves through several fade levels.
                if (_fade == 0f && _renderer.HasPropertyBlock())
                {
                    _original = new MaterialPropertyBlock();
                    _renderer.GetPropertyBlock(_original);
                }
                if (_original != null)
                    _renderer.GetPropertyBlock(properties);
                else
                    properties.Clear();

                Color tint = _original != null && _original.HasColor(Tint) ? _original.GetColor(Tint) : Color.white;
                tint.a *= 1f - .85f * cover;
                _fade = cover;
                // Route all pixels through the blended pass, as RenderModelOpacity does.
                properties.SetFloat(Threshold, 2f);
                properties.SetColor(Tint, tint);
                _renderer.SetPropertyBlock(properties);
            }

            internal void Restore()
            {
                if (_fade > 0f && _renderer != null)
                    _renderer.SetPropertyBlock(_original);
                _original = null;
                _fade = 0f;
            }
        }
    }
}
#endif
