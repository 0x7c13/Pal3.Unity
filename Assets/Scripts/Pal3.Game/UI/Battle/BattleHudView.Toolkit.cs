// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using Engine.Services;
    using Game.Data;
    using Game.UI.Field;
    using Game.UI.Toolkit;
    using UnityEngine;
    using static Game.UI.Field.FieldHud;

    public sealed partial class BattleHudView
    {
        private static readonly Color Paper = new Color32(255, 246, 225, 255);
        private static readonly Color Accent = MenuArt.Accent(Palette);
        private static readonly Color Line = new(1, .95f, .82f, .27f);
        private static readonly Color Warm = new(.98f, .72f, .36f, .22f);
        private readonly Dictionary<int, Texture> _faces = new();
        private BattleSheet _sheet;
        private Rect _menuBounds;
        private double _pageStart;
        private string _activeActor;
        private float _rowHeight = AbilityRowHeight;

        internal bool ToolkitActive => _sheet != null;

        private bool Traditional => _data?.Resources?.Codepage == 950;

        private string T(string simplified, string traditional) => Traditional ? traditional : simplified;

        internal string AutomaticToggleLabel => !ShowGamepadHints ? T("取消自动战斗", "取消自動戰鬥") : HintPad switch
        {
            UnityEngine.InputSystem.DualShock.DualShockGamepad => T("取消自动战斗 (Options)", "取消自動戰鬥 (Options)"),
            UnityEngine.InputSystem.Switch.SwitchProController => T("取消自动战斗 (+)", "取消自動戰鬥 (+)"),
            _ => T("取消自动战斗 (Menu)", "取消自動戰鬥 (Menu)")
        };

        internal void Attach(FieldHud hud)
        {
            _sheet?.Release();
            _sheet = hud != null ? new BattleSheet(hud) : null;
            _presenter.ConfirmSwordUse = ToolkitActive;
        }

        internal void HideSheet() => _sheet?.Hide();

        private Texture Portrait(BattleActorSnapshot actor)
        {
            int identity = BattleData.PlayerIdentity(actor.ActorId);
            if (identity < 0)
                return null;

            if (!_faces.TryGetValue(identity, out var face))
            {
                // Use the combat form for portraits (e.g. red Long Kui), independent of the field model.
                string name = actor.ActorId.ToString();
                face = ServiceLocator.GetExisting<GameResourceProvider>()?.GetActorAvatarTexture(name, name + "a")?.NativeObject as Texture;
                if (face == null)
                    face = SpriteTexture(_layout.StateFace(identity));
                _faces[identity] = face;
            }
            return face;
        }

        private void UpdateMenuLayout()
        {
            bool sameMenu = _layoutPage == _presenter.Page && _layoutCategory == _presenter.Category &&
                _activeActor == _presenter.Controller;
            if (sameMenu && _layoutMenuRevision == _presenter.MenuViewRevision)
                return;
            if (!sameMenu)
                _highlightedAbility = null;

            ReleaseNativeScrollbarControl();
            _pageStart = BattleGui.TimeSeconds;
            _activeActor = _presenter.Controller;
            if (_layoutPage != _presenter.Page)
                Array.Clear(_formationMotion, 0, _formationMotion.Length);
            _layoutPage = _presenter.Page;
            _layoutCategory = _presenter.Category;
            _layoutMenuRevision = _presenter.MenuViewRevision;
            _abilityPreview = null;
            _glide = null;
            _listScroll = Vector2.zero;
            _touchPanel = default;
            _touchScrollLimit = 0;
            _scrollFocus = null;
            ResetTouchGesture();
        }

        internal void Present(RenderTexture scene, BattleHudViewport viewport, bool touch, Rect automatic,
            BattleResultPresentation result, Texture gameOver, float resultFrameOffset)
        {
            _viewport = viewport;
            LastViewport = viewport.Viewport;
            _interaction = new BattleHudInteractionProfile(touch);
            _presenter.AllowRepeatControl = true;
            _sheet.Begin(scene, viewport);
            ClearHitControls();
            _menuBounds = default;
            SwordBar = null;
            UpdateMenuLayout();
            bool running = !_battle.IsModalPresentation && _battle.Status == BattleSessionStatus.Running;
            _inputEnabled = running && !_battle.IsCoAttackPresentationBlockingInput && _hasInputFocus;
            if (_battle.IsPreparingPresentation)
                Notice(T("正在准备战斗影片…", "正在準備戰鬥影片…"), viewport.CanvasSize.y * .5f - 22);
            else if (running)
            {
                var actors = _actorBuffer.Capture(_battle);
                var targets = _presenter.Page == BattleHudPage.Targets ? WorldSelectionActors() : Array.Empty<BattleActorSnapshot>();
                var selected = VisiblePointerActors(_battle, targets);
                var abilities = CaptureVisibleMenu();
                _pointer = _inputEnabled && !_navigationInput && !_touchPointer && _lastPointer.HasValue ?
                    _viewport.ToCanvas(_lastPointer.Value) : Vector2.negativeInfinity;
                ShowParty(actors, selected);
                _sheet.NextSection(scale: CornerScale);
                float timelineBottom = ShowTimeline(actors, selected);
                _sheet.NextSection();
                ShowHealth(actors, selected);
                ShowSpiritWheel();
                bool commands = _presenter.Controller != null && _presenter.Page == BattleHudPage.Commands;
                _sheet.NextSection(visible: commands);
                if (commands)
                    ShowCommands();
                _sheet.NextSection();
                if (_presenter.Controller != null && !commands)
                {
                    switch (_presenter.Page)
                    {
                        case BattleHudPage.Targets:
                            ShowTargetHint(actors);
                            break;
                        case BattleHudPage.Sword:
                            ShowSwordChoice();
                            break;
                        case BattleHudPage.Formation:
                            ShowFormation(actors);
                            break;
                        case BattleHudPage.Ai:
                            ShowStrategy();
                            break;
                        case BattleHudPage.Protection:
                            ShowProtection(actors);
                            _pendingProtectionPaint = null;
                            break;
                        default:
                            ShowAbilities(abilities);
                            break;
                    }
                }
                _sheet.NextSection();
                PublishFocusLayout(targets);
                if (automatic.width > 0)
                {
                    Rect r = new(viewport.ToCanvas(automatic.position), automatic.size / viewport.Scale);
                    _sheet.Fill(r, Ink, Gold, 4);
                    _sheet.Text(r, AutomaticToggleLabel, ShowGamepadHints ? 14 : 16, Gold);
                }
                float messageBottom = _preview.ShowMessages(_sheet, _battle, viewport.CanvasSize, _menuBounds, timelineBottom + 10);
                if (_presenter.Message != null)
                    Notice(BattleHudDenialText.Format(_presenter.Message, detailed: true, traditional: Traditional), messageBottom);
            }
            if (result is { Completed: false })
                ShowResults(result, resultFrameOffset);
            if (result != null && _battle.Result.GameOver && (result.Completed || result.ScreenOpacity > 0))
                ShowGameOver(gameOver, result.Completed, result.Completed ? 1 : result.ScreenOpacity);
            _sheet.End();
        }

        // The timeline and five-spirit wheel share the top-right origin of their HUD sections.
        private const float CornerScale = .9f;

        private Vector2 CornerPoint(Vector2 point) =>
            Vector2.Lerp(new Vector2(_viewport.CanvasSize.x, 0), point, CornerScale);

        private void Notice(string text, float top)
        {
            float width = Mathf.Min(448, _viewport.CanvasSize.x - 32);
            Rect bounds = new((_viewport.CanvasSize.x - width) / 2, top, width, 44);
            BattlePreview.AvoidMenu(ref bounds, _menuBounds, _viewport.CanvasSize.x);
            if (_battle.Result?.GameOver == true)
                _sheet.Fill(bounds, Ink, Line, 3);
            else
                _sheet.Backdrop(bounds, .12f, edge: Line);
            _sheet.Text(bounds, text, 16, Gold, wrap: true);
        }

        private static Rect Circle(Vector2 center, float radius) =>
            new(center.x - radius, center.y - radius, radius * 2, radius * 2);

        private void Icon(string sprite, Rect rect, Color tint)
        {
            Texture2D texture = SpriteTexture(sprite);
            if (texture == null)
                return;
            _sheet.Art(rect, texture, tint, BattleHudCanvas.SpriteUv(texture, rect.size));
        }

        private float Entrance => MenuMotion.EaseOut((float)(BattleGui.TimeSeconds - _pageStart) / .18f);
    }
}
