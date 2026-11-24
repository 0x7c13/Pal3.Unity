// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text.RegularExpressions;
    using UnityEngine;

#if PAL3
    internal sealed class SkiRoute
    {
        internal readonly Vector3[] Points;
        internal readonly float[] Distances;

        internal float Length => Distances[^1];

        internal SkiRoute(string ase)
        {
            MatchCollection vertices = Regex.Matches(ase, @"\*MESH_VERTEX\s+(\d+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)");
            if (vertices.Count < 2 || vertices.Count > 100000)
                throw new InvalidDataException("Invalid ski route vertex count.");
            Points = new Vector3[vertices.Count];
            Distances = new float[vertices.Count];
            for (int index = 0; index < vertices.Count; index++)
            {
                Match vertex = vertices[index];
                if (int.Parse(vertex.Groups[1].Value, CultureInfo.InvariantCulture) != index)
                    throw new InvalidDataException("Ski route vertices are not ordered.");
                float Number(int group) => float.Parse(vertex.Groups[group].Value, CultureInfo.InvariantCulture);
                // The ASE exporter uses Z-up; GameBox navigation swaps Y/Z and negates Z.
                Points[index] = new Vector3(-Number(2), Number(4), -Number(3)) / 20;
                if (index > 0)
                    Distances[index] = Distances[index - 1] + Vector3.Distance(Points[index - 1], Points[index]);
            }
        }

        internal Vector3 Sample(float distance)
        {
            distance = Mathf.Clamp(distance, 0, Length);
            int index = Array.BinarySearch(Distances, distance);
            if (index >= 0)
                return Points[index];
            index = ~index;
            if (index == 0)
                return Points[0];
            return Vector3.Lerp(Points[index - 1], Points[index], Mathf.InverseLerp(Distances[index - 1], Distances[index], distance));
        }
    }
#endif
}
