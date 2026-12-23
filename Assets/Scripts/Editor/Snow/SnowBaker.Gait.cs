// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Newtonsoft.Json.Linq;
    using Pal3.Core.Contract.Constants;
    using Pal3.Core.DataReader.Mv3;
    using Pal3.Core.FileSystem;
    using Pal3.Game.Scene.Details;

    public static partial class SnowBaker
    {
        private static JObject MeasureClips(CpkFileSystem files)
        {
            var result = new JObject();
            // Exclude animals and airborne NPCs even if their animation has alternating contacts.
            var npcs = Enumerable.Range(200, 100)
                .Where(id => id is not (280 or 281 or 282 or 283 or 293 or 294))
                .Select(id => (Id: id, Action: "z3"));
            foreach (var (id, action) in SnowCatalog.PlayerClips.Concat(npcs))
            {
                string path = FileConstants.GetActorFolderVirtualPath(id.ToString()) + action + ".mv3";
                if (!files.FileExists(path))
                {
                    continue;
                }
                var clip = new Mv3FileReader().ReadForPlayback(files.ReadAllBytes(path), 936);
                int duration = checked((int)clip.TotalGameBoxTicks);
                foreach (var mesh in clip.Meshes)
                {
                    var frames = mesh.KeyFrames;
                    if (frames.Length < 4)
                    {
                        continue;
                    }
                    int count = frames.Length - (frames[^1].GameBoxTick >= duration - 2 ? 1 : 0);
                    var left = Contact(frames, count, -1);
                    var right = Contact(frames, count, 1);
                    if (left == null || right == null)
                    {
                        continue;
                    }
                    double separation = Math.Abs((int)left[0] - (int)right[0]) / (double)duration;
                    if (separation is > .27 and < .73)
                    {
                        result[$"{id}/{action}"] = new JArray(duration, left, right);
                        break;
                    }
                }
            }
            foreach (var (id, action) in SnowCatalog.PlayerClips)
            {
                if (result[$"{id}/{action}"] == null)
                {
                    throw new InvalidDataException($"Missing snow contacts for {id}/{action}");
                }
            }
            return result;
        }

        private static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(x => x).ToArray();
            return (sorted[sorted.Length / 2] + sorted[(sorted.Length - 1) / 2]) * .5;
        }

        private static JArray Contact(Mv3AnimationKeyFrame[] frames, int count, int side)
        {
            const double scale = 1270;
            var times = Enumerable.Range(0, count).ToArray();
            var foot = new List<int>();
            int vertices = frames[0].Positions.Packed.Length;
            var centres = new double[vertices];
            for (int i = 0; i < vertices; i++)
            {
                int low = int.MaxValue, back = int.MaxValue, front = int.MinValue;
                double sumX = 0, sumZ = 0;
                foreach (int t in times)
                {
                    var point = frames[t].Positions.Packed[i];
                    low = Math.Min(low, point.Y);
                    back = Math.Min(back, point.Z);
                    front = Math.Max(front, point.Z);
                    sumX -= point.X;
                    sumZ += point.Z;
                }
                if (low < .15 * scale && side * sumX > .025 * scale * count && front - back > .36 * scale)
                {
                    centres[i] = sumZ / count;
                    foot.Add(i);
                }
            }
            if (foot.Count < 3)
            {
                return null;
            }

            // Track the dominant forward swing, rejecting hems and accessories.
            double Swing(int t, int i) => (frames[t].Positions.Packed[i].Z - centres[i]) / scale;
            var reference = times.Select(t => Median(foot.Select(i => Swing(t, i)))).ToArray();
            if (reference.Max() - reference.Min() < .4)
            {
                return null;
            }
            foot.RemoveAll(i => times.Average(t => Math.Pow(Swing(t, i) - reference[t], 2)) >= .065);
            if (foot.Count < 3)
            {
                return null;
            }

            // Prefer the first flat contact to the lowest point at toe-off.
            var forward = times.Select(t => Median(foot.Select(i => frames[t].Positions.Packed[i].Z / scale))).ToArray();
            var height = times.Select(t => Median(foot.Select(i => Math.Abs(frames[t].Positions.Packed[i].Y / scale)))).ToArray();
            double threshold = (forward.Max() - forward.Min()) * .12;
            int best = times.OrderBy(t => height[t] + .45 * Math.Max(0, forward[(t + 1) % count] - forward[t])
                - .13 * forward[t] + .4 * Math.Max(0, threshold - forward[t])).First();
            if (height[best] > .26)
            {
                return null;
            }
            var sole = foot.Select(i => frames[best].Positions.Packed[i]).ToArray();
            double x = -(sole.Min(p => p.X) + sole.Max(p => p.X)) / (2 * scale);
            double z = (sole.Min(p => p.Z) + sole.Max(p => p.Z)) / (2 * scale);
            if (side * x is <= .015 or >= .69 || z is <= -.3 or >= 1.7)
            {
                return null;
            }
            double width = (sole.Max(p => p.X) - sole.Min(p => p.X)) / scale;
            double length = (sole.Max(p => p.Z) - sole.Min(p => p.Z)) / scale;
            double meanX = sole.Average(p => (double)p.X);
            double meanZ = sole.Average(p => (double)p.Z);
            double xz = sole.Sum(p => (meanX - p.X) * (p.Z - meanZ));
            double difference = sole.Sum(p => Math.Pow(p.Z - meanZ, 2) - Math.Pow(p.X - meanX, 2));
            double angle = Math.Atan2(2 * xz, difference) * .5;
            if (Math.Abs(angle) > .38 || length < width * 1.3)
            {
                angle = side * .07;
            }
            return new JArray(frames[best].GameBoxTick, Math.Round(x, 4), Math.Round(z, 4), Math.Round(angle, 4),
                Math.Round(Math.Clamp(width, .18, .39), 4), Math.Round(Math.Clamp(length, .42, .87), 4));
        }
    }
}
