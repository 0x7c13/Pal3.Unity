// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using Scene.Details;
    using Settings;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private int _packIndex;

        private void ShowScenePacks()
        {
            var store = ScenePackStore.Current;
            List<(ScenePackTarget Target, bool Enabled)> targets;
            bool editable;
            try
            {
                targets = store.Installed(out editable);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LibraryMessage("插件管理", "无法读取插件目录，请检查存储权限。", ResumeSettings);
                return;
            }
            _packIndex = Mathf.Clamp(_packIndex, 0, Math.Max(0, targets.Count - 1));
            var page = new LibraryPage("插件管理", ResumeSettings)
            {
                Index = _packIndex,
                FocusTools = true,
                Selected = i => _packIndex = i,
                Status = $"已安装  {targets.Count}",
                Description = "尚未安装插件。请选择 .pal3pack 文件导入。",
                Illustration = Expansion ? "Boardwalk" : "Bridge",
                PreviewFirst = true
            };
            var dependencies = new Dictionary<string, string[]>();
            string hint = ScenePackHint(_gameSettings, editable);
            foreach (var (target, enabled) in targets)
            {
                string title = target.Id;
                string description = "未安装";
                string version = "";
                string warning = null;
                bool installed = store.Exists(target);
                bool supported = false;
                if (installed)
                {
                    try
                    {
                        var info = store.Inspect(target);
                        title = info.Title;
                        description = string.IsNullOrEmpty(info.Description) ? "暂无简介" : info.Description;
                        supported = info.Supported;
                        if (enabled && supported)
                            dependencies.Add(target.Id, info.Requires);
                        version = (info.Universal ? "通用" : "本作") + " · " + info.Version;
                        if (!supported)
                        {
                            warning = "当前版本不支持";
                        }
                    }
                    catch (Exception)
                    {
                        description = "读取失败，请重新导入";
                    }
                }
                string origin = store.IsBuiltIn(target) ? "内置" : "导入";
                string state = !installed ? "缺失" : !supported ? "不可用" : enabled ? "已启用" : "已停用";
                string detail = $"{origin}  ·  {version}\n{description}\n\n{hint}";
                if (warning != null)
                    detail = warning + "\n" + detail;
                Action toggle = editable && installed && (supported || enabled)
                    ? () => ChangePack(() => store.SetEnabled(target, !enabled)) : null;
                page.Add(title, state, toggle, detail, toggle == null ? null : enabled ? "停用" : "启用").ValueOnly = true;
            }
            var ready = ScenePackStore.ResolveDependencies(dependencies.Select(pair => (pair.Key, pair.Value)));
            for (int i = 0; i < targets.Count; i++)
            {
                var row = page.Rows[i];
                string id = targets[i].Target.Id;
                if (!dependencies.TryGetValue(id, out var requires) || ready.Contains(id))
                    continue;
                row.Value = "已暂停";
                row.Detail = "依赖不可用：" + string.Join("、", requires.Where(dependency => !ready.Contains(dependency))) + "\n" + row.Detail;
            }
            page.Tool("导入插件", PickScenePack);
            page.Tool(_gameSettings.ToonSceneDetails ? "全局已启用" : "全局已停用",
                () => ChangePack(() => _gameSettings.ToonSceneDetails = !_gameSettings.ToonSceneDetails));
            if (targets.Any(t => !store.IsBuiltIn(t.Target)))
                page.Tool("卸载所选", () =>
                {
                    var target = targets[page.Index].Target;
                    if (store.IsBuiltIn(target) || !store.Exists(target))
                    {
                        LibraryMessage("无法卸载", "只能卸载已导入的插件。", ShowScenePacks);
                        return;
                    }
                    ConfirmAction($"卸载「{page.Rows[page.Index].Name}」？\n{target.Id}", "卸载", ShowScenePacks,
                        () => ChangePack(() => store.Uninstall(target)));
                });
            ShowLibrary(page);
        }

        internal static string ScenePackHint(GameSettings settings, bool editable)
        {
            if (!editable)
            {
                return "插件配置读取失败，已暂停应用。请检查 profile.json。";
            }
            if (!settings.ToonSceneDetails)
            {
                return "已全局禁用插件，重新启用后沿用各插件的开关设置。";
            }
            if (settings.EnhancedGraphicsActive != settings.ToonRendering)
            {
                return settings.EnhancedGraphicsActive
                    ? "当前为增强版。重新加载后将切换到原版，场景插件将暂停生效。"
                    : "当前为原版。重新加载后将切换到增强版，已启用的场景插件才会生效。";
            }
            if (!settings.EnhancedGraphicsActive)
            {
                return "请在「视觉效果 → 画面风格」选择增强版，重新加载后生效。";
            }
            return "同范围下靠后的插件优先。停用插件时，依赖它的插件也会暂停。";
        }

        private void ChangePack(Action change)
        {
            try
            {
                change();
                ShowScenePacks();
            }
            catch (Exception error)
            {
                LibraryMessage("插件操作失败", error.GetBaseException().Message, ShowScenePacks);
            }
        }

        private Task ConfirmScenePackAsync(string path) => RunPackImportAsync(path, null);

        private async Task RunPackImportAsync(string path, Func<ScenePackStore.StagedImport> stage)
        {
            string status = stage == null ? "正在读取并检查插件……" : "正在写入并校验插件……";
            var owner = LibraryLoading("导入插件", status, ShowScenePacks);
            bool OwnsPage() => OwnsLibraryPage(owner);
            try
            {
                if (stage != null)
                {
                    using var staged = await RunPackWorkerAsync(stage);
                    if (OwnsPage())
                    {
                        staged.Apply();
                        ShowScenePacks();
                    }
                    return;
                }

                var store = ScenePackStore.Current;
                var pack = await RunPackWorkerAsync(() =>
                {
                    return store.PrepareImport(ScenePack.ReadFile(path), Path.GetExtension(path));
                });
                if (!OwnsPage())
                    return;

                bool replace = store.Exists(pack.Target);
                string action = replace ? "替换" : "安装";
                string note = replace ? "原包将被覆盖，不保留旧版。" : "";
                ConfirmAction($"{action} {pack.Title}（{pack.Version}）？\n{pack.Target.Id}\n{note}", action, ShowScenePacks,
                    () => _ = RunPackImportAsync(path, pack.Stage));
            }
            catch (Exception error)
            {
                if (OwnsPage())
                    LibraryMessage("无法导入插件", error.GetBaseException().Message, ShowScenePacks);
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // The single-threaded WebGL player has no worker to race against a timer.
        private static Task<T> RunPackWorkerAsync<T>(Func<T> work) => Task.FromResult(work());
#else
        private static async Task<T> RunPackWorkerAsync<T>(Func<T> work)
        {
            using var timer = new System.Threading.CancellationTokenSource();
            var worker = Task.Run(work);
            if (await Task.WhenAny(worker, Task.Delay(TimeSpan.FromSeconds(30), timer.Token)) == worker)
            {
                timer.Cancel();
                return await worker;
            }

            // A blocked provider may finish later. Only the waiting page can publish a staged file.
            _ = worker.ContinueWith(late =>
            {
                if (late.IsFaulted)
                    _ = late.Exception;
                else if (late.Status == TaskStatus.RanToCompletion && late.Result is ScenePackStore.StagedImport staged)
                    staged.Dispose();
            }, TaskScheduler.Default);
            throw new TimeoutException("导入插件超时，未安装插件。请检查文件后重试。");
        }
#endif

        private void PickScenePack()
        {
            if (FileBrowserIsBusy())
                return;
            if (_openOriginalDocuments == null)
            {
                BrowseDocuments("导入插件", OriginalDocumentKind.Plugin, false, ShowScenePacks,
                    files => _ = ConfirmScenePackAsync(files[0]));
                return;
            }
            Pal3.Instance.StartCoroutine(PickPlugin());
        }

        private System.Collections.IEnumerator PickPlugin()
        {
            using var request = _openOriginalDocuments(OriginalDocumentKind.Plugin);
            if (request == null)
            {
                LibraryMessage("导入插件", "无法打开文件选择器。", ShowScenePacks);
                yield break;
            }
            var owner = LibraryLoading("导入插件", "请选择一个 .pal3pack 文件", ShowScenePacks);
            while (OwnsLibraryPage(owner))
            {
                var selection = request.Poll();
                if (selection.Status == OriginalDocumentStatus.Pending)
                {
                    yield return null;
                    continue;
                }
                if (selection.Status == OriginalDocumentStatus.Selected && selection.Paths.Length == 1)
                {
                    var task = ConfirmScenePackAsync(selection.Paths[0]);
                    while (!task.IsCompleted)
                        yield return null;
                }
                else if (selection.Status == OriginalDocumentStatus.Cancelled)
                    ShowScenePacks();
                else
                    LibraryMessage("导入失败", selection.Error ?? "请选择一个 .pal3pack 文件。", ShowScenePacks);
                yield break;
            }
        }
    }
}
