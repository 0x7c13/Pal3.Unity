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
    using UI.NativeMenus;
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
        private const string Yes = @"ui\GameMainUI\MUIDialog\Normal\Yes";
        private static readonly Color NativeText = new Color32(31, 251, 255, 255);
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
        private readonly Button _continueStudy;
        private readonly Button _exitStudy;
        private readonly TextMeshProUGUI _continueStudyText;
        private readonly TextMeshProUGUI _exitStudyText;
        private readonly AppraisalDragSurface _dragSurface;
        private AppraisalMode _lastMode;
        private bool _lastStudyZoomed;
        private int _lastItem = -1;
        private bool _disposed;
        private bool _showHelp;
        private bool _hasCompared;
        private float _displayedBarWidth;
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
                Vector2 size = _root.rect.size;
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
                        new Rect(side == 0 ? 110 : 414, 218, 278, 322), () =>
                        {
                            if (_state.Mode == AppraisalMode.MagnifierArmed)
                                _actions.Magnify?.Invoke(selectedSide);
                        });
                    _answers[side] = NativeButton("Answer " + side, _comparison,
                        new Rect(side == 0 ? 213 : 507, 548, 94, 20), Doing + "Result", false,
                        () => _actions.SelectSide?.Invoke(selectedSide));
                }
                for (int index = 0; index < _magnifiers.Length; index++)
                {
                    int slot = index;
                    _magnifiers[index] = NativeButton("Magnifier " + index, _comparison,
                        new Rect(552 + index * 47, 146, 45, 64), Doing + "Magnifier", true,
                        () => _actions.ArmMagnifier?.Invoke(slot));
                }
                _confirm = NativeButton("Confirm appraisal", _comparison,
                    new Rect(358, 573, 90, 25), Yes, true, () => _actions.Confirm?.Invoke());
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
                    new Rect(338, 556, 116, 26), Exhibit + "Do", true, () => _actions.Start?.Invoke());

                Art("Left edge", _root, new Rect(0, 0, 14, 600), @"UI\GameMainUI\Communal\smt_Line.tga");
                Art("Right edge", _root, new Rect(786, 0, 14, 600), @"UI\GameMainUI\Communal\smt_Line.tga");
                _back = Auxiliary("返回", new Rect(18, 506, 62, 48), Back);
                _help = Auxiliary("说明", new Rect(722, 506, 62, 48), () =>
                {
                    _showHelp = !_showHelp;
                    Refresh();
                });
                AddRotation("↶", new Rect(18, 234, 62, 48), Vector2.left);
                AddRotation("↷", new Rect(722, 234, 62, 48), Vector2.right);
                AddRotation("↑", new Rect(18, 290, 62, 48), Vector2.up);
                AddRotation("↓", new Rect(722, 290, 62, 48), Vector2.down);
                _zoomIn = Auxiliary("放大", new Rect(18, 346, 62, 48), () => _actions.AdjustZoom?.Invoke(1));
                _zoomOut = Auxiliary("缩小", new Rect(722, 346, 62, 48), () => _actions.AdjustZoom?.Invoke(-1));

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
                Note(_acknowledgement, new Rect(300, 200, 200, 100));
                _ackText = Text("", _acknowledgement, new Rect(306, 206, 188, 88));
                _ackText.name = "Acknowledgement message";
                _result = Modal("Appraisal result", _root);
                _resultNote = Note(_result, new Rect(278, 150, 256, 300));
                _claim = NativeButton("Claim appraisal result", _result,
                    new Rect(357, 408, 90, 25), Yes, true, () => _actions.Claim?.Invoke());
                _abandon = Auxiliary("放弃奖励并继续", new Rect(290, 458, 232, 48),
                    () => _actions.AbandonRewards?.Invoke(), _result);
                _exitConfirmation = Modal("Confirm appraisal exit", _root);
                Note(_exitConfirmation, new Rect(180, 180, 440, 220));
                Text("退出鉴定后将继续剧情。\n确定退出吗？", _exitConfirmation,
                    new Rect(210, 202, 380, 100));
                _continueStudy = Auxiliary("继续观摩", new Rect(220, 328, 160, 48),
                    () => _actions.ExitDecision?.Invoke(false), _exitConfirmation);
                _exitStudy = Auxiliary("退出鉴定", new Rect(420, 328, 160, 48),
                    () => _actions.ExitDecision?.Invoke(true), _exitConfirmation);
                _continueStudyText = _continueStudy.GetComponentInChildren<TextMeshProUGUI>(true);
                _exitStudyText = _exitStudy.GetComponentInChildren<TextMeshProUGUI>(true);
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
                Doing + "Result0.tga", Doing + "Result1.tga", Doing + "unMagnifier.tga",
                @"UI\GameMainUI\Communal\smt_Line.tga",
            })
                Sprite(path);
            for (int state = 0; state < 3; state++)
            {
                Sprite(Exhibit + "Do" + state + ".tga");
                Sprite(Doing + "Magnifier" + state + ".tga");
                Sprite(Yes + state + ".tga");
            }
            for (int digit = 0; digit < 10; digit++)
                Sprite(Numbers + digit + ".tga");
            for (int piece = 0; piece < 8; piece++)
                Sprite(@"UI\Flex\Note" + piece + ".tga");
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
            label.color = NativeText;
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

        private Button Auxiliary(string text, Rect rect, Action action, Transform parent = null)
        {
            Button button = _screen.Button(text, Position(rect), () => { }, rect.width);
            button.transform.SetParent(parent ?? _root, false);
            Place((RectTransform)button.transform, rect);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                if (CanInvoke(button))
                    action();
            });
            return button;
        }

        private void AddRotation(string text, Rect rect, Vector2 direction)
        {
            Button button = _screen.DirectionButton(text, Position(rect), direction, rect.width);
            button.transform.SetParent(_root, false);
            Place((RectTransform)button.transform, rect);
            _rotationButtons.Add(button);
        }

        private static RectTransform Modal(string name, Transform parent)
        {
            RectTransform root = Panel(name, parent);
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .15f);
            return root;
        }

        private RectTransform Note(Transform parent, Rect rect)
        {
            RectTransform note = MiniGameScreen.Rect("Native note", parent, rect.size, Position(rect));
            NativeMenuSkin.Frame(note, _screen.Art);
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
            _hasCompared |= comparing || magnified || acknowledged;
            _studyBackground.gameObject.SetActive(study && !studyingZoom);
            _comparisonBackground.gameObject.SetActive(comparing || magnified || acknowledged || result && _hasCompared);
            _timer.gameObject.SetActive(_hasCompared && !study);
            _zoomSeal.gameObject.SetActive(studyingZoom);
            _zoomBackground.gameObject.SetActive(studyingZoom || magnified);
            ModelsImage.enabled = ModelsImage.texture != null;
            ModelsImage.gameObject.SetActive(!result && !confirmExit);
            _study.gameObject.SetActive(study && !studyingZoom && !confirmExit);
            _comparison.gameObject.SetActive(comparing || acknowledged);
            _zoom.gameObject.SetActive(studyingZoom || magnified);
            _acknowledgement.gameObject.SetActive(acknowledged);
            _ackTarget.interactable = acknowledged && _actions.CanAcknowledge?.Invoke() == true;
            _ackText.text = mode == AppraisalMode.CorrectAcknowledgement ? "鉴定成功" : "鉴定失败";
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
                _queues[index].interactable = mode == AppraisalMode.Comparing && !complete;
            }
            for (int side = 0; side < _answers.Length; side++)
            {
                ((Image)_answers[side].targetGraphic).sprite = Sprite(Doing + "Result" + (_state.SelectedSide == side ? 1 : 0) + ".tga");
                _answers[side].interactable = comparing;
                ComparisonTargets[side].interactable = mode == AppraisalMode.MagnifierArmed;
            }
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
            _armedMagnifier.gameObject.SetActive(mode == AppraisalMode.MagnifierArmed);
            UpdateArmedCursor();
            _digits[0].sprite = Sprite(Numbers + Math.Max(0, _state.Second) / 10 + ".tga");
            _digits[1].sprite = Sprite(Numbers + Math.Max(0, _state.Second) % 10 + ".tga");
            bool canRotate = studyingZoom || magnified;
            foreach (Button button in _rotationButtons)
                button.gameObject.SetActive(canRotate);
            _zoomIn.gameObject.SetActive(canRotate);
            _zoomOut.gameObject.SetActive(canRotate);
            _back.gameObject.SetActive(!acknowledged && !result && !confirmExit);
            _help.gameObject.SetActive(!acknowledged && !result && !confirmExit);
            SetStatus(study, studyingZoom, acknowledged, result, overflow);
            _exitConfirmation.gameObject.SetActive(confirmExit);
            _continueStudyText.color = _exitStudyText.color = NativeMenuView.DarkTextColor;
            _continueStudyText.fontStyle = exitSelected ? FontStyles.Normal : FontStyles.Bold;
            _exitStudyText.fontStyle = exitSelected ? FontStyles.Bold : FontStyles.Normal;
            if (confirmExit)
                _screen.Status.gameObject.SetActive(false);
            _screen.Status.transform.SetAsLastSibling();
            ApplyTimerGeometry();
        }

        private void SetStatus(bool study, bool studyingZoom, bool acknowledged, bool result, bool overflow)
        {
            TextMeshProUGUI status = _screen.Status;
            status.gameObject.SetActive(true);
            status.fontSize = 16;
            status.color = NativeText;
            status.alignment = TextAlignmentOptions.TopLeft;
            status.margin = new Vector4(2, 2, 2, 2);
            status.textWrappingMode = TextWrappingModes.Normal;
            status.overflowMode = TextOverflowModes.Overflow;
            if (result)
            {
                int successes = 0;
                for (int index = 0; index < 5; index++)
                    if ((_state.SuccessfulMask & (1 << index)) != 0)
                        successes++;
                float top = _rewardsAllowed ? 150 : 200;
                float height = 200 + (_rewardsAllowed ? successes * 20 : 0) + (overflow ? 64 : 0);
                Place(_resultNote, new Rect(278, top, 256, height));
                var text = new StringBuilder();
                text.Append("剩余时间：").Append(_state.Second).Append("\n剩余放大镜：").Append(_state.MagnifiersRemaining)
                    .Append("\n鉴定成功：").Append(successes).Append("\n总分数：").Append(_state.Score);
                if (_rewardsAllowed)
                {
                    text.Append("\n获得物品：");
                    if (successes == 0)
                        text.Append("无");
                    for (int index = 0; index < 5; index++)
                        if ((_state.SuccessfulMask & (1 << index)) != 0)
                            text.Append('\n').Append(_rewardNames[index]);
                }
                if (overflow)
                    text.Append("\n物品持有数量已达上限。可放弃奖励继续。");
                status.text = text.ToString();
                Place(status.rectTransform, new Rect(294, top + 16, 224, height - 66));
                Place((RectTransform)_claim.transform, new Rect(340, top + height - 50, 124, 44));
                _abandon.gameObject.SetActive(overflow);
                Place((RectTransform)_abandon.transform, new Rect(290, top + height + 8, 232, 48));
                return;
            }
            if (acknowledged)
            {
                status.text = _state.Mode == AppraisalMode.FailedAcknowledgement
                    ? _failureHints[_state.CurrentItem]
                    : "按确认或点击任意处继续。";
                Place(status.rectTransform, new Rect(192, 38, 428, 158));
                return;
            }
            Place(status.rectTransform, study && !studyingZoom ? new Rect(187, 40, 428, 158) : new Rect(192, 38, 428, 158));
            status.text = _showHelp
                ? "观摩：点击古董，确认开始。Tab / 手柄 X 换件。\n1 / 2、肩键或方向键选边，再确认。F / 手柄 Y 取放大镜。\n取镜后点击古董；或按住肩键再确认选择左右放大，默认左侧。\n放大时拖拽或方向键 / 手柄旋转，确认或返回恢复。"
                : study
                    ? studyingZoom ? _names[_state.StudyItem] + "\n" + _studyDescriptions[_state.StudyItem] : "先观摩五件真品。点击古董查看，开始鉴定后选出真品。"
                    : _state.Mode == AppraisalMode.Magnified ? "仔细观察放大的古董，返回后继续鉴定。"
                    : _state.Mode == AppraisalMode.MagnifierArmed ? "请选择要用放大镜观察的古董。返回可收起放大镜。"
                    : _state.SelectedSide < 0 ? "选出真品，再按确定。放大镜可以帮助观察。" : "再次点击答案可取消选择；按确定提交鉴定。";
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
            if (_state.Mode == AppraisalMode.MagnifierArmed && _screen.Input.PointerPosition is { } pointer &&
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
