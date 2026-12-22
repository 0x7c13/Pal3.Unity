// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.IO;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Scene.Details;
    using Settings;
    using SimpleFileBrowser;
    using TMPro;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private int _packPage;

        private void DrawScenePacks()
        {
            const int pageSize = 5;
            SettingsText("Scene pack switch", "全局开关：", new Rect(524, 139, 92, 26), 15);
            SettingsCycleButton("全局开关", new Rect(616, 131, 132, 36),
                () => _gameSettings.ToonSceneDetails ? "启用插件" : "禁用插件",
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
                        version = supported ? (info.Universal ? "通用" : "本作") + " · " + info.Version : "当前版本不支持";
                    }
                    catch (Exception)
                    {
                        description = "读取失败，请重新导入";
                    }
                }
                float y = 178 + (i - start) * 60;
                SettingsFill("Pack separator " + target.Id, new Rect(236, y, 512, 1), SettingsSeparator);
                var heading = PackLabel("Pack " + target.Id, title, new Rect(236, y + 2, 202, 21), 16, SettingsTextColor);
                PackLabel("Revision " + target.Id, version, new Rect(440, y + 3, 120, 20), 12, SettingsMuted);
                var summary = SettingsText("Description " + target.Id, description, new Rect(236, y + 23, 324, 36), 13, SettingsMuted);
                summary.richText = false;
                if (heading.preferredWidth > heading.rectTransform.rect.width ||
                    summary.preferredHeight > summary.rectTransform.rect.height)
                {
                    summary.rectTransform.sizeDelta = new Vector2(245, 36);
                    summary.overflowMode = TextOverflowModes.Ellipsis;
                    string detailFocus = "Details " + target.Id;
                    SettingsButton("详情", new Rect(487, y + 22, 73, 35), () =>
                    {
                        _settingsFocus = detailFocus;
                        ShowPackDescription(title, description);
                    }).name = detailFocus;
                }
                string focus = "Toggle " + target.Id;
                SettingsButton(enabled ? "停用" : "启用", new Rect(570, y + 11, 84, 38), () =>
                {
                    _settingsFocus = focus;
                    ChangePack(() => store.SetEnabled(target, !enabled));
                }, enabled: editable && installed && (supported || enabled)).name = focus;
                if (store.IsBuiltIn(target))
                {
                    SettingsText("Built-in " + target.Id, "内置", new Rect(664, y + 11, 84, 38), 14, SettingsMuted)
                        .alignment = TextAlignmentOptions.Midline;
                }
                else
                {
                    SettingsButton("卸载", new Rect(664, y + 11, 84, 38), () =>
                        NativeConfirm($"卸载「{title}」？\n{target.Id}", "卸载", ShowNativeSettingsPage,
                            () => ChangePack(() => store.Uninstall(target))), enabled: installed);
                }
            }
            SettingsText("Pack hint", ScenePackHint(_gameSettings, editable), new Rect(236, 478, 512, 25), 12, SettingsMuted);
            SettingsButton("导入插件", new Rect(236, 511, 182, 42), PickScenePack);
            if (pages > 1)
            {
                SettingsButton("上一页", new Rect(461, 511, 102, 42), () =>
                {
                    _packPage--;
                    _settingsFocus = _packPage > 0 ? "上一页" : "下一页";
                    ShowNativeSettingsPage();
                }, enabled: _packPage > 0);
                var page = SettingsText("Page", $"{_packPage + 1} / {pages}", new Rect(563, 511, 83, 42), 15);
                page.alignment = TextAlignmentOptions.Midline;
                SettingsButton("下一页", new Rect(646, 511, 102, 42), () =>
                {
                    _packPage++;
                    _settingsFocus = _packPage + 1 < pages ? "下一页" : "上一页";
                    ShowNativeSettingsPage();
                }, enabled: _packPage + 1 < pages);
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
                    ? "当前为增强版。重启后将切换到原版，场景插件将暂停生效。"
                    : "当前为原版。重启后将切换到增强版，已启用的场景插件才会生效。";
            }
            if (!settings.EnhancedGraphicsActive)
            {
                return "请在「画面 → 视觉效果」选择增强版，重启游戏后生效。";
            }
            return "同范围下靠后的插件优先。停用插件时，依赖它的插件也会暂停。";
        }

        private TextMeshProUGUI PackLabel(string name, string text, Rect bounds, int size, Color color)
        {
            var label = SettingsText(name, text, bounds, size, color);
            label.richText = false;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        private void ShowPackDescription(string title, string description)
        {
            var close = BeginSettingsFrame(ShowNativeSettingsPage, sidebar: false, title: "插件详情");
            var text = NativeDescription("Pack description", new Rect(58, 144, 684, 398), 18, out var scroll);
            text.richText = false;
            text.color = SettingsTextColor;
            text.text = $"{title}\n\n{description}";
            ResizeNativeDescription(text, scroll);
            NativeComplete(close);
        }

        private void ChangePack(Action change)
        {
            try
            {
                change();
                ShowNativeSettingsPage();
            }
            catch (Exception error)
            {
                NativeMessage("插件操作失败", error.GetBaseException().Message, ShowNativeSettingsPage);
            }
        }

        private Task ConfirmScenePackAsync(string path) => RunPackImportAsync(path, null);

        private async Task RunPackImportAsync(string path, Func<ScenePackStore.StagedImport> stage)
        {
            var store = ScenePackStore.Current;
            Action<bool> release = null;
            bool OwnsMenu() => ReferenceEquals(_releaseOriginalSaveReadMenu, release) && IsOpen;
            release = back =>
            {
                if (!ReferenceEquals(_releaseOriginalSaveReadMenu, release))
                {
                    return;
                }
                _releaseOriginalSaveReadMenu = null;
                _cancelOriginalDocuments = null;
                if (back && IsOpen)
                {
                    ShowNativeSettingsPage();
                }
            };
            string status = stage == null ? "正在读取并检查插件……" : "正在写入并校验插件……";
            ShowOriginalImportLoadingDialog("导入插件", status, () => release(true));
            _releaseOriginalSaveReadMenu = release;
            _cancelOriginalDocuments = () => release(false);
            try
            {
                if (stage != null)
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    using var staged = stage();
#else
                    using var staged = await Task.Run(stage);
#endif
                    if (OwnsMenu())
                    {
                        staged.Apply();
                        ShowNativeSettingsPage();
                    }
                    return;
                }

                string extension = Path.GetExtension(FileBrowserHelpers.GetFilename(path));
#if UNITY_ANDROID && !UNITY_EDITOR
                // Android's document provider uses Unity's Java bridge on the main thread.
                if (FileBrowserHelpers.GetFilesize(path) is <= 0 or > ScenePack.MaximumBytes)
                {
                    throw new InvalidDataException("请选择不超过 64 MiB 的插件");
                }
                var bytes = FileBrowserHelpers.ReadBytesFromFile(path);
                var pack = await Task.Run(() => store.PrepareImport(bytes, extension));
#elif UNITY_WEBGL && !UNITY_EDITOR
                var pack = store.PrepareImport(ScenePack.ReadFile(path), extension);
#else
                var pack = await Task.Run(() => store.PrepareImport(ScenePack.ReadFile(path), extension));
#endif
                if (!OwnsMenu())
                {
                    return;
                }
                bool replace = store.Exists(pack.Target);
                string action = replace ? "替换" : "安装";
                string note = replace ? "原包将被覆盖，不保留旧版。" : "";
                NativeConfirm($"{action} {pack.Title}（{pack.Version}）？\n{pack.Target.Id}\n{note}", action, ShowNativeSettingsPage,
                    () => _ = RunPackImportAsync(path, pack.Stage));
            }
            catch (Exception error)
            {
                if (OwnsMenu())
                {
                    NativeMessage("无法导入插件", error.GetBaseException().Message, ShowNativeSettingsPage);
                }
            }
            finally
            {
                release(false);
            }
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
                    ShowNativeSettingsPage();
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
