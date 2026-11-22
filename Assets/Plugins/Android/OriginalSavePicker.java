// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

package com.jackil.pal3;

import android.app.Activity;
import android.app.Fragment;
import android.app.FragmentManager;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import java.util.concurrent.atomic.AtomicInteger;

@SuppressWarnings("deprecation")
public final class OriginalSavePicker extends Fragment {
    private static final int OPEN_SAVE = 1;
    private static final int QUEUED = 0;
    private static final int LAUNCHING = 1;
    private static final int CANCELED = 2;

    private volatile boolean complete;
    private final AtomicInteger launch = new AtomicInteger(QUEUED);
    private boolean failed;
    private String selectedUri;

    public static OriginalSavePicker open(Activity activity) {
        OriginalSavePicker picker = new OriginalSavePicker();
        activity.runOnUiThread(() -> {
            if (picker.launch.get() == CANCELED) {
                picker.finish(null);
                return;
            }

            FragmentManager manager = activity.getFragmentManager();
            if (activity.isFinishing() || activity.isDestroyed() || manager.isStateSaved()) {
                picker.fail();
                return;
            }

            manager.beginTransaction().add(picker, OriginalSavePicker.class.getName()).commit();
        });
        return picker;
    }

    @Override
    public void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        if (savedInstanceState != null) {
            return;
        }

        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*")
                .putExtra(Intent.EXTRA_LOCAL_ONLY, true)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        if (!launch.compareAndSet(QUEUED, LAUNCHING)) {
            finish(null);
            return;
        }

        try {
            startActivityForResult(intent, OPEN_SAVE);
        } catch (ActivityNotFoundException | SecurityException exception) {
            fail();
        }
    }

    @Override
    public void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == OPEN_SAVE) {
            finish(resultCode == Activity.RESULT_OK && data != null ? data.getData() : null);
        }
    }

    @Override
    public void onDetach() {
        complete = true;
        super.onDetach();
    }

    private void fail() {
        failed = true;
        finish(null);
    }

    private void finish(Uri uri) {
        selectedUri = uri == null ? null : uri.toString();
        complete = true;
        FragmentManager manager = getFragmentManager();
        if (manager != null) {
            manager.beginTransaction().remove(this).commitAllowingStateLoss();
        }
    }

    public boolean tryCancelPendingLaunch() {
        return launch.compareAndSet(QUEUED, CANCELED);
    }

    public boolean isComplete() {
        return complete;
    }

    public boolean hasFailed() {
        return failed;
    }

    public String getSelectedUri() {
        return selectedUri;
    }
}
