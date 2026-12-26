// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using Scene.Details;
    using UnityEngine;

    // Offscreen scenery owns its water and has no active GameScene, actors or sailing state.
    internal sealed class WaterPreviewScene
    {
        internal readonly Transform Root;
        internal readonly Transform StaticModelRoot;
        internal readonly SceneDetailLayer Details;
        internal readonly WaterSceneStyle Style;
        private readonly MaterialPropertyBlock _properties = new();

        internal WaterPreviewScene(Transform root, Transform staticModelRoot, SceneDetailLayer details, WaterSceneStyle style)
        {
            Root = root;
            StaticModelRoot = staticModelRoot;
            Details = details;
            Style = style;
        }

        internal void BindMirror(WaterReflectionRenderer mirror, MeshRenderer surface)
        {
            surface.GetPropertyBlock(_properties);
            mirror.BindMirror(_properties);
            surface.SetPropertyBlock(_properties);
        }
    }
}
