using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Automation;
namespace DiskLens;

sealed record MiniSettings(int? X,int? Y,int Transparency,bool Pinned){
    static string FileName=>Local.Store("mini.json");
    public static MiniSettings Read(){
        try{
            if(File.Exists(FileName)&&JsonSerializer.Deserialize<MiniSettings>(File.ReadAllText(FileName)) is {} s)
                return s with { Transparency=5*Math.Clamp(s.Transparency/5,0,12) };
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException){}
        return new(null,null,0,true);
    }
    public void Save(){
        string tmp=FileName+".tmp";
        File.WriteAllText(tmp,JsonSerializer.Serialize(this));File.Move(tmp,FileName,true);
    }
}

public partial class MiniWindow:Window{
    readonly MainWindow home;
    readonly DispatcherTimer diskPoll=new(){Interval=TimeSpan.FromSeconds(5)};
    readonly DispatcherTimer persist=new(){Interval=TimeSpan.FromMilliseconds(350)};
    readonly nint parentHandle;
    nint handle;
    Point? start;
    bool closed;
    public MiniWindow(MainWindow main){
        home=main;
        parentHandle=new WindowInteropHelper(main).Handle;
        InitializeComponent();
        var saved=MiniSettings.Read();
        ShowActivated=!App.Test;
        if(App.Test){Left=-6200;Top=0;}
        Pinned.IsChecked=Topmost=saved.Pinned;
        Level.Value=saved.Transparency;
        Transparency();
        Pinned.Checked+=(_,_)=>Pin(true);
        Pinned.Unchecked+=(_,_)=>Pin(false);
        Level.ValueChanged+=(_,_)=>{Transparency();ScheduleSave();};
        persist.Tick+=(_,_)=>Save();
        diskPoll.Tick+=(_,_)=>RefreshDisks();
        SourceInitialized+=(_,_)=>{
            handle=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)!.AddHook(WatchScreen);
            if(!App.Test)Place(saved);
        };
        Loaded+=(_,_)=>{
            RefreshDisks();Metrics.Begin();diskPoll.Start();
            if(!App.Test)KeepOnScreen();
        };
        Closing+=(_,_)=>{Flyout.IsOpen=false;Save();};
        Closed+=(_,_)=>{
            closed=true;diskPoll.Stop();persist.Stop();Metrics.End();
        };
        Face.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount>=2){e.Handled=true;start=null;home.OpenExisting();return;}
            start=e.GetPosition(this);
            Face.CaptureMouse();
        };
        Face.MouseLeftButtonUp+=(_,_)=>{start=null;Face.ReleaseMouseCapture();};
        Face.LostMouseCapture+=(_,_)=>start=null;
        Face.MouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed){start=null;Face.ReleaseMouseCapture();return;}
            if(start is not Point origin||Flyout.IsOpen)return;
            var p=e.GetPosition(this);
            if(Math.Abs(origin.X-p.X)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(origin.Y-p.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            start=null;
            Face.ReleaseMouseCapture();
            if(Mouse.LeftButton!=MouseButtonState.Pressed)return;
            try{DragMove();}catch(InvalidOperationException){}
            if(!closed){KeepOnScreen();ScheduleSave();}
        };
        Face.MouseRightButtonUp+=(_,e)=>{e.Handled=true;OpenMenu();};
        PreviewKeyDown+=HandleKey;
        PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            e.Handled=true;
            Level.Value=Math.Clamp(Level.Value+5*Math.Sign(e.Delta),0,60);
        };
    }
    internal void OpenMenu(){
        start=null;Face.ReleaseMouseCapture();Flyout.IsOpen=true;
        Dispatcher.InvokeAsync(()=>{if(Flyout.IsOpen)Pinned.Focus();});
    }
    void HandleKey(object sender,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
        if(e.Key==Key.Escape&&Flyout.IsOpen){Flyout.IsOpen=false;Focus();}
        else if(e.Key==Key.Escape||ctrl&&e.Key==Key.M){if(!e.IsRepeat)home.OpenExisting();}
        else if(ctrl&&e.Key==Key.T){if(!e.IsRepeat)Pinned.IsChecked=!Topmost;}
        else if(ctrl&&e.Key is Key.D0 or Key.NumPad0)Level.Value=0;
        else if(e.Key==Key.Apps||e.Key==Key.F10&&Keyboard.Modifiers==ModifierKeys.Shift)OpenMenu();
        else return;
        e.Handled=true;
    }
#if SELFTEST
    internal void TestClick(MouseButton button,int count){
        var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,button){
            RoutedEvent=button==MouseButton.Right?MouseRightButtonUpEvent:MouseLeftButtonDownEvent
        };
        typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(args,count);
        Face.RaiseEvent(args);
    }
