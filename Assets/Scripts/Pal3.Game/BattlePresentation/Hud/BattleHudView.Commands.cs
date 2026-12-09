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
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private static readonly string[] ItemTabSprites =
        {
            "control/ItemList/recover",
            "control/ItemList/attack",
            "control/ItemList/treasure"
        };

        private static readonly string[] ItemTabLabels = { "恢复", "攻击", "仙宝" };

        private static readonly string[] MagicTabSprites =
        {
            "control/MagicList/water",
            "control/MagicList/fire",
            "control/MagicList/thunder",
            "control/MagicList/wind",
            "control/MagicList/earth",
            "control/MagicList/double"
        };

        private static readonly string[] MagicTabLabels = { "水", "火", "雷", "风", "土", "双系" };

        internal int LastDrawnAbilityRowCount
        {
            get; private set;
        }

        private const string RepeatButtonLabel = "重复上次";
        private const string RepeatButtonTooltip = "重复上次行动 (R)";
        private const string RepeatButtonArtwork = "TrickNameBack";
        private const int RepeatArtworkWidth = 161;
        private const int RepeatArtworkHeight = 57;
        internal static readonly Rect RepeatButtonRect = new(38f, 280f, 96f, 30f);

        private static readonly Vector2[] RepeatTextOutlineDirections =
        {
            new(-1f, -1f),
            new(0f, -1f),
            new(1f, -1f),
            new(-1f, 0f),
            new(1f, 0f),
            new(-1f, 1f),
            new(0f, 1f),
            new(1f, 1f),
        };

        internal enum RepeatButtonVisualState
        {
            Normal,
            Hover,
            Focused,
            Pressed,
            Disabled,
        }

        private Texture2D _repeatButtonSourceTexture;
        private readonly Texture2D[] _repeatButtonTextures = new Texture2D[5];
        private GUIStyle _repeatButtonLabelStyle;

        internal RepeatButtonVisualState LastRepeatButtonState
        {
            get; private set;
        }

        internal Texture2D LastRepeatButtonTexture
        {
            get; private set;
        }

        private void DrawCommands()
        {
            Sprite("control/back", new Rect(10, 225, 256, 256));
            // CCBControlWindow creates the sword before the ordinary controls;
            // the overlapping formation/item buttons retain their top layer.
            bool hasActor = _battle.TryGetHudActor(_presenter.Controller, out BattleHudActorInfo actor);
            if (!_layout.IsPal3A && hasActor &&
                actor.MagicSword is { SkillId: > 0 } sword && sword.Energy > 199.9f)
                SpriteButton("control/mj", new Rect(0, 410, 84, 84), tooltip: "魔剑技", disabledImage: false);
            SpriteButton("control/attack", new Rect(63, 381, 46, 46), tooltip: "击 · 普通攻击");
            SpriteButton("control/skill", new Rect(67, 322, 46, 46), tooltip: "技 · 特技");
            SpriteButton("control/magic", new Rect(12, 378, 46, 46), tooltip: "术 · 仙术");
            SpriteButton("control/item", new Rect(66, 433, 46, 46), tooltip: "物 · 恢复／攻击／仙宝");
            SpriteButton("control/defence", new Rect(121, 378, 46, 46), tooltip: "防 · 防御");
            SpriteButton("control/flee", new Rect(100, 417, 46, 46), tooltip: "逃 · 等待逃跑");
            SpriteButton("control/lineup", new Rect(29, 417, 46, 46), tooltip: "阵 · 拖动角色换位");
            SpriteButton("control/ai", new Rect(29, 346, 46, 46), tooltip: "AI · 战斗策略");
            SpriteButton("control/protect", new Rect(100, 346, 46, 46), tooltip: "护 · 援护对象");
            if (_interaction.Touch && hasActor && actor.Side == BattleSide.Ally)
            {
                DrawRepeatButton(RepeatButtonRect, RepeatButtonLabel, controlId: "repeat", tooltip: RepeatButtonTooltip);
            }
        }

        private void DrawRepeatButton(Rect rect, string text, string controlId, string tooltip)
        {
            RegisterControl(controlId, rect);
            RepeatButtonVisualState state = ResolveRepeatButtonState(controlId, rect);
            LastRepeatButtonState = state;

            if (Event.current == null || Event.current.type == EventType.Repaint)
            {
                Rect drawRect = state == RepeatButtonVisualState.Pressed
                    ? new Rect(rect.x, rect.y + 1f, rect.width, rect.height)
                    : rect;
                Texture2D source = SpriteTexture(RepeatButtonArtwork);
                Texture2D styled = GetRepeatButtonTexture(source, state);
                LastRepeatButtonTexture = styled ?? source;

                Color previous = GUI.color;
                try
                {
                    float pulse = state == RepeatButtonVisualState.Focused
                        ? 0.84f + 0.16f * Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f)
                        : 1f;
                    if (styled != null)
                    {
                        GUI.color = previous * new Color(1f, 1f, 1f, pulse);
                        GUI.DrawTexture(drawRect, styled, ScaleMode.StretchToFill, true);
                    }
                    else if (source != null)
                    {
                        Color fallbackTint = state switch
                        {
                            RepeatButtonVisualState.Hover => new Color(1f, 1f, 1f, 1f),
                            RepeatButtonVisualState.Focused => new Color(1f, 0.92f, 0.65f, pulse),
                            RepeatButtonVisualState.Pressed => new Color(0.62f, 0.78f, 0.92f, 1f),
                            RepeatButtonVisualState.Disabled => new Color(0.65f, 0.70f, 0.76f, 0.48f),
                            _ => new Color(0.84f, 0.94f, 1f, 0.96f),
                        };
                        GUI.color = previous * fallbackTint;
                        GUI.DrawTextureWithTexCoords(
                            drawRect,
                            source,
                            BattleHudCanvas.SpriteUv(source, new Vector2(RepeatArtworkWidth, RepeatArtworkHeight)),
                            true);
                    }

                    DrawRepeatButtonLabel(drawRect, text, state, previous, pulse);
                }
                finally
                {
                    GUI.color = previous;
                }
            }

            GUI.Label(rect, new GUIContent(string.Empty, tooltip), GUIStyle.none);
        }

        private RepeatButtonVisualState ResolveRepeatButtonState(string controlId, Rect rect)
        {
            bool enabled = controlId != null && IsRenderFocusEnabled(controlId) && _inputEnabled;
            if (!enabled)
            {
                return RepeatButtonVisualState.Disabled;
            }

            if (!_navigationInput && IsControlPressed(controlId, rect))
            {
                return RepeatButtonVisualState.Pressed;
            }

            if (_navigationInput && string.Equals(controlId, _renderFocusedId, StringComparison.Ordinal))
            {
                return RepeatButtonVisualState.Focused;
            }

            if (!_navigationInput && rect.Contains(_pointer))
            {
                return RepeatButtonVisualState.Hover;
            }

            return RepeatButtonVisualState.Normal;
        }

        private bool IsControlPressed(string controlId, Rect rect)
        {
            if (!_presenter.CapturedPointerId.HasValue ||
                !string.Equals(_presenter.PressedControlId, controlId, StringComparison.Ordinal))
            {
                return false;
            }

            Vector2 point = _lastPointer.HasValue
                ? (_viewport.ToCanvas(_lastPointer.Value) - _pageOffset) / _pageScale
                : _pointer;
            if (rect.Contains(point))
            {
                return true;
            }

            if (!_touchPointer)
            {
                return false;
            }

            float padding = _interaction.HitPadding / Math.Max(0.001f, _viewport.Scale * _pageScale);
            return RectangleDistanceSquared(rect, point) <= padding * padding;
        }

        private void DrawRepeatButtonLabel(Rect drawRect, string text, RepeatButtonVisualState state, Color baseColor, float pulse)
        {
            GUIStyle style = RepeatButtonLabelStyle();
            Color outlineColor = state switch
            {
                RepeatButtonVisualState.Disabled => new Color(0.04f, 0.07f, 0.10f, 0.55f),
                RepeatButtonVisualState.Focused => new Color(0.14f, 0.08f, 0.02f, 0.96f * pulse),
                _ => new Color(0.02f, 0.05f, 0.10f, 0.95f),
            };
            Color textColor = state switch
            {
                RepeatButtonVisualState.Hover => new Color32(255, 252, 224, 255),
                RepeatButtonVisualState.Focused => new Color(1f, 0.988f, 0.80f, pulse),
                RepeatButtonVisualState.Pressed => new Color32(236, 224, 168, 255),
                RepeatButtonVisualState.Disabled => new Color32(198, 208, 218, 195),
                _ => new Color32(255, 255, 224, 255),
            };

            Vector2 offset = RepeatTextOutlineOffset();
            GUI.color = baseColor * outlineColor;
            for (int i = 0; i < RepeatTextOutlineDirections.Length; i++)
            {
                Vector2 direction = RepeatTextOutlineDirections[i];
                GUI.Label(
                    new Rect(
                        drawRect.x + direction.x * offset.x,
                        drawRect.y + direction.y * offset.y,
                        drawRect.width,
                        drawRect.height),
                    text,
                    style);
            }

            GUI.color = baseColor * textColor;
            GUI.Label(drawRect, text, style);
        }

        private GUIStyle RepeatButtonLabelStyle()
        {
            if (_repeatButtonLabelStyle != null)
            {
                return _repeatButtonLabelStyle;
            }

            var style = new GUIStyle(BattleGui.Label)
            {
                font = BattleGui.GameFont ?? BattleGui.Label.font,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                richText = false,
                wordWrap = false,
                padding = new RectOffset(),
                margin = new RectOffset(),
            };
            foreach (GUIStyleState state in new[]
            {
                style.normal,
                style.hover,
                style.active,
                style.focused,
                style.onNormal,
                style.onHover,
                style.onActive,
                style.onFocused,
            })
            {
                state.textColor = Color.white;
                state.background = null;
            }

            _repeatButtonLabelStyle = style;
            return _repeatButtonLabelStyle;
        }

        private static Vector2 RepeatTextOutlineOffset()
        {
            Matrix4x4 matrix = GUI.matrix;
            float scaleX = new Vector2(matrix.m00, matrix.m10).magnitude;
            float scaleY = new Vector2(matrix.m01, matrix.m11).magnitude;
            float offsetX = scaleX > 0.001f ? Mathf.Clamp(1.0f / scaleX, 0.6f, 1.0f) : 0.85f;
            float offsetY = scaleY > 0.001f ? Mathf.Clamp(1.0f / scaleY, 0.6f, 1.0f) : 0.85f;
            return new Vector2(offsetX, offsetY);
        }

        private Texture2D GetRepeatButtonTexture(Texture2D source, RepeatButtonVisualState state)
        {
            if (source == null || !source.isReadable ||
                source.width < RepeatArtworkWidth || source.height < RepeatArtworkHeight)
            {
                return null;
            }

            if (!ReferenceEquals(_repeatButtonSourceTexture, source))
            {
                ReleaseRepeatButtonTextures();
                _repeatButtonSourceTexture = source;
            }

            int index = (int)state;
            Texture2D cached = _repeatButtonTextures[index];
            if (cached != null)
            {
                return cached;
            }

            Texture2D built = BuildRepeatButtonTexture(source, state);
            _repeatButtonTextures[index] = built;
            return built;
        }

        private static Texture2D BuildRepeatButtonTexture(Texture2D source, RepeatButtonVisualState state)
        {
            Color32[] sourcePixels = source.GetPixels32();
            int sourceWidth = source.width;
            var pixels = new Color32[RepeatArtworkWidth * RepeatArtworkHeight];

            for (int y = 0; y < RepeatArtworkHeight; y++)
            {
                // TgaDecoder uploads bottom-up rows, so y = RepeatArtworkHeight - 1 is the top edge.
                float vFromTop = 1f - y / (float)(RepeatArtworkHeight - 1);
                float gloss = 1.16f - 0.28f * vFromTop;
                int sourceRow = y * sourceWidth;
                int targetRow = y * RepeatArtworkWidth;

                for (int x = 0; x < RepeatArtworkWidth; x++)
                {
                    Color32 px = sourcePixels[sourceRow + x];
                    if (px.a == 0)
                    {
                        pixels[targetRow + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    byte maxChannel = Math.Max(px.r, Math.Max(px.g, px.b));
                    float lum = (0.299f * px.r + 0.587f * px.g + 0.114f * px.b) / 255f;

                    if (px.a >= 240 && maxChannel < 40)
                    {
                        pixels[targetRow + x] = state == RepeatButtonVisualState.Disabled
                            ? new Color32(12, 20, 26, 150)
                            : px;
                        continue;
                    }

                    if (px.a >= 240)
                    {
                        pixels[targetRow + x] = state switch
                        {
                            RepeatButtonVisualState.Hover => new Color32(
                                ClampByte(px.r * 0.60f + 115f),
                                255,
                                255,
                                255),
                            RepeatButtonVisualState.Focused => new Color32(
                                ClampByte(px.r * 0.65f + 95f),
                                255,
                                255,
                                255),
                            RepeatButtonVisualState.Pressed => new Color32(
                                ClampByte(px.r * 0.50f),
                                ClampByte(px.g * 0.72f),
                                ClampByte(px.b * 0.86f),
                                255),
                            RepeatButtonVisualState.Disabled => new Color32(
                                ClampByte(lum * 165f),
                                ClampByte(lum * 185f),
                                ClampByte(lum * 195f),
                                145),
                            _ => new Color32(
                                ClampByte(px.r * 0.60f + 90f),
                                ClampByte(px.g * 0.94f + 35f),
                                255,
                                255),
                        };
                        continue;
                    }

                    float shade = Mathf.Clamp((lum / 0.24f) * 0.72f + 0.28f, 0.38f, 1.25f) * gloss;
                    pixels[targetRow + x] = state switch
                    {
                        RepeatButtonVisualState.Hover => new Color32(
                            ClampByte(46f * shade + 18f),
                            ClampByte(148f * shade + 24f),
                            ClampByte(228f * shade + 22f),
                            Math.Max(px.a, (byte)236)),
                        RepeatButtonVisualState.Focused => new Color32(
                            ClampByte(222f * shade + 18f),
                            ClampByte(154f * shade + 12f),
                            ClampByte(44f * shade),
                            Math.Max(px.a, (byte)236)),
                        RepeatButtonVisualState.Pressed => new Color32(
                            ClampByte(14f * shade),
                            ClampByte(68f * shade),
                            ClampByte(132f * shade),
                            Math.Max(px.a, (byte)240)),
                        RepeatButtonVisualState.Disabled => new Color32(
                            ClampByte(54f * shade),
                            ClampByte(76f * shade),
                            ClampByte(92f * shade),
                            128),
                        _ => new Color32(
                            ClampByte(46f * shade + 18f),
                            ClampByte(148f * shade + 24f),
                            ClampByte(228f * shade + 22f),
                            Math.Max(px.a, (byte)224)),
                    };
                }
            }

            var texture = new Texture2D(RepeatArtworkWidth, RepeatArtworkHeight, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static byte ClampByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value), 0, 255);

        private void ReleaseRepeatButtonTextures()
        {
            for (int i = 0; i < _repeatButtonTextures.Length; i++)
            {
                Texture2D texture = _repeatButtonTextures[i];
                if (texture != null)
                {
                    if (Application.isPlaying)
                    {
                        UnityEngine.Object.Destroy(texture);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(texture);
                    }

                    _repeatButtonTextures[i] = null;
                }
            }

            _repeatButtonSourceTexture = null;
            LastRepeatButtonTexture = null;
            _repeatButtonLabelStyle = null;
        }

        public static bool ElementWheelVisible(BattleSession combat, BattleHudPresenter presenter) => combat?.Definitions?.Variant == "PAL3A" && combat.NangongAbilitiesEnabled &&
            combat.Status == BattleSessionStatus.Running && presenter.Page == BattleHudPage.Commands && presenter.Controller != null &&
            combat.TryGetHudActor(presenter.Controller, out BattleHudActorInfo actor) && actor.NativeIndex == 0;

        private void DrawWheelControls()
        {
            if (!ElementWheelVisible(_battle, _presenter))
                return;
            for (int core = 0; core < 5; core++)
            {
                int skill = core switch
                {
                    2 => 267,
                    3 => 266,
                    _ => 264 + core
                };
                BattleSpiritRect native = BattlePreview.SpiritWheelTarget(core);
                Vector2 position = _viewport.ToCanvas(_viewport.NativeToViewport(new Vector2(native.Left, native.Top)));
                Rect rect = new(position.x, position.y, native.Right - native.Left, native.Bottom - native.Top);
                string id = "wheel:" + skill;
                int ui = core switch
                {
                    2 => 3,
                    3 => 2,
                    _ => core
                };
                int tier = _battle.Pal3AState.SpiritWheel.Charges[core] / 3;
                string image = (tier < 3 ? "unwt" : "wt") + (4 - ui) + (tier < 3 ? tier : 0);
                RegisterControl(id, rect, SpriteTexture("control/" + image));
                GUI.Label(rect, new GUIContent("", _battle.Definitions.Skills.TryGetValue(skill, out BattleAbilityDefinition ability) ? ability.Name + " · " + (rect.Contains(_pointer) ? _presenter.WheelReason(skill) ?? "五灵轮" : "五灵轮") : "五灵轮"));
            }
            Vector2 center = _viewport.ToCanvas(_viewport.NativeToViewport(new Vector2(739, 28)));
            Rect beast = new(center.x, center.y, 45, 37);
            if (_presenter.Reason(BattleAction.Transform) == null)
            {
                SpriteButton("control/bs", beast, tooltip: "炎兽变身", disabledImage: false);
            }
            else
                RegisterControl("transform", beast, SpriteTexture("control/unbs"));
        }

        private void DrawAbilities()
        {
            bool item = _presenter.Page == BattleHudPage.Items;
            bool magic = _presenter.Page == BattleHudPage.Magic;
            Rect panel = BattleHudText.AbilityPanelBounds(_presenter.Page, _layout.IsPal3A);
            Sprite(item ? "control/ItemList/ItemPanel" : magic ? "control/MagicList/MagicPanel" : "control/SkillList/SkillPanel", panel);
            string[] tabSprites = item ? ItemTabSprites : magic ? MagicTabSprites : Array.Empty<string>();
            string[] tabLabels = item ? ItemTabLabels : MagicTabLabels;
            for (int index = 0; index < tabSprites.Length; index++)
                SpriteButton(tabSprites[index], new Rect(panel.x + 40 + index * 32, panel.y + 27, 32, 32),
                    tooltip: tabLabels[index], selected: _presenter.Category == index);
            IReadOnlyList<BattleHudAbility> abilities = _presenter.Abilities();
            Rect list = BattleHudText.ListBounds(_presenter.Page, _layout.IsPal3A);
            list.position += panel.position;
            const float rowHeight = 19;
            // Keep complete rows inside the artwork, clear of its description strip.
            list.y += 1;
            list.height = Mathf.Floor((list.height - 2) / rowHeight) * rowHeight;
            float height = list.height;
            string focus = _renderFocusedId;
            int focusedIndex = FindAbilityIndex(abilities, focus);
            if (_scrollFocus != focus && focusedIndex >= 0)
            {
                float rowTop = focusedIndex * rowHeight;
                float minScroll = Math.Max(0, rowTop + rowHeight - list.height);
                _listScroll.y = Math.Clamp(_listScroll.y, Math.Min(minScroll, rowTop), rowTop);
                _scrollFocus = focus;
            }
            float contentHeight = Math.Max(height, abilities.Count * rowHeight);
            float maximumScroll = contentHeight - height;
            _listScroll.y = Math.Clamp(_listScroll.y, 0, maximumScroll);
            RegisterTouchList(list, contentHeight);
            _listScroll = GUI.BeginScrollView(list, _listScroll, new Rect(0, 0, list.width - 15, contentHeight),
                false, false, GUIStyle.none, GUIStyle.none);
            BattleHudAbility hovered = null;
            BattleHudAbility focused = focusedIndex >= 0 ? abilities[focusedIndex] : null;
            bool repaint = Event.current.type == EventType.Repaint;
            try
            {
                if (repaint)
                {
                    GUIStyle availableStyle = BattleHudCanvas.LabelStyle(13, new Color(5 / 255f, 5 / 255f, 0));
                    GUIStyle deniedStyle = BattleHudCanvas.LabelStyle(13, new Color(.35f, .37f, .35f));
                    int firstVisible = Math.Max(0, Mathf.FloorToInt(_listScroll.y / rowHeight));
                    int lastVisibleExclusive = Math.Min(abilities.Count, Mathf.CeilToInt((_listScroll.y + list.height) / rowHeight));
                    int drawnRows = 0;
                    bool pointerInList = !_navigationInput && list.Contains(_pointer);
                    Vector2 localPointer = pointerInList ? _pointer - list.position + _listScroll : default;
                    float rowWidth = list.width - 16;
                    float nameWidth = magic ? 96 : Math.Min(150, rowWidth - 43);
                    for (int index = firstVisible; index < lastVisibleExclusive; index++)
                    {
                        BattleHudAbility row = abilities[index];
                        Rect rect = new(0, index * rowHeight, rowWidth, rowHeight);
                        Rect hit = new(list.x + rect.x, list.y + rect.y - _listScroll.y, rect.width, rect.height);
                        if (hit.yMax <= list.y || hit.y >= list.yMax)
                            continue;
                        drawnRows++;
                        float low = Math.Max(hit.y, list.y);
                        float high = Math.Min(hit.yMax, list.yMax);
                        RegisterControl(row.ControlId, new Rect(hit.x, low, hit.width, high - low));
                        bool hover = pointerInList && rect.Contains(localPointer);
                        if (hover || focus == row.ControlId)
                        {
                            BattleGui.Fill(rect, new Color(1, .8f, .3f, .22f));
                            if (hover)
                                hovered = row;
                        }
                        GUIStyle style = row.Denied == null ? availableStyle : deniedStyle;
                        GUI.Label(new Rect(rect.x, rect.y, nameWidth, rect.height), row.Definition.Name, style);
                        if (magic)
                        {
                            int cost = SumCost(row.Definition.Costs, 2);
                            GUI.Label(new Rect(rect.x + 96, rect.y, 37, rect.height), cost.ToString(), style);
                            GUI.Label(new Rect(rect.x + 133, rect.y, 50, rect.height), $"{row.Level}/{row.Uses:00}", style);
                        }
                        else if (item)
                        {
                            GUI.Label(new Rect(rect.x + nameWidth, rect.y, rect.width - nameWidth, rect.height), row.Count.ToString(), style);
                        }
                        else
                        {
                            int cost = SumCost(row.Definition.Costs, 1);
                            GUI.Label(new Rect(rect.x + nameWidth, rect.y, rect.width - nameWidth, rect.height), cost.ToString(), style);
                        }
                        if (row.Denied != null)
                        {
                            string rowTooltip = BattleHudDenialText.ForAbility(_battle, _presenter, row, detailed: true);
                            GUI.Label(rect, new GUIContent("", rowTooltip), GUIStyle.none);
                            // Match the clipped, scaled geometry used by row hover.
                            if (hover)
                                GUI.tooltip = rowTooltip;
                        }
                    }
                    LastDrawnAbilityRowCount = drawnRows;
                }
            }
            finally
            {
                GUI.EndScrollView();
            }
            if (maximumScroll > 0)
            {
                PrepareNativeScrollbar();
                DrawNativeScrollbar(new Rect(list.xMax - 13, list.y, 13, list.height), maximumScroll);
            }
            if (repaint)
            {
                BattleHudAbility described = hovered ?? focused;
                string description = abilities.Count == 0 ? "此分类没有可用条目" : described != null ? Description(described) : "";
                string tooltip = described != null ? BattleHudDenialText.ForAbility(_battle, _presenter, described, detailed: true) ?? description : description;
                DrawDescription(description, tooltip, panel, item);
            }
        }

        private static int FindAbilityIndex(IReadOnlyList<BattleHudAbility> abilities, string focusId)
        {
            if (focusId == null)
                return -1;
            for (int i = 0; i < abilities.Count; i++)
                if (string.Equals(abilities[i].ControlId, focusId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private static int SumCost(IReadOnlyList<BattleCost> costs, int resource)
        {
            int total = 0;
            for (int i = 0; i < costs.Count; i++)
                if (costs[i].Resource == resource)
                    total += costs[i].Value;
            return total;
        }

        private string _descriptionText;
        private string _descriptionTooltip;
        private Rect _descriptionRect;

        private void DrawDescription(string text, string tooltip, Rect panel, bool item)
        {
            Rect area = BattleHudText.DescriptionBounds(_presenter.Page, _layout.IsPal3A);
            area.position += panel.position;
            const int size = BattleHudText.DescriptionFontSize;
            GUIStyle style = BattleHudCanvas.LabelStyle(size,
                item ? new Color(5 / 255f, 5 / 255f, 0) : new Color(0, 0, 0, 0x90 / 255f), tight: true);
            _descriptionText = text;
            _descriptionTooltip = tooltip;
            _descriptionRect = new Rect(_pageOffset + area.position * _pageScale, area.size * _pageScale);
            GUI.BeginGroup(area);
            try
            {
                foreach (BattleHudTextGlyph glyph in BattleHudText.Layout(text, area.width, area.height, size))
                    GUI.Label(new Rect(glyph.Column * size / 2f, glyph.Row * size, size, size), glyph.Text, style);
            }
            finally
            {
                GUI.EndGroup();
            }
            GUI.Label(area, new GUIContent("", tooltip), GUIStyle.none);
        }

        private string Description(BattleHudAbility row)
        {
            BattleAbilityDefinition ability = row.Definition;
            string text = ability.IsItem ? _data.Database.GameItemInfos.TryGetValue(ability.Id, out var item) ? item.Description : "" :
                _data.Database.SkillInfos.TryGetValue(ability.Id, out var skill) ? skill.Description : "";
            string denied = BattleHudDenialText.ForAbility(_battle, _presenter, row);
            return denied ?? BattleHudText.Description(text);
        }

    }
}
