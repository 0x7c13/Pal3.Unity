import com.jackil.pal3.DisplayRequestState;

/** Runs on an ordinary JVM; the receipt protocol has no Android dependencies. */
public final class DisplayRequestStateTest {
    private static int checks;

    private static void check(boolean result) {
        checks++;
        if (!result) {
            throw new AssertionError("check " + checks);
        }
    }

    public static void main(String[] args) {
        DisplayRequestState state = new DisplayRequestState();
        check(state.begin(1));
        check(state.receipt().generation == 0); // Posting is not application.
        state.complete(1, true, false);
        check(state.receipt().generation == 1);
        check(state.receipt().windowApplied);
        check(!state.receipt().surfaceApplied); // A missing surface remains incomplete.
        state.complete(1, true, true); // SurfaceCreated can finish the same request.
        check(state.receipt().surfaceApplied);
        check(state.begin(2));
        check(!state.isCurrent(1));
        check(!state.begin(1));
        state.complete(1, false, false); // An obsolete callback cannot overwrite a new request.
        check(state.receipt().windowApplied);
        state.complete(2, false, true); // Window failure does not hide a successful surface path.
        check(state.receipt().generation == 2);
        check(!state.receipt().windowApplied);
        check(state.receipt().surfaceApplied);
        check(state.begin(3)); // A failed request can be retried.
        state.complete(3, true, true);
        check(state.receipt().windowApplied && state.receipt().surfaceApplied);
        state.complete(3, true, false); // Surface destruction invalidates its receipt.
        check(!state.receipt().surfaceApplied);
        state.close();
        check(!state.begin(4));
        check(!state.isCurrent(3));
        state.complete(3, false, true);
        check(state.receipt().windowApplied && !state.receipt().surfaceApplied);
        System.out.println(checks + " receipt protocol checks passed");
    }
}
