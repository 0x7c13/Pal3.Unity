// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using GamePlay;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class PointerPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NativeMechanismApproachSceneUnloadDoesNotRestartAnimationOnInactiveActors()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var world = new RareChestWorldScope();
            var chest = RareChestActualFixture(1, out var scene);
            var movement = scene.GetActorGameEntity(1).GetComponent<ActorMovementController>();
            var inactiveAnimationErrors = new List<string>();
            void Observe(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception &&
                    message.Contains("Coroutine couldn't be started"))
                {
                    inactiveAnimationErrors.Add(message);
                }
            }

            RareChestRunFormalCoordinator(chest);
            Assert.That(Field(movement, "_savingPointMovementOwner"), Is.SameAs(chest));
            Application.logMessageReceived += Observe;
            try
            {
                ObjectMovementLoad("m11", "4");
                Assert.That(Field(movement, "_savingPointMovementOwner"), Is.Null);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                Assert.That(inactiveAnimationErrors, Is.Empty,
                    "Disabling the old scene must release approach ownership without starting actor coroutines.");
                AssertQaAudioMuted();
            }
            finally
            {
                Application.logMessageReceived -= Observe;
            }
        }
    }
}
#endif
