using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Dispatching;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    // Session-only caches: never share media between accounts or write it to disk.
    EmbyApi? cacheOwner;
    readonly Dictionary<(Nav Nav,int Limit),(MediaItem[] Items,int Total,DateTime At)> browseCache=new();
    readonly Dictionary<(string Id,bool Backdrop,int Width),(BitmapImage Image,DateTime At)> artCache=new();
    const int BrowsePageSize=24,HomeLimit=10;
    ScrollViewer? homeScroll;
    void ClearBrowseCache()=>browseCache.Clear();
    void ResetViewCache(){browseCache.Clear();artCache.Clear();cacheOwner=null;}
    void EnsureCacheOwner(EmbyApi client){
        if(!ReferenceEquals(cacheOwner,client)){ResetViewCache();cacheOwner=client;}
    }
    async Task<(MediaItem[] Items,int Total)> BrowseCached(EmbyApi client,Nav nav,CancellationToken ct,int limit=BrowsePageSize){
        ct.ThrowIfCancellationRequested();
        EnsureCacheOwner(client);
        var key=(nav,limit);
        if(browseCache.TryGetValue(key,out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromSeconds(60))return(cached.Items,cached.Total);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var result=nav.Section=="latest"&&limit==HomeLimit&&nav.Start==0&&nav.Parent==""&&nav.Search==""?
            await client.LatestHome(limit,ct):await client.Browse(nav.Parent,nav.Section,nav.Search,nav.Start,nav.Sort,nav.Desc,ct,limit);
        StartupLog.Write($"Browse {nav.Section}: {result.Items.Length} items in {watch.ElapsedMilliseconds} ms");
        if(ActiveView(client,ct)&&ReferenceEquals(cacheOwner,client)){
            if(browseCache.Count>=40&&!browseCache.ContainsKey(key))browseCache.Remove(browseCache.MinBy(x=>x.Value.At).Key);
            browseCache[key]=(result.Items,result.Total,DateTime.UtcNow);
        }
        return result;
    }
    bool UseCachedArtwork(EmbyApi client,string id,bool backdrop,int width,Image target){
        EnsureCacheOwner(client);
        if(artCache.TryGetValue((id,backdrop,width),out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromMinutes(5)){
            target.Source=cached.Image;return true;
        }
        return false;
    }
    void RememberArtwork(EmbyApi client,string id,bool backdrop,int width,BitmapImage bitmap){
        if(!ReferenceEquals(api,client)||!ReferenceEquals(cacheOwner,client))return;
        var key=(id,backdrop,width);
        var sameKind=artCache.Where(x=>(x.Key.Width>600)==(width>600)).ToArray();
        if(sameKind.Length>=(width>600?6:96)&&!artCache.ContainsKey(key))artCache.Remove(sameKind.MinBy(x=>x.Value.At).Key);
        artCache[key]=(bitmap,DateTime.UtcNow);
    }
    Border Placeholder(double width,double height,double radius=10){
        var shape=new Border{Height=height,CornerRadius=new CornerRadius(radius),Background=Dark?Brush(255,255,255,16):Brush(0,0,0,15),IsHitTestVisible=false};
        if(width>0)shape.Width=width;
        return shape;
    }
    StackPanel PosterPlaceholder(bool landscape=false){
        double width=landscape?250:156,height=landscape?140:234;
        var name=Placeholder(width*.76,11,5);name.HorizontalAlignment=HorizontalAlignment.Left;
        var meta=Placeholder(width*.42,9,4);meta.HorizontalAlignment=HorizontalAlignment.Left;
        var card=Col(Placeholder(width,height,12),name,meta);card.Width=width;card.Spacing=8;card.IsHitTestVisible=false;
        return card;
    }
    Grid HeroPlaceholder(){
        var hero=new Grid{Height=520,IsHitTestVisible=false};
        Put(hero,Placeholder(0,520,12));
        var title=Placeholder(240,26,6);title.HorizontalAlignment=HorizontalAlignment.Left;
        var line=Placeholder(180,12,5);line.HorizontalAlignment=HorizontalAlignment.Left;
        var button=Placeholder(128,36,18);button.HorizontalAlignment=HorizontalAlignment.Left;
        var copy=Col(title,line,button);copy.Margin=new Thickness(32);copy.VerticalAlignment=VerticalAlignment.Bottom;copy.HorizontalAlignment=HorizontalAlignment.Left;Put(hero,copy);return hero;
    }
    StackPanel RailPlaceholder(string title,bool landscape){
        var label=Text(title,23);label.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        var cards=new StackPanel{Orientation=Orientation.Horizontal,Spacing=14};
        for(int i=0;i<(landscape?3:5);i++)cards.Children.Add(PosterPlaceholder(landscape));
        var rail=new ScrollViewer{Content=cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollMode=ScrollMode.Disabled,IsHitTestVisible=false};
        var panel=Col(label,rail);panel.Margin=new Thickness(0,12,0,6);return panel;
    }
    void InitializeGallery(){
        // Data only in ItemsSource. WinUI realizes/recycles the actual card controls.
        gallery.ItemsPanel=(ItemsPanelTemplate)XamlReader.Load("""
            <ItemsPanelTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ItemsWrapGrid Orientation="Horizontal" CacheLength="0.5"/>
            </ItemsPanelTemplate>
            """);
        gallery.ItemTemplate=(DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel Width="164" Margin="6" Spacing="5">
                    <Border x:Name="PosterFrame" Width="156" Height="234" CornerRadius="12" HorizontalAlignment="Left">
                        <Image x:Name="PosterImage" Stretch="UniformToFill" Width="156" Height="234"/>
                    </Border>
                    <TextBlock x:Name="PosterTitle" TextWrapping="Wrap" TextTrimming="CharacterEllipsis" MaxLines="2" FontWeight="SemiBold" Height="40"/>
                    <TextBlock x:Name="PosterMeta" FontSize="12" Opacity=".65" Height="17" TextTrimming="CharacterEllipsis"/>
                </StackPanel>
            </DataTemplate>
            """);
        gallery.ContainerContentChanging+=GalleryContainerChanging;
    }
    void CancelImage(Image image){
        if(image.Tag is CancellationTokenSource old){image.Tag=null;_=CancelAndDispose(old);}
    }
    void GalleryContainerChanging(ListViewBase sender,ContainerContentChangingEventArgs args){
        try{
            if(args.ItemContainer.ContentTemplateRoot is not StackPanel card||card.FindName("PosterImage") is not Image image)return;
            if(args.InRecycleQueue){CancelImage(image);image.Source=null;card.Tag=null;return;}
            if(args.Phase!=0)return;
            CancelImage(image);image.Source=null;card.Tag=args.Item;
            if(card.FindName("PosterFrame") is Border art)art.Background=Dark?Brush(255,255,255,16):Brush(0,0,0,15);
            var item=args.Item as MediaItem;
            if(card.FindName("PosterTitle") is TextBlock title)title.Text=item?.Label??"";
            if(card.FindName("PosterMeta") is TextBlock meta)meta.Text=item==null?"":(item.Data.N("ProductionYear")>0?item.Data.N("ProductionYear")+" · ":"")+item.Type;
            if(item!=null)args.RegisterUpdateCallback(LoadGalleryImage);
            args.Handled=true;
        }catch(Exception ex){StartupLog.Error("Gallery container",ex);}
    }
    void LoadGalleryImage(ListViewBase sender,ContainerContentChangingEventArgs args){
        try{
            if(args.InRecycleQueue||api==null||page.Children.Count!=1||page.Children[0]!=libraryView||
                args.Item is not MediaItem item||args.ItemContainer.ContentTemplateRoot is not StackPanel card||
                !ReferenceEquals(card.Tag,item)||card.FindName("PosterImage") is not Image image)return;
            CancelImage(image);
            if(posterCts==null||posterCts.IsCancellationRequested){posterCts?.Dispose();posterCts=new();}
            var source=CancellationTokenSource.CreateLinkedTokenSource(posterCts.Token);
            image.Tag=source;
            _=LoadPoster(api,item,image,source.Token);
        }catch(Exception ex){StartupLog.Error("Gallery thumbnail",ex);}
    }
    bool NearViewport(FrameworkElement element,FrameworkElement viewport){
        if(element.XamlRoot==null||viewport.XamlRoot==null||element.ActualWidth<=0||element.ActualHeight<=0||viewport.ActualWidth<=0||viewport.ActualHeight<=0)return false;
        try{
            var point=element.TransformToVisual(viewport).TransformPoint(new Windows.Foundation.Point(0,0));
            return point.X+element.ActualWidth>=-120&&point.X<=viewport.ActualWidth+120&&point.Y+element.ActualHeight>=-120&&point.Y<=viewport.ActualHeight+120;
        }catch{return false;}
    }
    void LoadVisibleRail(ScrollViewer rail,List<(MediaItem Item,Image Art)> pending,EmbyApi client,CancellationToken ct,bool landscape){
        var outer=homeScroll;
        if(outer==null)return;
        bool queued=false;
        void Schedule(){
            if(queued||ct.IsCancellationRequested||pending.Count==0)return;
            queued=true;
            if(!root.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>{
                queued=false;
                if(ct.IsCancellationRequested||!ReferenceEquals(api,client)||!ReferenceEquals(homeScroll,outer))return;
                foreach(var pair in pending.ToArray()){
                    if(!NearViewport(pair.Art,outer)||!NearViewport(pair.Art,rail))continue;
                    pending.Remove(pair);
                    _=LoadPoster(client,pair.Item,pair.Art,ct,landscape,landscape?480:320);
                }
            }))queued=false;
        }
        rail.Loaded+=(_,_)=>Schedule();
        rail.ViewChanged+=(_,_)=>Schedule();
        outer.ViewChanged+=(_,_)=>Schedule();
        outer.SizeChanged+=(_,_)=>Schedule();
        Schedule();
    }
    static string SectionTitle(Nav nav)=>nav.Section switch{"views"=>"媒体库","resume"=>"继续观看","latest"=>"最近添加","movies"=>"电影","series"=>"剧集","favorites"=>"收藏","search"=>"搜索："+nav.Search,_=>"浏览"};
    void PrepareBrowse(Nav nav){
        ShowLibrary();
        heading.Text=SectionTitle(nav);
        loading=true;
        try{sort.SelectedIndex=Math.Max(0,Array.IndexOf(sortKeys,nav.Sort));order.SelectedIndex=nav.Desc?1:0;query.Text=nav.Search;}
        finally{loading=false;}
        prev.IsEnabled=false;next.IsEnabled=false;pageInfo.Text="";
        gallery.IsItemClickEnabled=false;
        // Avoid creating any temporary controls for a warm cache hit.
        if(api!=null&&ReferenceEquals(cacheOwner,api)&&browseCache.TryGetValue((nav,nav.Section=="views"?60:BrowsePageSize),out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromSeconds(60))return;
        gallery.ItemsSource=Enumerable.Range(0,8).Cast<object>().ToArray();
        status.Text="";
    }
}
