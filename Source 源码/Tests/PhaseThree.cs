#if VERIFICATION
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static partial class PhaseThree
    {
        static int checks;
        static string run;
        static readonly CancellationToken token=CancellationToken.None;
        static readonly Encoding Utf=new UTF8Encoding(false);
        const string BotPath=@"left4dead2\cfg\sourcemod\bots.cfg";
        const string AmmoPath=@"left4dead2\cfg\sourcemod\l4d2_ammo_set.cfg";
        static ScanResult Scan(string root)=>Library.Scan(root,s=>{},token);
        static void Check(bool condition,string message)
        {
            if(!condition)throw new Exception("FAIL "+message);
            Console.WriteLine("PASS "+message);checks++;
        }
        static void Deny(Action action,string name)
        {
            try{action();}
            catch(Exception ex) when(ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            { Check(true,name);return; }
            throw new Exception("FAIL should reject "+name);
        }
        static string Make(string root,string rel,byte[] bytes)
        {
            string dest=Path.GetFullPath(Path.Combine(root,rel));
            Assert(dest.StartsWith(run+"\\",StringComparison.OrdinalIgnoreCase),"Fixture escaped");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.WriteAllBytes(dest,bytes);return dest;
        }
        static void Game(string root)
        {
            Make(root,"left4dead2.exe",new byte[0]);Make(root,@"left4dead2\gameinfo.txt",Utf.GetBytes("test fixture"));
            Make(root,Checklist,Utf.GetBytes("\"AddonList\" { }"));
            Directory.CreateDirectory(Path.Combine(root,AddonsDir));
        }
        static string Snapshot(string root)=>string.Join("|",Directory.GetFiles(root,"*",SearchOption.AllDirectories).OrderBy(x=>x).Select(x=>x+":"+Hash(x)));
        static void Undo(string root)=>Journal.Undo(root,Journal.History(root).First().Id);
        static Dictionary<string,bool> Flags(params string[] pairs)=>pairs.ToDictionary(x=>x.Substring(1),x=>x[0]=='+',Library.Ignore);
        static void WaitFor(Func<bool> condition,string detail)
        {
            var timer=Stopwatch.StartNew();
            while(!condition())
            {
                if(timer.Elapsed.TotalSeconds>55)throw new Exception("Timed out "+detail);
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));Thread.Sleep(15);
            }
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        }
        static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            {
                var v=VisualTreeHelper.GetChild(node,i);if(v is T)yield return (T)v;
                foreach(var inner in Children<T>(v))yield return inner;
            }
        }
        static void Invisible(Window w)
        {
            w.ShowInTaskbar=false;w.ShowActivated=false;w.Opacity=0;w.WindowState=WindowState.Normal;w.Show();w.UpdateLayout();
        }
        static void Click(Desktop ui,string key)
        {
            var button=ui.Get<Button>(key);
            Assert(button.IsEnabled,key+" disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));ui.Window.UpdateLayout();
        }
        static void Shot(Window w,string name)
        {
            var content=(FrameworkElement)w.Content;
            content.UpdateLayout();w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            var inset=content.Margin;
            int width=(int)Math.Ceiling(content.ActualWidth+inset.Left+inset.Right),height=(int)Math.Ceiling(content.ActualHeight+inset.Top+inset.Bottom);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();using(var drawing=visual.RenderOpen())
            {
                var area=new Rect(0,0,width,height);
                drawing.DrawRectangle(w.Background,null,area);
                drawing.DrawRectangle(new VisualBrush(content){Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top},
                    null,new Rect(inset.Left,inset.Top,content.ActualWidth,content.ActualHeight));
            }
            bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var f=File.Open(Path.Combine(run,name+".png"),FileMode.CreateNew,FileAccess.Write))encoder.Save(f);
        }
        static void DiskAndLabels()
        {
            string root=Path.Combine(run,"Local");Game(root);
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"1\" }"));
            string path=Make(root,AddonsDir+@"workshop\5523.vpk",Verify.Bundle(1,true,"demo_test"));
            Make(root,@"left4dead2\cfg\autoexec.cfg",Utf.GetBytes("// test"));
            var original=Snapshot(root);
            var scan=Scan(root);var e=scan.Items.Single(x=>x.WorkshopId=="5523");var other=Notebook.ReadFrom(root);
            Check(!Directory.Exists(Journal.Store(root)),"scan does not create a local data directory");
            var book=scan.Notes;
            book.SaveLabel(scan,e,"测试地图","可联机 测试",true);
            Check(e.Star && e.DisplayName=="测试地图" && e.Search(new[]{"联机","test.bsp"}),"favorite, alias, notes and internal path search");
            Deny(()=>other.SavePreset(root,"stale",BatchChanges.Capture(scan),false),"writing stale notebook rejected");
            var flags=BatchChanges.Capture(scan);
            book.SavePreset(root,"四人战役",flags,false);
            flags[e.SwitchKey]=false;
            Check(book.Presets.Single().Enabled==1,"presets copy their inputs");
            Deny(()=>book.SavePreset(root,"四人战役",flags,false),"duplicate preset requires explicit overwrite");
            book.SavePreset(root,"四人战役",flags,true);
            scan=Scan(root); e=scan.Items.Single(x=>x.WorkshopId=="5523");
            Check(e.Star && e.Alias=="测试地图" && scan.Notes.Presets.Single().Enabled==0,"labels and presets persist on rescan");
            scan.Notes.Drop(root,"四人战役");scan.Notes.SaveLabel(scan,e,"","",false);
            Check(!Notebook.ReadFrom(root).Presets.Any() && !e.Star && e.Title==e.DisplayName,"clear favorite, alias, note and preset");
            var children=FileTree.ReadFolder(root,"",false,token);
            Check(children.Items.Any(i=>i.Name=="left4dead2" && i.Folder) && children.Items.All(i=>i.Type!="VPK"),"lazy one-level directory listing");
            var all=FileTree.ReadFolder(root,"",true,token);
            Check(all.Items.Count==5 && all.Filter("ext:vpk","",1,false).Single().Name=="5523.vpk","recursive file enumeration and extension search");
            var item=all.Filter("workshop 552","VPK",2,false).Single();
            Check(FileTree.Fingerprint(root,item,token)==Hash(path),"SHA-256 matches original file");
            Deny(()=>FileTree.Resolve(root,@"..\test"),"cannot browse parent escape");
            Check(FileTree.Address(root,"left4dead2/gameinfo.txt")==Path.Combine(root,@"left4dead2\gameinfo.txt") && FileTree.Address(root,"\""+root+"\"")==root,"address accepts quoted roots and relative files");
            foreach(var invalidAddress in new[]{@"..\escaped",@"left4dead2\..\left4dead2.exe",@"\\not-a-server\game","file:///outside",Path.Combine(run,"outside"),@"left4dead2\gameinfo.txt:stream"})
                Deny(()=>FileTree.Address(root,invalidAddress),"address rejects invalid location");
            Deny(()=>FileTree.Resolve(root,@"left4dead2\..\left4dead2.exe"),"dot segments rejected");
            Deny(()=>FileTree.Relative(root,Path.Combine(run,"another")),"outside link rejected");
            Deny(()=>FileTree.Resolve(root,@"x.txt:stream"),"stream rejected");
            bool cancelled=false;try{FileTree.ReadFolder(root,"",true,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled,"cancel file enumeration");
            all.Snapshot(root,null,token);
            Deny(()=>all.Snapshot(root,null,token),"unconfirmed baseline replacement rejected");
            var same=FileTree.ReadFolder(root,"",true,token);same.Compare(root,token);
            Check(!same.Filter("","",0,true).Any() && original==Snapshot(root),"inventory compares unchanged and notebook never touches game");
            File.AppendAllText(path,"changed");
            Deny(()=>FileTree.Fingerprint(root,item,token),"changed file before hash rejected");
            string oldPath=Path.Combine(root,@"left4dead2\cfg\autoexec.cfg");File.Move(oldPath,oldPath+".rename");
            var changed=FileTree.ReadFolder(root,"",true,token);changed.Compare(root,token);
            Check(changed.Filter("","",3,true).Count()==3 && changed.Items.Count(x=>x.Missing)==1 && changed.Items.Count(x=>x.Delta=="变化")==1,"new, missing and changed files separated");
            changed.Skipped=1;Deny(()=>changed.Compare(root,token),"partial tree never reports missing files");
            var export=Inventory.Export(root,"test",new[]{new[]{"=SUM(A1)","@external","\"a,b\"","正常"}},token);
            Check(export.StartsWith(Journal.Store(root)) && File.ReadAllText(export).Contains("\"'=SUM(A1)\"") && File.ReadAllText(export).Contains("\"'@external\"") && File.ReadAllText(export).Contains("\"\"\"a,b\"\"\""),"offline CSV quoting and formula protection");
            File.WriteAllText(Path.Combine(Journal.Store(root),"library.dat"),"x");
            var broken=Scan(root);
            Check(broken.Notes.ReadOnly && broken.Items.Count==scan.Items.Count,"invalid local preferences do not crash or discard library");
            Deny(()=>broken.Notes.SaveLabel(broken,broken.Items[0],"x","",false),"invalid notebook preserved");
        }
        static void FileViews()
        {
            string root=Path.Combine(run,"Browser");Game(root);
            var bytes=Verify.Bundle(2,true,"alpha");
            Make(root,AddonsDir+"original.vpk",bytes);Make(root,AddonsDir+@"more\copy.vpk",bytes);
            Make(root,AddonsDir+"same-size.vpk",Verify.Bundle(2,true,"bravo"));
            Make(root,@"outside.vpk",bytes);
            Make(root,@"text.sp",Utf.GetBytes("// abc\n// password test-hidden-value\nvoid main() {}\n"));
            Make(root,BotPath,Utf.GetBytes("bots_limit \"6\"\nSECRET_OTHER \"445\"\n"));
            Make(root,@"left4dead2\cfg\server.cfg",Utf.GetBytes("not-for-display"));
            var old=Snapshot(root);var tree=FileTree.ReadFolder(root,"",true,token);
            var duplicate=EqualFiles.Find(root,AddonsDir.TrimEnd('\\'),token,msg=>{});
            Check(duplicate.Items.Count==2 && duplicate.Items.All(x=>x.Duplicate==1) && duplicate.Items.All(x=>x.Name!="same-size.vpk"),"same-size decoy and outside files excluded from duplicate group");
            var full=EqualFiles.Find(root,"",token,msg=>{});
            Check(full.Items.Count==3 && full.Items.Select(x=>x.Duplicate).Distinct().Count()==1,"duplicate check scoped to full game tree");
            var vpk=FileInspection.Inspect(root,tree.Items.Single(x=>x.Name=="copy.vpk"),token);
            int count;
            Check(vpk.Select("maps/alpha",out count).Contains(".bsp") && count==1,"search in package without extracting");
            var text=FileInspection.Inspect(root,tree.Items.Single(x=>x.Type=="SP"),token);
            Check(!text.Select("",out count).Contains("test-hidden-value") && count==3,"sensitive test line excluded from preview");
            var options=FileInspection.Inspect(root,tree.Items.Single(x=>x.Name=="bots.cfg"),token);
            Check(!options.Select("",out count).Contains("SECRET_OTHER") && count==1,"configuration preview restricted to supported fields");
            Deny(()=>FileInspection.Inspect(root,tree.Items.Single(x=>x.Name=="server.cfg"),token),"server configuration excluded from preview");
            Check(old==Snapshot(root),"file preview and duplicate scan read-only");
        }

        static void Switches()
        {
            string root=Path.Combine(run,"Batch");Game(root);
            string support="workshop/"+BatchChanges.Support+".vpk",skin="workshop/"+BatchChanges.Skin+".vpk";
            string a="v:"+support,b="v:"+skin;
            var list=Utf.GetBytes("AddonList\n{\n \""+support+"\" \"1\"\n \""+skin+"\" \"1\" // intact\n \"missing.vpk\" \"0\"\n}\n");
            Make(root,Checklist,list);
            var package=Verify.Bundle(1,true,"overlap");
            Make(root,AddonsDir+support.Replace('/','\\'),package);
            // Alter only the directory CRC of the second map to simulate overlapping game resources.
            int crc=Encoding.UTF8.GetString(package.Select(x=>x<128?x:(byte)95).ToArray()).IndexOf("overlap",StringComparison.Ordinal)+8;
            package[crc]=1;
            string skinPath=Make(root,AddonsDir+skin.Replace('/','\\'),package);
            Make(root,@"left4dead2\addons\sourcemod\logs\errors_20260101.log",Utf.GetBytes("sample.smx sample.smx SECRET_UNRELATED_PLAYER_TEXT"));
            string original=Snapshot(root);
            var scan=Scan(root);
            Check(scan.Switches.Count==2 && scan.Switches[a].ActionName=="" && scan.Switches[b].Switchable,"dependent VPKs can be selected together");
            Check(scan.Findings.Count(x=>x.Group=="资源重叠" && x.Level>0)==1 && scan.Findings.Any(x=>x.Group=="清单缺失"),"conflicting resource path and missing checklist item identified");
            Check(scan.Findings.Any(x=>x.Group=="历史日志" && x.Title=="sample.smx") && scan.Findings.All(x=>!x.Body.Contains("SECRET_")),"only file references retained from error logs");
            Deny(()=>BatchChanges.Build(scan,Flags("-"+a),"fault",token),"cannot disable still-required resource");
            Deny(()=>BatchChanges.Build(scan,Flags("+"+a,"-v:../unauthorized"),"fault",token),"no-op and arbitrary preset path never become writes");
            var off=BatchChanges.Build(scan,Flags("-"+a,"-"+b,"-v:ghost.vpk"),"停用整套",token);
            Check(off.Changes.Count==1 && off.Preview.Contains("ghost") && Snapshot(root)==original,"preview consolidates one checklist and identifies missing preset entries");
            Journal.Apply(off);
            Check(AddonListEditor.Read(Read(Path.Combine(root,Checklist))).All(x=>!x.Value),"dependent VPKs disabled in one atomic checklist change");
            var disabled=Scan(root);
            Deny(()=>BatchChanges.Build(disabled,Flags("+"+b),"fault",token),"cannot enable skin without support");
            Check(disabled.Findings.Single(x=>x.Group=="资源重叠").Level==0,"inactive overlap downgraded");
            var on=BatchChanges.Build(disabled,Flags("+"+a,"+"+b),"启用整套",token);
            Check(on.Preview.Contains("可能互相覆盖"),"preview detects future overlap");
            Journal.Apply(on);
            Check(Snapshot(root)==original && Journal.History(root).Count==2,"round trip restores switches and preserves exact comments");
            Undo(root);Undo(root);
            Check(Journal.History(root).Count==0 && Snapshot(root)==original,"transaction sequence undo");
            var stale=BatchChanges.Build(Scan(root),Flags("-"+a,"-"+b),"stale",token);
            File.AppendAllText(skinPath,"changed");
            Deny(()=>Journal.Apply(stale),"changed package after preview prevents writing");
            File.WriteAllBytes(skinPath,package);
            var add=Make(run,"user-map.vpk",Verify.Bundle(2,true,"mine"));
            var add2=Make(run,"user-model.vpk",Verify.Bundle(1,true,"one_more"));
            Journal.Apply(ContentActions.Import(Scan(root),new[]{add,add2},token));
            var imported=Scan(root);
            var local=imported.Items.Where(x=>x.ImportId!="").ToArray();
            Check(local.Length==2,"two local VPK imports verified");
            Deny(()=>BatchChanges.Withdraw(imported,new[]{imported.Switches[b]},token),"workshop withdrawal rejected");
            var snapshot=Snapshot(root);
            var take=BatchChanges.Withdraw(imported,local,token);
            Check(take.Changes.Count==3 && take.Changes[0].Kind=="list","two withdrawals backed by one list update");
            Journal.AfterStep=i=>{if(i==1)throw new IOException("test failure");};
            try {Deny(()=>Journal.Apply(take),"withdraw interrupted, transaction rolls back");}finally{Journal.AfterStep=null;}
            Check(Snapshot(root)==snapshot,"failed withdrawal restored original directory");
            Journal.Apply(take);
            var removal=Scan(root);
            Check(local.All(x=>!File.Exists(x.Path)) && File.Exists(add) && File.Exists(add2) && removal.Missing.Count==1,"withdraw removes only managed copies and their entries");
            Make(root,AddonsDir+"user-map.vpk",Read(add));
            Check(Scan(root).Items.Single(x=>x.AddonKey=="user-map.vpk").ImportId=="","external same-name replacement is not adopted");
            Deny(()=>Undo(root),"restore refuses to overwrite externally recreated VPK");
            File.Move(Path.Combine(root,AddonsDir+"user-map.vpk"),Path.Combine(run,"replaced-copy.vpk"));
            Undo(root);Check(Snapshot(root)==snapshot && Scan(root).Items.Count(x=>x.ImportId!="")==2,"undo withdrawal restores both VPKs and import provenance");
            Undo(root);Check(Snapshot(root)==original,"undo original import restores original directory");
            foreach(var enc in new Encoding[]{Encoding.UTF8,Encoding.GetEncoding(936),Encoding.Unicode,Encoding.BigEndianUnicode})
            {
                string raw="\"AddonList\" {\r\n \"甲.vpk\" // in between\r\n \"1\" // after\r\n \"乙.vpk\" \"0\" }\r\n";
                var before=enc.GetPreamble().Concat(enc.GetBytes(raw)).ToArray();
                var after=AddonListEditor.Without(before,new[]{"甲.vpk"});
                Check(AddonListEditor.Read(after).Count==1 && enc.GetString(after).Contains("// in between") && enc.GetString(after).Contains("// after"),"withdraw preserves comments in "+enc.WebName);
                Deny(()=>AddonListEditor.Without(before,new[]{"workshop/甲.vpk"}),"no workshop list deletion in "+enc.WebName);
            }
        }

        static void Gameplay()
        {
            string root=Path.Combine(run,"Options");Game(root);
            const string bot="// 开局Bot的数量\r\n// -\r\n// Default: \"4\"\r\n// Minimum: \"1.000000\"\r\n// Maximum: \"31.000000\"\r\n  bots_limit  \"4\"  // unchanged comment\r\n// random\r\nbots_give_slot2 \"1\"\r\n";
            const string ammo="// 弹药\nl4d2_ammo_set_enabled_ammo_Ammosets \"1\"\n";
            byte[] bytes=Encoding.UTF8.GetPreamble().Concat(Utf.GetBytes(bot)).ToArray();
            var gb=Encoding.GetEncoding(936);
            string botFile=Make(root,BotPath,bytes),ammoFile=Make(root,AmmoPath,gb.GetBytes(ammo));
            Make(root,@"left4dead2\cfg\sourcemod\server.cfg",Utf.GetBytes("ignored \"123\""));
            string before=Snapshot(root);
            var s=Scan(root);
            Check(s.Configs.Count==2 && s.Configs.Sum(x=>x.Options.Count)==3,"only recognized numeric plugin variables editable");
            var bots=s.Configs.Single(c=>c.Relative==BotPath).Options;
            var value=bots.Single(o=>o.Key=="bots_limit");
            Check(value.Min=="1" && value.Max=="31" && value.Default=="4" && value.Label.Contains("Bot"),"parse defaults, limits and label");
            Check(!ConfigFile.Allowed(@"left4dead2\cfg\server.cfg") && !ConfigFile.Allowed(@"left4dead2\cfg\sourcemod\..\bots.cfg"),"configuration path restriction");
            foreach(string invalid in new[]{"0","32","1.5","1;other","5\"\nother \"8","-2","NaN","４","4e1"," 4"})
            {
                value.Draft=invalid;Deny(()=>ConfigFile.Plan(s,token),"invalid input blocked "+Library.Clean(invalid,20));
            }
            var ignore=ConfigFile.Parse("bots.cfg",Utf.GetBytes("bots_limit \"4\"\nbots_limit \"5\"\nbots_password \"4\"\nbots_join_limit \"1\";other\nbots_join_respawn \"hello\""));
            Check(ignore.Options.Count==0,"duplicate, unrelated, nonnumeric and command lines excluded");
            value.Draft="12";bots.Single(o=>o.Key=="bots_give_slot2").Draft="7";
            s.Configs.Single(c=>c.Relative==AmmoPath).Options[0].Draft="0";
            var p=ConfigFile.Plan(s,token);
            Check(p.Changes.Count==2 && p.Preview.Contains("bots_limit") && Snapshot(root)==before,"multi-config preview only");
            File.AppendAllText(ammoFile,"\n// outside");
            Deny(()=>Journal.Apply(p),"stale config preview refused");
            Deny(()=>ConfigFile.Plan(s,token),"modification since scan refused");
            File.WriteAllBytes(ammoFile,gb.GetBytes(ammo));
            Journal.AfterStep=i=>{if(i==0)throw new IOException("testing rollback");};
            try{Deny(()=>Journal.Apply(p),"rollback interrupted configuration update");}finally{Journal.AfterStep=null;}
            Check(Snapshot(root)==before,"failed configuration batch restores exact bytes");
            Journal.Apply(p);
            var updated=bot.Replace("  \"4\"  //","  \"12\"  //").Replace("slot2 \"1\"","slot2 \"7\"");
            Check(Read(botFile).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Utf.GetBytes(updated))) && Read(ammoFile).SequenceEqual(gb.GetBytes(ammo.Replace("\"1\"","\"0\""))),"UTF-8 BOM, GBK, line endings and comments preserved");
            var saved=Read(botFile);File.AppendAllText(botFile,"// outside");
            Deny(()=>Undo(root),"undo refuses to overwrite external config changes");
            File.WriteAllBytes(botFile,saved);Undo(root);Check(before==Snapshot(root),"undo both configurations without loss");
            Make(root,@"left4dead2\cfg\autoexec.cfg",Utf.GetBytes("// bots_limit \"42\"\nsm_cvar BOTS_LIMIT 6 // NOT_FOR_REPORT\nrcon_password \"12345\"\n"));
            Make(root,@"left4dead2\cfg\server.cfg",Utf.GetBytes("echo \"bots_limit 12\"\n// bots_limit 13\nname \"person\"\n"));
            var duplicates=Scan(root);
            var report=duplicates.Findings.Single(x=>x.Group=="配置重复");
            Check(report.Title.Contains("bots_limit") && report.Body.Contains("autoexec.cfg") && report.Body.Contains("第 2 行") && !report.Body.Contains("NOT_FOR_REPORT") && !report.Body.Contains("12345"),"only locations of exact known settings reported, no unrelated lines");
            var option=duplicates.Configs.Single(x=>x.File=="bots.cfg").Options.First(x=>x.Key=="bots_limit");
            option.Draft="8";
            Check(option.OtherSources.Count==1 && ConfigFile.Plan(duplicates,token).Preview.Contains("autoexec.cfg"),"configuration preview warns about possible overrides");
            File.AppendAllText(botFile,"\r\nsm_cvar bots_limit \"8\"");
            var repeated=Scan(root);
            Check(repeated.Configs.Single(x=>x.File=="bots.cfg").Options.All(x=>x.Key!="bots_limit") && repeated.Findings.Any(f=>f.Group=="配置重复" && f.Body.Contains("bots_limit")),"same-file sm_cvar duplicates protected and surfaced");
        }
        static void Presets()
        {
            var root=Path.Combine(run,"Preset");Game(root);
            string stage=Make(root,BotPath,Utf.GetBytes("bots_limit \"4\"\n"));
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"1\" }"));
            Make(root,AddonsDir+@"workshop\5523.vpk",Verify.Bundle(1,true,"demo_test"));
            var s=Scan(root);
            var book=s.Notes;
            book.SaveLabel(s,s.Items[0],"PRIVATE_LABEL","PRIVATE_NOTE",true);
            var flags=BatchChanges.Capture(s);
            var values=ConfigFile.Capture(s);
            values["bots.cfg/bots_limit"]="10";
            book.SavePreset(root,"独立 & 联机",flags,false,values);
            var reloaded=Notebook.ReadFrom(root).Presets.Single();
            Check(reloaded.Values.Values.Single()=="10" && reloaded.Flags.SequenceEqual(flags),"saved optional configuration snapshot round trip");
            string file=PresetFile.Write(root,reloaded);
            var decoded=PresetFile.Open(file);
            Check(decoded.Name==reloaded.Name && decoded.Values.SequenceEqual(reloaded.Values) && decoded.Flags.SequenceEqual(reloaded.Flags),"portable preset XML round trip");
            string text=File.ReadAllText(file);
            Check(!text.Contains("PRIVATE_") && !text.Contains(root) && !text.Contains("L4D2Desk-Data"),"portable export contains no notes or local filesystem paths");
            var p=BatchChanges.Build(s,decoded.Flags,"测试",token,decoded.Values);
            Check(p.Changes.Single().Kind=="cfg","parameter-only preset allowed without switch changes");
            Journal.Apply(p);
            Check(File.ReadAllText(stage).Contains("\"10\""),"saved numeric value applied");
            Undo(root);
            decoded.Values["bots.cfg/bots_limit"]="300";
            Deny(()=>BatchChanges.Build(s,decoded.Flags,"测试",token,decoded.Values),"imported out-of-range option still blocked");
            decoded.Values.Clear();decoded.Values.Add("../../other.cfg/test","1");
            Deny(()=>BatchChanges.Build(s,decoded.Flags,"测试",token,decoded.Values),"unresolved option path cannot become a write");
            Deny(()=>PresetFile.Open(Make(run,"keys.l4d2preset",Utf.GetBytes("<l4d2 version='1' name='case'><switch id='v:../file' on='1'/></l4d2>"))),"unsafe selector rejected on import");
            Deny(()=>PresetFile.Open(Make(run,"words.l4d2preset",Utf.GetBytes("<l4d2 version='1' name='case'><option id='bots.cfg/bots_limit' value='text'/></l4d2>"))),"nonnumeric preset data rejected on import");
            var f=Make(run,"doctype.l4d2preset",Utf.GetBytes("<!DOCTYPE l4d2><l4d2 version='1' name='case'></l4d2>"));
            bool denied=false;try{PresetFile.Open(f);}catch(System.Xml.XmlException){denied=true;}
            Check(denied,"no document type declarations in imported preset");
            var older=Path.Combine(run,"Earlier");Game(older);string folder=Journal.Store(older);Directory.CreateDirectory(folder);
            using(var w=new BinaryWriter(File.Create(Path.Combine(folder,"library.dat")),Utf))
            {
                w.Write("L4D2Desk/Notebook/1");w.Write(0);w.Write(1);w.Write("原方案");w.Write(DateTime.Now.ToBinary());
                w.Write(1);w.Write("v:demo.vpk");w.Write(true);
            }
            Check(Notebook.ReadFrom(older).Presets.Single().Values.Count==0,"switch-only library remains readable");
        }
        static string TestZip(params object[] fields)=>EncodedZip(new UTF8Encoding(false),fields);
        static string EncodedZip(Encoding encoding,params object[] fields)
        {
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true,encoding))
                    for(int i=0;i<fields.Length;i+=2)
                    {
                        var e=zip.CreateEntry((string)fields[i]);
                        var bytes=(byte[])fields[i+1];
                        using(var writer=e.Open())writer.Write(bytes,0,bytes.Length);
                    }
                return Make(run,"zip-"+Guid.NewGuid().ToString("N").Substring(0,10)+".zip",stream.ToArray());
            }
        }
        static byte[] VpkWithScript(string name,byte flag)
        {
            var bytes=Verify.Bundle(1,true,name);
            int start=Encoding.ASCII.GetString(bytes).IndexOf("bsp\0maps\0"+name,StringComparison.Ordinal);
            Assert(start>0,"script fixture");
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("nut\0mods"),0,bytes,start,8);
            bytes[start+10+name.Length]=flag;
            return bytes;
        }
        static void ImportOverlap()
        {
            var root=Path.Combine(run,"Overlap");Game(root);
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"1\" }"));
            Make(root,AddonsDir+@"workshop\5523.vpk",VpkWithScript("common",1));
            var a=Make(run,"first.vpk",VpkWithScript("common",2));
            var b=Make(run,"second.vpk",VpkWithScript("common",3));
            var scan=Scan(root);
            string before=Snapshot(root);
            var existing=scan.Items.Single();
            var p=ContentActions.Import(scan,new[]{a,b},token);
            Check(p.Preview.Contains("3 对内容可能互相覆盖") && p.Preview.Contains("mods/common.nut") && p.Preview.Contains("second.vpk"),"import preview surfaces new/existing and in-batch overlaps before activation");
            Check(existing.Overlaps==0 && scan.Findings.Count==0 && before==Snapshot(root),"overlap preview does not mutate live diagnostics");
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"0\" }"));
            p=ContentActions.Import(Scan(root),new[]{a},token);
            Check(!p.Preview.Contains("可能互相覆盖"),"import overlap excludes disabled content");
        }
        static void ZipImport()
        {
            string root=Path.Combine(run,"Zip");Game(root);
            Directory.CreateDirectory(Path.Combine(root,PluginDir,"disabled"));
            var first=Verify.Bundle(1,true,"zipalpha");var second=Verify.Bundle(2,true,"zipbeta");
            string source=TestZip("战役/上篇/a.vpk",first,"战役/下篇/b.vpk",second,"README.txt",Utf.GetBytes("text"),"preview.png",new byte[]{1,2});
            var scan=Scan(root);
            string original=Snapshot(root),stamp=Hash(source);
            string folder;
            using(var stage=new ArchiveInput())
            {
                var p=stage.Plan(scan,new[]{source},token);
                folder=stage.Folder;
                var size=new Storage(p.Changes,false);
                int joined=0;
                size.Verify(root,folder,path=>{joined++;return long.MaxValue;});
                Check(joined==1 && size.Summary.Contains("撤销时另需"),"same disk combines install, backup and recovery budget");
                Deny(()=>size.Verify(root,folder,path=>first.Length+second.Length),"insufficient space for rollback blocks a write");
                int split=0;size.Verify(@"C:\Game",@"D:\Backup",path=>{split++;return long.MaxValue;});
                Check(split==2,"separate game and backup volumes checked separately");
                Check(p.Changes.Count==3 && Directory.GetFiles(folder).Length==2 && p.Preview.Contains("战役/上篇/a.vpk") && !p.Preview.Contains(folder),"ZIP preview preserves entry paths and skips documentation and art");
                Check(Snapshot(root)==original && Hash(source)==stamp,"ZIP preview leaves game and source alone");
            }
            Check(!Directory.Exists(folder),"cancelled ZIP preview cleans staging");
            foreach(var encoding in new[]{Encoding.GetEncoding(936),Encoding.UTF8})
            {
                string encoded=EncodedZip(encoding,"战役/章节/item.vpk",first);
                using(var stage=new ArchiveInput())Check(stage.Plan(scan,new[]{encoded},token).Preview.Contains("战役/章节/item.vpk"),"ZIP file names detected "+encoding.WebName);
            }
            using(var stage=new ArchiveInput())
            {
                var p=stage.Plan(scan,new[]{source},token); folder=stage.Folder;
                File.AppendAllText(Path.Combine(folder,"b.vpk"),"x");
                Deny(()=>Journal.Apply(p),"changed staging content refused");
                Check(Snapshot(root)==original,"changed staged file prevented whole batch");
            }
            Check(Directory.Exists(folder) && Directory.GetFiles(folder).Length==1,"external staging change preserved");
            // This externally modified test file belongs to the isolated harness only.
            Assert(Path.GetDirectoryName(folder)==AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') && Path.GetFileName(folder).StartsWith(".desk-zip-"),"staging scope");
            File.Delete(Path.Combine(folder,"b.vpk"));Directory.Delete(folder,false);
            using(var stage=new ArchiveInput())
            {
                var p=stage.Plan(scan,new[]{source},token);
                Journal.Apply(p);
            }
            var deployed=Scan(root);
            Check(Read(Path.Combine(root,AddonsDir,"a.vpk")).SequenceEqual(first) && Read(Path.Combine(root,AddonsDir,"b.vpk")).SequenceEqual(second),"ZIP extracted exact VPK bytes");
            Check(deployed.Items.Count(x=>x.ImportId!="" && x.Enabled==true)==2 && deployed.Activity.Single().Steps.Where(x=>x.Addition).All(x=>x.Source.Contains(source) && !x.Source.Contains(".desk-zip-")),"receipt stores ZIP provenance, files enabled together");
            Undo(root);
            Check(Snapshot(root)==original && Hash(source)==stamp,"ZIP undo restores exact state");
            var plugin=Read(PhaseTwo.Reference(37,PluginDir+"l4d2_health_rewards.smx"));
            string smx=TestZip("plugins/example.smx",plugin);
            using(var stage=new ArchiveInput())Journal.Apply(stage.Plan(Scan(root),new[]{smx},token));
            var uploaded=Scan(root).PluginFiles.Single();
            Check(uploaded.SwitchState==false && uploaded.Evidence.Contains(smx) && uploaded.Path.Contains("\\disabled\\"),"SMX in ZIP always staged disabled with source evidence");
            Undo(root);
            string[] invalid={"../a.vpk","abc/../../a.vpk","C:/mods/map.vpk","/mods/a.vpk",@"a\..\test.vpk","mod.vpk:stream","nul.vpk","a/ .vpk","a.vpk ","evil.exe","test.7z","readme.txt"};
            foreach(string name in invalid)
            {
                string bad=TestZip(name,first);
                using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{bad},token),"ZIP rejected "+name);
            }
            string dup=TestZip("mods/a.vpk",first,"maps/A.vpk",second),mixed=TestZip("mods/map.vpk",first,"p.smx",plugin);
            using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{dup},token),"ZIP duplicate leaf names refused across directories");
            using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{mixed},token),"mixed ZIP refused");
            using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{source,smx},token),"multiple archives refused");
            using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{TestZip("bad.vpk",Utf.GetBytes("bogus data"))},token),"invalid VPK rejected after staging");
            var good=Read(TestZip("a.vpk",first));
            int central=BitConverter.ToInt32(good,good.Length-6);
            foreach(var offset in new[]{16,9,41,24})
            {
                var changed=(byte[])good.Clone();changed[central+offset]^=(byte)(offset==41?0xa0:1);
                string damaged=Make(run,"damaged-"+offset+".zip",changed);
                using(var stage=new ArchiveInput())Deny(()=>stage.Plan(scan,new[]{damaged},token),"header, link or checksum mismatch "+offset);
            }
            string issued=TestZip("ok.vpk",first);
            using(var stage=new ArchiveInput())
            {
                var p=stage.Plan(Scan(root),new[]{issued},token);
                File.AppendAllText(issued,"changed");
                Deny(()=>Journal.Apply(p),"changed ZIP refused before commit");
            }
            Check(original==Snapshot(root) && Hash(source)==stamp && !Journal.History(root).Any(),"archives never modify original downloads, failure writes nothing");
        }
        static void IndependentPlugin()
        {
            string root=Path.Combine(run,"Standalone");Game(root);
            string shelf=Path.Combine(root,PluginDir,"disabled");
            var bytes=Read(PhaseTwo.Reference(37,PluginDir+"l4d2_health_rewards.smx"));
            Check(SmxImports.Inspect(bytes).StartsWith("SPFF"),"real SourcePawn header and section directory");
            foreach(var module in PluginCatalog.All.SelectMany(x=>x.Modules.Select(k=>PhaseTwo.Reference(x.Number,k))))
                Assert(SmxImports.Inspect(Read(module)).StartsWith("SPFF"),"unrecognized real SMX header");
            Check(true,"all local SMX headers readable without loading code");
            var invalid=(byte[])bytes.Clone();
            invalid[0]=0;
            Deny(()=>SmxImports.Inspect(invalid),"renamed binary rejected");
            Deny(()=>SmxImports.Inspect(bytes.Take(42).ToArray()),"truncated SMX rejected");
            invalid=(byte[])bytes.Clone();invalid[24]=0xFF;invalid[25]=0xFF;
            Deny(()=>SmxImports.Inspect(invalid),"invalid section name offset rejected");
            string source=Make(run,"isolated-sample.smx",bytes);
            string second=Make(run,"second-sample.smx",Read(PhaseTwo.Reference(43,PluginDir+"l4d2_infected_hp.smx")));
            string normal=Path.Combine(root,PluginDir,Path.GetFileName(source)),off=Path.Combine(shelf,Path.GetFileName(source));
            Deny(()=>ContentActions.Import(Scan(root),new[]{source},token),"no automatic installation of SourceMod platform");
            PhaseTwo.InstalledCore(root);
            string original=Snapshot(root);
            var preview=Scan(root);
            Deny(()=>ContentActions.Import(preview,new[]{source,"fake.vpk"},token),"reject mixed format imports");
            Deny(()=>ContentActions.Import(preview,new[]{Make(run,"basecommands.smx",bytes)},token),"core SMX name protected");
            Deny(()=>ContentActions.Import(preview,new[]{source,Make(run,"duplicate.smx",bytes)},token),"same plugin twice in an import rejected");
            var plan=ContentActions.Import(preview,new[]{source,second},token);
            Check(Snapshot(root)==original && plan.Changes.All(c=>c.Kind=="plugin" && c.To.Contains("\\disabled\\")),"SMX staged in disabled directory only");
            File.WriteAllBytes(normal,bytes);Deny(()=>Journal.Apply(plan),"new active namesake after plugin preview rejected");
            File.Move(normal,Path.Combine(run,"collision.smx"));
            Journal.Apply(plan);
            var current=Scan(root);
            Check(current.PluginFiles.Count==2 && current.Switches.Count==2 && current.Switches.Values.All(e=>e.SwitchState==false && e.ImportId!=""),"verified standalone plugin actions available");
            Deny(()=>ContentActions.Import(current,new[]{source},token),"standalone duplicate rejected");
            var first=current.Items.Single(x=>x.PathName==Path.GetFileName(source));
            var stable=first.SwitchKey;
            Journal.Apply(ContentActions.Toggle(current,first,true));
            var enabled=Scan(root);
            Check(enabled.Switches.ContainsKey(stable) && enabled.Switches.Values.All(x=>x.SwitchState==true) && File.Exists(normal) && !File.Exists(off),"enable all from one drop with persistent switch IDs");
            var safe=BatchChanges.Withdraw(enabled,new[]{enabled.Switches[stable]},token);
            File.AppendAllText(normal,"test");
            Deny(()=>Journal.Apply(safe),"external SMX alteration blocks withdrawal");
            Check(!Scan(root).Switches.ContainsKey(stable),"identity mismatch prevents trust by filename");
            File.WriteAllBytes(normal,bytes);
            Journal.Apply(safe);
            Check(!File.Exists(normal) && !File.Exists(off) && File.Exists(source) && Scan(root).Switches.Count==1,"selective plugin withdrawal leaves external source alone");
            Undo(root);Undo(root);
            Check(File.Exists(off) && !File.Exists(normal),"reverted standalone plugin in disabled directory");
            Undo(root);
            Check(Snapshot(root)==original && !Journal.History(root).Any(),"standalone rollback preserves entire initial game tree");
        }

        static void MixedPackages()
        {
            string root=Path.Combine(run,"Mix");Game(root);PhaseTwo.InstalledCore(root);
            Make(root,"JSGME.ini",Encoding.ASCII.GetBytes("[MODS FOLDER]\r\nName=JS-MODS\r\n"));
            const string id="自选-击杀特感和女巫奖励血量(v1.1.4)(豆瓣酱な)";
            const string smx=PluginDir+"l4d2_health_rewards.smx";
            const string cfg=@"left4dead2\cfg\sourcemod\l4d2_health_rewards.cfg";
            const string sp=@"left4dead2\addons\sourcemod\scripting\l4d2_health_rewards.sp";
            Directory.CreateDirectory(Path.Combine(root,PluginDir,"disabled"));
            foreach(string key in new[]{smx,cfg,sp})
            {
                var bytes=Read(Path.Combine(Library.DefaultRoot,"JS-MODS",id,key));
                Make(root,Path.Combine("JS-MODS",id,key),bytes);Make(root,key,bytes);
            }
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5899.vpk\" \"1\" }"));
            Make(root,AddonsDir+@"workshop\5899.vpk",Verify.Bundle(2,true,"mix"));
            string before=Snapshot(root);
            var r=Scan(root);
            string keyP="p:"+id;
            Check(r.Switches.Count==2 && r.PluginFiles.Single().SwitchKey==keyP,"one owner key for both package and plugin file");
            var values=ConfigFile.Capture(r);
            var option=r.Configs.First(c=>Library.Ignore.Equals(c.Relative,cfg)).Options.Single(o=>o.Key=="l4d2_health_Head_Boomer");
            var optionId=Path.GetFileName(cfg)+"/"+option.Key;
            var previous=option.Current;
            values[optionId]=previous=="5"?"6":"5";
            var presetFlags=BatchChanges.Capture(r).ToDictionary(x=>x.Key,x=>false,Library.Ignore);
            var withOptions=BatchChanges.Build(r,presetFlags,"联机",token,values);
            Check(withOptions.Changes.Count==3 && withOptions.Changes.Any(c=>c.Kind=="cfg"),"mixed SMX, VPK and parameter preset");
            Journal.Apply(withOptions);
            Check(ConfigFile.Capture(Scan(root))[optionId]==values[optionId] && File.Exists(Path.Combine(root,PluginDir,"disabled",Path.GetFileName(smx))),"all preset components written in isolated game");
            Undo(root);
            Check(Snapshot(root)==before,"one undo restores the entire preset including plugin, VPK flag and parameters");
            var desired=BatchChanges.Capture(r).ToDictionary(k=>k.Key,k=>false,Library.Ignore);
            var plan=BatchChanges.Build(r,desired,"混合开关",token);
            Check(plan.Changes.Count==2 && plan.Changes.Select(c=>c.Kind).SequenceEqual(new[]{"list","move"}),"mixed VPK and SMX plan");
            Journal.Apply(plan);
            var off=Scan(root);
            Check(off.Switches.Values.All(e=>e.SwitchState==false) && off.PluginFiles.Single().SwitchKey==keyP,"disabled plugin remains linked to same preset ID");
            var restore=BatchChanges.Build(off,BatchChanges.Capture(r),"混合恢复",token);
            Journal.Apply(restore);Check(Snapshot(root)==before,"preset restores disabled plugin and workshop flags");
            Undo(root);Undo(root);Check(Snapshot(root)==before,"mixed backup and restore sequence");
        }
        static void UserInterface()
        {
            var app=new Application();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var ui=new Desktop();var w=ui.Window;
            w.Width=1380;w.Height=886;Invisible(w);
            var timer=Stopwatch.StartNew();
            string game=DeskIndex.Locate();
            Check(DeskIndex.Game(game) && Library.Ignore.Equals(game,Library.DefaultRoot),"Steam library detection");
            var r=Scan(game);
            var head=Journal.HeadId(game);
            var liveList=Optional(Path.Combine(game,Checklist));
            Check(!Directory.Exists(Journal.Store(game)),"real installation has no test application data");
            ui.Display(r,timer.Elapsed.TotalSeconds);
            var list=ui.Get<ListBox>("Items");
            var scope=ui.Get<ComboBox>("Scope");
            var query=ui.Get<TextBox>("Query");
            Console.WriteLine("LIVE items="+r.Items.Count+" packages="+r.Packages+" active="+r.ActiveSmx+" disabled="+r.DisabledSmx+" workshop="+r.Workshop+
                " switches="+r.Switches.Count+" assets="+r.Indexed+" configs="+r.Configs.Count+" options="+r.Configs.Sum(x=>x.Options.Count)+" warnings="+r.Warnings.Count);
            foreach(var f in r.Findings)Console.WriteLine("FIND "+f.Level+" "+f.Group+" "+f.Title);
            Check(r.Indexed>0 && r.Configs.Count>0 && r.Switches.Count>0,"local scan returns installed content, settings and switch groups");
            InstallationUI(ui,r);
            ReadOnlyRemoval(ui,r);
            Shot(w,"library");
            var help=ui.Guide();Invisible(help);Shot(help,"help");
            var topics=(ListBox)help.FindName("GuideTopics");var searchTips=(TextBox)help.FindName("GuideSearch");
            Check(topics.Items.Count==20 && topics.SelectedIndex==0,"offline guide contains all user operations");
            searchTips.Text="不存在这个帮助页";
            Check(topics.Items.Count==0 && ((TextBox)help.FindName("GuideBody")).Text.Contains("清空"),"empty guide search clears stale detail");
            searchTips.Text="disabled SMX";
            Check(topics.Items.Count==1 && (string)topics.SelectedItem=="导入 VPK 与 SMX","guide full text narrows topics without case sensitivity");
            help.Close();
            Click(ui,"NavCampaign");Shot(w,"maps");
            var chapters=ui.Get<ListBox>("Chapter");
            Check(list.SelectedItem!=null && ((Entry)list.SelectedItem).Map,"campaign category retained");
            ui.PickChapter(new Entry{MapNames=new[]{"map_alpha","map_beta","map_alpha","not a name","break;stop","a\r\nb","../bad","-","boss\n"}});
            Check(chapters.Items.Count==2 && Desktop.MapCommand("bad;echo")==null && Desktop.MapCommand("bad\n")==null,"only plain, unique chapter names offered");
            chapters.SelectedIndex=1;
            Check((string)ui.Get<Button>("CopyMap").ToolTip=="map map_beta","chapter choice controls copy command without execution");
            ui.PickChapter(new Entry{MapNames=new[]{"../bad"}});
            Check(!ui.Get<StackPanel>("Chapters").IsVisible && chapters.SelectedItem==null,"unsafe commands hidden");
            Click(ui,"NavWorkshopNav");
            list.SelectedItem=r.Items.Single(x=>x.WorkshopId=="241090600");w.UpdateLayout();
            Shot(w,"workshop");
            Click(ui,"FilesTab");
            Check(ui.Get<TextBox>("Files").Text.Contains(".vpk") && ui.Get<TextBox>("Files").Text.Contains("VPK 内部资源"),"VPK directory exposed on details tab");
            Shot(w,"assets");Click(ui,"InfoTab");
            var liveGame=game;
            game=InstalledFixture();r=Scan(game);ui.Display(r,0.4);
            ReadOnlyIdentity(ui,r);Click(ui,"NavWorkshopNav");
            Click(ui,"Multi");Click(ui,"SelectVisible");
            Check(r.Switches.Values.Count(x=>x.Picked)==r.Workshop && ui.Get<Button>("ManyOff").IsEnabled,"select current Workshop filter");
            Click(ui,"NavPlugins");Click(ui,"SelectVisible");
            Check(r.Switches.Values.Count(x=>x.Picked)==r.Workshop+r.Switches.Count(k=>k.Key.StartsWith("p:")),"picks persist across views and SMX siblings count once");
            Check(ui.Get<TextBlock>("ActionHint").Text.Contains(r.Workshop+" 组") && ((string)ui.Get<Button>("Manage").Content).Contains("只看已选"),"cross-category selection warns about hidden picks");
            Shot(w,"multiple");
            int picked=r.Switches.Values.Count(x=>x.Picked);
            query.Text="explosion";ui.Filter();
            Click(ui,"Manage");
            Check(list.Items.Count==picked && list.Items.Cast<Entry>().All(x=>x.Picked) && query.Text=="" && !scope.IsVisible,"review only canonical switch groups regardless of category");
            Shot(w,"selection");
            var checkRow=Children<CheckBox>(list).First(x=>x.Name=="Pick" && x.IsVisible);
            var removed=((Entry)checkRow.DataContext).SwitchKey;
            checkRow.IsChecked=false;checkRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,checkRow));
            Check(!r.Switches[removed].Picked && list.Items.Count==picked-1,"remove one group directly from selected-only view");
            Click(ui,"ViewPicks");
            Check(scope.SelectedIndex==15 && scope.IsVisible && query.Text=="explosion" && list.Items.Count>0,"selection review restores previous file filter and search");
            Click(ui,"ViewPicks");Click(ui,"ClearPicks");
            Check(scope.IsVisible && !r.Switches.Values.Any(x=>x.Picked),"clear selection returns to source list without writes");
            Click(ui,"Multi");
            Click(ui,"NavPresets");
            var rows=ui.Get<ListBox>("SceneRows");var filters=ui.Get<ComboBox>("SceneScope");
            Check(rows.Items.Count==r.Switches.Count && !ui.Get<Button>("UseScene").IsEnabled,"preset draft begins with current state");
            filters.SelectedIndex=3;Click(ui,"SceneOff");
            filters.SelectedIndex=1;
            Check(rows.Items.Count==r.Switches.Count(x=>x.Key.StartsWith("p:") && x.Value.SwitchState==true) && ui.Get<Button>("UseScene").IsEnabled,"preset filtered changes only");
            ui.Get<TextBox>("SceneName").Text="轻量联机";
            Shot(w,"profiles");
            ui.LoadScene(null);
            Click(ui,"NavSettings");
            var settingHelp=ui.Guide();Invisible(settingHelp);
            Check((string)((ListBox)settingHelp.FindName("GuideTopics")).SelectedItem=="配置编辑","guide starts on active tool");
            settingHelp.Close();
            Check(ui.CurrentConfig.File=="bots.cfg","Bot parameter panel");
            var cfgQuery=ui.Get<TextBox>("ConfigQuery");
            cfgQuery.Text="黑白 发光";
            Check(ui.CurrentConfig.File=="LMC_Black_and_White_Notifier.cfg" && ui.Get<ListBox>("Configs").Items.Count==1,"cross-file multi-term search");
            var modes=Children<ComboBox>(ui.Get<StackPanel>("OptionFields")).Single(x=>(string)x.Tag=="lmc_noticetype");
            var current=modes.SelectedIndex;
            modes.SelectedIndex=(current+1)%4;
            Check(ui.CurrentConfig.Options.Single(x=>x.Key=="lmc_noticetype").Draft==modes.SelectedIndex.ToString() && ui.Get<Button>("ApplyOptions").IsEnabled,"Chinese option labels write numeric draft");
            Shot(w,"picker");
            cfgQuery.Text="xxx_no_such_option";
            Check(ui.CurrentConfig==null && !ui.Get<Button>("Defaults").IsEnabled && ui.Get<Button>("ApplyOptions").IsEnabled,"empty search retains editable draft in another file");
            cfgQuery.Text="lmc_noticetype";
            modes=Children<ComboBox>(ui.Get<StackPanel>("OptionFields")).Single();
            modes.SelectedIndex=current;
            Check(!ui.Get<Button>("ApplyOptions").IsEnabled,"mode restored after cross-file filtering");
            cfgQuery.Text="bots_limit";cfgQuery.Clear();
            Check(ui.CurrentConfig.File=="bots.cfg" && ui.Get<ListBox>("Configs").Items.Count==r.Configs.Count,"clear retains selected gameplay group");
            var number=Children<TextBox>(ui.Get<StackPanel>("OptionFields")).Single(x=>(string)x.Tag=="bots_limit");
            number.Text="0";
            Check(!ui.Get<Button>("ApplyOptions").IsEnabled,"invalid setting disables preview");
            number.Text="8"; Check(ui.Get<Button>("ApplyOptions").IsEnabled,"valid number opens preview");
            Shot(w,"settings");
            var equipment=Children<TextBox>(ui.Get<StackPanel>("OptionFields")).Single(x=>(string)x.Tag=="bots_give_slot0");
            Window picker=ui.EquipmentPicker(ui.CurrentConfig.Options.Single(x=>x.Key=="bots_give_slot0"),equipment);
            Invisible(picker);Shot(picker,"equipment");
            Check(Children<CheckBox>(picker).Count()==17,"primary equipment checklist");picker.Close();
            var configPlan=ConfigFile.Plan(r,token);
            Check(configPlan.Changes.Count==1 && configPlan.Preview.Contains("bots_limit"),"live configuration preview isolated");
            number.Text=ui.CurrentConfig.Options.Single(x=>x.Key=="bots_limit").Current;
            Click(ui,"NavInspect");
            Shot(w,"checks");
            Check(ui.Get<ListBox>("Problems").Items.Count==r.Findings.Count && r.Findings.Any(x=>x.Group=="历史日志"),"findings shown and historical plugin errors categorized");
            if(ui.Get<Button>("FirstRelated").IsVisible)
            {
                var subject=((Finding)ui.Get<ListBox>("Problems").SelectedItem).Subject;
                Click(ui,"FirstRelated");Check(list.SelectedItem==subject,"diagnostic navigates to originating item");
            }
            Click(ui,"NavDisk");WaitFor(()=>ui.tree!=null,"load game root");
            Check(ui.tree.Items.Any(x=>x.Name=="left4dead2.exe"),"physical game root file browser");
            var child=r.PluginFiles.First();
            ui.FindInFiles(child.Path);WaitFor(()=>ui.tree!=null,"locate SMX in browser");
            Check(((DiskItem)ui.Get<ListBox>("DiskRows").SelectedItem).Name==child.PathName,"locate selected file");
            Click(ui,"Digest");WaitFor(()=>ui.Get<TextBox>("HashResult").Visibility==Visibility.Visible,"SHA-256");
            Check(ui.Get<TextBox>("HashResult").Text.EndsWith(Hash(child.Path)),"UI checksum");
            Shot(w,"files");
            string pluginFolder=ui.tree.Folder;
            Click(ui,"DiskBack");WaitFor(()=>ui.tree!=null,"back to root");
            Check(ui.tree.Folder=="" && ui.Get<Button>("DiskForward").IsEnabled,"disk back history");
            Click(ui,"DiskForward");WaitFor(()=>ui.tree!=null,"return to plugin folder");
            Check(ui.tree.Folder==pluginFolder && ((DiskItem)ui.Get<ListBox>("DiskRows").SelectedItem).Name==child.PathName,"forward restores selected file");
            Click(ui,"EditAddress");
            Check(ui.Get<TextBox>("DiskAddress").Text==Path.GetDirectoryName(child.Path),"address bar exposes selected folder");
            ui.GoToAddress("left4dead2/cfg/sourcemod/bots.cfg");WaitFor(()=>ui.tree!=null,"navigate to config");
            Check(((DiskItem)ui.Get<ListBox>("DiskRows").SelectedItem).Name=="bots.cfg","direct file address selects rather than executes");
            Click(ui,"DiskBack");WaitFor(()=>ui.tree!=null,"back to previous plugin");
            var header=FileInspection.Inspect(game,(DiskItem)ui.Get<ListBox>("DiskRows").SelectedItem,token);
            Check(header.Lines.First().Contains("SHA-256"),"SMX inspector static header");
            var dialog=ui.PreviewFile(header);Invisible(dialog);Shot(dialog,"file-preview");dialog.Close();
            ui.FindInFiles(game);WaitFor(()=>ui.tree!=null,"navigate to root");
            ui.Get<CheckBox>("Deep").IsChecked=true;
            timer.Restart();ui.BrowseFolder("");WaitFor(()=>ui.tree!=null,"recursive game scan");
            Console.WriteLine("FILES "+ui.tree.Items.Count+" SKIPPED "+ui.tree.Skipped+" BYTES "+ui.tree.Bytes+" in "+timer.ElapsedMilliseconds+" ms");
            Check(ui.tree.Items.Count>1000 && ui.tree.Recursive && !ui.tree.Limited,"recursive game browser indexed");
            ui.Get<TextBox>("DiskQuery").Text="ext:vpk workshop";
            WaitFor(()=>ui.Get<ListBox>("DiskRows").Items.Count==r.Workshop,"query workshop folder");
            Shot(w,"search");
            ui.GoToAddress(child.Path);WaitFor(()=>ui.tree!=null,"leave recursive search");
            Check(!ui.Get<Button>("DiskForward").IsEnabled,"new route clears forward history");
            Click(ui,"DiskBack");WaitFor(()=>ui.tree!=null,"restore recursive search");
            Check(ui.tree.Recursive && ui.Get<TextBox>("DiskQuery").Text=="ext:vpk workshop" && ui.Get<ListBox>("DiskRows").Items.Count==r.Workshop,"recursive scope, filter and results restored");
            var contents=FileInspection.Inspect(game,ui.tree.Items.First(x=>x.Name=="1968764163.vpk"),token);
            var details=ui.PreviewFile(contents);Invisible(details);Shot(details,"resource-preview");details.Close();
            Click(ui,"NavHistory");Shot(w,"history");
            Check(!ui.Get<Button>("Undo").IsEnabled,"empty history cannot undo");
            Click(ui,"Theme");Click(ui,"NavWorkshopNav");Shot(w,"light");
            Click(ui,"Theme");w.Width=900;w.Height=610;w.UpdateLayout();
            foreach(var page in new[]{"WorkshopNav","Install","Settings","Presets","Inspect","Disk","History"})
            {
                Click(ui,"Nav"+page);Shot(w,"small-"+page);
                var frame=(FrameworkElement)w.Content;
                Check(frame.ActualWidth>0 && ui.Get<Button>("Nav"+page).ActualWidth>0,"render "+page+" at compact size");
            }
            w.Width=1380;w.Height=886;w.UpdateLayout();
            Click(ui,"NavLibrary");
            var top=r.Items.First(x=>x.ActionName=="停用插件");
            var note=ui.NoteDialog(top);Invisible(note);Shot(note,"notes");note.Close();
            var review=ui.Review(configPlan.Title,configPlan.Preview,"备份并应用",false);Invisible(review);Shot(review,"review");review.Close();
            Check(liveList==Optional(Path.Combine(liveGame,Checklist)) && Journal.HeadId(liveGame)==head && !Directory.Exists(Journal.Store(liveGame)),"all live previews and navigation are read-only");
            ExternalLibraryUI(ui,Path.Combine(run,"New"));
            Demo(ui);
            w.Close();GC.KeepAlive(app);
        }
        static void Demo(Desktop ui)
        {
            var w=ui.Window;
            string root=Path.Combine(run,"UITest");Game(root);
            Make(root,Checklist,Utf.GetBytes("AddonList { \"workshop/5523.vpk\" \"1\" }"));
            Make(root,AddonsDir+@"workshop\5523.vpk",Verify.Bundle(1,true,"demo_test"));
            Make(root,BotPath,Utf.GetBytes("// Bot\nbots_limit \"4\"\n"));
            var scan=Scan(root);ui.Display(scan,0);
            Click(ui,"Favorite");Check(scan.Items[0].Star,"bookmarked item persisted in isolated profile");
            Click(ui,"NavPresets");var withOptions=ui.Get<CheckBox>("SceneOptions");withOptions.IsChecked=true;withOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,withOptions));
            Check(ui.ValuesToUse().Count==1,"optional gameplay snapshot from UI");
            ui.Get<TextBox>("SceneName").Text="本地测试";Click(ui,"SceneOff");Click(ui,"SaveScene");
            Check(Notebook.ReadFrom(root).Presets.Single().Enabled==0 && ui.Get<Button>("UseScene").IsEnabled,"save preset without writing to game");
            var portable=PresetFile.Write(root,scan.Notes.Presets.Single());
            ui.ImportPreset(portable);
            Check(ui.Get<TextBox>("SceneName").Text!="本地测试" && ui.ValuesToUse().Count==1 && !ui.Get<Button>("DropScene").IsEnabled,"import as draft without overwriting saved profile");
            ui.LoadScene(scan.Notes.Presets.Single());
            var flags=ui.DraftFlags(false);var plan=BatchChanges.Build(scan,flags,"应用玩法预设  /  本地测试",token);Journal.Apply(plan);
            var fresh=Scan(root);ui.Display(fresh,0);Click(ui,"NavHistory");
            Check(ui.Get<Button>("Undo").IsEnabled && fresh.Activity.Count==1 && ui.Get<TextBox>("RestoreDetail").Text.Contains("addonlist.txt"),"backup history entry and rollback target");
            Undo(root);
            ui.Display(Scan(root),0);
            Check(!ui.Get<Button>("Undo").IsEnabled,"refresh history after restore");

            // Exercise the actual modal and async desktop commands against the isolated fixture only.
            bool accept=false;
            int expected=0,seen=0;
            EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((sender,args)=>{
                var modal=sender as Window;
                if(selectResiduals && modal!=null && modal.Owner==w && modal.Title=="选择残留")
                {
                    modal.Opacity=0;modal.ShowInTaskbar=false;
                    modal.Dispatcher.BeginInvoke(new Action(()=>{
                        Children<Button>(modal).Single(b=>b.Name=="AllRemnants").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Children<Button>(modal).Single(b=>b.Name=="PreviewRemnants").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }),DispatcherPriority.ApplicationIdle);
                    return;
                }
                // Static preview inspections use Show(). Only automate a requested modal operation.
                if(seen>=expected || modal==null || modal.Owner!=w || !(modal.Content is DockPanel) ||
                    (modal.Title!="变更预览" && modal.Title!="备份与撤销"))return;
                modal.Opacity=0;modal.ShowInTaskbar=false;
                modal.Dispatcher.BeginInvoke(new Action(()=>{
                    var pane=(DockPanel)modal.Content;
                    var check=Children<CheckBox>(pane).Single(b=>b.Name=="ReviewConsent");
                    var confirm=Children<Button>(pane).Single(b=>b.Name=="Confirm");
                    Check(!confirm.IsEnabled && check.IsChecked!=true,"modal starts locked "+seen);
                    Check(pane.Children.OfType<TextBlock>().Any(t=>t.Text.Contains(root)),"test preview bound only to isolated path "+seen);
                    if((string)confirm.Content=="确认高权限授权")
                        Check(((string)check.Content).Contains("高权限"),"dedicated elevated grant confirmation");
                    foreach(var option in Children<CheckBox>(pane).Where(x=>x.Tag is Uninstall.Companion))
                    {
                        check.IsChecked=true;option.IsChecked=true;
                        Check(!confirm.IsEnabled && check.IsChecked!=true,"changing a companion after reviewing invalidates consent");
                    }
                    seen++;
                    if(!accept){modal.DialogResult=false;return;}
                    check.IsChecked=true;
                    Check(confirm.IsEnabled,"explicit review opens confirmation "+seen);
                    confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,confirm));
                }),DispatcherPriority.ApplicationIdle);
            }));
            Action<string,bool> operation=(key,apply)=>{
                accept=apply;expected++;
                Click(ui,key);
                WaitFor(()=>seen==expected && !ui.Get<ProgressBar>("Working").IsVisible && ui.Get<TextBox>("Root").IsEnabled,key);
                Check(ui.Get<TextBox>("Root").Text==root,"same target after UI "+key);
            };
            Click(ui,"NavWorkshopNav");
            string original=Snapshot(root);
            operation("Manage",false);
            Check(Snapshot(root)==original && !Journal.History(root).Any(),"cancel leaves files and receipts alone");
            operation("Manage",true);
            Check(!Scan(root).Switches.Single().Value.SwitchState.Value && ui.Get<Border>("Notice").Visibility==Visibility.Visible,"apply via actual modal and automatic refresh");
            Click(ui,"NoticeLink");operation("Undo",true);
            Check(Snapshot(root)==original,"undone through desktop history and rescan");
            Click(ui,"NavSettings");
            var value=Children<TextBox>(ui.Get<StackPanel>("OptionFields")).Single(x=>(string)x.Tag=="bots_limit");
            value.Text="12";
            operation("ApplyOptions",true);
            Check(Scan(root).Configs.Single().Options.Single().Current=="12","desktop parameter commit");
            Click(ui,"NoticeLink");operation("Undo",true);
            Check(Snapshot(root)==original,"desktop configuration undo");
            Click(ui,"NavPresets");
            operation("UseScene",true);
            Check(Scan(root).Switches.Values.Single().SwitchState==false,"saved scene applied through UI");
            Click(ui,"NoticeLink");operation("Undo",true);
            Check(Snapshot(root)==original,"desktop preset rollback");
            Click(ui,"NavWorkshopNav");Click(ui,"Multi");Click(ui,"SelectVisible");
            operation("ManyOff",true);Click(ui,"NoticeLink");operation("Undo",true);
            Check(Snapshot(root)==original && !Journal.History(root).Any(),"desktop batch apply, undo and checksum equality");
            var zipFile=TestZip("campaign/first.vpk",Verify.Bundle(2,true,"deskzip"));
            foreach(bool approved in new[]{false,true})
            {
                accept=approved;expected++;
                ui.ImportFiles(new[]{zipFile});
                WaitFor(()=>seen==expected && !ui.Get<ProgressBar>("Working").IsVisible && ui.Get<TextBox>("Root").IsEnabled,"UI ZIP preview");
                if(!approved)Check(original==Snapshot(root),"cancel ZIP preview from desktop");
                else Check(Scan(root).Items.Any(x=>x.ImportId!="" && x.Enabled==true) && ui.Get<ComboBox>("Scope").SelectedIndex==11,"ZIP confirmed once and selected imported category");
            }
            Click(ui,"NoticeLink");operation("Undo",true);
            Check(Snapshot(root)==original && !Journal.History(root).Any(),"desktop ZIP import and undo restored exact state");
            RemovalUI(ui,root,operation);
            AdminUI(ui,root,operation);
            root=Path.Combine(run,"OneClick");SetupDemo(ui,root,operation);
            var pref=Preferences.ReadLocal();pref.Save(root,true);
            var testRead=Preferences.ReadLocal();
            Check(testRead.GameRoot==root && testRead.Light,"chosen root and palette stored in portable test folder");
            string outside=Path.Combine(run,"New","JS-MODS");
            testRead.Save(root,false,outside);
            var restored=Preferences.ReadLocal();
            Check(restored.GameRoot==root && !restored.Light && restored.PackageLibrary==outside,"old portable preferences upgraded with remembered external directory");
            restored.Save(root,false,"");
            Check(Preferences.ReadLocal().PackageLibrary=="","external folder can be forgotten");
            Deny(()=>pref.Save("",false),"concurrent preference write blocked");
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding=Utf;
                var parent=Path.GetFullPath(args[0]);
                Assert(parent.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase) && Library.Plain(parent),"Invalid scratch location");
                run=Path.Combine(parent,"desk-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(run);
                Console.WriteLine("Artifacts: "+run);
                if(args.Length>1)
                {
                    RunGeneratedTests(args);
                    Console.WriteLine("ALL PASS "+checks);return 0;
                }
                IdentityTests();AdminTests();UninstallTests();DiskAndLabels();FileViews();Switches();Gameplay();MixedPackages();IndependentPlugin();ImportOverlap();ZipImport();Presets();IndependentNeeds();CoreProvider();FullInstallation();CatalogLifecycle();UserInterface();
                Console.WriteLine("ALL PASS "+checks);return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
#endif
