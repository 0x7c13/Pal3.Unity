// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Scene;
    using Scene.SceneObjects;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
        private protected static void IsolateCameraResumeFieldSampling(GameScene scene)
        {
            // Numerical follow samples use a controlled walkable path. Isolate
            // those samples from incidental encounters and automatic scene
            // transfers. The battle regression still enters and completes a
            // real battle through its command.
            foreach (var enemy in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc).ToArray())
            {
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 0));
            }

            foreach (var trigger in scene.GetAllSceneObjects().Values.OfType<AutoTriggerObject>()
                .Where(item => item.IsActivated).ToArray())
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand(trigger.ObjectInfo.Id, 0));
            }
        }

#if UNITY_EDITOR
        private protected static MeshRenderer[] FindSceneWaterRenderers(GameScene scene, string shaderName)
        {
            return scene.GetComponentsInChildren<MeshRenderer>(includeInactive: false)
                .Where(renderer => renderer != null && renderer.enabled &&
                    renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.shader != null &&
                    renderer.sharedMaterial.shader.name == shaderName)
                .ToArray();
        }
#endif

        // BootAndEnter reuses the resource provider. Simulate a fresh session for these
        // tests even if an earlier test has sent an application-wide low-memory warning.
        private protected sealed class RoomCacheScope : IDisposable
        {
            private readonly RoomTransitionCache _cache = Get<GameResourceProvider>().RoomCache;
            private readonly bool _pressure;
            private readonly bool _retain;

            public RoomCacheScope(bool materialsOnly = false)
            {
                _pressure = (bool)Field(_cache, "_underMemoryPressure");
                _retain = (bool)Field(_cache, "_retainModel");
                Set("_underMemoryPressure", false);
                if (materialsOnly)
                    Set("_retainModel", false);
            }

            public void Dispose()
            {
                _cache.Clear();
                Set("_underMemoryPressure", _pressure);
                Set("_retainModel", _retain);
            }

            private void Set(string name, bool value) => typeof(RoomTransitionCache).GetField(name, Members).SetValue(_cache, value);
        }
    }
}
