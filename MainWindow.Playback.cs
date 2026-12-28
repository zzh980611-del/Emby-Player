using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using System.Diagnostics;
using System.Globalization;
using Windows.Storage.Pickers;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    double? pendingSeek;
    bool tracksLoaded;
    int statsTick,cacheStallTicks;
    bool adaptationBlocked,compact;
    Button pip=null!;
    string localPath="",discPath="";
    ComboBox speed=null!;
    ComboBox ratio=null!;
    NumberBox primaryDelay=null!;
    NumberBox secondaryDelay=null!;
    NumberBox audioDelay=null!;
    NumberBox liveSize=null!;
    NumberBox liveSubPos=null!;
    Button applyQuality=null!;
    Button full=null!;
    NumberBox playlistNumber=null!;
    bool playerUiReady,playPanelOpen;
    FrameworkElement? playbackSide;
    void EnsurePlayerUi(){
        if(playerUiReady)return;
        StartupLog.Write("Creating playback controls");
        playerPage=new Grid{RequestedTheme=ElementTheme.Dark,Background=Brush(12,12,13),CornerRadius=new CornerRadius(12)};
        videoHost=new Border(){Background=new SolidColorBrush(Colors.Black)};
        playingTitle=new TextBlock(){FontSize=20,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
        clock=new TextBlock(){Text="00:00 / 00:00",VerticalAlignment=VerticalAlignment.Center};
        statistics=new TextBlock(){TextWrapping=TextWrapping.Wrap,FontSize=12};
        progress=new Slider(){Minimum=0,Maximum=1,StepFrequency=.2,IsEnabled=false};
        pauseButton=new Button(){Content=new FontIcon{Glyph="\uE769",FontSize=19},CornerRadius=new CornerRadius(18),Width=44,Height=38};
        audioTracks=new ComboBox{MinWidth=170};subTracks=new ComboBox{MinWidth=170};secondaryTracks=new ComboBox{MinWidth=170};
        chapterBox=new ComboBox(){MinWidth=170};
        qualityBox=new ComboBox(){ItemsSource=Quality.All,MinWidth=150};
        versionBox=new ComboBox(){MinWidth=160};
        playerMode=new ComboBox(){MinWidth=120};
        volume=new Slider(){Minimum=0,Maximum=100,Value=100,Width=115};
        playerNotice=new TextBlock(){TextWrapping=TextWrapping.Wrap,Opacity=.8};
        pip=new Button(){Content="小窗"};
        speed=new ComboBox(){ItemsSource=new[]{"0.5","0.75","1","1.25","1.5","2"},SelectedIndex=2};
        ratio=new ComboBox(){ItemsSource=new[]{"auto","16:9","4:3","21:9"},SelectedIndex=0};
        primaryDelay=new NumberBox(){Header="主字幕延迟（秒）",Value=0,SmallChange=.1,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        secondaryDelay=new NumberBox(){Header="副字幕延迟（秒）",Value=0,SmallChange=.1,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        audioDelay=new NumberBox(){Header="音频延迟（秒）",Value=0,SmallChange=.1,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        liveSize=new NumberBox(){Header="字幕字号",Value=40,Minimum=10,Maximum=100,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        liveSubPos=new NumberBox(){Header="字幕位置（%）",Value=95,Minimum=0,Maximum=100,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        applyQuality=new Button(){Content="应用画质 / 版本 / 播放器"};
        full=new Button(){Content="全屏"};
        playlistNumber=new NumberBox(){Header="指定蓝光标题编号",Value=0,Minimum=0,Maximum=99999,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Inline};
        BuildPlayer();
        playerUiReady=true;
        StartupLog.Write("Playback controls ready");
    }
    void BuildPlayer(){
        playerPage.RowSpacing=8;
        playerPage.RowDefinitions.Add(new(){Height=GridLength.Auto});playerPage.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});playerPage.RowDefinitions.Add(new(){Height=GridLength.Auto});
        playerPage.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});playerPage.ColumnDefinitions.Add(new(){Width=new GridLength(262)});
        var title=Row(ActionButton("‹ 返回",async()=>{await StopPlayback();RebuildLibrary();}),playingTitle);title.Margin=new Thickness(12,6,12,0);
        Grid.SetColumnSpan(title,2);Put(playerPage,title);
        Put(playerPage,videoHost,1);videoHost.Loaded+=(_,_)=>ResizeVideo();videoHost.SizeChanged+=(_,_)=>ResizeVideo();videoHost.LayoutUpdated+=(_,_)=>ResizeVideo();
        var controls=new Grid{RowSpacing=6,Padding=new Thickness(14,6,14,12),Background=Brush(23,23,25),CornerRadius=new CornerRadius(12)};controls.RowDefinitions.Add(new(){Height=GridLength.Auto});controls.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Put(controls,progress);
        var bar=Row(pauseButton,ActionButton("−10秒",()=>Command("seek","-10","relative")),ActionButton("+10秒",()=>Command("seek","10","relative")),clock,volume,Btn("音轨 / 字幕 / 设置",TogglePlaybackPanel),full,pip);
        var barScroll=new ScrollViewer{Content=bar,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};Put(controls,barScroll,1);Put(playerPage,controls,2);
        audioTracks.Header="音轨";subTracks.Header="主字幕";secondaryTracks.Header="第二字幕";chapterBox.Header="章节";
        versionBox.Header="媒体版本";qualityBox.Header="画质";playerMode.Header="播放引擎";playerMode.ItemsSource=new[]{"内置 libmpv","独立 mpv","PotPlayer"};
        var screenshot=ActionButton("截图",Screenshot);
        var panel=Col(Text("播放设置",18),playerNotice,versionBox,qualityBox,playerMode,applyQuality,audioTracks,subTracks,secondaryTracks,
            ActionButton("刷新音轨与字幕",RefreshTracks),ActionButton("加载本地外挂字幕",AddSubtitle),ActionButton("在线搜索字幕",SearchRemoteSubtitle),
            primaryDelay,secondaryDelay,audioDelay,liveSize,liveSubPos,
            Btn("应用字幕与同步设置",()=>Safe(async()=>{
                await Command("set","sub-delay",PlayerOptions.Num(Bound(primaryDelay.Value,0,-3600,3600)));
                await Command("set","secondary-sub-delay",PlayerOptions.Num(Bound(secondaryDelay.Value,0,-3600,3600)));
                await Command("set","audio-delay",PlayerOptions.Num(Bound(audioDelay.Value,0,-3600,3600)));
                await Command("set","sub-font-size",PlayerOptions.Num(Bound(liveSize.Value,40,10,100)));
                await Command("set","sub-pos",PlayerOptions.Num(Bound(liveSubPos.Value,95,0,100)));
            })),
            Text("倍速"),speed,Text("宽高比"),ratio,ActionButton("逐帧",()=>Command("frame-step")),ActionButton("后退一帧",()=>Command("frame-back-step")),ActionButton("置顶 / 取消置顶",ToggleTopmost),chapterBox,ActionButton("跳过片头",SkipIntro),ActionButton("跳过片尾 / 下一集",SkipCredits),ActionButton("下一集",PlayNext),
            playlistNumber,ActionButton("切换蓝光标题",ChangeDiscTitle),screenshot,Text("播放统计",18),statistics);
        panel.Margin=new Thickness(12,0,0,0);var side=Scroll(panel);Grid.SetRowSpan(side,2);Put(playerPage,side,1,1);playbackSide=side;SetPlaybackPanel(false);
        pauseButton.Click+=async (_,_)=>await Safe(async()=>{await Command("cycle","pause");await ReportProgress();});
        progress.ValueChanged+=(_,e)=>{if(!updatingControls&&player!=null&&started)pendingSeek=e.NewValue;};
        volume.ValueChanged+=async (_,e)=>{if(!updatingControls)await Safe(()=>Command("set","volume",PlayerOptions.Num(e.NewValue)));};
        speed.SelectionChanged+=async (_,_)=>{if(!updatingControls&&speed.SelectedItem is string s)await Safe(()=>Command("set","speed",s));};
        ratio.SelectionChanged+=async (_,_)=>{if(!updatingControls&&ratio.SelectedItem is string s)await Safe(()=>Command("set","video-aspect-override",s=="auto"?"-1":s));};
        audioTracks.SelectionChanged+=async (_,_)=>{if(!updatingControls&&audioTracks.SelectedItem is Track t)await Safe(()=>Command("set","aid",t.Id));};
        subTracks.SelectionChanged+=async (_,_)=>{if(!updatingControls&&subTracks.SelectedItem is Track t)await Safe(()=>Command("set","sid",t.Id));};
        secondaryTracks.SelectionChanged+=async (_,_)=>{if(!updatingControls&&secondaryTracks.SelectedItem is Track t)await Safe(()=>Command("set","secondary-sid",t.Id));};
        chapterBox.SelectionChanged+=async (_,_)=>{if(!updatingControls&&chapterBox.SelectedItem is Track t)await Safe(()=>Command("set","chapter",t.Id));};
        applyQuality.Click+=async (_,_)=>await Safe(ChangeQuality);
        full.Click+=(_,_)=>ToggleFull();pip.Click+=(_,_)=>ToggleCompact();
        root.KeyDown+=async (_,e)=>{
            if(page.Children.Count==0||page.Children[0]!=playerPage)return;
            if(e.Key==Windows.System.VirtualKey.Escape&&fullscreen){ToggleFull();e.Handled=true;}
            else if(e.Key==Windows.System.VirtualKey.F11){ToggleFull();e.Handled=true;}
            else if(e.OriginalSource is not TextBox and not NumberBox and not ComboBox and not Slider){
                if(e.Key==Windows.System.VirtualKey.Left){await Safe(()=>Command("seek","-5","relative"));e.Handled=true;}
                if(e.Key==Windows.System.VirtualKey.Right){await Safe(()=>Command("seek","5","relative"));e.Handled=true;}
            }
        };
    }
    void TogglePlaybackPanel(){if(fullscreen||compact)return;SetPlaybackPanel(!playPanelOpen);ResizeVideo();}
    void SetPlaybackPanel(bool show){playPanelOpen=show;playerPage.ColumnDefinitions[1].Width=new GridLength(show?300:0);if(playbackSide!=null)playbackSide.Visibility=show?Visibility.Visible:Visibility.Collapsed;}
    void ToggleFull(){
        if(compact)ToggleCompact();
        fullscreen=!fullscreen;
        AppWindow.SetPresenter(fullscreen?AppWindowPresenterKind.FullScreen:AppWindowPresenterKind.Overlapped);
        frame.ColumnDefinitions[0].Width=new GridLength(fullscreen?0:208);
        playerPage.ColumnDefinitions[1].Width=new GridLength(fullscreen||!playPanelOpen?0:300);
        foreach(var c in frame.Children)if(c is FrameworkElement fe && Grid.GetColumn(fe)==0)c.Visibility=fullscreen?Visibility.Collapsed:Visibility.Visible;
        foreach(var c in playerPage.Children)if(c is FrameworkElement fe && Grid.GetColumn(fe)==1)c.Visibility=fullscreen||!playPanelOpen?Visibility.Collapsed:Visibility.Visible;
        status.Visibility=fullscreen?Visibility.Collapsed:Visibility.Visible;
        page.Margin=fullscreen?new Thickness(0):new Thickness(12,18,18,8);full.Content=fullscreen?"退出全屏":"全屏";ResizeVideo();
    }
    void ToggleCompact(){
        if(fullscreen)ToggleFull();
        compact=!compact;
        try{AppWindow.SetPresenter(compact?AppWindowPresenterKind.CompactOverlay:AppWindowPresenterKind.Overlapped);}
        catch{compact=false;status.Text="当前 Windows 不支持小窗模式";}
        frame.ColumnDefinitions[0].Width=new GridLength(compact?0:208);
        playerPage.ColumnDefinitions[1].Width=new GridLength(compact||!playPanelOpen?0:300);
        foreach(var c in frame.Children)if(c is FrameworkElement fe && Grid.GetColumn(fe)==0)c.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        foreach(var c in playerPage.Children)if(c is FrameworkElement fe && Grid.GetColumn(fe)==1)c.Visibility=compact||!playPanelOpen?Visibility.Collapsed:Visibility.Visible;
        page.Margin=compact?new Thickness(0):new Thickness(12,18,18,8);
        pip.Content=compact?"退出小窗":"小窗";ResizeVideo();
    }
    Task ToggleTopmost(){if(AppWindow.Presenter is OverlappedPresenter p)p.IsAlwaysOnTop=!p.IsAlwaysOnTop;return Task.CompletedTask;}
    bool TryVideoBounds(out VideoBounds bounds){
        bounds=default;
        if(!playerUiReady||videoHost.XamlRoot==null||page.Children.Count==0||page.Children[0]!=playerPage)return false;
        try{
            var point=videoHost.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0,0));
            var scale=videoHost.XamlRoot.RasterizationScale;
            double left=point.X*scale,top=point.Y*scale,right=(point.X+videoHost.ActualWidth)*scale,bottom=(point.Y+videoHost.ActualHeight)*scale;
            if(!double.IsFinite(left)||!double.IsFinite(top)||!double.IsFinite(right)||!double.IsFinite(bottom))return false;
            int x=(int)Math.Round(left),y=(int)Math.Round(top),w=(int)Math.Round(right)-x,h=(int)Math.Round(bottom)-y;
            if(w<16||h<16)return false;
            bounds=new(x,y,w,h);return true;
        }catch(Exception ex){StartupLog.Error("Video bounds",ex);return false;}
    }
    async Task<VideoBounds> WaitForVideoLayout(){
        // Yield to the dispatcher after changing pages and wait for a stable,
        // nonzero layout. Do not maximize or resize the top-level window.
        VideoBounds? previous=null;
        for(int i=0;i<60;i++){
            if(closing)throw new OperationCanceledException();
            await Task.Delay(50);
            if(TryVideoBounds(out var bounds)){
                if(previous==bounds)return bounds;
                previous=bounds;
            }else previous=null;
        }
        throw new InvalidOperationException("视频区域布局超时，请重试播放");
    }
    void ResizeVideo(){
        if(player is not EmbeddedPlayer n||!TryVideoBounds(out var bounds))return;
        try{n.Resize(bounds);}catch(Exception ex){StartupLog.Error("Resize video",ex);}
    }
    async Task SyncEmbeddedSurface(IPlayer p){
        if(p is not EmbeddedPlayer embedded||!TryVideoBounds(out var bounds))return;
        embedded.Resize(bounds);
        if(PlayerOptions.Yes(await p.Get("vo-configured")))embedded.SyncFirstVideo(bounds);
    }
    async Task VerifyEmbeddedSurface(){
        if(player is not EmbeddedPlayer embedded)throw new InvalidOperationException("Missing embedded surface");
        for(int i=0;i<30;i++){
            if(player!=embedded||embedded.Exited)break;
            if(TryVideoBounds(out var bounds)){
                await SyncEmbeddedSurface(embedded);
                if(PlayerOptions.Yes(await embedded.Get("vo-configured"))&&embedded.VerifySurface(bounds)){
                    StartupLog.Playback($"Smoke verified visible native video surface {bounds.Width}x{bounds.Height}");
                    return;
                }
            }
            await Task.Delay(100);
        }
        throw new InvalidOperationException("Embedded video window is not visible at the measured client size");
    }
    string MpvPath()=>settings.MpvPath!=""?settings.MpvPath:Path.Combine(AppContext.BaseDirectory,"mpv","mpv.exe");
    string PotPath(){
        if(settings.PotPath!="")return settings.PotPath;
        foreach(var dir in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)})
        foreach(var sub in new[]{"DAUM/PotPlayer/PotPlayerMini64.exe","DAUM/PotPlayer/PotPlayerMini.exe","PotPlayer/PotPlayerMini64.exe"}){
            var path=Path.Combine(dir,sub);if(File.Exists(path))return path;
        }return "";
    }
    async Task<bool> ConfirmPot(){
        if(player is EmbeddedPlayer n)n.Visible(false);
        try{var d=new ContentDialog{XamlRoot=root.XamlRoot,Title="使用 PotPlayer",Content=Text("服务器媒体链接中包含访问令牌，可能被 PotPlayer 的播放历史或本机进程记录。PotPlayer 不提供本客户端可可靠读取的播放进度；本次不会自动同步。"),PrimaryButtonText="继续",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};return await d.ShowAsync()==ContentDialogResult.Primary;}
        finally{if(player is EmbeddedPlayer n2)n2.Visible(true);}
    }
    async Task StartRemote(MediaItem item,StreamChoice version,StreamChoice[] options,Quality q,int mode,double resume){
        if(api==null)throw new InvalidOperationException("请先连接服务器");
        if(mode==2&&!await ConfirmPot())return;
        var client=api;
        Playback p;
        string disc="";
        string candidate=version.Data.S("Path");
        if(q.Mbps==0&&mode!=2&&candidate!=""&&(version.Data.S("VideoType") is "BluRay" or "Iso"||candidate.EndsWith(".iso",StringComparison.OrdinalIgnoreCase)||candidate.EndsWith("BDMV",StringComparison.OrdinalIgnoreCase))){
            try{disc=Disc.Resolve(candidate);}catch{}
        }
        if(disc!="")p=new("bd://longest",item.Id,version.Id,Guid.NewGuid().ToString("N"),"DirectPlay",(long)(resume*TimeSpan.TicksPerSecond),version.Data);
        else p=await client.Open(item,version,q,(long)(resume*TimeSpan.TicksPerSecond));
        await StopPlayback();
        playingItem=item;playingVersion=version;versions=options;playback=p;localPath="";discPath=disc;
        try{await StartEngine(p.Url,mode,resume,item.Label,disc=="",q);}
        catch{await StopPlayback();RebuildLibrary();throw;}
    }
    async Task OpenLocal(){var path=await PickFile("*");if(path==null)return;if(Path.GetExtension(path).Equals(".iso",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path).Equals("index.bdmv",StringComparison.OrdinalIgnoreCase)){await StartLocalDisc(Disc.Resolve(path));return;}await StartLocal(path);}
    async Task OpenDisc(){
        var d=new ContentDialog{XamlRoot=root.XamlRoot,Title="打开未加密蓝光",Content=Text("选择 ISO 镜像或包含 BDMV 的蓝光目录。完整 BD-J 菜单及加密光盘不在当前范围。"),PrimaryButtonText="ISO 文件",SecondaryButtonText="BDMV 目录",CloseButtonText="取消"};
        var result=await d.ShowAsync();string? path=result switch{ContentDialogResult.Primary=>await PickFile(".iso"),ContentDialogResult.Secondary=>await PickFolder(),_=>null};if(path!=null)await StartLocalDisc(Disc.Resolve(path));
    }
    async Task StartLocal(string path){
        await StopPlayback();localPath=path;discPath="";playingItem=null;versions=Array.Empty<StreamChoice>();
        try{await StartEngine(path,Math.Clamp(settings.Mode,0,2),0,Path.GetFileName(path),false,Quality.All[0]);}catch{await StopPlayback();RebuildLibrary();throw;}
    }
    async Task StartLocalDisc(string path){
        await StopPlayback();localPath=path;discPath=path;playingItem=null;versions=Array.Empty<StreamChoice>();
        try{await StartEngine("bd://longest",settings.Mode==2?0:Math.Clamp(settings.Mode,0,1),0,Path.GetFileName(path),false,Quality.All[0]);}catch{await StopPlayback();RebuildLibrary();throw;}
    }
    async Task StartEngine(string path,int mode,double resume,string title,bool remote,Quality q){
        StartupLog.Playback("Prepare playback UI");EnsurePlayerUi();
        playingMode=mode;position=0;duration=0;resumeAt=resume;opened=DateTime.UtcNow;reported=opened;started=false;tracksLoaded=false;autoNextPending=false;pendingSeek=null;statsTick=0;cacheStallTicks=0;adaptationBlocked=false;loadedSubs.Clear();
        updatingControls=true;
        try{
            playingTitle.Text=title;statistics.Text=playback==null?"本地媒体":playback.Method+"（服务器选择）\n"+MediaDescription(playback.Source);
            versionBox.ItemsSource=versions;versionBox.SelectedItem=playingVersion;qualityBox.ItemsSource=Quality.Options(settings);qualityBox.SelectedItem=q;playerMode.SelectedIndex=mode;
            liveSize.Value=settings.FontSize;liveSubPos.Value=settings.SubPosition;primaryDelay.Value=secondaryDelay.Value=audioDelay.Value=0;
            progress.Value=0;progress.Maximum=1;progress.IsEnabled=false;clock.Text="00:00 / 00:00";
            audioTracks.ItemsSource=subTracks.ItemsSource=secondaryTracks.ItemsSource=chapterBox.ItemsSource=null;
            speed.SelectedIndex=2;ratio.SelectedIndex=0;volume.Value=100;
        }finally{updatingControls=false;}
        if(page.Children.Count>0&&page.Children[0]!=playerPage&&page.Children[0] is FrameworkElement previous)beforePlayback=previous;
        SetPlaybackPanel(false);SwitchPage(playerPage);
        if(mode==2){
            var exe=PotPath();if(!File.Exists(exe))throw new FileNotFoundException("请在设置中选择已安装的 PotPlayer");
            var info=new ProcessStartInfo(exe){UseShellExecute=false};
            info.ArgumentList.Add(remote?api!.WithToken(path):path);
            pot=Process.Start(info)??throw new InvalidOperationException("无法启动 PotPlayer");
            playerNotice.Text="外部 PotPlayer 已请求启动。请在 PotPlayer 中控制音轨、字幕和播放；此模式不报告播放进度。";
            status.Text="已请求 PotPlayer 播放";return;
        }
        StartupLog.Playback("Start engine mode "+mode);
        if(mode==0){
            var bounds=await WaitForVideoLayout();
            var embedded=await EmbeddedPlayer.Start(WinRT.Interop.WindowNative.GetWindowHandle(this),settings,bounds);
            player=embedded;ResizeVideo();
        }else player=await ExternalMpv.Start(MpvPath(),settings);
        playerNotice.Text=mode==0?"内置播放器 · 等待媒体加载":"独立 mpv · IPC 控制";
        if(api!=null&&playback!=null)await player.Command("set","http-header-fields","X-Emby-Token: "+api.Token);
        if(discPath!="")await player.Command("set","bluray-device",discPath);
        StartupLog.Playback("Load media command");await player.Command("loadfile",path);StartupLog.Playback("Load media accepted");
        status.Text="正在打开媒体";
    }
    async Task ChangeDiscTitle(){
        if(discPath==""||player==null)throw new InvalidOperationException("当前不是蓝光原盘");
        var id=(int)Bound(playlistNumber.Value,0,0,99999);started=false;tracksLoaded=false;resumeAt=0;opened=DateTime.UtcNow;autoNextPending=false;
        if(player is EmbeddedPlayer embedded)embedded.ResetVideoSync();
        await player.Command("loadfile","bd://"+id);
    }
    async Task ChangeQuality(){
        if(playerMode.SelectedIndex<0)return;
        if(playingItem!=null&&versionBox.SelectedItem is StreamChoice v&&qualityBox.SelectedItem is Quality q){
            var item=playingItem;var options=versions;double pos=position;await StartRemote(item,v,options,q,playerMode.SelectedIndex,pos);return;
        }
        if(localPath!=""){var path=localPath;var disc=discPath;var mode=playerMode.SelectedIndex;var pos=position;await StopPlayback();localPath=path;discPath=disc;
            try{await StartEngine(disc!=""?"bd://longest":path,disc!=""&&mode==2?0:mode,pos,Path.GetFileName(path),false,Quality.All[0]);}
            catch{await StopPlayback();RebuildLibrary();throw;}
        }
    }
    async Task Command(params string[] args){if(player==null){status.Text="此操作只支持内置播放器与独立 mpv";return;}await player.Command(args);}
    async Task AddSubtitle(){
        if(player==null){status.Text="请在 PotPlayer 中添加字幕";return;}
        var path=await PickFile(".srt",".ass",".ssa",".vtt",".sup",".idx",".sub",".smi",".txt");
        if(path!=null){await player.Command("sub-add",path,"select");await RefreshTracks();}
    }
    async Task SearchRemoteSubtitle(){
        if(api==null||playback==null||player==null)throw new InvalidOperationException("请先使用内置播放器或独立 mpv 播放 Emby 影片");
        if(player is EmbeddedPlayer native)native.Visible(false);
        try{
            var lang=new ComboBox{ItemsSource=new[]{"zho","chi","eng","jpn","kor"},SelectedIndex=0};
            var results=new ListView{SelectionMode=ListViewSelectionMode.Single,Height=260};
            var note=Text("搜索依赖 Emby 服务器配置的字幕提供商。",12);
            var dialog=new ContentDialog{Title="在线字幕",XamlRoot=root.XamlRoot,PrimaryButtonText="下载并加载",CloseButtonText="关闭",IsPrimaryButtonEnabled=false};
            var search=Btn("搜索",async()=>{try{dialog.IsPrimaryButtonEnabled=false;note.Text="搜索中…";var found=await api.SearchSubtitles(playback,(string)lang.SelectedItem);results.ItemsSource=found;note.Text=found.Length==0?"未找到结果，检查字幕提供商配置。":found.Length+" 条结果";}catch{note.Text="搜索失败，请检查服务器字幕提供商及权限。";}});
            results.SelectionChanged+=(_,_)=>dialog.IsPrimaryButtonEnabled=results.SelectedItem is StreamChoice;
            dialog.Content=Col(Row(lang,search),note,results);
            if(await dialog.ShowAsync()==ContentDialogResult.Primary&&results.SelectedItem is StreamChoice choice){var path=await api.FetchSubtitle(choice);await player.Command("sub-add",path,"select");await RefreshTracks();status.Text="已加载在线字幕";}
        }finally{if(player is EmbeddedPlayer n)n.Visible(true);}
    }
    double? Marker(string name){
        if(playingItem==null)return null;
        foreach(var c in playingItem.Data.A("Chapters"))if(c.S("MarkerType").Equals(name,StringComparison.OrdinalIgnoreCase))return c.N("StartPositionTicks")/(double)TimeSpan.TicksPerSecond;
        return null;
    }
    async Task SkipIntro(){
        var end=Marker("IntroEnd");if(player==null||end is not double seconds||seconds<=position){status.Text="服务器未提供可用的片头结束标记";return;}
        await player.Command("seek",PlayerOptions.Num(seconds),"absolute+exact");position=seconds;await ReportProgress();
    }
    async Task SkipCredits(){
        var marker=Marker("CreditsStart");
        if(player==null||marker is not double start||position<start-5){status.Text="尚未到达服务器标记的片尾，或没有片尾标记";return;}
        if(duration>0){await player.Command("seek",PlayerOptions.Num(Math.Max(0,duration-.3)),"absolute+exact");position=duration;}
        await ReportProgress();if(settings.AutoNext)await TryNext();
    }
    async Task LoadServerSubtitles(){
        if(playback==null||player==null||api==null)return;
        foreach(var t in playback.Source.A("MediaStreams").Where(x=>x.S("Type")=="Subtitle"&&x.B("IsExternal")&&x.B("SupportsExternalStream"))){
            try{var url=api.SubtitleUrl(playback,t);if(loadedSubs.Contains(url))continue;await player.Command("sub-add",url,"auto");loadedSubs.Add(url);}catch{status.Text="部分服务端外挂字幕未能加载";}
        }
    }
    async Task RefreshTracks(){
        if(player==null)return;var p=player;
        var audio=await PlayerOptions.Tracks(p,"audio");var sub=await PlayerOptions.Tracks(p,"sub");
        var aid=await p.Get("aid");var sid=await p.Get("sid");var second=await p.Get("secondary-sid");
        var chapters=new List<Track>();int count=(int)Math.Clamp(PlayerOptions.Number(await p.Get("chapter-list/count")),0,500);
        for(int i=0;i<count;i++){var label=await p.Get("chapter-list/"+i+"/title");var sec=PlayerOptions.Number(await p.Get("chapter-list/"+i+"/time"));chapters.Add(new(i.ToString(),FormatTime(sec)+" · "+(label==""?"章节 "+(i+1):label)));}
        updatingControls=true;try{
            BindTracks(audioTracks,new[]{new Track("no","无音轨")}.Concat(audio).ToArray(),aid);
            BindTracks(subTracks,new[]{new Track("no","关闭字幕")}.Concat(sub).ToArray(),sid);
            BindTracks(secondaryTracks,new[]{new Track("no","关闭第二字幕")}.Concat(sub).ToArray(),second);
            chapterBox.ItemsSource=chapters;
        }finally{updatingControls=false;}
    }
    static void BindTracks(ComboBox box,Track[] values,string selected){box.ItemsSource=values;box.SelectedItem=values.FirstOrDefault(x=>x.Id==selected)??values[0];}
    async Task Screenshot(){
        if(player==null)return;
        var p=new FileSavePicker();WinRT.Interop.InitializeWithWindow.Initialize(p,WinRT.Interop.WindowNative.GetWindowHandle(this));p.FileTypeChoices.Add("PNG",new List<string>{".png"});p.SuggestedFileName="EmbyPlayer-"+DateTime.Now.ToString("yyyyMMdd-HHmmss");var file=await p.PickSaveFileAsync();if(file!=null){await player.Command("screenshot-to-file",file.Path,"subtitles");status.Text="截图已请求保存";}
    }
    async Task ReportProgress(){
        if(api==null||playback==null||player==null||!started)return;
        try{await api.Report("/Progress",playback,position,PlayerOptions.Yes(await player.Get("pause")));reported=DateTime.UtcNow;}catch{status.Text="服务器进度同步失败，将在后续重试";}
    }
    async Task Tick(){
        if(busy||ticking||closing||player==null)return;
        ticking=true;busy=true;
        try{
            var p=player;
            if(p.Exited){StartupLog.Playback("Child player exited");await StopPlayback();RebuildLibrary();status.Text="播放引擎已退出，主程序仍可使用。请检查日志或尝试独立 mpv。";return;}
            await SyncEmbeddedSurface(p);
            var raw=await p.Get("time-pos");
            if(!started&&raw==""){
                if((DateTime.UtcNow-opened).TotalSeconds>45){await StopPlayback();RebuildLibrary();status.Text="媒体加载超时，请检查片源、网络和解码器。";}
                return;
            }
            if(raw!="")position=PlayerOptions.Number(raw);
            if(pauseButton.Content is FontIcon pauseIcon)pauseIcon.Glyph=PlayerOptions.Yes(await p.Get("pause"))?"\uE768":"\uE769";
            duration=PlayerOptions.Number(await p.Get("duration"));
            if(!started){
                started=true;
                if(resumeAt>0){try{await p.Command("seek",PlayerOptions.Num(resumeAt),"absolute+exact");position=resumeAt;}catch{status.Text="此片源不能恢复原位置";}resumeAt=0;}
                if(api!=null&&playback!=null){try{await api.Report("",playback,position,false);}catch{status.Text="服务器未确认播放开始";}}
                StartupLog.Playback("Media playing");status.Text="播放中";playerNotice.Text=playingMode==0?"内置 libmpv · 独立解码进程":"独立 mpv · IPC 已连接";
            }
            if(!tracksLoaded){tracksLoaded=true;await LoadServerSubtitles();await RefreshTracks();}
            if(pendingSeek is double seek){pendingSeek=null;await p.Command("seek",PlayerOptions.Num(seek),"absolute+exact");position=seek;await ReportProgress();}
            updatingControls=true;
            try{progress.IsEnabled=duration>0;progress.Maximum=Math.Max(duration,1);progress.Value=Math.Clamp(position,0,progress.Maximum);clock.Text=FormatTime(position)+" / "+FormatTime(duration);}
            finally{updatingControls=false;}
            if((DateTime.UtcNow-reported).TotalSeconds>=10)await ReportProgress();
            if(++statsTick%5==1)await UpdateStatistics(p);
            if(await TryReduceQuality(p))return;
            if(PlayerOptions.Yes(await p.Get("eof-reached"))&&!autoNextPending){autoNextPending=true;if(settings.AutoNext&&playingItem?.Type=="Episode"){if(await TryNext())return;}status.Text="播放结束";}
        }catch(Exception ex){StartupLog.Error("Playback tick",ex);status.Text="播放状态读取失败："+ex.Message;}
        finally{busy=false;ticking=false;}
    }
    async Task<bool> TryReduceQuality(IPlayer p){
        if(!settings.AutoReduceQuality||adaptationBlocked||playback==null||playingItem==null||playingVersion==null||discPath!=""||playingMode==2)return false;
        if((DateTime.UtcNow-opened).TotalSeconds<25||PlayerOptions.Yes(await p.Get("pause"))||PlayerOptions.Yes(await p.Get("seeking"))){cacheStallTicks=0;return false;}
        if(!PlayerOptions.Yes(await p.Get("paused-for-cache"))){cacheStallTicks=0;return false;}
        if(++cacheStallTicks<10)return false;
        cacheStallTicks=0;var currentQ=qualityBox.SelectedItem as Quality??Quality.All[0];
        var sourceMbps=playingVersion.Data.N("Bitrate")/1000000.0;
        var upper=currentQ.Mbps>0?currentQ.Mbps:(sourceMbps>0?sourceMbps:80);
        var lower=Quality.All.Where(q=>q.Mbps>0&&q.Mbps<upper*.8&&(currentQ.Width==0||q.Width<=currentQ.Width)).OrderByDescending(q=>q.Mbps).ThenByDescending(q=>q.Width).FirstOrDefault();
        if(lower==null){adaptationBlocked=true;return false;}
        var item=playingItem;var version=playingVersion;var options=versions;var pos=position;
        try{await StartRemote(item,version,options,lower,playingMode,pos);status.Text="检测到持续缓冲，已尝试切换到 "+lower.Name;return true;}
        catch{adaptationBlocked=true;status.Text="自动降画质失败，请手动选择画质。";return false;}
    }
    async Task UpdateStatistics(IPlayer p){
        var w=await p.Get("video-params/w");var h=await p.Get("video-params/h");var bitrate=PlayerOptions.Number(await p.Get("video-bitrate"))/1000000;
        var decoder=await p.Get("hwdec-current");var input=await p.Get("video-params/gamma");var output=await p.Get("video-out-params/gamma");var audio=await p.Get("audio-params/format");
        statistics.Text=string.Join("\n",new[]{
            "播放方式："+(playback?.Method??"本地文件"),"分辨率："+w+" × "+h,
            "视频："+await p.Get("video-format")+" · "+bitrate.ToString("0.##")+" Mbps","帧率："+await p.Get("container-fps"),
            "硬件解码："+decoder,"片源传递函数："+input,"渲染传递函数："+output,
            "音频："+await p.Get("audio-codec-name")+" · "+audio,"掉帧："+await p.Get("frame-drop-count"),
            "缓存时长："+await p.Get("demuxer-cache-duration")+" 秒","注：渲染参数不等同于 HDMI 实际信号，杜比输出需由设备确认。"});
    }
    async Task PlayNext(){if(!await TryNext())status.Text="当前列表没有下一集";}
    async Task<bool> TryNext(){
        if(api==null||playingItem?.Type!="Episode")return false;
        MediaItem? nextItem=null;
        try{nextItem=await api.NextEpisode(playingItem);}catch{}
        if(nextItem==null){
            int i=Array.FindIndex(playQueue,x=>x.Id==playingItem.Id);
            if(i>=0&&i+1<playQueue.Length&&playQueue[i+1].Type=="Episode"&&playingItem.Data.S("SeriesId")!=""&&playQueue[i+1].Data.S("SeriesId")==playingItem.Data.S("SeriesId"))nextItem=playQueue[i+1];
        }
        if(nextItem==null)return false;
        var item=await api.Detail(nextItem.Id);var sources=await api.Sources(item);if(sources.Length==0)return false;
        var q=qualityBox.SelectedItem as Quality??Quality.All[0];await StartRemote(item,sources[0],sources,q,playingMode,0);return true;
    }
    async Task StopPlayback(){
        if(fullscreen)ToggleFull();if(compact)ToggleCompact();
        var p=player;var session=playback;var client=api;
        player=null;playback=null;
        if(p!=null){
            try{var raw=await p.Get("time-pos");if(raw!="")position=PlayerOptions.Number(raw);}catch{}
            if(started&&session!=null&&client!=null){try{await client.Report("/Stopped",session,position,false);}catch{status.Text="停止进度未同步";}}
            try{await p.DisposeAsync();}catch{}
        }
        if(pot!=null){try{if(!pot.HasExited)pot.CloseMainWindow();}catch{}pot.Dispose();pot=null;}
        if(session!=null&&client!=null){try{await client.StopEncoding(session);}catch{}}
        playingItem=null;playingVersion=null;versions=Array.Empty<StreamChoice>();started=false;tracksLoaded=false;pendingSeek=null;localPath=discPath="";
    }
}
