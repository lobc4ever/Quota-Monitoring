using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DeskMeter {
// A pooled app-server remains alive after a turn. Follow only lifecycle records
// for actual Codex PIDs belonging to the daemon named by this profile.
internal sealed class MulticaActivity {
    readonly Dictionary<string,Journal> journals=new Dictionary<string,Journal>(StringComparer.OrdinalIgnoreCase);
    internal bool Working(string profiles,HarnessProcess[] runners){
        if(runners.Length==0||!Directory.Exists(profiles))return false;
        foreach(string dir in Directory.GetDirectories(profiles)){
            string pidFile=Path.Combine(dir,"daemon.pid"),log=Path.Combine(dir,"daemon.log");
            if(!File.Exists(pidFile)||!File.Exists(log))continue;
            try{
                int daemon;if(!int.TryParse(File.ReadAllText(pidFile).Trim(),out daemon))continue;
                var matching=runners.Where(p=>p.MulticaDaemon==daemon).OrderBy(p=>p.Id).ToArray();
                if(matching.Length==0)continue;
                string identity=string.Join(",",matching.Select(p=>p.Id+"/"+p.Started.Ticks));
                Journal j;
                if(!journals.TryGetValue(log,out j)||j.Identity!=identity)journals[log]=j=new Journal(identity,matching);
                if(j.Working(log))return true;
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return false;
    }
    sealed class Journal {
        internal readonly string Identity;
        readonly Dictionary<int,HarnessProcess> runners;
        readonly HashSet<int> active=new HashSet<int>();
        readonly byte[] block=new byte[32768],prefix=new byte[1024];
        long offset;int used;DateTime creation;
        internal Journal(string identity,HarnessProcess[] processes){Identity=identity;runners=processes.ToDictionary(p=>p.Id);}
        internal bool Working(string path){
            var file=new FileInfo(path);
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(file.CreationTimeUtc!=creation||s.Length<offset){
                    creation=file.CreationTimeUtc;offset=0;used=0;active.Clear();
                    // A long-running turn may have started before the current log was rotated.
                    DateTime oldest=runners.Values.Min(p=>p.Started).AddSeconds(-3);
                    if(oldest<=creation){
                        foreach(var gz in file.Directory.GetFiles("daemon-*.log.gz").Where(f=>f.LastWriteTimeUtc>=oldest).OrderBy(f=>f.Name,StringComparer.Ordinal)){
                            try{using(var raw=gz.OpenRead())using(var zip=new GZipStream(raw,CompressionMode.Decompress))Scan(zip);}
                            catch(InvalidDataException){}catch(IOException){}
                            used=0;
                        }
                    }
                }
                s.Position=offset;Scan(s);offset=s.Position;
            }
            return active.Count>0;
        }
        void Scan(Stream s){
            int n;while((n=s.Read(block,0,block.Length))>0){
                for(int i=0;i<n;i++){
                    if(block[i]==10){
                        if(used>33 && prefix[2]==':' && prefix[5]==':' && prefix[17]=='c' && prefix[18]=='o')Apply(Encoding.UTF8.GetString(prefix,0,used));
                        used=0;
                    }else if(used<prefix.Length)prefix[used++]=block[i];
                }
            }
        }
        static string Field(string line,string key){
            int i=line.IndexOf(" "+key+"=",StringComparison.Ordinal);if(i<0)return "";
            i+=key.Length+2;int end=line.IndexOf(' ',i);
            return line.Substring(i,(end<0?line.Length:end)-i).TrimEnd('\r');
        }
        void Apply(string line){
            bool finished=line.IndexOf("codex finished component=daemon ",17,StringComparison.Ordinal)==17;
            if(!finished&&line.IndexOf("codex lifecycle component=daemon ",17,StringComparison.Ordinal)!=17)return;
            int pid;if(!int.TryParse(Field(line,"pid"),out pid)||!runners.ContainsKey(pid))return;
            string phase=Field(line,"phase");
            if(finished||phase=="cleanup"||phase=="initialize_failure"||phase=="spawn")active.Remove(pid);
            else if(phase=="thread_start_sent"||phase=="thread_resume_sent"||phase=="thread_start_response"||phase=="thread_resume_response")active.Add(pid);
        }
    }
}
}
