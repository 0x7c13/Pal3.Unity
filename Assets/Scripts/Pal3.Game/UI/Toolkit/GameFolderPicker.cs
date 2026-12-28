// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using UnityEngine;

    internal static class GameFolderPicker
    {
        internal static IOrderedEnumerable<string> Directories(string folder, bool mobile) =>
            Directory.EnumerateDirectories(folder)
                .Where(path => !mobile || !Hidden(path))
                .OrderBy(Hidden)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);

        private static bool Hidden(string path) => Path.GetFileName(path).StartsWith(".", StringComparison.Ordinal);

        internal static void Show(string initial, Action<LibraryPage> show, Action cancel, Action<string> select)
        {
            const string title = "选择游戏数据目录";
            string sandbox = Application.persistentDataPath;
            bool mobile = Application.isMobilePlatform;
            string home = mobile ? sandbox : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            void Visit(string folder)
            {
                string parent = Application.isMobilePlatform && folder == sandbox ? null : Directory.GetParent(folder)?.FullName;
                var page = new LibraryPage(title, cancel) { Description = $"正在读取目录…\n{folder}" };
                var task = Task.Run(() =>
                {
                    try
                    {
                        return (Paths: Directories(folder, mobile).ToArray(), Error: (string)null);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        return (Paths: Array.Empty<string>(), Error: error.Message);
                    }
                });
                page.Tick = screen =>
                {
                    if (!task.IsCompleted)
                        return;
                    page.Tick = null;
                    var (paths, error) = task.Result;
                    var list = new LibraryPage(title, cancel)
                    {
                        Status = error == null ? "选择包含 basedata 的文件夹" : "无法读取目录",
                        Description = folder + (error != null ? "\n" + error : paths.Length == 0 ? "\n此目录没有子目录。" : ""),
                        Preview = LibraryPreview.Panel
                    };
                    if (parent != null)
                        list.Add("上一级目录", "↑", () => Visit(parent), list.Description, "返回上级");
                    foreach (string path in paths)
                        list.Add(Path.GetFileName(path), null, () => Visit(path), path, "打开目录");
                    if (error == null)
                        list.Tool("选择当前目录", () => select(folder));
                    if (Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor)
                        list.Tool("磁盘", () =>
                        {
                            var drives = new LibraryPage("选择磁盘", () => Visit(folder));
                            foreach (string drive in Directory.GetLogicalDrives())
                                drives.Add(drive, null, () => Visit(drive), drive, "打开");
                            show(drives);
                        });
#if UNITY_ANDROID && !UNITY_EDITOR
                    list.Tool("系统文件", () =>
                    {
                        var pending = new LibraryPage(title, () => Visit(folder)) { Description = "正在等待系统选择…" };
                        show(pending);
                        SimpleFileBrowser.FileBrowserHelpers.AJC.CallStatic("PickSAFFolder", SimpleFileBrowser.FileBrowserHelpers.Context,
                            new SimpleFileBrowser.FBDirectoryReceiveCallbackAndroid((uri, _) =>
                            {
                                if (screen == null || !screen.Displays(pending))
                                    return;
                                if (string.IsNullOrEmpty(uri))
                                    Visit(folder);
                                else
                                    select(uri);
                            }));
                    });
#endif
                    show(list);
                };
                show(page);
            }

            Visit(Directory.Exists(initial) ? initial : Directory.Exists(home) ? home : sandbox);
        }
    }
}
