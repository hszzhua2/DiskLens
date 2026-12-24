using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace DiskLens;

// The notification area owns a copy of the icon only while our window is hidden.
sealed class Tray : IDisposable {
    const int Callback=0x805D;
    const uint Add=0,Modify=1,Delete=2,SetVersion=4,IconId=32;
    readonly int taskbarCreated=RegisterWindowMessageW("TaskbarCreated");
    readonly HwndSource source;
    readonly MainWindow owner;
    NotifyData data;
    bool active,modern,menuOpen,disposed;
    public bool Active=>active;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct NotifyData{
        public uint Size;
        public nint Hwnd;
        public uint Id,Flags,Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
        public uint State,Mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }
    [StructLayout(LayoutKind.Sequential)]struct Pt{public int X,Y;}
    [DllImport("shell32.dll",ExactSpelling=true)]static extern bool Shell_NotifyIconW(uint action,ref NotifyData data);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint ExtractIconExW(string file,int index,nint large,out nint small,uint count);
    [DllImport("user32.dll")]static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int RegisterWindowMessageW(string text);
    [DllImport("user32.dll")]static extern nint CreatePopupMenu();
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern bool AppendMenuW(nint menu,uint flags,nuint command,string? title);
    [DllImport("user32.dll")]static extern bool SetMenuDefaultItem(nint menu,uint command,bool byPosition);
    [DllImport("user32.dll")]static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")]static extern uint TrackPopupMenuEx(nint menu,uint flags,int x,int y,nint hwnd,nint exclude);
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]static extern bool PostMessageW(nint hwnd,uint msg,nint w,nint l);

    public Tray(MainWindow window){
        owner=window;
        var handle=new WindowInteropHelper(owner).Handle;
        source=HwndSource.FromHwnd(handle)!;
        data=new(){Size=(uint)Marshal.SizeOf<NotifyData>(),Hwnd=handle,Id=IconId,
                   Message=Callback,Flags=1|2|4|0x80,Tip="",Title="",Info=""};
        source.AddHook(Hook);
    }
    static string Label(bool busy)=>busy?"磁盘助手 · 任务进行中\n单击恢复窗口，右键查看菜单":"磁盘助手 · 单击恢复窗口\n右键查看菜单";
    public bool AddIcon(bool busy){
        if(disposed)return false;
        if(active)return true;
        if(data.Icon==0){
            var count=ExtractIconExW(Environment.ProcessPath!,0,0,out data.Icon,1);
            if(count!=1||data.Icon==0)return false;
        }
        data.Tip=Label(busy);
        active=Shell_NotifyIconW(Add,ref data)||Shell_NotifyIconW(Modify,ref data);
        if(active){
            data.Version=4;
            modern=Shell_NotifyIconW(SetVersion,ref data);
        }
        return active;
    }
    public void Update(bool busy){
        if(!active)return;
        data.Tip=Label(busy);
        if(!Shell_NotifyIconW(Modify,ref data))Reconnect();
    }
    void Reconnect(){
        if(!active||disposed)return;
        active=false;
        if(!AddIcon(owner.IsBusy))owner.OpenExisting();
    }
    public void Remove(){
        if(!active)return;
        active=false;
        Shell_NotifyIconW(Delete,ref data);
    }
    nint Hook(nint hwnd,int msg,nint w,nint l,ref bool handled){
        if(!active||disposed)return 0;
        if(msg==taskbarCreated&&msg!=0){
            owner.Dispatcher.InvokeAsync(Reconnect);
            return 0;
        }
        if(msg!=Callback)return 0;
        handled=true;
        long id=modern?(l.ToInt64()>>16)&65535:w.ToInt64();
        if(id!=IconId)return 0;
        var code=(int)(l.ToInt64()&65535);
        if(code is 0x400 or 0x401 or 0x202){
            owner.Dispatcher.InvokeAsync(()=>{if(active&&!menuOpen)owner.OpenExisting();});
        }else if(code==(modern?0x7B:0x205)&&!menuOpen){
            Pt pos;
            if(modern)pos=new(){X=unchecked((short)w.ToInt64()),Y=unchecked((short)(w.ToInt64()>>16))};
            else GetCursorPos(out pos);
            if(pos.X==-1&&pos.Y==-1)GetCursorPos(out pos);
            owner.Dispatcher.InvokeAsync(()=>Menu(pos));
        }
        return 0;
    }
    void Menu(Pt point){
        if(menuOpen||!active)return;
        var menu=CreatePopupMenu();
        if(menu==0){owner.OpenExisting();return;}
        menuOpen=true;
        uint command;
        try{
            AppendMenuW(menu,0,1,"打开磁盘助手(&O)");
            SetMenuDefaultItem(menu,1,false);
            if(!owner.MiniVisible)AppendMenuW(menu,0,3,"迷你悬浮窗(&M)");
            AppendMenuW(menu,0x800,0,null);
            AppendMenuW(menu,owner.IsBusy?1u:0u,2,owner.IsBusy?"任务进行中，完成后可退出":"退出磁盘助手(&X)");
            SetForegroundWindow(data.Hwnd);
            command=TrackPopupMenuEx(menu,0x100|0x2|0x8|0x20,point.X,point.Y,data.Hwnd,0);
            PostMessageW(data.Hwnd,0,0,0);
        }finally{DestroyMenu(menu);menuOpen=false;}
        if(active)Choose(command);
    }
    internal void Choose(uint command){
        if(!active)return;
        if(command==1)owner.OpenExisting();
        else if(command==2&&!owner.IsBusy)owner.Close();
        else if(command==3)owner.ShowMini();
    }
