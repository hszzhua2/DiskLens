using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
namespace DiskLens;

sealed record MovePlan(Entry Item,string Target,string? Expected=null){
    public string Source=>Item.Full;
    public bool Cross=>char.ToUpperInvariant(Source[0])!=char.ToUpperInvariant(Target[0]);
    public string Effect=>Cross?$"{Source[0]} → {Target[0]}　{Item.Size}":"同盘 · 0 B";
}

static class Organizer {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct StreamInfo {
        public long size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=296)]public string name;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct NativeInfo{
        public uint attributes,created1,created2,access1,access2,write1,write2,volume,high,low,links,idHigh,idLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstStreamW(string path,int level,out StreamInfo data,int flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextStreamW(IntPtr handle,out StreamInfo data);
    [DllImport("kernel32.dll")]static extern bool FindClose(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint disposition,uint attrs,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle f,out NativeInfo info);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle f,int mode,byte[] data,uint len);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CopyFileW(string from,string to,bool failIfExists);
    static Win32Exception WinErr()=>new(Marshal.GetLastWin32Error());
    public static void Validate(MovePlan m){
        m.Item.Verify();
        string file=Path.GetFileName(m.Target);
        if(!Local.LocalPath(m.Target)||Local.Denied(m.Target)||m.Target!=Path.GetFullPath(m.Target)||file.EndsWith(' ')||file.EndsWith('.')||file.Length>240||
           Path.GetFileNameWithoutExtension(file).Trim()==""||file.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
           Regex.IsMatch(file,@"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)")||
           Path.GetExtension(m.Source)!=Path.GetExtension(m.Target))
            throw new IOException("目标名称或扩展名不符合要求。");
        if((File.GetAttributes(m.Source)&(FileAttributes.ReadOnly|FileAttributes.Hidden|FileAttributes.System|FileAttributes.Encrypted|FileAttributes.SparseFile))!=0)
            throw new IOException("跳过隐藏、只读、稀疏或受保护的文件。");
        if(Regex.IsMatch(m.Source,@"(?i)\.(exe|dll|sys|msi|bat|cmd|ps1|lnk|url|vbs|com|scr|reg|db|sqlite|vhdx?)$"))
            throw new IOException("程序、数据库和系统文件不参与整理。");
        string parent=Path.GetDirectoryName(m.Target)!;
        if(parent.Length<=3)throw new IOException("请指定一个普通文件夹作为目标。");
        Local.Require(parent,true);
        if(File.Exists(m.Target)||Directory.Exists(m.Target)||Local.HasLink(m.Target))throw new IOException("目标路径已存在或为链接，未覆盖。");
        if(m.Cross&&new DriveInfo(Path.GetPathRoot(m.Target)!).AvailableFreeSpace<m.Item.Bytes+10485760)throw new IOException("目标卷可用空间不足。");
    }
    static FileStream Open(string path,bool movable,Entry? expected=null){
        var handle=CreateFileW(path,0x80000000u|(movable?0x10000u:0),1,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
        if(handle.IsInvalid)throw WinErr();
        try{
            if(!GetFileInformationByHandle(handle,out var n))throw WinErr();
            if(n.links!=1||(n.attributes&0x400)!=0)throw new IOException("文件存在硬链接或重解析点，已跳过。");
            if(expected!=null){
                var id=$"{char.ToUpperInvariant(path[0])}-0x{n.idHigh:X8}{n.idLow:X8}";
                if(expected.Identity.Length==20&&expected.Identity[1]=='-'&&!id.Equals(expected.Identity,StringComparison.OrdinalIgnoreCase))throw new IOException("源文件身份发生变化。");
                expected.Verify();
            }
            return new FileStream(handle,FileAccess.Read);
        }catch{handle.Dispose();throw;}
    }
    static string Hash(string path,FileStream stream,CancellationToken ct){
        string digest(Stream input)=>Convert.ToHexString(SHA256.HashDataAsync(input,ct).AsTask().GetAwaiter().GetResult());
        stream.Position=0;
        var hashes=new SortedDictionary<string,string>(StringComparer.Ordinal){[""]=digest(stream)};
        var h=FindFirstStreamW(path,0,out var info,0);
        if(h==new IntPtr(-1))throw WinErr();
        try{
            do{
                if(info.name=="::$DATA")continue;
                using var other=CreateFileW(path+info.name,0x80000000,5,IntPtr.Zero,3,0,IntPtr.Zero);
                if(other.IsInvalid)throw WinErr();
                using var s=new FileStream(other,FileAccess.Read);hashes[info.name]=digest(s);
            }while(FindNextStreamW(h,out info));
            if(Marshal.GetLastWin32Error()!=38)throw WinErr();
        }finally{FindClose(h);}
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(hashes)));
    }
    static void RenameHandle(FileStream s,string target){
        byte[] name=Encoding.Unicode.GetBytes(target),buffer=new byte[22+name.Length];
        BitConverter.GetBytes(name.Length).CopyTo(buffer,16);
        name.CopyTo(buffer,20);
        if(!SetFileInformationByHandle(s.SafeFileHandle,3,buffer,(uint)buffer.Length))throw WinErr();
    }
    public static void Run(Catalog db,MovePlan m,CancellationToken ct,bool undo=false){
        Validate(m);
        string src=m.Source,dst=m.Target;
        string sig;
        using(var origin=Open(src,false,m.Item))sig=Hash(src,origin,ct);
        if(m.Expected!=null&&m.Expected!=sig)throw new IOException("文件内容有变化，不执行撤销。");
        db.Exec("insert into actions(src,dst,hash,phase,stamp)values(@p0,@p1,@p2,'准备',@p3)",src,dst,sig,DateTime.UtcNow.Ticks);
        long action=db.Number("select last_insert_rowid()");
        void Log(string state)=>db.Exec("update actions set phase=@p0 where id=@p1",state,action);
        ct.ThrowIfCancellationRequested();
        if(!m.Cross){
            using var handle=Open(src,true,m.Item);
            if(Hash(src,handle,ct)!=sig)throw new IOException("源内容已改变。");
            Local.Require(Path.GetDirectoryName(dst)!,true);ct.ThrowIfCancellationRequested();
            RenameHandle(handle,dst);
            Log("已更名，复核中");
            if(Hash(dst,handle,CancellationToken.None)!=sig)throw new IOException("路径已变化，复核异常，请检查目标文件。");
        }else{
            string temp=Path.Combine(Path.GetDirectoryName(dst)!,".disklens-"+Guid.NewGuid().ToString("N")+".partial");
            Log("复制中 "+temp);
            using(var hold=Open(src,false,m.Item)){
                if(!CopyFileW(src,temp,true))throw WinErr();
            }
            using var original=Open(src,true,m.Item);
            using var staging=Open(temp,true);
            if(Hash(temp,staging,ct)!=sig||Hash(src,original,ct)!=sig)throw new IOException("跨盘校验失败，已保留源文件。");
            ct.ThrowIfCancellationRequested();Local.Require(Path.GetDirectoryName(dst)!,true);
            RenameHandle(staging,dst);
            Log("目标已建立，待确认源文件");
            if(Hash(dst,staging,ct)!=sig)throw new IOException("目标复核失败，已保留源文件。");
            ct.ThrowIfCancellationRequested();
            // Only retire the locked original after the destination streams have all been verified.
            if(!SetFileInformationByHandle(original.SafeFileHandle,4,[1,0,0,0],4))throw new IOException("两份文件均已保留，原路径未能移除。");
        }
        if(File.Exists(src)||!File.Exists(dst))throw new IOException("请检查源和目标，无法确认路径变化。");
        if(undo){
            db.Exec("update actions set phase='已撤销' where id=(select max(id) from actions where phase='完成' and dst=@p0 and src=@p1)",src,dst);
            Log("反向操作完成");
        }else Log("完成");
        var fi=new FileInfo(dst);
        var state=Catalog.Supported(dst,fi.Length);
        var key=state=="待索引"?Local.Token(dst,fi.Length,fi.LastWriteTimeUtc.Ticks):"";
        using var newHandle=Open(dst,false);
        long allocated=GetFileInformationByHandleEx(newHandle.SafeFileHandle,1,out var sizes,24)?sizes.allocation:m.Item.Alloc;
        db.Exec("""
        BEGIN IMMEDIATE;
        INSERT OR IGNORE INTO retired SELECT doc FROM f WHERE path=@p0 AND doc<>'';
        DELETE FROM f WHERE path=@p0;
        INSERT OR REPLACE INTO f VALUES(@p1,@p2,@p3,@p4,@p1,@p5,@p6,@p7,@p8);
        COMMIT
        """,src,dst,fi.Length,allocated,fi.LastWriteTimeUtc.Ticks,key,state,Path.GetExtension(dst).ToLowerInvariant(),DateTime.UtcNow.Ticks);
    }
    [StructLayout(LayoutKind.Sequential)]struct Info{public long allocation,end;public uint links,flags;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandleEx(SafeFileHandle f,int type,out Info info,uint length);
    public static MovePlan Last(Catalog db){
        using var c=db.Cmd("select src,dst,hash from actions where phase='完成' order by id desc limit 1");using var r=c.ExecuteReader();
        if(!r.Read())throw new IOException("暂无可撤销的成功操作。");
        var fi=new FileInfo(r.GetString(1));if(!fi.Exists)throw new IOException("最近一次整理的文件已不在目标位置。");
        return new(new(fi.FullName,fi.Length,fi.Length,fi.LastWriteTimeUtc.Ticks,fi.FullName,Local.Token(fi.FullName,fi.Length,fi.LastWriteTimeUtc.Ticks),""),r.GetString(0),r.GetString(2));
    }
}
