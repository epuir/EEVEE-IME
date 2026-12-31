package ime.eevee;

import android.graphics.PointF;
import android.util.ArrayMap;
import android.util.ArraySet;
import android.view.View;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.LinearLayout;

import java.util.List;
import java.util.function.IntPredicate;

/** Temporary positions for a drag. The grid commits the path or placement on release. */
final class LauncherReorder {
    static final DecelerateInterpolator EASE = new DecelerateInterpolator(1.65f);
    private record Shift(float x, float y, int pageDirection) {}
    private static final Shift REST = new Shift(0,0,0);
    private final ArrayMap<View, Shift> shifts = new ArrayMap<>();
    private final ArraySet<View> touched = new ArraySet<>();
    private int[] path;

    // Pull immediate neighbours towards the hole. A row break never sends an
    // icon diagonally across the screen. Preserve deliberate gaps and widgets.
    static int[] route(int from, int to, int columns, IntPredicate occupied) {
        int dx = to % columns - from % columns, dy = to / columns - from / columns;
        int[] cells = new int[1 + Math.abs(dx) + Math.abs(dy)];
        cells[0] = from;
        for (int pass = 0; pass < 2; pass++) {
            int at = from;
            for (int i = 1; i < cells.length; i++) {
                boolean horizontal = pass == 0 ? i <= Math.abs(dx) : i > Math.abs(dy);
                at += horizontal ? Integer.signum(dx) : Integer.signum(dy) * columns;
                if (!occupied.test(at)) break;
                cells[i] = at;
                if (at == to) return cells;
            }
        }
        return new int[]{from, to};
    }

    static <T> void apply(List<T> cells, int offset, int[] path) {
        T held = cells.get(offset + path[0]);
        for (int i = 1; i < path.length; i++)
            cells.set(offset + path[i-1], cells.get(offset + path[i]));
        cells.set(offset + path[path.length-1], held);
    }

    int[] path() { return path; }

    // A quick release may arrive halfway through a slide. Rebuilding the grid
    // binds new views, so transfer the remaining distances by destination slot.
    PointF[] capture(LinearLayout[] tiles) {
        PointF[] offsets = new PointF[tiles.length];
        for (int i = 1; i < path.length; i++) {
            LinearLayout tile = tiles[path[i]], target = tiles[path[i-1]];
            View art = tile.getChildAt(0);
            offsets[path[i-1]] = new PointF(tile.getLeft() + art.getTranslationX() - target.getLeft(),
                    tile.getTop() + art.getTranslationY() - target.getTop());
        }
        return offsets;
    }

    // Preserve the last rendered centre and size even for empty cells, swaps
    // between pages, and a resize ending between two snap points.
    record Drop(float cx, float cy, float width, float height) {
        Drop(View ghost) {
            this(ghost.getX()+ghost.getWidth()*.5f,ghost.getY()+ghost.getHeight()*.5f,
                    ghost.getWidth()*ghost.getScaleX(),ghost.getHeight()*ghost.getScaleY());
        }
    }

    void landWidget(View tile, Drop drop) {
        FrameLayout.LayoutParams lp = (FrameLayout.LayoutParams)tile.getLayoutParams();
        tile.setTranslationX(drop.cx-lp.leftMargin-lp.width*.5f);
        tile.setTranslationY(drop.cy-lp.topMargin-lp.height*.5f);
        tile.setScaleX(drop.width/lp.width);
        tile.setScaleY(drop.height/lp.height);
        slide(tile,REST);
    }

    void landIcon(LinearLayout tile, Drop drop) {
        if (tile == null) return;
        if (!tile.isLaidOut()) {
            tile.addOnLayoutChangeListener(new View.OnLayoutChangeListener() {
                @Override public void onLayoutChange(View v,int l,int t,int r,int b,int ol,int ot,int or,int ob) {
                    v.removeOnLayoutChangeListener(this);
                    if (v.isAttachedToWindow()) settleIcon(tile,drop);
                }
            });
        } else settleIcon(tile,drop);
    }

