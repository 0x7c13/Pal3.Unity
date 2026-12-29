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
        private static readonly (string Sprite, string Label, Vector2 Offset)[] AiButtons =
        {
            ("control/AI/attack", "普攻", new Vector2(7, 48)),
            ("control/AI/magic", "仙术", new Vector2(78, 73)),
            ("control/AI/skill", "特技", new Vector2(7, 73)),
            ("control/AI/item", "物品", new Vector2(78, 48)),
            ("control/AI/affirmative", "全力／万全", new Vector2(7, 98)),
            ("control/AI/ai", "AI自动", new Vector2(78, 98))
        };

        private static readonly string[] StrategyOn = System.Array.ConvertAll(AiButtons, b => "◆  " + b.Label);
        private static readonly string[] StrategyOff = System.Array.ConvertAll(AiButtons, b => "◇  " + b.Label);

        private static readonly BattleSlot[] FormationSlots = (BattleSlot[])Enum.GetValues(typeof(BattleSlot));
        private static readonly string[] FormationSlotIds = Array.ConvertAll(FormationSlots, slot => "slot:" + (int)slot);
        private static readonly Rect FormationPanelBounds = new(19, 192, 320, 290);

        private void DrawFormation(IReadOnlyList<BattleActorSnapshot> actors)
        {
            Vector2 origin = new(19, 232);
            Sprite("control/Lineup/back", new Rect(origin.x, origin.y, 230, 250));
            GUI.Label(new Rect(FormationPanelBounds.position, new Vector2(FormationPanelBounds.width, 36)),
                _battle.HasFormationChanges
                    ? "阵法 · 拖动头像换位\n确认消耗本回合，点外部撤销"
                    : "阵法 · 拖动头像换位\n点击面板外取消，不消耗回合", Small);
            for (int i = 0; i < FormationSlots.Length; i++)
            {
                Vector2 point = origin + BattleHudLayout.FormationPosition(FormationSlots[i]);
                Rect drop = new(point.x, point.y, 40, 38);
                RegisterControl(FormationSlotIds[i], drop);
            }
            if (FormationDragActive && FormationDropControl() is { } destination)
            {
                BattleSlot slot = (BattleSlot)int.Parse(destination.AsSpan(5));
                BattleGui.Fill(new Rect(origin + BattleHudLayout.FormationPosition(slot), new Vector2(40, 38)), new Color(1, 1, 0, .2f));
            }
            for (int i = 0; i < actors.Count; i++)
            {
                BattleActorSnapshot actor = actors[i];
                if (actor.Side != BattleSide.Ally)
                    continue;
                Vector2 point = origin + BattleHudLayout.FormationPosition(actor.Slot);
                Rect rect = new(point.x, point.y, 40, 38);
                string controlId = ActorControl("actor:", actor.Id);
                RegisterControl(controlId, rect);
                int identity = BattleData.PlayerIdentity(actor.ActorId);
                bool enabled = _battle.CanSwapFormation(actor.Id, actor.Slot) == null;
                if (FormationDragActive && actor.Id == _formationDragActor)
                    continue;
                if (identity is >= 0 and < 5)
                {
                    Color saved = GUI.color;
                    if (_navigationInput && _renderFocusedId == controlId)
                        GUI.color *= new Color(1, 1, 1, .65f + .35f * Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f));
                    Sprite(_layout.FormationFace(identity, !enabled), rect);
                    GUI.color = saved;
                }
                else
                    GUI.Label(rect, ActorName(actor), Small);
            }
            if (_navigationInput && _presenter.FormationActor != null && _renderFocusedId?.StartsWith("slot:", StringComparison.Ordinal) == true &&
                FindActor(actors, _presenter.FormationActor) is { } selected)
            {
                int identity = BattleData.PlayerIdentity(selected.ActorId);
                BattleSlot slot = (BattleSlot)int.Parse(_renderFocusedId.AsSpan(5));
                Color saved = GUI.color;
                GUI.color *= new Color(1, 1, 1, .65f);
                if (identity is >= 0 and < 5)
                    Sprite(_layout.FormationFace(identity, false), new Rect(origin + BattleHudLayout.FormationPosition(slot), new Vector2(40, 38)));
                GUI.color = saved;
            }
            TextButton(new Rect(80, 460, 100, 20), "确认阵型", controlId: "end");
            if (FormationDragActive)
            {
                BattleActorSnapshot moving = FindActor(actors, _formationDragActor);
                if (moving == null)
                    return;
                int identity = BattleData.PlayerIdentity(moving.ActorId);
                Rect dragged = new((_formationDragPosition - _pageOffset) / _pageScale, _formationDragSize / _pageScale);
                Vector2 center = dragged.center;
                dragged.size *= 1.4f;
                dragged.center = center;
                if (identity is >= 0 and < 5)
                {
                    Texture2D texture = SpriteTexture(_layout.FormationFace(identity, false));
                    if (texture != null)
                        GUI.DrawTextureWithTexCoords(dragged, texture, BattleHudCanvas.SpriteUv(texture, new Vector2(40, 38)), true);
                }
            }
        }

        // PAL3A omits 72 pixels of top padding. Only the drawn panel may
        // mask taps on the battlefield behind it.
        private Rect ProtectionPanelBounds => _layout.IsPal3A ? new Rect(10, 343, 230, 128) : new Rect(10, 271, 230, 200);

        private void DrawProtection(IReadOnlyList<BattleActorSnapshot> actors)
        {
            Rect panel = ProtectionPanelBounds;
            Sprite("control/Protect/back", panel);
            // Both windows use the original fixed portrait slots. PAL3A
            // places its two companions in the lower two rows (0x5ec1bc).
            int rows = _layout.IsPal3A ? 2 : 3;
            for (int identity = 1; identity <= rows; identity++)
            {
                BattleActorSnapshot companion = null;
                for (int i = 0; i < actors.Count; i++)
                {
                    if (actors[i].Side == BattleSide.Ally && actors[i].NativeIndex == identity)
                    {
                        companion = actors[i];
                        break;
                    }
                }

                int fromBottom = (rows - identity) switch
                {
                    2 => 143,
                    1 => 106,
                    _ => 68
                };
                float y = panel.yMax - fromBottom;
                Rect track = new(panel.x + 27, y, 184, 38);
                Sprite("control/Protect/ProgressBar", track);
                Rect fill = BattleHudCanvas.ProtectionLoveFill(track, companion?.Love ?? 0);
                if (fill.width > 0)
                    Sprite("control/Protect/Progress", fill);
                Sprite("control/Protect/Ball", new Rect(fill.xMax - 5, fill.y - 1, 10, 9));

                string face = _layout.ProtectionFace(identity);
                Rect portrait = new(panel.x + 37, y, 32, 32);
                if (companion == null)
                    Sprite(DisabledButtonSprite(face), portrait);
                else
                {
                    string controlId = ActorControl("protect:", companion.Id);
                    SpriteButton(face, portrait, selected: _presenter.ProtectionSelection == companion.Id, controlId: controlId);
                    if (Event.current.type == EventType.Repaint && controlId == _renderFocusedId)
                        _paintedProtectionFocus = (companion.Id, _battle.LastDeathTick(companion.Id));
                }
            }
            SpriteButton("control/Protect/ok", new Rect(panel.x + 68, panel.yMax - 30, 92, 26));
        }

        private static readonly Rect AiPanelBounds = new(24, 316, 158, 158);

        private void DrawAi(IReadOnlyList<BattleActorSnapshot> actors)
        {
            string actorId = _presenter.AllowToolAiEditing ? _presenter.AiActor : _presenter.Controller;
            BattleActorSnapshot selected = FindActor(actors, actorId) ?? actors[0];
            Sprite("control/AI/back", AiPanelBounds);
            int identity = BattleData.PlayerIdentity(selected.ActorId);
            if (identity is >= 0 and < 5)
                Sprite(_layout.AiName(identity), new Rect(81, 347, 38, 16));
            else
                GUI.Label(new Rect(35, 343, 130, 20), ActorName(selected), Small);
            int flags = _presenter.AiFlags(selected.Id);
            for (int bit = 0; bit < AiButtons.Length; bit++)
            {
                var button = AiButtons[bit];
                Vector2 at = new Vector2(24, 316) + button.Offset;
                SpriteButton(button.Sprite, new Rect(at.x, at.y, 73, 25), selected: bit == 4 ? (flags & 16) == 0 : (flags & 1 << bit) != 0,
                    tooltip: button.Label, disabledImage: false);
            }
            SpriteButton("control/AI/ok", new Rect(59, 443, 92, 26));

        }
    }
}
