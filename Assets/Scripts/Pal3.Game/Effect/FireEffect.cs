// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Pol;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Rendering.Material;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class FireEffect : GameEntityScript, IEffect
    {
        public IGameEntity EffectGameEntity { get; private set; }

        public FireEffectType FireEffectType { get; private set; }

        private NativeWorldFireRenderer _renderer;
        private PolyModelRenderer _sceneObjectRenderer;

        protected override void OnDisableGameEntity() => Dispose();

        public void Init(GameResourceProvider resourceProvider, uint effectParameter)
        {
            // Replacing this Unity effect creates a new owner generation. This
            // does not claim arbitrary native Clear/Init preserves no clock debt.
            Dispose();
            NativeWorldFireProfile profile = NativeWorldFireProfile.From(effectParameter);
            FireEffectType = (FireEffectType)effectParameter;
            try
            {
                if (!string.IsNullOrEmpty(profile.ModelPath))
                {
                    PolFile model = resourceProvider.GetGameResourceFile<PolFile>(profile.ModelPath);
                    ITextureResourceProvider textures = resourceProvider.CreateTextureResourceProvider(
                        CoreUtility.GetDirectoryName(profile.ModelPath, CpkConstants.DirectorySeparatorChar));
                    IMaterialManager materials = resourceProvider.GetMaterialManager();
                    _sceneObjectRenderer = GameEntity.AddComponent<PolyModelRenderer>();
                    _sceneObjectRenderer.Render(model, textures, materials, isStaticObject: false);
                }
                EffectGameEntity = GameEntityFactory.Create(
                    $"Effect_{GraphicsEffectType.Fire}_{FireEffectType}", GameEntity, worldPositionStays: false);
                EffectGameEntity.Transform.LocalPosition = profile.Anchor.ToUnityPosition();
                EffectGameEntity.Transform.LocalScale = Vector3.one;
                _renderer = EffectGameEntity.AddComponent<NativeWorldFireRenderer>();
                _renderer.Init(resourceProvider, profile);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try
            {
                if (_renderer != null)
                {
                    _renderer.Dispose();
                    _renderer.Destroy();
                    _renderer = null;
                }
            }
            finally
            {
                try
                {
                    if (_sceneObjectRenderer != null)
                    {
                        _sceneObjectRenderer.Dispose();
                        _sceneObjectRenderer.Destroy();
                        _sceneObjectRenderer = null;
                    }
                }
                finally
                {
                    if (EffectGameEntity != null)
                    {
                        EffectGameEntity.Destroy();
                        EffectGameEntity = null;
                    }
                }
            }
        }
    }
}
