using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.UI.Xaml.Controls;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    sealed class HomeFixtureHandler : HttpMessageHandler {
        public bool Slow {get;set;}=true;
        public bool FailMovies {get;set;}
        public int Requests,Cancelled,ImageRequests;
        public bool ManyItems {get;set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            var uri=request.RequestUri!;
            if(uri.AbsolutePath.Contains("/Images/")){Interlocked.Increment(ref ImageRequests);if(ManyItems)await Task.Delay(350,ct);return new(HttpStatusCode.NotFound);}
            if(uri.AbsolutePath.EndsWith("AuthenticateByName"))
                return Json("{\"AccessToken\":\"fixture-only\",\"User\":{\"Id\":\"test-user\"}}");
            Interlocked.Increment(ref Requests);
            try{await Task.Delay(Slow?TimeSpan.FromSeconds(20):TimeSpan.FromMilliseconds(100),ct);}
            catch(OperationCanceledException){Interlocked.Increment(ref Cancelled);throw;}
            if(FailMovies&&uri.Query.Contains("IncludeItemTypes=Movie&",StringComparison.Ordinal)==false&&uri.Query.EndsWith("IncludeItemTypes=Movie",StringComparison.Ordinal))
                return new(HttpStatusCode.ServiceUnavailable);
            if(ManyItems){
                var rows=Enumerable.Range(0,BrowsePageSize).Select(i=>new{Id="many-"+i,Name="Movie "+i,Type="Movie",MediaType="Video",ProductionYear=2020}).ToArray();
                return Json(System.Text.Json.JsonSerializer.Serialize(new{Items=rows,TotalRecordCount=72}));
            }
            return Json("{\"Items\":[{\"Id\":\"fixture-movie\",\"Name\":\"Test movie\",\"Type\":\"Movie\",\"MediaType\":\"Video\",\"Overview\":\"Local UI fixture\",\"ProductionYear\":2020,\"RunTimeTicks\":120000000}],\"TotalRecordCount\":1}");
        }
        static HttpResponseMessage Json(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
    }
    async Task VerifyHomeNavigation(){
        StartupLog.Write("Home smoke: start");
        var previous=api;var fixture=new HomeFixtureHandler();
        using var client=new EmbyApi("http://127.0.0.1:1","ci-fixture",fixture);
        try{
            await client.Login("fixture","fixture");api=client;
            var home=new Nav("home","","",0,"SortName",false);
            // Actual action gate must return before a deliberately stalled API completes.
            await Safe(()=>Navigate(home,false));
            StartupLog.Write("Home smoke: slow requests launched");
            var pending=homeLoadTask;
            if(busy||pending.IsCompleted)throw new InvalidOperationException("Home action did not release gate");
            // Yield to the real XAML dispatcher so the loading page is actually laid out.
            await Task.Delay(250);
            StartupLog.Write("Home smoke: open settings during slow requests");
            bool settingsOpened=false;
            await Safe(()=>{RenderSettings();settingsOpened=true;return Task.CompletedTask;});
            await Task.Delay(250);
            StartupLog.Write("Home smoke: settings navigation returned");
            if(!settingsOpened||selectedSection!="settings")throw new InvalidOperationException("Settings blocked by loading home");
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            if(fixture.Cancelled==0)throw new InvalidOperationException("Home requests not cancelled");
            // A slow detail request must also release the action gate and cancel on navigation.
            var sample=new MediaItem(System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>("{\"Id\":\"fixture-movie\",\"Name\":\"Test movie\",\"Type\":\"Movie\",\"MediaType\":\"Video\"}"));
            int cancelledBefore=fixture.Cancelled;
            StartupLog.Write("Home smoke: slow detail");
            await Safe(()=>OpenItem(sample));
            if(busy)throw new InvalidOperationException("Detail action held global gate");
            await Safe(()=>{RenderSettings();return Task.CompletedTask;});
            for(int i=0;i<30&&fixture.Cancelled<=cancelledBefore;i++)await Task.Delay(50);
            if(fixture.Cancelled<=cancelledBefore)throw new InvalidOperationException("Detail request not cancelled");
            if(AppVersion.Normalize(new Version(1,0))!=AppVersion.Normalize(new Version(1,0,0,0))||AppVersion.Normalize(new Version(2,0))<=AppVersion.Normalize(new Version(1,9)))throw new InvalidOperationException("Version ordering failed");
            StartupLog.Write("Home smoke: partial failure");
            fixture.Slow=false;fixture.FailMovies=true;
            await Safe(()=>Navigate(home,false));
            await homeLoadTask.WaitAsync(TimeSpan.FromSeconds(8));
            if(currentItems.Length==0||!status.Text.Contains("部分加载失败"))throw new InvalidOperationException("Partial home result not displayed");
            StartupLog.Write("Home smoke: full home");
            fixture.FailMovies=false;
            await Safe(()=>Navigate(home,false));
            await homeLoadTask.WaitAsync(TimeSpan.FromSeconds(8));
            if(status.Text!="首页加载完成"||page.Children.Count!=1||page.Children[0] is not ScrollViewer scroll||scroll.Content is not StackPanel panel||panel.Children.Count<4)throw new InvalidOperationException("Home not rendered");
            int homeRequests=fixture.Requests;
            await Safe(()=>Navigate(home,false));
            await homeLoadTask.WaitAsync(TimeSpan.FromSeconds(8));
            if(fixture.Requests!=homeRequests||status.Text!="首页加载完成")throw new InvalidOperationException("Recent home cache not reused");
            StartupLog.Write("Home smoke: cached home without repeated requests");
            StartupLog.Write("Home smoke: library");
            await Safe(()=>Navigate(new("movies","","",0,"SortName",false),false));
            for(int i=0;i<50&&(gallery.Items.Count==0||status.Text!="已连接 · 1 项");i++)await Task.Delay(100);
            await Task.Delay(250);
            if(gallery.Items.Count==0||status.Text!="已连接 · 1 项")throw new InvalidOperationException("Media library did not render");
            int browseRequests=fixture.Requests;
            await Safe(()=>Navigate(new("movies","","",0,"SortName",false),false));
            if(fixture.Requests!=browseRequests||status.Text!="已连接 · 1 项"||!gallery.IsItemClickEnabled)throw new InvalidOperationException("Recent library cache not reused");
            ClearBrowseCache();fixture.ManyItems=true;
            await Safe(()=>Navigate(new("movies","","",0,"SortName",false),false));
            for(int i=0;i<50&&(gallery.Items.Count!=BrowsePageSize||!gallery.IsItemClickEnabled);i++)await Task.Delay(100);
            await Task.Delay(250);
            if(gallery.ItemsSource is not MediaItem[]||gallery.Items.Count!=BrowsePageSize||gallery.ItemsPanelRoot is not Microsoft.UI.Xaml.Controls.ItemsWrapGrid||!next.IsEnabled)throw new InvalidOperationException("Virtualized gallery or pagination missing");
            int beats=0;var pulse=new Microsoft.UI.Xaml.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};pulse.Tick+=(_,_)=>beats++;pulse.Start();
            try{gallery.ScrollIntoView(currentItems[^1]);await Task.Delay(400);gallery.ScrollIntoView(currentItems[0]);await Task.Delay(400);}finally{pulse.Stop();}
            if(beats==0)throw new InvalidOperationException("Dispatcher stalled while scrolling");
            StartupLog.Write("Gallery scroll fixture: dispatcher ticks="+beats+"; artwork requests="+fixture.ImageRequests);
            fixture.ManyItems=false;fixture.Slow=true;
            await Safe(()=>Navigate(new("series","","",0,"SortName",false),false));
            if(busy||gallery.IsItemClickEnabled||gallery.Items.Count!=8||heading.Text!="剧集"||status.Text!="")throw new InvalidOperationException("Cold library placeholder not displayed");
            await Safe(()=>{RenderSettings();return Task.CompletedTask;});
            StartupLog.Write("Home smoke: slow cancellation, partial failure, cached home/library and static placeholder passed");
        }finally{CancelViewLoad();posterCts?.Cancel();ResetViewCache();api=previous;ShowLogin();}
    }
}