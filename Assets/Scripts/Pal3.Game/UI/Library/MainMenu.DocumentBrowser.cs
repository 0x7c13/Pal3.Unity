// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private string _lastDocumentDirectory;

        private void BrowseDocuments(string title, OriginalDocumentKind kind, bool multi, Action back, Action<string[]> submit)
        {
            if (FileBrowserIsBusy())
                return;
            string sandbox = Application.persistentDataPath;
            bool mobile = Application.isMobilePlatform;
            string home = mobile ? sandbox : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home))
                home = sandbox;
            var selection = new HashSet<string>(StringComparer.Ordinal);
            bool Allowed(string path) => kind == OriginalDocumentKind.Plugin ? path.EndsWith(".pal3pack", StringComparison.OrdinalIgnoreCase) : Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".arc" or ".save" => kind != OriginalDocumentKind.Unlocks,
                ".reg" or ".txt" => kind == OriginalDocumentKind.Unlocks,
                ".jpg" or ".jpeg" => multi,
                _ => false
            };
            async void Visit(string directory)
            {
                var owner = LibraryLoading(title, "正在读取目录…", back);
                (string Path, bool Directory)[] entries;
                try
                {
                    entries = await Task.Run(() => GameFolderPicker.Directories(directory, mobile)
                        .Select(path => (path, true))
                        .Concat(Directory.EnumerateFiles(directory).Where(Allowed)
                            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).Select(path => (path, false))).ToArray());
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    if (OwnsLibraryPage(owner))
                    {
                        _lastDocumentDirectory = null;
                        LibraryMessage("无法打开目录", error.Message, back);
                    }
                    return;
                }
                if (!OwnsLibraryPage(owner))
                    return;
                _lastDocumentDirectory = directory;
                string filter = kind == OriginalDocumentKind.Plugin ? ".pal3pack" : kind == OriginalDocumentKind.Unlocks ? ".reg  /  registry.txt" : ".arc  /  .save";
                var page = new LibraryPage(title, back)
                {
                    Status = filter,
                    Description = directory + "\n此目录没有匹配的文件。"
                };
                var parent = Directory.GetParent(directory);
                if (parent != null && (!Application.isMobilePlatform || directory != sandbox))
                    page.Add("上一级目录", "↑", () => Visit(parent.FullName), directory, "返回上级");
                foreach (var (path, isDirectory) in entries)
                {
                    string name = Path.GetFileName(path);
                    if (isDirectory)
                    {
                        page.Add(name, "目录", () => Visit(path), path, "打开");
                        continue;
                    }
                    string suffix = Path.GetExtension(name);
                    var row = page.Add(name, selection.Contains(path) ? "已选" : suffix, null, path, multi ? "选择" : "打开");
                    int index = page.Rows.Count - 1;
                    row.Open = () =>
                    {
                        if (!multi)
                        {
                            submit(new[] { path });
                            return;
                        }
                        if (!selection.Add(path))
                            selection.Remove(path);
                        row.Value = selection.Contains(path) ? "已选" : suffix;
                        _library.RefreshRow(index);
                        _library.SetStatus($"已选   {selection.Count}   ·   {filter}");
                    };
                }
                if (multi)
                {
                    page.Status = $"已选   {selection.Count}   ·   {filter}";
                    page.Tool("导入所选", () =>
                    {
                        var paths = selection.ToArray();
                        int archives = paths.Count(SaveScreenshot.IsArchiveName);
                        if (archives > OriginalSaveFolder.MaximumArchives)
                            _library.SetStatus($"最多选择 {OriginalSaveFolder.MaximumArchives} 个存档");
                        else if (archives == 0 || paths.Length > 2 * archives)
                            _library.SetStatus("请先选择存档及配套截图");
                        else
                            submit(paths);
                    });
                    page.Tool("导入此目录", () => submit(new[] { directory }));
                }
                if (directory != home)
                    page.Tool("主目录", () => Visit(home));
                if (directory != sandbox && home != sandbox)
                    page.Tool("游戏目录", () => Visit(sandbox));
                if (Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor)
                    page.Tool("磁盘", () =>
                    {
                        var drives = new LibraryPage("选择磁盘", () => Visit(directory));
                        foreach (string drive in Directory.GetLogicalDrives())
                            drives.Add(drive, null, () => Visit(drive), drive, "打开");
                        ShowLibrary(drives);
                    });
                ShowLibrary(page);
            }
            Visit(_lastDocumentDirectory ?? home);
        }
    }
}
