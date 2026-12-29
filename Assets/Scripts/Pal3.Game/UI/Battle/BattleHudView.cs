// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private readonly BattleSession.ActorPresentationBuffer _actorBuffer = new();

        private readonly BattleHudPresenter _presenter = new();
        private readonly bool _simulateTouchWithMouse;
        private BattleSession _battle;
        private BattleData _data;
        private BattlePreview _preview;
        private BattleHudLayout _layout;
        private readonly Dictionary<string, Texture2D> _spriteTextures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Name, string Tooltip), (string Normal, string Highlight, string Disabled, GUIContent Label)> _buttonSprites = new();
        private readonly Dictionary<string, string> _sequenceSprites = new(StringComparer.OrdinalIgnoreCase);
        private Action _changed;
        private Action<string> _selectActor;
        private Vector2 _listScroll;
        private bool _inputEnabled;
        private Vector2 _pointer;
        private BattleHudViewport _viewport;
        private Vector2 _pageOffset;
        private float _pageScale = 1;
        private IReadOnlyList<BattleHudFocus> _renderFocus = Array.Empty<BattleHudFocus>();
        private string _renderFocusedId;
        private bool _hasInputFocus = true;
        private BattleHudPage _layoutPage;
        private int _layoutCategory;
        private int _layoutMenuRevision;
        private string _scrollFocus;

        public BattleHudView() : this(simulateTouchWithMouse: true)
        {
        }

        internal BattleHudView(bool simulateTouchWithMouse, bool allowToolAiEditing = true)
        {
            _simulateTouchWithMouse = simulateTouchWithMouse;
            _presenter.AllowToolAiEditing = allowToolAiEditing;
        }

        public BattleHudPresenter Presenter => _presenter;

        public void Release()
        {
            _sheet?.Release();
            _sheet = null;
#if PAL3
            if (_swordIcon != null)
            {
                _swordIcon.Release();
                UnityEngine.Object.Destroy(_swordIcon);
                _swordIcon = null;
            }
#endif
            _faces.Clear();
            _verticalNames.Clear();
            _fan = null;
            _fanSelection = null;
            _detailRows = null;
            _details.Clear();
            _battleIcons.Clear();
            SwordBar = null;
            _activeActor = null;
            _rowHeight = AbilityRowHeight;
            ReleaseNativeScrollbar();
            CancelInput();
            ReleasePointers();
            ClearHitControls();
            _spritePixels.Clear();
            _spriteTextures.Clear();
            _buttonSprites.Clear();
            _sequenceSprites.Clear();
            _vitalLabels.Clear();
            _actorControls.Clear();
            _selectedEnemyStatusIcons.Clear();
            _presenter.Synchronize(null);
            _presenter.SetFocusLayout(Array.Empty<(string, float, float)>());
            _vitalDisplay.Detach(_battle);
            _battle = null;
            _data = null;
            _preview = null;
            _selectionOwner = null;
            _gamepadPointingContext = null;
            _gamepadContext = null;
            _changed = _repaint = null;
            _selectActor = null;
            _renderFocus = Array.Empty<BattleHudFocus>();
            _renderFocusedId = _scrollFocus = null;
            _layoutPage = default;
            _layoutCategory = 0;
            _layoutMenuRevision = 0;
            _abilityPreview = null;
            _gamepadPointingDirection = null;
            _hintGamepad = null;
            _commandSelectedByButton = false;
            _inputEnabled = _navigationInput = _touchPointer = false;
            _lastPointer = null;
            _listScroll = Vector2.zero;
            LastDrawnAbilityRowCount = 0;
        }

        public Vector2 GuiScreenOrigin
        {
            get; private set;
        }

        public Rect LastViewport
        {
            get; private set;
        }

        private static GUIStyle Small => BattleHudCanvas.LabelStyle(11, Color.white);

        public void BindBattle(BattleSession combat, BattleData data, BattlePreview preview, Action changed, Action<string> select, Action repaint = null) =>
            BindAndSynchronize(combat, data, preview, changed, select, repaint);

        private IReadOnlyList<BattleActorSnapshot> BindAndSynchronize(BattleSession combat, BattleData data, BattlePreview preview,
            Action changed, Action<string> select, Action repaint)
        {
            if (_battle != combat || _data != data || _preview != preview)
            {
                ReleaseNativeScrollbarControl();
                ReleaseNativeScrollbar();
                ClearHitControls();
                _spritePixels.Clear();
                _spriteTextures.Clear();
                _sequenceSprites.Clear();
                _actorControls.Clear();
                if (_preparedPointerBattle != combat || _preparedPointerPreview != preview)
                    ClearPreparedPointerClock();
                _abilityPreview = null;
                _layout = new BattleHudLayout(combat.Variant);
            }
            _vitalDisplay.Bind(combat);
            _battle = combat;
            _data = data;
            _preview = preview;
            _changed = changed;
            _selectActor = select;
            _repaint = repaint ?? changed;
            return Synchronize(combat);
        }

        public void Draw(BattleSession combat, BattleData data, BattlePreview preview, Rect content, Action changed, Action<string> select, Vector4 safeInsets = default, Action repaint = null, BattleHudInteractionProfile interaction = default)
        {
            if (content.width < 16 || content.height < 16)
            {
                ReleaseNativeScrollbarControl();
                return;
            }

            _nativeScrollbarDrawnInPass = false;
            try
            {
                PrepareGuiInput();
                GuiScreenOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
                LastViewport = content;
                _viewport = new BattleHudViewport(content, safeInsets);
                if (_interaction.Touch != interaction.Touch)
                {
                    // A first tap can arm a target before the touch layout has been painted.
                    string armedTarget = interaction.Touch && !_touchWorldPointer.HasValue ? _touchTargetArmed : null;
                    CancelInput();
                    _touchTargetArmed = armedTarget;
                    ClearHitControls();
                }
                _interaction = interaction;
                _presenter.AllowRepeatControl = true;
                var targets = BindAndSynchronize(combat, data, preview, changed, select, repaint);
                bool inputEnabled = combat.Status == BattleSessionStatus.Running && !combat.IsModalPresentation && GUI.enabled && _hasInputFocus;
                if (_inputEnabled && !inputEnabled)
                    CancelInput();
                else if (!inputEnabled)
                    ReleaseOwnedGuiHotControls();
                _inputEnabled = inputEnabled;
                if (combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running)
                {
                    HandleGuiInput(Event.current, content);
                    ClearHitControls();
                    return;
                }
                _lastPointer ??= Event.current.mousePosition;
                if (Event.current.type == EventType.ScrollWheel && _inputEnabled && AcceptGuiPointer &&
                    !ForeignGuiPointer && content.Contains(Event.current.mousePosition))
                {
                    MouseScrolled?.Invoke();
                    TakePointerInput(Event.current.mousePosition, isTouch: false);
                }
                HandleGuiInput(Event.current, content);
                if (ToolkitActive)
                {
                    HandleListScroll(Event.current);
                    return;
                }
                if (Event.current.type == EventType.Repaint)
                    ClearHitControls();
                UpdateMenuLayout();
                var abilities = CaptureVisibleMenu();
                // Repaint can retain the last tap after the touch has opened another page.
                // A touch-capable desktop can still return to mouse input without changing layout.
                bool canHover = _inputEnabled && AcceptGuiPointer && !_navigationInput && !_touchPointer &&
                    Event.current.pointerType != PointerType.Touch;
                _pointer = canHover ? _viewport.ToCanvas(Event.current.mousePosition) : Vector2.negativeInfinity;
                IReadOnlyList<BattleActorSnapshot> actors;
                using (new BattleHudCanvas(_viewport))
                {
                    DrawWheelControls();
                    DrawSceneField();
                    actors = _actorBuffer.Capture(combat);
                    // Selection only changes the painted portraits and health labels.
                    var selected = Event.current.type == EventType.Repaint
                        ? VisiblePointerActors(combat, targets)
                        : Array.Empty<string>();
                    DrawStateCards(actors, selected);
                    DrawSequence(actors, selected);
                    DrawSelectedHealth(actors, selected);
                }
                if (_presenter.Controller != null && _presenter.Page != BattleHudPage.Targets)
                    DrawCommandPage(abilities, actors);
                using (new BattleHudCanvas(_viewport))
                {
                    if (Event.current.type == EventType.Repaint)
                        PublishFocusLayout(targets);
                    if (_presenter.Message != null)
                    {
                        Rect layout = _viewport.BottomControls;
                        GUI.Label(new Rect(layout.x + 210, layout.yMax - 148, Math.Max(100, layout.width - 220), 36),
                            BattleHudDenialText.Format(_presenter.Message, detailed: true, traditional: Traditional), BattleHudCanvas.LabelStyle(13, Color.white, wrap: true));
                    }
                }
            }
            finally
            {
                if (!_nativeScrollbarDrawnInPass)
                    ReleaseNativeScrollbarControl();
            }
        }

        private IReadOnlyList<BattleHudAbility> CaptureVisibleMenu()
        {
            // Target markers use the synchronized candidates. No command list is drawn.
            var menu = _presenter.Page == BattleHudPage.Targets ? default : _presenter.CaptureMenuView();
            _renderFocus = menu.Focus ?? Array.Empty<BattleHudFocus>();
            if (_renderFocusedId != menu.FocusedId)
                _litAt = BattleGui.TimeSeconds;
            _renderFocusedId = menu.FocusedId;
            return menu.Abilities;
        }

        private void DrawCommandPage(IReadOnlyList<BattleHudAbility> abilities, IReadOnlyList<BattleActorSnapshot> actors)
        {
            _pageScale = CommandPageScale;
            _pageOffset = CommandPageOrigin(_pageScale);
            _pointer = (_pointer - _pageOffset) / _pageScale;
            float scale = _viewport.Scale * _pageScale;
            var area = new Rect(_viewport.ToViewport(_pageOffset), new Vector2(_viewport.BottomControls.width * _viewport.Scale, 600 * scale));
            try
            {
                using (new BattleHudCanvas(area, scale))
                {
                    switch (_presenter.Page)
                    {
                        case BattleHudPage.Commands:
                            DrawCommands();
                            break;
                        case BattleHudPage.Skills:
                        case BattleHudPage.Magic:
                        case BattleHudPage.Items:
                            DrawAbilities(abilities);
                            break;
                        case BattleHudPage.Formation:
                            DrawFormation(actors);
                            break;
                        case BattleHudPage.Protection:
                            DrawProtection(actors);
                            if (Event.current.type == EventType.Repaint)
                                _pendingProtectionPaint = null;
                            break;
                        case BattleHudPage.Ai:
                            DrawAi(actors);
                            break;
                    }
                }
            }
            finally
            {
                _pointer = _pointer * _pageScale + _pageOffset;
                _pageOffset = Vector2.zero;
                _pageScale = 1;
            }
        }

        private BattleSession _selectionOwner;
        private (BattleSession Battle, string Controller, BattleHudPage Page)? _gamepadPointingContext;

        private IReadOnlyList<BattleActorSnapshot> Synchronize(BattleSession combat)
        {
            string previousController = _presenter.Controller;
            BattleHudPage previousPage = _presenter.Page;
            string previousTarget = _presenter.Target;
            int? previousPointer = _presenter.CapturedPointerId;
            int previousRevision = _presenter.MenuViewRevision;
            string previousDraft = _presenter.ProtectionSelection;
            _presenter.Synchronize(combat, out var targets);
            bool controllerChanged = _selectionOwner != combat || previousController != _presenter.Controller;
            if (controllerChanged)
            {
                _selectionOwner = combat;
                if (_presenter.Controller != null)
                    PlayMenuSound("wa003");
                _listScroll = Vector2.zero;
                _scrollFocus = null;
            }
            // A fallen companion can reopen the same panel. A canceled touch
            // must not restore the previous draft's focus over the new one.
            bool protectionReset = previousPage == BattleHudPage.Protection && previousRevision != _presenter.MenuViewRevision;
            // The painted buttons still describe the old draft. A new tap must
            // not toggle or confirm the restored selection until it is visible.
            if (protectionReset && previousDraft != _presenter.ProtectionSelection && LastViewport.width > 0)
                _pendingProtectionPaint = _presenter.MenuViewRevision;
            bool menuChanged = controllerChanged || previousPage != _presenter.Page || protectionReset;
            if (menuChanged || previousTarget != _presenter.Target || previousPointer != _presenter.CapturedPointerId)
            {
                if (menuChanged)
                    _focusBeforeTouch = null;
                if (previousPointer is int pointer)
                    _retiredPointers.Add(pointer);
                // Retiring a mouse press cancels its command. The same target
                // page can resume hover once the discarded release arrives.
                bool keepHover = !menuChanged && previousPage == BattleHudPage.Targets &&
                    (previousPointer.HasValue ? previousPointer == 0 && !_touchPointer : _trackingTargetMouse);
                CancelInput();
                _trackingTargetMouse = keepHover;
            }
            var pointingContext = (combat, _presenter.Controller, _presenter.Page);
            if (_gamepadPointingContext != pointingContext)
            {
                _commandSelectedByButton = false;
                _gamepadPointingContext = pointingContext;
                ApplyGamepadPointing();
            }
            return targets;
        }

        // The native UI uses width/textureWidth UVs, cropping padded textures.
        // Stretching the complete power-of-two image shrinks portraits and bars.
        private Texture2D SpriteTexture(string name)
        {
            if (!_spriteTextures.TryGetValue(name, out Texture2D texture))
            {
                texture = _preview.View.GetTexture("basedata.cpk\\ui\\combat\\" + name.Replace('/', '\\') + ".tga");
                texture = name switch
                {
                    "control/MagicList/MagicPanel" => RepairListPanel(texture, BattleHudPage.Magic),
                    "control/ItemList/ItemPanel" => RepairListPanel(texture, BattleHudPage.Items),
                    "control/SkillList/SkillPanel" => RepairListPanel(texture, BattleHudPage.Skills),
                    _ => texture
                };
                _spriteTextures.Add(name, texture);
            }
            return texture;
        }

        private void Sprite(string name, Rect rect, float scale = 1f)
        {
            Texture2D texture = SpriteTexture(name);
            if (texture == null)
                return;
            rect.width = Math.Min(rect.width, texture.width);
            rect.height = Math.Min(rect.height, texture.height);
            GUI.DrawTextureWithTexCoords(BattleHudCanvas.ScaleRect(rect, scale), texture,
                BattleHudCanvas.SpriteUv(texture, rect.size), true);
        }

        internal static string DisabledButtonSprite(string name)
        {
#if PAL3A
            // Five-spirit seals have dedicated crossed-out tabs in MagicList.
            const string prefix = "control/MagicList/";
            if (name is prefix + "water" or prefix + "fire" or prefix + "thunder" or prefix + "wind" or prefix + "earth")
                return prefix + "un" + name.Substring(prefix.Length) + "0";
#endif
            return name + "3";
        }

        private bool IsRenderFocusEnabled(string control)
        {
            if (control == null)
                return true;
            for (int i = 0; i < _renderFocus.Count; i++)
                if (_renderFocus[i].Enabled && string.Equals(_renderFocus[i].Id, control, StringComparison.Ordinal))
                    return true;
            return false;
        }

        // Controls only draw and publish their visible hit rectangles. The
        // input dispatcher is the sole path into the shared presenter.
        internal void SpriteButton(string name, Rect rect, string tooltip = null, bool selected = false, bool disabledImage = true, int category = -1,
            string controlId = null)
        {
            // Command sprites overlap. The dispatcher has already picked one opaque pixel.
            bool hover = _presenter.Page != BattleHudPage.Commands && rect.Contains(_pointer);
            string control = controlId ?? ControlId(name);
            bool enabled = IsRenderFocusEnabled(control);
            // Cache only the fixed artwork names and label. Hit testing still uses
            // the current preview's normal sprite, even when the button is lit.
            if (!_buttonSprites.TryGetValue((name, tooltip), out var sprites))
            {
                sprites = (name + "0", name + "1", DisabledButtonSprite(name), new GUIContent("", tooltip));
                _buttonSprites.Add((name, tooltip), sprites);
            }
            RegisterControl(control, rect, SpriteTexture(sprites.Normal));
            // The active tab, AI flags and protection portraits describe the displayed state.
            // Navigation focus has its own pulse and must not change that state.
            bool toggle = control?.StartsWith("flag:", StringComparison.Ordinal) == true || control?.StartsWith("protect:", StringComparison.Ordinal) == true;
            bool lit = category >= 0 ? _presenter.Category == category : selected || !toggle && (hover || control == _renderFocusedId);
            string sprite = !enabled && disabledImage ? sprites.Disabled : lit ? sprites.Highlight : sprites.Normal;
            Color before = GUI.color;
            if (!enabled && !disabledImage)
                GUI.color = new Color(1, 1, 1, .4f);
            if (_navigationInput && control == _renderFocusedId)
            {
                // Native control backgrounds contain their own glyphs. Pulse tint,
                // not opacity, so focus cannot reveal different lettering below.
                float pulse = .7f + .3f * Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f);
                GUI.color *= new Color(pulse, pulse, pulse, 1f);
            }
            else if (toggle && hover)
                GUI.color *= new Color(1, .9f, .7f, 1);
            Sprite(sprite, rect);
            GUI.color = before;
            GUI.Label(rect, sprites.Label);
        }

        private void TextButton(Rect rect, string text, string controlId, string tooltip = null, int fontSize = 0)
        {
            bool enabled = controlId != null && IsRenderFocusEnabled(controlId);
            RegisterControl(controlId, rect);
            Color previous = GUI.color;
            if (!enabled || !_inputEnabled)
                GUI.color = new Color(1, 1, 1, .4f);
            GUIStyle style = new GUIStyle(BattleGui.Button)
            {
                alignment = TextAnchor.MiddleCenter,
                fixedWidth = 0f,
                fixedHeight = 0f,
            };
            if (fontSize > 0)
                style.fontSize = fontSize;
            if (_navigationInput && controlId == _renderFocusedId)
                style.normal = style.onNormal;
            else if (!_navigationInput && enabled && _inputEnabled && rect.Contains(_pointer))
                style.normal = style.hover;
            GUI.Label(rect, tooltip == null ? new GUIContent(text) : new GUIContent(text, tooltip), style);
            GUI.color = previous;
        }

        public string NavigationFocusedControl
        {
            get
            {
                // The spirit wheel is drawn by the preview, outside the command
                // panel. Its pointer focus is also the next confirmation target.
                string focus = _presenter.FocusedId;
                return _navigationInput || focus?.StartsWith("wheel:", StringComparison.Ordinal) == true ? focus : null;
            }
        }

        private string ActorName(BattleActorSnapshot actor) => _data.Database.CombatActorInfos.TryGetValue(actor.ActorId, out var info) ? info.Name : actor.ActorId.ToString();
    }
}
