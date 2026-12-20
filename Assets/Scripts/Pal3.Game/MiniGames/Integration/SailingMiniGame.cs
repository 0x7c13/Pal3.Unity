// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Rendering.Renderer;
    using Rendering.Water;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using TMPro;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using UI;
    using UI.NativeMenus;
    using Object = UnityEngine.Object;
    using Color = UnityEngine.Color;

    public sealed class SailingMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartSailingCommand>, ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>, ICommandExecutor<GameStateChangedNotification>
    {
        private static readonly (string City, string Room)[] Segments = { ("m04", "1"), ("m04", "2"), ("m05", "1"), ("m05", "2"), ("m05", "3") };
        private static readonly string[] GearLabels = { "低速", "中速", "高速", "全速" };
        private readonly GameResourceProvider _resources;
        private readonly SceneManager _scenes;
        private readonly GameStateManager _states;
        private readonly ScriptManager _scripts;
        private readonly PlayerActorManager _player;
        private readonly TMP_FontAsset _font;
        private readonly Guid _controlLock = Guid.NewGuid();
        private readonly NativeActorInteractionGeometry _geometry;
        private readonly Dictionary<int, float> _enemyRadii = new();
        private readonly List<Renderer> _playerRenderers = new();
        private readonly Dictionary<Renderer, bool> _hiddenPlayerRenderers = new();
        private readonly MiniGameRandom _random = new(Guid.NewGuid().GetHashCode());
        private SailingMap _navigation;
        private IGameEntity _ship;
        private GameScene _wakeScene;
        private GameObject _hud;
        private RectTransform _hudRoot;
        private TextMeshProUGUI _status;
        private NativeMenuArt _art;
        private Vector3 _position;
        private Vector3 _shipSize;
        private SailingMotion _motion;
        private int _segment, _checkpoint, _hp;
        private int? _gear;
        private uint _callback;
        private float _sideSpeed, _speed, _targetSpeed, _heldTurn;
        private float _accumulator;
        private int _bankReboundDirection;
        private bool _running, _loading, _ready, _wasDebugging;
        private PalScriptRunner _ending;
        private Action _restoreCamera;

        internal bool IsRunning => _running;
        internal int ShipHealth => _hp;
        internal int Segment => _segment;
        internal bool CanOpenMenu => CanControl && _player.IsPlayerActorControlEnabledExcept(_controlLock);

        internal SailingMiniGame(GameResourceProvider resources, SceneManager scenes, GameStateManager states,
            ScriptManager scripts, PlayerActorManager player, TMP_FontAsset font)
        {
            _resources = resources;
            _geometry = new NativeActorInteractionGeometry(resources);
            _scenes = scenes;
            _states = states;
            _scripts = scripts;
            _player = player;
            _font = font;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            Stop();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Execute(MiniGameStartSailingCommand command)
        {
            if (command.StartSegment is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(command.StartSegment));
            Stop();
            _running = true;
            _checkpoint = _segment = command.StartSegment == 0 ? 0 : 2;
            _callback = (uint)Math.Max(0, command.EndScriptId);
            _player.AddControlLocker(_controlLock);
            try
            {
                // Capture the caller's camera before loading river scenes changes its defaults.
                _restoreCamera = ServiceLocator.Instance.Get<CameraManager>()
                    .BeginManualView(CameraManager.HorizontalToVerticalFov(50, 4f / 3f));
                CreateHud();
                LoadSegment(_segment);
            }
            catch
            {
                Stop();
                throw;
            }
        }

        private void LoadSegment(int segment)
        {
            _loading = true;
            _ready = false;
            UpdateHudVisibility();
            try
            {
                RestorePlayerRenderers();
                ClearShip();
                _segment = segment;
                _enemyRadii.Clear();
                Pal3.Instance.Execute(new SceneLoadCommand(Segments[segment].City, Segments[segment].Room));
                var scene = _scenes.GetCurrentScene();
                _navigation = new SailingMap(scene.GetTilemap());
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Pal3.Instance.Execute(new ActorActivateCommand(0, 0));
                _ship = GameEntityFactory.Create("River boat", _scenes.GetSceneRootGameEntity(), worldPositionStays: false);
                const string path = @"basedata.cpk\SubGame\Row\q17\q17\q17.POL";
                var renderer = _ship.AddComponent<PolyModelRenderer>();
                renderer.Render(_resources.GetGameResourceFile<PolFile>(path),
                    _resources.CreateTextureResourceProvider(@"basedata.cpk\SubGame\Row\q17\q17\"), _resources.GetMaterialManager(), false);
                _shipSize = renderer.GetRendererBounds().size;
                _wakeScene = scene;
                scene.WaterWake = new WaterWake(renderer.transform);
                // Every native river section shares this upstream origin.
                _position = new GameBoxVector3(80, 0, 528).ToUnityPosition();
                if (scene.GetTilemap().TryGetTile(_position, 0, out NavTile tile))
                    _position.y = tile.GameBoxYPosition.ToUnityYPosition() + 58f.ToUnityDistance();
                _ship.Transform.Position = _position;
                if (_segment == _checkpoint)
                    _hp = 1000;
                _gear = null;
                UpdateStatus();
                _speed = _targetSpeed = 2.26f;
                _motion = default;
                _sideSpeed = _accumulator = _heldTurn = 0;
                _bankReboundDirection = 0;
                _ship.Transform.Rotation = Quaternion.Euler(0, 180, 0);
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().SetNavLayer(0);
                scene.GetActorGameEntity(0).Transform.Position = _position;
                UpdateCamera();
            }
            finally
            {
                _loading = false;
            }
        }

        internal static bool CanSail(Tilemap map, Vector3 position) =>
            map.TryGetTile(position, 0, out NavTile tile) && tile.DistanceToNearestObstacle > 1;

        internal void Update(float delta)
        {
            if (_hud != null)
                MiniGameScreen.FitToSafeArea(_hudRoot, (RectTransform)_hud.transform);
            if (_ending != null)
            {
                if (_scripts.IsRunnerActive(_ending))
                    return;
                Stop();
                if (_states.GetCurrentState() == GameState.Cutscene)
                    _states.TryGoToState(GameState.Gameplay);
                return;
            }
            if (!_running || _loading)
                return;
            if (!_ready)
            {
                if (_scripts.GetNumberOfRunningScripts() != 0)
                    return;
                _ready = true;
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                _states.TryGoToState(GameState.Gameplay);
                UpdateHudVisibility();
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            }
            if (_states.GetCurrentState() != GameState.Gameplay)
                return;
            if (_states.IsDebugging)
            {
                _wasDebugging = true;
                ClearHeldInputs();
                UpdateHudVisibility();
                return;
            }
            if (_wasDebugging)
            {
                _wasDebugging = false;
                ClearHeldInputs();
                UpdateHudVisibility();
                return;
            }
            float turn = _heldTurn;
            if (Keyboard.current is { } keyboard)
                turn += (keyboard.rightArrowKey.isPressed || keyboard.dKey.isPressed ? 1 : 0) -
                    (keyboard.leftArrowKey.isPressed || keyboard.aKey.isPressed ? 1 : 0);
            if (Gamepad.current is { } gamepad)
                turn += gamepad.leftStick.ReadValue().x + gamepad.dpad.ReadValue().x;
            if (Keyboard.current?.upArrowKey.wasPressedThisFrame == true || Gamepad.current?.rightShoulder.wasPressedThisFrame == true)
                ShiftGear(1);
            if (Keyboard.current?.downArrowKey.wasPressedThisFrame == true || Gamepad.current?.leftShoulder.wasPressedThisFrame == true)
                ShiftGear(-1);
            _motion.ObserveRudder(turn);
            _accumulator += Math.Max(0, delta);
            // Advance native drift at 60 Hz; continuous bank contact settles one impact.
            while (_accumulator >= 1f / 60 && _running && _ready && _states.GetCurrentState() == GameState.Gameplay)
            {
                _accumulator -= 1f / 60;
                Step(Mathf.Clamp(turn, -1, 1));
            }
            if (!_running || !_ready || _states.GetCurrentState() != GameState.Gameplay)
                return;
            _ship.Transform.Position = _position;
            _ship.Transform.Rotation = SailingView.Rotation(_sideSpeed, _speed, _motion);
            var actor = _scenes.GetCurrentScene().GetActorGameEntity(0);
            actor.Transform.Position = _position;
            actor.GetComponent<ActorMovementController>().CancelMovement();
            if (_states.GetCurrentState() == GameState.Gameplay)
                UpdateCamera();
        }

        private void UpdateCamera()
        {
            Vector3 eye = SailingView.Eye(_position, _sideSpeed, _speed, _motion);
            // Row_Camera uses a horizontal 50-degree lens and locks to the ship
            // anchor. Apply this immediately after loading, before entry scripts
            // complete, as well as after each ordinary movement update.
            Vector3 target = _position;
            var camera = ServiceLocator.Instance.Get<CameraManager>();
            camera.SetManualView(eye, Quaternion.LookRotation(target - eye),
                CameraManager.HorizontalToVerticalFov(50, 4f / 3f));
        }

        private void Step(float turn)
        {
            GameScene scene = _scenes.GetCurrentScene();
            Tilemap map = scene.GetTilemap();
            var motion = new SailingState
            {
                X = _position.x,
                Y = _position.y,
                Z = _position.z,
                Health = _hp,
                Speed = _speed,
                SideSpeed = _sideSpeed,
                TargetSpeed = _targetSpeed,
                BankReboundDirection = _bankReboundDirection,
                Motion = _motion,
            };
            SailingStepResult result = SailingSimulation.Step(ref motion, turn, _shipSize.x, _shipSize.z, 1, _navigation, _random);
            // Ignore lateral bank corrections and vertical bobbing. Sample the actual
            // horizontal travel so the foam follows the boat even while shifting gears.
            Vector2 velocity = motion.Z > _position.z
                ? new Vector2(motion.X - _position.x, motion.Z - _position.z) * 60f
                : Vector2.zero;
            _position = new Vector3(motion.X, motion.Y, motion.Z);
            scene.WaterWake.Advance(_position, velocity, 1f / 60f);
            if (_hp != motion.Health)
            {
                _hp = motion.Health;
                UpdateStatus();
            }
            _speed = motion.Speed;
            _sideSpeed = motion.SideSpeed;
            _bankReboundDirection = motion.BankReboundDirection;
            _motion = motion.Motion;
            if (result == SailingStepResult.Sunk)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("船体损坏，返回本次航行起点。"));
                LoadSegment(_checkpoint);
                return;
            }
            if (!map.TryGetTile(_position, 0, out _))
                return;
            _ship.Transform.Position = _position;
            scene.GetActorGameEntity(0).Transform.Position = _position;
            if (result == SailingStepResult.Finished)
            {
                if (_callback == 0 || !_scripts.TryAddScript(_callback, false, out _ending))
                {
                    Stop();
                    return;
                }

                // The docking script may fade out before changing scenes. Keep the boat
                // and its camera in place until scene leave or completion of the script.
                _ready = false;
                UpdateHudVisibility();
                _states.TryGoToState(GameState.Cutscene);
                return;
            }
            if (result == SailingStepResult.Transfer && _segment < Segments.Length - 1)
            {
                LoadSegment(_segment + 1);
                return;
            }
            Vector2Int tilePosition = map.GetTilePosition(_position, 0);
            CollectChest(scene, tilePosition);
            CheckEncounter(scene);
        }

        private static void CollectChest(GameScene scene, Vector2Int tile)
        {
            // Native boat contact collects a small chest without starting a field interaction.
            var objects = ServiceLocator.Instance.Get<Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
            if (objects?.TryGetObjectOwnerId(0, tile.x, tile.y, out int owner) != true ||
                scene.GetSceneObject(owner) is not ChestObject chest)
                return;

            chest.CollectSmallChest();
        }

        private void CheckEncounter(GameScene scene)
        {
            foreach (var enemy in scene.GetAllActors().Values)
            {
                if (enemy.Info.Type != ActorType.CombatNpc || !enemy.IsActive)
                    continue;
                var entity = scene.GetActorGameEntity(enemy.Id);
                var action = entity.GetComponent<ActorActionController>();
                if (!_enemyRadii.TryGetValue(enemy.Id, out float radius))
                {
                    if (!_geometry.TryGetBounds(enemy, action, initial: true, out var initial))
                        continue;
                    radius = initial.Radius;
                    _enemyRadii.Add(enemy.Id, radius);
                }

                // CheckNPCFight tests a band around half the hull length in the XZ plane.
                Vector3 offset = entity.Transform.Position - _position;
                offset.y = 0;
                if (Mathf.Abs(offset.magnitude - _shipSize.z / 2) >= radius ||
                    !_geometry.TryGetBounds(enemy, action, initial: false, out var bounds) ||
                    !NativeActorInteractionGeometry.IsInCameraView(bounds, entity,
                        ServiceLocator.Instance.Get<CameraManager>().GetInteractionFrustumPlanes()))
                    continue;

                ServiceLocator.Instance.Get<Battle.BattleCoordinator>().StartSailingEncounter(enemy.Id);
                return;
            }
        }

        private bool CanControl => _running && _ready && !_loading &&
            _states.GetCurrentState() == GameState.Gameplay && !_states.IsDebugging;

        private void SetGear(int gear)
        {
            if (!CanControl || _gear == gear)
                return;
            _gear = gear;
            _targetSpeed = SailingSimulation.GearSpeed(gear);
            UpdateStatus();
        }

        private void ShiftGear(int delta)
        {
            if (!CanControl || delta == 0)
                return;
            if (_gear is not int current)
            {
                if (delta < 0)
                    SetGear(3);
                return;
            }
            SetGear(Math.Clamp(current + delta, 0, 3));
        }

        private void UpdateStatus()
        {
            string speedLabel = _gear is int gear ? GearLabels[gear] : "原速";
            _status.text = $"{(_segment < 2 ? "船·长江" : "船·海")} · 航段 {_segment + 1}/{Segments.Length} · 船体 {_hp}/1000 · {speedLabel}";
        }

        private void CreateHud()
        {
            _art = new NativeMenuArt(_resources);
            _hud = new GameObject("Sailing HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _hud.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            _hud.GetComponent<Canvas>().sortingOrder = 50;
            var scaler = _hud.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _hudRoot = MiniGameScreen.Rect("Controls", _hud.transform, new Vector2(800, 600), Vector2.zero);
            _status = Label("", new Vector2(0, 265), new Vector2(760, 50));
            Button turnLeft = Button("左舵", new Vector2(-310, -245), () => { });
            Button turnRight = Button("右舵", new Vector2(310, -245), () => { });
            var rudders = new MenuHighlightGroup();
            var left = turnLeft.gameObject.AddComponent<MiniGamePointer>();
            left.Directions = rudders;
            left.IsInputBlocked = () => !CanControl;
            left.Pressed = _ =>
            {
                if (CanControl)
                    _heldTurn = -1;
            };
            left.Released = ReleaseRudder;
            var right = turnRight.gameObject.AddComponent<MiniGamePointer>();
            right.Directions = rudders;
            right.IsInputBlocked = () => !CanControl;
            right.Pressed = _ =>
            {
                if (CanControl)
                    _heldTurn = 1;
            };
            right.Released = ReleaseRudder;
            for (int gear = 0; gear < GearLabels.Length; gear++)
            {
                int selected = gear;
                Button(GearLabels[gear], new Vector2(-150 + gear * 100, -245), () => SetGear(selected));
            }
            UpdateHudVisibility();
        }

        private TextMeshProUGUI Label(string text, Vector2 position, Vector2 size)
        {
            var label = MiniGameScreen.Rect(text, _hudRoot, size, position).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = 22;
            label.text = text;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        private Button Button(string text, Vector2 position, Action action)
        {
            var rect = MiniGameScreen.Rect(text, _hudRoot, new Vector2(90, 52), position);
            var image = rect.gameObject.AddComponent<Image>();
            var button = rect.gameObject.AddComponent<MenuTapButton>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var label = Label(text, Vector2.zero, new Vector2(90, 52));
            label.transform.SetParent(rect, false);
            label.fontSize = 18;
            NativeMenuSkin.ApplyButton(button, _art);
            button.onClick.AddListener(() =>
            {
                if (CanControl)
                {
                    action();
                }
            });
            return button;
        }

        internal void LateUpdate()
        {
            if (!_running || _loading)
                return;
            // Scripts and action changes can rebuild the proxy mesh after the sailing step.
            // Keep the entity for the minimap, but hide even newly created meshes before rendering.
            var actor = _scenes.GetCurrentScene()?.GetActorGameEntity(0);
            if (actor?.NativeObject is not GameObject root)
                return;
            root.GetComponentsInChildren(true, _playerRenderers);
            foreach (Renderer renderer in _playerRenderers)
            {
                if (!_hiddenPlayerRenderers.ContainsKey(renderer))
                    _hiddenPlayerRenderers.Add(renderer, renderer.enabled);
                renderer.enabled = false;
            }
        }

        private void RestorePlayerRenderers()
        {
            foreach (var pair in _hiddenPlayerRenderers)
                if (pair.Key != null)
                    pair.Key.enabled = pair.Value;
            _hiddenPlayerRenderers.Clear();
            _playerRenderers.Clear();
        }

        private void RestoreCamera()
        {
            Action restore = _restoreCamera;
            _restoreCamera = null;
            restore?.Invoke();
        }

        private void ClearShip()
        {
            if (_wakeScene != null)
            {
                _wakeScene.WaterWake = null;
                _wakeScene = null;
            }
            if (!_ship.IsNullOrDisposed())
            {
                _ship.GetComponent<PolyModelRenderer>()?.Dispose();
                _ship.Destroy();
            }
            _ship = null;
        }

        private void Stop()
        {
            _running = _ready = _wasDebugging = false;
            _heldTurn = _accumulator = 0;
            _ending = null;
            _player.RemoveControlLocker(_controlLock);
            RestoreCamera();
            RestorePlayerRenderers();
            ClearShip();
            if (_hud != null)
            {
                _hud.SetActive(false);
                Object.Destroy(_hud);
                _hud = null;
            }
            _art?.Dispose();
            _art = null;
        }

        private void ReleaseRudder()
        {
            _heldTurn = 0;
            _motion.ObserveRudder(0);
        }

        private void UpdateHudVisibility()
        {
            if (_hud != null)
                _hud.SetActive(CanControl);
        }

        internal void ClearHeldInputs()
        {
            ReleaseRudder();
            _accumulator = 0;
        }

        public void Execute(GameStateChangedNotification command)
        {
            ClearHeldInputs();
            UpdateHudVisibility();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            if (_loading)
                return;

            if (_segment == Segments.Length - 1 && _scripts.IsExecutingSceneLoad(_ending))
                _scenes.SceneLoadFinished += OnSeaDockLoaded;
            Stop();
        }

        private void OnSeaDockLoaded(bool loaded)
        {
            _scenes.SceneLoadFinished -= OnSeaDockLoaded;
            // M05 loads Penglai without fading out. M06 script 1601 positions
            // the dock camera only after moving the boat, then fades in.
            if (loaded && _scenes.GetCurrentScene()?.GetSceneInfo().Is("m06", "1") == true)
                ServiceLocator.Instance.Get<CameraManager>().CoverUntilScriptFade();
        }

        public void Execute(ResetGameStateCommand command) => Stop();
    }
}
#endif
