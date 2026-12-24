// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;
    using Game.Rendering.Native;
    using UnityEngine;

    // Keep two completed steps, never the last displayed pose. At 120 Hz there can
    // be several renders per step, and a slow frame can advance several steps.
    internal struct BattlePoseHistory
    {
        private long _tick;
        private int _animationTick;
        private bool _initialized, _continuous;
        private (Vector3 Position, Quaternion Rotation, float Value) _previous, _current;

        internal bool Ready => _initialized;

        internal void Push(long tick, Vector3 position, Quaternion rotation, float value, bool continuous = true,
            int animationTick = 0, bool teleport = false)
        {
            var next = (position, rotation, value);
            if (!_initialized || !continuous || !_continuous || tick < _tick || tick > _tick + 1)
                _previous = next;
            else if (_tick != tick)
                _previous = _current;
            // Teleport fades can last many steps. Snap the position, but keep
            // playing the current clip through the fade and its first visible step.
            if (teleport)
                _previous.Position = position;
            if (animationTick < _animationTick)
                _previous.Value = value;
            _animationTick = animationTick;
            _current = next;
            _tick = tick;
            _initialized = true;
            _continuous = continuous;
        }

        internal (Vector3 Position, Quaternion Rotation, float Value) Sample(float fraction, float duration = 0)
        {
            float end = _current.Value;
            // Local animation time wraps at the end of a looping MV3. A replay
            // of the same file is handled separately by the native action clock.
            if (duration > 0 && end < _previous.Value)
                end += duration;
            float value = Mathf.Lerp(_previous.Value, end, fraction);
            if (value >= duration && duration > 0 && end > _current.Value)
                value -= duration;
            return (Vector3.Lerp(_previous.Position, _current.Position, fraction),
                Quaternion.Slerp(_previous.Rotation, _current.Rotation, fraction), value);
        }
    }

    public sealed partial class BattlePreview
    {
        private bool _interpolate;
        private bool _suspended;
        private long _appliedTick = -1, _appliedVersion, _shot;
        private BattlePoseHistory _cameraFrames;

        internal void EnableFrameInterpolation()
        {
            _interpolate = true;
            // BattleGameOverlay already submits once per LateUpdate. A second
            // wall-clock throttle drops frames on small variations in frame time.
            View.LimitToDisplayRefreshRate = false;
        }

        private void ResetFrames()
        {
            _cameraFrames = default;
            foreach (ActorView actor in _actors.Values)
                actor.Frames = default;
            foreach (ThrownWeaponView weapon in _thrownWeapons.Values)
                weapon.Frames = default;
        }

        private static void CaptureBody(ActorView actor, long tick, float seconds, int animationTick, bool teleport)
        {
            Transform transform = actor.Object.transform;
            actor.Frames.Push(tick, transform.position, transform.rotation, seconds,
                continuous: actor.Visible, animationTick: animationTick, teleport: teleport);
        }

        private void ResetCameraHistory()
        {
            Trail.ResetHistory();
            View.ResetCameraHistory();
        }

        private void CaptureCamera(long tick)
        {
            if (Camera == null || _scenario.Camera.Override && !Camera.HasStartedList)
                return;
            BattleCameraController controller = Camera.Controller;
            if (_shot != controller.ShotVersion)
            {
                _shot = controller.ShotVersion;
                _cameraFrames = default;
                ResetCameraHistory();
            }
            if (!_interpolate)
                return;
            BattleCameraPose pose = controller.Pose;
            static Vector3 Direction(BattleMovementPoint point) => new(-point.X, point.Y, point.Z);
            _cameraFrames.Push(tick, BattleAnimationCatalog.UnityPosition(pose.Position),
                Quaternion.LookRotation(Direction(pose.Forward), Direction(pose.Up)), controller.FieldOfView);
        }

        internal void PresentBattle(BattleSession combat, BattleAnimationCatalog catalog)
        {
            // StageAdvanced already synchronized each completed step, including
            // trails, sounds and feedback. Also handle input between steps.
            bool suspend = combat.Status != BattleSessionStatus.Running || combat.IsModalPresentation || combat.IsPreparingPresentation;
            bool transition = suspend != _suspended;
            if (transition)
                ResetFrames();
            _suspended = suspend;
            if (transition || combat.Tick != _appliedTick || combat.StateVersion != _appliedVersion)
                ApplyBattleState(combat, catalog, deferGeometry: !suspend);
            if (suspend)
                return;
            PresentFrame(combat.PresentationFraction);
        }

        internal void PresentFrame(double fraction)
        {
            float alpha = Mathf.Clamp01((float)fraction);
            if (_cameraFrames.Ready)
            {
                var camera = _cameraFrames.Sample(alpha);
                // Do not feed a displayed pose back into battle projection or camera tasks.
                View.SetHorizontalCameraOrientation(camera.Position, camera.Rotation * Vector3.forward,
                    camera.Rotation * Vector3.up, camera.Value);
            }
            bool shadows = _shadows != null && _resultBattle == null;
            if (shadows)
                _shadows.Begin();
            foreach (ActorView actor in _actors.Values)
            {
                if (actor.Visible && actor.Frames.Ready)
                {
                    var pose = actor.Frames.Sample(alpha, actor.Duration);
                    actor.Object.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
                    actor.Renderer.SampleAnimation(pose.Value);
                }
                if (shadows && actor.CastsBlobShadow)
                    _shadows.Add(new GameBoxBattleShadow(actor.Object.transform.position, _shadowRadii[actor.Actor.InstanceId]));
            }
            if (shadows)
                _shadows.End();
            foreach (ThrownWeaponView weapon in _thrownWeapons.Values)
            {
                if (!weapon.Active || !weapon.Frames.Ready)
                    continue;
                var pose = weapon.Frames.Sample(alpha);
                weapon.Object.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            }
        }
    }
}
