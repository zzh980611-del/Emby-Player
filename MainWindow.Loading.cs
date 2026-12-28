using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    // Session-only caches: never share media between accounts or write it to disk.
    EmbyApi? cacheOwner;
    readonly Dictionary<(Nav Nav,int Limit),(MediaItem[] Items,int Total,DateTime At)> browseCache=new();
    readonly Dictionary<(string Id,bool Backdrop),(BitmapImage Image,DateTime At)> artCache=new();
    void ClearBrowseCache()=>browseCache.Clear();
    void ResetViewCache(){browseCache.Clear();artCache.Clear();cacheOwner=null;}
    void EnsureCacheOwner(EmbyApi client){
        if(!ReferenceEquals(cacheOwner,client)){ResetViewCache();cacheOwner=client;}
    }
    async Task<(MediaItem[] Items,int Total)> BrowseCached(EmbyApi client,Nav nav,CancellationToken ct,int limit=60){
        ct.ThrowIfCancellationRequested();
        EnsureCacheOwner(client);
        var key=(nav,limit);
        if(browseCache.TryGetValue(key,out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromSeconds(30))return(cached.Items,cached.Total);
        var result=await client.Browse(nav.Parent,nav.Section,nav.Search,nav.Start,nav.Sort,nav.Desc,ct,limit);
        if(ActiveView(client,ct)&&ReferenceEquals(cacheOwner,client)){
            if(browseCache.Count>=40&&!browseCache.ContainsKey(key))browseCache.Remove(browseCache.MinBy(x=>x.Value.At).Key);
            browseCache[key]=(result.Items,result.Total,DateTime.UtcNow);
        }
        return result;
    }
    bool UseCachedArtwork(EmbyApi client,string id,bool backdrop,Image target){
        EnsureCacheOwner(client);
        if(artCache.TryGetValue((id,backdrop),out var cached)&&DateTime.UtcNow-cached.At<TimeSpan.FromMinutes(5)){
            target.Source=cached.Image;return true;
        }
        return false;
    }
    void RememberArtwork(EmbyApi client,string id,bool backdrop,BitmapImage bitmap){
        if(!ReferenceEquals(api,client)||!ReferenceEquals(cacheOwner,client))return;
        var key=(id,backdrop);
        var sameKind=artCache.Where(x=>x.Key.Backdrop==backdrop).ToArray();
        if(sameKind.Length>=(backdrop?6:48)&&!artCache.ContainsKey(key))artCache.Remove(sameKind.MinBy(x=>x.Value.At).Key);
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
        for(int i=0;i<(landscape?4:7);i++)cards.Children.Add(PosterPlaceholder(landscape));
        var rail=new ScrollViewer{Content=cards,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollMode=ScrollMode.Disabled,VerticalScrollMode=ScrollMode.Disabled,IsHitTestVisible=false};
        var panel=Col(label,rail);panel.Margin=new Thickness(0,12,0,6);return panel;
    }
    static string SectionTitle(Nav nav)=>nav.Section switch{"views"=>"媒体库","resume"=>"继续观看","latest"=>"最近添加","movies"=>"电影","series"=>"剧集","favorites"=>"收藏","search"=>"搜索："+nav.Search,_=>"浏览"};
    void PrepareBrowse(Nav nav){
        ShowLibrary();
        heading.Text=SectionTitle(nav);
        loading=true;
        try{sort.SelectedIndex=Math.Max(0,Array.IndexOf(sortKeys,nav.Sort));order.SelectedIndex=nav.Desc?1:0;query.Text=nav.Search;}
        finally{loading=false;}
        prev.IsEnabled=false;next.IsEnabled=false;pageInfo.Text="";
        gallery.Items.Clear();
        gallery.IsItemClickEnabled=false;
        for(int i=0;i<12;i++){var card=PosterPlaceholder();card.Margin=new Thickness(6);gallery.Items.Add(card);}
        status.Text="";
    }
}
