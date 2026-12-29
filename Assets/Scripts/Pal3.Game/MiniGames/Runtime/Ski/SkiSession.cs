// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Ini;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using UnityEngine;

    internal sealed class SkiSession
    {
        private enum MotionMode
        {
            Sliding, Jumping, Tumbling, Finishing
        }

        private const float NativeRate = 46.68f;
        private const float BaseSpeed = 10.86f * NativeRate / 20;
        private const float MaximumSpeed = 28.86f * NativeRate / 20;
        private static readonly int[] Treasures = { 6019, 6029, 6017 };
        private readonly MiniGameScreen _screen;
        private readonly uint _endCallback;
        private readonly SkiRoundState _state;
        private readonly SkiWarningCamera _warningCamera;
        private readonly SkiPresentation _view;
        private readonly MiniGameModelStage _stage;
        private readonly MiniGameModelStage.Character _skier;
        private readonly SkiRoute _route;
        private readonly GameObject[] _obstacles = new GameObject[6];
        private readonly Bounds[] _obstacleBounds = new Bounds[6];
        private readonly GameObject[] _treasureModels = new GameObject[3];
        private readonly Bounds[] _treasureBounds = new Bounds[3];
        private readonly Dictionary<Mv3File, Bounds> _actionBounds = new();
        private readonly GameObject _ball;
        private readonly float _height;
        private readonly float _ballRadius;
        private readonly float _baseSpeed;
        private readonly float _maximumSpeed;
        private MotionMode _motion;
        private MotionMode _previousMotion;
        private double _motionMilliseconds;
        private double _actionStarted;
        private int _actionDelay;
        private bool _actionArmed;
        private bool _jumpRequested;
        private bool _accelerateRequested;
        private bool _stopAtFinish;
        private bool _allowPendingBall;
        private bool _ballVisible;
        private bool _ballRetired;
        private float _ballSpawnDistance;
        private float _ballSpin;
        private float _treasureSpin;
        private float _jumpWorldY;
        private float _jumpHeight;
        private float _distance;
        private float _speed;
        private float _jump;
        private float _jumpSpeed = 6 * NativeRate / 20;
        private float _ballDistance;
        private bool _descending;
        private bool _ballStarted;
        private bool _settled;
        private bool _overflow;
        private int _modalFrame = -1;
        private bool _standing;
        private int _previousDirection;

        internal SkiRoundState State => _state;

        internal static float RecoverSpeed(float speed, float baseSpeed, float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            return speed < baseSpeed ? Math.Min(baseSpeed, speed + .12f * NativeRate * NativeRate / 20 * delta) : speed;
        }

        internal static void Open(MiniGameRuntimeHost host, uint endCallback = 0) =>
            host.Open(host.Resources.Codepage == 950 ? "滑雪 · 冰風谷" : "滑雪 · 冰风谷",
                screen => _ = new SkiSession(screen, endCallback));

        private SkiSession(MiniGameScreen screen, uint endCallback)
        {
            _screen = screen;
            _endCallback = endCallback;
            screen.PlayMusic("PI24");
            _state = new SkiRoundState(screen.Options.SkiSeconds, screen.Options.SkiBallDelay);
            _warningCamera = screen.Own(new SkiWarningCamera());
            _baseSpeed = BaseSpeed * screen.Options.SkiSpeedScale;
            _maximumSpeed = MaximumSpeed * screen.Options.SkiSpeedScale;
            _speed = _baseSpeed;
            _stage = screen.Own(new MiniGameModelStage(screen, fullViewport: true, matchScreenResolution: true));
            _route = new SkiRoute(screen.Resources.ReadBaseDataText("Skee_path.ASE"));
            _stage.AddPol(@"basedata.cpk\SubGame\Skee\SkeeScene\Scene\m22-6.POL");
            _skier = _stage.AddCharacter("101", "h02", @"basedata.cpk\SubGame\Skee\Weapon\J13.POL");
            // Native LoadSlider samples the initial index-zero action before
            // selecting a ski action. The ordinary idle lookup selects z01.
            string actorFolder = FileConstants.GetActorFolderVirtualPath("101");
            var initialActions = screen.Resources.GetGameResourceFile<Mv3ActionConfig>(actorFolder + "101.ini");
            _height = SkiCollisionGeometry.Actor(screen.Resources.GetGameResourceFile<Mv3File>(
                actorFolder + initialActions.ActorActions[0].ActionFileName)).size.y;
            _jumpWorldY = _route.Points[0].y;
            _actionDelay = screen.Random.Range(0, 2600);
            for (int index = 0; index < _obstacles.Length; index++)
            {
                _obstacles[index] = _stage.AddPol($@"basedata.cpk\SubGame\Skee\SkeeScene\Obstruct\obstruct{index}.POL");
                int node = (index + 1) * ((_route.Points.Length - 6 * 260) / 6) + 300;
                _obstacleBounds[index] = SkiCollisionGeometry.SingleNodePol(screen.Resources.GetGameResourceFile<PolFile>(
                    $@"basedata.cpk\SubGame\Skee\SkeeScene\Obstruct\obstruct{index}.POL"));
                _obstacles[index].transform.position = _route.Points[node];
            }
            var items = screen.Resources.GetGameItemInfos();
            for (int index = 0; index < Treasures.Length; index++)
            {
                _treasureModels[index] = _stage.AddPol(FileConstants.GetGameItemModelFileVirtualPath(items[Treasures[index]].ModelName));
                int node = screen.Random.Range(100, _route.Points.Length);
                _treasureBounds[index] = SkiCollisionGeometry.SingleNodePol(screen.Resources.GetGameResourceFile<PolFile>(
                    FileConstants.GetGameItemModelFileVirtualPath(items[Treasures[index]].ModelName)));
                _treasureModels[index].transform.position = _route.Points[node] + Vector3.up * (_height * 4 / 3);
            }
            _ball = _stage.AddPol(@"basedata.cpk\SubGame\Skee\SkeeScene\Ball\Ball.POL");
            _ballRadius = SkiCollisionGeometry.SingleNodePol(screen.Resources.GetGameResourceFile<PolFile>(
                @"basedata.cpk\SubGame\Skee\SkeeScene\Ball\Ball.POL")).extents.magnitude;
            MiniGameModelStage.SetVisible(_ball, false);
            string language = screen.Resources.ReadBaseDataText("AssisLang.lang");
            string Text(int id)
            {
                Match match = Regex.Match(language, $@"(?m)^\s*Lang{id:000}\s+\$([^&]+)&");
                if (!match.Success)
                    throw new InvalidDataException("Missing native Ski text: " + id);
                return match.Groups[1].Value;
            }
            _view = screen.Own(new SkiPresentation(screen, _stage, _state,
                new[] { 246, 188, 189, 190, 192, 74 }.Select(Text).ToArray(), Text(157), id => items[id].Name,
                new SkiActions
                {
                    Acknowledge = Acknowledge,
                    CanAcknowledge = () => _state.CanAcceptModal,
                    Jump = Jump,
                    Accelerate = Accelerate,
                    Cancel = Cancel,
                    AbandonRewards = () => Settle(discard: true),
                }));
            screen.PrepareInput = PrepareInput;
            screen.Primary = Primary;
            screen.Cancel = Cancel;
            screen.Tick = Tick;
            Render(0);
        }

        private bool AcceptsActions => _screen.CanAcceptInput && _modalFrame != _screen.InputFrame;

        private void Acknowledge()
        {
            if (!AcceptsActions || !_state.CanAcceptModal)
                return;
            if (_state.Mode == SkiRoundMode.Instructions)
            {
                _state.Start();
                _screen.Context.PlaySound?.Invoke("wa001");
                _modalFrame = _screen.InputFrame;
            }
            else if (_state.Mode == SkiRoundMode.Result)
                Settle(discard: false);
            _view.Refresh(_overflow);
        }

        private void Settle(bool discard)
        {
            if (!AcceptsActions || _settled || _state.Mode != SkiRoundMode.Result || !_state.CanAcceptModal || discard && !_overflow)
                return;
            _screen.Context.PlaySound?.Invoke("wa001");
            var rewards = (_state.Success && !discard && _screen.Context.SkiRewardsAllowed
                ? _state.Collected : Array.Empty<int>()).ToDictionary(id => id, _ => 1L);
            if (!_screen.Context.Economy.TryApplyInventoryChanges(rewards))
            {
                _modalFrame = _screen.InputFrame;
                _overflow = true;
                _view.Refresh(overflow: true);
                return;
            }
            _settled = true;
            foreach (int id in rewards.Keys)
                _screen.Context.Economy.NotifyItemGranted(id, 1);
            _screen.Close(callback: _endCallback);
        }

        private void Finish(bool success, bool stopAtPosition = false, bool timeout = false)
        {
            if (!_state.Finish(success))
                return;
            _jump = 0;
            _jumpRequested = false;
            _accelerateRequested = false;
            _stopAtFinish = stopAtPosition;
            _allowPendingBall = timeout;
            ChangeMotion(MotionMode.Finishing);
            _skier.SetAction("h02");
            if (_state.Success)
                RetireBall();
            _view.Refresh(_overflow);
        }

        private void Cancel()
        {
            if (!AcceptsActions)
                return;
            if (_state.Mode == SkiRoundMode.Instructions)
                Acknowledge();
            else if (_state.Mode == SkiRoundMode.Running)
                Finish(false);
            else if (_state.Mode == SkiRoundMode.Result)
                Settle(discard: _overflow);
        }

        private void Jump()
        {
            if (AcceptsActions && _state.Mode == SkiRoundMode.Running)
                _jumpRequested = true;
        }

        private void Accelerate()
        {
            if (AcceptsActions && _state.Mode == SkiRoundMode.Running)
                _accelerateRequested = true;
        }

        private void PrepareInput(float delta)
        {
            Vector2 direction = _screen.Input.Direction;
            int mask = (direction.x < -.5f ? 1 : direction.x > .5f ? 2 : 0) |
                (direction.y < -.5f ? 4 : direction.y > .5f ? 8 : 0);
            if ((_state.Mode is SkiRoundMode.Instructions or SkiRoundMode.Result) &&
                (_screen.Input.Previous || _screen.Input.Next || _screen.Input.Alternate || mask != 0 && mask != _previousDirection))
            {
                Acknowledge();
            }
            _previousDirection = mask;
        }

        private void Primary()
        {
            if (!AcceptsActions)
                return;
            if (_state.Mode is SkiRoundMode.Instructions or SkiRoundMode.Result)
                Acknowledge();
            else if (_state.Mode == SkiRoundMode.Running)
                Jump();
        }

        private void Tick(float delta)
        {
            _state.Tick(delta, advanceEffects: false, advancePendingBall: _allowPendingBall && !_stopAtFinish);
            // The course is fully faded out. Keep the result prompt and its input timer alive.
            if (_state.Mode == SkiRoundMode.Result)
            {
                _view.Refresh(_overflow);
                return;
            }
            // The original manager updates its warning camera before the slider
            // can trigger it. In particular the half-course callback renders0.
            _warningCamera.Tick(delta);
            _motionMilliseconds += delta * 1000d;
            if (_state.Mode == SkiRoundMode.Running && _state.Seconds == 0)
                Finish(false, timeout: true);
            if (_state.Mode == SkiRoundMode.Finishing)
                AdvanceFinishing(delta);
            else if (_state.Mode == SkiRoundMode.Running)
            {
                float previousJumpY = _motion == MotionMode.Jumping ? _jumpWorldY : _route.Sample(_distance).y;
                AdvanceMotion(delta);
                AdvanceCourse(delta, previousJumpY);
            }
            // Snowball collision above reads the previous obstacle phase. A
            // released ball only starts travelling in this later phase.
            AdvanceObjects(delta);
            _state.TickEffects(delta);
            Render(_state.Mode == SkiRoundMode.Instructions ? 0 : delta);
            _view.Refresh(_overflow);
        }

        private void ChangeMotion(MotionMode mode)
        {
            _previousMotion = _motion;
            _motion = mode;
        }

        private void AdvanceMotion(float delta)
        {
            if (_motion == MotionMode.Tumbling)
            {
                _speed -= .12f * NativeRate * NativeRate / 20 * delta;
                if (_speed <= 0)
                {
                    // Clamp the source's one-callback negative-speed overshoot.
                    _speed = 0;
                    _skier.SetAction("h01");
                    ChangeMotion(MotionMode.Sliding);
                }
            }
            else if (_motion == MotionMode.Jumping)
            {
                float ground = _route.Sample(_distance).y;
                if (!_descending)
                {
                    _jumpHeight += _jumpSpeed * delta;
                    _jumpWorldY = ground + _jumpHeight;
                    if (_jumpHeight >= _height * 4 / 3)
                        _descending = true;
                }
                else
                {
                    _jumpWorldY -= _jumpSpeed * delta;
                    // Native descent gravity is per callback, not scaled delta.
                    _jumpSpeed += .03f * NativeRate / 20;
                    if (_jumpWorldY <= ground)
                    {
                        _jumpWorldY = ground;
                        _jumpHeight = 0;
                        _descending = false;
                        ChangeMotion(MotionMode.Sliding);
                    }
                }
            }
        }

        private void AdvanceFinishing(float delta)
        {
            _speed = Mathf.MoveTowards(_speed, 0, .5f * NativeRate * NativeRate / 20 * delta);
            if (_speed == 0 && !_standing)
            {
                _standing = true;
                // Skee_slider::UpdateFinish switches to ACT_STAND when the skier stops.
                _skier.SetAction(ActorConstants.ActionToNameMap[ActorActionType.Stand]);
            }
            // Timeout leaves native over-game false. Course end and collision
            // stop travel; all three still wait for actual speed0 and the fade.
            if (!_stopAtFinish)
            {
                _distance = Math.Min(_route.Length, _distance + _speed * delta);
                if (_distance >= _route.Length)
                {
                    _stopAtFinish = true;
                    RetireBall();
                }
                else if (BallTouchesSlider())
                    _stopAtFinish = true;
            }
            _state.ShowResult(_speed == 0);
        }

        private void AdvanceCourse(float delta, float previousJumpY)
        {
            float start = _distance;
            _distance = Math.Min(_route.Length, _distance + _speed * delta);
            if (_distance >= _route.Length)
            {
                Finish(true, stopAtPosition: true);
                return;
            }
            // Native input/action decisions use the completed callback's travel,
            // not the first sample of a collision sweep.
            bool fresh = _modalFrame != _screen.InputFrame;
            if (fresh && _motion is not (MotionMode.Jumping or MotionMode.Tumbling) &&
                (_jumpRequested || _screen.Input.Secondary || _screen.Input.SecondaryHeld))
                StartJump();
            UpdateActorActions();
            if (fresh && _motion == MotionMode.Sliding && _ballStarted &&
                (_accelerateRequested || _screen.Input.Next || _screen.Input.Alternate))
                _speed = Math.Min(_maximumSpeed, _speed + .2f * NativeRate / 20);
            float beforeRecovery = _distance;
            RecoverFromObstacle();
            if (_state.Mode != SkiRoundMode.Running)
                return;
            if (_motion != MotionMode.Tumbling && _speed < _baseSpeed)
                _speed = RecoverSpeed(_speed, _baseSpeed, delta);
            _jumpRequested = false;
            _accelerateRequested = false;
            // Keep the existing continuous-route anti-tunnelling sweep. Native
            // recovery is a placement jump and must not sweep through that rock.
            if (_distance != beforeRecovery)
                start = _distance;
            int samples = Math.Max(1, Mathf.CeilToInt(delta * 120));
            for (int sample = 1; sample <= samples; sample++)
            {
                float fraction = sample / (float)samples;
                Vector3 position = _route.Sample(Mathf.Lerp(start, _distance, fraction));
                if (_motion == MotionMode.Jumping)
                    position.y = Mathf.Lerp(previousJumpY, _jumpWorldY, fraction);
                CheckWorldCollisions(position);
            }
            if (BallTouchesSlider())
            {
                Finish(false, stopAtPosition: true);
                return;
            }
            if (!_ballStarted && _distance >= _route.Length / 2)
            {
                _ballStarted = true;
                int node = Array.BinarySearch(_route.Distances, _distance);
                node = node >= 0 ? node : ~node;
                _ballSpawnDistance = _route.Distances[Math.Min(node, _route.Distances.Length - 1)];
                _state.NotifySnowball();
                _warningCamera.Begin();
            }
        }

        private void StartJump()
        {
            _jumpSpeed = 6 * NativeRate / 20;
            _jumpHeight = 0;
            _jumpWorldY = _route.Sample(_distance).y;
            _jump = 0;
            _descending = false;
            ChangeMotion(MotionMode.Jumping);
            _skier.SetAction("h05");
        }

        private void UpdateActorActions()
        {
            if (_previousMotion == MotionMode.Jumping && _skier.ConsumeEvent("over"))
            {
                _skier.SetAction("h04");
                _previousMotion = MotionMode.Sliding;
            }
            if (_previousMotion == MotionMode.Sliding && _skier.ConsumeEvent("over"))
            {
                double now = Math.Floor(_motionMilliseconds);
                bool ready = _actionArmed && now - _actionStarted > _actionDelay;
                if (!_actionArmed)
                {
                    _actionArmed = true;
                    _actionStarted = now;
                }
                if (ready)
                {
                    _actionArmed = false;
                    _actionDelay = 1000 + _screen.Random.Range(0, 2600);
                    _skier.SetAction(new[] { "h02", "h03", "h04" }[_screen.Random.Range(0, 300) / 100]);
                }
                else
                    _skier.SetAction("h02");
            }
        }

        private void RecoverFromObstacle()
        {
            if (_previousMotion != MotionMode.Tumbling)
                return;
            if (_skier.ConsumeEvent("over"))
            {
                _previousMotion = MotionMode.Sliding;
                _skier.SetAction("h02");
            }
            Bounds body = ActorBox(_route.Sample(_distance));
            for (int index = 0; index < _obstacles.Length; index++)
            {
                if (!body.Intersects(SkiCollisionGeometry.At(_obstacleBounds[index], _obstacles[index].transform.position)))
                    continue;
                Vector3 size = _obstacleBounds[index].size;
                _distance = Math.Min(_route.Length, _distance + 2 * Math.Max(size.x, Math.Max(size.y, size.z)));
                if (_distance >= _route.Length)
                    Finish(true, stopAtPosition: true);
                break;
            }
        }

        private Bounds ActorBox(Vector3 position)
        {
            Mv3File model = _skier.Model;
            if (!_actionBounds.TryGetValue(model, out Bounds local))
            {
                local = SkiCollisionGeometry.Actor(model);
                _actionBounds.Add(model, local);
            }
            return SkiCollisionGeometry.At(local, position);
        }

        private void CheckWorldCollisions(Vector3 position)
        {
            if (_motion is MotionMode.Tumbling or MotionMode.Finishing)
                return;
            // Native collider axes are identity and exclude the board. Cache the
            // pre-collision action box for the subsequent treasure check too.
            Bounds body = ActorBox(position);
            for (int index = 0; index < _obstacles.Length; index++)
            {
                if (!body.Intersects(SkiCollisionGeometry.At(_obstacleBounds[index], _obstacles[index].transform.position)))
                    continue;
                ChangeMotion(MotionMode.Tumbling);
                _jump = 0;
                _skier.SetAction("h06");
                break;
            }
            for (int index = 0; index < Treasures.Length; index++)
            {
                if (!body.Intersects(SkiCollisionGeometry.At(_treasureBounds[index], _treasureModels[index].transform.position)))
                    continue;
                MiniGameModelStage.SetVisible(_treasureModels[index], false);
                if (_state.Collect(Treasures[index]))
                    _screen.Context.PlaySound?.Invoke("wa006");
                break;
            }
        }

        private void RetireBall()
        {
            _ballRetired = true;
            _ballVisible = false;
            MiniGameModelStage.SetVisible(_ball, false);
        }

        private bool BallTouchesSlider() => _ballVisible && Math.Abs(_distance - _ballDistance) < _ballRadius;

        private void AdvanceObjects(float delta)
        {
            _treasureSpin = Mathf.Repeat(_treasureSpin + 6 * NativeRate * delta, 360);
            foreach (GameObject item in _treasureModels)
                item.transform.rotation = Quaternion.AngleAxis(-_treasureSpin, Vector3.up);
            if (!_ballVisible && !_ballRetired && _state.BallReleased)
            {
                _ballVisible = true;
                _ballDistance = _ballSpawnDistance;
                MiniGameModelStage.SetVisible(_ball, true);
            }
            if (!_ballVisible)
                return;
            _ballDistance += _baseSpeed * _screen.Options.SkiBallSpeedScale * delta;
            if (_ballDistance > _route.Length)
            {
                RetireBall();
                return;
            }
            _ballSpin += 16;
            if (_ballSpin >= 360)
                _ballSpin = 360 - _ballSpin;
            Vector3 position = _route.Sample(_ballDistance);
            Vector3 direction = _route.Direction(_ballDistance);
            _ball.transform.SetPositionAndRotation(position,
                Quaternion.AngleAxis(-StepAngle(direction), Vector3.up) * Quaternion.AngleAxis(_ballSpin, Vector3.right));
        }

        private static float StepAngle(Vector3 forward)
        {
            float angle = Mathf.Acos(Mathf.Clamp(forward.z, -1, 1)) * Mathf.Rad2Deg;
            return forward.x > 0 ? 360 - angle : angle;
        }

        private void Render(float delta)
        {
            Vector3 ground = _route.Sample(_distance);
            Vector3 forward = _route.Direction(_distance);
            float angle = StepAngle(forward);
            bool finishing = _state.Mode is SkiRoundMode.Finishing or SkiRoundMode.Result;
            _jump = _motion == MotionMode.Jumping ? _jumpWorldY - ground.y : 0;
            Quaternion pose = finishing ? Quaternion.AngleAxis(90 - angle, Vector3.up) :
                Quaternion.AngleAxis(-angle, Vector3.up) * (_motion == MotionMode.Tumbling ? Quaternion.identity :
                    Quaternion.AngleAxis(90 - Mathf.Acos(Mathf.Clamp(forward.y, -1, 1)) * Mathf.Rad2Deg, Vector3.forward));
            _skier.Root.transform.SetPositionAndRotation(ground + Vector3.up * _jump, pose);
            _skier.SampleNativeLoop(delta);
            _skier.SetWeaponVisible(!finishing);
            float yaw = (180 - angle + _warningCamera.YawOffset) * Mathf.Deg2Rad;
            float pitch = -56 * Mathf.Deg2Rad;
            Vector3 cameraForward = new(-Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), -Mathf.Cos(yaw) * Mathf.Cos(pitch));
            Vector3 target = ground + Vector3.up * 10;
            _stage.RenderSki(target - cameraForward * 39, target);
        }
    }
}
#endif
