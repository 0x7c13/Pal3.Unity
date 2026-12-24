// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using UnityEngine;
    using UnityEngine.UI;

    // Scalable UI geometry for the overlay. One shared UI material, no per-button textures.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MiniGamePanel : MaskableGraphic
    {
        internal enum Style
        {
            Caption,
            Button,
            Primary,
            Arrow,
            Rudder,
            SelectedGear,
            Marker,
            Pointer,
            Cursor,
            Jump,
            Boost,
            Dialog,
        }

        private Style _style;
        private Vector2 _direction;

        internal static MiniGamePanel Add(RectTransform parent, Style style, Vector2 direction = default)
        {
            var rect = MiniGameScreen.Rect(style.ToString(), parent, Vector2.zero, Vector2.zero);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            rect.SetAsFirstSibling();
            var panel = rect.gameObject.AddComponent<MiniGamePanel>();
            panel.raycastTarget = false;
            panel._style = style;
            panel._direction = direction;
            panel.SetVerticesDirty();
            return panel;
        }

        internal void SetGearSelected(bool selected)
        {
            Style style = selected ? Style.SelectedGear : Style.Button;
            if (_style == style)
                return;
            _style = style;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Vector2 half = rectTransform.rect.size * .5f;
            if (half.x < 6 || half.y < 6)
                return;
            Color32 gold = new(253, 224, 161, 255);
            Color32 ink = new(9, 17, 35, 236);
            if (_style == Style.Cursor)
            {
                Diamond(mesh, Vector2.zero, 4, ink);
                Diamond(mesh, Vector2.zero, 2, Color.white);
                for (int i = 0; i < 4; i++)
                {
                    Vector2 axis = i == 0 ? Vector2.up : i == 1 ? Vector2.right : i == 2 ? Vector2.down : Vector2.left;
                    Vector2 side = new(axis.y, -axis.x);
                    int start = mesh.currentVertCount;
                    AddVertex(mesh, axis * (i == 0 ? 17 : 11), Color.white);
                    AddVertex(mesh, axis * 8 + side * 5, Color.white);
                    AddVertex(mesh, axis * 8 - side * 5, Color.white);
                    mesh.AddTriangle(start, start + 1, start + 2);
                }
                return;
            }
            if (_style == Style.Pointer)
            {
                Chevron(mesh, Vector2.left * 2, Vector2.right, ink);
                Chevron(mesh, Vector2.zero, Vector2.right, gold);
                return;
            }
            if (_style == Style.Marker)
            {
                Diamond(mesh, Vector2.zero, 8, ink);
                Diamond(mesh, Vector2.zero, 6, gold);
                Diamond(mesh, Vector2.zero, 3, ink);
                return;
            }
            if (_style == Style.Dialog)
            {
                Plate(mesh, half, 20, ink, ink);
                Plate(mesh, half - Vector2.one * 2, 19, gold, new Color32(155, 122, 78, 255));
                Plate(mesh, half - Vector2.one * 3.5f, 18, new Color32(29, 58, 85, 255), new Color32(10, 22, 42, 255));
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 center = new(side * 111, half.y - 46);
                    Diamond(mesh, center, 5, gold);
                    Diamond(mesh, center + Vector2.right * (side * 12), 2, gold);
                }
                return;
            }
            if (_style == Style.Caption)
            {
                Plate(mesh, half, 9, new Color32(17, 35, 57, 216), ink);
                return;
            }
            bool accent = _style is Style.Primary or Style.SelectedGear or Style.Jump;
            float cut = _style == Style.Arrow ? 14 : 10;
            Plate(mesh, half, cut, ink, ink);
            Plate(mesh, half - Vector2.one * 1.5f, cut - 1, accent ? gold : new Color32(165, 198, 228, 255),
                accent ? new Color32(178, 125, 64, 255) : new Color32(80, 126, 156, 255));
            Plate(mesh, half - Vector2.one * 3, cut - 2, ink, ink);
            Plate(mesh, half - Vector2.one * 5, cut - 3, accent ? new Color32(43, 142, 142, 255) : new Color32(52, 80, 121, 255),
                accent ? new Color32(13, 74, 88, 255) : new Color32(20, 38, 69, 255));
            if (_style is Style.Jump or Style.Boost)
            {
                Vector2 direction = _style == Style.Jump ? Vector2.up : Vector2.right;
                Vector2 origin = Vector2.left * (half.x - 28);
                Chevron(mesh, origin - direction * 4, direction, gold);
                Chevron(mesh, origin + direction * 4, direction, gold);
            }
            else if (_style is Style.Arrow or Style.Rudder)
            {
                Vector2 side = new(_direction.y, -_direction.x);
                bool rudder = _style == Style.Rudder;
                Vector2 center = rudder ? _direction * 27 : Vector2.zero;
                float radius = Mathf.Min(half.x, half.y) * (rudder ? .32f : .42f);
                int start = mesh.currentVertCount;
                AddVertex(mesh, center + _direction * radius, gold);
                AddVertex(mesh, center + (side - _direction * .7f) * radius, gold);
                AddVertex(mesh, center - _direction * radius * .25f, gold);
                AddVertex(mesh, center + (-side - _direction * .7f) * radius, gold);
                mesh.AddTriangle(start, start + 1, start + 2);
                mesh.AddTriangle(start, start + 2, start + 3);
            }
            else if (accent)
            {
                bool gear = _style == Style.SelectedGear;
                float inset = gear ? 10 : 15;
                float size = gear ? 2.3f : 4;
                Diamond(mesh, Vector2.left * (half.x - inset), size, gold);
                Diamond(mesh, Vector2.right * (half.x - inset), size, gold);
            }
        }

        private void AddVertex(VertexHelper mesh, Vector2 position, Color32 tint) =>
            mesh.AddVert(position, color * (Color)tint, Vector2.zero);

        private void Chevron(VertexHelper mesh, Vector2 center, Vector2 direction, Color32 tint)
        {
            Vector2 side = new(direction.y, -direction.x);
            int start = mesh.currentVertCount;
            for (int i = -1; i <= 1; i++)
            {
                Vector2 tip = center + side * (i * 10) + direction * (i == 0 ? 5 : -1);
                AddVertex(mesh, tip, tint);
                AddVertex(mesh, tip - direction * 4, tint);
            }
            for (int i = start; i <= start + 2; i += 2)
            {
                mesh.AddTriangle(i, i + 2, i + 1);
                mesh.AddTriangle(i + 1, i + 2, i + 3);
            }
        }

        private void Diamond(VertexHelper mesh, Vector2 center, float size, Color32 tint)
        {
            int start = mesh.currentVertCount;
            AddVertex(mesh, center + Vector2.up * size, tint);
            AddVertex(mesh, center + Vector2.right * size, tint);
            AddVertex(mesh, center + Vector2.down * size, tint);
            AddVertex(mesh, center + Vector2.left * size, tint);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }

        private void Plate(VertexHelper mesh, Vector2 half, float cut, Color32 top, Color32 bottom)
        {
            float x = half.x, y = half.y;
            int start = mesh.currentVertCount;
            AddVertex(mesh, new Vector2(-x + cut, y), top);
            AddVertex(mesh, new Vector2(x - cut, y), top);
            AddVertex(mesh, new Vector2(x, y - cut), top);
            AddVertex(mesh, new Vector2(x, -y + cut), bottom);
            AddVertex(mesh, new Vector2(x - cut, -y), bottom);
            AddVertex(mesh, new Vector2(-x + cut, -y), bottom);
            AddVertex(mesh, new Vector2(-x, -y + cut), bottom);
            AddVertex(mesh, new Vector2(-x, y - cut), top);
            for (int i = 1; i < 7; i++)
                mesh.AddTriangle(start, start + i, start + i + 1);
        }
    }
}
