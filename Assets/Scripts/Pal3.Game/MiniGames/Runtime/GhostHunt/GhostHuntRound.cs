// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using GameBoxRect = Core.Primitives.GameBoxRect;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;
    using Engine.Extensions;
    using global::Pal3.MiniGames;
    using Scene;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    // One original NAV map, five rounds. Gameplay state is separate from the story actors.
    internal sealed partial class GhostHuntRound : IDisposable
    {
        private static readonly int[] Times = { 300, 240, 220, 200, 180 };
        private static readonly int[] Prices = { 350, 300, 500, 800, 800, 500, 2000, 1800, 2200 };
        private static readonly int[] Damage = { 10, 10, 15, 25, 15, 10, 40, 40, 50 };
        private static readonly int[] Radii = { 9, 9, 9, 9, 9, 6, 6, 9, 9 };
        private static readonly int[] Models = { 1, 3, 2, 5, 4, 6, 7, 8, 9 };
        private static readonly int[] PropPrices = { 0, 200, 300, 500, 800 };
        private static readonly string[] Names = { "蓝撞木", "飞枪", "红撞木", "滚石", "刺阱", "油瓶", "火药桶", "白落石", "红落石" };
        private static readonly string[] Props = { "血咒", "纸钱", "火折子", "捕兽夹", "镜子" };
        private readonly MiniGameScreen _screen;
        private readonly IMiniGameEconomy _inventory;
        private readonly MiniGameGhostProgress _progress;
        private readonly MiniGameModelStage _stage;
        private readonly GhostHuntBossEmoteOwner _bossEmote;
        private readonly Tilemap _map;
        private GhostHuntGeometry.OwnerGrid _owners;
        private readonly GhostHuntGeometry.Wall[] _walls;
        private readonly Dictionary<int, GhostHuntGeometry.Box> _modelBounds = new();
        private readonly List<Vector2Int> _free = new();
        private readonly HashSet<Vector2Int> _blocked = new();
        private readonly List<Trap> _traps = new();
        private readonly List<Ghost> _ghosts = new();
        private readonly List<Bait> _bait = new();
        private readonly List<FixedTrap> _fixed = new();
        private readonly MiniGameModelStage.Character _player;
        private readonly float _playerRadius;
        private GameObject _cursor;
        private int _cursorType;
        private readonly TextMeshProUGUI _facing;
        private readonly TextMeshProUGUI _selection;
        private readonly TextMeshProUGUI _hint;
        private readonly TextMeshProUGUI _useLabel, _startLabel;
        private readonly Button _use, _start, _delete, _buy, _mode, _forfeit;
        private int _level, _selected, _prop, _trapSpend, _propSpend, _hp, _bossHp, _combo, _totalCombo;
        // Wallet refunds track net debits independently of native Edit+74,
        // whose reward accounting intentionally retains canceled purchases.
        private int _refundableTrapSpend;
        private float _time, _elapsed, _lastHit, _mirror;
        private bool _aimOnly;
        private bool _editing, _finished, _won, _propsMode, _disposed;
        private readonly GhostHuntResultFlow _result;
        private readonly Action _completeAllClear;
        private readonly Button[] _buttons;
        private readonly Button _previous, _next, _leave, _turn, _up, _down, _left, _right;
        private float _touchWidth;
        private bool _confirmEditingExit;
        private int _lastConfirmationFrame = int.MinValue;
        private ResultRequest _resultRequest;
        private double _manualUiClock, _choiceOpenedAt;
        private bool _choiceReady;
        private int _choiceArmedFrame = int.MinValue;

        private bool HasChoice => _confirmEditingExit || _result.Stage is GhostHuntResultStage.ContinueChoice or GhostHuntResultStage.RetryChoice;

        private double UiClock => _screen.IsManual ? _manualUiClock : Time.realtimeSinceStartupAsDouble;

        private bool ChoiceAcceptsInput => _choiceReady && _screen.InputFrame != _choiceArmedFrame;

        private enum ResultRequest
        {
            None, Primary, Alternate, Cancel, DiscardCash
        }

        private bool AcceptsCallbacks => !_disposed && _screen.IsOpen;

        private bool CanControlPlayer => !_editing && !_finished && !_confirmEditingExit &&
            !_fixedControls && _nativePlayerActorEnabled;

        private bool ConsumedResultInput => !_screen.IsManual && _screen.InputFrame == _lastConfirmationFrame;

        private int _pendingProp = -1;
        private float _throwRemaining;
        private Vector3 _startPosition;
        private Vector3 _position, _aim = Vector3.forward;
        private Vector3? _destination;
        private Vector2Int[] _playerPath = Array.Empty<Vector2Int>();
        private int _playerNode;

        internal GhostHuntRound(MiniGameScreen screen, IMiniGameEconomy inventory, MiniGameGhostProgress progress,
            int? startingLevel = null, ScnObjectInfo[] nativeInitialFixedObjects = null)
        {
            _screen = screen;
            _frameShadow = screen.Context.GhostFrameShadow;
            _inventory = inventory;
            _progress = progress;
            _completeAllClear = screen.Context.BeginGhostAllClear?.Invoke();
            _result = new GhostHuntResultFlow(inventory, level =>
            {
                _progress.LastWonLevel = level;
                screen.Context.GhostLevelWon?.Invoke(level);
            }, CompleteAllClear);
            screen.IgnorePointerPress = () => HasChoice && !ChoiceAcceptsInput;
            screen.Board.sizeDelta = new Vector2(760, 324);
            screen.Board.anchoredPosition = new Vector2(0, 18);
            _stage = new MiniGameModelStage(screen);
            try
            {
                _stage.MountScene("y01.cpk");
                _stage.AddPol(@"y01.cpk\1\1.pol");
                NavFile navigation = screen.Resources.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath("y01", "1"));
                _map = new Tilemap(navigation);
                _navProjection = new GhostHuntNavProjection(navigation);
                _nativePropUsePoint = () => ProjectNativePropTarget(CurrentPropNdc());
                screen.PrepareInput = PreparePropInput;
                ScnFile scn = screen.Resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("y01", "1"));
                _nativeQuerySceneInfo = scn.SceneInfo;
                _walls = GhostHuntGeometry.ReadWalls(scn, _map);
                _absoluteClock = Engine.Services.GameTimeProvider.Instance.TimeSinceStartup;
                IEnumerable<ScnObjectInfo> fixedObjects = nativeInitialFixedObjects ??
                    scn.ObjectInfos.Where(obj => (int)obj.Type is 57 or 58).ToArray();
                foreach (ScnObjectInfo obj in fixedObjects.Select(State.NativeObjectInfo.Copy))
                {
                    string path = FileConstants.GetGameObjectModelFileVirtualPath(obj.Name);
                    GameObject model = _stage.AddPol(path);
                    model.transform.position = obj.GameBoxPosition.ToUnityPosition();
                    model.transform.rotation = Quaternion.Euler(0, -obj.GameBoxYRotation, 0);
                    Vector3 target = _map.GetWorldPosition(new Vector2Int(obj.Parameters[3], obj.Parameters[4]), 0);
                    target.y = 0;
                    _fixed.Add(new FixedTrap
                    {
                        Info = obj,
                        Model = model,
                        Target = target,
                        Bounds = GhostHuntGeometry.ReadPol(screen.Resources.GetGameResourceFile<PolFile>(path))
                    });
                }
                var layer = _map.GetLayer(0);
                for (int y = 0; y < layer.Height; y++)
                    for (int x = 0; x < layer.Width; x++)
                    {
                        var tile = new Vector2Int(x, y);
                        if (_map.TryGetTile(tile, 0, out NavTile info) && info.IsWalkable() && info.DistanceToNearestObstacle >= 3)
                            _free.Add(tile);
                    }
                _player = _stage.AddCharacter("101", "c01", null);
                _playerPose = new GhostHuntActorPose(NativeGroundHeight);
                var playerStanding = GhostHuntGeometry.ReadActor(_player.Model);
                _playerRadius = GhostHuntGeometry.StandingRadius(playerStanding);
                _nativePlayerAiRadius = GhostHuntAiMath.StandingRadius(playerStanding.NativeSize.x, playerStanding.NativeSize.z);
                _cursor = _stage.AddPol(@"basedata.cpk\object\ZG\JG01.POL");
                _facing = screen.Label("朝向", screen.Board, new Vector2(80, 25), Vector2.zero, 17);
                _facing.color = Color.green;
                _selection = screen.Label("", screen.Root, new Vector2(740, 30), new Vector2(0, -164), 17);
                _hint = screen.Label("", screen.Board, new Vector2(740, 52), new Vector2(0, 136), 16);
                _propCursor = screen.Label("+", screen.Board, new Vector2(24, 24), Vector2.zero, 24);
                _propCursor.color = Color.yellow;
                _propCursor.gameObject.SetActive(false);
                _bossEmote = new GhostHuntBossEmoteOwner(screen, _stage);
                _use = screen.Button("布置 · A", new Vector2(-210, -210), PrimaryFromButton, 135);
                _useLabel = _use.GetComponentInChildren<TextMeshProUGUI>();
                _start = screen.Button("开始 · X", new Vector2(-60, -210), Next, 135);
                _startLabel = _start.GetComponentInChildren<TextMeshProUGUI>();
                _delete = screen.Button("拆除退款", new Vector2(90, -210), Delete, 135);
                _buy = screen.Button("购买 · Y", new Vector2(240, -210), Buy, 135);
                _previous = screen.Button("上种 · LB", new Vector2(-290, -266), () => Select(-1), 125);
                _next = screen.Button("下种 · RB", new Vector2(-150, -266), () => Select(1), 125);
                _mode = screen.Button("机关 / 道具", new Vector2(0, -266), ToggleEditingMode, 150);
                _leave = screen.Button("离开 · B", new Vector2(290, -266), Leave, 125);
                _forfeit = screen.Button("放弃本次现金 · Y", new Vector2(160, -266), () => QueueResult(ResultRequest.DiscardCash), 155);
                _forfeit.gameObject.SetActive(false);
                _up = screen.DirectionButton("↑", new Vector2(-300, -48), Vector2.up);
                _down = screen.DirectionButton("↓", new Vector2(-300, -128), Vector2.down);
                _left = screen.DirectionButton("←", new Vector2(-340, -88), Vector2.left);
                _right = screen.DirectionButton("→", new Vector2(-260, -88), Vector2.right);
                _turn = screen.Button("转向 / 瞄准", new Vector2(285, -124), () =>
                {
                    if (_editing)
                        RotateAim();
                    else
                        _aimOnly = !_aimOnly;
                    _hint.text = _editing ? "按所示朝向布置机关。" : _aimOnly ? "点击地面选择投掷位置，再按使用。" : "点击地面行走。";
                }, 160);
                screen.Point = point =>
                {
                    if (!AcceptsCallbacks)
                        return;
                    if (_finished || _confirmEditingExit)
                    {
                        if (!_confirmEditingExit && _result.Stage is not (GhostHuntResultStage.ContinueChoice or GhostHuntResultStage.RetryChoice))
                            QueueResult(ResultRequest.Primary);
                        return;
                    }
                    if (InTouchShop || !_editing && !CanControlPlayer)
                        return;
                    if (!_editing && _aimOnly)
                    {
                        SelectVirtualPropCursor(point);
                        return;
                    }
                    if (_stage.GroundPoint(point, out Vector3 world, _position.y))
                    {
                        if (!_map.IsTilePositionInsideTileMap(_map.GetTilePosition(world, 0), 0))
                            return;
                        _stage.GroundPoint(point, out world, Ground(world).y);
                        if (!_editing && !Walkable(world))
                            return;
                        if (_editing)
                        {
                            _position = Ground(ClampEditingPosition(world));
                            UpdatePendingPlacementDirection(_position);
                        }
                        else
                            SetDestination(world);
                    }
                };
                screen.Primary = Primary;
                screen.Cancel = Leave;
                screen.Closing = interrupted => { if (!interrupted) RefundEditing(); };
                screen.Tick = Tick;
                _buttons = screen.Root.GetComponentsInChildren<Button>(true);
                if (Application.isMobilePlatform)
                    ApplyTouchLayout(Screen.safeArea.size);
                Begin(screen.Options.GhostStartingLevel >= 0 ? screen.Options.GhostStartingLevel :
                    startingLevel ?? (progress.LastWonLevel < 0 ? 0 : progress.LastWonLevel == 4 ? 1 : progress.LastWonLevel + 1));
            }
            catch
            {
                _bossEmote?.Dispose();
                ClearNativeMirror();
                _stage.Dispose();
                throw;
            }
        }

        private bool InTouchShop => _touchWidth > 0 && _editing && _propsMode;

        private string Caption(string touch, string desktop) => _touchWidth > 0 ? touch : desktop;

        private string PlayingHint => Caption("点地面行走，点瞄准后选落点，再按使用。", "方向移动 · A 使用道具 · LB/RB 换道具 · 右摇杆瞄准 · 点击地面行走");

        private string EditingHint => _touchWidth > 0
            ? "点地面选位置，按“布置”后依提示确认。\n血咒引开游魂，火折子引燃机关。"
            : "方向移动 · A/空格布置 · X/Tab开始 · Start切换机关/道具\nR/按钮转向 · Select/Delete拆除 · 血咒引开游魂，火折子引燃机关";

        // FitToSafeArea already centers and scales the 800 x 600 root. Use the
        // extra landscape width for thumb controls, keeping the 16:9 projection
        // identical for rendering, ground picking and the virtual prop cursor.
        internal void ApplyTouchLayout(Vector2 safeSize)
        {
            if (safeSize.x <= 0 || safeSize.y <= 0)
                return;
            float width = Mathf.Clamp(600f * safeSize.x / safeSize.y, 800f, 1280f);
            if (Mathf.Approximately(width, _touchWidth))
                return;
            bool enteringTouch = _touchWidth == 0;
            _touchWidth = width;
            float edge = width * .5f - 92f;
            float viewWidth = Mathf.Min(880f, width - 16f);
            var size = new Vector2(viewWidth, viewWidth * 9f / 16f);
            _screen.Board.sizeDelta = size;
            // Leave the top strip free for the optional performance overlay.
            _screen.Board.anchoredPosition = new Vector2(0, -14);
            _stage.ResizeView(size);
            _screen.Title.gameObject.SetActive(false);
            Place(_screen.Status, new Vector2(0, 255), new Vector2(width - 20, 40), 22);
            Place(_selection, new Vector2(0, -280), new Vector2(width - 350, 38), 21);
            Place(_hint, new Vector2(0, size.y * .5f - 36), new Vector2(width - 380, 70), 19);

            PlaceButton(_leave, -edge, 203, caption: "离开");
            PlaceButton(_delete, -edge, 123);
            PlaceButton(_mode, -edge, 43);
            PlaceButton(_start, edge, 203);
            // On touch the primary button buys the displayed prop. A second
            // shortcut could buy a hidden selection while placing traps.
            _buy.gameObject.SetActive(false);
            if (enteringTouch)
            {
                if (_confirmEditingExit || _finished)
                    ShowResult();
                else if (_editing)
                {
                    _startLabel.text = "开始";
                    RefreshTouchEditingControls();
                }
                else
                    _hint.text = PlayingHint;
            }
            PlaceButton(_turn, edge, -50);
            PlaceButton(_use, edge, -141);
            PlaceButton(_previous, -edge, -257, caption: "上一种");
            PlaceButton(_next, edge, -257, caption: "下一种");
            PlaceButton(_forfeit, 0, -153, 220, caption: "放弃本次现金");

            float pad = 126 - width * .5f;
            PlaceButton(_up, pad, -32, 76);
            PlaceButton(_down, pad, -182, 76);
            PlaceButton(_left, pad - 78, -107, 76);
            PlaceButton(_right, pad + 78, -107, 76);

            static void PlaceButton(Button button, float x, float y, float w = 164, string caption = null)
            {
                var rect = (RectTransform)button.transform;
                rect.anchoredPosition = new Vector2(x, y);
                rect.sizeDelta = new Vector2(w, 72);
                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (caption != null)
                    label.text = caption;
                Place(label, Vector2.zero, rect.sizeDelta - new Vector2(8, 4), w == 76 ? 30 : 22);
            }

            static void Place(TextMeshProUGUI label, Vector2 position, Vector2 size, float font)
            {
                label.rectTransform.anchoredPosition = position;
                label.rectTransform.sizeDelta = size;
                label.fontSize = font;
            }
        }

        private Vector3 Ground(Vector3 position) => _map.GetWorldPosition(_map.GetTilePosition(position, 0), 0);

        private bool Walkable(Vector3 position) => _map.TryGetTile(position, 0, out NavTile tile) && tile.IsWalkable();

        private void Begin(int level)
        {
            _nativeAiGeneration++;
            _nativeBossEmote = null;
            _bossEmote.UnbindBoss();
            _placingTrap = null;
            foreach (Trap trap in _traps)
                _stage.Remove(trap.Model);
            foreach (Ghost ghost in _ghosts)
                _stage.Remove(ghost.Actor.Root);
            ClearNativeProps();
            BeginNativeMirror();
            _traps.Clear();
            _ghosts.Clear();
            _bait.Clear();
            RebuildOwners();
            _level = level;
            _editing = true;
            _finished = _won = _propsMode = _confirmEditingExit = false;
            _resultRequest = ResultRequest.None;
            _result.Begin(level);
            _choiceReady = false;
            ShowGameplayControls();
            _selected = _prop = _trapSpend = _propSpend = _refundableTrapSpend = 0;
            _aimOnly = false;
            MiniGameModelStage.SetVisible(_cursor, true);
            _hp = _screen.Options.GhostPlayerHealth;
            _bossHp = _screen.Options.GhostBossHealth;
            _combo = _totalCombo = 1;
            _lastHit = -10;
            _elapsed = _mirror = _throwRemaining = 0;
            _pendingProp = -1;
            _time = Times[level] * _screen.Options.GhostTimeScale;
            // 51669D prepares templates only; actual birth and start draws
            // belong to 516FEE, after the player confirms Start.
            PrepareNativeSpawnTemplates();
            MiniGameModelStage.SetVisible(_player.Root, false);
            BeginRecovery();
            foreach (FixedTrap trap in _fixed)
            {
                trap.Busy = trap.Started = false;
                trap.CompletedAt = FixedTrapReadyTimestamp;
            }
            SetNativeFrameInput(true);
            _fixedCamera = null;
            ClearDestination();
            Render(0);
        }

        private void Select(int direction)
        {
            if (_finished)
                return;
            if (_editing && !_propsMode)
            {
                _selected = (_selected + direction + 9) % 9;
                DiscardPendingPlacementOnTypeChange();
            }
            else
            {
                _prop = (_prop + direction + 5) % 5;
                if (_editing)
                    RefreshTouchEditingControls();
            }
        }

        private void ToggleEditingMode()
        {
            if (!AcceptsCallbacks || ConsumedResultInput || !_editing || _finished || _confirmEditingExit)
                return;
            if (!_propsMode && _placingTrap != null)
            {
                CancelPendingPlacement();
                if (_placingTrap != null)
                    return;
            }
            _propsMode = !_propsMode;
            RefreshTouchEditingControls();
        }

        private void RefreshTouchEditingControls()
        {
            if (_touchWidth == 0)
                return;
            // Blood curse draws from HP during play and has no shop item.
            _use.gameObject.SetActive(!_propsMode || _prop != 0);
            _turn.gameObject.SetActive(!_propsMode);
            _delete.gameObject.SetActive(!_propsMode);
            ShowDirections(!_propsMode);
            if (_placingTrap == null)
                _hint.text = _propsMode ? "点上一种或下一种切换道具。" : EditingHint;
        }

        private void ShowDirections(bool visible)
        {
            _up.gameObject.SetActive(visible);
            _down.gameObject.SetActive(visible);
            _left.gameObject.SetActive(visible);
            _right.gameObject.SetActive(visible);
        }

        private void Primary()
        {
            if (!AcceptsCallbacks || ConsumedResultInput)
                return;
            if (_finished || _confirmEditingExit)
            {
                QueueResult(ResultRequest.Primary);
                return;
            }
            if (_editing)
            {
                if (_propsMode)
                {
                    Buy();
                    return;
                }
                if (ConfirmPendingPlacement())
                    return;
                if (_fixed.Count + _traps.Count >= byte.MaxValue || !PlacementAllowed(_position))
                    return;
                if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), -Prices[_selected]))
                {
                    _hint.text = "金钱不足。可利用原场景的免费机关。";
                    return;
                }
                Vector2 stick = _screen.Input.Aim;
                if (stick.sqrMagnitude > .1f)
                    _aim = new Vector3(stick.x, 0, stick.y).normalized;
                _trapSpend += Prices[_selected];
                _refundableTrapSpend += Prices[_selected];
                string path = $@"basedata.cpk\object\ZG\JG{Models[_selected]:00}." + (_selected == 4 ? "CVD" : "POL");
                MiniGameModelStage.NativeCvd cvd = _selected == 4 ? _stage.AddNativeCvd(path) : null;
                GameObject model = cvd?.Root ?? _stage.AddPol(path);
                model.transform.position = Ground(_position);
                if (_selected is 7 or 8)
                    model.transform.position += Vector3.up * 10;
                var trap = new Trap
                {
                    Type = _selected,
                    Model = model,
                    Position = model.transform.position,
                    Direction = _aim,
                    Cvd = cvd,
                    Bounds = TrapBounds(_selected, path),
                    XRotation = _selected <= 3 ? 90 : 0
                };
                Vector2Int placement = _map.GetTilePosition(trap.Position, 0);
                trap.InfoRect = new GameBoxRect(placement.x - 1, placement.y - 1, placement.x + 1, placement.y + 1);
                ApplyTrapRotation(trap);
                _traps.Add(trap);
                BeginPlacement(trap);
                return;
            }
            UseProp();
        }

        private void Delete()
        {
            DeleteTrapInEditing();
        }

        private void Buy()
        {
            if (!AcceptsCallbacks || ConsumedResultInput)
                return;
            if (_finished || _confirmEditingExit)
            {
                if (_result.Stage == GhostHuntResultStage.CashOverflow)
                    QueueResult(ResultRequest.DiscardCash);
                return;
            }
            if (!_editing || _prop == 0 || (_touchWidth > 0 && !_propsMode))
                return;
            if (_inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6701 + _prop] = 1 }, -PropPrices[_prop]))
                _propSpend += PropPrices[_prop];
            else
                _hint.text = "金钱不足或该道具持有已满。";
        }

        private void Next()
        {
            if (!AcceptsCallbacks || ConsumedResultInput)
                return;
            if (_finished || _confirmEditingExit)
            {
                QueueResult(ResultRequest.Alternate);
                return;
            }
            if (!_editing)
                return;
            // The original Start accepts an unfinished placement as it stands.
            // It neither confirms its D4 region nor cancels/refunds the object.
            _placingTrap = null;
            StartNativeGhostActors();
            _editing = false;
            MiniGameModelStage.SetVisible(_player.Root, true);
            Ghost boss = _ghosts.FirstOrDefault(ghost => ghost.Type == 0);
            if (boss != null)
            {
                _bossEmote.BindBoss(boss.Actor, () => boss.Pose.Render, () => boss.Recovery.ActorEnabled);
                int generation = _nativePropGeneration; // Begin/Dispose invalidate both owned actor banks.
                _nativeBossEmote = actor =>
                {
                    if (AcceptsCallbacks && generation == _nativePropGeneration && ReferenceEquals(actor, boss))
                        _bossEmote.ShowBossDizzy();
                };
            }
            _propsMode = true;
            _start.gameObject.SetActive(false);
            _delete.gameObject.SetActive(false);
            _buy.gameObject.SetActive(false);
            _mode.gameObject.SetActive(false);
            _use.gameObject.SetActive(true);
            _turn.gameObject.SetActive(true);
            ShowDirections(true);
            ClearDestination();
            _hint.text = PlayingHint;
            MiniGameModelStage.SetVisible(_cursor, false);
        }

        private void ClearDestination()
        {
            _destination = null;
            _playerPath = Array.Empty<Vector2Int>();
            _playerNode = 0;
        }

        private void SetDestination(Vector3 target)
        {
            if (!CanControlPlayer)
                return;
            _destination = target;
            _playerPath = _map.FindPathToTilePositionThreadSafe(_map.GetTilePosition(_position, 0), _map.GetTilePosition(target, 0), 0, _blocked, true);
            _playerNode = 0;
            if (_playerPath.Length == 0)
                _destination = null;
        }

        private Vector3 Move(Vector3 position, Vector3 target, float speed, float delta)
        {
            target.y = position.y;
            Vector3 proposed = Vector3.MoveTowards(position, target, speed * delta);
            if (Walkable(proposed))
                return new Vector3(proposed.x, Ground(proposed).y, proposed.z);
            Vector3 x = new(proposed.x, position.y, position.z);
            Vector3 z = new(position.x, position.y, proposed.z);
            return Walkable(x) ? x : Walkable(z) ? z : position;
        }

        private void UseProp()
        {
            UseNativePropFromOwner();
        }

        internal static int BossHealthAfterHit(int health, int damage, int combo, bool chained) =>
            Math.Max(0, (int)(health - (chained ? damage * (1 + combo * (double).1f) : damage)));

        private void Hit(Ghost ghost, int damage, bool direct = false)
        {
            if (direct)
            {
                if (!_recovery.DirectTrap(ghost.Recovery))
                    return;
            }
            else
                _recovery.AreaActor(ghost.Recovery);
            if (ghost.Type != 0)
                return;
            bool chained = _elapsed - _lastHit < 3;
            if (chained)
            {
                _combo++;
                _totalCombo++;
            }
            else
                _combo = 1;
            _bossHp = BossHealthAfterHit(_bossHp, damage, _combo, chained);
            _lastHit = _elapsed;
            //51753E runs only for an accepted direct trap hit on a surviving
            //Boss. This route has no extra playerHP gate or area-hit emote.
            if (direct && _bossHp > 0)
                _nativeBossEmote?.Invoke(ghost);
        }

        private void Area(Vector3 position, float radius, int damage, bool player)
        {
            // Both native CG range consumers use normalCount as their bound
            // over the Boss-first scene array, excluding the final ordinary ghost.
            if (player && Vector3.Distance(position, _playerPose.Render.ToUnityPosition()) <= radius)
                _recovery.RangePlayer(() => StartPlayerHurt(damage));
            for (int i = 0; i < _ghosts.Count - 1; i++)
                if (Vector3.Distance(position, _ghosts[i].Pose.Render.ToUnityPosition()) <= radius)
                    Hit(_ghosts[i], damage);
        }

        private void Step(float delta)
        {
            if (!_editing)
            {
                //517F9A..FA5: gameover disables input atB on every callback.
                //It does not suppress the laterH actor/object update.
                if (_finished)
                    SetNativeFrameInput(false);
                ConsumeTrapImpacts();
            }
            AdvanceRecovery(delta);
            bool playing = !_editing && !_finished && !_confirmEditingExit;
            if (playing)
            {
                if (!_fixedControls)
                {
                    // Native RoleCtrl's registered-owner update is D-phase,
                    // after control/player gates and before H contact queries.
                    if (_recovery.Player.Present)
                        _screen.Context.UpdateGhostInteractionRegistry?.Invoke(_screen);
                    if (_nativePlayerActorEnabled)
                    {
                        Vector2 input = _screen.Direction;
                        if (_throwRemaining > 0 || _player.Action == "z05" && !_player.Completed)
                            ClearDestination();
                        else if (input.sqrMagnitude > .01f)
                        {
                            ClearDestination();
                            Vector3 movement = new(input.x, 0, input.y);
                            SetPlayerMovementPosition(Move(_position, _position + movement, 10, delta));
                        }
                        else if (_destination.HasValue && _playerNode < _playerPath.Length)
                        {
                            Vector3 next = _map.GetWorldPosition(_playerPath[_playerNode], 0);
                            next.y = _position.y;
                            SetPlayerMovementPosition(Move(_position, next, 10, delta));
                            if (Vector3.Distance(_position, next) < .15f)
                                _playerNode++;
                            if (_playerNode >= _playerPath.Length)
                                ClearDestination();
                        }
                    }
                    else
                        ClearDestination();
                }
                else
                    ClearDestination();
                // Native outcome checks precede this update's object actions.
                if (_bossHp <= 0 || _hp <= 0 || _time <= 0)
                    Finish(_bossHp <= 0);
                _time = Math.Max(0, _time - delta);
            }
            if (!_editing)
            {
                AdvanceNativePropPhaseF(delta);
                AdvanceNativeProps(delta);
            }
            _elapsed += delta;
            _sceneClock += delta;
            foreach (Ghost ghost in _ghosts)
                AdvanceNativeGhost(ghost, delta);
            // Native editing skips global-player Update as well as Render.
            if (!_editing)
            {
                PreparePlayerModel();
                if (_nativePlayerActorEnabled)
                    _player.Sample(delta);
                _throwRemaining = _player.Action == "z10" && !_player.Completed ? _player.Duration - _player.PlaybackTime : 0;
            }
            foreach (FixedTrap trap in _fixed)
                AdvanceFixedAction(trap, delta);
            foreach (Trap trap in _traps)
            {
                AdvanceTrapAction(trap, delta);
                if (trap.Active)
                {
                    trap.Cvd?.Advance(delta);
                }
            }
            if (playing && !_fixedControls && !_finished)
                ScanTrapContacts();
            _stage.AdvanceNativeEffects(delta);
        }

        private void Tick(float delta)
        {
            if (!AcceptsCallbacks)
                return;
            _bossEmote.AdvanceUi(delta);
            _manualUiClock += delta;
            _absoluteClock += delta;
            var input = _screen.Input;
            if (_finished || _confirmEditingExit)
            {
                if (_finished)
                {
                    _result.Advance(delta);
                }
                Step(delta);
                AdvanceResult(input);
                if (AcceptsCallbacks)
                    Render(delta);
                return;
            }
            if (input.Previous)
                Select(-1);
            if (input.Next)
                Select(1);
            if (input.Alternate)
                Next();
            if (input.Buy)
                Buy();
            if (input.Rotate && !InTouchShop)
                RotateAim();
            if (input.Delete && !InTouchShop)
                Delete();
            if (input.Toggle && _editing)
                ToggleEditingMode();
            if (!_editing && input.Secondary)
                UseProp();
            if (_editing && !_finished && !InTouchShop)
            {
                Vector2 aim = input.Aim;
                if (aim.sqrMagnitude > .1f)
                    _aim = new Vector3(aim.x, 0, aim.y).normalized;
                _position = MoveEditingCursor(_position, _screen.Direction, Math.Min(delta, .05f));
                UpdatePendingPlacementDirection(_position);
            }
            Step(delta);
            Render(delta);
        }

        private void Render(float delta)
        {
            if (!_editing)
            {
                MiniGameModelStage.SetVisible(_player.Root, _nativePlayerActorEnabled);
                _player.Root.transform.position = _playerPose.Render.ToUnityPosition();
                // Raw playing heading has its own lifetime. In particular the
                // first Render must not roundtrip an inherited unwrapped yaw.
                _player.Root.transform.rotation = Quaternion.Euler(0f, -_nativePlayerYaw, 0f);
            }
            RenderPropCursor();
            if (_editing && _cursorType != _selected)
            {
                _stage.Remove(_cursor);
                string path = $@"basedata.cpk\object\ZG\JG{Models[_selected]:00}." + (_selected == 4 ? "CVD" : "POL");
                _cursor = _selected == 4 ? _stage.AddCvd(path) : _stage.AddPol(path);
                _cursorType = _selected;
            }
            MiniGameModelStage.SetVisible(_cursor, _editing && !_propsMode);
            _facing.gameObject.SetActive(_editing && !_propsMode);
            _cursor.transform.position = Ground(_position);
            if (_selected is 7 or 8)
                _cursor.transform.position += Vector3.up * 10;
            _cursor.transform.rotation = Quaternion.LookRotation(_aim);
            foreach (Ghost ghost in _ghosts)
            {
                SyncGhostVisibility(ghost);
                ghost.Actor.Root.transform.position = ghost.Pose.Render.ToUnityPosition();
            }
            Vector3 cameraTarget = _fixedCamera ?? _position;
            RenderNativeMirror();
            // Native CG_Scene rotates RoleCameraCtrl yaw by 3.14 over five
            // seconds, with linear interpolation and unchanged pitch.
            Vector3 cameraOffset = Quaternion.Euler(0, -3.14f * Mathf.Rad2Deg * _result.CameraFraction, 0) * new Vector3(0, 38, -24);
            _stage.Render(cameraTarget + cameraOffset, cameraTarget, 52);
            CaptureNativeGhostVisibility();
            _bossEmote.CaptureAfterActorRender();
            if (_editing && !_propsMode)
                PositionLabel(_facing, _position + _aim * 3);
            if (!_finished && !_confirmEditingExit)
            {
                _screen.Status.text = $"第 {_level + 1}/5 档 · 精 {_hp}/{_screen.Options.GhostPlayerHealth} · 龙葵 {_bossHp}/{_screen.Options.GhostBossHealth} · {Mathf.CeilToInt(_time)} 秒 · 金钱 {_inventory.GetTotalMoney()}";
                _selection.text = _editing && !_propsMode ? $"{Names[_selected]} · {Prices[_selected]}文 · 已布置 {_traps.Count}/247" :
                    _touchWidth > 0 && _prop == 0 ? $"血咒 · 每次消耗 1 点精 · 可用 {Math.Max(0, _hp - 1)} 次" :
                    $"{Props[_prop]} · 持有 {(_prop == 0 ? Math.Max(0, _hp - 1) : _inventory.GetQuantity(6701 + _prop))} · 售价 {PropPrices[_prop]}文";
                _useLabel.text = !_editing ? Caption("使用", "使用 · A") :
                    _propsMode ? Caption("购买", "购买 · A") : Caption("布置", "布置 · A");
            }
        }

        private void PositionLabel(TextMeshProUGUI label, Vector3 position)
        {
            bool visible = _stage.Project(position, out Vector2 point);
            label.gameObject.SetActive(visible);
            label.rectTransform.anchoredPosition = point * _screen.Board.sizeDelta;
        }

        private void Finish(bool won)
        {
            if (!AcceptsCallbacks || _finished)
                return;
            _finished = true;
            _lastConfirmationFrame = _screen.InputFrame;
            _won = won;
            //517AA3 /517C12: E also disables input immediately when the
            //new outcome is detected, before this same callback reachesH.
            SetNativeFrameInput(false);
            ApplyRecoveryOutcome(won);
            _result.Complete(won, Reward());
            if (HasChoice)
                OpenChoice();
            _resultRequest = ResultRequest.None;
            ShowResult();
        }

        private int Reward() => Math.Max(0, (6 + 2 * _level) * 5000 + (int)_time * 40 + (_totalCombo - 1) * 700 + 36000 - _trapSpend - _propSpend);

        private void CompleteAllClear()
        {
            if (!AcceptsCallbacks)
                return;
            if (_completeAllClear != null)
                _completeAllClear();
            else
            {
                // A detached editor owns only its sandbox progress/economy.
                // Formal play always uses the title manager's independent bit27.
                if (!_progress.PrizeClaimed && _inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6617] = 1 }))
                    _inventory.NotifyItemGranted(6617, 1);
                _screen.Context.TaskCompleted?.Invoke("041");
            }
            _progress.PrizeClaimed = true;
        }

        private void OpenChoice()
        {
            _choiceOpenedAt = double.NaN;
            _choiceReady = false;
            _choiceArmedFrame = int.MinValue;
        }

        private void QueueResult(ResultRequest request)
        {
            if (AcceptsCallbacks && !ConsumedResultInput && (!HasChoice || ChoiceAcceptsInput))
                _resultRequest = request;
        }

        private void AdvanceResult(MiniGameInput input)
        {
            ResultRequest request = _resultRequest;
            _resultRequest = ResultRequest.None;
            if (_screen.InputFrame == _lastConfirmationFrame)
                return;
            bool choice = HasChoice;
            if (choice && !ChoiceAcceptsInput)
            {
                // Native MUIDialog waits strictly more than 600ms. The first
                // eligible Update only arms input; a later fresh edge chooses.
                if (double.IsNaN(_choiceOpenedAt))
                    _choiceOpenedAt = UiClock;
                else if (!_choiceReady && (long)((UiClock - _choiceOpenedAt) * 1000) > 600)
                {
                    _choiceReady = true;
                    _choiceArmedFrame = _screen.InputFrame;
                }
                ShowResult();
                return;
            }
            if (request == ResultRequest.None)
                request = input.Cancel ? ResultRequest.Cancel : input.Primary ? ResultRequest.Primary :
                    !choice && input.Alternate ? ResultRequest.Alternate :
                    input.Buy && _result.Stage == GhostHuntResultStage.CashOverflow ? ResultRequest.DiscardCash :
                    !choice && (input.AnyPressed || input.PointerPressed || input.Secondary || input.Previous || input.Next || input.Rotate || input.Delete || input.Toggle) ? ResultRequest.Primary : ResultRequest.None;
            if (request == ResultRequest.None)
            {
                ShowResult();
                return;
            }
            _lastConfirmationFrame = _screen.InputFrame;
            if (input.PointerPressed && !_confirmEditingExit && (_result.Stage is GhostHuntResultStage.AwaitConfirmation or GhostHuntResultStage.ResultInformation or GhostHuntResultStage.AllClearInformation))
                _screen.ConsumedInformationPointerFrame = _screen.InputFrame;
            if (_confirmEditingExit)
            {
                if (request == ResultRequest.Primary)
                {
                    RefundEditing();
                    _screen.Close();
                }
                else
                {
                    _confirmEditingExit = false;
                    ShowGameplayControls();
                }
                return;
            }
            if (_result.Stage is GhostHuntResultStage.ContinueChoice or GhostHuntResultStage.RetryChoice)
                _result.Choose(request == ResultRequest.Primary);
            else if (request == ResultRequest.DiscardCash)
                _result.DiscardOverflowCash();
            else
                _result.Confirm();
            if (!choice && HasChoice)
                OpenChoice();
            if (_result.Stage == GhostHuntResultStage.Finished)
            {
                if (_result.NextLevel is int next)
                    Begin(next);
                else
                    _screen.Close();
            }
            else
                ShowResult();
        }

        private void ShowGameplayControls()
        {
            _screen.PointerPressConfirms = false;
            foreach (Button button in _buttons)
                button.gameObject.SetActive(button != _forfeit && (button != _buy || _touchWidth == 0));
            _startLabel.text = Caption("开始", "开始 · X");
            _hint.text = EditingHint;
            RefreshTouchEditingControls();
        }

        private void ShowResult()
        {
            bool choice = _confirmEditingExit || _result.Stage is GhostHuntResultStage.ContinueChoice or GhostHuntResultStage.RetryChoice;
            bool information = _result.Stage is GhostHuntResultStage.AwaitConfirmation or GhostHuntResultStage.ResultInformation or GhostHuntResultStage.AllClearInformation;
            _screen.PointerPressConfirms = information && !_confirmEditingExit;
            foreach (Button button in _buttons)
            {
                bool active = button == _use && (choice || information) || button == _start && choice ||
                    button == _forfeit && _result.Stage == GhostHuntResultStage.CashOverflow;
                if (button.gameObject.activeSelf != active)
                    button.gameObject.SetActive(active);
            }
            _selection.text = "";
            if (_confirmEditingExit)
            {
                _screen.Status.text = "离开捉鬼布置？";
                _hint.text = "退出时退还已布置机关的费用，道具费用不退还。";
                ShowChoice(Caption("退出并退款", "退出并退款 · A"), Caption("继续布置", "继续布置 · B"));
                return;
            }
            _screen.Status.text = _won ? $"第 {_level + 1} 档获胜" : "捉鬼失败";
            string next = Caption("点按继续。", "按任意键继续。");
            _hint.text = _result.Stage switch
            {
                GhostHuntResultStage.VictoryCamera => "",
                GhostHuntResultStage.AwaitConfirmation => next,
                GhostHuntResultStage.ResultInformation => $"本档报酬 {_result.CashReceived} 文。{next}",
                GhostHuntResultStage.ContinueChoice => "继续下一档？",
                GhostHuntResultStage.RetryChoice => "重试本档？",
                GhostHuntResultStage.AllClearInformation => Caption("五档全通。点按完成捉鬼任务并返回。", "五档全通。按任意键完成捉鬼任务并返回。"),
                GhostHuntResultStage.CashOverflow => _level == 4 ? "金钱持有已满，可放弃本次现金后继续通关确认。" : "金钱持有已满，可放弃本次现金后继续。",
                _ => "",
            };
            if (_result.Stage == GhostHuntResultStage.ContinueChoice)
                ShowChoice(Caption("继续下一档", "继续下一档 · A"), Caption("离开", "离开 · B"));
            else if (_result.Stage == GhostHuntResultStage.RetryChoice)
                ShowChoice(Caption("重试", "重试 · A"), Caption("离开", "离开 · B"));
            else if (_result.Stage == GhostHuntResultStage.CashOverflow)
                _forfeit.gameObject.SetActive(true);
            else if (_result.Stage != GhostHuntResultStage.VictoryCamera)
            {
                _use.gameObject.SetActive(true);
                _useLabel.text = Caption("确定", "确定 · A");
            }
        }

        private void ShowChoice(string yes, string no)
        {
            _use.gameObject.SetActive(true);
            _start.gameObject.SetActive(true);
            _useLabel.text = yes;
            _startLabel.text = no;
        }

        private void RefundEditing()
        {
            if (!_editing || _refundableTrapSpend == 0)
                return;
            if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), _refundableTrapSpend))
                return;
            _refundableTrapSpend = 0;
            _trapSpend = 0;
        }

        private void Leave()
        {
            if (!AcceptsCallbacks || ConsumedResultInput)
                return;
            if (_editing && CancelPendingPlacement())
                return;
            if (_finished || _confirmEditingExit)
                QueueResult(ResultRequest.Cancel);
            else if (_editing)
            {
                _confirmEditingExit = true;
                OpenChoice();
                _lastConfirmationFrame = _screen.InputFrame;
                ShowResult();
            }
            else
                Finish(false);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _nativeAiGeneration++;
            _nativeBossEmote = null;
            _bossEmote.Dispose();
            if (_recovery != null)
                _recovery.Emit = null;
            ClearNativeProps();
            ClearNativeMirror();
            _stage.Dispose();
        }

        private sealed class Trap
        {
            internal int Type;
            // Fresh native purchases explicitly initialize Info.switch to0.
            // Busy, motion and recovery fields never stand in for this byte.
            internal byte NativeSwitchState;
            internal GameObject Model;
            internal Vector3 Position, Direction;
            internal bool Active = true;
            internal bool NativeNonBlocking = true;
            internal bool NativeCarrying;
            internal bool Busy, Started;
            internal double ReadyAt;
            internal float XRotation;
            internal float NativeYaw;
            internal int EffectHandle;
            internal Vector3 ImpactPosition;
            internal Ghost Context;
            internal GhostHuntTrapMotion Motion;
            internal MiniGameModelStage.NativeCvd Cvd;
            internal GhostHuntGeometry.Box Bounds;
            internal GhostHuntGeometry.PurchasedRects Rects;
            internal GameBoxRect InfoRect;
        }

        private sealed class Ghost
        {
            internal int Type;
            internal MiniGameModelStage.Character Actor;
            internal GhostHuntActorPose Pose;
            internal Vector3 Position;
            internal readonly GhostRecoveryState Recovery = new();
            internal AiActor Ai;
            internal int AiGeneration;

            internal float Snared
            {
                get => Ai?.TrapRemaining ?? 0f; set
                {
                    if (Ai != null)
                        Ai.TrapRemaining = value;
                }
            }

            internal bool FixedStopped
            {
                get => Recovery.FixedStopped; set => Recovery.FixedStopped = value;
            }

            internal int AiState
            {
                get => Ai?.State ?? 0; set
                {
                    if (Ai != null)
                        Ai.State = value;
                }
            }

            internal bool CanTriggerTrap => Recovery.DirectTrapFlag || AiState == 1;

            internal int Clearance => Ai?.Clearance ?? 2;

            internal void SetNativePosition(Vector3 position) => SetNativePositionGB(position.ToGameBoxPosition());

            internal void SetNativePositionGB(GameBoxVector3 position)
            {
                Pose.SetNativePosition(position);
                Position = Pose.Logical.ToUnityPosition();
                Actor.Root.transform.position = Pose.Render.ToUnityPosition();
            }
        }

        private sealed class FixedTrap
        {
            internal ScnObjectInfo Info;
            internal GameObject Model;
            internal Vector3 Target;
            internal GhostHuntGeometry.Box Bounds;
            internal float CompletedAt = FixedTrapReadyTimestamp;
            internal bool Busy, Started;
        }
    }
}
#endif
