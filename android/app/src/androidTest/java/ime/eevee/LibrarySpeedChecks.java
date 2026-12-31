package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.os.Debug;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;

import java.lang.reflect.Field;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/** Run only on a disposable test profile. All fixture documents and states are removed afterward. */
final class LibrarySpeedChecks {
    private static int buttons(View v,String name) {
        CharSequence label=v.getContentDescription();
        int n=label!=null && label.toString().startsWith(name)?1:0;
        if (v instanceof ViewGroup group) for(int i=0;i<group.getChildCount();i++) n+=buttons(group.getChildAt(i),name);
        return n;
    }

    static String run(Instrumentation t) throws Exception {
        Context c=t.getTargetContext();
        String key="BenchLib"+java.util.UUID.randomUUID().toString().substring(0,5);
        List<String> ids=new ArrayList<>();
        String body=String.join("",Collections.nCopies(1024,"/*0123456789abcdef0123456789abcdef0123456789abcdef0123456789*/\n"));
        long[] list=new long[4], actions=new long[5];
        int[] shown={0}, exact={0};
        TerminalActivity ui=null;
        try {
            for(int i=0;i<36;i++) {
                String src="<html><title>"+key+(100+i)+"</title><body><script>\n"+body+"</script></body></html>";
                ids.add(CodeBook.create(c,src));
            }
            for (int i=0;i<list.length;i++) {
                long begin=Debug.threadCpuTimeNanos();
                List<TerminalWorks.Item> items=TerminalWorks.list(c,TerminalWorks.ALL);
                list[i]=(Debug.threadCpuTimeNanos()-begin)/1000;
                if (items.size()<ids.size()) throw new AssertionError("lost entries");
            }
            ui=(TerminalActivity)t.startActivitySync(new Intent(c,TerminalActivity.class)
                    .putExtra(TerminalActivity.OPEN_WORKS,true).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            Field shelfField=TerminalActivity.class.getDeclaredField("shelf");
            shelfField.setAccessible(true);
            TerminalShelf shelf=(TerminalShelf)shelfField.get(ui);
            Field input=TerminalShelf.class.getDeclaredField("search");
            input.setAccessible(true);
            EditText filter=(EditText)input.get(shelf);
            long limit=SystemClock.uptimeMillis()+9000;
            do {
                t.runOnMainSync(()->shown[0]=buttons(shelf.root,"管理"+key));
                if (shown[0]>0) break;
                SystemClock.sleep(35);
            } while(SystemClock.uptimeMillis()<limit);
            if(shown[0]==0)throw new AssertionError("missing library");
            int index=0;
            for(String query:new String[]{"B","Be","Bench","BenchLib",key+"100"}) {
                int turn=index++;
                t.runOnMainSync(()->{
                    long begin=Debug.threadCpuTimeNanos();
                    filter.setText(query);
                    actions[turn]=(Debug.threadCpuTimeNanos()-begin)/1000;
                });
                t.waitForIdleSync();
            }
            t.runOnMainSync(()->exact[0]=buttons(shelf.root,"管理"+key+"100"));
            if(exact[0]!=1)throw new AssertionError("search did not include last work");
            TerminalActivity page=ui;
            t.runOnMainSync(()->filter.setText(key));
            for(int i=0;i<16;i++) {
                t.waitForIdleSync();
                t.runOnMainSync(()->{
                    page.scroll.scrollTo(0,shelf.root.getHeight());
                    exact[0]=buttons(shelf.root,"管理"+key);
                });
                if (exact[0]==ids.size()) break;
                SystemClock.sleep(60);
            }
            if (exact[0]!=ids.size()) throw new AssertionError("stalled at row "+exact[0]+" vs "+ids.size()
                    +", shown="+shelf.root.isShown()+", root="+shelf.root.getHeight()+", scroll="+page.scroll.getHeight()
                    +", y="+page.scroll.getScrollY()+", layout="+shelf.root.isLayoutRequested()
                    +", content="+page.scroll.getChildAt(0).getHeight()+", match="+filter.getText().length());
            Field controls=TerminalShelf.class.getDeclaredField("tabs");
            controls.setAccessible(true);
            android.widget.Button[] tabs=(android.widget.Button[])controls.get(shelf);
            CodeBook.favorite(c,ids.get(0),true);
            t.runOnMainSync(()->{
                tabs[2].performClick();
                tabs[1].performClick();
                tabs[0].performClick();
                tabs[2].performClick();
            });
            limit=SystemClock.uptimeMillis()+4500;
            do {
                t.runOnMainSync(()->exact[0]=buttons(shelf.root,"管理"+key));
                if (exact[0]==1) break;
                SystemClock.sleep(40);
            } while(SystemClock.uptimeMillis()<limit);
            if(exact[0]!=1)throw new AssertionError("stale favorite category");
            return String.format(Locale.ROOT,"PASS shelf %dx%d chars, listCpuUs=%s searchCpuUs=%s firstRows=%d",
                    ids.size(),body.length(),Arrays.toString(list),Arrays.toString(actions),shown[0]);
        } finally {
            TerminalActivity close=ui;
            if(close!=null)t.runOnMainSync(close::finish);
            for(String id:ids)t.runOnMainSync(()->CodeBook.delete(c,id));
            if(!c.getSharedPreferences("code_works_v1",0).edit().commit())throw new AssertionError("cleanup flush");
        }
    }
}
