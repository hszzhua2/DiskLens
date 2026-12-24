using System.Net.Http.Headers;
namespace DiskLens;
sealed record Provider(string Id,string Name,string BaseUrl,string Model,bool Reasoning=false,int MaxTokens=0){
    public override string ToString()=>Name;
    public const string SF="https://api.siliconflow.cn/v1";
    public const string SFName="硅基流动";
    public string ChatUrl()=>Normalize(BaseUrl)+"/chat/completions";
    public string ModelsUrl()=>Normalize(BaseUrl)+"/models";
    public bool LocalOnly()=>new Uri(Normalize(BaseUrl)).IsLoopback;
    public string Target(){
#if SELFTEST
        if(Id=="default")return "DiskLens.Tests."+Path.GetFileName(Path.GetDirectoryName(Local.Data));
#endif
        string url=Normalize(BaseUrl);
        if(Id=="default"&&url==SF)return "DiskLens.SiliconFlow";
        return "DiskLens.AI."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Id+"|"+url)));
    }
    public bool Ready()=>LocalOnly()||AssistantService.Key(Target())!="";
    public static string Normalize(string s){
        s=s.Trim().TrimEnd('/');
        if(!Uri.TryCreate(s,UriKind.Absolute,out var u)||string.IsNullOrWhiteSpace(u.Host)||
           !string.IsNullOrEmpty(u.UserInfo)||u.Query!=""||u.Fragment!=""||s.Any(char.IsWhiteSpace)||s.Contains('\\')||
           (u.Scheme!="https"&&!(u.Scheme=="http"&&u.IsLoopback)))
            throw new IOException("请填写 HTTPS Base URL，不要附带密钥、查询串或用户名。仅本机可使用 HTTP。");
        string path=u.AbsolutePath.TrimEnd('/');
        if(path.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase))path=path[..^17];
        if(path.EndsWith("/models",StringComparison.OrdinalIgnoreCase))path=path[..^7];
        if(path.Length==0)path="/v1";
        var authority=new UriBuilder(u){Host=u.IdnHost,Path="/",Query="",Fragment=""}.Uri.GetLeftPart(UriPartial.Authority);
        return authority+path.TrimEnd('/');
    }
    public Provider Validate(bool model=true){
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>60||Name.Any(char.IsControl))throw new IOException("请填写 1 至 60 字的服务商名称。");
        if(model&&(string.IsNullOrWhiteSpace(Model)||Model.Length>250||Model.Any(char.IsControl)))throw new IOException("请填写模型 ID。");
        if(MaxTokens<0||MaxTokens>1000000)throw new IOException("输出上限须为 0 至 1000000 之间的整数。");
        return this with {BaseUrl=Normalize(BaseUrl)};
    }
}
sealed record Profiles(string Active,List<Provider> Items){
    static string PathName=>Local.Store("providers.json");
    public static Profiles Read(){
        if(!File.Exists(PathName)){
            string model=File.Exists(Local.Store("model.txt"))?File.ReadAllText(Local.Store("model.txt")).Trim():"deepseek-ai/DeepSeek-V4-Flash";
            return new("default",[new("default",Provider.SFName,Provider.SF,model,true,1800)]);
        }
        var saved=JsonSerializer.Deserialize<Profiles>(File.ReadAllText(PathName))??throw new IOException("模型设置不可读。");
        if(!saved.Items.Any(x=>x.Id==saved.Active))throw new IOException("当前服务商配置无效。");
        return saved;
    }
    public static Provider Current{get{var x=Read();return x.Items.Single(p=>p.Id==x.Active).Validate();}}
    public void Save(){
        string temp=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
        File.Move(temp,PathName,true);
    }
}
static partial class AssistantService{
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(150)};
    static async Task<JsonDocument> Request(Provider config,string? payload,CancellationToken ct,string? suppliedKey=null){
        var target=payload==null?config.ModelsUrl():config.ChatUrl();
        string key=suppliedKey??Key(config.Target());
        if(key==""&&!config.LocalOnly())throw new IOException("请为当前服务商配置 API Key。");
        using var req=new HttpRequestMessage(payload==null?HttpMethod.Get:HttpMethod.Post,target);
        if(!string.IsNullOrEmpty(key))req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        if(payload!=null)req.Content=new StringContent(payload,Encoding.UTF8,"application/json");
        using var rsp=await http.SendAsync(req,ct);
        if(!rsp.IsSuccessStatusCode){
            var status=(int)rsp.StatusCode;
            string hint=status switch{
                401 or 403=>"密钥无效或无权限。",
                402=>"请检查账户额度。",
                404 or 405=>payload==null?"服务不支持列出模型，可直接填写模型 ID。":"请检查 Base URL 和模型 ID。",
                400 or 422=>"请检查模型参数，尝试关闭扩展推理开关并将输出上限改为 0。",
                429=>"已限流，请稍后再试。",
                >=300 and <400=>"为保护凭据，未跟随重定向。请直接填写最终地址。",
                _=>"请检查兼容接口及网络状态。"};
            throw new IOException($"{config.Name} 返回 HTTP {status}。{hint}");
        }
        return JsonDocument.Parse(await rsp.Content.ReadAsStringAsync(ct));
    }
    public static async Task<string[]> Models(Provider p,string? suppliedKey,CancellationToken ct){
        using var response=await Request(p,null,ct,suppliedKey);
        if(!response.RootElement.TryGetProperty("data",out var data)||data.ValueKind!=JsonValueKind.Array)
            throw new IOException("没有兼容的模型列表，可以手动填写模型 ID。");
        return data.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.Object&&x.TryGetProperty("id",out var id)&&id.ValueKind==JsonValueKind.String)
            .Select(x=>x.GetProperty("id").GetString()!).Where(x=>x.Length is >0 and <=250).Distinct().Order().ToArray();
    }
}
static partial class Dialogs{
    public static void Settings(Window owner){
        var (w,p)=New(owner,"模型设置 · OpenAI 兼容接口",705,695);
        var profiles=Profiles.Read();
        var items=profiles.Items.ToList();
        var chosen=new ComboBox{DisplayMemberPath="Name",MinWidth=185,MaxWidth=315};
        Note(p,"服务商配置",true);
        var row=new WrapPanel();p.Children.Add(row);row.Children.Add(chosen);
        var newBtn=Btn(row,"新增配置",()=>chosen.SelectedIndex=-1);
        var localBtn=Btn(row,"本机模板",()=>{});
        var name=new TextBox{MaxLength=60};
        var url=new TextBox{MaxLength=700};
        var finalUrl=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(1,4,1,1),Foreground=Theme.B("Teal")};
        var pass=new PasswordBox{Padding=new Thickness(7),MaxLength=1000};
        var keyInfo=new TextBlock{Margin=new Thickness(2,5,0,0),FontSize=12,TextWrapping=TextWrapping.Wrap};
        var model=new ComboBox{IsEditable=true};
        var thinking=new CheckBox{Content=new TextBlock{Text="发送 enable_thinking = true（仅适用于支持此扩展的模型）"}};
        var cap=new TextBox{Text="0",Width=104};
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,7,0,6),Foreground=Theme.B("Teal")};
        void Field(string label,UIElement value){
            Note(p,label);p.Children.Add(value);
        }
        Field("服务商名称",name);
        Field("Base URL　含版本路径，例如 https://api.example.com/v1",url);
        p.Children.Add(finalUrl);
        Field("API Key　通过 Bearer 鉴权，本机服务可留空",pass);p.Children.Add(keyInfo);
        Note(p,"模型 ID　可手动输入或从接口读取");
        var modelRow=new DockPanel();p.Children.Add(modelRow);
        var query=new Button{Content="读取模型列表"};DockPanel.SetDock(query,Dock.Right);modelRow.Children.Add(query);modelRow.Children.Add(model);
        var limits=new WrapPanel{Margin=new Thickness(0,9,0,6)};
        limits.Children.Add(new TextBlock{Text="输出上限  max_tokens   "});limits.Children.Add(cap);limits.Children.Add(new TextBlock{Text="   填 0 时交给服务商决定"});p.Children.Add(limits);p.Children.Add(thinking);
        p.Children.Add(status);
        var actions=new WrapPanel();p.Children.Add(actions);
        var closeToken=new CancellationTokenSource();
        w.Closed+=(_,_)=>{closeToken.Cancel();pass.Clear();};
        Provider? editing=null;
        string newId="";
        bool loading=false;
        Provider Draft(bool checkModel=true){
            if(!int.TryParse(cap.Text,out int n))throw new IOException("请填写整数形式的输出上限。");
            return new Provider(editing?.Id??newId,name.Text.Trim(),url.Text.Trim(),model.Text.Trim(),thinking.IsChecked==true,n).Validate(checkModel);
        }
        void Sync(){
            if(loading)return;
            try{
                var normalized=Provider.Normalize(url.Text);
                finalUrl.Text="POST   "+normalized+"/chat/completions";
                bool same=editing!=null&&Provider.Normalize(editing.BaseUrl)==normalized;
                bool has=same&&AssistantService.Key(editing!.Target())!="";
                keyInfo.Text=has?"本配置已有凭据，留空沿用。输入新密钥可替换。":new Uri(normalized).IsLoopback?"本机回环地址允许无密钥调用。":"尚无对应凭据。更改地址后需重新输入密钥。";
            }catch(Exception ex){finalUrl.Text=ex.Message;keyInfo.Text="密钥按配置和地址隔离。";}
        }
        void Load(Provider? item){
            loading=true;
            editing=item;newId=Guid.NewGuid().ToString("N");
            name.Text=item?.Name??"";url.Text=item?.BaseUrl??"";pass.Clear();
            model.ItemsSource=null;model.Text=item?.Model??"";cap.Text=(item?.MaxTokens??0).ToString();thinking.IsChecked=item?.Reasoning??false;
            status.Text=item?.Id==profiles.Active?"当前正在使用这份配置。保存后立即生效。":"保存后将切换到此配置。";
            loading=false;Sync();
        }
        chosen.SelectionChanged+=(_,_)=>Load(chosen.SelectedItem as Provider);
        chosen.ItemsSource=items.ToArray();chosen.SelectedItem=items.Single(x=>x.Id==profiles.Active);
        url.TextChanged+=(_,_)=>{if(!loading){pass.Clear();model.ItemsSource=null;Sync();}};
        newBtn.Click+=(_,_)=>{Load(null);name.Focus();};
        localBtn.Click+=(_,_)=>{chosen.SelectedIndex=-1;Load(null);name.Text="本机模型";url.Text="http://127.0.0.1:11434/v1";};
        query.Click+=async(_,_)=>{
            try{
                var d=Draft(false);
                if(MessageBox.Show(w,$"向以下地址读取模型列表？\n{d.ModelsUrl()}\n只发送对应凭据，不发送文档内容。","确认地址",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(closeToken.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(18));
                p.IsEnabled=false;status.Text="正在读取模型…";
                string? input=pass.Password.Trim();if(input=="")input=null;
                var models=await AssistantService.Models(d,input,timeout.Token);
                if(!w.IsVisible)return;
                model.ItemsSource=models;model.Text=d.Model;
                status.Text=$"已读取 {models.Length} 个模型。请选择支持对话的模型。";
            }catch(OperationCanceledException){status.Text="服务响应超时，可手动填写模型 ID。";}
            catch(Exception ex){status.Text=ex.Message;}
            finally{p.IsEnabled=true;}
        };
        Btn(actions,"保存并使用",()=>{
            try{
                var d=Draft();
                if(items.Any(x=>x.Id!=d.Id&&x.Name.Equals(d.Name,StringComparison.OrdinalIgnoreCase)))throw new IOException("配置名称重复，请另取一个名称。");
                string key=pass.Password.Trim();
                if(key==""&&!d.Ready())throw new IOException("请填写该服务商对应的 API Key。");
                if(key!="")AssistantService.SetKey(d.Target(),key);
                var next=items.Select(x=>x.Id==d.Id?d:x).ToList();
                if(editing==null)next.Add(d);
                new Profiles(d.Id,next).Save();
                if(editing!=null&&editing.Target()!=d.Target())AssistantService.SetKey(editing.Target(),"");
                w.DialogResult=true;
            }catch(Exception ex){status.Text=ex.Message;}
        },true);
        Btn(actions,"清除已存密钥",()=>{
            try{
                if(editing!=null&&MessageBox.Show(w,"只移除配置“"+editing.Name+"”的密钥？","确认",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                    AssistantService.SetKey(editing.Target(),"");pass.Clear();Sync();status.Text="已清除该配置的凭据。";
                }
            }catch(Exception ex){status.Text=ex.Message;}
        });
        Btn(actions,"移除配置",()=>{
            try{
                if(editing==null)return;
                if(items.Count==1||editing.Id==profiles.Active){status.Text="请先保存并切换到其他配置，再移除此项。";return;}
                if(MessageBox.Show(w,"同时移除“"+editing.Name+"”配置及其凭据？","确认移除",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                AssistantService.SetKey(editing.Target(),"");
                items.Remove(editing);new Profiles(profiles.Active,items).Save();chosen.ItemsSource=items.ToArray();chosen.SelectedItem=items.Single(x=>x.Id==profiles.Active);
            }catch(Exception ex){status.Text=ex.Message;}
        });
        Btn(actions,"关闭",()=>w.Close());
        Note(p,"兼容 POST /chat/completions。仅本机回环地址允许 HTTP。密钥保存在 Windows 凭据管理器。切换配置前请先保存当前改动。");
        w.ShowDialog();
    }
}
