// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.UI;

    /// <summary>
    /// The original PAL3A dialogue window is one picture for an 800 pixel screen (dlg.tga) and
    /// another for 1024 pixels (dlg1024.tga). The second repeats the flower pattern every 221
    /// pixels, so a wider window repeats it again at its native size. One unit is one source pixel.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class DialogueWindowGraphic : MaskableGraphic
    {
        internal const float SourceHeight = 128f;
        internal const float NarrowWidth = 800f;

        // The rounded ends with their corner vines keep their shape in a taller window.
        internal const float EndWidth = 96f;
        private const float EndStretchRow = 66f;
        private const float RimHeight = 5f;

        // Columns of dlg1024.tga. Every joint is on a column without any pattern.
        internal const float PatternStart = 582f;
        internal const float PatternWidth = 221f;
        private const float RightStart = PatternStart + PatternWidth;
        private const float RightEndStart = 928f;
        private const float RightWidth = 221f;
        private const float PlainColumn = 785f;

        // Released screenshots show 4% of the scene through a picture that is 80% opaque:
        // the original draws the window twice while it shows text.
        private const int Layers = 2;

        private static readonly Color32 MissingArtColor = new(0, 12, 31, 204);

        internal readonly struct Column
        {
            internal readonly float Left;
            internal readonly float Right;
            internal readonly float SourceLeft;
            internal readonly float SourceRight;
            internal readonly bool IsEnd;

            internal Column(float left, float right, float sourceLeft, float sourceRight, bool isEnd)
            {
                Left = left;
                Right = right;
                SourceLeft = sourceLeft;
                SourceRight = sourceRight;
                IsEnd = isEnd;
            }
        }

        private readonly List<Column> _columns = new();
        private Sprite _narrow;
        private Sprite _wide;

        internal void SetArt(Sprite narrow, Sprite wide)
        {
            _narrow = narrow;
            _wide = wide;
            SetAllDirty();
        }

        internal static bool UsesNarrowArt(float width) => width < PatternStart + RightWidth;

        private Sprite Art => UsesNarrowArt(rectTransform.rect.width) ? _narrow : _wide;

        public override Texture mainTexture => Art != null ? Art.texture : s_WhiteTexture;

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            SetMaterialDirty(); // The width selects the picture.
        }

        internal static void GetColumns(float width, List<Column> columns)
        {
            columns.Clear();
            if (UsesNarrowArt(width))
            {
                columns.Add(new Column(0f, EndWidth, 0f, EndWidth, true));
                columns.Add(new Column(EndWidth, width - EndWidth, EndWidth, NarrowWidth - EndWidth, false));
                columns.Add(new Column(width - EndWidth, width, NarrowWidth - EndWidth, NarrowWidth, true));
                return;
            }

            // Half a pixel of tolerance keeps the exact 1024 pixel window free of rounding errors.
            float extra = width - PatternStart - RightWidth;
            int repeats = Mathf.FloorToInt((extra + .5f) / PatternWidth);
            float gap = (extra - repeats * PatternWidth) / (repeats + 1);
            columns.Add(new Column(0f, EndWidth, 0f, EndWidth, true));
            columns.Add(new Column(EndWidth, PatternStart, EndWidth, PatternStart, false));
            float left = PatternStart;
            for (int index = 0; index <= repeats; index++)
            {
                if (gap > 0f)
                {
                    columns.Add(new Column(left, left + gap, PlainColumn, PlainColumn, false));
                }
                left += gap;
                if (index < repeats)
                {
                    columns.Add(new Column(left, left + PatternWidth, PatternStart, RightStart, false));
                    left += PatternWidth;
                }
            }
            columns.Add(new Column(left, width - EndWidth, RightStart, RightEndStart, false));
            columns.Add(new Column(width - EndWidth, width, RightEndStart, RightEndStart + EndWidth, true));
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            Sprite art = Art;
            if (art == null)
            {
                AddQuad(mesh, rect.min, rect.max, Vector2.zero, Vector2.one, MissingArtColor);
                return;
            }

            GetColumns(rect.width, _columns);
            for (int layer = 0; layer < Layers; layer++)
            {
                AddWindow(mesh, rect, art);
            }
        }

        private void AddWindow(VertexHelper mesh, Rect rect, Sprite art)
        {
            foreach (Column column in _columns)
            {
                if (rect.height <= SourceHeight)
                {
                    AddPart(mesh, rect, art, column, 0f, rect.height, 0f, SourceHeight);
                }
                else
                {
                    float top = column.IsEnd ? EndStretchRow : RimHeight;
                    float bottom = column.IsEnd ? EndStretchRow : SourceHeight - RimHeight;
                    float lower = rect.height - (SourceHeight - bottom);
                    AddPart(mesh, rect, art, column, 0f, top, 0f, top);
                    AddPart(mesh, rect, art, column, top, lower, top, bottom);
                    AddPart(mesh, rect, art, column, lower, rect.height, bottom, SourceHeight);
                }
            }
        }

        // Rows count down from the upper edge like those of the source picture.
        private void AddPart(VertexHelper mesh, Rect rect, Sprite art, in Column column,
            float top, float bottom, float sourceTop, float sourceBottom)
        {
            Rect source = art.rect;
            Texture texture = art.texture;
            AddQuad(mesh,
                new Vector2(rect.xMin + column.Left, rect.yMax - bottom),
                new Vector2(rect.xMin + column.Right, rect.yMax - top),
                new Vector2((source.xMin + column.SourceLeft) / texture.width, (source.yMax - sourceBottom) / texture.height),
                new Vector2((source.xMin + column.SourceRight) / texture.width, (source.yMax - sourceTop) / texture.height),
                color);
        }

        private static void AddQuad(VertexHelper mesh, Vector2 min, Vector2 max, Vector2 uvMin, Vector2 uvMax, Color32 tint)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(new Vector3(min.x, min.y), tint, new Vector4(uvMin.x, uvMin.y));
            mesh.AddVert(new Vector3(min.x, max.y), tint, new Vector4(uvMin.x, uvMax.y));
            mesh.AddVert(new Vector3(max.x, max.y), tint, new Vector4(uvMax.x, uvMax.y));
            mesh.AddVert(new Vector3(max.x, min.y), tint, new Vector4(uvMax.x, uvMin.y));
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first + 2, first + 3, first);
        }
    }
}
#endif
