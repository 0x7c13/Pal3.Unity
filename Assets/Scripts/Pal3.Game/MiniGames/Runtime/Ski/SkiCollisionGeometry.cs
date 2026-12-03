// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System.IO;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Engine.Extensions;
    using UnityEngine;

    internal static class SkiCollisionGeometry
    {
        internal static Bounds Actor(Mv3File file)
        {
            if (file.Meshes.Length == 0)
                throw new InvalidDataException("The Ski action has no native collision bounds.");
            var bounds = new Bounds(file.Meshes[0].GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            foreach (var mesh in file.Meshes)
            {
                bounds.Encapsulate(mesh.GameBoxBoundsMin.ToUnityPosition());
                bounds.Encapsulate(mesh.GameBoxBoundsMax.ToUnityPosition());
            }
            return bounds;
        }

        internal static Bounds SingleNodePol(PolFile file)
        {
            // Skee_obstruct uses root.GetOBBox, not recursive GetTotalOBBox.
            // All shipped Ski obstacles, ball and treasure models have one node.
            if (file.NodeDescriptions.Length != 1 || file.Meshes.Length != 1)
                throw new InvalidDataException("The Ski POL does not have a single native root collision box.");
            var mesh = file.Meshes[0];
            var bounds = new Bounds(mesh.GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            bounds.Encapsulate(mesh.GameBoxBoundsMax.ToUnityPosition());
            return bounds;
        }

        internal static Bounds At(Bounds local, Vector3 position) => new(local.center + position, local.size);
    }
}
#endif
