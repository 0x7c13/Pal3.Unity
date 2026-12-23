// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.IO;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Linq;
    using Newtonsoft.Json.Linq;
    using Constants;
    using UnityEngine;

    // Only a small index changes on activation. A revision stays immutable while it is referenced.
    internal sealed class ScenePackStore
    {
        private static ScenePackStore _current;

        internal static ScenePackStore Current
        {
            get => _current ??= new ScenePackStore(Application.persistentDataPath, bundle: ScenePackBundle.FromResources(),
                deviceMemoryMiB: SystemInfo.systemMemorySize);
#if UNITY_EDITOR
            set => _current = value;
#endif
        }

        internal bool HasCapabilities => _catalog.HasCapabilities;

        private readonly string _directory;
        private readonly string _root;
        private readonly SceneCatalog _catalog;
        private readonly ScenePackBundle _bundle;
        private readonly bool _preloading;

        internal bool IsBuiltIn(ScenePackTarget target) => _bundle?.Hash(target.Id) != null;

        private void RequireUserPack(ScenePackTarget target)
        {
            if (IsBuiltIn(target))
            {
                throw new InvalidOperationException("内置插件随游戏更新，只能启用或禁用。");
            }
        }

        private sealed class PreloadBatch
        {
            internal ScenePackStore Worker;
            internal CancellationToken Cancellation;
            internal readonly List<ScenePackTarget> Missing = new();
            internal Task Reading;
        }

        private PreloadBatch _preload;
        private Task _warmUp;
        private CancellationToken _warmUpCancellation;
        private bool _underPressure;
        private volatile int _preloadGeneration;

        private void ClearDecodedCache()
        {
            _loaded.Clear();
            _recency.Clear();
            _cacheBytes = 0;
        }

        private void StopPreload(bool transferring = false)
        {
            _preloadGeneration++;
            var worker = _preload?.Worker;
            _preload = null;
            _warmUp = null;
            _warmUpCancellation = default;
            if (worker != null)
            {
                lock (worker._loaded)
                {
                    // A decode already in progress must not refill the retired cache.
                    worker.CacheBudget = 0;
                    if (!transferring)
                    {
                        worker.ClearDecodedCache();
                    }
                }
            }
        }

        private void DiscardCanceledPreload()
        {
            if (_warmUpCancellation.IsCancellationRequested || _preload?.Cancellation.IsCancellationRequested == true)
            {
                StopPreload();
            }
        }

        internal static void TrimCurrent() => _current?.TrimCache();

        internal void TrimCache()
        {
            // Drop only reloadable references. Never publish a worker's old cache after a warning.
            _underPressure = true;
            CacheBudget = 16 * 1024 * 1024;
            DiscardCache();
        }

        internal void DiscardCache()
        {
            StopPreload();
            ClearDecodedCache();
            _summaries.Clear();
        }

        // Called on Unity's main thread. First reuse revisions already on disk, then
        // acquire one missing built-in at a time. No Resources access on the worker.
        internal Task WarmUpAsync(CancellationToken cancellation)
        {
            DiscardCanceledPreload();
            if (_warmUp is { IsCompleted: false })
            {
                return _warmUp;
            }
            var reading = PreloadAsync(cancellation);
            if (_preload == null || SynchronizationContext.Current == null)
            {
                return reading;
            }
            _warmUpCancellation = cancellation;
            return _warmUp = FinishWarmUpAsync(_preload, cancellation);
        }

        private async Task FinishWarmUpAsync(PreloadBatch batch, CancellationToken cancellation)
        {
            int generation = _preloadGeneration;
            bool Stopped() => generation != _preloadGeneration || cancellation.IsCancellationRequested ||
                batch.Cancellation.IsCancellationRequested;

            int mainThread = Environment.CurrentManagedThreadId;
            // Publish the in-flight task before any resource callback can reenter,
            // including when the disk read finishes just as this method starts.
            await Task.Yield();
            await batch.Reading;
            if (generation != _preloadGeneration || Environment.CurrentManagedThreadId != mainThread)
            {
                return;
            }
            if (Stopped())
            {
                StopPreload();
                return;
            }
            CollectPreload();
            foreach (var target in batch.Missing)
            {
                if (Stopped() || Environment.CurrentManagedThreadId != mainThread)
                {
                    return;
                }
                if (_loaded.ContainsKey(target.Id))
                {
                    continue;
                }

                string temp = null;
                try
                {
                    var staged = await StageBuiltInAsync(target, Stopped);
                    temp = staged.Temp;
                    if (Stopped() || Environment.CurrentManagedThreadId != mainThread)
                    {
                        return;
                    }
                    // A synchronous reader may already have restored this revision.
                    if (!_loaded.ContainsKey(target.Id))
                    {
                        string path = staged.Pack.InstalledPath;
                        Publish(temp, path, null);
                        temp = null;
                        string hash = _bundle.Hash(target.Id);
                        Remember(target.Id, hash, new FileInfo(path), staged.Pack);
                        CleanDirectory(Path.GetDirectoryName(path), hash);
                    }
                }
                catch (Exception)
                {
                    // Best effort. Active will retry and report any persistent error.
                }
                finally
                {
                    if (temp != null)
                    {
                        DeleteUnused(temp);
                    }
                }
            }
        }

        private Task<(ScenePack Pack, string Temp)> StageBuiltInAsync(ScenePackTarget target, Func<bool> stopped)
        {
            byte[] bytes = _bundle.ReadBytes(target.Id);
            return Task.Run(() =>
            {
                if (stopped())
                {
                    return default;
                }
                var pack = DecodeBuiltIn(target, bytes);
                pack.InstalledPath = _bundle.PathFor(target.Id);
                if (stopped())
                {
                    return default;
                }
                string temp = WriteTemporary(pack.InstalledPath, bytes);
                if (stopped())
                {
                    DeleteUnused(temp);
                    return default;
                }
                return (pack, temp);
            });
        }

        // Work in an isolated, read-only store. Do not publish selection, fire events,
        // recover a broken index or allocate scene objects on the worker.
        internal Task PreloadAsync(CancellationToken cancellation)
        {
            DiscardCanceledPreload();
            if (_underPressure || _preload != null || _warmUp is { IsCompleted: false } ||
                _loaded.Count != 0 || (_bundle == null && !Directory.Exists(_directory)))
            {
                return _preload?.Reading ?? Task.CompletedTask;
            }
            int generation = _preloadGeneration;
            var worker = new ScenePackStore(_root, _catalog, _bundle, preloading: true) { CacheBudget = CacheBudget };
            var batch = new PreloadBatch { Worker = worker, Cancellation = cancellation };
            _preload = batch;
            batch.Reading = Task.Run(() =>
            {
                try
                {
                    foreach (var row in worker.Profile(worker.ReadProfile())["packs"])
                    {
                        if (generation != _preloadGeneration || cancellation.IsCancellationRequested)
                        {
                            return;
                        }
                        if ((bool)row["enabled"])
                        {
                            var target = ScenePackTarget.FromDirectory((string)row["id"]);
                            try
                            {
                                worker.Read(target);
                            }
                            catch (Exception error) when (IsBuiltIn(target) && error is IOException or InvalidDataException)
                            {
                                batch.Missing.Add(target);
                            }
                            catch (Exception)
                            {
                                // Isolate a failed revision. Active reports it on the main thread.
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // The main thread reports malformed profiles.
                }
            });
            return batch.Reading;
        }

        private void CollectPreload(bool takeOver = false)
        {
            var batch = _preload;
            if (takeOver)
            {
                StopPreload(transferring: true);
            }
            if (batch == null || !takeOver && !batch.Reading.IsCompleted)
            {
                return;
            }
            _preload = null;
            // Take a bounded snapshot even if the worker is decoding the next revision.
            // Only its LRU update shares this lock. Disk access and decoding stay outside.
            var worker = batch.Worker;
            (string Id, string Hash, DateTime Stamp, long Length, ScenePack Pack)[] ready;
            lock (worker._loaded)
            {
                if (batch.Cancellation.IsCancellationRequested)
                {
                    worker.ClearDecodedCache();
                    return;
                }
                ready = worker._recency.Select(id =>
                {
                    var cached = worker._loaded[id];
                    return (id, cached.Hash, cached.Stamp, cached.Length, cached.Pack);
                }).ToArray();
                worker.ClearDecodedCache();
            }
            foreach (var entry in ready)
            {
                string id = entry.Id;
                var file = new FileInfo(entry.Pack.InstalledPath);
                // The game or installer can have already touched a revision.
                if (!_loaded.ContainsKey(id) && file.Exists && file.Length == entry.Length &&
                    file.LastWriteTimeUtc == entry.Stamp)
                {
                    Remember(id, entry.Hash, file, entry.Pack);
                }
            }
        }

        // A listener must either apply the new selection or leave its scene intact on failure.
        internal event Action Changed;

        private bool _notifying;

        internal ScenePackStore(string userDirectory, SceneCatalog catalog = null, ScenePackBundle bundle = null, bool preloading = false, int deviceMemoryMiB = 0)
        {
            if (string.IsNullOrEmpty(userDirectory))
            {
                throw new ArgumentException("缺少用户目录");
            }
            _root = userDirectory;
            _catalog = catalog ?? ScenePack.Catalog;
            _bundle = bundle;
            _preloading = preloading;
            // Capacity is a ceiling, not a reservation. Unknown devices use the baseline.
            int budgetMiB = deviceMemoryMiB switch
            {
                > 0 and <= 3072 => 16,
                >= 8192 => 48,
                _ => 24
            };
            CacheBudget = budgetMiB * 1024 * 1024;
            _directory = Path.Combine(userDirectory, "ScenePacks", GameConstants.AppName);
        }

        private string Index(ScenePackTarget target) => Path.Combine(_directory, target.Id, "active");

        private string PackagePath(ScenePackTarget target, string hash) =>
            Path.Combine(_directory, target.Id, hash + ScenePackTarget.Suffix);

        internal string ProfilePath => Path.Combine(_directory, "profile.json");

        private const int MaxProfileBytes = 1024 * 1024;

        private static JObject NewRow(string id) => new JObject { ["id"] = id, ["enabled"] = true };

        private JObject Profile(byte[] data, List<ScenePackTarget> installed = null)
        {
            if (data == null)
            {
                // Pre-profile installs were enabled by default.
                return new JObject
                {
                    ["game"] = GameConstants.AppName,
                    ["packs"] = new JArray((installed ?? Targets()).Select(target => NewRow(target.Id)))
                };
            }
            var doc = ScenePack.Document(data);
            if (ScenePack.Text(doc["game"]) != GameConstants.AppName || doc["packs"] is not JArray rows)
            {
                throw new InvalidDataException("当前作品的插件配置无效");
            }
            var seen = new HashSet<string>();
            foreach (var row in rows)
            {
                if (row is not JObject item || item["enabled"]?.Type != JTokenType.Boolean)
                {
                    throw new InvalidDataException("插件配置缺少开关");
                }
                var id = ScenePack.Text(item["id"]);
                if (!ScenePackTarget.ValidId(id) || !seen.Add(id))
                {
                    throw new InvalidDataException("插件 ID 无效或重复 " + id);
                }
            }
            // A client update can introduce new built-ins. Keep existing choices and relative order.
            if (_bundle != null)
            {
                foreach (string id in _bundle.Ids.Where(id => !seen.Contains(id)))
                {
                    rows.Add(NewRow(id));
                }
            }
            return doc;
        }

        private byte[] ReadProfile() => File.Exists(ProfilePath) ? ScenePack.ReadFile(ProfilePath, MaxProfileBytes) : null;

        private byte[] EditProfile(ScenePackTarget target, bool uninstall)
        {
            // Replacing the current file never edits user preferences.
            if (!uninstall && Exists(target))
            {
                return null;
            }
            var bytes = ReadProfile();
            var doc = Profile(bytes);
            var rows = (JArray)doc["packs"];
            var row = rows.FirstOrDefault(item => (string)item["id"] == target.Id);
            if (uninstall && row != null)
            {
                row.Remove();
            }
            else if (row == null && !uninstall)
            {
                rows.Add(NewRow(target.Id));
            }
            else if (bytes != null)
            {
                return null;
            }
            return ProfileBytes(doc);
        }

        private static byte[] ProfileBytes(JObject doc)
        {
            var result = Encoding.UTF8.GetBytes(doc.ToString());
            if (result.Length > MaxProfileBytes)
            {
                throw new InvalidDataException("插件配置超过 1 MiB");
            }
            return result;
        }

        private static bool IsProfileReadError(Exception error) =>
            error is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException or DecoderFallbackException;

        internal List<(ScenePackTarget Target, bool Enabled)> Installed() => Installed(out _);

        internal List<(ScenePackTarget Target, bool Enabled)> Installed(out bool editable)
        {
            var targets = Targets();
            JObject profile;
            try
            {
                profile = Profile(ReadProfile(), targets);
                editable = true;
            }
            catch (Exception error) when (IsProfileReadError(error))
            {
                // Keep uninstall available without overwriting an unreadable profile.
                editable = false;
                return targets.Select(target => (target, false)).ToList();
            }
            var remaining = targets.ToDictionary(target => target.Id);
            var result = new List<(ScenePackTarget, bool)>();
            foreach (var row in profile["packs"])
            {
                if (remaining.Remove((string)row["id"], out var target))
                {
                    result.Add((target, (bool)row["enabled"]));
                }
            }
            foreach (var target in targets)
            {
                if (remaining.ContainsKey(target.Id))
                {
                    result.Add((target, false));
                }
            }
            return result;
        }

        internal void SetEnabled(ScenePackTarget target, bool enabled)
        {
            if (!Exists(target))
            {
                throw new InvalidOperationException("尚未安装 " + target.Id);
            }
            var bytes = ReadProfile();
            var doc = Profile(bytes);
            var rows = (JArray)doc["packs"];
            var row = rows.FirstOrDefault(item => (string)item["id"] == target.Id);
            if ((row != null && (bool)row["enabled"]) == enabled)
            {
                return;
            }
            if (row == null)
            {
                rows.Add(NewRow(target.Id));
            }
            else
            {
                row["enabled"] = enabled;
            }
            Commit(write => write(ProfilePath, ProfileBytes(doc)));
        }

        // Raw profile order, including disabled entries. Null means highest precedence.
        internal void MoveBefore(ScenePackTarget target, ScenePackTarget before)
        {
            var bytes = ReadProfile();
            var doc = Profile(bytes);
            var rows = (JArray)doc["packs"];
            JToken Find(ScenePackTarget key) => rows.FirstOrDefault(item => (string)item["id"] == key.Id)
                ?? throw new InvalidOperationException("插件未列入配置 " + key.Id);
            var row = Find(target);
            var anchor = before == null ? null : Find(before);
            if (row == anchor || row.Next == anchor)
            {
                return;
            }
            row.Remove();
            if (anchor == null)
            {
                rows.Add(row);
            }
            else
            {
                anchor.AddBeforeSelf(row);
            }
            Commit(write => write(ProfilePath, ProfileBytes(doc)));
        }

        private delegate void WriteFile(string path, byte[] bytes, string staged = null);

        // A single host operation. Temporary files exist only until the live scene accepts the change.
        private void Commit(Action<WriteFile> change, ScenePackTarget changed = null)
        {
            if (_notifying)
            {
                throw new InvalidOperationException("不能在应用插件时再次修改配置");
            }
            var writes = new Stack<(string Path, string Original)>();
            void Write(string path, byte[] bytes, string staged = null)
            {
                string original = File.Exists(path) ? path + "." + Guid.NewGuid().ToString("N") + ".tmp" : null;
                if (staged != null)
                {
                    Publish(staged, path, original);
                }
                else if (bytes != null)
                {
                    WriteAtomic(path, bytes, original);
                }
                else if (original != null)
                {
                    File.Move(path, original);
                }
                else
                {
                    return;
                }
                writes.Push((path, original));
            }

            var listeners = Changed?.GetInvocationList() ?? Array.Empty<Delegate>();
            int applied = 0;
            _notifying = true;
            try
            {
                StopPreload();
                change(Write);
                for (; applied < listeners.Length; applied++)
                {
                    ((Action)listeners[applied])();
                }
            }
            catch
            {
                if (changed != null)
                {
                    Forget(changed.Id);
                }
                foreach (var (path, original) in writes)
                {
                    if (original == null)
                    {
                        File.Delete(path);
                    }
                    else if (File.Exists(path))
                    {
                        File.Replace(original, path, null);
                    }
                    else
                    {
                        File.Move(original, path);
                    }
                }
                while (applied > 0)
                {
                    try
                    {
                        ((Action)listeners[--applied])();
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("重新应用原插件配置失败 " + error.Message);
                    }
                }
                throw;
            }
            finally
            {
                _notifying = false;
            }
            foreach (var (_, original) in writes)
            {
                if (original != null)
                {
                    DeleteUnused(original);
                }
            }
        }

        internal List<ScenePackTarget> Targets()
        {
            var result = new List<ScenePackTarget>();
            if (_bundle != null)
            {
                result.AddRange(_bundle.Ids.Select(ScenePackTarget.FromDirectory));
            }
            if (Directory.Exists(_directory))
            {
                foreach (string path in Directory.EnumerateDirectories(_directory))
                {
                    var target = ScenePackTarget.FromDirectory(Path.GetFileName(path));
                    if (target != null && !IsBuiltIn(target) && Exists(target))
                    {
                        result.Add(target);
                    }
                }
            }
            result.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return result;
        }

        internal IEnumerable<ScenePack> Active(ScenePack preview = null)
        {
            if (preview != null)
            {
                RequireUserPack(preview.Target);
            }
            // Take over all remaining loads without waiting for or retaining a second cache.
            CollectPreload(takeOver: true);
            List<(string Id, bool Enabled)> rows;
            try
            {
                rows = Profile(ReadProfile())["packs"].Select(row => ((string)row["id"], (bool)row["enabled"])).ToList();
            }
            catch (Exception error) when (preview == null && IsProfileReadError(error))
            {
                Debug.LogWarning("插件配置无法读取，跳过所有增强包 " + error.Message);
                yield break;
            }
            if (preview != null && !rows.Any(row => row.Id == preview.Target.Id))
            {
                rows.Add((preview.Target.Id, true));
            }
            // Reuse warm packs before a cache miss can evict them. Emit in profile order below.
            var loaded = new Dictionary<string, ScenePack>();
            foreach (var (id, enabled) in rows.OrderByDescending(row => _loaded.ContainsKey(row.Id)))
            {
                if (!enabled && id != preview?.Target.Id)
                {
                    continue;
                }
                var target = ScenePackTarget.FromDirectory(id);
                ScenePack pack;
                try
                {
                    pack = id == preview?.Target.Id ? preview : Read(target);
                    if (pack == null)
                    {
                        continue;
                    }
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"跳过增强包 {target.Id} {error.Message}");
                    continue;
                }
                loaded.Add(id, pack);
            }

            // Resolve dependencies separately from the player's precedence order.
            var queue = new Queue<string>();
            var ready = new HashSet<string>();
            var pending = new Dictionary<string, int>();
            var dependents = new Dictionary<string, List<string>>();
            foreach (var pack in loaded.Values)
            {
                string id = pack.Target.Id;
                if (pack.Requires.Length == 0)
                {
                    queue.Enqueue(id);
                }
                pending[id] = pack.Requires.Length;
                foreach (var dependency in pack.Requires)
                {
                    if (!dependents.TryGetValue(dependency, out var list))
                    {
                        dependents[dependency] = list = new List<string>();
                    }
                    list.Add(id);
                }
            }
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                ready.Add(id);
                if (!dependents.TryGetValue(id, out var list))
                {
                    continue;
                }
                foreach (string dependent in list)
                {
                    if (--pending[dependent] == 0)
                    {
                        queue.Enqueue(dependent);
                    }
                }
            }
            if (preview != null && !ready.Contains(preview.Target.Id))
            {
                throw new InvalidDataException("预览包依赖缺失、禁用或循环 " + preview.Target.Id);
            }
            foreach (var (id, _) in rows)
            {
                if (ready.Contains(id))
                {
                    yield return loaded[id];
                }
                else if (loaded.ContainsKey(id))
                {
                    Debug.LogWarning("插件依赖缺失、禁用或循环 " + id);
                }
            }
        }

        /// <summary>
        /// For handlers outside a scene. The last enabled pack with this address decides, and its
        /// dependencies must be enabled too. Summaries keep unrelated packs from being decoded.
        /// </summary>
        internal bool IsActive(string address)
        {
            if (!_catalog.Supports(address, "replace"))
            {
                return false;
            }
            try
            {
                var enabled = Installed().Where(row => row.Enabled).Select(row => row.Target).Reverse().ToList();
                foreach (var target in enabled)
                {
                    try
                    {
                        if (Array.IndexOf(Inspect(target).Addresses, address) < 0)
                        {
                            continue;
                        }
                        var pack = Read(target);
                        if (HasDependencies(pack, enabled, new HashSet<string> { target.Id }))
                        {
                            return !pack.Rules.entries.Last(rule => rule.Capability.Target == address).disable;
                        }
                        Debug.LogWarning("插件依赖缺失、禁用或循环 " + target.Id);
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning($"跳过增强包 {target.Id} {error.Message}");
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("无法读取插件目录 " + error.Message);
            }
            return false;
        }

        private bool HasDependencies(ScenePack pack, List<ScenePackTarget> enabled, HashSet<string> parents)
        {
            foreach (string id in pack.Requires)
            {
                var target = enabled.Find(item => item.Id == id);
                if (target == null || !parents.Add(id) || !HasDependencies(Read(target), enabled, parents))
                {
                    return false;
                }
                parents.Remove(id);
            }
            return true;
        }

        internal bool Exists(ScenePackTarget target) => IsBuiltIn(target) || File.Exists(Index(target));

        private static string WriteTemporary(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(data, 0, data.Length);
                file.Flush(true);
                return temp;
            }
            catch
            {
                DeleteUnused(temp);
                throw;
            }
        }

        private static void Publish(string temp, string path, string backup)
        {
            if (File.Exists(path))
            {
                File.Replace(temp, path, backup);
            }
            else
            {
                File.Move(temp, path);
            }
        }

        internal static void WriteAtomic(string path, byte[] data, string backup = null)
        {
            string temp = WriteTemporary(path, data);
            try
            {
                Publish(temp, path, backup);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        private string CurrentHash(ScenePackTarget target)
        {
            if (IsBuiltIn(target))
            {
                return _bundle.Hash(target.Id);
            }
            if (!Exists(target))
            {
                return null;
            }
            // Only the current digest is meaningful. A second line from an older build is ignored.
            string hash = Encoding.ASCII.GetString(ScenePack.ReadFile(Index(target), 129)).Split('\n')[0];
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException("增强包索引损坏");
            }
            return hash;
        }

        // The ZIP size is a poor predictor of resident cost. Scene resources are
        // streamed separately. Charge other uncompressed entries, plus a minimum
        // per pack to bound small descriptors. Unity resources belong to the scene.
        internal int CacheBudget
        {
            get; private set;
        }

        private readonly Dictionary<string, (string Hash, DateTime Stamp, long Length, ScenePack Pack, LinkedListNode<string> Node)> _loaded = new();
        private readonly Dictionary<string, (string Hash, DateTime Stamp, long Length, ScenePack.Info Info)> _summaries = new();
        private readonly LinkedList<string> _recency = new();
        private int _cacheBytes;

        private static int Charge(ScenePack pack) => Math.Max(pack.ContentBytes, 256 * 1024);

        private void Forget(string id)
        {
            _summaries.Remove(id);
            if (_loaded.Remove(id, out var entry))
            {
                _cacheBytes -= Charge(entry.Pack);
                _recency.Remove(entry.Node);
            }
        }

        private void Remember(string id, string hash, FileInfo file, ScenePack pack)
        {
            Forget(id);
            int bytes = Charge(pack);
            if (bytes > CacheBudget)
            {
                return;
            }
            while (_cacheBytes + bytes > CacheBudget)
            {
                Forget(_recency.First.Value);
            }
            _loaded.Add(id, (hash, file.LastWriteTimeUtc, file.Length, pack, _recency.AddLast(id)));
            _cacheBytes += bytes;
        }

        private ScenePack DecodeBuiltIn(ScenePackTarget target, byte[] bytes)
        {
            _bundle.Verify(target.Id, bytes);
            var pack = ScenePack.Parse(bytes, catalog: _catalog, preview: false);
            if (pack.Target.Id != target.Id)
            {
                throw new InvalidDataException("安装位置与场景不匹配");
            }
            return pack;
        }

        private ScenePack Load(ScenePackTarget target, string hash)
        {
            bool builtIn = IsBuiltIn(target);
            var path = builtIn ? _bundle.PathFor(target.Id) : PackagePath(target, hash);
            var file = new FileInfo(path);
            CollectPreload();
            // Profile IDs are unique. The worker only writes the handoff cache.
            if (!_preloading && _loaded.TryGetValue(target.Id, out var cached) &&
                cached.Hash == hash && file.Exists && file.LastWriteTimeUtc == cached.Stamp && file.Length == cached.Length)
            {
                _recency.Remove(cached.Node);
                _recency.AddLast(cached.Node);
                return cached.Pack;
            }
            ScenePack pack;
            byte[] restored = null;
            try
            {
                pack = ScenePack.ReadRevision(path, hash, _catalog);
            }
            catch (Exception error) when (builtIn && !_preloading && error is IOException or InvalidDataException)
            {
                // Decode the exact bytes verified against the build index. Avoid a second
                // full read and hash on first use. Deferred entries are checked when opened.
                restored = _bundle.ReadBytes(target.Id);
                pack = DecodeBuiltIn(target, restored);
            }
            if (pack.Target.Id != target.Id)
            {
                throw new InvalidDataException("安装位置与场景不匹配");
            }
            if (restored != null)
            {
                WriteAtomic(path, restored);
                file.Refresh();
                CleanDirectory(Path.GetDirectoryName(path), hash);
            }
            pack.InstalledPath = path;
            if (_preloading)
            {
                file.Refresh();
                lock (_loaded)
                {
                    Remember(target.Id, hash, file, pack);
                }
            }
            else
            {
                Remember(target.Id, hash, file, pack);
            }
            return pack;
        }

        internal ScenePack Read(ScenePackTarget target)
        {
            var hash = CurrentHash(target);
            return hash == null ? null : Load(target, hash);
        }

        // Display only. Never use an unverified summary for activation or cache it as a loaded pack.
        internal ScenePack.Info Inspect(ScenePackTarget target)
        {
            CollectPreload();
            string hash = CurrentHash(target) ?? throw new FileNotFoundException("增强包未安装");
            if (_loaded.TryGetValue(target.Id, out var cached) && cached.Hash == hash)
            {
                var file = new FileInfo(cached.Pack.InstalledPath);
                if (file.Exists && cached.Stamp == file.LastWriteTimeUtc && cached.Length == file.Length)
                {
                    return new ScenePack.Info(cached.Pack);
                }
            }
            if (IsBuiltIn(target))
            {
                return _bundle.Inspect(target.Id);
            }
            var revision = new FileInfo(PackagePath(target, hash));
            if (_summaries.TryGetValue(target.Id, out var summary) && summary.Hash == hash &&
                revision.Exists && revision.LastWriteTimeUtc == summary.Stamp && revision.Length == summary.Length)
            {
                return summary.Info;
            }
            // Keep the menu independent of the decoded content budget, including disabled packs.
            var info = ScenePack.Inspect(revision.FullName, target.Id, _catalog);
            if (_summaries.Count >= 128)
            {
                _summaries.Clear();
            }
            _summaries[target.Id] = (hash, revision.LastWriteTimeUtc, revision.Length, info);
            return info;
        }

        internal (ScenePackTarget Target, string Title, Version Version, Func<StagedImport> Stage) PrepareImport(byte[] bytes, string extension)
        {
            var pack = ScenePack.Parse(bytes, extension, _catalog, RequireUserPack, preview: false);
            string hash = ScenePack.Digest(bytes);
            return (pack.Target, pack.Rules.title, pack.Version, () => new StagedImport(this, pack, hash, bytes));
        }

        // The worker owns only a unique sibling file. It never edits the active index,
        // updates the shared cache or invokes scene listeners.
        internal sealed class StagedImport : IDisposable
        {
            private readonly ScenePackStore _store;
            private readonly ScenePack _pack;
            private readonly string _hash;
            private readonly DateTime _stamp;
            private readonly long _length;
            private string _temp;

            internal StagedImport(ScenePackStore store, ScenePack pack, string hash, byte[] bytes)
            {
                _store = store;
                _pack = pack;
                _hash = hash;
                _temp = WriteTemporary(store.PackagePath(pack.Target, hash), bytes);
                try
                {
                    var file = new FileInfo(_temp);
                    _stamp = file.LastWriteTimeUtc;
                    _length = file.Length;
                    if (ScenePack.FileDigest(_temp) != hash)
                    {
                        throw new InvalidDataException("待安装的插件已改变");
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal ScenePack Apply()
            {
                if (_temp == null)
                {
                    throw new ObjectDisposedException(nameof(StagedImport));
                }
                var file = new FileInfo(_temp);
                if (!file.Exists || file.Length != _length || file.LastWriteTimeUtc != _stamp)
                {
                    throw new InvalidDataException("待安装的插件已改变");
                }
                _store.InstallStaged(_temp, _pack, _hash);
                _temp = null;
                return _pack;
            }

            public void Dispose()
            {
                if (_temp != null)
                {
                    DeleteUnused(_temp);
                    _temp = null;
                }
            }
        }

        internal ScenePack Install(byte[] bytes, string extension = ScenePackTarget.Suffix)
        {
            using var staged = PrepareImport(bytes, extension).Stage();
            return staged.Apply();
        }

        private void InstallStaged(string temp, ScenePack pack, string hash)
        {
            var target = pack.Target;
            RequireUserPack(target);
            string path = PackagePath(target, hash);
            var update = EditProfile(target, false);
            Commit(write =>
            {
                write(path, null, temp);
                pack.InstalledPath = path;
                Remember(target.Id, hash, new FileInfo(path), pack);
                write(Index(target), Encoding.ASCII.GetBytes(hash));
                if (update != null)
                {
                    write(ProfilePath, update);
                }
            }, target);
            CleanDirectory(Path.GetDirectoryName(path), hash);
        }

        internal void Uninstall(ScenePackTarget target)
        {
            RequireUserPack(target);
            byte[] update = null;
            try
            {
                update = EditProfile(target, true);
            }
            catch (Exception error) when (IsProfileReadError(error))
            {
                Debug.LogWarning("已保留暂时无法读取的插件配置 " + error.Message);
            }
            Commit(write =>
            {
                write(Index(target), null);
                if (update != null)
                {
                    write(ProfilePath, update);
                }
            });
            Forget(target.Id);
            CleanDirectory(Path.GetDirectoryName(Index(target)), null);
        }

        private static void CleanDirectory(string directory, string keep)
        {
            try
            {
                if (!Directory.Exists(directory))
                {
                    return;
                }
                foreach (string path in Directory.EnumerateFiles(directory, "*" + ScenePackTarget.Suffix))
                {
                    string hash = Path.GetFileNameWithoutExtension(path);
                    if (hash.Length == 64 && hash.All(Uri.IsHexDigit) && hash != keep)
                    {
                        DeleteUnused(path);
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("无法清理未使用的包文件 " + error.Message);
            }
        }

        private static void DeleteUnused(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning("无法清理临时文件 " + error.Message);
            }
        }
    }
}
