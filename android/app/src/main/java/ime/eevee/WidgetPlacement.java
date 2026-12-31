package ime.eevee;

import java.util.Arrays;
import java.util.Map;

import ime.eevee.HomeLayout.Cell;
import ime.eevee.HomeLayout.Widget;

/** One immutable preview per snapped rectangle. Coordinates in destinations are absolute grid indices. */
final class WidgetPlacement {
    // Destination indices use 0..11 for pages and one virtual page for the dock.
    private static final int DOCK = 12;
    final int page;
    final Widget target;
    final Map<Widget,Widget> moves;
    final int[] destinations;
    final int overflow;
    final int overflowPage;
    private final Widget original;
    private final Cell[] lifted;
    private final int from, drop;

    private WidgetPlacement(int page, Widget original, Widget target, Cell[] lifted, int from, int drop,
                            WidgetReflow flow, int[] destinations) {
        this.page = page;
        this.original = original;
        this.target = target;
        this.lifted = lifted;
        this.from = from;
        this.drop = drop;
        this.moves = flow.moves;
        this.destinations = destinations;
        int count = 0, other = -1;
        for (int to : destinations) {
            if (to < 0 || to / destinations.length == page) continue;
            int p = to / destinations.length;
            if (count++ == 0) other = p;
            else if (other != p) other = -1;
        }
        overflow = count;
        overflowPage = other;
    }

    static WidgetPlacement plan(HomeLayout layout, Widget source, Widget target) {
        if (target.page < 0 || target.page > layout.pages.size() || target.page >= 12
                || target.col < 0 || target.row < 0 || target.spanX < 1 || target.spanY < 1
                || target.col + target.spanX > layout.cols || target.row + target.spanY > layout.rows
                || !layout.widgets.contains(source)) return null;
        return plan(layout,target.page,source,target,null,-1,-1);
    }

    static WidgetPlacement icon(HomeLayout layout, Cell[] lifted, int from, int page, int drop) {
        if (page < 0 || page >= layout.pages.size() || drop < 0 || drop >= layout.cols*layout.rows
                || from < 0 || from >= lifted.length || lifted[from] == null
                || (lifted != layout.dock && !layout.pages.contains(lifted))) return null;
        return plan(layout,page,null,null,lifted,from,drop);
    }

    // Both types of drag reserve their destination before routing displaced cells.
    // Nothing in the saved layout or the host bindings changes until release.
    private static WidgetPlacement plan(HomeLayout layout, int page, Widget source, Widget target,
                                        Cell[] lifted, int from, int drop) {
        int columns = layout.cols, size = columns * layout.rows;
        WidgetReflow flow = new WidgetReflow(layout,page,source,lifted,from);
        if (!flow.reserve(target,drop)) return null;
        int[] slots = new int[size], destinations = new int[size];
        Arrays.fill(destinations, -1);
        Cell[] cells = page < layout.pages.size() ? layout.pages.get(page) : new Cell[size];
        for (int i = 0; i < size; i++) {
            boolean empty = cells[i] == null || (cells == lifted && i == from);
            slots[i] = (flow.busy[page] & (1L << i)) != 0 ? BLOCKED : empty ? FREE : i;
        }
        int[] queue = new int[size], parent = new int[size];
        int[] steps = {-columns, columns, -1, 1};
        for (int i = 0; i < size; i++) {
            if (cells[i] == null || (cells == lifted && i == from) || slots[i] != BLOCKED) continue;
            if (makeRoom(slots, i, columns, steps, queue, parent)) continue;
            int seat = overflowSeat(layout, source, page, flow.busy,lifted,from);
            if (seat < 0) return null;
            if (seat/size != DOCK) flow.busy[seat/size] |= 1L << (seat%size);
            destinations[i] = seat;
        }
        for (int i = 0; i < size; i++) {
            if (slots[i] >= 0) destinations[slots[i]] = page*size + i;
        }
        return new WidgetPlacement(page,source,target,lifted,from,drop,flow,destinations);
    }

    private static final int FREE = -1, BLOCKED = -2;

