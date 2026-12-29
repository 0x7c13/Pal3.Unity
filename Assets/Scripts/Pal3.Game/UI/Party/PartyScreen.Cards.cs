// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class PartyScreen
    {
        private string ElementNames => T("水火雷风土", "水火雷風土");

        private float CardUnit(float w, float h) => Mathf.Min(U, Mathf.Min(w / 292, h / 555));

        private void DrawCard(VisualElement card, PartyMember member, float w, float h)
        {
            float u = CardUnit(w, h);
            float s = u / U;
            float margin = w * .077f;
            var full = new Rect(0, 0, w, h);
            var face = Box(card, full, "card-face");
            string palette = _menu.Rose ? "rose" : "blue";
            var scenery = Load<Texture2D>($"UI/Party/{palette}{member.Artwork % 4}");
            Add(face, new Image { image = scenery, scaleMode = ScaleMode.StretchToFill }, new Rect(0, 0, w, h * .59f));

            // The portraits have different amounts of transparent space above the head.
            int top = MenuArt.Hairline(_menu.Rose, member.Artwork);
            float pw = Mathf.Min(w * .86f, h * .48f, h * .44f * 256 / (512 - top));
            Add(face, new Image { image = member.Portrait }, new Rect(w - pw, h * .543f - 2 * pw, pw, 2 * pw), "portrait");
            Color ink = _menu.Rose ? new Color32(36, 21, 36, 255) : new Color32(11, 27, 44, 255);
            Box(face, new Rect(0, h * .354f, w, h * .174f)).generateVisualContent +=
                c => MenuArt.Gradient(c, c.visualElement.contentRect, Color.clear, ink, true);
            Box(face, new Rect(0, .526f * h, w, .07f * h)).style.backgroundColor = ink;

            float topY = (member.Name.Length > 2 ? 22 : 34) * u;
            foreach (char letter in member.Name)
            {
                Text(face, letter.ToString(), new Rect(22 * u, topY, 55 * u, 48 * u), 1.92f * s, "signature", TextAnchor.MiddleCenter);
                topY += 44 * u;
            }
            var seal = Box(face, new Rect(32 * u, topY + 12 * u, 35 * u, 35 * u));
            seal.generateVisualContent += MenuArt.DrawDial;
            Text(seal, ElementNames[member.Spirit].ToString(), new Rect(0, 0, 35 * u, 35 * u), s, null,
                TextAnchor.MiddleCenter).style.color = Elements[member.Spirit];
            if (!string.IsNullOrEmpty(member.Condition))
                Text(face, member.Condition, new Rect(20 * u, topY + 58 * u, 60 * u, 32 * u), s, "tag", TextAnchor.MiddleCenter);

            Text(face, $"Lv. {member.Level}", new Rect(margin, h * .503f, 92 * u, .09f * h), 1.3f * s, "number");
            string xp = member.Remaining < 0 ? T("已满级", "已滿級") : T("距升级 ", "距升級 ") + member.Remaining.ToString("N0");
            Text(face, xp, new Rect(margin + 94 * u, h * .503f, w - 2 * margin - 94 * u, .09f * h), .96f * s, "muted", TextAnchor.MiddleRight);
            Track(face, new Rect(margin, h * .594f, w - 2 * margin, 2 * u), Gold, member.Experience);
            var lower = new Rect(margin, h * .608f, w - margin * 2, h * .38f);
            var stats = Box(face, lower, "stats");
            Box(face, lower, "wheel").AddToClassList("hidden");
            DrawStats(stats, member, lower.width, lower.height, u);
            Box(card, full, "border");
            Corners(card, w, h, 46 * u);
            var border = Box(card, full, "highlight");
            Diamond(border, w / 2, 0, 13 * u, Gold);
            Diamond(border, w / 2, h, 10 * u, Gold);
        }

        private void UpdateStats()
        {
            bool show = _spirits && !Healing;
            for (int i = 0; i < _cards.Length; i++)
            {
                var card = _cards[i];
                var wheel = card.Q(className: "wheel");
                if (show && wheel.childCount == 0)
                    DrawWheel(wheel, _menu.Members[i], wheel.style.width.value.value, wheel.style.height.value.value,
                        CardUnit(card.style.width.value.value, card.style.height.value.value));
                card.Q(className: "stats").EnableInClassList("hidden", show);
                wheel.EnableInClassList("hidden", !show);
            }
        }

        private void DrawStats(VisualElement parent, PartyMember member, float w, float h, float u)
        {
            float s = u / U;
            for (int i = 0; i < 3; i++)
            {
                float y = h * (.035f + i * .218f);
                int current = member.Current[i];
                int max = Mathf.Max(1, member.Maximum[i]);
                float value = Mathf.Clamp01((float)current / max);
                float suffix = (max >= 1000 ? 72 : max >= 100 ? 60 : 48) * u;
                Text(parent, VitalNames[i].ToString(), new Rect(0, y, 34 * u, .16f * h), 1.2f * s).style.color = Vitals[i];
                Text(parent, current.ToString(), new Rect(w - suffix - 78 * u, y, 69 * u, .16f * h), 1.16f * s, "number", TextAnchor.MiddleRight);
                Text(parent, "/ " + max, new Rect(w - suffix, y, suffix, .16f * h), s, "muted", TextAnchor.MiddleRight);
                Track(parent, new Rect(0, y + .16f * h, w, 5 * u), Vitals[i], value);
                var gain = Box(parent, new Rect(w * value, y + .16f * h, w, 5 * u), "gain");
                SetFill(gain, 0);
                gain.name = "gain" + i;
                var delta = Text(parent, "", new Rect(32 * u, y, w - suffix - 110 * u, .16f * h), s, "number", TextAnchor.MiddleRight);
                delta.name = "delta" + i;
                delta.style.color = Mint;
            }
            Box(parent, new Rect(0, .72f * h, w, 1), "line");
            for (int i = 0; i < 4; i++)
            {
                float x = w * .25f * i;
                if (i > 0)
                    Box(parent, new Rect(x, h * .8f, 1, h * .16f), "line");
                Text(parent, T("武防速运", "武防速運")[i].ToString(), new Rect(x, h * .75f, w / 4, h * .12f), .96f * s, "muted", TextAnchor.MiddleCenter);
                Text(parent, member.Current[i + 3].ToString(), new Rect(x, h * .86f, w / 4, h * .13f), 1.16f * s, "number", TextAnchor.MiddleCenter);
            }
        }

        private void DrawWheel(VisualElement parent, PartyMember member, float w, float h, float u)
        {
            float maximum = 8;
            foreach (var actor in _menu.Members)
                foreach (int axis in ElementOrder)
                    maximum = Mathf.Max(maximum, actor.Current[axis]);

            var points = new Vector2[5];
            var center = new Vector2(w / 2, h * .53f);
            float radius = Mathf.Min(w * .27f, h * .31f);
            for (int i = 0; i < 5; i++)
            {
                float angle = i * 2 * Mathf.PI / 5;
                points[i] = new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
                var pos = center + points[i] * (radius + 26 * u);
                float x = Mathf.Clamp(pos.x - 34 * u, -12 * u, w - 56 * u);
                Text(parent, $"{ElementNames[i]} {member.Current[ElementOrder[i]]}", new Rect(x, pos.y - 17 * u, 68 * u, 34 * u),
                    u / U, null, TextAnchor.MiddleCenter).style.color = Elements[i];
            }
            parent.generateVisualContent += c =>
            {
                var p = c.painter2D;
                Color tint = Elements[member.Spirit];
                p.strokeColor = new Color(1, .88f, .68f, .36f);
                p.lineWidth = Mathf.Max(1, u);
                foreach (float rim in WheelRims)
                {
                    p.BeginPath();
                    p.Arc(center, radius * rim, Angle.Degrees(0), Angle.Degrees(360));
                    p.Stroke();
                }
                for (int ring = 1; ring <= 2; ring++)
                {
                    p.BeginPath();
                    for (int i = 0; i < 5; i++)
                    {
                        var pos = center + points[i * ring % 5] * radius;
                        if (i == 0)
                            p.MoveTo(pos);
                        else
                            p.LineTo(pos);
                    }
                    p.ClosePath();
                    p.Stroke();
                }
                p.strokeColor = tint;
                p.lineWidth = 2 * u;
                p.fillColor = new Color(tint.r, tint.g, tint.b, .26f);
                p.BeginPath();
                for (int i = 0; i < 5; i++)
                {
                    float value = Mathf.Clamp01(member.Current[ElementOrder[i]] / maximum);
                    var pos = center + points[i] * (radius * (.12f + .88f * value));
                    if (i == 0)
                        p.MoveTo(pos);
                    else
                        p.LineTo(pos);
                }
                p.ClosePath();
                p.Fill();
                p.Stroke();
            };
        }
    }
}
