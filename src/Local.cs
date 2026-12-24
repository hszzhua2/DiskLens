using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
namespace DiskLens;
static class Local
{
    public static readonly string Base=AppContext.BaseDirectory;
    public static string Data="";
    public static string Bin(string s)=>Path.Combine(Base,s);
    public static string Store(string s)=>Path.Combine(Data,s);
    public static void Init(bool test){
        var uid=WindowsIdentity.GetCurrent().User!;
        Data=test?Path.GetFullPath(Path.Combine(Base,@"..\..\test-"+Guid.NewGuid().ToString("N"))):
            Path.Combine(@"D:\DiskAssistantData",uid.Value);
        if(!test&& !Directory.Exists(@"D:\"))throw new IOException("未找到 D 盘，索引没有改写到其他盘。");
        if(HasLink(Data))throw new IOException("索引路径不能包含重解析点。");
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new FileSystemAccessRule(uid,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        if(!Directory.Exists(Data)) new DirectoryInfo(Data).Create(acl);
        else if(!test){
            var security=new DirectoryInfo(Data).GetAccessControl();
            if(!security.AreAccessRulesProtected || !uid.Equals(security.GetOwner(typeof(SecurityIdentifier))))throw new IOException("现有索引目录的权限或所有者异常。");
        }
        Directory.CreateDirectory(Store("tmp"));
    }
    public static string Size(long n){
        string[] u=["B","KiB","MiB","GiB","TiB"];
        double v=n; int i=0;
        while(v>=1024&&i<4){v/=1024;i++;}
        return $"{v:0.##} {u[i]}";
    }
    public static string Prefix(string s)=>Path.TrimEndingDirectorySeparator(s).TrimEnd('\\')+"\\";
    public static bool In(string p,string root)=>p.StartsWith(Prefix(root),StringComparison.OrdinalIgnoreCase)||string.Equals(Path.TrimEndingDirectorySeparator(p),Path.TrimEndingDirectorySeparator(root),StringComparison.OrdinalIgnoreCase);
    public static bool LocalPath(string p)=>Regex.IsMatch(p,@"^[cCdD]:\\") && !p.AsSpan(2).Contains(':') && Path.IsPathFullyQualified(p);
    public static bool HasLink(string p){
        for(string? cur=p;cur!=null;cur=Path.GetDirectoryName(cur)){
            try{var at=File.GetAttributes(cur);if((at&(FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x400000|(FileAttributes)0x40000))!=0)return true;}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        }
        return false;
    }
    public static bool Private(string p){
#if SELFTEST
        if(Smoke.Other!=""&&In(p,Smoke.Other))return false;
#endif
        return In(p,Data)|| In(p,Base)||In(p,@"D:\DiskAssistantData");
    }
    static readonly Regex Blocked=new(@"(?i)(?:^|\\)(Windows|Program Files(?: \(x86\))?|ProgramData|PerfLogs|\$Recycle\.Bin|System Volume Information|AppData|Recovery|Boot|MSOCache|\.ssh|\.gnupg|\.aws|\.azure|\.git|\.codex|\.cache|\.vscode|node_modules|\.nuget|\.venv|\.kube|Cookies|Local Settings|\.env(?:\..*)?|id_rsa|credentials(?:\..*)?|.*\.(pem|key|kdbx|pfx))(?=\\|$)",RegexOptions.Compiled);
    public static bool Denied(string p)=>!LocalPath(p)||Private(p)||Blocked.IsMatch(p);
    public static bool Doc(string p)=>Regex.IsMatch(p,@"(?i)\.(txt|md|log|rst|csv|tsv|pdf|docx?|xlsx?|pptx?)$");
    public static void Require(string p,bool dir=false){
        if(Denied(p)||HasLink(p)||!(dir?Directory.Exists(p):File.Exists(p))||(File.GetAttributes(p)&(FileAttributes.System|FileAttributes.Encrypted))!=0)
            throw new IOException("位置受保护、已变化、属于链接或文件不在本机可用范围内。");
    }
    public static string Token(string p,long n,long t)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{p}\t{n}\t{t}")));
    public static string B64(string s)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
    public static string Un64(string s)=>Encoding.UTF8.GetString(Convert.FromBase64String(s));
    public static string Clip(string t,int n)=>t.Length<=n?t:t[..n];
    public static string Anchor(string body,string question){
        var tokens=Regex.Matches(question,@"[A-Za-z0-9]{2,}|[\u4e00-\u9fff]{2,}").Select(x=>Clip(x.Value,90)).Take(30).ToArray();
        for(int n=12;n>=2;n--){
            foreach(var w in tokens){
                for(int i=0;i+n<=w.Length;i++){
                    var sub=w.Substring(i,n);
                    if(n==2&&"什么哪些文件要点内容其中这份分析介绍总结怎么是否有关相关文档如何最新".Contains(sub))continue;
                    if(body.Contains(sub,StringComparison.OrdinalIgnoreCase))return sub;
                }
            }
        }
        return "";
    }
    public static string Excerpt(string text,string keyword,int max=540){
        int pos=keyword==""?0:Math.Max(0,text.IndexOf(keyword,StringComparison.OrdinalIgnoreCase));
        int start=Math.Max(0,pos-(max/4));
        var part=Clip(text[start..],max);
        string heading="";
        if(pos>0){
            var ix=text.LastIndexOf("【第 ",pos,StringComparison.Ordinal);
            int end=ix<0?-1:text.IndexOf("页】",ix,StringComparison.Ordinal);
            if(ix>=0&&ix<start&&end>=ix&&end-ix<25)heading=text[ix..(end+2)]+" ";
        }
        return heading+(start==0?"":"…")+part+(start+part.Length<text.Length?"…":"");
    }
    public static Process Start(string file,IEnumerable<string> args,bool io=false){
        var psi=new ProcessStartInfo(file){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Store("tmp"),RedirectStandardInput=io,RedirectStandardOutput=io,RedirectStandardError=io};
        psi.Environment.Remove("DISK_TEST");
        psi.Environment.Remove("JAVA_TOOL_OPTIONS");psi.Environment.Remove("_JAVA_OPTIONS");psi.Environment.Remove("JDK_JAVA_OPTIONS");
        if(io){psi.StandardInputEncoding=new UTF8Encoding(false);psi.StandardOutputEncoding=Encoding.UTF8;}
        foreach(var a in args)psi.ArgumentList.Add(a);
        var proc=Process.Start(psi)??throw new IOException("无法启动本地分析进程。");
        if(io){proc.ErrorDataReceived+=(_,_)=>{};proc.BeginErrorReadLine();}
        try{proc.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
        return proc;
    }
}
sealed class Engine:IDisposable
{
    Process? proc;
    public void Stop(){try{if(proc is {HasExited:false})proc.Kill(true);}catch{}}
    void Start(){
        if(proc is {HasExited:false})return;
        proc?.Dispose();
        string dir=Local.Bin("java");
        proc=Local.Start(Local.Bin(@"jre\bin\java.exe"),[
            "-Xmx768m","-Djava.awt.headless=true","-Dfile.encoding=UTF-8","-Djava.io.tmpdir="+Local.Store("tmp"),
            "-Djavax.xml.accessExternalDTD=","-Djavax.xml.accessExternalSchema=","-Djavax.xml.accessExternalStylesheet=",
            "-XX:-UsePerfData","-cp",$"{dir};{dir}\\engine.jar;{dir}\\lib\\*","DeskWorker",Local.Store("lucene")],true);
    }
    // Main window serializes requests. Search may return arbitrarily many batches.
    public string Send(string msg,CancellationToken token,Action<string>? batch=null){
        token.ThrowIfCancellationRequested();
        Start();
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(batch==null?45:240));
        using var reg=timer.Token.Register(Stop);
        try{
            proc!.StandardInput.WriteLine(msg);proc.StandardInput.Flush();
            for(;;){
                string line=proc.StandardOutput.ReadLine()??throw new IOException("解析进程已退出。");
                if(line.StartsWith("H\t")&&batch!=null){batch(line[2..]);continue;}
                return line;
            }
        }catch{token.ThrowIfCancellationRequested();throw;}
    }
    public string Read(string file,CancellationToken token,out bool cut){
        Local.Require(file);
        using var lease=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        var resp=Send("P\t-\t"+Local.B64(file),token);
        cut=resp.StartsWith("CUT");
        if(!(cut||resp.StartsWith("OK\t")))throw new IOException("无法提取正文。可能已加密、格式不支持或超过 64 MiB。");
        return Local.Un64(resp[(resp.IndexOf('\t')+1)..]);
    }
    public void Dispose(){
        try{if(proc is {HasExited:false}){proc.StandardInput.WriteLine("Q");proc.StandardInput.Flush();if(!proc.WaitForExit(2200))Stop();}}catch{Stop();}
        proc?.Dispose();
    }
}
public sealed record Entry(string Full,long Bytes,long Alloc,long Modified,string Identity,string Key,string State) {
    public string Name=>Path.GetFileName(Full);
    public string Dir=>Path.GetDirectoryName(Full)??"";
    public string Type=>Path.GetExtension(Full).TrimStart('.').ToUpperInvariant();
    public string Size=>Local.Size(Bytes);
    public string Space=>Alloc<0?"未知":Local.Size(Alloc);
    public string Changed=>new DateTime(Modified,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd");
    public void Verify(){
        Local.Require(Full);
        var f=new FileInfo(Full);
        if(f.Length!=Bytes||f.LastWriteTimeUtc.Ticks/10000000!=Modified/10000000||(Key!=""&&Local.Token(Full,Bytes,f.LastWriteTimeUtc.Ticks)!=Key))
          throw new IOException("文件已改变，请刷新后再试。");
    }
}
