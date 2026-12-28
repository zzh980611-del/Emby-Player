using System.Net.Http.Json;
using System.Text.Json;
namespace EmbyPlayer;
internal static class J {
    public static JsonElement P(this JsonElement e,string k) => e.ValueKind==JsonValueKind.Object && e.TryGetProperty(k,out var x)?x:default;
    public static string S(this JsonElement e,string k) { var x=e.P(k); return x.ValueKind==JsonValueKind.String?x.GetString()??"":""; }
    public static long N(this JsonElement e,string k) { var x=e.P(k); return x.ValueKind==JsonValueKind.Number&&x.TryGetInt64(out var n)?n:0; }
    public static bool B(this JsonElement e,string k) => e.P(k).ValueKind==JsonValueKind.True;
    public static JsonElement[] A(this JsonElement e,string k) {var x=e.P(k);return x.ValueKind==JsonValueKind.Array?x.EnumerateArray().ToArray():Array.Empty<JsonElement>();}
}
internal record MediaItem(JsonElement Data) {
    public string Id=>Data.S("Id");
    public string Name=>Data.S("Name");
    public string Type=>Data.S("Type");
    public string Label=>Type=="Episode"?Data.S("SeriesName")+"  ·  "+Data.N("ParentIndexNumber")+"x"+Data.N("IndexNumber")+" "+Name:Name;
    public bool Playable=>Data.S("MediaType") is "Video" or "Audio" || Type is "Movie" or "Episode" or "Audio" or "Video" or "MusicVideo";
    public long Resume=>Data.P("UserData").N("PlaybackPositionTicks");
    public bool Favorite=>Data.P("UserData").B("IsFavorite");
}
internal record StreamChoice(string Id,string Name,JsonElement Data) { public override string ToString()=>Name; }
internal record Playback(string Url,string ItemId,string SourceId,string SessionId,string Method,long Resume,JsonElement Source);
internal record Quality(string Name,int Mbps,int Width) {
    public override string ToString()=>Name;
    public static Quality[] Options(Settings s)=>All.Append(new Quality("自定义 · "+s.CustomWidth+"px · "+s.CustomMbps+" Mbps",s.CustomMbps,s.CustomWidth)).ToArray();
    public static Quality[] All={new("原始画质",0,0),new("4K · 80 Mbps",80,3840),new("4K · 40 Mbps",40,3840),new("4K · 20 Mbps",20,3840),new("1080p · 20 Mbps",20,1920),new("1080p · 8 Mbps",8,1920),new("720p · 4 Mbps",4,1280),new("480p · 2 Mbps",2,854)};
}
internal sealed class EmbyApi : IDisposable {
    readonly HttpClient http;
    public string Server {get;}
    public string Token {get;private set;}="";
    public string UserId {get;private set;}="";
    public string DeviceId {get;}
    public EmbyApi(string server,string device,HttpMessageHandler? handler=null) {
        http=new HttpClient(handler??new HttpClientHandler{AllowAutoRedirect=false,AutomaticDecompression=System.Net.DecompressionMethods.GZip|System.Net.DecompressionMethods.Deflate|System.Net.DecompressionMethods.Brotli}){Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=16*1024*1024};
        if(!Uri.TryCreate(server.Trim().TrimEnd('/'),UriKind.Absolute,out var u)||u.Scheme is not ("https" or "http")||u.UserInfo!=""||u.Query!=""||u.Fragment!="") throw new ArgumentException("请输入 Emby HTTP(S) 地址");
        Server=u.AbsoluteUri.TrimEnd('/');DeviceId=device;
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Emby-Authorization","MediaBrowser Client=\"Emby Player\", Device=\"Windows\", DeviceId=\""+device+"\", Version=\""+AppVersion.Display+"\"");
    }
    static string E(string s)=>Uri.EscapeDataString(s);
    string User=>"/Users/"+E(UserId);
    public string Resolve(string path) {
        var b=new Uri(Server+"/");
        Uri u;
        if(path.StartsWith("http://",StringComparison.OrdinalIgnoreCase)||path.StartsWith("https://",StringComparison.OrdinalIgnoreCase)) u=new Uri(path);
        else if(path.StartsWith(b.AbsolutePath,StringComparison.OrdinalIgnoreCase)) u=new Uri(b.GetLeftPart(UriPartial.Authority)+path);
        else u=new Uri(b,path.TrimStart('/'));
        if(u.Scheme!=b.Scheme||u.Host!=b.Host||u.Port!=b.Port||u.UserInfo!="") throw new InvalidOperationException("服务器返回了跨域播放地址，已拒绝发送凭据");
        return u.AbsoluteUri;
    }
    public string WithToken(string url) {var u=new UriBuilder(Resolve(url)); var parts=u.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Where(x=>!x.StartsWith("api_key=",StringComparison.OrdinalIgnoreCase));u.Query=string.Join("&",parts.Append("api_key="+E(Token)));return u.Uri.AbsoluteUri;}
    async Task<JsonElement> Send(HttpMethod method,string path,object? body=null,CancellationToken ct=default) {
        using var req=new HttpRequestMessage(method,Resolve(path));
        if(Token!="")req.Headers.TryAddWithoutValidation("X-Emby-Token",Token);
        if(body!=null)req.Content=JsonContent.Create(body);
        using var r=await http.SendAsync(req,ct).ConfigureAwait(false); if(!r.IsSuccessStatusCode)throw new InvalidOperationException("Emby HTTP "+(int)r.StatusCode);
        var bytes=await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);if(bytes.Length==0)return default;
        return await Task.Run(()=>{using var j=JsonDocument.Parse(bytes);return j.RootElement.Clone();},ct).ConfigureAwait(false);
    }
    public async Task<Account> Login(string name,string password) {var j=await Send(HttpMethod.Post,"/Users/AuthenticateByName",new{Username=name,Pw=password});Token=j.S("AccessToken");UserId=j.P("User").S("Id");if(Token==""||UserId=="")throw new InvalidOperationException("登录响应缺少凭据");var a=new Account{Server=Server,User=name,UserId=UserId};a.SetToken(Token);return a;}
    public async Task Restore(Account a,CancellationToken ct=default) {Token=a.Token;UserId=a.UserId;if(Token==""||UserId=="")throw new InvalidOperationException("登录已失效");await Send(HttpMethod.Get,User,ct:ct).ConfigureAwait(false);}
    public async Task<(MediaItem[] Items,int Total)> Browse(string parent,string section,string search,int start,string sort,bool descending,CancellationToken ct=default,int limit=60) {
        string path=User+"/Items?Fields=DateCreated&ImageTypeLimit=1&EnableUserData=true&Limit="+Math.Clamp(limit,1,60)+"&StartIndex="+start+"&SortBy="+E(sort)+"&SortOrder="+(descending?"Descending":"Ascending");
        if(section=="views"&&search=="") path=User+"/Views";
        else if(section=="resume"&&search=="")path=User+"/Items/Resume?Limit="+Math.Clamp(limit,1,60)+"&StartIndex="+start+"&ImageTypeLimit=1";
        else {
            if(parent!="")path+="&ParentId="+E(parent);
            if(section is "movies" or "series" or "latest" or "favorites"||search!="")path+="&Recursive=true";
            if(section=="movies")path+="&IncludeItemTypes=Movie";
            if(section=="series")path+="&IncludeItemTypes=Series";
            if(section=="latest")path+="&IncludeItemTypes=Movie,Episode,Video";
            if(section=="favorites")path+="&IsFavorite=true";
            if(search!="")path+="&SearchTerm="+E(search);
        }
        var j=await Send(HttpMethod.Get,path,ct:ct).ConfigureAwait(false);return await Task.Run(()=>{var source=j.ValueKind==JsonValueKind.Array?j.EnumerateArray().ToArray():j.A("Items");var items=source.Where(x=>x.S("Id")!="").Take(Math.Clamp(limit,1,60)).Select(x=>new MediaItem(x)).ToArray();return(items,(int)Math.Clamp(Math.Max(items.Length,j.N("TotalRecordCount")),0,int.MaxValue));},ct).ConfigureAwait(false);
    }
    public async Task<(MediaItem[] Items,int Total)> LatestHome(int limit,CancellationToken ct){
        try{
            var j=await Send(HttpMethod.Get,User+"/Items/Latest?Limit="+Math.Clamp(limit,1,24)+"&GroupItems=false&IncludeItemTypes=Movie,Episode,Video&Fields=Overview&ImageTypeLimit=1&EnableUserData=true",ct:ct).ConfigureAwait(false);
            var source=j.ValueKind==JsonValueKind.Array?j.EnumerateArray().ToArray():j.A("Items");
            var items=source.Where(x=>x.S("Id")!="").Take(limit).Select(x=>new MediaItem(x)).ToArray();
            return(items,items.Length);
        }catch(InvalidOperationException ex) when(ex.Message is "Emby HTTP 400" or "Emby HTTP 404" or "Emby HTTP 405" or "Emby HTTP 501"){
            return await Browse("","latest","",0,"DateCreated",true,ct,limit).ConfigureAwait(false);
        }
    }
    public async Task<MediaItem> Detail(string id,CancellationToken ct=default)=>new(await Send(HttpMethod.Get,User+"/Items/"+E(id)+"?Fields=Chapters,MediaStreams,Overview",ct:ct).ConfigureAwait(false));
    public async Task<MediaItem?> NextEpisode(MediaItem item){
        var series=item.Data.S("SeriesId");if(series=="")return null;
        var j=await Send(HttpMethod.Get,"/Shows/"+E(series)+"/Episodes?UserId="+E(UserId)+"&StartItemId="+E(item.Id)+"&Limit=8&Fields=Chapters,Overview&IsMissing=false");
        var items=j.A("Items").Select(x=>new MediaItem(x)).ToArray();
        int i=Array.FindIndex(items,x=>x.Id==item.Id);
        return i>=0&&i+1<items.Length?items[i+1]:null;
    }
    public async Task<StreamChoice[]> SearchSubtitles(Playback p,string lang){
        var j=await Send(HttpMethod.Get,"/Items/"+E(p.ItemId)+"/RemoteSearch/Subtitles/"+E(lang)+"?MediaSourceId="+E(p.SourceId));
        if(j.ValueKind!=JsonValueKind.Array)return Array.Empty<StreamChoice>();
        return j.EnumerateArray().Where(x=>x.S("Id")!="").Select(x=>new StreamChoice(x.S("Id"),x.S("Name")+" · "+x.S("ProviderName")+" · "+x.S("Format")+(x.B("IsHashMatch")?" · 精确匹配":""),x)).ToArray();
    }
    public async Task<string> FetchSubtitle(StreamChoice s) {
        var ext=s.Data.S("Format").TrimStart('.').ToLowerInvariant();
        if(ext is not ("srt" or "ass" or "ssa" or "vtt" or "sub" or "smi" or "txt"))throw new InvalidOperationException("此字幕格式需由服务器直接保存");
        using var req=new HttpRequestMessage(HttpMethod.Get,Resolve("/Providers/Subtitles/Subtitles/"+E(s.Id)));
        req.Headers.TryAddWithoutValidation("X-Emby-Token",Token);
        using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead);if(!response.IsSuccessStatusCode)throw new InvalidOperationException("字幕下载 HTTP "+(int)response.StatusCode);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));await using var input=await response.Content.ReadAsStreamAsync(timeout.Token);
        using var buffer=new MemoryStream();var bytes=new byte[65536];int n;
        while((n=await input.ReadAsync(bytes.AsMemory(),timeout.Token))>0){if(buffer.Length+n>16*1024*1024)throw new InvalidOperationException("字幕超过 16 MiB 限制");buffer.Write(bytes,0,n);}
        if(buffer.Length==0)throw new InvalidOperationException("服务器返回空字幕");
        var folder=Path.Combine(Settings.Folder,"subtitles");Directory.CreateDirectory(folder);var path=Path.Combine(folder,Guid.NewGuid().ToString("N")+"."+ext);File.WriteAllBytes(path,buffer.ToArray());return path;
    }
    public async Task Favorite(MediaItem item) => _=await Send(item.Favorite?HttpMethod.Delete:HttpMethod.Post,User+"/FavoriteItems/"+E(item.Id));
    public async Task Played(MediaItem item) => _=await Send(item.Data.P("UserData").B("Played")?HttpMethod.Delete:HttpMethod.Post,User+"/PlayedItems/"+E(item.Id));
    public async Task<byte[]> Poster(string id,bool backdrop=false,CancellationToken ct=default,int width=0) {width=Math.Clamp(width==0?(backdrop?1120:320):width,160,1440);using var req=new HttpRequestMessage(HttpMethod.Get,Resolve("/Items/"+E(id)+(backdrop?"/Images/Backdrop/0":"/Images/Primary")+"?maxWidth="+width+"&quality="+(width>600?76:72)));req.Headers.TryAddWithoutValidation("X-Emby-Token",Token);using var r=await http.SendAsync(req,ct).ConfigureAwait(false);if(!r.IsSuccessStatusCode)return Array.Empty<byte>();var bytes=await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);return bytes.Length<=8*1024*1024?bytes:Array.Empty<byte>();}
    public async Task<StreamChoice[]> Sources(MediaItem item,CancellationToken ct=default) {var j=await Send(HttpMethod.Get,"/Items/"+E(item.Id)+"/PlaybackInfo?UserId="+E(UserId),ct:ct).ConfigureAwait(false);return j.A("MediaSources").Select(s=>new StreamChoice(s.S("Id"),(s.S("Name")==""?s.S("Container"):s.S("Name"))+" · "+(s.N("Bitrate")/1000000.0).ToString("0.#")+" Mbps",s)).ToArray();}
    public async Task<Playback> Open(MediaItem item,StreamChoice source,Quality q,long ticks) {
        long cap=q.Mbps==0?1000000000L:q.Mbps*1000000L;
        var profile=new {Name="Emby Player",MaxStreamingBitrate=cap,SupportedMediaTypes="Video,Audio",
            DirectPlayProfiles=new[]{new{Type="Video",Container="mkv,mp4,mov,avi,ts,m2ts,mpeg,webm,wmv",VideoCodec="h264,hevc,av1,vp9,vp8,mpeg2video,vc1,mpeg4",AudioCodec="aac,ac3,eac3,truehd,dts,flac,opus,mp3,pcm_s16le"},new{Type="Audio",Container="mp3,flac,m4a,aac,wav,ogg,opus",VideoCodec="",AudioCodec=""}},
            TranscodingProfiles=new[]{new{Type="Video",Container="ts",Protocol="hls",VideoCodec="h264",AudioCodec="aac,ac3",Context="Streaming",MaxAudioChannels="6"}},
            SubtitleProfiles=new[]{new{Format="srt",Method="External"},new{Format="ass",Method="External"},new{Format="pgs",Method="Embed"}}};
        var j=await Send(HttpMethod.Post,"/Items/"+E(item.Id)+"/PlaybackInfo",new{UserId,MediaSourceId=source.Id,MaxStreamingBitrate=cap,StartTimeTicks=0,DeviceProfile=profile,EnableDirectPlay=q.Mbps==0,EnableDirectStream=q.Mbps==0,EnableTranscoding=q.Mbps!=0,AllowVideoStreamCopy=q.Mbps==0,AllowAudioStreamCopy=true,IsPlayback=true});
        var s=j.A("MediaSources").FirstOrDefault(x=>x.S("Id")==source.Id);if(s.ValueKind==JsonValueKind.Undefined)throw new InvalidOperationException("服务器未返回所选版本");
        var session=j.S("PlaySessionId");if(session=="")session=Guid.NewGuid().ToString("N");
        string path,method;
        if(q.Mbps==0 && s.B("SupportsDirectPlay")){path=(item.Data.S("MediaType")=="Audio"?"/Audio/":"/Videos/")+E(item.Id)+"/stream?Static=true&MediaSourceId="+E(source.Id)+"&PlaySessionId="+E(session);method="DirectPlay";}
        else if(q.Mbps==0 && s.B("SupportsDirectStream")&&s.S("DirectStreamUrl")!=""){path=s.S("DirectStreamUrl");method="DirectStream";}
        else if(q.Mbps!=0 && s.S("TranscodingUrl")!=""){path=s.S("TranscodingUrl");path+=(path.Contains('?')?"&":"?")+"MaxWidth="+q.Width;method="Transcode";}
        else throw new InvalidOperationException("服务器不支持所选播放策略；原画模式不会静默转码");
        return new(Resolve(path),item.Id,source.Id,session,method,ticks,s);
    }
    public async Task Report(string suffix,Playback p,double seconds,bool paused) {await Send(HttpMethod.Post,"/Sessions/Playing"+suffix,new{p.ItemId,MediaSourceId=p.SourceId,PlaySessionId=p.SessionId,PlayMethod=p.Method,PositionTicks=(long)(Math.Max(0,seconds)*TimeSpan.TicksPerSecond),IsPaused=paused,CanSeek=true});}
    public string SubtitleUrl(Playback p,JsonElement track) {var u=track.S("DeliveryUrl");if(u!="")return Resolve(u);return Resolve("/Videos/"+E(p.ItemId)+"/"+E(p.SourceId)+"/Subtitles/"+track.N("Index")+"/Stream."+E(track.S("Codec")));}
    public async Task StopEncoding(Playback p) {if(p.Method=="Transcode")await Send(HttpMethod.Delete,"/Videos/ActiveEncodings?DeviceId="+E(DeviceId)+"&PlaySessionId="+E(p.SessionId));}
    public async Task Download(MediaItem item,StreamChoice source,string path,IProgress<long> progress,CancellationToken cancellation) {
        var url=Resolve((item.Data.S("MediaType")=="Audio"?"/Audio/":"/Videos/")+E(item.Id)+"/stream?Static=true&MediaSourceId="+E(source.Id));
        using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.TryAddWithoutValidation("X-Emby-Token",Token);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellation);if(!response.IsSuccessStatusCode)throw new InvalidOperationException("下载 HTTP "+(int)response.StatusCode);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromHours(8));await using var input=await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var output=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None,131072,true);
        var buffer=new byte[131072];long written=0;int n;
        while((n=await input.ReadAsync(buffer.AsMemory(),timeout.Token))>0){await output.WriteAsync(buffer.AsMemory(0,n),timeout.Token);written+=n;progress.Report(written);}
    }
    public void Dispose()=>http.Dispose();
}