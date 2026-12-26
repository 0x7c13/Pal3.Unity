// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Dev
{
    using System.Collections;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal TitleReplayManager TitleReplays
        {
            get; set;
        }

        private const string ReplayArt = @"ui\Menu\BBTY\";

        private void ShowNativeTitleReplays()
        {
            NativeBegin(NativeMenuPage.Title, "把臂同游", ShowNativeTitle, navigation: false);
            _nativeView.Picture(ReplayArt + "background.tga", new Rect(0, 0, 800, 600));
            string[] names = { "山洞之狼", "古董鉴定", "滑雪" };
            string[] art = { "mountain.tga", "xyx_jd.tga", "xyx_hx.tga" };
            Button first = null;
            for (int index = 0; index < 3; index++)
            {
                var game = (TitleMiniGame)(index + 1);
                bool unlocked = _gameSettings.Progress.IsMiniGameUnlocked(game);
                var button = NativeButton(names[index], new Rect(18 + index * 258, 190, 256, 344),
                    () => ShowNativeReplayStart(game), ReplayArt + (unlocked ? art[index] : "No.tga"), enabled: unlocked);
                if (unlocked && first == null)
                    first = button;
            }
            _nativeView.Text("ReplayHint", "在故事中体验小游戏后解锁，解锁记录跨存档保留。", new Rect(192, 66, 428, 82), 19, NativeLight);
            var back = NativeButton("返回标题", new Rect(745, 537, 56, 63), NativeClick(ShowNativeTitle), @"ui\Menu\Sub_Exit");
            NativeComplete(first ?? back);
        }

        private void ShowNativeReplayStart(TitleMiniGame game)
        {
            if (!_gameSettings.Progress.IsMiniGameUnlocked(game))
                return;
            PlayNativeUiFeedbackSfx(NativeSfxOk);
            NativeBegin(NativeMenuPage.Title, "把臂同游", ShowNativeTitleReplays, navigation: false);
            _nativeView.Picture(@"ui\menu\background.tga", new Rect(0, 0, 800, 600));
            string art = game == TitleMiniGame.Wolf ? "sdcty.tga" : game == TitleMiniGame.Appraisal ? "jd.tga" : "hx.tga";
            _nativeView.Picture(ReplayArt + art, new Rect(136, 58, 512, 100));
            _nativeView.Picture(@"ui\GameMainUI\Communal\smt_Line.tga", new Rect(0, 0, 14, 600));
            _nativeView.Picture(@"ui\GameMainUI\Communal\smt_Line.tga", new Rect(786, 0, 14, 600));
            _nativeView.Picture(@"ui\Assistant\Deal\FlagT.tga", new Rect(365, 218, 68, 32));
            NativeButton("开始游戏", new Rect(320, 250, 162, 38), () => StartTitleReplay(game), ReplayArt + "btn");
            NativeButton("返回", new Rect(320, 289, 162, 38), NativeClick(ShowNativeTitleReplays), ReplayArt + "btn");
            _nativeView.Picture(@"ui\Assistant\Deal\FlagB.tga", new Rect(365, 327, 68, 11));
            NativeComplete();
        }

        private void StartTitleReplay(TitleMiniGame game)
        {
            if (TitleReplays == null || TitleReplays.Active != null || !_isInInitView ||
                !_gameSettings.Progress.IsMiniGameUnlocked(game))
                return;
            PlayNativeUiFeedbackSfx(NativeSfxOk);
            _nativeView.Hide();
            _pageBack = null;
            _mainMenuCanvasGroup.alpha = 0;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;
            try
            {
                if (!TitleReplays.Start(game, ReturnFromTitleReplay))
                    ReturnFromTitleReplay();
            }
            catch (System.Exception exception)
            {
                Engine.Logging.EngineLogger.LogException(exception);
                ReturnFromTitleReplay();
                Pal3.Instance.Execute(new UIDisplayNoteCommand("小游戏启动失败，请检查游戏数据"));
            }
        }

        private void ReturnFromTitleReplay()
        {
            // A script-owned title already holds the UI state and cannot open a second menu.
            if (_nativeTitleView)
                ShowNativeTitleReplays();
            else
                OpenTitlePage(ShowNativeTitleReplays);
            // A finish/cancel press belongs to the game that just closed.
            _mainMenuCanvasGroup.interactable = false;
            Pal3.Instance.StartCoroutine(EnableReplayMenuNextFrame(_nativeView.Content));
        }

        private IEnumerator EnableReplayMenuNextFrame(Transform content)
        {
            yield return null;
            if (IsOpen && _isInInitView && _nativeView.Content == content && TitleReplays.Active == null)
                _mainMenuCanvasGroup.interactable = true;
        }
    }
}
#endif
