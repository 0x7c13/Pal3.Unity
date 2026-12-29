// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

package com.jackil.pal3;

import android.app.Activity;
import android.app.Fragment;
import android.app.FragmentManager;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.content.res.AssetFileDescriptor;
import android.database.ContentObserver;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.os.OperationCanceledException;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.InterruptedIOException;
import java.io.OutputStream;
import java.lang.ref.WeakReference;
import java.nio.file.Files;
import java.nio.file.StandardOpenOption;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.function.BooleanSupplier;

@SuppressWarnings("deprecation")
public final class OriginalSavePicker extends Fragment {
    static final int KIND_SAVE = 0;
    static final int KIND_UNLOCKS = 1;
    static final int KIND_COMPLETION = 2;
    static final int KIND_SAVE_FOLDER = 3;
    static final int KIND_PLUGIN = 5;

    static final int STATUS_PENDING = 0;
    static final int STATUS_SELECTED = 1;
    static final int STATUS_CANCELLED = 2;
    static final int STATUS_FAILED = 3;

    static final int MAX_DEPTH = 64;
    static final int MAX_VISITED_ENTRIES = 16384;
    static final int MAX_ARCHIVES = 1024;
    static final int MAX_STAGED_FILES = 4096;
    static final long MAX_ARCHIVE_BYTES = 16L * 1024 * 1024;
    static final long MAX_SCREENSHOT_BYTES = 128L * 1024;
    static final long MAX_UNLOCK_BYTES = 1024L * 1024;
    static final long MAX_TOTAL_BYTES = 256L * 1024 * 1024;

    private static final int REQUEST_CODE_PICK = 1;
    private static final int BUFFER_SIZE = 64 * 1024;
    private static final int MAX_FILENAME_LENGTH = 255;
    private static final long LOADING_WAIT_TIMEOUT_MS = 10_000L;
    private static final int MAX_LOADING_RETRIES = 3;
    private static final String ARG_TOKEN = "token";
    private static final String ARG_KIND = "kind";
    private static final String STAGING_ROOT_NAME = "PAL3OriginalDocuments";
    private static final String PROCESS_SESSION_ID = UUID.randomUUID().toString();

    private static final String[] DOCUMENT_PROJECTION = {
            OpenableColumns.DISPLAY_NAME,
            OpenableColumns.SIZE,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_FLAGS
    };

    private static final String[] FALLBACK_DOCUMENT_PROJECTION = {
            OpenableColumns.DISPLAY_NAME,
            OpenableColumns.SIZE
    };

    private static final String[] TREE_PROJECTION = {
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_SIZE,
            DocumentsContract.Document.COLUMN_FLAGS
    };

    private static final Object STATE_LOCK = new Object();
    private static final Map<String, Request> REQUESTS = new HashMap<>();
    private static final Set<String> USED_TOKENS = new HashSet<>();
    private static final AtomicBoolean STALE_CLEANUP_STARTED = new AtomicBoolean(false);
    private static final AtomicInteger WORKER_IDS = new AtomicInteger(1);

    private static final int MAX_STAGING_WORKERS = 3;
    // Count cancelled workers until they really finish: a provider may ignore cancellation.
    private static int activeStagingWorkers;
    private static final ExecutorService IO_EXECUTOR = Executors.newFixedThreadPool(
            MAX_STAGING_WORKERS, ioThreadFactory("PAL3OriginalSaveIO-"));
    private static final ExecutorService CLEANUP_EXECUTOR = Executors.newSingleThreadExecutor(
            ioThreadFactory("PAL3OriginalSaveCleanup-"));

    private static ThreadFactory ioThreadFactory(String prefix) {
        return runnable -> {
            Thread thread = new Thread(runnable, prefix + WORKER_IDS.getAndIncrement());
            thread.setDaemon(true);
            thread.setPriority(Math.max(Thread.MIN_PRIORITY, Thread.NORM_PRIORITY - 1));
            return thread;
        };
    }

    interface SafReader {
        DocumentMeta queryDocument(String uri, CancellationSignal signal) throws IOException;

        DocumentMeta queryTreeRoot(String treeUri, CancellationSignal signal) throws IOException;

        List<DocumentMeta> listTreeChildren(String treeUri, String parentDocId,
                int remainingBudget, CancellationSignal signal, BooleanSupplier cancelled) throws IOException;

        InputStream openDocument(String uri, CancellationSignal signal) throws IOException;

        String buildTreeChildUri(String treeUri, String docId);
    }

    static final class DocumentMeta {
        final String id;
        final String name;
        final String mime;
        final long size;
        final long flags;

        DocumentMeta(String id, String name, String mime, long size, long flags) {
            this.id = id;
            this.name = name;
            this.mime = mime;
            this.size = size;
            this.flags = flags;
        }

        boolean isDirectory() {
            return DocumentsContract.Document.MIME_TYPE_DIR.equals(mime);
        }

        boolean isPartial() {
            return (flags & DocumentsContract.Document.FLAG_PARTIAL) != 0;
        }

        boolean isVirtual() {
            return (flags & DocumentsContract.Document.FLAG_VIRTUAL_DOCUMENT) != 0;
        }
    }

    private static final class Request {
        final String token;
        final int kind;
        final Context appContext;
        final WeakReference<Activity> activityRef;
        boolean released;
        boolean cancelled;
        boolean launched;
        boolean selectionHandled;
        boolean working;
        int status = STATUS_PENDING;
        String[] paths = new String[0];
        String error;
        File tokenDirectory;
        File stageDirectory;
        CancellationSignal cancellationSignal;

        Request(String token, int kind, Context appContext, Activity activity) {
            this.token = token;
            this.kind = kind;
            this.appContext = appContext;
            this.activityRef = new WeakReference<>(activity);
        }
    }

    private static final class TreeStageCounters {
        final Set<String> visitedDirs = new HashSet<>();
        int visitedEntries;
        int archiveCount;
        int stagedFiles;
        long totalBytes;
    }

