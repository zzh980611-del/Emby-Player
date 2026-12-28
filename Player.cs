using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace EmbyPlayer;

internal interface IPlayer : IAsyncDisposable {
    Task Command(params string[] args);
    Task<string> Get(string name);
    bool Exited {get;}
}
internal record Track(string Id,string Label) {public override string ToString()=>Label;}
internal static class PlayerOptions {
    public static string Num(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
    public static Dictionary<string,string> Build(Settings s)=>new() {
        ["vo"]="gpu-next",["gpu-api"]="d3d11",["hwdec"]=s.Hardware?"auto-safe":"no",
        ["idle"]="yes",["keep-open"]="yes",["cache"]="yes",["demuxer-max-bytes"]=Math.Clamp(s.CacheMiB,64,4096)+"MiB",
        ["sub-auto"]="fuzzy",["sub-codepage"]=s.SubEncoding,["slang"]=s.SubLanguages,["alang"]=s.AudioLanguages,["cache-on-disk"]=s.CacheOnDisk?"yes":"no",
        ["sub-font"]=s.Font,["sub-font-size"]=Num(s.FontSize),["sub-color"]=s.SubColor,
        ["sub-outline-size"]=Num(s.Border),["sub-pos"]=Num(s.SubPosition),["sub-ass-override"]=s.OverrideAss?"force":"yes",
        ["audio-spdif"]=s.Passthrough?"ac3,eac3,dts,dts-hd,truehd":"",
        ["audio-exclusive"]=s.Exclusive?"yes":"no",["ao"]="wasapi",
        ["target-colorspace-hint"]="auto",["target-trc"]=s.Sdr?"bt.1886":"auto",
        ["save-position-on-quit"]="no",["osc"]="no",["input-default-bindings"]="no"
    };
    public static double Number(string v)=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)&&double.IsFinite(n)?n:0;
    public static bool Yes(string v)=>v is "yes" or "true";
    public static async Task<Track[]> Tracks(IPlayer player,string type) {
        var list=new List<Track>();var count=(int)Math.Clamp(Number(await player.Get("track-list/count")),0,256);
        for(int i=0;i<count;i++) {
            var prefix="track-list/"+i+"/";
            if(await player.Get(prefix+"type")!=type)continue;
            var id=await player.Get(prefix+"id");var lang=await player.Get(prefix+"lang");var title=await player.Get(prefix+"title");var codec=await player.Get(prefix+"codec");
            if(id!="")list.Add(new(id,string.Join(" · ",new[]{id,lang,title,codec}.Where(x=>x!=""))));
        }return list.ToArray();
    }
}
internal sealed class NativePlayer : IPlayer {
    [DllImport("user32.dll",EntryPoint="CreateWindowExW",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll")]static extern bool MoveWindow(nint hwnd,int x,int y,int w,int h,bool repaint);
    [DllImport("user32.dll")]static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindow(nint hwnd,int cmd);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_create();
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_initialize(nint ctx);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_set_option_string(nint ctx,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.LPUTF8Str)]string value);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_command(nint ctx,nint args);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_get_property_string(nint ctx,[MarshalAs(UnmanagedType.LPUTF8Str)]string name);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_error_string(int code);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern void mpv_free(nint p);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern void mpv_terminate_destroy(nint ctx);
    nint hwnd,ctx;
    static NativePlayer() {
        NativeLibrary.SetDllImportResolver(typeof(NativePlayer).Assembly,(name,assembly,search)=>{
            if(name!="mpv-2.dll")return 0;
            foreach(var file in new[]{"mpv-2.dll","libmpv-2.dll",Path.Combine("mpv","mpv-2.dll"),Path.Combine("mpv","libmpv-2.dll")}) {
                var path=Path.Combine(AppContext.BaseDirectory,file);if(File.Exists(path)&&NativeLibrary.TryLoad(path,out var h))return h;
            }return 0;
        });
    }
    static void Check(int code){if(code<0)throw new InvalidOperationException("mpv: "+Marshal.PtrToStringUTF8(mpv_error_string(code)));}
    public NativePlayer(nint parent,Settings settings) {
        try{
            hwnd=CreateWindowExW(0,"STATIC","",0x50000000,0,0,1,1,parent,0,0,0);
            if(hwnd==0)throw new InvalidOperationException("无法创建内置视频窗口");
            ctx=mpv_create();if(ctx==0)throw new InvalidOperationException("无法创建 mpv");
            Check(mpv_set_option_string(ctx,"wid",hwnd.ToInt64().ToString(CultureInfo.InvariantCulture)));
            Check(mpv_set_option_string(ctx,"config","no"));
            foreach(var (key,value) in PlayerOptions.Build(settings))Check(mpv_set_option_string(ctx,key,value));
            Check(mpv_initialize(ctx));
        }catch{DisposeCore();throw;}
    }
    public bool Exited=>ctx==0;
    public void Resize(int x,int y,int w,int h){if(hwnd!=0)MoveWindow(hwnd,x,y,Math.Max(1,w),Math.Max(1,h),true);}
    public void Visible(bool show){if(hwnd!=0)ShowWindow(hwnd,show?5:0);}
    public Task Command(params string[] args) {
        if(ctx==0)throw new ObjectDisposedException(nameof(NativePlayer));
        var ptrs=new nint[args.Length+1];nint array=0;
        try{
            for(int i=0;i<args.Length;i++)ptrs[i]=Marshal.StringToCoTaskMemUTF8(args[i]);
            array=Marshal.AllocHGlobal(ptrs.Length*IntPtr.Size);Marshal.Copy(ptrs,0,array,ptrs.Length);Check(mpv_command(ctx,array));return Task.CompletedTask;
        }finally{foreach(var p in ptrs)if(p!=0)Marshal.FreeCoTaskMem(p);if(array!=0)Marshal.FreeHGlobal(array);}
    }
    public Task<string> Get(string name){if(ctx==0)return Task.FromResult("");var p=mpv_get_property_string(ctx,name);if(p==0)return Task.FromResult("");try{return Task.FromResult(Marshal.PtrToStringUTF8(p)??"");}finally{mpv_free(p);}}
    void DisposeCore(){if(ctx!=0){mpv_terminate_destroy(ctx);ctx=0;}if(hwnd!=0){DestroyWindow(hwnd);hwnd=0;}}
    public ValueTask DisposeAsync(){DisposeCore();return ValueTask.CompletedTask;}
}
internal sealed class ExternalMpv : IPlayer {
    readonly Process process;
    readonly NamedPipeClientStream pipe;
    readonly StreamReader reader;
    readonly StreamWriter writer;
    readonly SemaphoreSlim gate=new(1,1);
    int request;
    ExternalMpv(Process p,NamedPipeClientStream stream){process=p;pipe=stream;reader=new(stream,Encoding.UTF8,false,4096,true);writer=new(stream,new UTF8Encoding(false),4096,true){AutoFlush=true,NewLine="\n"};}
    public static async Task<ExternalMpv> Start(string exe,Settings settings,nint host=default) {
        if(!File.Exists(exe))throw new FileNotFoundException("请选择独立 mpv.exe");
        string name="EmbyPlayer-"+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Path.GetFullPath(exe))!,RedirectStandardError=true,RedirectStandardOutput=true};
        // Start idle with only essential arguments; negotiate optional settings after IPC connects.
        info.ArgumentList.Add("--no-config");
        info.ArgumentList.Add("--idle=yes");
        info.ArgumentList.Add("--force-window=no");
        info.ArgumentList.Add("--input-ipc-server="+@"\\.\pipe\"+name);
        info.ArgumentList.Add("--no-terminal");
        if(host!=0){
            info.ArgumentList.Add("--wid="+host.ToInt64().ToString(CultureInfo.InvariantCulture));
            info.ArgumentList.Add("--vo=gpu");info.ArgumentList.Add("--gpu-api=d3d11");
        }
        string? smokeLog=null;
        if(StartupLog.SmokeMode){
            smokeLog=Path.Combine(Path.GetDirectoryName(StartupLog.PathName)!,"mpv-smoke-"+name+".log");
            info.ArgumentList.Add("--log-file="+smokeLog);
            info.ArgumentList.Add("--msg-level=all=v");
        }
        var p=Process.Start(info)??throw new InvalidOperationException("mpv 启动失败");
        p.ErrorDataReceived+=(_,e)=>{if(e.Data!=null&&(e.Data.Contains("error",StringComparison.OrdinalIgnoreCase)||e.Data.Contains("failed",StringComparison.OrdinalIgnoreCase)))StartupLog.Playback("mpv stderr reported an error (details withheld)");};
        p.OutputDataReceived+=(_,e)=>{};
        p.BeginErrorReadLine();p.BeginOutputReadLine();
        var stream=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        ExternalMpv? engine=null;
        try{
            var deadline=Stopwatch.StartNew();
            while(!stream.IsConnected){
                if(p.HasExited)throw new InvalidOperationException("mpv 在建立 IPC 前退出，退出码 "+p.ExitCode);
                if(deadline.Elapsed>TimeSpan.FromSeconds(20))throw new TimeoutException("mpv IPC 连接超过 20 秒");
                try{await stream.ConnectAsync(500);}catch(TimeoutException){}
            }
            engine=new(p,stream);
            StartupLog.Playback("IPC connected; mpv version "+await engine.Get("mpv-version"));
            var options=PlayerOptions.Build(settings);
            if(host!=0){options["vo"]="gpu";options["gpu-api"]="d3d11";options["osc"]="no";}
            // Nonessential options vary between mpv builds.
            foreach(var (key,value) in options){
                if(key=="idle"||(host!=0&&key is ("vo" or "gpu-api"))||(host==0&&key is ("osc" or "input-default-bindings")))continue;
                if(key=="audio-spdif"&&value=="")continue;
                if(key=="target-trc"&&value=="auto")continue;
                try{await engine.Command("set","options/"+key,value);}
                catch(InvalidOperationException){StartupLog.Playback("Unsupported optional mpv setting: "+key);}
            }
            return engine;
        }catch(Exception ex){
            StartupLog.Error("mpv startup/IPC",ex);
            if(engine!=null)try{await engine.DisposeAsync();}catch{}
            else{stream.Dispose();try{if(!p.HasExited)p.Kill();}catch{}p.Dispose();}
            if(smokeLog!=null)try{if(File.Exists(smokeLog))StartupLog.Write("Local fixture mpv startup log:\n"+File.ReadAllText(smokeLog));}catch{}
            throw;
        }
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);
    public static async Task<ExternalMpv> StartWorker(nint host,Settings settings){
        var exe=Path.Combine(AppContext.BaseDirectory,"engine","EmbyPlayer.Engine.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("缺少内置播放器工作进程");
        var name="EmbyEngine-"+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)!,RedirectStandardOutput=true,RedirectStandardError=true};
        info.ArgumentList.Add(name);info.ArgumentList.Add(host.ToInt64().ToString(CultureInfo.InvariantCulture));info.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        var p=Process.Start(info)??throw new InvalidOperationException("无法启动内置解码进程");
        p.OutputDataReceived+=(_,e)=>{if(e.Data!=null)StartupLog.Playback("worker: "+e.Data);};
        p.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)StartupLog.Playback("worker: "+e.Data);};
        p.BeginOutputReadLine();p.BeginErrorReadLine();
        var stream=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        ExternalMpv? engine=null;
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var connecting=stream.ConnectAsync(timeout.Token);
            var exited=p.WaitForExitAsync(timeout.Token);
            if(await Task.WhenAny(connecting,exited)!=connecting){timeout.Cancel();throw new InvalidOperationException("内置解码进程在连接前退出或超时");}
            await connecting;
            if(!GetNamedPipeServerProcessId(stream.SafePipeHandle,out var server)||server!=(uint)p.Id)throw new InvalidOperationException("内置播放器管道验证失败");
            engine=new(p,stream);
            var config=new List<string>{"configure"};
            foreach(var (key,value) in PlayerOptions.Build(settings)){
                if(key=="audio-spdif"&&value=="")continue;
                if(key=="target-trc"&&value=="auto")continue;
                config.Add(key);config.Add(value);
            }
            try{await engine.Command(config.ToArray());}
            catch(InvalidOperationException ex){StartupLog.Playback("Initialization response: "+ex.Message);throw;}
            StartupLog.Playback("Worker initialized");
            return engine;
        }catch(Exception ex){
            StartupLog.Error("Embedded worker",ex);
            if(engine!=null)try{await engine.DisposeAsync();}catch{}
            else{stream.Dispose();try{if(!p.HasExited)p.Kill();}catch{}p.Dispose();}
            throw;
        }
    }
    public int ProcessId=>process.Id;
    public bool Exited {get{try{return process.HasExited;}catch{return true;}}}
    async Task<JsonElement> Request(string[] command) {
        await gate.WaitAsync();
        try{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(command[0]=="configure"?20:5));var id=++request;
            var line=JsonSerializer.Serialize(new{command,request_id=id});
            await writer.WriteLineAsync(line.AsMemory(),timeout.Token);
            while(true){var response=await reader.ReadLineAsync(timeout.Token)??throw new IOException("mpv IPC 已关闭");using var doc=JsonDocument.Parse(response);var root=doc.RootElement;if(root.N("request_id")!=id)continue;if(root.S("error")!="success")throw new InvalidOperationException("mpv IPC: "+root.S("error"));var data=root.P("data");return data.ValueKind==JsonValueKind.Undefined?default:data.Clone();}
        }finally{gate.Release();}
    }
    public async Task Command(params string[] args)=>_=await Request(args);
    public async Task<string> Get(string name){try{var v=await Request(new[]{"get_property",name});return v.ValueKind switch{JsonValueKind.String=>v.GetString()??"",JsonValueKind.True=>"yes",JsonValueKind.False=>"no",JsonValueKind.Number=>v.GetRawText(),_=>""};}catch(InvalidOperationException){return "";}}
    public async ValueTask DisposeAsync(){try{if(!Exited){await Command("quit");}}catch{}try{if(!Exited)process.Kill();}catch{}try{writer.Dispose();}catch{}try{reader.Dispose();}catch{}pipe.Dispose();process.Dispose();}
}
internal readonly record struct VideoBounds(int X,int Y,int Width,int Height);
internal sealed class EmbeddedPlayer : IPlayer {
    [StructLayout(LayoutKind.Sequential)]struct RECT {public int Left,Top,Right,Bottom;public int Width=>Right-Left;public int Height=>Bottom-Top;}
    [DllImport("user32.dll",EntryPoint="CreateWindowExW",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(nint hwnd,nint insertAfter,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")]static extern bool GetClientRect(nint hwnd,out RECT rect);
    [DllImport("user32.dll")]static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]static extern bool RedrawWindow(nint hwnd,nint updateRect,nint updateRegion,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindow(nint hwnd,int cmd);
    const uint NoActivate=0x10,NoZOrder=0x4,AsyncPosition=0x4000,Show=0x40;
    readonly ExternalMpv engine;
    nint host;
    VideoBounds? lastBounds;
    bool visible=true,firstVideoSync;
    EmbeddedPlayer(nint hwnd,ExternalMpv process,VideoBounds bounds){host=hwnd;engine=process;lastBounds=bounds;}
    public static async Task<EmbeddedPlayer> Start(nint parent,Settings settings,VideoBounds bounds){
        if(bounds.Width<16||bounds.Height<16)throw new InvalidOperationException("视频区域尚未完成布局");
        StartupLog.Playback($"Create visible embedded HWND: {bounds.Width}x{bounds.Height}");
        // Start with the real measured client area. mpv reads its parent's client rect
        // when it creates its own renderer HWND; a 4x4 hidden parent is not sufficient.
        var hwnd=CreateWindowExW(0,"STATIC","",0x56000000,bounds.X,bounds.Y,bounds.Width,bounds.Height,parent,0,0,0);
        if(hwnd==0)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try{
            if(!SetWindowPos(hwnd,0,bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|Show))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            StartupLog.Playback("Start isolated libmpv worker");
            var engine=await ExternalMpv.StartWorker(hwnd,settings);
            StartupLog.Playback("IPC connected");
            return new(hwnd,engine,bounds);
        }catch{DestroyWindow(hwnd);throw;}
    }
    public bool Exited=>engine.Exited;
    public Task Command(params string[] args)=>engine.Command(args);
    public Task<string> Get(string name)=>engine.Get(name);
    nint VideoChild(){
        if(host==0)return 0;
        // This dedicated parent has no app controls. Only touch the renderer child
        // belonging to our own worker, not arbitrary windows from other processes.
        for(var child=GetWindow(host,5);child!=0;child=GetWindow(child,2)){
            GetWindowThreadProcessId(child,out var pid);
            if(pid==(uint)engine.ProcessId)return child;
        }
        return 0;
    }
    public void Resize(VideoBounds bounds,bool refresh=false){
        if(host==0||bounds.Width<16||bounds.Height<16)return;
        if(lastBounds!=bounds){
            if(SetWindowPos(host,0,bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|NoZOrder))lastBounds=bounds;
        }
        // Cross-process parent resize events can arrive late. Compare the actual
        // renderer HWND's client dimensions and repair a stale child directly.
        var child=VideoChild();
        if(child!=0&&GetClientRect(host,out var parentRect)&&GetClientRect(child,out var childRect)){
            if(childRect.Width!=parentRect.Width||childRect.Height!=parentRect.Height)
                SetWindowPos(child,0,0,0,parentRect.Width,parentRect.Height,NoActivate|NoZOrder|AsyncPosition);
            if(refresh&&visible){
                SetWindowPos(host,0,bounds.X,bounds.Y,bounds.Width,bounds.Height,NoActivate|Show);
                RedrawWindow(child,0,0,0x81);
            }
        }
    }
    public bool VerifySurface(VideoBounds bounds){
        if(!visible||host==0||!IsWindowVisible(host)||!GetClientRect(host,out var rect))return false;
        if(Math.Abs(rect.Width-bounds.Width)>1||Math.Abs(rect.Height-bounds.Height)>1)return false;
        var child=VideoChild();
        return child!=0&&IsWindowVisible(child)&&GetClientRect(child,out var r)&&
            Math.Abs(r.Width-rect.Width)<=1&&Math.Abs(r.Height-rect.Height)<=1;
    }
    public void SyncFirstVideo(VideoBounds bounds){
        if(firstVideoSync)return;
        Resize(bounds,true);
        if(VerifySurface(bounds)){firstVideoSync=true;StartupLog.Playback($"Embedded video surface ready: {bounds.Width}x{bounds.Height}");}
    }
    public void ResetVideoSync()=>firstVideoSync=false;
    public void Visible(bool show){
        if(host==0||visible==show)return;
        visible=show;ShowWindow(host,show?8:0);
        if(show){firstVideoSync=false;if(lastBounds is VideoBounds b)Resize(b,true);}
    }
    public async ValueTask DisposeAsync(){try{await engine.DisposeAsync();}finally{if(host!=0){DestroyWindow(host);host=0;}}}
}
internal static class Disc {
    public static string Resolve(string path) {
        if(File.Exists(path)&&Path.GetExtension(path).Equals(".iso",StringComparison.OrdinalIgnoreCase))return path;
        if(File.Exists(path)&&Path.GetFileName(path).Equals("index.bdmv",StringComparison.OrdinalIgnoreCase))path=Path.GetDirectoryName(path)!;
        if(Directory.Exists(path)){
            if(Directory.Exists(Path.Combine(path,"BDMV")))return path;
            if(Path.GetFileName(path).Equals("BDMV",StringComparison.OrdinalIgnoreCase))return Path.GetDirectoryName(path)!;
        }
        throw new ArgumentException("请选择未加密 ISO 或包含 BDMV 的蓝光目录");
    }
}
