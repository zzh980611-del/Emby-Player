namespace EmbyPlayer;
internal static class AppVersion {
    public static Version Current=>typeof(AppVersion).Assembly.GetName().Version??new Version(1,0);
    public static string Display=>Current.ToString(2);
    public static Version Normalize(Version v)=>new(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
}