// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using Core.DataReader.Cvd;
    using Data;
    using Engine.Extensions;

    public abstract partial class SceneObject
    {
        private bool _nativeAnimationControlled;
        private bool _nativeAnimationPrepared;
        private float _nativeAnimationTime;
        private float _nativeAnimationDuration;
        private float _nativeAnimationScale;

        internal float NativeAnimationTime => _nativeAnimationTime;

        internal bool NativeAnimationIsOver => _nativeAnimationPrepared &&
            _nativeAnimationTime >= _nativeAnimationDuration;

        internal void PrepareNativeAnimation(GameResourceProvider resources)
        {
            if (_nativeAnimationPrepared || ModelType != SceneObjectModelType.CvdModel)
                return;
            _nativeAnimationDuration = resources.GetGameResourceFile<CvdFile>(ModelFileVirtualPath).AnimationDuration;
            _nativeAnimationPrepared = true;
        }

        internal void StartNativeAnimation()
        {
            _nativeAnimationControlled = true;
            _nativeAnimationTime = 0f;
            _nativeAnimationScale = 2f;
            SynchronizeNativeAnimationPose();
        }

        internal void ResetNativeAnimation(bool completedPose)
        {
            _nativeAnimationControlled = true;
            // PAL3A calls Reset(-1). The available same-source gbengine maps
            // that sentinel to 99%; the separate A engine binary is absent.
            _nativeAnimationTime = completedPose ? _nativeAnimationDuration * .99f : 0f;
            _nativeAnimationScale = 0f;
            SynchronizeNativeAnimationPose();
        }

        internal void TickNativeAnimation(float deltaTime)
        {
            if (!IsActivated || !_nativeAnimationControlled || _nativeAnimationScale == 0f)
                return;
            _nativeAnimationTime = System.Math.Min(_nativeAnimationDuration,
                _nativeAnimationTime + deltaTime * _nativeAnimationScale);
            SynchronizeNativeAnimationPose();
        }

        internal void SynchronizeNativeAnimationPose()
        {
            if (!_nativeAnimationControlled || !IsActivated || GetGameEntity().IsNullOrDisposed() ||
                GetCvdModelRenderer() is not { } renderer)
                return;
            renderer.StopCurrentAnimation();
            renderer.SetCurrentTime(_nativeAnimationTime);
        }

        internal void OpenNativeScriptAnimation()
        {
            if (UsesNativeChest)
            {
                OpenNativeChestScriptAnimation();
                return;
            }
            if (ModelType != SceneObjectModelType.CvdModel)
                return;
            StartNativeAnimation();
            ScriptMovementSpecialState = 2;
            PlaySfxIfAny();
        }
    }
}
#endif
