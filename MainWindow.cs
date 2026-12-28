using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace EmbyPlayer;
public sealed partial class MainWindow : Window {
    readonly Settings settings=Settings.Load();
    readonly Grid root=new();
    readonly Grid frame=new();
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,FontSize=12,Opacity=.8};
    readonly Button cancelDownload=new(){Content="取消下载",Visibility=Visibility.Collapsed};
    CancellationTokenSource? downloadCancellation;
    readonly TextBlock heading=new(){FontSize=26,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
    readonly TextBox query=new(){PlaceholderText="搜索电影、剧集",MinWidth=190};
    readonly ComboBox sort=new(){Width=130};
    readonly ComboBox order=new(){Width=110};
    readonly Grid page=new();
    readonly GridView gallery=new(){IsItemClickEnabled=true,SelectionMode=ListViewSelectionMode.None};
    readonly Button prev=new(){Content="上一页"},next=new(){Content="下一页"};
    readonly TextBlock pageInfo=new(){VerticalAlignment=VerticalAlignment.Center};
    readonly Stack<Nav> history=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly SemaphoreSlim posters=new(3),heroPosters=new(1);
    CancellationTokenSource? posterCts,viewLoadCts,startupRestoreCts;
    Task homeLoadTask=Task.CompletedTask;
    EmbyApi? api;
    MediaItem[] currentItems=Array.Empty<MediaItem>();
    Nav current=new("home","","",0,"SortName",false);
    int total;
    bool initialized,busy,ticking,closing,loading;
    Grid playerPage=null!;
    Border videoHost=null!;
    TextBlock playingTitle=null!;
    TextBlock clock=null!;
    TextBlock statistics=null!;
    Slider progress=null!;
    Button pauseButton=null!;
    ComboBox audioTracks=null!,subTracks=null!,secondaryTracks=null!;
    ComboBox chapterBox=null!;
    ComboBox qualityBox=null!;
    ComboBox versionBox=null!;
    ComboBox playerMode=null!;
    Slider volume=null!;
    TextBlock playerNotice=null!;
    readonly List<string> loadedSubs=new();
    bool updatingControls,started,autoNextPending,fullscreen;
    double position,duration,resumeAt;
    DateTime opened,reported;
    Playback? playback;
    MediaItem? playingItem;
    StreamChoice? playingVersion;
    StreamChoice[] versions=Array.Empty<StreamChoice>();
    MediaItem[] playQueue=Array.Empty<MediaItem>();
    IPlayer? player;
    Process? pot;
    int playingMode;
    readonly string[] sortKeys={"SortName","DateCreated","ProductionYear","CommunityRating","DatePlayed"};
    record Nav(string Section,string Parent,string Search,int Start,string Sort,bool Desc);
    public MainWindow() {
        Title="Emby Player "+AppVersion.Display;
        StartupLog.Configure(settings);
        StartupLog.Write("MainWindow constructor");
        // Use the default solid system background until the first page is loaded.
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.Children.Add(frame);var footer=new Grid{Margin=new Thickness(20,8,20,10)};footer.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new(){Width=GridLength.Auto});Put(footer,status);Put(footer,cancelDownload,0,1);Grid.SetRow(footer,1);root.Children.Add(footer);cancelDownload.Click+=(_,_)=>downloadCancellation?.Cancel();
        ApplyTheme();
        try{AppWindow.Resize(new Windows.Graphics.SizeInt32(1280,820));}catch(Exception ex){StartupLog.Error("Window resize",ex);}
        AppWindow.Closing+=async (_,e)=>{if(closing)return;e.Cancel=true;closing=true;timer.Stop();startupRestoreCts?.Cancel();CancelViewLoad();posterCts?.Cancel();downloadCancellation?.Cancel();while(busy)await Task.Delay(100);await StopPlayback();api?.Dispose();Close();};
        root.SizeChanged+=(_,_)=>ResizeVideo();
        root.Loaded+=async (_,_)=>{
            if(initialized)return;initialized=true;
            StartupLog.Write("Root loaded");
            if(StartupLog.SmokeMode){
                var probe=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
                probe.Tick+=async (_,_)=>{
                    probe.Stop();if(root.ActualWidth<=0||root.ActualHeight<=0||page.Children.Count==0){Environment.Exit(1);return;}
                    try{
                        StartupLog.Write("Smoke phase: home before playback");
                        await VerifyHomeNavigation();
                        StartupLog.Write("Smoke phase: playback");
                        var sample=Environment.GetEnvironmentVariable("EMBY_PLAYER_SMOKE_VIDEO");
                        if(!string.IsNullOrEmpty(sample)){
                            busy=true;settings.Hardware=false;settings.Passthrough=false;settings.Exclusive=false;
                            await StartEngine(sample,0,0,"Playback smoke test",false,Quality.All[0]);
                            bool ok=false;
                            for(int i=0;i<30;i++){
                                if(player==null||player.Exited)break;
                                if(PlayerOptions.Number(await player.Get("time-pos"))>.15&&PlayerOptions.Number(await player.Get("video-params/w"))>0){ok=true;break;}
                                await Task.Delay(500);
                            }
                            if(!ok)throw new InvalidOperationException("No decoded video frames");
                            if(AppWindow.Presenter is not OverlappedPresenter normal||normal.State!=OverlappedPresenterState.Restored)throw new InvalidOperationException("Smoke playback must start in an ordinary restored window");
                            // A decoded frame alone is not enough: the native child must
                            // be visible and fill its host before any top-level resize.
                            await VerifyEmbeddedSurface();
                            var originalSize=AppWindow.Size;
                            try{
                                AppWindow.Resize(new Windows.Graphics.SizeInt32(originalSize.Width-120,originalSize.Height-80));
                                await WaitForVideoLayout();await VerifyEmbeddedSurface();
                            }finally{AppWindow.Resize(originalSize);}
                            await WaitForVideoLayout();await VerifyEmbeddedSurface();
                            await player!.Command("set","pause","yes");
                            await player.Command("seek","1","absolute+exact");
                            await StopPlayback();ShowLogin();busy=false;
                            StartupLog.Playback("Smoke playback decoded video and accepted pause/seek");
                        }
                        StartupLog.Write("Smoke phase: home after playback");
                        await VerifyHomeNavigation();
                        StartupLog.Write("Startup smoke ready");StartupLog.MarkReady();
                    }catch(Exception ex){StartupLog.Error("Playback smoke failed",ex);Environment.Exit(1);}
                };
                probe.Start();return;
            }
            try{
                if(settings.LastAccount>=0&&settings.LastAccount<settings.Accounts.Count){
                    await RestoreAtStartup(settings.LastAccount);
                }
                // Do not acquire the global action gate for a startup update check while browsing.
                if(settings.CheckUpdates&&!closing)StartupLog.Write("Automatic update check deferred until home load completes");
                if(settings.CheckUpdates&&!closing)_=CheckUpdateWhenIdle();
            }catch(Exception ex){StartupLog.Error("Loaded handler",ex);status.Text="启动部分功能失败，请从左侧设置重试。";}
        };
        timer.Tick+=async (_,_)=>await Tick();
        StartupLog.Write("Building navigation");
        BuildLibrary();root.ActualThemeChanged+=(_,_)=>RefreshShellColors();RefreshShellColors();
        StartupLog.Write("Building login page");
        ShowLogin();
        Content=root;
        timer.Start();
        StartupLog.Write("MainWindow content assigned");
    }
    async Task Safe(Func<Task> action) {
        if(closing)return;
        if(busy){status.Text="正在处理另一项操作，请稍后重试。";return;}
        busy=true;try{await action();}catch(Exception ex){StartupLog.Error("UI action",ex);status.Text="操作未完成："+ex.Message;}finally{busy=false;}
    }
    async Task CheckUpdateWhenIdle(){
        try{await homeLoadTask;await Task.Delay(500);if(!closing&&!busy&&player==null&&pot==null)await CheckUpdate(false);}
        catch(Exception ex){StartupLog.Error("Deferred update check",ex);}
    }
    async Task RestoreAtStartup(int index){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        startupRestoreCts=cts;
        var client=new EmbyApi(settings.Accounts[index].Server,settings.DeviceId);
        var originalPage=page.Children.Count==1?page.Children[0]:null;
        try{
            status.Text="正在恢复服务器连接，可打开设置或手动登录";
            await client.Restore(settings.Accounts[index],cts.Token);
            if(closing||cts.IsCancellationRequested||busy||page.Children.Count!=1||!ReferenceEquals(originalPage,page.Children[0]))return;
            startupRestoreCts=null;
            await UseAccount(client,index);
        }catch(Exception ex){
            if(!closing&&!cts.IsCancellationRequested&&page.Children.Count==1&&ReferenceEquals(originalPage,page.Children[0])){
                StartupLog.Error("Restore account",ex);status.Text="恢复连接失败，请手动登录或检查服务器。";
            }else if(!closing&&page.Children.Count==1&&ReferenceEquals(originalPage,page.Children[0])&&!busy){status.Text="恢复连接已取消或超时，可手动登录。";}
        }finally{if(ReferenceEquals(startupRestoreCts,cts))startupRestoreCts=null;if(!ReferenceEquals(api,client))client.Dispose();}
    }
    static TextBlock Text(string text,double size=14)=>new(){Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap};
    Button Btn(string text,Func<Task> action){var b=new Button{Content=text};b.Click+=async (_,_)=>{try{await action();}catch(Exception ex){StartupLog.Error("Button action",ex);status.Text="操作未完成，请检查日志。";}};return b;}
    Button Btn(string text,Action action)=>Btn(text,()=>{action();return Task.CompletedTask;});
    Button ActionButton(string text,Func<Task> action)=>Btn(text,()=>Safe(action));
    static StackPanel Row(params UIElement[] elements){var p=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};foreach(var e in elements)p.Children.Add(e);return p;}
    static StackPanel Col(params UIElement[] elements){var p=new StackPanel{Spacing=10};foreach(var e in elements)p.Children.Add(e);return p;}
    static ComboBox Select(params string[] items){var c=new ComboBox{ItemsSource=items,SelectedIndex=0};return c;}
    static ScrollViewer Scroll(UIElement element)=>new(){Content=element,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    static void Put(Grid g,FrameworkElement e,int row=0,int column=0){Grid.SetRow(e,row);Grid.SetColumn(e,column);g.Children.Add(e);}
    void Save(){try{settings.Save();}catch{status.Text="无法保存本地设置";}}
    void ApplyTheme(){root.RequestedTheme=settings.Theme switch{1=>ElementTheme.Light,2=>ElementTheme.Dark,_=>ElementTheme.Default};RefreshShellColors();}
    void BuildLibrary() {
        frame.ColumnDefinitions.Add(new(){Width=new GridLength(208)});
        frame.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var nav=Col();
        nav.Spacing=4;
        var brand=Row(new TextBlock{Text="Emby Player",FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        brand.Margin=new Thickness(8,8,0,8);nav.Children.Add(brand);
        query.PlaceholderText="搜索";query.CornerRadius=new CornerRadius(12);query.MinWidth=0;query.Margin=new Thickness(4,0,4,8);query.HorizontalAlignment=HorizontalAlignment.Stretch;
        nav.Children.Add(query);
        foreach(var (title,section,glyph) in new[]{("首页","home","\uE80F"),("媒体库","views","\uE8B7"),("继续观看","resume","\uE768"),("最近添加","latest","\uE823"),("电影","movies","\uE8B2"),("剧集","series","\uE7F4"),("收藏","favorites","\uE734")}){
            nav.Children.Add(NavButton(title,glyph,()=>Navigate(new(section,"","",0,section=="latest"?"DateCreated":"SortName",section=="latest")),section));
        }
        nav.Children.Add(new TextBlock{Text="本地播放",Opacity=.55,FontSize=12,Margin=new Thickness(10,20,0,5)});
        nav.Children.Add(NavButton("打开文件","\uE8E5",OpenLocal));
        nav.Children.Add(NavButton("蓝光原盘","\uE958",OpenDisc));
        var footerNav=Col(NavButton("设置 / 服务器","\uE713",async()=>{if(player!=null||pot!=null)await StopPlayback();RenderSettings();},"settings"),NavButton("检查更新","\uE895",()=>CheckUpdate(true)));
        footerNav.Spacing=4;
        var sidebar=new Grid{RowSpacing=10,Padding=new Thickness(10,6,10,12)};
        sidebar.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});sidebar.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(sidebar,Scroll(nav));Put(sidebar,footerNav,1);
        sidebarSurface=new Border{Child=sidebar,BorderThickness=new Thickness(0,0,1,0)};Put(frame,sidebarSurface);
        page.Margin=new Thickness(22,18,22,8);Put(frame,page,0,1);
        sort.ItemsSource=new[]{"名称","添加时间","发行年份","评分","观看时间"};sort.SelectedIndex=0;
        order.ItemsSource=new[]{"升序","降序"};order.SelectedIndex=0;
        sort.SelectionChanged+=async (_,_)=>{if(!loading&&api!=null&&sort.SelectedIndex>=0)await Safe(()=>Navigate(current with{Start=0,Sort=sortKeys[sort.SelectedIndex]},false));};
        order.SelectionChanged+=async (_,_)=>{if(!loading&&api!=null)await Safe(()=>Navigate(current with{Start=0,Desc=order.SelectedIndex==1},false));};
        InitializeGallery();
        gallery.ItemClick+=async (_,e)=>{if(e.ClickedItem is MediaItem item)await Safe(()=>OpenItem(item));};
        prev.Click+=async (_,_)=>await Safe(()=>Navigate(current with{Start=Math.Max(0,current.Start-BrowsePageSize)},false));
        next.Click+=async (_,_)=>await Safe(()=>Navigate(current with{Start=current.Start+BrowsePageSize},false));
        query.KeyDown+=async (_,e)=>{if(e.Key==Windows.System.VirtualKey.Enter)await Safe(Search);};
    }
    Task Search()=>Navigate(new("search",current.Section=="folder"?current.Parent:"",query.Text.Trim(),0,"SortName",false));
    void CancelViewLoad(){
        var old=viewLoadCts;viewLoadCts=null;
        if(old!=null)_=CancelAndDispose(old);
    }
    static async Task CancelAndDispose(CancellationTokenSource source){
        try{await source.CancelAsync().ConfigureAwait(false);}
        catch(Exception ex){StartupLog.Error("Cancel page request",ex);}
        finally{source.Dispose();}
    }
    bool ActiveView(EmbyApi client,CancellationToken ct)=>!closing&&!ct.IsCancellationRequested&&ReferenceEquals(api,client);
    CancellationToken BeginViewLoad(){CancelViewLoad();viewLoadCts=new();return viewLoadCts.Token;}
    void SwitchPage(FrameworkElement element) {
        if(player is EmbeddedPlayer n)n.Visible(element==playerPage);
        if(page.Children.Count==1&&ReferenceEquals(page.Children[0],element))return;
        StartupLog.Write("Switch page begin: "+element.GetType().Name);
        startupRestoreCts?.Cancel();CancelViewLoad();posterCts?.Cancel();
        page.Children.Clear();Put(page,element);
        StartupLog.Write("Switch page end: "+element.GetType().Name);
    }
    Grid? libraryView;
    FrameworkElement? beforePlayback;
    void ShowLibrary() {
        if(libraryView!=null){SwitchPage(libraryView);return;}
        var g=new Grid{RowSpacing=12};
        g.RowDefinitions.Add(new(){Height=GridLength.Auto});g.RowDefinitions.Add(new(){Height=GridLength.Auto});
        g.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});g.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var tools=Row(Btn("‹ 返回",()=>Safe(GoBack)),sort,order);
        Put(g,heading);Put(g,tools,1);
        Put(g,gallery,2);Put(g,Row(prev,pageInfo,next),3);
        libraryView=g;
        SwitchPage(g);
    }
    void RebuildLibrary(){ClearBrowseCache();if(beforePlayback!=null){var view=beforePlayback;beforePlayback=null;SwitchPage(view);}else if(current.Section=="home"&&api==null)ShowLogin();else ShowLibrary();}
    async Task GoBack(){if(history.Count>0)await Navigate(history.Pop(),false);else await Navigate(new("home","","",0,"SortName",false),false);}
    async Task Navigate(Nav nav,bool push=true) {
        if(api==null){ShowLogin();return;}
        if(player!=null||pot!=null){await StopPlayback();ClearBrowseCache();}
        CancelViewLoad();posterCts?.Cancel();beforePlayback=null;
        if(nav.Section=="home"){await ShowHome(nav,push);return;}
        var client=api;
        if(push&&nav!=current)history.Push(current);
        current=nav;MarkNav(nav.Section);
        PrepareBrowse(nav);var ct=BeginViewLoad();
        _=LoadBrowse(client,nav,ct);
    }
    async Task LoadBrowse(EmbyApi client,Nav nav,CancellationToken ct){
        try{
        var result=await BrowseCached(client,nav,ct,nav.Section=="views"?60:BrowsePageSize);
        if(!ActiveView(client,ct))return;
        currentItems=result.Items;total=result.Total;
        loading=true;try{sort.SelectedIndex=Math.Max(0,Array.IndexOf(sortKeys,nav.Sort));order.SelectedIndex=nav.Desc?1:0;query.Text=nav.Search;}finally{loading=false;}
        if(nav.Section!="folder")heading.Text=SectionTitle(nav);
        prev.IsEnabled=nav.Section!="views"&&nav.Start>0;next.IsEnabled=nav.Section!="views"&&nav.Start+currentItems.Length<total&&currentItems.Length>0;
        pageInfo.Text=total==0?"没有内容":$"{nav.Start+1}–{nav.Start+currentItems.Length} / {total}";
        ShowLibrary();
        posterCts?.Cancel();posterCts?.Dispose();posterCts=new();var artToken=posterCts.Token;
        gallery.IsItemClickEnabled=true;
        // One collection assignment; no eager creation or download of every poster.
        gallery.ItemsSource=currentItems;
        if(currentItems.Length>0)gallery.ScrollIntoView(currentItems[0]);
        status.Text="已连接 · "+currentItems.Length+" 项";
        }catch(Exception ex){if(!ActiveView(client,ct))return;StartupLog.Error("Browse "+nav.Section,ex);ShowLoadError(nav,"无法加载媒体库："+ExplainLoadError(ex));}
    }
    async Task LoadPoster(EmbyApi client,MediaItem item,Image image,CancellationToken ct,bool backdrop=false,int width=0) {
        width=width==0?(backdrop?1120:320):width;
        var gate=width>600?heroPosters:posters;
        try{
            if(ct.IsCancellationRequested||!ReferenceEquals(api,client))return;
            if(UseCachedArtwork(client,item.Id,backdrop,width,image))return;
            await gate.WaitAsync(ct);
            try{
                if(ct.IsCancellationRequested||!ReferenceEquals(api,client))return;
                if(UseCachedArtwork(client,item.Id,backdrop,width,image))return;
                var bytes=await client.Poster(item.Id,backdrop,ct,width);
                if(backdrop&&bytes.Length==0&&!ct.IsCancellationRequested){
                    var parentId=item.Data.S("ParentBackdropItemId");
                    if(parentId!=""&&parentId!=item.Id)bytes=await client.Poster(parentId,true,ct,width);
                    if(bytes.Length==0&&!ct.IsCancellationRequested)bytes=await client.Poster(item.Id,false,ct,Math.Min(width,320));
                }
                if(ct.IsCancellationRequested||bytes.Length==0)return;
                using var stream=new InMemoryRandomAccessStream();using var writer=new DataWriter(stream);
                writer.WriteBytes(bytes);await writer.StoreAsync();writer.DetachStream();stream.Seek(0);
                if(ct.IsCancellationRequested)return;
                var bitmap=new BitmapImage{DecodePixelWidth=width};await bitmap.SetSourceAsync(stream);
                if(!ct.IsCancellationRequested&&ReferenceEquals(api,client)){
                    image.Source=bitmap;RememberArtwork(client,item.Id,backdrop,width,bitmap);
                }
            }finally{gate.Release();}
        }catch(OperationCanceledException){}catch(Exception ex){StartupLog.Error("Poster load",ex);}
    }
    void ShowLogin(){
        var server=new TextBox{Header="服务器地址",PlaceholderText="https://emby.example.com",Text=api?.Server??""};
        var username=new TextBox{Header="用户名"};
        var password=new PasswordBox{Header="密码"};
        var login=ActionButton("连接 Emby",async()=>{
            startupRestoreCts?.Cancel();
            var client=new EmbyApi(server.Text,settings.DeviceId);
            try{
                var account=await client.Login(username.Text,password.Password);
                password.Password="";
                int index=settings.Accounts.FindIndex(a=>a.Server==account.Server&&a.UserId==account.UserId);
                if(index<0){index=settings.Accounts.Count;settings.Accounts.Add(account);}else settings.Accounts[index]=account;
                await UseAccount(client,index);
            }catch{if(api!=client)client.Dispose();throw;}
        });
        var panel=Col(Text("欢迎使用 Emby Player",30),Text("连接你的 Emby 服务器，开始浏览媒体库。"),server,username,password,login,Btn("更多设置 / 已保存账户",ShowSettings));
        panel.MaxWidth=520;panel.HorizontalAlignment=HorizontalAlignment.Stretch;panel.Margin=new Thickness(40,32,40,32);
        SwitchPage(Scroll(panel));
        status.Text="请输入服务器地址及登录信息";
    }
    void ShowSettings() {
        if(player!=null||pot!=null){_=Safe(async()=>{await StopPlayback();RenderSettings();});return;}RenderSettings();
    }
    void RenderSettings() {
        StartupLog.Write("Settings build begin");
        MarkNav("settings");
        var server=new TextBox{Header="服务器地址",PlaceholderText="https://emby.example.com",Text=api?.Server??""};
        var username=new TextBox{Header="账号"};var password=new PasswordBox{Header="密码"};
        var accountList=new ComboBox{Header="已保存的服务器",ItemsSource=settings.Accounts.Select(a=>a.User+" · "+a.Server).ToArray(),SelectedIndex=Math.Clamp(settings.LastAccount,-1,settings.Accounts.Count-1)};
        var logMode=Select("系统应用数据目录","程序安装目录 / logs","自定义目录");logMode.Header="日志保存位置";logMode.SelectedIndex=Math.Clamp(settings.LogMode,0,2);
        var logDir=new TextBox{Header="自定义日志目录",Text=settings.LogDirectory??""};
        var logLocation=Text(StartupLog.PathName,12);
        var updates=new CheckBox{Content="启动时检查更新",IsChecked=settings.CheckUpdates};updates.Checked+=(_,_)=>{settings.CheckUpdates=true;Save();};updates.Unchecked+=(_,_)=>{settings.CheckUpdates=false;Save();};
        var theme=Select("跟随系统","浅色","深色");theme.SelectedIndex=Math.Clamp(settings.Theme,0,2);theme.Header="主题";
        theme.SelectionChanged+=(_,_)=>{settings.Theme=theme.SelectedIndex;ApplyTheme();Save();};
        var mode=Select("内置 libmpv","独立 mpv","PotPlayer");mode.Header="默认播放器";mode.SelectedIndex=Math.Clamp(settings.Mode,0,2);
        mode.SelectionChanged+=(_,_)=>{settings.Mode=mode.SelectedIndex;Save();};
        var mpvPath=new TextBox{Header="mpv.exe 路径（留空使用随附版本）",Text=settings.MpvPath};
        var potPath=new TextBox{Header="PotPlayer 程序路径",Text=settings.PotPath};
        var font=new TextBox{Header="字幕字体",Text=settings.Font};var fontSize=new NumberBox{Header="字幕字号",Value=settings.FontSize,Minimum=10,Maximum=100};
        var color=new TextBox{Header="字幕颜色 #AARRGGBB",Text=settings.SubColor};var border=new NumberBox{Header="描边",Value=settings.Border,Minimum=0,Maximum=10};
        var subPos=new NumberBox{Header="字幕垂直位置（%）",Value=settings.SubPosition,Minimum=0,Maximum=100};
        var slang=new TextBox{Header="首选字幕语言（逗号分隔）",Text=settings.SubLanguages};var alang=new TextBox{Header="首选音轨语言",Text=settings.AudioLanguages};
        var ass=new CheckBox{Content="强制覆盖 ASS 样式",IsChecked=settings.OverrideAss};
        var hardware=new CheckBox{Content="优先硬件解码",IsChecked=settings.Hardware};
        var spdif=new CheckBox{Content="HDMI 无损音频直通",IsChecked=settings.Passthrough};
        var exclusive=new CheckBox{Content="WASAPI 独占输出",IsChecked=settings.Exclusive};
        var sdr=new CheckBox{Content="HDR 转 SDR",IsChecked=settings.Sdr};
        var autoNext=new CheckBox{Content="自动播放当前列表下一集",IsChecked=settings.AutoNext};
        var cache=new NumberBox{Header="预读缓存 MiB",Value=settings.CacheMiB,Minimum=64,Maximum=4096};
        var q=new ComboBox{Header="默认画质",ItemsSource=Quality.Options(settings),SelectedIndex=Math.Clamp(settings.Quality,0,Quality.All.Length)};
        var customMbps=new NumberBox{Header="自定义码率上限 Mbps",Minimum=1,Maximum=500,Value=settings.CustomMbps};
        var customWidth=new NumberBox{Header="自定义最大宽度（像素）",Minimum=320,Maximum=7680,Value=settings.CustomWidth};
        var autoReduce=new CheckBox{Content="连续缓冲时自动尝试降低码率（实验）",IsChecked=settings.AutoReduceQuality};
        var cacheDisk=new CheckBox{Content="允许 mpv 使用磁盘缓存",IsChecked=settings.CacheOnDisk};
        var encoding=new TextBox{Header="字幕编码（auto、UTF-8、GB18030 等）",Text=settings.SubEncoding};
        StartupLog.Write("Settings controls ready");
        var grouped=GroupSettings(Text("设置",32),Text("服务器与账户",20),accountList,
            Row(ActionButton("连接已保存账户",async()=>{await ConnectStored(accountList.SelectedIndex);}),ActionButton("移除此账户",async()=>{
                int i=accountList.SelectedIndex;if(i<0)return;if(i==settings.LastAccount){await StopPlayback();api?.Dispose();api=null;ResetViewCache();settings.LastAccount=-1;}else if(i<settings.LastAccount)settings.LastAccount--;settings.Accounts.RemoveAt(i);Save();RenderSettings();})),
            server,username,password,ActionButton("登录 / 添加服务器",async()=>{var a=new EmbyApi(server.Text,settings.DeviceId);try{var account=await a.Login(username.Text,password.Password);password.Password="";int i=settings.Accounts.FindIndex(x=>x.Server==account.Server&&x.UserId==account.UserId);if(i<0){i=settings.Accounts.Count;settings.Accounts.Add(account);}else settings.Accounts[i]=account;await UseAccount(a,i);}catch{if(api!=a)a.Dispose();throw;}}),
            Text("日志与诊断",20),logMode,logDir,Row(ActionButton("选择目录",async()=>{var dir=await PickFolder();if(dir!=null){logDir.Text=dir;logMode.SelectedIndex=2;}}),Btn("保存日志位置",()=>{settings.LogMode=logMode.SelectedIndex;settings.LogDirectory=logDir.Text.Trim();Save();StartupLog.Configure(settings);logLocation.Text=StartupLog.PathName;StartupLog.Write("Log destination changed");status.Text="实际日志位置："+StartupLog.PathName;}),Btn("打开日志目录",()=>{try{var dir=Path.GetDirectoryName(StartupLog.PathName)!;Directory.CreateDirectory(dir);Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});}catch(Exception ex){StartupLog.Error("Open logs",ex);}})),logLocation,
            Text("外观与播放",20),updates,theme,mode,mpvPath,ActionButton("浏览 mpv.exe",async()=>{var p=await PickFile(".exe");if(p!=null)mpvPath.Text=p;}),
            potPath,ActionButton("浏览 PotPlayer",async()=>{var p=await PickFile(".exe");if(p!=null)potPath.Text=p;}),
            q,customMbps,customWidth,autoReduce,cache,cacheDisk,hardware,spdif,exclusive,sdr,autoNext,Text("字幕",20),font,fontSize,color,border,subPos,slang,alang,encoding,ass,
            Btn("保存播放设置",()=>{
                if(!System.Text.RegularExpressions.Regex.IsMatch(color.Text,@"^#[0-9a-fA-F]{8}$")){status.Text="字幕颜色必须是 #AARRGGBB";return;}
                settings.Mode=mode.SelectedIndex;settings.MpvPath=mpvPath.Text.Trim();settings.PotPath=potPath.Text.Trim();settings.Quality=q.SelectedIndex;settings.CustomMbps=(int)Bound(customMbps.Value,50,1,500);settings.CustomWidth=(int)Bound(customWidth.Value,3840,320,7680);settings.AutoReduceQuality=autoReduce.IsChecked==true;settings.CacheOnDisk=cacheDisk.IsChecked==true;settings.SubEncoding=encoding.Text.Trim()==""?"auto":encoding.Text.Trim();
                settings.Font=font.Text.Trim()==""?"Microsoft YaHei":font.Text.Trim();settings.FontSize=Bound(fontSize.Value,40,10,100);settings.SubColor=color.Text;settings.Border=Bound(border.Value,2,0,10);settings.SubPosition=Bound(subPos.Value,95,0,100);
                settings.SubLanguages=slang.Text;settings.AudioLanguages=alang.Text;settings.OverrideAss=ass.IsChecked==true;settings.Hardware=hardware.IsChecked==true;settings.Passthrough=spdif.IsChecked==true;settings.Exclusive=exclusive.IsChecked==true;settings.Sdr=sdr.IsChecked==true;settings.AutoNext=autoNext.IsChecked==true;settings.CacheMiB=(int)Bound(cache.Value,256,64,4096);Save();status.Text="设置已保存，下次播放生效。";
            }),
            Text("PotPlayer 必须自行安装；其远程播放使用带令牌的媒体链接，无法可靠读取进度。仅在可信服务器和本机上使用。",12),Text("关于",20),Text("Emby Player "+AppVersion.Display+" · Windows x64"),ActionButton("检查更新",()=>CheckUpdate(true)));
        StartupLog.Write("Settings groups ready");grouped.MaxWidth=760;grouped.HorizontalAlignment=HorizontalAlignment.Stretch;grouped.Margin=new Thickness(24,12,24,32);SwitchPage(Scroll(grouped));StartupLog.Write("Settings attached");
    }
    static double Bound(double v,double fallback,double min,double max)=>Math.Clamp(double.IsFinite(v)?v:fallback,min,max);
    async Task ConnectStored(int i) {
        if(i<0||i>=settings.Accounts.Count)throw new InvalidOperationException("请选择保存的账户");
        startupRestoreCts?.Cancel();
        var a=new EmbyApi(settings.Accounts[i].Server,settings.DeviceId);
        try{await a.Restore(settings.Accounts[i]);await UseAccount(a,i);}catch{if(api!=a)a.Dispose();throw;}
    }
    async Task UseAccount(EmbyApi client,int index){
        await StopPlayback();CancelViewLoad();posterCts?.Cancel();ResetViewCache();api?.Dispose();api=client;settings.LastAccount=index;Save();history.Clear();
        await Navigate(new("home","","",0,"SortName",false),false);
    }
    async Task<string?> PickFile(params string[] types) {
        var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));foreach(var t in types)picker.FileTypeFilter.Add(t);
        return (await picker.PickSingleFileAsync())?.Path;
    }
    async Task<string?> PickFolder(){var p=new FolderPicker();p.FileTypeFilter.Add("*");WinRT.Interop.InitializeWithWindow.Initialize(p,WinRT.Interop.WindowNative.GetWindowHandle(this));return (await p.PickSingleFolderAsync())?.Path;}
    async Task OpenItem(MediaItem selected) {
        if(api==null)return;
        if(!selected.Playable){await Navigate(new("folder",selected.Id,"",0,selected.Type=="Season"?"IndexNumber":"SortName",false));heading.Text=selected.Name;return;}
        var client=api;
        SwitchPage(Scroll(Col(ActionButton("‹ 返回",()=>Navigate(current,false)),Text(selected.Label,28),HeroPlaceholder())));status.Text="";
        var ct=BeginViewLoad();
        _=LoadDetail(client,selected,ct);
    }
    async Task LoadDetail(EmbyApi client,MediaItem selected,CancellationToken ct){
        try{
        var item=await client.Detail(selected.Id,ct);
        var choices=await client.Sources(item,ct);
        if(!ActiveView(client,ct))return;
        var version=new ComboBox{Header="媒体版本",ItemsSource=choices,SelectedIndex=choices.Length>0?0:-1,HorizontalAlignment=HorizontalAlignment.Stretch};
        var q=new ComboBox{Header="画质 / 码率",ItemsSource=Quality.Options(settings),SelectedIndex=Math.Clamp(settings.Quality,0,Quality.All.Length)};
        var mode=Select("内置播放器","独立 mpv","PotPlayer");mode.Header="播放方式";mode.SelectedIndex=Math.Clamp(settings.Mode,0,2);
        var info=Text("",13);void UpdateInfo(){if(version.SelectedItem is StreamChoice s)info.Text=MediaDescription(s.Data);}
        version.SelectionChanged+=(_,_)=>UpdateInfo();UpdateInfo();
        var play=ActionButton(item.Resume>0?"▶ 继续播放":"▶ 播放",async()=>{if(version.SelectedItem is StreamChoice v&&q.SelectedItem is Quality quality){playQueue=currentItems.Where(x=>x.Playable).ToArray();await StartRemote(item,v,choices,quality,mode.SelectedIndex,item.Resume/(double)TimeSpan.TicksPerSecond);}});
        play.CornerRadius=new CornerRadius(24);play.Padding=new Thickness(24,12,24,12);play.Background=Brush(245,245,245);play.Foreground=Brush(18,18,18);play.IsEnabled=choices.Length>0;
        var restart=ActionButton("从头播放",async()=>{if(version.SelectedItem is StreamChoice v&&q.SelectedItem is Quality quality){playQueue=currentItems.Where(x=>x.Playable).ToArray();await StartRemote(item,v,choices,quality,mode.SelectedIndex,0);}});restart.IsEnabled=choices.Length>0;
        var fav=ActionButton(item.Favorite?"取消收藏":"收藏",async()=>{await api.Favorite(item);ClearBrowseCache();status.Text="收藏已更新";});
        var played=ActionButton(item.Data.P("UserData").B("Played")?"标记未观看":"标记已观看",async()=>{await api.Played(item);ClearBrowseCache();status.Text="观看状态已更新";});
        var download=ActionButton("下载原始文件",async()=>{if(version.SelectedItem is StreamChoice v)await Download(item,v);});download.IsEnabled=choices.Length>0;
        var hero=MakeHero(item,Row(play,restart,fav));
        var more=Col(Text("播放选项",22),Row(version,q,mode),Text("媒体信息",20),info,Row(played,download));
        more.Margin=new Thickness(12,12,12,32);
        var view=Col(ActionButton("‹ 返回",()=>Navigate(current,false)),hero,more);
        SwitchPage(Scroll(view));status.Text=item.Label;
        }catch(Exception ex){if(ActiveView(client,ct)){StartupLog.Error("Media detail",ex);ShowLoadError(current,ExplainLoadError(ex));}}
    }
    static string MediaDescription(JsonElement s) {
        var streams=s.A("MediaStreams");
        var lines=streams.Where(x=>x.S("Type") is "Video" or "Audio" or "Subtitle").Select(x=>string.Join(" · ",new[]{x.S("Type"),x.S("DisplayTitle"),x.S("Codec"),x.S("Profile"),x.S("VideoRange"),x.S("VideoRangeType"),x.S("Language"),x.N("Width")>0?x.N("Width")+"×"+x.N("Height"):""}.Where(v=>v!="")));
        return string.Join("\n",new[]{s.S("Container")+" · "+(s.N("Bitrate")/1000000.0).ToString("0.#")+" Mbps · "+(s.N("Size")/1073741824.0).ToString("0.#")+" GiB"}.Concat(lines));
    }
    async Task Download(MediaItem item,StreamChoice source) {
        if(api==null)return;
        var p=new FileSavePicker();WinRT.Interop.InitializeWithWindow.Initialize(p,WinRT.Interop.WindowNative.GetWindowHandle(this));
        string ext=source.Data.S("Container").Split(',')[0];if(!System.Text.RegularExpressions.Regex.IsMatch(ext,"^[a-zA-Z0-9]{1,8}$"))ext="mkv";
        p.FileTypeChoices.Add("原始媒体文件",new List<string>{"."+ext});p.SuggestedFileName=string.Concat(item.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));var file=await p.PickSaveFileAsync();if(file==null)return;
        status.Text="正在下载原始文件…";
        using var cts=new CancellationTokenSource();downloadCancellation=cts;cancelDownload.Visibility=Visibility.Visible;
        try{await api.Download(item,source,file.Path,new Progress<long>(n=>status.Text=$"已下载 {n/1048576.0:0.0} MiB"),cts.Token);status.Text="下载完成，可使用本地文件播放。";}
        catch(OperationCanceledException){status.Text="已取消下载，目标文件可能不完整。";}
        catch{status.Text="下载未完成，目标文件可能不完整。";throw;}
        finally{downloadCancellation=null;cancelDownload.Visibility=Visibility.Collapsed;}
    }
    static string FormatTime(double t){var time=TimeSpan.FromSeconds(Math.Clamp(t,0,36000000));return time.TotalHours>=1?$"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}":$"{time.Minutes:00}:{time.Seconds:00}";}

// Continued in MainWindow.Playback.cs
}
