using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Globalization;
namespace DiskLens;
static class Theme{
    public static bool Dark{get;private set;}=true;
    public static SolidColorBrush B(string key)=>(SolidColorBrush)Application.Current.FindResource(key);
    static Color C(string s)=>(Color)ColorConverter.ConvertFromString(s);
    [DllImport("dwmapi.dll",PreserveSig=true)]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    public static void Chrome(Window window){
        var h=new WindowInteropHelper(window).Handle;if(h==IntPtr.Zero)return;
        int dark=Dark?1:0;
        DwmSetWindowAttribute(h,20,ref dark,4);
        foreach(var (attr,key) in new[]{(35,"Caption"),(36,"Accent")}){
            Color color=B(key).Color;
            int value=Dark?color.R|(color.G<<8)|(color.B<<16):-1;
            DwmSetWindowAttribute(h,attr,ref value,4);
        }
    }
    public static string Mode{get;private set;}="neon";
    public static bool Eva=>Mode=="eva";
    public static bool Neon=>Mode=="neon";
    public static bool Instrument=>Eva||Neon;
    public static void Init(){
        Apply(File.Exists(Local.Store("theme.txt"))?File.ReadAllText(Local.Store("theme.txt")).Trim():"neon");
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((o,e)=>Chrome((Window)o)));
    }
    public static readonly string[] Modes=["neon","eva","cyber","light"];
    public static void Apply(string mode){
        int index=Math.Max(0,Array.IndexOf(Modes,mode));
        Mode=Modes[index];Dark=index!=3;
        var res=Application.Current.Resources;
        string[] keys="Ink Muted Teal Accent Edge HardEdge Panel Caption Input Surface RowAlt Stroke ButtonFill ButtonInk GoFill GoInk Hover HoverInk Highlight SelectedInk Track TableHead Label TabFill TabInk Subtle Alert Bright".Split();
        string[] palettes=[
          "E3F7FF 95B9D1 6CEFF6 2DD9FF 245376 449CC1 0A192F 081326 050F21 071327 0D1E37 193452 0F2846 A5ECFF 49ECF6 021429 173F64 C0FCFF 113F5F ABFBFF 183453 112F51 91E9FF 54E4FB 031627 8DAAC0 FF2856 C0FAFF",
          "F4E8DC D2AD8A 5EE39B F08724 82421A E57923 110A08 0B0607 090506 0B0607 1C0F09 462412 271407 FFAD51 F48E28 130902 543016 FEC272 154530 81F5BA 482310 351808 FFAD5D F08724 090401 BF9C7C ED301A FFB550",
          "F8E8E6 D4AFAC 68EFF5 FF655E 80383E C35151 20141B 201016 130F17 140F17 25161D 43242F 341920 FF9891 FF635B 200E14 57303A 78FFFF 103942 7BF8F6 4B252E 411F29 FF958A 6EEBF1 112930 B5979C FF645A 83FAFE",
          "192F39 586F79 066E68 096D68 D8E3E5 B3C9CD FFFFFF F4F7F8 FFFFFF F4F8F8 F9FBFC EDF1F2 FFFFFF 203944 066E68 FFFFFF E0F3F1 005A53 D7EFEB 005B54 EBF1F2 F0F5F6 47616A DCEDEA 006C65 657B84 B55135 066E68"];
        var colors=palettes[index].Split();
        for(int i=0;i<keys.Length;i++){
            var b=new SolidColorBrush(C("#"+colors[i]));b.Freeze();res[keys[i]]=b;
        }
        string[][] logos=[
            ["E2FFFF","59F5FF","02C8FB","267CFD","2750C5","FF3A62"],
            ["FFF2C8","FFD078","FC9120","E6570D","AF3009","5EE39B"],
            ["FFE0CE","FF9288","FF5F5A","C93650","882034","6EEBF1"],
            ["D2FFFA","76EEE2","22BAAD","088A89","02646A","FF5169"]];
        string[] logoKeys=["MarkIce","MarkTop","MarkMiddle","MarkLower","MarkEdge"];
        for(int i=0;i<logoKeys.Length;i++)res[logoKeys[i]]=C("#"+logos[index][i]);
        res["MarkSignal"]=new SolidColorBrush(C("#"+logos[index][5]));
        res["MarkIceBrush"]=new SolidColorBrush((Color)res["MarkIce"]);
        res["CanvasBackground"]=new LinearGradientBrush(C(new[]{"#0C2141","#190C06","#35171C","#F4F7F8"}[index]),C(new[]{"#040917","#050303","#08141B","#F4F7F8"}[index]),88);
        res["HudVisibility"]=Dark?Visibility.Visible:Visibility.Collapsed;
        res["DashboardVisibility"]=Instrument?Visibility.Visible:Visibility.Collapsed;
        res["MetricFont"]=new FontFamily(Instrument?"Times New Roman":"Consolas");
        res["HeaderFont"]=new FontFamily(Instrument?"SimSun, Microsoft YaHei UI":"Microsoft YaHei UI");
        res["PanelRadius"]=new CornerRadius(Dark?0:10);
        res["ControlRadius"]=new CornerRadius(Dark?0:6);
        res[SystemColors.WindowBrushKey]=B("Input");
        res[SystemColors.WindowTextBrushKey]=B("Ink");
        res[SystemColors.HighlightBrushKey]=B("Highlight");
        res[SystemColors.HighlightTextBrushKey]=B("SelectedInk");
        res[SystemColors.ControlBrushKey]=B("Panel");
        res[SystemColors.ControlTextBrushKey]=B("Ink");
        foreach(Window w in Application.Current.Windows)Chrome(w);
    }
}
public class HudFrame:Border{
    public bool Panel{get;set;}
    protected override void OnRender(DrawingContext d){
        if(!Theme.Dark){base.OnRender(d);return;}
        double w=ActualWidth-.5,h=ActualHeight-.5;
        if(w<=4||h<=4)return;
        double cut=Theme.Instrument?0.5:Math.Min(Math.Min(w,h)/4,Panel?14:8),left=Panel?cut:0.5;
        var g=new StreamGeometry();
        using(var c=g.Open()){
            c.BeginFigure(new Point(left,.5),true,true);
            c.PolyLineTo([new(w,.5),new(w,h-cut),new(w-cut,h),new(.5,h),new(.5,left)],true,false);
        }
        g.Freeze();var line=BorderBrush==null?null:new Pen(BorderBrush,1);
        d.DrawGeometry(Background,line,g);
        if(Panel){
            var p=new Pen(Theme.B("Accent"),2);
            if(Theme.Instrument){
                double l=Theme.Neon?14:24;
                foreach(double i in new[]{1d,w-1})foreach(double j in new[]{1d,h-1}){
                    d.DrawLine(p,new(i,j),new(i+(i<2?l:-l),j));d.DrawLine(p,new(i,j),new(i,j+(j<2?7:-7)));
                }
                if(Theme.Eva)d.DrawRectangle(Theme.B("Alert"),null,new Rect(w-65,1,36,3));
                return;
            }
            d.DrawLine(p,new(1,left+20),new(1,left));
            d.DrawLine(p,new(1,left),new(left,1));
            d.DrawLine(p,new(left,1),new(left+58,1));
            d.DrawLine(p,new(w-cut-24,h-.5),new(w-cut,h-.5));
            d.DrawLine(p,new(w-cut,h-.5),new(w-.5,h-cut));
            if(w>210)for(int i=0;i<5;i++){
                double x=w-20-i*6;
                d.DrawLine(new Pen(Theme.B("HardEdge"),2),new(x,5),new(x-3,9));
            }
        }
    }
}
public class Meter:FrameworkElement{
    public double Fraction{get;set;}
    public bool Warning{get;set;}
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;
        if(w<5||h<=0)return;
        int n=Math.Max(8,(int)(w/10.5));
        var tint=Theme.B(Warning&&Theme.Instrument?"Alert":Warning?"Accent":"Teal");var empty=Theme.B("Track");
        for(int i=0;i<n;i++){
            double x=i*w/n;
            var brush=i<Math.Round(Fraction*n)?tint:empty;
            if(Theme.Instrument){
                var g=new StreamGeometry();
                using(var ctx=g.Open()){
                    double dw=Math.Max(1,w/n-3);ctx.BeginFigure(new(x+3,0),true,true);
                    ctx.PolyLineTo([new(x+dw+3,0),new(x+dw,h),new(x,h)],true,false);
                }
                dc.DrawGeometry(brush,null,g);
            }else dc.DrawRectangle(brush,null,new Rect(x,0,Math.Max(1,w/n-2),h));
        }
    }
}
public class Signal:FrameworkElement{
    protected override void OnRender(DrawingContext d){
        double w=ActualWidth,mid=w*.53;
        if(w<150)return;
        if(Theme.Instrument){
            double offset=Math.Max(0,w-176);
            d.DrawLine(new Pen(Theme.B("HardEdge"),1),new(0,4),new(offset-6,4));
            for(double x=offset;x<w-7;x+=10)d.DrawLine(new Pen(Theme.B("Alert"),5),new(x,8),new(x+5,0));
            return;
        }
        var coral=new Pen(Theme.B("Accent"),1.3);
        var cyan=new Pen(Theme.B("Teal"),1.3);
        d.DrawLine(coral,new(0,7),new(mid,7));d.DrawLine(coral,new(mid,7),new(mid+6,1));d.DrawLine(coral,new(mid+6,1),new(w-95,1));
        for(int i=0;i<11;i++){var x=w-85+i*8;d.DrawLine(i<8?coral:cyan,new(x,7),new(x+4,1));}
    }
}
public class ScanGlyph:FrameworkElement{
    protected override void OnRender(DrawingContext d){
        var a=Theme.B("Teal");var r=Theme.B("Accent");var dim=Theme.B("HardEdge");
        var pen=new Pen(dim,1);
        double x=ActualWidth/2,y=ActualHeight/2;
        d.DrawEllipse(null,pen,new(x,y),35,35);d.DrawEllipse(null,new Pen(Theme.B("Edge"),1),new(x,y),29,29);
        for(int i=0;i<48;i++){
            double angle=i*Math.PI/24;
            double c=Math.Cos(angle),s=Math.Sin(angle);
            d.DrawLine(new Pen(i%6==0?a:r,i%6==0?2:1),new(x+37*c,y+37*s),new(x+(i%6==0?44:39)*c,y+(i%6==0?44:39)*s));
        }
        d.DrawEllipse(null,new Pen(a,3),new(x-4,y-4),10,10);
        d.DrawLine(new Pen(a,4),new(x+4,y+4),new(x+16,y+16));
        foreach(int dir in new[]{-1,1}){
            d.DrawLine(pen,new(x+dir*50,y),new(x+dir*99,y));
            for(int i=0;i<3;i++)d.DrawRectangle(r,null,new(x+dir*(104+i*7)-2,y-2,4,4));
        }
    }
}
public partial class MainWindow{
    void SetVisuals(){
        ThemeBox.SelectedIndex=Array.IndexOf(Theme.Modes,Theme.Mode);
        if(Theme.Instrument)Monitor.Begin();else Monitor.End();
        foreach(var el in Walk(this))if(el is HudFrame or Signal or ScanGlyph)((UIElement)el).InvalidateVisual();
        DrivesView();
        if(current!=null)Draw(current);
    }
    static IEnumerable<Visual> Walk(Visual root){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            if(VisualTreeHelper.GetChild(root,i) is not Visual item)continue;
            yield return item;
            foreach(var kid in Walk(item))yield return kid;
        }
    }
    void ToggleTheme(object sender,SelectionChangedEventArgs e){
        if(ThemeBox.SelectedIndex<0||Theme.Modes[ThemeBox.SelectedIndex]==Theme.Mode)return;
        Theme.Apply(Theme.Modes[ThemeBox.SelectedIndex]);SetVisuals();
        try{File.WriteAllText(Local.Store("theme.txt"),Theme.Mode);}catch{Status.Text="本次已切换，无法保存主题偏好。";}
    }
}

