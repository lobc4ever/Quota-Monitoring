using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;

namespace DeskMeter {
internal sealed class HarnessActivity {
    internal static readonly string[] Names={"Codex","Codex CLI","Antigravity","Antigravity CLI","DeepSeek Harness","DeepSeek Harness CLI","WorkBuddy","CodeBuddy"};
    const string DeepUnassigned="DeepSeek Harness（桌面或 CLI）";
    readonly string home;
    readonly MulticaActivity multica=new MulticaActivity();
    internal HarnessActivity(string root){home=root;}
    static string EnvDir(string key,string fallback){string path=Environment.GetEnvironmentVariable(key);return !string.IsNullOrEmpty(path)&&Path.IsPathRooted(path)?path:fallback;}
    static IEnumerable<string> Dirs(string dir){return Directory.Exists(dir)?Directory.GetDirectories(dir):new string[0];}
    static IEnumerable<string> Files(string dir,string mask){return Directory.Exists(dir)?Directory.GetFiles(dir,mask):new string[0];}
    static bool Held(string path){
        if(!File.Exists(path))return false;
        try{using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))s.ReadByte();return false;}
        catch(IOException e){int code=e.HResult&65535;return code==32 || code==33;}
    }
    static bool Has(Dictionary<int,HarnessProcess> ps,string role){return ps.Values.Any(p=>p.Role==role);}
    // A crashed app can leave an unfinished record. Require a live matching runner and writer or fresh state.
    static bool Fresh(DateTime at,Dictionary<int,HarnessProcess> ps,string role){
        return at>=DateTime.UtcNow.AddHours(-24) && ps.Values.Any(p=>p.Role==role && at>=p.Started.AddSeconds(-3));
    }
    internal string[] Read(){return Read(HarnessProcess.Capture());}
    internal string[] Read(Dictionary<int,HarnessProcess> ps){
        var active=new HashSet<string>(ps.Values.Where(p=>p.OneShot && p.Role!=null).Select(p=>p.Role));
        var errors=new List<string>();
        Action<string,Action> probe=(label,fn)=>{try{fn();}catch{errors.Add(label);}};
        if(Has(ps,Names[0]) || Has(ps,Names[1]))probe("Codex",()=>Codex(ps,active));
        if(Has(ps,Names[2]))probe(Names[2],()=>Gravity("antigravity",Names[2],ps,active));
        if(Has(ps,Names[3]))probe(Names[3],()=>Gravity("antigravity-cli",Names[3],ps,active));
        if(Has(ps,Names[4])||Has(ps,Names[5]))probe("DeepSeek",()=>Deep(ps,active));
        bool scriptRunner=ps.Values.Any(p=>p.Name=="node.exe"||p.Name=="bun.exe");
        foreach(string role in Names.Skip(6)){
            if(scriptRunner||Has(ps,role))probe(role,()=>Buddy(role,ps,active));
        }
        var rows=Names.Where(active.Contains).ToList();
        if(active.Contains(DeepUnassigned)&&!(active.Contains(Names[4])&&active.Contains(Names[5])))rows.Add(DeepUnassigned);
        if(errors.Count>0)rows.Add("状态未取得（"+string.Join("、",errors)+"）");
        return rows.ToArray();
    }
    void Codex(Dictionary<int,HarnessProcess> ps,HashSet<string> active){
        var hosted=ps.Values.Where(p=>p.MulticaDaemon!=0).ToArray();
        if(multica.Working(Path.Combine(home,".multica","profiles"),hosted))active.Add(Names[1]);
        string dir=EnvDir("CODEX_HOME",Path.Combine(home,".codex"));
        string history=Path.Combine(dir,"thread_history_1.sqlite"),state=Path.Combine(dir,"state_5.sqlite");
        var rows=ActivityDb.Rows(history,"SELECT t.thread_id,t.started_at FROM thread_turns t WHERE status='inProgress' AND completed_at IS NULL AND NOT EXISTS (SELECT 1 FROM thread_turns n WHERE n.thread_id=t.thread_id AND n.rollout_ordinal>t.rollout_ordinal) ORDER BY started_at DESC LIMIT 64");
        foreach(string[] row in rows){
            Guid id;if(!Guid.TryParse(row[0],out id))continue;
            var meta=ActivityDb.Rows(state,"SELECT originator,source,rollout_path FROM threads WHERE id='"+id.ToString()+"'");
            if(meta.Count==0)meta=ActivityDb.Rows(state,"SELECT originator,source FROM threads WHERE id='"+id.ToString()+"'");
            if(meta.Count==0)continue;
            string role=meta[0][0].IndexOf("desktop",StringComparison.OrdinalIgnoreCase)>=0?Names[0]:Names[1];
            if(!Has(ps,role))continue;
            string file=Path.Combine(dir,"thread-writer-locks",id+".lock");
            if(Held(file))active.Add(role);
            else if(role==Names[1] && meta[0].Length>2 && File.Exists(meta[0][2]) && FileUsers.Of(meta[0][2]).Any(pid=>ps.ContainsKey(pid)&&ps[pid].Role==role))active.Add(role);
            else if(!Directory.Exists(Path.GetDirectoryName(file))){
                long start;if(long.TryParse(row[1],out start) && Fresh(DateTimeOffset.FromUnixTimeSeconds(start).UtcDateTime,ps,role))active.Add(role);
            }
        }
        // Older CLI builds only write rollout JSONL. Tail the latest lifecycle markers.
        if(!File.Exists(history) || (Has(ps,Names[1])&&!active.Contains(Names[1])))CodexRollouts(dir,ps,active);
    }
    static IEnumerable<FileInfo> RecentFiles(string dir,string mask){
        return Files(dir,mask).Select(f=>new FileInfo(f)).Where(f=>f.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-1)).OrderByDescending(f=>f.LastWriteTimeUtc);
    }
    static string Tail(string file,int cap){
        using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            long start=Math.Max(0,s.Length-cap);s.Position=start;
            using(var reader=new StreamReader(s,Encoding.UTF8)){
                if(start>0)reader.ReadLine();return reader.ReadToEnd();
            }
        }
    }
    static object SmallJson(string path){
        using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(s.Length>4*1024*1024)return null;
            using(var r=new StreamReader(s,Encoding.UTF8))return new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=4*1024*1024}.DeserializeObject(r.ReadToEnd());
        }
    }
    static IEnumerable<string> RolloutFiles(string root){
        // A resumed CLI session keeps its original date directory.
        foreach(var row in ActivityDb.Rows(Path.Combine(root,"state_5.sqlite"),"SELECT rollout_path FROM threads WHERE archived=0 AND (originator IS NULL OR lower(originator) NOT LIKE '%desktop%') ORDER BY updated_at DESC LIMIT 32"))
            if(!string.IsNullOrEmpty(row[0])&&File.Exists(row[0]))yield return row[0];
        for(int day=0;day<2;day++){
            var folder=Path.Combine(root,"sessions",DateTime.Now.AddDays(-day).ToString("yyyy/MM/dd",CultureInfo.InvariantCulture).Replace('/','\\'));
            foreach(var file in RecentFiles(folder,"rollout-*.jsonl").Take(32))yield return file.FullName;
        }
    }
    void CodexRollouts(string root,Dictionary<int,HarnessProcess> ps,HashSet<string> active){
        foreach(string path in RolloutFiles(root).Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                var file=new FileInfo(path);
                // Open files on Windows can retain their creation time as last-write time.
                string name=file.Name;Guid id;
                if(name.Length<42 || !Guid.TryParse(Path.GetFileNameWithoutExtension(name).Substring(name.Length-42),out id))continue;
                string writer=Path.Combine(root,"thread-writer-locks",id+".lock");
                bool held=Held(writer);
                if(!held && file.LastWriteTimeUtc<DateTime.UtcNow.AddMinutes(-3))continue;
                string first;
                using(var s=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var r=new StreamReader(s)){first=r.ReadLine();}
                if(string.IsNullOrEmpty(first))continue;
                var meta=Json.Parse(first).Get("payload");
                string role=meta.Str("originator").IndexOf("desktop",StringComparison.OrdinalIgnoreCase)>=0?Names[0]:Names[1];
                if(!Has(ps,role)||active.Contains(role))continue;
                foreach(var line in Tail(file.FullName,262144).Split('\n').Reverse()){
                    if(!line.Contains("\"event_msg\""))continue;
                    if(line.Length>30000){
                        // Final messages can be much larger than the normal small-event limit.
                        string head=line.Substring(0,320);
                        if(System.Text.RegularExpressions.Regex.IsMatch(head,@"^\s*\{[^{}]*""type""\s*:\s*""event_msg""\s*,\s*""payload""\s*:\s*\{\s*""type""\s*:\s*""(?:task_complete|turn_aborted|turn_completed|shutdown_complete)"""))break;
                        continue;
                    }
                    object e;try{e=Json.Parse(line);}catch{continue;}
                    if(e.Str("type")!="event_msg")continue;
                    string kind=e.Get("payload").Str("type");
                    if(kind=="task_complete"||kind=="turn_aborted"||kind=="turn_completed"||kind=="shutdown_complete")break;
                    DateTime t;
                    if((kind=="task_started" || kind=="turn_started" || kind=="exec_command_begin" || kind=="agent_reasoning") &&
                       DateTime.TryParse(e.Str("timestamp"),out t) && Fresh(t.ToUniversalTime(),ps,role) &&
                       (held || t.ToUniversalTime()>=DateTime.UtcNow.AddMinutes(-3))){active.Add(role);break;}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
    }
    void Gravity(string name,string role,Dictionary<int,HarnessProcess> ps,HashSet<string> active){
        string root=Path.Combine(home,".gemini",name);
        var rows=ActivityDb.Rows(Path.Combine(root,"conversation_summaries.db"),
            "SELECT conversation_id,last_modified_time FROM conversation_summaries WHERE COALESCE(killed,0)=0 AND (status IN ('CASCADE_RUN_STATUS_RUNNING','CASCADE_RUN_STATUS_ACTIVE','RUNNING') OR (not_fully_idle=1 AND status NOT LIKE '%WAIT%')) ORDER BY last_modified_time DESC LIMIT 32");
        foreach(var row in rows){
            Guid id;if(!Guid.TryParse(row[0],out id))continue;
            DateTimeOffset t;
            if(Held(Path.Combine(root,"presence",id+".lock")) || (DateTimeOffset.TryParse(row[1],CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out t) && Fresh(t.UtcDateTime,ps,role))){
                active.Add(role);return;
            }
        }
    }
    sealed class Projection {internal long Bytes,Stamp;internal bool Open;}
    readonly Dictionary<string,Projection> projections=new Dictionary<string,Projection>(StringComparer.OrdinalIgnoreCase);
    bool OpenTurn(FileInfo file){
        Projection memo;
        if(projections.TryGetValue(file.FullName,out memo) && memo.Bytes==file.Length && memo.Stamp==file.LastWriteTimeUtc.Ticks)return memo.Open;
        object doc=SmallJson(file.FullName);
        bool open=doc.Get("record").Get("rows").Get("turnBoundary").Get("val").Get("openTurnStartSeq")!=null;
        if(projections.Count>256)projections.Clear();
        projections[file.FullName]=new Projection{Bytes=file.Length,Stamp=file.LastWriteTimeUtc.Ticks,Open=open};
        return open;
    }
    internal static string LeaseName(string file){
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            var bytes=sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToLowerInvariant()));
            return @"Local\dsh-session-lock-"+BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        }
    }
    static bool WindowsLease(string file){
        System.Threading.Semaphore lease;
        if(!System.Threading.Semaphore.TryOpenExisting(LeaseName(file),System.Security.AccessControl.SemaphoreRights.Synchronize,out lease))return false;
        // Opening a reference is sufficient. Never wait on or release the harness semaphore.
        lease.Dispose();return true;
    }
    void Deep(Dictionary<int,HarnessProcess> ps,HashSet<string> active){
        string root=EnvDir("DSH_HOME",Path.Combine(home,".dsh"));
        string[] roles=Names.Skip(4).Take(2).Where(r=>Has(ps,r)).ToArray();
        string[] stores=Dirs(Path.Combine(root,"sessions")).Concat(Dirs(Path.Combine(home,".multica","profiles")).SelectMany(p=>Dirs(Path.Combine(p,"dsh-sessions")))).ToArray();
        foreach(var file in RecentFiles(Path.Combine(root,"storages","session_projcache","sessions"),"*.json").Take(100)){
            try{if(!OpenTurn(file))continue;}catch(IOException){continue;}catch(ArgumentException){continue;}catch(InvalidOperationException){continue;}
            string id=Path.GetFileNameWithoutExtension(file.Name);
            var sessions=stores.Select(s=>Path.Combine(s,id)).Where(Directory.Exists).ToArray();
            bool live=false;
            foreach(string dir in sessions){
                string path=Path.Combine(dir,"session.lock");
                if(!WindowsLease(path)&&!Held(path))continue;
                live=true;
                if(roles.Length==1){active.Add(roles[0]);continue;}
                var attached=ps.Values.Where(p=>roles.Contains(p.Role)&&p.Args!=null&&p.Args.Contains(id)).Select(p=>p.Role).Distinct().ToArray();
                if(attached.Length==1){active.Add(attached[0]);continue;}
                var owners=new HashSet<string>();
                foreach(string artifact in Files(dir,"session*.jsonl*").Concat(File.Exists(path)?new[]{path}:new string[0])){
                    foreach(int owner in FileUsers.Of(artifact)){
                        HarnessProcess p;if(ps.TryGetValue(owner,out p)&&roles.Contains(p.Role))owners.Add(p.Role);
                    }
                }
                if(owners.Count==1)active.Add(owners.First());else active.Add(DeepUnassigned);
            }
            if(!live && sessions.Length==0 && roles.Length==1 && file.LastWriteTimeUtc>=DateTime.UtcNow.AddMinutes(-2) && Fresh(file.LastWriteTimeUtc,ps,roles[0]))active.Add(roles[0]);
        }
    }
    void Buddy(string role,Dictionary<int,HarnessProcess> ps,HashSet<string> active){
        bool wb=role=="WorkBuddy";
        string root=wb?Path.Combine(home,".workbuddy"):EnvDir("CODEBUDDY_CONFIG_DIR",Path.Combine(home,".codebuddy"));
        var rows=ActivityDb.Rows(Path.Combine(root,wb?"workbuddy.db":"codebuddy.db"),
            "SELECT updated_at FROM sessions WHERE lower(status) IN ('running','working','streaming','processing','in_progress','inprogress','executing') ORDER BY updated_at DESC LIMIT 16");
        foreach(var row in rows){
            long t;if(!long.TryParse(row[0],out t))continue;
            var time=t>100000000000?DateTimeOffset.FromUnixTimeMilliseconds(t):DateTimeOffset.FromUnixTimeSeconds(t);
            if(Fresh(time.UtcDateTime,ps,role)){active.Add(role);return;}
        }
        foreach(string path in Files(Path.Combine(root,"sessions"),"*.json")){
            int pid;HarnessProcess p;
            if(!int.TryParse(Path.GetFileNameWithoutExtension(path),out pid)||!ps.TryGetValue(pid,out p))continue;
            if(p.Role!=role && !(p.Role==null&&(p.Name=="node.exe"||p.Name=="bun.exe")))continue;
            object session=SmallJson(path);string id=session.Str("sessionId");Guid guid;
            if(!Guid.TryParse(id,out guid) || session.Str("pid")!=pid.ToString())continue;
            DateTimeOffset started;
            if(DateTimeOffset.TryParse(session.Get("processIdentity").Str("procStart"),out started) &&
               Math.Abs((started.UtcDateTime-p.Started).TotalSeconds)>3)continue;
            foreach(string project in Dirs(Path.Combine(root,"projects"))){
                var trace=new FileInfo(Path.Combine(project,id+".jsonl"));
                if(!trace.Exists || trace.LastWriteTimeUtc<p.Started.AddSeconds(-3) || trace.LastWriteTimeUtc<DateTime.UtcNow.AddMinutes(-3))continue;
                if(TraceWorking(Tail(trace.FullName,262144),trace.LastWriteTimeUtc)){active.Add(role);return;}
            }
        }
    }
    internal static bool TraceWorking(string tail,DateTime modified){
        foreach(var line in tail.Split('\n').Reverse()){
            if(line.Length<5)continue;
            object e;try{e=Json.Parse(line);}catch{continue;}
            string kind=e.Str("type"),reason=e.Get("message").Str("stop_reason");
            string status=e.Str("status"),role=e.Str("role");
            if(kind=="result" || reason=="end_turn" || reason=="stop_sequence" || kind=="system" && e.Str("subtype")=="turn_duration")return false;
            if(kind=="message" && role=="assistant" && (status=="completed"||status=="incomplete"||status=="failed"||status=="cancelled"))return false;
            if(kind=="function_call" && (e.Str("name")=="AskUserQuestion"||e.Str("name")=="ask_user_question"))return false;
            if(kind=="user" || kind=="assistant" || kind=="progress" || kind=="function_call" || kind=="function_call_result" || kind=="reasoning" ||
               kind=="message" && (role=="user"||role=="assistant")){
                DateTimeOffset at;
                if(DateTimeOffset.TryParse(e.Str("timestamp"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out at))modified=at.UtcDateTime;
                return modified>=DateTime.UtcNow.AddMinutes(-3);
            }
        }
        return false;
    }
}
}