    public static boolean open(Activity activity, String token, int kind) {
        if (activity == null || !isValidToken(token) || kind < KIND_SAVE || (kind > KIND_SAVE_FOLDER && kind != KIND_PLUGIN)) {
            return false;
        }

        Context application = activity.getApplicationContext();
        Context appContext = application != null ? application : activity;
        if (appContext.getContentResolver() == null || appContext.getCacheDir() == null) {
            return false;
        }

        schedulePreviousProcessCleanup(appContext.getCacheDir());

        Request request;
        synchronized (STATE_LOCK) {
            String normalized = token.toLowerCase(Locale.ROOT);
            if (!REQUESTS.isEmpty() || USED_TOKENS.contains(normalized)) {
                return false;
            }

            request = new Request(token, kind, appContext, activity);
            REQUESTS.put(token, request);
            USED_TOKENS.add(normalized);
        }

        activity.runOnUiThread(() -> {
            synchronized (STATE_LOCK) {
                if (!isCurrentLocked(request)) {
                    return;
                }
            }

            FragmentManager manager = activity.getFragmentManager();
            if (activity.isFinishing() || activity.isDestroyed() || manager == null || manager.isStateSaved()) {
                publish(request, STATUS_FAILED, null, "无法打开系统文件选择器，请重试。");
                return;
            }

            OriginalSavePicker fragment = new OriginalSavePicker();
            Bundle args = new Bundle();
            args.putString(ARG_TOKEN, token);
            args.putInt(ARG_KIND, kind);
            fragment.setArguments(args);
            try {
                manager.beginTransaction().add(fragment, fragmentTag(token)).commit();
            } catch (IllegalStateException exception) {
                publish(request, STATUS_FAILED, null, "无法打开系统文件选择器，请重试。");
            }
        });
        return true;
    }

    public static String pollResultJson(String token) {
        if (!isValidToken(token)) {
            return null;
        }

        int status;
        String[] paths;
        String error;
        synchronized (STATE_LOCK) {
            Request request = REQUESTS.get(token);
            if (request == null || !isCurrentLocked(request)) {
                return null;
            }

            status = request.status;
            paths = request.paths == null ? new String[0] : request.paths.clone();
            error = request.error;
        }

        try {
            JSONObject json = new JSONObject();
            json.put("status", status);
            JSONArray array = new JSONArray();
            for (String path : paths) {
                array.put(path);
            }

            json.put("paths", array);
            if (error != null) {
                json.put("error", error);
            }

            return json.toString();
        } catch (JSONException exception) {
            return null;
        }
    }

    public static void release(String token) {
        if (!isValidToken(token)) {
            return;
        }

        Request request;
        CancellationSignal signal;
        boolean cleanupNow;
        synchronized (STATE_LOCK) {
            request = REQUESTS.remove(token);
            if (request == null) {
                return;
            }

            request.released = true;
            request.cancelled = true;
            signal = request.cancellationSignal;
            cleanupNow = !request.working;
        }

        if (signal != null) {
            try {
                signal.cancel();
            } catch (RuntimeException ignored) {
                // Best-effort cooperative cancellation.
            }
        }

        if (cleanupNow) {
            CLEANUP_EXECUTOR.execute(() -> cleanupStaging(request));
        }

        Activity activity = request.activityRef.get();
        if (activity != null && !activity.isDestroyed()) {
            activity.runOnUiThread(() -> {
                if (activity.isDestroyed()) {
                    return;
                }

                FragmentManager manager = activity.getFragmentManager();
                if (manager == null) {
                    return;
                }

                Fragment fragment = manager.findFragmentByTag(fragmentTag(token));
                if (fragment != null) {
                    try {
                        manager.beginTransaction().remove(fragment).commitAllowingStateLoss();
                    } catch (IllegalStateException ignored) {
                        // Activity already destroyed.
                    }
                }
            });
        }
    }

    static Intent createPickerIntent(int kind) {
        if (kind == KIND_SAVE_FOLDER) {
            return new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        }

        return new Intent(Intent.ACTION_OPEN_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*")
                .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, kind == KIND_SAVE)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
    }

    @Override
    public void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Bundle args = getArguments();
        String token = args == null ? null : args.getString(ARG_TOKEN);
        Request request;
        synchronized (STATE_LOCK) {
            request = token == null ? null : REQUESTS.get(token);
            if (request == null || !isCurrentLocked(request)) {
                removeSelfSafely();
                return;
            }

            if (savedInstanceState != null) {
                if (!request.launched) {
                    removeSelfSafely();
                }

                return;
            }

            if (request.launched) {
                return;
            }

            request.launched = true;
        }

