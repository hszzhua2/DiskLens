#if SELFTEST
using System.Windows.Media.Imaging;
namespace DiskLens;
static class Smoke{
    public static string Other="";
    public static void Log(string s)=>File.AppendAllText(Local.Store("log.txt"),s+"\r\n");
    static void Check(bool test,string name){if(!test)throw new Exception("Failed "+name);Log("PASS "+name);}
    static async Task FakeProvider(){
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        try{
            var port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var endpoint=$"http://127.0.0.1:{port}/provider-one/v1";
            var first=new Provider(Guid.NewGuid().ToString("N"),"样例一",endpoint,"sample/alpha:4b");
            var second=new Provider(Guid.NewGuid().ToString("N"),"样例二",endpoint.Replace("provider-one","provider-two"),"sample/beta",true,900);
            string expected="test-only-"+Guid.NewGuid().ToString("N");
            string expected2="test-only-"+Guid.NewGuid().ToString("N");
            using var timeout=new CancellationTokenSource(12000);
            var ct=timeout.Token;
            async Task Serve(int i){
                using var client=await listener.AcceptTcpClientAsync(ct);
                using var ns=client.GetStream();
                var bytes=new List<byte>();byte[] buf=new byte[1];
                while(bytes.Count<10000&&await ns.ReadAsync(buf,ct)>0){
                    bytes.Add(buf[0]);
                    if(bytes.Count>=4&&bytes[^4]==13&&bytes[^3]==10&&bytes[^2]==13&&bytes[^1]==10)break;
                }
                string headers=Encoding.ASCII.GetString(bytes.ToArray());
                string route=(i<2?"provider-one":"provider-two")+"/v1/"+(i==0?"models":"chat/completions");
                if(!headers.StartsWith((i==0?"GET /":"POST /")+route+" ")||!headers.Contains("Bearer "+(i<2?expected:expected2)))throw new IOException("Wrong authorization or URL");
                var m=Regex.Match(headers,@"(?i)Content-Length:\s*(\d+)");
                if(i>0){
                    var body=new byte[int.Parse(m.Groups[1].Value)];
                    await ns.ReadExactlyAsync(body,ct);
                    var json=JsonDocument.Parse(body).RootElement;
                    if(json.GetProperty("model").GetString()!=(i==1?first.Model:second.Model)||json.TryGetProperty("enable_thinking",out _)!= (i==2)||json.TryGetProperty("max_tokens",out _)!= (i==2))throw new IOException("Request format invalid");
                }
                var res=i==0?"""{"data":[{"id":"sample/alpha:4b"}]}""":"""{"choices":[{"message":{"content":"本机模拟回答 [1]"},"finish_reason":"stop"}]}""";
                var ret=Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(res)}\r\nConnection: close\r\n\r\n"+res);
                await ns.WriteAsync(ret,ct);
            }
            Check(Provider.Normalize(endpoint+"/chat/completions/")==endpoint,"base URL normalization");
            bool bad=false;try{Provider.Normalize("http://example.com/v1");}catch(IOException){bad=true;}
            Check(bad,"remote plaintext refused");
            var def=Profiles.Current;
            try{
                AssistantService.SetKey(first.Target(),expected);
                AssistantService.SetKey(second.Target(),expected2);
                Check(AssistantService.Key((first with{BaseUrl=second.BaseUrl}).Target())=="","changed base URL does not reuse key");
                using var cts=new CancellationTokenSource(14000);
                var svc=Serve(0);
                var models=await AssistantService.Models(first,null,ct);
                await svc; Check(models.Single()==first.Model,"compatible /models + key");
                for(int i=1;i<=2;i++){
                    var config=i==1?first:second;
                    new Profiles(config.Id,[first,second]).Save();
                    var active=Profiles.Current;Check(active==config,"saved profile "+i);
                    var data=AssistantService.Pack(active,"一个问题","3 B",[(1,"样例")]);
                    svc=Serve(i);
                    var result=await AssistantService.Answer(active,data,[1],ct);await svc;
                    Check(result=="本机模拟回答 [1]","compatible chat "+i);
                }
                string file=File.ReadAllText(Local.Store("providers.json"));
                Check(!file.Contains(expected)&&!file.Contains(expected2),"profile file excludes credentials");
            }finally{
                AssistantService.SetKey(first.Target(),"");AssistantService.SetKey(second.Target(),"");
                new Profiles(def.Id,[def]).Save();
            }
        }finally{listener.Stop();}
    }
    public static async Task Run(){
        if(Environment.GetEnvironmentVariable("DISKLENS_MINI_TEST")=="1"){
            var app=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-5500,Top=0,ShowActivated=false,ShowInTaskbar=false,WindowState=WindowState.Normal};
            app.Show();await Task.Delay(550);
            await app.CheckMini();app.Close();return;
        }
        if(Environment.GetEnvironmentVariable("DISKLENS_RESTORE_TEST")=="1"){
            new WindowOptions(35,true).Save();
            var preview=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-5500,Top=0,ShowActivated=false,ShowInTaskbar=false,WindowState=WindowState.Normal};
            preview.Show();
            await Task.Delay(720);
            Log("restored UI "+preview.Options+" , native match "+WindowEffects.Matches(preview,35,true));
            preview.Close();return;
        }
        var main=Local.Data;
        Local.Init(false);
        Other=Path.Combine(Local.Data,"work","probe-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Other);
        Local.Init(false);
        Local.Data=main;
        var data=Local.Store("fixtures");
        Directory.CreateDirectory(data);
        var root=Path.GetFullPath(Path.Combine(Local.Base,@"..\..\fixtures"));
        foreach(string src in Directory.GetFiles(root,"*",SearchOption.AllDirectories)){
            var copy=Path.Combine(data,Path.GetRelativePath(root,src));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);File.Copy(src,copy);
        }
        File.WriteAllText(Path.Combine(data,"任务.md")+":demo","只读校验");
        string actual=Local.Data;Local.Data=Path.Combine(actual,"db");Directory.CreateDirectory(Local.Store("tmp"));
        await FakeProvider();
        using(var db=new Catalog()){
          var t=CancellationToken.None;
          await Task.Run(async ()=>{
             await db.Scan(data,Log,t);
             db.Index(data,Log,t);
             var filter=new Filter(data,"星桥验收","正文");
             var r=db.Search(filter,t,Log);
             Log("body="+r.Paths);
             foreach(var row in db.Search(new Filter(),t,Log).Rows)Log(row.Name+" "+row.State);
             Check(r.Paths==5,"Body exactly 5 accurate hits");
             Check(db.Search(filter with{Mode="文件名"},t,Log).Paths==1,"name independent");
             Check(db.Search(filter with{Mode="全部"},t,Log).Paths==6,"combined results");
             Check(db.Search(filter with{Ext=".pdf"},t,Log).Paths==1,"filter by extension");
             Check(db.Search(new Filter(),t,Log).Paths==9,"all types");
             Check(db.Ranked("星桥项目的验收条件是什么？",t).Count>=4,"Lucene relevance");
             Check(db.Duplicates(t,Log).Count==2,"duplicate groups");
             Check(db.Worker.Read(Path.Combine(data,"验收方案.pdf"),t,out _).Contains("第 2 页"),"PDF page marker");
             var source=r.Rows.First(x=>x.Name.EndsWith(".md"));
             var dst=Path.Combine(data,"存档","已验文件.md");
             var bytes=File.ReadAllBytes(source.Full);

             Organizer.Run(db,new(source,dst),t);
             Check(File.Exists(dst)&&!File.Exists(source.Full)&&File.ReadAllBytes(dst).SequenceEqual(bytes)&&File.ReadAllText(dst+":demo")=="只读校验","move + rename + stream");
             Organizer.Run(db,Organizer.Last(db),t);
             Check(File.Exists(source.Full)&&!File.Exists(dst),"undo");
             Check(db.Folders(data,t).Sum(x=>x.Space)>0,"treemap");
             var cross=Path.Combine(Other,"probe.md");
             Organizer.Run(db,new(source,cross),t);
             Check(File.Exists(cross)&&!File.Exists(source.Full)&&File.ReadAllBytes(cross).SequenceEqual(bytes)&&File.ReadAllText(cross+":demo")=="只读校验","C to D + ADS");
             Organizer.Run(db,Organizer.Last(db),t,true);
             Check(File.Exists(source.Full)&&!File.Exists(cross)&&File.ReadAllBytes(source.Full).SequenceEqual(bytes),"D to C undo");
             Directory.Delete(Other,false);
             File.WriteAllText(dst,"已有文件");
             bool refused=false;
             try{Organizer.Run(db,new(source,dst),t);}catch(IOException){refused=true;}
             Check(refused&&File.ReadAllText(dst)=="已有文件","no overwrite");
             await db.Scan(data,Log,t);db.Index(data,Log,t);
             Check(db.Search(filter,t,Log).Paths==5,"incremental refresh");
             var ver1=Path.Combine(data,"技术协议 v1.9.md");
             var ver2=Path.Combine(data,"技术协议_v1.10（定稿）.md");
             var ver3=Path.Combine(data,"技术协议-2026-11-08.md");
             File.WriteAllText(ver1,"项目时间为六天。费用十元。");
             File.WriteAllText(ver2,"项目时间为七天。费用十元。");
             File.WriteAllText(ver3,"中期调整。");
             File.SetLastWriteTimeUtc(ver2,DateTime.UtcNow.AddDays(-1));
             await db.Scan(data,Log,t);db.Index(data,Log,t);db.Search(new Filter(),t,Log);
             var family=db.Families(t).Single(x=>x.Title=="技术协议.md");
             Check(family.Items.Count==3&&family.Items[0].File.Full==ver2&&family.Items[1].File.Full==ver1,"version 1.10 > 1.9, mixed names");
             Check(family.Hint.Contains("注意"),"version time conflict");
             var diff=db.Diff(family.Items[1],family.Items[0],t);
             Check(diff.Contains("六天")&&diff.Contains("七天")&&!diff.Contains("费用十元"),"version diff");
             string payload=AssistantService.Pack(Profiles.Current,@"在 C:\Data\notes.txt 里？","size",[(1,"test sk-xxxxxxxxxx")]);
             Check(!payload.Contains("notes.txt")&&!payload.Contains("sk-xxxx"),"redaction");
          });
        }
        var win=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-6000,Top=0,ShowActivated=false,ShowInTaskbar=false,WindowState=WindowState.Normal,Width=1320,Height=830};
        win.Show();await Task.Delay(800);await win.UiCheck();
        win.CheckTrayExit();Log("UI PASS");
    }
}
public partial class MainWindow{
    async Task DialogShot(string title,Action open,string fileName){
        var show=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        string? saved=null;int ticks=0;
        show.Tick+=(_,_)=>{
            var dlg=OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.Title.StartsWith(title));
            if(++ticks>30&&dlg==null){show.Stop();return;}
            if(dlg==null)return;
            show.Stop();dlg.UpdateLayout();
            var img=new RenderTargetBitmap((int)dlg.ActualWidth,(int)dlg.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(dlg);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));using var file=File.Create(Local.Store(fileName+".png"));png.Save(file);
            saved=dlg.Title;dlg.Close();
        };
        show.Start();open();
        while(show.IsEnabled||cancel!=null)await Task.Delay(100);
        if(saved==null)throw new Exception("Missing "+title);Smoke.Log("PASS UI "+saved);
    }
    internal async Task CheckMini(){
        static void Snapshot(FrameworkElement view,string name){
            view.UpdateLayout();
            var img=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);img.Render(view);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
            using var stream=File.Create(Local.Store(name+".png"));png.Save(stream);
        }
        var opts=Options;string question=Question.Text;var selected=Files.SelectedItem;
        MiniButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(1450);
        if(IsVisible||!MiniVisible||mini==null||tray?.Active!=true||!mini.Topmost)throw new Exception("failed to enter mini");
        if(mini.Metrics.SampleCount==0||!mini.CValue.Text.Contains('%')||!mini.DValue.Text.Contains('%'))throw new Exception("missing readings");
        Snapshot(mini,"mini");
        Smoke.Log("PASS mini clock, CPU, RAM and two drives");
        mini.TestClick(System.Windows.Input.MouseButton.Right,1);
        await Task.Delay(190);
        if(!mini.Flyout.IsOpen)throw new Exception("mini menu did not open");
        Snapshot((FrameworkElement)mini.Flyout.Child,"mini-menu");
        mini.Pinned.IsChecked=false;mini.Level.Value=25;
        mini.Flyout.IsOpen=false;
        var moved=mini;
        var beforeMove=moved.PointToScreen(new Point());
        mini.Left+=90;mini.Top+=27;
        await Task.Delay(470);
        if(mini.Topmost||mini.Opacity!=.75||MiniSettings.Read().Transparency!=25||MiniSettings.Read().Pinned)throw new Exception("floating options");
        mini.TestClick(System.Windows.Input.MouseButton.Left,2);
        var pos=MiniSettings.Read();
        if(pos.X==null||pos.Y==null||pos.X==beforeMove.X||pos.Y==beforeMove.Y)throw new Exception("mini movement persistence");
        Smoke.Log("PASS mini position, context menu, WPF double-click routed event");
        await Task.Delay(200);
        if(MiniVisible||tray.Active||!IsVisible||opts!=Options||Question.Text!=question||selected!=Files.SelectedItem)throw new Exception("mini restore");
        ShowMini();
        if(mini==null||mini.Topmost||mini.Opacity!=.75)throw new Exception("mini preferences lost");
        if(MiniSettings.Read().X is null || MiniSettings.Read().Y is null)throw new Exception("missing position");
        MiniToTray();if(tray.Active!=true||MiniVisible||IsVisible)throw new Exception("mini to tray");
        tray.Choose(3);if(!MiniVisible)throw new Exception("tray to mini");
        tray.Choose(1);if(!IsVisible||MiniVisible||tray.Active)throw new Exception("tray to main");
        Smoke.Log("PASS separate mini preferences, main restore, tray and mini round trip");
        foreach(var idx in new[]{1,2,3,0}){
            ThemeBox.SelectedIndex=idx;ShowMini();await Task.Delay(1100);
            Snapshot(mini!,"mini-"+Theme.Mode);
            mini!.Close();if(!IsVisible||MiniVisible)throw new Exception("mini system close");
        }
        Smoke.Log("PASS four mini themes and Alt+F4 restore");
    }
    public void CheckTrayExit(){
        HideToTray();
        if(tray?.Active!=true||IsVisible)throw new Exception("tray exit setup");
        tray.Choose(2);
        if(!isClosed||tray.Active)throw new Exception("tray icon cleanup");
        Smoke.Log("PASS tray exit and cleanup");
    }
    async Task CheckTray(){
        var currentFile=Files.SelectedItem;
        string keyword=Keyword.Text,answer=Answer.Text;
        WindowState=WindowState.Minimized;
        await Task.Delay(450);
        if(IsVisible||tray?.Active!=true)throw new Exception("minimize failed: "+Status.Text);
        Smoke.Log("PASS native minimize and Shell icon");
        if(!tray.SimulateRecreation())throw new Exception("tray test message");
        await Task.Delay(160);
        if(!tray.Active||IsVisible||!tray.SimulateClick())throw new Exception("tray reconnect");
        await Task.Delay(400);
        if(!IsVisible||tray.Active||WindowState!=WindowState.Normal||Files.SelectedItem!=currentFile||Keyword.Text!=keyword||Answer.Text!=answer)
            throw new Exception("restore state");
        Smoke.Log("PASS taskbar recreated, click and selection preserved");
        var root=db.Roots().First();
        WithBody.IsChecked=true;
        var scan=StartScan([root],false);
        if(!IsBusy)throw new Exception("scan not running");
        ShowMini();
        await Task.Delay(120);
        if(!MiniVisible||!IsBusy||cancel?.IsCancellationRequested!=false)throw new Exception("mini while scanning");
        OpenExisting();Smoke.Log("PASS mini during scan");
        TrayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!tray.Active||IsVisible)throw new Exception("tray while busy");
        tray.Choose(2);
        if(isClosed||cancel==null||cancel.IsCancellationRequested)throw new Exception("busy shutdown");
        await scan;
        if(IsBusy||IsVisible||!tray.Active||current?.Paths!=13||current.Indexed<5)throw new Exception("background scan "+Status.Text);
        tray.Choose(1);
        if(!IsVisible||tray.Active)throw new Exception("tray menu restore");
        Smoke.Log("PASS background WinDirStat scan and index, busy exit guard, menu restore");
    }
    public async Task UiCheck(){
        void Save(string n){
            UpdateLayout();
            var grid=(FrameworkElement)Content;
            var img=new RenderTargetBitmap((int)grid.ActualWidth+40,(int)grid.ActualHeight+21,96,96,PixelFormats.Pbgra32);img.Render(this);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));using var file=File.Create(Local.Store(n+".png"));png.Save(file);
        }
        suppress=true; Scope.ItemsSource=new[]{"本电脑 · 全部已扫描位置"};Scope.SelectedIndex=0;suppress=false;
        TryButton.Visibility=Visibility.Visible;
        var blank = new Results(0,0,0,0,0,0,0,0,[],[]);
        foreach(int idx in new[]{2,1,3,0}) {
            ThemeBox.SelectedIndex=idx;
            Render(new Filter(),blank); Last.Text="尚无扫描记录";
            await Task.Delay(Theme.Neon&&Environment.GetEnvironmentVariable("DISKLENS_PREVIEW")=="1"?52000:260);Save("welcome-"+Theme.Mode);
        }
        Scopes(db.Roots().First());
        await ShowList(default);
        Save("window");
        foreach(int id in new[]{1,2,3,0}){
            ThemeBox.SelectedIndex=id;await Task.Delay(350);Save(Theme.Mode);
        }
        var existing=Files.ItemsSource;
        Files.ItemsSource=null;Blank.Visibility=Visibility.Visible;await Task.Delay(150);Save("empty");Blank.Visibility=Visibility.Collapsed;Files.ItemsSource=existing;
        await DialogShot("模型设置",()=>Dialogs.Settings(this),"settings");
        await DialogShot("发送前检查",()=>Dialogs.ConfirmSend(this,new Evidence("test","facts",[],"sample"),Profiles.Current),"privacy");
        await DialogShot("版本识别",()=>VersionCheck(this,new RoutedEventArgs()),"versions");
        await DialogShot("空间图",()=>Tree(this,new RoutedEventArgs()),"map");
        Question.Text="哪些文档提到“星桥验收”？";
        await Ask(false);
        if(current?.Paths!=5||!Answer.Text.Contains("本机证据"))throw new Exception("UI query failed: "+Answer.Text);
        Files.SelectedIndex=0;await Task.Delay(150);Save("answer");
        Width=1000;Height=640;Tabs.SelectedIndex=2;await Task.Delay(200);Save("small");
        if(!WindowEffects.Matches(this,0,false))throw new Exception("unexpected window defaults");
        foreach(int level in new[]{5,20,60,0,35}){
            Glass.Value=level;
            await Task.Delay(75);
            if(!WindowEffects.Matches(this,level,false))throw new Exception($"alpha {level} failed: "+Status.Text);
        }
        Pin.IsChecked=true;
        Width=1030;Height=666;
        await Task.Delay(500);
        if(!WindowEffects.Matches(this,35,true)||WindowOptions.Load()!=new WindowOptions(35,true))throw new Exception("pinned style and settings");
        Smoke.Log("PASS native alpha, topmost and saved preferences");
        Save("pinned");
        await CheckMini();
        await CheckTray();
        if(!WindowEffects.Matches(this,35,true))throw new Exception("tray lost window effects");
        var reopened=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,Left=-5500,Top=0,ShowActivated=false,ShowInTaskbar=false,WindowState=WindowState.Normal};
        reopened.Show();
        await Task.Delay(320);
        while(reopened.IsBusy)await Task.Delay(75);
        if(!WindowEffects.Matches(reopened,35,true)||reopened.Pin.IsChecked!=true||reopened.Glass.Value!=35)throw new Exception("reopen did not restore preferences");
        reopened.Close();
        Pin.IsChecked=false;ClearGlass.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(450);
        if(!WindowEffects.Matches(this,0,false)||WindowOptions.Load()!=new WindowOptions())throw new Exception("reset transparency and pin");
        Smoke.Log("PASS restore settings after tray/reopen and reset");
        db.Purge(default);if(db.Roots().Count!=0)throw new Exception("purge");Smoke.Log("PASS private index removal");
    }
}
#endif
