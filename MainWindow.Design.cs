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
    StackPanel GroupSettings(StackPanel flat){
        settingsGroups.Clear();
        var grouped=new StackPanel{Spacing=18};StackPanel? currentGroup=null;
        var items=flat.Children.ToArray();flat.Children.Clear();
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
    async Task ShowHome(Nav nav,bool push){
        if(api==null){ShowLogin();return;}
        var client=api;
        if(push&&nav!=current)history.Push(current);
        current=nav;MarkNav("home");
        posterCts?.Cancel();posterCts?.Dispose();posterCts=new();var ct=posterCts.Token;
        var content=Col(Text("首页",28));SwitchPage(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});status.Text="正在加载首页";
        var latest=await client.Browse("","latest","",0,"DateCreated",true);
        var resume=await client.Browse("","resume","",0,"DatePlayed",true);
        var movies=await client.Browse("","movies","",0,"DateCreated",true);
        currentItems=latest.Items;
        content.Children.Clear();
        var featured=latest.Items.Where(x=>x.Playable).Take(5).ToArray();
        if(featured.Length>0){
            var host=new Grid();int index=0;
            void Render(){
                var item=featured[index];host.Children.Clear();
                var action=ActionButton("▶ 查看详情",()=>OpenItem(item));action.CornerRadius=new CornerRadius(20);action.Padding=new Thickness(18,9,18,9);action.Background=Brush(245,245,245);action.Foreground=Brush(20,20,20);
                var dots=Row(Btn("‹",()=>{index=(index+featured.Length-1)%featured.Length;Render();}),Text((index+1)+" / "+featured.Length),Btn("›",()=>{index=(index+1)%featured.Length;Render();}));
                Put(host,MakeHero(item,Row(action,dots),ct));
            }
            Render();content.Children.Add(host);
        }else content.Children.Add(Text("暂无推荐影片",28));
        if(resume.Items.Length>0)content.Children.Add(MakeRail("继续观看",resume.Items.Take(15),true,()=>Navigate(new("resume","","",0,"DatePlayed",true)),ct));
        if(latest.Items.Length>0)content.Children.Add(MakeRail("最近添加",latest.Items.Take(18),false,()=>Navigate(new("latest","","",0,"DateCreated",true)),ct));
        if(movies.Items.Length>0)content.Children.Add(MakeRail("电影",movies.Items.Take(18),false,()=>Navigate(new("movies","","",0,"SortName",false)),ct));
        status.Text="已连接 · "+client.Server;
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
        foreach(var item in items){
            double w=landscape?250:152,h=landscape?140:228;
            var image=new Image{Width=w,Height=h,Stretch=Stretch.UniformToFill};
            var art=new Border{Width=w,Height=h,Child=image,Background=Brush(45,45,47),CornerRadius=new CornerRadius(landscape?10:14)};
            var name=Text(item.Label,13);name.MaxLines=2;name.TextTrimming=TextTrimming.CharacterEllipsis;
            var stack=Col(art,name);stack.Width=w;stack.Spacing=5;
            if(landscape&&item.Resume>0){var length=item.Data.N("RunTimeTicks");if(length>0)stack.Children.Add(new ProgressBar{Minimum=0,Maximum=100,Value=Math.Clamp(item.Resume*100.0/length,0,100),Height=3});}
            var button=ActionButton(item.Label,()=>OpenItem(item));button.Content=stack;button.Padding=new Thickness(0);button.BorderThickness=new Thickness(0);button.Background=Brush(0,0,0,0);button.VerticalAlignment=VerticalAlignment.Top;cards.Children.Add(button);
            if(api!=null)_=LoadPoster(api,item,image,ct,landscape);
        }
        var rail=new ScrollViewer{Content=cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Enabled,VerticalScrollMode=ScrollMode.Disabled};
        var left=Btn("‹",()=>rail.ChangeView(Math.Max(0,rail.HorizontalOffset-520),null,null));var right=Btn("›",()=>rail.ChangeView(rail.HorizontalOffset+520,null,null));
        var controls=Row(left,right);controls.HorizontalAlignment=HorizontalAlignment.Right;var panel=Col(header,rail,controls);panel.Margin=new Thickness(0,12,0,6);return panel;
    }
}
