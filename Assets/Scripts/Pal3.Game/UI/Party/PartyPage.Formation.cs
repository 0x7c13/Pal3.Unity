// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using UnityEngine;
    using UnityEngine.UIElements;

    internal abstract partial class PartyPage
    {
        // The formation editor adds its own drag targets, routes and leader flags.
        protected sealed class FormationWheel
        {
            internal readonly VisualElement Root;
            internal readonly Image Ticks;
            internal readonly Vector2[] Points = new Vector2[6];
            internal readonly float Scale;
            private readonly PartyPage _page;
            private readonly Texture2D _art;
            private readonly VisualElement[] _empty = new VisualElement[6];
            private readonly Label[] _names = new Label[6];

            internal FormationWheel(PartyPage page, VisualElement parent, Vector2 center, float scale)
            {
                _page = page;
                Scale = scale;
                _art = Load<Texture2D>("UI/Party/FormationArt");
                var size = new Vector2(780, 688) * scale;
                Root = Box(parent, new Rect(center - size / 2, size), "formation-wheel");
                Add(Root, new Image { image = Load<Texture2D>("UI/Party/FormationWheel") }, new Rect(Vector2.zero, size));
                Ticks = Symbol(Root, 15, Centered(size / 2, 666 * scale), new Color(1, .9f, .63f, .56f));
                for (int i = 0; i < Points.Length; i++)
                    Points[i] = size / 2 + FormationScreen.SlotOffset(i, 244 * scale);
            }

            internal Image Symbol(VisualElement parent, int tile, Rect rect, Color color) =>
                Add(parent, new Image { image = _art, uv = FormationScreen.Tile(tile), tintColor = color, scaleMode = ScaleMode.StretchToFill }, rect);

            internal void DrawSlot(int slot)
            {
                var p = Points[slot];
                float u = Scale;
                Color tint = FormationScreen.ColorOf(slot);
                Symbol(Root, 9, Centered(p, 254 * u), tint).style.opacity = .74f;
                var orb = Box(Root, Centered(p, 134 * u), "formation-disc");
                orb.style.backgroundColor = Color.Lerp(new Color(.03f, .06f, .12f), tint, .14f);
                _empty[slot] = Symbol(Root, FormationScreen.Glyph(slot), Centered(p, 64 * u), tint);
                Symbol(Root, 10, Centered(p, 183 * u), tint);
            }

            internal VisualElement DrawMember(int slot, PartyMember member)
            {
                float side = 128 * Scale;
                var token = Box(Root, Centered(Vector2.zero, side), "formation-member");
                token.style.translate = new Translate(Points[slot].x, Points[slot].y);
                var rect = new Rect(0, 0, side, side);
                var face = Box(token, rect, "formation-disc");
                face.style.backgroundColor = Color.Lerp(new Color(.045f, .095f, .16f), FormationScreen.ColorOf(slot), .32f);
                _page.Face(face, member, rect);
                return token;
            }

            internal VisualElement DrawPlates()
            {
                float u = Scale;
                var plates = Box(Root, new Rect(0, 0, 780 * u, 688 * u));
                for (int i = 0; i < Points.Length; i++)
                {
                    Vector2 p = Points[i] + new Vector2(-94, 53) * u;
                    var tint = FormationScreen.ColorOf(i);
                    var plate = Symbol(plates, 14, new Rect(p, new Vector2(188, 41) * u), Color.white);
                    for (int edge = 0; edge <= 1; edge++)
                        Symbol(plate, 14, new Rect(0, edge * 40 * u, 188 * u, Mathf.Max(1, 1.25f * u)), tint);
                    _page.Text(plate, _page.PositionName(i), new Rect(22 * u, 0, 38 * u, 41 * u), 1.15f * u / _page.U,
                        null, TextAnchor.MiddleCenter).style.color = tint;
                    Box(plate, new Rect(65 * u, 10 * u, 1, 21 * u), "line");
                    _names[i] = _page.Text(plate, "", new Rect(71 * u, 0, 93 * u, 41 * u), 1.21f * u / _page.U, null, TextAnchor.MiddleCenter);
                }
                return plates;
            }

            internal void SetSlot(int slot, string name, bool focus, bool selected = false)
            {
                _empty[slot].style.display = name == null ? DisplayStyle.Flex : DisplayStyle.None;
                var label = _names[slot];
                ((Image)label.parent).tintColor = focus ? new Color32(96, 54, 25, 245) : new Color32(6, 18, 33, 245);
                label.text = name ?? "空位";
                label.style.color = focus || selected ? Gold : name == null ? _page.Accent : new Color32(255, 247, 230, 255);
            }
        }

        protected string PositionName(int slot) => T("水火风雷土中", "水火風雷土中")[slot].ToString();

        protected static Rect Centered(Vector2 center, float size) =>
            new(center.x - size / 2, center.y - size / 2, size, size);
    }
}
