// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using Constants;
    using Rendering.ScreenEffects;
    using UnityEditor;
    using UnityEditor.Build;
    using UnityEditor.Build.Reporting;
    using UnityEngine;

    // The player reads only Resources. The inactive game's packages stay outside Assets.
    public sealed class ScenePackEdition : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string Game = GameConstants.AppName;
        private const string Embedded = "Assets/Resources/Pal3Packs";
        internal const string SnowResources = "Assets/GeneratedSnow/Resources/";
        public const string SnowSource = "Assets/SnowData/" + Game;

        private static readonly string[] Shaders =
        {
            "ArtOpaque", "Foliage", "Grove", "Reconstruct", SceneDetailTextures.SurfaceShader,
            "StoneContact", "Surface", "WildlifeWater", "WildlifeWings"
        };

        private static string Receipt => Path.Combine("build", "Pal3Packs", Game + ".json");

        public static string Library => Path.Combine("Mods", Game);

        public int callbackOrder => -1000;

        [InitializeOnLoadMethod]
        private static void OnLoad() => EditorApplication.delayCall += () => Select(false);

        public void OnPreprocessBuild(BuildReport report)
        {
            if (Application.isBatchMode && File.Exists(Receipt))
            {
                File.Delete(Receipt);
            }
            if (PlayerSettings.productName != Game)
            {
                throw new BuildFailedException($"内置插件作品与产品名不一致 {Game} / {PlayerSettings.productName}");
            }
            Select(true);
            ValidateSnowResources();
        }

        // Sources retain their GUIDs outside Resources. Only the active edition's
        // generated copies belong in the player, including after a variant switch.
        private static IEnumerable<string> SnowFiles => SnowCatalog.Scenes.Select(key => SnowCatalog.PagePath(key) + ".bytes")
            .Append(SnowCatalog.Root + "Maps.json")
            .Append(SnowCatalog.Root + "Contacts.json");

        public static void RefreshSnow()
        {
            SelectSnow();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            // A bake can replace data without triggering a script domain reload.
            SnowCatalog.Invalidate();
        }

        private static bool SelectSnow()
        {
            var expected = SnowFiles.Select(file => SnowResources + file).ToHashSet(StringComparer.Ordinal);
            Directory.CreateDirectory(SnowResources + SnowCatalog.Root);
            bool changed = false;
            foreach (string target in expected)
            {
                string source = Path.Combine(SnowSource, Path.GetFileName(target));
                if (!File.Exists(source))
                {
                    throw new BuildFailedException("缺少雪地烘焙资源 " + source);
                }
                var cached = new FileInfo(target);
                if (!cached.Exists || cached.Length != new FileInfo(source).Length || cached.Length == 0 ||
                    ScenePack.FileDigest(source) != ScenePack.FileDigest(target))
                {
                    File.Copy(source, target, true);
                    changed = true;
                }
            }
            foreach (string path in Directory.EnumerateFiles(SnowResources, "*", SearchOption.AllDirectories))
            {
                if ((Path.GetExtension(path) is ".bytes" or ".json") && !expected.Contains(path.Replace('\\', '/')))
                {
                    File.Delete(path);
                    File.Delete(path + ".meta");
                    changed = true;
                }
            }
            return changed;
        }

        // Snow is built in even when the player has disabled every scene pack.
        internal static void ValidateSnowResources()
        {
            if (Resources.Load<Shader>(SnowRenderer.ShaderPath) == null)
            {
                throw new BuildFailedException("缺少粒子雪着色器 " + SnowRenderer.ShaderPath);
            }
            ValidateSnowContacts(SnowCatalog.LoadContacts());
            SnowCatalog.Read("Snow/Powder", 256 * 256 * 2);
            var maps = SnowCatalog.LoadMaps();
            ValidateSnowScenes(maps.Keys);
            foreach (var map in maps.Values)
            {
                var page = SnowCatalog.Read(map.File, map.Width * map.Height * 2);
                if (!SnowCatalog.HasFootprintCoverage(page))
                {
                    throw new BuildFailedException("积雪地图没有可留下脚印的区域 " + map.File);
                }
            }
        }

        internal static void ValidateSnowContacts(Dictionary<string, Dictionary<string, SnowGait>> contacts)
        {
            foreach (var (id, action) in SnowCatalog.PlayerClips)
            {
                if (!contacts.TryGetValue(id.ToString(), out var actions) || !actions.ContainsKey(action))
                {
                    throw new BuildFailedException($"{Game} 缺少雪地步态 {id}/{action}");
                }
            }
        }

        internal static void ValidateSnowScenes(IEnumerable<string> keys)
        {
            var actual = new HashSet<string>(keys, StringComparer.Ordinal);
            if (!actual.SetEquals(SnowCatalog.Scenes))
            {
                string missing = string.Join(", ", SnowCatalog.Scenes.Except(actual));
                string extra = string.Join(", ", actual.Except(SnowCatalog.Scenes));
                throw new BuildFailedException($"积雪地图与降雪场景不一致，缺少 [{missing}]，多出 [{extra}]");
            }
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            // Check the assets the player builder actually packed, including on CI and mobile.
            // Incremental builds can reuse player data and omit the asset list. Only trust
            // the exact content source recorded by Unity, never the most recent build.
            var source = report.summary.contentSourceBuildSessionGuid;
            if (source != default)
            {
                var previous = BuildHistory.LoadBuildReport(source);
                if (previous == null || previous.summary.platform != report.summary.platform ||
                    previous.summary.result != BuildResult.Succeeded)
                {
                    throw new BuildFailedException($"无法核对复用的构建资源 {source}，请执行 Clean Build。");
                }
                Debug.Log($"[ScenePackEdition] {Game} validating reused player data from {source}.");
                report = previous;
            }
            var included = report.packedAssets.SelectMany(group => group.contents)
                .Select(item => item.sourceAssetPath);
            byte[] index = File.ReadAllBytes(Path.Combine(Embedded, Game + ".json"));
            if (!index.SequenceEqual(File.ReadAllBytes(Path.Combine(Library, "index.json"))))
            {
                throw new BuildFailedException("构建期间内置插件清单发生变化，请重新构建 " + Game);
            }
            var bundle = ReadIndex(index);
            ValidatePackedAssets(included, bundle);
            UI.UiBuildAssets.Validate(included);
            // A postprocessor exception can be logged without failing the Unity process.
            // CI requires this build's verified index before uploading or signing anything.
            if (Application.isBatchMode)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Receipt));
                File.WriteAllBytes(Receipt, index);
            }
            Debug.Log($"[ScenePackEdition] {Game} packed {bundle.Ids.Count()} built-in packages.");
        }

        internal static void ValidatePackedAssets(IEnumerable<string> paths, ScenePackBundle bundle)
        {
            var included = paths.Where(path => !string.IsNullOrEmpty(path))
                .Select(path => path.Replace('\\', '/')).ToHashSet();
            var packages = included.Where(path => path.StartsWith(Embedded + "/", StringComparison.Ordinal));
            var files = bundle.Ids.Select(id => Embedded + "/" + bundle.Hash(id) + ".bytes")
                .Append(Embedded + "/" + Game + ".json");
            if (!files.ToHashSet().SetEquals(packages))
            {
                throw new BuildFailedException("构建产物的内置插件与发行清单不一致 " + Game);
            }
            // Unity merges all Resources roots. A stale copy under a previous
            // root can ship alongside the generated edition or shadow its assets.
            var snow = SnowFiles.Select(file => SnowResources + file)
                .Append("Assets/Resources/Snow/Powder.bytes").ToHashSet(StringComparer.Ordinal);
            foreach (string path in included)
            {
                if ((path.StartsWith(SnowResources, StringComparison.OrdinalIgnoreCase) ||
                    path.Contains("/Resources/Snow/", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("Assets/SnowData/", StringComparison.OrdinalIgnoreCase)) && !snow.Contains(path))
                {
                    throw new BuildFailedException($"构建产物包含 {Game} 不需要的积雪资源 {path}");
                }
            }
            var resources = Shaders.Select(name => "Assets/Resources/SceneDetails/" + name + ".shader")
                .Append("Assets/Resources/SceneDetails/Sprigs.png")
                .Append("Assets/Resources/" + SnowRenderer.ShaderPath + ".shader")
                .Concat(snow);
            foreach (string missing in resources.Except(included))
            {
                throw new BuildFailedException("构建产物缺少场景渲染资源 " + missing);
            }
        }

        private static ScenePackBundle ReadIndex(byte[] index) =>
            new(Application.temporaryCachePath, index, null, ScenePack.Catalog);

        private static void Select(bool verify)
        {
            byte[] index = File.ReadAllBytes(Path.Combine(Library, "index.json"));
            var bundle = ReadIndex(index);
            var sources = new HashSet<string>(bundle.Ids.Select(id => id + ScenePackTarget.Suffix));
            if (sources.Count == 0 || !sources.SetEquals(Directory.GetFiles(Library, "*.pal3pack").Select(Path.GetFileName)))
            {
                throw new BuildFailedException($"内置插件清单为空或与包文件不一致 {Library}");
            }
            if (verify)
            {
                ValidateLibrary(Library, bundle);
                foreach (string shader in Shaders)
                {
                    var asset = Resources.Load<Shader>("SceneDetails/" + shader);
                    if (asset == null)
                    {
                        throw new BuildFailedException("缺少插件着色器 " + shader);
                    }
                    if (shader == SceneDetailTextures.SurfaceShader && asset.name != SceneDetailTextures.SurfaceShaderName)
                    {
                        throw new BuildFailedException($"地表着色器名称不匹配，期望 {SceneDetailTextures.SurfaceShaderName}，实际 {asset.name}");
                    }
                }
                if (Resources.Load<Texture2D>("SceneDetails/Sprigs") == null)
                {
                    throw new BuildFailedException("缺少树竹图集 Sprigs");
                }
            }

            Directory.CreateDirectory(Embedded);
            string active = Game + ".json";
            var keep = new HashSet<string> { active };
            bool changed = false;
            foreach (string id in bundle.Ids)
            {
                string name = bundle.Hash(id) + ".bytes";
                keep.Add(name);
                string target = Path.Combine(Embedded, name);
                var cached = new FileInfo(target);
                if (!cached.Exists || cached.Length is 0 or > ScenePack.MaximumBytes || ScenePack.FileDigest(target) != bundle.Hash(id))
                {
                    string source = Path.Combine(Library, id + ScenePackTarget.Suffix);
                    if (ScenePack.FileDigest(source) != bundle.Hash(id))
                    {
                        throw new BuildFailedException("内置插件校验失败 " + source);
                    }
                    File.Copy(source, target, true);
                    changed = true;
                }
            }
            foreach (string path in Directory.GetFiles(Embedded))
            {
                if ((Path.GetExtension(path) is ".bytes" or ".json") && !keep.Contains(Path.GetFileName(path)))
                {
                    File.Delete(path);
                    File.Delete(path + ".meta");
                    changed = true;
                }
            }
            string manifest = Path.Combine(Embedded, active);
            if (!File.Exists(manifest) || !index.SequenceEqual(File.ReadAllBytes(manifest)))
            {
                File.WriteAllBytes(manifest, index);
                changed = true;
            }
            bool snowChanged = SelectSnow();
            if (changed || snowChanged)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            if (snowChanged)
            {
                SnowCatalog.Invalidate();
            }
            if (verify)
            {
                var imported = Resources.Load<TextAsset>("Pal3Packs/" + Game);
                if (imported == null || !index.SequenceEqual(imported.bytes))
                {
                    throw new BuildFailedException("无法读取内置插件清单 " + Game);
                }
                Resources.UnloadAsset(imported);
                var loaded = ScenePackBundle.FromResources();
                foreach (string id in bundle.Ids)
                {
                    bundle.Verify(id, loaded.ReadBytes(id));
                }
                Debug.Log($"[ScenePackEdition] {Game} verified {sources.Count} built-in packages.");
            }
        }

        internal static void ValidateLibrary(string library, ScenePackBundle bundle)
        {
            var dependencies = new Dictionary<string, string[]>();
            var checksums = new List<string>();
            foreach (string id in bundle.Ids)
            {
                string name = id + ScenePackTarget.Suffix;
                checksums.Add(bundle.Hash(id) + "  " + name);
                byte[] bytes = ScenePack.ReadFile(Path.Combine(library, name));
                bundle.Verify(id, bytes);
                var pack = ScenePack.ReadForBuild(bytes);
                var info = bundle.Inspect(id);
                if (pack.Target.Id != id || pack.Rules.edition != Game || !info.Supported || info.Universal ||
                    pack.Version != info.Version || pack.Rules.title != info.Title || pack.Rules.description != info.Description)
                {
                    throw new BuildFailedException("内置插件与索引或处理器不匹配 " + id);
                }
                dependencies.Add(id, pack.Requires);
            }
            if (!checksums.SequenceEqual(File.ReadAllLines(Path.Combine(library, "SHA256SUMS"))))
            {
                throw new BuildFailedException("内置插件校验清单不匹配 " + library);
            }
            var ready = new HashSet<string>();
            while (ready.Count < dependencies.Count)
            {
                int previous = ready.Count;
                foreach (var pair in dependencies)
                {
                    if (pair.Value.All(ready.Contains))
                    {
                        ready.Add(pair.Key);
                    }
                }
                if (previous == ready.Count)
                {
                    throw new BuildFailedException("内置插件依赖缺失或循环 " + string.Join(", ", dependencies.Keys.Except(ready)));
                }
            }
        }
    }

    internal sealed partial class ScenePack
    {
        // Players load scene pages on demand. Validate those pages before shipping too.
        internal static ScenePack ReadForBuild(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var pack = ReadArchive(archive, Catalog);
            foreach (var page in pack._sceneFiles)
            {
                var entry = archive.GetEntry(page.Key);
                using var input = entry.Open();
                if (Digest(ReadExact(input, (int)entry.Length)) != page.Value)
                {
                    throw new InvalidDataException($"内置插件 {pack.Target.Id} 场景资源摘要不符 {page.Key}");
                }
            }
            return pack;
        }
    }
}
#endif
