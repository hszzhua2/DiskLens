using System.Windows.Input;
using Microsoft.Win32;
namespace DiskLens;
public partial class MainWindow:Window
{
    readonly Catalog db;
    CancellationTokenSource? cancel;
    bool suppress;
    Filter applied=new();
    Results? current;
    Entry? standalone;
    long pages=1;
    static string Samples=>Path.GetFullPath(Path.Combine(Local.Base,@"..\示例资料"));
    async void TrySample(object s,RoutedEventArgs e)=>await StartScan([Samples],false);
    async void Manage(object s,RoutedEventArgs e){
        long bytes;
        try{bytes=Directory.EnumerateFiles(Local.Data,"*",SearchOption.AllDirectories).Sum(x=>new FileInfo(x).Length);}
        catch(Exception ex){Status.Text=ex.Message;return;}
        var choice=MessageBox.Show(this,$"数据目录　{Local.Data}\n当前占用　{Local.Size(bytes)}\n\n正文索引和文件路径存储在本机，未单独加密。刷新范围可更新变动。清除会移除全部扫描记录和正文索引，不会删除原文件、整理记录或凭据。\n\n现在清除本机索引吗？","索引管理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
        if(choice!=MessageBoxResult.Yes)return;
        await Run(async t=>{
            await Task.Run(()=>db.Purge(t),t);
            ClearInputs();Scopes("");Answer.Clear();Body.Clear();Question.Clear();await ShowList(t);Status.Text="已清除扫描记录和正文索引，原文件未改动。";
        });
    }
    public MainWindow(){
        InitializeComponent();InitializeTray();InitializeWindowOptions();
        TryButton.Visibility=Directory.Exists(Samples)?Visibility.Visible:Visibility.Collapsed;
        db=new Catalog();
        SizeChanged+=(_,_)=>{Monitor.Width=ActualWidth<1200?184:249;Art.Height=ActualHeight<730?38:96;};
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-15);Height=Math.Min(Height,SystemParameters.WorkArea.Height-12);
        if(Width<1080||Height<735)WindowState=WindowState.Maximized;
        Answer.Text="可以先选择文件夹，或打开一份文档。\r\n\r\n本机查询示例\r\n在哪些文件的正文中提到“验收”？\r\n匹配文件占了多少空间？\r\n\r\nAI 问答示例\r\n根据“验收”相关材料，列出验收条件并注明出处。\r\n\r\n用引号标出检索词。也可先在左侧检索，或选中文件后再提问。";
        SetVisuals();try{UpdateProvider();}catch{ProviderHint.Text="请核对模型设置。";}
        async void FirstLoad(object s,RoutedEventArgs e){
            Loaded-=FirstLoad;
            await Run(async t=>{Scopes("");await ShowList(t);});
        }
        Loaded+=FirstLoad;
        Closing+=(_,e)=>{if(cancel!=null){e.Cancel=true;cancel.Cancel();Status.Text="正在取消，请稍后关闭。";}};
        Closed+=(_,_)=>db.Dispose();
    }
    static SolidColorBrush Brush(string color)=>new((Color)ColorConverter.ConvertFromString(color));
    void DrivesView(){
        Drives.Children.Clear();
        foreach(string root in new[]{@"C:\",@"D:\"}){
            var d=new DriveInfo(root);if(!d.IsReady)continue;
            var line=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var btn=new Button{Content="扫描 "+root[0]+" 盘",Padding=new Thickness(10,4,10,4),Margin=new Thickness(12,0,0,0)};
            DockPanel.SetDock(btn,Dock.Right);btn.Click+=async(_,_)=>await StartScan([root],true);
            line.Children.Add(btn);
            var st=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            st.Children.Add(new TextBlock{Text=$"{root[0]}:  {Local.Size(d.AvailableFreeSpace)} 余 / {Local.Size(d.TotalSize)}",FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis});
            st.Children.Add(new Meter{Height=Theme.Dark?12:7,Fraction=1.0-(double)d.AvailableFreeSpace/d.TotalSize,Warning=(double)d.AvailableFreeSpace/d.TotalSize<.15,Margin=new Thickness(0,6,0,0)});
            line.Children.Add(st);Drives.Children.Add(line);
        }
    }
    async Task Run(Func<CancellationToken,Task> operation){
        if(cancel!=null)return;
        cancel=new();Header.IsEnabled=Desk.IsEnabled=Banner.IsEnabled=false;
        Spinner.Visibility=StopButton.Visibility=Visibility.Visible;
        Status.Text="正在处理…";
        try{await operation(cancel.Token);}
        catch(OperationCanceledException){Status.Text=cancel.IsCancellationRequested?"已取消。已提交的进度保留，必要时刷新范围。":"请求超时，请稍后重试。";}
        catch(Exception ex){
            Status.Text=ex.Message;
            if(!App.Test){if(IsVisible)MessageBox.Show(this,ex.Message,"磁盘助手",MessageBoxButton.OK,MessageBoxImage.Information);}
            else App.Fail(ex);
        }
        finally{
            Header.IsEnabled=Desk.IsEnabled=Banner.IsEnabled=true;
            Spinner.Visibility=StopButton.Visibility=Visibility.Collapsed;
            cancel.Dispose();cancel=null;tray?.Update(false);
        }
    }
    void Report(string s)=>Dispatcher.InvokeAsync(()=>{if(cancel!=null)Status.Text=s;});
    void Stop(object sender,RoutedEventArgs e){cancel?.Cancel();Status.Text="正在安全停止…";}
    string Root=>Scope.SelectedIndex>0?Scope.SelectedItem?.ToString()??"":"";
    void Scopes(string root){
        suppress=true;
        var items=new List<string>{"本电脑 · 全部已扫描位置"};
        items.AddRange(db.Roots());
        if(root!=""&&!items.Contains(root))items.Insert(1,root);
        Scope.ItemsSource=items;Scope.SelectedIndex=root==""?0:items.IndexOf(root);Scope.ToolTip=Scope.SelectedItem;
        suppress=false;
    }
    Filter Inputs(int page=0){
        string ext=FileType.Text.Trim().TrimStart('.').ToLowerInvariant();
        long[] min=[0,1048576,10485760,104857600,1073741824];
        return new(Root,Keyword.Text.Trim(),Mode.Text,ext is "类型不限" or ""?"":"."+ext,min[Math.Max(MinSize.SelectedIndex,0)],page);
    }
    void ClearInputs(){
        Keyword.Clear();Mode.SelectedIndex=0;MinSize.SelectedIndex=0;FileType.Text="类型不限";
    }
    async Task ShowList(CancellationToken token,int page=0,Filter? special=null){
        var filter=special??Inputs(page);
        var result=await Task.Run(()=>db.Search(filter,token,Report),token);
        Render(filter,result);
    }
    void Render(Filter filter,Results result){
        applied=filter;current=result;standalone=null;
        Files.ItemsSource=result.Rows;
        Files.SelectedIndex=-1;
        Blank.Visibility=result.Rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        bool initial=Scope.Items.Count<2;
        EmptyTitle.Text=initial?"从一个文件夹开始":"没有符合条件的文件";
        EmptyHint.Text=initial?"试试扫描文档目录，或直接打开一份文件提问。":"可清空筛选、补建索引或刷新扫描范围。";
        pages=Math.Max(1,(result.Paths+Catalog.PageSize-1)/Catalog.PageSize);
        Prev.IsEnabled=filter.Page>0;Next.IsEnabled=filter.Page+1<pages;
        PageText.Text=$"{filter.Page+1} / {pages}";
        TotalFiles.Text=result.Paths.ToString("N0");TotalBytes.Text=Local.Size(result.Logical);TotalSpace.Text=Local.Size(result.Physical)+(result.Unknown>0?" +":"");
        Last.Text=db.Stamp();
        Summary.Text=$"{result.Files:N0} 个独立文件　·　正文索引 {result.Indexed:N0}　·　待建 {result.Pending:N0}　·　受限或不完整 {result.Skipped:N0}";
        Status.Text=initial?"索引仅存本机　·　未联网":$"每页最多 {Catalog.PageSize} 条，统计覆盖全部匹配路径。"+(result.Unknown>0?$" {result.Unknown} 项占用未知。":"")+"　双击只读预览";
        ContextLabel.Text=result.Paths==0?"未选中文件。可直接打开一份文档提问。":$"当前匹配 {result.Paths:N0} 条路径，提问时最多引用 6 份文档。";
        Draw(result);DrivesView();
    }
    void Draw(Results r){
        Bars.Children.Clear();Legend.Children.Clear();Bars.ColumnDefinitions.Clear();
        string[] colors=["#10847B","#577EBC","#D49D54","#9079B6","#70AD9C","#BF7A70","#7E92A3","#CCD9DC"];
        if(Theme.Eva)colors=["#F08724","#5EE39B","#EF4B35","#FFD496","#4385EE","#B582DD","#F0B72D","#754727"];
        if(Theme.Neon)colors=["#43E9FF","#5077FF","#FF315D","#FAE6DB","#277BC3","#5DAA95","#938DD5","#284762"];
        if(Theme.Mode=="cyber")colors=["#FF635B","#6EEBF1","#FFAA80","#98BFFF","#E39085","#7588CB","#C374A6","#743836"];
        int i=0;
        var items=r.Mix.ToList();
        if(r.Physical>items.Sum(x=>x.Space))items.Add(new("其他",0,r.Physical-items.Sum(x=>x.Space)));
        foreach(var x in items){
            var color=Brush(colors[i]);Bars.ColumnDefinitions.Add(new(){Width=new GridLength(Math.Max(x.Space,1),GridUnitType.Star)});
            var seg=new Border{Background=color,Margin=new Thickness(0,0,1,0),ToolTip=x.Label+"   "+Local.Size(x.Space),Cursor=Cursors.Hand};
            Grid.SetColumn(seg,i);Bars.Children.Add(seg);
            if(x.Label.StartsWith('.'))seg.MouseLeftButtonUp+=async(_,_)=>{FileType.Text=x.Label[1..];await Run(t=>ShowList(t));};
            if(i<4){
                var mark=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,12,0)};
                mark.Children.Add(new Border{Background=color,Width=8,Height=8,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,5,0)});
                mark.Children.Add(new TextBlock{Text=Local.Clip(x.Label.TrimStart('.'),8)+" "+Local.Size(x.Space),FontSize=11,Foreground=Theme.B("Muted")});
                Legend.Children.Add(mark);
            }
            i++;
        }
        if(i==0)Legend.Children.Add(new TextBlock{Text="文件类型占用分布 · 扫描后显示",Foreground=Theme.B("Muted"),FontSize=12});
    }
    async Task StartScan(string[] roots,bool confirm){
        bool idx=WithBody.IsChecked==true;
        if(confirm&&MessageBox.Show(this,"将扫描 "+string.Join("、",roots)+"。"+(idx?"同时建立本地正文索引，首次运行可能较久。":"本次只统计文件和空间。")+"\n系统目录与云占位文件等不提取正文。扫描不调用 AI。","确认扫描范围",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        await Run(async t=>{
            foreach(var r in roots)await Task.Run(()=>db.Scan(r,Report,t),t);
            var root=roots.Length==1?roots[0]:"";
            ClearInputs();Scopes(root);
            await ShowList(t);
            if(idx){
                await Task.Run(()=>db.Index(root,Report,t),t);
                await ShowList(t);
            }
        });
    }
    async void Folder(object s,RoutedEventArgs e){var dlg=new OpenFolderDialog{Title="选择本机扫描目录"};if(dlg.ShowDialog(this)==true)await StartScan([dlg.FolderName],false);}
    async void Computer(object s,RoutedEventArgs e)=>await StartScan([@"C:\",@"D:\"],true);
    async void Refresh(object s,RoutedEventArgs e){
        var roots=Root!=""?[Root]:db.Roots().ToArray();
        if(roots.Length==0){Folder(s,e);return;}
        await StartScan(roots.Where(p=>!roots.Any(other=>other!=p&&Local.In(p,other))).ToArray(),true);
    }
    void Configure(object s,RoutedEventArgs e){try{Dialogs.Settings(this);UpdateProvider();}catch(Exception ex){Status.Text=ex.Message;}}
    void UpdateProvider(){var p=Profiles.Current;ProviderHint.Text=$"{p.Name} · {p.Model}　发送前确认";ProviderHint.ToolTip=p.ChatUrl();}
    async void DoIndex(object s,RoutedEventArgs e)=>await Run(async t=>{string root=Root;await Task.Run(()=>db.Index(root,Report,t),t);await ShowList(t);});
    async void ScopeChanged(object s,SelectionChangedEventArgs e){
        if(suppress||!IsLoaded)return;
        Scope.ToolTip=Scope.SelectedItem;await Run(t=>ShowList(t));
    }
    async void SearchClick(object s,RoutedEventArgs e)=>await Run(t=>ShowList(t));
    void EnterFilter(object s,KeyEventArgs e){if(e.Key==Key.Enter)SearchClick(s,e);}
    async void Reset(object s,RoutedEventArgs e){ClearInputs();await Run(t=>ShowList(t));}
    async void PrevClick(object s,RoutedEventArgs e)=>await Run(t=>ShowList(t,special:applied with{Page=applied.Page-1}));
    async void NextClick(object s,RoutedEventArgs e)=>await Run(t=>ShowList(t,special:applied with{Page=applied.Page+1}));
    async void Dive(object s,RoutedEventArgs e){
        if(Files.SelectedItem is Entry f){Scopes(f.Dir);ClearInputs();await Run(t=>ShowList(t));}
    }
    async void Up(object s,RoutedEventArgs e){
        var p=Root==""?null:Path.GetDirectoryName(Root);
        if(p!=null&&!db.Roots().Any(root=>Local.In(p,root)))p=null;
        Scopes(p??"");await Run(t=>ShowList(t));
    }
    void Locate(object s,RoutedEventArgs e){
        if(Files.SelectedItem is Entry f&&File.Exists(f.Full)&&Local.LocalPath(f.Full))
            try{Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){Arguments="/select,\""+f.Full+"\"",UseShellExecute=false});}catch(Exception ex){Status.Text=ex.Message;}
    }
    async void Duplicate(object s,RoutedEventArgs e)=>await Run(async t=>{
        await ShowList(t);
        var rows=await Task.Run(()=>db.Duplicates(t,Report),t);
        Files.ItemsSource=rows;Prev.IsEnabled=Next.IsEnabled=false;PageText.Text="重复候选";
        Summary.Text=$"主数据流相同 {rows.Count} 项 · 核验最多 400 个同大小候选，按组排列。顶部仍为原筛选合计。";
        Status.Text="硬链接已排除；附加流未用于重复比较。点击检索可返回。";
        Blank.Visibility=rows.Count>0?Visibility.Collapsed:Visibility.Visible;
        EmptyTitle.Text="未找到相同主数据流";EmptyHint.Text="仅比较候选范围内可读取的文件。";
    });

    List<Entry> Selected()=>standalone!=null?[standalone]:Files.SelectedItems.Cast<Entry>().ToList();
    void Selection(object s,SelectionChangedEventArgs e){
        standalone=null;if(!IsLoaded)return;
        ShowSelected();
    }
    void ShowSelected(){
        Body.Clear();
        var list=Selected();
        SelectionText.Text=list.Count==0?"选择一个或多个文件，按 Ctrl 或 Shift 多选。":$"选中 {list.Count} 个文件　·　{list[0].Name}";
        FileLabel.Text=list.Count==0?"请先选择文件。":list[0].Full;
        FileLabel.ToolTip=FileLabel.Text;
        if(list.Count>0)ContextLabel.Text=$"已选 {list.Count} 份　·　{list[0].Name}";
    }
    async void Pick(object s,RoutedEventArgs e){
        var dlg=new OpenFileDialog{Filter="可提取文字的文档|*.pdf;*.docx;*.xlsx;*.pptx;*.txt;*.md;*.csv;*.doc;*.xls;*.ppt;*.log;*.tsv;*.rst|所有文件|*.*"};
        if(dlg.ShowDialog(this)!=true)return;
        await Run(async t=>{
            var f=new FileInfo(dlg.FileName);Local.Require(f.FullName);
            if(!Local.Doc(f.FullName))throw new IOException("暂不支持此文件类型的正文提取。");
            Files.UnselectAll();
            standalone=new(f.FullName,f.Length,-1,f.LastWriteTimeUtc.Ticks,f.FullName,Local.Token(f.FullName,f.Length,f.LastWriteTimeUtc.Ticks),"单文件");
            ShowSelected();AskScope.SelectedIndex=1;Tabs.SelectedIndex=0;
            var txt=await Task.Run(()=>ReadBody(standalone,t),t);
            Body.Text=txt;Question.Text="请总结这份文档的主要内容，并注明依据。";
            Answer.Text=f.Name+"　·　"+Local.Size(f.Length)+"\r\n\r\n本文开头（只读）\r\n"+Local.Clip(txt,850)+"\r\n\r\n可在“原文”中查看更多内容。";
            Status.Text="单文件只读解析完成，没有纳入长期索引。";
        });
    }
    string ReadBody(Entry f,CancellationToken token){
        f.Verify();
        if(f.Type is "EXE" or "DLL"){
            var v=FileVersionInfo.GetVersionInfo(f.Full);
            return $"程序版本信息（未运行此文件）\r\n\r\n产品名称　{v.ProductName}\r\n产品版本　{v.ProductVersion}\r\n文件版本　{v.FileVersion}\r\n发行方　{v.CompanyName}\r\n原文件名　{v.OriginalFilename}\r\n\r\n信息来自文件版本资源，不代表签名已验证。";
        }
        var s=db.Worker.Read(f.Full,token,out var cut);
        return (s.Length==0?"未提取到文字。扫描件需要 OCR。":s)+(cut?"\r\n\r\n[超过 36 万字符，正文已截断]":"");
    }
    async void ReadClick(object s,RoutedEventArgs e){
        var item=Selected().FirstOrDefault();if(item==null)return;
        Tabs.SelectedIndex=1;
        await Run(async t=>{
            Body.Text=await Task.Run(()=>ReadBody(item,t),t);
            int ix=applied.Keyword==""?-1:Body.Text.IndexOf(applied.Keyword,StringComparison.OrdinalIgnoreCase);
            if(ix>=0){Body.Select(ix,applied.Keyword.Length);Body.ScrollToLine(Math.Max(0,Body.GetLineIndexFromCharacterIndex(ix)));}
            Status.Text="已读取原文 · 无写入功能";
        });
    }
    void AskSelected(object s,RoutedEventArgs e){Tabs.SelectedIndex=0;AskScope.SelectedIndex=1;Question.Focus();}
    async void AskLocal(object s,RoutedEventArgs e)=>await Ask(false);
    async void AskAI(object s,RoutedEventArgs e){
        try{
            if(!Profiles.Current.Ready()){Dialogs.Settings(this);UpdateProvider();if(!Profiles.Current.Ready())return;}
        }catch(Exception ex){Status.Text=ex.Message;return;}
        await Ask(true);
    }
    async Task Ask(bool ai){
        string q=Question.Text.Trim();
        if(q.Length==0){Question.Focus();return;}
        int scope=AskScope.SelectedIndex;
        var chosen=Selected();var isSelected=scope==1;
        if(isSelected&&chosen.Count==0){Status.Text="先在文件列表中选择文件，或打开单文件。";return;}
        await Run(async t=>{
            var quote=Regex.Match(q,"[“「『《\"]([^”」』》\"]{1,180})[”」』》\"]");
            string keyword=quote.Success?quote.Groups[1].Value:isSelected?"":Keyword.Text.Trim();
            if(scope==2&&!quote.Success)keyword="";
            var filter=scope==2?new Filter():Inputs();
            if(quote.Success)filter=filter with{Keyword=keyword,Mode="正文"};
            if(!isSelected){
                if(scope==2){ClearInputs();Scopes("");}
                if(quote.Success){Mode.SelectedIndex=1;Keyword.Text=keyword;}
                await ShowList(t,special:filter);
                if(current!.Paths==0){Answer.Text="当前已扫描范围没有匹配记录。请确认扫描范围、索引状态及检索词。";return;}
                chosen=current.Rows.Take(6).ToList();
            }
            long logical=isSelected?chosen.Sum(a=>a.Bytes):current!.Logical;
            long paths=isSelected?chosen.Count:current!.Paths;
            var distinct=chosen.DistinctBy(x=>x.Identity).ToList();
            long files=isSelected?distinct.Count:current!.Files;
            long space=isSelected?distinct.Sum(x=>Math.Max(0,x.Alloc)):current!.Physical;
            long unknown=isSelected?distinct.LongCount(x=>x.Alloc<0):current!.Unknown;
            string summary=$"共 {paths:N0} 条路径，{files:N0} 个独立文件。逻辑合计 {Local.Size(logical)}（{logical} B）。"+
                (unknown==files?"未统计实际分配量。":$"已知分配 {Local.Size(space)}（{space} B），未知 {unknown} 项。");
            string source=isSelected?"选中文件":filter.Root==""?"本电脑已扫描范围":filter.Root;
            if(!isSelected&&keyword=="")summary+=" 统计覆盖当前筛选结果，相关片段仅供参考。";
            var top=chosen.OrderByDescending(a=>a.Bytes).Take(5).ToList();
            string listing=string.Join("\r\n",top.Select((x,i)=>$"{i+1}. {x.Name}　{Local.Size(x.Bytes)}"));
            bool withText=keyword!=""||isSelected||!Regex.IsMatch(q,@"大小|占用|空间|多少个|最大|容量|几份|大文件");
            List<Citation> cites=[];
            if(withText){
                var examples=isSelected?distinct.Take(6).ToList():keyword!=""?db.Examples(12):await Task.Run(()=>db.Ranked(q,t),t);
                if(examples.Count==0&&current!=null&&current.Paths<=6&&!isSelected)examples=db.Examples(6);
                await Task.Run(()=>{
                    foreach(var item in examples){
                        t.ThrowIfCancellationRequested();if(cites.Count==6)break;
                        if(!Local.Doc(item.Full))continue;
                        try{
                            item.Verify();
                            string body=db.Worker.Read(item.Full,t,out _);
                            if(body.Length==0)continue;
                            if(keyword!=""&&!body.Contains(keyword,StringComparison.OrdinalIgnoreCase))continue;
                            string part=Local.Excerpt(body,keyword!=""?keyword:Local.Anchor(body,q));
                            if(cites.Any(a=>a.Part==part))continue;
                            cites.Add(new(item,part));
                        }catch(OperationCanceledException){throw;}catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                },t);
            }
            string references=string.Join("\r\n\r\n",cites.Select((a,i)=>$"[{i+1}] {a.Entry.Full}\r\n{a.Part}"));
            string notes=withText?(cites.Count==0?"\r\n\r\n未取得相关片段。请先补建索引或用引号指定正文关键词。":$"\r\n\r\n本机证据 · {cites.Count} 个片段\r\n"+references):"";
            Answer.Text=source+"\r\n"+summary+notes+"\r\n\r\n按大小排列\r\n"+listing;
            Status.Text="本机统计完成。正文仅展示检索片段，不代表全部文档。";
            if(!ai)return;
            if(withText&&cites.Count==0){Status.Text="没有可引用的文本，未发送请求。";return;}
            var stats=summary+"\n体积排名（按逻辑大小）\n"+string.Join("\n",top.Select((x,i)=>$"F{i+1} {(Regex.IsMatch(x.Type,"^[A-Z0-9]{1,7}$")?x.Type:"FILE")} {x.Bytes} B"));
            var ev=new Evidence(source,stats,cites,q);
            var provider=Profiles.Current;
            var confirm=Dialogs.ConfirmSend(this,ev,provider);
            if(confirm==null){Status.Text="已取消发送。";return;}
            foreach(int idx in confirm.Value.ids)cites[idx-1].Entry.Verify();
            Status.Text=provider.Name+" 正在生成回答…";
            var result=await AssistantService.Answer(provider,confirm.Value.json,confirm.Value.ids,t);
            Answer.Text=provider.Name+" · "+provider.Model+"\r\n"+result+"\r\n\r\n本机核对\r\n"+summary+"\r\n\r\n"+string.Join("\r\n",top.Select((x,i)=>$"F{i+1}　{x.Full}"))+"\r\n\r\n"+string.Join("\r\n\r\n",cites.Select((x,i)=>(x,i)).Where(a=>confirm.Value.ids.Contains(a.i+1)).Select(a=>$"[{a.i+1}] {a.x.Entry.Full}\r\n{a.x.Part}"));
            Status.Text="已完成本次问答。未执行任何文件操作。";
        });
    }
    void Target(object s,RoutedEventArgs e){var dlg=new OpenFolderDialog{Title="选择现有目标文件夹"};if(dlg.ShowDialog(this)==true)Destination.Text=dlg.FolderName;}
    void Stay(object s,RoutedEventArgs e)=>Destination.Clear();
    async void Prepare(object s,RoutedEventArgs e){
        var rows=Selected();string dest=Destination.Text,name=NewName.Text.Trim();
        if(rows.Count==0){Status.Text="先在文件列表中选择要整理的文件。";return;}
        await Run(async t=>{
            var plans=new List<MovePlan>();int n=0;
            foreach(var f in rows){
                n++;
                string leaf=name==""?f.Name:name.Replace("{n}",n.ToString("D2")).Replace("{name}",Path.GetFileNameWithoutExtension(f.Full))+Path.GetExtension(f.Full);
                if(name!=""&&Path.GetExtension(f.Full)!=""&&leaf.EndsWith(Path.GetExtension(f.Full)+Path.GetExtension(f.Full),StringComparison.OrdinalIgnoreCase))leaf=leaf[..^Path.GetExtension(f.Full).Length];
                if(leaf!=Path.GetFileName(leaf)||leaf.Contains(':'))throw new IOException("名称不能包含路径。");
                string path=Path.Combine(dest==""?f.Dir:dest,leaf);
                if(f.Full.Equals(path,StringComparison.OrdinalIgnoreCase))continue;
                var m=new MovePlan(f,path);
                Organizer.Validate(m);plans.Add(m);
            }
            if(plans.Count==0)throw new IOException("请先选择目标目录或填写新名称。");
            if(plans.Select(p=>p.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=plans.Count)throw new IOException("存在同名目标。批量命名时请加入 {n}。");
            await ApplyPlans(plans,false,t);
        });
    }
    async Task ApplyPlans(List<MovePlan> plans,bool undo,CancellationToken token){
        if(!Dialogs.ConfirmMove(this,plans,undo)){Status.Text="清单已取消。";return;}
        var normalized=plans.Count;int n=0;
        foreach(var m in plans){
            Status.Text=$"校验与整理 {++n} / {normalized}　{m.Item.Name}";
            await Task.Run(()=>Organizer.Run(db,m,token,undo),token);
        }
        Body.Clear();Answer.Text="路径已更新。请重新检索以核对文件位置。";Destination.Clear();NewName.Clear();
        await ShowList(token);
        Status.Text=$"完成 {normalized} 项，已校验内容。点击补建索引以更新正文。";
    }
    void History(object s,RoutedEventArgs e)=>Dialogs.History(this,db);
    async void Undo(object s,RoutedEventArgs e)=>await Run(t=>ApplyPlans([Organizer.Last(db)],true,t));
}
