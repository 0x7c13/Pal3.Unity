// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.DataReader.Sce;
    using Engine.Renderer;
    using GameSystems.Special;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
        private protected static System.Collections.Generic.List<(UnityEngine.UIElements.VisualElement Band, float Age, bool Note, bool Field)> Notices(UI.Field.FieldHud.Notices notices) =>
            (System.Collections.Generic.List<(UnityEngine.UIElements.VisualElement, float, bool, bool)>)Field(notices, "_items");

        private protected static string NoticeText(UnityEngine.UIElements.VisualElement band) =>
            ((UnityEngine.UIElements.Label)band[0]).text;

#if PAL3
        private protected sealed class Pal3SpecialIsolation : IDisposable
        {
            private readonly GameSettings _settings = Get<GameSettings>();
            private readonly bool _combat;
            private readonly List<string> _exceptions = new List<string>();
            private readonly Application.LogCallback _callback;

            internal Pal3SpecialIsolation()
            {
                _combat = _settings.IsTurnBasedCombatEnabled;
                _settings.IsTurnBasedCombatEnabled = false;
                _callback = (message, stack, type) =>
                {
                    if (type == LogType.Exception)
                        _exceptions.Add(message + "\n" + stack);
                };
                Application.logMessageReceived += _callback;
            }

            public void Dispose()
            {
                Application.logMessageReceived -= _callback;
                _settings.IsTurnBasedCombatEnabled = _combat;
                Assert.That(_exceptions, Is.Empty, "Do not hide disposed-old-owner exceptions behind the base failing-log opt-out.");
            }
        }

        private protected sealed class Pal3SpecialClimbGeometry
        {
            internal ClimbableObject Object;
            internal Vector3 LowerStanding, UpperStanding;
            internal Vector2Int LowerTile, UpperTile;
            internal int LowerLayer, UpperLayer;
        }

        private protected static Pal3SpecialClimbGeometry Pal3SpecialClimbVector(GameScene scene)
        {
            var map = scene.GetTilemap();
            Pal3SpecialClimbGeometry selected = null;
            foreach (ClimbableObject ladder in scene.GetAllSceneObjects().Values.OfType<ClimbableObject>())
            {
                int[] p = ladder.ObjectInfo.Parameters;
                int lower = 0, upper = p[4] == 1 ? 1 : 0;
                var from = new Vector2Int(p[0], p[1]);
                var to = new Vector2Int(p[2], p[3]);
                bool firstValid = map.TryGetTile(from, lower, out var aTile);
                bool secondValid = upper < map.GetLayerCount() && map.TryGetTile(to, upper, out _);
                float secondRawY = float.NaN;
                bool secondWalkable = false;
                if (secondValid)
                {
                    map.TryGetTile(to, upper, out var secondTile);
                    secondRawY = secondTile.GameBoxYPosition;
                    secondWalkable = secondTile.IsWalkable();
                }
                var mesh = ladder.IsActivated ? ladder.GetGameEntity().GetComponentInChildren<StaticMeshRenderer>() : null;
                float scriptHeight = mesh == null ? float.NaN : mesh.GetRendererBounds().max.y / 2f;
                TestContext.WriteLine($"[PAL3SpecialLadder] id={ladder.ObjectInfo.Id} active={ladder.IsActivated} script={ladder.ObjectInfo.ScriptId} params={string.Join(",", p)} layer={lower}/{upper} endpointsValid={firstValid}/{secondValid} firstYGB={(firstValid ? aTile.GameBoxYPosition : float.NaN):R} secondYGB={secondRawY:R} walkable={(firstValid && aTile.IsWalkable())}/{secondWalkable} mesh={(mesh == null ? "missing" : mesh.GetRendererBounds().ToString("R"))} scriptHeight={scriptHeight:R}");
                if (!ladder.IsActivated || ladder.ObjectInfo.ScriptId != 0 || !firstValid || !secondValid || !aTile.IsWalkable())
                    continue;
                map.TryGetTile(to, upper, out var bTile);
                if (!bTile.IsWalkable())
                    continue;
                Vector3 a = map.GetWorldPosition(from, lower), b = map.GetWorldPosition(to, upper);
                if (lower != upper && a.y > b.y)
                    continue;
                // Current74 consumes this exact live world-bounds expression.
                // Require only finite positive height, then prove real motion + pending waiter at cancellation.
                if (Math.Abs(a.y - b.y) < 1f || Math.Abs(a.y - b.y) > 12f ||
                    !(scriptHeight > 0f) || float.IsInfinity(scriptHeight) || float.IsNaN(scriptHeight))
                    continue;
                if (selected == null)
                {
                    selected = new Pal3SpecialClimbGeometry
                    {
                        Object = ladder,
                        LowerStanding = a.y <= b.y ? a : b,
                        UpperStanding = a.y <= b.y ? b : a,
                        LowerTile = a.y <= b.y ? from : to,
                        UpperTile = a.y <= b.y ? to : from,
                        LowerLayer = lower,
                        UpperLayer = upper,
                    };
                }
            }
            if (selected != null)
                return selected;
            Assert.Fail("PAL3 actual M03/1 active15/NAV/finite positive current74 mesh height lacks a real ladder fixture; no guessed A parameters.");
            return null;
        }

        private protected sealed class Pal3SpecialClimbScript : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60074;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            private readonly PalScriptRunner _runner;

            internal Pal3SpecialClimbScript(int objectId)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)74);
                writer.Write((ushort)0);
                writer.Write(1); // actual script-only up
                writer.Write(objectId);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled PAL3 actual74/waiter regression",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_scripts.AddScript(Id), Is.True);
                _runner = ((IEnumerable<PalScriptRunner>)Field(_scripts, "_pendingScripts"))
                    .Single(runner => runner.ScriptId == Id);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            internal int NormalFinishedCount
            {
                get; private set;
            }

            public void Execute(ScriptFinishedRunningNotification notification)
            {
                if (notification.ScriptId == Id && !notification.IsCanceled && ReferenceEquals(notification.Runner, _runner))
                    NormalFinishedCount++;
            }

            internal bool Complete => _scripts.GetNumberOfRunningScripts() == 0;

            internal void Poll()
            {
                Func<bool> previous = _scripts.SuspendUpdates;
                try
                {
                    _scripts.SuspendUpdates = () => false;
                    _scripts.Update(0f);
                }
                finally
                {
                    _scripts.SuspendUpdates = previous;
                }
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                try
                {
                    Call(_scripts, "ClearScripts");
                }
                finally
                {
                    _file.ScriptBlocks.Remove(Id);
                }
            }
        }
#endif

#if PAL3A
        private protected static void UnlockCrafting() =>
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, CraftingManager.CraftingUnlockStage);
#endif
    }
}
