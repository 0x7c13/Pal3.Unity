// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Core.Implementation
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    // Shared by every managed wrapper of the same native Transform. Created
    // only for observed transforms and their ancestors; no Update polling.
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    internal sealed class UnityTransformChangeSource : MonoBehaviour
    {
        private static readonly Dictionary<EntityId, UnityTransformChangeSource> Sources = new();
        private Action _changed;
        private Action _parentChanged;
        private EntityId _instanceId;
        private EntityId _parentId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSources() => Sources.Clear();

        internal static void Subscribe(Transform target, EntityId instanceId, Action changed)
        {
            if (target == null || changed == null)
                return;
            if (!Sources.TryGetValue(instanceId, out UnityTransformChangeSource source))
            {
                if (!target.TryGetComponent(out source))
                    source = target.gameObject.AddComponent<UnityTransformChangeSource>();
                source._instanceId = instanceId;
                Sources.Add(instanceId, source);
            }
            bool first = source._changed == null;
            source._changed += changed;
            if (first)
                source.BindParent();
        }

        internal static void Unsubscribe(EntityId instanceId, Action changed)
        {
            if (!Sources.TryGetValue(instanceId, out UnityTransformChangeSource source))
                return;
            source._changed -= changed;
            if (source._changed == null)
            {
                source.UnbindParent();
                Sources.Remove(instanceId);
            }
        }

        internal static void Notify(EntityId instanceId)
        {
            if (Sources.Count != 0 && Sources.TryGetValue(instanceId, out UnityTransformChangeSource source))
                source._changed?.Invoke();
        }

        internal static void ParentChanged(EntityId instanceId)
        {
            if (Sources.TryGetValue(instanceId, out UnityTransformChangeSource source))
                source.OnTransformParentChanged();
        }

        // Unity does not send OnDestroy to components that were never active.
        // Capture before native destruction so inactive descendants are included.
        internal static UnityTransformChangeSource[] CaptureHierarchy(GameObject root) =>
            Sources.Count == 0 ? null : root.GetComponentsInChildren<UnityTransformChangeSource>(true);

        internal static void ReleaseHierarchy(UnityTransformChangeSource[] sources)
        {
            if (sources == null)
                return;
            foreach (UnityTransformChangeSource source in sources)
                source.Release();
        }

        private void NotifyChanged() => _changed?.Invoke();

        private void BindParent()
        {
            Transform parent = transform.parent;
            if (parent == null)
                return;
            _parentId = parent.GetEntityId();
            _parentChanged ??= NotifyChanged;
            Subscribe(parent, _parentId, _parentChanged);
        }

        private void UnbindParent()
        {
            if (_parentId.Equals(EntityId.None))
                return;
            EntityId parentId = _parentId;
            _parentId = EntityId.None;
            Unsubscribe(parentId, _parentChanged);
        }

        private void OnTransformParentChanged()
        {
            if (_changed == null)
                return;
            UnbindParent();
            BindParent();
            NotifyChanged();
        }

        private void OnDidApplyAnimationProperties() => NotifyChanged();

        private void OnDestroy() => Release();

        private void Release()
        {
            UnbindParent();
            if (Sources.TryGetValue(_instanceId, out UnityTransformChangeSource source) && ReferenceEquals(source, this))
                Sources.Remove(_instanceId);
            NotifyChanged();
            _changed = null;
        }
    }
}
