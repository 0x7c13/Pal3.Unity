// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene
{
    using System;
    using Core.DataReader.Pol;
    using Core.Primitives;

    internal static class M10Timber
    {
        // GameBox units measured against the visible POL, including the low side of
        // each root spread. NAV omits much of the forest and has two floors at the pits.
        private static (float Base, float Drop) Placement(string room, string name) => (room, name) switch
        {
            ("1", "Object08" or "Object141" or "Object143") => (.02f, 6f),
            ("1", "Object152") => (-73.33f, 7.5f),

            // The northwest clusters repeat at two ground levels. Preserve the
            // lean of the stems and lower each model just past its local surface.
            ("1", "Cylinder14" or "Cylinder334" or "Cylinder338" or "Cylinder342") => (0.33f, 0.5f),
            ("1", "Cylinder350" or "Cylinder413007874" or "Cylinder413007881" or "Cylinder413007887") => (0.33f, 0.5f),
            ("1", "Cylinder21" or "Cylinder331" or "Cylinder335" or "Cylinder339") => (0.28f, 0.5f),
            ("1", "Cylinder347" or "Cylinder413007875" or "Cylinder413007882" or "Cylinder413007884") => (0.28f, 0.5f),
            ("1", "Cylinder413007900" or "Cylinder413007893") => (0.4f, 0.5f),
            ("1", "Cylinder413007907" or "Cylinder413007912" or "Cylinder413007928" or "Cylinder413007939") => (-72.38f, 3.5f),
            ("1", "Cylinder413007962" or "Cylinder413007971" or "Cylinder413007986" or "Cylinder413007998") => (-72.38f, 3.5f),
            ("1", "Cylinder413007908" or "Cylinder413007913" or "Cylinder413007929" or "Cylinder413007940") => (-72.58f, 3f),
            ("1", "Cylinder413007951" or "Cylinder413007956" or "Cylinder413007961" or "Cylinder413007970") => (-72.58f, 3f),
            ("1", "Cylinder413007984" or "Cylinder413007997") => (-72.58f, 3f),
            ("1", "Cylinder413007909" or "Cylinder413007914" or "Cylinder413007927" or "Cylinder413007938") => (-72.33f, 3.5f),
            ("1", "Cylinder413007949" or "Cylinder413007958" or "Cylinder413007966" or "Cylinder413007975") => (-72.33f, 3.5f),
            ("1", "Cylinder413007983" or "Cylinder413007999") => (-72.33f, 3.5f),
            ("1", "Cylinder413007910" or "Cylinder413007915" or "Cylinder413007926" or "Cylinder413007937") => (-72.67f, 3f),
            ("1", "Cylinder413007950" or "Cylinder413007959" or "Cylinder413007967" or "Cylinder413007976") => (-72.67f, 3f),
            ("1", "Cylinder413007985" or "Cylinder413008000") => (-72.67f, 3f),
            ("1", "Cylinder413007921" or "Cylinder413007935" or "Cylinder413007992" or "Cylinder413008002") => (-74.95f, 0.5f),
            ("1", "Cylinder413007924" or "Cylinder413007936" or "Cylinder413007991" or "Cylinder413008003") => (-74.7f, 1f),
            ("1", "Cylinder413007932" or "Cylinder413007941" or "Cylinder413007994" or "Cylinder413008006") => (-74.75f, 1f),
            ("1", "Cylinder413007934" or "Cylinder413007943" or "Cylinder413007993" or "Cylinder413008004") => (-75.04f, 0.5f),
            ("1", "Cylinder413007979") => (-73.36f, 2.5f),
            ("1", "Cylinder413007980") => (-72.95f, 2.5f),
            ("1", "Cylinder413007981") => (-73.27f, 2.5f),

            // The same mushroom mesh also uses the iron tree atlas in the northwest.
            ("1", "Cylinder23") => (0.4f, 0.5f),
            ("1", "Cylinder343" or "Cylinder413007891") => (0.28f, 0.5f),
            ("1", "Cylinder346" or "Cylinder413007890") => (0.33f, 0.5f),
            ("1", "Cylinder413007903") => (-72.67f, 3f),
            ("1", "Cylinder413007904") => (-72.87f, 3f),
            ("1", "Cylinder413007905") => (-72.62f, 3f),
            ("1", "Cylinder413007906") => (-72.96f, 2.5f),
            ("1", "Cylinder413007917" or "Cylinder413007973" or "Cylinder413008001") => (-74.7f, 1f),
            ("1", "Cylinder413007918" or "Cylinder413007978" or "Cylinder413008007") => (-74.75f, 1f),
            ("1", "Cylinder413007919" or "Cylinder413007972" or "Cylinder413007995") => (-74.95f, 0.5f),
            ("1", "Cylinder413007920" or "Cylinder413007977" or "Cylinder413007996") => (-75.04f, 0.5f),

            ("2", "Object08") => (27.52f, 9f),
            ("2", "Object115") => (27.52f, 20.5f),
            ("2", "Object124") => (27.52f, 18.5f),
            ("2", "Object134") => (19.98f, 13f),
            ("2", "Object140" or "Object170") => (20.27f, 13f),
            ("2", "Object146" or "Object163") => (10.58f, 3.5f),
            ("2", "Object157") => (19.98f, 4.5f),
            ("2", "Object172") => (20.27f, 11.5f),
            ("2", "Cylinder413008051") => (16.63f, 8f),

            // Northeast mushrooms share the bark atlas. Allow for the displacement
            // added by the enhanced timber renderer along the stem.
            ("2", "Cylinder22") => (26.36f, 6f),
            ("2", "Cylinder24") => (26.45f, 7f),
            ("2", "Cylinder413007972") => (17.33f, 5.5f),
            ("2", "Cylinder413007973") => (17.58f, 6.5f),
            ("2", "Cylinder413007977") => (17.24f, 6.5f),
            ("2", "Cylinder413007978") => (17.53f, 6.5f),
            ("2", "Cylinder413007987") => (26.77f, 10f),
            ("2", "Cylinder413007991" or "Cylinder413008054") => (26.45f, 16.5f),
            ("2", "Cylinder413007992" or "Cylinder413008027" or "Cylinder413008031" or "Cylinder413008052") => (17.58f, 7.5f),
            ("2", "Cylinder413008055") => (17.58f, 7.5f),
            ("2", "Cylinder413007993" or "Cylinder413008033") => (17.33f, 7.5f),
            ("2", "Cylinder413007994" or "Cylinder413008026" or "Cylinder413008032" or "Cylinder413008050") => (17.24f, 7f),
            ("2", "Cylinder413007995") => (26.77f, 16.5f),
            ("2", "Cylinder413007996" or "Cylinder413008041") => (18.18f, 8f),
            ("2", "Cylinder413007997" or "Cylinder413008028" or "Cylinder413008053") => (26.36f, 16.5f),
            // The original stem touches the slope but the bark ridge lifts it clear.
            ("2", "Cylinder413008006") => (22.15f, 1.5f),
            ("2", "Cylinder413008012") => (22.15f, 11f),
            ("2", "Cylinder413008015") => (15.5f, 3f),
            ("2", "Cylinder413008016") => (12.03f, 1f),
            ("2", "Cylinder413008019") => (17.58f, 2f),
            ("2", "Cylinder413008020") => (17.24f, 2f),
            ("2", "Cylinder413008021") => (26.36f, 10.5f),
            ("2", "Cylinder413008022") => (26.45f, 10.5f),
            ("2", "Cylinder413008023") => (19.62f, 9f),
            ("2", "Cylinder413008025" or "Cylinder413008029" or "Cylinder413008030") => (19.62f, 9.5f),
            ("2", "Cylinder413008034") => (12.17f, 2f),
            ("2", "Cylinder413008035") => (14.48f, 4.5f),
            ("2", "Cylinder413008036") => (17.3f, 7.5f),
            ("2", "Cylinder413008042") => (12.08f, 2f),
            ("2", "Cylinder413008044") => (24.84f, 9f),
            ("2", "Cylinder413008045") => (22.02f, 8f),
            ("2", "Cylinder413008046") => (19.71f, 5.5f),
            ("2", "Cylinder413008048") => (19.62f, 7.5f),
            ("2", "Cylinder413008049") => (19.62f, 6f),
            ("2", "Cylinder413008056") => (26.36f, 5.5f),
            ("2", "Cylinder413008062") => (28.9f, 5f),
            ("2", "Cylinder413008063") => (25.06f, 2.5f),
            ("2", "Cylinder413008064") => (28.9f, 5.5f),
            ("2", "Cylinder413008075") => (19.71f, 6f),
            ("2", "Cylinder413008076") => (22.02f, 10.5f),
            ("2", "Cylinder413008077") => (24.84f, 14.5f),
            ("2", "Cylinder413008078") => (19.62f, 2.5f),
            ("2", "Cylinder413008082" or "Cylinder413008089") => (12.55f, 2.5f),
            ("2", "Cylinder413008084") => (28.77f, 6f),
            ("2", "Cylinder413008085") => (23.64f, 8f),
            ("2", "Cylinder413008099") => (-77.38f, 5f),
            ("2", "Cylinder413008103" or "Cylinder413008110" or "Cylinder413008116") => (-80.69f, 3f),
            ("2", "Cylinder413008104" or "Cylinder413008108" or "Cylinder413008113") => (-78.29f, 5.5f),

            // Keep the fallen trunks resting on their corresponding stumps.
            ("3", "Object174") => (8.22f, 14f),
            ("3", "Cylinder413008114") => (11.36f, 14f),
            ("3", "Object175") => (13.24f, 3.5f),
            ("3", "Cylinder413008119") => (16.38f, 3.5f),
            ("3", "Object177") => (-.07f, 4.5f),
            ("3", "Object176" or "Object190") => (3.40f, 9f),
            ("3", "Cylinder413008126" or "Cylinder413008138") => (6.54f, 9f),
            ("3", "Object178") => (13.24f, 17f),
            ("3", "Cylinder413008129") => (16.38f, 17f),
            ("3", "Object180" or "Object204") => (129.34f, 14f),
            ("3", "Cylinder413008132" or "Cylinder413008144") => (132.48f, 14f),
            ("3", "Object189") => (129.34f, 7.5f),
            ("3", "Cylinder413008135") => (132.48f, 7.5f),
            ("3", "Object197") => (13.24f, 18.5f),
            ("3", "Cylinder413008141") => (16.38f, 18.5f),

            // Mushrooms interleaved with the southeast roots must not poke
            // through the cut face or hang above the newly exposed ground.
            ("3", "Cylinder413008116") => (-2.51f, .5f),
            ("3", "Cylinder413008117") => (-2.51f, 7f),
            ("3", "Cylinder413008127" or "Cylinder413008140") => (7.30f, 10f),
            ("3", "Cylinder413008130" or "Cylinder413008142") => (118.60f, 6f),
            ("3", "Cylinder413008131" or "Cylinder413008143") => (123.40f, 7f),
            ("3", "Cylinder413008139") => (2.50f, 10f),

            ("3", "Cylinder413008145") => (2.5f, 3f),
            ("3", "Cylinder413008146") => (7.3f, 7.5f),

            ("5", "Object81") => (10.36f, 5.5f),
            ("5", "Object89" or "Object92") => (-.87f, 5f),
            ("5", "Object84" or "Object85" or "Object86" or "Object87" or "Object88" or "Object96" or "Object99") => (10.36f, 16f),
            ("5", "Object97") => (2.14f, 8f),
            ("5", "Object98") => (10.36f, 6.5f),

            // Southwest banks and slopes. Identical stem heights here do not
            // always mean identical clearances, especially near the fallen logs.
            ("5", "Cylinder22") => (10.34f, 4.5f),
            ("5", "Cylinder23") => (10.75f, 4.5f),
            ("5", "Cylinder24") => (10.43f, 6f),
            ("5", "Cylinder413007970" or "Cylinder413007989" or "Cylinder413008000" or "Cylinder413008013") => (3.13f, 3.5f),
            ("5", "Cylinder413007971" or "Cylinder413007992" or "Cylinder413008002" or "Cylinder413008015") => (3.32f, 4f),
            ("5", "Cylinder413007972" or "Cylinder413007985" or "Cylinder413007995" or "Cylinder413008003") => (1.42f, 2f),
            ("5", "Cylinder413008008" or "Cylinder413008017") => (1.42f, 2f),
            ("5", "Cylinder413007973" or "Cylinder413007986" or "Cylinder413007996" or "Cylinder413007999") => (1.67f, 2f),
            ("5", "Cylinder413008009" or "Cylinder413008016") => (1.67f, 2f),
            ("5", "Cylinder413007975" or "Cylinder413007990" or "Cylinder413007998" or "Cylinder413008012") => (3.37f, 4f),
            ("5", "Cylinder413007976" or "Cylinder413007991" or "Cylinder413008001" or "Cylinder413008014") => (3.04f, 3.5f),
            ("5", "Cylinder413007977" or "Cylinder413007987" or "Cylinder413007994" or "Cylinder413008004") => (1.33f, 2f),
            ("5", "Cylinder413008007" or "Cylinder413008018") => (1.33f, 2f),
            ("5", "Cylinder413007978" or "Cylinder413007988" or "Cylinder413007997" or "Cylinder413008005") => (1.62f, 2f),
            ("5", "Cylinder413008010" or "Cylinder413008019") => (1.62f, 2f),
            ("5", "Cylinder413007980") => (10.75f, 11.5f),
            ("5", "Cylinder413007981") => (10.43f, 11f),
            ("5", "Cylinder413007982") => (51.79f, 13f),
            ("5", "Cylinder413007983") => (50.14f, 13.5f),
            ("5", "Cylinder413007984") => (61.05f, 8.5f),
            ("5", "Cylinder413008023") => (7.05f, 4f),
            ("5", "Cylinder413008024") => (7.14f, 4.5f),
            ("5", "Cylinder413008025") => (7.33f, 3.5f),
            ("5", "Cylinder413008026") => (7.38f, 5f),
            ("5", "Cylinder413008050") => (1.33f, 1f),
            ("5", "Cylinder413008051") => (1.42f, 1f),
            ("5", "Cylinder413008052") => (1.67f, 1.5f),
            ("5", "Cylinder413008053") => (1.62f, 1.5f),
            _ => default
        };

        private static bool Matches(string room, PolMesh mesh)
        {
            if (mesh.Textures.Length != 1 || mesh.Textures[0].Material.TextureFileNames is not { Length: > 0 } names)
            {
                return false;
            }

            // The six walkable log bridges also have 93 faces but use 135 or 136 vertices.
            bool Uses(string texture) => string.Equals(names[^1], texture, StringComparison.OrdinalIgnoreCase);
            return (mesh.VertexInfo.GameBoxPositions.Length, mesh.Textures[0].GameBoxTriangles.Length) switch
            {
                (144, 285) => Uses("shugan2.tga"),
                (133, 279) => Uses("shugan.tga"),
                (17, 30) when room == "1" => Uses("mogu.tga") || Uses("tieshu.tga"),
                (17, 30) when room == "2" => Uses("shugan.tga"),
                (17, 30) when room == "5" => Uses("mogu.tga"),
                (20, 30) when room == "3" => Uses("mogu.tga"),
                _ => false
            };
        }

        internal static PolFile Ground(string room, PolFile source)
        {
            PolMesh[] meshes = null;
            PolGeometryNode[] nodes = null;
            for (int i = 0; i < source.Meshes.Length; i++)
            {
                var node = source.NodeDescriptions[i];
                var (baseY, drop) = Placement(room, node.Name);
                if (drop == 0)
                {
                    continue;
                }

                var mesh = source.Meshes[i];
                if (MathF.Abs(mesh.GameBoxBoundsMin.Y - baseY) > .03f || !Matches(room, mesh))
                {
                    continue;
                }

                // Return overhanging models to the upper bank and keep mushroom
                // caps clear of fallen logs. POL node Z is reversed.
                var (x, z) = (room, node.Name) switch
                {
                    ("1", "Cylinder413007929") => (0f, -19f),
                    ("2", "Object115") => (0f, -42f),
                    ("2", "Cylinder413008006") => (0f, 3f),
                    ("2", "Cylinder413008016") => (0f, -6f),
                    ("2", "Cylinder413008027") => (0f, -16f),
                    ("2", "Cylinder413008062") => (0f, 15f),
                    ("3", "Cylinder413008116") => (-5f, 0f),
                    ("5", "Cylinder413008000") => (-9f, -9f),
                    ("5", "Cylinder413008013") => (0f, -12f),
                    ("5", "Cylinder413008023") => (0f, 3f),
                    _ => (0f, 0f)
                };
                var offset = new GameBoxVector3(x, -drop, z);
                var positions = (GameBoxVector3[])mesh.VertexInfo.GameBoxPositions.Clone();
                for (int j = 0; j < positions.Length; j++)
                {
                    positions[j] += offset;
                }

                mesh.VertexInfo.GameBoxPositions = positions;
                mesh.GameBoxBoundsMin += offset;
                mesh.GameBoxBoundsMax += offset;
                node.GameBoxPosition += new GameBoxVector3(offset.X, offset.Y, -offset.Z);
                meshes ??= (PolMesh[])source.Meshes.Clone();
                nodes ??= (PolGeometryNode[])source.NodeDescriptions.Clone();
                meshes[i] = mesh;
                nodes[i] = node;
            }

            return meshes == null ? source : new PolFile(source.Version, nodes, meshes, source.TagNodes);
        }
    }
}
#endif
