// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR && (UNITY_EDITOR_OSX || UNITY_IOS)
namespace Pal3.Game.Tests
{
    using System;
    using System.Reflection;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEditor.Callbacks;

    public sealed class IosAppIconPostprocessorTests
    {
        [Test]
        public void AppIconCallbackIsRegisteredRegardlessOfActiveTargetAndIgnoresNonIosBuilds()
        {
            Type processor = Type.GetType("Build.Editor.IosAppIconPostprocessor, Assembly-CSharp-Editor");
            Assert.That(processor, Is.Not.Null, "The macOS Editor must register the callback even when iOS is inactive.");
            MethodInfo callback = processor.GetMethod("AddAppIcon", BindingFlags.Public | BindingFlags.Static);
            Assert.That(callback, Is.Not.Null);
            Assert.That(callback.GetCustomAttribute<PostProcessBuildAttribute>(), Is.Not.Null);

            Assert.DoesNotThrow(() => callback.Invoke(null, new object[] { BuildTarget.StandaloneOSX, null }));
        }
    }
}
#endif