public sealed class LivePanel:FrameworkElement{
    public bool Compact{get;set;}
    internal int SampleCount=>samples.Count;
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Memory status);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory{public uint Length,Percent;public ulong a,b,c,d,e,f,g;}
    readonly System.Windows.Threading.DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    ulong oldTotal,oldIdle;
    readonly Queue<(double cpu,double ram)> samples=new();
    public LivePanel(){timer.Tick+=(_,_)=>Sample();Unloaded+=(_,_)=>End();}
    public void Begin(){Sample();timer.Start();}
    public void End(){timer.Stop();oldTotal=oldIdle=0;samples.Clear();}
    void Sample(){
        var mem=new Memory{Length=64};
        if(GetSystemTimes(out var idle,out var k,out var u)&&GlobalMemoryStatusEx(ref mem)){
            ulong total=k+u;
            if(oldTotal>0&&total>oldTotal){
                var cpu=100d*(1d-(idle-oldIdle)/(double)(total-oldTotal));
                samples.Enqueue((Math.Clamp(cpu,0,100),mem.Percent));
                while(samples.Count>50)samples.Dequeue();
            }
            oldTotal=total;oldIdle=idle;
        }
        InvalidateVisual();
    }
    static void Digit(DrawingContext d,int ch,double x,double y,double height){
        int bits=new[]{63,6,91,79,102,109,125,7,127,111}[ch];
        var tone=Theme.B("Bright");
        double scale=height/32;
        d.PushTransform(new TranslateTransform(x,y));d.PushTransform(new ScaleTransform(scale,scale));
        var points=new (Point a,Point b)[]{(new(3,1.7),new(15,1.7)),(new(16.5,3),new(16.5,14.8)),(new(16.5,17.3),new(16.5,29)),(new(3,30.6),new(15,30.6)),(new(1.5,17.3),new(1.5,29)),(new(1.5,3),new(1.5,14.8)),(new(3,16),new(15,16))};
        for(int i=0;i<7;i++){
            var (a,b)=points[i];bool on=(bits&(1<<i))!=0;
            if(on){d.PushOpacity(.105);d.DrawLine(new Pen(tone,6.3),a,b);d.Pop();}
            var pen=new Pen(on?tone:Theme.B("Stroke"),2.65){StartLineCap=PenLineCap.Triangle,EndLineCap=PenLineCap.Triangle};
            d.DrawLine(pen,a,b);
        }
        d.Pop();d.Pop();
    }
    void DrawCompact(DrawingContext d){
        if(ActualWidth<16||ActualHeight<16)return;
        d.PushTransform(new ScaleTransform(ActualWidth/274,ActualHeight/48));
        var edge=Theme.B("Stroke");
        var accent=Theme.B("Accent");
        double x=1;
        foreach(char c in DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture)){
            if(c==':'){
                foreach(int y in new[]{16,29})d.DrawEllipse(accent,null,new(x+2.8,y),1.85,1.85);
                x+=10;
            }else{Digit(d,c-'0',x,6.5,32);x+=20.7;}
        }
        d.DrawLine(new Pen(Theme.B("Edge"),1),new(154,3),new(154,44));
        void Label(string s,double left,double top,double sz,Brush brush){
            d.DrawText(new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Consolas"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),
                sz,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip),new(left,top));
        }
        var latest=samples.LastOrDefault();
        for(int i=0;i<2;i++){
            var color=Theme.B(i==0?"Teal":"Alert");
            var percent=i==0?latest.cpu:latest.ram;
            double start=167+58*i;
            Label(i==0?"CPU":"RAM",start,0,12,color);
            Label(samples.Count==0?"—":percent.ToString("0")+"%",start,13,19,Theme.B("Ink"));
            for(int j=0;j<12;j++){
                d.DrawRectangle(j<Math.Round(percent*.12)?color:edge,null,new Rect(start+4*j,39,3,5));
            }
        }
        d.Pop();
    }
    protected override void OnRender(DrawingContext d){
        if(Compact){DrawCompact(d);return;}
        if(!Theme.Instrument||ActualWidth<50||ActualHeight<50)return;
        double scale=Math.Min(ActualWidth/270,ActualHeight/108);
        d.PushTransform(new TranslateTransform((ActualWidth-270*scale)/2,(ActualHeight-108*scale)/2));
        d.PushTransform(new ScaleTransform(scale,scale));
        var accent=Theme.B("Accent");var mint=Theme.B("Teal");var white=Theme.B("Ink");var red=Theme.B("Alert");
        void Text(string s,double x,double y,double sz,Brush fg,string font="Consolas"){
            d.DrawText(new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily(font),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),sz,fg,VisualTreeHelper.GetDpi(this).PixelsPerDip),new(x,y));
        }
        var now=DateTime.Now;
        Text(now.ToString("yyyy年 MM月 dd日"),1,0,13,accent,"SimSun");
        for(int i=0;i<4;i++)d.DrawLine(new Pen(red,5),new(121+i*9,11),new(126+i*9,1));
        double x=1;
        foreach(char c in now.ToString("HH:mm:ss",CultureInfo.InvariantCulture)){
            if(c==':'){d.DrawEllipse(mint,null,new(x+3,29),1.8,1.8);d.DrawEllipse(mint,null,new(x+3,44),1.8,1.8);x+=11;}
            else {Digit(d,c-'0',x,19,36);x+=23;}
        }
        d.DrawRectangle(Theme.B("Bright"),null,new Rect(1,64,68,16));
        Text("本地时间",10,65,12,Theme.B("Input"),"SimSun");
        d.DrawRectangle(Theme.B("TableHead"),null,new Rect(69,64,90,16));
        Text("SYS / CLOCK",77,65,11,Theme.B("Label"));
        var latest=samples.LastOrDefault();
        Text("CPU",174,1,11,mint);Text("RAM",227,1,11,red);
        Text(samples.Count==0?"—":latest.cpu.ToString("0")+"%",174,14,18,white,"Times New Roman");
        Text(samples.Count==0?"—":latest.ram.ToString("0")+"%",226,14,18,white,"Times New Roman");
        for(int i=0;i<5;i++){
            d.DrawLine(new Pen(Theme.B("Stroke"),.8),new(174,40+10*i),new(267,40+10*i));
            d.DrawLine(new Pen(Theme.B("Stroke"),.8),new(174+23*i,40),new(174+23*i,80));
        }
        for(int j=0;j<2;j++){
            Point? last=null;int n=50-samples.Count;
            foreach(var item in samples){
                var pt=new Point(174+n++*1.87,80-(j==0?item.cpu:item.ram)*.4);
                var b=j==0?mint:red;
                if(last!=null){d.PushOpacity(.20);d.DrawLine(new Pen(b,4),last.Value,pt);d.Pop();d.DrawLine(new Pen(b,1.6),last.Value,pt);}
                last=pt;
            }
            if(last.HasValue)d.DrawEllipse(j==0?mint:red,null,last.Value,2,2);
        }
        for(int i=0;i<65;i++)d.DrawLine(new Pen(i%5==0?Theme.B("Bright"):Theme.B("HardEdge"),1.6),new(2+i*4.1,104),new(2+i*4.1,i%5==0?92:98));
        d.Pop();d.Pop();
    }
}
