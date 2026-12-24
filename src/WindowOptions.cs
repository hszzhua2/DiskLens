using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
namespace DiskLens;

sealed record WindowOptions(int Transparency=0,bool Pinned=false){
    static string Location=>Local.Store("window.json");
    public static WindowOptions Load(){
        try{
            if(File.Exists(Location)){
                var saved=JsonSerializer.Deserialize<WindowOptions>(File.ReadAllText(Location));
                if(saved!=null)return saved with{Transparency=5*Math.Clamp((saved.Transparency/5),0,12)};
            }
        }catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){}
        return new();
    }
    public void Save(){
        string pending=Location+".tmp";
        File.WriteAllText(pending,JsonSerializer.Serialize(this));
        File.Move(pending,Location,true);
    }
}

// Composite the whole native window, including its frame. The DPI-aware standard
// title bar, resizing, and fully opaque confirmation dialogs remain available.
static class WindowEffects{
    const int ExtendedStyle=-20;
    const long Layered=0x80000;
    [DllImport("user32.dll",SetLastError=true)] static extern nint GetWindowLongPtrW(nint hwnd,int index);
    [DllImport("user32.dll",SetLastError=true)] static extern nint SetWindowLongPtrW(nint hwnd,int index,nint style);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetLayeredWindowAttributes(nint hwnd,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] static extern bool RedrawWindow(nint hwnd,nint rect,nint region,uint flags);
    public static byte Alpha(int transparency)=>(byte)Math.Round(255d*(100-Math.Clamp(transparency,0,60))/100,MidpointRounding.AwayFromZero);
    public static bool Apply(nint hwnd,int amount){
        long before=(long)GetWindowLongPtrW(hwnd,ExtendedStyle);
        if(before==0&&Marshal.GetLastPInvokeError()!=0)return false;
        long after=amount==0?before&~Layered:before|Layered;
        if(before!=after&&SetWindowLongPtrW(hwnd,ExtendedStyle,(nint)after)==0&&Marshal.GetLastPInvokeError()!=0)return false;
        if(amount!=0&& !SetLayeredWindowAttributes(hwnd,0,Alpha(amount),2)){
            SetWindowLongPtrW(hwnd,ExtendedStyle,(nint)(before&~Layered));
            RedrawWindow(hwnd,0,0,0x481);
            return false;
        }
        if(amount==0&&before!=after)RedrawWindow(hwnd,0,0,0x481);
        return true;
    }
#if SELFTEST
    [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(nint hwnd,out uint key,out byte alpha,out uint flags);
    internal static bool Matches(Window w,int amount,bool pinned){
        var hwnd=new WindowInteropHelper(w).Handle;
        long style=(long)GetWindowLongPtrW(hwnd,ExtendedStyle);
        GetLayeredWindowAttributes(hwnd,out _,out var a,out var f);
        Smoke.Log($"native state 0x{style:X}, alpha {a} flags {f}, requested {amount}% top={pinned}, actual top={w.Topmost}");
        if(((style&8)!=0)!=pinned)return false;
        if(amount==0)return (style&Layered)==0;
        return GetLayeredWindowAttributes(hwnd,out _,out var alpha,out var flags)&&(flags&2)!=0&&alpha==Alpha(amount);
    }
#endif
}
public partial class MainWindow{
    readonly DispatcherTimer saveOptions=new(){Interval=TimeSpan.FromMilliseconds(380)};
    internal WindowOptions Options=>new((int)Glass.Value,Pin.IsChecked==true);
    bool correcting,layerRequested,layerReady;
    // HwndTarget ordinarily clears WS_EX_LAYERED on a non-per-pixel window.
    // Keep only this bit for our main window while constant alpha is in use.
    nint MaintainLayer(nint hwnd,int message,nint w,nint l,ref bool handled){
        if(message==0x7C&&unchecked((int)w)==-20&&layerRequested&&l!=0&&!isClosed){
            int style=Marshal.ReadInt32(l,4);
            Marshal.WriteInt32(l,4,style|0x80000);
            handled=true;
        }
        return 0;
    }
    void InitializeWindowOptions(){
        var saved=WindowOptions.Load();
        Glass.Value=saved.Transparency;
        Topmost=saved.Pinned;
        Pin.IsChecked=Topmost;
        Pin.Checked+=(_,_)=>ChangePin(true);
        Pin.Unchecked+=(_,_)=>ChangePin(false);
        Glass.ValueChanged+=(_,_)=>{if(!correcting){SetTransparency();QueueOptions();}};
        ClearGlass.Click+=(_,_)=>Glass.Value=0;
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.M){
                if(!e.IsRepeat)ShowMini();
                e.Handled=true;
            }else if(e.Key==Key.T){
                if(!e.IsRepeat)Pin.IsChecked=!Topmost;
                e.Handled=true;
            }else if(e.Key is Key.D0 or Key.NumPad0){Glass.Value=0;e.Handled=true;}
        };
        saveOptions.Tick+=(_,_)=>FlushOptions();
        Closed+=(_,_)=>FlushOptions();
        SourceInitialized+=(_,_)=>{
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(MaintainLayer);
            layerReady=true;
            SetTransparency();
        };
        IsVisibleChanged+=(_,_)=>{if(IsVisible)SetTransparency();};
        StateChanged+=(_,_)=>{if(WindowState!=WindowState.Minimized)SetTransparency();};
        DpiChanged+=(_,_)=>SetTransparency();
    }
    void ChangePin(bool value){
        Topmost=value;
        SetTransparency();
        QueueOptions();
    }
    void SetTransparency(){
        var hwnd=new WindowInteropHelper(this).Handle;
        if(hwnd==0||isClosed||!layerReady)return;
        layerRequested=Glass.Value>0;
        if(!WindowEffects.Apply(hwnd,(int)Glass.Value)){
            layerRequested=false;
            WindowEffects.Apply(hwnd,0);
            correcting=true;
            try{Glass.Value=0;}finally{correcting=false;}
            Status.Text="无法应用透明度，已恢复不透明。";
        }
        Percent.Text=$"{Glass.Value:0}%";
    }
    void QueueOptions(){
        saveOptions.Stop();saveOptions.Start();
    }
    void FlushOptions(){
        if(!saveOptions.IsEnabled)return;
        saveOptions.Stop();
        try{Options.Save();}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
            Status.Text="本次设置已生效，未能保存窗口偏好。";
        }
    }
}
