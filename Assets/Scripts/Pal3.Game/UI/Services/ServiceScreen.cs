// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Services
{
    using System;
    using System.Linq;
    using Input;
    using Party;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class ServiceScreen : ItemPage
    {
        private enum Act
        {
            Use, Chat, Inspect, Previous, Next, Yes, No, Less, More, Down, Up, Grade, Maximum
        }

        private const int PageSize = 6;
        private ServiceMenu _data;
        private int _index;
        private Action _commit;
        private string _question;
        private string _detail;
        private string _accept;
        private string _decline;
        private bool _yes;

        internal bool Transparent => _data.Transparent;

        private CraftingViewModel Recipes => _data.Recipes;
        private int Count => Recipes?.Entries.Count ?? _data.Choices.Count;
        private CraftingEntry Recipe => _index >= 0 ? Recipes?.Entries[_index] : null;
        private ServiceChoice Choice => Recipes == null && _index >= 0 ? _data.Choices[_index] : null;
        private bool Catalogue => Recipes != null || Choice?.Item > 0;
        private int Start => Catalogue ? _index / PageSize * PageSize : 0;
        private bool CanInspect => Recipe != null || Choice?.Item > 0 || _data.Product > 0;

        private bool ChatAvailable =>
#if PAL3A
            Recipe?.Chat != null ||
#endif
            Recipes?.Talk != null;

        protected override MenuSection Page => _data.Page;
        protected override bool TabNavigation => false;
#if PAL3
        protected override bool BlockTabs => IsPresenting || base.BlockTabs;

        protected override bool AcceptsPointer(VisualElement target) => !IsPresenting && base.AcceptsPointer(target);

#endif
        protected override bool CanBrowseList => !BlockTabs && Catalogue;

        internal static ServiceScreen Create(Transform owner, InputManager input, InputPromptStyle prompts, Func<bool> canUse,
            PartyMenu menu, ServiceMenu data, int money) =>
            Open<ServiceScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen.EnableListInput(screen.OnWheel);
                screen.Present(data, money);
            });

        internal void Present(ServiceMenu data, int money)
        {
            bool same = _data != null && _data.Title == data.Title && (Recipes == null) == (data.Recipes == null) && !_data.Transparent;
            if (!same)
            {
                ResetInput();
                ClearExhibit();
            }
            int previous = _index;
            bool sameRecipes = data.Recipes != null && _data?.Recipes == data.Recipes;
            int selection = same && !Catalogue ? _index : data.Selection;
            _data = data;
            _menu.Money = money;
            _index = Count == 0 ? -1 : Math.Clamp(selection, 0, Count - 1);
            if (_header == null)
                return;
            DismissNotice();
            if (sameRecipes && previous >= 0 && previous / PageSize == _index / PageSize)
                RefreshRecipe();
            else
                BuildContent(!same);
            Navigation();
            if (!string.IsNullOrEmpty(Recipes?.Feedback))
                Notify(Recipes.Feedback);
#if PAL3
            if (data.Pawnshop?.Rested == true)
                Notify(T("全队已恢复", "全隊已恢復"));
#endif
        }

        private void Select(int index)
        {
            if ((uint)index >= Count || index == _index)
                return;
            if (Recipes != null)
                Recipes.SelectEntry(index);
            else
            {
                _index = index;
                if (Catalogue)
                    BuildContent(false);
                else
                    DrawList();
            }
        }

        private void PageBy(int step)
        {
            int start = Start + step * PageSize;
            if (Catalogue && start >= 0 && start < Count)
                Select(Math.Min(Count - 1, start + _index % PageSize));
        }

        protected override void StepSection(int step)
        {
            if (!BlockTabs && Recipes != null)
            {
                int n = Recipes.Filters.Length;
                Recipes.SelectFilter((Recipes.FilterIndex + n + step) % n);
            }
        }

        private void OnWheel(WheelEvent e)
        {
            if (ReadWheel(e, _list, .11f))
                PageBy(e.delta.y > 0 ? 1 : -1);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (!_list.worldBound.Contains(start))
                return;
            ResetInput();
            if (Mathf.Abs(delta.y) > Mathf.Abs(delta.x))
                PageBy(delta.y < 0 ? 1 : -1);
            else
                StepSection(delta.x < 0 ? 1 : -1);
        }

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
#if PAL3
                if (_data.Invest != null && _data.Maximum > 0)
                {
                    if (keys.f2Key.wasPressedThisFrame)
                        return ShortcutAction(keys, Act.Maximum);
                    if (keys.spaceKey.wasPressedThisFrame && NextGrade <= _data.Maximum)
                        return ShortcutAction(keys, Act.Grade);
                }
#endif
                if (CanInspect && keys.iKey.wasPressedThisFrame)
                    return ShortcutAction(keys, Act.Inspect);
                if (ChatAvailable && keys.f2Key.wasPressedThisFrame)
                    return ShortcutAction(keys, Act.Chat);
                if (Catalogue && (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame))
                    return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? Act.Previous : Act.Next);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
#if PAL3
                if (_data.Invest != null && _data.Maximum > 0)
                {
                    if (pad.buttonNorth.wasPressedThisFrame)
                        return ShortcutAction(pad, Act.Maximum);
                    if (pad.buttonWest.wasPressedThisFrame && NextGrade <= _data.Maximum)
                        return ShortcutAction(pad, Act.Grade);
                }
