using Microsoft.Data.Sqlite;
namespace DiskLens;
record Slice(string Label,long N,long Space);
record Results(long Paths,long Files,long Logical,long Physical,long Unknown,long Indexed,long Pending,long Skipped,List<Entry> Rows,List<Slice> Mix);
record Filter(string Root="",string Keyword="",string Mode="全部",string Ext="",long Minimum=0,int Page=0,bool SmallFirst=false);
sealed partial class Catalog:IDisposable {
    readonly SqliteConnection db;
    public readonly Engine Worker=new();
    public const int PageSize=350;
    public volatile Process? Scanner;
    public Catalog(){
        db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Local.Store("catalog.sqlite"),Pooling=false}.ToString());
        db.Open();
        Exec("""
        PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA temp_store=FILE; PRAGMA cache_size=-32768;
        CREATE TABLE IF NOT EXISTS f(path TEXT PRIMARY KEY COLLATE NOCASE,size INTEGER,alloc INTEGER,mtime INTEGER,ident TEXT,doc TEXT,state TEXT,ext TEXT,scan INTEGER);
        CREATE INDEX IF NOT EXISTS bydoc ON f(doc);
        CREATE INDEX IF NOT EXISTS bysize ON f(size);
        CREATE INDEX IF NOT EXISTS pending ON f(size) WHERE state='待索引';
        CREATE TABLE IF NOT EXISTS roots(path TEXT PRIMARY KEY COLLATE NOCASE,updated INTEGER,partial INTEGER);
        CREATE TABLE IF NOT EXISTS retired(doc TEXT PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS actions(id INTEGER PRIMARY KEY,src TEXT,dst TEXT,hash TEXT,phase TEXT,stamp INTEGER);
        CREATE TEMP TABLE IF NOT EXISTS hits(k TEXT PRIMARY KEY);
        """);
    }
    public SqliteCommand Cmd(string sql,params object[] args){
        var c=db.CreateCommand();c.CommandText=sql;
        for(int i=0;i<args.Length;i++)c.Parameters.AddWithValue("@p"+i,args[i]);
        return c;
    }
    public int Exec(string sql,params object[] args){using var c=Cmd(sql,args);return c.ExecuteNonQuery();}
    public long Number(string sql,params object[] args){using var c=Cmd(sql,args);return Convert.ToInt64(c.ExecuteScalar());}
    const string cols="path,size,alloc,mtime,ident,doc,state";
    public List<Entry> Read(string sql,params object[] args){
        using var c=Cmd(sql,args);using var r=c.ExecuteReader();var rows=new List<Entry>();
        while(r.Read())rows.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4),r.GetString(5),r.GetString(6)));
        return rows;
    }
    public List<string> Roots(){
        using var c=Cmd("select path from roots order by updated desc");using var r=c.ExecuteReader();
        var roots=new List<string>();while(r.Read())roots.Add(r.GetString(0));return roots;
    }
    public string Stamp(){
        var n=Number("select coalesce(max(updated),0) from roots");
        if(n==0)return "尚无扫描记录";
        return "上次扫描 "+new DateTime(n,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm")+(Number("select count(*) from roots where partial>0")>0?" · 部分目录未覆盖":"");
    }
    static string Like(string s)=>s.Replace("!","!!").Replace("%","!%").Replace("_","!_");
    static string Range(string root)=>root==""?"%":Like(Local.Prefix(root))+"%";
    public static string Supported(string p,long len){
        if(!Local.Doc(p))return "仅空间";
        if(len>64L*1024*1024)return "超过限制";
        if(Local.Denied(p))return "已排除";
        return "待索引";
    }
    public async Task Scan(string root,Action<string> progress,CancellationToken token){
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if(!Local.LocalPath(root)||Local.Private(root)||!Directory.Exists(root)||Local.HasLink(root))
          throw new IOException("请选择 C 或 D 盘上的本地目录，避开程序、索引及链接目录。");
        string output=Local.Store(@"tmp\"+Guid.NewGuid().ToString("N")+".json");
        long stamp=DateTime.UtcNow.Ticks;
        try{
            progress("WinDirStat 正在扫描 "+root+"，完成后导入文件目录…");
            using var p=Local.Start(Local.Bin(@"engine\WinDirStat-portable.exe"),["/SaveTo",output,root]);
            Scanner=p;
            using var kill=token.Register(()=>{try{p.Kill(true);}catch{}});
            await p.WaitForExitAsync(token);
            token.ThrowIfCancellationRequested();
            if(!File.Exists(output))throw new IOException("WinDirStat 未写出结果。请检查所选位置和可用空间。");
            bool partial=p.ExitCode!=0,hasRoot=false;
            using var tx=db.BeginTransaction();
            string pattern=Range(root);
            using var cmd=Cmd("""
              INSERT INTO f(path,size,alloc,mtime,ident,doc,state,ext,scan) VALUES(@a,@b,@c,@d,@e,@g,@h,@i,@j)
              ON CONFLICT(path) DO UPDATE SET path=excluded.path,size=excluded.size,alloc=excluded.alloc,
              mtime=excluded.mtime,ident=excluded.ident,doc=excluded.doc,
              state=CASE WHEN f.doc=excluded.doc AND excluded.doc<>'' AND f.state IN ('已索引','部分正文') THEN f.state ELSE excluded.state END,
              ext=excluded.ext,scan=excluded.scan
              """);
            cmd.Transaction=tx;
            foreach(var key in new[]{"a","b","c","d","e","g","h","i","j"})cmd.Parameters.AddWithValue("@"+key,0);
            cmd.Prepare();
            using(var old=Cmd("INSERT OR IGNORE INTO retired SELECT doc FROM f WHERE path LIKE @p0 ESCAPE '!' AND doc<>''",pattern)){old.Transaction=tx;old.ExecuteNonQuery();}
            await using var file=new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read,262144,true);
            int count=0;
            await foreach(var row in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(file,cancellationToken:token)){
                if(!row.TryGetProperty("Name",out var v))throw new IOException("扫描结果字段不匹配，请使用随附的扫描器。");
                string path=v.GetString()??"";
                uint flags=Convert.ToUInt32(row.GetProperty("WinDirStat Attributes").GetString(),16);
                if((flags&0x4000)!=0)partial=true;
                if((flags&6)!=0 && string.Equals(Path.TrimEndingDirectorySeparator(path),root,StringComparison.OrdinalIgnoreCase))hasRoot=true;
                if((flags&8)==0||!path.StartsWith(Local.Prefix(root),StringComparison.OrdinalIgnoreCase)||!Local.LocalPath(path)||Local.Private(path))continue;
                long bytes=row.GetProperty("Logical Size").GetInt64();
                long alloc=row.GetProperty("Physical Size").ValueKind==JsonValueKind.Number?row.GetProperty("Physical Size").GetInt64():-1;
                string idx=row.GetProperty("Index").GetString()??"";
                string identity=idx.Length<3||idx[2..].All(c=>c=='0')?path:char.ToUpperInvariant(path[0])+"-"+idx;
                string state=Supported(path,bytes),key="";
                long time=row.GetProperty("Last Change").TryGetDateTimeOffset(out var dt)?dt.UtcTicks:DateTime.UnixEpoch.Ticks;
                if(state=="待索引"){
                    try{
                        var fi=new FileInfo(path);
                        if((fi.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Encrypted|FileAttributes.System))!=0||fi.Length!=bytes)state="已排除";
                        else {time=fi.LastWriteTimeUtc.Ticks;key=Local.Token(path,bytes,time);}
                    }catch{state="不可读";}
                }
                object[] values=[path,bytes,alloc,time,identity,key,state,Path.GetExtension(path).ToLowerInvariant(),stamp];
                for(int i=0;i<values.Length;i++)cmd.Parameters[i].Value=values[i];
                cmd.ExecuteNonQuery();
                if(++count%4000==0)progress($"已导入 {count:N0} 条路径 · {file.Position*100/Math.Max(1,file.Length)}%");
            }
            if(!hasRoot&&count==0)throw new IOException("未能验证扫描范围，已保留原有索引。");
            if(p.ExitCode!=0)throw new IOException("扫描进程报告未完成，已保留原有索引。请改选可读目录。");
            using var finish=Cmd("""
              DELETE FROM f WHERE path LIKE @p0 ESCAPE '!' AND scan<>@p1;
              DELETE FROM retired WHERE EXISTS(SELECT 1 FROM f WHERE f.doc=retired.doc);
              INSERT OR REPLACE INTO roots VALUES(@p2,@p1,@p3)
              """,pattern,stamp,root,partial?1:0);
            finish.Transaction=tx;finish.ExecuteNonQuery();token.ThrowIfCancellationRequested();tx.Commit();
            progress($"已记录 {count:N0} 个文件路径"+(partial?"，部分目录受限。":"。"));
        }finally{Scanner=null;try{File.Delete(output);}catch{}}
    }
    public void Index(string root,Action<string> progress,CancellationToken token){
        string pattern=Range(root);
        while(Number("select count(*) from retired")>0){
            var retired=new List<string>();
            using(var q=Cmd("select doc from retired limit 300"))using(var rd=q.ExecuteReader())while(rd.Read())retired.Add(rd.GetString(0));
            foreach(var k in retired)if(Worker.Send("D\t"+k,token)!="OK")throw new IOException("未能移除旧索引。");
            if(Worker.Send("C",token)!="OK")throw new IOException("无法提交索引。");
            using var t=db.BeginTransaction();
            foreach(var k in retired){using var del=Cmd("delete from retired where doc=@p0",k);del.Transaction=t;del.ExecuteNonQuery();}t.Commit();
        }
        var total=Number("select count(*) from f where state='待索引' and path like @p0 escape '!'",pattern);
        int i=0,errors=0;
        while(i<total){
            token.ThrowIfCancellationRequested();
            if(new DriveInfo(Path.GetPathRoot(Local.Data)!).AvailableFreeSpace<2L*1024*1024*1024 || Directory.EnumerateFiles(Local.Data,"*",SearchOption.AllDirectories).Sum(f=>new FileInfo(f).Length)>10L*1024*1024*1024)
                throw new IOException("索引已达 10 GiB 或可用空间不足 2 GiB。空间扫描仍可使用。");
            var rows=Read($"select {cols} from f where state='待索引' and path like @p0 escape '!' order by size limit 125",pattern);
            if(rows.Count==0)break;
            var states=new List<(string,string)>();
            foreach(var row in rows){
                token.ThrowIfCancellationRequested();
                if(i%10==0)progress($"正文索引 {i:N0} / {total:N0}   ·   {row.Name}");
                string state;
                try{
                    row.Verify();
                    using var hold=new FileStream(row.Full,FileMode.Open,FileAccess.Read,FileShare.Read);
                    row.Verify();
                    state=Worker.Send($"I\t{row.Key}\t{Local.B64(row.Full)}",token) switch {
                        "OK"=>"已索引","CUT"=>"部分正文","EMPTY"=>"无文字",_=>"解析失败"};
                }catch(OperationCanceledException){throw;}catch(UnauthorizedAccessException){state="无权限";}
                catch(IOException ex) when(!ex.Message.Contains("解析进程")){state="不可读";}
                if(state is not ("已索引" or "部分正文"))errors++;
                states.Add((row.Full,state));i++;
            }
            if(Worker.Send("C",token)!="OK")throw new IOException("无法写入本地索引。");
            using var tx=db.BeginTransaction();
            using var c=Cmd("update f set state=@p0 where path=@p1","","");c.Transaction=tx;
            foreach(var (p,state) in states){c.Parameters[0].Value=state;c.Parameters[1].Value=p;c.ExecuteNonQuery();}
            tx.Commit();
        }
        progress($"新增处理 {i:N0} 份文档，未提取到文字或不可读 {errors:N0} 份。");
    }

    public Results Search(Filter f,CancellationToken token,Action<string> progress){
        string keyword=f.Keyword.Trim();
        bool searchBody=keyword!=""&& f.Mode!="文件名";
        if(keyword.Length>180)throw new IOException("搜索词请控制在 180 字内。");
        Exec("delete from hits");
        if(searchBody){
            progress("正在检索正文…");
            using var tx=db.BeginTransaction();using var c=Cmd("insert or ignore into hits values(@p0)","");c.Transaction=tx;
            if(Worker.Send("S\t"+Local.B64(keyword),token,block=>{
                foreach(var k in block.Split(' ',StringSplitOptions.RemoveEmptyEntries)){c.Parameters[0].Value=k;c.ExecuteNonQuery();}
            })!="OK")throw new IOException("正文检索失败。");
            tx.Commit();
        }
        string range=Range(f.Root);
        string clause=keyword==""?"1":f.Mode switch {
            "文件名"=>"instr(lower(leaf(path)),lower(@p1))>0",
            "正文"=>"doc in (select k from hits)",
            _=>"(doc in (select k from hits) or instr(lower(leaf(path)),lower(@p1))>0)"};
        db.CreateFunction<string,string>("leaf",p=>Path.GetFileName(p),isDeterministic:true);
        Exec("drop table if exists temp.chosen");
        token.ThrowIfCancellationRequested();
        Exec($"create temp table chosen as select rowid as rid,ident,alloc,size,ext,state from f where path like @p0 escape '!' and ({clause}) and (@p2='' or ext=@p2) and size>=@p3",range,keyword,f.Ext,f.Minimum);
        token.ThrowIfCancellationRequested();
        Exec("create index selected_file on chosen(ident)");
        long count,logical,files,physical,missing,indexed,pending,skipped;
        using(var c=Cmd("select count(*),total(size),count(*) filter (where state in ('已索引','部分正文')),count(*) filter(where state='待索引'),count(*) filter(where state not in ('已索引','待索引','仅空间')) from chosen"))
        using(var r=c.ExecuteReader()){r.Read();count=r.GetInt64(0);logical=(long)r.GetDouble(1);indexed=r.GetInt64(2);pending=r.GetInt64(3);skipped=r.GetInt64(4);}
        using(var c=Cmd("select count(*),total(max(b,0)),count(*) filter(where b<0) from (select max(alloc) b from chosen group by ident)"))
        using(var r=c.ExecuteReader()){r.Read();files=r.GetInt64(0);physical=(long)r.GetDouble(1);missing=r.GetInt64(2);}
        var mix=new List<Slice>();
        using(var c=Cmd("select e,count(*),total(max(b,0)) as n from (select min(ext) e,max(alloc) b from chosen group by ident) group by e order by n desc limit 7"))
        using(var r=c.ExecuteReader())while(r.Read())mix.Add(new(r.GetString(0)==""?"无扩展名":r.GetString(0),r.GetInt64(1),(long)r.GetDouble(2)));
        string direction=f.SmallFirst?"asc":"desc";
        var rows=Read($"select {cols} from f where rowid in (select rid from chosen order by size {direction},rid limit {PageSize} offset @p0) order by size {direction},rowid",f.Page*PageSize);
        return new(count,files,logical,physical,missing,indexed,pending,skipped,rows,mix);
    }
    public List<Entry> Ranked(string q,CancellationToken token){
        var results=new List<Entry>();
        using var find=Cmd($"select {cols} from f where doc=@p0 and rowid in (select rid from chosen) limit 1","");
        Worker.Send("R\t"+Local.B64(q),token,batch=>{
            foreach(string key in batch.Split(' ',StringSplitOptions.RemoveEmptyEntries)){
                if(results.Count>=12)break;
                find.Parameters[0].Value=key;
                using var r=find.ExecuteReader();
                if(r.Read())results.Add(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4),r.GetString(5),r.GetString(6)));
            }
        });
        return results;
    }
    public List<Entry> Examples(int n)=>Read($"select {cols} from f where rowid in (select rid from chosen where state in ('已索引','部分正文') group by ident order by max(size) desc limit @p0)",n);
    public List<Entry> Duplicates(CancellationToken ct,Action<string> progress){
        var matches=Read($"""
        select {cols} from f where rowid in (select min(rid) from chosen where size>0 and size in
        (select size from chosen where size>0 group by size having count(distinct ident)>1)
        group by ident order by size desc limit 400) order by size desc
        """);
        var seen=new Dictionary<string,List<Entry>>();
        int i=0;
        foreach(var x in matches){
            ct.ThrowIfCancellationRequested();progress($"逐字节校验主数据流 {++i} / {matches.Count}   ·   {x.Name}");
            try{x.Verify();using var handle=File.OpenRead(x.Full);
                var key=Convert.ToHexString(SHA256.HashDataAsync(handle,ct).AsTask().GetAwaiter().GetResult());
                if(!seen.ContainsKey(key))seen[key]=[];
                seen[key].Add(x);
            }catch(OperationCanceledException){throw;}catch{}
        }
        return seen.Values.Where(g=>g.Count>1).SelectMany((g,n)=>g.Select(x=>x with{State=$"相同组 {n+1}"})).ToList();
    }
    public void Purge(CancellationToken token){
        if(Worker.Send("X",token)!="OK")throw new IOException("索引正在使用，无法清除。");
        Exec("BEGIN IMMEDIATE;DELETE FROM f;DELETE FROM roots;DELETE FROM retired;DELETE FROM hits;DROP TABLE IF EXISTS temp.chosen;COMMIT;PRAGMA wal_checkpoint(TRUNCATE);VACUUM;");
    }
    public void Dispose(){Worker.Dispose();db.Dispose();}
}
