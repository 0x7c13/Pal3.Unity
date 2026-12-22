// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Details;
    using Engine.Extensions;
    using UnityEngine;

    public sealed partial class GameScene
    {
        private void PopulateDetails(SceneDetailLayer details, ScenePackPlan plan, SceneDetailLayer.AddInstance add)
        {
            using var placements = new ScenePlacements();
            if (plan.Get(SceneFeature.Herbs) is { Enabled: true } plants)
            {
                details.gameObject.AddComponent<SceneDetailHerbs>().Prepare(details, _sceneModel, ScnFile.SceneInfo, plants.Rule, add);
            }
            ScenePack authored = null;
            var authoredProps = new bool[Tilemap.GetLayerCount()];
            var authoredGrass = new bool[Tilemap.GetLayerCount()];
            SceneScatter automatic = null;
            for (int layer = 0; layer < Tilemap.GetLayerCount(); layer++)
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
                void Scatter(ScenePackPlan.Winner source)
                {
                    if (source.Enabled && source.Rule != null)
                    {
                        void PlaceInstance(string name, Vector3 p, float size, float yaw, float tone, Vector3 normal) =>
                            add(source.Pack.Models, name, p, size, yaw, tone, source.Rule.wind, normal, source.Rule.render);

                        if (source.Pack.HasSceneFiles &&
                            placements.TryEmit(source.Pack,
                                ScenePlacements.Key(source, layer, ScnFile, NavFile, ScenePolyMesh.PolFile), PlaceInstance))
                        {
                            details.BakedLayers++;
                            return;
                        }
                        automatic ??= new SceneScatter(Tilemap, ScnFile);
                        automatic.Populate(ScenePolyMesh.PolFile, source, layer, PlaceInstance);
                    }
                }
                var grass = plan.Get(SceneFeature.Grass, layer);
                Scatter(grass);
                Scatter(plan.Get(SceneFeature.Flowers, layer));
                Scatter(plan.Get(SceneFeature.Stones, layer));
                Scatter(plan.Get(SceneFeature.Borders, layer));
                Scatter(plan.Get(SceneFeature.Litter, layer));
                Scatter(plan.Get(SceneFeature.Understory, layer));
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
                for (int i = 0; i < Tilemap.GetLayerCount(); i++)
                {
                    if (Tilemap.TryGetTile(point, i, out var tile) && tile.HasGround())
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

            new SceneDetailScatter(authored.Profile, ScenePolyMesh.PolFile, Tilemap, ScnFile.ObjectInfos).Populate(
                (name, p, size, yaw, tone) => Place(SceneFeature.Props, name, p, size, yaw, tone),
                (name, p, size, yaw, tone) => Place(SceneFeature.Grass, name, p, size, yaw, tone));
        }

        partial void BuildDetails(ScenePackPlan plan, SnowSurface snow)
        {
            bool restore = DetailLayer != null && DetailLayer.gameObject.activeSelf;
            var root = new GameObject("Scene Details");
            SceneDetailLayer layer = null;
            try
            {
                root.transform.SetParent(((GameObject)_mesh.NativeObject).transform, false);
                root.SetActive(false);
                layer = root.AddComponent<SceneDetailLayer>();
                if (DetailLayer != null)
                {
                    DetailLayer.gameObject.SetActive(false);
                }
                var palette = ScenePlantPalette.Find(ScnFile.SceneInfo);
                layer.Build(_sceneModel, add => PopulateDetails(layer, plan, add), palette);
                var art = plan.Get(ScenePack.ArtAddress);
                bool paintEnabled = art.Enabled && SceneDetailTextures.SupportsArt;
                SceneDetailGeometry topology = null;
                if (plan.Get(ScenePack.LandAddress) is { Enabled: true } land)
                {
                    topology = root.AddComponent<SceneDetailGeometry>();
                    try
                    {
                        using var file = land.Rule.ReadTerrain(land.Pack, ScnFile.SceneInfo);
                        topology.PrepareTerrain(layer, _sceneModel, file, paintEnabled);
                    }
                    catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or FormatException or ArgumentException)
                    {
                        Debug.LogWarning($"地形资源无效，沿用原有网格 {e.Message}");
                    }
                }
                if (plan.Get(SceneFeature.Geometry) is { Enabled: true } geometry)
                {
                    (topology ?? root.AddComponent<SceneDetailGeometry>()).Prepare(layer, _sceneModel, geometry.Rule?.table?.SurfaceProfile(ScnFile.SceneInfo) ?? geometry.Pack.Profile, geometry.Rule?.render?.Radius ?? 1);
                }
                if (plan.Get(SceneFeature.Trees) is { Enabled: true } trees)
                {
                    var forest = root.AddComponent<SceneDetailForest>();
                    if (trees.Rule?.table != null)
                    {
                        forest.Sculpt(layer, _sceneModel, ScenePolyMesh.PolFile, ScnFile.SceneInfo, trees.Rule, palette);
                    }
                    else if (trees.Rule?.canopy != null)
                    {
                        forest.PrepareCanopy(layer, _sceneModel, ScenePolyMesh.PolFile, ScnFile.SceneInfo, trees.Rule);
                    }
                    else
                    {
                        forest.Prepare(layer, _sceneModel, ScenePolyMesh.PolFile, trees.Pack.Profile, trees.Pack.Models);
                    }
                }
                if (plan.Get(SceneFeature.Bamboo) is { Enabled: true } bamboo)
                {
                    root.AddComponent<SceneDetailForest>().Sculpt(layer, _sceneModel, ScenePolyMesh.PolFile, ScnFile.SceneInfo, bamboo.Rule);
                }
                if (plan.Get(SceneFeature.Textures) is { Enabled: true } textures)
                {
                    root.AddComponent<SceneDetailTextures>().Prepare(layer, _sceneModel, textures.Rule?.table?.SurfaceProfile(ScnFile.SceneInfo) ?? textures.Pack.Profile, textures.Pack.Relief, ScenePolyMesh.PolFile, textures.Rule?.render);
                }
                if (paintEnabled)
                {
                    var surfaces = root.GetComponent<SceneDetailTextures>() ?? root.AddComponent<SceneDetailTextures>();
                    surfaces.PrepareArt(layer, _sceneModel, art.Pack.ArtAtlas, art.Rule.ArtKinds[ScenePack.VisualKey(ScnFile.SceneInfo)]);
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
                if (!_isIndoors && plan.Get(ScenePackRule.WildlifeAddress) is { Enabled: true } wildlife)
                {
                    root.AddComponent<Wildlife>().Prepare(layer, wildlife.Rule, ScenePack.VisualKey(ScnFile.SceneInfo), _isNight, _lightingCamera);
                }
                layer.EndPreparation();
                root.SetActive(!_detailsSuspended);
                ClearDetails();
                DetailLayer = layer;
            }
            catch
            {
                root.SetActive(false);
                layer?.ReleaseResources();
                Destroy(root);
                if (restore)
                {
                    DetailLayer.gameObject.SetActive(true);
                }
                throw;
            }
        }
    }
}
