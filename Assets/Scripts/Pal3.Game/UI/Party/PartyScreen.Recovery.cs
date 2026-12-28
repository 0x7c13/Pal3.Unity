// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class PartyScreen
    {
        private const int PageSize = 4;
        private const float MedicineHeight = 532;
        private const float MedicineGap = 28;
        private List<Remedy> _items;
        private int _item;
        private VisualElement _panel;
        private IVisualElementScheduledItem _panelEntrance;
        private VisualElement _preview;

        private bool Healing => _items != null;
        private int MedicinePage => _item / PageSize;
        private int LastMedicinePage => (_items.Count - 1) / PageSize;
        private VisualElement TargetCard => _cards[_menu.Selected];
        private PartyMember Target => _menu.Members[_menu.Selected];

        protected override bool CanBrowseList => Healing && _items.Count > PageSize;

        private void ScrollMedicines(WheelEvent e)
        {
            if (ReadWheel(e, _panel))
                MedicineCommand(e.delta.y > 0 ? MenuCommand.Right : MenuCommand.Left, null);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (!_panel.worldBound.Contains(start))
                return;
            MedicineCommand(ConsumePageSwipe(delta) > 0 ? MenuCommand.Right : MenuCommand.Left, null);
        }

        private void OpenMedicines()
        {
            ResetInput();
            _items = _menu.Medicines();
            _item = 0;
            UpdateStats();
            Navigation();
            ShowMedicines();
        }

        private void ShowMedicines()
        {
            foreach (var card in _cards)
                card.EnableInClassList("frosted", card != TargetCard);
            TargetCard.BringToFront();
            _header.AddToClassList("frosted");
            float u = U;
            float w = 500 * u;
            float h = MedicineHeight * u;
            float x = TargetCard.style.left.value.value;
            float cw = TargetCard.style.width.value.value;
            bool left = x + cw / 2 <= _bounds.center.x;
            float px = Mathf.Clamp(left ? x + cw + 46 * u : x - w - 46 * u, _bounds.x, _bounds.xMax - w);
            float py = _bounds.center.y - h / 2;
            float shift = left ? Mathf.Min(0, px - x - cw - 32 * u) : Mathf.Max(0, px + w + 32 * u - x);
            float dy = 0;
            if (_portrait)
            {
                float cardHeight = TargetCard.style.height.value.value;
                shift = _bounds.center.x - x - cw / 2;
                px = _bounds.center.x - w / 2;
                py = _bounds.center.y + (cardHeight + MedicineGap * u - h) / 2;
                dy = py - MedicineGap * u - cardHeight - TargetCard.style.top.value.value;
            }
            else if (_cards.Length == 1)
            {
                shift = -(w + 46 * u) / 2;
                px = x + shift + cw + 46 * u;
            }
            TargetCard.style.translate = new Translate(shift, dy);
            _panel = Box(_page, new Rect(px, py, w, h), "popup");
            DrawMedicines();
            _panelEntrance = Enter(_panel, 0);
        }

        private void CloseMedicines()
        {
            ResetInput();
            // Let clicks reach the cards while the popup fades out.
            foreach (var child in _panel.Children())
                child.pickingMode = PickingMode.Ignore;
            _panelEntrance.Pause();
            _panelEntrance = null;
            _panel.AddToClassList("arriving");
            _panel.schedule.Execute(_panel.RemoveFromHierarchy).StartingIn(200);
            ClearThumbnails();
            _panel = null;
            _preview = null;
            _items = null;
            _header.RemoveFromClassList("frosted");
            foreach (var card in _cards)
                card.RemoveFromClassList("frosted");
            TargetCard.style.translate = StyleKeyword.Null;
            Preview(null);
            UpdateStats();
            Navigation();
        }

        private void MedicineCommand(MenuCommand command, object hit)
        {
            if (_items.Count == 0)
                return;
            int index = _item;
            switch (command)
            {
                case MenuCommand.Confirm when hit is Remedy:
                    index = _items.IndexOf((Remedy)hit);
                    break;
                case MenuCommand.Previous:
                    index--;
                    break;
                case MenuCommand.Next:
                    index++;
                    break;
                case MenuCommand.Left:
                case MenuCommand.Confirm when hit is ActionId.Earlier:
                    if (MedicinePage == 0)
                        return;
                    index -= PageSize;
                    break;
                case MenuCommand.Right:
                case MenuCommand.Confirm when hit is ActionId.Later:
                    if (MedicinePage == LastMedicinePage)
                        return;
                    index = Mathf.Min(_items.Count - 1, index + PageSize);
                    break;
                case MenuCommand.Confirm when hit is null or ActionId.Use:
                    UseMedicine();
                    return;
            }
            index = (index + _items.Count) % _items.Count;
            if (index == _item)
                return;
            bool pageChanged = index / PageSize != MedicinePage;
            _item = index;
            if (pageChanged)
                DrawMedicines();
            else
                HighlightMedicine();
        }

        private void UseMedicine()
        {
            var before = _menu.Members;
            if (!_menu.Use(_items[_item].Id, _menu.Selected))
                return;

            for (int i = 0; i < _cards.Length; i++)
            {
                var member = _menu.Members[i];
                if (i != _menu.Selected && member.Current.AsSpan().SequenceEqual(before[i].Current))
                    continue;
                var card = _cards[i];
                card.Clear();
                DrawCard(card, member, card.style.width.value.value, card.style.height.value.value);
            }
            CloseMedicines();
            Enter(TargetCard.Q(className: _spirits ? "wheel" : "stats"), 0);
        }

        private void DrawMedicines()
        {
            _panel.Clear();
            ClearThumbnails();
            float u = U;
            Box(_panel, new Rect(0, 0, 498 * u, 528 * u)).generateVisualContent +=
                c => MenuArt.Gradient(c, c.visualElement.contentRect, new Color(Accent.r, Accent.g, Accent.b, .12f), Color.clear, true);
            Text(_panel, T("快捷恢复", "快捷恢復"), new Rect(28 * u, 0, 145 * u, 90 * u), 1.52f);
            Text(_panel, Target.Name, new Rect(307 * u, 0, 105 * u, 90 * u), 1.26f, "gold", TextAnchor.MiddleRight);
            var close = HitBox(_panel, new Rect(418 * u, 4 * u, 78 * u, 80 * u), MenuCommand.Back);
            Text(close, "×", new Rect(0, 0, 78 * u, 80 * u), 1.6f, "muted", TextAnchor.MiddleCenter);
            if (_items.Count > PageSize)
            {
                void Arrow(float x, string label, ActionId action, bool enabled)
                {
                    var arrow = HitBox(_panel, new Rect(x * u, 10 * u, 52 * u, 70 * u), action);
                    arrow.SetEnabled(enabled);
                    Text(arrow, label, new Rect(0, 0, 52 * u, 70 * u), 1.5f, "gold", TextAnchor.MiddleCenter);
                }
                Arrow(157, "〈", ActionId.Earlier, MedicinePage > 0);
                Text(_panel, $"{MedicinePage + 1}/{LastMedicinePage + 1}", new Rect(207 * u, 0, 60 * u, 90 * u), 1, "muted", TextAnchor.MiddleCenter);
                Arrow(265, "〉", ActionId.Later, MedicinePage < LastMedicinePage);
            }
            else
                Box(_panel, new Rect(172 * u, 45 * u, 133 * u, 1), "line");
            Box(_panel, new Rect(28 * u, 89 * u, 444 * u, 1), "line");
            if (_items.Count == 0)
            {
                Landscape(_panel, new Rect(30 * u, 110 * u, 440 * u, 255 * u));
                Text(_panel, T("当前没有适用的药品", "當前沒有適用的藥品"), new Rect(0, 370 * u, 500 * u, 70 * u),
                    1.18f, "muted", TextAnchor.MiddleCenter);
                return;
            }
            int start = MedicinePage * PageSize;
            int end = Mathf.Min(_items.Count, start + PageSize);
            for (int i = start; i < end; i++)
            {
                var item = _items[i];
                var row = HitBox(_panel, new Rect(28 * u, (90 + i % PageSize * 90) * u, 444 * u, 90 * u), item);
                var glow = Box(row, new Rect(0, 0, 444 * u, 90 * u), "wash");
                glow.generateVisualContent += MenuArt.DrawFocus;
                ItemIcon(row, item.Id, new Rect(-6 * u, 0, 90 * u, 90 * u));
                Text(row, item.Name, new Rect(83 * u, 0, 164 * u, 90 * u), 1.23f);
                var effect = Text(row, item.Effect.Replace("  ", "\n"), new Rect(244 * u, 0, 119 * u, 90 * u), 1, "number", TextAnchor.MiddleRight);
                int attribute = VitalNames.IndexOf(item.Effect[0]);
                effect.style.color = attribute >= 0 ? Vitals[attribute] : Mint;
                Text(row, "× " + item.Quantity, new Rect(363 * u, 0, 77 * u, 90 * u), 1, "muted", TextAnchor.MiddleRight);
                Box(row, new Rect(0, 89 * u, 444 * u, 1), "line");
            }
            _preview = Box(_panel, new Rect(30 * u, 450 * u, 440 * u, 78 * u));
            HighlightMedicine();
        }

        private void HighlightMedicine()
        {
            foreach (var row in _panel.Children())
            {
                if (row.userData is not Remedy item)
                    continue;
                bool active = item == _items[_item];
                Feedback.Select(row, active, "active");
                row.Q(className: "wash").style.opacity = active ? 1 : 0;
                row.Q<Label>().EnableInClassList("gold", active);
            }
            _preview.Clear();
            Preview(_items[_item]);
        }

        private void Preview(Remedy item)
        {
            float u = U;
            var stats = TargetCard.Q(className: "stats");
            int first = -1;
            for (int i = 0; i < 3; i++)
            {
                int gain = item?.After == null ? 0 : item.After[i] - Target.Current[i];
                stats.Q<Label>("delta" + i).text = gain > 0 ? "+" + gain : "";
                SetFill(stats.Q("gain" + i), (float)gain / Mathf.Max(1, Target.Maximum[i]));
                if (first < 0 && gain > 0)
                    first = i;
            }
            if (item == null)
                return;
            string description = first < 0 ? "解毒" : T("使用后 · ", "使用後 · ") + VitalNames[first];
            Text(_preview, description, new Rect(6 * u, 0, 145 * u, 78 * u), 1.09f, "muted");
            if (first >= 0)
            {
                Text(_preview, $"{Target.Current[first]} →", new Rect(156 * u, 0, 113 * u, 78 * u), 1.24f, "number", TextAnchor.MiddleRight);
                Text(_preview, $"{item.After[first]} / {Target.Maximum[first]}", new Rect(278 * u, 0, 158 * u, 78 * u),
                    1.24f, "number", TextAnchor.MiddleRight).style.color = Mint;
            }
        }
    }
}