    private void settleIcon(LinearLayout tile, Drop drop) {
        View art=tile.getChildAt(0);
        if (art.getWidth()==0 || art.getHeight()==0) return;
        float dx=drop.cx-tile.getLeft()-art.getLeft()-art.getWidth()*.5f;
        float dy=drop.cy-tile.getTop()-art.getTop()-art.getHeight()*.5f;
        artwork(tile,child -> { child.setTranslationX(dx); child.setTranslationY(dy); });
        art.setScaleX(drop.width/art.getWidth());
        art.setScaleY(drop.height/art.getHeight());
        slide(tile,REST);
    }

    void finish(LinearLayout[] tiles, PointF[] offsets) {
        if (tiles.length != offsets.length) return;
        for (int i = 0; i < tiles.length; i++) {
            LinearLayout tile = tiles[i];
            PointF offset = offsets[i];
            if (tile == null || offset == null || offset.equals(0,0)) continue;
            for (int j = 0; j < tile.getChildCount(); j++) {
                View child = tile.getChildAt(j);
                child.setTranslationX(offset.x);
                child.setTranslationY(offset.y);
            }
            slide(tile, REST);
        }
    }

    void preview(LinearLayout[] tiles, int from, int to, int columns, LinearLayout origin, int pageDirection) {
        ArrayMap<View, Shift> next = new ArrayMap<>();
        path = null;
        if (from >= 0) {
            path = route(from, to, columns, i -> tiles[i] != null);
            for (int i = 1; i < path.length; i++) {
                LinearLayout tile = tiles[path[i]];
                next.put(tile, toward(tile,tiles[path[i-1]],0));
            }
        } else {
            // A swap across the dock or another page has one displaced icon.
            next.put(tiles[to], toward(tiles[to],origin,pageDirection));
        }
        retarget(next);
    }

    private static Shift toward(View tile, View target, int pageDirection) {
        return new Shift(target.getLeft()-tile.getLeft() + (target.getWidth()-tile.getWidth())*.5f,
                target.getTop()-tile.getTop() + (target.getHeight()-tile.getHeight())*.5f, pageDirection);
    }

    // Destinations may be unoccupied or underneath the widget being lifted.
    // Use the same integer centres as populateHome, even on fractional grids.
    void previewWidget(FrameLayout sheet, LinearLayout[] tiles, WidgetPlacement plan, int columns, int width, int height) {
        path = null;
        ArrayMap<View, Shift> next = new ArrayMap<>();
        int rows = tiles.length / columns;
        for (int i=0; i<tiles.length; i++) {
            int to = plan.destinations[i];
            if (tiles[i] == null || to < 0 || to == plan.page*tiles.length+i) continue;
            int direction = Integer.compare(to/tiles.length, plan.page);
            int dst = to % tiles.length;
            int dx = (2*(dst%columns)+1)*width/(2*columns) - (2*(i%columns)+1)*width/(2*columns);
            int dy = (2*(dst/columns)+1)*height/(2*rows) - (2*(i/columns)+1)*height/(2*rows);
            next.put(tiles[i], new Shift(dx,dy,direction));
        }
        for (int i=0; i<sheet.getChildCount(); i++) {
            View tile = sheet.getChildAt(i);
            if (!(tile.getTag() instanceof HomeLayout.Widget w)) continue;
            HomeLayout.Widget dest = plan.moves.get(w);
            if (dest == null) continue;
            int dx = dest.col*width/columns - w.col*width/columns;
            int dy = dest.row*height/rows - w.row*height/rows;
            next.put(tile,new Shift(dx,dy,Integer.compare(dest.page,plan.page)));
        }
        retarget(next);
    }

