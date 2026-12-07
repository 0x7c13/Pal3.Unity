// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Core.DataReader.Scn;

    // Native scenes allocate one common SceneObj for every SCN row, including
    // types without a dedicated modern controller. Retain the real live Info
    // and generic display/movement/script state rather than dropping the row.
    // This does not implement those types' specialized interactions or bodies.
    internal sealed class NativeGenericSceneObject : SceneObject
    {
        internal NativeGenericSceneObject(ScnObjectInfo info, ScnSceneInfo scene)
            : base(info, scene)
        {
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext context)
        {
            yield break;
        }
    }
}
