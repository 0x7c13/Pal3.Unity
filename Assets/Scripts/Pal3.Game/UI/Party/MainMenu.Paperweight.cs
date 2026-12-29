// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using Scene;
    using State;

    public sealed partial class MainMenu
    {
        private GameScene.PaperweightSelection _paperweightMenuSelection;

        private void CapturePaperweightMenuSelection()
        {
            CancelPaperweightMenuSelection();
            _paperweightMenuSelection = _sceneManager.GetCurrentScene()?.NativePaperweightSelection;
        }

        private void CancelPaperweightMenuSelection()
        {
            var selection = _paperweightMenuSelection;
            _paperweightMenuSelection = null;
            selection?.Dispose();
        }

        private bool TrySubmitPaperweightItem(int itemId)
        {
            var selection = _paperweightMenuSelection;
            if (!IsOpen || selection == null || !selection.TrySubmit(itemId))
                return false;
            // Detach before normal Hide so it cannot cancel the captured result
            // or a newer scene owner's selection. No inventory pre-debit here.
            _paperweightMenuSelection = null;
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Gameplay);
            return true;
        }
    }
}
#endif
