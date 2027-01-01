// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;
    using Game.GameSystems.Battle;
    using Game.UI.Party;
    using Game.UI.Toolkit;
    using UnityEngine;
    using static Game.UI.Field.FieldHud;

    public sealed partial class BattlePreview
    {
        // Linger in the HUD only. The combat clock, message references and skill
        // animation continue on their original schedule.
        private readonly (BattleStageMessageSnapshot Message, double Start, double? End)[] _banners =
            new (BattleStageMessageSnapshot, double, double?)[2];

        internal float ShowMessages(BattleSheet sheet, BattleSession combat, Vector2 canvas, Rect menu, float top)
        {
            ApplyMessages(combat);
            var messages = _messageProjection.Messages;
            double now = BattleGui.TimeSeconds;
            // Anchor the short-lived ribbons to the safe area, independent of the timeline and menus.
            float bannerTop = 16;
            for (int side = 0; side < _banners.Length; side++)
            {
                ref var banner = ref _banners[side];
                BattleStageMessageSnapshot current = null;
                for (int i = 0; i < messages.Count; i++)
                    if ((int)messages[i].Side == side)
                        current = messages[i];

                if (current != null)
                {
                    if (banner.Message?.ReferenceId != current.ReferenceId)
                        banner = (current, now, null);
                }
                else if (banner.Message != null)
                {
                    banner.End ??= now + .5;
                    if (_messageTrail || banner.Message.AllowTrail || banner.Message.LanguageKey != null || now >= banner.End.Value)
                        banner = default;
                }
                if (banner.Message == null)
                    continue;

                var message = banner.Message;
                string text = BattleMessageText(message);
                float age = (float)(now - banner.Start);
                float enter = MenuMotion.EaseOut(age / .18f);
                float fade = banner.End.HasValue ? Mathf.SmoothStep(0, 1, (float)(banner.End.Value - now) / .16f) : 1;
                float scale = message.LanguageKey == null ? .8f : 1;
                float width = Mathf.Clamp(118 + text.Length * 33, 246, canvas.x * .78f) * scale;
                float y = bannerTop + ((1 - enter) * 7 - (1 - fade) * 5) * scale;
                Rect box = new((canvas.x - width) / 2, y, width, 42 * scale);
                Color tint = message.Side == BattleSide.Ally ? Gold : new Color32(255, 169, 149, 255);
                sheet.BeginZoom(box, box.center, .84f + .16f * enter, enter * fade);
                sheet.Ribbon(box, tint, scale);
                sheet.Stars(new Rect(box.x, box.y - 12 * scale, box.width, 66 * scale), tint, age * 1.6f, burst: true);
                sheet.Text(box, text, Mathf.Min(22 * scale, box.width * .58f / Mathf.Max(1, text.Length)), tint);
                sheet.EndLayer();
                bannerTop += 52 * scale;
            }
            if (_messageProjection.ResultMessage is { } result)
            {
                Rect box = new(canvas.x * .5f - 213, Mathf.Max(canvas.y * .5f - 40, top), 426, 80);
                AvoidMenu(ref box, menu, canvas.x);
                sheet.Backdrop(box, .12f, edge: Gold);
                sheet.Text(box, BattleMessageText(result), 18, Gold, wrap: true);
                top = box.yMax + 10;
            }
            return top;
        }

        internal static void AvoidMenu(ref Rect box, Rect menu, float canvasWidth)
        {
            if (!box.Overlaps(menu))
                return;
            box.x = menu.xMax + 16;
            box.width = Mathf.Min(box.width, canvasWidth - box.x - 12);
        }

        internal ResultCardData[] ResultCards(BattleResultPresentation presentation)
        {
            PrepareResultCards(presentation);
            return _resultCards;
        }
    }

    public sealed partial class BattleHudView
    {
        private void ShowGameOver(Texture art, bool completed, float opacity)
        {
            Rect viewport = _viewport.Viewport;
            Rect field = new(_viewport.ToCanvas(viewport.position), viewport.size / _viewport.Scale);
            _sheet.Fill(field, new Color(0, 0, 0, .55f * opacity));
            if (art != null)
                _sheet.Art(BattleGameOverlay.GameOverRect(field), art, new Color(1, 1, 1, opacity), BattleGameOverlay.GameOverUv);
            if (completed)
                Notice(T("游戏结束   ·   返回标题", "遊戲結束   ·   返回標題"), _viewport.CanvasSize.y - 62);
        }

        private void ShowResults(BattleResultPresentation result, float frameOffset)
        {
            Vector2 canvas = _viewport.CanvasSize;
            float center = canvas.y / 2;
            Rect viewport = _viewport.Viewport;
            Rect field = new(_viewport.ToCanvas(viewport.position), viewport.size / _viewport.Scale);
            BattleResultStep step = result.HasExecuted ? result.Current : null;
            float age = result.Elapsed + frameOffset;
            Color tint = step?.Kind switch
            {
                BattleResultStepKind.LoseBanner => Danger,
                BattleResultStepKind.SkillLearned => Jade,
                BattleResultStepKind.SkillImproved => ManaColor,
                BattleResultStepKind.Item => Sky,
                BattleResultStepKind.Money => new Color32(255, 181, 98, 255),
                _ => Gold
            };
            if (result.StatisticsVisible)
            {
                var cards = _preview.ResultCards(result);
                float seconds = (float)result.StatisticsSeconds + frameOffset;
                Rect heading = new(canvas.x / 2 - 240, center - 264, 480, 58);
                _sheet.Ribbon(heading, Gold);
                _sheet.Text(heading, _battle.Result.Escaped ? T("脱 离 战 斗", "脫 離 戰 鬥") : T("战 斗 胜 利", "戰 鬥 勝 利"), 32, Gold);
                for (int i = 0; i < cards.Length; i++)
                {
                    Rect card = PartyCard(i, cards.Length);
                    float enter = (seconds - i * .065f) / .42f;
                    card.y = center - 192 + (1 - MenuMotion.Settle(enter)) * 30;
                    card.height = 352;
                    ShowResultCard(cards, i, card, result, enter, tint, age, seconds);
                }
            }
            // Closing the cards does not end the skippable wait after an escape.
            if (step?.CanSkip == true && (result.StatisticsVisible || step.Kind == BattleResultStepKind.Wait))
            {
                Rect more = new(canvas.x / 2 - 80, center + 246, 160, 32);
                _sheet.Ribbon(more, Accent);
                _sheet.Text(more, T("继续", "繼續"), 16, Paper);
            }
            if (step?.Kind is BattleResultStepKind.WinBanner or BattleResultStepKind.LoseBanner)
            {
                float enter = MenuMotion.Settle(age / .4f);
                float leave = Mathf.SmoothStep(0, 1, (step.Duration - age) / .24f);
                Rect title = new(canvas.x / 2 - 320, center - 44, 640, 88);
                _sheet.BeginZoom(title, title.center, .72f + .28f * enter, MenuMotion.EaseOut(age / .22f) * leave);
                _sheet.Ribbon(title, tint);
                _sheet.Lotus(Circle(title.center, 152), 1848, 222, 192, 192, tint * new Color(1, 1, 1, .35f));
                _sheet.Lotus(Circle(new Vector2(title.center.x, title.y - 6), 25), 914, 346, 112, 112);
                _sheet.Stars(new Rect(title.x, center - 130, title.width, 260), tint, age * .8f, burst: true);
                _sheet.Text(title, step.Kind == BattleResultStepKind.WinBanner ? T("战 斗 胜 利", "戰 鬥 勝 利") : T("战 斗 失 利", "戰 鬥 失 利"), 46, tint);
                _sheet.EndLayer();
            }
            else if (step?.Kind is BattleResultStepKind.LevelUp or BattleResultStepKind.SkillLearned or
                BattleResultStepKind.SkillImproved or BattleResultStepKind.Money or BattleResultStepKind.Item)
            {
                ShowAward(step, canvas, tint, age);
            }
            if (result.ScreenOpacity > 0 && !_battle.Result.GameOver)
                _sheet.Fill(field, new Color(0, 0, 0, result.ScreenOpacity));
        }

        private void ShowResultCard(BattlePreview.ResultCardData[] cards, int index, Rect card,
            BattleResultPresentation result, float enter, Color tint, float age, float seconds)
        {
            var data = cards[index];
            var step = result.HasExecuted ? result.Current : null;
            bool counting = step?.Kind == BattleResultStepKind.Statistics;
            float x = card.x;
            float y = card.y;
            float w = card.width;
            float mid = card.center.x;
            var actor = data.Actor;
            bool lit = step?.Actor == actor.Id;
            bool level = lit && step.Kind == BattleResultStepKind.LevelUp;
            float t = counting ? Mathf.Clamp01((seconds - .35f) / 1.52f) : 1;
            var bar = BattleResultStatistics.ExperienceBar(data.Thresholds, data.InitialLevel, actor.Level,
                data.InitialExperience, data.Experience, t);
            float impact = level ? Pulse(age, .12f, .68f) : bar.Flash;
            float scale = .96f + .04f * MenuMotion.Settle(enter);
            float opacity = MenuMotion.EaseOut(enter * 1.5f);
            _sheet.BeginZoom(card, card.center, scale, opacity);
            _sheet.CardBackground(card);
            Color edge = lit ? tint : Accent;
            float pulse = lit ? .78f + .16f * Mathf.Cos(age * 4) : .36f;
            _sheet.Lotus(Circle(new Vector2(mid, y + 91), 94), 1848, 222, 192, 192, edge * new Color(1, 1, 1, pulse));
            if (level)
            {
                // Two expanding rings behind the portrait leave the face and vitals clear.
                var origin = new Vector2(mid, y + 80);
                _sheet.Lotus(Circle(origin, 74 + 60 * MenuMotion.EaseOut(age / .63f)), 1848, 222, 192, 192, Gold * new Color(1, 1, 1, impact));
                for (int i = 0; i < 2; i++)
                {
                    float wave = age - i * .085f;
                    float rise = MenuMotion.EaseOut(wave / .56f);
                    float radius = (48 + 46 * rise) * (1 - i * .14f);
                    float alpha = Pulse(wave, .09f, .6f) * (.8f - i * .35f);
                    _sheet.Fill(Circle(origin, radius), Color.clear, Gold * new Color(1, 1, 1, alpha),
                        radius, 2 - rise);
                }
                _sheet.Stars(new Rect(x + 4, y - 9, w - 8, 184), Gold, age * 1.3f, burst: true);
            }
            // Keep the portrait and labels at stable child indices as the rings come and go.
            _sheet.EndLayer();
            _sheet.BeginZoom(card, card.center, scale, opacity);
            _sheet.Spark(new Rect(mid - 8, y - 7.5f, 16, 18), edge);
            float face = 1 + .065f * impact;
            _sheet.Face(new Rect(mid - 56 * face, y + 143 - 128 * face, 112 * face, 128 * face),
                Portrait(actor), tint: BattleHudLayout.FaceTint(actor, darkDead: false));
            _sheet.Stars(new Rect(x + 6, y + 7, w - 12, 144), lit ? tint : Color.clear, age);
            if (data.ShownLevel != bar.Level || data.LevelLabel == null)
            {
                data.ShownLevel = bar.Level;
                data.RemainingLabel = null;
                data.LevelLabel = bar.Level == actor.Level ? data.Title : $"{data.Name} {bar.Level} {T("级", "級")}";
            }
            _sheet.Text(new Rect(x, y + 141, w, 30), data.LevelLabel,
                18 + 4 * impact, lit ? Color.Lerp(tint, Color.white, impact) : Color.Lerp(Paper, Gold, bar.Flash));
            var vitals = bar.Level < actor.Level ? data.PreviousVitals : data.Vitals;
            float third = w / 3;
            for (int i = 0; i < 3; i++)
                _sheet.Text(new Rect(x + i * third, y + 173, third, 24), vitals[i],
                    Mathf.Min(13, third / 4.45f), i == 0 ? HealthColor : i == 1 ? SpiritColor : ManaColor);
            _sheet.HorizontalRule(x + 12, y + 201, w - 24, Line);
            for (int j = 0; j < data.MagicUses.Length; j++)
            {
                float left = x + w * .5f * (j % 2) + w * .06f;
                float row = y + 207 + j / 2 * 24;
                Color element = j < 5 ? SpellScreen.Tint((SpellGroup)(j + 1)) : Paper;
                if (j < 5)
                    _sheet.Spell(new Rect(left, row + 4, 16, 16), 49 + j, element);
                else
                    _sheet.Text(new Rect(left, row, 24, 24), TabLabel(MagicTabLabels[j]), 11, element);
                _sheet.Text(new Rect(left + 24, row, w * .39f - 24, 24), data.MagicUses[j], 13,
                    data.MagicUses[j] == "0" ? Dim : Paper, TextAnchor.MiddleRight);
            }
            if (data.ExperienceLabel == null || data.ShownExperience != bar.Gained)
            {
                data.ShownExperience = bar.Gained;
                data.ExperienceLabel = index > 0 && cards[index - 1].ShownExperience == bar.Gained
                    ? cards[index - 1].ExperienceLabel : $"{T("经验", "經驗")} {bar.Gained:+0;-0;0}";
            }
            if (data.RemainingLabel == null || data.Remaining != bar.Remaining)
            {
                data.Remaining = bar.Remaining;
                data.RemainingLabel = bar.Remaining < 0 ? "" : bar.Level >= 99 ? T("已满级", "已滿級") :
                    bar.Remaining == 0 && bar.Level < actor.Level ? T("升级", "升級") + " ↑" : $"{T("距升级", "距升級")} {bar.Remaining}";
            }

            float motion = data.Experience > 0 ? 6.75f * t * (1 - t) * (1 - t) : 0;
            float sweep = (w - 24) * bar.Fill;
            var tip = new Vector2(x + 12 + sweep, y + 288);
            Color shine = Color.Lerp(Gold, Color.white, bar.Flash);
            _sheet.Fill(new Rect(x + 12, tip.y - 2, w - 24, 4), Line);
            Rect fill = new(x + 12, tip.y - 2 - bar.Flash, sweep, 4 + 2 * bar.Flash);
            if (data.Experience > 0)
            {
                _sheet.ExperienceFill(fill, shine, seconds, index);
                _sheet.Lotus(Circle(tip, 10 + 17 * motion + 18 * bar.Flash), 1848, 222, 192, 192, shine * new Color(1, 1, 1, .78f));
                _sheet.Spark(Circle(tip, 5 + 4 * motion), Paper);
                _sheet.Stars(new Rect(tip.x - 24, tip.y - 40, 48, 40), Gold * new Color(1, 1, 1, motion), seconds * 2, spray: true);
                _sheet.Stars(new Rect(x + 10, y + 268, w - 20, 58), Gold, 1 - bar.Flash, burst: true);
            }
            else
            {
                _sheet.Fill(fill, shine);
            }
            float size = Mathf.Min(18, w / Mathf.Max(9, data.ExperienceLabel.Length));
            _sheet.Text(new Rect(x, y + 293, w, 26), data.ExperienceLabel, size, shine);
            _sheet.Text(new Rect(x, y + 319, w, 25), data.RemainingLabel, 15 + 3 * bar.Flash, bar.Flash > 0 ? Gold : Paper);
            if (level)
                _sheet.LevelUpFrame(card, age);
            _sheet.EndLayer();
        }

        private static float Pulse(float age, float peak, float end) =>
            age < peak ? MenuMotion.EaseOut(age / peak) : 1 - MenuMotion.Sweep((age - peak) / (end - peak));

        private void ShowAward(BattleResultStep step, Vector2 canvas, Color tint, float age)
        {
            string text = _preview.ResultPrompt(step, out var skill);
            bool learned = step.Kind is BattleResultStepKind.SkillLearned or BattleResultStepKind.SkillImproved;
            bool level = step.Kind == BattleResultStepKind.LevelUp;
            float enter = MenuMotion.Settle(age / .34f);
            float lift = (1 - enter) * (level ? 18 : 8);
            float width = Mathf.Clamp(200 + text.Length * 30, 440, canvas.x - 48);
            // Center the ribbon, including its bottom rule, between the card lip (+165) and Continue (+246).
            Rect box = new((canvas.x - width) / 2, canvas.y / 2 + 176 + lift, width, 58);
            float impact = level ? Pulse(age - .1f, .13f, .44f) : 0;
            _sheet.BeginZoom(box, box.center, 1 - (1 - enter) * (level ? .22f : .08f) + .052f * impact, MenuMotion.EaseOut(age / .2f));
            _sheet.Ribbon(box, tint);
            if (level)
            {
                float spread = width * .44f * MenuMotion.Sweep(age / .48f);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var point = box.center + new Vector2(sign * spread, 0);
                    _sheet.Lotus(Circle(point, 43), 1848, 222, 192, 192, Gold * new Color(1, 1, 1, impact));
                    _sheet.Spark(Circle(point, 5 + 8 * impact), Gold);
                }
            }
            _sheet.Stars(new Rect(box.x + 36, box.y - 14, width - 72, 86), tint, age * (level ? .9f : 1.45f), burst: !learned);
            float size = Mathf.Min(level ? 23 : 20, (width * .58f - 48) / Mathf.Max(1, text.Length));
            float left = box.center.x - (size * text.Length + 44) * .5f;
            Rect icon = Circle(new Vector2(left + 17, box.center.y), 17);
            _sheet.Lotus(Circle(icon.center, 34), 1848, 222, 192, 192, tint);
            if (learned && skill != null)
                AbilityIcon(icon, skill, Color.white);
            else if (level)
                _sheet.Lotus(icon, 914, 346, 112, 112);
            else
                _sheet.Text(icon, step.Kind == BattleResultStepKind.Money ? "文" : "物", 18, Paper);
            _sheet.Text(new Rect(left + 44, box.y, box.xMax - left - 44, box.height), text, size, tint, TextAnchor.MiddleLeft);
            _sheet.EndLayer();
        }
    }
}
