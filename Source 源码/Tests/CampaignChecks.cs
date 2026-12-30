using System;
using System.Collections.Generic;
using System.IO;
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
        internal static byte[] Pack(string info, string mission, string[] maps, bool textures=false, int version=2)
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
        }
    }
}
