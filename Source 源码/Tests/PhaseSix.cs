#if VERIFICATION
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static L4D2Desk.SafeFiles;
using static L4D2Desk.PluginCatalog;

namespace L4D2Desk
{
    internal static partial class PhaseThree
    {
        const string Points=Sm+@"data\sqlite\PointsSystem.sq3";
        const string LocalDb=Sm+@"data\sqlite\sourcemod-local.sq3";
        const string Rtv=@"left4dead2\cfg\sourcemod\rtv.cfg";
        const string Chat=Sm+@"logs\chat261227.log";
        const string Unknown=Sm+@"data\new-bot.json";
        const string Cfg=@"left4dead2\cfg\sourcemod\l4d2_savechat.cfg";
        static GeneratedFile Output(ScanResult scan,string key)=>scan.Outputs.Rows.Single(x=>Library.Ignore.Equals(x.Relative,key));
        static void RunGeneratedTests(string[] args)
        {
            Assert(args.Length>=3 && args.Length<=4 && (args[1]=="--generated" || args[1]=="--outputs"),"isolated suite arguments");
            PhaseTwo.TestLibrary=Path.GetFullPath(args[2]);
            PhaseTwo.TestPlatform=Path.GetFullPath(args.Last());
            Assert(Library.Plain(PhaseTwo.TestLibrary) && Library.Plain(PhaseTwo.TestPlatform),"reviewed sample library");
            CheckSmxHints();
            IdentityTests();AdminTests();AdminToolsChecks();
            VerifyOutputRecord();
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var ui=new Desktop();
            Invisible(ui.Window);
            AdminToolsUI(ui);
            ExerciseOutputs(ui);
            if(args[1]=="--generated")
            {
                IndependentNeeds();CoreProvider();FullInstallation();CatalogLifecycle();
                ExternalLibraryUI(ui,Path.Combine(run,"New"));
            }
            ui.Window.Close();app.Shutdown();
        }
        static void AdminToolsChecks()
        {
            string root=Path.Combine(run,"AdminTools");
            Game(root);
            AdminFixture(root,"\"STEAM_1:0:6172839\" \"99:b\"\r\n");
            var id=SteamIdentity.Parse("12345678");
            var original=Hash(Path.Combine(root,AdminList));
            foreach(var key in PluginSetup.Core)Make(root,key,Read(PhaseTwo.Reference(2,key),16777216));
            const string menu="adminmenu.smx",commands="basecommands.smx";
            File.Delete(Path.Combine(root,PluginDir+menu));
            Make(root,Off+menu,Read(PhaseTwo.Reference(2,PluginDir+menu)));
            Make(root,Off+commands,Read(PhaseTwo.Reference(2,PluginDir+commands)));
            var simple=AdminFile.Inspect(root);
            Check(simple.Editable && simple.SavedAccess(id).Contains("部分权限")&&simple.MissingTools.Count==2,
                "99 immunity does not grant owner access and the disabled menu is diagnosed");
            string menuFile=Path.Combine(root,Off+menu);
            var baseline=Snapshot(root);
            var scan=Scan(root);
            var repair=simple.RestoreTools(scan,token);
            Check(repair.Changes.Count==2&&repair.Changes.All(c=>c.Kind=="move")&&Snapshot(root)==baseline,
                "preview moves only verified menu and commands");
            string sql=Make(root,PluginDir+"admin-sql-prefetch.smx",new byte[]{1});
            Deny(()=>simple.RestoreTools(scan,token),"a newly enabled authentication provider blocks stale menu recovery");
            Deny(()=>Journal.Apply(repair),"an authentication change after preview blocks menu recovery");
            File.Delete(sql);
            Check(Snapshot(root)==baseline,"cancelled menu repair touches neither the disabled tools nor permissions");
            Journal.Apply(repair);
            Check(AdminFile.Inspect(root).MissingTools.Count==0 && Hash(Path.Combine(root,AdminList))==original,
                "menu restoration never grants administrator access");
            Undo(root);
            Check(Snapshot(root)==baseline,"menu restore is reversible");
            File.Delete(menuFile);
            File.Delete(Path.Combine(root,Off+commands));
            baseline=Snapshot(root);
            var missing=AdminFile.Inspect(root);
            Deny(()=>missing.RestoreTools(Scan(root),token),"missing files require a verified source");
            var supplied=Library.Scan(root,s=>{},token,PhaseTwo.TestPlatform);
            var restore=missing.RestoreTools(supplied,token);
            Check(restore.Changes.Count==2&&restore.Changes.All(c=>c.Kind=="bundle")&&Snapshot(root)==baseline,
                "missing menu and commands come only from the reviewed platform");
            Journal.Apply(restore);
            Check(AdminFile.Inspect(root).MissingTools.Count==0 && Hash(Path.Combine(root,AdminList))==original,
                "restoring missing menu files does not edit permissions");
            Undo(root);
            Check(Snapshot(root)==baseline,"restoring missing admin components is reversible");
            File.WriteAllBytes(menuFile,new byte[]{1,2});
            Deny(()=>AdminFile.Inspect(root).RestoreTools(Scan(root),token),"stop on a different menu build");
            Make(root,PluginDir+"l4d2_admins_simple.smx",new byte[]{0,1,2,3});
            Check(AdminFile.Inspect(root).SeparateRoot,"separate !root plugin identified without reading its private configuration");
            File.Move(Path.Combine(root,PluginDir+"admin-flatfile.smx"),Path.Combine(root,Off+"admin-flatfile.smx"));
            var disabled=AdminFile.Inspect(root);
            Check(!disabled.Editable&&disabled.Problem.Contains("已停用"),"disabled provider needs manual review");
        }
        static void AdminToolsUI(Desktop ui)
        {
            string root=Path.Combine(run,"AdminToolsUI"),profile=Path.Combine(run,"DemoSteam");
            Game(root);
            Directory.CreateDirectory(Path.Combine(profile,@"userdata\12345678\550"));
            ui.TestSteam=()=>LocalSteam.Inspect(profile,0);
            AdminFixture(root,"\"STEAM_1:0:6172839\" \"120:b\"\r\n\"[U:1:222]\" \"z\" \"opaque\"\r\n");
            foreach(var key in PluginSetup.Core)Make(root,key,Read(PhaseTwo.Reference(2,key),16777216));
            File.Delete(Path.Combine(root,PluginDir+"adminmenu.smx"));
            Make(root,Off+"adminmenu.smx",Read(PhaseTwo.Reference(2,PluginDir+"adminmenu.smx")));
            string before=Snapshot(root);
            ui.Display(Scan(root),0);ui.OpenPage("Admins");
            var own=ui.Get<Button>("UseIdentity");
            Check(own.IsEnabled&&own.ToolTip.Equals(Ui.T("查看本机权限"))&&ui.Get<TextBlock>("SavedAccess").Text.Contains("120:b"),
                "existing local access is shown without preparing a grant");
            Click(ui,"UseIdentity");
            Check(ui.Get<Button>("RestoreAdminTools").IsEnabled&&ui.Get<Button>("OwnerPreset").IsEnabled,
                "command recovery and owner access have separate actions");
            Click(ui,"OwnerPreset");
            Check(ui.Get<TextBox>("AdminLevel").Text=="120"&&ui.Get<TextBlock>("AccessHint").Text.Contains("不会补装")&&
                ui.Get<TextBlock>("SavedAccess").Text.Contains("120:b")&&Snapshot(root)==before,
                "owner draft preserves higher immunity and distinguishes missing commands");
            Click(ui,"ResetAdmin");
            ui.Get<ListBox>("AdminRoster").SelectedItem=ui.Get<ListBox>("AdminRoster").Items.Cast<AdminRecord>().Single(x=>x.Account.Id==222);
            Check(!ui.Get<Button>("OwnerPreset").IsVisible&&ui.Get<TextBlock>("AccessHint").Text==Ui.T("这条记录的权限由配置文件管理。"),
                "locked records do not imply basic privileges or allow role changes");
        }
        static void CheckSmxHints()
        {
            int total=0,auto=0;
            foreach(var spec in All)
            foreach(string path in spec.Modules)
            {
                var bytes=Read(PhaseTwo.Reference(spec.Number,path),16777216);
                Assert(Hash(bytes)==spec.Files[path],"reference hash "+path);
                var code=SmxNeeds.Inspect(bytes);total++;
                if(code.Natives.Contains("AutoExecConfig"))
                {
                    Assert(code.Outputs.Any(x=>x.Method=="AutoExecConfig"),"unresolved automatic config "+path);
                    auto++;
                }
                Assert(code.Outputs.All(x=>OutputHint.Valid(x.Key)),"invalid hint "+path);
                if(spec.Number==71 || spec.Number==72)
                    if(path.EndsWith("l4d2_points_system.smx",StringComparison.Ordinal))Assert(code.Outputs.Any(x=>x.Key==Points),"shop db");
                if(spec.Number==101)Assert(code.Outputs.Any(x=>x.Key.EndsWith("PlayerDifficulty.sq3")),"difficulty db");
            }
            Check(total==119 && auto==60,"119 verified SMX files inspected, 60 AutoExecConfig callers resolved");
            Check(!new[]{@"C:\etc.txt",@"..\x.txt",@"left4dead2\cfg\..\a.log",@"left4dead2\cfg\mirror.txt:stream",
                @"left4dead2\cfg\junk.exe",@"left4dead2\cfg\*.cfg",@"left4dead2\cfg\con.cfg",Sm+@"plugins\fake.smx",
                Sm+@"data\...\a.sq3",Sm+@"logs\bad*.bat"}.Any(OutputHint.Valid),"ignore traversal, device names, broad masks and binaries");
            var hint=new OutputHint(Sm+@"logs\chat??????.log","test");
            Check(hint.Matches(Chat) && !hint.Matches(Sm+@"logs\chatsunday.log") && !hint.Matches(Sm+@"logs\chat2612270.log") &&
                !hint.Matches(Sm+@"logs\chat\261227.log"),"dynamic dates constrained to the correct path and digits");
            var local=new OutputHint(Sm+@"translations\*\missions.phrases.txt","test");
            Check(local.Matches(Sm+@"translations\chi\missions.phrases.txt") && !local.Matches(Sm+@"translations\chi\extra\missions.phrases.txt"),"language folder matches a single component");
        }
        static void VerifyOutputRecord()
        {
            string root=Path.Combine(run,"Baseline");Game(root);
            Make(root,Unknown,Utf.GetBytes("prior"));
            var scan=Scan(root);string file=OutputRecord.IndexPath(root);
            string before=Snapshot(root);
            Check(!File.Exists(file) && scan.Outputs.Disk.Complete && scan.Outputs.Rows.Count==0,"no record or unknown noise just from browsing");
            bool stopped=false;
            try{Journal.RecordOutputs(scan,new CancellationToken(true));}catch(OperationCanceledException){stopped=true;}
            Check(stopped && !File.Exists(file),"cancelled record writes nothing");
            Journal.RecordOutputs(scan,token);
            Check(Snapshot(root)==before && Scan(root).Outputs.HasBaseline,"baseline saved outside the game without touching it");
            Deny(()=>Journal.RecordOutputs(scan,token),"a second window cannot overwrite a newer baseline");
            var snapshot=Scan(root);
            Make(root,Sm+@"cache\extensionless",Utf.GetBytes("arbitrary"));
            Check(Output(Scan(root),Sm+@"cache\extensionless").Unassigned,"extensionless SourceMod cache files are visible without inferring an owner");
            Make(root,Unknown,Utf.GetBytes("changed"));
            Deny(()=>Journal.RecordOutputs(snapshot,token),"changed game files invalidate the proposed baseline");
            var current=Scan(root);
            Check(Output(current,Unknown).Changed && Output(current,Unknown).Unassigned && !Output(current,Unknown).New,"changed files stay distinct from newly created files");
            Journal.RecordOutputs(current,token);
            Check(Scan(root).Outputs.Rows.Count==0,"explicit rebaseline clears the diff");
            var raw=Read(file,16777216);
            File.WriteAllBytes(file,Utf.GetBytes("broken"));
            var corrupt=Scan(root);
            Check(corrupt.Outputs.Warning!="" && corrupt.Outputs.Record==null && File.ReadAllText(file)=="broken","damaged record preserved, scanning still works");
            Deny(()=>Journal.RecordOutputs(corrupt,token),"cannot overwrite unreadable record");
            File.WriteAllBytes(file,raw);
            string game=Path.Combine(root,"left4dead2");
            var previous=Scan(root);
            Directory.SetCreationTimeUtc(game,Directory.GetCreationTimeUtc(game).AddDays(-1));
            Deny(()=>Journal.RecordOutputs(previous,token),"even an identical tree requires rescanning after recreation");
            var replaced=Scan(root);
            Check(replaced.Outputs.Record.Reinstalled && !replaced.Outputs.HasBaseline && replaced.Outputs.Warning!="","recreated game directory isolated from old comparisons");
            Journal.RecordOutputs(replaced,token);
            Check(Scan(root).Outputs.HasBaseline,"manual baseline accepts a new game installation");
        }
        static void ExerciseOutputs(Desktop ui)
        {
            string root=Path.Combine(run,"L4D2");Game(root);PhaseTwo.InstalledCore(root);
            foreach(int n in new[]{16,17,18,19,20,33,60,61,71,72})CopyBundle(root,n);
            Make(root,PluginDir+"other-name.smx",Read(PhaseTwo.Reference(2,Off+"rockthevote.smx")));
            Make(root,Rtv,Utf.GetBytes("// before"));
            Make(root,AdminList,Utf.GetBytes("// protected fixture"));
            var scan=Scan(root);var setup=scan.Setup;
            var candidate=new ChangePlan(root,"插件文件测试");candidate.Bind(scan);
            var targets=new[]{33,60,71}.Select(n=>setup.Packages[n]).ToArray();
            foreach(var item in targets)Assert(item.CanInstall,item.Title+" "+item.Block+" "+item.Problem);
            setup.Append(candidate,targets,new SetupItem[0],token);
            var index=OutputRecord.IndexPath(root);
            Check(!File.Exists(index) && !scan.Outputs.HasBaseline && !scan.Outputs.Rows.Any(x=>x.Relative==Points),"mere source presence and preview do not claim a game file or write a baseline");
            Journal.Apply(candidate);
            var loaded=Scan(root);
            Check(loaded.Outputs.HasBaseline && candidate.OutputWarning=="" && File.Exists(index),"committed plugin install automatically records baseline and hints "+candidate.OutputWarning);
            Check(!Output(loaded,Points).Present && Output(loaded,Points).Category=="预期路径" &&
                !loaded.Outputs.Rows.Any(x=>x.Relative.EndsWith("-wal")),"missing files clearly predicted, absent SQL auxiliaries hidden");
            Check(Output(loaded,Rtv).Sources.Single().FileName=="other-name.smx" && !Output(loaded,Rtv).New &&
                Output(loaded,Rtv).Evidence.Contains("AutoExecConfig"),"code identifies rtv.cfg even when the plugin is renamed");
            Check(Output(loaded,Cfg).Packaged && !Output(loaded,Cfg).New && Output(loaded,Cfg).Sources.Any(),"provided cfg kept separate from generated runtime files");
            var w=ui.Window;w.Width=1380;w.Height=886;
            ui.Display(loaded,0.3);Click(ui,"NavOutputs");
            var rows=ui.Get<ListBox>("OutputRows");
            var state=ui.Get<ComboBox>("OutputState");var source=ui.Get<ComboBox>("OutputSource");
            var query=ui.Get<TextBox>("OutputQuery");
            Check(ui.Get<Grid>("OutputsPage").IsVisible && rows.Items.Count>=1,"generated-file page visible from left rail");
            Click(ui,"OutputTab2");
            rows.SelectedItem=Output(loaded,Points);
            Check(!ui.Get<Button>("OutputReveal").IsEnabled && !ui.Get<Button>("OutputBrowse").IsEnabled &&
                ui.Get<TextBox>("OutputPath").Text==Path.Combine(root,Points),"unseen files have a visible prediction but cannot launch Explorer");
            Deny(()=>Desktop.CheckOutputPath(root,Output(loaded,Points)),"no navigation to nonexistent predictions");
            Shot(w,"prediction");
            const string example="unique, artificial log sample for offline tests";
            Make(root,Chat,Utf.GetBytes(example));
            Make(root,Sm+@"logs\chatwriter.log",Utf.GetBytes("a different writer"));
            Make(root,Unknown,Utf.GetBytes("{}"));
            Make(root,LocalDb,new byte[1024]);
            Make(root,Sm+@"translations\chi\chapters.phrases.txt",Utf.GetBytes("test"));
            Make(root,Sm+@"logs\chat261226.log",new byte[3540]);
            Make(root,Rtv,Utf.GetBytes("// changed manually"));
            Make(root,Points+"-wal",new byte[512]);
            Make(root,Points,new byte[65536]);
            Make(root,AdminList,Utf.GetBytes("// updated manually"));
            Make(root,"left4dead2\\addons\\untracked.log",Utf.GetBytes("outside"));
            string before=Snapshot(root);
            var played=Scan(root);
            var chat=Output(played,Chat);var db=Output(played,Points);
            Check(chat.New && chat.Pattern && chat.Packages.SetEquals(new[]{33}) && chat.Present && !chat.Packaged,"dated runtime log attributed to verified writer");
            Check(!Output(played,Rtv).New && Output(played,Rtv).Changed && Output(played,AdminList).Protected &&
                Output(played,AdminList).Unassigned,"pre-existing configuration and administrator files treated conservatively");
            Check(Output(played,Sm+@"logs\chatwriter.log").Unassigned && Output(played,Unknown).Unassigned &&
                !played.Outputs.Rows.Any(x=>x.Name=="untracked.log"),"unknown changes remain unclaimed and out-of-scope files are not inventoried");
            Check(db.New && db.Shared && db.Protected && Output(played,Points+"-wal").Protected && Output(played,LocalDb).Shared,"shop database, sidecar and shared local database warnings");
            Check(Output(played,Sm+@"translations\chi\chapters.phrases.txt").Packages.Contains(60),"plugin-specific language paths");
            Check(Desktop.CheckOutputPath(root,db)==Path.Combine(root,Points) && Snapshot(root)==before,"validated exact file location and no game changes after viewing");
            var record=Read(index,16777216);
            Check(!Utf.GetString(record).Contains(example) && !Utf.GetString(record).Contains("PointsSystem"),"encrypted metadata only");
            Click(ui,"Scan");
            WaitFor(()=>ui.Get<TextBox>("Root").IsEnabled && !ui.Get<ProgressBar>("Working").IsVisible,"rescan");
            Click(ui,"OutputTab0");
            rows.SelectedItem=rows.Items.Cast<GeneratedFile>().Single(x=>x.Relative==Points);w.UpdateLayout();
            Check(ui.Get<Button>("OutputReveal").IsEnabled && ui.Get<TextBox>("OutputPath").Text==Path.Combine(root,Points) &&
                ui.Get<TextBlock>("OutputFlagText").Text=="可能共用","scan refreshes path, sharing flags and Explorer affordance");
            Shot(w,"generated");
            query.Text="PointsSystem.sq3";state.SelectedIndex=4;
            Check(rows.Items.Count==2 && rows.Items.Cast<GeneratedFile>().All(x=>x.Shared),"combined text and shared-data filter");
            var exported=Inventory.Export(root,"插件生成文件",new[]{Desktop.OutputHeader}.Concat(Desktop.OutputReport(root,played.Outputs.Rows)),token);
            var report=File.ReadAllText(exported);
            Check(report.Contains(Path.Combine(root,Points)) && report.Contains(Chat) && report.Contains("SQLite_UseDatabase") &&
                report.Contains("预期路径") && !report.Contains(example) && !report.Contains("updated manually"),"CSV has validated paths and evidence, never file contents");
            Click(ui,"OutputReset");
            var help=ui.Guide();Invisible(help);
            Check((string)((ListBox)help.FindName("GuideTopics")).SelectedItem=="插件生成文件" &&
                ((ListBox)help.FindName("GuideTopics")).Items.Count==20,"F1 picks the generated file topic");
            help.Close();
            ui.Display(played,0.3);
            Click(ui,"NavPlugins");
            var entries=ui.Get<ListBox>("Items");
            entries.SelectedItem=played.PluginFiles.Single(x=>x.PathName=="l4d2_savechat.smx");w.UpdateLayout();
            Check(ui.Get<Button>("OpenOutputs").IsVisible,"plugin file overview has an output link");
            Click(ui,"OpenOutputs");
            Check(source.SelectedIndex>0 && rows.Items.Count==2,"SMX detail link selects the right writer");
            ui.ChooseSetup(played.Setup.Packages[33]);
            w.UpdateLayout();Shot(w,"installed-link");
            Check(ui.Get<Button>("SetupOutputs").IsVisible,"installer deep link for installed plugin "+ui.Get<TextBlock>("SetupTitle").Text+" "+ui.Get<Button>("SetupOutputs").Visibility);
            Click(ui,"SetupOutputs");
            Check(source.SelectedIndex>0 && rows.Items.Count==2 && rows.Items.Cast<GeneratedFile>().All(x=>x.Packages.Contains(33)),"per-plugin view shows only the selected writer");
            Click(ui,"Theme");Shot(w,"generated-light");
            w.Width=850;w.Height=530;w.UpdateLayout();
            Shot(w,"generated-compact");
            Click(ui,"Theme");w.Width=1380;w.Height=886;w.UpdateLayout();
            Click(ui,"OutputReset");
            Click(ui,"OutputTab3");
            Shot(w,"unassigned");
            Check(rows.Items.Cast<GeneratedFile>().All(x=>x.Unassigned),"unknown category independent from attributed outputs");
            Click(ui,"OutputTab0");
            rows.SelectedItem=db;Click(ui,"OutputBrowse");
            WaitFor(()=>ui.Get<ListBox>("DiskRows").SelectedItem is DiskItem,"browse generated location");
            Check(((DiskItem)ui.Get<ListBox>("DiskRows").SelectedItem).Relative==Points,"navigate to the exact generated file in the built-in browser");
            Check(Snapshot(root)==before,"search, drill-down, theme, navigation and guide do not edit game files");
            var remove=Uninstall.Build(played,new[]{played.Setup.Packages[33].Owner},token);
            Check(!remove.Changes.Any(c=>c.To==Chat),"removal does not silently add the observed runtime log");
            Check(remove.RetainedOutputs.Length==2 && remove.RetainedOutputs.Any(x=>x.Relative==Chat) &&
                remove.RetainedOutputs.All(x=>!remove.Changes.Any(c=>c.To==x.Relative)),"uninstall preview separates retained files from removal targets");
            var review=ui.RemovalReview(remove,"确认卸载");
            Invisible(review);Shot(review,"retention");
            Check(Children<TextBlock>(review).Any(x=>x.Text.Contains(Chat)),"real review lists the path to keep");
            review.Close();
            Journal.Apply(remove);
            var removed=Scan(root);var kept=Output(removed,Chat);
            Check(kept.Present && kept.Removed && kept.New && kept.Sources.Single().Archived && !File.Exists(Path.Combine(root,Cfg)),"archived attribution survives uninstall and preserves the generated log");
            ui.Display(removed,0.3);Click(ui,"NavOutputs");
            query.Text="PointsSystem";
            Check(ui.Get<Button>("OutputLeft").IsVisible,"remaining files have a one-click shortcut");
            Click(ui,"OutputLeft");
            Check(query.Text=="" && state.SelectedIndex==3 && source.SelectedIndex==0,"review clears stale filters so removed plugins are not missed");
            Check(rows.Items.Count==2 && rows.Items.Cast<GeneratedFile>().All(x=>x.Removed),"removed-plugin filter finds runtime files left on disk");
            rows.SelectedItem=kept;Shot(w,"leftovers");
            Click(ui,"OutputLeft");
            Check(state.SelectedIndex==0 && rows.Items.Count>2,"review shortcut returns to every plugin");
            ui.ChooseSetup(removed.Setup.Packages[33]);Click(ui,"SetupOutputs");
            Check(source.SelectedIndex>0 && rows.Items.Cast<GeneratedFile>().All(x=>x.Removed),"installer link still works after uninstall");
            Undo(root);var restored=Scan(root);
            Check(!Output(restored,Chat).Removed && Snapshot(root)==before,"undo restores normal association with identical files");
            Journal.Apply(ContentActions.Toggle(restored,restored.Setup.Packages[33].Owner));
            var disabled=Scan(root);
            Check(Output(disabled,Off+"l4d2_savechat.smx").Packaged && !disabled.Outputs.Rows.Any(x=>x.Relative==PluginDir+"l4d2_savechat.smx") &&
                !Output(disabled,Chat).Removed && !Output(disabled,Chat).Sources.First().Active,"disabled plugin retains moved receipt and never appears as removed");
            Undo(root);
            Make(root,Chat,Utf.GetBytes("newer"));
            Deny(()=>Desktop.CheckOutputPath(root,chat),"stale location rejected after the file has changed");
            string manual=Path.Combine(run,"Manual");Game(manual);Make(manual,PluginDir+"renamed.smx",Read(PhaseTwo.Reference(33,PluginDir+"l4d2_savechat.smx")));
            var single=Scan(manual);ui.Display(single,0.1);Click(ui,"NavOutputs");
            Check(!single.Outputs.HasBaseline && ui.Get<Button>("OutputSnapshot").IsEnabled,"pre-existing installation supports manual start");
            Click(ui,"OutputSnapshot");WaitFor(()=>ui.Get<TextBox>("Root").IsEnabled,"record on manual install");
            Check(OutputRecord.ReadFrom(manual).Modules.Count==1 && ui.Get<Button>("OutputSnapshot").Content.ToString()=="更新基准","manual baseline records an existing installer-independent SMX");
            Make(manual,Chat,Utf.GetBytes(example));
            Make(manual,PluginDir+"renamed.smx",Utf.GetBytes("replaced module"));
            var uncertain=Output(Scan(manual),Chat);
            Check(!uncertain.Removed && uncertain.Sources.Single().Unclear && uncertain.Protected,"damaged or replaced namesake cannot be treated as a confirmed removal");
        }
    }
}
#endif
