// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

package com.jackil.pal3;

import android.app.Activity;
import android.os.Build;
import android.view.Display;
import android.view.Surface;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import java.lang.ref.WeakReference;
import java.util.concurrent.atomic.AtomicBoolean;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Android mechanisms only. Mode selection belongs to the shared C# policy. */
@SuppressWarnings("deprecation")
public final class DisplayRefreshRate {
    private final DisplayRequestState state = new DisplayRequestState();
    private final AtomicBoolean pollQueued = new AtomicBoolean();
    private volatile String snapshot = "";
    // The remaining state is confined to the Android UI thread.
    private WeakReference<SurfaceView> watched = new WeakReference<>(null);
    private WeakReference<Activity> owner = new WeakReference<>(null);
    private int generation;
    private float target;
    private boolean windowApplied;
    private boolean closed;

    private final SurfaceHolder.Callback callback = new SurfaceHolder.Callback() {
        @Override
        public void surfaceCreated(SurfaceHolder holder) {
            surfaceChanged(holder, 0, 0, 0);
        }

        @Override
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            state.complete(generation, windowApplied, requestSurface(holder));
            publish(owner.get());
        }

        @Override
        public void surfaceDestroyed(SurfaceHolder holder) {
            state.complete(generation, windowApplied, false);
            publish(owner.get());
        }
    };

    public DisplayRefreshRate() { }

    /** Returns an immutable published snapshot and refreshes it asynchronously. */
    public String poll(Activity activity) {
        if (activity != null && pollQueued.compareAndSet(false, true)) {
            try {
                activity.runOnUiThread(() -> {
                    try {
                        if (!closed && !activity.isFinishing() && !activity.isDestroyed()) {
                            owner = new WeakReference<>(activity);
                            bindSurface(activity, true);
                            publish(activity);
                        }
                    } catch (RuntimeException ignored) {
                        // Leave the request incomplete for a bounded retry.
                    } finally {
                        pollQueued.set(false);
                    }
                });
            } catch (RuntimeException failure) {
                pollQueued.set(false);
                throw failure;
            }
        }
        return snapshot;
    }

    public void request(Activity activity, int nextGeneration, int modeId, float refreshRate, float fps) {
        if (activity == null || fps <= 0 || !state.begin(nextGeneration)) {
            return;
        }
        activity.runOnUiThread(() -> {
            if (closed || !state.isCurrent(nextGeneration)) {
                return;
            }
            generation = nextGeneration;
            target = fps;
            owner = new WeakReference<>(activity);
            windowApplied = false;
            boolean surfaceApplied = false;
            if (!activity.isFinishing() && !activity.isDestroyed()) {
                try {
                    Display display = activity.getWindowManager().getDefaultDisplay();
                    Display.Mode current = display.getMode();
                    // Revalidate a selected id against the current physical resolution.
                    for (Display.Mode mode : display.getSupportedModes()) {
                        if (mode.getModeId() == modeId && sameResolution(mode, current)) {
                            WindowManager.LayoutParams attributes = activity.getWindow().getAttributes();
                            attributes.preferredDisplayModeId = modeId;
                            attributes.preferredRefreshRate = refreshRate;
                            activity.getWindow().setAttributes(attributes);
                            windowApplied = true;
                            break;
                        }
                    }
                } catch (RuntimeException ignored) {
                    // Surface preference and callback binding still get an independent attempt.
                }
                try {
                    SurfaceView view = bindSurface(activity, false);
                    surfaceApplied = view != null && requestSurface(view.getHolder());
                } catch (RuntimeException ignored) {
                    // The incomplete receipt makes C# retry after its bounded delay.
                }
            }
            state.complete(generation, windowApplied, surfaceApplied);
            publish(activity);
        });
    }

    private SurfaceView bindSurface(Activity activity, boolean applyExistingTarget) {
        SurfaceView view = findSurface(activity.getWindow().getDecorView());
        SurfaceView previous = watched.get();
        if (previous != view) {
            if (previous != null) {
                previous.getHolder().removeCallback(callback);
            }
            watched = new WeakReference<>(view);
            if (view != null) {
                view.getHolder().addCallback(callback);
                if (target > 0 && applyExistingTarget) {
                    state.complete(generation, windowApplied, requestSurface(view.getHolder()));
                }
            }
        }
        return view;
    }

    private boolean requestSurface(SurfaceHolder holder) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) {
            return true;
        }
        Surface surface = holder.getSurface();
        if (closed || target <= 0 || surface == null || !surface.isValid()) {
            return false;
        }
        try {
            // Match Unity/Swappy's effective render target. Only request on an
            // explicit change or surface lifecycle event, never from the poll loop.
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                surface.setFrameRate(target, Surface.FRAME_RATE_COMPATIBILITY_DEFAULT,
                        Surface.CHANGE_FRAME_RATE_ONLY_IF_SEAMLESS);
            } else {
                surface.setFrameRate(target, Surface.FRAME_RATE_COMPATIBILITY_DEFAULT);
            }
            return true;
        } catch (RuntimeException ignored) {
            return false;
        }
    }

    private void publish(Activity activity) {
        if (closed || activity == null) {
            return;
        }
        try {
            Display display = activity.getWindowManager().getDefaultDisplay();
            Display.Mode current = display.getMode();
            JSONArray ids = new JSONArray();
            JSONArray rates = new JSONArray();
            for (Display.Mode mode : display.getSupportedModes()) {
                if (sameResolution(mode, current)) {
                    ids.put(mode.getModeId());
                    rates.put(mode.getRefreshRate());
                }
            }
            DisplayRequestState.Receipt receipt = state.receipt();
            JSONObject data = new JSONObject();
            data.put("modeIds", ids);
            data.put("refreshRates", rates);
            data.put("currentRefreshRate", display.getRefreshRate());
            data.put("completedGeneration", receipt.generation);
            data.put("windowApplied", receipt.windowApplied);
            data.put("surfaceApplied", receipt.surfaceApplied);
            snapshot = data.toString();
        } catch (RuntimeException | JSONException ignored) {
            // Keep the previous immutable snapshot; a pending request still times out and retries.
        }
    }

    public void close(Activity activity) {
        state.close();
        activity.runOnUiThread(() -> {
            closed = true;
            SurfaceView previous = watched.get();
            if (previous != null) {
                previous.getHolder().removeCallback(callback);
            }
            watched.clear();
            owner.clear();
        });
    }

    private static boolean sameResolution(Display.Mode left, Display.Mode right) {
        return left.getPhysicalWidth() == right.getPhysicalWidth()
                && left.getPhysicalHeight() == right.getPhysicalHeight();
    }

    private static SurfaceView findSurface(View view) {
        SurfaceView best = view instanceof SurfaceView ? (SurfaceView) view : null;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) {
                SurfaceView candidate = findSurface(group.getChildAt(i));
                if (candidate != null && (best == null
                        || (long) candidate.getWidth() * candidate.getHeight()
                        > (long) best.getWidth() * best.getHeight())) {
                    best = candidate;
                }
            }
        }
        return best;
    }
}
