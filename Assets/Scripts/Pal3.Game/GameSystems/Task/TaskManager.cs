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
        private readonly Task[] _definitions;
        private readonly HashSet<string> _completedSlots = new();
        private readonly HashSet<string> _pendingPictures = new();
        private readonly Dictionary<string, byte[]> _pictures = new();
        private const int MaxPictures = 32;

        private readonly List<string> _openedTasks = new();
        private readonly List<string> _order = new();
        private readonly HashSet<string> _completedTasks = new();

        public TaskManager(GameResourceProvider resourceProvider)
            : this(Requires.IsNotNull(resourceProvider, nameof(resourceProvider)).GetGameResourceFile<TaskDefinitionFile>(
                FileConstants.DataScriptFolderVirtualPath + TASK_DEFINITION_FILE_NAME))
        {
        }

        internal TaskManager(TaskDefinitionFile taskDefinitionFile, bool register = true)
        {
            Requires.IsNotNull(taskDefinitionFile, nameof(taskDefinitionFile));

            _definitions = taskDefinitionFile.Tasks;
            foreach (Task task in _definitions)
            {
                _tasks[task.Id] = task;
            }

            if (register)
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

        internal Dictionary<string, byte[]> GetTaskPictures() =>
            _pictures.Count == 0 ? null : new Dictionary<string, byte[]>(_pictures);

        internal byte[] GetTaskPicture(string id) => _pictures.TryGetValue(id, out var image) ? image : null;

        internal void CapturePendingPictures(UnityEngine.Camera camera)
        {
            if (_pendingPictures.Count == 0 || camera == null)
                return;

            // A script can open several tasks together, even before the first world camera update.
            byte[] picture = SaveScreenshot.CaptureTaskPicture(camera);
            if (picture is { Length: <= SaveScreenshot.MaximumTaskPictureBytes })
            {
                foreach (string id in _pendingPictures)
                {
                    if (_pictures.Count < MaxPictures)
                        _pictures[id] = picture;
                }
            }
            _pendingPictures.Clear();
        }

        internal string[] GetTaskOrder() => _order.ToArray();

        internal string[] GetCompletedTaskSlots() => _order.Where(_completedSlots.Contains).ToArray();

        internal bool IsCompleted(string id) => _completedSlots.Contains(id);

        internal Task[] GetMenuTasks()
        {
            // The original keeps the leading main task pinned and shows later entries newest first.
            var visible = _order.Where(_tasks.ContainsKey).Select(id => _tasks[id]).ToArray();
            int start = visible.Length > 0 && visible[0].IsMainTask ? 1 : 0;
            Array.Reverse(visible, start, visible.Length - start);
            return visible;
        }

        internal string SelectedTaskId
        {
            get; private set;
        }

        internal int? NativeTaskSeek
        {
            get; private set;
        }

        internal int GetSelectedIndex(Task[] visible) =>
            Math.Max(0, Array.FindIndex(visible, task => task.Id == SelectedTaskId));

        internal void SelectTask(string id)
        {
            int index = _order.IndexOf(id);
            if (index < 0)
                return;
            SelectedTaskId = id;
            NativeTaskSeek = index;
        }

        // Old ARC imports stored task.txt row indices as if they were tname IDs.
        // Remap only when provenance is intact. Ordinary saves already use script IDs.
        internal GameSaveSnapshot ResolveOriginalTasks(GameSaveSnapshot save)
        {
            if (save.OriginalArchiveSha256 == null || save.OriginalImportRevision >= OriginalSaveImporter.TaskIndexFixRevision)
                return save;

            string Resolve(string id) => int.TryParse(id, out int row) && (uint)row < (uint)_definitions.Length
                ? _definitions[row].Id : id;
            var copy = save.CopyForEdit();
            copy.OpenedTasks = save.OpenedTasks.Select(Resolve).ToArray();
            copy.CompletedTasks = save.CompletedTasks.Select(Resolve).ToArray();
            copy.TaskOrder = save.TaskOrder?.Select(Resolve).ToArray();
            copy.CompletedTaskSlots = save.CompletedTaskSlots?.Select(Resolve).ToArray();
            copy.SelectedTaskId = Resolve(save.SelectedTaskId);
            return copy;
        }

        internal void RestoreTasks(string[] opened, string[] completed, string selectedId = null,
            int? nativeSeek = null, string[] order = null, string[] completedSlots = null,
            Dictionary<string, byte[]> pictures = null)
        {
            _pictures.Clear();
            _pendingPictures.Clear();
            _order.Clear();
            _completedSlots.Clear();
            SelectedTaskId = null;
            NativeTaskSeek = null;
            _openedTasks.Clear();
            _openedTasks.AddRange(opened);
            _completedTasks.Clear();
            _completedTasks.UnionWith(completed);

            // Script history includes earlier stages. Only one row per type belongs in the journal.
            foreach (string id in order ?? completed.Concat(opened).ToArray())
                SetStage(id);
            if (order == null)
            {
                // Legacy scripts can leave an earlier stage open even after the final one completes.
                // Prefer a completed terminal stage without changing the slot order or script history.
                foreach (string id in completed.Where(CanCompleteSlot))
                {
                    SetStage(id);
                    _completedSlots.Add(id);
                }
            }
            else
            {
                // The native table and newer saves carry their own authoritative journal flags.
                _completedSlots.UnionWith(_order.Intersect(completedSlots ?? completed));
            }

            if (pictures != null)
            {
                foreach (string id in _order)
                {
                    if (_pictures.Count < MaxPictures && _tasks.ContainsKey(id) &&
                        pictures.TryGetValue(id, out var image) && image is { Length: <= SaveScreenshot.MaximumTaskPictureBytes } &&
                        SaveScreenshot.IsValid(image))
                        _pictures[id] = image;
                }
            }
            SelectedTaskId = selectedId;
            NativeTaskSeek = nativeSeek;
        }

        private int FindSlot(string id)
        {
            if (!_tasks.TryGetValue(id, out Task task) || string.IsNullOrEmpty(task.Type))
                return _order.IndexOf(id);
            return _order.FindIndex(current => _tasks.TryGetValue(current, out Task other) && other.Type == task.Type);
        }

        private void SetStage(string id)
        {
            int index = FindSlot(id);
            if (index >= 0)
            {
                string previous = _order[index];
                if (previous != id)
                {
                    _pendingPictures.Remove(previous);
                    _pictures.Remove(previous);
                }
                _order[index] = id;
                if (_completedSlots.Remove(previous))
                    _completedSlots.Add(id);
                if (SelectedTaskId == previous)
                    SelectTask(id);
            }
            else if (_tasks.TryGetValue(id, out Task task) && task.IsMainTask)
            {
                _order.Insert(0, id);
                if (SelectedTaskId != null)
                    SelectTask(SelectedTaskId);
            }
            else
                _order.Add(id);
        }

        private static TaskManager CreateEditorDraft(GameSaveSnapshot save, TaskDefinitionFile definitions)
        {
            var draft = new TaskManager(definitions, register: false);
            draft.RestoreTasks(save.OpenedTasks, save.CompletedTasks, save.SelectedTaskId, save.NativeTaskSeek,
                save.TaskOrder, save.CompletedTaskSlots);
            return draft;
        }

        internal static Dictionary<string, bool> GetEditorJournal(GameSaveSnapshot save, TaskDefinitionFile definitions)
        {
            var draft = CreateEditorDraft(save, definitions);
            return draft._order.ToDictionary(id => id, draft.IsCompleted);
        }

        internal static void EditTask(GameSaveSnapshot save, TaskDefinitionFile definitions, string id, int state)
        {
            var draft = CreateEditorDraft(save, definitions);
            draft._openedTasks.Remove(id);
            draft._completedTasks.Remove(id);
            if (state == 0)
            {
                draft._order.Remove(id);
                if (draft.SelectedTaskId == id)
                    draft.SelectedTaskId = null;
            }
            else
            {
                int slot = draft.FindSlot(id);
                if (slot >= 0)
                    draft._openedTasks.Remove(draft._order[slot]);
                draft.SetStage(id);
                if (state == 1)
                {
                    draft._openedTasks.Add(id);
                    draft._completedSlots.Remove(id);
                }
                else
                {
                    draft._completedTasks.Add(id);
                    draft._completedSlots.Add(id);
                }
            }
            save.OpenedTasks = draft.GetOpenedTaskIds();
            save.CompletedTasks = draft.GetCompletedTaskIds();
            save.TaskOrder = draft.GetTaskOrder();
            if (save.TaskPictures != null)
            {
                var retained = save.TaskPictures.Where(pair => draft._order.Contains(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => pair.Value);
                save.TaskPictures = retained.Count > 0 ? retained : null;
            }
            save.CompletedTaskSlots = draft.GetCompletedTaskSlots();
            // An ARC can have tasks but no selected row (SEEK = -1 or out of range).
            // Preserve that raw value. Only a previously selected row needs reindexing.
            if (save.SelectedTaskId != null)
            {
                int index = draft._order.IndexOf(draft.SelectedTaskId);
                save.NativeTaskSeek = index >= 0 ? index : null;
            }
            save.SelectedTaskId = draft.SelectedTaskId;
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
            SetStage(command.TaskId);
            if (_pictures.Count < MaxPictures && _tasks.ContainsKey(command.TaskId) && !_pictures.ContainsKey(command.TaskId))
                _pendingPictures.Add(command.TaskId);
        }

        private bool CanCompleteSlot(string id) =>
            !_tasks.TryGetValue(id, out Task task) || string.IsNullOrEmpty(task.Type) || task.IsLastOne == "1";

        public void Execute(TaskCompleteCommand command)
        {
            _openedTasks.Remove(command.TaskId);
            _completedTasks.Add(command.TaskId);
            // Command 170 marks the current row only for the terminal stage of an existing type.
            if (!CanCompleteSlot(command.TaskId))
                return;
            int index = FindSlot(command.TaskId);
            if (index >= 0)
                _completedSlots.Add(_order[index]);
        }

        public void Execute(ResetGameStateCommand command)
        {
            _pendingPictures.Clear();
            _pictures.Clear();
            NativeTaskSeek = null;
            SelectedTaskId = null;
            _order.Clear();
            _completedSlots.Clear();
            _openedTasks.Clear();
            _completedTasks.Clear();
        }
    }
}

#endif
