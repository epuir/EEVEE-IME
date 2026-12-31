package ime.eevee;

import android.content.ContentResolver;
import android.content.res.AssetFileDescriptor;
import android.database.Cursor;
import android.net.Uri;
import android.os.CancellationSignal;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.HashMap;
import java.util.Map;
import java.util.UUID;

import static java.nio.charset.StandardCharsets.UTF_8;

/** A single SAF tree. Document IDs and URIs never come from, or go to, the program. */
final class WorkspacePortTree {
    private static final String[] FIELDS={Document.COLUMN_DOCUMENT_ID,Document.COLUMN_DISPLAY_NAME,
            Document.COLUMN_MIME_TYPE,Document.COLUMN_SIZE,Document.COLUMN_FLAGS};
    private static final int BINARY_LIMIT=1024*1024;
    private final ContentResolver resolver;
    private final Uri tree;
    private final boolean writable;
    private final Map<String,Node> nodes=new HashMap<>(),documents=new HashMap<>();
    private Node root;

    private record Node(String key, String document, Node parent, String name, String mime, long size, int flags) {
        boolean folder() {return Document.MIME_TYPE_DIR.equals(mime);}
        boolean supports(int feature) {return (flags&feature)!=0;}
        String display() {return name.replaceAll("[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]","�");}
        String path() {return (parent==null?"":parent.path()+" / ")+display();}
    }

    WorkspacePortTree(ContentResolver resolver,Uri tree,boolean writable) {
        this.resolver=resolver;
        this.tree=tree;
        this.writable=writable;
    }

    JSONObject open(CancellationSignal signal) throws Exception {
        root=register(inspect(DocumentsContract.getTreeDocumentId(tree),null,signal));
        if (!root.folder()) throw new IOException();
        return describe(root);
    }

    private Uri uri(String document) {return DocumentsContract.buildDocumentUriUsingTree(tree,document);}

    private Node inspect(String document,Node parent,CancellationSignal signal) throws IOException {
        try (Cursor c=resolver.query(uri(document),FIELDS,null,null,null,signal)) {
            if (c==null || !c.moveToFirst()) throw new IOException();
            Node item=row(c,parent);
            if (!document.equals(item.document)) throw new IOException();
            return item;
        }
    }

    private static Node row(Cursor c,Node parent) throws IOException {
        String doc=c.getString(0), name=c.getString(1), mime=c.getString(2);
        if (doc==null || doc.isEmpty() || name==null || name.length()>512 || mime==null || mime.length()>200)
            throw new IOException();
        return new Node(UUID.randomUUID().toString(),doc,parent,name,mime,c.isNull(3)?-1:c.getLong(3),c.getInt(4));
    }

    private Node register(Node item) {
        Node known=documents.get(item.document);
        if (known!=null) {
            if (known.parent==item.parent && known.name.equals(item.name) && known.mime.equals(item.mime)
                    && known.flags==item.flags && known.size==item.size) return known;
            forget(known);
        }
        if (nodes.size()>=8192) throw new IllegalArgumentException("目录太大，请改选子目录");
        nodes.put(item.key,item);
        documents.put(item.document,item);
        return item;
    }

    private static boolean within(Node candidate,Node ancestor) {
        for (Node n=candidate;n!=null;n=n.parent) if(n==ancestor) return true;
        return false;
    }

    private void forget(Node old) {
        nodes.values().removeIf(n->within(n,old));
        documents.values().removeIf(n->within(n,old));
    }

    private JSONObject describe(Node node) throws JSONException {
        return new JSONObject().put("id",node.key).put("name",node.display()).put("folder",node.folder())
                .put("mime",node.mime).put("size",node.size)
                .put("writable",writable && node.supports(node.folder()?Document.FLAG_DIR_SUPPORTS_CREATE:Document.FLAG_SUPPORTS_WRITE));
    }

    private Node node(JSONObject args,String field,boolean optional) {
        if (optional && !args.has(field)) return root;
        Node n=nodes.get(args.optString(field));
        if (n==null) throw new IllegalArgumentException("项目已失效，请重新列出文件夹");
        return n;
    }

    private static void checkFolder(Node dir) {
        if (!dir.folder()) throw new IllegalArgumentException("请选择文件夹");
        int depth=0;
        for (Node p=dir;p!=null;p=p.parent) {
            if (++depth>32) throw new IllegalArgumentException("层级太深，请直接选择子目录");
        }
    }

    private JSONObject list(Node dir,int offset,CancellationSignal signal) throws Exception {
        Uri children=DocumentsContract.buildChildDocumentsUriUsingTree(tree,dir.document);
        JSONArray items=new JSONArray();
        int next=-1;
        try (Cursor c=resolver.query(children,FIELDS,null,null,null,signal)) {
            if (c==null) throw new IOException();
            if (offset!=0) c.moveToPosition(offset-1);
            while (c.moveToNext()) {
                signal.throwIfCanceled();
                if (items.length()>=100) {next=c.getPosition();break;}
                Node n=row(c,dir);
                if (!within(dir,documents.get(n.document))) items.put(describe(register(n)));
            }
        }
        return new JSONObject().put("items",items).put("next",next);
    }

    static String name(JSONObject args) {
        String name=RuntimeTools.text(args,"name");
        if (name.trim().isEmpty() || !name.equals(name.trim()) || name.equals(".") || name.equals("..")
                || name.getBytes(UTF_8).length>255 || name.matches("(?s).*[\\\\/:*?\"<>|\\p{C}\\p{Zl}\\p{Zp}].*"))
            throw new IllegalArgumentException("只允许单个文件名，不能包含路径或控制字符");
        return name;
    }

