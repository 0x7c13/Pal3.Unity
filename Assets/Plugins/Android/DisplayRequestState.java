// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

package com.jackil.pal3;

/** Receipts are independent from posting a UI operation, and ignore stale generations. */
public final class DisplayRequestState {
    private int generation;
    private int completedGeneration;
    private boolean windowApplied;
    private boolean surfaceApplied;
    private boolean closed;

    public synchronized boolean begin(int next) {
        if (closed || next <= generation) {
            return false;
        }
        generation = next;
        return true;
    }

    public synchronized boolean isCurrent(int value) {
        return !closed && value == generation;
    }

    public synchronized void complete(int value, boolean window, boolean surface) {
        if (!isCurrent(value)) {
            return;
        }
        completedGeneration = value;
        windowApplied = window;
        surfaceApplied = surface;
    }

    public synchronized Receipt receipt() {
        return new Receipt(completedGeneration, windowApplied, surfaceApplied);
    }

    public synchronized void close() {
        closed = true;
    }

    public static final class Receipt {
        public final int generation;
        public final boolean windowApplied;
        public final boolean surfaceApplied;

        private Receipt(int generation, boolean windowApplied, boolean surfaceApplied) {
            this.generation = generation;
            this.windowApplied = windowApplied;
            this.surfaceApplied = surfaceApplied;
        }
    }
}
