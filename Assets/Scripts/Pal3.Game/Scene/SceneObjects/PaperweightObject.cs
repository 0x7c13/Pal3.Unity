// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using State;

    [ScnSceneObject(SceneObjectType.Paperweight)]
    public sealed class PaperweightObject : SceneObject
    {
        private bool _nativeSelectedRole;
        private int _nativeGeneration;

        internal bool NativePaperweightSelectedRole => _nativeSelectedRole;

        public PaperweightObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        internal void RestoreNativePaperweightState(SceneObjectStateOverride state)
        {
            if (state?.IsActivated is { } active)
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.InitActive = active ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo;
            }
            // Active is checkpoint state. The selected group-role bit is not.
            // ScriptActivated is left exactly as the record copy supplied it.
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext context)
        {
            // Direct player touch0/1 never admits native48.
            yield break;
        }

        internal static bool AdmitsNativePaperweight(byte times, byte touch, bool selectedRole) =>
            times != 0 && touch == 2 && selectedRole;

        internal static bool SelectNativePaperweightRole(byte group, bool previous, bool primary) =>
            group is > 0 and < byte.MaxValue ? primary : previous;

        internal static bool MatchesNativePaperweightJoin(ScnObjectInfo candidate, ScnObjectInfo selected) =>
            candidate.Type == SceneObjectType.Paperweight &&
            candidate.LinkedObjectGroupId == selected.LinkedObjectGroupId &&
            candidate.LinkedObjectId == selected.LinkedObjectId;

        internal void EnqueueNativePaperweightInteraction(InteractionContext context)
        {
            var scene = context.CurrentScene;
            if (ObjectInfo.Times == 0 || scene == null || !scene.ContainsNativeAllocation(this) ||
                !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), scene))
                return;
            byte group = ObjectInfo.LinkedObjectGroupId;
            _nativeSelectedRole = SelectNativePaperweightRole(group, _nativeSelectedRole, primary: true);
            // Group0/FF leaves the existing native role bit intact; fresh is0.
            if (AdmitsNativePaperweight(ObjectInfo.Times, 2, _nativeSelectedRole))
            {
                int generation = _nativeGeneration;
                scene.SetNativePaperweightActivation(this);
                bool allActive = true;
                foreach (SceneObject item in scene.GetSceneObjects())
                {
                    if (MatchesNativePaperweightJoin(item.ObjectInfo, ObjectInfo) && item.ObjectInfo.InitActive == 0)
                    {
                        allActive = false;
                        break;
                    }
                }
                if (allActive)
                    scene.StartNativeObjectAction(ForwardNativeLink(context, generation));
            }
            if (group is > 0 and < byte.MaxValue)
            {
                // Native wrapper visits group peers in allocation order, skips
                // equal IDs, and clears selected role before their48 body.
                foreach (SceneObject item in scene.GetSceneObjects())
                    if (item is PaperweightObject peer && item.ObjectInfo.Id != ObjectInfo.Id &&
                        item.ObjectInfo.LinkedObjectGroupId == group)
                        peer._nativeSelectedRole = SelectNativePaperweightRole(group, peer._nativeSelectedRole, primary: false);
            }
        }

        private IEnumerator ForwardNativeLink(InteractionContext context, int generation)
        {
            if (generation != _nativeGeneration || !context.CurrentScene.ContainsNativeAllocation(this) ||
                !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), context.CurrentScene))
                yield break;
            yield return ActivateOrInteractWithObjectIfAnyAsync(context, ObjectInfo.LinkedObjectId);
        }

        public override void Deactivate()
        {
            _nativeGeneration++;
            base.Deactivate();
        }
    }
}
#endif