#if SELFTEST
    internal bool SimulateClick()=>PostMessageW(data.Hwnd,Callback,modern?0:(nint)IconId,
                        modern?(nint)((IconId<<16)|0x400):0x202);
    internal bool SimulateRecreation()=>PostMessageW(data.Hwnd,(uint)taskbarCreated,0,0);
#endif
    public void Dispose(){
        if(disposed)return;
        disposed=true;Remove();
        if(!source.IsDisposed)source.RemoveHook(Hook);
        if(data.Icon!=0){DestroyIcon(data.Icon);data.Icon=0;}
    }
}

public partial class MainWindow{
    Tray? tray;
    bool isClosed;
    WindowState previousState=WindowState.Normal;
    internal bool IsBusy=>cancel!=null;
    void InitializeTray(){
        SourceInitialized+=(_,_)=>{
            tray=new Tray(this);
            if(WindowState!=WindowState.Minimized)previousState=WindowState;
        };
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized){previousState=WindowState;return;}
            Dispatcher.InvokeAsync(()=>{
                if(!isClosed&&IsVisible&&WindowState==WindowState.Minimized)HideToTray();
            });
        };
        Closed+=(_,_)=>{isClosed=true;CloseMini();tray?.Dispose();Monitor.End();};
    }
    void IntoTray(object s,RoutedEventArgs e)=>HideToTray();
    void HideToTray(){
        if(!IsVisible||isClosed)return;
        // Do not take away the taskbar button unless the Shell accepted our icon.
        if(tray==null||!tray.AddIcon(IsBusy)){
            Status.Text="系统托盘暂不可用，可从任务栏恢复窗口。";
            return;
        }
        Monitor.End();
        Hide();
    }
    internal void OpenExisting(){
        if(isClosed)return;
        bool hidden=!IsVisible;
        if(hidden)Show();
        CloseMini();
        if(WindowState==WindowState.Minimized)WindowState=previousState;
        tray?.Remove();
        if(hidden&&Theme.Instrument)Monitor.Begin();
        if(!App.Test){
            Window front=OwnedWindows.OfType<Window>().LastOrDefault(x=>x.IsVisible)??this;
            if(front.WindowState==WindowState.Minimized)front.WindowState=WindowState.Normal;
            front.Activate();
        }
    }
    internal void BeforeDialog(){
        if(!IsVisible||WindowState==WindowState.Minimized)OpenExisting();
    }
}
