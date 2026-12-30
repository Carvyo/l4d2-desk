#if VERIFICATION
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        static void CopyBundle(string root,int number,bool deployed=false,string rename=null)
        {
            var spec=ByNumber[number];
            foreach(var file in spec.Files)
            {
                var path=PhaseTwo.Reference(number,file.Key);
                var bytes=Read(path,67108864);
                Assert(Hash(bytes)==file.Value,"Source file changed "+file.Key);
                Make(root,Path.Combine("JS-MODS",rename??spec.Id,file.Key),bytes);
                if(deployed)Make(root,file.Key,bytes);
            }
        }
        static string InstalledFixture()
        {
            string root=Path.Combine(run,"Installed");Game(root);PhaseTwo.InstalledCore(root);
            foreach(int i in new[]{17,37,44,53,73,82,18})CopyBundle(root,i,true);
            foreach(string key in new[]{AdminList,Sm+@"configs\admins.cfg",Sm+@"configs\admin_groups.cfg",Sm+@"configs\admin_levels.cfg",
                PluginDir+"admin-flatfile.smx",PluginDir+"adminmenu.smx",Off+"mapchooser.smx"})
                Make(root,key,Read(PhaseTwo.Reference(2,key)));
            foreach(string name in new[]{"basevotes.cfg","funcommands.cfg","funvotes.cfg"})
            {
                string rel=@"left4dead2\cfg\sourcemod\"+name;
                Make(root,rel,Read(Path.Combine(Library.DefaultRoot,rel)));
            }
            Make(root,Sm+@"logs\errors_20260101.log",Utf.GetBytes("sample.smx"));
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/1968764163.vpk\" \"1\" \"workshop/241090600.vpk\" \"1\" }"));
            Make(root,TestWorkshop+"1968764163.vpk",Verify.Bundle(2,true,"map_fixture"));
            Make(root,TestWorkshop+"241090600.vpk",Verify.Bundle(2,true,"demo2"));
            for(int i=0;i<1005;i++)Make(root,"sample-data\\fixture"+i+".txt",new byte[0]);
            return root;
        }
        static string GameTree(string root)
        {
            var at=Path.Combine(root,"left4dead2");
            return Snapshot(at)+"\n"+string.Join("|",Directory.GetDirectories(at,"*",SearchOption.AllDirectories).OrderBy(x=>x));
        }
        static void FullInstallation()
        {
            var root=Path.Combine(run,"New");Game(root);
            string keep=Make(root,Sm+@"data\preserve.txt",Utf.GetBytes("player state"));
            var old=Make(root,AdminList,Utf.GetBytes("// protected existing settings\n"));
            var before=GameTree(root);
            foreach(int number in new[]{2,16,17,18,19,20,37,38,39,57,60,61,71,72,74,82,103})
                CopyBundle(root,number,false,number==19?"RenamedLibrary":null);
            var start=Scan(root);
            var setup=start.Setup;
            Check(setup.Packages[19].CanInstall && setup.Packages[19].Owner.Id=="RenamedLibrary","renamed source matched by structure and fingerprints");
            Check(setup.Packages[74].Order.Select(x=>x.Number).SequenceEqual(new[]{2,16,74}),"patch file requests SourceScramble without a companion SMX");
            var candidate=setup.Plan(setup.Packages[60],token);
            Check(candidate.Changes.Count>1100 && candidate.NewFolders.Count>50 && candidate.Changes.Last().To==AddonsDir+"metamod.vdf" &&
                candidate.Changes.All(c=>c.Kind=="bundle" && !Ignored(c.To) && c.To!=AdminList),"single linked batch excludes existing admin file and publishes loader last");
            Check(!Directory.Exists(Journal.Store(root)) && GameTree(root)==before,"preview creates no folder, backup or game file");
            var attack=candidate.Changes.First();var original=attack.After;
            attack.After=new string('0',64);
            Deny(()=>Journal.Apply(candidate),"forged bundle hash rejected");attack.After=original;
            var altered=Make(root,PluginDir+"foreign.smx",new byte[]{1});
            Deny(()=>Journal.Apply(candidate),"new directory after preview invalidates the batch");
            File.Delete(altered);Directory.Delete(Path.GetDirectoryName(altered),false);
            var time=Stopwatch.StartNew();
            Journal.AfterStep=i=>{if(i==2)throw new IOException("simulated failure");};
            try{Deny(()=>Journal.Apply(candidate),"interrupted linked deployment recovers its writes");}finally{Journal.AfterStep=null;}
            Check(GameTree(root)==before && Journal.History(root).Count==0,"rollback removes only newly created empty directories");
            Journal.Apply(candidate);
            var installed=Scan(root);var linked=installed.Setup;
            Console.WriteLine("LINKED "+candidate.Changes.Count+" files "+candidate.NewFolders.Count+" folders "+time.ElapsedMilliseconds+" ms");
            Check(linked.Items.Count(x=>x.Active)==5 && linked.Packages[60].Needs.Count(x=>x.Item.Active)==4 &&
                !linked.Packages[60].CanInstall && installed.Activity.Single().Steps.Count==candidate.Changes.Count,
                "platform plus three libraries plus map-vote installed in one restorable operation");
            Check(File.ReadAllText(keep)=="player state" && File.ReadAllText(old).StartsWith("// protected"),"unrelated user data and admin settings survive installation");
            Check(installed.PluginFiles.Any(e=>e.PathName=="mapchooser.smx" && e.Description.Contains("投票") && e.Original.Contains("插件平台")),
                "deployed built-in plugin metadata retained");
            var hook=linked.Packages[17].Owner;
            Deny(()=>ContentActions.Toggle(installed,hook),"active consumer prevents disabling provider");
            Deny(()=>Uninstall.Build(installed,new[]{hook},token),"active consumer prevents uninstalling provider");
            var extra=linked.Plan(linked.Packages[61],token);
            Check(extra.Changes.Count==4 && extra.Packages.Count(x=>x.StartsWith("保留"))==2,"second install retains platform and shared dependency");
            Journal.Apply(extra);
            var paired=Scan(root);var pair=paired.Setup;
            var name=pair.Packages[60].Spec.Modules.Single();string deployed=Path.Combine(root,name);
            var erase=Uninstall.Build(paired,new[]{pair.Packages[60].Owner},token);
            Check(erase.Changes.Count==pair.Packages[60].Spec.Files.Count && erase.Changes.All(c=>c.Kind=="retire"),"only files proved by map-vote receipt selected");
            Journal.Apply(erase);
            var removed=Scan(root);
            Check(!File.Exists(deployed) && removed.Setup.Packages[61].Active && removed.Setup.Packages[17].Active &&
                removed.Setup.Packages[60].CanInstall && removed.Setup.Plan(removed.Setup.Packages[60],token).Changes.Count==erase.Changes.Count,
                "uninstall leaves second plugin, shared providers and reinstallation path");
            Undo(root);Undo(root);
            Check(File.Exists(deployed) && Scan(root).Setup.Packages[60].Active,"undo removal restores exact package and dependencies");
            Journal.Apply(linked.Plan(linked.Packages[38],token));
            var conflict=Scan(root);
            Check(conflict.Setup.Packages[38].Active && !conflict.Setup.Packages[39].CanInstall && conflict.Setup.Packages[39].Block.Contains("互斥"),
                "two lobby alternatives cannot be enabled together");
            Check(conflict.Setup.Packages[16].Owner.Removable && !conflict.Setup.Base.Owner.Removable,"receipt authorizes local extension only, not platform");
            Undo(root);
            Journal.Apply(linked.Plan(linked.Packages[71],token));
            var store=Scan(root);
            Check(store.Setup.Packages[71].Active && !store.Setup.Packages[72].CanInstall,"overlapping shop versions cannot be installed together");
            Undo(root);
            Undo(root);
            Check(GameTree(root)==before && Journal.History(root).Count==0,"linked undo restores initial hashes and complete directory list");
        }
        static void SetupDemo(Desktop ui,string root,Action<string,bool> runAction)
        {
            Game(root);PhaseTwo.InstalledCore(root);
            CopyBundle(root,17,true);CopyBundle(root,19,true);CopyBundle(root,20);CopyBundle(root,60);
            string hook=ByNumber[17].Modules.Single(),off=Path.Combine(root,Off+"renamed-hook.smx");
            File.Move(Path.Combine(root,hook),off);
            string original=GameTree(root);
            var r=Scan(root);
            ui.Display(r,0);
            var item=r.Setup.Packages[60];
            Check(item.CanInstall && item.Needs.Count(x=>x.Item.Active)==2 && item.Needs.Count(x=>x.Item.State==InstallState.Disabled)==1,
                "recognized renamed disabled dependency with two ready providers");
            ui.ChooseSetup(item);Shot(ui.Window,"dependencies");
            var p=r.Setup.Plan(item,token);var next=Path.Combine(root,PluginDir+"renamed-hook.smx");
            Check(p.Changes.Count(c=>c.Kind=="move")==1 && p.Changes.All(c=>c.To!=hook) &&
                !p.Changes.Any(c=>ByNumber[19].Files.ContainsKey(c.To)),"preserve renamed file, skip active provider and move once");
            var review=ui.InstallReview(p,"确认安装");Invisible(review);Shot(review,"linked-review");
            var show=Children<Button>(review).Single(x=>x.Name=="PlanFiles");
            show.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Children<TextBox>(review).Any(x=>x.Text.Contains("renamed-hook.smx") && x.Text.Contains("l4d2_map_vote.smx")),
                "review exposes exact source and destination file list");
            review.Close();
            runAction("SetupApply",false);
            Check(GameTree(root)==original && Journal.History(root).Count==0,"linked dialog cancel leaves initial directories intact");
            runAction("SetupApply",true);
            var ready=Scan(root);
            Check(ready.Setup.Packages[60].Active && ready.Setup.Packages[60].Needs.All(e=>e.Optional || e.Item.Active) &&
                File.Exists(next) && !File.Exists(off) && !File.Exists(Path.Combine(root,hook)),"one UI confirmation installs and enables actual dependency chain");
            Shot(ui.Window,"installed");
            Click(ui,"NoticeLink");runAction("Undo",true);
            Check(GameTree(root)==original && File.Exists(off),"desktop rollback restores even renamed disabled file");
        }
        static void IndependentNeeds()
        {
            var root=Path.Combine(run,"Extra");Game(root);PhaseTwo.InstalledCore(root);
            var source=Make(run,"anything.smx",Read(PhaseTwo.Reference(82,ByNumber[82].Modules.Single())));
            var image=Read(source);
            var graph=Scan(root).Setup;var absent=graph.Examine(source);
            Check(!absent.CanInstall && absent.Needs.Any(x=>x.Item.Number==18 && x.Item.State==InstallState.Missing),
                "arbitrary filename still identifies missing forward provider from compiled code");
            Deny(()=>graph.Plan(absent,token),"cannot partially install a missing dependency graph");
            var corrupt=(byte[])image.Clone();corrupt[corrupt.Length-1]^=32;
            Deny(()=>SmxNeeds.Read(corrupt),"damaged SMX checksum rejected");
            CopyBundle(root,18,false,"My extensions");
            var smx=Make(root,PluginDir+"WeaponHandling.smx",Read(PhaseTwo.Reference(37,ByNumber[37].Modules.Single())));
            var fake=Scan(root).Setup.Examine(source);
            Check(!fake.CanInstall && fake.Block.Contains("不同"),"wrong code behind an expected filename cannot satisfy a dependency");
            File.Delete(smx);
            var cfg=Make(root,@"left4dead2\cfg\sourcemod\WeaponHandling.cfg",Utf.GetBytes("personal setting"));
            var initial=GameTree(root);
            graph=Scan(root).Setup;var pick=graph.Examine(source);
            var plan=graph.Plan(pick,token);
            Check(plan.Changes.Count(c=>c.Kind=="activate")==1 && !plan.Changes.Any(c=>c.To.EndsWith("WeaponHandling.cfg")),
                "external file plus provider linked, pre-existing config excluded");
            File.AppendAllText(source,"after preview");Deny(()=>Journal.Apply(plan),"external SMX changed after preview rejected");File.WriteAllBytes(source,image);
            Check(GameTree(root)==initial,"no deployment on stale input");
            Journal.Apply(plan);
            var after=Scan(root);var imported=after.PluginFiles.Single(x=>x.PathName=="anything.smx");
            Check(imported.ImportId!="" && imported.SwitchState==true && after.Setup.Packages[18].Active,
                "linked direct SMX activation has reversible provenance");
            Deny(()=>Uninstall.Build(after,new[]{after.Setup.Packages[18].Owner},token),"external consumer protects installed provider");
            var remove=Uninstall.Build(after,new[]{imported,after.Setup.Packages[18].Owner},token);
            Check(remove.Changes.All(c=>c.To!=@"left4dead2\cfg\sourcemod\WeaponHandling.cfg"),"uninstall excludes retained pre-installation settings");
            Journal.Apply(remove);
            Check(File.ReadAllText(cfg)=="personal setting" && File.Exists(source) && Scan(root).ActiveSmx==0,"joint removal preserves source and user config");
            Undo(root);Undo(root);
            Check(GameTree(root)==initial,"linked external activation cleanly reversible");
            CopyBundle(root,37);CopyBundle(root,103);
            var reward=Scan(root).Setup;
            var optional=reward.Plan(reward.Packages[37],token);
            Check(optional.Changes.Count==3 && !optional.Changes.Any(c=>ByNumber[103].Files.ContainsKey(c.To)),"optional Witch numbering never auto-enabled");
        }
        static void CatalogLifecycle()
        {
            string root=Path.Combine(run,"Catalog");Game(root);PhaseTwo.InstalledCore(root);
            foreach(string key in new[]{PluginDir+"adminmenu.smx",PluginDir+"basecomm.smx"})
                Make(root,key,Read(PhaseTwo.Reference(2,key)));
            foreach(var spec in All.Where(x=>!x.Platform))CopyBundle(root,spec.Number);
            var noLibrary=Path.Combine(run,"NoSource");Game(noLibrary);PhaseTwo.InstalledCore(noLibrary);
            var outside=Library.Scan(noLibrary,s=>{},token,Path.Combine(root,"JS-MODS"));
            Check(outside.OutsidePackages==98 && outside.Setup.Items.Count==98 && outside.Setup.Packages[22].CanInstall &&
                outside.Setup.Packages[30].CanInstall,"all 98 external packages recognized including native extensions without a sourcemod folder");
            var baseline=GameTree(root);var scan=Scan(root);var graph=scan.Setup;
            Check(graph.Items.Count==98 && graph.Base.Active,"complete non-platform catalog fixture");
            foreach(var item in graph.Items)
            {
                var p=graph.Plan(item,token);p.VerifyScope();
                Check(p.Changes.Any(c=>item.Spec.Files.ContainsKey(c.To)) &&
                    p.Changes.All(c=>c.Kind=="bundle" && Approved(c.To,c.After)) &&
                    p.Changes.Select(c=>c.To).Distinct(Library.Ignore).Count()==p.Changes.Count,
                    "complete plan with distinct verified targets "+item.Number+" files="+p.Changes.Count);
            }
            foreach(var blocked in new[]{new[]{38,39},new[]{71,72}})
            {
                var bad=new ChangePlan(root,"Conflict");bad.Bind(scan);
                Deny(()=>graph.Append(bad,blocked.Select(i=>graph.Packages[i]).ToArray(),new SetupItem[0],token),
                    "one batch cannot enable both incompatible packages "+blocked[0]);
            }
            foreach(var skip in new[]{new[]{39,72},new[]{38,71}})
            {
                var selected=graph.Items.Where(x=>!skip.Contains(x.Number)).ToArray();
                var p=new ChangePlan(root,"Catalog");p.Bind(scan);graph.Append(p,selected,new SetupItem[0],token);
                Console.WriteLine("CATALOG "+selected.Length+" files "+p.Changes.Count+" folders "+p.NewFolders.Count);
                Journal.Apply(p);
                var after=Scan(root);var items=after.Setup.Items.Where(x=>!skip.Contains(x.Number)).ToArray();
                Check(items.All(i=>i.Active && i.Block=="") && after.Setup.Items.Count(x=>x.Active)==96,"all catalog packages active "+skip[0]);
                Check(items.All(i=>i.Owner.Removable),"all catalog packages removable "+skip[0]);
                var remove=Uninstall.Build(after,items.Select(i=>i.Owner),token);
                Check(remove.Changes.Count==p.Changes.Count && remove.Changes.All(c=>c.Kind=="retire"),"catalog receipts exact "+skip[0]);
                Journal.Apply(remove);
                Check(Scan(root).Setup.Items.Count(i=>i.CanInstall)==98,"all packages installable after removal "+skip[0]);
                Undo(root);Undo(root);Check(GameTree(root)==baseline,"all original files and directories intact "+skip[0]);
            }
        }
        static void CoreProvider()
        {
            string root=Path.Combine(run,"CoreProvider");Game(root);PhaseTwo.InstalledCore(root);
            CopyBundle(root,64);
            var provider=Make(root,Off+"basecomm.smx",Read(PhaseTwo.Reference(2,PluginDir+"basecomm.smx")));
            byte[] sample=Read(provider);
            string before=GameTree(root);
            var scan=Scan(root);var item=scan.Setup.Packages[64];
            Check(item.CanInstall && item.Needs.Any(x=>x.Item.State==InstallState.Disabled && x.Item.Name.Contains("basecomm")),
                "stock communication library verified by digest and registration before reactivation");
            var plan=scan.Setup.Plan(item,token);
            Check(plan.Changes.Count(c=>c.Kind=="move")==1 && plan.Changes.All(c=>!c.To.Contains("admin-")),"only stock provider requested by the consumer is moved");
            File.WriteAllBytes(provider,Read(PhaseTwo.Reference(37,ByNumber[37].Modules.Single())));
            Deny(()=>Journal.Apply(plan),"replaced dormant provider rejected at confirmation");
            Check(!Scan(root).Setup.Packages[64].CanInstall,"unrelated plugin under stock filename rejected");
            File.WriteAllBytes(provider,sample);Journal.Apply(plan);
            Check(Scan(root).Setup.Packages[64].Active && !File.Exists(provider),"restored platform provider and consumer become ready");
            Undo(root);Check(before==GameTree(root),"undo keeps original disabled platform state");
            var smx=ByNumber[64].Modules.Single();
            Make(root,smx,Read(PhaseTwo.Reference(64,smx)));
            var installed=Scan(root);
            Check(installed.Findings.Any(d=>d.Subject==installed.Setup.Packages[64].Owner && d.Group=="依赖"),
                "active plugin with disabled provider surfaced in diagnostics");
        }
        static void ExternalLibraryUI(Desktop ui,string libraryParent)
        {
            string root=Path.Combine(run,"FreshGame");
            Make(root,"left4dead2.exe",new byte[0]);Make(root,@"left4dead2\gameinfo.txt",Utf.GetBytes("game fixture"));
            string library=Path.Combine(libraryParent,"JS-MODS");
            string initial=GameTree(root),sources=Snapshot(library);
            var before=Scan(root);
            Check(before.Setup.Items.Count==0 && before.LegacyFolder=="" && before.LockReason=="","clean fixture without addons, addonlist or JS-MODS");
            ui.Display(before,0);ui.OpenPage("Install");
            var w=ui.Window;w.Width=1380;w.Height=886;w.UpdateLayout();
            Check(ui.Get<StackPanel>("EmptySource").IsVisible && ui.Get<Button>("SourceStart").IsEnabled,"installer offers library connection on a clean game");
            Shot(w,"clean-start");
            var path=ui.Get<TextBox>("PackagePath");var panel=ui.Get<StackPanel>("PackagePanel");
            Action<string> reload=name=>{
                Click(ui,name);
                WaitFor(()=>ui.Get<TextBox>("Root").IsEnabled && !ui.Get<ProgressBar>("Working").IsVisible,"external library scan");
            };
            Click(ui,"SourceStart");
            Check(panel.IsVisible && !ui.Get<Button>("SourceApply").IsEnabled,"empty source request disabled");
            path.Text=root;reload("SourceApply");
            Check(panel.IsVisible && ui.Get<TextBlock>("SourceHelp").Text.Contains("游戏目录") &&
                ui.Get<ListBox>("SetupRows").Items.Count==0,"reject overlapping game and source without changing the previous view");
            path.Text="\""+libraryParent+"\"";
            reload("SourceApply");
            var rows=ui.Get<ListBox>("SetupRows");
            Check(!panel.IsVisible && rows.Items.Count>=5 && ui.Get<Button>("BaseOnly").IsVisible,"accept quoted parent directory and locate external JS-MODS ("+
                (panel.IsVisible?ui.Get<TextBlock>("SourceHelp").Text:"library rows "+rows.Items.Count)+")");
            var graph=Library.Scan(root,s=>{},token,library);
            Check(graph.OutsidePackages==rows.Items.Count && graph.Items.All(e=>e.OutsideLibrary) &&
                graph.PackageLibrary==library && graph.LegacyFolder=="" && graph.Setup.Packages[60].CanInstall,
                "directly selected library resolves the same graph independent of JSGME records");
            var target=graph.Setup.Packages[60];
            ui.Get<TextBox>("SetupQuery").Text="投票换图";
            Check(rows.Items.Count==1 && ui.Get<Button>("SetupApply").IsEnabled && ui.Get<StackPanel>("NeedsRows").Children.Count==4,
                "desktop resolves platform and three requirements from the external folder");
            Shot(w,"external-source");
            Click(ui,"SelectPackages");
            Check(path.Text==library && ui.Get<Button>("SourceForget").IsVisible,"library path shown, can replace or disconnect");
            w.Width=850;w.Height=530;w.UpdateLayout();Shot(w,"compact-source");
            Check(path.ActualWidth>270 && ui.Get<Button>("SourceApply").IsEnabled,"source editor usable in compact mode");
            w.Width=1380;w.Height=886;
            path.Text=Path.Combine(run,"FolderThatIsGone");reload("SourceApply");
            Check(panel.IsVisible && rows.Items.Count==1,"bad replacement does not clear existing sources or selection");
            Click(ui,"SourceClose");
            var plan=graph.Setup.Plan(target,token);
            Check(plan.Packages.Count==5 && plan.Changes.Count>1100 && plan.Changes.All(c=>c.Kind=="bundle" &&
                c.Source.StartsWith(library+"\\",StringComparison.OrdinalIgnoreCase)) &&
                !Directory.Exists(Path.Combine(root,AddonsDir)) && !Directory.Exists(Journal.Store(root)),
                "fresh linked preview has no side effects, all sources point outside the game");
            Console.WriteLine("CLEAN external "+graph.OutsidePackages+" packages, install "+plan.Changes.Count+" files "+plan.NewFolders.Count+" folders");
            Journal.Apply(plan);
            var fresh=Library.Scan(root,s=>{},token,library);
            Check(fresh.Setup.Packages[60].Active && fresh.Setup.Packages[60].Owner.Removable &&
                fresh.Setup.Packages[60].Order.All(x=>x.Active) && !Directory.Exists(Path.Combine(root,"JS-MODS")) &&
                !File.Exists(Path.Combine(root,"JSGME.ini")) && !File.Exists(Path.Combine(root,Checklist)),
                "external platform and dependencies installed without writing old library, legacy index or addonlist");
            var erase=Uninstall.Build(fresh,new[]{fresh.Setup.Packages[60].Owner},token);
            Journal.Apply(erase);
            Check(!File.Exists(Path.Combine(root,ByNumber[60].Modules.Single())) && sources==Snapshot(library),"uninstallation leaves external packages untouched");
            Undo(root);
            Click(ui,"SelectPackages");reload("SourceForget");
            Check(!panel.IsVisible && File.Exists(Path.Combine(root,ByNumber[60].Modules.Single())) &&
                (string)ui.Get<Button>("SelectPackages").Content=="选择插件库…","disconnect keeps the installed files");
            var detached=Scan(root);
            Check(detached.Activity.Count==1 && detached.LegacyFolder=="","receipt readable with no joined source");
            Undo(root);
            Check(initial==GameTree(root) && sources==Snapshot(library) && !Directory.Exists(Path.Combine(root,"JS-MODS")),
                "rollback from detached source restores empty game and unchanged installer files");
            Deny(()=>LegacyScanner.OutsidePath(@"\\server\example",root),"external network source rejected");
            Deny(()=>LegacyScanner.OutsidePath(Path.GetDirectoryName(root),root),"ancestor source rejected");
            var missing=Library.Scan(root,s=>{},token,Path.Combine(run,"FolderThatIsGone"));
            Check(missing.LibraryProblem!="" && missing.Setup.Items.Count==0 && missing.LockReason=="","missing saved external library leaves local features available");
            string rel=ByNumber[60].Modules.Single();
            Make(root,Path.Combine("JS-MODS",ByNumber[60].Id,rel),new byte[]{0,1,2,3});
            var mixed=Library.Scan(root,s=>{},token,library);
            Check(mixed.ShadowedPackages==1 && !mixed.Setup.Packages[60].CanInstall && !mixed.Setup.Packages[60].Owner.OutsideLibrary,
                "a conflicting game-local package is reported and never replaced by an external copy");
            ui.Display(Scan(root),0);ui.OpenPage("Library");
        }
        static void InstallationUI(Desktop ui,ScanResult r)
        {
            var w=ui.Window;var setup=r.Setup;
            Check(setup!=null && setup.Items.Count==99 && setup.Items.Count(n=>n.CanInstall)==99,"clean library shows 99 actionable Windows packages including platform");
            Check(r.Items.Single(x=>x.LegacyPayload.Contains(Sm+@"configs\l4d2_admins_simple.cfg")).ActionName=="" &&
                !setup.Items.Any(x=>x.Spec.Files.Keys.Any(k=>Ignored(k))),"privileged account configs, databases, executables, archives and Linux files excluded");
            Click(ui,"NavPlugins");
            Check(ui.Get<Button>("GoInstall").IsVisible && r.ActiveSmx==0 && r.DisabledSmx==0,"empty module view offers installation");
            Shot(w,"empty-plugins");Click(ui,"GoInstall");
            var list=ui.Get<ListBox>("SetupRows");var input=ui.Get<TextBox>("SetupQuery");
            Check(ui.Get<Grid>("InstallPage").IsVisible && list.Items.Count==99 && ui.Get<Button>("BaseOnly").IsVisible,"installer opens with platform and complete local library");
            input.Text="l4d2_map_vote.smx";var row=(InstallationRow)list.SelectedItem;
            Check(list.Items.Count==1 && row.Item.Number==60 && row.Item.Order.Select(n=>n.Number).OrderBy(n=>n).SequenceEqual(new[]{2,17,19,20,60}),
                "compiled dependency graph for map vote includes platform and three libraries");
            Check(row.Item.Needs.Any(x=>x.Optional && x.Item.Number==61) && setup.Packages[97].Needs.Any(x=>x.Optional && x.Item.Number==103),
                "directly imported optional natives without SharedPlugin metadata detected");
            Check(row.Item.Needs.Single(x=>x.Item.Number==17).Reason.Contains("L4D_IsMissionFinalMap") &&
                row.Item.Needs.Single(x=>x.Item.Number==19).Reason.Contains("L4D2NativeVote") &&
                row.Item.Needs.Single(x=>x.Item.Number==20).Reason.Contains("SourceKeyValues") &&
                !row.Item.Needs.Any(x=>x.Reason.Contains("PbSetInt")),"native imports matched against exact provider registrations, not shared string literals");
            Check(ui.Get<StackPanel>("NeedsRows").Children.Count==4 && (string)ui.Get<Button>("SetupApply").Content=="安装并启用","each required provider appears once");
            ui.ChooseSetup(row.Item);Shot(w,"install");
            ui.ChooseSetup(setup.Packages[37]);
            Check(ui.Get<StackPanel>("OptionalRows").Children.Count==1 && setup.Packages[37].Order.Count==2,"optional provider visible and excluded from plan");
            Shot(w,"optional");
            foreach(int n in new[]{80,81,82,83,84})
                Check(setup.Packages[n].Needs.Any(x=>x.Item.Number==18 && !x.Optional && x.Reason.StartsWith("WH_On")),"forward callback "+n+" requires WeaponHandling");
            ui.ChooseSetup(setup.Packages[82]);Click(ui,"Theme");Shot(w,"forward-light");Click(ui,"Theme");
            ui.ChooseSetup(row.Item);w.Width=850;w.Height=530;w.UpdateLayout();Shot(w,"compact-install");
            var apply=ui.Get<Button>("SetupApply");var footer=apply.TranslatePoint(new Point(),w);
            Check(footer.Y+apply.ActualHeight<w.ActualHeight && footer.X+apply.ActualWidth<w.ActualWidth,"installer footer reachable in compact window");
            w.Width=1380;w.Height=886;w.UpdateLayout();
            input.Text="___unknown-plugin";
            Check(list.Items.Count==0 && !apply.IsEnabled,"empty search clears stale action");
            input.Clear();Click(ui,"NavLibrary");
        }
    }
}
#endif
