// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using Scene.Details;
    using Settings;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.UI;

    // A plugin selects the original window. Both styles share the prefab, so a change
    // in the plugin menu applies to the next dialogue without a restart.
    public sealed partial class DialogueManager
    {
        private readonly GameSettings _gameSettings;
        private readonly ScenePackStore _plugins;
        private DialoguePortraitFade[] _portraitFades;
        private bool _usesOriginalStyle;
        private bool _styleOutdated;

        private bool IsOriginalStyleEnabled() =>
            _gameSettings.ToonSceneDetails && _plugins.IsActive(ScenePack.DialogueAddress);

        private void OnPluginsChanged() => _styleOutdated = true;

        private void OnGameSettingsChanged(string settingName)
        {
            if (settingName == nameof(GameSettings.ToonSceneDetails))
                _styleOutdated = true;
        }

        /// <summary>
        /// Call only before new text or choices are laid out. A visible window keeps its style.
        /// </summary>
        private void RefreshDialogueStyle()
        {
            if (!_styleOutdated)
                return;
            _styleOutdated = false;
            bool original = IsOriginalStyleEnabled();
            if (original != _usesOriginalStyle)
                ApplyDialogueStyle(original);
        }

        private void ApplyDialogueStyle(bool original)
        {
            _usesOriginalStyle = original;
            if (original)
            {
                _dialogueSkin.Clear(_dialogueBackgroundImage);
                _dialogueBackgroundImage.raycastTarget = false;
                if (_originalFrame == null)
                    CreateOriginalFrame();
            }
            else
            {
                _dialogueSkin.ApplyDialogue(_dialogueBackgroundImage);
            }

            foreach (TextMeshProUGUI label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                label.fontSize = label.fontSizeMax = DialogueBodyFontSize;
                label.fontSizeMin = DialogueBodyFontSize - 2;
                label.enableAutoSizing = !original;
                label.lineSpacing = original ? 0 : 8; // The original line height is part of the formatted text.
            }
            foreach (DialoguePortraitFade fade in _portraitFades)
                fade.enabled = !original;

            // Built again in the new style by the next timed dialogue.
            if (_timedDialogueIndicator != null)
                Object.Destroy(_timedDialogueIndicator.gameObject);
            _timedDialogueIndicator = null;

            if (_choiceScroll != null)
                StyleChoicePanel();
            _layoutSize = default;
            SetDialogueFrameVisible(_dialogueBackgroundImage.enabled);
        }

        private void StyleChoicePanel()
        {
            var panel = _dialogueSelectionButtonsCanvas.GetComponent<Image>();
            if (_usesOriginalStyle)
            {
                _dialogueSkin.Clear(panel);
                if (_originalChoiceFrame == null)
                {
                    _originalChoiceFrame = CreateFrameRect("Original choice frame", panel.transform);
                    _originalChoiceFrame.SetAsFirstSibling();
                    _dialogueSkin.ApplyOriginalFrame(_originalChoiceFrame);
                }
            }
            else
            {
                _dialogueSkin.ApplyPanel(panel);
            }
            if (_originalChoiceFrame != null)
                _originalChoiceFrame.gameObject.SetActive(_usesOriginalStyle);
        }

        private void SetDialogueFrameVisible(bool visible)
        {
            _dialogueBackgroundImage.enabled = visible;
            if (_originalFrame != null)
            {
                _originalFrame.gameObject.SetActive(visible && _usesOriginalStyle);
                _pageArrowLayer.gameObject.SetActive(visible && _usesOriginalStyle);
            }
        }

        // The time bar takes the place of the ornament on the lower rim. PAL3A has no ornament.
        private void SetFrameOrnamentVisible(bool visible)
        {
#if PAL3
            if (_originalFrameOrnament != null)
                _originalFrameOrnament.enabled = visible;
#endif
        }
    }
}
