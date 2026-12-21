// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using System.IO;
    using UnityEngine;

    // The first row is the original top edge. The other rows roll into the
    // wall. The two end profiles are shared even when the UV islands differ.
    internal readonly partial struct LandRim
    {
        internal readonly int A, B, C;
        internal readonly Vector3 Left, InnerLeft, InnerRight, Right;
        internal readonly bool Wall;
        internal const int Bytes = 31;
        internal const int Vertices = 16;
        internal const int Budget = 352;
        internal const int Header = 0x324d4952;

        internal LandRim(int a, int b, int c, Vector3 left, Vector3 innerLeft, Vector3 innerRight, Vector3 right, bool wall)
        {
            A = a;
            B = b;
            C = c;
            Left = left;
            InnerLeft = innerLeft;
            InnerRight = innerRight;
            Right = right;
            Wall = wall;
        }

        internal static LandRim Read(BinaryReader reader)
        {
            Vector3 Profile() => new Vector3(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()) / 4096f;
            return new LandRim(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), Profile(), Profile(), Profile(), Profile(), reader.ReadBoolean());
        }

        internal bool Append(int originalCount, List<Vector3> points, List<Vector3> normals,
            List<Vector2> uv, List<Vector2> light, List<Color> colors, List<int> indices)
        {
            if ((uint)A >= originalCount || (uint)B >= originalCount || (uint)C >= originalCount)
            {
                return false;
            }
            var a = points[A];
            var b = points[B];
            var d = points[C] - a;
            var along = b - a;
            var up = Vector3.Cross(along, d).normalized;
            if (along.sqrMagnitude < 1 || (Wall ? Mathf.Abs(up.y) > .5f || d.y >= -1 : up.y < .78f))
            {
                return false;
            }
            float projected = Vector3.Dot(d, along) / along.sqrMagnitude;
            float span = (d - along * projected).magnitude;
            if (span < .15f)
            {
                return false;
            }
            var outward = Vector3.Cross(along, Vector3.up).normalized;
            int start = points.Count;
            for (int col = 0; col <= 3; col++)
            {
                var section = col switch
                {
                    0 => Left,
                    1 => InnerLeft,
                    2 => InnerRight,
                    _ => Right
                };
                float depth = section.y;
                section.y = 0;
                float width = section.magnitude;
                if (depth < 0 || depth > 1.6f || width > 1.85f ||
                    (width > 0 && Vector3.Dot(outward, section) < width * .45f))
                {
                    return false;
                }
                float t = col / 3f;
                var foot = Vector3.Lerp(a, b, t);
                var side = width > 0 ? section / width : outward;
                float shoulder = .45f + .19f * Mathf.Sin(1.73f * foot.x - .97f * foot.z + depth);
                var top = normals.Count == 0 ? up : Vector3.Lerp(normals[A], normals[B], t).normalized;
                const float lip = .36f;
                int first = points.Count;
                for (int row = 0; row < 4; row++)
                {
                    // Both materials meet on exactly the same curve. Round the
                    // soil over the edge, then run the rock back into the cliff.
                    float push = Wall
                        ? row switch
                        {
                            0 => 1f,
                            1 => .97f,
                            2 => shoulder + .22f,
                            _ => -1f
                        }
                        : row switch
                        {
                            0 => 0f,
                            1 => .42f,
                            2 => .81f,
                            _ => 1f
                        };
                    float fall = Wall
                        ? row switch
                        {
                            0 => lip,
                            1 => .83f,
                            2 => 1.49f,
                            _ => 2.1f
                        }
                        : row switch
                        {
                            0 => 0f,
                            1 => .055f,
                            2 => .17f,
                            _ => lip
                        };
                    var overhang = Wall && row == 3 ? -side * Mathf.Max(width, depth * 1.25f) : section * push;
                    points.Add(foot + overhang - Vector3.up * (depth * fall));
                    if (normals.Count > 0)
                    {
                        var n = row switch
                        {
                            0 => top,
                            1 => side * .42f + up,
                            2 => side + up * .84f,
                            _ => side + Vector3.up * .33f
                        };
                        if (Wall)
                        {
                            n = row switch
                            {
                                0 => side + Vector3.up * .33f,
                                1 => side + Vector3.up * .2f,
                                2 => side,
                                _ => -up
                            };
                        }
                        normals.Add(n.normalized);
                    }
                    if (light.Count > 0)
                    {
                        light.Add(Vector2.Lerp(light[A], light[B], t));
                    }
                    if (colors.Count > 0)
                    {
                        colors.Add(Color.Lerp(colors[A], colors[B], t));
                    }
                }
                if (uv.Count > 0)
                {
                    // Follow the arc of this column. Limit the gradient once,
                    // since clamping rows separately can collapse a whole UV strip.
                    var tangent = uv[B] - uv[A];
                    var gradient = (uv[C] - uv[A] - tangent * projected) / span;
                    var root = Vector2.Lerp(uv[A], uv[B], t);
                    float begin = Wall ? depth * lip : 0f;
                    float next = begin + Vector3.Distance(points[first], points[first + 1]);
                    float middle = next + Vector3.Distance(points[first + 1], points[first + 2]);
                    float end = middle + Vector3.Distance(points[first + 2], points[first + 3]);
                    gradient = Vector2.ClampMagnitude(gradient, (Wall ? 1.5f : .68f) / Mathf.Max(.001f, end));
                    uv.Add(root + gradient * begin);
                    uv.Add(root + gradient * next);
                    uv.Add(root + gradient * middle);
                    uv.Add(root + gradient * end);
                }
            }
            for (int col = 0; col < 3; col++)
            {
                for (int row = 0; row < 3; row++)
                {
                    int i = start + col * 4 + row;
                    if (col != 0 || Left != Vector3.zero)
                    {
                        indices.Add(i);
                        indices.Add(i + 1);
                        indices.Add(i + 4);
                    }
                    if (col != 2 || Right != Vector3.zero)
                    {
                        indices.Add(i + 4);
                        indices.Add(i + 1);
                        indices.Add(i + 5);
                    }
                }
            }
            return true;
        }
    }
}
