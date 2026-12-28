// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using Engine.Services;
    using Script;
    using Script.Waiter;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.UIElements;

    public sealed partial class DialogueManager
    {
        private sealed class HeadDialogue
        {
            internal bool Pressed;
            internal Label Bubble;
            internal Vector2 BubbleSize;
            internal PalScriptRunner Owner;
            internal WaitUntilCanceled Waiter;
        }

        private readonly Dictionary<int, HeadDialogue> _heads = new();

        public void SetTintPreset(int preset)
        {
            if (preset is < 0 or > 3)
                return;
            _dialogueSkin.SetTintPreset(preset);
            if (_pageText != null)
                _view.SetPage(_pageText, _portrait, _right);
        }

        public void Execute(DialogueMoveWindowCommand command)
        {
            _dialoguePosition = new Vector2(command.X / 800f, (450 - command.Y) / 600f);
        }

        public void Execute(DialogueSetFontCommand command)
        {
            // UIRoleDialog::SetFont is empty in both released games.
        }

        public void Execute(DialogueRenderHeadTextCommand command)
        {
            if (command.Slot is < 0 or >= 5)
                return;
            CloseHeadDialogue(command.Slot);
            string text = DialogueTextProcessor.GetDisplayText(command.Text, INFORMATION_TEXT_COLOR_HEX);
            var waiter = new WaitUntilCanceled();
            var head = new HeadDialogue
            {
                Bubble = _view.Bubble(text),
                Owner = _scriptManager.ExecutingScript,
                Waiter = waiter,
            };
            head.BubbleSize = _view.BubbleSize(head.Bubble);
            _heads[command.Slot] = head;
            // Continue already advances one bubble. A canceled touch must
            // not leave a second one selected for the same gamepad Submit.
            head.Bubble.pickingMode = PickingMode.Position;
            head.Bubble.RegisterCallback<PointerDownEvent>(e => head.Pressed = e.button == 0);
            head.Bubble.RegisterCallback<ClickEvent>(e =>
            {
                if (!head.Pressed || e.button != 0 || !CanCloseHeadDialogueFromUi(command.Slot, head))
                    return;
                UiSound.Play();
                CloseHeadDialogue(command.Slot);
                ResumeAfterDialogueIfReady();
            });
            UpdateHeadDialogues();
            HoldControlForText(head.Owner);
            if (_selectionWaiter == null)
                Pal3.Instance.Execute(new DialogueRenderingStartedNotification());
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
        }

        private bool CanCloseHeadDialogueFromUi(int slot, HeadDialogue head)
        {
            return !_gameStateManager.IsDebugging && !GameTimeProvider.Instance.IsPaused &&
                _gameStateManager.GetCurrentState() == GameState.Cutscene &&
                _view.ChoiceCount == 0 &&
                   _heads.TryGetValue(slot, out HeadDialogue active) &&
                ReferenceEquals(active, head);
        }

        private void UpdateHeadDialogues()
        {
            var camera = Camera.main;
            float unit = _view.Unit;
            Rect safe = GameViewport.Bounds;
            foreach ((int slot, HeadDialogue head) in _heads)
            {
                var actor = _sceneManager.GetCurrentScene()?.GetActorGameEntity(slot);
                if (camera == null || actor.IsNullOrDisposed())
                {
                    head.Bubble.style.display = DisplayStyle.None;
                    continue;
                }
                Vector3 screen = camera.WorldToScreenPoint(actor.Transform.Position + Vector3.up * 4);
                head.Bubble.style.display = screen.z > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                Vector2 size = head.BubbleSize * unit;

                Vector2 half = Vector2.Min(safe.size / 2, size / 2 + Vector2.one * (12 * unit));
                screen.x = Mathf.Clamp(screen.x, safe.xMin + half.x, safe.xMax - half.x);
                screen.y = Mathf.Clamp(screen.y, safe.yMin + half.y, safe.yMax - half.y);
                UI.Toolkit.MenuScreen.PlaceMoving(head.Bubble, (screen.x - size.x / 2) / unit,
                    (Screen.height - screen.y - size.y / 2) / unit, head.BubbleSize.x, head.BubbleSize.y);
            }
        }

        private void CloseHeadDialogue(int slot)
        {
            if (!_heads.Remove(slot, out HeadDialogue head))
            {
                return;
            }

            head.Bubble?.RemoveFromHierarchy();
            head.Waiter.CancelWait();
        }

        private void ClearHeadDialogues()
        {
            foreach (int slot in _heads.Keys.ToArray())
                CloseHeadDialogue(slot);
        }
    }
}
