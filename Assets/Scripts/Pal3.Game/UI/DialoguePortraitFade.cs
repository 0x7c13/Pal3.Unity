// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using UnityEngine;
    using UnityEngine.UI;

    [DisallowMultipleComponent]
    internal sealed class DialoguePortraitFade : BaseMeshEffect
    {
        private readonly UIVertex[] _corners = new UIVertex[4];

        public override void ModifyMesh(VertexHelper vertices)
        {
            if (!IsActive() || vertices.currentVertCount != 4)
                return;
            for (int i = 0; i < 4; i++)
                vertices.PopulateUIVertex(ref _corners[i], i);
            vertices.Clear();
            for (int strip = 0; strip < 16; strip++)
            {
                float low = strip / 16f;
                float high = (strip + 1) / 16f;
                vertices.AddVert(At(_corners[0], _corners[1], low));
                vertices.AddVert(At(_corners[0], _corners[1], high));
                vertices.AddVert(At(_corners[3], _corners[2], high));
                vertices.AddVert(At(_corners[3], _corners[2], low));
                int first = strip * 4;
                vertices.AddTriangle(first, first + 1, first + 2);
                vertices.AddTriangle(first + 2, first + 3, first);
            }
        }

        private static UIVertex At(UIVertex bottom, UIVertex top, float height)
        {
            UIVertex vertex = bottom;
            vertex.position = Vector3.Lerp(bottom.position, top.position, height);
            vertex.uv0 = Vector4.Lerp(bottom.uv0, top.uv0, height);
            Color color = Color.Lerp(bottom.color, top.color, height);
            color.a *= Mathf.SmoothStep(0, 1, height / .14f);
            vertex.color = color;
            return vertex;
        }
    }
}
