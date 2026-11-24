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
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using global::Pal3.MiniGames;
    using Scene;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    // One original NAV map, five rounds. Gameplay state is separate from the story actors.
    internal sealed class GhostHuntRound : IDisposable
    {
        private static readonly int[] Times = { 300, 240, 220, 200, 180 };
        private static readonly int[] Prices = { 350, 300, 500, 800, 800, 500, 2000, 1800, 2200 };
        private static readonly int[] Damage = { 10, 10, 15, 25, 15, 10, 40, 40, 50 };
        private static readonly int[] Radii = { 9, 9, 9, 9, 9, 6, 6, 9, 9 };
        private static readonly int[] Models = { 1, 3, 2, 5, 4, 6, 7, 8, 9 };
        private static readonly int[] PropPrices = { 0, 200, 300, 500, 800 };
        private static readonly string[] Names = { "蓝撞木", "飞枪", "红撞木", "滚石", "刺阱", "油瓶", "火药桶", "白落石", "红落石" };
        private static readonly string[] Props = { "血咒", "纸钱", "火折子", "捕兽夹", "镜子" };
        private static readonly Vector2Int[] Starts = { new(72, 7), new(89, 97), new(203, 99), new(6, 182), new(181, 212), new(107, 271) };
        private readonly MiniGameScreen _screen;
        private readonly IMiniGameEconomy _inventory;
        private readonly MiniGameGhostProgress _progress;
        private readonly MiniGameModelStage _stage;
        private readonly Tilemap _map;
        private readonly List<Vector2Int> _free = new();
        private readonly HashSet<Vector2Int> _blocked = new();
        private readonly List<Trap> _traps = new();
        private readonly List<Ghost> _ghosts = new();
        private readonly List<Bait> _bait = new();
        private readonly List<FixedTrap> _fixed = new();
        private readonly MiniGameModelStage.Character _player;
        private GameObject _cursor;
        private int _cursorType;
        private readonly TextMeshProUGUI _facing;
        private readonly TextMeshProUGUI _selection;
        private readonly TextMeshProUGUI _hint;
        private readonly Button _use, _start, _delete, _buy, _mode, _forfeit;
        private int _level, _selected, _prop, _trapSpend, _propSpend, _hp, _bossHp, _combo, _totalCombo;
        private float _time, _elapsed, _lastHit, _protected, _mirror, _useWait, _fixedWait;
        private bool _aimOnly;
        private bool _editing, _finished, _won, _settled, _propsMode, _overflow, _disposed;
        private int _pendingProp = -1;
        private float _throwRemaining, _throwWork;
        private Vector3 _throwPoint;
        private Vector3 _startPosition;
        private Vector3 _position, _aim = Vector3.forward;
        private Vector3? _destination;
        private Vector2Int[] _playerPath = Array.Empty<Vector2Int>();
        private int _playerNode;

        internal GhostHuntRound(MiniGameScreen screen, IMiniGameEconomy inventory, MiniGameGhostProgress progress)
        {
            _screen = screen;
            _inventory = inventory;
            _progress = progress;
            screen.Board.sizeDelta = new Vector2(760, 324);
            screen.Board.anchoredPosition = new Vector2(0, 18);
            _stage = new MiniGameModelStage(screen);
            try
            {
                _stage.MountScene("y01.cpk");
                _stage.AddPol(@"y01.cpk\1\1.pol");
                _map = new Tilemap(screen.Resources.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath("y01", "1")));
                ScnFile scn = screen.Resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("y01", "1"));
                foreach (ScnObjectInfo obj in scn.ObjectInfos.Where(obj => (int)obj.Type is 57 or 58))
                {
                    GameObject model = _stage.AddPol(FileConstants.GetGameObjectModelFileVirtualPath(obj.Name));
                    model.transform.position = obj.GameBoxPosition.ToUnityPosition();
                    model.transform.rotation = Quaternion.Euler(0, -obj.GameBoxYRotation, 0);
                    _fixed.Add(new FixedTrap { Model = model, Target = _map.GetWorldPosition(new Vector2Int(obj.Parameters[3], obj.Parameters[4]), 0) });
                }
                var layer = _map.GetLayer(0);
                for (int y = 0; y < layer.Height; y++)
                    for (int x = 0; x < layer.Width; x++)
                    {
                        var tile = new Vector2Int(x, y);
                        if (_map.TryGetTile(tile, 0, out NavTile info) && info.IsWalkable() && info.DistanceToNearestObstacle >= 3)
                            _free.Add(tile);
                    }
                _player = _stage.AddCharacter("101", "z01", null);
                _cursor = _stage.AddPol(@"basedata.cpk\object\ZG\JG01.POL");
                _facing = screen.Label("朝向", screen.Board, new Vector2(80, 25), Vector2.zero, 17);
                _facing.color = Color.green;
                _selection = screen.Label("", screen.Root, new Vector2(740, 30), new Vector2(0, -164), 17);
                _hint = screen.Label("", screen.Board, new Vector2(740, 32), new Vector2(0, 140), 16);
                _use = screen.Button("布置 · A", new Vector2(-210, -210), Primary, 135);
                _start = screen.Button("开始 · X", new Vector2(-60, -210), Next, 135);
                _delete = screen.Button("拆除退款", new Vector2(90, -210), Delete, 135);
                _buy = screen.Button("购买 · Y", new Vector2(240, -210), Buy, 135);
                screen.Button("上种 · LB", new Vector2(-290, -266), () => Select(-1), 125);
                screen.Button("下种 · RB", new Vector2(-150, -266), () => Select(1), 125);
                _mode = screen.Button("机关 / 道具", new Vector2(0, -266), () => _propsMode = !_propsMode, 150);
                screen.Button("离开 · B", new Vector2(290, -266), Leave, 125);
                _forfeit = screen.Button("放弃奖励 · Y", new Vector2(160, -266), () => Settle(true, false), 155);
                _forfeit.gameObject.SetActive(false);
                screen.DirectionButton("↑", new Vector2(-300, -48), Vector2.up);
                screen.DirectionButton("↓", new Vector2(-300, -128), Vector2.down);
                screen.DirectionButton("←", new Vector2(-340, -88), Vector2.left);
                screen.DirectionButton("→", new Vector2(-260, -88), Vector2.right);
                screen.Button("转向 / 瞄准", new Vector2(285, -124), () =>
                {
                    if (_editing)
                        _aim = Quaternion.Euler(0, 90, 0) * _aim;
                    else
                        _aimOnly = !_aimOnly;
                    _hint.text = _editing ? "按所示朝向布置机关。" : _aimOnly ? "点击地面选择投掷方向，再按使用。" : "点击地面行走。";
                }, 160);
                screen.Point = point =>
                {
                    if (_stage.GroundPoint(point, out Vector3 world, _position.y))
                    {
                        if (!_map.IsTilePositionInsideTileMap(_map.GetTilePosition(world, 0), 0))
                            return;
                        _stage.GroundPoint(point, out world, Ground(world).y);
                        if (!Walkable(world))
                            return;
                        if (_editing)
                            _position = Ground(world);
                        else if (_aimOnly)
                            _aim = (world - _position).normalized;
                        else
                            SetDestination(world);
                    }
                };
                screen.Primary = Primary;
                screen.Cancel = Leave;
                screen.Closing = interrupted => { if (!interrupted) RefundEditing(); };
                screen.Tick = Tick;
                // Preserve the original registry's highest-level wrap to level one on re-entry.
                Begin(screen.Options.GhostStartingLevel >= 0 ? screen.Options.GhostStartingLevel :
                    progress.LastWonLevel < 0 ? 0 : progress.LastWonLevel == 4 ? 1 : progress.LastWonLevel + 1);
            }
            catch
            {
                _stage.Dispose();
                throw;
            }
        }

        private Vector2 RandomDisc()
        {
            float angle = _screen.Random.Range(0f, Mathf.PI * 2);
            float radius = Mathf.Sqrt(_screen.Random.Value);
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        }

        private Vector3 Ground(Vector3 position) => _map.GetWorldPosition(_map.GetTilePosition(position, 0), 0);

        private bool Walkable(Vector3 position) => _map.TryGetTile(position, 0, out NavTile tile) && tile.IsWalkable();

        private Vector3 Spawn() => _map.GetWorldPosition(_free[_screen.Random.Range(0, _free.Count)], 0);

        private void Begin(int level)
        {
            foreach (Trap trap in _traps)
                _stage.Remove(trap.Model);
            foreach (Ghost ghost in _ghosts)
                _stage.Remove(ghost.Actor.Root);
            foreach (Bait bait in _bait)
                MiniGameScreen.DestroyOwned(bait.Label.gameObject);
            _traps.Clear();
            _ghosts.Clear();
            _bait.Clear();
            _level = level;
            _editing = true;
            _finished = _won = _settled = _overflow = _propsMode = false;
            _selected = _prop = _trapSpend = _propSpend = 0;
            _aimOnly = false;
            MiniGameModelStage.SetVisible(_cursor, true);
            _start.GetComponentInChildren<TextMeshProUGUI>().text = "开始 · X";
            _hp = _screen.Options.GhostPlayerHealth;
            _bossHp = _screen.Options.GhostBossHealth;
            _combo = _totalCombo = 1;
            _lastHit = -10;
            _elapsed = _protected = _mirror = _fixedWait = _useWait = _throwRemaining = 0;
            _pendingProp = -1;
            _time = Times[level] * _screen.Options.GhostTimeScale;
            int start = _screen.Random.Range(0, Starts.Length);
            _position = _startPosition = _map.GetWorldPosition(Starts[start], 0);
            int bossStart = (start + _screen.Random.Range(1, Starts.Length)) % Starts.Length;
            for (int i = 0; i < 7 + 2 * level; i++)
            {
                int type = i == 0 ? 0 : _screen.Random.Range(1, 4);
                var actor = _stage.AddCharacter(type == 0 ? "gh04" : $"gh0{type}", type == 0 ? "c01" : "z1", null);
                Vector3 position = i == 0 ? _map.GetWorldPosition(Starts[bossStart], 0) : Spawn();
                actor.Root.transform.position = position;
                _ghosts.Add(new Ghost { Type = type, Actor = actor, Position = position, Target = position });
            }
            foreach (FixedTrap trap in _fixed)
            {
                trap.Cooldown = trap.Pending = 0;
                trap.Occupied = false;
                foreach (TextMeshProUGUI label in trap.Labels)
                    MiniGameScreen.DestroyOwned(label.gameObject);
                trap.Labels.Clear();
            }
            _use.gameObject.SetActive(true);
            _delete.gameObject.SetActive(true);
            _buy.gameObject.SetActive(true);
            _mode.gameObject.SetActive(true);
            _forfeit.gameObject.SetActive(false);
            _hint.text = "方向移动 · A/空格布置 · X/Tab开始 · Start切换机关/道具\nR/按钮转向 · Select/Delete拆除 · 血咒引开游魂，火折子引燃机关";
            Render(0);
        }

        private void Select(int direction)
        {
            if (_finished)
                return;
            if (_editing && !_propsMode)
                _selected = (_selected + direction + 9) % 9;
            else
                _prop = (_prop + direction + 5) % 5;
        }

        private void Primary()
        {
            if (_finished)
            {
                Settle(false, false);
                return;
            }
            if (_editing)
            {
                if (_propsMode)
                {
                    Buy();
                    return;
                }
                if (_traps.Count >= 108 || !Walkable(_position) || _traps.Any(t => t.Active && Vector3.Distance(t.Position, _position) < .9f))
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
                string path = $@"basedata.cpk\object\ZG\JG{Models[_selected]:00}." + (_selected == 4 ? "CVD" : "POL");
                GameObject model = _selected == 4 ? _stage.AddCvd(path) : _stage.AddPol(path);
                model.transform.position = Ground(_position);
                model.transform.rotation = Quaternion.LookRotation(_aim);
                _traps.Add(new Trap { Type = _selected, Model = model, Position = model.transform.position, Direction = _aim });
                return;
            }
            UseProp();
        }

        private void Delete()
        {
            if (!_editing)
                return;
            Trap trap = _traps.LastOrDefault(t => t.Active && Vector3.Distance(t.Position, _position) < 2);
            if (trap == null || !_inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), Prices[trap.Type]))
                return;
            _trapSpend -= Prices[trap.Type];
            _traps.Remove(trap);
            _stage.Remove(trap.Model);
        }

        private void Buy()
        {
            if (_finished)
            {
                if (_overflow)
                    Settle(true, false);
                return;
            }
            if (!_editing || _prop == 0)
                return;
            if (_inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6701 + _prop] = 1 }, -PropPrices[_prop]))
                _propSpend += PropPrices[_prop];
            else
                _hint.text = "金钱不足或该道具持有已满。";
        }

        private void Next()
        {
            if (_finished)
            {
                Settle(false, true);
                return;
            }
            if (!_editing)
                return;
            _editing = false;
            _position = _startPosition;
            _propsMode = true;
            _delete.gameObject.SetActive(false);
            _buy.gameObject.SetActive(false);
            _mode.gameObject.SetActive(false);
            _destination = null;
            _hint.text = "方向移动 · A 使用道具 · LB/RB 换道具 · 右摇杆瞄准 · 点击地面行走";
            MiniGameModelStage.SetVisible(_cursor, false);
        }

        private void SetDestination(Vector3 target)
        {
            _destination = target;
            _playerPath = _map.FindPathToTilePositionThreadSafe(_map.GetTilePosition(_position, 0), _map.GetTilePosition(target, 0), 0, _blocked, true);
            _playerNode = 0;
            if (_playerPath.Length == 0)
                _destination = null;
        }

        private Vector3 Move(Vector3 position, Vector3 target, float speed, float delta)
        {
            Vector3 proposed = Vector3.MoveTowards(position, target, speed * delta);
            if (Walkable(proposed))
                return new Vector3(proposed.x, Ground(proposed).y, proposed.z);
            Vector3 x = new(proposed.x, position.y, position.z);
            Vector3 z = new(position.x, position.y, proposed.z);
            return Walkable(x) ? x : Walkable(z) ? z : position;
        }

        private void UseProp()
        {
            if (_useWait > 0 || _fixedWait > 0 || _throwRemaining > 0)
                return;
            if (_prop == 0)
            {
                if (_hp <= 1)
                    return;
                _hp--;
            }
            else if (!_inventory.TryApplyInventoryChanges(new Dictionary<int, long> { [6701 + _prop] = -1 }))
            {
                _hint.text = "道具不足，请在下一档的布置阶段购买。";
                return;
            }
            Vector2 stick = _screen.Input.Aim;
            if (stick.sqrMagnitude > .1f)
                _aim = new Vector3(stick.x, 0, stick.y).normalized;
            _useWait = .4f;
            if (_prop == 4)
            {
                _mirror = 2.5f;
                return;
            }
            Vector3 position = _prop is 1 or 2 ? _position + _aim * 3 : _position;
            if (_prop is 1 or 2)
            {
                _player.SetAction("z10", restart: true);
                _throwRemaining = _player.Duration;
                _throwWork = _player.EventTime("work");
                _pendingProp = _prop;
                _throwPoint = position;
                return;
            }
            SpawnBait(_prop, position);
        }

        private void SpawnBait(int prop, Vector3 position)
        {
            var label = _screen.Label(Props[prop], _screen.Board, new Vector2(100, 25), Vector2.zero, 16);
            label.color = prop == 2 ? new Color(1, .4f, .15f) : Color.yellow;
            _bait.Add(new Bait { Type = prop, Position = position, Life = prop is 1 or 3 ? float.PositiveInfinity : _screen.Random.Range(5, 15), Label = label });
        }

        internal static int BossHealthAfterHit(int health, int damage, int combo, bool chained) =>
            Math.Max(0, (int)(health - (chained ? damage * (1 + combo * (double).1f) : damage)));

        private void Hit(Ghost ghost, int damage)
        {
            if (ghost.Type == 0)
            {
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
                ghost.Pause = 5;
            }
            else
                ghost.Pause = 3.67f;
        }

        private void Area(Vector3 position, float radius, int damage, bool player)
        {
            foreach (Ghost ghost in _ghosts.Where(g => g.Type == 0 || g.Pause <= 0))
                if (Vector3.Distance(position, ghost.Position) <= radius)
                    Hit(ghost, damage);
            if (player && _protected <= 0 && Vector3.Distance(position, _position) <= radius)
            {
                _hp = Math.Max(0, _hp - damage);
                _protected = 5;
            }
        }

        private void Activate(Trap trap, Ghost direct = null)
        {
            if (!trap.Active)
                return;
            trap.Active = false;
            MiniGameModelStage.SetVisible(trap.Model, false);
            if (direct != null)
                Hit(direct, Damage[trap.Type]);
            if (trap.Type is 1 or 3 or >= 5)
            {
                float radius = Radii[trap.Type] * 12 / 20f;
                Area(trap.Position, radius, Damage[trap.Type], false);
                if (trap.Type < 7)
                    foreach (Trap other in _traps.Where(t => t.Active && t.Type is 5 or 6 && Vector3.Distance(t.Position, trap.Position) <= radius))
                        other.Delay = .5f;
            }
        }

        private void UpdateGhost(Ghost ghost, float delta)
        {
            if (ghost.CarriedBy != null)
                return;
            if (ghost.Snared > 0)
            {
                ghost.Snared -= delta;
                return;
            }
            if (ghost.Pause > 0)
            {
                ghost.Pause -= delta;
                if (ghost.Type != 0)
                {
                    ghost.Actor.SetOpacity(ghost.Pause > 3.33f ? (ghost.Pause - 3.33f) * 3 : ghost.Pause < .33f ? 1 - ghost.Pause * 3 : 0);
                    if (ghost.Pause <= .33f && !ghost.Respawned)
                    {
                        ghost.Position = Spawn();
                        ghost.Path = Array.Empty<Vector2Int>();
                        ghost.Respawned = true;
                    }
                }
                return;
            }
            ghost.Respawned = false;
            Vector3 target = _position;
            Bait bait = ghost.Type == 0 ? null : _bait.Where(b => b.Life > 0 && b.Type is 0 or 1 && Vector3.Distance(b.Position, ghost.Position) < 24)
                .OrderBy(b => Vector3.SqrMagnitude(b.Position - ghost.Position)).FirstOrDefault();
            if (bait != null)
                target = bait.Position;
            bool flee = ghost.Type != 0 && _mirror > 0 && Vector3.Distance(ghost.Position, _position) < 10.08f;
            if (flee)
                target = ghost.Position + (ghost.Position - _position).normalized * 7;
            bool chasing = Vector3.Distance(target, ghost.Position) < 24;
            ghost.Repath -= delta;
            if (ghost.Repath <= 0)
            {
                ghost.Repath = .5f;
                if (!chasing)
                {
                    if (Vector3.Distance(ghost.Target, ghost.Position) < 1)
                        ghost.Target = Spawn();
                    target = ghost.Target;
                }
                ghost.Path = _map.FindPathToTilePositionThreadSafe(_map.GetTilePosition(ghost.Position, 0), _map.GetTilePosition(target, 0), 0, _blocked);
                ghost.Node = 0;
            }
            Vector3 before = ghost.Position;
            if (ghost.Node < ghost.Path.Length)
            {
                Vector3 next = _map.GetWorldPosition(ghost.Path[ghost.Node], 0);
                ghost.Position = Move(ghost.Position, next, chasing ? ghost.Type == 0 ? 12 : 10 : 2.5f, delta);
                if (Vector3.Distance(ghost.Position, next) < .15f)
                    ghost.Node++;
            }
            Vector3 direction = ghost.Position - before;
            if (direction.sqrMagnitude > .0001f)
                ghost.Actor.Root.transform.rotation = Quaternion.LookRotation(direction);
            ghost.Actor.SetAction(ghost.Type == 0 ? chasing ? "c03" : "c02" : "z3");
            if (bait != null && Vector3.Distance(ghost.Position, bait.Position) < 1)
            {
                bait.Life = 0;
                if (bait.Type == 0)
                    ghost.Pause = 3.67f;
                return;
            }
            if (!flee && _protected <= 0 && Vector3.Distance(ghost.Position, _position) < 1.1f)
            {
                _hp = Math.Max(0, _hp - (ghost.Type == 0 ? 12 : ghost.Type == 1 ? 3 : ghost.Type == 2 ? 5 : 7));
                ghost.Pause = ghost.Type == 0 ? 5 : 3.67f;
                if (ghost.Type == 0)
                    _protected = 5;
            }
        }

        private void Step(float delta)
        {
            _time = Math.Max(0, _time - delta);
            _elapsed += delta;
            _protected -= delta;
            _mirror -= delta;
            _useWait -= delta;
            if (_throwRemaining > 0)
            {
                _throwRemaining = Math.Max(0, _throwRemaining - delta);
                _throwWork -= delta;
                if (_pendingProp >= 0 && (_throwWork <= 0 || _throwRemaining <= 0))
                {
                    SpawnBait(_pendingProp, _throwPoint);
                    _pendingProp = -1;
                }
            }
            _fixedWait -= delta;
            if (_fixedWait <= 0)
            {
                Vector2 input = _screen.Direction;
                if (_throwRemaining > 0)
                    _destination = null;
                else if (input.sqrMagnitude > .01f)
                {
                    _destination = null;
                    Vector3 movement = new(input.x, 0, input.y);
                    _position = Move(_position, _position + movement, 10, delta);
                }
                else if (_destination.HasValue && _playerNode < _playerPath.Length)
                {
                    Vector3 next = _map.GetWorldPosition(_playerPath[_playerNode], 0);
                    _position = Move(_position, next, 10, delta);
                    if (Vector3.Distance(_position, next) < .15f)
                        _playerNode++;
                    if (_playerNode >= _playerPath.Length)
                        _destination = null;
                }
                foreach (Ghost ghost in _ghosts)
                    UpdateGhost(ghost, delta);
            }
            foreach (Trap trap in _traps.Where(t => t.Active).ToArray())
            {
                if (trap.Delay > 0)
                {
                    trap.Delay -= delta;
                    if (trap.Delay <= 0)
                        Activate(trap);
                    continue;
                }
                if (trap.Type is 5 or 6)
                    continue;
                Ghost contact = _ghosts.FirstOrDefault(g => (g.Type == 0 || g.Pause <= 0) && Vector3.Distance(g.Position, trap.Position) < 1.2f);
                if (trap.Type == 4)
                {
                    if (contact != null)
                        Activate(trap, contact);
                    continue;
                }
                if (!trap.Running && contact != null)
                {
                    trap.Running = true;
                    trap.Origin = trap.Position;
                    trap.Speed = (trap.Type == 1 ? 12 : trap.Type == 3 ? 10 : 18) / 20f;
                    if (trap.Type is 7 or 8)
                        trap.FallHeight = 10;
                }
                if (!trap.Running)
                    continue;
                if (trap.Type is 7 or 8)
                {
                    trap.FallHeight = Math.Max(0, trap.FallHeight - 10 * delta);
                    trap.Model.transform.position = trap.Position + Vector3.up * trap.FallHeight;
                    if (trap.FallHeight <= 0)
                        Activate(trap);
                    continue;
                }
                Vector3 previous = trap.Position;
                trap.Speed = Math.Min(50, trap.Speed + (trap.Type == 3 ? .28f : trap.Type == 1 ? .4f : .5f) * 60 / 20 * delta);
                trap.Position += trap.Direction * (trap.Speed * delta);
                trap.Model.transform.position = trap.Position;
                if (trap.Type == 3)
                    trap.Model.transform.Rotate(Vector3.right, trap.Speed * delta * 90);
                Ghost struck = _ghosts.FirstOrDefault(g => (g.Type == 0 || g.Pause <= 0) && Vector3.Distance(g.Position, trap.Position) < 1.2f);
                if (trap.Type is 0 or 2)
                {
                    foreach (Ghost ghost in _ghosts.Where(g => Vector3.Distance(g.Position, trap.Position) < 1.5f))
                    {
                        if (ghost.CarriedBy == null)
                        {
                            ghost.CarriedBy = trap;
                            trap.Carried[ghost] = ghost.Position - previous;
                        }
                    }
                    bool blocked = false;
                    foreach (var carried in trap.Carried)
                    {
                        Vector3 carriedPosition = trap.Position + carried.Value;
                        if (!Walkable(carriedPosition))
                            blocked = true;
                        else
                            carried.Key.Position = carriedPosition;
                    }
                    if (blocked || !Walkable(trap.Position) || Vector3.Distance(trap.Origin, trap.Position) >= (trap.Type == 0 ? 9 : 10))
                    {
                        foreach (Ghost ghost in trap.Carried.Keys)
                        {
                            ghost.CarriedBy = null;
                            Hit(ghost, Damage[trap.Type]);
                        }
                        Activate(trap);
                    }
                }
                else if (struck != null)
                    Activate(trap, struck);
                else if (!Walkable(trap.Position) || Vector3.Distance(trap.Origin, trap.Position) > 50)
                {
                    trap.Position = previous;
                    Activate(trap);
                }
            }
            foreach (Bait bait in _bait)
            {
                bait.Life -= delta;
                if (bait.Type == 2)
                {
                    foreach (Trap trap in _traps.Where(t => t.Active && t.Type is 5 or 6 && Vector3.Distance(t.Position, bait.Position) <= 3).ToArray())
                    {
                        Activate(trap);
                        bait.Life = 0;
                    }
                }
                if (bait.Type == 3)
                {
                    Ghost ghost = _ghosts.FirstOrDefault(g => g.Pause <= 0 && g.Snared <= 0 && Vector3.Distance(g.Position, bait.Position) < .9f);
                    if (ghost != null)
                    {
                        ghost.Snared = 5;
                        bait.Life = 0;
                    }
                }
            }
            foreach (Bait bait in _bait.Where(b => b.Life <= 0))
                MiniGameScreen.DestroyOwned(bait.Label.gameObject);
            _bait.RemoveAll(b => b.Life <= 0);
            foreach (FixedTrap trap in _fixed)
            {
                trap.Cooldown -= delta;
                if (trap.Pending > 0)
                {
                    trap.Pending -= delta;
                    if (trap.Pending <= 0)
                    {
                        foreach (Vector3 landing in trap.Landings)
                            Area(landing, 4, 10, true);
                        foreach (TextMeshProUGUI label in trap.Labels)
                            MiniGameScreen.DestroyOwned(label.gameObject);
                        trap.Labels.Clear();
                    }
                }
                bool occupied = WithinFootprint(trap.Model, _position) ||
                    _ghosts.Any(g => (g.Type == 0 || g.Pause <= 0) && WithinFootprint(trap.Model, g.Position));
                if (occupied && !trap.Occupied && trap.Cooldown <= 0)
                {
                    trap.Cooldown = 12;
                    trap.Pending = _fixedWait = 2;
                    trap.Landings = Enumerable.Range(0, _screen.Random.Range(5, 11)).Select(_ =>
                    {
                        Vector2 offset = RandomDisc() * 10;
                        return trap.Target + new Vector3(offset.x, 0, offset.y);
                    }).ToArray();
                    foreach (Vector3 landing in trap.Landings)
                    {
                        var label = _screen.Label("⚠ 落石", _screen.Board, new Vector2(80, 30), Vector2.zero, 18);
                        label.color = new Color(1, .45f, .15f);
                        trap.Labels.Add(label);
                    }
                }
                trap.Occupied = occupied;
            }
            if (_bossHp <= 0 || _hp <= 0 || _time <= 0)
                Finish(_bossHp <= 0);
        }

        private void Tick(float delta)
        {
            var input = _screen.Input;
            if (input.Previous)
                Select(-1);
            if (input.Next)
                Select(1);
            if (input.Alternate)
                Next();
            if (input.Buy)
                Buy();
            if (input.Rotate)
                _aim = Quaternion.Euler(0, 90, 0) * _aim;
            if (input.Delete)
                Delete();
            if (input.Toggle && _editing)
                _propsMode = !_propsMode;
            Vector2 aim = input.Aim;
            if (aim.sqrMagnitude > .1f)
                _aim = new Vector3(aim.x, 0, aim.y).normalized;
            if (!_finished)
            {
                if (_editing)
                {
                    Vector2 direction = _screen.Direction;
                    _position = Move(_position, _position + new Vector3(direction.x, 0, direction.y), 15, Math.Min(delta, .05f));
                }
                else
                {
                    float left = Math.Min(delta, .25f);
                    while (left > 0 && !_finished)
                    {
                        float step = Math.Min(left, 1f / 30);
                        left -= step;
                        Step(step);
                    }
                }
            }
            Render(delta);
        }

        private void Render(float delta)
        {
            _player.Root.transform.position = _editing ? _startPosition : _position;
            _player.Root.transform.rotation = Quaternion.LookRotation(_aim.sqrMagnitude > .01f ? _aim : Vector3.forward);
            _player.SetAction(_throwRemaining > 0 ? "z10" : _finished && _won ? "z15" :
                _screen.Direction.sqrMagnitude > .01f || _destination.HasValue ? "z03" : "z01");
            _player.SetOpacity(_protected > 0 && Mathf.Repeat(_elapsed, .2f) < .1f ? .3f : 1);
            _player.Sample(delta);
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
            _cursor.transform.rotation = Quaternion.LookRotation(_aim);
            foreach (Ghost ghost in _ghosts)
            {
                ghost.Actor.Root.transform.position = ghost.Position;
                ghost.Actor.Sample(delta);
            }
            Vector3 cameraTarget = _fixedWait > 0 ? _fixed.First(trap => trap.Pending > 0).Target : _position;
            _stage.Render(cameraTarget + new Vector3(0, 38, -24), cameraTarget, 52);
            if (_editing && !_propsMode)
                PositionLabel(_facing, _position + _aim * 3);
            foreach (Bait bait in _bait)
                PositionLabel(bait.Label, bait.Position);
            foreach (FixedTrap trap in _fixed)
                for (int i = 0; i < trap.Labels.Count; i++)
                    PositionLabel(trap.Labels[i], trap.Landings[i]);
            if (!_finished)
            {
                _screen.Status.text = $"第 {_level + 1}/5 档 · 精 {_hp}/{_screen.Options.GhostPlayerHealth} · 龙葵 {_bossHp}/{_screen.Options.GhostBossHealth} · {Mathf.CeilToInt(_time)} 秒 · 金钱 {_inventory.GetTotalMoney()}";
                _selection.text = _editing && !_propsMode ? $"{Names[_selected]} · {Prices[_selected]}文 · 已布置 {_traps.Count}/108" :
                    $"{Props[_prop]} · 持有 {(_prop == 0 ? Math.Max(0, _hp - 1) : _inventory.GetQuantity(6701 + _prop))} · 售价 {PropPrices[_prop]}文";
                _use.GetComponentInChildren<TextMeshProUGUI>().text = _editing ? _propsMode ? "购买 · A" : "布置 · A" : "使用 · A";
            }
        }

        private static bool WithinFootprint(GameObject model, Vector3 point)
        {
            Bounds bounds = MiniGameModelStage.Bounds(model);
            return point.x >= bounds.min.x && point.x <= bounds.max.x && point.z >= bounds.min.z && point.z <= bounds.max.z;
        }

        private void PositionLabel(TextMeshProUGUI label, Vector3 position)
        {
            bool visible = _stage.Project(position, out Vector2 point);
            label.gameObject.SetActive(visible);
            label.rectTransform.anchoredPosition = point * _screen.Board.sizeDelta;
        }

        private void Finish(bool won)
        {
            _finished = true;
            _won = won;
            _screen.Status.text = won ? $"第 {_level + 1} 档获胜 · 报酬 {Reward()}文" : "捉鬼失败";
            _hint.text = won ? _level == 4 ? "五档全通，获得驱灵大师并完成永安当捉鬼任务。" : "领取后可继续下一档，或离开废墟。" : "可重试本档，或离开废墟。";
            _selection.text = "A 领取并离开 · X 领取并继续 / 重试 · B 离开";
            _use.GetComponentInChildren<TextMeshProUGUI>().text = "领取并离开 · A";
            _start.GetComponentInChildren<TextMeshProUGUI>().text = "继续 / 重试 · X";
            _use.gameObject.SetActive(true);
        }

        private int Reward() => Math.Max(0, (6 + 2 * _level) * 5000 + (int)_time * 40 + (_totalCombo - 1) * 700 + 36000 - _trapSpend - _propSpend);

        private void Settle(bool discard, bool next)
        {
            if (!_finished || _settled)
                return;
            bool prize = _won && _level == 4 && !_progress.PrizeClaimed;
            var items = new Dictionary<int, long>();
            if (prize && !discard)
                items[6617] = 1;
            if (!_inventory.TryApplyInventoryChanges(items, _won && !discard ? Reward() : 0))
            {
                _overflow = true;
                _forfeit.gameObject.SetActive(true);
                _screen.Status.text = "金钱或奖励持有已满，可按 Y 或点击放弃奖励后离开。";
                return;
            }
            _settled = true;
            if (_won)
            {
                _progress.LastWonLevel = _level;
                if (prize)
                {
                    _progress.PrizeClaimed = true;
                    if (!discard)
                        _inventory.NotifyItemGranted(6617, 1);
                }
                if (_level == 4)
                    _screen.Context.TaskCompleted?.Invoke("041");
            }
            if (next && (!_won || _level < 4))
                Begin(_won ? _level + 1 : _level);
            else
                _screen.Close();
        }

        private void RefundEditing()
        {
            if (!_editing || _trapSpend == 0)
                return;
            _inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), _trapSpend);
            _trapSpend = 0;
        }

        private void Leave()
        {
            if (_finished)
                Settle(_overflow, false);
            else if (_editing)
                _screen.Close();
            else
                Finish(false);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _stage.Dispose();
        }

        private sealed class Trap
        {
            internal int Type;
            internal GameObject Model;
            internal Vector3 Position, Direction;
            internal bool Active = true;
            internal float Delay, Speed, FallHeight;
            internal bool Running;
            internal Vector3 Origin;
            internal readonly Dictionary<Ghost, Vector3> Carried = new();
        }

        private sealed class Ghost
        {
            internal Trap CarriedBy;
            internal int Type, Node;
            internal MiniGameModelStage.Character Actor;
            internal Vector3 Position, Target;
            internal Vector2Int[] Path = Array.Empty<Vector2Int>();
            internal float Pause, Repath, Snared;
            internal bool Respawned;
        }

        private sealed class Bait
        {
            internal int Type;
            internal Vector3 Position;
            internal float Life;
            internal TextMeshProUGUI Label;
        }

        private sealed class FixedTrap
        {
            internal GameObject Model;
            internal Vector3 Target;
            internal float Cooldown, Pending;
            internal bool Occupied;
            internal readonly List<TextMeshProUGUI> Labels = new();
            internal Vector3[] Landings = Array.Empty<Vector3>();
        }
    }
}
#endif
