// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Scene.Details;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Core.Abstraction;
    using Rendering.Material;
    using Rendering.Renderer;

    // The resource provider owns both the material manager and the city texture cache.
    // Keep at most one street model, never its GameScene, actors, scripts or animated CVD.
    internal sealed class RoomTransitionCache
    {
        private readonly GameMaterialManager _materials;
        private readonly bool _retainModel;
        private bool _underMemoryPressure;
        private ScnSceneInfo _outdoor;
        private PolFile _source;
        private PolyModelRenderer _model;
        private bool _opaqueWater;
        private StreetDetails _details;

        internal sealed class StreetDetails
        {
            internal SceneDetailLayer Layer;
            internal List<string> Revisions;
            internal string SceneDigest;
            internal NavFile Navigation;
            internal UnityEngine.Camera Camera;
            internal bool Night;
        }

        internal bool HasRetainedStreet => _model != null;

        internal bool CanOverlapLoads => _retainModel && !_underMemoryPressure;

        internal bool Retains(PolyModelRenderer model) => _model != null && _model == model;

        internal void KeepDetails(StreetDetails details)
        {
            details.Layer.transform.SetParent(_model.transform, false);
            _details = details;
        }

        internal RoomTransitionCache(IMaterialManager materials, bool retainModel)
        {
            _materials = materials as GameMaterialManager;
            _retainModel = retainModel && materials.UsesToonRendering && materials.NativeLighting == null;
        }

        internal void BeginUnload(ScnSceneInfo current, ScnSceneInfo next, PolFile source,
            PolyModelRenderer model, bool opaqueWater)
        {
            if (_underMemoryPressure || !current.IsCity(next.CityName) || next.SceneType == SceneType.Maze)
            {
                Clear();
                return;
            }

            if (current.SceneType == SceneType.InDoor)
            {
                if (next.SceneType != SceneType.InDoor && !_outdoor.Is(next.CityName, next.SceneName))
                    Clear();
                return;
            }

            Clear();
            if (current.SceneType != SceneType.OutDoor || next.SceneType != SceneType.InDoor)
                return;

            _outdoor = current;
            if (!_retainModel || model == null || !model.isActiveAndEnabled)
            {
                _materials?.BeginOutdoorUnload();
                return;
            }

            _source = source;
            _opaqueWater = opaqueWater;
            _model = model;
            model.SuspendSceneModel();
        }

        internal void EndUnload() => _materials?.EndOutdoorUnload();

        internal PolyModelRenderer TakeModel(ScnSceneInfo scene, PolFile source, bool opaqueWater, IGameEntity parent,
            out StreetDetails details)
        {
            details = null;
            if (scene.SceneType != SceneType.OutDoor || _model == null)
                return null;

            if (!_outdoor.Is(scene.CityName, scene.SceneName) || !ReferenceEquals(_source, source) ||
                _opaqueWater != opaqueWater)
            {
                Clear();
                return null;
            }

            _model.ResumeSceneModel(parent);
            details = _details;
            _details = null;
            PolyModelRenderer result = _model;
            _model = null;
            _source = null;
            return result;
        }

        internal void OnLowMemory()
        {
            // Avoid immediately re-creating the extra working set after a system warning.
            _underMemoryPressure = true;
            Clear();
            _materials?.ResetScenePools(clear: true);
        }

        internal void Clear()
        {
            _details = null;
            _outdoor = default;
            _source = null;
            _materials?.ResetScenePools();
            if (_model != null)
            {
                _model.Dispose();
                _model.GameEntity.Destroy();
            }
            _model = null;
        }
    }
}
