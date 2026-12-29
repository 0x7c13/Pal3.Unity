// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Reflection;
    using NUnit.Framework;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
        private protected static IEnumerator Native17WaitForRendered(Func<bool> condition, string reason)
        {
#if UNITY_EDITOR
            if (Application.isBatchMode)
            {
                // A GPU batch test has no automatic Game view repaint. Use
                // that view's real native renderer, including camera selection
                // and SRP callbacks, rather than invoking our clock callback or
                // setting its delta. Player/interactive tests render normally.
                var render = typeof(UnityEditor.EditorGUIUtility).GetMethod("RenderPlayModeViewCamerasInternal",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(RenderTexture), typeof(int), typeof(Vector2), typeof(bool), typeof(bool) }, null);
                Assert.That(render, Is.Not.Null, "The installed Unity editor must expose its actual Game view renderer.");
                var target = new RenderTexture(128, 96, 24);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    Assert.That(target.Create(), Is.True);
                    float start = Time.realtimeSinceStartup;
                    while (!condition() && Time.realtimeSinceStartup - start < 30f)
                    {
                        render.Invoke(null, new object[] { target, 0, Vector2.zero, false, false });
                        yield return null;
                    }
                    Assert.That(condition(), Is.True, reason);
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(target);
                }
                yield break;
            }
#endif
            yield return Wait(condition, reason);
        }
    }
}
