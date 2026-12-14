using System.Globalization;
using System.Runtime.InteropServices;
using System.Reflection;

public abstract class Database : IDisposable
{
    public abstract List<string[]> Rows(string sql, params object[] args);
    public void Exec(string sql, params object[] args) => Rows(sql, args);
    public abstract void Dispose();
    public void Transaction(Action operation)
    {
        Exec("BEGIN");
        try { operation(); Exec("COMMIT"); }
        catch { Exec("ROLLBACK"); throw; }
    }
    public static Database Open(string path, string? connection)
    {
#if POSTGRES
        if (!string.IsNullOrWhiteSpace(connection)) return new PgDatabase(connection);
#else
        if (!string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Build with -p:Postgres=true to enable PostgreSQL.");
#endif
        return new SQLiteDatabase(path);
    }
}
#if POSTGRES
public sealed class PgDatabase : Database
{
    private readonly Npgsql.NpgsqlConnection db;
    public PgDatabase(string connection) { db = new(connection); db.Open(); }
    public override List<string[]> Rows(string sql, params object[] args)
    {
        using var cmd = db.CreateCommand();
        int i = 0;
        cmd.CommandText = System.Text.RegularExpressions.Regex.Replace(sql, @"\?", _ => "@p" + i++);
        for(int j=0;j<args.Length;j++) cmd.Parameters.AddWithValue("p"+j,args[j]);
        using var reader = cmd.ExecuteReader();
        List<string[]> rows = [];
        while(reader.Read()) rows.Add(Enumerable.Range(0,reader.FieldCount).Select(j=>Convert.ToString(reader.GetValue(j),CultureInfo.InvariantCulture) ?? "").ToArray());
        return rows;
    }
    public override void Dispose() => db.Dispose();
}
#endif
public sealed class SQLiteDatabase : Database
{
    private IntPtr db;
    private const string Lib = "asono_sqlite";
    static SQLiteDatabase()
    {
        NativeLibrary.SetDllImportResolver(typeof(SQLiteDatabase).Assembly, (name, asm, paths) =>
            name == Lib ? NativeLibrary.Load(OperatingSystem.IsWindows() ? "winsqlite3.dll" : OperatingSystem.IsMacOS() ? "libsqlite3.dylib" : "libsqlite3.so.0", asm, paths) : IntPtr.Zero);
    }
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path,out IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)] string sql,int count,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_bind_text(IntPtr stmt,int index,[MarshalAs(UnmanagedType.LPUTF8Str)] string value,int count,IntPtr destructor);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt,int index);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    public SQLiteDatabase(string path)
    {
        Check(sqlite3_open(path,out db)); sqlite3_busy_timeout(db,5000); Exec("PRAGMA foreign_keys=ON");
    }
    private void Check(int code) { if(code!=0) throw new InvalidOperationException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db))); }
    public override List<string[]> Rows(string sql, params object[] args)
    {
        Check(sqlite3_prepare_v2(db,sql,-1,out var stmt,IntPtr.Zero));
        try
        {
            for(int i=0;i<args.Length;i++) Check(sqlite3_bind_text(stmt,i+1,Convert.ToString(args[i],CultureInfo.InvariantCulture)!, -1,new IntPtr(-1)));
            List<string[]> rows=[];
            int step;
            while((step=sqlite3_step(stmt))==100)
                rows.Add(Enumerable.Range(0,sqlite3_column_count(stmt)).Select(i=>Marshal.PtrToStringUTF8(sqlite3_column_text(stmt,i))??"").ToArray());
            if(step!=101) Check(step);
            return rows;
        }
        finally { sqlite3_finalize(stmt); }
    }
    public override void Dispose() { if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;} }
}
