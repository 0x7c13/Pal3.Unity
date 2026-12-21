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
    using Color32 = UnityEngine.Color32;
    using Object = UnityEngine.Object;
    using Color = UnityEngine.Color;

    public sealed class SailingMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartSailingCommand>, ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>, ICommandExecutor<GameStateChangedNotification>
    {
        private static readonly (string City, string Room)[] Segments = { ("m04", "1"), ("m04", "2"), ("m05", "1"), ("m05", "2"), ("m05", "3") };
        private static readonly string[] GearLabels = { "一挡", "二挡", "三挡", "四挡" };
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
        private TextMeshProUGUI _routeLabel;
        private TextMeshProUGUI _healthLabel;
        private TextMeshProUGUI _speedLabel;
        private RectTransform _gearHint;
        private Image _healthBar;
        private readonly MiniGamePanel[] _gearFaces = new MiniGamePanel[GearLabels.Length];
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
                FitHud();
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
            _routeLabel.text = $"{(_segment < 2 ? "长江" : "海上")}   ·   航段 {_segment + 1}/{Segments.Length}";
            _healthLabel.text = $"船体 {_hp}/1000";
            _speedLabel.text = _gear is int gear ? GearLabels[gear] : "原速";
            _gearHint.gameObject.SetActive(!_gear.HasValue);
            for (int i = 0; i < _gearFaces.Length; i++)
                _gearFaces[i].SetGearSelected(_gear == i);

            // Row_UI warns when the hull reaches 400 out of 1000.
            _healthBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(_hp / 1000f), 1);
            _healthBar.color = _hp <= 400 ? new Color32(255, 115, 88, 255) : new Color32(80, 220, 190, 255);
            _healthLabel.color = _hp <= 400 ? new Color32(255, 151, 112, 255) : Color.white;
        }

        private void CreateHud()
        {
            _hud = new GameObject("Sailing HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _hud.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = _hud.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800, 600);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _hudRoot = MiniGameScreen.Rect("Controls", _hud.transform, new Vector2(800, 600), Vector2.zero);
            FitHud();
            CreateStatusBar();

            var rudders = new MenuHighlightGroup();
            CreateRudder("左舵", 80, -1, rudders);
            CreateRudder("右舵", 180, 1, rudders);
            for (int i = 0; i < GearLabels.Length; i++)
                CreateGearButton(i);

            _gearHint = MiniGameScreen.Rect("Gear hint", _hudRoot, new Vector2(204, 29), new Vector2(-134, 167));
            _gearHint.anchorMin = _gearHint.anchorMax = Vector2.right;
            MiniGamePanel.Add(_gearHint, MiniGamePanel.Style.Caption);
            Label(_gearHint, "换挡会减速，本段不可恢复", 0, 204, 14).color = new Color32(255, 231, 182, 255);
            UpdateHudVisibility();
        }

        private void FitHud()
        {
            var canvas = (RectTransform)_hud.transform;
            MiniGameScreen.FitToSafeArea(_hudRoot, canvas);
            float scale = _hudRoot.localScale.x;
            if (scale <= 0 || Screen.width <= 0 || Screen.height <= 0)
                return;

            // Anchor the controls to the safe corners without stretching the artwork.
            Vector2 available = canvas.rect.size / scale;
            Rect safe = Screen.safeArea;
            _hudRoot.sizeDelta = new Vector2(Mathf.Min(1424f, available.x * safe.width / Screen.width),
                available.y * safe.height / Screen.height);
        }

        private void CreateStatusBar()
        {
            // The expanded minimap starts 37 units below the safe top edge on a 4:3 display.
            var header = MiniGameScreen.Rect("Sailing status", _hudRoot, new Vector2(464, 28), new Vector2(0, -22));
            header.anchorMin = header.anchorMax = new Vector2(.5f, 1);
            MiniGamePanel.Add(header, MiniGamePanel.Style.Caption);
            _routeLabel = Label(header, "Route", -148, 160, 17);
            _healthLabel = Label(header, "Hull", 92, 134, 17);
            _speedLabel = Label(header, "Gear", 191, 64, 17);
            _speedLabel.color = new Color32(255, 221, 150, 255);
            var track = MiniGameScreen.Rect("Track", header, new Vector2(76, 7), new Vector2(-21, 0));
            var background = track.gameObject.AddComponent<Image>();
            background.raycastTarget = false;
            background.color = new Color32(58, 74, 96, 255);
            _healthBar = MiniGameScreen.Rect("Health", track, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
            _healthBar.rectTransform.anchorMin = Vector2.zero;
            _healthBar.rectTransform.anchorMax = Vector2.one;
            _healthBar.raycastTarget = false;
        }

        private TextMeshProUGUI Label(RectTransform parent, string text, float x, float width, int fontSize)
        {
            var rect = MiniGameScreen.Rect(text, parent, new Vector2(width, 28), new Vector2(x, 0));
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = fontSize;
            label.text = text;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }

        private void CreateRudder(string title, float x, int direction, MenuHighlightGroup rudders)
        {
            var rect = MiniGameScreen.Rect(title, _hudRoot, new Vector2(96, 70), new Vector2(x, 85));
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            var face = MiniGamePanel.Add(rect, MiniGamePanel.Style.Rudder, Vector2.right * direction);
            face.rectTransform.sizeDelta = new Vector2(-6, -10);
            CreateButton(rect, face, title, -direction * 9);
            var pointer = rect.gameObject.AddComponent<MiniGamePointer>();
            pointer.Directions = rudders;
            pointer.IsInputBlocked = () => !CanControl;
            pointer.Pressed = _ =>
            {
                if (CanControl)
                    _heldTurn = direction;
            };
            pointer.Released = ReleaseRudder;
        }

        private void CreateGearButton(int gear)
        {
            var position = new Vector2(-164 + gear % 2 * 88, 114 - gear / 2 * 58);
            var rect = MiniGameScreen.Rect(GearLabels[gear], _hudRoot, new Vector2(88, 58), position);
            rect.anchorMin = rect.anchorMax = Vector2.right;
            var face = _gearFaces[gear] = MiniGamePanel.Add(rect, MiniGamePanel.Style.Button);
            face.rectTransform.sizeDelta = new Vector2(-6, -8);
            CreateButton(rect, face, GearLabels[gear], 0).onClick.AddListener(() => SetGear(gear));
        }

        private Button CreateButton(RectTransform rect, MiniGamePanel face, string text, float offset)
        {
            // Keep the touch target larger than the visible face.
            rect.gameObject.AddComponent<Image>().color = Color.clear;
            var button = rect.gameObject.AddComponent<MenuTapButton>();
            button.targetGraphic = face;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            Label(rect, text, offset, 64, 18).color = new Color32(245, 249, 255, 255);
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
            _hudRoot = _gearHint = null;
            _routeLabel = _healthLabel = _speedLabel = null;
            _healthBar = null;
            Array.Clear(_gearFaces, 0, _gearFaces.Length);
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
