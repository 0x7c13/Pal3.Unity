// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;

    // Both field and title scenes stage the same pack replacements before any renderer is activated.
    internal sealed class SceneDetailBuilder
    {
        private readonly PolyModelRenderer _sceneModel;
        private readonly ScnFile _room;
        private readonly NavFile _nav;
        private readonly Tilemap _tiles;
        private readonly PolFile _modelFile;
        private readonly PolFile _placementSource;

        internal SceneDetailBuilder(PolyModelRenderer model, ScnFile room, NavFile nav, PolFile modelFile,
            Tilemap tiles = null, PolFile placementSource = null)
        {
            _sceneModel = model;
            _room = room;
            _nav = nav;
            _tiles = tiles ?? new Tilemap(nav);
            _modelFile = modelFile;
            // Placements are keyed by the original POL even if the field renderer corrected its geometry.
            _placementSource = placementSource ?? modelFile;
        }

        internal SceneDetailLayer Build(Transform parent, ScenePackPlan plan, SnowSurface snow,
            UnityEngine.Camera camera, bool indoors, bool night, bool preview = false)
        {
            var root = new GameObject(preview ? "Title details" : "Scene Details");
            root.SetActive(false);
            root.transform.SetParent(parent, false);
            var layer = root.AddComponent<SceneDetailLayer>();
            try
            {
                PrepareScenery(layer, plan, snow);
                if (!indoors && plan.Get(ScenePackRule.WildlifeAddress) is { Enabled: true } wildlife)
                {
                    root.AddComponent<Wildlife>().Prepare(layer, wildlife.Rule, ScenePack.VisualKey(_room.SceneInfo),
                        night, camera, preview);
                }
                layer.EndPreparation();
                return layer;
            }
            catch
            {
                layer.Retire();
                throw;
            }
        }

        private void PrepareScenery(SceneDetailLayer layer, ScenePackPlan plan, SnowSurface snow)
        {
            var root = layer.gameObject;
            var info = _room.SceneInfo;
            var palette = ScenePlantPalette.Find(info);
            layer.Build(_sceneModel, add => PopulateDetails(layer, plan, add), palette);
            var art = plan.Get(ScenePack.ArtAddress);
            bool paintEnabled = art.Enabled && SceneDetailTextures.SupportsArt;
            SceneDetailGeometry topology = null;
            if (plan.Get(ScenePack.LandAddress) is { Enabled: true } land)
            {
                topology = root.AddComponent<SceneDetailGeometry>();
                try
                {
                    using var file = land.Rule.ReadTerrain(land.Pack, info);
                    topology.PrepareTerrain(layer, _sceneModel, file, paintEnabled);
                }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or FormatException or ArgumentException)
                {
                    Debug.LogWarning($"地形资源无效，沿用原有网格 {e.Message}");
                }
            }
            if (plan.Get(SceneFeature.Geometry) is { Enabled: true } geometry)
            {
                topology ??= root.AddComponent<SceneDetailGeometry>();
                var profile = geometry.Rule?.table?.SurfaceProfile(info) ?? geometry.Pack.Profile;
                topology.Prepare(layer, _sceneModel, profile, geometry.Rule?.render?.Radius ?? 1);
            }
            if (plan.Get(SceneFeature.Trees) is { Enabled: true } trees)
            {
                var forest = root.AddComponent<SceneDetailForest>();
                forest.PrepareTrees(layer, _sceneModel, _modelFile, info, trees, palette);
            }
            if (plan.Get(SceneFeature.Bamboo) is { Enabled: true } bamboo)
            {
                root.AddComponent<SceneDetailForest>().Sculpt(layer, _sceneModel, _modelFile, info, bamboo.Rule);
            }
            if (plan.Get(SceneFeature.Textures) is { Enabled: true } textures)
            {
                var profile = textures.Rule?.table?.SurfaceProfile(info) ?? textures.Pack.Profile;
                root.AddComponent<SceneDetailTextures>().Prepare(layer, _sceneModel, profile,
                    textures.Pack.Relief, _modelFile, textures.Rule?.render);
            }
            if (paintEnabled)
            {
                var surfaces = root.GetComponent<SceneDetailTextures>() ?? root.AddComponent<SceneDetailTextures>();
                surfaces.PrepareArt(layer, _sceneModel, art.Pack.ArtAtlas, art.Rule.ArtKinds[ScenePack.VisualKey(info)]);
            }
            if (snow != null)
            {
                var surfaces = root.GetComponent<SceneDetailTextures>() ?? root.AddComponent<SceneDetailTextures>();
                try
                {
                    surfaces.PrepareSnow(layer, _sceneModel, snow);
                }
                catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or FormatException or OverflowException or ArgumentException)
                {
                    Debug.LogWarning($"积雪数据无效，沿用原有地表 {e.Message}");
                }
            }
        }

        private void PopulateDetails(SceneDetailLayer details, ScenePackPlan plan, SceneDetailLayer.AddInstance add)
        {
            using var placements = new ScenePlacements();
            SceneScatter automatic = null;
            void Scatter(ScenePackPlan.Winner source, int layer)
            {
                if (!source.Enabled || source.Rule == null)
                    return;

                void PlaceInstance(string name, Vector3 p, float size, float yaw, float tone, Vector3 normal) =>
                    add(source.Pack.Models, name, p, size, yaw, tone, source.Rule.wind, normal, source.Rule.render);

                if (source.Pack.HasSceneFiles && placements.TryEmit(source.Pack,
                    ScenePlacements.Key(source, layer, _room, _nav, _placementSource), PlaceInstance))
                {
                    details.BakedLayers++;
                    return;
                }
                automatic ??= new SceneScatter(_tiles, _room);
                automatic.Populate(_placementSource, source, layer, PlaceInstance);
            }

            if (plan.Get(SceneFeature.Herbs) is { Enabled: true } plants)
            {
                details.gameObject.AddComponent<SceneDetailHerbs>().Prepare(details, _sceneModel, _room.SceneInfo, plants.Rule, add);
            }
            ScenePack authored = null;
            var authoredProps = new bool[_tiles.GetLayerCount()];
            var authoredGrass = new bool[_tiles.GetLayerCount()];
            for (int layer = 0; layer < _tiles.GetLayerCount(); layer++)
            {
                foreach (var props in plan.Props(layer))
                {
                    if (!props.Enabled)
                    {
                        continue;
                    }
                    if (props.Rule == null)
                    {
                        authoredProps[layer] = true;
                        authored = props.Pack;
                        continue;
                    }
                    foreach (var prop in props.Rule.props)
                    {
                        add(props.Pack.Models, prop.kind, prop.point, prop.scale, prop.yaw, 1);
                    }
                }
                var grass = plan.Get(SceneFeature.Grass, layer);
                Scatter(grass, layer);
                Scatter(plan.Get(SceneFeature.Flowers, layer), layer);
                Scatter(plan.Get(SceneFeature.Stones, layer), layer);
                Scatter(plan.Get(SceneFeature.Borders, layer), layer);
                Scatter(plan.Get(SceneFeature.Litter, layer), layer);
                Scatter(plan.Get(SceneFeature.Understory, layer), layer);
                if (grass.Enabled && grass.Rule == null)
                {
                    authoredGrass[layer] = true;
                    authored = grass.Pack;
                }
            }
            if (authored == null)
            {
                return;
            }

            void Place(SceneFeature feature, string name, Vector3 point, float size, float yaw, float tone)
            {
                // Legacy profiles predate layer IDs. Attach each point to the closest original floor.
                int layer = 0;
                float best = float.PositiveInfinity;
                for (int i = 0; i < _tiles.GetLayerCount(); i++)
                {
                    if (_tiles.TryGetTile(point, i, out var tile) && tile.HasGround())
                    {
                        float distance = Mathf.Abs(point.y - tile.GameBoxYPosition.ToUnityYPosition());
                        if (distance < best)
                        {
                            best = distance;
                            layer = i;
                        }
                    }
                }
                if (feature == SceneFeature.Props ? authoredProps[layer] : authoredGrass[layer])
                {
                    add(authored.Models, name, point, size, yaw, tone);
                }
            }

            new SceneDetailScatter(authored.Profile, _modelFile, _tiles, _room.ObjectInfos).Populate(
                (name, p, size, yaw, tone) => Place(SceneFeature.Props, name, p, size, yaw, tone),
                (name, p, size, yaw, tone) => Place(SceneFeature.Grass, name, p, size, yaw, tone));
        }
    }
}
