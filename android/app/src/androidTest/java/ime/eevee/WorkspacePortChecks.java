package ime.eevee;

import android.content.ContentProvider;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Intent;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.Build;
import android.os.CancellationSignal;
import android.provider.CalendarContract;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;

import org.json.JSONArray;
import org.json.JSONObject;

/** In-memory DocumentsProvider-shaped fixture. No device calendar or user file access. */
final class WorkspacePortChecks {
    private interface Check {void run() throws Exception;}

    private static void rejected(Check test) throws Exception {
        try {test.run();throw new AssertionError("workspace accepted unsafe input");}
        catch (IllegalArgumentException expected) { }
    }

    static void run() throws Exception {
        for (String name:new String[]{"..","a/b","C:\\dir","file:123","a\u202eb.txt","x\n.txt"," "})
            rejected(()->WorkspacePortTree.name(new JSONObject().put("name",name)));
        if (!"日程.txt".equals(WorkspacePortTree.name(new JSONObject().put("name","日程.txt"))))
            throw new AssertionError("valid local name");
        rejected(()->WorkspacePortAgenda.window(new JSONObject().put("days",31),7));
        rejected(()->WorkspacePortAgenda.window(new JSONObject().put("days",0),7));
        JSONObject args=new JSONObject().put("title","下次排练").put("start",7000L).put("end",8000L);
        Intent editor=WorkspacePortAgenda.editor(args);
        if (!Intent.ACTION_INSERT.equals(editor.getAction()) || !CalendarContract.Events.CONTENT_URI.equals(editor.getData())
                || editor.getLongExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME,0)!=7000L)
            throw new AssertionError("calendar must delegate inserts to the system editor");
        rejected(()->WorkspacePortAgenda.editor(args.put("end",6000L)));
        if (Build.VERSION.SDK_INT<29) return;

        Uri tree=DocumentsContract.buildTreeDocumentUri("ime.eevee.fixture","private-root");
        ContentResolver resolver=ContentResolver.wrap(new ContentProvider() {
            @Override public boolean onCreate() {return true;}
            @Override public Cursor query(Uri uri,String[] projection,String selection,String[] selectionArgs,String order) {
                MatrixCursor rows=new MatrixCursor(projection);
                if (CalendarContract.AUTHORITY.equals(uri.getAuthority())) {
                    java.util.List<String> path=uri.getPathSegments();
                    long span=Long.parseLong(path.get(path.size()-1))-Long.parseLong(path.get(path.size()-2));
                    if (span!=java.util.concurrent.TimeUnit.DAYS.toMillis(7) || projection.length!=4 ||
                            !projection[0].equals(CalendarContract.Instances.TITLE))
                        throw new AssertionError("calendar grant scope");
                    for (int i=0;i<105;i++) rows.addRow(new Object[]{"日程"+i,7000L,8000L,0});
                    return rows;
                }
                if (!DocumentsContract.isTreeUri(uri) || !"private-root".equals(DocumentsContract.getTreeDocumentId(uri)))
                    throw new AssertionError("left tree");
                if (!"children".equals(uri.getLastPathSegment())) {
                    rows.addRow(new Object[]{"private-root","日志",Document.MIME_TYPE_DIR,0,Document.FLAG_DIR_SUPPORTS_CREATE});
                } else {
                    for (int i=0;i<101;i++)
                        rows.addRow(new Object[]{"private-"+i,"记录"+i+".txt","text/plain",10,Document.FLAG_SUPPORTS_WRITE});
                }
                return rows;
            }
            @Override public String getType(Uri uri) {return null;}
            @Override public Uri insert(Uri uri,ContentValues values) {throw new AssertionError();}
            @Override public int update(Uri uri,ContentValues values,String sel,String[] args) {throw new AssertionError();}
            @Override public int delete(Uri uri,String sel,String[] args) {throw new AssertionError();}
        });
        WorkspacePortTree source=new WorkspacePortTree(resolver,tree,false);
        CancellationSignal cancel=new CancellationSignal();
        JSONObject calendar=WorkspacePortAgenda.read(resolver,7,cancel);
        JSONArray events=calendar.getJSONArray("items");
        if (calendar.getInt("days")!=7 || events.length()!=100 || events.getJSONObject(0).length()!=4
                || events.getJSONObject(0).getBoolean("allDay")) throw new AssertionError("limited agenda");
        JSONObject root=source.open(cancel);
        JSONObject page=(JSONObject)source.plan("list",new JSONObject()).task().run(cancel);
        JSONArray files=page.getJSONArray("items");
        if (page.toString().contains("private-") || root.toString().contains("private-") || root.getBoolean("writable")
                || files.length()!=100 || page.getInt("next")!=100)
            throw new AssertionError("scoped handles and pagination");
        JSONObject second=(JSONObject)source.plan("list",new JSONObject().put("offset",100)).task().run(cancel);
        if (second.getJSONArray("items").length()!=1 || second.getInt("next")!=-1)
            throw new AssertionError("last directory page");
        JSONObject file=files.getJSONObject(0);
        if (source.plan("read",file).title()==null) throw new AssertionError("read needs consent");
        rejected(()->source.plan("read",new JSONObject().put("id","private-0")));
        rejected(()->source.plan("list",file));
        rejected(()->source.plan("write",file));
        rejected(()->source.plan("mkdir",new JSONObject().put("name","新建")));
        WorkspacePortTree other=new WorkspacePortTree(resolver,tree,true);
        other.open(cancel);
        rejected(()->other.plan("read",file));
    }
}
