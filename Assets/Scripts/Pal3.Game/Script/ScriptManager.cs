// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Script
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Sce;
    using Core.Utilities;
    using Data;
    using Engine.Logging;
    using Engine.Services;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Patcher;
    using Waiter;

    public sealed partial class ScriptManager : IDisposable,
        ICommandExecutor<ScriptExecuteCommand>,
        ICommandExecutor<ResetGameStateCommand>
#if PAL3A
        , ICommandExecutor<SceneLeavingCurrentSceneNotification>
#endif
    {
        private readonly ISceCommandParser _sceCommandParser;
        private readonly IPalScriptPatcher _scriptPatcher;
        private readonly UserVariableManager _userVariableStore;
        private readonly Action<ICommand> _executeCommand;

        private readonly SceFile _systemSceFile;
        private readonly SceFile _worldMapSceFile;
        private SceFile _currentSceFile;
        private string _currentSceneScriptFile;

        private readonly Queue<PalScriptRunner> _pendingScripts = new();
        private readonly List<PalScriptRunner> _runningScripts = new();
        private readonly List<PalScriptRunner> _finishedScripts = new();

        private readonly HashSet<PalScriptRunner> _scenePassRequests = new();
        private PalScriptRunner _executingScript;
        private ICommand _executingCommand;
        private int _generation;

        internal event Action<IReadOnlyList<PalScriptRunner>> ServiceScriptsCanceled;

        internal PalScriptRunner ExecutingScript => _executingScript;

        internal PalScriptRunner GetCommandCallRoot(ICommand command)
        {
            if (!ReferenceEquals(command, _executingCommand))
                return null;

            return _executingScript?.CallRoot ?? _executingScript;
        }

        internal void ExecuteDerivedCommand(ICommand source, ICommand command)
        {
            ICommand previous = _executingCommand;
            if (ReferenceEquals(source, previous))
                _executingCommand = command;
            try
            {
                _executeCommand(command);
            }
            finally
            {
                _executingCommand = previous;
            }
        }

        internal Func<bool> SuspendUpdates
        {
            get; set;
        }

        public ScriptManager(GameResourceProvider resourceProvider,
            UserVariableManager userVariableStore,
            ISceCommandParser sceCommandParser,
            IPalScriptPatcher scriptPatcher)
            : this(Requires.IsNotNull(resourceProvider, nameof(resourceProvider))
                    .GetGameResourceFile<SceFile>(FileConstants.SystemSceFileVirtualPath),
                resourceProvider.GetGameResourceFile<SceFile>(FileConstants.WorldMapSceFileVirtualPath),
                userVariableStore, sceCommandParser, scriptPatcher,
                ExecuteScriptCommand)
        {
        }

        internal ScriptManager(SceFile systemSceFile,
            SceFile worldMapSceFile,
            UserVariableManager userVariableStore,
            ISceCommandParser sceCommandParser,
            IPalScriptPatcher scriptPatcher,
            Action<ICommand> executeCommand)
        {
            _userVariableStore = Requires.IsNotNull(userVariableStore, nameof(userVariableStore));
            _sceCommandParser = Requires.IsNotNull(sceCommandParser, nameof(sceCommandParser));
            _scriptPatcher = Requires.IsNotNull(scriptPatcher, nameof(scriptPatcher));
            _executeCommand = Requires.IsNotNull(executeCommand, nameof(executeCommand));
            _systemSceFile = Requires.IsNotNull(systemSceFile, nameof(systemSceFile));
            _worldMapSceFile = Requires.IsNotNull(worldMapSceFile, nameof(worldMapSceFile));

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            ClearScripts();
        }

        internal bool IsRunnerActive(PalScriptRunner runner) =>
            runner != null && (_pendingScripts.Contains(runner) || _runningScripts.Contains(runner));

        public int GetNumberOfRunningScripts()
        {
            return _pendingScripts.Count + _runningScripts.Count;
        }

        public bool AddScript(uint scriptId, bool isWorldMapScript = false)
        {
            return TryAddScript(scriptId, isWorldMapScript, out _);
        }

        internal bool TryAddScript(uint scriptId, bool isWorldMapScript, out PalScriptRunner scriptRunner)
        {
            scriptRunner = null;
            if (scriptId == ScriptConstants.InvalidScriptId)
                return false;

            PalScriptType type = isWorldMapScript ? PalScriptType.WorldMap : GetSystemOrSceneScriptType(scriptId);
            SceFile file = GetScriptFile(type);
            if (file == null || !file.ScriptBlocks.ContainsKey(scriptId))
            {
                EngineLogger.LogError($"Script not found: {type} {scriptId}");
                return false;
            }

            scriptRunner = PalScriptRunner.Create(file, type, scriptId,
                _userVariableStore, _sceCommandParser, _scriptPatcher,
                type == PalScriptType.Scene ? _currentSceneScriptFile : null);
            scriptRunner.OnCommandExecutionRequested += OnCommandExecutionRequested;
            _pendingScripts.Enqueue(scriptRunner);
            return true;
        }

        private SceFile GetScriptFile(PalScriptType type) => type switch
        {
            PalScriptType.System => _systemSceFile,
            PalScriptType.WorldMap => _worldMapSceFile,
            _ => _currentSceFile,
        };

        // A restored party member can still carry a talk ID from another scene.
        // Probe without queueing a runner or reporting a failed script invocation.
        internal bool HasInteractionScript(uint scriptId) =>
            scriptId != ScriptConstants.InvalidScriptId &&
            GetScriptFile(GetSystemOrSceneScriptType(scriptId))?.ScriptBlocks.ContainsKey(scriptId) == true;

        internal WaitUntilScriptFinished CreateInteractionScriptWaiter(uint scriptId)
        {
            PalScriptType type = GetSystemOrSceneScriptType(scriptId);
            PalScriptRunner runner = _pendingScripts.LastOrDefault(script => script.ScriptId == scriptId && script.ScriptType == type) ??
                _runningScripts.LastOrDefault(script => script.ScriptId == scriptId && script.ScriptType == type);
            return runner != null ? new WaitUntilScriptFinished(runner) : null;
        }

        internal WaitUntilScriptFinished StartInteractionScript(uint scriptId)
        {
            if (TryAddScript(scriptId, false, out PalScriptRunner runner))
                return new WaitUntilScriptFinished(runner);
            _executeCommand(new ScriptFailedToRunNotification(scriptId));
            return null;
        }

        private static PalScriptType GetSystemOrSceneScriptType(uint scriptId) =>
            scriptId < ScriptConstants.SystemScriptIdMax ? PalScriptType.System : PalScriptType.Scene;

        private static void ExecuteScriptCommand(ICommand command)
        {
            if (command is PlaySfxCommand sfx &&
                sfx.LoopCount >= 0 &&
                string.Equals(sfx.SfxName, InventoryManager.NativeItemObtainSfxName, StringComparison.OrdinalIgnoreCase) &&
                ServiceLocator.GetExisting<InventoryManager>() is { } inventory)
            {
                if (sfx.LoopCount == 1 && inventory.WasGainSfxDispatchedByInventoryThisFrame())
                    return;

                inventory.RecordExternalGainSfxPlayed();
            }

            if (command is InventoryAddItemCommand grant &&
                ServiceLocator.Instance.Get<PlayerProgressManager>().TryHandleScriptReward(grant))
                return;

#if PAL3
            if (command is InventoryRemoveItemCommand removal &&
                ServiceLocator.Instance.Get<InventoryManager>().TryHandleScriptRemoval(removal.ItemId))
                return;
#elif PAL3A
            // PAL3A SetCtrl (0x40d3cf) reads the raw operand of opcode 204.
            // Here -1 selects role 0 in wolf form, even if another role leads.
            // Resolve it before the general virtual actor substitution. Apply
            // the model after binding, since activation resets it to human.
            if (command is ActorEnablePlayerControlCommand { ActorId: -1 or 0 } role && role.CopiesNativePose())
            {
                bool wolf = role.ActorId == -1;
                role.ActorId = (int)Core.Contract.Enums.PlayerActorId.NanGongHuang;
                Pal3.Instance.Execute(role);
                ServiceLocator.GetExisting<Effect.EffectManager>()?.SelectNanGongHuangForm(wolf);
                return;
            }
#endif
            Pal3.Instance.Execute(command);
        }

        private void OnCommandExecutionRequested(object sender, ICommand command)
        {
            var script = (PalScriptRunner)sender;
            var previous = _executingScript;
            var previousCommand = _executingCommand;
            _executingScript = script;
            _executingCommand = command;
            try
            {
                _userVariableStore.ExecuteInScope(script.Variables, command, _executeCommand);
            }
            finally
            {
                _executingScript = previous;
                _executingCommand = previousCommand;
            }
        }

        public void Update(float deltaTime)
        {
            try
            {
                // The scene loop in pal3.cpp checks the flag just once. Leave a
                // chained load for the next tick and avoid advancing timers twice.
                if (RunScriptPass(deltaTime) && _scenePassRequests.Count > 0)
                {
                    _scenePassRequests.Clear();
                    RunScriptPass(0f);
                }
            }
            finally
            {
                // A native frame or an interrupted completion notification
                // can retire an initializer while other scripts remain active.
                if (_scenePassRequests.Count > 0)
                    _scenePassRequests.RemoveWhere(request => !IsRunnerActive(request));
            }
        }

        private bool RunScriptPass(float deltaTime)
        {
            if (SuspendUpdates?.Invoke() == true)
                return false;

#if PAL3A
            NativeFrameUpdate previousNativeFrame = _nativeFrameUpdate;
            var frame = new NativeFrameUpdate();
            _nativeFrameUpdate = frame;
            try
            {
#endif
                // Recover a completion batch interrupted by a previous exception.
                _finishedScripts.Clear();
                while (_pendingScripts.Count > 0)
                    _runningScripts.Add(_pendingScripts.Dequeue());
                if (_runningScripts.Count == 0)
                    return false;

                int generation = _generation;
                // RunScript appends new instances for the next update. A native
                // frame transition finishes this original pool snapshot only.
                PalScriptRunner[] snapshot = _runningScripts.ToArray();
                foreach (PalScriptRunner script in snapshot)
                {
                    bool running = script.Update(deltaTime);
                    if (generation != _generation)
                        return false;
                    if (!running)
                        _finishedScripts.Add(script);
#if PAL3A
                    bool nativeFrame = frame.OwnsFrame?.Invoke() == true;
                    if (nativeFrame && !RetireFinishedScripts(generation))
                        return false;
                    if (SuspendUpdates?.Invoke() == true && frame.OwnsFrame?.Invoke() != true)
#elif PAL3
                if (SuspendUpdates?.Invoke() == true)
#endif
                    {
                        // Combat still defers completion notifications and the
                        // pending scene-script flush until its own state ends.
                        _finishedScripts.Clear();
                        return false;
                    }
                }
                if (!RetireFinishedScripts(generation))
                    return false;

#if PAL3A
                // Native frame entry does not execute scripts added
                // after the snapshot, or release unrelated suspended scripts.
                if (frame.OwnsFrame?.Invoke() == true)
                    return false;
#endif
                return true;
#if PAL3A
            }
            finally
            {
                _nativeFrameUpdate = previousNativeFrame;
            }
#endif
        }

        private bool RetireFinishedScripts(int generation)
        {
            for (int i = 0; i < _finishedScripts.Count; i++)
            {
                PalScriptRunner finishedScript = _finishedScripts[i];
                _runningScripts.Remove(finishedScript);
                DisposeRunner(finishedScript);
                EngineLogger.Log($"Script [{finishedScript.ScriptId} " +
                    $"{finishedScript.ScriptDescription}] finished running");
                _executeCommand(new ScriptFinishedRunningNotification(
                    finishedScript.ScriptId, finishedScript.ScriptType, runner: finishedScript));
                if (generation != _generation)
                    return false;
            }
            _finishedScripts.Clear();
            return true;
        }

        public bool TryAddSceneScript(SceFile sceFile, string sceneScriptDescription, out uint sceneScriptId,
            string scriptFile = null)
        {
            bool started = TryStartSceneScript(sceFile, sceneScriptDescription, out PalScriptRunner runner, scriptFile);
            sceneScriptId = runner?.ScriptId ?? ScriptConstants.InvalidScriptId;
            return started;
        }

        internal bool TryStartSceneScript(SceFile sceFile, string sceneScriptDescription, out PalScriptRunner runner,
            string scriptFile = null)
        {
            runner = null;
            _currentSceFile = sceFile;
            _currentSceneScriptFile = scriptFile;

            if (!TryFindCurrentSceneScript(sceneScriptDescription, out uint sceneScriptId) || !TryAddScript(sceneScriptId, false, out runner))
                return false;

            // LoadScene queues the initializer without suspending the caller.
            _scenePassRequests.Add(runner);
            return true;
        }

        internal bool TryAddCurrentSceneScript(string description)
        {
            return TryFindCurrentSceneScript(description, out uint scriptId) && AddScript(scriptId);
        }

        internal bool HasCurrentSceneScript(uint scriptId) =>
            _currentSceFile?.ScriptBlocks.ContainsKey(scriptId) == true;

        internal bool TryAddCurrentSceneScript(uint scriptId)
        {
            return HasCurrentSceneScript(scriptId) && AddScript(scriptId);
        }

        private bool TryFindCurrentSceneScript(string description, out uint scriptId)
        {
            scriptId = ScriptConstants.InvalidScriptId;
            if (_currentSceFile == null)
                return false;

            foreach ((uint id, SceScriptBlock script) in _currentSceFile.ScriptBlocks)
            {
                if (string.Equals(script.Description, description, StringComparison.OrdinalIgnoreCase))
                {
                    scriptId = id;
                    return true;
                }
            }
            return false;
        }

        public void Execute(ScriptExecuteCommand command)
        {
            if (TryAddScript((uint)command.ScriptId, false, out PalScriptRunner child))
            {
#if PAL3A
                // Only the command decoded by this runner is a synchronous call.
                // Object interactions may dispatch another 16 during command 124.
                if (ReferenceEquals(command, _executingCommand))
                {
                    if (_executingScript != null && NativeInteractions.ContainsScript(_executingScript))
                        NativeInteractions.Register(null, child);
                    _executingScript?.WaitForCalledScript(child);
                }
#endif
            }
            else
            {
                _executeCommand(new ScriptFailedToRunNotification((uint)command.ScriptId));
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            ClearScripts();
            _currentSceFile = null;
        }

        internal void CancelPendingSceneScript(PalScriptRunner runner)
        {
            int pendingCount = _pendingScripts.Count;
            bool canceled = false;
            for (int i = 0; i < pendingCount; i++)
            {
                PalScriptRunner script = _pendingScripts.Dequeue();
                if (ReferenceEquals(script, runner))
                    canceled = true;
                else
                    _pendingScripts.Enqueue(script);
            }

            if (canceled)
            {
                _scenePassRequests.Remove(runner);
                DisposeRunner(runner);
                NotifyScriptCanceled(runner);
            }
        }

        internal bool IsExecutingSceneLoad(PalScriptRunner callback)
        {
            return _executingCommand is SceneLoadCommand && callback?.ContainsCall(_executingScript) == true;
        }

        internal void CancelScriptsWaitingFor(IScriptRunnerWaiter waiter)
        {
            CancelScriptsWaitingFor(waiter, callback: null, serviceCanceled: false);
        }

        internal void CancelServiceScripts(IScriptRunnerWaiter waiter, PalScriptRunner callback = null)
        {
            CancelScriptsWaitingFor(waiter, callback, serviceCanceled: true);
        }

        private void CancelScriptsWaitingFor(IScriptRunnerWaiter waiter, PalScriptRunner callback, bool serviceCanceled)
        {
            // Capture synchronous callers before disposing any runner, which clears its call link.
            List<PalScriptRunner> canceled = _runningScripts
                .Where(script => script.IsWaitingFor(waiter) || callback?.ContainsCall(script) == true)
                .ToList();
            if (callback != null)
                canceled.AddRange(RemovePendingCallbacks(callback));

            if (canceled.Count == 0)
                return;

            _generation++;
            foreach (PalScriptRunner script in canceled)
            {
                _scenePassRequests.Remove(script);
                _runningScripts.Remove(script);
                _finishedScripts.Remove(script);
                DisposeRunner(script);
            }

            if (serviceCanceled)
                ServiceScriptsCanceled?.Invoke(canceled);

            foreach (PalScriptRunner script in canceled)
                NotifyScriptCanceled(script);
        }

        private IEnumerable<PalScriptRunner> RemovePendingCallbacks(PalScriptRunner callback)
        {
            int count = _pendingScripts.Count;
            for (int i = 0; i < count; i++)
            {
                PalScriptRunner script = _pendingScripts.Dequeue();
                if (callback.ContainsCall(script))
                    yield return script;
                else
                    _pendingScripts.Enqueue(script);
            }
        }

        private void NotifyScriptCanceled(PalScriptRunner script)
        {
            _executeCommand(new ScriptFinishedRunningNotification(script.ScriptId, script.ScriptType,
                isCanceled: true, runner: script));
        }

        private void DisposeRunner(PalScriptRunner script)
        {
            script.OnCommandExecutionRequested -= OnCommandExecutionRequested;
            script.Dispose();
        }

        private void ClearScripts()
        {
            _generation++;
            _scenePassRequests.Clear();

            foreach (PalScriptRunner script in _pendingScripts)
                DisposeRunner(script);

            foreach (PalScriptRunner script in _runningScripts)
                DisposeRunner(script);

            _pendingScripts.Clear();
            _runningScripts.Clear();
            _finishedScripts.Clear();
        }
    }
}
