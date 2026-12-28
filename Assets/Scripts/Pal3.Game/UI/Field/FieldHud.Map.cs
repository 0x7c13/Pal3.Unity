// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System.Collections.Generic;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static Toolkit.MenuPage;

    internal sealed partial class FieldHud
    {
        internal static readonly Vector2 MapSize = new(248, 222);
        private readonly List<Image> _layers = new();
        private VisualElement _map;
        private VisualElement _frame;
        private VisualElement _viewport;
        private VisualElement _terrain;
        private VisualElement _arrow;
        private VisualElement _heading;
        private Label _north;
        private VisualElement _dial;

        internal FieldHudButton DirectionButton
        {
            get; private set;
        }

        internal FieldHudButton MapButton
        {
            get; private set;
        }

        internal bool ContainsControl(Vector2 point) =>
            Portrait.Contains(point) || Compass.Contains(point) || MapButton.Contains(point);

        private Label _location;
        internal const float MapOpeningDuration = .26f;
        private float _opening;

        internal float MapOpeningProgress => _opening;

        internal Vector2 CompassCenter => new(_safe.x + 75 * Unit, _safe.yMax - 77 * Unit);

        private void BuildMap()
        {
            _map = Box(_root, new Rect(0, 0, 320, 334));
            _map.style.display = DisplayStyle.None;
            float footerCenter = MapSize.y + 10 + 22;
            var frameSize = new Vector2(MapSize.x + 20, footerCenter + 22);
            _frame = Box(_map, new Rect(new Vector2(44, 44), frameSize));
            _frame.style.backgroundColor = Ink;
            _frame.style.transformOrigin = new TransformOrigin(0, 0);
            _frame.generateVisualContent += DrawFrame;
            _viewport = Box(_frame, new Rect(new Vector2(10, 10), MapSize));
            _viewport.style.overflow = Overflow.Hidden;
            _viewport.style.backgroundColor = new Color(0, 0, 0, .3f);
            Add(_viewport, new Image
            {
                image = MenuScreen.Load<Texture2D>("UI/Party/CatalogueGlow"),
                tintColor = MenuArt.Accent(Palette),
                scaleMode = ScaleMode.StretchToFill
            }, new Rect(Vector2.zero, MapSize)).style.opacity = .2f;
            // All floors rotate around the same fixed player position, inside the clip.
            _terrain = Box(_viewport, new Rect(Vector2.zero, MapSize));
            _arrow = Box(_viewport, new Rect(MapSize * .5f - Vector2.one * 24, new Vector2(48, 48)));
            _arrow.style.scale = new Scale(new Vector3(.68f, .68f, 1));
            _arrow.generateVisualContent += DrawArrow;
            _location = Caption(_frame, "", new Rect(48, footerCenter - 18, MapSize.x - 76, 36), 19);
            _location.style.color = Gold;
            _location.style.overflow = Overflow.Hidden;
            _location.style.textOverflow = TextOverflow.Ellipsis;
            // Sibling hit areas keep a direction tap from also opening the panorama.
            var expand = Box(_frame, new Rect(Vector2.zero, frameSize));
            MapButton = new FieldHudButton(this, expand);
            Box(expand, new Rect(MapSize.x - 28, footerCenter - 21, 46, 42)).generateVisualContent += DrawExpand;
            var direction = Box(_frame, new Rect(2, footerCenter - 21, 46, 42));
            DirectionButton = new FieldHudButton(this, direction);
            direction.generateVisualContent += DrawMapControl;
            _north = Caption(direction, "北", new Rect(0, 0, 46, 42), 18);
            _north.style.color = Gold;
            _heading = Box(direction, new Rect(-1, -3, 48, 48));
            _heading.style.scale = new Scale(Vector2.one * .68f);
            _heading.generateVisualContent += c => DrawTip(c.painter2D);

            var compass = Box(_map, new Rect(0, 0, 110, 110));
            Compass = new FieldHudButton(this, compass);
            var face = Box(compass, new Rect(0, 0, 110, 110));
            face.style.scale = new Scale(Vector2.one * .86f);
            face.generateVisualContent += DrawRing;
            _dial = Box(face, new Rect(0, 0, 110, 110));
            _dial.generateVisualContent += DrawTicks;
            Caption(_dial, "北", new Rect(40, 16, 30, 20), 16).style.color = Gold;
            // The compass points to world north. Only the marker inside the map tracks the actor.
            Box(_dial, new Rect(31, 31, 48, 48)).generateVisualContent += DrawNeedle;
        }

        internal void ClearMap()
        {
            foreach (var layer in _layers)
                layer.RemoveFromHierarchy();
            _layers.Clear();
            Compass.Enable(false);
            MapButton.Enable(false);
            DirectionButton.Enable(false);
            _map.style.display = DisplayStyle.None;
        }

        internal void AddLayer(Texture texture, string location)
        {
            if (_layers.Count == 0)
                _location.text = location;
            var image = Add(_terrain, new Image { image = texture, scaleMode = ScaleMode.StretchToFill }, default);
            if (_layers.Count != 0)
                image.style.opacity = 200f / 255f;
            _layers.Add(image);
        }

        internal void PlaceLayer(int index, Vector2 size, Vector2 offset)
        {
            var image = _layers[index];
            image.style.width = size.x;
            image.style.height = size.y;
            image.style.translate = new Translate((MapSize.x - size.x) * .5f + offset.x, (MapSize.y - size.y) * .5f - offset.y);
        }

        internal bool UpdateMap(float delta, bool available, bool expanded, float camera, float player, bool followCamera)
        {
            if (available)
                _opening = Mathf.MoveTowards(_opening, expanded ? 1 : 0, Mathf.Max(0, delta) / MapOpeningDuration);
            bool reserve = available && (expanded || _opening > 0);
            if (_showMap != reserve)
            {
                _showMap = reserve;
                Messages.Layout(_safe, Unit, _showMap, _showRole);
            }
            Compass.Enable(available);
            MapButton.Enable(available && expanded && _opening > 0);
            DirectionButton.Enable(MapButton.Enabled);
            _map.style.display = available ? DisplayStyle.Flex : DisplayStyle.None;
            if (!available)
                return false;
            var northHeading = new Rotate(Angle.Degrees(180f - camera));
            _dial.style.rotate = northHeading;
            _frame.style.display = _opening > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (_opening <= 0)
                return false;
            float t = 1 - Mathf.Pow(1 - _opening, 3);
            _frame.style.opacity = Mathf.Min(1, _opening * 2);
            _frame.style.scale = new Scale(new Vector3(t, t, 1));
            _terrain.style.rotate = followCamera ? northHeading : new Rotate(Angle.Degrees(0f));
            _arrow.style.rotate = followCamera ? new Rotate(Angle.Degrees(player - camera)) : MapRotation(player);
            _north.style.display = followCamera ? DisplayStyle.None : DisplayStyle.Flex;
            _heading.style.display = followCamera ? DisplayStyle.Flex : DisplayStyle.None;
            return true;
        }

        // The NAV grid grows left along world X and down along world Z. North is -Z.
        internal static Rotate MapRotation(float yaw) => new(Angle.Degrees(yaw - 180f));

        private static void DrawMapControl(MeshGenerationContext c) =>
            Circle(c.painter2D, c.visualElement.contentRect.center, 14, Gold, Ink, 1.2f);

        private static void DrawExpand(MeshGenerationContext c)
        {
            DrawMapControl(c);
            Vector2 center = c.visualElement.contentRect.center;
            Line(c.painter2D, center - Vector2.right * 8, center + Vector2.right * 8, Gold, 2);
            Line(c.painter2D, center - Vector2.up * 8, center + Vector2.up * 8, Gold, 2);
        }

        private static void Wash(MeshGenerationContext c)
        {
            Rect r = c.visualElement.contentRect;
            MenuArt.Gradient(c, new Rect(0, 0, 65, r.height), Color.clear, Ink);
            MenuArt.Gradient(c, new Rect(65, 0, r.width - 65, r.height), Ink, Ink);
        }

        private static void Line(Painter2D p, Vector2 start, Vector2 end, Color color, float width = 1)
        {
            p.BeginPath();
            p.strokeColor = color;
            p.lineWidth = width;
            p.MoveTo(start);
            p.LineTo(end);
            p.Stroke();
        }

        private static void Circle(Painter2D p, Vector2 center, float radius, Color edge, Color fill, float width = 1)
        {
            p.BeginPath();
            p.Arc(center, radius, 0, 360);
            p.fillColor = fill;
            p.Fill();
            p.strokeColor = edge;
            p.lineWidth = width;
            p.Stroke();
        }

        private static void DrawRing(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 center = c.visualElement.contentRect.center;
            Circle(p, center, 52, Ink, Ink, 4);
            Circle(p, center, 50, Gold, Ink, 1.5f);
            Circle(p, center, 46, MenuArt.Accent(Palette), new Color(1, 1, 1, .09f));
        }

        private static void DrawTicks(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 center = c.visualElement.contentRect.center;
            for (int i = 0; i < 32; i++)
            {
                float a = i * Mathf.PI / 16;
                Vector2 d = new(Mathf.Sin(a), -Mathf.Cos(a));
                Line(p, center + d * 43, center + d * (i % 4 == 0 ? 36 : 40), Gold, i % 4 == 0 ? 2 : 1);
            }
        }

        private static void DrawFrame(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 size = c.visualElement.contentRect.size;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector2(i % 2 * size.x, i / 2 * size.y);
                Vector2 d = size - 2 * corner;
                Line(p, corner, corner + new Vector2(d.x, 0), Gold);
                Line(p, corner, corner + new Vector2(0, d.y), Gold);
                Line(p, corner, corner + new Vector2(Mathf.Sign(d.x) * 21, 0), Gold, 3);
                Line(p, corner, corner + new Vector2(0, Mathf.Sign(d.y) * 21), Gold, 3);
            }
        }

        private static void DrawNeedle(MeshGenerationContext c)
        {
            var p = c.painter2D;
            p.BeginPath();
            p.MoveTo(new Vector2(24, 47));
            p.LineTo(new Vector2(17, 30));
            p.LineTo(new Vector2(24, 27));
            p.LineTo(new Vector2(31, 30));
            p.ClosePath();
            p.fillColor = MenuArt.Accent(Palette);
            p.Fill();
            DrawTip(p);
        }

        internal static void DrawArrow(MeshGenerationContext c)
        {
            Circle(c.painter2D, new Vector2(24, 24), 23, Gold, Ink);
            DrawTip(c.painter2D);
        }

        private static void DrawTip(Painter2D p)
        {
            p.BeginPath();
            p.MoveTo(new Vector2(24, 4));
            p.LineTo(new Vector2(35, 33));
            p.LineTo(new Vector2(24, 26));
            p.LineTo(new Vector2(13, 33));
            p.ClosePath();
            p.fillColor = Gold;
            p.Fill();
            p.strokeColor = Ink;
            p.lineWidth = 1.5f;
            p.Stroke();
        }

        private void DrawStick(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 center = c.visualElement.contentRect.center;
            Circle(p, center, 72, Gold, new Color(0, 0, 0, .34f), 2);
            Circle(p, center, 55, new Color(1, 1, 1, .5f), Color.clear);
            if (_displacement.sqrMagnitude > 1)
                Line(p, center, center + _displacement, Gold, 3);
        }

        private static void DrawThumb(MeshGenerationContext c)
        {
            Vector2 center = c.visualElement.contentRect.center;
            Circle(c.painter2D, center, 20, Gold, Ink, 2);
            Circle(c.painter2D, center, 8, Gold, Gold);
        }
    }
}
