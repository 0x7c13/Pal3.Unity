// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;
    using Game.UI.Field;
    using Game.UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static Game.UI.Toolkit.MenuScreen;
    using static Game.UI.Toolkit.MenuPage;

    // Keep one retained tree per battle. The presenter supplies positions in the
    // same safe-area coordinates used by mouse, gamepad and touch hit testing.
    internal sealed class BattleSheet
    {
        private readonly FieldHud _hud;
        private readonly Texture2D _lotus = Load<Texture2D>("UI/BattleLotus");
        private readonly Texture2D _petals = Load<Texture2D>("UI/BattlePetals");
        private readonly Texture2D _commands = Load<Texture2D>("UI/BattleCommands");
        private readonly Texture2D _brush = Load<Texture2D>("UI/BattleBrush");
        private readonly Texture2D _statuses = Load<Texture2D>("UI/BattleStatus");
        private readonly Texture2D _digits = Load<Texture2D>("UI/BattleVitals");
        private readonly Game.UI.Party.SpellArt _spells = new();
        private Texture2D _resultCards;
        private Texture2D _formationArt;
        private Texture2D _formationWheel;
        private readonly VisualElement _root;
        private readonly Image _scene;
        private RenderTexture _softScene;
        private BattleHudViewport _viewport;
        private bool _sceneReduced;
        private readonly VisualElement _canvas;
        private VisualElement _layer;
        private Vector2 _origin;
        private int _index;
        private int _resume;
        private int _section;

        internal BattleSheet(FieldHud hud)
        {
            _hud = hud;
            _root = Box(hud.Root, default);
            _root.SendToBack();
            _root.style.width = _root.style.height = Length.Percent(100);
            _root.style.backgroundColor = Color.black;
            _scene = Add(_root, new Image { scaleMode = ScaleMode.StretchToFill }, default);
            _canvas = Box(_root, default);
            _canvas.style.transformOrigin = new TransformOrigin(0, 0);
            _canvas.style.textShadow = new TextShadow { color = Color.black, offset = new Vector2(0, 1), blurRadius = 2 };
            Hide();
        }

        internal void Hide()
        {
            _root.style.display = DisplayStyle.None;
            _scene.image = null;
        }

        internal void Release()
        {
            _root.RemoveFromHierarchy();
            Object.Destroy(_softScene);
        }

        internal void Begin(RenderTexture scene, BattleHudViewport viewport)
        {
            _root.style.display = DisplayStyle.Flex;
            float unit = _hud.Unit;
            Rect r = viewport.Viewport;
            Place(_scene, r.x / unit, r.y / unit, r.width / unit, r.height / unit);
            _scene.image = scene;
            _viewport = viewport;
            _sceneReduced = false;
            Place(_canvas, viewport.SafeRect.x / unit, viewport.SafeRect.y / unit, viewport.CanvasSize.x, viewport.CanvasSize.y);
            _canvas.style.scale = new Scale(Vector3.one * (viewport.Scale / unit));
            _section = 0;
            _origin = Vector2.zero;
            NextSection();
        }

        // Keep stable drawing order within each HUD region. Adding a health label
        // or a status badge must not invalidate the command and timeline trees.
        internal void NextSection(bool visible = true, float scale = 1)
        {
            if (_section != 0)
                Trim();
            if (_section == _canvas.childCount)
            {
                var section = Box(_canvas, default);
                section.style.width = section.style.height = Length.Percent(100);
                section.style.transformOrigin = new TransformOrigin(Length.Percent(100), 0);
            }
            _layer = _canvas[_section++];
            _layer.style.scale = new Scale(Vector2.one * scale);
            _layer.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            // Keep a hidden section's children for reuse when it returns.
            _index = visible ? 0 : _layer.childCount;
        }

        // One child layer per group. Hit testing stays in canvas space.
        private sealed class Clip : VisualElement
        {
        }

        private sealed class Zoom : VisualElement
        {
        }

        private void BeginLayer<T>(Rect rect) where T : VisualElement, new()
        {
            _layer = Next<T>(rect);
            _resume = _index;
            _index = 0;
            _origin = rect.position;
        }

        internal void BeginZoom(Rect rect, Vector2 pivot, float scale, float opacity = 1)
        {
            BeginLayer<Zoom>(rect);
            _layer.style.opacity = opacity;
            _layer.style.transformOrigin = new TransformOrigin(pivot.x - rect.x, pivot.y - rect.y);
            _layer.style.scale = new Scale(Vector2.one * scale);
        }

        internal void BeginClip(Rect rect, float radius = 0)
        {
            BeginLayer<Clip>(rect);
            var style = _layer.style;
            style.overflow = Overflow.Hidden;
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = radius;
        }

        internal void EndLayer()
        {
            Trim();
            _layer = _canvas[_section - 1];
            _index = _resume;
            _origin = Vector2.zero;
        }

        internal void End()
        {
            Trim();
            while (_canvas.childCount > _section)
                _canvas.RemoveAt(_canvas.childCount - 1);
        }

        private void Trim()
        {
            while (_layer.childCount > _index)
                _layer.RemoveAt(_layer.childCount - 1);
        }

        private T Next<T>(Rect r) where T : VisualElement, new()
        {
            if (_index >= _layer.childCount || _layer[_index] is not T piece)
            {
                if (_index < _layer.childCount)
                    _layer.RemoveAt(_index);
                piece = new T { pickingMode = PickingMode.Ignore };
                piece.style.position = Position.Absolute;
                if (piece is Label label)
                {
                    label.enableRichText = false;
                    label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
                    label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
                    label.style.overflow = Overflow.Hidden;
                    label.style.textOverflow = TextOverflow.Ellipsis;
                }
                _layer.Insert(_index, piece);
            }
            _index++;
            PlaceMoving(piece, r.x - _origin.x, r.y - _origin.y, r.width, r.height);
            return piece;
        }

        internal void Text(Rect rect, string text, float size, Color color, TextAnchor align = TextAnchor.MiddleCenter, bool wrap = false)
        {
            var label = wrap ? Next<GameLabel>(rect) : Next<Label>(rect);
            label.text = text;
            label.style.color = color;
            label.style.fontSize = size;
            label.style.unityTextAlign = align;
            label.style.whiteSpace = wrap ? WhiteSpace.Normal : WhiteSpace.NoWrap;
        }

        internal void Fill(Rect rect, Color color, Color border = default, float radius = 0, float thickness = 1)
        {
            var s = Next<Panel>(rect).style;
            s.backgroundColor = color;
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = border.a > 0 ? thickness : 0;
            s.borderLeftColor = s.borderRightColor = s.borderTopColor = s.borderBottomColor = border;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = radius;
        }

        // Each palette has a normal row followed by its highlighted row.
        internal void Petal(Rect rect, int column, bool highlighted, Color tint)
        {
            int row = FieldHud.Palette == MenuPalette.Rose ? 2 : 0;
            if (highlighted)
                row++;
            Art(rect, _petals, tint, new Rect(column / 5f, (3 - row) / 4f, 1f / 5f, 1f / 4f));
        }

        // Columns 0 and 1 separate the fixed backing from the 85% leaf.
        internal void RepeatPetal(Rect backing, Rect leaf, Color tint)
        {
            float y = FieldHud.Palette == MenuPalette.Rose ? 0 : .5f;
            Art(backing, _commands, Color.white, new Rect(0, y, .5f, .5f));
            Art(leaf, _commands, tint, new Rect(.5f, y, .5f, .5f));
        }

        internal SpiritFan Fan(Vector2 pivot) => Next<SpiritFan>(new Rect(pivot - SpiritFan.Origin, SpiritFan.Size));

        private sealed class Rule : VisualElement
        {
            public Rule()
            {
                style.transformOrigin = new TransformOrigin(0, 0);
            }
        }

        internal void HorizontalRule(float x, float y, float width, Color color)
        {
            // Layout snaps the base width to device pixels before applying the transform.
            // Scale down a long strip so fractional panel scales cannot magnify rounding errors.
            const float span = 512;
            var rule = Next<Rule>(new Rect(x, y, span, 1));
            rule.style.backgroundColor = color;
            rule.style.scale = new Scale(new Vector3(width / span, 1, 1));
        }

        private sealed class Link : VisualElement
        {
        }

        internal void TimelineLink(Vector2 pin, Vector2 center, Color color)
        {
            Vector2 delta = center - pin;
            Vector2 size = new(delta.magnitude, 1.5f);
            var link = Next<Link>(new Rect((pin + center - size) * .5f, size));
            link.style.backgroundColor = color;
            link.style.rotate = new Rotate(Angle.Radians(Mathf.Atan2(delta.y, delta.x)));
        }

        private sealed class Panel : VisualElement
        {
        }

        private static readonly StyleList<FilterFunction> Grayscale = CreateGrayscale();

        private static StyleList<FilterFunction> CreateGrayscale()
        {
            var filter = new FilterFunction(FilterFunctionType.Grayscale);
            filter.AddParameter(new FilterParameter(1f));
            return new System.Collections.Generic.List<FilterFunction> { filter };
        }

        internal void Art(Rect rect, Texture texture, Color tint, Rect? uv = null, bool grayscale = false)
        {
            Image image = Next<Image>(rect);
            image.scaleMode = ScaleMode.StretchToFill;
            image.image = texture;
            Rect region = uv ?? new Rect(0, 0, 1, 1);
            if (image.uv != region)
            {
                image.uv = region;
                // Changing only the atlas region can leave the previous mesh on screen.
                image.MarkDirtyRepaint();
            }
            image.tintColor = tint;
            // A reused image can change from a disabled spell to a normal icon.
            if (grayscale != (image.style.filter.value != null))
                image.style.filter = grayscale ? Grayscale : StyleKeyword.Null;
        }

        internal void FormationSymbol(Rect rect, int tile, Color tint) =>
            Art(rect, _formationArt ??= Load<Texture2D>("UI/Party/FormationArt"), tint, Game.UI.Party.FormationScreen.Tile(tile));

        private sealed class Route : VisualElement
        {
            public Vector2 Start, End;
            public float Unit;
            public bool Swap;

            public Route()
            {
                generateVisualContent += c =>
                {
                    if (Start != End)
                        Game.UI.Party.FormationScreen.PaintRoute(c.painter2D, Start, End, contentRect.center, Unit, Swap);
                };
            }
        }

        internal void FormationWheel(Rect rect, float unit, Vector2 start, Vector2 end, bool swap)
        {
            Art(rect, _formationWheel ??= Load<Texture2D>("UI/Party/FormationWheel"), Color.white);
            var route = Next<Route>(rect);
            if (route.Start != start - rect.position || route.End != end - rect.position || route.Unit != unit || route.Swap != swap)
            {
                route.Start = start - rect.position;
                route.End = end - rect.position;
                route.Unit = unit;
                route.Swap = swap;
                route.MarkDirtyRepaint();
            }
        }

        internal static int StatusCells(BattleState state) => state == BattleState.PoisonResist ? 2 : 1;

        // The first four rows follow the native HUD order, with a double cell for 避毒.
        // The last row contains only the characters that change in traditional Chinese.
        internal static Rect StatusUv(BattleState state, bool traditional)
        {
            int tile = state switch
            {
                BattleState.LuckIncrease when traditional => 20,
                BattleState.LuckDecrease when traditional => 21,
                BattleState.Chaos when traditional => 22,
                BattleState.Reflection when traditional => 23,
                BattleState.Invisible when traditional => 24,
                _ => System.Array.IndexOf(BattleHudLayout.SelectedEnemyStatusOrder, state)
            };
            return new Rect(tile % 5 / 5f, (4 - tile / 5) / 5f, StatusCells(state) / 5f, .2f);
        }

        internal void Status(Rect rect, BattleState state, bool traditional) =>
            Art(rect, _statuses, Color.white, StatusUv(state, traditional));

        internal void Spell(Rect rect, int tile, Color tint, bool grayscale = false)
        {
            var (texture, uv) = _spells.Get(tile);
            Art(rect, texture, tint, uv, grayscale);
        }

        // Matching blue and rose artwork occupies the upper and lower halves.
        internal void Lotus(Rect rect, float x, float y, float width, float height, Color? tint = null)
        {
#if PAL3A
            y += 1024;
#endif
            Art(rect, _lotus, tint ?? Color.white,
                new Rect(x / 2048, 1 - (y + height) / 2048, width / 2048, height / 2048));
        }

        // Static corner inlays are drawn once for each panel size.
        private sealed class Inlay : VisualElement
        {
            public Inlay()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                var pen = context.painter2D;
                pen.lineWidth = 1;
                pen.strokeColor = new Color32(255, 224, 171, 205);
                pen.fillColor = new Color32(255, 224, 171, 226);
                for (int i = 0; i < 4; i++)
                {
                    Vector2 P(float x, float y) => new(i % 2 == 0 ? x : contentRect.width - x,
                        i < 2 ? y : contentRect.height - y);

                    pen.BeginPath();
                    pen.MoveTo(P(1, 34));
                    pen.LineTo(P(1, 14));
                    pen.QuadraticCurveTo(P(12, 12), P(14, 1));
                    pen.LineTo(P(52, 1));
                    pen.Stroke();

                    pen.BeginPath();
                    pen.MoveTo(P(5, 23));
                    pen.QuadraticCurveTo(P(5, 5), P(32, 5));
                    pen.QuadraticCurveTo(P(14, 6), P(5, 23));
                    pen.Fill();

                    pen.BeginPath();
                    pen.MoveTo(P(1, 1));
                    pen.QuadraticCurveTo(P(3, 5), P(8, 6));
                    pen.LineTo(P(6, 8));
                    pen.QuadraticCurveTo(P(5, 3), P(1, 1));
                    pen.Fill();
                }
            }
        }

        internal void InlayBorder(Rect rect) => Next<Inlay>(rect);

        // The border repaints only when the plaque changes size or selection.
        private sealed class Filigree : VisualElement
        {
            internal bool Lit;

            public Filigree()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                var pen = context.painter2D;
                float w = contentRect.width / 34;
                float h = contentRect.height / 85;
                Color ink = Lit ? new Color32(255, 225, 161, 245) : new Color32(255, 246, 226, 160);
                pen.lineWidth = .82f * w;
                pen.strokeColor = ink;
                pen.fillColor = ink;
                for (int end = 0; end < 2; end++)
                {
                    Vector2 Point(float x, float y) => new((17 + x) * w, (end == 0 ? y : 85 - y) * h);

                    pen.BeginPath();
                    pen.MoveTo(Point(0, 4));
                    pen.LineTo(Point(2, 8));
                    pen.LineTo(Point(0, 11));
                    pen.LineTo(Point(-2, 8));
                    pen.ClosePath();
                    pen.Fill();

                    for (int side = -1; side <= 1; side += 2)
                    {
                        pen.BeginPath();
                        pen.MoveTo(Point(12 * side, 37));
                        pen.LineTo(Point(12 * side, 15));
                        pen.QuadraticCurveTo(Point(12 * side, 12), Point(9 * side, 12));
                        pen.QuadraticCurveTo(Point(5 * side, 12), Point(4 * side, 8));
                        pen.Stroke();

                        pen.BeginPath();
                        pen.MoveTo(Point(2 * side, 12));
                        pen.QuadraticCurveTo(Point(5 * side, 15), Point(9 * side, 14));
                        pen.QuadraticCurveTo(Point(6 * side, 16), Point(2 * side, 12));
                        pen.Fill();
                    }
                }
            }
        }

        internal void Nameplate(Rect rect, bool lit)
        {
            Lotus(rect, lit ? 672 : 788, 222, 108, 248);
            var trim = Next<Filigree>(rect);
            if (trim.Lit == lit)
                return;
            trim.Lit = lit;
            trim.MarkDirtyRepaint();
        }

        private static void AddQuad(MeshWriteData mesh, ushort i, Rect rect, Rect uv, Color32 tint)
        {
            AddQuad(mesh, i, rect.position, new Vector2(rect.width, 0), new Vector2(0, rect.height), uv, tint);
        }

        internal static void AddQuad(MeshWriteData mesh, ushort i, Vector2 origin, Vector2 across, Vector2 down, Rect uv, Color32 tint)
        {
            AddVertex(origin, uv.xMin, uv.yMax);
            AddVertex(origin + across, uv.xMax, uv.yMax);
            AddVertex(origin + down, uv.xMin, uv.yMin);
            AddVertex(origin + across + down, uv.xMax, uv.yMin);
            mesh.SetNextIndex(i);
            mesh.SetNextIndex((ushort)(i + 1));
            mesh.SetNextIndex((ushort)(i + 2));
            mesh.SetNextIndex((ushort)(i + 2));
            mesh.SetNextIndex((ushort)(i + 1));
            mesh.SetNextIndex((ushort)(i + 3));

            void AddVertex(Vector2 point, float u, float v)
            {
                mesh.SetNextVertex(new Vertex
                {
                    position = new Vector3(point.x, point.y, Vertex.nearZ),
                    uv = new Vector2(u, v),
                    tint = tint
                });
            }
        }

        // The white spark is shared. The equivalent slot in the rose atlas holds fan sectors.
        private static readonly Rect SparkUv = new(1180f / 2048, 1 - 800f / 2048, 136f / 2048, 180f / 2048);

        internal void Spark(Rect rect, Color tint) => Art(rect, _lotus, tint, SparkUv);

        internal void ExperienceFill(Rect rect, Color tint, float seconds, int column)
        {
            var fill = Next<ExperienceFlow>(rect);
            fill.Tint = tint;
            fill.Seconds = seconds + column * .19f;
            fill.Column = column;
            fill.MarkDirtyRepaint();
        }

        // The element spans only the earned portion. When a level rolls over the light
        // and its trail contract with the bar, without a separate animation clock.
        private sealed class ExperienceFlow : VisualElement
        {
            private static readonly Vector4[] Seeds = CreateSeeds();
            internal int Column;
            internal Color Tint;
            internal float Seconds;

            public ExperienceFlow()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                Rect bar = contentRect;
                MenuArt.Gradient(context, bar, Color.Lerp(Tint, Color.white, .45f),
                    Tint * new Color(1, .76f, .48f), true);
                if (bar.width < 8)
                    return;

                float phase = Mathf.Repeat(Seconds * .67f, 1);
                float strength = Mathf.Clamp01((bar.width - 8) / 36);
                float pulse = Mathf.Sin(phase * Mathf.PI) * strength;
                Vector2 head = new(bar.width * phase, bar.center.y);
                float room = Mathf.Min(head.x, bar.width - head.x);
                const float spacing = 11;
                // Include sparks drifting in from just beyond the moving tip.
                int count = Mathf.CeilToInt(bar.width / spacing) + 1;
                var lights = new MenuArt.Lights(context, 5 + 2 * count);
                lights.Add(head, Mathf.Min(42, room), 11, .72f * pulse, true);
                lights.Add(head, Mathf.Min(31, room), 3, pulse);
                lights.Star(head, Mathf.Min(7, room * .6f), pulse);

                // Anchor each spark to the track, so filling the bar doesn't drag every spark to the right.
                for (int i = 0; i < count; i++)
                {
                    int slot = (i * 7 + Column) % Seeds.Length;
                    Vector4 timing = Seeds[slot];
                    float cycle = Seconds * (.78f + .82f * timing.x) + timing.y;
                    Vector4 path = Seeds[(slot + 31 + (int)cycle) % Seeds.Length];
                    float age = Mathf.Clamp01((cycle % 1) / (.64f + .36f * path.w));
                    float arc = Mathf.Sin(age * Mathf.PI);
                    float drift = (path.z - .5f) * 17;
                    float x = (i + path.x) * spacing + drift * age + (timing.z - .5f) * 7 * arc;
                    float rise = Mathf.Lerp(age, MenuMotion.EaseOut(age), timing.w * .72f);
                    float y = bar.center.y - (7 + 8 * path.y) * rise;
                    float edge = Mathf.Clamp01((Mathf.Min(x, bar.width - x) - 1) / 4);
                    float alpha = arc * edge * strength;
                    float size = (.9f + 1.5f * timing.w) * (1 - .4f * age);
                    Vector2 point = new(x, y);
                    lights.Add(point, size * 2.3f, size * 2.3f, .6f * alpha, true);
                    lights.Add(point, size, size * 1.24f, alpha, tilt: -drift * .13f);
                }
            }

            // Stable across repaints and skips, with a different path on each rebirth.
            private static Vector4[] CreateSeeds()
            {
                var random = new System.Random(371);
                var seeds = new Vector4[127];
                for (int i = 0; i < seeds.Length; i++)
                    seeds[i] = new Vector4(Next(), Next(), Next(), Next());
                return seeds;

                float Next() => (float)random.NextDouble();
            }
        }

        internal void LevelUpFrame(Rect rect, float age)
        {
            // Trace the middle of the gold bevel, excluding the shadow and the lower lip.
            Rect panel = CardFrame(rect);
            float inset = panel.width * (12.5f / 256);
            Rect outline = new(panel.x + inset, rect.y + 1.5f, panel.width - 2 * inset, rect.height - 1);
            var frame = Next<LevelFrame>(outline);
            frame.Age = age;
            frame.MarkDirtyRepaint();
        }

        // Two sparks climb from the experience readout to the star above the portrait.
        // The result clock owns the entire effect, including skips and consecutive awards.
        private sealed class LevelFrame : VisualElement
        {
            public float Age;

            public LevelFrame()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                float mid = contentRect.width * .5f;
                const float bevel = 7;
                float half = mid - bevel;
                float height = contentRect.height;
                float length = half * 2 + height;
                float travel = Mathf.Clamp01(Age / .78f);
                // An initial rush up the sides, then a second push into the crest.
                float distance = length * (.78f * MenuMotion.Sweep(travel) + .22f * Mathf.SmoothStep(0, 1, (travel - .56f) / .44f));
                float flash = Mathf.SmoothStep(0, 1, (Age - .68f) / .1f) * Mathf.SmoothStep(1, 0, (Age - .78f) / .48f);
                float glow = .55f + .12f * Mathf.Sin(Age * 4) + .33f * flash;
                var pen = context.painter2D;
                pen.strokeColor = new Color(1, .8f, .4f, glow);
                pen.lineWidth = 1 + flash;
                pen.BeginPath();
                for (int side = -1; side <= 1; side += 2)
                {
                    pen.MoveTo(new Vector2(mid, height));
                    if (distance > half)
                        pen.LineTo(OnEdge(side, half));
                    if (distance > half + bevel)
                        pen.LineTo(OnEdge(side, half + bevel));
                    if (distance > half + height - bevel)
                        pen.LineTo(OnEdge(side, half + height - bevel));
                    if (distance > half + height)
                        pen.LineTo(OnEdge(side, half + height));
                    pen.LineTo(OnEdge(side, distance));
                }
                pen.Stroke();

                const int motes = 12;
                float trail = Mathf.SmoothStep(1, 0, (Age - .74f) / .22f);
                float flight = Mathf.Clamp01((Age - .78f) / .86f);
                int perSide = 6 + motes + (trail > 0 ? 3 + motes : 0) + (flight is > 0 and < 1 ? 4 : 0);
                var lights = new MenuArt.Lights(context, 2 * perSide + 4);
                for (int side = -1; side <= 1; side += 2)
                {
                    if (trail > 0)
                        lights.Star(OnEdge(side, distance), 13, trail);
                    if (flight is > 0 and < 1)
                    {
                        var wing = new Vector2(mid + side * half * MenuMotion.EaseOut(flight), -13 * Mathf.Sin(flight * Mathf.PI));
                        lights.Butterfly(wing, 14, flight * 19 + side, Mathf.Sin(flight * Mathf.PI));
                    }

                    for (int corner = 0; corner < 2; corner++)
                    {
                        float at = half + corner * height;
                        float hit = Mathf.Clamp01(1 - Mathf.Abs(distance - at) / 85);
                        lights.Star(OnEdge(side, at), 6 + 9 * hit, distance >= at ? glow + hit : 0);
                    }
                    for (int i = 0; i < motes; i++)
                    {
                        float u = (i + .5f) / motes;
                        if (trail > 0)
                        {
                            float d = distance - u * 106;
                            Vector2 tail = OnEdge(side, Mathf.Max(0, d));
                            bool vertical = d > half && d < half + height;
                            float alpha = d > 0 ? trail * (1 - u) : 0;
                            lights.Add(tail, vertical ? 6 : 18, vertical ? 18 : 6, .58f * alpha, true);
                        }

                        // Detached embers linger and rise along the illuminated border.
                        float phase = Mathf.Repeat(Age * .77f + i * .618f + side * .19f, 1);
                        float anchor = length * u;
                        Vector2 ember = OnEdge(side, anchor);
                        ember.x += side * Mathf.Sin(i * 13 + phase * 5) * 5;
                        ember.y -= MenuMotion.Sweep(phase) * 19;
                        float radius = 1.2f + 1.2f * Mathf.Sin(phase * Mathf.PI);
                        lights.Add(ember, radius, radius * 1.45f, Mathf.Sin(phase * Mathf.PI) * Mathf.Clamp01((distance - anchor) / 28));
                    }
                }
                var crest = new Vector2(mid, 0);
                lights.Add(crest, half, 13, .64f * flash, true);
                lights.Star(crest, 9 + 21 * flash, glow * travel);

                Vector2 OnEdge(int side, float d)
                {
                    float y = Mathf.Clamp(half + height - d, 0, height);
                    float x = Mathf.Min(half + bevel, Mathf.Min(d, length - d));
                    return new Vector2(mid + side * x, y);
                }
            }
        }

        // One mesh per illuminated region. Seeds stay fixed across repaints and never
        // consume the simulation's random stream.
        private sealed class Starlight : VisualElement
        {
            public Texture Atlas;
            public Color Tint;
            public float Age;
            public bool Burst;
            public bool Spray;

            public Starlight()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                if (Tint.a <= 0 || Atlas == null || Burst && Age >= 1)
                    return;
                int count = Burst ? 18 : 8;
                var mesh = context.Allocate(count * 8, count * 12, Atlas);
                for (int i = 0; i < count; i++)
                {
                    float seed = Mathf.Repeat(i * .618034f + .13f, 1);
                    float phase = Mathf.Repeat(i * .41421f, 1);
                    float t = Burst ? Mathf.Clamp01((Age - phase * .16f) * 1.2f)
                        : Mathf.Repeat(phase + Age * (.38f + seed * .39f), 1);
                    float lift = MenuMotion.EaseOut(t);
                    float angle = seed * Mathf.PI * 2;
                    float x = Burst ? .5f + .48f * Mathf.Cos(angle) * lift
                        : seed + .045f * Mathf.Sin(t * 5 + i);
                    float y = Burst ? .5f + .47f * Mathf.Sin(angle) * lift : 1 - MenuMotion.Sweep(t);
                    if (Spray)
                    {
                        // Sparks launch from the gauge pin and arc down under gravity.
                        x = .5f + (seed - .5f) * lift;
                        y = 1 - t * (1.2f + .78f * phase) + t * t;
                    }
                    Vector2 point = new(x * contentRect.width, y * contentRect.height);
                    float light = Mathf.Sin(t * Mathf.PI) * (.78f + .22f * Mathf.Cos(i + t * 14));
                    float size = (2 + phase * 3) * light * (Burst ? 1.14f : 1);
                    Color color = Tint;
                    color.a *= light * .42f;
                    AddQuad(mesh, (ushort)(i * 8), new Rect(point.x - size * 3, point.y - size * 3, size * 6, size * 6),
                        new Rect(1848f / 2048, 1 - 414f / 2048, 192f / 2048, 192f / 2048), color);
                    AddQuad(mesh, (ushort)(i * 8 + 4), new Rect(point.x - size, point.y - size * 1.4f, size * 2, size * 2.8f),
                        SparkUv, Color.Lerp(color, Color.white, .32f));
                }
            }
        }

        internal void Stars(Rect bounds, Color tint, float age, bool burst = false, bool spray = false)
        {
            var stars = Next<Starlight>(bounds);
            bool visible = tint.a > 0 && (!burst || age < 1);
            stars.style.opacity = visible ? 1 : 0;
            if (!visible)
                return;
            stars.Atlas = _lotus;
            stars.Tint = tint;
            stars.Age = age;
            stars.Burst = burst;
            stars.Spray = spray;
            stars.MarkDirtyRepaint();
        }

        // Each 256 x 376 atlas panel includes the shadow and lower lip. Narrow party columns
        // compress the whole panel horizontally, including the inset of the illuminated edge.
        private static Rect CardFrame(Rect card) => new(card.x - 7, card.y - 8, card.width + 14, card.height + 24);

        internal void CardBackground(Rect card)
        {
            float u = FieldHud.Palette == MenuPalette.Rose ? .5f : 0;
            Art(CardFrame(card), _resultCards ??= Load<Texture2D>("UI/BattleResultCards"), Color.white, new Rect(u, 0, .5f, 1));
        }

        // All bands sample one small copy of the already rendered battle, never another camera.
        private RenderTexture SoftScene()
        {
            if (_scene.image == null)
                return null;
            if (_sceneReduced)
                return _softScene;
            if (_softScene == null)
            {
                _softScene = new RenderTexture(48, 27, 0)
                {
                    name = "Pal3 Battle backdrop",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }
            var active = RenderTexture.active;
            var first = RenderTexture.GetTemporary(192, 108);
            var second = RenderTexture.GetTemporary(96, 54);
            first.filterMode = second.filterMode = FilterMode.Bilinear;
            Graphics.Blit(_scene.image, first);
            Graphics.Blit(first, second);
            Graphics.Blit(second, _softScene);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(second);
            RenderTexture.ReleaseTemporary(first);
            _sceneReduced = true;
            return _softScene;
        }

        private sealed class Band : VisualElement
        {
            internal Texture Scene;
            internal Rect UV;
            internal Color Edge;
            internal float TopFade;
            internal float SideFade;
            internal bool RightOnly;

            public Band()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext c)
            {
                Rect r = contentRect;
                SceneWash.Draw(c, r, Scene, UV, topFade: TopFade, sideFade: SideFade, rightOnly: RightOnly);
                if (Edge.a == 0)
                    return;
                for (int i = 0; i < 2; i++)
                {
                    float y = i * r.height;
                    float half = r.width * .5f;
                    MenuArt.Gradient(c, new Rect(0, y, half, 1), Color.clear, Edge);
                    MenuArt.Gradient(c, new Rect(half, y, half, 1), Edge, Color.clear);
                }
            }
        }

        internal void Backdrop(Rect rect, float sideFade, float topFade = 0, bool rightOnly = false, Color edge = default)
        {
            var band = Next<Band>(rect);
            var scene = SoftScene();
            Rect frame = _viewport.Viewport;
            Rect uv = new((_viewport.ToViewport(rect.position) - frame.position) / frame.size,
                rect.size * _viewport.Scale / frame.size);
            if (band.Scene == scene && band.UV == uv && band.Edge == edge &&
                band.TopFade == topFade && band.SideFade == sideFade && band.RightOnly == rightOnly)
                return;
            band.Scene = scene;
            band.UV = uv;
            band.Edge = edge;
            band.TopFade = topFade;
            band.SideFade = sideFade;
            band.RightOnly = rightOnly;
            band.MarkDirtyRepaint();
        }

        internal void Ribbon(Rect rect, Color edge, float scale = 1)
        {
            Backdrop(rect, .2f, edge: edge);
            float inset = rect.width * .27f * .74f;
            Vector2 size = new Vector2(12, 16) * scale;
            Spark(new Rect(new Vector2(rect.x + inset, rect.center.y) - size * .5f, size), edge);
            Spark(new Rect(new Vector2(rect.xMax - inset, rect.center.y) - size * .5f, size), edge);
        }

        // One retained mesh per readout, so rolling through 1000/999 never shifts the rest of the HUD.
        private sealed class VitalDigits : VisualElement
        {
            internal Texture Atlas;
            internal int Value;
            internal Color Tint;

            public VitalDigits()
            {
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext context)
            {
                int count = 1;
                for (int n = Value; n >= 10; n /= 10)
                    count++;
                var mesh = context.Allocate(count * 4, count * 6, Atlas);
                // The 1024 x 128 strip has ten 96 x 128 cells, with a small transparent gutter.
                float width = Mathf.Min(contentRect.height * .75f, contentRect.width / count);
                float advance = width * .9f;
                float right = contentRect.xMax + width * .05f;
                int remaining = Value;
                for (ushort i = 0; i < count * 4; i += 4)
                {
                    float u = remaining % 10 * (96f / 1024);
                    remaining /= 10;
                    AddQuad(mesh, i, new Rect(right - width, 0, width, contentRect.height), new Rect(u, 0, 96f / 1024, 1), Tint);
                    right -= advance;
                }
            }
        }

        internal void Vital(Rect rect, int value, Color tint)
        {
            var digits = Next<VitalDigits>(rect);
            if (digits.Atlas == _digits && digits.Value == value && digits.Tint == tint)
                return;
            digits.Atlas = _digits;
            digits.Value = value;
            digits.Tint = tint;
            digits.MarkDirtyRepaint();
        }

