using System.Windows.Input;
namespace DiskLens;
record Branch(string Folder,string Label,long Space,long Files){
    public string Size=>Local.Size(Space);
    public string Details=>$"{Label}   {Size}   ·   {Files:N0} 项";
}
sealed partial class Catalog{
    public List<Branch> Folders(string root,CancellationToken ct){
        // Aggregate once per filesystem identity, assign cross-folder links to a shared block.
        string prefix=root==""?"":Local.Prefix(root);
        db.CreateFunction<string,string>("branch",path=>{
            if(prefix=="")return Path.GetPathRoot(path)??"";
            if(!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return "";
            int cut=path.IndexOf('\\',prefix.Length);
            return cut<0?"":path[..cut];
        },isDeterministic:true);
        var result=new List<Branch>();
        using var c=Cmd("""
          WITH targets AS (SELECT ident,branch(path) AS child,alloc FROM f WHERE rowid in (select rid from chosen)),
          grouped AS (SELECT CASE WHEN min(child)=max(child) THEN min(child) ELSE '*' END AS g,max(alloc) a FROM targets GROUP BY ident)
          SELECT g,CAST(total(max(a,0)) as int),count(*) FROM grouped GROUP BY g ORDER BY 2 DESC
          """);
        using var reg=ct.Register(c.Cancel);
        using var r=c.ExecuteReader();
        while(r.Read()){
            ct.ThrowIfCancellationRequested();
            var folder=r.GetString(0);
            var title=folder switch{""=>"本层文件","*"=>"跨目录硬链接",_=>prefix==""?folder:Path.GetFileName(folder)};
            result.Add(new(folder,title,r.GetInt64(1),r.GetInt64(2)));
        }
        return result;
    }
}
public partial class MainWindow{
    async void Tree(object sender,RoutedEventArgs e){
        if(current==null||current.Paths==0){Status.Text="先扫描文件夹或磁盘。";return;}
        await Run(async ct=>{
            string scope=applied.Root;
            while(true){
                Status.Text="按文件夹汇总已分配空间…";
                var data=await Task.Run(()=>db.Folders(scope,ct),ct);
                var chosen=MapWindow(data,scope);
                if(chosen==null)break;
                scope=chosen;Scopes(scope);
                await ShowList(ct,special:applied with{Root=scope,Page=0});
                if(current?.Paths==0)break;
            }
            Status.Text="空间图已关闭，列表显示当前目录的匹配文件。";
        });
    }
    string? MapWindow(List<Branch> things,string root){
        string? selected=null;
        BeforeDialog();
        var host=new Window{Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title="空间图 · 文件夹占用",Width=Math.Min(1060,ActualWidth-40),Height=Math.Min(690,ActualHeight-28),MinHeight=430,MinWidth=700};
        var dock=new DockPanel{Margin=new Thickness(16)};host.Content=dock;
        var stack=new StackPanel();DockPanel.SetDock(stack,Dock.Top);dock.Children.Add(stack);
        var buttons=new DockPanel{Margin=new Thickness(0,0,0,9)};
        stack.Children.Add(buttons);
        Button Add(string label,Action act){
            var b=new Button{Content=label};DockPanel.SetDock(b,Dock.Right);buttons.Children.Add(b);b.Click+=(_,_)=>act();return b;
        }
        Add("查看本层列表",()=>host.Close()).Style=(Style)Application.Current.FindResource("Go");
        Add("上一级",()=>{
            var parent=Path.GetDirectoryName(root);
            selected=parent!=null&&db.Roots().Any(r=>Local.In(parent,r))?parent:"";
            host.Close();
        }).IsEnabled=root!="";
        buttons.Children.Add(new TextBlock{Text=root==""?"本电脑 · 已扫描位置":root,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=17,FontWeight=FontWeights.SemiBold,ToolTip=root});
        stack.Children.Add(new TextBlock{Text="按已分配空间绘制　·　点击色块或双击右侧文件夹进入下一级　·　保留检索条件",Margin=new Thickness(1,0,0,13),Foreground=Theme.B("Muted")});
        var list=new ListBox{ItemsSource=things,DisplayMemberPath="Details",Width=286,BorderThickness=new Thickness(0),Padding=new Thickness(6)};
        list.ItemContainerStyle=new Style(typeof(ListBoxItem)){Setters={new Setter(Control.PaddingProperty,new Thickness(6,9,6,9))}};
        DockPanel.SetDock(list,Dock.Right);dock.Children.Add(list);
        var canvas=new Canvas{Background=Theme.B("Track"),Margin=new Thickness(0,0,12,0),ClipToBounds=true};dock.Children.Add(canvas);
        void Choose(Branch item){
            if(item.Folder=="*")return;
            if(item.Folder=="#"){list.ScrollIntoView(things[34]);return;}
            if(item.Folder!="")selected=item.Folder;
            host.Close();
        }
        list.MouseDoubleClick+=(_,_)=>{if(list.SelectedItem is Branch b)Choose(b);};
        var rows=things.Where(x=>x.Space>0).Take(34).ToList();
        if(things.Count>34&&things.Skip(34).Sum(x=>x.Space)>0)rows.Add(new("#","其他目录",things.Skip(34).Sum(x=>x.Space),things.Count-34));
        string[] colors=["#11766F","#426992","#366965","#625694","#855B3C","#306579","#436B58","#59577A"];
        if(Theme.Neon)colors=["#125B77","#263C83","#823249","#115B67","#36486B","#6D344F","#24506C","#373C75"];
        if(Theme.Eva)colors=["#8C3A0A","#34735C","#9A2828","#72521E","#1D527F","#692F25","#736123","#5C4C20"];
        if(Theme.Mode=="cyber")colors=["#882A33","#185E65","#833F32","#4D396B","#8B4D2C","#683141","#2A5D61","#562036"];
        void Split(int first,int last,double x,double y,double w,double h){
            if(first>=last||w<=0||h<=0)return;
            if(last-first==1){
                var b=rows[first];
                var text=new TextBlock{Text=b.Label+(h>=57?"\n"+b.Size:""),FontSize=w>185&&h>95?16:12,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brush("#FFFFFF"),LineHeight=23,Margin=new Thickness(9,6,7,4),VerticalAlignment=VerticalAlignment.Top,Visibility=w>52&&h>34?Visibility.Visible:Visibility.Collapsed};
                var rect=new Border{Width=Math.Max(0,w-2),Height=Math.Max(0,h-2),Child=text,Background=Brush(colors[first%colors.Length]),ToolTip=b.Details,ClipToBounds=true,Cursor=Cursors.Hand,CornerRadius=new CornerRadius(3)};
                rect.MouseLeftButtonUp+=(_,_)=>Choose(b);rect.MouseEnter+=(_,_)=>rect.Opacity=.85;rect.MouseLeave+=(_,_)=>rect.Opacity=1;
                Canvas.SetTop(rect,y);Canvas.SetLeft(rect,x);canvas.Children.Add(rect);return;
            }
            double full=rows.GetRange(first,last-first).Sum(b=>(double)b.Space),portion=rows[first].Space;
            int mid=first+1;
            while(mid<last-1&&Math.Abs((portion+rows[mid].Space)-full/2)<Math.Abs(portion-full/2))portion+=rows[mid++].Space;
            double frac=portion/full;
            if(w>=h){Split(first,mid,x,y,w*frac,h);Split(mid,last,x+w*frac,y,w*(1-frac),h);}
            else{Split(first,mid,x,y,w,h*frac);Split(mid,last,x,y+h*frac,w,h*(1-frac));}
        }
        canvas.SizeChanged+=(_,_)=>{canvas.Children.Clear();Split(0,rows.Count,0,0,canvas.ActualWidth,canvas.ActualHeight);};
        host.ShowDialog();return selected;
    }
}
