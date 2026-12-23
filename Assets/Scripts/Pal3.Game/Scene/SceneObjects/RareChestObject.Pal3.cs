// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Team;
    using State;

    public sealed partial class RareChestObject
    {
        private bool _pal3Opening;

        private Color _pal3Tint;

        internal bool Pal3ChestCompleted
        {
            get; private set;
        }

        internal void RestorePal3Chest(SceneObjectStateOverride state)
        {
            Pal3ChestCompleted = state?.RareChestCompleted == true || state?.RareChestFailures == 3;
            if (state?.RareChestFailures == 3)
                ModelFileVirtualPath = BrokenPal3ChestPath();
        }

        // Native SceneObj::OnLoad replaces wz02_N.cvd with wz20_N.cvd on
        // the third failure. Keep the authored name for later scene rebuilds.
        private string BrokenPal3ChestPath() =>
            FileConstants.GetGameObjectModelFileVirtualPath($"wz20_{ObjectInfo.Name[^5]}.cvd");

        private void HoldFinalPal3ChestFrame()
        {
            var model = GetCvdModelRenderer();
            if (model != null)
                model.SetCurrentTime(model.GetDefaultAnimationDuration());
        }

        private void CompletePal3Chest(GameScene scene, SceneStateManager states, int failures)
        {
            // Commit before awarding items. A completed chest is visible but
            // no longer owns navigation cells, blocks the player or accepts input.
            Pal3ChestCompleted = true;
            states.CompleteRareChest(SceneInfo, ObjectInfo.Id, failures);
            if (_meshCollider != null)
            {
                _meshCollider.DisableNativeCollision();
                _meshCollider.Destroy();
                _meshCollider = null;
            }
            if (failures == 3)
            {
                var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
                ModelFileVirtualPath = BrokenPal3ChestPath();
                var textureProvider = resources.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(ModelFileVirtualPath, CpkConstants.DirectorySeparatorChar));
                var file = resources.GetGameResourceFile<CvdFile>(ModelFileVirtualPath);
                var model = GetCvdModelRenderer();
                // Unity destroys the old meshes at frame end. Detach them after
                // unregistering so even a full scene scan cannot pick them up again.
                scene.NotifyWaterPropChanged(model.MeshRoot, false);
                model.MeshRoot?.SetParent(null, worldPositionStays: false);
                model.Init(file, textureProvider, resources.GetMaterialManager(), _pal3Tint);
                scene.NotifyWaterPropChanged(model.MeshRoot, true);
            }
            HoldFinalPal3ChestFrame();
            NotifyNativeMapChanged();
        }

        private static readonly int[,] OpeningChance =
        {
            { 50, 50, 50, 80, 30 },
            { 50, 50, 30, 50, 80 },
            { 80, 30, 50, 50, 50 },
            { 30, 50, 80, 50, 50 },
            { 50, 80, 50, 30, 50 },
        };

        internal static bool CanOpen(int element, int actor, int roll) =>
            element is >= 0 and < 5 && actor is >= 0 and < 5 && roll <= OpeningChance[element, actor];

        internal static int ExperienceForFailures(int failures) => failures switch
        {
            0 => 55,
            1 => 33,
            2 => 11,
            _ => 0
        };

        private int GetPal3FailureCount(SceneStateManager states) =>
            states.TryGetSceneObjectStateOverride(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, out var state)
                ? Math.Clamp(state.RareChestFailures ?? 0, 0, 3) : 0;

        private IEnumerator InteractPal3RareChestAsync(InteractionContext context)
        {
            if (_pal3Opening || Pal3ChestCompleted || !IsActivated || context.CurrentScene == null ||
                !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), context.CurrentScene))
                yield break;
            bool IsCurrent() => IsActivated &&
                ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), context.CurrentScene) &&
                ReferenceEquals(context.CurrentScene.GetSceneObject(ObjectInfo.Id), this);
            _pal3Opening = true;
            try
            {
                var states = ServiceLocator.Instance.Get<SceneStateManager>();
                int failures = GetPal3FailureCount(states);
                if (failures >= 3)
                    yield break;
                int actor = ServiceLocator.Instance.Get<GamePlay.PlayerActorManager>().GetPlayerActorId();
                if (actor is < 0 or >= 5)
                    yield break;
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                yield return context.PlayerActorGameEntity.GetComponent<Game.Actor.Controllers.ActorActionController>()
                    .PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.Check]);
                if (!IsCurrent())
                    yield break;
                bool opened = CanOpen((int)ObjectInfo.ElementType, actor, NativeType17Random.Next() % 100);
                if (!opened)
                {
                    failures++;
                    states.SetRareChestFailures(SceneInfo, ObjectInfo.Id, failures);
                    PlaySfx("wa004");
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(failures < 3 ? "宝箱未能打开。" : "宝箱损坏了。"));
                    if (failures < 3)
                        yield break;
                    if (actor != 0)
                        Pal3.Instance.Execute(new FavorAddCommand(actor, -2));
                    CompletePal3Chest(context.CurrentScene, states, failures);
                    yield break;
                }
                PlaySfx("wg011");
                if (ModelType == SceneObjectModelType.CvdModel)
                    yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                if (!IsCurrent())
                    yield break;
                CompletePal3Chest(context.CurrentScene, states, failures);
                for (int index = 0; index < 6; index++)
                    if (ObjectInfo.Parameters[index] != 0)
                        Pal3.Instance.Execute(new InventoryAddItemCommand(ObjectInfo.Parameters[index], 1));
                int experience = ExperienceForFailures(failures);
                ServiceLocator.Instance.Get<PlayerProgressManager>().AwardPal3RareChestExperience(actor, experience);
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"获得经验 {experience}"));
            }
            finally
            {
                _pal3Opening = false;
            }
        }
    }
}
#endif
