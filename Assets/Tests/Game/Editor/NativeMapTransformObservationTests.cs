// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Reflection;
    using Engine.Core.Implementation;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeMapTransformObservationTests
    {
        [Test]
        public void AllPoseWritersNotifyAcrossIndependentWrappers()
        {
            var root = new GameObject("Observed transform");
            try
            {
                var observed = new UnityTransform(root.transform);
                var writer = new UnityTransform(root.transform);
                int notifications = 0;
                Action changed = () => notifications++;
                observed.Changed += changed;
                Action[] writes =
                {
                    () => writer.Position = Vector3.one,
                    () => writer.LocalPosition = Vector3.zero,
                    () => writer.Rotation = Quaternion.Euler(10, 20, 30),
                    () => writer.LocalRotation = Quaternion.identity,
                    () => writer.LocalScale = Vector3.one * 2,
                    () => writer.Forward = Vector3.right,
                    () => writer.Right = Vector3.up,
                    () => writer.Up = Vector3.forward,
                    () => writer.EulerAngles = Vector3.one * 45,
                    () => writer.Translate(Vector3.up),
                    () => writer.SetPositionAndRotation(Vector3.zero, Quaternion.identity),
                    () => writer.SetLocalPositionAndRotation(Vector3.one, Quaternion.identity),
                    () => writer.LookAt(Vector3.right * 10),
                    () => writer.RotateAround(Vector3.zero, Vector3.up, 10),
                };
                foreach (Action write in writes)
                {
                    int before = notifications;
                    write();
                    Assert.That(notifications, Is.GreaterThan(before));
                }
                observed.Changed -= changed;
                int afterUnsubscribe = notifications;
                writer.Position = Vector3.zero;
                Assert.That(notifications, Is.EqualTo(afterUnsubscribe));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReparentingAndAncestorMovementPreserveSharedChildSubscriptions(bool inactive)
        {
            var parent = new GameObject("Old parent");
            var next = new GameObject("New parent");
            var child = new GameObject("Observed child");
            var sibling = new GameObject("Observed sibling");
            if (inactive)
                child.SetActive(false);
            try
            {
                var childEntity = new GameEntity(child);
                var siblingEntity = new GameEntity(sibling);
                childEntity.SetParent(new GameEntity(parent), false);
                siblingEntity.SetParent(new GameEntity(parent), false);
                var childPose = (UnityTransform)childEntity.Transform;
                var siblingPose = (UnityTransform)siblingEntity.Transform;
                int childChanges = 0, siblingChanges = 0;
                Action childChanged = () => childChanges++;
                Action siblingChanged = () => siblingChanges++;
                childPose.Changed += childChanged;
                siblingPose.Changed += siblingChanged;
                new UnityTransform(parent.transform).Position = Vector3.one;
                Assert.That(childChanges, Is.GreaterThan(0));
                Assert.That(siblingChanges, Is.GreaterThan(0));
                childEntity.SetParent(new GameEntity(next), false);
                int afterReparent = childChanges;
                new UnityTransform(parent.transform).Position = Vector3.zero;
                Assert.That(childChanges, Is.EqualTo(afterReparent), "The retired parent must be detached.");
                Assert.That(siblingChanges, Is.GreaterThan(1), "A shared parent still serves the other child.");
                new UnityTransform(next.transform).Position = Vector3.one * 2;
                Assert.That(childChanges, Is.GreaterThan(afterReparent));
                childPose.Changed -= childChanged;
                siblingPose.Changed -= siblingChanged;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(child);
                UnityEngine.Object.DestroyImmediate(sibling);
                UnityEngine.Object.DestroyImmediate(parent);
                UnityEngine.Object.DestroyImmediate(next);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void DestroyingObservedHierarchyReleasesInactiveSources(bool inactive, bool nested)
        {
            var sourceType = typeof(UnityTransform).Assembly.GetType("Engine.Core.Implementation.UnityTransformChangeSource", throwOnError: true);
            var sources = (IDictionary)sourceType.GetField("Sources", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            int before = sources.Count;
            var root = new GameObject("Observed hierarchy");
            if (inactive)
                root.SetActive(false);
            var child = nested ? new GameObject("Observed descendant") : root;
            if (nested)
                child.transform.SetParent(root.transform, false);
            var entity = new GameEntity(root);
            var pose = new UnityTransform(child.transform);
            int notifications = 0;
            Action changed = () => notifications++;
            pose.Changed += changed;
            Assert.That(sources.Count, Is.GreaterThan(before));
            try
            {
                entity.Destroy();
                Assert.That(notifications, Is.GreaterThan(0));
                Assert.That(sources.Count, Is.EqualTo(before), "Destroy must release never-active descendants without waiting for OnDestroy.");
                entity.Destroy();
                pose.Changed -= changed;
                Assert.That(sources.Count, Is.EqualTo(before), "Destroy and unsubscribe remain safe after native destruction.");
            }
            finally
            {
                pose.Changed -= changed;
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }

    }
}
