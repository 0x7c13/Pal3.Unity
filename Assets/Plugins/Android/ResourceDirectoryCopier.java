// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

package com.jackil.pal3;

import android.content.ContentResolver;
import android.content.Context;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.DocumentsContract;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.InterruptedIOException;
import java.io.OutputStream;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.nio.file.StandardOpenOption;
import java.util.HashSet;
import java.util.Set;
import java.util.function.BooleanSupplier;

/** Checked, read-only SAF copy into a caller-owned, empty staging directory. */
public final class ResourceDirectoryCopier {
    private static final int MAX_DEPTH = 64;
    private static final int BUFFER_SIZE = 64 * 1024;
    private static final String[] PROJECTION = {
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_SIZE,
            DocumentsContract.Document.COLUMN_FLAGS
    };

    private final Context context;
    private final ContentResolver resolver;
    private volatile boolean cancelled;
    private boolean started;

    public ResourceDirectoryCopier(Context context) {
        if (context == null) {
            throw new IllegalArgumentException("Context must not be null");
        }

        Context application = context.getApplicationContext();
        this.context = application != null ? application : context;
        resolver = this.context.getContentResolver();
        if (resolver == null) {
            throw new IllegalArgumentException("ContentResolver must not be null");
        }
    }

    /** One request per instance; a retry requires a new copier and empty stage. */
    public void copy(String sourceUri, String destination) throws IOException {
        synchronized (this) {
            if (started) {
                throw new IOException("This copier has already been used");
            }

            started = true;
        }

        try {
            checkCancelled();
            if (sourceUri == null || destination == null) {
                throw new IOException("Source and staging directory are required");
            }

            Uri source = Uri.parse(sourceUri);
            if (!"content".equals(source.getScheme()) || source.getAuthority() == null
                    || source.getAuthority().isEmpty()) {
                throw new IOException("Source must be a SAF content URI");
            }

            boolean tree = DocumentsContract.isTreeUri(source);
            Uri document;
            if (DocumentsContract.isDocumentUri(context, source)) {
                document = source;
            } else if (tree) {
                document = DocumentsContract.buildDocumentUriUsingTree(
                        source, DocumentsContract.getTreeDocumentId(source));
            } else {
                throw new IOException("Source is not a SAF tree or document");
            }

            File stage = new File(destination);
            if (!stage.isAbsolute() || Files.isSymbolicLink(stage.toPath())
                    || !Files.isDirectory(stage.toPath(), LinkOption.NOFOLLOW_LINKS)) {
                throw new IOException("Staging directory must be an existing absolute directory");
            }

            stage = stage.getCanonicalFile();
            String[] existing = stage.list();
            if (existing == null || existing.length != 0) {
                throw new IOException("Staging directory must be readable and empty");
            }

            String rootId = DocumentsContract.getDocumentId(document);
            try (Cursor cursor = query(document)) {
                checkCancelled();
                requireCompleteCursor(cursor);
                if (!cursor.moveToNext()) {
                    throw new IOException("Source directory metadata is missing");
                }

                Entry root = readEntry(cursor);
                if (!rootId.equals(root.id) || !root.isDirectory()) {
                    throw new IOException("Source is not the requested SAF directory");
                }

                checkCancelled();
                if (cursor.moveToNext()) {
                    throw new IOException("Source metadata has multiple records");
                }

                requireCompleteCursor(cursor);
            }

            Set<String> directories = new HashSet<>();
            directories.add(rootId);
            Set<String> reservedNames = new HashSet<>();
            String stageName = stage.getName();
            reservedNames.add(stageName);
            if (stageName.endsWith(".importing")) {
                String targetName = stageName.substring(0, stageName.length() - ".importing".length());
                reservedNames.add(targetName + ".previous");
                reservedNames.add(targetName + ".import-ready");
            }

            copyDirectory(document, rootId, stage, tree, directories, reservedNames, 0);
            checkCancelled();
        } catch (RuntimeException exception) {
            // Provider/cursor failures must reach the transaction owner, not become an empty copy.
            throw new IOException("SAF resource copy failed", exception);
        }
    }

    /** Cooperative cancellation; a provider's blocked query/read can delay observation. */
    public void cancel() {
        cancelled = true;
    }

    private Cursor query(Uri uri) throws IOException {
        checkCancelled();
        Cursor cursor = resolver.query(uri, PROJECTION, null, null, null);
        if (cursor == null) {
            throw new IOException("Provider returned a null cursor: " + uri);
        }

        return cursor;
    }

    private void copyDirectory(Uri directory, String directoryId, File target, boolean tree,
            Set<String> directories, Set<String> reservedNames, int depth) throws IOException {
        checkCancelled();
        Uri children = tree
                ? DocumentsContract.buildChildDocumentsUriUsingTree(directory, directoryId)
                : DocumentsContract.buildChildDocumentsUri(directory.getAuthority(), directoryId);
        Set<String> names = new HashSet<>();
        try (Cursor cursor = query(children)) {
            requireCompleteCursor(cursor);
            while (true) {
                checkCancelled();
                if (!cursor.moveToNext()) {
                    break;
                }

                Entry entry = readEntry(cursor);
                validateName(entry.name);
                if (reservedNames.contains(entry.name)) {
                    throw new IOException("Source contains an import staging or recovery entry: " + entry.name);
                }

                if (!names.add(entry.name)) {
                    throw new IOException("Duplicate document name: " + entry.name);
                }

                int childDepth = depth + 1;
                if (childDepth > MAX_DEPTH) {
                    throw new IOException("SAF directory nesting exceeds " + MAX_DEPTH);
                }

                File child = new File(target, entry.name);
                if (!target.equals(child.getCanonicalFile().getParentFile())) {
                    throw new IOException("Document escapes its staging directory");
                }

                Uri childUri = tree
                        ? DocumentsContract.buildDocumentUriUsingTree(directory, entry.id)
                        : DocumentsContract.buildDocumentUri(directory.getAuthority(), entry.id);
                checkCancelled();
                if (entry.isDirectory()) {
                    if (!directories.add(entry.id)) {
                        throw new IOException("Repeated or cyclic SAF directory: " + entry.id);
                    }

                    if (!child.mkdir()) {
                        throw new IOException("Cannot create new staging directory: " + child);
                    }

                    copyDirectory(childUri, entry.id, child, tree, directories, reservedNames, childDepth);
                } else {
                    copyFile(childUri, child, entry.size);
                }
            }

            requireCompleteCursor(cursor);
        }
    }

