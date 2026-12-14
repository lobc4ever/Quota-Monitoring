using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
namespace DeskMeter {
// Windows ships this SQLite implementation. Connections never create or modify a database.
internal static class ActivityDb {
    const string Library="winsqlite3.dll";
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_close(IntPtr db);
    internal static List<string[]> Rows(string file,string sql){
        var rows=new List<string[]>();
        if(!File.Exists(file))return rows;
        IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
        try {
            if(sqlite3_open_v2(Encoding.UTF8.GetBytes(file+"\0"),out db,1,IntPtr.Zero)!=0)return rows;
            if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(sql+"\0"),-1,out stmt,IntPtr.Zero)!=0)return rows;
            while(rows.Count<256 && sqlite3_step(stmt)==100){
                string[] row=new string[sqlite3_column_count(stmt)];
                for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i))??"";
                rows.Add(row);
            }
        }finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);if(db!=IntPtr.Zero)sqlite3_close(db);}
        return rows;
    }
}
}
