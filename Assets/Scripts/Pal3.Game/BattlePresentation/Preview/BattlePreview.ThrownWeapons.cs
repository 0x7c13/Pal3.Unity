// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Pol;
    using Game.Rendering.Renderer;
    using UnityEngine;
    using Object = UnityEngine.Object;

    public sealed partial class BattlePreview
    {
        private sealed class ThrownWeaponView
        {
            internal int Item;
            internal GameObject Object;
            internal WeaponBlade Blade;
            internal Renderer[] Renderers;
            internal double Clock;
            internal BattlePoseHistory Frames;
            internal bool Active;
#if PAL3
            internal bool HasNativeFlush;
#endif
        }

        private readonly Dictionary<(string Actor, bool Equipment), ThrownWeaponView> _thrownWeapons = new();
        private readonly List<(string Actor, bool Equipment)> _retiredProjectiles = new();
        private readonly List<BattleThrownWeaponSnapshot> _projectiles = new();
        private Material _thrownBladeMaterial;

        // Native stack: Translate, RotateY, RotateX, RotateZ. Mirroring X at the
        // rendering boundary reverses Y and Z rotation, retaining the X angle.
        public static Quaternion ThrownWeaponRotation(BattleMovementPoint degrees) =>
            Quaternion.AngleAxis(-degrees.Y, Vector3.up) * Quaternion.AngleAxis(degrees.X, Vector3.right) *
            Quaternion.AngleAxis(-degrees.Z, Vector3.forward);

        private void ApplyThrownWeapons(BattleSession combat)
        {
            combat.CopyThrownWeapons(_projectiles);
            if (_projectiles.Count == 0 && _thrownWeapons.Count == 0)
                return;

            _retiredProjectiles.Clear();
            foreach (var key in _thrownWeapons.Keys)
                _retiredProjectiles.Add(key);
            foreach (BattleThrownWeaponSnapshot projectile in _projectiles)
            {
                bool equipment = projectile.ThrownItemId != 0;
                var key = (projectile.Actor, equipment);
                _retiredProjectiles.Remove(key);
                int weapon = equipment ? projectile.ThrownItemId : _actors[projectile.Actor].Actor.Equipment[0];
                double clock = projectile.PresentationTick * BattleSession.StepSeconds;
                if (_thrownWeapons.TryGetValue(key, out ThrownWeaponView view) && view.Item != weapon)
                {
                    ReleaseThrownWeapon(view);
                    _thrownWeapons.Remove(key);
                    view = null;
                }
                if (view == null)
                {
                    var item = _data.Database.GameItemInfos[weapon];
                    string path = equipment && item.Type == ItemType.Weapon
                        ? FileConstants.GetWeaponModelFileVirtualPath(item.ModelName)
                        : FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                    PolFile model = ReadWeaponModel(path);
                    var candidate = new ThrownWeaponView
                    {
                        Item = weapon,
                        Object = View.CreateObject((equipment ? "Thrown equipment " : "Thrown weapon ") + projectile.Actor),
                        Blade = equipment ? null : new WeaponBlade(model.TagNodes),
                        Clock = clock
                    };
                    try
                    {
                        View.AddPolyModel(candidate.Object, path, model, item.ModelName + item.ImageId + ".tga");
                        candidate.Renderers = candidate.Object.GetComponentsInChildren<Renderer>(true);
                    }
                    catch
                    {
                        ReleaseThrownWeapon(candidate);
                        throw;
                    }
                    _thrownWeapons.Add(key, view = candidate);
                }
                view.Object.transform.SetPositionAndRotation(BattleAnimationCatalog.UnityPosition(projectile.Position),
                    ThrownWeaponRotation(projectile.RotationDegrees));
                foreach (Renderer renderer in view.Renderers)
                    renderer.enabled = projectile.Active;
                // The secondary POL retains BladeRecord's default time scale 1.
                if (_interpolate)
                {
                    Transform transform = view.Object.transform;
                    view.Frames.Push(combat.Tick, transform.position, transform.rotation, 0, continuous: projectile.Active);
                }
                view.Active = projectile.Active;
#if PAL3A
                view.Blade?.Sample(view.Object.transform, projectile.Active, (float)Math.Max(0, clock - view.Clock), 1, .12f);
#endif
                view.Clock = clock;
            }
            foreach (var id in _retiredProjectiles)
            {
                ReleaseThrownWeapon(_thrownWeapons[id]);
                _thrownWeapons.Remove(id);
            }
        }

        private void RenderThrownWeaponBlades(Camera camera, float delta, bool newFrame)
        {
            if (_thrownWeapons.Count == 0)
                return;
            foreach (ThrownWeaponView view in _thrownWeapons.Values)
            {
                if (view.Blade == null)
                    continue;
                _thrownBladeMaterial ??= WeaponBlade.CreateMaterial();
#if PAL3
                bool update = newFrame || !view.HasNativeFlush;
                if (update)
                    view.Blade.SamplePose(view.Object.transform, view.Active, .12f, rebuildMesh: false);
                for (int flush = 0; flush < 2; flush++)
                {
                    if (update)
                        view.Blade.Advance(delta, 1, rebuildMesh: false);
                    view.Blade.RenderFlush(camera, _thrownBladeMaterial, view.Object.layer, flush, update);
                }
                view.HasNativeFlush = true;
#elif PAL3A
                view.Blade.Render(camera, _thrownBladeMaterial, view.Object.layer);
#endif
            }
        }

        private void ReleaseThrownWeapon(ThrownWeaponView view)
        {
            view.Blade?.Dispose();
            View.ReleaseCompositeObject(view.Object);
        }

        private void DisposeThrownWeapons()
        {
            foreach (ThrownWeaponView view in _thrownWeapons.Values)
                ReleaseThrownWeapon(view);
            _thrownWeapons.Clear();
            if (_thrownBladeMaterial != null)
                Object.DestroyImmediate(_thrownBladeMaterial);
            _thrownBladeMaterial = null;
        }
    }
}