#if PAL3
        internal const float SwordGuard = .77f;

        internal void SwordCharge(Rect fill, float tip, Color color)
        {
            // Use the brush centre for the shaft and the fading half for the point.
            float level = fill.y;
            float shoulder = tip + fill.width * .65f;
            if (level < shoulder)
            {
                float cap = shoulder - level;
                Art(new Rect(fill.x, level, fill.width, cap), _brush, color,
                    new Rect(.875f, .875f, .125f, .125f * cap / (shoulder - tip)));
                fill.yMin = shoulder;
            }
            Art(fill, _brush, color, new Rect(.875f, .865f, .125f, .02f));
            if (level > tip)
                Art(new Rect(fill.center.x - 12, level - 1.5f, 24, 3), _brush, Color.white,
                    new Rect(.875f, .75f, .125f, .25f));
        }

        // One retained element draws the whole charged sword effect using the brush atlas glow.
        private sealed class SwordLight : VisualElement
        {
            private const int Streams = 5;
            private const int TrailSteps = 10;
            private readonly Spark[] _sparks = new Spark[18];
            private readonly System.Random _random = new();
            private Texture2D _atlas;
            private float _time;
            private bool _focused;

            private struct Spark
            {
                internal float Born;
                internal float Life;
                internal float Side;
                internal float Bend;
                internal float Lift;
                internal float Size;
                internal Color Color;
            }

            public SwordLight()
            {
                generateVisualContent += Paint;
            }

            internal void Advance(Texture2D atlas, bool focused)
            {
                _atlas = atlas;
                _time = Time.unscaledTime;
                _focused = focused;
                for (int i = 0; i < _sparks.Length; i++)
                {
                    ref Spark spark = ref _sparks[i];
                    if (_time - spark.Born < spark.Life)
                        continue;

                    bool stream = i < Streams;
                    bool initial = spark.Life == 0;
                    spark.Life = stream ? Range(.78f, 1.6f) : Range(.55f, 1.35f);
                    spark.Born = initial ? _time - Range(0, spark.Life) : _time;
                    spark.Side = (_random.Next(2) == 0 ? -1 : 1) * Range(8, 19);
                    spark.Bend = Range(-6, 6);
                    spark.Lift = Range(18, 71);
                    spark.Size = stream ? Range(1.3f, 2.3f) : Range(.7f, 1.55f);
                    spark.Color = Color.Lerp(new Color(.74f, .4f, 1), new Color(.35f, .92f, 1), Range(0, 1));
                }
                MarkDirtyRepaint();
            }

            private float Range(float low, float high) => Mathf.Lerp(low, high, (float)_random.NextDouble());

            private void Paint(MeshGenerationContext context)
            {
                int quads = 6 + 2 * 3 + _sparks.Length * 2 + Streams * TrailSteps;
                if (_focused)
                    quads += Streams * 2;
                var mesh = context.Allocate(quads * 4, quads * 6, _atlas);
                ushort index = 0;
                Vector2 tip = new(contentRect.center.x, 2);
                Vector2 guard = new(tip.x, contentRect.height * SwordGuard);
                float flare = 0;
                for (int i = 0; i < _sparks.Length; i++)
                {
                    Spark s = _sparks[i];
                    float age = Mathf.Clamp01((_time - s.Born) / s.Life);
                    float size = s.Size * (_focused ? 1.5f : 1);
                    Vector2 point;
                    float light;
                    if (i < Streams)
                    {
                        // Accelerate off the guard. Earlier samples form a tapered curved wake.
                        float u = age * (.32f + .68f * age);
                        light = Mathf.SmoothStep(0, 1, age * 5) * Mathf.SmoothStep(0, 1, (1 - age) * 7);
                        flare = Mathf.Max(flare, light * Mathf.SmoothStep(0, 1, (u - .62f) * 3));
                        point = default;
                        for (int j = 0; j < TrailSteps; j++)
                        {
                            float a = (j + 1f) / TrailSteps;
                            float p = Mathf.Max(0, u - (1 - a) * (_focused ? .14f + .19f * u : .06f + .14f * u));
                            point = Vector2.Lerp(guard, tip, p);
                            point.x += Mathf.Sin(Mathf.PI * p) * (s.Side + s.Bend * (1 - 2 * p));
                            float r = size * (.42f + a);
                            Glow(point, r, r * 1.6f, s.Color, light * a * .76f);
                        }
                    }
                    else
                    {
                        // Loose flecks shed from the guard, slowing as they rise.
                        float lift = age * (2 - age);
                        point = guard + new Vector2(s.Side * (.4f + .72f * lift) + s.Bend * Mathf.Sin(age * 5), -s.Lift * lift);
                        light = Mathf.Sin(age * Mathf.PI) * (.75f + .25f * Mathf.Cos(age * 15 + i));
                    }
                    Glow(point, size * 3, size * 3, s.Color, .52f * light);
                    Glow(point, size, size * 1.55f, Color.white, light);
                    if (_focused && i < Streams)
                    {
                        Glow(point, size * 2.4f, .85f, Color.white, light);
                        Glow(point, .85f, size * 3.2f, Color.white, light);
                    }
                }

                float breath = .72f + .21f * Mathf.Sin(_time * 3.7f) + .07f * Mathf.Sin(_time * 8.3f);
                // Two glints climb the blade edges together and meet at the point.
                float travel = Mathf.Repeat(_time * .72f, 1);
                float shine = Mathf.Sin(Mathf.PI * travel);
                Vector2 edge = Vector2.Lerp(guard, tip, travel);
                float offset = contentRect.width * .14f * Mathf.Clamp01((1 - travel) * 7);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 point = edge + Vector2.right * (offset * side);
                    Glow(point, 4, 32, new Color(.38f, .72f, 1), shine);
                    Glow(point, 1.3f, 18, Color.white, shine);
                    Glow(point, 3, 1.5f, Color.white, shine);
                }
                Glow(guard, 11, 10, new Color(.74f, .36f, 1), breath);
                Glow(guard, 7, 1.3f, Color.white, breath);
                Glow(guard, 2.5f, 3.5f, Color.white, breath);
                Glow(tip, 9, 12, new Color(.47f, .87f, 1), .27f + .56f * flare);
                Glow(tip, 4 + 9 * flare, 1, Color.white, .3f + .7f * flare);
                Glow(tip, 1.2f, 4 + 5 * flare, Color.white, .5f + .5f * flare);

                void Glow(Vector2 center, float x, float y, Color color, float alpha)
                {
                    color.a = Mathf.Clamp01(_focused ? alpha * 1.35f : alpha);
                    AddQuad(mesh, index, new Rect(center.x - x, center.y - y, x * 2, y * 2),
                        new Rect(.875f, .75f, .125f, .25f), color);
                    index += 4;
                }
            }
        }

        internal void SwordGlow(Rect bar, bool focused) => Next<SwordLight>(bar).Advance(_brush, focused);
