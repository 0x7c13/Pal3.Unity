// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Core.Command.SceCommands;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MapPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator Compass91RingStaysCenteredOnActualProbeAtEveryHeading()
        {
            yield return BootAndEnter();
#if PAL3
            SceneStorageLoad("m09", "1");
#elif PAL3A
            SceneStorageLoad("m12", "1");
#endif
            var map = Get<MinimapManager>();
            var hud = Get<UI.TouchControlUIManager>().Hud;
            var dial = (UnityEngine.UIElements.VisualElement)Field(hud, "_dial");
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            cameraManager.Execute(new CameraPushStateCommand());
            try
            {
                foreach (float yaw in new[] { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f })
                {
                    cameraManager.Execute(new CameraSetYawCommand(yaw * Mathf.Deg2Rad));
                    map.LateUpdate(0f);
                    yield return null;
                    Vector2 painted = dial.worldBound.center * hud.Unit;
                    painted.y = Screen.height - painted.y;
                    Assert.That(Vector2.Distance(painted, hud.CompassCenter), Is.LessThan(2f), $"Heading {yaw}");
                }
            }
            finally
            {
                cameraManager.Execute(new CameraPopStateCommand());
                map.LateUpdate(0f);
            }
        }
    }
}
