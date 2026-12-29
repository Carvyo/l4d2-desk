#if VERIFICATION
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static class PhaseTwo
    {
        static int count;
        static void Check(bool ok, string label)
        {
            if(!ok)throw new Exception("FAIL: "+label);
            count++; Console.WriteLine("PASS "+label);
        }
        static void Deny(Action action, string label)
        {
            try {action();}
            catch(Exception ex) when(ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.Cryptography.CryptographicException)
            {Check(true,label);return;}
            throw new Exception("Expected refusal: "+label);
        }
        static ScanResult Scan(string path)=>Library.Scan(path,s=>{},CancellationToken.None);
        static void Put(string root,string relative,byte[] content)
        {
            var target=Path.GetFullPath(Path.Combine(root,relative));
            Assert(target.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),"test path");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using(var f=File.Open(target,FileMode.CreateNew,FileAccess.Write)) f.Write(content,0,content.Length);
        }
        static string Snapshot(string root)=>string.Join("|",Directory.GetFiles(root,"*",SearchOption.AllDirectories).OrderBy(x=>x).Select(x=>x+":"+Hash(x)));
        static void Back(string root)=>Journal.Undo(root,Journal.History(root).First().Id);
        static void TransactionChecks(string run)
        {
            var root=Path.Combine(run,"game");
            var original=Encoding.GetEncoding(936).GetBytes("\"AddonList\"\r\n{\r\n\t\"本地测试.vpk\" \"1\"\r\n\t\"workshop\\123456.vpk\" \"1\" // preserve\r\n}\r\n");
            Put(root,Checklist,original);
            Put(root,"left4dead2.exe",new byte[0]);Put(root,@"left4dead2\gameinfo.txt",new byte[0]);
            Put(root,AddonsDir+@"workshop\123456.vpk",Verify.Bundle(2,true,"workshop01"));
            Put(root,AddonsDir+"本地测试.vpk",Verify.Bundle(1,false,"local01"));
            string list=Path.Combine(root,Checklist);
            var a="甲.vpk";var b="乙.vpk";
            Put(run,a,Verify.Bundle(1,false,"new01"));Put(run,b,Verify.Bundle(2,true,"new02"));
            var sources=new[]{Path.Combine(run,a),Path.Combine(run,b)};
            var untouched=Snapshot(root);var r=Scan(root);
            Check(r.Items.Single(x=>x.Source=="本地").ActionName=="","unattributed local VPK is read-only");
            var item=r.Items.Single(x=>x.WorkshopId=="123456");var plan=ContentActions.Toggle(r,item);
            Check(Snapshot(root)==untouched && !Directory.Exists(Journal.Store(root)),"preview creates no game files or history");
            Check(plan.Changes.Count==1 && plan.Changes[0].Bytes.Zip(original,(x,y)=>x!=y).Count(x=>x)==1,"one toggle changes only one checklist byte");
            Journal.Apply(plan);
            Check(!AddonListEditor.Read(Read(list))[item.AddonKey] && Journal.History(root).Count==1,"workshop toggle and persistent history");
            Deny(()=>Journal.Apply(plan),"reject replay of stale plan");
            var switched=Read(list);File.AppendAllText(list,"// external update");var altered=Hash(list);
            Deny(()=>Back(root),"do not overwrite external edit during undo");
            Check(Hash(list)==altered,"external edit intact");
            File.WriteAllBytes(list,switched);Back(root);
            Check(Snapshot(root)==untouched && Journal.History(root).Count==0,"restore original checklist including GBK and comments");
            File.AppendAllText(list,"// after preview");Deny(()=>Journal.Apply(plan),"checklist altered after preview");File.WriteAllBytes(list,original);
            Deny(()=>new ChangePlan(root,"bad").Add(sources[0],@"left4dead2\addons\..\evil.vpk"),"reject traversal");
            Deny(()=>new ChangePlan(root,"bad").Add(sources[0],@"left4dead2\cfg\autoexec.cfg"),"protect unrelated config");
            Deny(()=>new ChangePlan(root,"bad").Add(sources[0],@"left4dead2\addons\workshop\1.vpk"),"protect workshop cache");
            Deny(()=>new ChangePlan(root,"bad").Move(PluginDir+"a.smx",PluginDir+"b.smx"),"reject non-toggle move");
            Put(run,"broken.vpk",new byte[5]);Put(run,"split_dir.vpk",Verify.Bundle(1,false));
            Deny(()=>ContentActions.Import(r,new[]{Path.Combine(run,"broken.vpk")},CancellationToken.None),"truncated package");
            Deny(()=>ContentActions.Import(r,new[]{Path.Combine(run,"split_dir.vpk")},CancellationToken.None),"external VPK volumes");
            Put(run,"other.vpk",Verify.Bundle(1,true,"local01"));
            Deny(()=>ContentActions.Import(r,new[]{Path.Combine(run,"other.vpk")},CancellationToken.None),"duplicate chapter");
            Put(run,"本地测试.vpk",Verify.Bundle(1,true,"different"));
            Deny(()=>ContentActions.Import(r,new[]{Path.Combine(run,"本地测试.vpk")},CancellationToken.None),"duplicate filename");
            Put(run,"unsafe.vpk",Verify.Bundle(1,true,"../outside"));
            Deny(()=>ContentActions.Import(r,new[]{Path.Combine(run,"unsafe.vpk")},CancellationToken.None),"reject VPK traversal names");
            var imports=ContentActions.Import(r,sources,CancellationToken.None);
            Check(imports.Changes.Count==3 && Snapshot(root)==untouched,"batch preview with two source packages");
            var old=File.ReadAllBytes(sources[1]);File.AppendAllText(sources[1],"!");
            Deny(()=>Journal.Apply(imports),"reject altered source before application");File.WriteAllBytes(sources[1],old);
            Journal.AfterStep=i=>{if(i==0)throw new IOException("injected IO error");};
            try { Deny(()=>Journal.Apply(imports),"injected failure mid-import"); }finally{Journal.AfterStep=null;}
            Check(Snapshot(root)==untouched && Journal.History(root).Count==0,"automatic rollback after first addition");
            Journal.AfterStep=i=>{if(i==1)throw new Journal.Interrupted();};
            try{Journal.Apply(imports);throw new Exception("fault hook not called");}catch(Journal.Interrupted){}finally{Journal.AfterStep=null;}
            Check(Journal.History(root).Single().Pending,"recoverable journal for interrupted batch");
            Deny(()=>Journal.Apply(imports),"new writes blocked until recovery");Back(root);
            Check(Snapshot(root)==untouched,"interrupted batch fully restored");
            Journal.Apply(imports); var loaded=Scan(root);
            var rows=loaded.Items.Where(x=>x.Source=="手动导入").ToArray();
            Check(rows.Length==2 && rows.All(x=>x.Map && x.Enabled==true && x.ImportId.Length>0 && x.Evidence.Contains("原文件")),"import origin, group and enabled state persist");
            var importId=Journal.HeadId(root);var grouped=ContentActions.Toggle(loaded,rows[0],true);Journal.Apply(grouped);
            Check(Scan(root).Items.Count(x=>x.Source=="手动导入" && x.Enabled==false)==2,"group toggle in place");
            Deny(()=>Journal.Undo(root,importId),"prevent out-of-order undo");Back(root);
            Check(Scan(root).Items.Count(x=>x.Source=="手动导入" && x.Enabled==true)==2,"undo group toggle");
            var added=rows[0].Path;var data=Read(added);File.AppendAllText(added,"changed");var changed=Snapshot(root);
            Deny(()=>Back(root),"modified import blocks whole reversal");Check(Snapshot(root)==changed,"no partial reversal on conflict");
            File.WriteAllBytes(added,data);Back(root);
            Check(Snapshot(root)==untouched && sources.All(File.Exists),"undo import; downloads and game snapshot intact");
            var stamp=Path.Combine(root,"JSGME.ini");File.WriteAllText(stamp,"[MODS FOLDER]\r\nName=JS-MODS");
            Deny(()=>Journal.Apply(imports),"old manager changed after preview");
            PluginCopy(run);
        }
        // The generated suite supplies its own library and requires no installed game.
        static string testLibrary;
        internal static string TestLibrary
        {
            get { return testLibrary ?? Path.Combine(Library.DefaultRoot,"JS-MODS"); }
            set { testLibrary=value; }
        }
        internal static string TestPlatform=null;
        internal static string Reference(int number,string key)=>Path.Combine(number==2 && TestPlatform!=null?TestPlatform:TestLibrary,PluginCatalog.ByNumber[number].Id,key);
        internal static void InstalledCore(string root)
        {
            Assert(Path.GetFullPath(root).StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase),"fixture root");
            Directory.CreateDirectory(Path.Combine(root,PluginDir,"disabled"));
            foreach(var key in PluginSetup.Core.Concat(new[]{"dhooks.ext.dll","sdktools.ext.2.l4d2.dll","sdkhooks.ext.2.l4d2.dll",
                "topmenus.ext.dll","geoip.ext.dll","regex.ext.dll","clientprefs.ext.dll"}.Select(n=>PluginCatalog.Ext+n)))
                Put(root,key,Read(Reference(2,key),16777216));
        }
        static void PluginCopy(string run)
        {
            string root=Path.Combine(run,"copy");
            Put(root,"left4dead2.exe",new byte[0]);Put(root,@"left4dead2\gameinfo.txt",new byte[0]);
            var ini=Encoding.ASCII.GetBytes("[MODS FOLDER]\r\nName=JS-MODS\r\n");Put(root,"JSGME.ini",ini);
            Put(root,Checklist,Encoding.ASCII.GetBytes("AddonList { }"));
            const string hp="自选-击杀特感和女巫奖励血量(v1.1.4)(豆瓣酱な)";
            const string smx=PluginDir+"l4d2_health_rewards.smx";
            const string cfg=@"left4dead2\cfg\sourcemod\l4d2_health_rewards.cfg";
            const string sp=@"left4dead2\addons\sourcemod\scripting\l4d2_health_rewards.sp";
            string off=Path.Combine(root,PluginDir+@"disabled\l4d2_health_rewards.smx");
            Directory.CreateDirectory(Path.GetDirectoryName(off));Directory.CreateDirectory(Path.Combine(root,Path.GetDirectoryName(cfg)));Directory.CreateDirectory(Path.Combine(root,Path.GetDirectoryName(sp)));
            foreach(var key in new[]{smx,cfg,sp})
            {
                var original=Path.Combine(Library.DefaultRoot,"JS-MODS",hp,key);
                Put(root,Path.Combine("JS-MODS",hp,key),Read(original));
            }
            Check(Scan(root).Setup.Packages[37].Block.Contains("平台"),"SMX with no platform and no local source cannot be activated");
            InstalledCore(root);
            var before=Snapshot(root);var r=Scan(root);var owner=r.Items.Single(x=>x.Id==hp);
            Check(owner.ActionName=="安装并启用","real legacy payload isolated, new-install eligibility");
            var plan=ContentActions.Toggle(r,owner);Journal.Apply(plan);
            var installed=Snapshot(root);
            Check(Scan(root).MatchedPackages==1 && File.Exists(Path.Combine(root,smx)),"install complete old package into empty copy");
            var personal=Path.Combine(root,cfg);var raw=Read(personal);File.AppendAllText(personal,"\r\n// simulated personal value\r\n");var saved=Hash(personal);
            r=Scan(root);plan=ContentActions.Toggle(r,r.PluginFiles.Single());
            Check(plan.Changes.Count==1 && plan.Preview.Contains("配置"),"preview only SMX movement with modified settings");
            Journal.Apply(plan);Check(!File.Exists(Path.Combine(root,smx)) && File.Exists(off) && Hash(personal)==saved,"disable SMX, retain user configuration");
            r=Scan(root);Check(r.PluginFiles.Single().Source=="JSGME" && r.Items.Single(x=>x.Id==hp).ActionName=="恢复插件","recover displaced plugin provenance");
            Journal.Apply(ContentActions.Toggle(r,r.Items.Single(x=>x.Id==hp)));
            Check(File.Exists(Path.Combine(root,smx)) && Hash(personal)==saved,"enable SMX, retain user configuration");
            Back(root);Back(root);Deny(()=>Back(root),"old install rollback refuses personal config change");
            Check(Hash(personal)==saved,"custom config not overwritten");File.WriteAllBytes(personal,raw);
            Check(installed==Snapshot(root),"complete rollback of disable/enable pair");Back(root);
            Check(before==Snapshot(root),"old package uninstall via undo, old library preserved");
            const string auto="自选-换图类(自动换图)(v1.0.5)(Alex Dragokas, fdxx, sorallll)";
            const string mapData=@"left4dead2\addons\sourcemod\data\map_changer.cfg";
            Directory.CreateDirectory(Path.Combine(root,Path.GetDirectoryName(mapData)));
            foreach(var key in new[]{mapData,PluginDir+"map_changer.smx",@"left4dead2\addons\sourcemod\scripting\map_changer.sp",@"left4dead2\cfg\sourcemod\map_changer.cfg"})
                Put(root,Path.Combine("JS-MODS",auto,key),Read(Path.Combine(Library.DefaultRoot,"JS-MODS",auto,key)));
            Check(Scan(root).Setup.Packages[61].Block.Contains("Hooks"),"map changer requires imported Left 4 DHooks");
            foreach(var file in PluginCatalog.ByNumber[17].Files.Keys)
                Put(root,file,Read(Reference(17,file)));
            string initial=Snapshot(root);r=Scan(root);owner=r.Items.Single(x=>x.Id==auto);
            Check(owner.ActionName=="安装并启用","real automatic map-change package recognized in isolated copy");
            var mapPlan=ContentActions.Toggle(r,owner);
            Check(mapPlan.Changes.Count==4 && mapPlan.Changes.Any(c=>c.To==mapData),"only exact map data file is permitted");
            Deny(()=>Target(root,@"left4dead2\addons\sourcemod\data\other.cfg"),"unrelated data files stay protected");
            Journal.Apply(mapPlan);r=Scan(root);
            Check(r.Items.Single(x=>x.Id==auto).Deployed && File.Exists(Path.Combine(root,mapData)),"four-file legacy install verified");
            Back(root);Check(Snapshot(root)==initial,"map-change package undo byte-for-byte");
            var changedSmx=Path.Combine(root,"JS-MODS",auto,PluginDir+"map_changer.smx");
            File.AppendAllText(changedSmx,"modified");
            Deny(()=>Journal.Apply(mapPlan),"modified legacy payload cannot be installed using old preview");
            Check(!File.Exists(Path.Combine(root,mapData)),"changed source rejected before any target write");
        }
        static void Capture(FrameworkElement content,string path)
        {
            content.UpdateLayout();content.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            int w=(int)Math.Ceiling(content.ActualWidth),h=(int)Math.Ceiling(content.ActualHeight);
            var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();using(var drawing=visual.RenderOpen())
            {var area=new Rect(0,0,w,h);drawing.DrawRectangle(Brushes.White,null,area);drawing.DrawRectangle(new VisualBrush(content){Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top},null,area);}
            bitmap.Render(visual);var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var f=File.Open(path,FileMode.CreateNew,FileAccess.Write))encoder.Save(f);
        }
        static void LocalChecks(string run)
        {
            var app=new Application();var ui=new Desktop(); var w=ui.Window;
            w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;w.WindowState=WindowState.Normal;w.Width=1256;w.Height=852;w.Show();
            var timer=System.Diagnostics.Stopwatch.StartNew();var r=Scan(Library.DefaultRoot);
            ui.Display(r,timer.Elapsed.TotalSeconds);
            var chosen=r.Items.Single(x=>x.Id.StartsWith("自选-击杀特感和女巫奖励血量"));
            Console.WriteLine("Live snapshot / no application: "+r.Items.Count+" rows, "+r.MatchedPackages+" matches, "+r.MatchedFiles+" files; "+r.Warnings.Count+" warnings");
            foreach(var x in r.Items.Where(x=>x.ActionName!="" && x.Source=="JSGME" || x.Id.Contains("换图类") || x.Status=="未能核验"))Console.WriteLine(x.Title+" / "+x.Status+" / "+x.ActionName+" / "+x.BlockReason);
            Check(r.Setup.Base.Owner!=null && r.Items.Where(x=>x.Id.Contains("Linux")).All(x=>x.ActionName==""),"only authenticated Windows platform is eligible");
            Check(r.Items.Count(x=>x.Source=="创意工坊" && x.Original.Length!=0)==40,"all forty local workshop IDs have offline names");
            var list=ui.Get<ListBox>("Items");var query=ui.Get<TextBox>("Query");var scope=ui.Get<ComboBox>("Scope");
            scope.SelectedIndex=3;int covers=0;
            for(int i=0;i<list.Items.Count;i++){list.SelectedIndex=i;if(ui.Get<Image>("Cover").Source!=null)covers++;}
            Check(covers==40,"40 local JPEG, PNG, GIF covers decoded");
            var current=r.Items.Single(x=>x.WorkshopId=="241090600");
            var toggle=ContentActions.Toggle(r,current);var before=Read(Path.Combine(r.Root,Checklist));
            Check(toggle.Changes.Single().Bytes.Zip(before,(a,b)=>a!=b).Count(x=>x)==1,"real workshop switch: preview only one byte difference");
            var lobby=r.Items.SingleOrDefault(x=>x.AddonKey.StartsWith("8人大厅"));
            if(lobby!=null)Check(ContentActions.Toggle(r,lobby).Changes.Single().Bytes.Zip(before,(a,b)=>a!=b).Count(x=>x)==1,"real GBK lobby switch: preview only one byte difference");
            scope.SelectedIndex=2;list.SelectedItem=chosen;list.ScrollIntoView(chosen);w.UpdateLayout();
            Check(ui.Get<Button>("Manage").IsEnabled && chosen.ActionName=="安装并启用","real plugin preview button enabled");
            Capture((FrameworkElement)w.Content,Path.Combine(run,"library.png"));
            var plan=ContentActions.Toggle(r,chosen);
            var review=ui.Review(plan.Title,plan.Preview,"备份并应用",false);review.Opacity=0;review.ShowActivated=false;review.Show();review.UpdateLayout();
            var group=(DockPanel)review.Content;var footer=group.Children.OfType<StackPanel>().Single();var agree=footer.Children.OfType<CheckBox>().Single();var apply=footer.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Last();
            Check(agree.IsChecked!=true && !apply.IsEnabled,"confirmation opt-in required");agree.IsChecked=true;Check(apply.IsEnabled,"preview checkbox gates apply");agree.IsChecked=false;
            Capture(group,Path.Combine(run,"preview.png"));review.Close();
            query.Text="模组测试场";scope.SelectedIndex=3;ui.Filter();Check(list.Items.Count==1 && ((Entry)list.SelectedItem).Map,"map recognized and searchable by Chinese name");
            query.Clear();ui.Filter();list.SelectedItem=current;list.ScrollIntoView(current);w.UpdateLayout();
            Capture((FrameworkElement)w.Content,Path.Combine(run,"workshop.png"));
            var root=ui.Get<TextBox>("Root");root.Text+="x";
            Check(!ui.Get<Button>("Manage").IsEnabled && !ui.Get<Button>("Undo").IsEnabled && !ui.Get<Button>("Import").IsEnabled,"directory edit locks all actions");
            root.Text=r.Root;w.Width=900;w.Height=610;w.UpdateLayout();Capture((FrameworkElement)w.Content,Path.Combine(run,"compact.png"));
            Console.WriteLine("Actions in package view: "+string.Join(" | ",r.Items.Where(x=>x.ActionName.Length>0).GroupBy(x=>x.ActionName).Select(g=>g.Key+":"+g.Count())));
            Check(before.SequenceEqual(Read(Path.Combine(r.Root,Checklist))),"application previews did not change live checklist");
            w.Close();GC.KeepAlive(app);
        }
        [STAThread] static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding=new UTF8Encoding(false);
                var parent=Path.GetFullPath(args.Single());
                Assert(parent.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase) && Library.Plain(parent),"Invalid scratch location");
                var run=Path.Combine(parent,"qa-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(run);
                Console.WriteLine("Artifacts: "+run);
                AddonListChecks.Run(Check);Console.WriteLine("Checklist assertions: "+count);
                PluginRuleChecks.Run(run,Check);Console.WriteLine("Through plugin rules: "+count);
                TransactionChecks(run);Console.WriteLine("Through disk tests: "+count);
                LocalChecks(run);Console.WriteLine("ALL PASS "+count);return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
#endif
