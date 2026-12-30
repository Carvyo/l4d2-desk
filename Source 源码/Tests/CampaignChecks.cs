using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace L4D2Desk
{
    // Only used in a new, isolated scratch directory. No downloaded or game content.
    internal static class CampaignChecks
    {
        internal static byte[] Pack(string info, string mission, string[] maps, bool textures=false, int version=2,byte[] embedded=null)
        {
            using(var tree=new MemoryStream())
            using(var payload=new MemoryStream())
            using(var b=new BinaryWriter(tree))
            {
                Action<string> word=x=>{b.Write(Encoding.UTF8.GetBytes(x));b.Write((byte)0);};
                Action<string,string,string,string> add=(ext,dir,stem,content)=>{
                    word(ext);word(dir);word(stem);
                    byte[] raw=Encoding.UTF8.GetBytes(content);
                    int preload=Math.Min(raw.Length,7);
                    b.Write((uint)0);b.Write((ushort)preload);b.Write((ushort)0x7fff);
                    b.Write((uint)payload.Length);b.Write((uint)(raw.Length-preload));b.Write((ushort)0xffff);
                    b.Write(raw,0,preload);payload.Write(raw,preload,raw.Length-preload);
                    word("");word("");
                };
                add("txt"," ","addoninfo",info);
                if(mission!=null)add("txt","missions","story",mission);
                foreach(string map in maps)add("bsp","maps",map,"");
                if(textures)add("vtf","materials/story","tiles","");
                if(embedded!=null)
                {
                    word("vpk");word("addons");word("resources");
                    b.Write((uint)0);b.Write((ushort)0);b.Write((ushort)0x7fff);
                    b.Write((uint)payload.Length);b.Write((uint)embedded.Length);b.Write((ushort)0xffff);
                    payload.Write(embedded,0,embedded.Length);word("");word("");
                }
                word("");
                using(var file=new MemoryStream())
                using(var writer=new BinaryWriter(file))
                {
                    writer.Write((uint)0x55aa1234);writer.Write(version);writer.Write((uint)tree.Length);
                    if(version==2){writer.Write((uint)payload.Length);writer.Write(new byte[12]);}
                    writer.Write(tree.ToArray());writer.Write(payload.ToArray());
                    return file.ToArray();
                }
            }
        }
        static string Info(string name,string author="Artist",string version="2")=>
            "AddonInfo { addontitle \""+name+"\" addonauthor \""+author+"\" addonversion \""+version+"\" }";

        static void ResourceSafety(Desktop ui,string parent,Action<bool,string> check)
        {
            var token=CancellationToken.None;
            string home=Path.Combine(parent,"packs-"+Guid.NewGuid().ToString("N"));
            string root=Path.Combine(home,"game"),game=Path.Combine(root,"left4dead2"),files=Path.Combine(game,"addons");
            Directory.CreateDirectory(files);
            File.WriteAllText(Path.Combine(root,"left4dead2.exe"),"game fixture");
            File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"fixture");
            string list=Path.Combine(game,"addonlist.txt"),start="AddonList { }";
            File.WriteAllText(list,start);
            ScanResult scan()=>Library.Scan(root,s=>{},token);
            void undo()=>Journal.Undo(root,Journal.HeadId(root));
            void refuse(Action op,string test)
            {
                try{op();}
                catch(Exception ex)when(ex is InvalidDataException||ex is IOException){check(true,test);return;}
                throw new Exception("FAIL "+test);
            }
            var source=Path.Combine(home,"Map_001.vpk");
            var textures=Path.Combine(home,"Map_002.vpk");
            var embedded=Pack(Info("Nested"),null,Array.Empty<string>(),true);
            var data=Pack(Info("Bay Town"),null,new[]{"bay1"},true,2,embedded);
            File.WriteAllBytes(source,data);
            File.WriteAllBytes(textures,Pack(Info("Bay Town - Resources"),null,Array.Empty<string>(),true));
            var install=ContentActions.Import(scan(),new[]{source,textures},token);
            check(install.Changes.Count==3&&install.Preview.Contains("内嵌 VPK"),"preview numbered standalone files and embedded resources");
            Journal.Apply(install);
            var linked=scan();
            var main=linked.Items.Single(e=>e.Map);var res=linked.Items.Single(e=>!e.Map);
            check(main.PackInfo.EmbeddedVpks==1&&main.Files.Contains("resources.vpk")&&
                File.ReadAllBytes(main.Path).SequenceEqual(data)&&Directory.GetFiles(files).Length==2,
                "nested VPK remains byte-identical inside its owner, never extracted");
            check(main.CampaignSet!=null&&main.CampaignSet.Named&&main.CampaignSet==res.CampaignSet&&main.Switchable&&res.Switchable&&
                !new TexturePack(main).CanDisable&&!new TexturePack(res).CanDisable,
                "named companion and map are both excluded from texture cleanup");
            refuse(()=>ContentActions.Toggle(linked,res),"reject disabling a resource under an active campaign");
            refuse(()=>BatchChanges.Withdraw(linked,new[]{res},token),"protect linked resources on withdrawal");
            refuse(()=>Uninstall.Build(linked,new[]{res},token),"protect linked resources on uninstall");
            Journal.Apply(ContentActions.Toggle(linked,main,true));
            var bothOff=scan();main=bothOff.Items.Single(x=>x.Map);
            check(bothOff.Items.All(x=>x.Enabled==false),"intentional batch disable still available");
            refuse(()=>ContentActions.Toggle(bothOff,main),"reject an incomplete reactivation");
            ui.Display(bothOff,0);ui.OpenPage("Library");
            ui.Get<Button>("NavCampaign").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ui.Get<ListBox>("Items").SelectedItem=main;ui.Window.UpdateLayout();
            check(ui.Get<Button>("EnableCampaign").IsVisible&&ui.Get<Button>("EnableCampaign").IsEnabled,
                "disabled campaign offers a separate linked preview in WPF");
            check(!ui.Get<Button>("Manage").IsEnabled&&ui.Get<TextBlock>("ActionHint").Text.Contains("一起启用")&&
                ui.Get<Button>("Batch").IsEnabled,"standalone map action directs to the available full campaign preview");
            ui.Get<Button>("Multi").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ui.ChangePicks(new[]{main.PickKey},true);
            check(!ui.Get<Button>("ManyOn").IsEnabled&&ui.Get<TextBlock>("ActionHint").Text.Contains("同时选中"),
                "multi-select does not offer partial activation");
            ui.ChangePicks(bothOff.Items.Select(x=>x.PickKey),true);
            check(ui.Get<Button>("ManyOn").IsEnabled,"selecting the full campaign enables the batch preview");
            ui.Get<Button>("Multi").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var enable=BatchChanges.EnableCampaign(bothOff,main.CampaignSet,token);
            check(enable.Changes.Count==1&&enable.Preview.Contains("Map_002.vpk"),"linked activation previews only the checklist");
            Journal.Apply(enable);
            var again=scan();
            check(again.Items.All(x=>x.Enabled==true),"linked activation restores all verified packages");
            Journal.Apply(Uninstall.Build(again,again.Items,token));
            check(Directory.GetFiles(files).Length==0,"explicit whole campaign uninstall");
            undo();undo();undo();undo();
            check(File.ReadAllText(list)==start&&Directory.GetFiles(files).Length==0,
                "complete campaign rollback keeps the original checklist");
            var different=Path.Combine(home,"other.vpk");
            File.WriteAllBytes(different,Pack(Info("Bay Town - Resources","Other"),null,Array.Empty<string>(),true));
            Journal.Apply(ContentActions.Import(scan(),new[]{source,different},token));
            check(scan().Items.All(e=>e.CampaignSet==null),"resource suffix alone cannot associate another author's work");
            undo();
            File.WriteAllBytes(textures,Pack(Info("Bay Town - Shared Resources"),null,Array.Empty<string>(),true));
            Journal.Apply(ContentActions.Import(scan(),new[]{source,textures},token));
            var shared=scan();
            check(shared.Items.All(x=>x.CampaignSet?.Named==true&&x.ProtectTextures),
                "shared resource suffix links to the exact campaign");
            undo();
            File.WriteAllBytes(source,Pack(Info("Two Rivers (1/2)"),null,new[]{"river1"},true));
            File.WriteAllBytes(textures,Pack(Info("Two Rivers (2/2)"),null,new[]{"river2"},true));
            var first=ContentActions.Import(scan(),new[]{source},token);
            check(first.Preview.Contains("未找到第 2 包"),"import preview names a missing companion without blocking staged imports");
            Journal.Apply(first);
            var half=scan();
            var oldGroup=half.Items.Single().CampaignSet;
            var second=ContentActions.Import(half,new[]{textures},token);
            check(!second.Preview.Contains("未找到第")&&oldGroup==half.Items.Single().CampaignSet&&oldGroup.Incomplete,
                "import preview combines installed and incoming parts without changing the active scan");
            Journal.Apply(second);
            var complete=scan();
            var chapter=complete.Items.Single(e=>e.Part==2);
            check(complete.Items.All(x=>x.CampaignSet?.Incomplete==false&&x.Map),"two playable volumes form one campaign");
            refuse(()=>ContentActions.Toggle(complete,chapter),"one playable volume may provide resources to the other");
            refuse(()=>Uninstall.Build(complete,new[]{chapter},token),"one playable volume cannot be removed from another installed chapter");
            refuse(()=>BatchChanges.Withdraw(complete,new[]{chapter},token),"withdrawal also protects campaign chapters across import receipts");
            Journal.Apply(BatchChanges.Build(complete,complete.Items.ToDictionary(x=>x.SwitchKey,x=>false),"campaign off",token));
            var off=scan();
            refuse(()=>ContentActions.Toggle(off,off.Items.First()),"do not activate just one of two playable volumes");
            Journal.Apply(BatchChanges.EnableCampaign(off,off.Items.First().CampaignSet,token));
            check(scan().Items.All(e=>e.Enabled==true),"linked activation includes playable volumes imported separately");
            undo();undo();undo();undo();
            var dir=Path.Combine(home,"story_dir.vpk");var volume=Path.Combine(home,"story_000.vpk");
            var other=Path.Combine(home,"story_001.vpk");
            var bytes=Verify.Bundle(1,false,"split_map");
            int archive=Array.IndexOf(bytes,(byte)0x7f,12)-1;
            if(archive<=12||bytes[archive]!=255)throw new Exception("missing volume marker");
            bytes[archive]=0;bytes[archive+1]=0;
            File.WriteAllBytes(dir,bytes);File.WriteAllBytes(other,new byte[123]);
            refuse(()=>ContentActions.Import(scan(),new[]{dir},token),"reject missing volume before any import");
            File.WriteAllBytes(volume,new byte[1]);
            refuse(()=>ContentActions.Import(scan(),new[]{dir},token),"reject truncated volume");
            File.WriteAllBytes(volume,data.Concat(new byte[800]).ToArray());
            refuse(()=>ContentActions.Import(scan(),new[]{dir},token),"a directory cannot silently absorb an independent map as a raw volume");
            File.WriteAllBytes(volume,new byte[800]);
            var split=ContentActions.Import(scan(),new[]{dir},token);
            check(split.Changes.Count==3&&!split.Preview.Contains("001.vpk"),"only volumes actually referenced by the index are selected");
            var localPart=Path.Combine(files,Path.GetFileName(volume));
            Journal.Apply(split);
            var splitScan=scan();var index=splitScan.Items.Single();
            check(index.Bytes==bytes.Length+800,"displayed size includes volume storage");
            check(index.Switchable&&index.Removable&&File.Exists(localPart)&&!File.ReadAllText(list).Contains("_000")&&
                !File.Exists(Path.Combine(files,Path.GetFileName(other))),"a split VPK has one switch, no duplicate or unreferenced volumes");
            File.WriteAllBytes(other,Verify.Bundle(1,false,"independent_chapter"));
            Journal.Apply(ContentActions.Import(splitScan,new[]{other},token));
            var adjacent=scan();
            var independent=adjacent.Items.Single(e=>e.MapNames.Contains("independent_chapter"));
            check(adjacent.Items.Count==2&&independent.Switchable&&independent.Removable,"a same-stem numbered independent map stays visible beside a split set");
            Journal.Apply(Uninstall.Build(adjacent,new[]{independent},token));
            check(File.Exists(localPart)&&scan().Items.Single().MapNames.Contains("split_map"),"removing an independent map keeps neighboring volumes");
            undo();undo();
            splitScan=scan();index=splitScan.Items.Single();
            Journal.Apply(ContentActions.Toggle(splitScan,index,true));
            check(scan().Items.Single().Enabled==false,"receipt count includes referenced volumes");
            undo();
            splitScan=scan();
            Journal.Apply(BatchChanges.Withdraw(splitScan,splitScan.Items,token));
            check(!File.Exists(localPart)&&File.ReadAllBytes(volume).Length==800,"withdrawal removes only managed copies of referenced volumes");
            undo();
            splitScan=scan();
            Journal.Apply(Uninstall.Build(splitScan,splitScan.Items,token));
            check(!File.Exists(localPart),"uninstall includes the linked volume");
            undo();
            File.AppendAllText(localPart,"!");
            check(!scan().Items.Single().Switchable&&!scan().Items.Single().Removable,"a modified volume revokes receipt authorization");
            File.WriteAllBytes(localPart,new byte[800]);undo();
            foreach(bool same in new[]{true,false})
            {
                string zip=Path.Combine(home,"packs-"+same+".zip");
                using(var archiveFile=new ZipArchive(File.Create(zip),ZipArchiveMode.Create))
                foreach(var path in new[]{volume,dir})
                using(var output=archiveFile.CreateEntry((same||path==dir?"set/":"different/")+Path.GetFileName(path)).Open())
                using(var input=File.OpenRead(path))input.CopyTo(output);
                using(var input=new ArchiveInput())
                {
                    if(!same){refuse(()=>input.Plan(scan(),new[]{zip},token),"ZIP cannot pair volumes across folders");continue;}
                    var expanded=input.Plan(scan(),new[]{zip},token);
                    check(expanded.Changes.Count==3,"ZIP index resolves its referenced sibling regardless of file order");
                    Journal.Apply(expanded);undo();
                }
            }
            // Point a directory entry at an external member starting at byte zero.
            // A genuine nested VPK and an unrelated numbered map have the same header.
            var resource=Pack(Info("Interior"),null,new[]{"interior1"},true);
            var external=Pack(Info("Building"),null,new[]{"building1"},false,1,resource);
            Array.Resize(ref external,external.Length-resource.Length);
            const string marker="vpk\0addons\0resources\0";
            int at=Encoding.ASCII.GetString(external).IndexOf(marker,StringComparison.Ordinal);
            if(at<0)throw new Exception("missing embedded entry in fixture");
            at+=marker.Length;
            BitConverter.GetBytes(~ArchiveInput.AdvanceChecksum(uint.MaxValue,resource,resource.Length)).CopyTo(external,at);
            Array.Clear(external,at+6,6);
            string externalDir=Path.Combine(home,"complex_dir.vpk"),externalPart=Path.Combine(home,"complex_000.vpk");
            var padded=resource.Concat(new byte[31]).ToArray();
            File.WriteAllBytes(externalDir,external);
            padded[resource.Length-1]^=1;
            File.WriteAllBytes(externalPart,padded);
            refuse(()=>ContentActions.Import(scan(),new[]{externalDir},token),"same-size foreign nested volume rejected by member CRC");
            padded[resource.Length-1]^=1;
            File.WriteAllBytes(externalPart,padded);
            Journal.Apply(ContentActions.Import(scan(),new[]{externalDir},token));
            var owned=scan().Items.Single();
            check(owned.Removable&&owned.Switchable&&owned.PackInfo.EmbeddedVpks==1&&owned.MapNames.SequenceEqual(new[]{"building1"})&&
                owned.Bytes==external.Length+padded.Length,"nested volume CRC excludes padding, keeps its owner and adds no fake chapter");
            undo();
            string separate=Path.Combine(home,"adjacent_000.vpk"),conflict=Path.Combine(files,"adjacent_dir.vpk");
            File.WriteAllBytes(separate,resource);
            Journal.Apply(ContentActions.Import(scan(),new[]{separate},token));
            File.WriteAllBytes(conflict,external);
            var collision=scan();
            check(collision.Items.Count==2&&collision.Items.Any(x=>x.MapNames.Contains("interior1"))&&
                collision.Items.All(x=>!x.Switchable&&!x.Removable),"standalone map claimed by a new index stays visible and cannot be removed by either entry");
            var recorded=File.ReadAllBytes(list);
            File.WriteAllText(list,start);
            check(!scan().Items.Single().Removable,"an independent import receipt protects a claimed volume even if its checklist entry disappears");
            File.WriteAllBytes(list,recorded);File.Delete(conflict);undo();
            check(File.ReadAllText(list)==start&&Directory.GetFiles(files).Length==0&&File.Exists(other),
                "split package rollback leaves originals and unrelated files untouched");
        }
        internal static void Run(Desktop ui,string parent,Action<bool,string> check)
        {
            if(!Library.Plain(parent) || !parent.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Campaign tests require the scratch folder");
            string root=Path.Combine(parent,"campaign-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(root))throw new IOException("Fixture already exists");
            string game=Path.Combine(root,"left4dead2"), files=Path.Combine(game,"addons");
            Directory.CreateDirectory(files);
            Action<string,byte[]> put=(name,bytes)=>File.WriteAllBytes(Path.Combine(files,name+".vpk"),bytes);
            Action<string,string> asset=(file,title)=>put(file,Pack(Info(title),null,Array.Empty<string>(),true));
            Func<ScanResult> scan=()=>Library.Scan(root,s=>{},CancellationToken.None);
            string manifest="\"mission\" { \"modes\" { versus { 1 { Map \"x10\" } }  coop { "+
                "// skipped { comment }\n 2 { Map \"x1\" DisplayName \"Canal\" } "+
                "1 { Map \"X2\" DisplayName \"River Bridge\" } 3 { Map \"outside\" } "+
                "4 { Map \"x2\" } 5 { Map \"bad;run\" } } } }";
            put("a1",Pack(Info("Blue Bay (parte 1 de 3: maps)"),manifest,new[]{"x10","x1","x2","bonus10","bonus2","bad;run"},false,1));
            asset("a3","Blue Bay (parte 3 de 3: textures 2)");
            put("diffauthor",Pack(Info("Blue Bay (part 2 of 3)","Somebody"),null,new string[0],true));
            put("diffversion",Pack(Info("Blue Bay (part 2 of 3)","Artist","1"),null,new string[0],true));
            File.WriteAllText(Path.Combine(game,"addonlist.txt"),"\"AddonList\" { \"a1.vpk\" \"1\" \"a3.vpk\" \"0\" }");
            var result=scan();
            Func<string,Entry> find=name=>result.Items.Single(x=>x.AddonKey==name+".vpk");
            var head=find("a1");
            check(head.CampaignSet!=null && head.CampaignSet.Files.Length==2 && head.CampaignSet.Incomplete &&
                head.CampaignSet.Summary.Contains("未找到第 2 包") && head.CampaignSet.Summary.Contains("停用"),"map missing part and disabled companion");
            check(!find("diffauthor").InCampaigns && !find("diffversion").InCampaigns,"map names alone never link different authors or versions");
            check(find("a3").InCampaigns && !find("a3").Map && find("a3").ChaptersShown.Length==0 &&
                find("a3").CampaignSet.Main==head,"resource pack visible without fictitious levels");
            check(head.ChaptersShown.Select(x=>x.Id).SequenceEqual(new[]{"x2","x1","x10","bonus2","bonus10"}),
                "coop first, numeric order, deduplication, missing and unsafe names omitted");
            check(head.ChaptersShown[0].Label=="River Bridge" && head.Search(new[]{"River","x2.bsp"}),"mission display name and BSP search");
            asset("a2","Blue Bay (part 2 of 3)");
            put("long",Pack(Info("Long tale"),"mission { modes { coop { 1 { Map z72 } }",Enumerable.Range(1,72).Reverse().Select(i=>"z"+i).ToArray()));
            put("b1",Pack(Info("试演（第1/2包）"),null,new[]{"act1"}));
            asset("b2","试演（第2/2包）");
            asset("other1","Rainy Day [1/2]");asset("other2","Rainy Day [2/2]");
            result=scan();
            head=find("a1");
            check(head.CampaignSet.Files.Select(x=>x.Part).SequenceEqual(new[]{1,2,3}) && !head.CampaignSet.Incomplete &&
                head.CampaignSet.Files.Select(x=>x.ItemKey).Distinct().Count()==3 && head.Enabled==true && find("a3").Enabled==false,
                "separate package identity and switch state preserved");
            check(find("b2").CampaignSet?.Main==find("b1") && !find("other1").InCampaigns && !find("other2").InCampaigns,
                "numbered Chinese part recognized, unrelated material sets excluded");
            var large=find("long");
            check(large.ChaptersShown.Length==72 && large.ChaptersShown[0].Id=="z1" && large.ChaptersShown.Last().Id=="z72" &&
                large.Search(new[]{"maps/z72.bsp"}),"malformed manifest falls back to all 72 files in numeric order");
            ui.Display(result,0);
            ui.Get<Button>("NavCampaign").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var list=ui.Get<ListBox>("Items");
            var levels=ui.Get<ListBox>("Chapter");
            list.SelectedItem=head;
            check(list.Items.Count==6 && levels.Items.Count==5 && ui.Get<Border>("CampaignParts").Visibility==Visibility.Visible,
                "campaign filter includes companions and exposes mixed states");
            list.SelectedItem=find("a3");
            check(levels.Items.Count==0 && levels.SelectedItem==null,"switching to a companion clears the previous levels");
            check(ui.Get<Button>("CopyMap").ToolTip==null && !ui.Get<Button>("CopyMap").IsEnabled,
                "switching to a companion disables the previous command");
            ui.Window.UpdateLayout();
            check(ui.Get<Button>("ToMainMap").IsVisible,"disabled companion offers main-file navigation");
            ui.Get<Button>("ToMainMap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(list.SelectedItem==head && (string)ui.Get<Button>("CopyMap").ToolTip=="map x2","jump back to the real BSP");
            ui.Get<TextBox>("Query").Text="maps/z72.bsp";ui.Filter();
            check(list.SelectedItem==large && levels.SelectedIndex==71 && (string)ui.Get<Button>("CopyMap").ToolTip=="map z72",
                "chapter 72 searchable and correctly selected in WPF");
            ui.Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            put("orphan",Pack("AddonInfo { addontitle \"Amber (parte 2 de 2: texturas)\" addonauthor Artist "+
                "addondescription \"Parte 2 de 2 da campanha Amber: texturas\" }",null,new string[0],true));
            asset("a2again","Blue Bay (part 2 of 3)");
            result=scan();
            var orphan=find("orphan");
            check(orphan.InCampaigns && !orphan.Map && orphan.CampaignSet.Main==null &&
                orphan.CampaignSet.Summary.Contains("未找到第 1 包"),"campaign-specific material metadata can reveal an absent main file");
            check(find("a1").CampaignSet==null && find("a1").Map && !find("a2again").InCampaigns,
                "ambiguous part numbers are never merged or used to hide the map");
            check(find("a2again").ProtectTextures,"ambiguous campaign parts stay out of texture batch actions");
            ResourceSafety(ui,parent,check);
        }
    }
}
