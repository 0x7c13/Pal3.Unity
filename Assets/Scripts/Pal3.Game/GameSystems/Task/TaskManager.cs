// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.GameSystems.Task
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Txt;
    using Core.Utilities;
    using Data;
    using State;

    public sealed class TaskManager : IDisposable,
        ICommandExecutor<TaskOpenCommand>,
        ICommandExecutor<TaskCompleteCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private const string TASK_DEFINITION_FILE_NAME = "task.txt";

        private readonly Dictionary<string, Task> _tasks = new();

        private readonly List<string> _openedTasks = new();
        private readonly HashSet<string> _completedTasks = new ();

        public TaskManager(GameResourceProvider resourceProvider)
            : this(Requires.IsNotNull(resourceProvider, nameof(resourceProvider)).GetGameResourceFile<TaskDefinitionFile>(
                FileConstants.DataScriptFolderVirtualPath + TASK_DEFINITION_FILE_NAME))
        {
        }

        internal TaskManager(TaskDefinitionFile taskDefinitionFile)
        {
            Requires.IsNotNull(taskDefinitionFile, nameof(taskDefinitionFile));

            foreach (Task task in taskDefinitionFile.Tasks)
            {
                _tasks[task.Id] = task;
            }

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal string[] GetOpenedTaskIds() => _openedTasks.ToArray();

        internal string[] GetCompletedTaskIds() => _completedTasks.ToArray();

        internal Task[] GetOpenedTasks() => _openedTasks.Where(_tasks.ContainsKey).Select(id => _tasks[id]).ToArray();

        internal string GetTaskDescriptions() => string.Join("\n\n", _openedTasks
            .Where(id => _tasks.ContainsKey(id)).Select(id => _tasks[id].Description));

        internal void RestoreTasks(string[] opened, string[] completed)
        {
            _openedTasks.Clear();
            // The save reader validates that the ordered list contains unique task IDs.
            _openedTasks.AddRange(opened);
            _completedTasks.Clear();
            _completedTasks.UnionWith(completed);
        }

        public void Execute(TaskOpenCommand command)
        {
            // Special handling for completing the initial task
            if (command.TaskId.Equals(TaskConstants.SecondTaskId, StringComparison.Ordinal))
            {
                Execute(new TaskCompleteCommand(TaskConstants.InitTaskId));
            }

            _openedTasks.Remove(command.TaskId);
            _openedTasks.Add(command.TaskId);
        }

        public void Execute(TaskCompleteCommand command)
        {
            _openedTasks.Remove(command.TaskId);
            _completedTasks.Add(command.TaskId);
        }

        public void Execute(ResetGameStateCommand command)
        {
            _openedTasks.Clear();
            _completedTasks.Clear();
        }
    }
}

#endif
