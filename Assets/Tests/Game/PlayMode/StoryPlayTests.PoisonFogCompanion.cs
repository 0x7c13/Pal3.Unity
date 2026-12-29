// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using GamePlay;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator XueJianActualPoisonFogInteractionHidesDuplicateInRenderedFrames()
        {
            // Run this test in a fresh Unity process per rendering style. The
            // preference is set before BootAndEnter initializes game resources;
            // reloading Game inside an active test can retire shared services.
            const string preference = "ToonRendering";
            bool hadPreference = PlayerPrefs.HasKey(preference);
            int originalPreference = PlayerPrefs.GetInt(preference);
            float originalCaptureDelta = Time.captureDeltaTime;
            string requestedStyle = Environment.GetEnvironmentVariable("PAL3_TEST_COMPANION_RENDERING");
            bool? requestedToon = string.IsNullOrEmpty(requestedStyle) ? null
                : requestedStyle.Equals("Toon", StringComparison.OrdinalIgnoreCase) ? true
                : requestedStyle.Equals("Native", StringComparison.OrdinalIgnoreCase) ? false
                : throw new ArgumentException("PAL3_TEST_COMPANION_RENDERING must be Toon or Native.");
            try
            {
                if (requestedToon.HasValue)
                    PlayerPrefs.SetInt(preference, requestedToon.Value ? 1 : 0);
                yield return BootAndEnter();
                bool toon = Get<GameResourceProvider>().GetMaterialManager().UsesToonRendering;
                if (requestedToon.HasValue)
                    Assert.That(toon, Is.EqualTo(requestedToon.Value), "Use a fresh Unity process so the requested style owns initial resource creation.");
                Time.captureDeltaTime = 1f / 60f;
                var scene = SceneStorageLoad("m16", "1");
                var fog = scene.GetSceneObject(32) as SpecialSwitchObject;
                Assert.That(fog, Is.Not.Null);
                Assert.That(fog.GraphicsEffectType, Is.EqualTo(GraphicsEffectType.PoisonFog));
                Assert.That(fog.ObjectInfo.Parameters[0], Is.EqualTo((int)PlayerActorId.XueJian));
                scene.ActivateSceneObject(32);
                Assert.That(fog.IsActivated, Is.True);
                var xueJian = scene.GetActorGameEntity((int)PlayerActorId.XueJian);
                var companion = scene.GetActorGameEntity((int)PlayerActorId.HuaYing);
                var action = xueJian.GetComponent<VertexAnimationActorActionController>();
                var companionAction = companion.GetComponent<VertexAnimationActorActionController>();
                Pal3.Instance.Execute(new ActorActivateCommand((int)PlayerActorId.XueJian, 1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)PlayerActorId.XueJian));
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(1));

                Vector3 fogPosition = fog.GetGameEntity().Transform.Position;
                var map = scene.GetTilemap();
                var layer = map.GetLayer(0);
                var centerTile = map.GetTilePosition(fogPosition, 0);
                var candidates = from dz in Enumerable.Range(-7, 15)
                                 from dx in Enumerable.Range(-7, 15)
                                 let tile = centerTile + new Vector2Int(dx, dz)
                                 where tile.x >= 0 && tile.y >= 0 && tile.x < layer.Width && tile.y < layer.Height
                                 let position = map.GetWorldPosition(tile, 0)
                                 where layer.Tiles[tile.x + tile.y * layer.Width].IsWalkable()
                                 let distance = Vector3.Distance(position, fogPosition)
                                 where distance > 2.3f && distance < 3.5f && Mathf.Abs(position.y - fogPosition.y) < 1f
                                 orderby Mathf.Abs(distance - 2.8f), tile.y, tile.x
                                 select tile;
                Assert.That(candidates.Any(), Is.True, "Use a real nearby walkable branch tile.");
                Vector2Int spawn = candidates.First();
                Pal3.Instance.Execute(new ActorSetNavLayerCommand((int)PlayerActorId.XueJian, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand((int)PlayerActorId.XueJian, spawn.x, spawn.y));
                xueJian.Transform.LookAt(new Vector3(fogPosition.x, xueJian.Transform.Position.y, fogPosition.z));
                companion.Transform.Position = xueJian.Transform.Position + Vector3.up * 2f;
                Physics.SyncTransforms();

                var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
                var camera = UnityEngine.Camera.main;
                Assert.That(camera, Is.Not.Null);
                float oldAspect = camera.aspect;
                Action releaseView = cameraManager.BeginManualView(40f);
                try
                {
                    camera.aspect = 4f / 3f;
                    Vector3 focus = xueJian.Transform.Position + Vector3.up * 1.6f;
                    Vector3 cameraPosition = focus + new Vector3(6f, 7f, -8f);
                    cameraManager.SetManualView(cameraPosition, Quaternion.LookRotation(focus - cameraPosition), 40f);
                    for (int frame = 0; frame < 6; frame++)
                        yield return null;
                    AssertSkillCompanionAlpha(companionAction, 1f);
                    string label = toon ? "Toon" : "Native";
                    ScreenEffectsPlayTests.CaptureCamera(camera, "feedback98-" + label + "-before");

                    // Production opcode entry runs SpecialSwitch.InteractAsync,
                    // including actor skill, sound, fog dissipation and saving.
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(32));
                    string skill = ActorConstants.ActionToNameMap[ActorActionType.Skill];
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(skill));
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    for (int frame = 0; frame < 10; frame++)
                        yield return null;
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(skill));
                    Color32[] hidden = ScreenEffectsPlayTests.CaptureCamera(camera, "feedback98-" + label + "-during");
                    AssertSkillCompanionAlpha(companionAction, 0f);
                    Assert.That(companion.GetComponent<ActorController>().IsActive, Is.True);
                    Assert.That(companion.GetComponent<HuaYingController>().IsFollowingTarget, Is.True);

                    // Same pose, camera and frame: temporarily show the
                    // independent companion to prove the actual shaders erase
                    // its pixels, rather than trusting a stored alpha field.
                    Material[] materials = companionAction.GetComponentsInChildren<Renderer>()
                        .SelectMany(renderer => renderer.sharedMaterials)
                        .Where(material => material != null && material.HasProperty("_TintColor"))
                        .Distinct().ToArray();
                    Color[] tints = materials.Select(material => material.GetColor("_TintColor")).ToArray();
                    Color32[] duplicate;
                    try
                    {
                        for (int i = 0; i < materials.Length; i++)
                        {
                            Color tint = tints[i];
                            tint.a = 1f;
                            materials[i].SetColor("_TintColor", tint);
                        }
                        duplicate = ScreenEffectsPlayTests.CaptureCamera(camera, "feedback98-" + label + "-negative-duplicate");
                    }
                    finally
                    {
                        for (int i = 0; i < materials.Length; i++)
                            materials[i].SetColor("_TintColor", tints[i]);
                    }
                    int changed = hidden.Zip(duplicate, (a, b) =>
                        Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 30).Count(value => value);
                    Assert.That(changed, Is.GreaterThan(15), "Showing the duplicate must change actual camera pixels.");
                    Debug.Log($"FEEDBACK98_RENDER mode={label} object=32 player={xueJian.Transform.Position} spawn={spawn} camera={cameraPosition} focus={focus} duplicatePixels={changed}");

                    float deadline = Time.realtimeSinceStartup + 20f;
                    while ((fog.IsActivated || action.GetCurrentAction() == skill ||
                            Get<GameStateManager>().GetCurrentState() != GameState.Gameplay) &&
                        Time.realtimeSinceStartup < deadline)
                        yield return null;
                    Assert.That(fog.IsActivated, Is.False, "The real poison fog interaction must complete.");
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(scene.GetActor((int)PlayerActorId.XueJian).GetIdleAction()));
                    AssertSkillCompanionAlpha(companionAction, 1f);
                    Assert.That(companion.GetComponent<HuaYingController>().GetCurrentMode(), Is.EqualTo(1));
                    ScreenEffectsPlayTests.CaptureCamera(camera, "feedback98-" + label + "-after");
                }
                finally
                {
                    camera.aspect = oldAspect;
                    releaseView();
                }
            }
            finally
            {
                Time.captureDeltaTime = originalCaptureDelta;
                if (hadPreference)
                    PlayerPrefs.SetInt(preference, originalPreference);
                else
                    PlayerPrefs.DeleteKey(preference);
            }
        }
    }
}
#endif