    private void verify(Node n,CancellationSignal signal) throws IOException {
        for (Node p=n;p!=null;p=p.parent) {
            Node current=inspect(p.document,p.parent,signal);
            if (!current.name.equals(p.name) || !current.mime.equals(p.mime))
                throw new IllegalArgumentException("文件或目录已变化，请重新选择");
        }
    }

    private Object read(Node n,boolean binary,CancellationSignal signal) throws IOException {
        try (AssetFileDescriptor file=resolver.openAssetFileDescriptor(uri(n.document),"r",signal)) {
            if (file==null) throw new IOException();
            signal.setOnCancelListener(()->{try { file.close(); } catch(IOException ignored) {}});
            try (InputStream in=file.createInputStream()) {
                if (!binary) return RuntimeTools.readText(in);
                byte[] bytes=new byte[BINARY_LIMIT+1];
                int length=0;
                for (int count;(count=in.read(bytes,length,bytes.length-length))!=-1;) {
                    signal.throwIfCanceled();
                    length+=count;
                    if (count==0 || length>BINARY_LIMIT) throw new IOException();
                }
                return Base64.encodeToString(bytes,0,length,Base64.NO_WRAP);
            } finally { signal.setOnCancelListener(null); }
        }
    }

    private String resultId(Uri result) throws IOException {
        if (result==null || !tree.getAuthority().equals(result.getAuthority())) throw new IOException();
        return DocumentsContract.getDocumentId(result);
    }

    private void store(String doc,String text,CancellationSignal signal) throws IOException {
        signal.throwIfCanceled();
        try (AssetFileDescriptor file=resolver.openAssetFileDescriptor(uri(doc),"wt",signal)) {
            if (file==null) throw new IOException();
            try (OutputStream out=file.createOutputStream()) {out.write(text.getBytes(UTF_8));}
        }
    }

    record Plan(String title, String review, WorkspacePorts.Task task, String failure) {}

    Plan plan(String action,JSONObject args) {
        if (action.equals("list")) {
            Node dir=node(args,"id",true);
            checkFolder(dir);
            int offset=args.optInt("offset",0);
            if (offset<0 || offset>8192) throw new IllegalArgumentException("无效的分页位置");
            return new Plan(null,null,s->list(dir,offset,s),"无法列出所选文件夹");
        }
        boolean create=action.equals("mkdir") || (action.equals("write") && !args.has("id"));
        Node source=create?null:node(args,"id",false);
        if (action.equals("read")) {
            if (source.folder()) throw new IllegalArgumentException("请先选择文件");
            String format=args.optString("format","text");
            if (!format.equals("text") && !format.equals("base64")) throw new IllegalArgumentException("不支持的格式");
            boolean binary=format.equals("base64");
            String limit=binary?"不超过 1 MiB 的文件":"不超过 "+RuntimeTools.LIMIT+" 字节的 UTF-8 文本";
            return new Plan("允许当前作品读取文件？",source.path()+"\n\n本次仅交给作品该文件的内容，支持"+limit+"。",
                    s->{verify(source,s);return read(source,binary,s);},"读取失败，请选择"+limit);
        }
        if (!writable || source==root) throw new IllegalArgumentException("该位置不能修改");
        Node parent=create || action.equals("move") ? node(args,"parent",true) : source.parent;
        checkFolder(parent);
        if ((create || action.equals("move")) && !parent.supports(Document.FLAG_DIR_SUPPORTS_CREATE))
            throw new IllegalArgumentException("目标文件夹只读");
        String name=create || action.equals("rename") ? name(args) : source.name;
        String target=parent.path()+" / "+name;
        String op,review;
        String body=action.equals("write") ? RuntimeTools.text(args,"text") : null;
        switch(action) {
            case "mkdir" -> { op="新建文件夹？";review=target; }
            case "write" -> {
                if (!create && (!source.supports(Document.FLAG_SUPPORTS_WRITE) ||
                        !(source.mime.startsWith("text/") || source.mime.equals("application/json"))))
                    throw new IllegalArgumentException("只可覆盖可写的文本文件");
                op=create?"新建文本文件？":"覆盖原文件？";
                review=(create?target:source.path()+"\n原内容将被替换，无法撤销。")+"\n\n"+body;
            }
            case "rename" -> {
                if (!source.supports(Document.FLAG_SUPPORTS_RENAME)) throw new IllegalArgumentException("该位置不支持改名");
                op="重命名？";review=source.path()+"\n\n新名称\n"+name;
            }
            case "move" -> {
                if (!source.supports(Document.FLAG_SUPPORTS_MOVE)) throw new IllegalArgumentException("该位置不支持移动");
                if (within(parent,source) || source.parent==parent) throw new IllegalArgumentException("请选择其它目标文件夹");
                op="移动到新位置？";review=source.path()+"\n\n移到\n"+parent.path();
            }
            default -> throw new IllegalArgumentException("不支持的文件操作");
        }
        return new Plan(op,review,s->{
            if (source!=null) verify(source,s);
            if (create || action.equals("move")) verify(parent,s);
            s.throwIfCanceled();
            String doc;
            if (create) {
                String mime=action.equals("mkdir") ? Document.MIME_TYPE_DIR : "text/plain";
                doc=resultId(DocumentsContract.createDocument(resolver,uri(parent.document),mime,name));
            } else if (action.equals("rename")) {
                doc=resultId(DocumentsContract.renameDocument(resolver,uri(source.document),name));
            } else if (action.equals("move")) {
                doc=resultId(DocumentsContract.moveDocument(resolver,uri(source.document),
                        uri(source.parent.document),uri(parent.document)));
            } else doc=source.document;
            if (body!=null) store(doc,body,s);
            if (source!=null) forget(source);
            return describe(register(inspect(doc,parent,s)));
        },"操作未能确认，请刷新目录检查结果");
    }
}
