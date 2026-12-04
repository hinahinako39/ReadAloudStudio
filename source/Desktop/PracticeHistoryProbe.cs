using System.IO;
using System.Runtime.InteropServices;

namespace ReadAloudStudio;

// An upgrade must recognise practice even when the bundled Python runtime is missing.
internal static class PracticeHistoryProbe
{
    [DllImport("winsqlite3", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db,int flags,IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention=CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)] string sql,int count,out IntPtr stmt,IntPtr tail);
    [DllImport("winsqlite3", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport("winsqlite3", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport("winsqlite3", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);

    internal static bool HasPractice()
    {
        string path=Path.Combine(StorePaths.Root,"practice.sqlite3");
        if (!File.Exists(path)) return false;
        IntPtr db=IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path,out db,1,IntPtr.Zero)!=0) return false;
            foreach (string table in new[]{"attempts","drill_results","wordbook_reviews"})
            {
                if (sqlite3_prepare_v2(db,"SELECT 1 FROM "+table+" LIMIT 1",-1,out var stmt,IntPtr.Zero)!=0) continue;
                try { if (sqlite3_step(stmt)==100) return true; }
                finally { sqlite3_finalize(stmt); }
            }
            return false;
        }
        catch (DllNotFoundException) { return false; }
        finally { if (db!=IntPtr.Zero) sqlite3_close(db); }
    }
}