    // Match the new host views by their destination widget after saveWorkspace
    // rebuilds the page. Rapid release should finish a slide without snapping.
    ArrayMap<HomeLayout.Widget,PointF> captureHosts(WidgetPlacement plan) {
        ArrayMap<HomeLayout.Widget,PointF> pending = new ArrayMap<>();
        for (int i=0; i<shifts.size(); i++) {
            View tile = shifts.keyAt(i);
            if (!(tile.getTag() instanceof HomeLayout.Widget w)) continue;
            Shift shift = shifts.valueAt(i);
            if (shift.pageDirection == 0) pending.put(plan.moves.get(w),
                    new PointF(tile.getTranslationX()-shift.x,tile.getTranslationY()-shift.y));
        }
        return pending;
    }

    void finishHosts(FrameLayout sheet, ArrayMap<HomeLayout.Widget,PointF> pending) {
        if (pending.isEmpty()) return;
        for (int i=0; i<sheet.getChildCount(); i++) {
            View tile = sheet.getChildAt(i);
            PointF offset = pending.get(tile.getTag());
            if (offset == null || offset.equals(0,0)) continue;
            tile.setTranslationX(offset.x);
            tile.setTranslationY(offset.y);
            slide(tile,REST);
        }
    }

    PointF[] captureWidget(LinearLayout[] tiles, WidgetPlacement plan) {
        PointF[] pending = new PointF[tiles.length];
        for (int i=0; i<tiles.length; i++) {
            if (tiles[i] == null || plan.destinations[i] < 0) continue;
            Shift shift = shifts.get(tiles[i]);
            if (shift == null || shift.pageDirection != 0) continue;
            View art = tiles[i].getChildAt(0);
            pending[plan.destinations[i] % tiles.length] =
                    new PointF(art.getTranslationX()-shift.x, art.getTranslationY()-shift.y);
        }
        return pending;
    }

    private void retarget(ArrayMap<View, Shift> next) {
        for (int i = 0; i < shifts.size(); i++) {
            View tile = shifts.keyAt(i);
            if (!next.containsKey(tile)) slide(tile, REST);
        }
        for (int i = 0; i < next.size(); i++) {
            View tile = next.keyAt(i);
            Shift target = next.valueAt(i);
            if (!target.equals(shifts.get(tile))) slide(tile, target);
        }
        shifts.clear();
        shifts.putAll(next);
    }

    // Desktop programs animate the tile itself. Move its artwork, badge and
    // caption together, leaving layout, hit testing and program transforms alone.
    private void slide(View tile, Shift shift) {
        touched.add(tile);
        float x = shift.pageDirection == 0 ? shift.x : shift.pageDirection * tile.getWidth() * .8f;
        float y = shift.pageDirection == 0 ? shift.y : 0;
        artwork(tile,child -> {
            double distance = Math.hypot(x-child.getTranslationX(),y-child.getTranslationY());
            long ms = 132 + Math.min(78,Math.round(46*distance/Math.max(1,tile.getWidth())));
            child.animate().translationX(x).translationY(y).scaleX(1).scaleY(1)
                    .alpha(shift.pageDirection == 0 ? 1 : 0).setDuration(ms).setInterpolator(EASE).start();
        });
    }

    private static void artwork(View tile, java.util.function.Consumer<View> action) {
        if (tile.getTag() instanceof HomeLayout.Widget) action.accept(tile);
        else {
            LinearLayout icon = (LinearLayout)tile;
            for (int i = 0; i < icon.getChildCount(); i++) action.accept(icon.getChildAt(i));
        }
    }

    void retreat() {
        for (int i = 0; i < shifts.size(); i++) slide(shifts.keyAt(i), REST);
        shifts.clear();
        path = null;
    }

    // A tile may still be on its way back when a sheet is recycled or the
    // gesture is cancelled. Stop every outstanding animator before reuse.
    void reset() {
        for (int t = 0; t < touched.size(); t++) {
            artwork(touched.valueAt(t),child -> {
                child.animate().cancel();
                child.setTranslationX(0);
                child.setTranslationY(0);
                child.setScaleX(1);
                child.setScaleY(1);
                child.setAlpha(1);
            });
        }
        touched.clear();
        shifts.clear();
        path = null;
    }
}
