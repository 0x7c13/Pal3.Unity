// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Pol;

    internal readonly partial struct ScenePatch
    {
        internal (PolFile Placement, PolFile Render) PrepareGeometry(PolFile model)
        {
#if PAL3
            if (_scene.IsCity("q08") && string.Equals(_scene.Model, "qn10", StringComparison.OrdinalIgnoreCase))
                return (model, SeparateIceRim(model));
            if (_scene.Is("m25", "2"))
                model = AlignM25CorridorRoof(model);
            // Baked vegetation keys use the digest before timber correction.
            if (_scene.IsCity("m10"))
                return (model, M10Timber.Ground(_scene.Model, model));
#endif
            return (model, model);
        }

        internal bool HasOpaqueToonWater()
        {
#if PAL3
            return _scene.Is("q17", "q17");
#elif PAL3A
            return _scene.IsCity("m07") || _scene.IsCity("m12");
#endif
        }

#if PAL3
        // Native IsScene(city, NULL) matches every room in that city.
        internal float EncampEmissiveFactor => _scene.LightMap != 1 ||
            _scene.IsCity("m19") || _scene.IsCity("m20") || _scene.IsCity("m25") ? .7f : 0f;

        // Only the main model needs tint correction. The moving part retains
        // the original scene lighting.
        internal Core.Primitives.Color? MechanismTint(string model) =>
            string.Equals(model, @"M11.cpk\2\_r.pol", StringComparison.OrdinalIgnoreCase)
                ? new Core.Primitives.Color(.9f, .45f, 0f, .1f) : null;

        // Trap holes would otherwise allow the actor to step across layers.
        internal float? CrossLayerStep => _scene.Is("m10", "2") ? .2f : null;
#elif PAL3A
        internal float? CrossLayerStep => null;

        internal bool ForceNight => _scene.IsCity("q11");
#endif

#if PAL3
        private static PolFile SeparateIceRim(PolFile source)
        {
            // The ice under the coffin shares a mesh with the translucent outer ice.
            // DXT3 alpha straddles the depth cutoff along the rim, exposing the dark floor.
            int index = Array.FindIndex(source.NodeDescriptions, node => node.Name == "Plane03");
            if ((uint)index >= source.Meshes.Length)
                return source;

            PolMesh ice = source.Meshes[index];
            if (ice.Textures.Length != 1 || !Array.Exists(ice.Textures[0].Material.TextureFileNames,
                name => string.Equals(name, "q08qn10-01.tga", StringComparison.OrdinalIgnoreCase)))
                return source;

            var vertices = ice.VertexInfo.GameBoxPositions;
            // The raised rim surrounds the coffin at (3, 15) in GameBox coordinates.
            bool NearCoffin(int vertex) => MathF.Abs(vertices[vertex].X - 3f) < 70f &&
                MathF.Abs(vertices[vertex].Z - 15f) < 70f;

            PolTexture outer = ice.Textures[0];
            PolTexture rim = outer;
            int[] triangles = outer.GameBoxTriangles;
            var innerIndices = new List<int>();
            var outerIndices = new List<int>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var indices = NearCoffin(triangles[i]) || NearCoffin(triangles[i + 1]) || NearCoffin(triangles[i + 2])
                    ? innerIndices : outerIndices;
                indices.Add(triangles[i]);
                indices.Add(triangles[i + 1]);
                indices.Add(triangles[i + 2]);
            }

            rim.BlendFlag = Core.Primitives.GameBoxBlendFlag.Opaque;
            rim.GameBoxTriangles = innerIndices.ToArray();
            outer.GameBoxTriangles = outerIndices.ToArray();
            ice.Textures = new[] { rim, outer };
            var meshes = (PolMesh[])source.Meshes.Clone();
            meshes[index] = ice;
            return new PolFile(source.Version, source.NodeDescriptions, meshes, source.TagNodes);
        }

        private static PolFile AlignM25CorridorRoof(PolFile source)
        {
            // These two translucent panels share a cross section but overlap by 67 GameBox units.
            // Move the short panel's end to the crossbeam, keeping a full motif on both sides.
            int panelIndex = Array.FindIndex(source.NodeDescriptions, node => node.Name == "Box1541");
            int neighborIndex = Array.FindIndex(source.NodeDescriptions, node => node.Name == "Box1579");
            if ((uint)panelIndex >= source.Meshes.Length || (uint)neighborIndex >= source.Meshes.Length)
                return source;

            static bool HasRoofPattern(PolMesh mesh) => Array.Exists(mesh.Textures, texture =>
                Array.Exists(texture.Material.TextureFileNames, name =>
                    string.Equals(name, "m25-2-05.tga", StringComparison.OrdinalIgnoreCase)));

            PolMesh panel = source.Meshes[panelIndex];
            PolMesh neighbor = source.Meshes[neighborIndex];
            float start = panel.GameBoxBoundsMin.Z;
            float end = panel.GameBoxBoundsMax.Z;
            float seam = neighbor.GameBoxBoundsMax.Z;
            if (MathF.Abs(start - 299.48f) > .01f || MathF.Abs(end - 543.49f) > .01f ||
                MathF.Abs(seam - 366.75f) > .01f || !HasRoofPattern(panel) || !HasRoofPattern(neighbor))
                return source;

            // Keep the provider's cached POL and all the original UV seams intact.
            var positions = (Core.Primitives.GameBoxVector3[])panel.VertexInfo.GameBoxPositions.Clone();
            bool moved = false;
            for (int i = 0; i < positions.Length; i++)
            {
                if (MathF.Abs(positions[i].Z - start) < .01f)
                {
                    positions[i].Z = seam;
                    moved = true;
                }
                else if (MathF.Abs(positions[i].Z - end) > .01f)
                    return source;
            }

            if (!moved)
                return source;
            panel.VertexInfo.GameBoxPositions = positions;
            panel.GameBoxBoundsMin.Z = seam;
            var meshes = (PolMesh[])source.Meshes.Clone();
            meshes[panelIndex] = panel;
            return new PolFile(source.Version, source.NodeDescriptions, meshes, source.TagNodes);
        }
#endif
    }
}
