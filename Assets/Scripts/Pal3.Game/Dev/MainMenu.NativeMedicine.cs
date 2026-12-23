// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
#if PAL3
    using UI.NativeMenus;
    using UnityEngine;
#endif

    public sealed partial class MainMenu
    {
#if PAL3
        private NativeMedicineCraftingView _medicinePresentation;
        private Rect _medicineSparkBounds;
#endif

        internal bool IsNativeMedicinePresenting
        {
            get
            {
#if PAL3
                return _medicinePresentation != null && _medicinePresentation.IsRunning;
#elif PAL3A
                return false;
#endif
            }
        }

        internal void CancelNativeMedicineForStateChange() => CancelNativeMedicinePresentation();

        private void CancelNativeMedicinePresentation()
        {
#if PAL3
            var view = _medicinePresentation;
            _medicinePresentation = null;
            if (view != null)
            {
                view.Cancel();
                UnityEngine.Object.Destroy(view);
            }
#endif
        }

#if PAL3
        private void ShowMedicineResult(string title, string message, Action back)
        {
            _nativePage = NativeMenuPage.Dialog;
            _pageBack = back;
            _nativeView.BeginOverlay(title, back);
            DrawNativeMessage(title, message, back);
        }

        internal void PresentNativeMedicine(Func<(bool committed, bool succeeded, string feedback)> attempt, Action returnToCrafting)
        {
            if (IsNativeMedicinePresenting || _nativePage != NativeMenuPage.Crafting || _nativeView?.Content == null)
                return;
            // Only returning from this result dialog should restore the previous list.
            var position = _craftListScroll;
            _craftListScroll = null;
            void ResumeCrafting()
            {
                _craftListScroll = position;
                returnToCrafting();
            }

            var view = _nativeView.Content.gameObject.AddComponent<NativeMedicineCraftingView>();
            _medicinePresentation = view;
            try
            {
                bool succeeded = false;
                string feedback = null;
                view.Init(_nativeView, _mainMenuCanvasGroup, _medicineSparkBounds, () =>
                {
                    if (_medicinePresentation != view)
                        return;
                    _medicinePresentation = null;
                    PlayNativeUiFeedbackSfx(succeeded ? "wa006" : "wa007");
                    ShowMedicineResult(succeeded ? "合成成功" : "合成失败", feedback, ResumeCrafting);
                }, () =>
                {
                    if (_medicinePresentation == view)
                        _medicinePresentation = null;
                });
                var result = attempt();
                succeeded = result.succeeded;
                feedback = result.feedback;
                if (!result.committed)
                {
                    CancelNativeMedicinePresentation();
                    ShowMedicineResult("药品合成", feedback, ResumeCrafting);
                    return;
                }
                view.BeginStartSound(TryGetNativeService<Audio.AudioManager>(), _partyResources.GetSfxFilePath("wa025"));
            }
            catch
            {
                CancelNativeMedicinePresentation();
                throw;
            }
        }
#endif
    }
}
