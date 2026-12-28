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
    using UI.Toolkit;
    using UI.Field;
    using UnityEngine.UIElements;
    using UnityEngine;

    public sealed partial class Pal3
    {
        private Mv3ModelRenderer _fieldHitBody;
        private Label _fieldDamageText;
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
            ShowDamageNumber(lost);
        }

        private void ShowDamageNumber(int lost)
        {
            if (_fieldDamageText == null)
            {
                _fieldDamageText = FieldHud.Caption(_touchControlUIManager.Hud.Root, "", default, 42);
                _fieldDamageText.name = "HP loss";
                _fieldDamageText.style.unityFontStyleAndWeight = FontStyle.Bold;
                _fieldDamageText.style.unityTextOutlineColor = (Color)new Color32(61, 13, 8, 245);
                _fieldDamageText.style.unityTextOutlineWidth = 2;
                _fieldDamageText.style.textShadow = new TextShadow { offset = new Vector2(0, 2), blurRadius = 5, color = new Color(.21f, .02f, 0, .9f) };
            }
            _fieldDamageText.style.opacity = 0;
            _fieldDamageText.text = "-" + lost;
            _fieldDamageText.visible = true;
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
            if (_fieldDamageText == null || !_fieldDamageText.visible)
                return;
            if (age >= FieldLabelDuration)
            {
                _fieldDamageText.visible = false;
                return;
            }
            if (!_fieldHitBody.IsInitialized)
            {
                _fieldDamageText.style.opacity = 0;
                return;
            }

            Bounds bounds = _fieldHitBody.GetRendererBounds();
            Vector3 screen = mainCamera.WorldToScreenPoint(bounds.center + Vector3.up * bounds.extents.y);
            PositionDamageNumber(screen, age);
        }

        private void PositionDamageNumber(Vector3 screen, float age)
        {
            _fieldDamageText.style.opacity = screen.z > 0 ? 1f - Mathf.InverseLerp(.53f, FieldLabelDuration, age) : 0;
            float unit = _touchControlUIManager.Hud.Unit;
            float phase = Mathf.Clamp01(age / FieldLabelDuration);
            float rise = 1 - Mathf.Pow(1 - phase, 3);
            float pop = 1 + .16f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(age / .2f));
            _fieldDamageText.style.color = Color.Lerp(new Color(1, .8f, .54f), new Color(1, .32f, .21f), rise);
            _fieldDamageText.style.scale = new Scale(new Vector3(pop, pop, 1));
            var safe = GameViewport.Bounds;
            float x = Mathf.Clamp(screen.x / unit, safe.xMin / unit + 75, safe.xMax / unit - 75);
            float y = Mathf.Clamp((Screen.height - screen.y) / unit - 25 - rise * 64,
                (Screen.height - safe.yMax) / unit + 34, (Screen.height - safe.yMin) / unit - 34);
            MenuScreen.PlaceMoving(_fieldDamageText, x - 135, y - 34, 270, 68);
        }

        private void ClearFieldDamage()
        {
            if (_fieldHitBody != null)
                _fieldHitBody.SetFieldHit(false);
            _fieldHitBody = null;
            if (_fieldDamageText != null)
                _fieldDamageText.visible = false;
        }
    }
}
