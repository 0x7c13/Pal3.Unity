// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SkiPresentation
    {
        private VisualElement _skiPanel;
        private VisualElement _runPanel;
        private VisualElement _clock;
        private VisualElement _boostButton;
        private VisualElement _notice;
        private VisualElement _proceed;
        private VisualElement _discard;
        private Label _hint;
        private Label _message;
        private Label _proceedText;
        private Label _boostText;
        private Image _tens;
        private Image _ones;
        private Image _snowball;
        private readonly Label[] _loot = new Label[3];

        private void CreateHud(Sprite timer)
        {
            _skiPanel = MenuPage.Box(_screen.Hud.Root, Rect.zero);
            _skiPanel.style.width = _skiPanel.style.height = Length.Percent(100);
            _runPanel = MenuPage.Box(_skiPanel, Rect.zero);
            _runPanel.style.width = _runPanel.style.height = Length.Percent(100);
            _clock = MenuPage.Add(_skiPanel, new Image { sprite = timer }, new Rect(0, 0, 119, 92));
            _tens = MenuPage.Add(_clock, new Image(), new Rect(48, 16, 32, 24));
            _ones = MenuPage.Add(_clock, new Image(), new Rect(48, 40, 32, 24));
            _snowball = MenuPage.Add(_runPanel, new Image(), new Rect(0, 0, 56, 64));

            VisualElement ActionKey(VisualElement parent, string caption, Rect rect, Action action, bool modal = false)
            {
                var key = MenuPage.Box(parent, rect, "control");
                key.pickingMode = PickingMode.Position;
                MiniGameHud.Caption(key, caption, new Rect(Vector2.zero, rect.size), 21);
                key.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button == 0 && _screen.CanAcceptInput && !_disposed &&
                        (modal ? CanAcceptModal() : _state.Mode == SkiRoundMode.Running) &&
                        (key != _boostButton || _state.WarningVisible))
                    {
                        if (!modal)
                            UI.UiSound.Play();
                        action?.Invoke();
                    }
                    e.StopPropagation();
                });
                return key;
            }

            ActionKey(_runPanel, Localized("结束", "結束"), new Rect(20, 18, 100, 52), _actions.Cancel);
            var jump = ActionKey(_runPanel, Localized("跳跃", "跳躍"), new Rect(0, 0, 146, 72), _actions.Jump);
            _boostButton = ActionKey(_runPanel, "加速", new Rect(0, 0, 146, 72), _actions.Accelerate);
            _boostText = MiniGameHud.Caption(_runPanel, "", new Rect(0, 0, 146, 36), 16);
            _boostText.AddToClassList("plaque");
            for (int i = 0; i < _loot.Length; i++)
            {
                _loot[i] = MiniGameHud.Caption(_skiPanel, "", new Rect(0, 14 + i * 40, 360, 36));
                _loot[i].AddToClassList("plaque");
            }

            _notice = MenuPage.Box(_skiPanel, new Rect(0, 0, 600, 330), "plaque");
            _message = MiniGameHud.Caption(_notice, "", new Rect(24, 24, 552, 148), 25);
            _message.enableRichText = true;
            _message.style.whiteSpace = WhiteSpace.Normal;
            _message.AddToClassList("gold");
            _hint = MiniGameHud.Caption(_notice, InputHint, new Rect(15, 174, 570, 52), 17);
            _proceed = ActionKey(_notice, "", new Rect(202, 246, 196, 58), _actions.Acknowledge, true);
            _proceedText = _proceed.Q<Label>();
            _proceed.AddToClassList("selected");
            _discard = ActionKey(_notice, Localized("放弃奖励并继续", "放棄獎勵並繼續"), new Rect(316, 246, 196, 58),
                () => { if (_overflow) _actions.AbandonRewards?.Invoke(); }, true);
            _skiPanel.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && CanAcceptModal())
                    _actions.Acknowledge?.Invoke();
            });
            _skiPanel.RegisterCallback<GeometryChangedEvent>(e =>
            {
                float w = e.newRect.width, h = e.newRect.height;
                _clock.style.left = w - 119;
                _snowball.style.left = w - 144;
                _snowball.style.top = h / 2 - 90;
                jump.style.left = w - 166;
                jump.style.top = _boostButton.style.top = h - 94;
                _boostButton.style.left = _boostText.style.left = 20;
                _boostText.style.top = h - 140;
                foreach (var label in _loot)
                    label.style.left = (w - 360) / 2;
                _notice.style.left = (w - 600) / 2;
                _notice.style.top = (h - 330) / 2;
            });
        }

        private void RefreshHud(bool instructions, bool running, bool result, bool overflow)
        {
            _clock.visible = !instructions && !result;
            _tens.sprite = _numberSprites[_state.Seconds / 10];
            _ones.sprite = _numberSprites[_state.Seconds % 10];
            _snowball.sprite = _warningSprites[_state.WarningFrame];
            _snowball.visible = running && _state.WarningVisible && !Application.isMobilePlatform;
            _boostButton.style.opacity = _state.WarningVisible ? 1 : .55f;
            _boostText.text = _state.WarningVisible ? Localized("连点加速", "連點加速") : Localized("后半程开启", "後半程開啟");
            for (int i = 0; i < _loot.Length; i++)
            {
                float alpha = i < _state.Collected.Count && !result ? _state.CollectionAlpha(i) : 0;
                var label = _loot[i];
                label.visible = alpha > 0;
                if (alpha > 0)
                {
                    int item = _state.Collected[i];
                    if (label.userData is not int previous || previous != item)
                    {
                        label.userData = item;
                        label.text = _pickupPrefix + _itemName(item);
                    }
                    label.style.opacity = alpha;
                }
            }
            _proceed.style.opacity = CanAcceptModal() ? 1 : .6f;
            if (_displayedMode == _state.Mode && _overflow == overflow)
                return;
            _displayedMode = _state.Mode;
            _overflow = overflow;
            _runPanel.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
            _notice.style.display = IsModalMode ? DisplayStyle.Flex : DisplayStyle.None;
            _skiPanel.pickingMode = IsModalMode ? PickingMode.Position : PickingMode.Ignore;
            if (!IsModalMode)
                return;
            _hint.visible = instructions;
            _discard.visible = result && overflow;
            _proceed.style.left = result && overflow ? 88 : 202;
            _proceedText.text = instructions ? Localized("开始滑雪", "開始滑雪") :
                overflow ? Localized("重新领取", "重新領取") : Localized("继续", "繼續");
            _message.style.height = instructions ? 148 : 206;
            _message.text = instructions ? InstructionsText() : ResultText(overflow);
        }
    }
}
#endif
