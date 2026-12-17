// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game
{
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Rendering.Renderer;
    using State;
    using TMPro;
    using UnityEngine;

    public sealed partial class Pal3
    {
        private Mv3ModelRenderer _fieldHitBody;
        private TextMeshProUGUI _fieldDamageText;
        private const float FieldFlashDuration = .35f;
        private const float FieldLabelDuration = .85f;
        private float _fieldFlashAge;
        private float _fieldDamageAge;

#if PAL3
        private static readonly string[] FieldHurtVoices = { "we015", "we016", "we017", "we018", "we019" };

#elif PAL3A
        private static readonly string[] FieldHurtVoices = { "we002", "we003", "we004", "we005", "we006" };
#endif

        internal void PlayFieldHurtVoice(int actorId)
        {
            if ((uint)actorId < FieldHurtVoices.Length)
                Execute(new Core.Command.SceCommands.PlaySfxCommand(FieldHurtVoices[actorId], 1));
        }

        internal void ShowFieldDamage(IGameEntity actor, int lost)
        {
            if (actor.IsNullOrDisposed())
                return;
            Mv3ModelRenderer body = actor.GetComponent<Mv3ModelRenderer>();
            if (body == null)
                return;
            // Trigger callbacks wrap the same scene object in a new IGameEntity.
            // The model component identifies the actual target across both paths.
            if (_fieldHitBody != body)
            {
                ClearFieldDamage();
                _fieldHitBody = body;
                _fieldDamageAge = FieldLabelDuration;
            }
            // At 1 HP a trap can still flash immediately after a poison tick.
            // Do not hide or extend the earlier loss when this hit costs no HP.
            _fieldFlashAge = 0;
            if (lost <= 0)
                return;
            _fieldDamageAge = 0;
            if (_fieldDamageText == null)
            {
                var overlay = new GameObject("Field damage", typeof(RectTransform), typeof(Canvas));
                overlay.transform.SetParent(transform, false);
                overlay.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var label = new GameObject("HP loss", typeof(RectTransform), typeof(TextMeshProUGUI));
                label.transform.SetParent(overlay.transform, false);
                _fieldDamageText = label.GetComponent<TextMeshProUGUI>();
                _fieldDamageText.font = menuFont;
                _fieldDamageText.raycastTarget = false;
                _fieldDamageText.alignment = TextAlignmentOptions.Center;
                _fieldDamageText.fontStyle = FontStyles.Bold;
                _fieldDamageText.outlineColor = new Color32(54, 6, 4, 255);
                _fieldDamageText.outlineWidth = .24f;
                _fieldDamageText.colorGradient = new VertexGradient(
                    new Color32(255, 164, 99, 255), new Color32(255, 164, 99, 255),
                    new Color32(255, 43, 20, 255), new Color32(255, 43, 20, 255));
                _fieldDamageText.enableVertexGradient = true;
            }
            _fieldDamageText.alpha = 0;
            _fieldDamageText.SetText("-{0}", (float)lost);
            _fieldDamageText.gameObject.SetActive(true);
        }

        private void UpdateFieldDamage(GameState state, float deltaTime)
        {
            // A destroyed Unity component still owns a label until we clear it.
            if (_fieldHitBody is null)
                return;
            if (_fieldHitBody == null || state is not (GameState.Gameplay or GameState.Cutscene) ||
                mainCamera == null || (_fieldDamageAge >= FieldLabelDuration && _fieldFlashAge >= FieldFlashDuration))
            {
                ClearFieldDamage();
                return;
            }

            float flash = _fieldFlashAge;
            _fieldFlashAge += deltaTime;
            _fieldHitBody.SetFieldHit(flash < .13f || flash is >= .21f and < FieldFlashDuration);
            float age = _fieldDamageAge;
            _fieldDamageAge += deltaTime;
            if (_fieldDamageText == null || !_fieldDamageText.gameObject.activeSelf)
                return;
            if (age >= FieldLabelDuration)
            {
                _fieldDamageText.gameObject.SetActive(false);
                return;
            }
            if (!_fieldHitBody.IsInitialized)
            {
                _fieldDamageText.alpha = 0;
                return;
            }

            Bounds bounds = _fieldHitBody.GetRendererBounds();
            Vector3 screen = mainCamera.WorldToScreenPoint(bounds.center + Vector3.up * bounds.extents.y);
            _fieldDamageText.alpha = screen.z > 0 ? 1f - Mathf.InverseLerp(.53f, FieldLabelDuration, age) : 0;
            float size = Mathf.Max(15, Screen.height * .047f);
            _fieldDamageText.fontSize = size;
            _fieldDamageText.rectTransform.sizeDelta = new Vector2(size * 7, size * 1.6f);
            _fieldDamageText.rectTransform.position = new Vector3(screen.x,
                Mathf.Min(Screen.safeArea.yMax - size, screen.y + size * (.55f + 1.6f * age)), 0);
        }

        private void ClearFieldDamage()
        {
            if (_fieldHitBody != null)
                _fieldHitBody.SetFieldHit(false);
            _fieldHitBody = null;
            if (_fieldDamageText != null)
                _fieldDamageText.gameObject.SetActive(false);
        }
    }
}
