using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
namespace EmbyPlayer;
public sealed class Account {
    public string Server { get; set; } = "";
    public string User { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Secret { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Token { get { try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Secret), null, DataProtectionScope.CurrentUser)); } catch { return ""; } } }
    public void SetToken(string token) => Secret = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
}
public sealed class Settings {
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EmbyPlayer");
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("N");
    public List<Account> Accounts { get; set; } = new();
    public int LastAccount { get; set; } = -1;
    public bool CheckUpdates { get; set; } = true;
    public int LogMode { get; set; }
    public string LogDirectory { get; set; } = "";
    public int Theme { get; set; }
    public int Mode { get; set; }
    public string MpvPath { get; set; } = "";
    public string PotPath { get; set; } = "";
    public string Font { get; set; } = "Microsoft YaHei";
    public double FontSize { get; set; } = 40;
    public string SubColor { get; set; } = "#FFFFFFFF";
    public double Border { get; set; } = 2;
    public double SubPosition { get; set; } = 95;
    public bool OverrideAss { get; set; }
    public string SubLanguages { get; set; } = "zh,chi,zho,en";
    public string AudioLanguages { get; set; } = "zh,chi,zho,en";
    public bool Passthrough { get; set; }
    public bool Exclusive { get; set; }
    public bool Hardware { get; set; } = true;
    public bool Sdr { get; set; }
    public bool AutoNext { get; set; } = true;
    public int Quality { get; set; }
    public int CustomMbps { get; set; } = 50;
    public int CustomWidth { get; set; } = 3840;
    public bool AutoReduceQuality { get; set; }
    public bool CacheOnDisk { get; set; }
    public string SubEncoding { get; set; } = "auto";
    public int CacheMiB { get; set; } = 256;
    public static Settings Load() { try { var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(Folder,"settings.json"))) ?? new(); s.Accounts??=new();s.Accounts.RemoveAll(a=>a==null);s.LastAccount=Math.Clamp(s.LastAccount,-1,s.Accounts.Count-1);s.MpvPath??="";s.PotPath??="";s.Font??="Microsoft YaHei";s.SubColor??="#FFFFFFFF";s.SubLanguages??="zh,chi,zho,en";s.AudioLanguages??="zh,chi,zho,en";s.SubEncoding??="auto";return s; } catch { return new(); } }
    public void Save() { Directory.CreateDirectory(Folder); var path=Path.Combine(Folder,"settings.json"); File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this)); File.Move(path+".tmp",path,true); }
}