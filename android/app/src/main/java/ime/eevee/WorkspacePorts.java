package ime.eevee;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.CancellationSignal;
import android.os.Handler;
import android.os.Looper;
import android.provider.DocumentsContract;

import org.json.JSONException;
import org.json.JSONObject;

/** Only an explicit selection opens a session. No broad storage permission or persistent grants. */
final class WorkspacePorts implements DeviceChannel {
    interface Task {Object run(CancellationSignal signal) throws Exception;}
    private static int nextCode=7300;
    private final CodeRunActivity ui;
    private final Events events;
    private final Handler main=new Handler(Looper.getMainLooper());
    private WorkspacePortTree tree;
    private WorkspacePortAgenda agenda;
    private Job pending;
    private boolean closed,paused;

    WorkspacePorts(CodeRunActivity ui,Events events) {
        this.ui=ui;
        this.events=events;
    }

    private final class Job {
        final Result reply;
        final CancellationSignal signal=new CancellationSignal();
        final String op;
        int picker,days;
        Prompt dialog;
        Runnable onResume;
        Thread worker;
        final Runnable timer=()->abort("操作超时，请检查文件或日历服务");
        Job(String op,Result reply) {this.op=op;this.reply=reply;}

        void finish(Object value,String error) {
            if (pending!=this) return;
            pending=null;
            main.removeCallbacks(timer);
            if (dialog!=null && dialog.isShowing()) dialog.dismiss();
            if (!closed) reply.finish(value,error);
        }
        void abort(String reason) {
            if (pending!=this) return;
            signal.cancel();
            if (worker!=null) {
                worker.interrupt();
                if (op.equals("directory")) tree=null;
            }
            finish(null,reason);
        }
        void foreground(Runnable work) {
            if (pending!=this || closed) return;
            if (paused || !ui.hasWindowFocus()) {onResume=work;return;}
            onResume=null;
            try {work.run();}
            catch (RuntimeException failure) {finish(null,"操作未完成，请检查系统授权");}
        }
        void run(Task task,String error,java.util.function.Consumer<Object> completed) {
            worker=new Thread(()->{
                try {
                    signal.throwIfCanceled();
                    Object value=task.run(signal);
                    main.post(()->{
                        worker=null;
                        foreground(()->{
                            completed.accept(value);
                            finish(value,null);
                        });
                    });
                } catch (Exception failed) {
                    String reason=failed instanceof IllegalArgumentException && failed.getMessage()!=null &&
                            failed.getMessage().startsWith("文件或目录已变化") ? failed.getMessage() : error;
                    main.post(()->finish(null,reason));
                }
            },"eevee-workspace");
            main.postDelayed(timer,30000);
            worker.start();
        }
        void confirm(String title,String message,String label,Runnable accepted) {
            dialog=new Prompt.Builder(ui).setTitle(title).setMessage(message)
                    .setOnCancelListener(d->finish(null,"已取消"))
                    .setNegativeButton("取消",(d,w)->finish(null,"已取消"))
                    .setPositiveButton(label,(d,w)->{
                        if (pending!=this || paused || closed) return;
                        try {accepted.run();}
                        catch (RuntimeException unavailable) {finish(null,"无法启动操作，请检查系统设置");}
                    }).show();
            dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            MiniService.protect(dialog);
        }
        int pickerCode() {
            if (nextCode>7399) nextCode=7300;
            return picker=nextCode++;
        }
    }

    @Override public void request(String op,JSONObject args,boolean tapped,Result reply) {
        if (closed || paused || ui.isFinishing() || ui.isDestroyed()) {
            reply.finish(null,"请回到当前作品后再操作");return;
        }
        String action=args.optString("action");
        if ("close".equals(action)) {
            if (pending!=null && op.equals(pending.op)) pending.abort("已关闭访问");
            if ("directory".equals(op)) tree=null;
            else closeAgenda();
            reply.finish(true,null);
            return;
        }
        if (pending!=null) {reply.finish(null,"请先完成当前文件或日历操作");return;}
        if (!tapped && !"list".equals(action)) {reply.finish(null,"请直接点击作品中的按钮发起操作");return;}
        Job job=pending=new Job(op,reply);
        try {
            if ("directory".equals(op)) directory(job,action,args);
            else calendar(job,action,args);
        } catch (IllegalArgumentException invalid) {job.finish(null,invalid.getMessage());}
        catch (RuntimeException unavailable) {job.finish(null,"没有可用的文件选择器或日历应用");}
    }

    private void directory(Job job,String action,JSONObject args) {
        if (action.equals("open")) {
            Intent pick=new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).addFlags(
                    Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            ui.startActivityForResult(pick,job.pickerCode());
            return;
        }
        if (tree==null) {job.finish(null,"请先选择一个文件夹");return;}
        WorkspacePortTree.Plan plan=tree.plan(action,args);
        Runnable run=()->job.run(plan.task(),plan.failure(),value->{
            if (plan.title()!=null && value instanceof JSONObject node)
                directoryEvent(action,node.optString("id"));
        });
        if (plan.title()==null) run.run();
        else job.confirm(plan.title(),plan.review(),switch(action) {
            case "read" -> "本次读取";
            case "write" -> args.has("id") ? "确认覆盖" : "确认写入";
            case "mkdir" -> "新建";
            case "move" -> "移动";
            default -> "改名";
        },run);
    }

