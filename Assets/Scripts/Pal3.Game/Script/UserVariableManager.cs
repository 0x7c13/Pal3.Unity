// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Script
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Engine.Logging;
    using Engine.Services;
    using GameSystems.Dialogue;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using Scene;
    using State;

    public sealed class UserVariableManager : IDisposable, IUserVariableStore<ushort, int>,
        ICommandExecutor<ScriptVarSetValueCommand>,
        ICommandExecutor<InventoryConsumeFirstCommand>,
        ICommandExecutor<ScriptVarSetRandomValueCommand>,
        ICommandExecutor<ScriptVarAddValueCommand>,
        ICommandExecutor<ScriptVarDistractAnotherVarCommand>,
        ICommandExecutor<ScriptVarSetDialogueSelectionResultCommand>,
        ICommandExecutor<ScriptVarSetLimitTimeDialogueSelectionResultCommand>,
        ICommandExecutor<ScriptVarSetMazeSwitchStatusCommand>,
        ICommandExecutor<ScriptVarSetMoneyCommand>,
        ICommandExecutor<ScriptVarSetActorFavorCommand>,
        ICommandExecutor<ScriptVarSetMostFavorableActorIdCommand>,
        ICommandExecutor<ScriptVarSetLeastFavorableActorIdCommand>,
        ICommandExecutor<ScriptVarSetCombatResultCommand>,
        #if PAL3
        ICommandExecutor<ScriptVarSetAppraisalsResultCommand>,
        ICommandExecutor<ScriptVarSetLongKuiDressIdCommand>,
        #elif PAL3A
        ICommandExecutor<ScriptVarSetWheelOfTheFiveElementsUsageCountCommand>,
        ICommandExecutor<ScriptVarSetObjectUsageStatusCommand>,
        #endif
        ICommandExecutor<ResetGameStateCommand>
    {
        private const int DEFAULT_VARIABLE_VALUE = 0;
#if PAL3
        private static readonly int[] LongKuiDressItemIds = { 6308, 6309, 6310 };
#endif
        private readonly Dictionary<ushort, int> _variables = new ();
        private ScriptVariableStore _scriptVariables;

        public UserVariableManager()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Set(ushort variable, int value)
        {
            if ((variable & ScriptConstants.GlobalVariableFlag) != 0) _variables[variable] = value;
            else if (_scriptVariables != null) _scriptVariables.Set(variable, value);
            else throw new InvalidOperationException("Local variables require an executing script instance");
        }

        public int Get(ushort variable)
        {
            if ((variable & ScriptConstants.GlobalVariableFlag) != 0)
                return _variables.GetValueOrDefault(variable, DEFAULT_VARIABLE_VALUE);
            return _scriptVariables?.Get(variable) ??
                   throw new InvalidOperationException("Local variables require an executing script instance");
        }

        internal void RestoreGlobals(Dictionary<ushort, int> variables)
        {
            _variables.Clear();
            foreach ((ushort id, int value) in variables)
                _variables.Add(id, value);
        }

        internal void ExecuteInScope(ScriptVariableStore variables,
            ICommand command, Action<ICommand> execute)
        {
            var previous = _scriptVariables;
            _scriptVariables = variables;
            try { execute(command); }
            finally { _scriptVariables = previous; }
        }

        public IEnumerator<KeyValuePair<ushort, int>> GetEnumerator()
        {
            return _variables.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _variables.GetEnumerator();
        }

        public void Execute(ScriptVarSetValueCommand command)
        {
            EngineLogger.LogWarning($"Set var {command.Variable} with value: {command.Value}");
            Set(command.Variable, command.Value);
        }

        public void Execute(InventoryConsumeFirstCommand command) =>
            ConsumeFirstInventoryItem(command.Variable, command.ItemIds, missingValue: -1);

#if PAL3
        public void Execute(ScriptVarSetLongKuiDressIdCommand command) =>
            ConsumeFirstInventoryItem(command.Variable, LongKuiDressItemIds, missingValue: null, consumeStack: true);
#endif

        private void ConsumeFirstInventoryItem(ushort variable, IReadOnlyList<int> itemIds, int? missingValue,
            bool consumeStack = false)
        {
            if ((variable & ScriptConstants.GlobalVariableFlag) == 0 &&
                _scriptVariables?.ContainsLocal(variable) != true)
            {
                EngineLogger.LogWarning("InventoryConsumeFirst requires a valid variable in the current script.");
                return;
            }

            var inventory = ServiceLocator.Instance.Get<InventoryManager>();
            for (int index = 0; index < itemIds.Count; index++)
            {
                int itemId = itemIds[index];
                int count = consumeStack ? inventory.GetQuantity(itemId) : 1;
                if (!inventory.TryTake(itemId, count))
                    continue;

                Set(variable, index);
                inventory.NotifyItemRemoved(itemId, count);
                return;
            }

            if (missingValue.HasValue)
                Set(variable, missingValue.Value);
        }

        public void Execute(ScriptVarSetRandomValueCommand command)
        {
            Set(command.Variable, RandomGenerator.Range(0, command.MaxExclusiveValue));
        }

        public void Execute(ScriptVarAddValueCommand command)
        {
            Set(command.Variable, Get(command.Variable) + command.Value);
        }

        public void Execute(ScriptVarDistractAnotherVarCommand command)
        {
            int result = Get(command.VariableA) - Get(command.VariableB);
            Set(command.VariableA, result >= 0 ? result : -result);
        }

        #if PAL3
        // TODO: Impl
        public void Execute(ScriptVarSetAppraisalsResultCommand command)
        {
            bool result = ServiceLocator.Instance.Get<AppraisalsMiniGame>().GetResult();
            Set(command.Variable, result ? 1: 0);
        }
        #endif

        public void Execute(ScriptVarSetDialogueSelectionResultCommand command)
        {
            int selection = ServiceLocator.Instance.Get<DialogueManager>().GetDialogueSelectionButtonIndex();
            Set(command.Variable, selection);
        }

        public void Execute(ScriptVarSetLimitTimeDialogueSelectionResultCommand command)
        {
            DialogueManager dialogueManager = ServiceLocator.Instance.Get<DialogueManager>();
            bool playerReactedInTime = dialogueManager.PlayerReactedInTimeForLimitTimeDialogue();
            Set(command.Variable, playerReactedInTime ? 1 : 0);
        }

        public void Execute(ScriptVarSetMazeSwitchStatusCommand command)
        {
            string currentCity = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene().GetSceneInfo().CityName;

            if (ServiceLocator.Instance.Get<SceneStateManager>()
                    .TryGetSceneObjectStateOverride(currentCity,
                        command.SceneName,
                        command.ObjectId,
                        out SceneObjectStateOverride state) && state.SwitchState.HasValue)
            {
                Set(command.Variable, state.SwitchState.Value == 1 ? 1 : 0);
            }
            else Set(command.Variable, 0); // Default to off
        }

        public void Execute(ScriptVarSetMoneyCommand command)
        {
            int totalMoney = ServiceLocator.Instance.Get<InventoryManager>().GetTotalMoney();
            Set(command.Variable, totalMoney);
        }

        public void Execute(ScriptVarSetActorFavorCommand command)
        {
            int favor = ServiceLocator.Instance.Get<FavorManager>().GetFavorByActor(command.ActorId);
            Set(command.Variable, favor);
        }

        public void Execute(ScriptVarSetMostFavorableActorIdCommand command)
        {
            int mostFavorableActorId = ServiceLocator.Instance.Get<FavorManager>().GetMostFavorableActorId();
            Set(command.Variable, mostFavorableActorId);
        }

        public void Execute(ScriptVarSetLeastFavorableActorIdCommand command)
        {
            int leastFavorableActorId = ServiceLocator.Instance.Get<FavorManager>().GetLeastFavorableActorId();
            Set(command.Variable, leastFavorableActorId);
        }

        #if PAL3A
        // TODO: Impl
        public void Execute(ScriptVarSetWheelOfTheFiveElementsUsageCountCommand command)
        {
            float rand = RandomGenerator.Range(0f, 1f);
            int usageCount = rand > 0.35f ? 360 : 0;
            Set(command.Variable, usageCount);
        }

        public void Execute(ScriptVarSetObjectUsageStatusCommand command)
        {
            GameScene scene = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene();
            ScnSceneInfo sceneInfo = scene.GetSceneInfo();
            SceneStateManager sceneStateManager = ServiceLocator.Instance.Get<SceneStateManager>();

            if (sceneStateManager.TryGetSceneObjectStateOverride(sceneInfo.CityName,
                    command.SceneName,
                    command.ObjectId,
                    out SceneObjectStateOverride state) && state.TimesCount.HasValue)
            {
                // Set variable to 1 if it's fully used, otherwise 0
                Set(command.Variable, state.TimesCount.Value == 0 ? 1 : 0);
            }
            else Set(command.Variable, 0); // Default to not used
        }
        #endif

        // TODO: Impl
        public void Execute(ScriptVarSetCombatResultCommand command)
        {
            bool won = RandomGenerator.Range(0f, 1f) > 0.35f;
            #if PAL3
            Pal3.Instance.Execute(won
                ? new UIDisplayNoteCommand("你战胜了重楼")
                : new UIDisplayNoteCommand("你输给了重楼"));
            #elif PAL3A
            Pal3.Instance.Execute(won
                ? new UIDisplayNoteCommand("你战胜了景小楼")
                : new UIDisplayNoteCommand("你输给了景小楼"));
            #endif
            Set(command.Variable, won ? 1 : 0);
        }

        public void Execute(ResetGameStateCommand command)
        {
            _variables.Clear();
        }
    }
}
