// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;

    public sealed partial class BattlePreview
    {
        private BattleSession _cameraBattle;
        private long _formationCameraVersion = -1;

        private void BindStageCamera(BattleSession battle)
        {
            UnbindStageCamera();
            _cameraBattle = battle;
            battle.FormationControlChanged += FormationCameraChanged;
            battle.CoAttackPositionsRestored += RestoreComboCamera;
        }

        private void UnbindStageCamera()
        {
            if (_cameraBattle != null)
            {
                _cameraBattle.FormationControlChanged -= FormationCameraChanged;
                _cameraBattle.CoAttackPositionsRestored -= RestoreComboCamera;
            }
            _cameraBattle = null;
            _formationCameraVersion = -1;
        }

        private void RestoreComboCamera(int comboId)
        {
            // PAL3 list 78 ends behind the enemy. Use the native one-second
            // return during the fade unless a later camera command took over.
            if (BattleData.Variant == "PAL3" && comboId == 509 && Camera.LastStartedList == 78 &&
                !_scenario.Camera.Override && _cameraBattle.Status == BattleSessionStatus.Running && _resultBattle == null)
                Camera.StartList(7);
        }

        private void FormationCameraChanged(bool opened)
        {
            if (_disposed || _scenario.Camera.Override || Camera == null ||
                _cameraBattle?.Status != BattleSessionStatus.Running ||
                _cameraBattle.IsModalPresentation || _resultBattle != null)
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
