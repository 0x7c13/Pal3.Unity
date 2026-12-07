// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class NativeMenuTitleClouds : MonoBehaviour
    {
        private sealed class Cloud
        {
            internal Image Image;
            internal Vector2 Position;
            internal float Speed;
            internal float Alpha;
            internal float FadeSpeed;
            internal float FadeDirection = -1;
            internal float LayerY;
            internal int SpreadBelow;
            internal int SpreadAbove;
        }

        private readonly List<Cloud> _clouds = new();
        private readonly System.Random _random = new();

        internal void AddLayer(NativeMenuView view, int[] textures, int count, float y,
            int spreadAbove, int spreadBelow)
        {
            // UICoverFrm: 10 distant, 16 middle and 22 foreground clouds, between the mountains.
            for (int i = 0; i < count; i++)
            {
                int index = textures[i < textures.Length ? i : _random.Next(textures.Length)];
                string path = $@"ui\menu\yun{index}.tga";
                Sprite sprite = view.Art?.Get(path);
                if (sprite == null)
                    continue;
                var cloud = new Cloud
                {
                    Image = view.Picture(path, new Rect(0, 0, sprite.rect.width, sprite.rect.height)),
                    LayerY = y,
                    SpreadAbove = spreadAbove,
                    SpreadBelow = spreadBelow,
                };
                ResetCloud(cloud, initial: true);
                _clouds.Add(cloud);
                Render(cloud);
            }
        }

        private void ResetCloud(Cloud cloud, bool initial = false)
        {
            float y = cloud.LayerY + _random.Next(-cloud.SpreadAbove, cloud.SpreadBelow);
            cloud.Position = new Vector2(initial ? _random.Next(150, 650) : _random.Next(698, 818), y);
            cloud.Speed = 20 * (1 + _random.Next(16) / 10f);
            cloud.Alpha = _random.Next(255) / 255f;
            cloud.FadeSpeed = (10 + _random.Next(10)) * 3f / 255;
            cloud.FadeDirection = -1;
        }

        private void Update()
        {
            // Title motion continues while the gameplay clock is paused by menu state.
            float delta = Time.unscaledDeltaTime;
            foreach (Cloud cloud in _clouds)
            {
                cloud.Position.x -= cloud.Speed * delta;
                cloud.Alpha += cloud.FadeDirection * cloud.FadeSpeed * delta;
                if (cloud.Alpha is <= 0 or >= 1)
                {
                    cloud.Alpha = Mathf.Clamp01(cloud.Alpha);
                    cloud.FadeDirection = -cloud.FadeDirection;
                }
                if (cloud.Position.x + cloud.Image.rectTransform.rect.width <= 150)
                    ResetCloud(cloud);
                Render(cloud);
            }
        }

        private static void Render(Cloud cloud)
        {
            cloud.Image.rectTransform.anchoredPosition = new Vector2(cloud.Position.x, -cloud.Position.y);
            cloud.Image.color = new Color(1, 1, 1, cloud.Alpha);
        }
    }
}
