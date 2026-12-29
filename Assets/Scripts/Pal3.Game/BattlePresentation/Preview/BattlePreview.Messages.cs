// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        private Dictionary<string, string> _battleMessageLanguage;
        private BattleSession _messageOwner;
        private IReadOnlyList<BattleStageMessageSnapshot> _messageReferences;
        private bool _messageTrail;
        private GUIStyle _battleMessageStyle;
        private GUIStyle _battleResultMessageStyle;
        private readonly BattleStageMessageProjection _messageProjection = new();

        public BattleStageMessageSnapshot ActiveResultMessage => _messageProjection.ResultMessage;

        public void ApplyMessages(BattleSession combat)
        {
            // Update and repaint can observe the same immutable session snapshot.
            var references = combat.StageMessageReferences;
            bool trail = Trail.Enabled;
            if (_messageOwner != combat)
            {
                Array.Clear(_banners, 0, _banners.Length);
                _messageOwner = combat;
                _messageProjection.Clear();
            }
            else if (ReferenceEquals(_messageReferences, references) && _messageTrail == trail)
                return;

            _messageProjection.Synchronize(references, trail);
            _messageReferences = references;
            _messageTrail = trail;
        }

        private void DisposeMessages()
        {
            _messageProjection.Clear();
            Array.Clear(_banners, 0, _banners.Length);
            _messageOwner = null;
            _messageReferences = null;
        }

        public string BattleMessageText(BattleStageMessageSnapshot message)
        {
            if (message.LanguageKey == null)
                return message.Text ?? string.Empty;
            if (_battleMessageLanguage == null)
            {
                _battleMessageLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string source = Encoding.GetEncoding(_data.Resources.Codepage).GetString(_data.Bytes("basedata.cpk\\datascript\\lang.txt"));
                foreach (string line in source.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.IndexOf('$');
                    if (separator < 0 || line.TrimStart().StartsWith(";", StringComparison.Ordinal))
                        continue;
                    int end = line.IndexOf('&', separator + 1);
                    if (end < 0)
                        continue;
                    _battleMessageLanguage[line[..separator].Trim()] = line[(separator + 1)..end].Trim();
                }
            }
            return _battleMessageLanguage.TryGetValue(message.LanguageKey, out string text) ? text :
                throw new InvalidOperationException("Missing original battle message: " + message.LanguageKey);
        }

        public static Rect BattleMessageBounds(bool pal3A, float canvasWidth)
        {
            // PAL3 ships a fixed x=300. PAL3A centers this same 161x57 control
            // using integer ClientWidth arithmetic. Keep the PAL3 composition
            // in the centered original canvas when extra viewport width exists.
            float x = pal3A ? ((int)canvasWidth - 161) / 2 : 300 + (canvasWidth - 800) / 2;
            return new Rect(x, 30, 161, 57);
        }

        public static Rect BattleResultMessageBounds(Vector2 canvasSize)
        {
            // Original m_pResultGetItem uses 359x91 centered in the battle viewport,
            // distinct from the 161x57 top trick-name banner.
            const float width = 359f;
            const float height = 91f;
            return new Rect((canvasSize.x - width) / 2f, (canvasSize.y - height) / 2f, width, height);
        }

        public void DrawBattleMessages(BattleSession combat, Rect viewport, Vector4 safeInsets = default)
        {
            if (combat == null || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running ||
                Event.current.type != EventType.Repaint || viewport.width < 1 || viewport.height < 1)
                return;
            var context = new BattleHudViewport(viewport, safeInsets);
            ApplyMessages(combat);
            var messages = _messageProjection.Messages;
            if (messages.Count == 0 && _messageProjection.ResultMessage == null)
                return;

            using (new BattleHudCanvas(context.SafeRect, 1))
            {
                if (messages.Count > 0)
                {
                    Rect bounds = BattleMessageBounds(BattleData.Variant == "PAL3A", context.CanvasSize.x);
                    Rect title = BattleHudCanvas.ScaleRect(bounds, context.Scale);
                    float inset = 8 * context.Scale;
                    var textBounds = new Rect(title.x + inset, title.y, title.width - 2 * inset, title.height);
                    _battleMessageStyle ??= new GUIStyle
                    {
                        font = BattleGui.GameFont,
                        alignment = TextAnchor.MiddleCenter,
                        clipping = TextClipping.Clip,
                        normal = { textColor = Color.white }
                    };
                    _battleMessageStyle.fontSize = Mathf.Max(1, Mathf.RoundToInt(20 * context.Scale));
                    GUI.color = Color.white;
                    for (int i = 0; i < messages.Count; i++)
                    {
                        BattleStageMessageSnapshot message = messages[i];
                        Texture2D texture = View.GetTexture(message.Side == BattleSide.Ally
                            ? "basedata.cpk\\ui\\combat\\TricknameBack.tga"
                            : "basedata.cpk\\ui\\combat\\TricknameBack2.tga");
                        GUI.DrawTextureWithTexCoords(title, texture, BattleHudCanvas.SpriteUv(texture, bounds.size), true);
                        GUI.Label(textBounds, BattleMessageText(message), _battleMessageStyle);
                    }
                }

                if (_messageProjection.ResultMessage is { } resultMessage)
                    DrawResultMessage(resultMessage, context);
            }
        }

        private void DrawResultMessage(BattleStageMessageSnapshot message, BattleHudViewport context)
        {
            Rect bounds = BattleResultMessageBounds(context.CanvasSize);
            Rect panel = BattleHudCanvas.ScaleRect(bounds, context.Scale);
            float horizontalInset = 24f * context.Scale;
            float verticalInset = 12f * context.Scale;
            var textBounds = new Rect(
                panel.x + horizontalInset,
                panel.y + verticalInset,
                Math.Max(1f, panel.width - 2f * horizontalInset),
                Math.Max(1f, panel.height - 2f * verticalInset));

            string text = BattleMessageText(message);
            _battleResultMessageStyle ??= new GUIStyle
            {
                font = BattleGui.GameFont,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                clipping = TextClipping.Clip,
                normal = { textColor = Color.white }
            };
            bool multiLine = text.IndexOf('\n') >= 0;
            int preferredSize = Mathf.Max(1, Mathf.RoundToInt((multiLine ? 16f : 18f) * context.Scale));
            _battleResultMessageStyle.fontSize = FitMessageFontSize(_battleResultMessageStyle, text, textBounds.size, preferredSize);

            GUI.color = Color.white;
            Texture2D texture = ResultTexture("panel/getitem");
            GUI.DrawTextureWithTexCoords(panel, texture, BattleHudCanvas.SpriteUv(texture, bounds.size), true);
            GUI.Label(textBounds, text, _battleResultMessageStyle);
        }

        internal static int FitMessageFontSize(GUIStyle style, string text, Vector2 availableSize, int preferredFontSize)
        {
            int fontSize = Mathf.Max(1, preferredFontSize);
            if (style == null || string.IsNullOrEmpty(text) || availableSize.x <= 0f || availableSize.y <= 0f)
                return fontSize;

            var content = new GUIContent(text);
            style.fontSize = fontSize;
            Vector2 measured = style.CalcSize(content);
            if (measured.x <= 0f || measured.y <= 0f)
                return fontSize;

            if (measured.x > availableSize.x || measured.y > availableSize.y)
            {
                float ratio = Math.Min(availableSize.x / measured.x, availableSize.y / measured.y);
                fontSize = Mathf.Max(1, Mathf.FloorToInt(fontSize * ratio));
                style.fontSize = fontSize;
                measured = style.CalcSize(content);
                while (fontSize > 1 && (measured.x > availableSize.x || measured.y > availableSize.y))
                {
                    fontSize--;
                    style.fontSize = fontSize;
                    measured = style.CalcSize(content);
                }
            }

            return fontSize;
        }
    }
}
