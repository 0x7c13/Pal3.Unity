// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using Constants;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using UnityEngine;

    internal sealed partial class ScenePack
    {
        internal static JObject Document(byte[] bytes)
        {
            using var json = new JsonTextReader(new StringReader(Utf8.GetString(bytes).TrimStart('\uFEFF')))
            {
                MaxDepth = 32,
                DateParseHandling = DateParseHandling.None
            };
            var result = JObject.Load(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (json.Read())
            {
                throw new InvalidDataException("JSON 文档尾部有多余内容");
            }
            return result;
        }

        internal static string Text(JToken token, string fallback = null)
        {
            if (token == null && fallback != null)
            {
                return fallback;
            }
            if (token?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)token))
            {
                throw new InvalidDataException("需要非空文本字段 " + token?.Path);
            }
            return (string)token;
        }

        private static string DisplayText(JToken token, string fallback, int limit)
        {
            string value = Text(token, fallback).Trim();
            if (value.Length > limit || value.Any(char.IsControl) || value.IndexOfAny(new[] { '<', '>', '\u2028', '\u2029' }) >= 0)
            {
                throw new InvalidDataException("插件标题和简介须为限定长度的单行纯文本");
            }
            return value;
        }

        private static void Fields(JObject item, params string[] allowed)
        {
            foreach (var property in item.Properties())
            {
                if (!allowed.Contains(property.Name))
                {
                    throw new InvalidDataException("不支持的字段 " + property.Path);
                }
            }
        }

        private static string[] Strings(JToken token, int limit)
        {
            if (token is not JArray array || array.Count > limit)
            {
                throw new InvalidDataException("列表缺失或过长 " + token?.Path);
            }
            return array.Select(t => Text(t)).ToArray();
        }

        private static ScenePackScope[] Filters(JToken token, bool include)
        {
            if (token == null)
            {
                return include ? new[] { new ScenePackScope() } : Array.Empty<ScenePackScope>();
            }
            if (token is not JArray filters || filters.Count is 0 or > 256)
            {
                throw new InvalidDataException("作用域列表无效");
            }
            return filters.Select(item =>
            {
                if (item is not JObject obj || obj.Count == 0)
                {
                    throw new InvalidDataException("空的作用域条件");
                }
                Fields(obj, "game", "city", "scene", "model", "sceneType", "layer");
                if (obj["layer"] != null && obj["layer"].Type != JTokenType.Integer)
                {
                    throw new InvalidDataException("NAV 层必须为整数");
                }
                string Field(string key)
                {
                    if (obj[key] == null)
                    {
                        return "*";
                    }
                    string value = Text(obj[key]);
                    return value != "*" ? value : throw new InvalidDataException("通配字段请直接省略");
                }
                return new ScenePackScope
                {
                    game = Field("game"),
                    city = Field("city"),
                    scene = Field("scene"),
                    model = Field("model"),
                    type = Field("sceneType").ToLowerInvariant() switch
                    {
                        "indoor" => "InDoor",
                        "outdoor" => "OutDoor",
                        "maze" => "Maze",
                        "*" => "*",
                        _ => throw new InvalidDataException("未知场景类型")
                    },
                    layer = obj["layer"]?.ToString() ?? "*"
                };
            }).ToArray();
        }

        internal static ScenePack Parse(byte[] bytes, string extension = ScenePackTarget.Suffix, SceneCatalog catalog = null,
            Action<ScenePackTarget> checkTarget = null, bool preview = true)
        {
            if (!string.Equals(extension, ScenePackTarget.Suffix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("请选择 .pal3pack 文件");
            }
            if (bytes.Length > MaximumBytes)
            {
                throw new InvalidDataException("场景包超过 64 MiB");
            }
            using var stream = new MemoryStream(bytes, false);
            var pack = ParseArchive(stream, catalog ?? Catalog, checkTarget, probeSceneFiles: preview || checkTarget != null);
            if (preview && pack.HasSceneFiles)
            {
                // The caller can reuse its buffer. Keep a private snapshot only for in-memory previews.
                pack._previewArchive = (byte[])bytes.Clone();
            }
            return pack;
        }

        // Hash and decode on the same handle. Large baked tables stay on disk until a scene requests them.
        internal static ScenePack ReadRevision(string path, string hash, SceneCatalog catalog)
        {
            using var stream = OpenSnapshot(path);
            if (FileDigest(stream) != hash)
            {
                throw new InvalidDataException("已安装的增强包校验失败");
            }
            stream.Position = 0;
            return ParseArchive(stream, catalog);
        }

        internal static Info Inspect(string path, string id, SceneCatalog catalog)
        {
            using var stream = OpenSnapshot(path);
            if (stream.Length <= 0 || stream.Length > MaximumBytes)
            {
                throw new InvalidDataException("文件大小超出限制");
            }
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var summary = ReadArchive(archive, catalog, inspect: true);
            if (summary.Target.Id != id)
            {
                throw new InvalidDataException("插件 ID 与安装目录不匹配");
            }
            return new Info(summary);
        }

        private static ScenePack ParseArchive(Stream stream, SceneCatalog catalog, Action<ScenePackTarget> checkTarget = null,
            bool probeSceneFiles = false)
        {
            try
            {
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                var pack = ReadArchive(archive, catalog, checkTarget: checkTarget);
                if (probeSceneFiles)
                {
                    // Opening detects unsupported ZIP methods before an import replaces the current
                    // revision. Leave decompression and digest checks to the scene that needs the data.
                    foreach (string name in pack._sceneFiles.Keys)
                    {
                        using var probe = archive.GetEntry(name).Open();
                    }
                }
                return pack;
            }
            catch (Exception error) when (error is JsonException or ArgumentException or FormatException or OverflowException)
            {
                throw new InvalidDataException("无法解析 PAL3Pack " + error.Message);
            }
        }

        private const int ContentLimit = 16 * 1024 * 1024;
        private const int SceneFileLimit = 2 * 1024 * 1024;

        // Select exact files or whole directory prefixes ending in '/'. Only the host
        // assigns budgets. A scene file is never available to the eager decoder.
        private static int ClassifyResources(ZipArchive archive, JToken load, JObject hashes, Dictionary<string, string> sceneFiles)
        {
            if (load != null)
            {
                if (load is not JObject declaration || hashes == null)
                {
                    throw new InvalidDataException("按场景加载需要 load 声明和文件摘要");
                }
                Fields(declaration, "scene");
                var selectors = Strings(declaration["scene"], 256);
                if (selectors.Length == 0 || selectors.Distinct().Count() != selectors.Length)
                {
                    throw new InvalidDataException("场景资源声明为空或重复");
                }
                foreach (string selector in selectors)
                {
                    bool directory = selector.EndsWith("/", StringComparison.Ordinal);
                    bool matched = false;
                    foreach (var file in archive.Entries)
                    {
                        string name = file.FullName;
                        if (name.EndsWith("/", StringComparison.Ordinal) ||
                            !(directory ? name.StartsWith(selector, StringComparison.Ordinal) : name == selector))
                        {
                            continue;
                        }
                        string hash = Text(hashes[name]);
                        if (name == "manifest.json" || file.Length > SceneFileLimit || hash.Length != 64 ||
                            !hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                        {
                            throw new InvalidDataException("场景资源无效 " + name);
                        }
                        matched = true;
                        sceneFiles[name] = hash;
                    }
                    if (!matched)
                    {
                        throw new InvalidDataException("没有匹配的场景资源 " + selector);
                    }
                }
            }
            long eager = 0;
            long deferred = 0;
            foreach (var file in archive.Entries)
            {
                if (sceneFiles.ContainsKey(file.FullName))
                {
                    deferred += file.Length;
                }
                else
                {
                    eager += file.Length;
                }
            }
            if (eager > ContentLimit || deferred > 96 * 1024 * 1024)
            {
                throw new InvalidDataException("插件内容超出解压预算");
            }
            return (int)eager;
        }

        internal int ContentBytes
        {
            get; private set;
        }

        private static ScenePack ReadArchive(ZipArchive archive, SceneCatalog catalog, bool inspect = false, Action<ScenePackTarget> checkTarget = null)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sceneFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            if (archive.Entries.Count > 256)
            {
                throw new InvalidDataException("场景包文件过多");
            }
            foreach (var entry in archive.Entries)
            {
                string path = entry.FullName;
                string name = path.EndsWith("/", StringComparison.Ordinal) ? path[..^1] : path;
                if (path.Length > 256 || name.Contains(':') || name.Contains('\\') || name.Any(char.IsControl)
                    || name.Split('/').Any(part => part is "" or "." or "..") || !paths.Add(name.Normalize())
                    || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 || entry.Length > ContentLimit)
                {
                    throw new InvalidDataException("非法、重复或过大的场景包条目 " + path);
                }
            }

            JObject hashes = null;
            var files = new Dictionary<string, byte[]>();
            byte[] Read(string name, int limit)
            {
                var entry = archive.GetEntry(name);
                if (entry == null || entry.Length < 1 || entry.Length > limit || name == "manifest.json" && hashes != null)
                {
                    throw new InvalidDataException("包内资源不存在或大小无效 " + name);
                }
                if (!files.TryGetValue(name, out var data))
                {
                    if (sceneFiles.ContainsKey(name))
                    {
                        throw new InvalidDataException("不能在插件初始化时读取场景资源 " + name);
                    }
                    using var stream = entry.Open();
                    data = ReadExact(stream, (int)entry.Length);
                    if (hashes != null && Text(hashes[name]) != Digest(data))
                    {
                        throw new InvalidDataException("包内文件摘要不符 " + name);
                    }
                    files.Add(name, data);
                }
                return data;
            }

            var manifest = Document(Read("manifest.json", 1024 * 1024));
            if (manifest["formatVersion"]?.Type != JTokenType.Integer || (int)manifest["formatVersion"] != 1 ||
                manifest["entries"] is not JArray entries || entries.Count is 0 or > 128)
            {
                throw new InvalidDataException("需要 PAL3Pack v1 清单和 entries");
            }
            string id = Text(manifest["id"]);
            var target = ScenePackTarget.FromDirectory(id) ?? throw new InvalidDataException("无效的插件 ID " + id);
            checkTarget?.Invoke(target);
            string version = Text(manifest["version"]);
            if (!System.Version.TryParse(version, out var parsed) || parsed.Build < 0 || parsed.Revision != -1 || parsed.ToString() != version)
            {
                throw new InvalidDataException("版本号必须为三段数字");
            }
            var games = Strings(manifest["games"], 2);
            if (!games.Contains(GameConstants.AppName) || games.Any(g => g is not ("PAL3" or "PAL3A")) || games.Distinct().Count() != games.Length)
            {
                throw new InvalidDataException("插件不适用于当前作品");
            }
            string[] requires = manifest["requires"] == null ? Array.Empty<string>() : Strings(manifest["requires"], 128);
            if (requires.Any(r => !ScenePackTarget.ValidId(r) || r == id) || requires.Distinct().Count() != requires.Length)
            {
                throw new InvalidDataException("插件依赖无效");
            }
            if (manifest["sha256"] != null)
            {
                hashes = manifest["sha256"] as JObject ?? throw new InvalidDataException("需要文件摘要表");
            }

            int contentBytes = ClassifyResources(archive, manifest["load"], hashes, sceneFiles);
            var rules = new ScenePackRules
            {
                id = id,
                title = DisplayText(manifest["title"] ?? manifest["name"], id, 80),
                description = DisplayText(manifest["description"], "", 240),
                edition = games.Length == 2 ? "*" : games[0],
                requires = requires
            };
            var bindings = new List<ScenePackRule>();
            var pack = new ScenePack(target, parsed, requires, rules)
            {
                ContentBytes = contentBytes,
                _sceneFiles = sceneFiles,
                _addresses = entries.OfType<JObject>().Select(item => item["target"]?.ToString()).ToArray()
            };
            if (inspect)
            {
                foreach (var item in entries)
                {
                    pack._supported &= catalog.Supports(Text(item["target"]), Text(item["mode"], "replace"));
                }
                return pack;
            }
            foreach (var token in entries)
            {
                if (token is not JObject entry)
                {
                    throw new InvalidDataException("无效的插件条目");
                }
                Fields(entry, "target", "mode", "value", "source", "scope");
                var handler = catalog.Resolve(Text(entry["target"]));
                var scope = entry["scope"] as JObject;
                if (entry["scope"] != null && (scope == null || scope.Count == 0))
                {
                    throw new InvalidDataException("无效的 scope");
                }
                if (scope != null)
                {
                    Fields(scope, "include", "exclude");
                }
                var mode = Text(entry["mode"], "replace");
                var rule = new ScenePackRule
                {
                    Capability = handler,
                    disable = mode == "disable",
                    append = mode == "add",
                    merge = mode == "merge",
                    include = Filters(scope?["include"], true),
                    exclude = Filters(scope?["exclude"], false)
                };
                bindings.Add(rule);
                int payloads = (entry["source"] == null ? 0 : 1) + (entry["value"] == null ? 0 : 1);
                if (!handler.Supports(mode) || payloads != (rule.disable ? 0 : 1))
                {
                    throw new InvalidDataException("操作和条目内容不匹配 " + entry.Path);
                }
                if (rule.disable)
                {
                    continue;
                }
                string source = Text(entry["source"], "");
                if (source.EndsWith("/", StringComparison.Ordinal))
                {
                    source += handler.Target[(handler.Target.LastIndexOf('/') + 1)..] + ".json";
                }
                if (source == "manifest.json")
                {
                    throw new InvalidDataException("不能将清单用作资源");
                }
                var value = source.Length == 0 ? entry["value"] as JObject : Document(Read(source, 1024 * 1024));
                if (value == null)
                {
                    throw new InvalidDataException("场景内容需要 JSON 对象");
                }
                handler.Decode(pack, rule, source, value, Read);
            }
            rules.entries = bindings.ToArray();
            foreach (var rule in rules.entries)
            {
                foreach (var scope in rule.include.Concat(rule.exclude))
                {
                    scope.Validate(rules.edition, rule.Layered);
                }
            }
            // A module can share assets across its own entries, never claim another decoder's data.
            foreach (var group in bindings.Where(r => !r.disable && r.Capability.Finish != null).GroupBy(r => r.Capability.Finish))
            {
                group.Key(pack, group.ToArray(), Read, name => archive.GetEntry(name) != null);
            }
            return pack;
        }
    }
}