    private void directoryEvent(String action,String id) {
        try {events.emit("directory",new JSONObject().put("action",action).put("id",id));}
        catch (JSONException ignored) { }
    }

    private void calendar(Job job,String action,JSONObject args) {
        switch(action) {
            case "open" -> {
                job.days=WorkspacePortAgenda.window(args,7);
                job.confirm("允许当前作品读取日程？",
                        "本次运行可读取未来 "+job.days+" 天内最多 100 条日程的标题、起止时间和全天标记。仅在前台监听日程变化及开始时间，不提供位置、备注或参与人。",
                        "本次允许",()->{
                            if (ui.checkSelfPermission(Manifest.permission.READ_CALENDAR)==PackageManager.PERMISSION_GRANTED)
                                connectCalendar(job);
                            else ui.requestPermissions(new String[]{Manifest.permission.READ_CALENDAR},job.pickerCode());
                        });
            }
            case "list" -> {
                WorkspacePortAgenda current=agenda;
                if (current==null || !current.granted()) {job.finish(null,"请先授权当前作品读取日程");return;}
                int days=current.range(args);
                job.run(signal->current.query(days,signal),"无法读取日程",value->{});
            }
            case "add" -> {
                Intent editor=WorkspacePortAgenda.editor(args);
                ui.startActivityForResult(editor,job.pickerCode());
            }
            default -> job.finish(null,"不支持的日历操作");
        }
    }

    private void connectCalendar(Job job) {
        WorkspacePortAgenda next=new WorkspacePortAgenda(ui,job.days,events);
        job.run(signal->next.query(job.days,signal),"未能读取日程，请检查日历授权",value->{
            closeAgenda();
            next.start((JSONObject)value);
            agenda=next;
        });
    }

    String connections() {
        return (tree!=null?"文件夹  ":"")+(agenda!=null && agenda.granted()?"日历  ":"");
    }

    @Override public boolean picking() {return pending!=null && pending.picker!=0;}

    @Override public boolean permission(int code,String[] permissions,int[] results) {
        if (!picking() || pending.picker!=code || !pending.op.equals("calendar")) return false;
        Job job=pending;
        job.picker=0;
        if (results.length==0 || results[0]!=PackageManager.PERMISSION_GRANTED ||
                ui.checkSelfPermission(Manifest.permission.READ_CALENDAR)!=PackageManager.PERMISSION_GRANTED)
            job.finish(null,"日历读取权限未开启");
        else job.foreground(()->connectCalendar(job));
        return true;
    }

    @Override public boolean result(int code,int result,Intent data) {
        if (!picking() || pending.picker!=code) return false;
        Job job=pending;
        job.picker=0;
        if (job.op.equals("calendar")) {
            // Editors may return RESULT_CANCELED even after a successful insert.
            job.foreground(()->job.finish(true,null));
            return true;
        }
        if (result!=Activity.RESULT_OK || data==null) {job.finish(null,"已取消选择文件夹");return true;}
        Uri uri=data.getData();
        try {
            if (!LocalOpen.granted(ui,uri,Intent.FLAG_GRANT_READ_URI_PERMISSION) || !DocumentsContract.isTreeUri(uri)) {
                job.finish(null,"没有获得访问该文件夹的权限");return true;
            }
            WorkspacePortTree selected=new WorkspacePortTree(ui.getContentResolver(),uri,
                    LocalOpen.granted(ui,uri,Intent.FLAG_GRANT_WRITE_URI_PERMISSION));
            job.foreground(()->job.run(selected::open,"无法打开所选文件夹",node->{
                tree=selected;
                directoryEvent("open",((JSONObject)node).optString("id"));
            }));
        } catch (RuntimeException invalid) {job.finish(null,"无效的文件夹授权");}
        return true;
    }

    @Override public void resume() {
        if (closed) return;
        paused=false;
        if (pending!=null && pending.onResume!=null) pending.foreground(pending.onResume);
        if (agenda!=null && ui.hasWindowFocus()) {
            try {agenda.start(null);}
            catch (RuntimeException unavailable) {closeAgenda();}
        }
    }

    @Override public void pause() {
        paused=true;
        if (agenda!=null) agenda.stop();
        if (pending!=null && !picking()) pending.abort("已离开当前作品");
    }

    private void closeAgenda() {
        if (agenda!=null) agenda.stop();
        agenda=null;
    }

    @Override public void close() {
        closed=true;
        if (pending!=null) pending.abort("已结束");
        closeAgenda();
        tree=null;
        main.removeCallbacksAndMessages(null);
    }
}
