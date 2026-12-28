using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    Border? sidebarSurface;
    readonly Dictionary<string,Button> sectionButtons=new();
    readonly Dictionary<string,Border> sectionMarks=new();
    readonly List<Border> settingsGroups=new();
    string selectedSection="home";
    static SolidColorBrush Brush(byte r,byte g,byte b,byte alpha=255)=>new(ColorHelper.FromArgb(alpha,r,g,b));
    bool Dark=>root.ActualTheme==ElementTheme.Dark;
    void RefreshShellColors(){
        root.Background=Dark?Brush(22,22,24):Brush(249,249,249);
        foreach(var group in settingsGroups){group.Background=Dark?Brush(255,255,255,9):Brush(0,0,0,7);group.BorderBrush=Dark?Brush(255,255,255,17):Brush(0,0,0,14);}
        if(sidebarSurface!=null){sidebarSurface.Background=Dark?Brush(28,28,30):Brush(239,239,241);sidebarSurface.BorderBrush=Dark?Brush(255,255,255,18):Brush(0,0,0,16);}
        MarkNav(selectedSection);
    }
    void MarkNav(string section){
        selectedSection=section;
        foreach(var (key,button) in sectionButtons){button.Background=key==section?(Dark?Brush(255,255,255,22):Brush(0,0,0,20)):Brush(0,0,0,0);if(sectionMarks.TryGetValue(key,out var mark)){mark.Background=Dark?Brush(240,240,240):Brush(32,32,32);mark.Opacity=key==section?1:0;}}
    }
    Button NavButton(string title,string glyph,Func<Task> action,string section=""){
        var icon=new FontIcon{Glyph=glyph,FontSize=16,VerticalAlignment=VerticalAlignment.Center};
        var label=new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center,FontSize=14};
        var marker=new Border{Width=3,Height=16,CornerRadius=new CornerRadius(1.5),Opacity=0,VerticalAlignment=VerticalAlignment.Center};
        var b=ActionButton(title,action);b.Content=Row(marker,icon,label);b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Padding=new Thickness(2,9,10,9);b.BorderThickness=new Thickness(0);b.CornerRadius=new CornerRadius(10);b.Background=Brush(0,0,0,0);
        if(section!=""){sectionButtons[section]=b;sectionMarks[section]=marker;}return b;
    }
    StackPanel GroupSettings(params UIElement[] items){
        settingsGroups.Clear();
        var grouped=new StackPanel{Spacing=18};StackPanel? currentGroup=null;
        foreach(var item in items){
            if(item is TextBlock heading&&heading.FontSize>=20){
                heading.FontSize=heading.Text=="设置"?28:18;
                heading.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
                grouped.Children.Add(heading);currentGroup=null;continue;
            }
            if(currentGroup==null){
                currentGroup=new StackPanel{Spacing=12};
                var surface=new Border{Child=currentGroup,Padding=new Thickness(18),CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1)};
                settingsGroups.Add(surface);grouped.Children.Add(surface);
            }
            if(item is TextBox tb)tb.CornerRadius=new CornerRadius(12);
            if(item is Button btn)btn.CornerRadius=new CornerRadius(12);
            currentGroup.Children.Add(item);
        }
        RefreshShellColors();return grouped;
    }
    static string ExplainLoadError(Exception ex)=>ex switch{
        OperationCanceledException=>"请求超时，请检查服务器连接。",
        HttpRequestException=>"无法连接服务器，请检查网络。",
        InvalidOperationException when ex.Message.StartsWith("Emby HTTP ",StringComparison.Ordinal)=>ex.Message,
        _=>"加载异常，详情见诊断日志。"
    };
    void ShowLoadError(Nav nav,string message){
        SwitchPage(Scroll(Col(Text("加载失败",26),Text(message),Row(ActionButton("重试",()=>Navigate(nav,false)),Btn("服务器设置",ShowSettings)))));
        status.Text=message;
    }
    Task ShowHome(Nav nav,bool push){
        if(api==null){ShowLogin();return Task.CompletedTask;}
        var client=api;
        if(push&&nav!=current)history.Push(current);
        current=nav;MarkNav("home");
        var featuredHost=new StackPanel{Spacing=8};
        var resumeHost=new StackPanel{Spacing=8};
        var latestHost=new StackPanel{Spacing=8};
        var moviesHost=new StackPanel{Spacing=8};
        var content=Col(Text("首页",28),featuredHost,resumeHost,latestHost,moviesHost);
        homeScroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        SwitchPage(homeScroll);
        var ct=BeginViewLoad();status.Text="";
        homeLoadTask=LoadHome(client,featuredHost,resumeHost,latestHost,moviesHost,ct);
        return Task.CompletedTask;
    }
    async Task LoadHome(EmbyApi client,StackPanel featuredHost,StackPanel resumeHost,StackPanel latestHost,StackPanel moviesHost,CancellationToken ct){
        int failed=0;
        async Task Section(string label,string section,StackPanel host,Action<MediaItem[]> render){
            host.Children.Add(RailPlaceholder(label,section=="resume"));
            try{
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(12));
                StartupLog.Write("Home request started: "+section);
                var result=await BrowseCached(client,new Nav(section,"","",0,section=="resume"?"DatePlayed":"DateCreated",true),deadline.Token,HomeLimit);
                StartupLog.Write("Home request completed: "+section+" ("+result.Items.Length+" items)");
                if(!ActiveView(client,ct))return;
                host.Children.Clear();
                render(result.Items);
            }catch(Exception ex){
                if(!ActiveView(client,ct))return;
                failed++;StartupLog.Error("Home section "+section,ex);
                if(section=="latest")featuredHost.Children.Clear();
                host.Children.Clear();host.Children.Add(Text(label+" · "+ExplainLoadError(ex),13));
            }
        }
        try{
            var latest=Section("最近添加","latest",latestHost,items=>{
                currentItems=items;featuredHost.Children.Clear();
                var featured=items.Where(x=>x.Playable).Take(5).ToArray();
                if(featured.Length>0){
                    int index=0;
                    void Render(){
                        if(!ActiveView(client,ct))return;
                        var item=featured[index];featuredHost.Children.Clear();
                        var action=ActionButton("▶ 查看详情",()=>OpenItem(item));action.CornerRadius=new CornerRadius(20);action.Padding=new Thickness(18,9,18,9);action.Background=Brush(245,245,245);action.Foreground=Brush(20,20,20);
                        var dots=Row(Btn("‹",()=>{index=(index+featured.Length-1)%featured.Length;Render();}),Text((index+1)+" / "+featured.Length),Btn("›",()=>{index=(index+1)%featured.Length;Render();}));
                        featuredHost.Children.Add(MakeHero(item,Row(action,dots),ct));
                    }
                    Render();
                }
                if(items.Length>0)latestHost.Children.Add(MakeRail("最近添加",items,false,()=>Navigate(new("latest","","",0,"DateCreated",true)),ct));

            });
            var resume=Section("继续观看","resume",resumeHost,items=>{if(items.Length>0)resumeHost.Children.Add(MakeRail("继续观看",items.Take(15),true,()=>Navigate(new("resume","","",0,"DatePlayed",true)),ct));});
            var movies=Section("电影","movies",moviesHost,items=>{if(items.Length>0)moviesHost.Children.Add(MakeRail("电影",items,false,()=>Navigate(new("movies","","",0,"SortName",false)),ct));});
            await Task.WhenAll(latest,resume,movies);
            if(!ActiveView(client,ct))return;
            if(failed>0){featuredHost.Children.Add(Row(Text("部分内容未能加载"),ActionButton("重试首页",()=>{ClearBrowseCache();return Navigate(current,false);})));}
            else if(featuredHost.Children.Count==0&&resumeHost.Children.Count==0&&latestHost.Children.Count==0&&moviesHost.Children.Count==0)featuredHost.Children.Add(Text("暂无影片",20));
            status.Text=failed==0?"首页加载完成":"首页部分加载失败，可重试或切换媒体库";
            StartupLog.Write("Home completed; failed sections="+failed);
        }catch(Exception ex){if(ActiveView(client,ct)){StartupLog.Error("Home render",ex);ShowLoadError(current,ExplainLoadError(ex));}}
    }
    Grid MakeHero(MediaItem item,UIElement actions,CancellationToken ct=default){
        var hero=new Grid{Height=520,Background=Brush(31,31,34),CornerRadius=new CornerRadius(12)};
        var image=new Image{Stretch=Stretch.UniformToFill};Put(hero,image);
        var shade=new LinearGradientBrush{StartPoint=new Windows.Foundation.Point(0,0),EndPoint=new Windows.Foundation.Point(1,1)};
        shade.GradientStops.Add(new GradientStop{Color=ColorHelper.FromArgb(200,0,0,0),Offset=0});
        shade.GradientStops.Add(new GradientStop{Color=ColorHelper.FromArgb(50,0,0,0),Offset=.55});
        shade.GradientStops.Add(new GradientStop{Color=ColorHelper.FromArgb(210,0,0,0),Offset=1});
        Put(hero,new Border{Background=shade,CornerRadius=new CornerRadius(12)});
        var title=Text(item.Label,36);title.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var year=item.Data.N("ProductionYear");var meta=Text((year>0?year+" · ":"")+item.Type,15);
        var overview=Text(item.Data.S("Overview"),14);overview.MaxLines=4;overview.TextTrimming=TextTrimming.CharacterEllipsis;overview.MaxWidth=600;
        foreach(var t in new[]{title,meta,overview})t.Foreground=Brush(255,255,255);
        var copy=Col(title,meta,overview,actions);copy.Margin=new Thickness(32,20,32,28);copy.VerticalAlignment=VerticalAlignment.Bottom;copy.HorizontalAlignment=HorizontalAlignment.Left;
        Put(hero,copy);if(api!=null)_=LoadPoster(api,item,image,ct,true);return hero;
    }
    StackPanel MakeRail(string title,IEnumerable<MediaItem> items,bool landscape,Func<Task> more,CancellationToken ct){
        var label=Text(title,23);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var header=new Grid();header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Put(header,label);Put(header,ActionButton("查看全部 ›",more),0,1);
        var cards=new StackPanel{Orientation=Orientation.Horizontal,Spacing=14};
        var pending=new List<(MediaItem Item,Image Art)>();
        foreach(var item in items){
            double w=landscape?250:152,h=landscape?140:228;
            var image=new Image{Width=w,Height=h,Stretch=Stretch.UniformToFill};
            var art=new Border{Width=w,Height=h,Child=image,Background=Dark?Brush(255,255,255,16):Brush(0,0,0,15),CornerRadius=new CornerRadius(landscape?10:14)};
            var name=Text(item.Label,13);name.MaxLines=2;name.TextTrimming=TextTrimming.CharacterEllipsis;
            var stack=Col(art,name);stack.Width=w;stack.Spacing=5;
            if(landscape&&item.Resume>0){var length=item.Data.N("RunTimeTicks");if(length>0)stack.Children.Add(new ProgressBar{Minimum=0,Maximum=100,Value=Math.Clamp(item.Resume*100.0/length,0,100),Height=3});}
            var button=ActionButton(item.Label,()=>OpenItem(item));button.Content=stack;button.Padding=new Thickness(0);button.BorderThickness=new Thickness(0);button.Background=Brush(0,0,0,0);button.VerticalAlignment=VerticalAlignment.Top;cards.Children.Add(button);
            pending.Add((item,image));
        }
        var rail=new ScrollViewer{Content=cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Enabled,VerticalScrollMode=ScrollMode.Disabled};
        if(api!=null)LoadVisibleRail(rail,pending,api,ct,landscape);
        var left=Btn("‹",()=>rail.ChangeView(Math.Max(0,rail.HorizontalOffset-520),null,null));var right=Btn("›",()=>rail.ChangeView(rail.HorizontalOffset+520,null,null));
        var controls=Row(left,right);controls.HorizontalAlignment=HorizontalAlignment.Right;var panel=Col(header,rail,controls);panel.Margin=new Thickness(0,12,0,6);return panel;
    }
}
