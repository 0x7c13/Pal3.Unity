// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Dev
{
    using Scene;
    using State;

    public sealed partial class MainMenu
    {
        private GameScene.PaperweightSelection _nativePaperweightMenuSelection;
        private object _nativePaperweightInventoryPage;

        private void CaptureNativePaperweightMenuSelection()
        {
            CancelNativePaperweightMenuSelection();
            _nativePaperweightMenuSelection = _sceneManager.GetCurrentScene()?.NativePaperweightSelection;
        }

        private void CancelNativePaperweightMenuSelection()
        {
            var selection = _nativePaperweightMenuSelection;
            _nativePaperweightMenuSelection = null;
            _nativePaperweightInventoryPage = null;
            selection?.Dispose();
        }

        private bool TrySubmitNativePaperweightItem(int itemId)
        {
            var selection = _nativePaperweightMenuSelection;
            if (!IsOpen || selection == null || !selection.TrySubmit(itemId))
                return false;
            // Detach before normal Hide so it cannot cancel the captured result
            // or a newer scene owner's selection. No inventory pre-debit here.
            _nativePaperweightMenuSelection = null;
            _nativePaperweightInventoryPage = null;
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Gameplay);
            return true;
        }
    }
}
#endif
