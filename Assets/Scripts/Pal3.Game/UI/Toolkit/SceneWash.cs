// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    // The live scene and the ink share the same feathered outline. UVs use the UI's top-left origin.
    internal static class SceneWash
    {
        internal static void Draw(MeshGenerationContext context, Rect rect, Texture scene, Rect uv,
            float topFade = 0, float sideFade = 0, bool rightOnly = false)
        {
            if (scene != null)
                Layer(scene);
            Layer(null);

            void Layer(Texture texture)
            {
                int columns = sideFade > 0 ? 20 : 1;
                int rows = topFade > 0 ? 10 : 1;
                var mesh = context.Allocate((columns + 1) * (rows + 1), columns * rows * 6, texture);
                for (int j = 0; j <= rows; j++)
                {
                    float v = j / (float)rows;
                    float y = rect.height * v;
                    Color color = texture != null ? Color.white :
                        Color.Lerp(new Color(.025f, .112f, .155f, .585f), new Color(.022f, .042f, .074f, .725f), v);
                    for (int i = 0; i <= columns; i++)
                    {
                        float u = i / (float)columns;
                        float distance = rightOnly ? 1 - u : Mathf.Min(u, 1 - u);
                        float edge = sideFade > 0 ? Mathf.Clamp01(1 - distance / sideFade) : 0;
                        var tint = color;
                        tint.a *= Mathf.SmoothStep(1, 0, edge);
                        if (topFade > 0)
                            tint.a *= Mathf.SmoothStep(0, 1, (y - topFade * .54f * edge * edge) / topFade);
                        mesh.SetNextVertex(new Vertex
                        {
                            position = new Vector3(rect.width * u, y, Vertex.nearZ),
                            uv = new Vector2(uv.x + uv.width * u, 1 - uv.y - uv.height * v),
                            tint = tint
                        });
                    }
                }
                ConnectGrid(mesh, columns, rows);
            }
        }

        internal static void ConnectGrid(MeshWriteData mesh, int columns, int rows)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    int a = y * (columns + 1) + x;
                    int b = a + columns + 1;
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)(a + 1));
                    mesh.SetNextIndex((ushort)(b + 1));
                    mesh.SetNextIndex((ushort)(b + 1));
                    mesh.SetNextIndex((ushort)b);
                    mesh.SetNextIndex((ushort)a);
                }
            }
        }
    }
}
