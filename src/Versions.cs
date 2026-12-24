using System.Globalization;
using System.Windows.Data;
namespace DiskLens;
sealed record Versioned(Entry File,string Series,string Label,Version? Number,DateTime? Date,bool Tagged){
    public string Name=>File.Name;
    public string Location=>File.Dir;
    public string Size=>File.Size;
    public string Changed=>new DateTime(File.Modified,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public override string ToString()=>Choice;
    public string Choice=>Label+"　"+File.Name+"　·　"+Changed+"　"+File.Dir;
    static readonly Regex dateRx=new(@"(?<!\d)(20\d\d)[_./-]?(0[1-9]|1[012])[_./-]?(0[1-9]|[12]\d|3[01])$",RegexOptions.Compiled);
    static readonly Regex numRx=new(@"(?ix)(?:(?<![a-z])(?:version|ver\.?|版本|修订|revision|rev\.?|第)[ _.-]*|[vV]\s*|(?:^|[ _-])(?=\d{1,4}\.\d))(?<v>\d{1,6}(?:\.\d{1,6}){0,3})(?:版|稿|次)?$",RegexOptions.Compiled);
    static readonly Regex markRx=new(@"(?i)(最终定稿|最终版本|正式版本|修订版|修改版|完整版|定稿版|最新版|终版|最终版|定稿|修订稿|初稿|初版|草稿|终稿|复件|副本|修订|修改|备份|送审稿|正式版|final|draft|copy|backup|修正版|第[一二三四五六七八九十]+[版稿])$",RegexOptions.Compiled);
    static readonly Regex copyRx=new(@"[（(](\d{1,4})[)）]$",RegexOptions.Compiled);
    const string trim=" \u3000._-—–~()[]（）【】";
    public static Versioned Parse(Entry row){
        string s=Path.GetFileNameWithoutExtension(row.Full).Normalize(NormalizationForm.FormKC).Trim();
        Version? number=null;DateTime? date=null;
        List<string> marks=[];
        for(int n=0;n<7;n++){
            var copy=copyRx.Match(s);
            if(copy.Success){marks.Add("副本 "+copy.Groups[1]);s=s[..copy.Index].TrimEnd(' ','-','_');continue;}
            s=s.TrimEnd(trim.ToCharArray());
            var dt=dateRx.Match(s);
            if(dt.Success&&DateTime.TryParseExact(dt.Groups[1].Value+dt.Groups[2].Value+dt.Groups[3].Value,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var val)){
                date??=val;marks.Add(val.ToString("yyyy-MM-dd"));s=s[..dt.Index];continue;
            }
            var ver=numRx.Match(s);
            if(ver.Success&&number==null){
                var v=ver.Groups["v"].Value;
                if(Version.TryParse(v.Contains('.')?v:v+".0",out number)){marks.Add("v"+v);s=s[..ver.Index];continue;}
            }
            var mark=markRx.Match(s);
            if(mark.Success){marks.Add(mark.Value);s=s[..mark.Index];continue;}
            break;
        }
        s=s.Trim(trim.ToCharArray());
        if(s.Length==0)s=Path.GetFileNameWithoutExtension(row.Name);
        string ext=Path.GetExtension(row.Name).ToLowerInvariant();
        return new(row,s+ext,marks.Count==0?"未标版":string.Join(" · ",marks.AsEnumerable().Reverse()),number,date,marks.Count>0);
    }
}
sealed record Family(string Title,List<Versioned> Items){
    public string Display=>Title+"   ("+Items.Count+")";
    public string Hint{
        get{
            var top=Items[0];
            var newest=Items.MaxBy(x=>x.File.Modified)!;
            string tag=top.Number!=null?"最高编号 "+top.Label:top.Date!=null?"最近文件名日期 "+top.Label:"未发现明确版本号，按修改时间排列";
            if(top.Number!=null&&Items.Count(x=>x.Number==top.Number)>1)tag+="（同号多份）";
            if(top!=newest&&newest.File.Modified>top.File.Modified)tag+="。注意，修改时间最新的是 "+newest.Name;
            if(Items.Select(x=>x.File.Identity).Distinct().Count()!=Items.Count)tag+="。含同一文件的硬链接";
            return tag+"。仅作候选，需核对原文。";
        }
    }
}
sealed partial class Catalog{
    public List<Family> Families(CancellationToken token){
        var groups=new Dictionary<string,List<Versioned>>(StringComparer.OrdinalIgnoreCase);
        using var c=Cmd($"""
        select {cols} from f where rowid in (select rid from chosen where ext in
        ('.txt','.log','.md','.pdf','.doc','.docx','.xlsx','.xls','.ppt','.pptx','.csv','.rst','.tsv','.wps','.et','.dps','.rtf','.zip','.7z','.psd','.ai','.dwg','.vsdx','.odt','.epub','.xmind','.rar'))
        """);
        using var r=c.ExecuteReader();
        while(r.Read()){
            token.ThrowIfCancellationRequested();
            var v=Versioned.Parse(new(r.GetString(0),r.GetInt64(1),r.GetInt64(2),r.GetInt64(3),r.GetString(4),r.GetString(5),r.GetString(6)));
            if(!groups.TryGetValue(v.Series,out var g))groups[v.Series]=g=[];
            g.Add(v);
        }
        return groups.Where(x=>x.Value.Count>1).Select(g=>new Family(g.Key,g.Value.OrderByDescending(v=>v.Number).ThenByDescending(v=>v.Date).ThenByDescending(v=>v.File.Modified).ToList()))
          .OrderByDescending(g=>g.Items.Any(x=>x.Tagged)).ThenByDescending(g=>g.Items.Max(x=>x.File.Modified)).ToList();
    }
    public string Diff(Versioned a,Versioned b,CancellationToken ct){
        if(a.File.Full==b.File.Full)return "请选两份不同的文件。";
        a.File.Verify();b.File.Verify();
        string heading=$"A   {a.File.Full}\r\nB   {b.File.Full}\r\n";
        if(a.File.Identity==b.File.Identity)return heading+"这两条路径指向同一文件对象。";
        if(a.File.Bytes==b.File.Bytes){
            using var left=File.OpenRead(a.File.Full);using var right=File.OpenRead(b.File.Full);
            if(SHA256.HashDataAsync(left,ct).AsTask().Result.SequenceEqual(SHA256.HashDataAsync(right,ct).AsTask().Result))
              return heading+"两份文件的主数据流 SHA-256 一致。文件名、属性和附加数据流未参与比较。";
        }
        string info=heading+"主数据流不同。B 相较 A "+(b.File.Bytes>=a.File.Bytes?"增加 ":"减少 ")+Local.Size(Math.Abs(b.File.Bytes-a.File.Bytes))+"。";
        if(!Local.Doc(a.Name)||a.File.Bytes>67108864||b.File.Bytes>67108864)return info+"\n此格式或大小仅比较文件字节。";
        string leftBody=Worker.Read(a.File.Full,ct,out bool cut1);
        string rightBody=Worker.Read(b.File.Full,ct,out bool cut2);
        if(leftBody==""||rightBody=="")return info+" 其中至少一份没有提取到文字。";
        static string[] Parts(string s)=>Regex.Split(s,@"[\r\n]+|(?<=[。！？；])").Select(x=>x.Trim()).Where(x=>x!="").ToArray();
        var old=Parts(leftBody);var now=Parts(rightBody);
        var lost=old.Except(now).ToList();var added=now.Except(old).ToList();
        static string Sample(List<string> items)=>string.Join("\r\n",items.Take(12).Select(x=>"• "+Local.Clip(x,300)));
        return info+(cut1||cut2?" 仅比较前 36 万字符。":"")+
           (added.Count+lost.Count==0?"\r\n提取出的句段集合相同，仍可能有格式、顺序、重复次数或元数据差异。":
           $"\r\n按去重后的文本句段比较，每组最多列 12 条。\r\n\r\nB 独有（{added.Count}）\r\n{Sample(added)}\r\n\r\nA 独有（{lost.Count}）\r\n{Sample(lost)}");
    }
}
public partial class MainWindow{
    async void VersionCheck(object s,RoutedEventArgs e)=>await Run(async ct=>{
        if(current==null||current.Paths==0){Status.Text="先选择文件夹并扫描，再识别文件版本。";return;}
        Status.Text="正在按名称、日期和版本编号整理候选…";
        var groups=await Task.Run(()=>db.Families(ct),ct);
        if(groups.Count==0){Status.Text="当前结果没有同系列候选。可清空筛选后重试。";return;}
        BeforeDialog();
        var w=new Window{Title="版本识别 · 只读比较",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=Math.Min(1080,ActualWidth-25),Height=Math.Min(745,ActualHeight-18),MinWidth=780,MinHeight=520};
        var outer=new DockPanel{Margin=new Thickness(16)};w.Content=outer;
        var header=new TextBlock{Text=$"找到 {groups.Count:N0} 个同名或同系列候选组　·　同扩展名分组，按版本号、文件名日期和修改时间排序",FontSize=14,Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(header,Dock.Top);outer.Children.Add(header);
        var side=new DockPanel{Width=236,Margin=new Thickness(0,0,13,0)};DockPanel.SetDock(side,Dock.Left);outer.Children.Add(side);
        var find=new TextBox{ToolTip="按系列名过滤",Margin=new Thickness(0,0,0,5)};
        DockPanel.SetDock(find,Dock.Top);side.Children.Add(find);
        var list=new ListBox{ItemsSource=groups,DisplayMemberPath="Display",BorderThickness=new Thickness(0),Padding=new Thickness(5)};
        list.ItemContainerStyle=new Style(typeof(ListBoxItem)){Setters={new Setter(Control.PaddingProperty,new Thickness(5,8,5,8))}};
        side.Children.Add(list);
        var main=new DockPanel();outer.Children.Add(main);
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);main.Children.Add(top);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Foreground=Theme.B("Teal"),Margin=new Thickness(0,2,0,8)};
        top.Children.Add(hint);
        var grid=new DataGrid{Height=157,IsReadOnly=true,AutoGenerateColumns=false,CanUserSortColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Theme.B("Stroke"),RowHeight=29,Background=Theme.B("Panel"),BorderThickness=new Thickness(0)};
        foreach(var (title,prop,width) in new[]{("识别版本","Label",115),("名称","Name",172),("修改时间","Changed",145),("大小","Size",84),("位置","Location",260)})
            grid.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(prop),Width=width});
        top.Children.Add(grid);
        ComboBox Select(string label){
            var ln=new DockPanel();top.Children.Add(ln);
            ln.Children.Add(new TextBlock{Text=label,Margin=new Thickness(2,0,8,0)});
            var c=new ComboBox{DisplayMemberPath="Choice"};ln.Children.Add(c);return c;
        }
        var a=Select("A");var b=Select("B");
        var buttons=new WrapPanel();top.Children.Add(buttons);
        var compare=new Button{Content="比较 A → B",Style=(Style)Application.Current.FindResource("Go")};
        var pick=new Button{Content="将 B 送到问答区"};var cancelBtn=new Button{Content="停止比较",IsEnabled=false};
        buttons.Children.Add(compare);buttons.Children.Add(pick);buttons.Children.Add(cancelBtn);
        var diff=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12),Margin=new Thickness(0,7,0,0)};
        main.Children.Add(diff);
        CancellationTokenSource? cts=null;
        cancelBtn.Click+=(_,_)=>cts?.Cancel();
        w.Closing+=(_,args)=>{if(cts!=null){args.Cancel=true;cts.Cancel();}};
        a.SelectionChanged+=(_,_)=>diff.Clear();b.SelectionChanged+=(_,_)=>diff.Clear();
        find.TextChanged+=(_,_)=>{list.ItemsSource=groups.Where(g=>g.Title.Contains(find.Text,StringComparison.OrdinalIgnoreCase)).ToList();list.SelectedIndex=0;};
        list.SelectionChanged+=(_,_)=>{
            var f=list.SelectedItem as Family;
            grid.ItemsSource=a.ItemsSource=b.ItemsSource=f?.Items;
            hint.Text=f?.Hint??"没有匹配组。";a.SelectedIndex=1;b.SelectedIndex=0;
            diff.Text="选择两份文件后点击比较。文件内容仅在本机读取。";
        };
        compare.Click+=async(_,_)=>{
            if(a.SelectedItem is not Versioned va||b.SelectedItem is not Versioned vb)return;
            side.IsEnabled=compare.IsEnabled=pick.IsEnabled=a.IsEnabled=b.IsEnabled=false;cancelBtn.IsEnabled=true;
            cts=new();diff.Text="正在读取和比较…";
            try{diff.Text=await Task.Run(()=>db.Diff(va,vb,cts.Token));}
            catch(Exception ex){diff.Text=cts.IsCancellationRequested?"已取消":ex.Message;}
            finally{cts.Dispose();cts=null;side.IsEnabled=compare.IsEnabled=pick.IsEnabled=a.IsEnabled=b.IsEnabled=true;cancelBtn.IsEnabled=false;}
        };
        pick.Click+=(_,_)=>{
            if(b.SelectedItem is not Versioned v)return;
            Files.UnselectAll();standalone=v.File;ShowSelected();Tabs.SelectedIndex=0;AskScope.SelectedIndex=1;Question.Text="概括当前版本的主要内容。";w.Close();
        };
        list.SelectedIndex=0;w.ShowDialog();Status.Text="已关闭版本比较，文件未改动。";
    });
}
