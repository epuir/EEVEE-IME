package ime.eevee;

import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.database.sqlite.SQLiteOpenHelper;

import java.util.ArrayList;
import java.util.List;

/** Process-local queue journal. Only the generation manager's serial I/O worker accesses it. */
final class GenerationStore extends SQLiteOpenHelper {
    enum State {
        QUEUED, RUNNING, DONE, FAILED, CANCELLED, INTERRUPTED;

        boolean active() { return this == QUEUED || this == RUNNING; }
    }

    static final class Row {
        final String id, command, owner, phase, title, problem;
        final long created, started, ended;
        final int chars;
        final boolean revision;
        boolean resumable; // Set on the journal worker. Partial files are deliberately outside SQLite.
        String report = "", baseId;
        boolean hasOriginal;
        final State state;

        Row(String id, String command, String owner, String phase, String title, String problem,
            long created, long started, long ended, int chars, boolean revision, State state) {
            this.id = id;
            this.command = command;
            this.owner = owner;
            this.phase = phase;
            this.title = title;
            this.problem = problem;
            this.created = created;
            this.started = started;
            this.ended = ended;
            this.chars = chars;
            this.revision = revision;
            this.state = state;
        }

        private Row(Cursor row) {
            this(row.getString(0), row.getString(1), row.getString(2), row.getString(3),
                    row.getString(4), row.getString(5), row.getLong(6), row.getLong(7),
                    row.getLong(8), row.getInt(9), row.getInt(10) != 0, State.valueOf(row.getString(11)));
            report = row.getString(12);
            baseId = row.getString(13);
            hasOriginal = row.getInt(14)!=0;
        }
    }

    private static final String META = "id, command, owner, phase, title, problem, created, started, ended, chars, revision, state, report, base_id, original IS NOT NULL AS has_original";
    private static final String ACTIVE = "state IN ('QUEUED','RUNNING')";
    private static final String FINISHED = "NOT (" + ACTIVE + ")";
    private static final String ORDER = " ORDER BY ended DESC, created DESC, id DESC";

    GenerationStore(Context context) { this(context, "generations.db"); }

    GenerationStore(Context context, String dbName) {
        super(context.getApplicationContext(), dbName, null, 3);
    }

    @Override public void onCreate(SQLiteDatabase db) {
        db.execSQL("""
                CREATE TABLE jobs (
                    id TEXT PRIMARY KEY NOT NULL, command TEXT NOT NULL, owner TEXT,
                    phase TEXT, title TEXT, problem TEXT,
                    created INTEGER NOT NULL, started INTEGER NOT NULL, ended INTEGER NOT NULL,
                    chars INTEGER NOT NULL, revision INTEGER NOT NULL, state TEXT NOT NULL, result TEXT,
                    report TEXT NOT NULL DEFAULT '', base_id TEXT, original TEXT
                )
                """);
        db.execSQL("CREATE INDEX active_order ON jobs(created DESC, id DESC) WHERE " + ACTIVE);
        db.execSQL("CREATE INDEX finished_order ON jobs(ended DESC, created DESC, id DESC) WHERE " + FINISHED);
    }

    @Override public void onUpgrade(SQLiteDatabase db, int oldVersion, int newVersion) {
        if (oldVersion<2) {
            db.execSQL("ALTER TABLE jobs ADD COLUMN report TEXT NOT NULL DEFAULT ''");
            db.execSQL("ALTER TABLE jobs ADD COLUMN base_id TEXT");
        }
        if (oldVersion<3) db.execSQL("ALTER TABLE jobs ADD COLUMN original TEXT");
    }

    void put(Row row, String encodedResult) {
        put(row,encodedResult,null);
    }

    void put(Row row,String encodedResult,String original) {
        ContentValues values = new ContentValues(16);
        values.put("id", row.id);
        values.put("command", row.command);
        values.put("owner", row.owner);
        values.put("phase", row.phase);
        values.put("title", row.title);
        values.put("problem", row.problem);
        values.put("created", row.created);
        values.put("started", row.started);
        values.put("ended", row.ended);
        values.put("chars", row.chars);
        values.put("revision", row.revision ? 1 : 0);
        values.put("state", row.state.name());
        values.put("report", row.report);
        values.put("base_id", row.baseId);
        if (row.state==State.DONE && row.revision && encodedResult!=null) values.put("original",original);
        values.put("result", encodedResult);
        // A single statement commits the final status and its draft together.
        getWritableDatabase().replaceOrThrow("jobs", null, values);
    }

    List<Row> list(int finishedLimit) {
        return list(finishedLimit, null);
    }

    List<Row> list(int finishedLimit, String owner) {
        // Never read generated programs when refreshing progress, or page out live jobs.
        String scope = owner == null ? "" : " AND owner=?";
        String sql = "SELECT " + META + " FROM jobs WHERE " + ACTIVE + scope
                + " UNION ALL SELECT * FROM (SELECT " + META + " FROM jobs WHERE " + FINISHED + scope
                + ORDER + " LIMIT ?)" + ORDER;
        List<Row> rows = new ArrayList<>();
        String limit = String.valueOf(Math.max(0, finishedLimit));
        String[] args = owner == null ? new String[]{limit} : new String[]{owner, owner, limit};
        try (Cursor cursor = getReadableDatabase().rawQuery(sql, args)) {
            while (cursor.moveToNext()) rows.add(new Row(cursor));
        }
        return rows;
    }

    String result(String id) {
        try (Cursor cursor = getReadableDatabase().rawQuery(
                "SELECT result FROM jobs WHERE id=? AND state='DONE'", new String[]{id})) {
            return cursor.moveToFirst() ? cursor.getString(0) : null;
        }
    }

    String original(String id) {
        try (Cursor cursor=getReadableDatabase().rawQuery(
                "SELECT original FROM jobs WHERE id=? AND state='DONE' AND revision=1",new String[]{id})) {
            return cursor.moveToFirst() ? cursor.getString(0) : null;
        }
    }

    void remove(String id) {
        getWritableDatabase().delete("jobs", "id=? AND " + FINISHED, new String[]{id});
    }

    void interruptActive(long now) {
        ContentValues values = new ContentValues(3);
        values.put("state", State.INTERRUPTED.name());
        values.put("ended", now);
        values.put("problem", "生成已中断，不会自动重发。已保存的草稿可以手动继续。");
        getWritableDatabase().update("jobs", values, ACTIVE, null);
    }
}
