// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Core.Implementation
{
    using Services;
    using UnityEngine;

    public abstract class TickableGameEntityScript : GameEntityScript
    {
        protected virtual void OnUpdateGameEntity(float deltaTime) {}

        protected virtual void OnLateUpdateGameEntity(float deltaTime) {}

        protected virtual void OnFixedUpdateGameEntity(float fixedDeltaTime) {}

        private void Update()
        {
            if (!GameTimeProvider.Instance.IsPaused)
                OnUpdateGameEntity(Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (!GameTimeProvider.Instance.IsPaused)
                OnLateUpdateGameEntity(Time.deltaTime);
        }

        private void FixedUpdate()
        {
            if (!GameTimeProvider.Instance.IsPaused)
                OnFixedUpdateGameEntity(Time.fixedDeltaTime);
        }
    }
}
