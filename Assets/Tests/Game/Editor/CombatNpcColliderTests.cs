// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Reflection;
    using System.Runtime.Serialization;
    using Actor;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class CombatNpcColliderTests
    {
        private static readonly FieldInfo InfoBackingField =
            typeof(GameActor).GetField("<Info>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo NameBackingField =
            typeof(ActorBase).GetField("<Name>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        [Test]
        public void CombatNpcColliderCenterZerosHorizontalMeshOffsetWhilePreservingHeightCenter()
        {
            GameActor fox = CreateActor(ActorType.CombatNpc, "343");
            Bounds foxWalkBounds = new(new Vector3(0.01f, 1.17f, -2.35f), new Vector3(1.30f, 2.41f, 7.06f));

            Vector3 resolved = ActorActionController.ResolveColliderCenter(foxWalkBounds, fox);

            Assert.That(resolved.x, Is.Zero);
            Assert.That(resolved.y, Is.EqualTo(1.17f).Within(0.0001f));
            Assert.That(resolved.z, Is.Zero);
        }

        [Test]
        public void NonCombatActorsRetainMeshBoundsCenter()
        {
            GameActor storyNpc = CreateActor(ActorType.StoryNpc, "217");
            GameActor mainActor = CreateActor(ActorType.MainActor, "101");
            Bounds asymmetricBounds = new(new Vector3(0.35f, 1.80f, -1.25f), new Vector3(1.50f, 3.60f, 2.50f));

            Assert.That(ActorActionController.ResolveColliderCenter(asymmetricBounds, storyNpc),
                Is.EqualTo(asymmetricBounds.center));
            Assert.That(ActorActionController.ResolveColliderCenter(asymmetricBounds, mainActor),
                Is.EqualTo(asymmetricBounds.center));
        }

        private static GameActor CreateActor(ActorType actorType, string modelName)
        {
            var actor = (GameActor)FormatterServices.GetUninitializedObject(typeof(GameActor));
            InfoBackingField.SetValue(actor, new ScnNpcInfo
            {
                Id = 25,
                Type = actorType,
                Name = modelName,
            });
            NameBackingField.SetValue(actor, modelName);
            return actor;
        }
    }
}
