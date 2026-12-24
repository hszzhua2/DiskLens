namespace DiskLens;
public partial class App:Application{
    public static bool Test=false;
    static Mutex? mutex;
    EventWaitHandle? wake;
    RegisteredWaitHandle? wait=null;
    protected override void OnExit(ExitEventArgs e){
        wait?.Unregister(null);wake?.Dispose();mutex?.Dispose();
        base.OnExit(e);
    }
    public static void Fail(Exception ex){
        if(Test)File.AppendAllText(Local.Store("log.txt"),ex+"\r\n");
        else MessageBox.Show(ex.Message,"磁盘助手",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    protected override async void OnStartup(StartupEventArgs e){
        base.OnStartup(e);
        try{
#if SELFTEST
            Test=true;
#endif
            mutex=new Mutex(true,Test?Guid.NewGuid().ToString():"Local\\DiskLens_0_1_"+Environment.UserName,out bool fresh);
            string signal=@"Local\DiskLens_Restore_"+Environment.UserName;
            if(!fresh){
                if(EventWaitHandle.TryOpenExisting(signal,out var existing)){
                    using(existing)existing.Set();
                }else MessageBox.Show("磁盘助手已在运行，请查看任务栏或系统托盘。");
                Shutdown();return;
            }
            if(!Test)wake=new EventWaitHandle(false,EventResetMode.AutoReset,signal);
            Local.Init(Test);Theme.Init();
            DispatcherUnhandledException+=(_,args)=>{Fail(args.Exception);args.Handled=true;};
#if SELFTEST
            await Smoke.Run();
#else
            await Task.Yield();
            var window=new MainWindow();
            wait=ThreadPool.RegisterWaitForSingleObject(wake!,(_,_)=>Dispatcher.InvokeAsync(window.OpenExisting),null,Timeout.Infinite,false);
            window.Show();
#endif
        }catch(Exception ex){Fail(ex);Shutdown(1);}
    }
}
