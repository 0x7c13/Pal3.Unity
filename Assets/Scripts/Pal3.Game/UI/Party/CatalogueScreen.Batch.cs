// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using UnityEngine;
    using UnityEngine.UIElements;
    using static ExhibitLight;

    internal sealed partial class CatalogueScreen
    {
        // The first page is ordered newest first. Land in reverse so the last
        // and brightest pulse always picks out the model waiting on the stage.
        private const float LaunchAt = 2.43f;
        private const float Wave = .72f;
        private const float LastImpact = LaunchAt + Wave + FlightTime;
        private int _batchCount;
        private float _batchTime;
        private VisualElement _ensemble;
        private VisualElement _caption;
        private VisualElement _sparks;
        private Image[] _batchIcons;
        private Exhibit[] _exhibits;

        private bool Batch => _batchCount > 1;

        private sealed class Exhibit
        {
            internal VisualElement Root;
            internal VisualElement Rings;
            internal Image Face;
            internal Image Edge;
            internal Vector2 Origin;
        }

        private float Launch(int i) => LaunchAt + Wave * (1 - i / (float)(_batchIcons.Length - 1));

        private Vector2 Star(int i)
        {
            float x = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1);
            if (_batchIcons.Length % 2 == 0)
                x += .5f;
            float span = Mathf.Min(_bounds.width * .72f, 700 * U);
            float dx = x * Mathf.Min(95 * U, span / (_batchIcons.Length - 1));
            return new Vector2(_bounds.width * .5f + dx, _bounds.height * .202f + Mathf.Abs(dx) * .24f);
        }

        private void BuildBatch()
        {
            float w = _bounds.width;
            float h = _bounds.height;
            float u = Mathf.Min(w / 1360, U);
            _ensemble = HitBox(_body, new Rect(0, 0, w, h), ActionId.Skip, style: null);
            _caption = Box(_ensemble, new Rect(0, 0, w, h));
            float y = h * .084f;
            Center(_caption, T("新  收  录", "新  收  錄"), w / 2, y, w, 54 * U, 1.48f, "collection-banner");
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Diamond(_caption, w / 2 + sign * 111 * U, y, 10 * U, Gold);
                Box(_caption, new Rect(w / 2 + (sign < 0 ? -222 : 129) * U, y, 93 * U, 1), "underline");
            }
            string unit = Monster ? T("位妖灵", "位妖靈") : _hall == 1 ? T("件尸块", "件屍塊") : T("件宝物", "件寶物");
            string number = _batchCount <= 10 ? "零一二三四五六七八九十"[_batchCount].ToString() : _batchCount.ToString();
            Center(_caption, $"{number} {unit}", w / 2, y + 69 * U, w, 86 * U, 2.55f, "collection-banner");
            Center(_caption, T("轻触或确认跳过", "輕觸或確認跳過"), w / 2, h - 42 * U, w, 68 * U, 1, "muted");

            _batchIcons = new Image[Mathf.Min(PerPage, _batchCount)];
            for (int i = 0; i < _batchIcons.Length; i++)
            {
                _batchIcons[i] = _tiles[i].Q<Image>("miniature");
                _batchIcons[i].tintColor = new Color32(14, 17, 22, 190);
            }

            // Borrow the visible grid's textures. No additional model cameras or
            // off-page loads, even for a save with the entire catalogue pending.
            int n = Mathf.Min(_portrait ? 3 : 5, _batchCount);
            _exhibits = new Exhibit[n];
            for (int i = n - 1; i >= 0; i--)
            {
                float rank = (i + 1) / 2;
                float lane = (i % 2 == 0 ? 1 : -1) * rank;
                if (n % 2 == 0)
                    lane += .5f;
                float step = _portrait ? w / (n + .3f) : (n > 3 ? 275 : 335) * u;
                float size = _portrait ? step * 1.25f : (n > 3 ? 427 : 480) * u;
                size *= 1 - Mathf.Abs(lane) * .16f;
                Vector2 pos = new(w * .5f + lane * step, h * .52f - Mathf.Abs(lane) * 45 * u);
                float r = size * .5f;
                var root = Box(_ensemble, new Rect(pos.x - r, pos.y - r, size, size));
                var rings = Box(root, new Rect(0, 0, size, size));
                StageArt(rings, "Glow", r, r, size * 1.32f, Amber).style.opacity = .29f;
                StageArt(rings, "Halo", r, r, size * 1.11f, Gold).style.opacity = .69f;
                var pool = StageArt(rings, "Pool", r, size * .89f, size, Gold);
                pool.style.scale = new Scale(new Vector2(1, .18f));
                Diamond(rings, r, .017f * size, 10 * U, Gold);
                float side = size * (Monster ? 1 : .62f);
                if (i == 0 && _model != null)
                    side *= 1.28f;
                var frame = new Rect(r - side / 2, r - side / 2, side, side);
                _exhibits[i] = new Exhibit
                {
                    Root = root,
                    Origin = pos,
                    Rings = rings,
                    Face = Add(root, new Image(), frame),
                    Edge = Add(root, new Image(), frame)
                };
            }
            _sparks = Box(_ensemble, new Rect(0, 0, w, h));
            _sparks.generateVisualContent += DrawBatch;
            _stage.style.opacity = .56f;
            _header.style.opacity = _footer.style.opacity = 0;
            _figure.style.opacity = _grid.style.opacity = _info.style.opacity = 0;
        }

        private void TickBatch(float dt)
        {
            RevealAudio(_batchTime, _batchTime + dt);
            if (_batchTime < LaunchAt && _batchTime + dt >= LaunchAt)
                UiSound.Play(UiEffect.Seal);
            _batchTime += dt;
            float t = _batchTime;
            if (t > LastImpact + .42f)
            {
                EndBatch();
                return;
            }
            float show = Mathf.SmoothStep(0, 1, (t - 2.25f) / .48f);
            _header.style.opacity = _grid.style.opacity = _info.style.opacity = _footer.style.opacity = show;
            _grid.style.translate = new Translate(-64 * _u * (1 - show), 0);
            _info.style.translate = new Translate(64 * _u * (1 - show), 0);
            _caption.style.opacity = Mathf.SmoothStep(0, 1, t / .42f) * (1 - show);
            _stage.style.opacity = .56f + .44f * show;
            RotateStage(Ease(t / LastImpact));
            if (_model != null && (_figure.image == null || show > 0 && _stageTime >= _nextFrame))
                RenderModel(_stageTime, -1, 1, 0);
            _figure.style.opacity = show;
            if (Monster)
                _figure.style.translate = new Translate(0, _floorOffset);

            for (int i = 0; i < _exhibits.Length; i++)
            {
                var e = _exhibits[i];
                if (e.Root.parent == null)
                    continue;
                float gather = Mathf.SmoothStep(0, 1, (t - 1.98f - i * .034f) / .43f);
                if (gather >= 1)
                {
                    ReleaseTrace(e.Edge);
                    e.Root.RemoveFromHierarchy();
                    continue;
                }
                var icon = _batchIcons[i];
                Texture source = i == 0 && _figure.image != null ? _figure.image : icon.image;
                if (e.Edge.image == null && source != null)
                {
                    e.Face.image = source;
                    e.Face.tintColor = new Color(.68f, .65f, .61f);
                    if (!ResizePending)
                        e.Edge.image = Trace(source, i == 0 ? 512 : 256);
                }
                else if (icon.ClassListContains("missing-model") && e.Face.childCount == 0)
                    ItemPlaceholder(e.Face);

                float enter = Ease((t - .23f - i * .135f) / .68f);
                Vector2 offset = (Star(i) - e.Origin) * gather;
                float hover = 6 * U * Mathf.Sin(t * 3 + i);
                e.Root.style.translate = new Translate(offset.x, offset.y + (hover + 52 * U * (1 - enter)) * (1 - gather));
                e.Root.style.scale = new Scale(Vector2.one * (.58f + .42f * enter) * (1 - .97f * gather));
                e.Root.style.opacity = enter * Mathf.Clamp01(5 * (1 - gather));
                e.Face.style.opacity = .96f * enter;
                e.Rings.style.opacity = 1 - gather;
                e.Rings.style.rotate = new Rotate(new Angle(2.5f * Mathf.Sin(t * 2 + i)));
            }

            int landed = 0;
            for (int i = 0; i < _batchIcons.Length; i++)
            {
                if (t < Launch(i) + FlightTime)
                    continue;
                _batchIcons[i].tintColor = Color.white;
                landed++;
            }
            int count = _counts[_hall] - _batchCount + Mathf.RoundToInt(_batchCount * (landed / (float)_batchIcons.Length));
            if (_totalLabel != null && count != _displayed)
                ShowTotal(count);
            _sparks.MarkDirtyRepaint();
        }

        private void DrawBatch(MeshGenerationContext context)
        {
            float t = _batchTime;
            if (t < 2.5f)
                DrawSilk(context, t);
            if (t < 2.85f)
            {
                const int count = 132;
                var dust = new Lights(context, _aura.image, count);
                for (int i = 0; i < count; i++)
                {
                    Vector2 target = _exhibits[i % _exhibits.Length].Origin;
                    float p = Mathf.Clamp01((t - Seed(i, 83) * .98f) / 1.82f);
                    float angle = 2.4f * i + p * 2.7f;
                    float radius = (1 - Ease(p * .66f)) * (100 + Seed(i, 29) * 220) * U;
                    Vector2 at = target + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    at.y += (1 - p) * 170 * U;
                    dust.Spark(at, U * (1.7f + Seed(i, 43) * 3), Mathf.Sin(Mathf.PI * p));
                }
            }

            if (t < 2.1f)
                return;
            var stars = new Lights(context, _aura.image, _batchIcons.Length);
            for (int i = 0; i < _batchIcons.Length; i++)
            {
                float flight = t - Launch(i);
                float opacity = Mathf.SmoothStep(0, 1, (t - 2.1f - i * .02f) / .3f) * Mathf.Clamp01(1 - flight * 5);
                Vector2 start = Star(i);
                stars.Spark(start, (9 + 3 * Mathf.Sin(t * 10 + i)) * U, opacity);
                DrawComet(context, start, _tiles[i], flight);
            }
        }

        // Two tapered threads sweep beneath the group and meet as the seals close.
        private void DrawSilk(MeshGenerationContext context, float t)
        {
            const int steps = 64;
            float fade = Mathf.Sin(Mathf.PI * t / 2.5f);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                for (int n = 0; n < 3; n++)
                {
                    var line = new LightStrip(context, steps);
                    for (int i = 0; i <= steps; i++)
                    {
                        float q = i / (float)steps;
                        float a = Mathf.Lerp(Mathf.Max(0, t / 2.5f * 1.6f - .6f), Mathf.Min(1, t / 2.28f), q);
                        float x = .5f + sign * (.47f - .48f * a);
                        float y = .56f + .215f * a + .02f * Mathf.Sin(13 * a + n * .58f);
                        y -= .51f * Mathf.SmoothStep(0, 1, (a - .90f) / .10f);
                        Color color = n == 0 ? Silk : Gold;
                        color.a = fade * q * (n == 0 ? .93f : .48f);
                        line.Add(new Vector2(x * _bounds.width, y * _bounds.height), U * (n == 0 ? 2 : 1.1f), color);
                    }
                }
            }
        }

        private void ReleaseBatch()
        {
            if (_exhibits == null)
                return;
            foreach (var e in _exhibits)
                ReleaseTrace(e.Edge);
            _exhibits = null;
            _batchIcons = null;
            _ensemble.RemoveFromHierarchy();
            _ensemble = null;
            _caption = _sparks = null;
        }

        private void EndBatch()
        {
            ResetInput();
            _book.MarkPresented(_hall);
            foreach (var entry in _recent)
                entry.Pending = false;
            foreach (var icon in _batchIcons)
                icon.tintColor = Color.white;
            ReleaseBatch();
            _batchTime = 0;
            _batchCount = 0;
            _viewAt = _stageTime + .42f;
            _start = Mathf.Min(_start, _stageTime - .42f);
            _stage.style.opacity = _figure.style.opacity = 1;
            _grid.style.opacity = _info.style.opacity = 1;
            _grid.style.translate = _info.style.translate = Translate.None();
            SetPanelsEnabled(true);
            Navigation();
        }
    }
}
