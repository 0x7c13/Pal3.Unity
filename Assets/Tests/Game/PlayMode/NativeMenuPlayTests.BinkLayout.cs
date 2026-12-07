// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command;
    using Command.Extensions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Video;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalBinkFitsTheWholeViewportWithoutNestedLetterboxing()
        {
            yield return BootAndEnter();
            var manager = Get<VideoManager>();
            var audioPlayback = typeof(VideoManager).GetProperty("AudioPlaybackEnabled", Members);
            bool previousAudio = (bool)audioPlayback.GetValue(manager);
            var canvas = (Canvas)Field(manager, "_videoPlayerUI");
            var template = (UnityEngine.Video.VideoPlayer)Field(manager, "_videoPlayerTemplate");
            RawImage image = canvas.GetComponentsInChildren<RawImage>(true).Single(i => i.texture == template.targetTexture);
            Texture original = image.texture;
            var fitter = image.GetComponent<AspectRatioFitter>();
            float previousAspect = fitter.aspectRatio;
#if PAL3
            string[] names = { "LOGO", "1A", "Pal3op" };
#elif PAL3A
            string[] names = { "PAL3A", "19f2" };
#endif
            foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1024, 768), new Vector2Int(720, 1280) })
            {
                var restoreSize = SetRenderSize(size);
                audioPlayback.SetValue(manager, false);
                try
                {
                    foreach (string name in names)
                    {
                        manager.Execute(new PlayVideoCommand(name));
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        var playback = Field(manager, "_playback");
                        Assert.That(playback, Is.Not.Null, name);
                        var bink = (BinkVideoPlayer)Field(playback, "BinkPlayer");
                        Assert.That(bink, Is.Not.Null);
                        var texture = (RenderTexture)image.texture;
                        Assert.That(texture, Is.Not.SameAs(original));
                        Assert.That(texture.width, Is.EqualTo(bink.VideoWidth));
                        Assert.That(texture.height, Is.EqualTo(bink.VideoHeight));
                        Rect viewport = ((RectTransform)image.transform.parent).rect;
                        Image background = canvas.GetComponentsInChildren<Image>(true).Single(i => i.name == "Video black background");
                        Assert.That(background.color, Is.EqualTo(Color.black));
                        Assert.That(background.rectTransform.rect.size, Is.EqualTo(viewport.size));
                        Rect content = image.rectTransform.rect;
                        float scale = Mathf.Min(viewport.width / bink.VideoWidth, viewport.height / bink.VideoHeight);
                        Assert.That(content.width, Is.EqualTo(bink.VideoWidth * scale).Within(1), name + " must reach a viewport edge");
                        Assert.That(content.height, Is.EqualTo(bink.VideoHeight * scale).Within(1), name + " must preserve its source aspect");
                        manager.Execute(new ResetGameStateCommand());
                        yield return null;
                        Assert.That(image.texture, Is.SameAs(original));
                        Assert.That(fitter.aspectRatio, Is.EqualTo(previousAspect));
                        Assert.That(texture == null, Is.True, "Owned movie textures must be released on skip.");
                    }
                }
                finally
                {
                    manager.Execute(new ResetGameStateCommand());
                    restoreSize();
                    audioPlayback.SetValue(manager, previousAudio);
                }
            }
        }
    }
}
