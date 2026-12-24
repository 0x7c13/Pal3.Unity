// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using Core.Primitives;
    using Engine.Extensions;
    using UnityEngine;
    using UnityEngine.UI;

    // All five installed GH04 actions have no tag_headpos and use the native
    // current-model raw-box fallback. This owner serves the CG Boss only.
    internal sealed class GhostHuntBossEmoteOwner : IDisposable
    {
        private const int SlotCount = 6;
        private const int FrameWidth = 70;
        private const int FrameHeight = 42;
        private readonly MiniGameScreen _screen;
        private readonly MiniGameModelStage _stage;
        private readonly RectTransform _layer;
        private readonly Slot[] _slots = new Slot[SlotCount];
        private MiniGameModelStage.Character _boss;
        private Func<GameBoxVector3> _renderPosition;
        private Func<bool> _actorEnabled;
        private GameBoxVector3 _cachedHead;
        private int _headRequest;
        private bool _disposed;

        internal bool IsShowing
        {
            get
            {
                foreach (Slot slot in _slots)
                {
                    if (slot.Visible && slot.Image.enabled)
                        return true;
                }
                return false;
            }
        }

        internal GhostHuntBossEmoteOwner(MiniGameScreen screen, MiniGameModelStage stage)
        {
            _screen = screen;
            _stage = stage;
            try
            {
                // The current game view occupies Board rather than the whole
                // client. Clip only emotes to its viewport, preserving partial
                // edge quads without covering the surrounding HUD controls.
                _layer = MiniGameScreen.Rect("Boss emotes", screen.Board, Vector2.zero, Vector2.zero);
                _layer.anchorMin = Vector2.zero;
                _layer.anchorMax = Vector2.one;
                _layer.gameObject.AddComponent<RectMask2D>();
                // Picture registers exactly one ITexture2D with screen ownership.
                RawImage first = screen.Picture(@"ui\EMOTE\EM_11.tga", _layer,
                    new Vector2(FrameWidth, FrameHeight), Vector2.zero);
                if (first.texture == null || first.texture.width < FrameWidth * 6 ||
                    first.texture.height < FrameHeight)
                {
                    throw new InvalidOperationException("The native EM_11 strip is incomplete.");
                }
                _slots[0] = new Slot(first);
                for (int index = 1; index < SlotCount; index++)
                {
                    RectTransform rect = MiniGameScreen.Rect("Boss emote11 " + index,
                        _layer, new Vector2(FrameWidth, FrameHeight), Vector2.zero);
                    RawImage image = rect.gameObject.AddComponent<RawImage>();
                    image.raycastTarget = false;
                    image.texture = first.texture;
                    _slots[index] = new Slot(image);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Mirrors reinitializing the stable native Boss allocation. Do not hide
        // or reset the six global UI animation slots when resetting scene actors.
        internal void BindBoss(MiniGameModelStage.Character boss,
            Func<GameBoxVector3> renderPosition, Func<bool> actorEnabled)
        {
            ThrowIfDisposed();
            _boss = boss ?? throw new ArgumentNullException(nameof(boss));
            _renderPosition = renderPosition ?? throw new ArgumentNullException(nameof(renderPosition));
            _actorEnabled = actorEnabled ?? throw new ArgumentNullException(nameof(actorEnabled));
            _headRequest = 0;
        }

        internal void UnbindBoss()
        {
            _boss = null;
            _renderPosition = null;
            _actorEnabled = null;
            _headRequest = 0;
        }

        // Round applies each producer's Boss identity and post-damage HP guard.
        // This presentation owner changes no damage, recovery or control lock.
        internal void ShowBossDizzy()
        {
            ThrowIfDisposed();
            if (_boss == null || _boss.Root == null)
            {
                throw new InvalidOperationException("The native Boss actor is not bound.");
            }
            Slot slot = _slots[0];
            foreach (Slot candidate in _slots)
            {
                if (!candidate.Visible)
                {
                    slot = candidate;
                    break;
                }
            }
            slot.Visible = true;
            slot.Clock.Reset();
            PublishFrame(slot);
            // Native Active computes once with the previous actor request/cache,
            // then sets actor+610=1 after activating its animation.
            PublishPosition(slot);
            _screen.Context.PlaySound?.Invoke("we05");
            _headRequest = 1;
        }

        // One original UI callback, before current scene/body updates. It must
        // continue through editing, fixed control and results while screen lives.
        internal void AdvanceUi(float delta)
        {
            if (_disposed)
            {
                return;
            }
            // UIWnd appends allocations0..5 but updates its children backwards.
            // Completion clears a shared actor flag, so this order is visible
            // on the very same callback; it is not a commutative slot walk.
            for (int index = _slots.Length - 1; index >= 0; index--)
            {
                Slot slot = _slots[index];
                if (!slot.Visible)
                {
                    continue;
                }
                PublishPosition(slot);
                // Parent UIEmote polls completion BEFORE advancing its child.
                if (slot.Clock.LoopsPassed >= 3)
                {
                    slot.Visible = false;
                    slot.Image.enabled = false;
                    // Shared native actor flag, deliberately not a refcount.
                    _headRequest = 0;
                    continue;
                }
                slot.Clock.Advance(delta);
                PublishFrame(slot);
            }
        }

        // Call only after Stage.Render has submitted the actual body. Rendering
        // again without a UI callback does not advance frames or loop counters.
        internal void CaptureAfterActorRender()
        {
            if (_disposed || _headRequest == 0 || _boss == null || _boss.Root == null ||
                _actorEnabled == null || !_actorEnabled())
            {
                return;
            }
            foreach (var tag in _boss.Model.TagNodes)
            {
                if (string.Equals(tag.Name, "tag_headpos", StringComparison.OrdinalIgnoreCase))
                {
                    // Actual GH04 c01/c02/c03/z06/z17 contain no such tag. The
                    // generic current-tag interpolation requires a narrow API;
                    // silently substituting Renderer.bounds would be incorrect.
                    throw new NotSupportedException("Native animated head tags need a sampled-tag adapter.");
                }
            }
            GameBoxVector3 render = _renderPosition();
            float height = GhostHuntGeometry.ReadActor(_boss.Model).NativeSize.y;
            _cachedHead = new GameBoxVector3(render.X, render.Y + height, render.Z);
            _headRequest = 2;
        }

        private void PublishPosition(Slot slot)
        {
            // Native uses an offscreen rect until role+610>=2. Disable only the
            // image drawing here, leaving slot.Visible and its clock running.
            if (_headRequest < 2)
            {
                slot.Image.enabled = false;
                return;
            }
            GameBoxVector3 point = _cachedHead;
            point.Y += 1f; // Additional UI-emote offset, not actor's Render+2.
            // Reject depth before converting to integer UI coordinates. XY may
            // exceed the view: the emote layer clips a partially visible quad.
            if (!_stage.ProjectInsideDepth(point.ToUnityPosition(), out Vector2 projected))
            {
                slot.Image.enabled = false;
                return;
            }
            Vector2 size = _screen.Board.sizeDelta;
            int x = (int)((projected.x + .5f) * size.x);
            int y = (int)((.5f - projected.y) * size.y);
            slot.Image.rectTransform.anchoredPosition = new Vector2(
                x - size.x * .5f, size.y * .5f - y + FrameHeight * .5f);
            slot.Image.enabled = true;
        }

        private static void PublishFrame(Slot slot)
        {
            // Current TGA loader uploads raw rows without a vertical transform;
            // native strip uses its first 42 rows, not a full-height or /6 slice.
            Texture texture = slot.Image.texture;
            slot.Image.uvRect = new Rect(slot.Clock.Frame * FrameWidth / (float)texture.width,
                0f, FrameWidth / (float)texture.width, FrameHeight / (float)texture.height);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(GhostHuntBossEmoteOwner));
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            UnbindBoss();
            foreach (Slot slot in _slots)
            {
                if (slot != null)
                {
                    slot.Visible = false;
                }
            }
            if (_layer != null)
                MiniGameScreen.DestroyOwned(_layer.gameObject);
            // Texture is released by MiniGameScreen, exactly once.
        }

        private sealed class Slot
        {
            internal readonly RawImage Image;
            internal readonly GhostHuntEmoteClock Clock = new GhostHuntEmoteClock();
            internal bool Visible;

            internal Slot(RawImage image)
            {
                Image = image;
                Image.enabled = false;
            }
        }
    }

    internal sealed class GhostHuntEmoteClock
    {
        internal int Frame
        {
            get; private set;
        }

        internal int LoopsPassed
        {
            get; private set;
        }

        internal float Past
        {
            get; private set;
        }

        internal void Reset()
        {
            Frame = 0;
            LoopsPassed = 0;
            Past = 0;
        }

        internal void Advance(float delta)
        {
            // 442893..4428A7 writes Past Single but compares the retained sum
            // against x87 1/5. Double preserves all sums of these two Singles;
            // the tiny extended precision division boundary remains explicit.
            double sum = (double)delta + Past;
            Past = (float)sum;
            if (sum > 1d / 5d)
            {
                Frame++;
                Past = 0;
            }
            if (Frame >= 6)
            {
                Frame = 0;
                LoopsPassed++;
            }
            if (LoopsPassed >= 3)
            {
                Frame = 5;
            }
        }
    }
}
#endif
