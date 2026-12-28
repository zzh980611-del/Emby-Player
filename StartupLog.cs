namespace EmbyPlayer;
internal static class StartupLog {
    static readonly object Gate=new();
    public static string PathName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EmbyPlayer","logs","startup.log");
    public static bool SmokeMode=>!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EMBY_PLAYER_SMOKE_READY"));
    public static void Write(string message){
        try{lock(Gate){Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);if(File.Exists(PathName)&&new FileInfo(PathName).Length>1024*1024)File.Move(PathName,PathName+".old",true);File.AppendAllText(PathName,DateTimeOffset.Now.ToString("o")+" "+message+Environment.NewLine);}}catch{}
    }
    public static void Error(string stage,Exception ex){
        // Avoid serializing exception messages which may contain server URLs or credentials.
        Write(stage+": "+ex.GetType().FullName+" HRESULT=0x"+ex.HResult.ToString("X8")+"\n"+ex.StackTrace);
        if(ex.InnerException!=null)Write("Inner: "+ex.InnerException.GetType().FullName+" HRESULT=0x"+ex.InnerException.HResult.ToString("X8"));
    }
    public static void MarkReady(){try{var file=Environment.GetEnvironmentVariable("EMBY_PLAYER_SMOKE_READY");if(!string.IsNullOrWhiteSpace(file))File.WriteAllText(file,"ready");}catch{}}
}