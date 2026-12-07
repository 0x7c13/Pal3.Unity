// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Script
{
    using System;
    using System.Collections.Generic;

    // A ObjLockInput: only explicit native Add callers belong to these lists.
    // Completion is observed in the input phase, never by the contact getter.
    internal sealed class NativeInteractionRegistry<TObject, TScript>
        where TObject : class
        where TScript : class
    {
        private readonly Func<TScript, bool> _isScriptRunning;
        private readonly List<TScript> _scripts = new();
        private readonly List<ObjectEntry> _objects = new();
        private int _sceneGeneration;

        private sealed class ObjectEntry
        {
            internal TObject Owner;
            internal Func<TObject, bool> IsStatic;
        }

        internal NativeInteractionRegistry(Func<TScript, bool> isScriptRunning)
        {
            _isScriptRunning = isScriptRunning ?? throw new ArgumentNullException(nameof(isScriptRunning));
        }

        internal bool IsContactClear => _objects.Count == 0 && _scripts.Count == 0;

        internal int ObjectCount => _objects.Count;

        internal int ScriptCount => _scripts.Count;

        internal int SceneGeneration => _sceneGeneration;

        internal void Register(TObject owner, TScript script, Func<TObject, bool> isStatic = null)
        {
            if (owner != null)
            {
                if (isStatic == null)
                    throw new ArgumentNullException(nameof(isStatic));
                _objects.Add(new ObjectEntry { Owner = owner, IsStatic = isStatic });
            }
            if (script != null)
                _scripts.Add(script);
        }

        // A retained callback must carry its original scene generation. A new
        // scene may reuse the numeric object ID but owns a different instance.
        internal bool RegisterObject(TObject owner, int sceneGeneration, Func<TObject, bool> isStatic)
        {
            if (sceneGeneration != _sceneGeneration || owner == null)
                return false;
            Register(owner, null, isStatic);
            return true;
        }

        internal bool ContainsScript(TScript script)
        {
            foreach (TScript registered in _scripts)
                if (ReferenceEquals(registered, script))
                    return true;
            return false;
        }

        internal void Update()
        {
            // Keep the native script-before-object observation order and list
            // order. Duplicate registrations are legal and retire separately.
            for (int index = 0; index < _scripts.Count;)
            {
                if (!_isScriptRunning(_scripts[index]))
                    _scripts.RemoveAt(index);
                else
                    index++;
            }
            int generation = _sceneGeneration;
            for (int index = 0; index < _objects.Count;)
            {
                ObjectEntry entry = _objects[index];
                bool isStatic = entry.IsStatic(entry.Owner);
                if (generation != _sceneGeneration)
                    return;
                if (isStatic)
                    _objects.RemoveAt(index);
                else
                    index++;
            }
        }

        internal void OnSceneChanged()
        {
            _sceneGeneration++;
            _objects.Clear();
        }
    }
}
#endif
