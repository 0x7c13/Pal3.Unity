// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Scene.Details;
    using Settings;
    using SimpleFileBrowser;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private int _packPage;

        private void ShowScenePacks()
        {
            BeginSettingsFrame(ResumeSettings, sidebar: true, title: "插件管理");
            SettingsText("Pack list", "已安装插件", new Rect(236, 136, 96, 26), 16);
            Button back = SettingsButton("返回设置", new Rect(52, 146, 144, 46), ResumeSettings);
            DrawScenePacks();
            var focus = _nativeView.Selectables.OfType<Button>().FirstOrDefault(button =>
                _settingsFocus != null && (button.name == _settingsFocus || button.name.StartsWith(_settingsFocus + "：", StringComparison.Ordinal)));
            NativeComplete(focus ?? back);
            _settingsFocus = null;
        }

        private void DrawScenePacks()
        {
            const int pageSize = 5;
            SettingsText("Pack help", "点选名称查看详情", new Rect(332, 143, 180, 20), 13, SettingsMuted);
            SettingsText("Scene pack switch", "全局开关：", new Rect(524, 139, 92, 26), 15);
            SettingsCycleButton("全局开关", new Rect(616, 131, 132, 36),
                () => _gameSettings.ToonSceneDetails ? "已启用" : "已禁用",
                () => _gameSettings.ToonSceneDetails = !_gameSettings.ToonSceneDetails, rebuild: true);
            var store = ScenePackStore.Current;
            List<(ScenePackTarget Target, bool Enabled)> targets;
            bool editable;
            try
            {
                targets = store.Installed(out editable);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                SettingsText("Pack error", "无法读取插件目录，请检查存储权限。", new Rect(236, 267, 512, 38), 18);
                return;
            }
            int pages = Math.Max(1, (targets.Count + pageSize - 1) / pageSize);
            _packPage = Math.Min(_packPage, pages - 1);
            if (targets.Count == 0)
            {
                SettingsText("No packs", "尚未安装插件", new Rect(236, 267, 512, 38), 18);
                SettingsText("Import help", "选择「导入插件」打开 .pal3pack 文件。", new Rect(236, 310, 512, 26), 14, SettingsMuted);
            }
            int start = _packPage * pageSize;
            for (int i = start; i < Math.Min(targets.Count, start + pageSize); i++)
            {
                var (target, enabled) = targets[i];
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
                float y = 178 + (i - start) * 60;
                SettingsFill("Pack separator " + target.Id, new Rect(236, y, 512, 1), SettingsSeparator);
                string packFocus = "Pack " + target.Id;
                var row = NativeButton(string.Empty, new Rect(236, y + 1, 324, 58), NativeClick(() =>
                {
                    _settingsFocus = packFocus;
                    ShowPackDescription(title, version, warning == null ? description : $"{warning}\n{description}");
                }));
                row.name = packFocus;
                row.image.sprite = null;
                row.image.color = SettingsSeparator;
                var colors = row.colors;
                colors.normalColor = Color.clear;
                colors.disabledColor = Color.clear;
                row.colors = colors;
                PackLabel(packFocus, title, new Rect(236, y + 2, 202, 21), 16, SettingsTextColor);
                PackLabel("Revision " + target.Id, warning ?? version, new Rect(440, y + 3, 120, 20), 12, SettingsMuted);
                var summary = SettingsText("Description " + target.Id, description, new Rect(236, y + 23, 324, 36), 13, SettingsMuted);
                summary.richText = false;
                summary.overflowMode = TextOverflowModes.Ellipsis;
                string focus = "Toggle " + target.Id;
                var toggle = SettingsButton(enabled ? "停用" : "启用", new Rect(570, y + 11, 84, 38), () =>
                {
                    _settingsFocus = focus;
                    ChangePack(() => store.SetEnabled(target, !enabled));
                }, enabled: editable && installed && (supported || enabled));
                toggle.name = focus;
                _nativeView.LinkHorizontal(row, toggle);
                if (store.IsBuiltIn(target))
                {
                    SettingsText("Built-in " + target.Id, "内置", new Rect(664, y + 11, 84, 38), 14, SettingsMuted)
                        .alignment = TextAlignmentOptions.Midline;
                }
                else
                {
                    SettingsButton("卸载", new Rect(664, y + 11, 84, 38), () =>
                        NativeConfirm($"卸载「{title}」？\n{target.Id}", "卸载", ShowScenePacks,
                            () => ChangePack(() => store.Uninstall(target))), enabled: installed);
                }
            }
            SettingsText("Pack hint", ScenePackHint(_gameSettings, editable), new Rect(236, 478, 512, 25), 12, SettingsMuted);
            var import = SettingsButton("导入插件", new Rect(236, 511, 182, 42), PickScenePack);
            if (pages > 1)
            {
                var previous = SettingsButton("上一页", new Rect(461, 511, 102, 42), () =>
                {
                    _packPage--;
                    _settingsFocus = _packPage > 0 ? "上一页" : "下一页";
                    ShowScenePacks();
                }, enabled: _packPage > 0);
                var page = SettingsText("Page", $"{_packPage + 1} / {pages}", new Rect(563, 511, 83, 42), 15);
                page.alignment = TextAlignmentOptions.Midline;
                var next = SettingsButton("下一页", new Rect(646, 511, 102, 42), () =>
                {
                    _packPage++;
                    _settingsFocus = _packPage + 1 < pages ? "下一页" : "上一页";
                    ShowScenePacks();
                }, enabled: _packPage + 1 < pages);
                _nativeView.LinkHorizontal(import, previous);
                _nativeView.LinkHorizontal(previous.interactable ? previous : import, next);
            }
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

        private void PackLabel(string name, string text, Rect bounds, int size, Color color)
        {
            var label = SettingsText(name, text, bounds, size, color);
            label.richText = false;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }

        private void ShowPackDescription(string title, string version, string description)
        {
            _nativePage = NativeMenuPage.Dialog;
            _pageBack = ShowScenePacks;
            _nativeView.BeginOverlay("插件详情", _pageBack);
            SettingsFill("Pack dialog background", new Rect(137, 133, 526, 334), NativeMenuSkin.PanelColor);
            NativePanel(new Rect(135, 131, 530, 338));
            SettingsText("Dialog title", "插件详情", new Rect(165, 151, 200, 32), 23);
            SettingsText("Pack version", version, new Rect(365, 156, 270, 24), 15, SettingsMuted)
                .alignment = TextAlignmentOptions.MidlineRight;
            SettingsFill("Pack divider", new Rect(165, 191, 470, 1), SettingsLine);
            var text = NativeDescription("Pack description", new Rect(159, 209, 482, 176), 18, out var scroll);
            text.richText = false;
            text.color = SettingsTextColor;
            text.text = $"{title}\n\n{description}";
            ResizeNativeDescription(text, scroll);
            NativeComplete(SettingsButton("确定", new Rect(340, 408, 120, 40), ShowScenePacks));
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
                NativeMessage("插件操作失败", error.GetBaseException().Message, ShowScenePacks);
            }
        }

        private Task ConfirmScenePackAsync(string path) => RunPackImportAsync(path, null);

        private async Task RunPackImportAsync(string path, Func<ScenePackStore.StagedImport> stage)
        {
            string status = stage == null ? "正在读取并检查插件……" : "正在写入并校验插件……";
            NativeBegin(NativeMenuPage.Dialog, "导入插件", null, navigation: false);
            var owner = _nativeView.Content;
            NativePanel(new Rect(165, 168, 470, 264));
            _nativeView.Text("Dialog title", "导入插件", new Rect(195, 205, 410, 36), 24, NativeLight);
            _nativeView.LoadingIndicator("PackImport", new Rect(195, 280, 410, 40), status);
            NativeComplete();
            _mainMenuCanvasGroup.interactable = false;

            bool OwnsPage() => owner != null && owner == _nativeView?.Content && IsOpen;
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
                var read = PackReader(path);
                var pack = await RunPackWorkerAsync(() =>
                {
                    var source = read();
                    return store.PrepareImport(source.Bytes, source.Extension);
                });
                if (!OwnsPage())
                    return;

                bool replace = store.Exists(pack.Target);
                string action = replace ? "替换" : "安装";
                string note = replace ? "原包将被覆盖，不保留旧版。" : "";
                NativeConfirm($"{action} {pack.Title}（{pack.Version}）？\n{pack.Target.Id}\n{note}", action, ShowScenePacks,
                    () => _ = RunPackImportAsync(path, pack.Stage));
            }
            catch (Exception error)
            {
                if (OwnsPage())
                    NativeMessage("无法导入插件", error.GetBaseException().Message, ShowScenePacks);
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

        private static Func<(byte[] Bytes, string Extension)> PackReader(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (FileBrowserHelpers.ShouldUseSAFForPath(path))
            {
                // Resolve the Java bridge on Unity's thread. ReadBytesFromFile shares a single
                // temporary path, which a timed-out provider could overwrite during a retry.
                _ = FileBrowserHelpers.Context;
                string temp = Path.Combine(Application.temporaryCachePath, Path.GetRandomFileName());
                return () =>
                {
                    if (AndroidJNI.AttachCurrentThread() != 0)
                        throw new IOException("无法连接 Android 文件服务");
                    try
                    {
                        string extension = Path.GetExtension(FileBrowserHelpers.GetFilename(path));
                        long size = FileBrowserHelpers.GetFilesize(path);
                        if (size is <= 0 or > ScenePack.MaximumBytes)
                            throw new InvalidDataException("请选择不超过 64 MiB 的插件");

                        FileBrowserHelpers.CopyFile(path, temp);
                        if (new FileInfo(temp).Length != size)
                            throw new InvalidDataException("插件读取不完整");
                        return (ScenePack.ReadFile(temp), extension);
                    }
                    finally
                    {
                        AndroidJNI.DetachCurrentThread();
                        File.Delete(temp);
                    }
                };
            }
#endif
            return () => (ScenePack.ReadFile(path), Path.GetExtension(path));
        }

        private void PickScenePack()
        {
            if (FileBrowserIsBusy())
            {
                return;
            }
            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            void Finish(string path)
            {
                _releaseOriginalSaveReadMenu = null;
                _mainMenuCanvasGroup.interactable = true;
                if (!IsOpen)
                {
                    return;
                }
                if (path == null)
                {
                    ShowScenePacks();
                    return;
                }
                _ = ConfirmScenePackAsync(path);
            }
            FileBrowser.SetFilters(false, new FileBrowser.Filter("插件", ScenePackTarget.Suffix));
            if (!FileBrowser.ShowLoadDialog(paths => Finish(paths is { Length: 1 } ? paths[0] : null), () => Finish(null),
                FileBrowser.PickMode.Files, allowMultiSelection: false, title: "选择插件", loadButtonText: "导入"))
            {
                Finish(null);
                return;
            }
            _releaseOriginalSaveReadMenu = fromBack =>
            {
                if (!fromBack || !FileBrowser.TryDismissNavigationPopup())
                {
                    FileBrowser.HideDialog(invokeCancelCallback: true);
                }
            };
            FileBrowser.FocusFileList("Tab / 肩键切换控件", filenameCompletionExtension: ScenePackTarget.Suffix);
        }
    }
}
