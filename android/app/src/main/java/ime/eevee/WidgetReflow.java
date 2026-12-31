package ime.eevee;

import java.util.ArrayList;
import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.Map;

import ime.eevee.HomeLayout.Cell;
import ime.eevee.HomeLayout.Widget;

/** Place whole widgets before routing individual icons. A page has at most 6 x 8 cells. */
final class WidgetReflow {
    final Map<Widget,Widget> moves = new LinkedHashMap<>();
    // On the destination page icons are movable. On other pages only vacant cells
    // (including the lifted item) may be used, so no unseen page needs rearranging.
    final long[] busy = new long[12];
    private final int cols, rows, page, count;
    private final Widget source;
    private final ArrayList<Widget> local = new ArrayList<>();
    private final long icons;
    private int budget;

    WidgetReflow(HomeLayout layout, int page, Widget source, Cell[] lifted, int index) {
        cols = layout.cols;
        rows = layout.rows;
        count = layout.pages.size();
        this.page = page;
        this.source = source;
        for (int p=0; p<count; p++) {
            Cell[] cells = layout.pages.get(p);
            for (int i=0; i<cells.length; i++) {
                if (cells[i] != null && !(cells == lifted && i == index)) busy[p] |= 1L << i;
            }
        }
        icons = busy[page];
        busy[page] = 0;
        for (Widget w : layout.widgets) {
            if (w == source) continue;
            if (w.page == page) local.add(w);
            else busy[w.page] |= mask(w);
        }
    }

    private long mask(Widget w) {
        return mask(w.col,w.row,w.spanX,w.spanY);
    }

    private long mask(int x, int y, int width, int height) {
        long line = ((1L << width)-1) << (y*cols+x), result = 0;
        for (int i=0; i<height; i++, line <<= cols) result |= line;
        return result;
    }

    boolean reserve(Widget target, int cell) {
        long area = target == null ? 1L << cell : mask(target);
        long fixed = area;
        ArrayList<Widget> bumped = new ArrayList<>();
        for (Widget w : local) {
            if ((area & mask(w)) == 0) fixed |= mask(w);
            else bumped.add(w);
        }
        if (bumped.isEmpty()) { busy[page] = fixed; return true; }

        // Dropping squarely on an equally sized widget exchanges the two,
        // even across pages. A partial overlap should only nudge neighbours.
        Widget first = bumped.get(0);
        if (source != null && source.spanX == first.spanX && source.spanY == first.spanY
                && area == mask(first)) {
            moves.put(first,first.moved(source.page,source.col,source.row));
            busy[page] = fixed;
            busy[source.page] |= mask(source);
            return true;
        }

        // First leave every untouched widget in place. On a fragmented page
        // a short chain of moves may open an otherwise unavailable rectangle.
        if (pack(bumped,fixed) || (local.size() > bumped.size() && pack(local,area))) return true;

        // No local fit. Keep as many neighbours on this page as possible,
        // then use a vacant rectangle on the source page, another page or a new one.
        busy[page] = fixed;
        for (Widget w : bumped) {
            boolean placed = false;
            for (Candidate c : candidates(w)) {
                if ((busy[page] & c.bits) != 0) continue;
                moves.put(w,w.moved(page,c.x,c.y));
                busy[page] |= c.bits;
                placed = true;
                break;
            }
            if (!placed && !relocate(w)) return false;
        }
        return true;
    }

    private boolean relocate(Widget w) {
        int preferred = source == null ? -1 : source.page;
        if (preferred >= 0 && preferred != page && seat(w,preferred)) return true;
        for (int p=0; p<=count && p<busy.length; p++)
            if (p != page && p != preferred && seat(w,p)) return true;
        return false;
    }

    private boolean seat(Widget w, int p) {
        for (int y=0; y<=rows-w.spanY; y++) for (int x=0; x<=cols-w.spanX; x++) {
            long bits = mask(x,y,w.spanX,w.spanY);
            if ((bits & busy[p]) != 0) continue;
            busy[p] |= bits;
            moves.put(w,w.moved(p,x,y));
            return true;
        }
        return false;
    }

    private record Candidate(int x,int y,long bits,int cost) {}

    private ArrayList<Candidate> candidates(Widget w) {
        ArrayList<Candidate> options = new ArrayList<>();
        for (int y=0; y<=rows-w.spanY; y++) for (int x=0; x<=cols-w.spanX; x++) {
            long bits = mask(x,y,w.spanX,w.spanY);
            int cost = Math.abs(x-w.col)+Math.abs(y-w.row) + 2*Long.bitCount(bits & icons);
            options.add(new Candidate(x,y,bits,cost));
        }
        options.sort(Comparator.comparingInt(Candidate::cost));
        return options;
    }

    private boolean pack(ArrayList<Widget> items, long fixed) {
        int free = rows*cols-Long.bitCount(fixed);
        for (Widget w : items) free -= w.spanX*w.spanY;
        if (free < 0) return false;
        items.sort(Comparator.comparingInt(w -> -w.spanX*w.spanY));
        ArrayList<ArrayList<Candidate>> choices = new ArrayList<>();
        for (Widget w : items) choices.add(candidates(w));
        // Bound work on the UI thread even for many interlocking widgets.
        budget = 6000;
        return place(items,choices,0,fixed);
    }

    private boolean place(ArrayList<Widget> items, ArrayList<ArrayList<Candidate>> choices, int i, long taken) {
        if (i == items.size()) { busy[page] = taken; return true; }
        Widget w = items.get(i);
        for (Candidate c : choices.get(i)) {
            if (--budget < 0) return false;
            if ((taken & c.bits) != 0) continue;
            if (!place(items,choices,i+1,taken | c.bits)) continue;
            if (w.col != c.x || w.row != c.y) moves.put(w,w.moved(page,c.x,c.y));
            return true;
        }
        return false;
    }
}
