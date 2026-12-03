// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.ResourceBrowser
{
    using System;
    using Core.DataReader.Pol;
    using Engine.Core.Implementation;
    using Game.Rendering.Renderer;
    using UnityEngine;
    using Object = UnityEngine.Object;

    public sealed partial class ResourceModelPreview
    {
        internal PolyModelRenderer AddEncampFlag(GameObject target, string path, PolFile model)
        {
            if (target == null || !target.transform.IsChildOf(Root.transform))
                throw new ArgumentException("The flag must belong to this preview.", nameof(target));
            var renderer = target.AddComponent<PolyModelRenderer>();
            try
            {
                // These static POLs have authored diffuse vertex colors. The
                // shared Game mode omits those colors without a native light owner.
                renderer.Render(model, new ModelTextures(this, DirectoryOf(path)), _materials,
                    isStaticObject: false, textureFactory: new UnityTextureFactory(),
                    animateWater: false, modelMode: PolModelMode.Authored);
                _renderers.Add(renderer);
                return renderer;
            }
            catch
            {
                renderer.Dispose();
                Object.DestroyImmediate(renderer);
                throw;
            }
        }
    }
}
#endif
