// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class SkiRouteDirectionTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void OrdinaryLookaheadAndTheTerminalNonzeroSegmentKeepTheirOwnHeading(bool duplicateEnd)
        {
            // ASE maps these to(0,0,0),(0,0,10),(10,0,10): first+Z, then+X.
            string ase = "*MESH_VERTEX 0 0 0 0\n*MESH_VERTEX 1 0 -200 0\n*MESH_VERTEX 2 -200 -200 0\n";
            if (duplicateEnd)
                ase += "*MESH_VERTEX 3 -200 -200 0\n";
            var route = new SkiRoute(ase);
            Assert.That(route.Length, Is.EqualTo(20));
            Assert.That(Vector3.Distance(route.Direction(0), Vector3.forward), Is.LessThan(.00001));
            Assert.That(Vector3.Distance(route.Direction(11), Vector3.right), Is.LessThan(.00001));
            Assert.That(Vector3.Distance(route.Direction(route.Length), Vector3.right), Is.LessThan(.00001),
                "Reaching the last point must not snap the camera/finish pose to world+Z.");
            Assert.That(Vector3.Distance(route.Direction(route.Length + 100), Vector3.right), Is.LessThan(.00001));
        }
    }
}
#endif
