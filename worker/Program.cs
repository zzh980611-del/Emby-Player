using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

internal static class Program {
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_create();
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_initialize(nint ctx);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_set_option_string(nint ctx,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.LPUTF8Str)]string value);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_command(nint ctx,nint args);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_get_property_string(nint ctx,[MarshalAs(UnmanagedType.LPUTF8Str)]string name);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_error_string(int code);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern nint mpv_wait_event(nint ctx,double timeout);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern void mpv_free(nint ptr);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern void mpv_terminate_destroy(nint ctx);
    [DllImport("mpv-2.dll",CallingConvention=CallingConvention.Cdecl)]static extern int mpv_request_log_messages(nint ctx,[MarshalAs(UnmanagedType.LPUTF8Str)]string level);
    static string Error(int code)=>Marshal.PtrToStringUTF8(mpv_error_string(code))??("mpv error "+code);
    static int Command(nint ctx,string[] args){
        var ptrs=new nint[args.Length+1];nint vector=0;
        try{for(int i=0;i<args.Length;i++)ptrs[i]=Marshal.StringToCoTaskMemUTF8(args[i]);vector=Marshal.AllocHGlobal(ptrs.Length*IntPtr.Size);Marshal.Copy(ptrs,0,vector,ptrs.Length);return mpv_command(ctx,vector);}
        finally{foreach(var ptr in ptrs)if(ptr!=0)Marshal.FreeCoTaskMem(ptr);if(vector!=0)Marshal.FreeHGlobal(vector);}
    }
    static int Main(string[] args){
        if(args.Length!=3||!long.TryParse(args[1],out var hwnd)||hwnd==0||!int.TryParse(args[2],out var parentPid)||!System.Text.RegularExpressions.Regex.IsMatch(args[0],@"^EmbyEngine-[a-f0-9]{32}$"))return 2;
        nint ctx=0;Task? eventPump=null;using var cancel=new CancellationTokenSource();
        try{
            NativeLibrary.SetDllImportResolver(typeof(Program).Assembly,(name,_,__)=>{
                if(name!="mpv-2.dll")return 0;
                foreach(var file in new[]{"mpv-2.dll","libmpv-2.dll"}){
                    var path=Path.Combine(AppContext.BaseDirectory,file);if(File.Exists(path)&&NativeLibrary.TryLoad(path,out var handle))return handle;
                }return 0;
            });
            using var parent=Process.GetProcessById(parentPid);
            _=Task.Run(()=>{try{parent.WaitForExit();Environment.Exit(0);}catch{}});
            using var pipe=new NamedPipeServerStream(args[0],PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using(var connect=new CancellationTokenSource(TimeSpan.FromSeconds(25)))pipe.WaitForConnectionAsync(connect.Token).GetAwaiter().GetResult();
            using var reader=new StreamReader(pipe,new UTF8Encoding(false));using var writer=new StreamWriter(pipe,new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
            Console.WriteLine("Worker IPC connected");
            while(true){
                string? line=reader.ReadLine();if(line==null)break;
                using var doc=JsonDocument.Parse(line);var request=doc.RootElement;var id=request.GetProperty("request_id").GetInt32();
                var command=request.GetProperty("command").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
                string error="success";string? data=null;bool quit=false;
                try{
                    if(command.Length==0)throw new InvalidOperationException("empty command");
                    if(command[0]=="configure"){
                        if(ctx!=0)throw new InvalidOperationException("already initialized");
                        ctx=mpv_create();if(ctx==0)throw new InvalidOperationException("mpv_create failed");
                        void Required(string k,string v){int result=mpv_set_option_string(ctx,k,v);if(result<0)throw new InvalidOperationException(k+": "+Error(result));}
                        Required("config","no");Required("wid",hwnd.ToString(System.Globalization.CultureInfo.InvariantCulture));Required("idle","yes");
                        Required("vo","gpu");Required("gpu-api","d3d11");Required("force-window","no");
                        if((command.Length-1)%2!=0)throw new InvalidOperationException("invalid configuration");
                        for(int i=1;i+1<command.Length;i+=2){
                            if(command[i] is "vo" or "gpu-api" or "wid" or "config" or "idle" or "force-window")continue;
                            int result=mpv_set_option_string(ctx,command[i],command[i+1]);
                            if(result<0)Console.WriteLine("Optional option rejected: "+command[i]+" ("+result+")");
                        }
                        int rc=mpv_initialize(ctx);if(rc<0)throw new InvalidOperationException("mpv_initialize: "+Error(rc));
                        mpv_request_log_messages(ctx,"warn");
                        var active=ctx;
                        eventPump=Task.Run(()=>{while(!cancel.IsCancellationRequested){var ev=mpv_wait_event(active,.1);if(ev!=0){int type=Marshal.ReadInt32(ev);if(type==1)break;if(type==5)Console.WriteLine("libmpv warning/error event");}}});
                        Console.WriteLine("libmpv initialized");
                    }else if(command[0]=="quit"){quit=true;}
                    else if(ctx==0)throw new InvalidOperationException("engine not initialized");
                    else if(command[0]=="get_property"&&command.Length==2){
                        var ptr=mpv_get_property_string(ctx,command[1]);if(ptr!=0){try{data=Marshal.PtrToStringUTF8(ptr);}finally{mpv_free(ptr);}}else error="property unavailable";
                    }else{int rc=Command(ctx,command);if(rc<0)error=Error(rc);}
                }catch(Exception ex){error=ex is InvalidOperationException?ex.Message:ex.GetType().Name;Console.WriteLine("Engine command failed: "+command.FirstOrDefault());}
                writer.WriteLine(JsonSerializer.Serialize(new{request_id=id,error,data}));
                if(quit)break;
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine("Engine startup failed: "+ex.GetType().Name+" HRESULT=0x"+ex.HResult.ToString("X8"));return 1;}
        finally{cancel.Cancel();try{eventPump?.GetAwaiter().GetResult();}catch{}if(ctx!=0)mpv_terminate_destroy(ctx);}
    }
}