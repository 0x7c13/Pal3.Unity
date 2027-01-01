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
    using UI.Options;

    public sealed partial class MainMenu
    {
        private string PluginImportTitle => T("导入插件", "匯入外掛");

        private List<SettingItem> ScenePackRows()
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
                return new List<SettingItem>
                {
                    new(T("插件目录", "外掛目錄"), "box", SettingPreview.PackAction,
                        T("无法读取插件目录，请检查存储权限。", "無法讀取外掛目錄，請檢查儲存權限。"), null)
                    {
                        LinkCaption = T("重试", "重試"), Open = () => OpenSettings(SettingsTab.Plugins)
                    }
                };
            }

            var settings = _gameSettings;
            string hint = ScenePackHint(settings, editable, UseTraditionalChinese);
            var rows = new List<SettingItem>
            {
                new(T("插件总开关", "外掛總開關"), "common", SettingPreview.Plugins,
                    T("统一启用或暂停场景插件。关闭后保留各插件的选择。", "統一啟用或暫停場景外掛。關閉後保留各外掛的選擇。"), hint)
                {
                    Value = settings.ToonSceneDetails ? 1 : 0,
                    Write = value => ChangePack(() => settings.ToonSceneDetails = value != 0)
                }
            };
            // Keep the link in place until the graphics change actually takes effect.
            if (!settings.EnhancedGraphicsActive)
            {
                rows.Add(new SettingItem(T("画面风格", "畫面風格"), "mountain", SettingPreview.PackAction,
                    T("场景插件需要增强版画面。", "場景外掛需要增強版畫面。"), hint)
                {
                    LinkCaption = T("前往设置", "前往設定"),
                    Open = () => OpenSettings(SettingsTab.Effects)
                });
            }
            var active = new Dictionary<string, string[]>();
            var entries = new Dictionary<string, SettingItem>();
            foreach (var (target, enabled) in targets)
            {
                bool builtIn = store.IsBuiltIn(target);
                bool installed = store.Exists(target);
                string title = target.Id;
                string description = T("未安装", "未安裝");
                string status = null;
                bool supported = false;
                if (installed)
                {
                    try
                    {
                        var info = store.Inspect(target);
                        title = info.Title;
                        description = string.IsNullOrEmpty(info.Description) ? T("暂无简介", "暫無簡介") : info.Description;
                        supported = info.Supported;
                        if (enabled && supported)
                            active.Add(target.Id, info.Requires);
                        string origin = builtIn ? T("内置", "內建") : T("导入", "匯入");
                        status = $"{origin} · {(info.Universal ? "通用" : "本作")} · {info.Version}";
                        if (!supported)
                            status = T("当前版本不支持", "目前版本不支援");
                    }
                    catch (Exception)
                    {
                        description = T("读取失败，请重新导入。", "讀取失敗，請重新匯入。");
                    }
                }
                var row = new SettingItem(title, "box", SettingPreview.Pack, description, status)
                {
                    PackId = target.Id,
                    BuiltInPack = builtIn,
                    Value = enabled ? 1 : 0
                };
                if (editable && installed && (supported || enabled))
                    row.Write = value => ChangePack(() => store.SetEnabled(target, value != 0));
                if (!installed || !supported)
                    row.ToggleCaption = !installed ? "缺失" : T("无效", "無效");
                else if (!editable || !settings.ToonSceneDetails || !settings.EnhancedGraphicsActive || !settings.ToonRendering)
                {
                    row.Description += $"\n{status}";
                    row.Note = hint;
                }
                entries.Add(target.Id, row);
                rows.Add(row);
                if (!builtIn && installed)
                {
                    string uninstall = T("卸载", "解除安裝");
                    rows.Add(new SettingItem(T("卸载插件", "解除安裝"), "box", SettingPreview.TextOnly, title, target.Id)
                    {
                        LinkCaption = uninstall,
                        Open = () => LibraryConfirm(uninstall, $"{uninstall}「{title}」？\n{target.Id}",
                            () => ChangePack(() =>
                            {
                                store.Uninstall(target);
                                OpenSettings(SettingsTab.Plugins, _returnRow - 1);
                            }), ResumeSettings, destructiveCaption: T("确认卸载", "確認解除安裝"))
                    });
                }
            }
            var ready = ScenePackStore.ResolveDependencies(active.Select(pair => (pair.Key, pair.Value)));
            foreach (var (id, requires) in active)
            {
                if (ready.Contains(id))
                    continue;
                var row = entries[id];
                row.ToggleCaption = T("暂停", "暫停");
                string missing = T("依赖不可用：", "相依項目無法使用：") + string.Join("、",
                    requires.Where(key => !ready.Contains(key)).Select(key => entries.TryGetValue(key, out var item) ? item.Title : key));
                if (row.BuiltInPack)
                    row.Note = missing;
                else
                    row.Description = missing + "\n\n" + row.Description;
            }
            string count = $"{targets.Count(t => t.Enabled)} / {targets.Count}";
            rows.Add(new SettingItem(PluginImportTitle, "box", SettingPreview.PackAction,
                T("选择 .pal3pack 文件，确认后安装或替换插件。", "選擇 .pal3pack 檔案，確認後安裝或替換外掛。"), hint)
            {
                LinkCaption = T("已选用 ", "已選用 ") + count,
                Open = PickScenePack
            });
            return rows;
        }

        internal static string ScenePackHint(GameSettings settings, bool editable, bool traditional = false)
        {
            if (!editable)
            {
                return traditional ? "外掛設定讀取失敗，請檢查 profile.json。" : "插件配置读取失败，已暂停应用。请检查 profile.json。";
            }
            if (!settings.ToonSceneDetails)
            {
                return traditional ? "已暫停所有外掛，重新啟用後沿用各項設定。" : "已全局禁用插件，重新启用后沿用各插件的开关设置。";
            }
            if (settings.EnhancedGraphicsActive != settings.ToonRendering)
            {
                if (traditional)
                    return settings.EnhancedGraphicsActive ? "重新載入後切換至原版，場景外掛將暫停。" : "重新載入切換至增強版後，可使用場景外掛。";
                return settings.EnhancedGraphicsActive
                    ? "当前为增强版。重新加载后将切换到原版，插件将暂停。"
                    : "当前为原版。重新加载后将切换到增强版，可使用场景插件。";
            }
            if (!settings.EnhancedGraphicsActive)
            {
                return traditional ? "在「視覺效果 → 畫面風格」選擇增強版，重載後生效。" : "在「视觉效果 → 画面风格」选择增强版，重载后生效。";
            }
            return traditional ? "同範圍內後方的外掛優先。停用時，相依的外掛也會暫停。" : "同范围下靠后的插件优先。停用时，依赖它的插件也会暂停。";
        }

        private void ChangePack(Action change)
        {
            try
            {
                change();
            }
            catch (Exception error)
            {
                LibraryMessage(T("插件操作失败", "外掛操作失敗"), error.GetBaseException().Message, ResumeSettings);
            }
        }

        private Task ConfirmScenePackAsync(string path) => RunPackImportAsync(path, null);

        private async Task RunPackImportAsync(string path, Func<ScenePackStore.StagedImport> stage)
        {
            string status = stage == null
                ? T("正在读取并检查插件……", "正在讀取並檢查外掛……")
                : T("正在写入并校验插件……", "正在寫入並驗證外掛……");
            var owner = LibraryLoading(PluginImportTitle, status, ResumeSettings);
            bool OwnsPage() => OwnsLibraryPage(owner);
            try
            {
                if (stage != null)
                {
                    using var staged = await RunPackWorkerAsync(stage);
                    if (OwnsPage())
                    {
                        staged.Apply();
                        ResumeSettings();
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
                string action = replace ? T("替换", "取代") : T("安装", "安裝");
                string note = replace ? T("原包将被覆盖，不保留旧版。", "原外掛將被覆蓋，不保留舊版。") : "";
                LibraryConfirm(action, $"{action} {pack.Title}（{pack.Version}）？\n{pack.Target.Id}\n{note}",
                    () => _ = RunPackImportAsync(path, pack.Stage), ResumeSettings, destructiveCaption: replace ? T("确认替换", "確認取代") : null);
            }
            catch (Exception error)
            {
                if (OwnsPage())
                    LibraryMessage(T("无法导入插件", "無法匯入外掛"), error.GetBaseException().Message, ResumeSettings);
            }
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // The single-threaded WebGL player has no worker to race against a timer.
        private Task<T> RunPackWorkerAsync<T>(Func<T> work) => Task.FromResult(work());
#else
        private async Task<T> RunPackWorkerAsync<T>(Func<T> work)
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
            throw new TimeoutException(this.T("导入插件超时，未安装插件。请检查文件后重试。", "匯入外掛逾時，未安裝外掛。請檢查檔案後重試。"));
        }
#endif

        private void PickScenePack()
        {
            if (FileBrowserIsBusy())
                return;
            if (_openOriginalDocuments == null)
            {
                BrowseDocuments(PluginImportTitle, OriginalDocumentKind.Plugin, false, ResumeSettings,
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
                LibraryMessage(PluginImportTitle, T("无法打开文件选择器。", "無法開啟檔案選擇器。"), ResumeSettings);
                yield break;
            }
            var owner = LibraryLoading(PluginImportTitle, T("请选择一个 .pal3pack 文件", "請選擇一個 .pal3pack 檔案"), ResumeSettings);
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
                    ResumeSettings();
                else
                    LibraryMessage(T("导入失败", "匯入失敗"), selection.Error ?? T("请选择一个 .pal3pack 文件。", "請選擇一個 .pal3pack 檔案。"), ResumeSettings);
                yield break;
            }
        }
    }
}
