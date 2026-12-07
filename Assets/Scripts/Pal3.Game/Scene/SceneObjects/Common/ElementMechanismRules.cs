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

        internal static IEnumerator AttemptAsync(SceneObject owner, InteractionContext ctx, Action<bool> finished)
        {
            int actor = ctx.PlayerActorGameEntity.GetComponent<ActorController>().GetActor().Id;
            if (actor is < 0 or > 4 || (int)owner.ObjectInfo.ElementType is < 0 or > 4)
            {
                finished(false);
                yield break;
            }
            var action = ctx.PlayerActorGameEntity.GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(actor));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(owner.ObjectInfo.Id));
            yield return action.PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.Check]);
            if (owner.ObjectInfo.CanOnlyBeTriggeredOnce == 0)
            {
                finished(true);
                yield break;
            }
            var rates = Rates(actor, owner.ObjectInfo.ElementType);
            var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
            if (Passes(rates.Success, UnityEngine.Random.Range(0, 1024)))
            {
                int gained = progress.AwardMechanismExperience(actor, rates.Experience);
                if (gained > 0)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"{progress.GetName(actor)}获得 {gained} 经验。"));
                finished(true);
            }
            else
            {
                int hp = progress.GetCurrentAttributes(actor)[0];
                int remaining = RemainingHp(hp, progress.GetMaximumAttributes(actor)[0], rates.Failure);
                progress.Execute(new ActorSetAttributeValueCommand(actor, 0, remaining));
                yield return action.PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.BeAttack]);
                Pal3.Instance.Execute(new UIDisplayNoteCommand($"机关未能开启，{progress.GetName(actor)}损失 {Math.Max(0, hp - remaining)} 精。可以再次尝试。"));
                finished(false);
            }
        }

        internal static void CommitSpecialUse(SceneObject owner)
        {
            var updatedInfo = owner.ObjectInfo;
            updatedInfo.Times = 0;
            owner.ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectTimesCountCommand(owner.SceneInfo.CityName, owner.SceneInfo.SceneName, owner.ObjectInfo.Id, 0));
        }
    }
}
#endif
