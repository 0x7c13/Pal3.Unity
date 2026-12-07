// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using NUnit.Framework;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed class DialogueSkinLifetimePlayTests
    {
        [UnityTest]
        public IEnumerator ReloadedPortraitsReleaseExpiredSourcesAndKeepTheLiveCache()
        {
            // Exercise portrait ownership without loading unrelated native menu artwork.
            var skin = (DialogueSkin)FormatterServices.GetUninitializedObject(typeof(DialogueSkin));
            var portraits = new Dictionary<ISprite, (Sprite Sprite, Color Average)>();
            Set(skin, "_portraits", portraits);
            Set(skin, "_backgrounds", new List<Image>());
            Set(skin, "_panels", new List<Image>());
            var textures = new Texture2D[4];
            var sources = new UnitySprite[4];
            var cropped = new Sprite[4];
            try
            {
                for (int index = 0; index < sources.Length; index++)
                {
                    textures[index] = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                    sources[index] = new UnitySprite(Sprite.Create(textures[index], new Rect(0, 0, 4, 4), Vector2.zero));
                    if (index < 3)
                        cropped[index] = skin.UsePortrait(sources[index]);
                }
                Assert.That(portraits.Count, Is.EqualTo(3));

                sources[0].Destroy();
                Object.Destroy(textures[1]);
                yield return null;

                cropped[3] = skin.UsePortrait(sources[3]);
                Assert.That(portraits.Count, Is.EqualTo(2), "A resource-cache trim must not retain its old portrait wrappers.");
                Assert.That(portraits.ContainsKey(sources[0]), Is.False);
                Assert.That(portraits.ContainsKey(sources[1]), Is.False);
                Assert.That(skin.UsePortrait(sources[2]), Is.SameAs(cropped[2]), "Live portraits should retain their cached crop.");
                Assert.That(portraits.Count, Is.EqualTo(2));
                yield return null;

                Assert.That(cropped[0] == null, Is.True, "The expired crop owns a native Sprite that also needs destruction.");
                Assert.That(cropped[1] == null, Is.True);
                Assert.That(cropped[2] != null, Is.True);
                Assert.That(cropped[3] != null, Is.True);
            }
            finally
            {
                foreach (UnitySprite source in sources)
                    source?.Destroy();
                foreach (Sprite sprite in cropped)
                    Object.Destroy(sprite);
                foreach (Texture2D texture in textures)
                    Object.Destroy(texture);
            }
        }

        private static void Set(DialogueSkin skin, string field, object value) =>
            typeof(DialogueSkin).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(skin, value);
    }
}
