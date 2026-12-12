// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;

    public sealed partial class BattlePreview
    {
        private BattleSession _formationCameraBattle;
        private long _formationCameraVersion = -1;

        private void BindFormationCamera(BattleSession battle)
        {
            UnbindFormationCamera();
            _formationCameraBattle = battle;
            battle.FormationControlChanged += FormationCameraChanged;
        }

        private void UnbindFormationCamera()
        {
            if (_formationCameraBattle != null)
                _formationCameraBattle.FormationControlChanged -= FormationCameraChanged;
            _formationCameraBattle = null;
            _formationCameraVersion = -1;
        }

        private void FormationCameraChanged(bool opened)
        {
            if (_disposed || _scenario.Camera.Override || Camera == null ||
                _formationCameraBattle?.Status != BattleSessionStatus.Running ||
                _formationCameraBattle.IsModalPresentation || _resultBattle != null)
            {
                _formationCameraVersion = -1;
                return;
            }
            if (opened)
            {
                // Native ProcControl starts list 6 synchronously with entry.
                // Later effect camera commands retain their original call order.
                _formationCameraVersion = Camera.StartList(6) ? Camera.ListVersion : -1;
            }
            else
            {
                // Do not replace an effect/result camera which took ownership
                // after entry, including a repeated list index or explicit stop.
                if (_formationCameraVersion >= 0 && _formationCameraVersion == Camera.ListVersion)
                    Camera.StartList(7);
                _formationCameraVersion = -1;
            }
        }
    }
}