#endif
    void Restore(object sender,RoutedEventArgs e)=>home.OpenExisting();
    void SendToTray(object sender,RoutedEventArgs e)=>home.MiniToTray();
    void Pin(bool value){Topmost=value;ScheduleSave();}
    void Transparency(){
        Opacity=1-Level.Value/100d;
        LevelText.Text=$"{Level.Value:0}%";
    }
    void RefreshDisks(){
        static void Update(string drive,Meter bar,TextBlock value){
            double? fraction=null;
            try{
                var d=new DriveInfo(drive);
                if(d.IsReady&&d.TotalSize>0)fraction=Math.Clamp(1d-(double)d.AvailableFreeSpace/d.TotalSize,0,1);
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
            bar.Fraction=fraction??0;
            bar.Warning=fraction>.85;
            value.Text=fraction.HasValue?$"{fraction.Value*100:0.0}%":"—";
            value.Foreground=Theme.B(bar.Warning?"Alert":"Ink");
            AutomationProperties.SetName(value,drive[..2]+" 已用 "+value.Text);
            bar.InvalidateVisual();
        }
        Update(@"C:\",CMeter,CValue);
        Update(@"D:\",DMeter,DValue);
    }
    void ScheduleSave(){persist.Stop();persist.Start();}
    void Save(){
        persist.Stop();
        if(closed||!GetWindowRect(handle,out var rect))return;
        try{new MiniSettings(rect.X,rect.Y,(int)Level.Value,Topmost).Save();}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            home.MiniSaveError();
        }
    }
    // The persisted position is in virtual desktop pixels. Re-check the work area
    // when the taskbar, monitor topology or per-monitor scaling changes.
    [StructLayout(LayoutKind.Sequential)]struct Box{public int X,Y,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MonitorArea{public int Size;public Box Full,Work;public uint Flags;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint hwnd,out Box rect);
    [DllImport("user32.dll")]static extern nint MonitorFromWindow(nint hwnd,uint fallback);
    [DllImport("user32.dll")]static extern nint MonitorFromRect(ref Box rect,uint fallback);
    [DllImport("user32.dll")]static extern bool GetMonitorInfoW(nint monitor,ref MonitorArea info);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
    nint WatchScreen(nint hwnd,int msg,nint w,nint l,ref bool handled){
        if(msg is 0x7e or 0x02e0||msg==0x1a&&w==47)
            Dispatcher.InvokeAsync(()=>{if(!closed&&!App.Test)KeepOnScreen();});
        return 0;
    }
    static bool Area(nint monitor,out Box area){
        var info=new MonitorArea{Size=Marshal.SizeOf<MonitorArea>()};
        bool ok=GetMonitorInfoW(monitor,ref info);area=info.Work;
        return ok;
    }
    static int Inside(int coord,int min,int max,int length)=>Math.Clamp(coord,min,Math.Max(min,max-length));
    void Position(int x,int y,int width,int height,Box work){
        SetWindowPos(handle,0,Inside(x,work.X,work.Right,width),Inside(y,work.Y,work.Bottom,height),0,0,0x15);
    }
    void Place(MiniSettings p){
        if(!GetWindowRect(handle,out var rect))return;
        int w=rect.Right-rect.X,h=rect.Bottom-rect.Y;
        if(p.X is int x&&p.Y is int y&&Math.Abs((long)x)<1000000&&Math.Abs((long)y)<1000000){
            var target=new Box{X=x,Y=y,Right=x+w,Bottom=y+h};
            var monitor=MonitorFromRect(ref target,0);
            if(monitor!=0&&Area(monitor,out var bounds)){Position(x,y,w,h,bounds);return;}
        }
        if(Area(MonitorFromWindow(parentHandle,2),out var work))Position(work.Right-w-18,work.Bottom-h-18,w,h,work);
    }
    void KeepOnScreen(){
        if(!GetWindowRect(handle,out var r)||!Area(MonitorFromWindow(handle,2),out var work))return;
        Position(r.X,r.Y,r.Right-r.X,r.Bottom-r.Y,work);
    }
}

public partial class MainWindow{
    MiniWindow? mini;
    internal bool MiniVisible=>mini?.IsVisible==true;
    internal void MiniSaveError()=>Status.Text="未能保存迷你悬浮窗的偏好。";
    void MiniClick(object sender,RoutedEventArgs e)=>ShowMini();
    internal void ShowMini(){
        if(isClosed||MiniVisible||OwnedWindows.OfType<Window>().Any(x=>x.IsVisible))return;
        var panel=new MiniWindow(this);
        mini=panel;
        panel.Closed+=(_,_)=>{
            if(mini!=panel)return;
            mini=null;
            if(!isClosed)OpenExisting();
        };
        try{
            panel.Show();
            tray?.AddIcon(IsBusy);
            Monitor.End();
            if(IsVisible)Hide();
        }catch{
            CloseMini();OpenExisting();throw;
        }
    }
    internal void CloseMini(){
        var panel=mini;mini=null;
        panel?.Close();
    }
    internal void MiniToTray(){
        if(tray?.AddIcon(IsBusy)==true)CloseMini();
        else OpenExisting();
    }
}
