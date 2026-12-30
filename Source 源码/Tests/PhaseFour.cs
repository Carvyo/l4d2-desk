#if VERIFICATION
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static partial class PhaseThree
    {
        const string TestWorkshop=AddonsDir+@"workshop\";
        static void UninstallTests()
        {
            string root=Path.Combine(run,"Unload");Game(root);
            var pack=Verify.Bundle(1,true);
            var image=Utf.GetBytes("isolated jpg");
            var old=Make(root,Checklist,Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(
                "\"AddonList\"\r\n{\r\n// bytes to preserve\r\n\"addons\\workshop\\761.vpk\" \"0\" // keep\r\n\"Local.vpk\" \"1\"\r\n\"other.vpk\" \"0\"\r\n}\r\n")).ToArray());
            Make(root,TestWorkshop+"761.vpk",pack);
            string pic=Make(root,TestWorkshop+"761.jpg",image);
            Make(root,AddonsDir+"Local.vpk",Verify.Bundle(2,true));Make(root,AddonsDir+"Local.jpg",image);
            Make(root,AddonsDir+"other.vpk",pack);Make(root,TestWorkshop+"761_extra.jpg",image);
            Make(root,TestWorkshop+"761.txt",image);
            string original=Snapshot(root);
            var scan=Scan(root);
            Entry local=scan.Items.Single(x=>x.AddonKey=="Local.vpk"),remote=scan.Items.Single(x=>x.WorkshopId=="761");
            Check(local.Removable && !local.Switchable && remote.Removable && remote.Enabled==false,"manual pre-existing and disabled Workshop VPKs uninstall independently of switches");
            var picked=new[]{local,remote};
            var p=Uninstall.Build(scan,picked,token);
            Check(p.Changes.Count==5 && p.Changes.Count(c=>c.Kind=="list")==1 && p.WorkshopRemoval && p.SubscriptionIds.SequenceEqual(new[]{"761"}),"one list rewrite plus both VPKs and exact matching images");
            Check(p.Preview.Contains("761.jpg") && !p.Preview.Contains("761_extra.jpg") && Snapshot(root)==original,"preview excludes similarly named text and unrelated images");
            Deny(()=>Uninstall.Build(scan,new[]{new Entry{Path=remote.Path,AddonKey=remote.AddonKey}},token),"fabricated uninstall row rejected");
            Deny(()=>Uninstall.Build(Scan(root),picked,token),"stale uninstall rows rejected");
            Deny(()=>Target(root,TestWorkshop+"761.vpk"),"Workshop destinations remain forbidden to generic file import");
            foreach(string rel in new[]{@"left4dead2\gameinfo.txt",TestWorkshop+"not-id.vpk",PluginDir+"admin-flatfile.smx",AdminList,AddonsDir+@"..\bin\fake.vpk",AddonsDir+"pak01_dir.vpk",AddonsDir+"metamod.vdf",AddonsDir+@"sourcemod\configs\databases.cfg",@"left4dead2\cfg\sourcemod\sourcemod.cfg"})
                Deny(()=>Destination(root,rel,"erase"),"protected target "+rel);
            var main=p.Changes.First(x=>x.Kind=="erase");
            var target=main.To;main.To=AddonsDir+"other.vpk";
            Deny(()=>Journal.Apply(p),"target swapped after uninstall preview rejected");main.To=target;
            Make(root,TestWorkshop+"761.jpg",Utf.GetBytes("new image"));
            Deny(()=>Journal.Apply(p),"changed sidecar stops uninstall with no partial changes");
            Make(root,TestWorkshop+"761.jpg",image);
            Check(original==Snapshot(root) && !Journal.History(root).Any(),"no receipts or changes after rejected uninstall");
            scan=Scan(root);p=Uninstall.Build(scan,scan.Items.Where(x=>x.AddonKey!="other.vpk"),token);
            Journal.AfterStep=i=>{if(i==2)throw new IOException("isolated crash");};
            try{Deny(()=>Journal.Apply(p),"failed multi-file uninstall rolls back");}finally{Journal.AfterStep=null;}
            Check(Snapshot(root)==original && !Journal.History(root).Any(),"uninstall rollback restores exact list, VPK and previews");
            bool cut=false;
            Journal.AfterStep=i=>{if(i==1)throw new Journal.Interrupted();};
            try{Journal.Apply(p);}catch(Journal.Interrupted){cut=true;}finally{Journal.AfterStep=null;}
            Check(cut && Journal.History(root).First().Pending,"interrupted removal surfaces recoverable receipt");
            Undo(root);Check(Snapshot(root)==original,"resume interrupted removal reverses exact bytes");
            Journal.Apply(p);
            var states=AddonListEditor.Read(Read(old));
            Check(!File.Exists(pic) && !File.Exists(local.Path) && !File.Exists(remote.Path) && !File.Exists(Path.ChangeExtension(local.Path,".jpg")) &&
                states.Count==1 && !states["other.vpk"] && Library.Decode(Read(old)).Contains("// keep"),"full uninstall removes selected files and UTF-16 keys while preserving comments");
            Check(File.Exists(Path.Combine(root,TestWorkshop+"761_extra.jpg")) && File.Exists(Path.Combine(root,TestWorkshop+"761.txt")) &&
                Scan(root).Remnants.Count==0,"no residual image or stale record, unrelated files untouched");
            Make(root,TestWorkshop+"761.jpg",Utf.GetBytes("Steam regenerated"));
            var beforeUndo=Snapshot(root);
            Deny(()=>Undo(root),"external replacement blocks complete undo");
            Check(Snapshot(root)==beforeUndo,"undo preflights every uninstall file before writing");
            File.Delete(pic);Undo(root);Check(Snapshot(root)==original,"uninstall and undo byte-for-byte round trip");
            var keep=Path.Combine(run,"NoList");Game(keep);
            File.Delete(Path.Combine(keep,Checklist));Make(keep,AddonsDir+"nolisting.vpk",pack);
            var loose=Scan(keep);var nl=Uninstall.Build(loose,loose.Items,token);
            Make(keep,Checklist,Utf.GetBytes("AddonList {}"));
            Deny(()=>Journal.Apply(nl),"new checklist after preview invalidates removal");
            File.Delete(Path.Combine(keep,Checklist));Journal.Apply(nl);
            Check(!File.Exists(Path.Combine(keep,Checklist)) && !Scan(keep).Items.Any(),"manual package without a list uninstalls without creating one");Undo(keep);
            var deps=Path.Combine(run,"Dependencies");Game(deps);
            foreach(var id in new[]{BatchChanges.Support,BatchChanges.Skin})Make(deps,TestWorkshop+id+".vpk",pack);
            var d=Scan(deps);
            Deny(()=>Uninstall.Build(d,d.Items.Where(e=>e.WorkshopId==BatchChanges.Support),token),"dependency remains protected even when the listing is absent");
            var pair=Uninstall.Build(d,d.Items,token);Journal.Apply(pair);
            Check(!Scan(deps).Items.Any(),"uninstall dependency and dependent together");Undo(deps);
            var split=Path.Combine(run,"Split");Game(split);
            var directory=Verify.Bundle(1,false);
            int archive=Array.IndexOf(directory,(byte)0x7f,12)-1;
            Assert(archive>12 && directory[archive]==255,"expected archive index");
            directory[archive]=0;directory[archive+1]=0;
            Make(split,AddonsDir+"map_dir.vpk",directory);
            Check(!Scan(split).Items.Single().Removable,"incomplete archive cannot be silently half removed");
            Make(split,AddonsDir+"map_000.vpk",new byte[800]);Make(split,AddonsDir+"map_001.vpk",new byte[800]);
            var sr=Scan(split);var vs=Snapshot(split);var splitPlan=Uninstall.Build(sr,sr.Items,token);
            Check(splitPlan.Changes.Count==2 && !splitPlan.Preview.Contains("001.vpk"),"remove only archive volumes referenced by the actual directory tree");
            Journal.Apply(splitPlan);
            Check(File.Exists(Path.Combine(split,AddonsDir+"map_001.vpk")) && !File.Exists(Path.Combine(split,AddonsDir+"map_000.vpk")),"unreferenced archive-like file retained");
            Undo(split);Check(vs==Snapshot(split),"volume uninstall reversible");
            UninstallPlugins();Orphans();
        }
        static void UninstallPlugins()
        {
            string root=Path.Combine(run,"RemovePlugins");Game(root);
            Directory.CreateDirectory(Path.Combine(root,PluginDir,"disabled"));
            var source=Make(run,"isolated-extra.smx",Read(PhaseTwo.Reference(37,PluginDir+"l4d2_health_rewards.smx")));
            Journal.Apply(SmxImports.Import(Scan(root),new[]{source},token));
            var config=Make(root,@"left4dead2\cfg\sourcemod\isolated-extra.cfg",Utf.GetBytes("test \"4\""));
            var trans=Make(root,AddonsDir+@"sourcemod\translations\chi\isolated-extra.phrases.txt",Utf.GetBytes("translations"));
            Make(root,@"left4dead2\cfg\sourcemod\isolated-extra2.cfg",Utf.GetBytes("test \"5\""));
            var smx=Scan(root);string before=Snapshot(root);
            var plan=Uninstall.Build(smx,smx.PluginFiles,token);
            Check(plan.Companions.Count==2 && plan.Companions.All(x=>!x.Selected) && plan.Changes.Count==1,"same-name companions are optional, near matches ignored");
            Uninstall.IncludeChecked(plan);Journal.Apply(plan);
            Check(!File.Exists(smx.PluginFiles[0].Path) && File.Exists(config) && File.Exists(trans),"default removal retains unproven companion files");
            Undo(root);
            Deny(()=>Uninstall.Build(smx,smx.PluginFiles,token),"old file timestamps are not silently reused after an undo");
            smx=Scan(root);
            var all=Uninstall.Build(smx,smx.PluginFiles,token);
            foreach(var item in all.Companions)item.Selected=true;
            Uninstall.IncludeChecked(all);Journal.Apply(all);
            Check(!File.Exists(config) && !File.Exists(trans) && File.Exists(source),"confirmed companion uninstall keeps original downloaded SMX");
            var reinstalled=Make(root,PluginDir+"isolated-extra.smx",Read(source));
            var returned=Scan(root);
            var again=returned.PluginFiles.Single();
            Check(again.Removable && again.ImportId=="" && !again.Evidence.Contains("最新导入记录不一致"),"manual reinstall after removal has a fresh identity");
            Journal.Apply(Uninstall.Build(returned,returned.PluginFiles,token));
            Check(!File.Exists(reinstalled) && File.Exists(source),"reinstalled local plugin can be removed again");
            Undo(root);File.Delete(reinstalled);
            Undo(root);Check(before==Snapshot(root) && Scan(root).PluginFiles.Single().ImportId!="","SMX undo restores encrypted configuration and provenance");
            string pkg=Path.Combine(run,"RemoveOld");Game(pkg);PhaseTwo.InstalledCore(pkg);
            Make(pkg,"JSGME.ini",Utf.GetBytes("[MODS FOLDER]\r\nName=JS-MODS\r\n"));
            const string id="自选-击杀特感和女巫奖励血量(v1.1.4)(豆瓣酱な)";
            string[] files={PluginDir+"l4d2_health_rewards.smx",@"left4dead2\cfg\sourcemod\l4d2_health_rewards.cfg",AddonsDir+@"sourcemod\scripting\l4d2_health_rewards.sp"};
            Directory.CreateDirectory(Path.Combine(pkg,PluginDir,"disabled"));
            foreach(string file in files)
            {
                var b=Read(Path.Combine(Library.DefaultRoot,"JS-MODS",id,file));
                Make(pkg,Path.Combine("JS-MODS",id,file),b);
                Make(pkg,file,file.EndsWith(".cfg")?Utf.GetBytes("edited 1"):b);
            }
            var a=Scan(pkg);var saved=Snapshot(pkg);
            var uninstall=Uninstall.Build(a,a.Items.Concat(a.PluginFiles),token);
            Check(uninstall.Changes.Count==3 && uninstall.Preview.Contains("修改过"),"one canonical package from SMX and overview, including user-edited config");
            Journal.Apply(uninstall);
            Check(files.All(x=>File.Exists(Path.Combine(pkg,"JS-MODS",id,x)) && !File.Exists(Path.Combine(pkg,x))),"complete old package removal preserves the repository and journal");
            var retained=Scan(pkg).Items.Single(x=>x.Id==id);
            Check(retained.RemovalRecord!="" && retained.StateLabel=="已卸载" && !retained.Attention,"retained archive linked to receipt, not reported as a broken installation");
            Undo(pkg);Check(Snapshot(pkg)==saved,"old package uninstall reversible including custom config");
            a=Scan(pkg);
            Journal.Apply(BatchChanges.Build(a,Flags("-p:"+id),"disable",token));
            a=Scan(pkg);var disabled=Snapshot(pkg);
            Journal.Apply(Uninstall.Build(a,a.PluginFiles,token));
            Check(!Scan(pkg).PluginFiles.Any() && !File.Exists(Path.Combine(pkg,files[2])),"disabled old package unload removes all deployed companions");
            Undo(pkg);Check(disabled==Snapshot(pkg),"disabled layout restored by undo");
        }
        static void Orphans()
        {
            string root=Path.Combine(run,"Remnants");Game(root);
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/500.vpk\" \"1\" \"other.vpk\" \"0\" \"workshop/880.vpk\" \"1\" }"));
            Make(root,TestWorkshop+"500.jpg",new byte[]{1});Make(root,TestWorkshop+"501.jpg",new byte[]{2});
            Make(root,TestWorkshop+"880.jpg",new byte[]{3});Make(root,TestWorkshop+"880.vpk",Verify.Bundle(2,true));
            var scan=Scan(root);
            Check(scan.Remnants.Count==3 && scan.Remnants.Count(x=>x.Listed)==2 && scan.Remnants.Count(x=>x.HasImage)==2,"deduplicate missing entries and workshop JPGs, skip installed VPKs");
            var cleanup=Uninstall.Clean(scan,scan.Remnants,token);
            var back=Make(root,TestWorkshop+"500.vpk",Verify.Bundle(1,true));
            Deny(()=>Journal.Apply(cleanup),"Workshop download restored after preview blocks stale cleanup");
            File.Delete(back);
            Journal.AfterStep=i=>{if(i==1)Make(root,TestWorkshop+"500.vpk",Verify.Bundle(1,true));};
            try{Deny(()=>Journal.Apply(cleanup),"late download invalidates orphan cleanup after the last write");}
            finally{Journal.AfterStep=null;}
            Check(File.Exists(back) && File.Exists(Path.Combine(root,TestWorkshop+"500.jpg")) &&
                !Journal.History(root).Any(),"a late download is retained, unrelated removals rolled back");
            File.Delete(back);
            var prev=Snapshot(root);
            Journal.Apply(cleanup);
            Check(Scan(root).Remnants.Count==0 && File.Exists(Path.Combine(root,TestWorkshop+"880.jpg")) && AddonListEditor.Read(Read(Path.Combine(root,Checklist))).Count==1,"all confirmed orphans cleaned, healthy addon retained");
            Undo(root);Check(prev==Snapshot(root),"orphan cleanup undo exact");
        }
        static void ReadOnlyRemoval(Desktop ui,ScanResult r)
        {
            Console.WriteLine("UNINSTALL candidates="+r.Choices.Count(x=>x.Value.Removable)+" all="+r.Choices.Count+" remnants="+r.Remnants.Count);
            var plan=Uninstall.Build(r,r.Items.Where(x=>x.Removable),token);
            Check(plan.SubscriptionIds.Count==r.Workshop && plan.Changes.Count(c=>c.To.EndsWith(".jpg"))>=r.Workshop,"read-only installed Workshop images and packages reviewed");
            Console.WriteLine("READONLY files="+plan.Changes.Count(c=>c.Removing)+" rewrites="+plan.Changes.Count(c=>c.Kind=="list")+" optional="+plan.Companions.Count);
            var legacy=r.Items.FirstOrDefault(x=>x.Source=="JSGME" && x.AddonKey!="");
            if(legacy!=null)Check(legacy.Removable && legacy.LegacyPayload.All(x=>plan.Changes.Any(c=>c.To==x)),"real JSGME package maps mismatched thumbnail and VPK via verified inventory");
            var one=r.Items.First(x=>x.WorkshopId=="241090600");
            var few=new[]{one,r.Items.First(x=>x.Removable && x!=one)};
            var dialog=ui.RemovalReview(Uninstall.Build(r,few,token),"备份并卸载");
            Invisible(dialog);Shot(dialog,"uninstall");
            Check(Children<Button>(dialog).Any(b=>b.Name=="OpenSubscription") &&
                Children<Button>(dialog).Any(b=>b.Name=="Confirm" && !b.IsEnabled),"real preview has an explicit review and Steam unsubscribe link without opening it");
            dialog.Close();
        }
        static bool selectResiduals;
        static void RemovalUI(Desktop ui,string root,Action<string,bool> runAction)
        {
            Make(root,TestWorkshop+"5523.jpg",Utf.GetBytes("preview"));
            Make(root,AddonsDir+"second.vpk",Verify.Bundle(2,true,"local_demo"));
            string original=Snapshot(root);
            var r=Scan(root);ui.Display(r,0);
            Click(ui,"NavWorkshopNav");
            Check(ui.Get<Button>("Withdraw").IsVisible,"uninstall visible in Workshop");
            runAction("Withdraw",false);
            Check(original==Snapshot(root),"uninstall preview canceled with no writes");
            runAction("Withdraw",true);
            Check(Scan(root).Workshop==0 && !File.Exists(Path.Combine(root,TestWorkshop+"5523.jpg")),"Workshop uninstall via desktop clears thumbnail");
            Click(ui,"NoticeLink");runAction("Undo",true);
            Check(original==Snapshot(root),"desktop Workshop uninstall and undo");
            Click(ui,"NavLibrary");Click(ui,"Multi");Click(ui,"SelectVisible");
            Check(ui.Get<Button>("ManyOut").IsEnabled && !ui.Get<Button>("ManyOff").IsEnabled,"local uninstall without a checklist switch cannot enter batch toggles");
            runAction("ManyOut",true);
            Check(Scan(root).Items.All(x=>x.AddonKey=="") && !File.Exists(Path.Combine(root,TestWorkshop+"5523.jpg")),"mixed uninstall through desktop");
            Click(ui,"NoticeLink");runAction("Undo",true);
            Check(original==Snapshot(root),"mixed uninstall undo from desktop");
            string extra=Make(root,TestWorkshop+"6655.jpg",new byte[]{3});
            var originalList=Read(Path.Combine(root,Checklist));
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"1\" \"night_mission.vpk\" \"0\" \"workshop/23189999.vpk\" \"1\" \"workshop/326000001.vpk\" \"1\" }"));
            string other=Make(root,TestWorkshop+"23189999.jpg",new byte[]{8});
            var orphan=Scan(root);ui.Display(orphan,0);
            Click(ui,"NavInspect");
            var listed=Uninstall.Clean(orphan,orphan.Remnants.Where(x=>x.Listed && !x.HasImage),token);
            var listOnly=ui.RemovalReview(listed,"备份并清理");Invisible(listOnly);
            Check(listed.Changes.Count==1 && listed.Changes[0].Kind=="list" &&
                Children<TextBlock>(listOnly).Any(t=>t.Text.Contains("仅清理失效的清单记录")),"list-only cleanup does not show zero-file removal");
            listOnly.Close();
            var picker=ui.RemnantPicker(orphan);Invisible(picker);
            var next=Children<Button>(picker).Single(b=>b.Name=="PreviewRemnants");
            Check(!next.IsEnabled && ui.Get<Button>("CleanRemnants").IsVisible,"orphan review starts unchecked");
            Children<Button>(picker).First(b=>b.Name=="AllRemnants").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(next.IsEnabled && orphan.Remnants.Count==4 && orphan.Remnants.All(x=>x.Selected) && File.Exists(extra),"residue selection before preview leaves files intact");
            Shot(picker,"remnants");
            picker.Close();
            string originalOrphan=Snapshot(root);
            selectResiduals=true;
            try{runAction("CleanRemnants",true);}finally{selectResiduals=false;}
            Check(!File.Exists(extra) && !File.Exists(other) && !ui.Get<Button>("CleanRemnants").IsVisible &&
                AddonListEditor.Read(Read(Path.Combine(root,Checklist))).Count==1,"checked residue clean through real desktop selection and approval");
            Click(ui,"NoticeLink");runAction("Undo",true);
            Check(originalOrphan==Snapshot(root),"restore orphan through desktop history");
            File.Delete(other);File.Delete(extra);Make(root,Checklist,originalList);
            ResiduePages(ui);
            string source=Make(root,PluginDir+"isolated.smx",Read(PhaseTwo.Reference(37,PluginDir+"l4d2_health_rewards.smx")));
            string sidecar=Make(root,@"left4dead2\cfg\sourcemod\isolated.cfg",Utf.GetBytes("demo 1"));
            ui.Display(Scan(root),0);Click(ui,"NavPlugins");
            string stale=Snapshot(root);
            runAction("Withdraw",true);
            Check(!File.Exists(source) && !File.Exists(sidecar),"choose optional sidecar in real preview for unmanaged standalone plugin");
            Click(ui,"NoticeLink");runAction("Undo",true);
            Check(Snapshot(root)==stale,"desktop optional companion undo");
        }

        static void ResiduePages(Desktop ui)
        {
            var data=new ScanResult();
            for(int n=0;n<1207;n++)data.Remnants.Add(new Uninstall.Remnant{Key="workshop/"+(555000+n)+".vpk",HasImage=true});
            var dialog=ui.RemnantPicker(data);Invisible(dialog);
            Action<string> press=key=>{
                var control=Children<Button>(dialog).Single(b=>b.Name==key);
                Assert(control.IsEnabled,"disabled "+key);
                control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));dialog.UpdateLayout();
            };
            var search=Children<TextBox>(dialog).Single(t=>t.Name=="SearchRemnants");
            Func<CheckBox[]> boxes=()=>Children<CheckBox>(dialog).Where(b=>b.Tag is Uninstall.Remnant).ToArray();
            Check(boxes().Length==64,"only one orphan page constructed at a time");
            boxes()[0].IsChecked=true;press("NextRemnants");
            boxes()[0].IsChecked=true;press("PrevRemnants");
            Check(boxes()[0].IsChecked==true && data.Remnants[64].Selected,"checkbox state retained across pages");
            search.Text="556206";dialog.UpdateLayout();
            Check(boxes().Length==1 && boxes()[0].Tag==data.Remnants.Last(),"find orphan beyond the former 1000 item cutoff");
            press("AllRemnants");
            Check(data.Remnants.Count(r=>r.Selected)==3 && data.Remnants.Last().Selected,"select matching only retains two previous selections");
            search.Clear();dialog.UpdateLayout();press("AllRemnants");
            Check(data.Remnants.Count(r=>r.Selected)==256 && data.Remnants.Last().Selected,"group ceiling enforced across filters");
            press("ClearRemnants");
            Check(data.Remnants.All(r=>!r.Selected) && !Children<Button>(dialog).Single(b=>b.Name=="PreviewRemnants").IsEnabled,"clear includes hidden selections and disables preview");
            dialog.Close();
        }
        static void IdentityTests()
        {
            string steam=Path.Combine(run,"Client");
            Check(LocalSteam.Inspect(steam,0).Accounts.Count==0,"nonexistent Steam install falls back gracefully");
            Directory.CreateDirectory(Path.Combine(steam,@"userdata\12345678\550"));
            Directory.CreateDirectory(Path.Combine(steam,@"userdata\0\550"));
            Directory.CreateDirectory(Path.Combine(steam,@"userdata\4294967296\550"));
            Directory.CreateDirectory(Path.Combine(steam,@"userdata\not-a-user\550"));
            var one=LocalSteam.Inspect(steam,0);
            Check(one.Accounts.Count==1 && one.Suggested.Played && !one.Suggested.Current,"single 550 profile is an offline candidate, never labeled as logged in");
            Check(LocalSteam.Inspect(steam,34567891).Suggested==null,"unmatched running identity does not select sole offline candidate");
            Directory.CreateDirectory(Path.Combine(steam,@"userdata\24681357"));
            var both=LocalSteam.Inspect(steam,0);
            Check(both.Accounts.Count==2 && both.Suggested==null && both.Accounts[0].Played,"ambiguous multiple profiles do not auto-select");
            Check(LocalSteam.Inspect(steam,24681357).Suggested.Id==24681357,"active hint matched to a local directory takes precedence");
            Check(LocalSteam.Inspect(steam,11111111).Suggested==null,"unknown active account not guessed");
            var named=SteamIdentity.Parse("12345678");
            Check(named.Steam2=="STEAM_1:0:6172839" && named.Steam3=="[U:1:12345678]" && named.Steam64=="76561197972611406","known account number and Steam 2/3/64 rendering");
            foreach(uint value in new uint[]{1,2,3,9017,24681357,2147483662,4294967294})
            {
                var id=SteamIdentity.From(value);
                Check(new[]{id.Steam2,id.Steam2.Replace("STEAM_1","STEAM_0"),id.Steam3,id.Steam64,id.Account,"https://steamcommunity.com/profiles/"+id.Steam64+"/"}
                    .All(s=>SteamIdentity.Parse(s).Id==value),"public Steam forms round trip including high unsigned IDs");
            }
            foreach(var bad in new[]{"0","-10","#42","[G:1:555]","[U:0:42]","STEAM_2:0:1","STEAM_1:1:2147483648","4294967295",
                "4294967296","76561197960265728","103582791429521412","76561197972611406\r\nsm_admin","https://example.test/profiles/76561197972611406"})
                Check(SteamIdentity.Parse(bad)==null,"invalid, clan, temporary or command-like account rejected");
        }
        static byte[] AdminFixture(string root,string simple)
        {
            string folder=AdminFile.DirectoryKey;
            Make(root,PluginDir+"admin-flatfile.smx",new byte[]{4,5,6});
            Make(root,PluginDir+"adminmenu.smx",new byte[]{9,8,7});
            const string rights="reservation generic kick ban unban slay changemap cvars config chat vote password rcon cheats custom1 custom2 custom3 custom4 custom5 custom6 root";
            var flags=rights.Split(' ').Select((name,i)=>"\""+name+"\" \""+"abcdefghijklmnopqrstz"[i]+"\"");
            Make(root,folder+"admin_levels.cfg",Utf.GetBytes("Levels { Flags { "+string.Join(" ",flags)+" } }"));
            Make(root,folder+"admin_groups.cfg",Utf.GetBytes("Groups { \"Desk Team\" { \"flags\" \"bcj\" \"immunity\" \"20\" } \"Core\" { \"flags\" \"z\" \"immunity\" \"99\" } }"));
            Make(root,folder+"admins.cfg",Utf.GetBytes("/* \"identity\" \"STEAM_1:0:6172839\" */ Admins { }"));
            var raw=Utf.GetBytes(simple);Make(root,AdminList,raw);return raw;
        }
        static void AdminTests()
        {
            string root=Path.Combine(run,"Admins");Game(root);
            var id=SteamIdentity.Parse("12345678");
            Check(!AdminFile.Inspect(root).Editable,"missing SourceMod is read-only, no automatic installation");
            string sample="\ufeff// ignore \"STEAM_1:0:6172839\" \r\n\"!192.0.2.1\" \"b\" \"Do_Not_Echo\" ; test\r\n"+
                "\"STEAM_0:1:55\" \"bc\" \"private-token\"\r\n\"[U:1:222]\"   \"5:bc\"  // keep comment\r\n"+
                "\"STEAM_1:0:999\" \"@Desk Team\"\r\n; trailing comment";
            var raw=AdminFixture(root,sample);
            string list=Path.Combine(root,AdminList),file=AdminFile.DirectoryKey+"admins.cfg";
            string plain=Snapshot(root);
            var scan=Scan(root);var a=AdminFile.Inspect(root);
            Check(a.Editable && a.Definitions.Count==21 && a.Groups.Count==2 && a.Hidden==1 && a.Records.Count==3 && a.Find(id)==null,"comments ignored, unauthenticated or opaque identities hidden, flags mapped from file");
            Check(a.Find(SteamIdentity.Parse("222")).Writable && a.Find(SteamIdentity.Parse("1998")).Group=="Desk Team","Steam3 and named group recognized");
            Check(a.FullAccess("z") && a.FullAccess("@Core") && !a.FullAccess("@Desk Team") && !a.FullAccess("bc") &&
                a.SavedAccess(SteamIdentity.Parse("222")).Contains("部分权限"),"direct and inherited owner status separated from limited admin access");
            Deny(()=>a.Plan(scan,SteamIdentity.Parse("111"),"z",99,false,token),"password-bearing Steam entry protected");
            Deny(()=>a.Plan(scan,id,"z\";quit",0,false,token),"rights cannot inject lines or commands");
            Deny(()=>a.Plan(scan,id,"zz",0,false,token),"duplicate flag rejected");
            Deny(()=>a.Plan(scan,id,"@NotPresent",0,false,token),"unknown group rejected");
            Deny(()=>a.Plan(scan,id,"b",1000,false,token),"immunity out of range refused");
            Deny(()=>a.Plan(scan,id,"",0,true,token),"cannot revoke an absent administrator");
            var add=a.Plan(scan,id,"z",99,false,token);
            Check(add.Preview.Contains("全部权限") && !add.Preview.Contains("Do_Not_Echo") && !add.Preview.Contains("private-token") &&
                !add.Title.Contains(id.Account) && Snapshot(root)==plain,"admin preview omits secrets and has no side effects");
            Deny(()=>Target(root,AdminList),"admin target excluded from general writes");
            string roleFile=Path.Combine(root,AdminFile.DirectoryKey+"admin_levels.cfg");
            byte[] saved=Read(roleFile);File.AppendAllText(roleFile,"\n// altered");
            Deny(()=>Journal.Apply(add),"changed flag definitions invalidate administrator preview");File.WriteAllBytes(roleFile,saved);
            var older=Read(Path.Combine(root,file));
            var advanced=Make(root,file,Utf.GetBytes("Admins { \"Opaque\" { \"identity\" \"STEAM_0:0:6172839\" \"auth\" \"steam\" \"password\" \"hidden\" } }"));
            Deny(()=>Journal.Apply(add),"new administrator in alternate file blocks stale plan");
            var other=AdminFile.Inspect(root);
            Check(other.Find(id)!=null && !other.Find(id).Writable,"cross-file Steam2 universe normalization prevents duplicates");
            Deny(()=>other.Plan(scan,id,"z",99,false,token),"complex record cannot be shadowed");
            File.WriteAllBytes(advanced,older);Journal.Apply(add);
            Check(Read(list).SequenceEqual(raw.Concat(Utf.GetBytes("\r\n\"STEAM_1:0:6172839\"\t\"99:z\"\r\n"))),"add preserves UTF-8 BOM, CRLF, untouched password and comments");
            var receipt=Journal.History(root).Single();var backup=Path.Combine(receipt.Folder,"000.before");
            Check(!Read(backup).SequenceEqual(raw) && !Utf.GetString(Read(backup)).Contains("Do_Not_Echo") && !receipt.Describe.Contains("6172839"),"encrypted original and no account in history title");
            var inserted=Snapshot(root);
            var after=AdminFile.Inspect(root);
            var row=after.Find(id);
            Check(row.Level==99 && row.Flags=="z" && after.Elevated(row.Flags) && after.Elevated("@Core"),"explicit root and inherited full permissions identified");
            Deny(()=>after.Plan(scan,id,"z",99,false,token),"no duplicate or empty permission update");
            var amend=after.Plan(scan,SteamIdentity.Parse("222"),"@Desk Team",10,false,token);Journal.Apply(amend);
            Check(Utf.GetString(Read(list)).Contains("\"[U:1:222]\"   \"10:@Desk Team\"  // keep comment"),"only selected permission field edited; id format, spaces and inline comment preserved");
            var remove=AdminFile.Inspect(root).Plan(scan,id,"",0,true,token);Journal.Apply(remove);
            Check(AdminFile.Inspect(root).Find(id)==null && Utf.GetString(Read(list)).Contains("private-token"),"revoke only removes one editable row");
            Undo(root);Undo(root);Check(Snapshot(root)==inserted,"undo revoke and edit exactly");
            var protectedBytes=Read(backup);File.WriteAllBytes(backup,new byte[]{1,2,3});
            Deny(()=>Undo(root),"corrupt protected backup blocks restore");
            Check(Snapshot(root)==inserted,"failed decrypt never modifies game");
            File.WriteAllBytes(backup,protectedBytes);Undo(root);Check(Snapshot(root)==plain,"protected rollback restores original bytes");
            File.WriteAllText(list,"STEAM_0:1:44 bc\n[U:1:89] z\n",Utf);
            var dual=AdminFile.Inspect(root);
            Check(dual.Records.Count==2 && dual.Records.All(x=>!x.Writable),"duplicate Steam2 and Steam3 records remain read-only");
            File.WriteAllText(list,"\"STEAM_1:0:31\" \"missing\n",Utf);
            Check(!AdminFile.Inspect(root).Editable,"malformed simple list fails closed");
            var gb=Encoding.GetEncoding(936).GetBytes("// 中文备注\nSTEAM_1:0:12 b\n");File.WriteAllBytes(list,gb);
            var gbPlan=AdminFile.Inspect(root).Plan(scan,SteamIdentity.Parse("24"),"bcjk",0,false,token);Journal.Apply(gbPlan);
            Check(Encoding.GetEncoding(936).GetString(Read(list))=="// 中文备注\nSTEAM_1:0:12 bcjk\n","GBK comment and bare syntax preserved");Undo(root);
            Make(root,PluginDir+"admin-sql-threaded.smx",new byte[]{1});
            Check(!AdminFile.Inspect(root).Editable,"other active SQL provider prevents conflicting grants");
            var presets=Path.Combine(run,"Basevotes");Game(presets);
            string vote=Make(presets,@"left4dead2\cfg\sourcemod\basevotes.cfg",Utf.GetBytes("sm_vote_ban \"0.60\"\nsm_voteban_time \"30\"\nsm_custom \"secret\"\n"));
            var options=Scan(presets);var settings=options.Configs.Single().Options;
            Check(settings.Count==2 && settings[0].Problem("0.049")!="" && settings[0].Problem("0.500")==""
                && settings[0].Problem("1.01")!="" && settings[1].Problem("-1")!="" && settings[1].Problem("1.5")!="","numeric thresholds and minutes validated, unknown settings excluded");
            settings[0].Draft="0.85";settings[1].Draft="0";
            var votes=ConfigFile.Plan(options,token);
            Check(votes.Preview.Contains("永久") && !votes.Preview.Contains("secret"),"permanent vote-ban warning and unrelated lines omitted from review");
            Journal.Apply(votes);
            Check(Utf.GetString(Read(vote))=="sm_vote_ban \"0.85\"\nsm_voteban_time \"0\"\nsm_custom \"secret\"\n","only selected vote settings updated");Undo(presets);
            var declared=Utf.GetBytes("// Minimum : 0.70\n// Minimum: \"0.60\"\n// MAXIMUM: 0.9 // threshold\nsm_vote_ban \"0.80\"\n"+
                "// Minimum: \"3\nsm_voteban_time \"5\"\n// Maximum: not_a_number\nsm_vote_map \"0.70\"\nsm_vote_kick \"0.65\"\n");
            File.WriteAllBytes(vote,declared);
            var constrained=Scan(presets);
            var cfg=constrained.Configs.Single();
            var threshold=cfg.Options.Single(x=>x.Key=="sm_vote_ban");
            Check(threshold.Min=="0.7"&&threshold.Max=="0.9"&&threshold.Problem("0.7")==""&&threshold.Problem("0.9")=="",
                "spaced, repeated and unquoted bounds use the strictest values");
            Check(cfg.Conflicts.Count==2&&cfg.Options.Count==2&&cfg.Options.Any(x=>x.Key=="sm_vote_kick")&&
                constrained.Findings.Any(f=>f.Body.Contains("sm_vote_map")&&f.Body.Contains("sm_voteban_time")),
                "malformed bounds block only affected entries and surface their names");
            threshold.Draft="0.68";
            Deny(()=>ConfigFile.Plan(constrained,token),"editor cannot write below the declared threshold");
            var restore=new ChangePlan(presets,"fixture");restore.Bind(constrained);
            var values=ConfigFile.Capture(constrained);values["basevotes.cfg/sm_vote_ban"]="0.91";
            Deny(()=>ConfigFile.Append(constrained,restore,values,token),"preset cannot exceed a local maximum");
            Check(Read(vote).SequenceEqual(declared),"rejected parameter changes leave the file intact");
        }

        static void ReadOnlyIdentity(Desktop ui,ScanResult scan)
        {
            var settings=scan.Configs.Where(f=>new[]{"basevotes.cfg","funcommands.cfg","funvotes.cfg","left4dhooks.cfg"}.Contains(f.File)).ToArray();
            Check(settings.Length==4 && settings.Sum(f=>f.Options.Count)==22,"all four additional SourceMod files and 22 numeric settings recognized");
            var a=AdminFile.Inspect(scan.Root);
            var local=LocalSteam.Discover();
            Console.WriteLine("ADMIN ready="+a.Editable+" flags="+a.Definitions.Count+" groups="+a.Groups.Count+
                " local candidates="+local.Accounts.Count+" with 550="+local.Accounts.Count(x=>x.Played));
            Check(a.Editable && a.Definitions.Count>0,"installed SourceMod administrator rules parsed without writing");
            Check(local.Accounts.All(x=>SteamIdentity.Parse(x.Steam64).Id==x.Id),"local identity round trips; no values logged");
            Click(ui,"NavPlugins");
            ui.Get<ListBox>("Items").SelectedItem=scan.PluginFiles.First(x=>x.PathName=="admin-flatfile.smx");
            Click(ui,"GoAdmins");
            Check(ui.Get<TextBox>("AdminInput").Text=="" && !ui.Get<Button>("ApplyAdmin").IsEnabled,"admin entry point never grants privileges on open");
            Click(ui,"NavSettings");Click(ui,"ConfigAdmins");
            Check(ui.Get<Grid>("AdminsPage").IsVisible,"administrator shortcut from configuration editor");
            Click(ui,"AdminCommands");
            Check(ui.CurrentConfig.File=="funcommands.cfg" && Children<ComboBox>(ui.Get<StackPanel>("OptionFields")).Count()==3,"admin actions shortcut and three localized target pickers");
            Click(ui,"ConfigAdmins");Click(ui,"AdminVotes");
            Check(ui.CurrentConfig.File=="basevotes.cfg" && Children<TextBlock>(ui.Get<StackPanel>("OptionFields")).Any(x=>x.Text.Contains("% 赞成")),"vote fractions render as percentages");
            Shot(ui.Window,"votes");
            var catalog=ui.Get<ListBox>("Configs");
            var row=(ListBoxItem)catalog.ItemContainerGenerator.ContainerFromItem(ui.CurrentConfig);
            var y=row.TranslatePoint(new Point(),catalog).Y;
            Check(y>=-1 && y+row.ActualHeight<=catalog.ActualHeight+1,"selected vote file is inside the viewport following an administrator shortcut "+y+" + "+row.ActualHeight+" / "+catalog.ActualHeight);
            ui.Get<TextBox>("ConfigQuery").Text="l4d2_addons_eclipse";
            Check(Children<ComboBox>(ui.Get<StackPanel>("OptionFields")).Any(x=>x.Items.Count==3),"addon mode has negative-one, zero and one choices");
            ui.Get<TextBox>("ConfigQuery").Text="bots_limit";ui.Get<TextBox>("ConfigQuery").Clear();
            Click(ui,"NavLibrary");
        }
        static void AdminUI(Desktop ui,string root,Action<string,bool> action)
        {
            string fake=Path.Combine(run,"DemoSteam");
            Directory.CreateDirectory(Path.Combine(fake,@"userdata\12345678\550"));
            ui.TestSteam=()=>LocalSteam.Inspect(fake,0);
            AdminFixture(root,"// Demo only\r\n\"STEAM_1:1:4567382\" \"bcjk\"\r\n\"[U:1:36000941]\" \"20:@Desk Team\"\r\n");
            string original=Snapshot(root);
            ui.Display(Scan(root),0);
            Click(ui,"NavAdmins");
            Check(ui.Get<TextBlock>("MineUID").Text=="12345678" && ui.Get<TextBlock>("MineSteam2").Text=="STEAM_1:0:6172839" &&
                ui.Get<TextBlock>("MineSteam64").Text=="76561197972611406" && ui.Get<TextBlock>("MineSteam3").Text=="[U:1:12345678]","mock identity rendered in all four public formats");
            var role=ui.Get<ComboBox>("AdminRole");
            var value=ui.Get<TextBox>("AdminInput");
            var level=ui.Get<TextBox>("AdminLevel");
            var save=ui.Get<Button>("ApplyAdmin");
            Check(value.Text=="" && !save.IsEnabled && role.SelectedIndex==0 && level.Text=="0","no automatic grant, basic role default");
            var guide=ui.Guide();Invisible(guide);
            Check((string)((ListBox)guide.FindName("GuideTopics")).SelectedItem=="管理员与本机 UID","administrator context help");
            guide.Close();
            value.Text="STEAM_0:1:4567382";
            Check(!save.IsEnabled && ui.Get<Button>("OpenExistingAdmin").IsVisible,"alternate identity cannot duplicate a current administrator");
            value.Text="#123";
            Check(!save.IsEnabled,"in-game userid rejected");
            value.Clear();Click(ui,"UseIdentity");
            Check(value.Text=="STEAM_1:0:6172839" && save.IsEnabled && Snapshot(root)==original,"autofill modifies only the draft");
            role.SelectedIndex=1;level.Text="10";
            Shot(ui.Window,"admins");
            Click(ui,"Theme");Shot(ui.Window,"admins-light");Click(ui,"Theme");
            ui.Window.Width=880;ui.Window.Height=575;ui.Window.UpdateLayout();Shot(ui.Window,"small-admins");
            Check(save.IsVisible && save.ActualWidth>0 && ui.Get<Button>("NavAdmins").ActualWidth>0,"administrator actions at narrow size");
            foreach(int height in new[]{550,575,610,720,768,810,855})
            {
                ui.Window.Height=height;
                ui.Window.UpdateLayout();WaitFor(()=>ui.Window.ActualHeight>0,"measure navigation");
                var rail=ui.Get<ScrollViewer>("RailScroll");
                Check(rail.ScrollableHeight<1 && ui.Get<Button>("NavHistory").ActualHeight>=23,"all navigation targets fit at height "+height);
            }
            ui.Window.Width=1380;ui.Window.Height=886;ui.Window.UpdateLayout();
            Click(ui,"OwnerPreset");
            Check(role.SelectedIndex==2 && !ui.Get<Button>("OwnerPreset").IsVisible && Snapshot(root)==original,
                "quick owner action only prepares a draft");
            Check(level.Text=="99" && ui.Get<TextBlock>("AdminRoleHint").Text.Contains("高权限"),"root must be an explicit choice, warning visible");
            action("ApplyAdmin",false);
            Check(Snapshot(root)==original && save.IsEnabled,"admin cancel preserves draft and writes nothing");
            role.SelectedIndex=1;level.Text="xyz";
            Check(!save.IsEnabled,"invalid immunity prevents preview");
            level.Text="10";action("ApplyAdmin",true);
            var id=SteamIdentity.Parse("12345678");
            var added=AdminFile.Inspect(root).Find(id);
            Check(added.Flags=="bcjk" && added.Level==10,"add administrator via actual modal");
            var list=ui.Get<ListBox>("AdminRoster");
            list.SelectedItem=list.Items.Cast<AdminRecord>().Single(x=>x.Account.Id==id.Id);
            var checkbox=Children<CheckBox>(ui.Get<System.Windows.Controls.Primitives.UniformGrid>("AdminFlags")).Single(x=>(char)x.Tag=='d');
            checkbox.IsChecked=true;checkbox.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,checkbox));
            Check(role.SelectedIndex==3 && save.IsEnabled,"flag checkbox switches to custom role");
            action("ApplyAdmin",true);
            Check(AdminFile.Inspect(root).Find(id).Flags=="bcdjk","individual flag edit applied without changing identity");
            Click(ui,"UseIdentity");
            Check(value.IsReadOnly && ui.Get<Button>("RevokeAdmin").IsVisible,"reselecting own account opens existing record");
            action("RevokeAdmin",true);
            Check(AdminFile.Inspect(root).Find(id)==null,"revoke via actual modal");
            Click(ui,"NoticeLink");
            for(int i=0;i<3;i++)action("Undo",true);
            Check(Snapshot(root)==original,"three administrator operations reversed exactly");
        }
    }
}
#endif
