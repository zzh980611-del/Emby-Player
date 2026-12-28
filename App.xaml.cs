using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
namespace EmbyPlayer;
public partial class App : Application {
    Window? window;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="MessageBoxW",ExactSpelling=true)]
    static extern int MessageBox(nint hwnd,string text,string caption,uint type);
    public App() {
        StartupLog.Write("Application constructor");
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>{if(e.ExceptionObject is Exception ex)StartupLog.Error("AppDomain unhandled",ex);};
        TaskScheduler.UnobservedTaskException+=(_,e)=>StartupLog.Error("Unobserved task",e.Exception);
        UnhandledException+=(_,e)=>StartupLog.Error("XAML unhandled",e.Exception);
        try{InitializeComponent();StartupLog.Write("Application resources ready");}
        catch(Exception ex){StartupLog.Error("InitializeComponent",ex);if(!StartupLog.SmokeMode)MessageBox(0,"应用资源加载失败。日志："+StartupLog.PathName,"Emby Player",0x10);throw;}
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args) {
        StartupLog.Write("OnLaunched");
        try{
            window=new MainWindow();window.Activate();StartupLog.Write("Window activated");
        }catch(Exception ex){
            StartupLog.Error("Main window startup",ex);
            if(StartupLog.SmokeMode){Environment.Exit(1);return;}
            try{
                window=new Window{Title="Emby Player — 启动诊断"};
                var panel=new StackPanel{Spacing=12,Margin=new Thickness(24)};
                panel.Children.Add(new TextBlock{Text="启动失败",FontSize=28});
                panel.Children.Add(new TextBlock{Text="请将启动日志提供给开发者，以定位错误。",TextWrapping=TextWrapping.Wrap});
                panel.Children.Add(new TextBlock{Text=ex.GetType().Name+" / 0x"+ex.HResult.ToString("X8")+"\n"+StartupLog.PathName,TextWrapping=TextWrapping.Wrap});
                window.Content=panel;window.Activate();
            }catch(Exception recovery){StartupLog.Error("Recovery window",recovery);MessageBox(0,"启动失败。日志："+StartupLog.PathName,"Emby Player",0x10);}
        }
    }
}