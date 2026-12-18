// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using UnityEngine;
    using UnityEngine.UI;

    // MagicUI::SetParEffect (PAL3A 0x48A949) seeds eight pairs of rising and falling sparks.
    // One non-interactive mesh per portrait keeps the effect tied to the current target page.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class NativeRecoverySparks : MaskableGraphic
    {
        private struct Spark
        {
            internal float X, Y, Dx, Dy, Gx, Gy;
            internal Color32 Tint;
        }

        private readonly Spark[] _sparks = new Spark[16];
        private System.Random _random;
        private Texture _texture;
        private Vector4 _uv;
        private double _start;
        private int _frame;

        public override Texture mainTexture => _texture;

        internal static void Play(NativeMenuView view, Rect bounds, int actor)
        {
            Sprite sprite = view.Art.Get(@"ui\GameMainUI\Par_Effect\spark.tga");
            Material additive = Resources.Load<Material>("UI/Pal3NativeUiAdditive");
            if (sprite == null || additive == null)
                return;

            var effect = view.Rect("Recovery sparks " + actor, bounds).gameObject.AddComponent<NativeRecoverySparks>();
            effect.raycastTarget = false;
            effect._texture = sprite.texture;
            effect._uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
            effect.material = additive;
            effect.Initialize(unchecked(Environment.TickCount * 31 + actor));
        }

        private void Initialize(int seed)
        {
            _start = Time.unscaledTimeAsDouble;
            _random = new System.Random(seed);
            for (int i = 0; i < _sparks.Length; i += 2)
            {
                _sparks[i] = new Spark
                {
                    X = rectTransform.rect.center.x,
                    Dx = _random.Next(1, 3),
                    Dy = _random.Next(1, 3),
                    Gx = _random.Next(2, 4),
                    Gy = _random.Next(2, 4),
                    Tint = new Color32((byte)_random.Next(219, 229), (byte)_random.Next(36, 46),
                        unchecked((byte)_random.Next(252, 262)), 255)
                };
                _sparks[i + 1] = _sparks[i];
            }
        }

        private void Update()
        {
            int frame = (int)((Time.unscaledTimeAsDouble - _start) * 60);
            if (frame <= _frame)
                return;

            Rect bounds = rectTransform.rect;
            while (_frame < frame)
            {
                _frame++;
                bool active = false;
                for (int i = 0; i < _sparks.Length; i++)
                {
                    ref Spark spark = ref _sparks[i];
                    if (spark.Tint.a == 0)
                        continue;
                    bool rising = (i & 1) == 0;
                    spark.X += rising ? spark.Dx : _random.Next(-(int)spark.Dx, (int)spark.Dx);
                    spark.Dx += rising ? spark.Gx * .5f : spark.Gx;
                    if (spark.X < bounds.xMin || spark.X > bounds.xMax)
                        spark.X = bounds.xMin + _random.Next((int)bounds.width);
                    spark.Y = rising ? bounds.height - spark.Dy : spark.Y + spark.Dy;
                    spark.Dy = rising ? spark.Dy + spark.Gy * .5f : (spark.Dy + spark.Gy) * .5f;
                    bool finished = rising ? spark.Y <= 16 : spark.Y >= bounds.height - 16;
                    spark.Tint.a = finished ? (byte)0 : (byte)Math.Max(0, spark.Tint.a - 2);
                    active |= spark.Tint.a != 0;
                }
                if (!active)
                {
                    enabled = false;
                    return;
                }
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            // The canvas may rebuild before the first simulation step places the pairs.
            if (_frame == 0)
                return;
            foreach (Spark spark in _sparks)
            {
                if (spark.Tint.a == 0)
                    continue;
                int first = mesh.currentVertCount;
                float x = spark.X;
                float y = -spark.Y;
                mesh.AddVert(new Vector2(x - 16, y - 16), spark.Tint, new Vector2(_uv.x, _uv.y));
                mesh.AddVert(new Vector2(x - 16, y + 16), spark.Tint, new Vector2(_uv.x, _uv.w));
                mesh.AddVert(new Vector2(x + 16, y + 16), spark.Tint, new Vector2(_uv.z, _uv.w));
                mesh.AddVert(new Vector2(x + 16, y - 16), spark.Tint, new Vector2(_uv.z, _uv.y));
                mesh.AddTriangle(first, first + 1, first + 2);
                mesh.AddTriangle(first, first + 2, first + 3);
            }
        }
    }
}
