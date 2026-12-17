// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Constants;
    using Engine.Logging;
    using State;

    internal sealed class StartupGameDataPicker
    {
        internal Task<GameDataFolderImportOutcome> ImportTask
        {
            get;
            private set;
        }

        internal IEnumerator Pick(Func<OriginalDocumentKind, IOriginalDocumentRequest> open,
            Func<string, CancellationToken, string> import, Action<string> show, Func<bool> retry,
            CancellationToken cancellation)
        {
            string instructions = $"请选择《{GameConstants.AppNameCNFull}》的原版数据文件夹或 ZIP 压缩包。\n" +
                "文件夹中应包含 basedata、music、scene 等目录。";
            show(instructions + "\n读取期间请稍候……");
            yield return null;
            if (cancellation.IsCancellationRequested)
                yield break;

            string reason = "暂时无法打开“文件”。";
            IOriginalDocumentRequest request = open(OriginalDocumentKind.GameDataFolder);
            if (request != null)
            {
                using var session = new GameDataFolderSession(request, import);
                using var registration = cancellation.Register(session.Dispose);
                OriginalDocumentSelection selection;
                while ((selection = session.Poll()).Status == OriginalDocumentStatus.Pending)
                    yield return null;

                if (cancellation.IsCancellationRequested)
                    yield break;

                if (selection.Status == OriginalDocumentStatus.Selected)
                {
                    show("正在导入并校验游戏数据，请稍候……");
                    try
                    {
                        ImportTask = session.StartImport();
                    }
                    catch (InvalidDataException error)
                    {
                        EngineLogger.LogWarning(error.Message);
                    }

                    while (ImportTask != null && !ImportTask.IsCompleted && !cancellation.IsCancellationRequested)
                        yield return null;
                    if (cancellation.IsCancellationRequested || ImportTask?.Result.InstalledPath != null)
                        yield break;

                    Exception failure = ImportTask?.Result.Error;
                    EngineLogger.LogWarning($"Unable to import game data: {failure}");
                    reason = failure is IOException and not (FileNotFoundException or DirectoryNotFoundException or EndOfStreamException)
                        ? "导入失败，请检查可用空间和读取权限。"
                        : "校验失败，请确认数据完整且属于当前作品。";
                }
                else
                {
                    reason = selection.Status == OriginalDocumentStatus.Cancelled
                        ? "已取消选择。"
                        : "读取失败，请检查可用空间和读取权限。";
                }
            }

            // Release the native picker before waiting. Require a fresh tap after dismissal.
            show($"{reason}\n{instructions}\n轻触屏幕重新查找并选择数据。");
            do
            {
                yield return null;
            }
            while (!cancellation.IsCancellationRequested && !retry());
        }
    }
}
