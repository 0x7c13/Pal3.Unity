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
    using System.Text;
    using TMPro;
    using Style = MiniGamePanel.Style;
    using UnityEngine;
    using UnityEngine.UI;
    using UnityEngine.EventSystems;

    internal sealed class AppraisalActions
    {
        internal Func<bool> CanAcknowledge;
        internal Action<Vector2> Drag;
        internal Action<int> SelectStudy, SelectQueue, SelectSide, ArmMagnifier, Magnify, AdjustZoom;
        internal Action Start, StudyOverview, Confirm, Recover, Acknowledge, Claim, AbandonRewards, Cancel;
        internal Action<bool> ExitDecision;
    }

    // This view projects the session's state. Model loading, timing, judgments,
    // inventory and sounds remain with the session which owns these callbacks.
    internal sealed class AppraisalPresentation : IDisposable
    {
        internal static readonly Rect FocusedModelViewport = new(106, 198, 586, 346);

        private const string Exhibit = @"SubGame\Appraise\Exhibit\";
        private const string Doing = @"SubGame\Appraise\Do\";
        private const string Numbers = @"SubGame\Appraise\Number\";
        private static readonly Color Ink = new Color32(11, 40, 48, 255);
        private static readonly Color Ivory = new Color32(255, 246, 215, 255);
        private static readonly Color Gold = new Color32(255, 220, 143, 255);
        private readonly MiniGameScreen _screen;
        private readonly AppraisalState _state;
        private readonly string[] _names;
        private readonly string[] _studyDescriptions;
        private readonly string[] _failureHints;
        private readonly string[] _rewardNames;
        private readonly bool _rewardsAllowed;
        private readonly AppraisalActions _actions;
        private readonly Dictionary<string, Sprite> _sprites = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Button> _rotationButtons = new();
        private readonly IDisposable _layout;
        private readonly RectTransform _root;
        private readonly RectTransform _studyBackground;
        private readonly RectTransform _comparisonBackground;
        private readonly RectTransform _zoomBackground;
        private readonly RectTransform _study;
        private readonly RectTransform _comparison;
        private readonly RectTransform _timer;
        private readonly RectTransform _zoom;
        private readonly RectTransform _acknowledgement;
        private readonly MiniGameButton _ackTarget;
        private readonly TextMeshProUGUI _ackText;
        private readonly RectTransform _result;
        private readonly RectTransform _resultNote;
        private readonly RectTransform _leftEdge;
        private readonly RectTransform _rightEdge;
        private readonly RectTransform _selection;
        private readonly TextMeshProUGUI _backText;
        private readonly TextMeshProUGUI _helpText;
        private readonly TextMeshProUGUI _exitMessage;
        private readonly TextMeshProUGUI _claimText;
        private readonly MiniGamePanel[] _answerFaces = new MiniGamePanel[2];
        private readonly MiniGamePanel _continueFace;
        private readonly MiniGamePanel _exitFace;
        private float _layoutWidth;
        private bool? _resultOverflow;
        private readonly Image _zoomFrame;
        private readonly Image _zoomSeal;
        private readonly TextMeshProUGUI _zoomName;
        private readonly TextMeshProUGUI _comparisonName;
        private readonly Image _timeForeground;
        private readonly Image[] _digits = new Image[2];
        private readonly Button[] _queues = new Button[5];
        private readonly Button[] _answers = new Button[2];
        private readonly Button[] _magnifiers = new Button[3];
        private readonly Image _armedMagnifier;
        private readonly Button _start;
        private readonly Button _confirm;
        private readonly Button _claim;
        private readonly Button _abandon;
        private readonly Button _back;
        private readonly Button _zoomIn;
        private readonly Button _zoomOut;
        private readonly Button _help;
        private readonly RectTransform _exitConfirmation;
        private readonly TextMeshProUGUI _continueText;
        private readonly TextMeshProUGUI _exitText;
        private readonly AppraisalDragSurface _dragSurface;
        private AppraisalMode _lastMode;
        private bool _lastStudyZoomed;
        private int _lastItem = -1;
        private bool _disposed;
        private bool _showHelp;
        private bool _hasCompared;
        private float _displayedBarWidth = 772;
        private int _targetProgress = 620;
        private float _barSpeed = 620;
        private float _barAlpha = 255;
        private bool _barAlphaIncreasing;
        private bool _barFlashing;
        private bool _stopBarFlash = true;

        internal RawImage ModelsImage
        {
            get;
        }

        internal Vector2Int ModelTargetSize
        {
            get
            {
                // Zoom crops the full projection via UVs. Size it from the fitted canvas,
                // since the visible image covers only part of it when inspecting an item.
                Vector2 size = _screen.Root.rect.size;
                float scale = Mathf.Clamp(_root.lossyScale.x, 1f, SystemInfo.maxTextureSize / size.x);
                return Vector2Int.RoundToInt(size * scale);
            }
        }

        internal Button[] StudyTargets { get; } = new Button[5];

        internal Button[] ComparisonTargets { get; } = new Button[2];

        internal Button ZoomTarget
        {
            get;
        }

        internal AppraisalPresentation(MiniGameScreen screen, AppraisalState state, string[] names,
            string[] studyDescriptions, string[] failureHints, string[] rewardNames, bool rewardsAllowed, AppraisalActions actions)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _names = CopyFive(names, nameof(names));
            _studyDescriptions = CopyFive(studyDescriptions, nameof(studyDescriptions));
            _failureHints = CopyFive(failureHints, nameof(failureHints));
            for (int i = 0; i < _studyDescriptions.Length; i++)
            {
                _studyDescriptions[i] = _studyDescriptions[i].Trim() + Localized("\n<b>拖动古董可旋转查看</b>", "\n<b>拖動古董可旋轉查看</b>");
                _failureHints[i] = _failureHints[i].Trim();
            }
            _rewardNames = CopyFive(rewardNames, nameof(rewardNames));
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
            _rewardsAllowed = rewardsAllowed;
            // Load the complete native control set before changing the common screen.
            PreloadArt();
            _layout = screen.UseAppraisalLayout();
            try
            {
                _root = Panel("Native appraisal", screen.Root);
                _root.gameObject.AddComponent<RectMask2D>();
                var backing = _root.gameObject.AddComponent<Image>();
                backing.color = new Color32(6, 23, 29, 255);
                backing.raycastTarget = false;
                _studyBackground = Panel("Study artwork", _root);
                _comparisonBackground = Panel("Comparison artwork", _root);
                _zoomBackground = Panel("Zoom artwork", _root);
                ModelsImage = MiniGameScreen.Rect("Native model viewport", _root,
                    new Vector2(800, 600), Vector2.zero).gameObject.AddComponent<RawImage>();
                ModelsImage.raycastTarget = false;
                _study = Panel("Study overview", _root);
                Art("Study cells", _studyBackground, new Rect(86, 138, 626, 468), Exhibit + "ExhibitBk.tga");
                Art("Appraisal seal", _study, new Rect(32, 10, 128, 128), Exhibit + "word_type.tga");
                var cells = new[]
                {
                    new Rect(164, 154, 232, 210), new Rect(402, 154, 232, 210),
                    new Rect(96, 372, 198, 206), new Rect(302, 372, 198, 206), new Rect(508, 372, 198, 206),
                };
                for (int index = 0; index < StudyTargets.Length; index++)
                {
                    int item = index;
                    StudyTargets[index] = Target("Study model " + index, _study, cells[index], () => _actions.SelectStudy?.Invoke(item));
                }
                Art("Study remark", _study, new Rect(165, 34, 468, 104), Exhibit + "ExhibitRemark.tga");

                _comparison = Panel("Comparison", _root);
                Art("Comparison frame", _comparisonBackground, new Rect(90, 136, 624, 462), Doing + "doingBk.tga");
                _timer = Panel("Native timer", _root);
                Art("Timer background", _timer, new Rect(16, 0, 772, 92), Doing + "TimeBarbk.tga");
                _timeForeground = Art("Timer foreground", _timer, new Rect(16, -1, 772, 93), Doing + "TimeBarFo.tga");
                // The foreground includes the dial. Crop its UVs from the right
                // like UIProgressBar::Render instead of rescaling the artwork.
                _timeForeground.type = Image.Type.Filled;
                _timeForeground.fillMethod = Image.FillMethod.Horizontal;
                _timeForeground.fillOrigin = (int)Image.OriginHorizontal.Left;
                _digits[0] = Art("Seconds tens", _timer, new Rect(64, 18, 32, 24), Numbers + "0.tga");
                _digits[1] = Art("Seconds units", _timer, new Rect(64, 42, 32, 24), Numbers + "0.tga");
                Art("Comparison remark", _comparison, new Rect(168, 32, 468, 104), Exhibit + "ExhibitRemark.tga");
                _comparisonName = Text("", _comparison, new Rect(326, 170, 156, 32));
                for (int index = 0; index < _queues.Length; index++)
                {
                    int item = index;
                    _queues[index] = NativeButton("Queue " + index, _comparison,
                        new Rect(120 + index * 40, 162, 40, 46), Doing + "queue", false,
                        () => _actions.SelectQueue?.Invoke(item));
                }
                for (int side = 0; side < ComparisonTargets.Length; side++)
                {
                    int selectedSide = side;
                    ComparisonTargets[side] = Target("Comparison model " + side, _comparison,
                        new Rect(side == 0 ? 112 : 410, 214, 272, 322), () =>
                        {
                            if (_state.Mode == AppraisalMode.MagnifierArmed)
                                _actions.Magnify?.Invoke(selectedSide);
                            else
                                _actions.SelectSide?.Invoke(selectedSide);
                        });
                    string answer = side == 0 ? Localized("左为真", "左為真") : Localized("右为真", "右為真");
                    _answers[side] = Auxiliary(answer, new Rect(side == 0 ? 178 : 472, 545, 150, 52),
                        () => _actions.SelectSide?.Invoke(selectedSide), _comparison, Style.Button);
                    _answers[side].name = "Answer " + side;
                    _answerFaces[side] = _answers[side].GetComponentInChildren<MiniGamePanel>();
                }
                _selection = SelectionFrame();
                for (int index = 0; index < _magnifiers.Length; index++)
                {
                    int slot = index;
                    _magnifiers[index] = NativeButton("Magnifier " + index, _comparison,
                        new Rect(552 + index * 47, 146, 45, 64), Doing + "Magnifier", true,
                        () => _actions.ArmMagnifier?.Invoke(slot));
                }
                _confirm = Auxiliary(Localized("确定", "確定"), new Rect(343, 545, 114, 52),
                    () => _actions.Confirm?.Invoke(), _comparison, Style.Primary);
                _confirm.name = "Confirm appraisal";
                _armedMagnifier = Art("Armed magnifier", _comparison,
                    new Rect(536, 158, 45, 50), Doing + "Magnifier0.tga");

                _zoom = Panel("Magnified exhibit", _root);
                _zoomFrame = Art("Zoom frame", _zoomBackground, new Rect(86, 136, 628, 469), Exhibit + "ExhibitZoom.tga");
                Art("Zoom remark", _zoom, new Rect(165, 34, 468, 104), Exhibit + "ExhibitRemark.tga");
                _zoomSeal = Art("Zoom appraisal seal", _zoom, new Rect(32, 10, 128, 128), Exhibit + "word_type.tga");
                ZoomTarget = Target("Zoomed model", _zoom, FocusedModelViewport, null);
                _dragSurface = ZoomTarget.gameObject.AddComponent<AppraisalDragSurface>();
                _dragSurface.Root = _root;
                _dragSurface.CanDrag = () => CanInvoke(ZoomTarget) &&
                    (_state.Mode == AppraisalMode.Magnified || _state.Mode == AppraisalMode.Study && _state.StudyZoomed);
                _dragSurface.Drag = delta => _actions.Drag?.Invoke(delta);
                _screen.HeldInputCleared += _dragSurface.CancelCapture;
                _zoomName = Text("", _zoom, new Rect(325, 164, 156, 32));
                _start = NativeButton("Begin appraisal", _zoom,
                    new Rect(328, 553, 144, 32), Exhibit + "Do", true, () => _actions.Start?.Invoke());

                _leftEdge = Art("Left edge", _root, new Rect(0, 0, 14, 600), @"UI\GameMainUI\Communal\smt_Line.tga").rectTransform;
                _rightEdge = Art("Right edge", _root, new Rect(786, 0, 14, 600), @"UI\GameMainUI\Communal\smt_Line.tga").rectTransform;
                _back = Auxiliary("返回", new Rect(18, 506, 62, 48), Back);
                _help = Auxiliary("说明", new Rect(722, 506, 62, 48), () =>
                {
                    _showHelp = !_showHelp;
                    Refresh();
                });
                _backText = _back.GetComponentInChildren<TextMeshProUGUI>();
                _helpText = _help.GetComponentInChildren<TextMeshProUGUI>();
                AddRotation("↶", new Rect(18, 234, 62, 48), Vector2.left);
                AddRotation("↷", new Rect(722, 234, 62, 48), Vector2.right);
                AddRotation("↑", new Rect(18, 290, 62, 48), Vector2.up);
                AddRotation("↓", new Rect(722, 290, 62, 48), Vector2.down);
                _zoomIn = Auxiliary("放大", new Rect(18, 346, 62, 48), () => _actions.AdjustZoom?.Invoke(1));
                _zoomOut = Auxiliary("缩小", new Rect(722, 346, 62, 48), () => _actions.AdjustZoom?.Invoke(-1));
                _zoomOut.GetComponentInChildren<TextMeshProUGUI>().text = Localized("缩小", "縮小");

                _acknowledgement = Modal("Answer acknowledgement", _root);
                Image ackSurface = _acknowledgement.GetComponent<Image>();
                ackSurface.color = Color.clear;
                ackSurface.raycastTarget = true;
                _ackTarget = _acknowledgement.gameObject.AddComponent<MiniGameButton>();
                _ackTarget.IsInputBlocked = () => _screen.IsInputBlocked;
                _ackTarget.targetGraphic = ackSurface;
                _ackTarget.transition = Selectable.Transition.None;
                _ackTarget.navigation = new Navigation { mode = Navigation.Mode.None };
                _ackTarget.PressOnPointerDown = () => true;
                _ackTarget.IgnorePointerPress = () => _actions.CanAcknowledge?.Invoke() != true;
                _ackTarget.onClick.AddListener(() =>
                {
                    if (CanInvoke(_ackTarget) &&
                        (_state.Mode is AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement) &&
                        _actions.CanAcknowledge?.Invoke() == true)
                        _actions.Acknowledge?.Invoke();
                });
                Note(_acknowledgement, new Rect(255, 252, 290, 96));
                _ackText = Text("", _acknowledgement, new Rect(260, 274, 280, 48));
                _ackText.fontSize = 22;
                _ackText.name = "Acknowledgement message";
                _result = Modal("Appraisal result", _root);
                _resultNote = Note(_result, new Rect(190, 150, 420, 300));
                _claim = Auxiliary(Localized("确定", "確定"), new Rect(320, 385, 160, 52),
                    () => _actions.Claim?.Invoke(), _result, Style.Primary);
                _claim.name = "Claim appraisal result";
                _claimText = _claim.GetComponentInChildren<TextMeshProUGUI>();
                _abandon = Auxiliary("放弃奖励并继续", new Rect(202, 385, 194, 52),
                    () => _actions.AbandonRewards?.Invoke(), _result, Style.Button);
                _abandon.GetComponentInChildren<TextMeshProUGUI>().text = Localized("放弃奖励并继续", "放棄獎勵並繼續");
                _exitConfirmation = Modal("Confirm appraisal exit", _root);
                Note(_exitConfirmation, new Rect(166, 182, 468, 236));
                _exitMessage = Text("", _exitConfirmation, new Rect(188, 191, 424, 125));
                _exitMessage.fontSize = 18;
                _exitMessage.color = Ivory;
                Button resume = Auxiliary("继续观摩", new Rect(218, 336, 166, 54),
                    () => _actions.ExitDecision?.Invoke(false), _exitConfirmation);
                Button exit = Auxiliary("退出鉴定", new Rect(416, 336, 166, 54),
                    () => _actions.ExitDecision?.Invoke(true), _exitConfirmation);
                _continueText = resume.GetComponentInChildren<TextMeshProUGUI>();
                _exitText = exit.GetComponentInChildren<TextMeshProUGUI>();
                _continueFace = resume.GetComponentInChildren<MiniGamePanel>();
                _exitFace = exit.GetComponentInChildren<MiniGamePanel>();
                Refresh();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static string[] CopyFive(string[] values, string parameter)
        {
            if (values == null || values.Length != 5)
                throw new ArgumentException("Appraisal requires five entries.", parameter);
            var copy = (string[])values.Clone();
            for (int index = 0; index < copy.Length; index++)
                if (copy[index] == null)
                    throw new ArgumentException("Appraisal text cannot be null.", parameter);
            return copy;
        }

        private Sprite Sprite(string path)
        {
            if (!_sprites.TryGetValue(path, out Sprite sprite))
            {
                sprite = _screen.Art.Get(path, 0) ?? throw new FileNotFoundException("Missing appraisal artwork.", path);
                _sprites.Add(path, sprite);
            }
            return sprite;
        }

        private void PreloadArt()
        {
            foreach (string path in new[]
            {
                Exhibit + "ExhibitRemark.tga", Exhibit + "ExhibitBk.tga", Exhibit + "ExhibitZoom.tga", Exhibit + "word_type.tga",
                Doing + "doingBk.tga", Doing + "ExhibitZoom.tga", Doing + "TimeBarbk.tga", Doing + "TimeBarFo.tga",
                Doing + "queue0.tga", Doing + "queue1.tga", Doing + "unQueue.tga",
                Doing + "unMagnifier.tga",
                @"UI\GameMainUI\Communal\smt_Line.tga",
            })
                Sprite(path);
            for (int state = 0; state < 3; state++)
            {
                Sprite(Exhibit + "Do" + state + ".tga");
                Sprite(Doing + "Magnifier" + state + ".tga");
            }
            for (int digit = 0; digit < 10; digit++)
                Sprite(Numbers + digit + ".tga");
        }

        // Original UI coordinates are top-left in the fixed 800x600 logical canvas.
        private static Vector2 Position(Rect rect) => new(rect.center.x - 400, 300 - rect.center.y);

        private static void Place(RectTransform transform, Rect rect)
        {
            transform.sizeDelta = rect.size;
            transform.anchoredPosition = Position(rect);
        }

        internal void SetModelViewport(bool focused)
        {
            Rect viewport = focused ? FocusedModelViewport : new Rect(0, 0, 800, 600);
            Place(ModelsImage.rectTransform, viewport);
            // Sample the same full native projection, but never composite model pixels
            // over the name, instructions or buttons outside the exhibit aperture.
            ModelsImage.uvRect = new Rect(viewport.x / 800, 1 - viewport.yMax / 600,
                viewport.width / 800, viewport.height / 600);
        }

        private static RectTransform Panel(string name, Transform parent) =>
            MiniGameScreen.Rect(name, parent, new Vector2(800, 600), Vector2.zero);

        private Image Art(string name, Transform parent, Rect rect, string path)
        {
            var image = MiniGameScreen.Rect(name, parent, rect.size, Position(rect)).gameObject.AddComponent<Image>();
            image.sprite = Sprite(path);
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
            return image;
        }

        private TextMeshProUGUI Text(string text, Transform parent, Rect rect)
        {
            TextMeshProUGUI label = _screen.Label(text, parent, rect.size, Position(rect), 16);
            label.color = Gold;
            label.textWrappingMode = TextWrappingModes.Normal;
            return label;
        }

        private Button Target(string name, Transform parent, Rect rect, Action action)
        {
            var image = MiniGameScreen.Rect(name, parent, rect.size, Position(rect)).gameObject.AddComponent<Image>();
            image.color = Color.clear;
            var button = image.gameObject.AddComponent<MiniGameButton>();
            button.IsInputBlocked = () => _screen.IsInputBlocked;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (action != null)
                button.onClick.AddListener(() =>
                {
                    if (CanInvoke(button))
                        action();
                });
            return button;
        }

        private Button NativeButton(string name, Transform parent, Rect visual, string prefix, bool threeState, Action action)
        {
            Rect hit = visual;
            // Only short native labels get an expanded invisible touch target;
            // queue cells keep their original independent, nonoverlapping slots.
            if (hit.height < 44)
            {
                hit.y = Mathf.Clamp(hit.center.y - 22, 0, 556);
                hit.height = 44;
            }
            var root = MiniGameScreen.Rect(name, parent, hit.size, Position(hit));
            var hitImage = root.gameObject.AddComponent<Image>();
            hitImage.color = Color.clear;
            var image = MiniGameScreen.Rect("Native artwork", root, visual.size,
                new Vector2(visual.center.x - hit.center.x, hit.center.y - visual.center.y)).gameObject.AddComponent<Image>();
            image.sprite = Sprite(prefix + "0.tga");
            image.raycastTarget = false;
            var button = root.gameObject.AddComponent<MiniGameButton>();
            button.IsInputBlocked = () => _screen.IsInputBlocked;
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = threeState ? Selectable.Transition.SpriteSwap : Selectable.Transition.None;
            if (threeState)
                button.spriteState = ThreeStates(prefix, Sprite(prefix + "0.tga"));
            button.onClick.AddListener(() =>
            {
                if (CanInvoke(button))
                    action();
            });
            return button;
        }

        private SpriteState ThreeStates(string prefix, Sprite disabled) => new()
        {
            highlightedSprite = Sprite(prefix + "1.tga"),
            selectedSprite = Sprite(prefix + "1.tga"),
            pressedSprite = Sprite(prefix + "2.tga"),
            disabledSprite = disabled,
        };

        private bool CanInvoke(Button button) => !_disposed && _screen.CanAcceptInput &&
            _root != null && _root.gameObject.activeInHierarchy && button != null &&
            button.isActiveAndEnabled && button.IsInteractable();

        private string Localized(string simplified, string traditional) =>
            _screen.Resources.Codepage == 950 ? traditional : simplified;

        private RectTransform SelectionFrame()
        {
            var frame = MiniGameScreen.Rect("Selected antique", _comparison, ((RectTransform)ComparisonTargets[0].transform).sizeDelta, Vector2.zero);
            Vector2 half = frame.sizeDelta * .5f;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Line(new Vector2(half.x * sign, 0), new Vector2(2, frame.sizeDelta.y));
                Line(new Vector2(0, half.y * sign), new Vector2(frame.sizeDelta.x, 2));
                for (int corner = -1; corner <= 1; corner += 2)
                {
                    var tip = MiniGameScreen.Rect("Corner", frame, Vector2.one * 16, new Vector2(half.x * sign, half.y * corner));
                    MiniGamePanel.Add(tip, Style.Marker);
                }
            }
            return frame;

            void Line(Vector2 position, Vector2 size)
            {
                var line = MiniGameScreen.Rect("Gold edge", frame, size, position).gameObject.AddComponent<Image>();
                line.raycastTarget = false;
                line.color = Gold;
            }
        }

        private Button Auxiliary(string text, Rect rect, Action action, Transform parent = null, Style style = Style.SelectedGear)
        {
            Button button = _screen.Button(text, Position(rect), action, rect.width);
            button.transform.SetParent(parent ?? _root, false);
            Place((RectTransform)button.transform, rect);
            StyleButton(button, style);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                if (CanInvoke(button))
                    action();
            });
            return button;
        }

        private static void StyleButton(Button button, Style style)
        {
            var image = button.GetComponent<Image>();
            image.sprite = null;
            image.color = Color.clear;
            var face = MiniGamePanel.Add((RectTransform)button.transform, style);
            face.rectTransform.sizeDelta = new Vector2(-4, -4);
            button.targetGraphic = face;
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.color = Ivory;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.sizeDelta = new Vector2(-6, -2);
        }

        private void AddRotation(string text, Rect rect, Vector2 direction)
        {
            Button button = _screen.DirectionButton(text, Position(rect), direction, rect.width);
            button.transform.SetParent(_root, false);
            Place((RectTransform)button.transform, rect);
            StyleButton(button, Style.SelectedGear);
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = 24;
            _rotationButtons.Add(button);
        }

        private void LayoutControls()
        {
            float scale = _screen.Canvas.scaleFactor * _screen.Root.localScale.x;
            float width = _screen.IsManual || scale <= 0 ? 800 : Mathf.Max(800, Screen.safeArea.width / scale);
            if (Mathf.Approximately(_layoutWidth, width))
                return;
            _layoutWidth = width;
            // Only the controls extend past the original 4:3 board. The model camera and UVs stay fixed.
            _root.sizeDelta = new Vector2(width, 600);
            _leftEdge.anchoredPosition = new Vector2(7 - width / 2, 0);
            _rightEdge.anchoredPosition = new Vector2(width / 2 - 7, 0);
            float buttonWidth = Mathf.Min(116, 68 + (width - 800) / 2);
            float x = Mathf.Lerp(316, width / 2 - 16, .58f);
            foreach (Button button in _rotationButtons)
                Move(button);
            Move(_zoomIn);
            Move(_zoomOut);
            Move(_back);
            Move(_help);

            void Move(Button button)
            {
                var rect = (RectTransform)button.transform;
                rect.sizeDelta = new Vector2(buttonWidth, 52);
                rect.anchoredPosition = new Vector2(Mathf.Sign(rect.anchoredPosition.x) * x, rect.anchoredPosition.y);
            }
        }

        private static RectTransform Modal(string name, Transform parent)
        {
            RectTransform root = MiniGameScreen.Rect(name, parent, Vector2.zero, Vector2.zero);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .15f);
            return root;
        }

        private RectTransform Note(Transform parent, Rect rect)
        {
            RectTransform note = MiniGameScreen.Rect("Native note", parent, rect.size, Position(rect));
            MiniGamePanel.Add(note, Style.Dialog);
            return note;
        }

        private void Back()
        {
            if (_state.Mode == AppraisalMode.Study && _state.StudyZoomed)
                _actions.StudyOverview?.Invoke();
            else if (_state.Mode is AppraisalMode.Magnified or AppraisalMode.MagnifierArmed)
                _actions.Recover?.Invoke();
            else
                _actions.Cancel?.Invoke();
        }

        internal void Refresh(bool overflow = false, bool confirmExit = false, bool exitSelected = false)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            LayoutControls();
            AppraisalMode mode = _state.Mode;
            bool study = mode == AppraisalMode.Study;
            bool studyingZoom = study && _state.StudyZoomed;
            bool comparing = mode is AppraisalMode.Comparing or AppraisalMode.MagnifierArmed;
            bool magnified = mode == AppraisalMode.Magnified;
            bool acknowledged = mode is AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement;
            bool result = mode == AppraisalMode.Result;
            int item = study ? _state.StudyItem : _state.CurrentItem;
            if (_lastMode != mode || _lastStudyZoomed != studyingZoom || _lastItem != item)
            {
                _dragSurface.CancelCapture();
                _showHelp = false;
                _lastMode = mode;
                _lastStudyZoomed = studyingZoom;
                _lastItem = item;
            }
            if (confirmExit)
                _showHelp = false;
            _hasCompared |= comparing || magnified || acknowledged;
            _studyBackground.gameObject.SetActive(study && !studyingZoom);
            _comparisonBackground.gameObject.SetActive(comparing || magnified || acknowledged || result && _hasCompared);
            _timer.gameObject.SetActive(_hasCompared && !study);
            _zoomSeal.gameObject.SetActive(studyingZoom);
            _zoomBackground.gameObject.SetActive(studyingZoom || magnified);
            ModelsImage.enabled = ModelsImage.texture != null;
            ModelsImage.gameObject.SetActive(!result && !confirmExit);
            _study.gameObject.SetActive(study && !studyingZoom && !confirmExit);
            _comparison.gameObject.SetActive((comparing || acknowledged) && !confirmExit);
            _zoom.gameObject.SetActive(studyingZoom || magnified);
            _acknowledgement.gameObject.SetActive(acknowledged);
            _ackTarget.interactable = acknowledged && _actions.CanAcknowledge?.Invoke() == true;
            _ackText.text = mode == AppraisalMode.CorrectAcknowledgement
                ? Localized("鉴定成功", "鑑定成功") : Localized("鉴定失败", "鑑定失敗");
            _result.gameObject.SetActive(result);
            _start.gameObject.SetActive(studyingZoom);
            _confirm.gameObject.SetActive(mode == AppraisalMode.Comparing && _state.SelectedSide >= 0);
            _comparisonName.text = _names[_state.CurrentItem];
            _zoomName.text = _names[study ? _state.StudyItem : _state.CurrentItem];
            _zoomFrame.sprite = Sprite((study ? Exhibit : Doing) + "ExhibitZoom.tga");
            Place(_zoomFrame.rectTransform, study ? new Rect(86, 136, 628, 469) : new Rect(90, 136, 626, 467));
            for (int index = 0; index < _queues.Length; index++)
            {
                bool complete = _state.IsCompleted(index);
                ((Image)_queues[index].targetGraphic).sprite = Sprite(Doing +
                    (complete ? "unQueue.tga" : index == _state.CurrentItem ? "queue1.tga" : "queue0.tga"));
                _queues[index].interactable = mode == AppraisalMode.Comparing && !complete && index != _state.CurrentItem && _state.SelectedSide < 0;
            }
            for (int side = 0; side < _answers.Length; side++)
            {
                _answerFaces[side].SetGearSelected(_state.SelectedSide == side);
                // While carrying a lens the answer buttons clear the choice. Only the models spend it.
                _answers[side].interactable = comparing;
                ComparisonTargets[side].interactable = comparing;
            }
            _selection.gameObject.SetActive(_state.SelectedSide >= 0 && mode == AppraisalMode.Comparing);
            if (_state.SelectedSide >= 0)
                _selection.anchoredPosition = ((RectTransform)ComparisonTargets[_state.SelectedSide].transform).anchoredPosition;
            for (int slot = 0; slot < _magnifiers.Length; slot++)
            {
                bool used = (_state.UsedMagnifierMask & (1 << slot)) != 0;
                var image = (Image)_magnifiers[slot].targetGraphic;
                image.sprite = Sprite(Doing + (_state.ArmedMagnifier == slot ? "Magnifier1.tga" : "Magnifier0.tga"));
                _magnifiers[slot].spriteState = ThreeStates(Doing + "Magnifier",
                    Sprite(Doing + (used ? "unMagnifier.tga" : "Magnifier0.tga")));
                _magnifiers[slot].interactable = mode == AppraisalMode.Comparing && !used;
                // SpriteSwap's disabled override is explicit rather than tinting a live lens.
                if (used)
                    image.overrideSprite = Sprite(Doing + "unMagnifier.tga");
                else if (mode == AppraisalMode.MagnifierArmed)
                    image.overrideSprite = image.sprite;
            }
            _armedMagnifier.gameObject.SetActive(mode == AppraisalMode.MagnifierArmed && !Application.isMobilePlatform);
            UpdateArmedCursor();
            int seconds = _state.RemainingSeconds;
            _digits[0].sprite = Sprite(Numbers + seconds / 10 + ".tga");
            _digits[1].sprite = Sprite(Numbers + seconds % 10 + ".tga");
            bool canRotate = studyingZoom || magnified;
            foreach (Button button in _rotationButtons)
                button.gameObject.SetActive(canRotate);
            _zoomIn.gameObject.SetActive(canRotate);
            _zoomOut.gameObject.SetActive(canRotate);
            _back.gameObject.SetActive(!acknowledged && !result && !confirmExit);
            _help.gameObject.SetActive(!acknowledged && !result && !confirmExit);
            _backText.text = mode == AppraisalMode.Comparing
                ? _layoutWidth < 880 ? Localized("结束\n鉴定", "結束\n鑑定") : Localized("结束鉴定", "結束鑑定")
                : "返回";
            _backText.fontSize = _layoutWidth < 880 && mode == AppraisalMode.Comparing ? 16 : 18;
            _helpText.text = _showHelp ? "收起" : Localized("说明", "說明");
            _exitConfirmation.gameObject.SetActive(confirmExit);
            _screen.Status.gameObject.SetActive(!confirmExit);
            if (confirmExit)
            {
                _continueFace.SetGearSelected(!exitSelected);
                _exitFace.SetGearSelected(exitSelected);
                _continueText.text = study ? Localized("继续观摩", "繼續觀摩") : Localized("继续鉴定", "繼續鑑定");
                _exitText.text = study ? Localized("退出鉴定", "退出鑑定") : Localized("结束鉴定", "結束鑑定");
                _exitMessage.text = study
                    ? Localized("<size=23>退出鉴定？</size>\n\n退出后将继续剧情。", "<size=23>退出鑑定？</size>\n\n退出後將繼續劇情。")
                    : Localized("<size=23>结束鉴定？</size>\n\n将按当前成绩结算，无法继续本局。",
                        "<size=23>結束鑑定？</size>\n\n將按目前成績結算，無法繼續本局。");
            }
            else
            {
                SetStatus(study, studyingZoom, acknowledged, result, overflow);
            }
            _screen.Status.transform.SetAsLastSibling();
            ApplyTimerGeometry();
        }

        private void SetStatus(bool study, bool studyingZoom, bool acknowledged, bool result, bool overflow)
        {
            TextMeshProUGUI status = _screen.Status;
            status.alignment = TextAlignmentOptions.Center;
            status.textWrappingMode = TextWrappingModes.Normal;
            if (result)
            {
                if (_resultOverflow != overflow)
                {
                    _resultOverflow = overflow;
                    ShowResult(status, overflow);
                }
                return;
            }
            status.fontSize = _showHelp ? 16 : studyingZoom || acknowledged ? 17 : 18;
            status.color = Ink;
            Place(status.rectTransform, new Rect(204, 42, 392, 84));
            if (acknowledged)
            {
                status.text = _state.Mode == AppraisalMode.FailedAcknowledgement
                    ? _failureHints[_state.CurrentItem]
                    : Localized("按确认或点击任意处继续。", "按確認或點擊任意處繼續。");
            }
            else if (_showHelp)
            {
                status.text = Application.isMobilePlatform
                    ? Localized("轻触古董选出真品，再按确定。\n先点放大镜，再点古董，可拖动旋转。\n点上方小瓶换件，选错一次即结束。",
                        "輕觸古董選出真品，再按確定。\n先點放大鏡，再點古董，可拖動旋轉。\n點上方小瓶換件，選錯一次即結束。")
                    : Localized("Tab / 手柄 X 换件，方向键选边或旋转。\nF / 手柄 Y 取镜，点击古董放大。\n也可按住左或右肩键再确认，放大对应一侧。",
                        "Tab / 手柄 X 換件，方向鍵選邊或旋轉。\nF / 手柄 Y 取鏡，點擊古董放大。\n也可按住左或右肩鍵再確認，放大對應一側。");
            }
            else if (study)
            {
                status.text = studyingZoom
                    ? _studyDescriptions[_state.StudyItem]
                    : Localized("点选古董，先观摩五件真品。\n开始鉴定后限时六十秒，选错即结束。",
                        "點選古董，先觀摩五件真品。\n開始鑑定後限時六十秒，選錯即結束。");
            }
            else if (_state.Mode == AppraisalMode.Magnified)
            {
                status.text = Localized("拖动古董可旋转查看。\n点击返回，继续鉴定。", "拖動古董可旋轉查看。\n點擊返回，繼續鑑定。");
            }
            else if (_state.Mode == AppraisalMode.MagnifierArmed)
            {
                status.text = Localized("点选一件古董放大查看。\n点击返回可收起放大镜。", "點選一件古董放大查看。\n點擊返回可收起放大鏡。");
            }
            else
            {
                status.text = _state.SelectedSide < 0
                    ? Localized("点选你认为的真品，再按确定。\n也可先用放大镜查看细节。", "點選你認為的真品，再按確定。\n也可先用放大鏡查看細節。")
                    : Localized("再次点选可取消，按确定提交鉴定。", "再次點選可取消，按確定提交鑑定。");
            }
        }

        private void ShowResult(TextMeshProUGUI status, bool overflow)
        {
            var rewards = new StringBuilder();
            int successes = 0;
            for (int index = 0; index < 5; index++)
            {
                if ((_state.SuccessfulMask & (1 << index)) == 0)
                    continue;
                successes++;
                if (_rewardsAllowed)
                    rewards.Append('\n').Append(_rewardNames[index]);
            }
            float height = 250 + (_rewardsAllowed ? 40 + Mathf.Max(1, successes) * 24 : 0) + (overflow ? 48 : 0);
            float top = 300 - height / 2;
            Place(_resultNote, new Rect(184, top, 432, height));
            Place(status.rectTransform, new Rect(200, top + 18, 400, height - 94));
            status.fontSize = 18;
            status.color = Ivory;
            var text = new StringBuilder("<size=24><color=#FFDC8F>");
            text.Append(Localized("鉴定结果", "鑑定結果")).Append("</color></size>\n\n")
                .Append(Localized("鉴定成功：", "鑑定成功：")).Append(successes).Append(" / 5\n")
                .Append(Localized("剩余时间：", "剩餘時間：")).Append(_state.RemainingSeconds)
                .Append(Localized(" 秒　剩余放大镜：", " 秒　剩餘放大鏡：")).Append(_state.MagnifiersRemaining)
                .Append("\n<size=22><color=#FFDC8F>").Append(Localized("总分数：", "總分數：")).Append(_state.Score).Append("</color></size>");
            if (_rewardsAllowed)
            {
                text.Append("\n\n<color=#A0E6D3>").Append(Localized("获得物品", "獲得物品")).Append("</color>")
                    .Append(successes == 0 ? Localized("\n无", "\n無") : rewards.ToString());
            }
            if (overflow)
                text.Append(Localized("\n\n<color=#FFC79A>物品数量已达上限，奖励尚未领取。</color>",
                    "\n\n<color=#FFC79A>物品數量已達上限，獎勵尚未領取。</color>"));
            status.text = text.ToString();
            _claimText.text = overflow ? Localized("重试领取", "重試領取") : Localized("确定", "確定");
            float y = top + height - 70;
            Place((RectTransform)_claim.transform, new Rect(overflow ? 420 : 320, y, 160, 52));
            _abandon.gameObject.SetActive(overflow);
            Place((RectTransform)_abandon.transform, new Rect(214, y, 188, 52));
        }

        internal void Animate(float delta)
        {
            if (_disposed || !_screen.IsOpen || !float.IsFinite(delta) || delta < 0)
                return;
            if (!_timer.gameObject.activeInHierarchy)
                return;
            // UIProgressBar interpolates geometry, not the appraisal clock. Its
            // warning alpha uses speed10 * delta *36, with native endpoints6/255.
            if (_targetProgress != _state.ProgressValue)
            {
                float previousTarget = 772 * Mathf.Clamp01(_targetProgress / 620f);
                if (_displayedBarWidth == previousTarget)
                    _barSpeed = 1;
                _targetProgress = _state.ProgressValue;
                if (_targetProgress <= 300)
                {
                    _barFlashing = true;
                    _stopBarFlash = false;
                }
                else
                    _stopBarFlash = true;
            }
            float targetWidth = 772 * Mathf.Clamp01(_targetProgress / 620f);
            _displayedBarWidth = Mathf.MoveTowards(_displayedBarWidth, targetWidth, _barSpeed * 36 * delta);
            if (_barFlashing)
            {
                _barAlpha += (_barAlphaIncreasing ? 1 : -1) * 10 * 36 * delta;
                if (_barAlpha <= 6)
                {
                    _barAlpha = 6;
                    _barAlphaIncreasing = true;
                }
                else if (_barAlpha >= 255)
                {
                    _barAlpha = 255;
                    _barAlphaIncreasing = false;
                    if (_stopBarFlash)
                    {
                        _barFlashing = false;
                        _stopBarFlash = false;
                    }
                }
            }
            UpdateArmedCursor();
            ApplyTimerGeometry();
        }

        private void UpdateArmedCursor()
        {
            if (_armedMagnifier.gameObject.activeInHierarchy && _screen.Input.PointerPosition is { } pointer &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, pointer,
                    _screen.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _screen.Canvas.worldCamera, out Vector2 local))
                _armedMagnifier.rectTransform.anchoredPosition = local;
        }

        private void ApplyTimerGeometry()
        {
            _timeForeground.fillAmount = _displayedBarWidth / 772f;
            _timeForeground.color = new Color(1, 1, 1, _barAlpha / 255);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_dragSurface != null)
            {
                _screen.HeldInputCleared -= _dragSurface.CancelCapture;
                _dragSurface.CancelCapture();
            }
            if (_root != null)
            {
                _root.gameObject.SetActive(false);
                MiniGameScreen.DestroyOwned(_root.gameObject);
            }
            _layout?.Dispose();
        }
    }

    // Pointer deltas are in the fixed logical viewport, independent of safe-area
    // scale. The view explicitly cancels capture when a mode/item retires.
    internal sealed class AppraisalDragSurface : MonoBehaviour, IPointerDownHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerUpHandler
    {
        internal RectTransform Root;
        internal Func<bool> CanDrag;
        internal Func<bool> CanAcknowledge;
        internal Action<Vector2> Drag;
        private bool _captured;
        private int _pointer;
        private Vector2 _previous;

        public void OnPointerDown(PointerEventData data) => Capture(data);

        public void OnBeginDrag(PointerEventData data)
        {
            // A late BeginDrag from a retired mode cannot establish fresh ownership.
            if (_captured && _pointer == data.pointerId)
                Capture(data);
        }

        private void Capture(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || CanDrag?.Invoke() != true ||
                _captured && _pointer != data.pointerId || Root == null)
                return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, data.position,
                    data.pressEventCamera, out _previous))
                return;
            _captured = true;
            _pointer = data.pointerId;
        }

        public void OnDrag(PointerEventData data)
        {
            if (!_captured || data.pointerId != _pointer)
                return;
            if (CanDrag?.Invoke() != true || Root == null)
            {
                CancelCapture();
                return;
            }
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, data.position,
                    data.pressEventCamera, out Vector2 current))
                return;
            Vector2 delta = current - _previous;
            _previous = current;
            if (delta != Vector2.zero)
                Drag?.Invoke(new Vector2(delta.x, -delta.y));
        }

        public void OnEndDrag(PointerEventData data)
        {
            if (_captured && data.pointerId == _pointer)
                CancelCapture();
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (_captured && data.pointerId == _pointer)
                CancelCapture();
        }

        internal void CancelCapture() => _captured = false;

        private void OnDisable() => CancelCapture();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                CancelCapture();
        }
    }
}
#endif
