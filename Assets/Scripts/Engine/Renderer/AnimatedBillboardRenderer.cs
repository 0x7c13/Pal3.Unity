// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Renderer
{
    using System.Collections;
    using System.Threading;
    using Core.Abstraction;
    using Core.Implementation;
    using Coroutine;
    using Extensions;
    using UnityEngine;

    public class AnimatedBillboardRenderer : GameEntityScript
    {
        private ISprite[] _sprites;
        private float _frameSeconds;
        private bool _followCameraPitch;
        private Material _material;

        private StaticBillboardRenderer _billboardRenderer;
        private SpriteRenderer _spriteRenderer;
        private CancellationTokenSource _animationCts;

        protected override void OnEnableGameEntity()
        {
            _spriteRenderer = GameEntity.AddComponent<SpriteRenderer>();
            _billboardRenderer = GameEntity.AddComponent<StaticBillboardRenderer>();
            ApplySettings();
        }

        private void ApplySettings()
        {
            if (_billboardRenderer != null)
                _billboardRenderer.FollowCameraPitch = _followCameraPitch;
            if (_spriteRenderer != null && _material != null)
                _spriteRenderer.material = _material;
        }

        protected override void OnDisableGameEntity()
        {
            StopAnimation();

            _spriteRenderer.Destroy();
            _spriteRenderer = null;

            _billboardRenderer.Destroy();
            _billboardRenderer = null;
        }

        public void Init(ISprite[] sprites,
            float fps,
            IMaterial material = default,
            bool followCameraPitch = false)
        {
            _sprites = sprites;
            _followCameraPitch = followCameraPitch;
            _material = material?.NativeObject as Material;
            ApplySettings();

            _frameSeconds = 1f / fps;
        }

        public void StartAnimation(int loopCount = -1)
        {
            if (isActiveAndEnabled)
                StartCoroutine(PlayAnimationAsync(loopCount));
        }

        public IEnumerator PlayAnimationAsync(int loopCount)
        {
            if (_sprites is not { Length: > 0 } || !isActiveAndEnabled)
                yield break;

            StopAnimation();
            _animationCts = new CancellationTokenSource();
            CancellationToken cancellationToken = _animationCts.Token;

            _spriteRenderer.enabled = true;

            // A canceled coroutine can still be waiting on its current frame.
            // Reuse one timer per playback, never across restarts.
            object frame = CoroutineYieldInstruction.WaitForGameSeconds(_frameSeconds);
            while (loopCount == -1 || loopCount > 0)
            {
                foreach (ISprite sprite in _sprites)
                {
                    if (cancellationToken.IsCancellationRequested)
                        yield break;
                    _spriteRenderer.sprite = sprite.NativeObject as Sprite;
                    yield return frame;
                }
                if (loopCount > 0)
                    loopCount--;
            }
        }

        public void StopAnimation()
        {
            if (_animationCts == null)
                return;
            _animationCts.Cancel();
            _animationCts.Dispose();
            _animationCts = null;
            _spriteRenderer.enabled = false;
        }
    }
}
