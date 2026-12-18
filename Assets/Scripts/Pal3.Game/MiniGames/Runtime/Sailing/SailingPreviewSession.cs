// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using GamePlay;
    using Scene;
    using UnityEngine;
    using global::Pal3.MiniGames;

    internal sealed class SailingPreviewSession : IDisposable
    {
        internal static readonly (string City, string Room)[] Segments =
            { ("m04", "1"), ("m04", "2"), ("m05", "1"), ("m05", "2"), ("m05", "3") };

        private readonly MiniGameScreen _screen;
        private readonly int _checkpoint;
        private MiniGameModelStage _stage;
        private SailingMap _map;
        private Pal3SceneNavigationMap _objects;
        private GameObject _ship;
        private Vector3 _size;
        private readonly List<(ScnObjectInfo Info, GameObject Model)> _chests = new();
        private readonly List<(ScnNpcInfo Info, MiniGameModelStage.Character Actor)> _enemies = new();
        private readonly HashSet<string> _completed = new();
        private bool _paused, _finished;
        private float _accumulator;
        private int? _gear;

        internal int Section
        {
            get; private set;
        }

        internal SailingState State;

        internal string LastEvent
        {
            get; private set;
        }

        internal readonly List<string> Events = new();

        internal SailingPreviewSession(MiniGameScreen screen)
        {
            _screen = screen;
            _checkpoint = screen.Options.SailingStart == 0 ? 0 : 2;
            try
            {
                Load(_checkpoint);
                screen.Primary = () => { if (_finished) screen.Close(); else _paused = false; };
                screen.Cancel = () => screen.Close();
                screen.Button("继续 · 确认", new Vector2(0, -210), () => screen.Primary(), 180);
                screen.Button("结束", new Vector2(270, -210), () => screen.Close(), 110);
                var left = screen.DirectionButton("左舵", new Vector2(-300, -210), Vector2.left, 90);
                var right = screen.DirectionButton("右舵", new Vector2(-190, -210), Vector2.right, 90);
                left.GetComponent<MiniGamePointer>().Released += ReleaseRudder;
                right.GetComponent<MiniGamePointer>().Released += ReleaseRudder;
                for (int gear = 0; gear < 4; gear++)
                {
                    int selected = gear;
                    screen.Button(new[] { "低速", "中速", "高速", "全速" }[gear], new Vector2(-165 + gear * 110, -266), () => SetGear(selected), 100);
                }
                screen.HeldInputCleared += ReleaseRudder;
                screen.Tick = Tick;
                Render(0);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void SetGear(int gear)
        {
            if (_gear == gear)
                return;
            _gear = gear;
            State.TargetSpeed = SailingSimulation.GearSpeed(gear);
        }

        private void ShiftGear(int delta)
        {
            if (delta == 0)
                return;
            if (_gear is not int current)
            {
                if (delta < 0)
                    SetGear(3);
                return;
            }
            SetGear(Math.Clamp(current + delta, 0, 3));
        }

        private void Load(int section)
        {
            _stage?.Dispose();
            _stage = new MiniGameModelStage(_screen);
            var data = _screen.Resources;
            var (city, room) = Segments[section];
            _stage.MountScene(city + ".cpk");
            var scn = data.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(city, room));
            NavFile nav = data.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath(city, scn.SceneInfo.Model));
            _map = new SailingMap(new Tilemap(nav));
            _objects = Pal3SceneNavigationMap.FromAuthoredScene(scn, nav, data.Catalog.FileSystem, data.Codepage);
            _stage.AddPol($"{city}.cpk\\{scn.SceneInfo.Model}\\{scn.SceneInfo.Model}.pol");
            _ship = _stage.AddPol(@"basedata.cpk\SubGame\Row\q17\q17\q17.POL");
            _size = MiniGameModelStage.Bounds(_ship).size;
            State = new SailingState { X = -4, Z = 528f / 20, Health = section == _checkpoint ? _screen.Options.SailingHealth : State.Health, Speed = 2.26f, TargetSpeed = 2.26f };
            State.Y = _map.Height(State.X, State.Z) + 58f / 20;
            Section = section;
            _gear = null;
            _accumulator = 0;
            _chests.Clear();
            _enemies.Clear();
            foreach (ScnObjectInfo item in scn.ObjectInfos.Where(item => item.InitActive != 0 && item.Type is SceneObjectType.Chest or SceneObjectType.RareChest))
            {
                string path = item.Name.StartsWith('_') ? FileConstants.GetGameObjectModelFileVirtualPath(scn.SceneInfo, item.Name) :
                    item.Name.Contains('.') ? FileConstants.GetGameObjectModelFileVirtualPath(item.Name) : FileConstants.GetGameItemModelFileVirtualPath(item.Name);
                GameObject model = path.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase) ? _stage.AddCvd(path) : _stage.AddPol(path);
                model.transform.position = item.GameBoxPosition.ToUnityPosition();
                model.transform.rotation = Quaternion.Euler(0, -item.GameBoxYRotation, 0);
                _chests.Add((item, model));
                if (_completed.Contains($"chest:{section}:{item.Id}"))
                    MiniGameModelStage.SetVisible(model, false);
            }
            foreach (ScnNpcInfo npc in scn.NpcInfos.Where(npc => npc.InitActive != 0 && npc.Type == ActorType.CombatNpc))
            {
                var actor = _stage.AddCharacter(npc.Name, data.IdleAction(npc.Name), null);
                actor.Root.transform.position = new Vector3(-npc.GameBoxXPosition, npc.GameBoxYPosition, npc.GameBoxZPosition) / 20;
                _enemies.Add((npc, actor));
                if (_completed.Contains($"encounter:{section}:{npc.Id}"))
                    MiniGameModelStage.SetVisible(actor.Root, false);
            }
        }

        private void ReleaseRudder() => State.Motion.ObserveRudder(0);

        private void Signal(string message)
        {
            LastEvent = message;
            Events.Add(message);
            ReleaseRudder();
            _paused = true;
        }

        private void Tick(float delta)
        {
            if (_screen.Input.Previous)
                ShiftGear(-1);
            if (_screen.Input.Next)
                ShiftGear(1);
            if (!_paused && !_finished)
            {
                float turn = _screen.Direction.x;
                State.Motion.ObserveRudder(turn);
                _accumulator += delta;
                while (_accumulator >= 1f / 60 && !_paused && !_finished)
                {
                    _accumulator -= 1f / 60;
                    var result = SailingSimulation.Step(ref State, turn, _size.x, _size.z,
                        _screen.Options.SailingSpeedScale, _map, _screen.Random);
                    if (result == SailingStepResult.Sunk)
                    {
                        Events.Add("Sunk: restart checkpoint");
                        Load(_checkpoint);
                        break;
                    }
                    if (result == SailingStepResult.Finished)
                    {
                        _finished = true;
                        LastEvent = "航行完成；正式流程在此执行停靠脚本。";
                        Events.Add("Finished");
                        break;
                    }
                    if (result == SailingStepResult.Transfer && Section < 4)
                    {
                        Events.Add($"Transfer {Section} -> {Section + 1}");
                        Load(Section + 1);
                        break;
                    }
                    Vector3 position = new(State.X, State.Y, State.Z);
                    Vector2Int tile = _map.Tiles.GetTilePosition(position, 0);
                    bool hasOwner = _objects.TryGetObjectOwnerId(0, tile.x, tile.y, out int owner);
                    foreach (var chest in _chests)
                        if (hasOwner && chest.Info.Id == owner && chest.Info.Times != 0 && _completed.Add($"chest:{Section}:{chest.Info.Id}"))
                        {
                            MiniGameModelStage.SetVisible(chest.Model, false);
                            Signal($"宝箱 #{chest.Info.Id}；正式流程负责发奖。确认继续行船测试。");
                            break;
                        }
                    if (_paused)
                        break;
                    foreach (var enemy in _enemies)
                    {
                        Vector3 offset = enemy.Actor.Root.transform.position - position;
                        offset.y = 0;
                        Bounds bounds = MiniGameModelStage.Bounds(enemy.Actor.Root);
                        if (offset.magnitude < _size.z / 2 + Math.Max(bounds.extents.x, bounds.extents.z) && _completed.Add($"encounter:{Section}:{enemy.Info.Id}"))
                        {
                            MiniGameModelStage.SetVisible(enemy.Actor.Root, false);
                            Signal($"接战 #{enemy.Info.Id}（{string.Join(",", enemy.Info.MonsterIds)}）；确认按模拟胜利继续行船测试。");
                            break;
                        }
                    }
                }
            }
            Render(delta);
        }

        private void Render(float delta)
        {
            Vector3 position = new(State.X, State.Y, State.Z);
            _ship.transform.position = position;
            _ship.transform.rotation = SailingView.Rotation(State.SideSpeed, State.Speed, State.Motion);
            foreach (var enemy in _enemies)
                enemy.Actor.Sample(delta);
            Vector3 eye = SailingView.Eye(position, State.SideSpeed, State.Speed, State.Motion);
            _stage.Render(eye, position + Vector3.up * 2, 45);
            string speedLabel = _gear is int gear ? $"挡位 {gear + 1}" : "原速";
            _screen.Status.text = _paused || _finished ? LastEvent : $"航段 {Section + 1}/5 · 船体 {State.Health}/{_screen.Options.SailingHealth} · {speedLabel}";
        }

        public void Dispose()
        {
            _screen.HeldInputCleared -= ReleaseRudder;
            _stage?.Dispose();
        }
    }
}
#endif
