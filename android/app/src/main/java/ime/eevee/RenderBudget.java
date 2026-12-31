package ime.eevee;

/** A scene can skip refreshes when the JS renderer or compositor falls behind.
 * Measure completed intervals, not the JS execution time alone. Never count an
 * idle heartbeat as a dropped frame. This doesn't slow the native gesture loop. */
final class RenderBudget {
    private int slow, stable;
    private float quality=1;

    float sample(long elapsedNs, boolean resting, boolean saving, boolean hot) {
        float cap=hot ? .5f : saving ? .75f : 1;
        if (quality>cap) quality=cap;
        if (resting || elapsedNs<=0 || elapsedNs>250_000_000L) {
            slow=stable=0;
        } else {
            slow=elapsedNs>25_000_000L ? slow+1 : Math.max(0,slow-1);
            stable=elapsedNs<21_000_000L ? stable+1 : 0;
            if (slow>=16 || stable>=180) {
                quality=Math.max(.5f, Math.min(cap,quality+(slow>=16 ? -.25f : .25f)));
                slow=stable=0;
            }
        }
        return quality;
    }
}