    private void copyFile(Uri source, File target, long expectedSize) throws IOException {
        checkCancelled();
        InputStream opened = resolver.openInputStream(source);
        if (opened == null) {
            throw new IOException("Provider returned a null stream: " + source);
        }

        // CREATE_NEW is atomic and refuses existing files/symlinks; failures leave only owned stage data.
        try (InputStream input = opened;
                OutputStream output = Files.newOutputStream(target.toPath(),
                        StandardOpenOption.CREATE_NEW, StandardOpenOption.WRITE)) {
            copyStream(input, output, expectedSize, () -> cancelled);
        }

        checkCancelled();
    }

    private static long copyStream(InputStream input, OutputStream output, long expectedSize,
            BooleanSupplier cancellation) throws IOException {
        byte[] buffer = new byte[BUFFER_SIZE];
        long copied = 0;
        while (true) {
            checkCancelled(cancellation);
            int count = input.read(buffer);
            checkCancelled(cancellation);
            if (count == -1) {
                break;
            }

            if (count <= 0 || count > buffer.length) {
                throw new IOException("Source stream did not make valid progress");
            }

            if (copied > Long.MAX_VALUE - count) {
                throw new IOException("Source byte count overflow");
            }

            copied += count;
            if (expectedSize >= 0 && copied > expectedSize) {
                throw new IOException("Source exceeds its advertised size");
            }

            output.write(buffer, 0, count);
            checkCancelled(cancellation);
        }

        if (expectedSize >= 0 && copied != expectedSize) {
            throw new IOException("Source byte count differs from its advertised size");
        }

        output.flush();
        checkCancelled(cancellation);
        return copied;
    }

    private static Entry readEntry(Cursor cursor) throws IOException {
        String id = requiredString(cursor, DocumentsContract.Document.COLUMN_DOCUMENT_ID);
        String name = requiredString(cursor, DocumentsContract.Document.COLUMN_DISPLAY_NAME);
        String mime = requiredString(cursor, DocumentsContract.Document.COLUMN_MIME_TYPE);
        int flagsColumn = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_FLAGS);
        if (flagsColumn >= 0 && !cursor.isNull(flagsColumn)
                && (cursor.getLong(flagsColumn) & DocumentsContract.Document.FLAG_PARTIAL) != 0) {
            throw new IOException("Source document is partial: " + name);
        }

        int sizeColumn = cursor.getColumnIndex(DocumentsContract.Document.COLUMN_SIZE);
        long size = sizeColumn >= 0 && !cursor.isNull(sizeColumn) ? cursor.getLong(sizeColumn) : -1;
        return new Entry(id, name, mime, size);
    }

    private static void requireCompleteCursor(Cursor cursor) throws IOException {
        Bundle extras = cursor.getExtras();
        if (extras != null && (extras.getBoolean(DocumentsContract.EXTRA_LOADING, false)
                || extras.containsKey(DocumentsContract.EXTRA_ERROR))) {
            throw new IOException("Provider returned an incomplete or failed directory listing");
        }
    }

    private static String requiredString(Cursor cursor, String column) throws IOException {
        int index = cursor.getColumnIndex(column);
        if (index < 0 || cursor.isNull(index)) {
            throw new IOException("Required document metadata is missing: " + column);
        }

        String value = cursor.getString(index);
        if (value == null || value.isEmpty()) {
            throw new IOException("Required document metadata is empty: " + column);
        }

        return value;
    }

    private static void validateName(String name) throws IOException {
        if (name.trim().isEmpty() || ".".equals(name) || "..".equals(name)) {
            throw new IOException("Invalid document name");
        }

        for (int index = 0; index < name.length(); index++) {
            char character = name.charAt(index);
            if (character == '/' || character == '\\' || Character.isISOControl(character)) {
                throw new IOException("Unsafe document name");
            }
        }
    }

    private void checkCancelled() throws InterruptedIOException {
        if (cancelled) {
            throw new InterruptedIOException("Resource copy was cancelled");
        }
    }

    private static void checkCancelled(BooleanSupplier cancellation) throws InterruptedIOException {
        if (cancellation.getAsBoolean()) {
            throw new InterruptedIOException("Resource copy was cancelled");
        }
    }

    private static final class Entry {
        final String id;
        final String name;
        final String mime;
        final long size;

        Entry(String id, String name, String mime, long size) {
            this.id = id;
            this.name = name;
            this.mime = mime;
            this.size = size;
        }

        boolean isDirectory() {
            return DocumentsContract.Document.MIME_TYPE_DIR.equals(mime);
        }
    }
}
