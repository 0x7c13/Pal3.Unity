// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Actor;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using State;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
#if PAL3
        // Horses, dogs, cats and cattle play a sound without a conversation.
        internal static bool KeepsFacing(string model) => model is "280" or "281" or "282" or "294";

        // The daytime Anning ox's mesh center is forward of its body. Cover
        // the rump while keeping the original front edge near local Z = 2.1.
        internal (float CenterZ, float Radius)? ActorCollider(in ScnNpcInfo actor) =>
            _scene.Is("q07", "q07") && actor.Id == 29 && actor.Name == "294" ? (0.15f, 1.95f) : null;

        internal static void PrepareActorAction(ActorBase actor, ActorActionType actorActionType, string actionName)
        {
            // A save can restore red Long Kui after leader binding. Model 106 lacks
            // c04 and c07. Use the normal player form only when that action is needed.
            if (actorActionType is ActorActionType.Jump or ActorActionType.Skill &&
                actor.Id == (int)PlayerActorId.LongKui && actor.Name == ActorConstants.LongKuiRedModeActorName &&
                !actor.HasAction(actionName) && ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId() == actor.Id)
            {
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(0));
            }
        }

        // Q10's spear guard includes the upright weapon in his mesh bounds.
        internal static float? InteractionHeight(string model, ActorType type) =>
            model == "285" && type == ActorType.StoryNpc ? 2f : null;

        // Role::ShowAct hides the separate actor while a skill supplies its mesh.
        internal static PlayerActorId? EmbeddedCompanion(string model, ActorActionType? action) =>
            model == "104" && action == ActorActionType.Skill ? PlayerActorId.HuaYing : null;

        // Q12 script 1502 places the companions before the cave and world
        // map arrival animations run. Script 1003 assumes they are still there.
        private bool IsGuchengAltarCompanion(GameScene scene, int actorId) =>
            actorId is (int)PlayerActorId.LongKui or (int)PlayerActorId.ZiXuan &&
            _scene.Is("q12", "q12") && scene.GetActor(actorId) is { IsActive: true } &&
            StoryStage == 110600;

        // Q16 entry script 1501 places each companion independently. Their
        // event scripts distinguish these poses from a normal party arrival.
        internal bool IsAnxiEventCompanion(GameScene scene, int actorId)
        {
            if (!_scene.Is("q16", "q16") || scene.GetActor(actorId) is not { IsActive: true } actor)
                return false;

            return ((PlayerActorId)actorId, actor.GetScriptId()) is
                (PlayerActorId.XueJian, 1267) or (PlayerActorId.LongKui, 1001) or (PlayerActorId.ZiXuan, 1265);
        }

        // Q06 entry script 1501 places Long Kui at the well and assigns
        // dialogue 1253 only while the side quest needs her in the scene.
        private bool IsLongKuiAtDeyangWell(GameScene scene, int actorId) =>
            actorId == (int)PlayerActorId.LongKui && _scene.Is("q06", "q06") &&
            scene.GetActor(actorId) is { IsActive: true } actor && actor.GetScriptId() == 1253;

        internal bool KeepCompanionPose(GameScene scene, int id, SavedSceneActor saved = null) =>
            IsGuchengAltarCompanion(scene, id) ||
            (saved == null || saved.Script == 1253) && IsLongKuiAtDeyangWell(scene, id) ||
            IsAnxiEventCompanion(scene, id) && (saved == null || saved.Script == scene.GetActor(id).GetScriptId());

        internal bool UseStarForestView => _scene.Is("m26", "1");

        internal float? CameraDistance => UseStarForestView ? 1144f.ToUnityDistance() : null;

        internal int? StarIndex(string name) =>
            _scene.IsCity("m26") && int.TryParse(name, out int star) && star is >= 415 and <= 424 ? star - 415 : null;
#elif PAL3A
        // M19 script 2002 replaces Xing Xuan with NPC 23. Keep its script and animation.
        internal PlayerActorId? AppearanceSource(in ScnNpcInfo info) =>
            info.Id == 23 && _scene.Is("m19", "4") && info.Name == ActorConstants.MainActorNameMap[PlayerActorId.XingXuan]
                ? PlayerActorId.XingXuan : null;

        // Entry 1003 places the party beneath the shell facing the rear wall.
        internal (float Yaw, int Option)? EntryCamera(ScnSceneInfo? previous) =>
            previous?.Is("m07", "2") == true && _scene.Is("m07", "3") ? (180f, 0) : null;

        // PAL3A Q02/2029 keeps the aura active as Nangong falls. Only the prone
        // pose in Changji's room needs its head tag instead of the standing height.
        internal Vector3? TransformAuraPosition(VertexAnimationActorActionController action)
        {
            if (_scene.Is("q02", "qn07") && action.GetCurrentAction() == "z13" &&
                action.SampledModel.GetTagPosition("tag_headpos") is { } head)
                return action.transform.TransformPoint(head);

            return null;
        }

        internal float? ActorEffectScale(int effect, int actor) =>
            effect == 322 && actor == 15 && _scene.Is("m14", "4") ? .4f : null;

        internal bool DeferActorActivation(GameScene scene, int actorId, bool active, ref bool pending)
        {
            // M14/1006 stages the human behind a shell before the snake
            // reaches it. Wide screens expose both forms during the dialogue.
            if (_scene.Is("m14", "4"))
            {
                const int snakeId = 15;
                const int wenHui = (int)PlayerActorId.WenHui;
                if (actorId == wenHui)
                {
                    pending = active && scene.GetActor(snakeId) is { IsActive: true, Name: "520" } &&
                        scene.GetActorGameEntity(actorId).GetComponent<ActorMovementController>().GetTilePosition() == new Vector2Int(86, 23);
                    if (pending)
                        return true;
                }
                else if (actorId == snakeId && !active && pending)
                {
                    pending = false;
                    scene.GetActorGameEntity(wenHui).GetComponent<ActorController>().IsActive = true;
                }
            }
            return false;
        }
#endif
    }
}
