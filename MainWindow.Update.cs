using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
namespace EmbyPlayer;
public sealed partial class MainWindow {
    async Task CheckUpdate(bool manual){
        using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(20)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("EmbyPlayer/"+AppVersion.Display);
        using var response=await http.GetAsync("https://api.github.com/repos/zzh980611-del/Emby-Player/releases/latest");
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound){if(manual)status.Text="暂无正式发行版";return;}
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var release=doc.RootElement;
        if(release.B("draft")||release.B("prerelease"))return;
        var tag=release.S("tag_name");
        if(!Version.TryParse(tag.TrimStart('v'),out var latest)){if(manual)status.Text="无法识别正式版本号";return;}
        var current=AppVersion.Current;
        if(AppVersion.Normalize(latest)<=AppVersion.Normalize(current)){if(manual)status.Text="已是最新版本";return;}
        if(!manual){if(!closing&&player==null&&pot==null&&!busy)status.Text="发现新版 "+tag+"，可在设置中检查更新。";return;}
        var arch=RuntimeInformation.ProcessArchitecture==Architecture.X86?"x86":"x64";
        var portable=File.Exists(Path.Combine(AppContext.BaseDirectory,"portable.marker"));
        var name=portable?$"EmbyPlayer-Portable-{arch}.zip":$"EmbyPlayer-Setup-{arch}.exe";
        var assets=release.A("assets");
        string Url(string file){
            var a=assets.FirstOrDefault(x=>x.S("name")==file);
            var url=a.ValueKind==JsonValueKind.Object?a.S("browser_download_url"):"";
            if(!url.StartsWith("https://github.com/zzh980611-del/Emby-Player/releases/download/",StringComparison.Ordinal))throw new InvalidOperationException("缺少可信发行文件："+file);
            return url;
        }
        var dialog=new ContentDialog{XamlRoot=root.XamlRoot,Title="发现新版本 "+tag,Content=Text("当前版本："+AppVersion.Display+"\n"+name+"\n"+release.S("body")),PrimaryButtonText="下载更新",CloseButtonText="稍后"};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        var sums=await http.GetStringAsync(Url("SHA256SUMS.txt"));
        var expected=sums.Split('\n').Select(x=>x.Trim().Split(' ',StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(x=>x.Length==2&&x[1]==name)?[0];
        if(expected==null||expected.Length!=64||!expected.All(Uri.IsHexDigit))throw new InvalidOperationException("缺少有效 SHA256");
        var folder=Path.Combine(Settings.Folder,"updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var file=Path.Combine(folder,name);
        using(var download=await http.GetAsync(Url(name),HttpCompletionOption.ResponseHeadersRead)){
            download.EnsureSuccessStatusCode();
            await using var input=await download.Content.ReadAsStreamAsync();
            await using var output=File.Create(file);
            var buffer=new byte[131072];long count=0;int n;
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(30));
            while((n=await input.ReadAsync(buffer.AsMemory(),timeout.Token))>0){await output.WriteAsync(buffer.AsMemory(0,n),timeout.Token);count+=n;status.Text=$"下载更新 {count/1048576.0:0.0} MiB";}
        }
        await using(var stream=File.OpenRead(file)){if(!Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase)){File.Delete(file);throw new InvalidOperationException("更新包校验失败");}}
        if(portable){
            status.Text="便携更新包已验证，请解压到新目录后运行";
            Process.Start(new ProcessStartInfo("explorer.exe"){ArgumentList={folder},UseShellExecute=false});
            return;
        }
        await StopPlayback();Save();
        Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
        Close();
    }
}