#endif
                if (CanInspect && pad.rightStickButton.wasPressedThisFrame)
                    return ShortcutAction(pad, Act.Inspect);
                if (ChatAvailable && pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, Act.Chat);
                if (Catalogue && (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                    return ShortcutAction(pad, pad.leftShoulder.wasPressedThisFrame ? Act.Previous : Act.Next);
            }
            return false;
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            bool confirm = command == MenuCommand.Confirm;
            bool horizontal = command is MenuCommand.Left or MenuCommand.Right;
            if (!confirm && !horizontal && command is not (MenuCommand.Previous or MenuCommand.Next))
                return;
            int step = command is MenuCommand.Previous or MenuCommand.Left ? -1 : 1;
#if PAL3
            if (IsPresenting)
            {
                SuppressDefaultSound();
                return;
            }
#endif
            if (_commit != null)
            {
                if (confirm)
                    Resolve(hit is Act answer ? answer == Act.Yes : _yes);
                else if (_decline != null)
                {
                    _yes = step < 0;
                    DrawQuestion();
                }
                return;
            }
#if PAL3
            if (_data.Invest != null)
            {
                InvestmentInput(confirm, horizontal, step, hit);
                return;
            }
#endif
            if (!confirm)
            {
                if (horizontal && Choice?.Adjust != null)
                    Choice.Adjust(step);
                else if (horizontal && Recipes != null && UsingJoystick)
                    StepSection(step);
                else if (horizontal && Catalogue)
                    PageBy(step);
                else if (Count > 0)
                    Select(Catalogue ? _index + step : (_index + Count + step) % Count);
                return;
            }

            if (hit is int i)
            {
                if (i < 0)
                {
                    if (~i != Recipes.FilterIndex)
                        Recipes.SelectFilter(~i);
                    return;
                }
                Select(i);
                if (Catalogue || Choice?.Adjust != null)
                    return;
            }

            switch (hit)
            {
                case Act.Previous:
                case Act.Next:
                    PageBy(hit is Act.Next ? 1 : -1);
                    return;
                case ValueTuple<int, int> policy:
                    _index = policy.Item1;
                    Choice.Adjust(policy.Item2);
                    return;
                case Act.Inspect:
                    Inspect();
                    return;
                case Act.Chat:
#if PAL3A
                    if (Recipe?.Chat != null)
                    {
                        Ask(T("闲聊", "閒聊"), Recipe.Chat(), () => { }, "知道了", null);
                        return;
                    }
#endif
                    Recipes.Talk?.Invoke();
                    return;
            }

#if PAL3
            if (_data.Pawnshop != null)
                _data.Pawnshop.Selection = _index;
#endif
            if (Recipe is { } recipe && (recipe.CanLearn || recipe.CanCraft))
                UseRecipe(recipe);
            else if (Choice?.Adjust != null)
                Choice.Adjust(1);
            else if (Choice?.Item > 0)
                Inspect();
            else if (Choice?.Run != null)
            {
                if (_data.Transparent && _data.Back == null)
                    Ask(T("许愿池", "許願池"), $"{T("确定选择", "確定選擇")}「{Choice.Label}」？\n" + T("确定后无法更改。", "確定後無法更改。"), Choice.Run);
                else if (_data.ShowParty && _index == 0)
                    Ask(T("确认休息", "確認休息"), string.IsNullOrEmpty(_data.RestPrompt)
                        ? Balance : _data.RestPrompt + "\n" + Balance, Choice.Run, T("确认", "確認"));
                else if (_data.Product > 0 && Choice.Value != null)
                    Ask(_data.ProductName, $"{T("让", "讓")}{Choice.Label}{T("研习这张药方？", "研習這張藥方？")}" +
                        (Choice.Known ? T("\n已经习得，将不会增加新药方。", "\n已經習得，將不會增加新藥方。") : ""), Choice.Run);
                else
                    Choice.Run();
            }
            else
                SuppressDefaultSound();
        }

        private void UseRecipe(CraftingEntry entry)
        {
            string materials = string.Join("、", entry.Materials.Select(m => $"{m.Name} ×{m.Required}"));
#if PAL3A
            string cost = entry.CanLearn ? $"{T("赠送", "贈送")} {entry.BlueprintName} {T("给", "給")}{entry.ActorName}" : $"消耗 {materials}";
            Ask(entry.ProductName, entry.Speech + "\n" + cost, entry.CanLearn ? entry.Learn : entry.Craft,
                string.IsNullOrWhiteSpace(entry.Accept) ? null : entry.Accept,
                string.IsNullOrWhiteSpace(entry.Decline) ? "取消" : entry.Decline);
#elif PAL3
            string outcome = entry.IsMedicine ? $"成功率 {entry.SuccessChance}%　" + T("失败也会消耗材料", "失敗也會消耗材料") : T("确认冶炼？", "確認冶煉？");
            Ask(entry.ProductName, $"{outcome}\n消耗 {materials}", entry.Craft);
#endif
        }

        private void Ask(string title, string detail, Action commit, string accept = null, string decline = "取消")
        {
            UiSound.Play(UiCue.Open);
            _question = title;
            _detail = detail;
            _commit = commit;
            _accept = accept ?? T("确认", "確認");
            _decline = decline;
            _yes = decline == null;
            DrawQuestion();
            Navigation();
        }

        private void Resolve(bool accept)
        {
            var commit = _commit;
            _commit = null;
            CloseOverlay();
            if (accept)
                commit();
            UiSound.Play(accept ? UiCue.Confirm : UiCue.Back);
        }

        protected override void Back()
        {
#if PAL3
            if (IsPresenting)
            {
                SuppressDefaultSound();
                return;
            }
#endif
            if (_commit != null)
                Resolve(_decline == null);
            else
                _data.Back?.Invoke();
        }
    }
}