        Intent intent = createPickerIntent(request.kind);
        try {
            startActivityForResult(intent, REQUEST_CODE_PICK);
        } catch (ActivityNotFoundException | SecurityException exception) {
            publish(request, STATUS_FAILED, null, "无法打开系统文件选择器。");
            removeSelfSafely();
        }
    }

    @Override
    public void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQUEST_CODE_PICK) {
            return;
        }

        Bundle args = getArguments();
        String token = args == null ? null : args.getString(ARG_TOKEN);
        Request request;
        synchronized (STATE_LOCK) {
            request = token == null ? null : REQUESTS.get(token);
            if (request == null || request.selectionHandled) {
                removeSelfSafely();
                return;
            }

            request.selectionHandled = true;
            if (!isCurrentLocked(request)) {
                removeSelfSafely();
                return;
            }
        }

        if (resultCode != Activity.RESULT_OK || data == null) {
            publish(request, STATUS_CANCELLED, null, null);
            removeSelfSafely();
            return;
        }

        if (request.kind == KIND_SAVE_FOLDER) {
            Uri treeUri = data.getData();
            if (treeUri == null) {
                publish(request, STATUS_CANCELLED, null, null);
                removeSelfSafely();
                return;
            }

            String treeUriString = treeUri.toString();
            if (beginWorker(request)) {
                IO_EXECUTOR.execute(() -> runTreeStagingWorker(request, treeUriString));
            }

            removeSelfSafely();
            return;
        }

        List<String> uris = extractSelectedUris(data);
        if (uris == null) {
            publish(request, STATUS_FAILED, null, "无法读取所选文件。");
            removeSelfSafely();
            return;
        }

        if (uris.isEmpty()) {
            publish(request, STATUS_CANCELLED, null, null);
            removeSelfSafely();
            return;
        }

        if (beginWorker(request)) {
            IO_EXECUTOR.execute(() -> runDocumentStagingWorker(request, uris));
        }

        removeSelfSafely();
    }

    @Override
    public void onDestroy() {
        Activity activity = getActivity();
        boolean changingConfigurations = activity != null && activity.isChangingConfigurations();
        if (!changingConfigurations) {
            Bundle args = getArguments();
            String token = args == null ? null : args.getString(ARG_TOKEN);
            synchronized (STATE_LOCK) {
                Request request = token == null ? null : REQUESTS.get(token);
                if (request != null && isCurrentLocked(request)
                        && !request.selectionHandled && !request.working
                        && request.status == STATUS_PENDING) {
                    request.selectionHandled = true;
                    request.status = STATUS_CANCELLED;
                }
            }
        }

        super.onDestroy();
    }

    private void removeSelfSafely() {
        FragmentManager manager = getFragmentManager();
        if (manager == null) {
            return;
        }

        try {
            manager.beginTransaction().remove(this).commitAllowingStateLoss();
        } catch (IllegalStateException ignored) {
            // Activity already destroyed.
        }
    }

    private static List<String> extractSelectedUris(Intent data) {
        LinkedHashSet<String> unique = new LinkedHashSet<>();
        ClipData clips = data.getClipData();
        if (clips != null) {
            int count = clips.getItemCount();
            for (int index = 0; index < count; index++) {
                ClipData.Item item = clips.getItemAt(index);
                Uri uri = item == null ? null : item.getUri();
                if (uri == null) {
                    return null;
                }

                unique.add(uri.toString());
            }

            if (unique.isEmpty() && data.getData() != null) {
                unique.add(data.getData().toString());
            }
        } else if (data.getData() != null) {
            unique.add(data.getData().toString());
        }

        return new ArrayList<>(unique);
    }

    private static boolean beginWorker(Request request) {
        synchronized (STATE_LOCK) {
            if (!isCurrentLocked(request) || request.working) {
                return false;
            }

            if (activeStagingWorkers >= MAX_STAGING_WORKERS) {
                request.status = STATUS_FAILED;
                request.error = "后台读取尚未结束，请稍后重试。";
                return false;
            }

            activeStagingWorkers++;
            request.working = true;
            return true;
        }
    }

    private static void runDocumentStagingWorker(Request request, List<String> uris) {
        runStagingWorker(request, (stageDir, signal, cancelled) -> {
            SafReader reader = new ContentResolverSafReader(request.appContext);
            return stageDocuments(request.kind, uris, stageDir, reader, signal, cancelled);
        });
    }

    private static void runTreeStagingWorker(Request request, String treeUri) {
        runStagingWorker(request, (stageDir, signal, cancelled) -> {
            SafReader reader = new ContentResolverSafReader(request.appContext);
            String stagedDir = stageTree(treeUri, stageDir, reader, signal, cancelled);
            return new String[] { stagedDir };
        });
    }

    private interface StagingAction {
        String[] run(File stageDir, CancellationSignal signal, BooleanSupplier cancelled) throws IOException;
    }

    private static void runStagingWorker(Request request, StagingAction action) {
        CancellationSignal signal = new CancellationSignal();
        boolean cancelledBeforeStart;
        synchronized (STATE_LOCK) {
            cancelledBeforeStart = !isCurrentLocked(request);
            if (!cancelledBeforeStart) {
                request.cancellationSignal = signal;
            }
        }

        String[] stagedPaths = null;
        String errorMessage = null;
        boolean success = false;
        if (!cancelledBeforeStart) {
            try {
                File stageDir = createStageDirectory(request);
                BooleanSupplier cancelled = () -> isCancelled(request);
                stagedPaths = action.run(stageDir, signal, cancelled);
                if (!cancelled.getAsBoolean()) {
                    success = true;
                }
            } catch (OperationCanceledException | InterruptedIOException exception) {
                success = false;
                errorMessage = "读取已取消。";
            } catch (SecurityException exception) {
                success = false;
                errorMessage = "没有权限读取所选文件或文件夹。";
            } catch (IOException exception) {
                success = false;
                errorMessage = exception.getMessage() != null && !exception.getMessage().isEmpty()
                        ? exception.getMessage()
                        : "无法读取所选文件或文件夹。";
            } catch (RuntimeException exception) {
                success = false;
                errorMessage = "无法读取所选文件或文件夹。";
            }
        }

        boolean cancelled = isCancelled(request);
        if (!success || cancelled) {
            cleanupStaging(request);
        }

        boolean releasedAfterWork;
        synchronized (STATE_LOCK) {
            if (request.cancellationSignal == signal) {
                request.cancellationSignal = null;
            }

            request.working = false;
            activeStagingWorkers--;
            if (isCurrentLocked(request) && request.status == STATUS_PENDING) {
                if (success) {
                    request.status = STATUS_SELECTED;
                    request.paths = stagedPaths == null ? new String[0] : stagedPaths;
                    request.error = null;
                } else {
                    request.status = STATUS_FAILED;
                    request.paths = new String[0];
                    request.error = errorMessage != null ? errorMessage : "无法读取所选文件或文件夹。";
                }
            }

            releasedAfterWork = request.released;
        }

        if (releasedAfterWork) {
            cleanupStaging(request);
        }
    }

    static String[] stageDocuments(int kind, List<String> uris, File stageDir,
            SafReader reader, CancellationSignal signal, BooleanSupplier cancelled) throws IOException {
        checkCancelled(cancelled);
        if (uris == null || uris.isEmpty()) {
            throw new IOException("未选择任何文件。");
        }

        if (kind == KIND_UNLOCKS && uris.size() != 1) {
            throw new IOException("请选择一个原版 .reg 或 registry.txt 解锁记录文件。");
        }

        if (kind == KIND_COMPLETION && uris.size() != 1) {
            throw new IOException("请选择一个外传 .arc 或 .save 通关存档。");
        }

        if (kind == KIND_SAVE && uris.size() > MAX_STAGED_FILES) {
            throw new IOException("选择的文件数量过多（最多 1024 个存档）。");
        }

        File canonicalStage = requireEmptyStageDirectory(stageDir);
        List<DocumentMeta> metas = new ArrayList<>(uris.size());
        int archiveCount = 0;

        for (String uri : uris) {
            checkCancelled(cancelled);
            validateContentUriString(uri);
            DocumentMeta meta = reader.queryDocument(uri, signal);
            if (meta == null) {
                throw new IOException("无法读取所选文件的元数据。");
            }

            if (meta.isDirectory()) {
                throw new IOException("请选择文件，如需导入整个文件夹请使用“选择文件夹”。");
            }

            if (meta.isVirtual()) {
                throw new IOException("无法直接读取虚拟文档，请先保存为普通文件。");
            }

            validateFileName(meta.name);
            String extension = lowerExtension(meta.name);
            if (kind == KIND_UNLOCKS) {
                if (!".reg".equals(extension) && !".txt".equals(extension)) {
                    throw new IOException("解锁记录仅支持 .reg 或 .txt 文件。");
                }

                if (meta.isPartial()) {
                    throw new IOException("所选文件尚未下载完成，请稍后重试。");
                }

                if (meta.size > MAX_UNLOCK_BYTES) {
                    throw new IOException("所选解锁记录超过 1 MiB 大小限制。");
                }
            } else if (kind == KIND_PLUGIN) {
                if (uris.size() != 1 || !".pal3pack".equals(extension) || meta.isPartial() || meta.size > 64L * 1024 * 1024) {
                    throw new IOException("请选择一个不超过 64 MiB 的 .pal3pack 文件。");
                }
            } else if (kind == KIND_COMPLETION) {
                if (!".arc".equals(extension) && !".save".equals(extension)) {
                    throw new IOException("通关存档仅支持 .arc 或 .save 文件。");
                }

                if (meta.isPartial()) {
                    throw new IOException("所选文件尚未下载完成，请稍后重试。");
                }

                if (meta.size > MAX_ARCHIVE_BYTES) {
                    throw new IOException("所选通关存档超过 16 MiB 大小限制。");
                }
            } else if (kind == KIND_SAVE) {
                if (".arc".equals(extension) || ".save".equals(extension)) {
                    if (meta.isPartial()) {
                        throw new IOException("所选存档尚未下载完成，请稍后重试。");
                    }

                    if (meta.size > MAX_ARCHIVE_BYTES) {
                        throw new IOException("所选存档超过 16 MiB 大小限制。");
                    }

                    archiveCount++;
                    if (archiveCount > MAX_ARCHIVES) {
                        throw new IOException("选择的存档数量超过 1024 个。");
                    }
                } else if (!isImageExtension(meta.name)) {
                    throw new IOException("存档导入仅支持 .arc/.save 及配套 .jpg/.jpeg 文件。");
                }
            } else {
                throw new IOException("不支持的文档导入类型。");
            }

            metas.add(meta);
        }

        if (kind == KIND_SAVE && archiveCount == 0) {
            throw new IOException("请选择至少一个 .arc 或 .save 存档。");
        }

        // Preallocate per-item directories so colliding display names never overwrite
        // each other, and optional unreadable JPGs keep their path for C# pairing checks.
        String[] stagedPaths = new String[uris.size()];
        File[] targetFiles = new File[uris.size()];
        for (int index = 0; index < uris.size(); index++) {
            File itemDir = new File(canonicalStage, "item_" + index);
            if (!itemDir.mkdir() || !canonicalStage.equals(itemDir.getCanonicalFile().getParentFile())) {
                throw new IOException("无法创建临时导入目录。");
            }

            File canonicalItemDir = itemDir.getCanonicalFile();
            File target = new File(canonicalItemDir, metas.get(index).name);
            if (!canonicalItemDir.equals(target.getCanonicalFile().getParentFile())) {
                throw new IOException("所选文件名包含非法路径。");
            }

            targetFiles[index] = target;
            stagedPaths[index] = target.getAbsolutePath();
        }

        long totalBytes = 0;
        for (int index = 0; index < uris.size(); index++) {
            checkCancelled(cancelled);
            DocumentMeta meta = metas.get(index);
            boolean optionalImage = kind == KIND_SAVE && isImageExtension(meta.name);
            long maxFileBytes = optionalImage
                    ? MAX_SCREENSHOT_BYTES
                    : kind == KIND_PLUGIN ? 64L * 1024 * 1024 : (kind == KIND_UNLOCKS ? MAX_UNLOCK_BYTES : MAX_ARCHIVE_BYTES);

            if (optionalImage && (meta.isPartial() || meta.size > maxFileBytes)) {
                continue;
            }

            long remainingTotal = MAX_TOTAL_BYTES - totalBytes;
            if (remainingTotal < 0 || (!optionalImage && meta.size > remainingTotal)) {
                throw new IOException("所选存档和截图总大小超过 256 MiB。");
            }

            long copyLimit = Math.min(maxFileBytes, remainingTotal);
            try {
                long copied = copyDocumentToFile(uris.get(index), targetFiles[index], copyLimit,
                        meta.size, reader, signal, cancelled);
                totalBytes += copied;
                if (totalBytes > MAX_TOTAL_BYTES) {
                    throw new IOException("所选存档和截图总大小超过 256 MiB。");
                }
            } catch (OperationCanceledException | InterruptedIOException exception) {
                deleteFileQuietly(targetFiles[index]);
                throw exception;
            } catch (IOException | RuntimeException exception) {
                deleteFileQuietly(targetFiles[index]);
                if (!optionalImage) {
                    throw exception instanceof IOException
                            ? (IOException) exception
                            : new IOException("无法读取所选文件。", exception);
                }
            }
        }

        checkCancelled(cancelled);
        return stagedPaths;
    }

    static String stageTree(String treeUri, File stageDir, SafReader reader,
            CancellationSignal signal, BooleanSupplier cancelled) throws IOException {
        checkCancelled(cancelled);
        validateContentUriString(treeUri);
        File canonicalStage = requireEmptyStageDirectory(stageDir);

        DocumentMeta root = reader.queryTreeRoot(treeUri, signal);
        if (root == null || root.id == null || root.id.isEmpty() || !root.isDirectory()) {
            throw new IOException("所选路径不是有效的文件夹。");
        }

        TreeStageCounters counters = new TreeStageCounters();
        counters.visitedDirs.add(root.id);
        stageTreeDirectory(treeUri, root.id, canonicalStage, 0, counters, reader, signal, cancelled);
        checkCancelled(cancelled);

        if (counters.archiveCount == 0) {
            throw new IOException("所选文件夹中没有 .arc 或 .save 存档。");
        }

        return canonicalStage.getAbsolutePath();
    }

    private static void stageTreeDirectory(String treeUri, String dirDocId, File targetDir, int depth,
            TreeStageCounters counters, SafReader reader, CancellationSignal signal,
            BooleanSupplier cancelled) throws IOException {
        checkCancelled(cancelled);
        int remainingBudget = MAX_VISITED_ENTRIES - counters.visitedEntries;
        if (remainingBudget <= 0) {
            throw new IOException("文件夹中的条目数量过多，请直接选择存档所在子文件夹。");
        }

        List<DocumentMeta> children = reader.listTreeChildren(treeUri, dirDocId, remainingBudget, signal, cancelled);
        counters.visitedEntries += children.size();
        if (counters.visitedEntries > MAX_VISITED_ENTRIES) {
            throw new IOException("文件夹中的条目数量过多，请直接选择存档所在子文件夹。");
        }

        List<DocumentMeta> subdirs = new ArrayList<>();
        List<DocumentMeta> archives = new ArrayList<>();
        List<DocumentMeta> images = new ArrayList<>();

        for (DocumentMeta child : children) {
            checkCancelled(cancelled);
            if (child == null || child.id == null || child.id.isEmpty()
                    || child.name == null || child.name.isEmpty()) {
                continue;
            }

            if (child.name.startsWith("._") || "__MACOSX".equals(child.name)) {
                continue;
            }

            if (child.isDirectory()) {
                validateFileName(child.name);
                subdirs.add(child);
            } else if (isArcExtension(child.name)) {
                validateFileName(child.name);
                if (child.isVirtual()) {
                    throw new IOException("文件夹包含虚拟文档，无法直接导入：" + child.name);
                }

                if (child.isPartial()) {
                    throw new IOException("文件夹中有存档尚未下载完成，请稍后重试：" + child.name);
                }

                if (child.size > MAX_ARCHIVE_BYTES) {
                    throw new IOException("存档超过 16 MiB 大小限制：" + child.name);
                }

                counters.archiveCount++;
                if (counters.archiveCount > MAX_ARCHIVES) {
                    throw new IOException("文件夹中的存档数量超过 1024 个。");
                }

                archives.add(child);
            } else if (isImageExtension(child.name)) {
                if (!child.isVirtual() && !child.isPartial() && isSafeFileName(child.name)) {
                    images.add(child);
                }
            }
        }

        Comparator<DocumentMeta> order = (left, right) -> {
            int cmp = left.name.compareToIgnoreCase(right.name);
            return cmp != 0 ? cmp : left.id.compareTo(right.id);
        };
        archives.sort(order);
        images.sort(order);
        subdirs.sort(order);

        Set<String> usedNamesLower = new HashSet<>();
        int[] dupCounter = new int[] { 1 };

        for (DocumentMeta arc : archives) {
            checkCancelled(cancelled);
            if (counters.stagedFiles >= MAX_STAGED_FILES) {
                throw new IOException("文件夹包含过多存档或截图（最多 1024 个存档）。");
            }

            long remainingTotal = MAX_TOTAL_BYTES - counters.totalBytes;
            if (remainingTotal < 0 || arc.size > remainingTotal) {
                throw new IOException("文件夹中的存档和截图总大小超过 256 MiB。");
            }

            File arcTarget = allocateChildPath(targetDir, arc.name, usedNamesLower, dupCounter);
            String arcUri = reader.buildTreeChildUri(treeUri, arc.id);
            long copyLimit = Math.min(MAX_ARCHIVE_BYTES, remainingTotal);
            long copied = copyDocumentToFile(arcUri, arcTarget, copyLimit, arc.size, reader, signal, cancelled);
            counters.stagedFiles++;
            counters.totalBytes += copied;
            if (counters.totalBytes > MAX_TOTAL_BYTES) {
                throw new IOException("文件夹中的存档和截图总大小超过 256 MiB。");
            }
        }

        if (!archives.isEmpty()) {
            for (DocumentMeta image : images) {
                checkCancelled(cancelled);
                if (!matchesAnyArchive(archives, image.name)) {
                    continue;
                }

                if (counters.stagedFiles >= MAX_STAGED_FILES || image.size > MAX_SCREENSHOT_BYTES) {
                    continue;
                }

                long remainingTotal = MAX_TOTAL_BYTES - counters.totalBytes;
                if (remainingTotal <= 0) {
                    continue;
                }

                String key = image.name.toLowerCase(Locale.ROOT);
                if (!usedNamesLower.add(key)) {
                    continue;
                }

                File imgTarget = new File(targetDir, image.name);
                if (!targetDir.equals(imgTarget.getCanonicalFile().getParentFile())) {
                    continue;
                }

                String imgUri = reader.buildTreeChildUri(treeUri, image.id);
                long copyLimit = Math.min(MAX_SCREENSHOT_BYTES, remainingTotal);
                try {
                    long copied = copyDocumentToFile(imgUri, imgTarget, copyLimit,
                            image.size, reader, signal, cancelled);
                    counters.stagedFiles++;
                    counters.totalBytes += copied;
                } catch (OperationCanceledException | InterruptedIOException exception) {
                    deleteFileQuietly(imgTarget);
                    throw exception;
                } catch (IOException | RuntimeException ignored) {
                    deleteFileQuietly(imgTarget);
                }
            }
        }

        for (DocumentMeta subdir : subdirs) {
            checkCancelled(cancelled);
            if (!counters.visitedDirs.add(subdir.id)) {
                // Break cyclic SAF directories / symlink loops safely.
                continue;
            }

            int nextDepth = depth + 1;
            if (nextDepth > MAX_DEPTH) {
                throw new IOException("文件夹层级过深（超过 64 层）。");
            }

            File subTarget = allocateChildPath(targetDir, subdir.name, usedNamesLower, dupCounter);
            if (!subTarget.mkdir() || !subTarget.getParentFile().getCanonicalFile()
                    .equals(subTarget.getCanonicalFile().getParentFile())) {
                throw new IOException("无法创建临时子目录。");
            }

            stageTreeDirectory(treeUri, subdir.id, subTarget.getCanonicalFile(), nextDepth,
                    counters, reader, signal, cancelled);
        }
    }

    private static File allocateChildPath(File parentDir, String name, Set<String> usedNamesLower,
            int[] dupCounter) throws IOException {
        String key = name.toLowerCase(Locale.ROOT);
        if (usedNamesLower.add(key)) {
            File direct = new File(parentDir, name);
            if (!parentDir.equals(direct.getCanonicalFile().getParentFile())) {
                throw new IOException("所选文件名包含非法路径。");
            }

            return direct;
        }

        while (true) {
            String bucketName = "__dup_" + dupCounter[0]++;
            if (!usedNamesLower.add(bucketName.toLowerCase(Locale.ROOT))) {
                continue;
            }

            File bucketDir = new File(parentDir, bucketName);
            if (bucketDir.exists()) {
                continue;
            }

            if (!bucketDir.mkdir() || !parentDir.equals(bucketDir.getCanonicalFile().getParentFile())) {
                throw new IOException("无法创建临时目录。");
            }

            File canonicalBucket = bucketDir.getCanonicalFile();
            File child = new File(canonicalBucket, name);
            if (!canonicalBucket.equals(child.getCanonicalFile().getParentFile())) {
                throw new IOException("所选文件名包含非法路径。");
            }

            return child;
        }
    }

    private static long copyDocumentToFile(String uri, File target, long maxBytes, long advertisedSize,
            SafReader reader, CancellationSignal signal, BooleanSupplier cancelled) throws IOException {
        checkCancelled(cancelled);
        if (advertisedSize > maxBytes) {
            throw new IOException("文件超过允许的大小限制。");
        }

        InputStream opened = reader.openDocument(uri, signal);
        if (opened == null) {
            throw new IOException("无法打开所选文件流。");
        }

        byte[] buffer = new byte[BUFFER_SIZE];
        long copied = 0;
        try (InputStream input = opened;
                OutputStream output = Files.newOutputStream(target.toPath(),
                        StandardOpenOption.CREATE_NEW, StandardOpenOption.WRITE)) {
            while (true) {
                checkCancelled(cancelled);
                long remainingPlusOne = (maxBytes - copied) + 1;
                int toRead = (int) Math.min(buffer.length, Math.max(1L, remainingPlusOne));
                int count = input.read(buffer, 0, toRead);
                checkCancelled(cancelled);
                if (count == -1) {
                    break;
                }

                if (count == 0) {
                    continue;
                }

                if (count < 0 || count > toRead) {
                    throw new IOException("读取文件流时发生异常。");
                }

                if (copied > maxBytes - count) {
                    throw new IOException("文件超过允许的大小限制。");
                }

                output.write(buffer, 0, count);
                copied += count;
            }

            output.flush();
            checkCancelled(cancelled);
            return copied;
        }
    }

    private static boolean matchesAnyArchive(List<DocumentMeta> archives, String pictureName) {
        for (DocumentMeta arc : archives) {
            if (matchesOriginalArchive(arc.name, pictureName)) {
                return true;
            }
        }

        return false;
    }

    static boolean matchesOriginalArchive(String archiveName, String pictureName) {
        if (archiveName == null || pictureName == null || !isImageExtension(pictureName)) {
            return false;
        }

        String picStem = fileNameWithoutExtension(pictureName);
        String arcStem = fileNameWithoutExtension(archiveName);
        if (picStem.isEmpty() || arcStem.isEmpty()) {
            return false;
        }

        String nativeStem = originalSidecarStem(archiveName);
        return (nativeStem != null && nativeStem.equalsIgnoreCase(picStem))
                || arcStem.equalsIgnoreCase(picStem);
    }

    private static String originalSidecarStem(String archiveName) {
        String stem = fileNameWithoutExtension(archiveName);
        String lower = stem.toLowerCase(Locale.ROOT);
        if (!lower.startsWith("pal")) {
            return null;
        }

        int prefixLength = lower.startsWith("pal3a") ? 5 : 3;
        if (stem.length() <= prefixLength) {
            return null;
        }

        String digits = stem.substring(prefixLength);
        if (digits.length() > 6) {
            return null;
        }

        int value = 0;
        for (int index = 0; index < digits.length(); index++) {
            char ch = digits.charAt(index);
            if (ch < '0' || ch > '9') {
                return null;
            }

            value = value * 10 + (ch - '0');
            if (value > 999) {
                return null;
            }
        }

        return String.format(Locale.ROOT, "PAL3_%04d", value);
    }

    private static String fileNameWithoutExtension(String fileName) {
        int dot = fileName.lastIndexOf('.');
        return dot > 0 ? fileName.substring(0, dot) : fileName;
    }

    private static String lowerExtension(String fileName) {
        int dot = fileName.lastIndexOf('.');
        return dot >= 0 ? fileName.substring(dot).toLowerCase(Locale.ROOT) : "";
    }

    private static boolean isArcExtension(String fileName) {
        return ".arc".equals(lowerExtension(fileName)) || ".save".equals(lowerExtension(fileName));
    }

    private static boolean isImageExtension(String fileName) {
        String ext = lowerExtension(fileName);
        return ".jpg".equals(ext) || ".jpeg".equals(ext);
    }

    static boolean isSafeFileName(String name) {
        if (name == null || name.isEmpty() || name.length() > MAX_FILENAME_LENGTH
                || name.trim().isEmpty() || ".".equals(name) || "..".equals(name)) {
            return false;
        }

        for (int index = 0; index < name.length(); index++) {
            char ch = name.charAt(index);
            if (ch == '/' || ch == '\\' || Character.isISOControl(ch)) {
                return false;
            }
        }

        return true;
    }

    static void validateFileName(String name) throws IOException {
        if (!isSafeFileName(name)) {
            throw new IOException("所选文件名包含非法字符或路径。");
        }
    }

    private static void validateContentUriString(String uri) throws IOException {
        if (uri == null || uri.isEmpty()) {
            throw new IOException("无效的文档 URI。");
        }

        if (!uri.startsWith("content://")) {
            throw new IOException("仅支持 Android SAF content:// 文档 URI。");
        }

        int authorityEnd = uri.indexOf('/', "content://".length());
        String authority = authorityEnd < 0
                ? uri.substring("content://".length())
                : uri.substring("content://".length(), authorityEnd);
        if (authority.isEmpty()) {
            throw new IOException("文档 URI 缺少有效的提供方标识。");
        }
    }

    private static File requireEmptyStageDirectory(File stageDir) throws IOException {
        if (stageDir == null || !stageDir.isAbsolute() || Files.isSymbolicLink(stageDir.toPath())
                || !stageDir.isDirectory()) {
            throw new IOException("临时导入目录不可用。");
        }

        File canonical = stageDir.getCanonicalFile();
        String[] existing = canonical.list();
        if (existing == null || existing.length != 0) {
            throw new IOException("临时导入目录必须为空。");
        }

        return canonical;
    }

    private static File createStageDirectory(Request request) throws IOException {
        File cacheDir = request.appContext.getCacheDir();
        if (cacheDir == null) {
            throw new IOException("无法访问应用缓存目录。");
        }

        File root = new File(cacheDir, STAGING_ROOT_NAME);
        File sessionDir = new File(root, PROCESS_SESSION_ID);
        File tokenDir = new File(sessionDir, request.token);
        File stageDir = new File(tokenDir, UUID.randomUUID().toString());
        if (!stageDir.mkdirs()) {
            throw new IOException("无法创建临时导入目录。");
        }

        stageDir.setReadable(false, false);
        stageDir.setWritable(false, false);
        stageDir.setExecutable(false, false);
        stageDir.setReadable(true, true);
        stageDir.setWritable(true, true);
        stageDir.setExecutable(true, true);

        File canonicalStage = stageDir.getCanonicalFile();
        File canonicalToken = tokenDir.getCanonicalFile();
        synchronized (STATE_LOCK) {
            request.tokenDirectory = canonicalToken;
            request.stageDirectory = canonicalStage;
        }

        return canonicalStage;
    }

    private static void cleanupStaging(Request request) {
        File stageDir;
        File tokenDir;
        synchronized (STATE_LOCK) {
            stageDir = request.stageDirectory;
            tokenDir = request.tokenDirectory;
            request.stageDirectory = null;
            request.tokenDirectory = null;
        }

        if (stageDir != null) {
            deleteRecursivelyNoFollow(stageDir);
        }

        if (tokenDir != null) {
            // File.delete removes only an empty directory; it never deletes sibling requests.
            tokenDir.delete();
        }
    }

    private static void schedulePreviousProcessCleanup(File cacheDir) {
        if (!STALE_CLEANUP_STARTED.compareAndSet(false, true)) {
            return;
        }

        File root = new File(cacheDir, STAGING_ROOT_NAME);
        CLEANUP_EXECUTOR.execute(() -> {
            if (!root.isDirectory() || Files.isSymbolicLink(root.toPath())) {
                return;
            }

            File[] children = root.listFiles();
            if (children == null) {
                return;
            }

            for (File child : children) {
                if (!PROCESS_SESSION_ID.equals(child.getName())) {
                    deleteRecursivelyNoFollow(child);
                }
            }
        });
    }

    private static void deleteRecursivelyNoFollow(File path) {
        if (path == null || !path.exists() && !Files.isSymbolicLink(path.toPath())) {
            return;
        }

        if (!Files.isSymbolicLink(path.toPath()) && path.isDirectory()) {
            File[] children = path.listFiles();
            if (children != null) {
                for (File child : children) {
                    deleteRecursivelyNoFollow(child);
                }
            }
        }

        path.delete();
    }

    private static void deleteFileQuietly(File file) {
        if (file != null) {
            file.delete();
        }
    }

    private static void publish(Request request, int status, String[] paths, String error) {
        synchronized (STATE_LOCK) {
            if (isCurrentLocked(request) && request.status == STATUS_PENDING) {
                request.status = status;
                request.paths = paths == null ? new String[0] : paths.clone();
                request.error = error;
            }
        }
    }

    private static boolean isCurrentLocked(Request request) {
        return !request.released && REQUESTS.get(request.token) == request;
    }

    private static boolean isCancelled(Request request) {
        synchronized (STATE_LOCK) {
            return request.cancelled || !isCurrentLocked(request);
        }
    }

    private static void checkCancelled(BooleanSupplier cancelled) throws InterruptedIOException {
        if (cancelled != null && cancelled.getAsBoolean()) {
            throw new InterruptedIOException("读取已取消。");
        }
    }

    private static boolean isValidToken(String token) {
        if (token == null || token.isEmpty() || token.length() > 128) {
            return false;
        }

        for (int index = 0; index < token.length(); index++) {
            char ch = token.charAt(index);
            boolean allowed = (ch >= 'a' && ch <= 'z')
                    || (ch >= 'A' && ch <= 'Z')
                    || (ch >= '0' && ch <= '9')
                    || ch == '-'
                    || ch == '_';
            if (!allowed) {
                return false;
            }
        }

        return true;
    }

    private static String fragmentTag(String token) {
        return OriginalSavePicker.class.getName() + ":" + token;
    }

    private static final class ContentResolverSafReader implements SafReader {
        private final ContentResolver resolver;

        ContentResolverSafReader(Context context) {
            this.resolver = context.getContentResolver();
        }

        @Override
        public DocumentMeta queryDocument(String uriString, CancellationSignal signal) throws IOException {
            Uri uri = parseContentUri(uriString);
            try (Cursor cursor = queryDocumentCursor(uri, signal)) {
                if (cursor == null || !cursor.moveToFirst()) {
                    throw new IOException("无法读取所选文件的元数据。");
                }

                String name = optionalString(cursor, OpenableColumns.DISPLAY_NAME);
                if (name == null || name.isEmpty()) {
                    name = fallbackDisplayName(uri);
                }

                long size = optionalLong(cursor, OpenableColumns.SIZE, -1L);
                String mime = optionalString(cursor, DocumentsContract.Document.COLUMN_MIME_TYPE);
                long flags = optionalLong(cursor, DocumentsContract.Document.COLUMN_FLAGS, 0L);
                return new DocumentMeta(null, name, mime, size, flags);
            }
        }

        @Override
        public DocumentMeta queryTreeRoot(String treeUriString, CancellationSignal signal) throws IOException {
            Uri treeUri = parseContentUri(treeUriString);
            if (!DocumentsContract.isTreeUri(treeUri)) {
                throw new IOException("所选路径不是有效的 SAF 文件夹。");
            }

            String rootId = DocumentsContract.getTreeDocumentId(treeUri);
            if (rootId == null || rootId.isEmpty()) {
                throw new IOException("无法识别所选文件夹标识。");
            }

            Uri rootDocUri = DocumentsContract.buildDocumentUriUsingTree(treeUri, rootId);
            try (Cursor cursor = queryCompleteCursor(rootDocUri, TREE_PROJECTION, signal,
                    () -> signal != null && signal.isCanceled())) {
                if (!cursor.moveToNext()) {
                    throw new IOException("无法读取所选文件夹信息。");
                }

                return readTreeEntry(cursor, rootId);
            }
        }

        @Override
        public List<DocumentMeta> listTreeChildren(String treeUriString, String parentDocId,
                int remainingBudget, CancellationSignal signal, BooleanSupplier cancelled) throws IOException {
            Uri treeUri = parseContentUri(treeUriString);
            Uri childrenUri = DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, parentDocId);
            List<DocumentMeta> entries = new ArrayList<>();
            try (Cursor cursor = queryCompleteCursor(childrenUri, TREE_PROJECTION, signal, cancelled)) {
                while (cursor.moveToNext()) {
                    checkCancelled(cancelled);
                    if (entries.size() >= remainingBudget) {
                        throw new IOException("文件夹中的条目数量过多，请直接选择存档所在子文件夹。");
                    }

                    entries.add(readTreeEntry(cursor, null));
                }
            }

            return entries;
        }

        @Override
        public InputStream openDocument(String uriString, CancellationSignal signal) throws IOException {
            Uri uri = parseContentUri(uriString);
            AssetFileDescriptor descriptor = resolver.openAssetFileDescriptor(uri, "r", signal);
            if (descriptor != null) {
                try {
                    return descriptor.createInputStream();
                } catch (IOException | RuntimeException exception) {
                    try {
                        descriptor.close();
                    } catch (IOException ignored) {
                    }

                    throw exception;
                }
            }

            InputStream stream = resolver.openInputStream(uri);
            if (stream == null) {
                throw new IOException("无法打开所选文件流。");
            }

            return stream;
        }

        @Override
        public String buildTreeChildUri(String treeUriString, String docId) {
            Uri treeUri = Uri.parse(treeUriString);
            return DocumentsContract.buildDocumentUriUsingTree(treeUri, docId).toString();
        }

        private Cursor queryDocumentCursor(Uri uri, CancellationSignal signal) throws IOException {
            try {
                return resolver.query(uri, DOCUMENT_PROJECTION, null, null, null, signal);
            } catch (IllegalArgumentException exception) {
                return resolver.query(uri, FALLBACK_DOCUMENT_PROJECTION, null, null, null, signal);
            }
        }

        private Cursor queryCompleteCursor(Uri uri, String[] projection, CancellationSignal signal,
                BooleanSupplier cancelled) throws IOException {
            for (int attempt = 0; attempt <= MAX_LOADING_RETRIES; attempt++) {
                checkCancelled(cancelled);
                Cursor cursor = resolver.query(uri, projection, null, null, null, signal);
                if (cursor == null) {
                    throw new IOException("文件提供方返回了空的目录结果。");
                }

                boolean retained = false;
                try {
                    Bundle extras = cursor.getExtras();
                    if (extras != null && extras.containsKey(DocumentsContract.EXTRA_ERROR)) {
                        String providerError = extras.getString(DocumentsContract.EXTRA_ERROR);
                        throw new IOException(providerError != null && !providerError.isEmpty()
                                ? providerError
                                : "文件提供方读取目录失败。");
                    }

                    boolean loading = extras != null && extras.getBoolean(DocumentsContract.EXTRA_LOADING, false);
                    if (!loading) {
                        retained = true;
                        return cursor;
                    }

                    if (attempt == MAX_LOADING_RETRIES) {
                        throw new IOException("云端文件夹仍在加载中，请稍后重试。");
                    }

                    waitForCursorUpdate(cursor, cancelled);
                } finally {
                    if (!retained) {
                        cursor.close();
                    }
                }
            }

            throw new IOException("云端文件夹仍在加载中，请稍后重试。");
        }

        private static void waitForCursorUpdate(Cursor cursor, BooleanSupplier cancelled) throws IOException {
            CountDownLatch latch = new CountDownLatch(1);
            ContentObserver observer = new ContentObserver(null) {
                @Override
                public void onChange(boolean selfChange) {
                    latch.countDown();
                }
            };
            cursor.registerContentObserver(observer);
            try {
                long deadline = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(LOADING_WAIT_TIMEOUT_MS);
                while (System.nanoTime() < deadline) {
                    checkCancelled(cancelled);
                    try {
                        if (latch.await(150L, TimeUnit.MILLISECONDS)) {
                            return;
                        }
                    } catch (InterruptedException exception) {
                        Thread.currentThread().interrupt();
                        throw new InterruptedIOException("读取已取消。");
                    }
                }
            } finally {
                try {
                    cursor.unregisterContentObserver(observer);
                } catch (RuntimeException ignored) {
                }
            }
        }

        private static DocumentMeta readTreeEntry(Cursor cursor, String fallbackId) {
            String id = optionalString(cursor, DocumentsContract.Document.COLUMN_DOCUMENT_ID);
            if ((id == null || id.isEmpty()) && fallbackId != null) {
                id = fallbackId;
            }

            String name = optionalString(cursor, DocumentsContract.Document.COLUMN_DISPLAY_NAME);
            String mime = optionalString(cursor, DocumentsContract.Document.COLUMN_MIME_TYPE);
            long size = optionalLong(cursor, DocumentsContract.Document.COLUMN_SIZE, -1L);
            long flags = optionalLong(cursor, DocumentsContract.Document.COLUMN_FLAGS, 0L);
            return new DocumentMeta(id, name, mime, size, flags);
        }

        private static Uri parseContentUri(String uriString) throws IOException {
            validateContentUriString(uriString);
            Uri uri = Uri.parse(uriString);
            if (!"content".equals(uri.getScheme()) || uri.getAuthority() == null || uri.getAuthority().isEmpty()) {
                throw new IOException("仅支持 Android SAF content:// 文档 URI。");
            }

            return uri;
        }

        private static String optionalString(Cursor cursor, String column) {
            int index = cursor.getColumnIndex(column);
            if (index < 0 || cursor.isNull(index)) {
                return null;
            }

            return cursor.getString(index);
        }

        private static long optionalLong(Cursor cursor, String column, long defaultValue) {
            int index = cursor.getColumnIndex(column);
            if (index < 0 || cursor.isNull(index)) {
                return defaultValue;
            }

            return cursor.getLong(index);
        }

        private static String fallbackDisplayName(Uri uri) {
            String segment = uri.getLastPathSegment();
            if (segment == null || segment.isEmpty()) {
                return null;
            }

            int slash = segment.lastIndexOf('/');
            int colon = segment.lastIndexOf(':');
            int split = Math.max(slash, colon);
            return split >= 0 ? segment.substring(split + 1) : segment;
        }
    }
}
