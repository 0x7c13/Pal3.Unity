// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR && (UNITY_EDITOR_OSX || UNITY_IOS)
namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Xml.Linq;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEditor.Callbacks;

    public sealed class EnableFileSharingPostBuildProcessorTests
    {
        private const string ProcessorTypeName = "Build.Editor.EnableFileSharingPostBuildProcessor, Assembly-CSharp-Editor";

        private const string SyntheticInfoPlist = @"<?xml version=""1.0"" encoding=""utf-8""?>
<!DOCTYPE plist PUBLIC ""-//Apple//DTD PLIST 1.0//EN"" ""http://www.apple.com/DTDs/PropertyList-1.0.dtd"">
<plist version=""1.0"">
<dict>
	<key>CFBundleIdentifier</key>
	<string>com.Jackil.PAL3</string>
</dict>
</plist>
";

        private const string SyntheticPbxProject = @"// !$*UTF8*$!
{
	archiveVersion = 1;
	classes = {
	};
	objectVersion = 46;
	objects = {

/* Begin PBXBuildFile section */
/* End PBXBuildFile section */

/* Begin PBXFileReference section */
		9D25AB9D213FB47800354C27 /* UnityFramework.framework */ = {isa = PBXFileReference; explicitFileType = wrapper.framework; includeInIndex = 0; path = UnityFramework.framework; sourceTree = BUILT_PRODUCTS_DIR; };
/* End PBXFileReference section */

/* Begin PBXFrameworksBuildPhase section */
		9D25AB99213FB47800354C27 /* Frameworks */ = {
			isa = PBXFrameworksBuildPhase;
			buildActionMask = 2147483647;
			files = (
			);
			runOnlyForDeploymentPostprocessing = 0;
		};
/* End PBXFrameworksBuildPhase section */

/* Begin PBXGroup section */
		29B97314FDCFA39411CA2CEA /* CustomTemplate */ = {
			isa = PBXGroup;
			children = (
				29B97323FDCFA39411CA2CEA /* Frameworks */,
			);
			name = CustomTemplate;
			sourceTree = ""<group>"";
		};
		29B97323FDCFA39411CA2CEA /* Frameworks */ = {
			isa = PBXGroup;
			children = (
			);
			path = Frameworks;
			sourceTree = ""<group>"";
		};
/* End PBXGroup section */

/* Begin PBXNativeTarget section */
		9D25AB9C213FB47800354C27 /* UnityFramework */ = {
			isa = PBXNativeTarget;
			buildConfigurationList = 9D25ABA6213FB47800354C27 /* Build configuration list for PBXNativeTarget ""UnityFramework"" */;
			buildPhases = (
				9D25AB99213FB47800354C27 /* Frameworks */,
			);
			buildRules = (
			);
			dependencies = (
			);
			name = UnityFramework;
			productName = UnityFramework;
			productReference = 9D25AB9D213FB47800354C27 /* UnityFramework.framework */;
			productType = ""com.apple.product-type.framework"";
		};
/* End PBXNativeTarget section */

/* Begin PBXProject section */
		29B97313FDCFA39411CA2CEA /* Project object */ = {
			isa = PBXProject;
			buildConfigurationList = C01FCF4E08A954540054247B /* Build configuration list for PBXProject ""Unity-iPhone"" */;
			compatibilityVersion = ""Xcode 3.2"";
			developmentRegion = English;
			hasScannedForEncodings = 1;
			knownRegions = (
				English,
			);
			mainGroup = 29B97314FDCFA39411CA2CEA /* CustomTemplate */;
			projectDirPath = """";
			projectRoot = """";
			targets = (
				9D25AB9C213FB47800354C27 /* UnityFramework */,
			);
		};
/* End PBXProject section */

/* Begin XCBuildConfiguration section */
		9D25ABA7213FB47800354C27 /* Release */ = {
			isa = XCBuildConfiguration;
			buildSettings = {
			};
			name = Release;
		};
		C01FCF5008A954540054247B /* Release */ = {
			isa = XCBuildConfiguration;
			buildSettings = {
			};
			name = Release;
		};
/* End XCBuildConfiguration section */

/* Begin XCConfigurationList section */
		9D25ABA6213FB47800354C27 /* Build configuration list for PBXNativeTarget ""UnityFramework"" */ = {
			isa = XCConfigurationList;
			buildConfigurations = (
				9D25ABA7213FB47800354C27 /* Release */,
			);
			defaultConfigurationIsVisible = 0;
			defaultConfigurationName = Release;
		};
		C01FCF4E08A954540054247B /* Build configuration list for PBXProject ""Unity-iPhone"" */ = {
			isa = XCConfigurationList;
			buildConfigurations = (
				C01FCF5008A954540054247B /* Release */,
			);
			defaultConfigurationIsVisible = 0;
			defaultConfigurationName = Release;
		};
/* End XCConfigurationList section */
	};
	rootObject = 29B97313FDCFA39411CA2CEA /* Project object */;
}
";

        [Test]
        public void ChangeXcodePlistUpdatesSyntheticIosPlistAndUnityFrameworkRegardlessOfActiveTarget()
        {
            MethodInfo method = ResolvePostBuildMethod();
            Assert.That(method.GetCustomAttribute<PostProcessBuildAttribute>(), Is.Not.Null);

            string root = Path.Combine(Path.GetTempPath(), "pal3-ios-postbuild-" + Guid.NewGuid().ToString("N"));
            try
            {
                string xcodeProject = Path.Combine(root, "Unity-iPhone.xcodeproj");
                Directory.CreateDirectory(xcodeProject);
                string plistPath = Path.Combine(root, "Info.plist");
                string pbxPath = Path.Combine(xcodeProject, "project.pbxproj");
                File.WriteAllText(plistPath, SyntheticInfoPlist);
                File.WriteAllText(pbxPath, SyntheticPbxProject);

                method.Invoke(null, new object[] { BuildTarget.iOS, root });

                XElement dict = XDocument.Load(plistPath).Root?.Element("dict");
                Assert.That(dict, Is.Not.Null);
                Assert.That(((XElement)dict.Elements("key").Single(key => key.Value == "CFBundleDisplayName").NextNode).Value,
                    Is.EqualTo(Constants.GameConstants.AppNameCNShort));
                AssertPlistBooleanTrue(dict, "UIFileSharingEnabled");
                AssertPlistBooleanTrue(dict, "LSSupportsOpeningDocumentsInPlace");
                AssertPlistBooleanTrue(dict, "LSSupportsGameMode");
                AssertPlistBooleanTrue(dict, "GCSupportsGameMode");

                string updatedPbx = File.ReadAllText(pbxPath);
                Assert.That(updatedPbx, Does.Contain("UIKit.framework in Frameworks"));
                Assert.That(updatedPbx, Does.Contain("Foundation.framework in Frameworks"));
                Assert.That(updatedPbx, Does.Contain("UniformTypeIdentifiers.framework in Frameworks"));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public void ChangeXcodePlistIgnoresNonIosTargets()
        {
            MethodInfo method = ResolvePostBuildMethod();
            string missingPath = Path.Combine(Path.GetTempPath(), "pal3-non-ios-" + Guid.NewGuid().ToString("N"));

            Assert.DoesNotThrow(() => method.Invoke(null, new object[] { BuildTarget.StandaloneOSX, missingPath }));
            Assert.DoesNotThrow(() => method.Invoke(null, new object[] { BuildTarget.Android, missingPath }));
            Assert.That(Directory.Exists(missingPath), Is.False);
        }

#if UNITY_EDITOR_OSX
        [Test]
        public void MacDisplayNameMatchesBundleOnDiskAndLocalizesForFinder()
        {
            string root = Path.Combine(Path.GetTempPath(), "pal3-mac-postbuild-" + Guid.NewGuid().ToString("N"));
            string app = Path.Combine(root, "Custom.app");
            string resources = Path.Combine(app, "Contents", "Resources");
            string plistPath = Path.Combine(app, "Contents", "Info.plist");
            Directory.CreateDirectory(resources);
            try
            {
                File.WriteAllText(plistPath, SyntheticInfoPlist);
                var processor = Type.GetType("Build.Editor.SetDisplaySafeAreaCompatibilityModeProcessor, Assembly-CSharp-Editor", true);
                processor.GetMethod("ChangeXcodePlist").Invoke(null, new object[] { BuildTarget.StandaloneOSX, app });

                var dict = XDocument.Load(plistPath).Root.Element("dict");
                Assert.That(((XElement)dict.Elements("key").Single(key => key.Value == "CFBundleDisplayName").NextNode).Value,
                    Is.EqualTo("Custom"));
                Assert.That(File.ReadAllText(Path.Combine(resources, "InfoPlist.strings")),
                    Does.Contain($"\"CFBundleDisplayName\" = \"{Constants.GameConstants.AppNameCNShort}\";"));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

#endif
        private static MethodInfo ResolvePostBuildMethod()
        {
            Type processorType = Type.GetType(ProcessorTypeName);
            Assert.That(processorType, Is.Not.Null, "iOS post-build processor must compile on macOS and iOS Editor targets.");
            MethodInfo method = processorType.GetMethod("ChangeXcodePlist", BindingFlags.Public | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            return method;
        }

        private static void AssertPlistBooleanTrue(XElement dict, string key)
        {
            XElement keyElement = dict.Elements("key").FirstOrDefault(element => element.Value == key);
            Assert.That(keyElement, Is.Not.Null, $"Expected Info.plist key '{key}'.");
            XElement valueElement = keyElement.NextNode as XElement;
            Assert.That(valueElement, Is.Not.Null, $"Expected Info.plist value for '{key}'.");
            Assert.That(valueElement.Name.LocalName, Is.EqualTo("true"), $"Expected Info.plist key '{key}' to be true.");
        }
    }
}
#endif
