// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Display.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using NUnit.Framework;

    public sealed class ShaderDependencyTests
    {
        private static readonly string Project = ProjectDirectory();

        private static string ProjectDirectory([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
            Path.GetFullPath("../..", Path.GetDirectoryName(source));

        [Test]
        public void GraphicsSettingsAlwaysIncludeCoreFallbackError()
        {
            // URP's fallback and HDR debug shaders reference Hidden/Core/FallbackError by name.
            const string coreFallback = "36e335017ad71d54fbb10842863188ae";
            var shaders = File.ReadLines(Path.Combine(Project, "ProjectSettings/GraphicsSettings.asset"))
                .SkipWhile(line => line.Trim() != "m_AlwaysIncludedShaders:")
                .Skip(1)
                .Select(line => line.Trim())
                .TakeWhile(line => line.StartsWith("- ", StringComparison.Ordinal));
            Assert.That(shaders, Does.Contain($"- {{fileID: 4800000, guid: {coreFallback}, type: 3}}"));
        }

        [Test]
        public void RuntimePanelReferencesUiToolkitShaders()
        {
            string path = Path.Combine(Project, "Assets/Resources/UI/Toolkit/GamePanel.asset");
            Assert.That(File.Exists(path), Is.True, "The player needs a serialized PanelSettings resource to retain UI Toolkit shaders.");
            string panel = File.ReadAllText(path);
            string theme = GuidOf(Path.Combine(Project, "Assets/Resources/UI/Toolkit/MenuTheme.tss"));
            Assert.That(panel, Does.Match($@"themeUss: \{{fileID: -?[1-9]\d*, guid: {theme},"));
            Assert.That(panel, Does.Contain("m_ScaleMode: 0"), "The HUD and menus use constant pixel sizes.");

            // Built-in shaders share a GUID. The file ID selects the shader within it.
            foreach (var (slot, id) in new[]
            {
                ("AtlasBlitShader", 9101), ("DefaultShader", 9100),
                ("RuntimeGaussianBlurShader", 20300), ("RuntimeColorEffectShader", 20301),
                ("RuntimeDropShadowComposite", 20302), ("CopyRegionShader", 20303),
                ("SDFShader", 19011), ("BitmapShader", 9001), ("SpriteShader", 19012)
            })
            {
                Assert.That(panel, Does.Contain($"m_{slot}: {{fileID: {id}, guid: 0000000000000000f000000000000000,"),
                    $"GamePanel requires the built-in {slot} shader ({id}).");
            }
        }

        [Test]
        public void ProjectShadersAreInResourcesOrReferencedByTheRenderPipeline()
        {
            var pipeline = RuntimeFiles("Assets/Rendering", "*")
                .Where(path => Path.GetExtension(path) is ".asset" or ".mat")
                .Select(path => Path.Combine(Project, path))
                .ToDictionary(GuidOf);
            var reachable = new HashSet<string>();

            void Visit(string asset)
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(asset), @"guid: ([a-f0-9]{32})"))
                {
                    string guid = match.Groups[1].Value;
                    if (reachable.Add(guid) && pipeline.TryGetValue(guid, out string dependency))
                    {
                        Visit(dependency);
                    }
                }
            }

            Visit(Path.Combine(Project, "ProjectSettings/GraphicsSettings.asset"));
            Visit(Path.Combine(Project, "ProjectSettings/QualitySettings.asset"));
            foreach (string shader in RuntimeFiles("Assets", "*.shader").Where(path => !path.Contains("/Resources/")))
            {
                Assert.That(reachable, Does.Contain(GuidOf(Path.Combine(Project, shader))), $"No player build reference to {shader}.");
            }
        }

        [Test]
        public void LiteralShaderLookupsResolve()
        {
            var names = new HashSet<string>();
            var resources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string shader in RuntimeFiles("Assets", "*.shader"))
            {
                string text = File.ReadAllText(Path.Combine(Project, shader));
                Match declaration = Regex.Match(text, @"(?m)^\s*Shader\s+""([^""]+)""");
                Assert.That(declaration.Success, Is.True, $"Missing shader declaration in {shader}.");
                names.Add(declaration.Groups[1].Value);
                const string root = "/Resources/";
                int index = shader.IndexOf(root, StringComparison.Ordinal);
                if (index >= 0)
                {
                    resources.Add(Path.ChangeExtension(shader[(index + root.Length)..], null));
                }
            }

            // Check direct lookups in both variants. Computed paths still need player validation.
            const string lookup = """\b(Shader\.Find|Load(?:Async)?<Shader>)\(\s*"([^"]+)"\s*\)""";
            foreach (string file in RuntimeFiles("Assets/Scripts", "*.cs"))
            {
                string source = File.ReadAllText(Path.Combine(Project, file));
                if (!source.Contains("Shader.Find") && !source.Contains("<Shader>"))
                {
                    continue;
                }

                string code = Regex.Replace(source, @"//[^\r\n]*|/\*[\s\S]*?\*/", "");
                foreach (Match call in Regex.Matches(code, lookup))
                {
                    bool byName = call.Groups[1].Value == "Shader.Find";
                    string key = call.Groups[2].Value;
                    if (byName && !key.StartsWith("Pal3/") && !key.StartsWith("Hidden/Pal3"))
                    {
                        continue;
                    }

                    Assert.That((byName ? names : resources).Contains(key), Is.True, $"Unresolved {call.Value} in {file}.");
                }
            }
        }

        private static IEnumerable<string> RuntimeFiles(string folder, string pattern) =>
            Directory.EnumerateFiles(Path.Combine(Project, folder), pattern, SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Project, path).Replace('\\', '/'))
                .Where(path => !path.StartsWith("Assets/Plugins/") && !path.Contains("/Editor/"));

        private static string GuidOf(string asset) =>
            File.ReadLines(asset + ".meta").First(line => line.StartsWith("guid: "))[6..].Trim();
    }
}
