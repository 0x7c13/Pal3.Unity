// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Details;
    using UnityEngine;

    public sealed partial class GameScene
    {
        partial void BuildDetails(ScenePackPlan plan, SnowSurface snow)
        {
            bool restore = DetailLayer != null && DetailLayer.gameObject.activeSelf;
            SceneDetailLayer layer = null;
            try
            {
                // Restore the original meshes before resolving a new set of replacements.
                if (restore)
                    DetailLayer.gameObject.SetActive(false);
                var builder = new SceneDetailBuilder(_sceneModel, ScnFile, NavFile, ScenePolyMesh.PolFile,
                    Tilemap, ScenePlacementSource);
                layer = builder.Build(((GameObject)_mesh.NativeObject).transform, plan, snow,
                    _lightingCamera, _isIndoors, _isNight);
                layer.gameObject.SetActive(!_detailsSuspended);
                ClearDetails();
                DetailLayer = layer;
            }
            catch
            {
                layer?.Retire();
                if (restore)
                    DetailLayer.gameObject.SetActive(true);
                throw;
            }
        }
    }
}
