// Copyright (c) 2026. See LICENSE in the project root.
package com.jackil.pal3;

/** Selects a display rate without inventing a mode or changing resolution. */
public final class RefreshRateModePolicy {
    private RefreshRateModePolicy() { }

    public static int choose(float[] rates, int targetFps) {
        if (targetFps <= 0) return -1;
        int best = -1;
        int bestTier = Integer.MAX_VALUE;
        for (int i = 0; i < rates.length; i++) {
            float rate = rates[i];
            if (Float.isNaN(rate) || Float.isInfinite(rate) || rate <= 0) continue;
            boolean sufficient = rate + 0.5f >= targetFps;
            float multiple = rate / targetFps;
            boolean evenlyPaced = Math.abs(multiple - Math.round(multiple)) < 0.015f;
            int tier = sufficient ? (evenlyPaced ? 0 : 1) : 2;
            if (best < 0 || tier < bestTier || (tier == bestTier &&
                    (tier == 2 ? rate > rates[best] : rate < rates[best]))) {
                best = i;
                bestTier = tier;
            }
        }
        return best;
    }
}