#endif

        // Digits always show the current value. Only the brush and light animate.
        private sealed class VitalBar : VisualElement
        {
            private string _actor;
            private Texture2D _atlas;
            private int _slot;
            private Color _ink;
            private float _fill;
            private float _front;
            private float _velocity;
            private float _progress;
            private float _pulse;

            public VitalBar()
            {
                generateVisualContent += Paint;
            }

            internal void UpdateValue(Texture2D atlas, string actor, int slot, Color ink, float fill, bool critical)
            {
                float pulse = critical ? .5f + .5f * Mathf.Sin(Time.unscaledTime * 5) : 0;
                if (_actor != actor || _slot != slot || _atlas != atlas)
                {
                    _actor = actor;
                    _atlas = atlas;
                    _slot = slot;
                    _ink = ink;
                    _front = _fill = fill;
                    _velocity = 0;
                    _progress = 1;
                }
                else if (_fill != fill || _progress < 1)
                {
                    if (_fill != fill)
                    {
                        if (fill > _fill && _progress < 1 && _front <= _fill)
                        {
                            // Chain heals without stopping the brush or blinking the glow.
                            _progress = Mathf.Min(.25f, Mathf.Min(_progress, 1 - _progress));
                        }
                        else
                        {
                            _front = _fill;
                            _velocity = 0;
                            _progress = 0;
                        }
                        _fill = fill;
                    }

                    bool hit = _front > _fill;
                    float dt = Time.unscaledDeltaTime;
                    _progress = Mathf.Min(1, _progress + dt / (hit ? .42f : .56f));
                    // Hold the old ink for the first 55 ms of a hit. Heals rise immediately.
                    if (!hit || _progress > .13f)
                        _front = Mathf.SmoothDamp(_front, _fill, ref _velocity, hit ? .075f : .105f, Mathf.Infinity, dt);
                    if (_progress >= 1)
                        _front = _fill;
                }
                else if (pulse == _pulse)
                    return;
                _pulse = pulse;
                MarkDirtyRepaint();
            }

            private void Paint(MeshGenerationContext context)
            {
                // Atlas rows hold the three strokes and empty track. The last column holds glow, splatter and a fading trail.
                Rect track = contentRect;
                float h = track.height;
                float inset = Mathf.Min(track.width, h * (_slot == 0 ? .9f : 1.08f));
                bool hit = _front > _fill;
                float front = Mathf.Lerp(inset, track.width, _front);
                float end = hit ? Mathf.Lerp(inset, track.width, _fill) : front;
                int quads = 1 + (_fill > 0 ? 1 : 0) + (_pulse > 0 ? 1 : 0) + (_progress < 1 ? 3 : 0);
                var mesh = context.Allocate(quads * 4, quads * 6, _atlas);
                ushort index = 0;
                Stamp(track, 3, FieldHud.Palette == MenuPalette.Rose ? new Color32(192, 113, 133, 240) : new Color32(98, 126, 157, 240));
                if (_fill > 0)
                    Stamp(new Rect(0, 0, end, h), _slot, _slot == 0 ? FieldHud.HealthTint(_fill) : Color.white);
                if (_pulse > 0)
                    Stamp(new Rect(end - 2 * h, -h * .4f, 4 * h, h * 1.8f), 0, new Color(1, .19f, .09f, .58f * _pulse), true);
                if (_progress < 1)
                {
                    float t = _progress;
                    float fade = hit ? 1 - Mathf.SmoothStep(0, 1, t) :
                        Mathf.SmoothStep(0, 1, Mathf.Min(t, 1 - t) * 4);
                    Color flash = _ink;
                    flash.a = fade;
                    float tail = hit ? end : Mathf.Max(inset, end - 2.6f * h * fade);
                    Stamp(new Rect(tail, 0, front - tail, h), 2, flash, true);
                    float radius = h * (.6f + .65f * fade);
                    Stamp(new Rect(end - radius, h * .5f - radius, radius * 2, radius * 2), 0, flash, true);
                    float spread = h * (hit ? 3 - 2 * Mathf.Pow(1 - t, 3) : 2.6f - 1.8f * Mathf.SmoothStep(0, 1, t));
                    Stamp(new Rect(end - spread, h * .5f - spread * .65f, spread * 2, spread * 1.3f), 1, flash, true);
                }

                void Stamp(Rect rect, int row, Color tint, bool effect = false)
                {
                    Rect uv = new Rect(effect ? .875f : 0, .75f - row * .25f, effect ? .125f : .875f, .25f);
                    AddQuad(mesh, index, rect, uv, tint);
                    index += 4;
                }
            }
        }

        internal void Gauge(Rect rect, string actor, int slot, Color ink, float fill, bool critical)
        {
            Next<VitalBar>(rect).UpdateValue(_brush, actor, slot, ink, fill, critical);
        }

        private sealed class Wash : VisualElement
        {
            internal Color Start;
            internal Color End;
            internal bool Vertical;

            public Wash()
            {
                generateVisualContent += c => MenuArt.Gradient(c, contentRect, Start, End, Vertical);
            }
        }

        internal void Gradient(Rect rect, Color start, Color end, bool vertical = false)
        {
            var wash = Next<Wash>(rect);
            if (wash.Start == start && wash.End == end && wash.Vertical == vertical)
                return;
            wash.Start = start;
            wash.End = end;
            wash.Vertical = vertical;
            wash.MarkDirtyRepaint();
        }

        private sealed class Portrait : VisualElement
        {
            internal Texture Source;
            internal Color Tint;

            public Portrait()
            {
                usageHints = UsageHints.DynamicTransform;
                generateVisualContent += c => MenuArt.DrawPortrait(c, Source, new Rect(0, 0, 1, .57f), Tint);
            }
        }

        internal void Face(Rect rect, Texture texture, float opacity = 1, Color? tint = null)
        {
            var face = Next<Portrait>(rect);
            face.style.opacity = opacity;
            var color = tint ?? Color.white;
            if (face.Source == texture && face.Tint == color)
                return;
            face.Source = texture;
            face.Tint = color;
            face.MarkDirtyRepaint();
        }
    }
}
