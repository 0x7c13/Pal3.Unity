// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    internal enum EncampPhase
    {
        Instructions,
        Prompt,
        Wheel,
        Result,
        Statistics,
        Closed,
    }

    // Mutable projection only. The round owns timing, RNG, rewards and phase changes.
    internal sealed class EncampDisplay
    {
        internal EncampPhase Phase;
        internal float PointerAngle;
        internal int[] Portraits = new int[4];
        internal bool DialogAdmitted;
        internal bool CanExitStatistics;
        internal float MessageExpansion;
        internal string ResultText = string.Empty;
        internal EncampMemberDisplay[] Members = Array.Empty<EncampMemberDisplay>();
    }

    internal sealed class EncampMemberDisplay
    {
        internal int ActorId;
        internal string Name = string.Empty;
        internal int MaxJing;
        internal int MaxShen;
        internal int DisplayedJing;
        internal int DisplayedShen;
        internal float JingPixels;
        internal float ShenPixels;
    }

    internal sealed class EncampActions
    {
        internal Action Instructions;
        internal Action Prompt;
        internal Action Stop;
        internal Action Result;
        internal Action Continue;
    }

    internal sealed class EncampPresentation : IDisposable
    {
        private const string Camp = @"SubGame\Encampment\";
        private const string Heads = @"UI\GameMainUI\Communal\AttFrameHead";
        private const string Dialog = @"UI\GameMainUI\MUIDialog\Normal\";
        private const string Note = @"UI\Flex\Note";
        private static readonly Color NativeText = new Color32(31, 251, 255, 255);
        private readonly MiniGameScreen _screen;
        private readonly EncampDisplay _display;
        private readonly EncampActions _actions;
        private readonly Dictionary<string, Sprite> _sprites = new(StringComparer.OrdinalIgnoreCase);
        private readonly IDisposable _layout;
        private readonly RectTransform _root;
        private readonly RectTransform _instructions;
        private readonly RectTransform _wheel;
        private readonly RectTransform _prompt;
        private readonly RectTransform _result;
        private readonly RectTransform _statistics;
        private readonly RectTransform _pointer;
        private readonly MiniGameButton _wheelTarget;
        private readonly MiniGameButton _resultTarget;
        private readonly Image[] _portraits = new Image[4];
        private readonly Image[] _notePieces = new Image[9];
        private readonly TextMeshProUGUI _promptText;
        private readonly TextMeshProUGUI _resultText;
        private readonly MemberView[] _members = new MemberView[5];
        private EncampPhase _renderedPhase;
        private bool _disposed;

        internal EncampPresentation(MiniGameScreen screen, EncampDisplay display,
            EncampActions actions, string remarks, string prompt)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _display = display ?? throw new ArgumentNullException(nameof(display));
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
            if (string.IsNullOrWhiteSpace(remarks))
                throw new ArgumentException("Missing native encampment instructions.", nameof(remarks));
            if (string.IsNullOrWhiteSpace(prompt))
                throw new ArgumentException("Missing native encampment prompt.", nameof(prompt));

            // All mandatory resources are checked before borrowing the common layout.
            foreach (string name in new[]
            {
                "Remark", "TurnTable", "Pointer", "BlanceBk", "JingText", "ShenText",
                "BarBk", "JingProgress", "ShenProgress",
            })
                Require(Camp + name + ".tga");
            for (int index = 0; index < 5; index++)
            {
                Require(Camp + "head" + index + ".tga");
                Require(Heads + index + ".tga");
            }
            Require(Dialog + "DlgBackground.tga");
            for (int state = 0; state < 3; state++)
                Require(Dialog + "Yes" + state + ".tga");
            for (int piece = 0; piece < 9; piece++)
                Require(Note + piece + ".tga");

            _layout = screen.UseEncampLayout();
            try
            {
                _root = Panel("Native encampment", screen.Root);
                Blocker(_root);

                _instructions = Panel("Encampment instructions", _root);
                Rect remark = new(125, 172, 550, 256);
                NativeStatic("Native instructions", _instructions, remark.position, Art(Camp + "Remark.tga"));
                Text("Encampment remarks", _instructions, new Rect(193, 222, 414, 156), remarks);
                Target("Read encampment instructions", _instructions, remark,
                    EncampPhase.Instructions, () => _actions.Instructions?.Invoke());

                _wheel = Panel("Encampment wheel", _root);
                Rect table = new(200, 160, 418, 418);
                Vector2[] portraitPositions =
                {
                    // Center the 71x72 atlas heads in the artwork's four
                    // transparent openings, rather than the 78x78 hit boxes.
                    new(371, 160), new(201, 329), new(368, 497), new(543, 329),
                };
                for (int index = 0; index < _portraits.Length; index++)
                    _portraits[index] = NativeStatic("Wheel portrait " + index, _wheel,
                        portraitPositions[index], Art(Camp + "head0.tga"));
                // Native UI draws the turntable after the portraits: its
                // transparent openings reveal the faces while its rims mask them.
                NativeStatic("Native turntable", _wheel, table.position, Art(Camp + "TurnTable.tga"));
                _pointer = Artwork("Native pointer", _wheel, new Rect(382, 271, 46, 192),
                    Art(Camp + "Pointer.tga")).rectTransform;
                _wheelTarget = Target("Stop or continue encampment", _wheel, table,
                    null, InvokeWheel);

                _statistics = Panel("Encampment statistics", _root);
                for (int index = 0; index < _members.Length; index++)
                    _members[index] = new MemberView(this, _statistics, index);

                // The full modal surface prevents clicks reaching wheel/statistics.
                // MiniGameButton consumes both rejected and accepted press edges.
                _prompt = Panel("Encampment prompt", _root);
                Target("Acknowledge encampment prompt", _prompt, new Rect(0, 0, 800, 600),
                    EncampPhase.Prompt, () => _actions.Prompt?.Invoke());
                for (int piece = 0; piece < _notePieces.Length; piece++)
                    _notePieces[piece] = Artwork("Native note " + piece, _prompt,
                        new Rect(0, 0, 32, 32), Art(Note + piece + ".tga"));
                _promptText = Text("Encampment prompt text", _prompt,
                    new Rect(256, 228, 288, 62), prompt);

                _result = Panel("Encampment result", _root);
                Blocker(_result);
                NativeStatic("Native result background", _result, new Vector2(246, 245),
                    Art(Dialog + "DlgBackground.tga"));
                _resultText = Text("Encampment result text", _result,
                    new Rect(252, 251, 296, 65), string.Empty);
                _resultTarget = Target("Confirm encampment result", _result,
                    new Rect(355, 313, 90, 44), EncampPhase.Result, () => _actions.Result?.Invoke());
                Image yes = NativeStatic("Native Yes", _resultTarget.transform,
                    new Vector2(355, 322), Art(Dialog + "Yes0.tga"), new Vector2(400, 335));
                _resultTarget.targetGraphic = yes;
                _resultTarget.transition = Selectable.Transition.SpriteSwap;
                _resultTarget.spriteState = new SpriteState
                {
                    highlightedSprite = Art(Dialog + "Yes1.tga"),
                    selectedSprite = Art(Dialog + "Yes1.tga"),
                    pressedSprite = Art(Dialog + "Yes2.tga"),
                    disabledSprite = Art(Dialog + "Yes0.tga"),
                };
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private Sprite Require(string path)
        {
            if (!_screen.Art.Contains(path))
                throw new FileNotFoundException("Missing native encampment artwork.", path);
            Sprite sprite = _screen.Art.Get(path, 0) ??
                throw new FileNotFoundException("Missing native encampment artwork.", path);
            _sprites.Add(path, sprite);
            return sprite;
        }

        private Sprite Art(string path) => _sprites[path];

        private static Vector2 Position(Rect rect) => new(rect.center.x - 400, 300 - rect.center.y);

        private static RectTransform Panel(string name, Transform parent) =>
            MiniGameScreen.Rect(name, parent, new Vector2(800, 600), Vector2.zero);

        private static void Blocker(RectTransform root)
        {
            var image = root.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
        }

        private static void Place(RectTransform transform, Rect rect)
        {
            transform.sizeDelta = rect.size;
            transform.anchoredPosition = Position(rect);
        }

        private static Image Artwork(string name, Transform parent, Rect rect, Sprite sprite)
        {
            var image = MiniGameScreen.Rect(name, parent, rect.size, Position(rect)).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
            return image;
        }

        private static Image NativeStatic(string name, Transform parent, Vector2 topLeft, Sprite sprite,
            Vector2? parentCenter = null)
        {
            // UIStatic's atlas draw dimensions differ from its logical hit rectangle.
            Rect draw = new(topLeft.x, topLeft.y - .5f, sprite.rect.width + .5f, sprite.rect.height + .5f);
            Image image = Artwork(name, parent, draw, sprite);
            if (parentCenter is { } center)
                image.rectTransform.anchoredPosition = new Vector2(draw.center.x - center.x, center.y - draw.center.y);
            return image;
        }

        private TextMeshProUGUI Text(string name, Transform parent, Rect rect, string value)
        {
            TextMeshProUGUI label = _screen.Label(Decode(value), parent, rect.size, Position(rect), 16);
            label.name = name;
            label.color = NativeText;
            label.richText = false;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.margin = new Vector4(8, 8, 8, 8);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;
            return label;
        }

        private static string Decode(string value) => (value ?? string.Empty).Replace("\\n", "\n");

        private bool CanInvoke(EncampPhase phase) => !_disposed && _screen.CanAcceptInput &&
            _root != null && _root.gameObject.activeInHierarchy && _display.Phase == phase &&
            _renderedPhase == phase && _screen.IgnorePointerPress?.Invoke() != true &&
            (phase is not (EncampPhase.Prompt or EncampPhase.Result) || _display.DialogAdmitted) &&
            (phase != EncampPhase.Statistics || _display.CanExitStatistics);

        private MiniGameButton Target(string name, Transform parent, Rect hit, EncampPhase? phase, Action action)
        {
            var root = MiniGameScreen.Rect(name, parent, hit.size, Position(hit));
            var image = root.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            var button = root.gameObject.AddComponent<MiniGameButton>();
            button.IsInputBlocked = () => _screen.IsInputBlocked;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.PressOnPointerDown = () => true;
            button.IgnorePointerPress = () => phase is { } expected ? !CanInvoke(expected) : !CanInvokeWheel();
            button.onClick.AddListener(() =>
            {
                if (!_disposed && button != null && button.isActiveAndEnabled && button.IsInteractable() &&
                    (phase is { } expected ? CanInvoke(expected) : CanInvokeWheel()))
                {
                    action();
                    Render();
                }
            });
            return button;
        }

        private bool CanInvokeWheel() => CanInvoke(EncampPhase.Wheel) || CanInvoke(EncampPhase.Statistics);

        private void InvokeWheel()
        {
            if (_display.Phase == EncampPhase.Wheel)
                _actions.Stop?.Invoke();
            else if (_display.Phase == EncampPhase.Statistics)
                _actions.Continue?.Invoke();
        }

        internal void Render()
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _renderedPhase = _display.Phase;
            if (_display.Phase == EncampPhase.Closed)
            {
                _root.gameObject.SetActive(false);
                return;
            }
            _root.gameObject.SetActive(true);
            bool wheel = _display.Phase is EncampPhase.Wheel or EncampPhase.Result or EncampPhase.Statistics;
            _instructions.gameObject.SetActive(_display.Phase == EncampPhase.Instructions);
            _wheel.gameObject.SetActive(wheel);
            _prompt.gameObject.SetActive(_display.Phase == EncampPhase.Prompt);
            _result.gameObject.SetActive(_display.Phase == EncampPhase.Result);
            _statistics.gameObject.SetActive(_display.Phase == EncampPhase.Statistics);
            _wheelTarget.interactable = _display.Phase == EncampPhase.Wheel ||
                (_display.Phase == EncampPhase.Statistics && _display.CanExitStatistics);
            _resultTarget.interactable = _display.DialogAdmitted;
            if (!float.IsFinite(_display.PointerAngle))
                throw new InvalidDataException("Invalid encampment pointer angle.");
            _pointer.localRotation = Quaternion.Euler(0, 0, _display.PointerAngle);
            if (_display.Portraits == null || _display.Portraits.Length != _portraits.Length)
                throw new InvalidDataException("Encampment requires four portrait slots.");
            for (int index = 0; index < _portraits.Length; index++)
            {
                int actor = _display.Portraits[index];
                _portraits[index].gameObject.SetActive(wheel && actor >= 0);
                if (actor < -1 || actor > 4)
                    throw new InvalidDataException("Invalid encampment portrait actor.");
                if (actor >= 0)
                    _portraits[index].sprite = Art(Camp + "head" + actor + ".tga");
            }
            _resultText.text = Decode(_display.ResultText);
            RenderNote();
            EncampMemberDisplay[] members = _display.Members ?? Array.Empty<EncampMemberDisplay>();
            if (members.Length > _members.Length)
                throw new InvalidDataException("Too many encampment members.");
            for (int index = 0; index < _members.Length; index++)
                _members[index].Render(index < members.Length ? members[index] : null);
        }

        private void RenderNote()
        {
            if (!float.IsFinite(_display.MessageExpansion))
                throw new InvalidDataException("Invalid encampment message expansion.");
            float progress = Mathf.Clamp01(_display.MessageExpansion);
            float eased = (1 - Mathf.Cos(progress * 3.1415927f)) * .5f;
            // Original UpdateVal<int> truncates its interpolated RECT boundaries.
            int left = (int)Mathf.Lerp(384, 250, eased);
            int top = (int)Mathf.Lerp(248, 200, eased);
            int right = (int)Mathf.Lerp(416, 550, eased);
            int bottom = (int)Mathf.Lerp(280, 328, eased);
            int width = Math.Min(32, (right - left) / 2);
            int height = Math.Min(32, (bottom - top) / 2);
            Rect[] pieces =
            {
                new(left, top, width, height),
                new(left, bottom - height, width, height),
                new(right - width, bottom - height, width, height),
                new(right - width, top, width, height),
                new(left, top + height, width, bottom - top - 2 * height),
                new(left + width, bottom - height, right - left - 2 * width, height),
                new(right - width, top + height, width, bottom - top - 2 * height),
                new(left + width, top, right - left - 2 * width, height),
                new(left + width, top + height, right - left - 2 * width, bottom - top - 2 * height),
            };
            for (int index = 0; index < _notePieces.Length; index++)
            {
                Place(_notePieces[index].rectTransform, pieces[index]);
                _notePieces[index].enabled = pieces[index].width > 0 && pieces[index].height > 0;
            }
            _promptText.gameObject.SetActive(progress >= 1);
        }

        private sealed class MemberView
        {
            private readonly EncampPresentation _view;
            private readonly RectTransform _root;
            private readonly Image _head;
            private readonly Image _jing;
            private readonly Image _shen;
            private readonly TextMeshProUGUI _jingText;
            private readonly TextMeshProUGUI _shenText;
            private readonly float _left;

            internal MemberView(EncampPresentation view, Transform parent, int ordinal)
            {
                _view = view;
                _left = ordinal * 202;
                _root = Panel("Encampment member " + ordinal, parent);
                NativeStatic("Native member background", _root, new Vector2(_left, 0), view.Art(Camp + "BlanceBk.tga"));
                _head = NativeStatic("Native member portrait", _root, new Vector2(_left + 58, 33), view.Art(Heads + "0.tga"));
                NativeStatic("Native Jing label", _root, new Vector2(_left + 40, 132), view.Art(Camp + "JingText.tga"));
                NativeStatic("Native Shen label", _root, new Vector2(_left + 40, 158), view.Art(Camp + "ShenText.tga"));
                Artwork("Native Jing background", _root, new Rect(_left + 56.5f, 138, 76, 12), view.Art(Camp + "BarBk.tga"));
                Artwork("Native Shen background", _root, new Rect(_left + 56.5f, 164, 76, 12), view.Art(Camp + "BarBk.tga"));
                _jing = Artwork("Native Jing progress", _root, new Rect(_left + 58.5f, 141, 0, 6), view.Art(Camp + "JingProgress.tga"));
                _shen = Artwork("Native Shen progress", _root, new Rect(_left + 58.5f, 167, 0, 6), view.Art(Camp + "ShenProgress.tga"));
                _jingText = view.Text("Jing current/max", _root, new Rect(_left + 66, 116, 80, 32), string.Empty);
                _shenText = view.Text("Shen current/max", _root, new Rect(_left + 66, 142, 80, 32), string.Empty);
                foreach (TextMeshProUGUI value in new[] { _jingText, _shenText })
                {
                    value.margin = Vector4.zero;
                    value.textWrappingMode = TextWrappingModes.NoWrap;
                    value.enableAutoSizing = true;
                    value.fontSizeMin = 12;
                    value.fontSizeMax = 16;
                    value.overflowMode = TextOverflowModes.Truncate;
                }
            }

            internal void Render(EncampMemberDisplay member)
            {
                _root.gameObject.SetActive(member != null);
                if (member == null)
                    return;
                if (member.ActorId < 0 || member.ActorId > 4 ||
                    !float.IsFinite(member.JingPixels) || !float.IsFinite(member.ShenPixels))
                    throw new InvalidDataException("Invalid encampment member projection.");
                _root.name = "Encampment member " + member.ActorId + " " + member.Name;
                _head.sprite = _view.Art(Heads + member.ActorId + ".tga");
                _jingText.text = member.DisplayedJing + "/" + member.MaxJing;
                _shenText.text = member.DisplayedShen + "/" + member.MaxShen;
                // Keep the entire native force UV; resizing is not an Image.fillAmount crop.
                float jing = Mathf.Clamp(member.JingPixels, 0, 70);
                float shen = Mathf.Clamp(member.ShenPixels, 0, 70);
                Place(_jing.rectTransform, new Rect(_left + 58.5f, 141, jing, 6));
                Place(_shen.rectTransform, new Rect(_left + 58.5f, 167, shen, 6));
                _jing.enabled = jing > 0;
                _shen.enabled = shen > 0;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_root != null)
            {
                _root.gameObject.SetActive(false);
                MiniGameScreen.DestroyOwned(_root.gameObject);
            }
            _layout?.Dispose();
        }
    }
}
#endif
