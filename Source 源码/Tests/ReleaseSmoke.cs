using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;

// Start the real release entry point on the WPF dispatcher in a clean isolated test folder.
// No game process, Explorer, browser, Steam or write confirmations are invoked here.
internal static class ReleaseSmoke
{
    static void Assert(bool value,string message)
    {
        if(!value)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    static T Find<T>(Window w,string key) where T:class=>w.FindName(key) as T;
    static void Click(Window w,string key)
    {
        var button=Find<Button>(w,key);
        if(button==null || !button.IsEnabled)throw new Exception("Disabled "+key);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));w.UpdateLayout();
    }

    [STAThread] static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            Assert(dir.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase),"isolated launch");
            var source=Path.Combine(dir,"L4D2Desk.exe");
            var assembly=Assembly.LoadFrom(source);
            Assert(assembly.GetName().Version.ToString()=="0.15.1.0","expected product version");
            Assert(assembly.GetType("L4D2Desk.Verify")==null && assembly.GetType("L4D2Desk.PhaseThree")==null &&
                assembly.GetType("L4D2Desk.Journal").GetProperty("AfterStep",BindingFlags.NonPublic|BindingFlags.Static)==null,"no test hooks");
            Assert(assembly.GetManifestResourceNames().Contains("Shell.xaml"),"embedded UI");
            Assert(new[]{"DeskRender.x86","DeskRender.x64","DeskRender.test"}.All(assembly.GetManifestResourceNames().Contains),"three embedded renderer components");
            Assert(!Directory.Exists(Path.Combine(dir,"L4D2Desk-Data")),"clean portable folder");
            string failed="The release did not reach its ready state";
            bool clean=args.Length==1 && args[0]=="--clean";
            string isolated=Path.Combine(dir,"Fixture");
            if(clean)
            {
                Assert(!Directory.Exists(isolated) && !File.Exists(isolated),"fresh, isolated game path");
                Directory.CreateDirectory(Path.Combine(isolated,@"left4dead2\addons"));
                File.WriteAllText(Path.Combine(isolated,"left4dead2.exe"),"");
                File.WriteAllText(Path.Combine(isolated,@"left4dead2\gameinfo.txt"),"fixture");
            }
            bool quitting=false;
            int state=0;
            var clock=Stopwatch.StartNew();
            EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((target,e)=>{
                var window=target as Window;
                if(window==null)return;
                window.Opacity=0;window.ShowInTaskbar=false;
                if(clean && window.FindName("Root") is TextBox root)root.Text=isolated;
            }));
            var timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromMilliseconds(70)};
            timer.Tick+=delegate {
                if(quitting)return;
                Window main=Application.Current?.MainWindow;
                try
                {
                    if(clock.Elapsed.TotalSeconds>110)throw new Exception("startup timeout");
                    if(main==null || !main.IsLoaded)return;
                    if(clean && state==0)
                    {
                        if(!Find<Button>(main,"NavOutputs").IsEnabled || !Find<TextBox>(main,"Root").IsEnabled)return;
                        Assert(Find<TextBox>(main,"Root").Text==isolated && !Find<Button>(main,"Launch").IsEnabled,"clean isolated game scan");
                        Click(main,"NavRender");
                        Assert(Find<Grid>(main,"RenderPage").IsVisible && !Find<Button>(main,"RenderStart").IsEnabled,"render panel safe without an active installation");
                        if(!Find<Button>(main,"NavOutputs").IsVisible)Click(main,"NavMore");
                        Click(main,"NavOutputs");
                        Assert(Find<Grid>(main,"OutputsPage").IsVisible && Find<ListBox>(main,"OutputRows").Items.Count==0 &&
                            Find<Button>(main,"OutputSnapshot").IsEnabled && !Find<Button>(main,"OutputExport").IsEnabled,"generated files starts empty");
                        Click(main,"NavInstall");
                        Assert(Find<StackPanel>(main,"EmptySource").IsVisible,"external package library available");
                        Click(main,"NavDisk");state=1;return;
                    }
                    if(state==0)
                    {
                        var list=Find<ListBox>(main,"Items");
                        if(list==null || list.Items.Count==0 || !Find<Button>(main,"Import").IsEnabled)return;
                        Console.WriteLine("Data ready after "+clock.ElapsedMilliseconds+" ms");
                        Assert(list.Items.Count>0 && Find<Image>(main,"Cover").Source!=null,"automatic scan, listing and cover");
                        Assert(Find<TextBox>(main,"Root").Text.EndsWith("Left 4 Dead 2",StringComparison.OrdinalIgnoreCase),"Steam root");
                        Assert(Find<Button>(main,"Launch").IsEnabled,"launch control available, not clicked");
                        Click(main,"NavInstall");
                        Assert(Find<ListBox>(main,"SetupRows").Items.Count>=90 && Find<Button>(main,"SetupApply").IsEnabled,"Windows library and linked install UI");
                        Click(main,"NavOutputs");
                        Assert(Find<Grid>(main,"OutputsPage").IsVisible,"generated files in production");
                        Click(main,"NavSettings");
                        Assert(Find<ListBox>(main,"Configs").Items.Count>0,"gameplay configuration tab");
                        Click(main,"ConfigAdmins");
                        Assert(Find<Grid>(main,"AdminsPage").IsVisible && Find<TextBox>(main,"AdminInput").Text=="" && !Find<Button>(main,"ApplyAdmin").IsEnabled,"administrator tab does not auto-fill or grant on visit");
                        Click(main,"NavInspect");
                        Assert(Find<ListBox>(main,"Problems").Items.Count>0,"diagnostics tab");
                        Click(main,"NavDisk"); state=1;return;
                    }
                    if(clean&&state==2)
                    {
                        if(!Find<TextBox>(main,"Root").IsEnabled || Find<ProgressBar>(main,"Working").IsVisible)return;
                        Click(main,"NavInstall");
                        var query=Find<TextBox>(main,"SetupQuery");
                        var rows=Find<ListBox>(main,"SetupRows");
                        Assert(query.IsVisible&&rows.Items.Count==1&&Find<Button>(main,"SelectPackages").IsVisible&&
                            !Find<Button>(main,"SourceStart").IsVisible,"external plugin list replaces empty view");
                        Assert(!Find<Button>(main,"SetupApply").IsEnabled,"known package name alone does not allow installation");
                        query.Text="NoSuchPlugin_98113";main.UpdateLayout();
                        Assert(rows.Items.Count==0&&query.IsVisible&&Find<TextBlock>(main,"SetupEmpty").IsVisible,"empty search preserves filters");
                        query.Clear();main.UpdateLayout();
                        Assert(rows.Items.Count==1,"clearing search restores external plugin");
                        Click(main,"SelectPackages");Click(main,"SourceForget");state=3;return;
                    }
                    if(clean&&state==3)
                    {
                        if(!Find<TextBox>(main,"Root").IsEnabled || Find<ProgressBar>(main,"Working").IsVisible)return;
                        Click(main,"NavInstall");
                        Assert(Find<StackPanel>(main,"EmptySource").IsVisible&&Find<Button>(main,"SourceStart").IsEnabled&&
                            Find<Button>(main,"SourceSmx").IsVisible&&!Find<Button>(main,"SelectPackages").IsVisible&&
                            !Find<Border>(main,"SetupInventory").IsVisible,"disconnect restores a single empty panel");
                        Assert(Directory.GetFiles(isolated,"*",SearchOption.AllDirectories).Length==2&&
                            Directory.GetFiles(Path.Combine(dir,"JS-MODS"),"*",SearchOption.AllDirectories).Length==1,
                            "no source or game files changed during selection");
                        quitting=true;failed="";timer.Stop();main.Close();return;
                    }
                    if(state==1)
                    {
                        if(Find<ListBox>(main,"DiskRows").Items.Count==0)return;
                        Assert(Find<ListBox>(main,"DiskRows").Items.Count>0,"real dispatcher folder load");
                        Click(main,"NavPresets");
                        if(!clean)Assert(Find<ListBox>(main,"SceneRows").Items.Count>0,"template from current installation");
                        Click(main,"NavLibrary");
                        Click(main,"Reset");
                        string settings=Path.Combine(dir,"L4D2Desk-Data");
                        if(clean)
                        {
                            // A manually chosen directory is saved, unlike an automatically detected Steam library.
                            string prefs=Path.Combine(settings,"desktop.dat");
                            Assert(Directory.GetFileSystemEntries(settings).SequenceEqual(new[]{prefs}) &&
                                Encoding.UTF8.GetString(File.ReadAllBytes(prefs)).Contains(isolated),"only the selected test path preference was saved, no outputs index or backups");
                            Assert(Directory.GetFiles(isolated,"*",SearchOption.AllDirectories).Length==2 &&
                                Directory.GetDirectories(isolated,"*",SearchOption.AllDirectories).Length==2,"browsing did not create any game files or folders");
                            // Use an inert placeholder with the right directory name and a deliberately wrong digest.
                            var catalog=assembly.GetType("L4D2Desk.PluginCatalog");
                            const BindingFlags internalMember=BindingFlags.NonPublic|BindingFlags.Instance;
                            var specs=(System.Collections.IDictionary)catalog.GetField("ByNumber",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
                            var item=specs[82];
                            var id=(string)item.GetType().GetField("Id",internalMember).GetValue(item);
                            var modules=(System.Collections.Generic.IEnumerable<string>)item.GetType().GetProperty("Modules",internalMember).GetValue(item);
                            string file=Path.GetFullPath(Path.Combine(dir,"JS-MODS",id,modules.Single()));
                            Assert(file.StartsWith(Path.Combine(dir,"JS-MODS")+"\\",StringComparison.OrdinalIgnoreCase),"isolated source fixture");
                            Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,"inert test file");
                            Click(main,"NavInstall");Click(main,"SourceStart");
                            Find<TextBox>(main,"PackagePath").Text=Path.Combine(dir,"JS-MODS");
                            Click(main,"SourceApply");state=2;return;
                        }
                        else Assert(!Directory.Exists(settings),"browsing, including startup, left no application data or backups");
                        quitting=true;failed="";
                        timer.Stop();main.Close();
                    }
                }
                catch(Exception problem)
                {
                    failed=problem.ToString();quitting=true;timer.Stop();
                    if(main!=null)main.Close();else Application.Current?.Shutdown(1);
                }
            };
            timer.Start();
            int result=(int)assembly.EntryPoint.Invoke(null,null);
            if(result!=0 || failed!="")throw new Exception(failed+" exit="+result);
            Console.WriteLine("RELEASE SMOKE PASS");return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