    // Slide a chain of neighbours one cell each, without crossing a fixed
    // widget. An isolated pocket can still take a displaced icon directly.
    private static boolean makeRoom(int[] slots, int start, int columns, int[] steps, int[] queue, int[] parent) {
        Arrays.fill(parent, -1);
        queue[0] = start;
        parent[start] = start;
        int tail = 1;
        for (int head = 0; head < tail; head++) {
            int at = queue[head];
            if (slots[at] == FREE) {
                while (parent[at] != start) {
                    slots[at] = slots[parent[at]];
                    at = parent[at];
                }
                slots[at] = start;
                return true;
            }
            for (int step : steps) {
                int next = at + step;
                if (next < 0 || next >= slots.length || slots[next] == BLOCKED || parent[next] >= 0) continue;
                if (Math.abs(step) == 1 && next/columns != at/columns) continue;
                parent[next] = at;
                queue[tail++] = next;
            }
        }
        int nearest = -1, distance = Integer.MAX_VALUE;
        for (int i = 0; i < slots.length; i++) {
            if (slots[i] != FREE) continue;
            int d = Math.abs(start%columns-i%columns) + Math.abs(start/columns-i/columns);
            if (d < distance) { nearest = i; distance = d; }
        }
        if (nearest < 0) return false;
        slots[nearest] = start;
        return true;
    }

    private static int overflowSeat(HomeLayout layout, Widget source, int page, long[] busy, Cell[] lifted, int from) {
        int size = layout.cols*layout.rows, count = layout.pages.size();
        // An icon dragged in from another page or the dock vacates exactly one seat.
        if (lifted == layout.dock) return DOCK*size+from;
        if (lifted != null) {
            int p = layout.pages.indexOf(lifted);
            if (p != page && (busy[p] & (1L << from)) == 0) return p*size+from;
        }
        if (source != null && source.page != page) {
            for (int y = source.row; y < source.row + source.spanY; y++)
                for (int x = source.col; x < source.col + source.spanX; x++) {
                    int i = y*layout.cols+x;
                    if ((busy[source.page] & (1L << i)) == 0) return source.page*size+i;
                }
        }
        long mask = (1L << size)-1;
        for (int step = 1; step < count; step++) {
            int p = (page+step)%count;
            long free = mask & ~busy[p];
            if (free != 0) return p*size + Long.numberOfTrailingZeros(free);
        }
        if (count < 12 && page != count && (mask & ~busy[count]) != 0)
            return count*size + Long.numberOfTrailingZeros(mask & ~busy[count]);
        return -1;
    }

    private static String where(int p, int count) {
        return p == DOCK ? "底栏" : p < 0 ? "其他页" : p == count ? "新页" : "第 " + (p+1) + " 页";
    }

    String hint(int count) {
        int out = 0, dest = -1;
        for (Widget w : moves.values()) if (w.page != page) {
            if (out++ == 0) dest = w.page;
            else if (w.page != dest) dest = -1;
        }
        if (out > 0) return out + " 个组件移到" + where(dest,count)
                + (overflow > 0 ? " · " + overflow + " 个图标换页" : "");
        if (overflow > 0) return overflow + " 个图标移到" + where(overflowPage,count);
        if (original != null && moves.size()==1) {
            Widget other = moves.values().iterator().next();
            if (other.page==original.page && other.col==original.col && other.row==original.row
                    && other.spanX==original.spanX && other.spanY==original.spanY) return "松开交换位置";
        }
        return "";
    }

    void apply(HomeLayout layout) {
        int size = destinations.length;
        int last = page;
        for (Widget w : moves.values()) last = Math.max(last, w.page);
        for (int to : destinations) if (to >= 0 && to/size != DOCK) last = Math.max(last, to/size);
        if (last == layout.pages.size()) layout.insertPage(last);
        Cell held = lifted == null ? null : lifted[from];
        if (lifted != null) lifted[from] = null;
        Cell[] cells = layout.pages.get(page);
        Cell[] old = cells.clone();
        Arrays.fill(cells, null);
        for (int i = 0; i < size; i++) {
            int to = destinations[i];
            if (to < 0) continue;
            Cell[] dest = to/size == DOCK ? layout.dock : layout.pages.get(to/size);
            dest[to%size] = old[i];
        }
        if (held != null) cells[drop] = held;
        layout.widgets.replaceAll(w -> w == original ? target : moves.getOrDefault(w,w));
    }
}
