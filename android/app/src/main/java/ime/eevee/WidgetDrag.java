package ime.eevee;

import android.graphics.drawable.GradientDrawable;
import android.view.View;

import ime.eevee.HomeLayout.Widget;

/** Finger-relative widget geometry. Only the preview moves between grid boundaries. */
final class WidgetDrag {
    private final Widget source;
    private final int edges, gap;
    private final float startX, startY;
    private int across, down;
    private Widget snapped;
    private String hint;
    WidgetPlacement placement;

    WidgetDrag(Widget source, int edges, int gap, float x, float y) {
        this.source = source;
        this.edges = edges;
        this.gap = gap;
        startX = x;
        startY = y;
    }

    boolean resizing() { return edges != 0; }

    void clear() {
        snapped = null;
        placement = null;
    }

    private static int snap(float cells, int last) {
        return Math.abs(cells-last) < .56f ? last : Math.round(cells);
    }

    void follow(View ghost, float x, float y, int width, int top, int height, int cols, int rows) {
        float dx = x-startX, dy = y-startY;
        float cellW = width/(float)cols, cellH = height/(float)rows;
        float left = source.col*cellW, right = (source.col+source.spanX)*cellW;
        float up = top + source.row*cellH, bottom = top + (source.row+source.spanY)*cellH;
        if (resizing()) {
            if ((edges & WidgetFrame.LEFT) != 0) left = Math.max(0,Math.min(left+dx,right-cellW));
            if ((edges & WidgetFrame.RIGHT) != 0) right = Math.min(width,Math.max(right+dx,left+cellW));
            if ((edges & WidgetFrame.TOP) != 0) up = Math.max(top,Math.min(up+dy,bottom-cellH));
            if ((edges & WidgetFrame.BOTTOM) != 0) bottom = Math.min(top+height,Math.max(bottom+dy,up+cellH));
            ghost.layout(0,0,Math.max(1,Math.round(right-left)-2*gap),Math.max(1,Math.round(bottom-up)-2*gap));
        } else {
            left = Math.max(0, Math.min(width-(right-left),left+dx));
            up = Math.max(0, Math.min(top+height-(bottom-up),up+dy));
        }
        ghost.setX(left+gap);
        ghost.setY(up+gap);
    }

    // Called even on a stationary finger when an adjacent sheet lands.
    boolean update(HomeLayout layout, int page, float x, float y, int width, int top, int height, View landing) {
        int dx = snap((x-startX)*layout.cols/width, across);
        int dy = snap((y-startY)*layout.rows/height, down);
        if (snapped != null && snapped.page == page && dx == across && dy == down) return false;
        across = dx;
        down = dy;
        Widget next = resizing() ? WidgetFrame.resize(source,edges,dx,dy,layout.cols,layout.rows)
                : source.moved(page,Math.max(0,Math.min(layout.cols-source.spanX,source.col+dx)),
                        Math.max(0,Math.min(layout.rows-source.spanY,source.row+dy)));
        if (snapped != null && snapped.page == next.page && snapped.col == next.col && snapped.row == next.row
                && snapped.spanX == next.spanX && snapped.spanY == next.spanY) return false;
        snapped = next;
        placement = WidgetPlacement.plan(layout, source, next);
        hint = describe(layout);
        GradientDrawable marker=(GradientDrawable)landing.getBackground();
        marker.setColor(placement == null ? 0x44ff675d : 0x14ffffff);
        marker.setStroke(Math.max(1,gap/4),placement == null ? 0xffff8075 : resizing() ? 0xcaffffff : 0);
        landing.setVisibility(View.VISIBLE);
        landing.layout(next.col*width/layout.cols+gap/2, top+next.row*height/layout.rows+gap/2,
                (next.col+next.spanX)*width/layout.cols-gap/2, top+(next.row+next.spanY)*height/layout.rows-gap/2);
        return true;
    }

    String hint() { return hint; }

    private String describe(HomeLayout layout) {
        if (placement == null) return "无法放置 · 松开取消";
        String size = resizing() ? snapped.spanX + " × " + snapped.spanY + " · " : "";
        String hint = placement.hint(layout.pages.size());
        if (!hint.isEmpty()) return size + hint;
        return resizing() ? size + "松开保存" : "";
    }
}
