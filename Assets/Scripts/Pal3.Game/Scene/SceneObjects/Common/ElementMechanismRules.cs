// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System;
    using System.Collections;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Services;
    using GameSystems.Team;
    using UnityEngine;

    internal static class ElementMechanismRules
    {
        private static readonly int[,] Grades =
        {
            { 2, 0, 1, 1, 1 }, { 0, 1, 1, 1, 2 }, { 1, 1, 2, 1, 0 },
            { 1, 1, 0, 2, 1 }, { 1, 2, 1, 0, 1 },
        };

        private static readonly int[] Success = { 80, 50, 20 }, WenHuiSuccess = { 100, 70, 40 };
        private static readonly int[] Experience = { 10, 5, 0 }, WenHuiExperience = { 10, 5, 3 };
        private static readonly int[] Failure = { 5, 10, 20 }, WenHuiFailure = { 2, 5, 10 };

        // PAL3A queues a point lock only for specific source/target pairs
        // (type 2 at 0x42581B and type 27 at 0x429030). The target can still
        // run its own camera action, e.g. the ordinary lifts in M11/4.
        internal static bool ShowsLinkedObject(SceneObject source, SceneObject target)
        {
            var scene = source.SceneInfo;
            if (source is ElementSwitchObject)
            {
                if (source.ObjectInfo.GetParameterValue(1) != 0)
                    return false;
                return target.ObjectInfo.Type switch
                {
                    SceneObjectType.Climbable => scene.Is("m01", "2"),
                    SceneObjectType.Door => scene.Is("m04", "1") || scene.Is("m18", "2"),
                    SceneObjectType.LiftingPlatform => scene.Is("m05", "4") || scene.Is("m19", "4"),
                    SceneObjectType.General => scene.Is("m18", "2"),
                    _ => false,
                };
            }

            return target.ObjectInfo.Type switch
            {
                SceneObjectType.Door => scene.Is("m02", "1") || scene.Is("m06", "1") ||
                    scene.Is("m11", "7") || scene.Is("m13", "5") || scene.Is("m18", "4") ||
                    scene.Is("m19", "2") || scene.Is("m20", "1"),
                SceneObjectType.RoadElevatorOrBlocker => scene.Is("m05", "3") || scene.Is("m21", "1"),
                SceneObjectType.RetractableBlocker => scene.Is("m10", "2"),
                SceneObjectType.MovableCarrier => scene.Is("m11", "5"),
                SceneObjectType.LiftingPlatform => scene.Is("m11", "6") || scene.Is("m14", "3"),
                SceneObjectType.MushroomBridge => scene.Is("m15", "1"),
                SceneObjectType.SectorBridge => scene.Is("m15", "2"),
                _ => false,
            };
        }

        internal static (int Success, int Experience, int Failure) Rates(int actor, ObjectElementType element)
        {
            if (actor is < 0 or > 4 || (int)element is < 0 or > 4)
                throw new ArgumentOutOfRangeException();
            int grade = Grades[(int)element, actor];
            return actor == 1 ? (WenHuiSuccess[grade], WenHuiExperience[grade], WenHuiFailure[grade]) :
                (Success[grade], Experience[grade], Failure[grade]);
        }

        internal static bool Passes(int percent, int roll) => percent >= 100 || percent > 0 &&
            roll < (int)Math.Round(percent * 10.24f, MidpointRounding.ToEven);

        internal static int ExperienceGain(int levelInterval, int percent) =>
            (int)Math.Round((float)(unchecked(levelInterval * percent) * .01d), MidpointRounding.ToEven);

        internal static int RemainingHp(int current, int maximum, int percent) =>
            Math.Max(1, (int)Math.Truncate(current - (double)maximum * (percent * .01f)));

        internal static IEnumerator AttemptAsync(SceneObject owner, InteractionContext ctx, Action accepted,
            Action<(int Actor, int Percent)?> finished,
            Func<bool> canRoll = null)
        {
            int actor = ctx.PlayerActorGameEntity.GetComponent<ActorController>().GetActor().Id;
            if (actor is < 0 or > 4 || (int)owner.ObjectInfo.ElementType is < 0 or > 4)
            {
                finished(null);
                yield break;
            }
            // Both PAL3A mechanisms count a valid attempt before rolling for
            // success. Rejected requests above must leave the archive untouched.
            var entity = owner.GetGameEntity();
            accepted();
            var action = ctx.PlayerActorGameEntity.GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(actor));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(owner.ObjectInfo.Id));
            yield return action.PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.Check]);
            // The approach can outlive its room. Never apply its XP or HP
            // roll to the party that has just been restored from another slot.
            if (!owner.IsActivated || !ReferenceEquals(entity, owner.GetGameEntity()) || canRoll?.Invoke() == false)
                yield break;
            if (owner.ObjectInfo.CanOnlyBeTriggeredOnce == 0)
            {
                finished((actor, 0));
                yield break;
            }
            var rates = Rates(actor, owner.ObjectInfo.ElementType);
            var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
            if (Passes(rates.Success, UnityEngine.Random.Range(0, 1024)))
            {
                // A successful roll may precede a cancellable animation.
                // Award XP only when the caller spends the matching use.
                finished((actor, rates.Experience));
            }
            else
            {
                var (hp, maximum) = progress.GetHp(actor);
                int remaining = RemainingHp(hp, maximum, rates.Failure);
                progress.Execute(new ActorSetAttributeValueCommand(actor, 0, remaining));
                int lost = Math.Max(0, hp - remaining);
                if (lost > 0)
                    Pal3.Instance.PlayFieldHurtVoice(actor);
                Pal3.Instance.ShowFieldDamage(ctx.PlayerActorGameEntity, lost);
                yield return action.PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.BeAttack]);
                if (!owner.IsActivated || !ReferenceEquals(entity, owner.GetGameEntity()))
                    yield break;
                Pal3.Instance.Execute(new UIDisplayNoteCommand($"机关未能开启，{progress.GetName(actor)}损失 {lost} 精。可以再次尝试。"));
                finished(null);
            }
        }

        internal static void HideSpentEffect(GameScene scene, SceneObject owner)
        {
            // M05/1 lights and M06/2 switches hide a type 25 effect as part
            // of the use. Command 85 would also set the unrelated script flag.
            var info = owner.ObjectInfo;
            if (info.Times == 0 && info.EffectModelType != 0 &&
                scene.GetSceneObject((int)info.EffectModelType) is { } effect)
                scene.SetNativeMechanismActivation(effect, false);
        }

        internal static void CommitSpecialUse(SceneObject owner, (int Actor, int Percent) reward)
        {
            var updatedInfo = owner.ObjectInfo;
            updatedInfo.Times = 0;
            owner.ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectTimesCountCommand(owner.SceneInfo.CityName, owner.SceneInfo.SceneName, owner.ObjectInfo.Id, 0));
            var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
            int gained = progress.AwardMechanismExperience(reward.Actor, reward.Percent);
            if (gained > 0)
                Pal3.Instance.Execute(new UIDisplayNoteCommand($"{progress.GetName(reward.Actor)}获得 {gained} 经验。"));
        }
    }
}
#endif
