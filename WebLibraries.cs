using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DeskMeter {
internal static class WebLibraries {
    static readonly Assembly app=typeof(WebLibraries).Assembly;
    internal static void Register(){
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args){
            string name=new AssemblyName(args.Name).Name;
            if(name!="Microsoft.Web.WebView2.Core" && name!="Microsoft.Web.WebView2.WinForms")return null;
            return Assembly.Load(Bytes(name+".dll"));
        };
    }
    static byte[] Bytes(string name){
        using(var stream=app.GetManifestResourceStream(name))
        using(var copy=new MemoryStream()){stream.CopyTo(copy);return copy.ToArray();}
    }
    internal static string Script(){return Encoding.UTF8.GetString(Bytes("UsageBalance.js")).TrimStart('\ufeff');}
    internal static string Loader(){
        string arch=Environment.Is64BitProcess?"x64":"x86";
        string dir=Path.Combine(Preferences.Dir,"WebView2Loader","1.0.2903.40",arch);
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"WebView2Loader.dll");
        byte[] content=Bytes("loader."+arch);
        if(!File.Exists(file)||!content.SequenceEqual(File.ReadAllBytes(file))){
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllBytes(temp,content);
            try{if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        return dir;
    }
}
}
