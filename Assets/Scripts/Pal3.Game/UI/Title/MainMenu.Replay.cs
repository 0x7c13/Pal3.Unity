// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI
{
    using System.Collections;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        internal TitleReplayManager TitleReplays
        {
            get; set;
        }

        private const string ReplayArt = @"ui\Menu\BBTY\";

        private void ShowTitleReplays(TitleMiniGame? selected = null)
        {
            string[] names = { "山洞之狼", "古董鉴定", "滑雪" };
            string[] art = { "mountain.tga", "xyx_jd.tga", "xyx_hx.tga" };
            string[] rules = { "在六十秒内追上同伴。", "观察古董的细节，找出真品。", "跳过岩石，收集宝物，在倒计时结束前抵达终点。" };
            var page = new LibraryPage("把臂同游", ShowTitle) { PreviewFirst = true };
            int unlocked = 0;
            for (int i = 0; i < names.Length; i++)
            {
                var game = (TitleMiniGame)(i + 1);
                if (!_gameSettings.Progress.IsMiniGameUnlocked(game))
                {
                    page.Add(names[i], "未解锁", null, "在故事中体验后解锁，解锁记录跨存档保留。");
                    continue;
                }
                unlocked++;
                if (unlocked == 1 || game == selected)
                    page.Index = i;
                string path = ReplayArt + art[i];
                page.Add(names[i], null, () => StartTitleReplay(game), rules[i], "开始挑战").Icon = () => MenuAssets.Get(path);
            }
            page.Status = $"已解锁   {unlocked} / {names.Length}";
            ShowLibrary(page);
        }

        private void StartTitleReplay(TitleMiniGame game)
        {
            if (TitleReplays == null || TitleReplays.Active != null || !_isInInitView ||
                !_gameSettings.Progress.IsMiniGameUnlocked(game))
                return;
            PlayUiFeedbackSfx(SfxOk);
            CloseLibrary();
            IsOpen = false;
            _menuInteractive = false;
            void ReturnToList() => ReturnFromTitleReplay(game);
            try
            {
                if (!TitleReplays.Start(game, ReturnToList))
                    ReturnToList();
            }
            catch (System.Exception exception)
            {
                Engine.Logging.EngineLogger.LogException(exception);
                ReturnToList();
                Pal3.Instance.Execute(new UIDisplayNoteCommand("小游戏启动失败，请检查游戏数据"));
            }
        }

        private void ReturnFromTitleReplay(TitleMiniGame game)
        {
            // A script-owned title already holds the UI state and cannot open a second menu.
            if (_titleView)
                ShowTitleReplays(game);
            else
                OpenTitlePage(() => ShowTitleReplays(game));
            // A finish/cancel press belongs to the game that just closed.
            _menuInteractive = false;
            Pal3.Instance.StartCoroutine(EnableReplayMenuNextFrame(_library));
        }

        private IEnumerator EnableReplayMenuNextFrame(LibraryScreen content)
        {
            yield return null;
            if (IsOpen && _isInInitView && content != null && _library == content && TitleReplays.Active == null)
                _menuInteractive = true;
        }
    }
}
#endif
