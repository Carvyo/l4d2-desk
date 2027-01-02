#if VERIFICATION
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        internal void CheckLaunchChoices(ScanResult a,ScanResult b)
        {
            void Click(string name,bool? selected=null)
            {
                var field=Get<System.Windows.Controls.Primitives.ButtonBase>(name);
                if(selected.HasValue)((CheckBox)field).IsChecked=selected;
                field.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent,field));
            }
            Display(a,0);OpenPage("Presets");
            var opts=Path.GetDirectoryName(Journal.Store(a.Root));
            SessionChecks.Check(!RememberChoices&&!ExpandPool&&(!Directory.Exists(opts)||!Directory.GetFiles(opts,"launch-*.txt").Any()),
                "opening presets leaves portable settings untouched");
            SessionChecks.Check(!managedRoute&&Text("LaunchLabel").Text.Contains("Steam")&&selectedMap==null&&
                (!Directory.Exists(opts)||!Directory.GetFiles(opts,"route-*.txt").Any()),"first launch stays on Steam without writing a route");
            Click("LaunchMode");Click("PickDesk");
            string routeFile=Directory.GetFiles(opts,"route-*.txt").Single();
            SessionChecks.Check(managedRoute&&!launcherOpen&&new Preferences.LaunchRoute(a.Root).Managed&&!RememberChoices&&
                File.ReadAllText(routeFile)=="L4D2Desk.Route.1\ndesk","Desk selection persists immediately with no renderer preset, map or command");
            Box("RenderBackend").SelectedIndex=2;
            Click("OpenCrowdPreset");
            SessionChecks.Check(page=="Render"&&!UseStock&&!quickRunning&&ExpandPool&&!renderWorker&&Text("RenderHeading").Text.Contains("大尸潮"),
                "built-in preset leads to 64-bit renderer without launching the game or a test");
            ResetRunChoices(0);
            SessionChecks.Check(!ExpandPool&&!RememberChoices,"default is still a single session");
            Box("RenderBackend").SelectedIndex=1;
            Click("OpenCrowdPreset");Click("RememberRender",true);Click("RenderTexture",true);
            var saved=new Preferences.LaunchOptions(a.Root);
            var file=Directory.GetFiles(opts,"launch-*.txt").Single();
            SessionChecks.Check(ChoicesSaved&&saved.Enabled&&saved.Backend==1&&saved.Pool&&saved.Texture&&
                File.ReadAllText(file)=="L4D2Desk.Launch.1\n111","remember Vulkan and switches only, never a map, test, path or script");
            ResetRunChoices(0);
            SessionChecks.Check(ExpandPool&&UseTexture,"opted-in choices survive the end of a session");
            Display(b,0);
            SessionChecks.Check(!managedRoute&&!RememberChoices&&!ExpandPool&&!UseTexture&&!UseVulkan&&!quickRunning,"saved options never carry into another game");
            Display(a,0);
            SessionChecks.Check(managedRoute&&RememberChoices&&ExpandPool&&UseTexture&&UseVulkan&&!quickRunning,
                "return to the original game restores just its saved settings");
            Box("RenderBackend").SelectedIndex=2;
            SessionChecks.Check(!new Preferences.LaunchOptions(a.Root).Texture&& !UseTexture,"native mode never persists HD");
            Click("RememberRender",false);
            SessionChecks.Check(!ChoicesSaved&&!new Preferences.LaunchOptions(a.Root).Enabled,"forget the preset without changing the game");
            SessionChecks.Check(new Preferences.LaunchRoute(a.Root).Managed,"forgetting renderer details keeps the sidebar route");
            Click("LaunchMode");Click("PickSteam");
            SessionChecks.Check(!managedRoute&&!new Preferences.LaunchRoute(a.Root).Managed&&
                File.ReadAllText(routeFile)=="L4D2Desk.Route.1\nsteam","explicit Steam selection also persists");
            File.WriteAllText(routeFile,"future route");
            File.WriteAllText(file,"future version");
            Display(b,0);Display(a,0);
            Click("RememberRender",true);
            SessionChecks.Check(!RememberChoices&&!ExpandPool&&!UseTexture&&File.ReadAllText(file)=="future version",
                "unrecognized launch settings are neither loaded nor overwritten");
            Click("LaunchMode");Click("PickDesk");
            SessionChecks.Check(managedRoute&&!new Preferences.LaunchRoute(a.Root).Managed&&File.ReadAllText(routeFile)=="future route",
                "unknown route settings are preserved, selection applies only to this window");
            File.Delete(routeFile);File.Delete(file);
            Window.Close();
        }
        internal void CheckRenderGeneration(ScanResult a,ScanResult b)
        {
            Display(a,0);
            var epoch=BeginRenderTask();
            SessionChecks.Check(FinishRenderTask(epoch,a.Root),"accept result in original game");
            epoch=BeginRenderTask();
            Display(b,0);
            SessionChecks.Check(!FinishRenderTask(epoch,a.Root),"reject result after switching installations");
            epoch=BeginRenderTask();
            Display(a,0);Display(b,0);
            SessionChecks.Check(!FinishRenderTask(epoch,b.Root),"reject stale result after switching away and back");
            epoch=BeginRenderTask();
            root.Text=a.Root;root.Text=b.Root;
            SessionChecks.Check(!FinishRenderTask(epoch,b.Root),"reject result after editing and resetting the path");
            epoch=BeginRenderTask();
            Display(b,0);
            SessionChecks.Check(!FinishRenderTask(epoch,b.Root),"reject result from an older scan of the same path");
            epoch=BeginRenderTask();
            Window.Close();
            SessionChecks.Check(!FinishRenderTask(epoch,b.Root),"closed window never receives a late completion");
        }
    }
    internal static class SessionChecks
    {
        static int checks;
        internal static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name);checks++;
        }
        static string PathToSelf=>System.Reflection.Assembly.GetExecutingAssembly().Location;
        static Process Child(string args,bool inherit=false,bool both=false)
        {
            return Process.Start(new ProcessStartInfo(PathToSelf,args) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=!inherit,RedirectStandardOutput=both,
                RedirectStandardInput=inherit
            });
        }
        static int Writer(string[] args)
        {
            using(var ready=EventWaitHandle.OpenExisting(args[1]+"-ready"))
            using(var release=EventWaitHandle.OpenExisting(args[1]+"-release"))
            using(var done=EventWaitHandle.OpenExisting(args[1]+"-done"))
            {
                if(args[0]=="--hold")
                {
                    Console.Error.WriteLine("inherited diagnostic pipe");
                    ready.Set();
                    release.WaitOne(12000);done.Set();
                    return 0;
                }
                using(var child=Child("--hold "+args[1],true))
                {
                    if(!ready.WaitOne(6000))return 55;
                    Console.Error.WriteLine(new string('x',180000));
                    int code=int.Parse(args[2]);
                    if(code==-1){Console.Out.Write(new string('o',180000)+" PASS probe");return 0;}
                    string message="L4D2Desk.Worker/1 "+Convert.ToBase64String(Encoding.UTF8.GetBytes("诊断 ✓"));
                    if(code==RenderBridge.ScriptFailed)Console.Error.Write(message); // valid final line without a newline
                    else
                    {
                        Console.Error.WriteLine(message);
                        Console.Error.WriteLine("L4D2Desk.Worker/1 %");
                    }
                    return code;
                }
            }
        }
        static void CheckExit(int code)
        {
            string key="Local\\DeskFixture-"+Guid.NewGuid().ToString("N");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,key+"-ready"))
            using(var release=new EventWaitHandle(false,EventResetMode.ManualReset,key+"-release"))
            using(var done=new EventWaitHandle(false,EventResetMode.ManualReset,key+"-done"))
            {
                try
                {
                    using(var p=Child("--writer "+key+" "+code,false,code==-1))
                    {
                        Check(ready.WaitOne(6000),"independent child started");
                        var started=Stopwatch.StartNew();
                        string result;
                        var handle=((FileStream)p.StandardError.BaseStream).SafeFileHandle;
                        if(code==-1)
                        {
                            var output=((FileStream)p.StandardOutput.BaseStream).SafeFileHandle;
                            string report=RenderBridge.ReadProbe(p,out result);
                            Check(p.ExitCode==0&&!done.WaitOne(0)&&started.ElapsedMilliseconds<5000,
                                "self-test does not wait for inherited stdout or stderr");
                            Check(handle.IsClosed&&output.IsClosed&&report.EndsWith(" PASS probe")&&result.Length==8192,
                                "both probe pipes drained and released, diagnostics bounded");
                            return;
                        }
                        int actual=RenderBridge.WaitForWorker(p,out result);
                        Check(handle.IsClosed,"read end closed even though a descendant still owns stderr, status "+code);
                        Check(actual==code&&p.HasExited&&!done.WaitOne(0)&&started.ElapsedMilliseconds<5000,
                            "worker exit detected with a live inherited stderr handle, status "+code);
                        Check(result==(code==0?"":"诊断 ✓"),"bounded diagnostics after a 180 KB line, status "+code);
                    }
                }
                finally
                {
                    release.Set();
                    if(!done.WaitOne(6000))throw new Exception("Fixture child did not exit");
                }
            }
        }
        static ScanResult Scan(string path)
        {
            Directory.CreateDirectory(Path.Combine(path,"left4dead2"));
            File.WriteAllText(Path.Combine(path,"left4dead2.exe"),"fixture");
            File.WriteAllText(Path.Combine(path,@"left4dead2\gameinfo.txt"),"fixture");
            return Library.Scan(path,s=>{},CancellationToken.None);
        }
        static void LiveFailure(string root,string other)
        {
            var book=new FlightBook(root);
            var plan=HordePlan.Decode("horde-3-780-0");
            using(var process=Process.GetCurrentProcess())
            {
                var sample=new RenderSample{Game=process.Id,Plan=plan};
                var start=process.StartTime.ToUniversalTime().AddSeconds(-1);
                var run=new Flight{Start=start,End=start,Pid=process.Id,Backend=1,Plan=plan,Pool=2,Stack=2,ScriptFailure=1};
                book.Checkpoint(run);
                Check(FlightBook.LiveScriptProblem(root,sample)=="","ignore an old checkpoint even after PID reuse");
                run.Start=run.End=DateTime.UtcNow;
                book.Checkpoint(run);
                Check(FlightBook.LiveScriptProblem(root,sample)==run.ScriptProblem,"report installation failure while the session is still running");
                Check(FlightBook.LiveScriptProblem(other,sample)=="","live script failure belongs to one game folder");
                sample.Plan=HordePlan.Decode("horde-3-720-0");
                Check(FlightBook.LiveScriptProblem(root,sample)=="","ignore a different active plan");
                sample.Plan=plan;
                sample.Game++;
                Check(FlightBook.LiveScriptProblem(root,sample)=="","ignore a different active process");
                sample.Game=run.Pid;
                run.ScriptFailure=2;
                book.Checkpoint(run);
                Check(FlightBook.LiveScriptProblem(root,sample)==run.ScriptProblem,"update an active checkpoint without losing lock failure");
                run.Seal(1,DateTime.UtcNow,false);
                book.Checkpoint(run);
                Check(FlightBook.LiveScriptProblem(root,sample)==""&&run.Status.Contains("待还原")&&run.Status.Contains("锁定"),
                    "a terminal checkpoint cannot mask a pending restore or appear live");
                run.Seal(1,DateTime.UtcNow,true);
                Check(run.Status.Contains("异常退出")&&run.Status.Contains("锁定"),"a script error does not mask abnormal game exit");
                Check(book.Finish(run)&&FlightBook.LiveScriptProblem(root,sample)=="","a completed session never contaminates future live status");
            }
        }
        static void Horde(string root)
        {
            var plan=HordePlan.Decode("horde-3-780-0");
            var lab=HordeFiles.Prepare(root,plan);
            lab.PrepareFolders();
            Check(Directory.Exists(lab.Folder)&&Directory.Exists(Path.GetDirectoryName(lab.Signal))&&!Exists(lab.Script),
                "reserve script and signal folders before the game starts without publishing a dense script");
            int installs=0,pins=0;
            var busy=new IOException("locked",unchecked((int)0x80070020));
            using(var late=new DeferredHorde(()=>{
                if(++installs==1)throw busy;
                lab.Install();
            },()=>{
                if(++pins==1)throw busy;
                Expect(lab.Script,lab.HashValue);
                return File.OpenRead(lab.Script);
            }))
            {
                late.Advance(false);
                Check(late.State==DeferredHorde.Step.Waiting && !Exists(lab.Script),"no script until required components are confirmed");
                late.Advance(true);
                Check(late.State==DeferredHorde.Step.Publishing && !Exists(lab.Script),"transient publish error remains retryable");
                late.Advance(true);
                Check(late.State==DeferredHorde.Step.Pinning && Hash(lab.Script)==lab.HashValue,"retry pin without republishing the installed script");
                late.Advance(false);late.Advance(true);late.Advance(true);late.Finish();
                Check(late.State==DeferredHorde.Step.Active && late.Diagnostic=="" && installs==2&&pins==2,
                    "successful activation is idempotent");
            }
            lab.Clean();
            lab=HordeFiles.Prepare(root,plan);
            Directory.CreateDirectory(lab.Folder);
            string part=lab.Script+".part";
            File.WriteAllText(part,"foreign");
            bool refused=false;
            try{HordeFiles.Decode(root,lab.Ticket).Clean();}
            catch(InvalidDataException){refused=true;}
            Check(refused&&File.ReadAllText(part)=="foreign","unrelated script fragment stays intact");
            File.WriteAllBytes(part,plan.Script(lab.Id).Take(37).ToArray());
            HordeFiles.Decode(root,lab.Ticket).Clean();
            Check(!Exists(part),"an interrupted script copy can be cleaned after restart");
            int count=0;
            using(var late=new DeferredHorde(()=>{count++;throw busy;},()=>null))
            {
                for(int n=0;n<8;n++)late.Advance(true);
                Check(count==3&&late.Failure==1&&late.State==DeferredHorde.Step.Failed&&late.Diagnostic.Contains("locked"),
                    "bounded publishing attempts retain the original diagnosis");
            }
            count=0;
            using(var late=new DeferredHorde(()=>{count++;},()=>{throw new InvalidDataException("changed");}))
            {
                late.Advance(true);late.Advance(true);
                Check(count==1&&late.Failure==2&&late.Diagnostic.Contains("changed"),"permanent pin error never repeats installation");
            }
            using(var late=new DeferredHorde(()=>{},()=>{throw busy;}))
            {
                late.Advance(true);late.Finish();
                Check(late.Failure==2,"process exit during retry is recorded as unconfirmed lock");
            }
            lab=HordeFiles.Prepare(root,plan);
            Directory.CreateDirectory(lab.Folder);
            File.WriteAllText(lab.Script,"user file");
            using(var late=new DeferredHorde(lab.Install,()=>null))
            {
                late.Advance(true);late.Advance(true);
                Check(late.Failure==1&&File.ReadAllText(lab.Script)=="user file","an unexpected script is never overwritten");
            }
            foreach(int failure in new[]{1,2})
            foreach(int stack in new[]{0,2})
            {
                var f=new Flight{Start=DateTime.UtcNow,Pid=7,Backend=1,Plan=plan,Pool=2,Stack=stack,ScriptFailure=failure};
                f.Seal(0,DateTime.UtcNow,true);
                var saved=Flight.Decode(f.Encode());
                Check(saved.Encode()==f.Encode()&&!saved.CanCompare&&saved.ScriptFailure==failure&&
                    saved.Status.Contains(failure==1?"安装":"锁定")&&RenderBridge.FinalResult(0,saved,true)==RenderBridge.ScriptFailed,
                    "distinct script failure in stability history "+failure+" / stack "+stack);
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding=new UTF8Encoding(false);
                if(args.Length>=2&&(args[0]=="--writer"||args[0]=="--hold"))return Writer(args);
                var home=Path.GetDirectoryName(PathToSelf);
                var baseDir=Path.Combine(home,"session-"+Guid.NewGuid().ToString("N").Substring(0,8));
                Assert(home.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase)
                    &&Library.Plain(home)&&!Exists(baseDir),"isolated fixture required");
                foreach(int code in new[]{2,3,4,RenderBridge.RenderWarnings,RenderBridge.StatsIncomplete,
                    RenderBridge.DumpFound,RenderBridge.ScriptFailed,0,-1})CheckExit(code);
                Directory.CreateDirectory(baseDir);
                try
                {
                    using(var a=Scan(Path.Combine(baseDir,"A")))
                    using(var b=Scan(Path.Combine(baseDir,"B")))
                    {
                        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
                        new Desktop(false).CheckLaunchChoices(a,b);
                        new Desktop(false).CheckRenderGeneration(a,b);
                        app.Shutdown();
                        Horde(a.Root);
                        LiveFailure(a.Root,b.Root);
                    }
                }
                finally
                {
                    Assert(Path.GetDirectoryName(baseDir)==home && Library.Plain(baseDir),"fixture path changed");
                    Directory.Delete(baseDir,true);
                }
                Console.WriteLine("PASS "+checks+" session checks");
                return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
#endif
