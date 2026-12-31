// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Core.DataReader.Scn;

    // A scene-local, immutable key. Each domain composes independently and
    // reads current object and script state at the point of use.
    internal readonly partial struct ScenePatch
    {
        private readonly ScnSceneInfo _scene;

        private ScenePatch(ScnSceneInfo scene)
        {
            _scene = scene;
        }

        internal static ScenePatch For(ScnSceneInfo scene) => new(scene);
    }
}
