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
import android.content.ContentResolver;
import android.database.Cursor;
import android.provider.OpenableColumns;
import android.content.ClipData;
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
    private String[] selectedUris;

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
                .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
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
            if (resultCode == Activity.RESULT_OK && data != null && data.getClipData() != null) {
                ClipData clips = data.getClipData();
                int count = clips.getItemCount();
                if (count < 1) {
                    finish(data.getData());
                    return;
                }
                String[] uris = new String[count];
                for (int index = 0; index < count; index++) {
                    Uri uri = clips.getItemAt(index).getUri();
                    if (uri == null) {
                        fail();
                        return;
                    }
                    uris[index] = uri.toString();
                }
                selectedUris = uris;
                finish(clips.getItemAt(0).getUri());
            } else {
                finish(resultCode == Activity.RESULT_OK && data != null ? data.getData() : null);
            }
        }
    }

    @Override
    public void onDetach() {
        complete = true;
        super.onDetach();
    }

    private void fail() {
        failed = true;
        selectedUris = new String[0];
        finish(null);
    }

    private void finish(Uri uri) {
        selectedUri = uri == null ? null : uri.toString();
        if (selectedUris == null) {
            selectedUris = uri == null ? new String[0] : new String[] { uri.toString() };
        }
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

    public static String getDisplayName(ContentResolver resolver, String path) {
        if (resolver == null || path == null || path.isEmpty()) {
            return null;
        }

        try (Cursor cursor = resolver.query(Uri.parse(path),
                new String[] { OpenableColumns.DISPLAY_NAME }, null, null, null)) {
            if (cursor == null || !cursor.moveToFirst()) {
                return null;
            }

            int index = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
            if (index < 0 || cursor.isNull(index)) {
                return null;
            }

            return cursor.getString(index);
        }
    }

    public String[] getSelectedUris() {
        return selectedUris == null ? new String[0] : selectedUris.clone();
    }

    public String getSelectedUri() {
        return selectedUri;
    }
}
