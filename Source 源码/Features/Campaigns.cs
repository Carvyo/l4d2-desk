using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace L4D2Desk
{
    // Mission text is advisory. Only verified BSP filenames are ever eligible for "map".
    internal sealed class MissionLevel
    {
        internal string Manifest, Mode, Id, Label;
        internal int Number;
        internal static void Read(List<MissionLevel> result, string file, string text)
        {
            var path = new string[16];
            var found = new List<MissionLevel>();
            string key=null, map="", label="";
            int depth=0;
            foreach (string word in ValveText.Tokens(text))
            {
                if (word=="{")
                {
                    if (key==null || depth>=path.Length) return;
                    path[depth++]=key;
                    if (depth==4) {map="";label="";}
                    key=null;
                }
                else if (word=="}")
                {
                    if (depth==0 || key!=null) return;
                    int number;
                    if (depth==4 && map.Length>0 && map.Length<=128 && Library.Ignore.Equals(path[0],"mission") &&
                        Library.Ignore.Equals(path[1],"modes") && path[2].Length<=64 &&
                        int.TryParse(path[3], NumberStyles.None, CultureInfo.InvariantCulture, out number) && number>0)
                    {
                        found.Add(new MissionLevel {Manifest=file, Mode=path[2], Number=number, Id=map,
                            Label=label.StartsWith("#",StringComparison.Ordinal)?"":Library.Clean(label,120)});
                    }
                    depth--;
                }
                else if (key==null) key=word;
                else
                {
                    if (depth==4)
                    {
                        if (Library.Ignore.Equals(key,"Map")) map=word;
                        if (Library.Ignore.Equals(key,"DisplayName")) label=word;
                    }
                    key=null;
                }
            }
            if (depth==0 && key==null) result.AddRange(found);
        }
    }

    internal sealed class ChapterChoice
    {
        public string Number {get; private set;}
        public string Id {get; private set;}
        public string Label {get; private set;}
        public string Hint => Label=="" ? Id : Id+"   ·   "+Label;
        internal int Match(string key)
        {
            if (key.StartsWith("maps/",StringComparison.OrdinalIgnoreCase) || key.StartsWith("maps\\",StringComparison.OrdinalIgnoreCase)) key=key.Substring(5);
            if (key.EndsWith(".bsp",StringComparison.OrdinalIgnoreCase)) key=key.Substring(0,key.Length-4);
            if (key.Length==0) return 0;
            if (Library.Ignore.Equals(key,Id)) return 5;
            if (Id.StartsWith(key,StringComparison.OrdinalIgnoreCase)) return 3;
            if (Id.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0) return 2;
            return Label.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0 ? 1 : 0;
        }
        internal int Score(string[] terms)
        {
            int score=0;
            foreach (string term in terms) score+=Match(term);
            return score;
        }
        static readonly Regex Digits = new Regex("[0-9]+",RegexOptions.CultureInvariant);
        // A pack may contain multiple missions or maps not listed in any mode.
        // Start with coop order, then other named levels, then unmatched files.
        internal static ChapterChoice[] Build(Entry entry)
        {
            var info=entry.PackInfo;
            IEnumerable<string> ids=info==null ? (IEnumerable<string>)entry.MapNames : info.PlayableNames;
            var remaining=new Dictionary<string,string>(Library.Ignore);
            foreach (string id in ids)
                if (Desktop.MapCommand(id)!=null && !remaining.ContainsKey(id)) remaining.Add(id,id);
            var rows=new List<ChapterChoice>();
            if (info!=null && remaining.Count!=0)
            {
                foreach (var level in info.CampaignOrder.OrderBy(x=>Library.Ignore.Equals(x.Mode,"coop")?0:1)
                    .ThenBy(x=>x.Manifest,Library.Ignore).ThenBy(x=>x.Mode,Library.Ignore).ThenBy(x=>x.Number))
                {
                    string actual;
                    if (!remaining.TryGetValue(level.Id,out actual)) continue;
                    rows.Add(new ChapterChoice{Id=actual,Label=Library.Ignore.Equals(level.Label,actual)?"":level.Label});
                    remaining.Remove(actual);
                }
            }
            foreach (string id in remaining.Values.OrderBy(x=>Digits.Replace(x,m=>m.Value.PadLeft(10,'0')),Library.Ignore)
                .ThenBy(x=>x,Library.Ignore))
                rows.Add(new ChapterChoice{Id=id,Label=""});
            for (int i=0;i<rows.Count;i++) rows[i].Number=(i+1).ToString("00",CultureInfo.InvariantCulture);
            return rows.ToArray();
        }
    }

    internal sealed partial class Entry
    {
        internal CampaignSet CampaignSet;
        internal int Part;
        internal bool InCampaigns => Map || CampaignSet!=null || PackInfo?.CampaignFlag==true;
        internal bool ProtectTextures=>InCampaigns||PossibleCompanion||PackInfo?.EmbeddedVpks>0||PackInfo?.SeparateVolumes==true;
        internal bool PossibleCompanion;
        internal ChapterChoice[] ChaptersShown=Array.Empty<ChapterChoice>();
        public string ListTitle => CampaignSet==null || CampaignSet.Named || Alias.Length!=0 ? DisplayName :
            CampaignSet.Name+Ui.T("  ·  第 ")+Part+(Ui.English?"":" 包");
        internal string MapKind => Map ? (ChaptersShown.Length==0 ? Ui.T("地图战役") : Ui.Chapters(ChaptersShown.Length)) :
            PackInfo!=null && PackInfo.Types.Contains("材质") ? Ui.T("配套材质") : Ui.T("配套资源");
    }

    // A group can prevent a partial change. It never grants write access:
    // every selected file still needs its own permissions, identity and preview.
    internal sealed class CampaignSet
    {
        internal string Name;
        internal int Total;
        internal Entry[] Files;
        internal bool Named;
        internal Entry Main => Files.FirstOrDefault(e=>e.ChaptersShown.Length>0);
        internal static bool HasMaps(Entry e)=>e.Map&&e.PackInfo?.Maps>0;
        internal bool CanActivate=>!Incomplete&&Files.Any(e=>e.Enabled==false)&&
            Files.All(e=>e.Enabled==true||e.Enabled==false&&e.Switchable&&e.ActionName!="");
        internal static void CheckRemoval(IEnumerable<Entry> selected)
        {
            var removing=new HashSet<Entry>(selected);
            // A second playable chapter can also contain shared materials or models.
            foreach(var item in removing.Where(x=>x.CampaignSet!=null))
                SafeFiles.Assert(!item.CampaignSet.Files.Any(m=>HasMaps(m)&&!removing.Contains(m)),
                    Ui.T("地图主包仍在使用配套资源。请保留资源包，或核对后一起卸载。")+item.CampaignSet.Name);
        }
        // The preview buttons and final validation must agree, even when a preset
        // enables one package and disables another in the same operation.
        static Entry BlockedChange(IEnumerable<Entry> changed,IDictionary<string,bool> wanted)
        {
            foreach(var e in changed.Where(x=>x.CampaignSet!=null))
            {
                var set=e.CampaignSet;
                if(!wanted[e.SwitchKey] && set.Files.Any(x=>HasMaps(x)&&
                    (x.Switchable?BatchChanges.Result(x,wanted):x.Enabled!=false)))return e;
                if(HasMaps(e)&&wanted[e.SwitchKey]&&(set.Incomplete||!set.Files.All(x=>
                    x.Switchable&&wanted.ContainsKey(x.SwitchKey)?wanted[x.SwitchKey]:x.Enabled==true)))return e;
            }
            return null;
        }
        internal static void CheckChanges(IEnumerable<Entry> changed,IDictionary<string,bool> wanted)
        {
            var blocked=BlockedChange(changed,wanted);
            if(blocked!=null)SafeFiles.Assert(false,(wanted[blocked.SwitchKey]?
                Ui.T("地图缺少已启用的配套资源，请先补齐分包并核对开关。"):Ui.T("请先停用地图主包，或一起预览停用。"))+blocked.CampaignSet.Name);
        }
        internal static string ToggleHint(IEnumerable<Entry> picked,bool enable,bool single=false)
        {
            var changes=picked.Where(x=>x.CampaignSet!=null&&x.Switchable&&x.Enabled==!enable).Distinct().ToArray();
            if(changes.Length==0)return "";
            var blocked=BlockedChange(changes,changes.ToDictionary(x=>x.SwitchKey,x=>enable,Library.Ignore));
            if(blocked==null)return "";
            if(!enable)return Ui.T("请先停用地图主包，或一起预览停用。");
            if(!blocked.CampaignSet.CanActivate)return Ui.T("请先补齐缺少的分包或核对各包开关。");
            return single?Ui.T("请点上方的“一起启用…”，先预览整套战役。"):Ui.T("请同时选中这套战役中尚未启用的分包。");
        }
        internal bool Incomplete => Files.Length<Total || Main==null || Files.Any(x=>x.Status=="索引待核对");
        internal bool NeedsAttention=>Incomplete||Files.Any(x=>HasMaps(x)&&x.Enabled==true)&&Files.Any(x=>x.Enabled!=true);
        internal string Summary
        {
            get
            {
                string line=Named?(Ui.English?"Linked packages: "+Files.Length:"已关联 "+Files.Length+" 个包"):
                    Ui.T("已找到 ")+Files.Length+" / "+Total+Ui.T(" 个分包");
                var missing=Named?Array.Empty<int>():Enumerable.Range(1,Total).Except(Files.Select(x=>x.Part)).ToArray();
                if (missing.Length>0)
                    line+=Ui.T("   ·   未找到第 ")+string.Join(Ui.T("、"),missing.Take(5))+(missing.Length>5?Ui.T(" 等"):"")+(Ui.English?"":" 包");
                if (Files.Any(x=>x.Status=="索引待核对"))line+="   ·   "+Ui.T("索引待核对");
                if (Main==null) line+=Ui.T("   ·   未找到可选关卡");
                if (Files.Any(x=>x.Enabled==false)) line+=Ui.T("   ·   有分包停用");
                if (Files.Any(x=>!x.Enabled.HasValue)) line+=Ui.T("   ·   有开关未知");
                return line;
            }
        }
        sealed class Piece
        {
            internal Entry Item;
            internal string Name;
            internal int Index, Count;
        }
        static readonly Regex Numbering = new Regex(
            @"(?:^|[\s\[\(（【\-_：:])(?:(?:part(?:e|ie)?|vol(?:ume)?\.?|分包|第)\s*)?"+
            @"(?<i>[0-9]{1,2})\s*(?:/|／|\s(?:of|de)\s)\s*(?<n>[0-9]{1,2})(?![0-9])",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        static Piece PartOf(Entry item)
        {
            var p=item.PackInfo;
            if (p==null || item.AddonKey=="" || p.Author=="" || p.Title=="" || p.Title.StartsWith("#",StringComparison.Ordinal)) return null;
            // Do not infer a set from adjacent workshop IDs or a shared filename prefix.
            var m=Numbering.Match(p.Title);
            if (!m.Success) return null;
            int index=int.Parse(m.Groups["i"].Value,CultureInfo.InvariantCulture);
            int count=int.Parse(m.Groups["n"].Value,CultureInfo.InvariantCulture);
            string title=p.Title.Substring(0,m.Index).TrimEnd(' ','-','_','·','[','(','（','【','–','—',':','：');
            if (index<1 || index>count || count<2 || count>64 || title.Length<2) return null;
            return new Piece{Item=item,Name=title,Index=index,Count=count};
        }

        static bool DeclaredCompanion(Piece part)
        {
            // With no map pack installed, a name and a number alone prove nothing.
            // Require an author-supplied reference to THIS campaign and relevant payload.
            var p=part.Item.PackInfo;
            if (!p.Types.Contains("材质") && !p.Types.Contains("模型") && !p.Types.Contains("声音")) return false;
            foreach (string word in new[]{"campanha ","campaign ","战役 ","战役"})
                if (p.Description.IndexOf(word+part.Name,StringComparison.OrdinalIgnoreCase)>=0) return true;
            return false;
        }
        // Some campaigns use "Campaign - Resources" instead of part numbers.
        // Require the same author and version, a unique BSP owner and actual resource payload.
        static readonly Regex ResourceTitle=new Regex(
            @"^(?<name>.{2,}?)[\s\-_:·–—（(\[【]+(?<shared>shared\s+)?"+
            @"(?:(?:resources?|assets?|materials?|textures?|models?|sounds?)(?:\s+pack)?|配套资源包?|资源包|材质包|模型包|声音包|贴图包)[\s）)\]】]*$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static void NamedResources(ScanResult scan)
        {
            var available=scan.Items.Where(e=>e.CampaignSet==null&&e.AddonKey!=""&&e.PackInfo!=null&&
                e.PackInfo.Author!=""&&e.PackInfo.Title!=""&&!e.PackInfo.Title.StartsWith("#",StringComparison.Ordinal)).ToArray();
            var owners=available.Where(HasMaps).ToLookup(x=>x.PackInfo.Title,Library.Ignore);
            var groups=new Dictionary<Entry,List<Entry>>();
            foreach(var e in available.Where(x=>!HasMaps(x)))
            {
                var pack=e.PackInfo;
                if(!pack.Types.Overlaps(new[]{"材质","模型","声音","粒子特效"})&&pack.EmbeddedVpks==0)continue;
                var m=ResourceTitle.Match(pack.Title);
                if(!m.Success)continue;
                var name=m.Groups["name"].Value.TrimEnd(' ','-','_',':','·','–','—','（','(','[','【');
                var candidates=owners[name];
                if(m.Groups["shared"].Success)
                    candidates=candidates.Concat(owners[pack.Title.Substring(0,m.Groups["shared"].Index+"shared".Length)]);
                var match=candidates.Where(x=>Library.Ignore.Equals(x.PackInfo.Author,pack.Author)&&
                     Library.Ignore.Equals(x.PackInfo.Version,pack.Version)).Take(2).ToArray();
                if(match.Length==0)continue;
                e.PossibleCompanion=true;
                if(match.Length!=1)continue;
                List<Entry> group;
                if(!groups.TryGetValue(match[0],out group))groups.Add(match[0],group=new List<Entry>{match[0]});
                group.Add(e);
            }
            foreach(var g in groups.Values)
            {
                if(g.Count>64||g.Select(x=>x.PackInfo.Title).Distinct(Library.Ignore).Count()!=g.Count)continue;
                var set=new CampaignSet{Name=g[0].PackInfo.Title,Files=g.ToArray(),Total=g.Count,Named=true};
                foreach(var entry in g)
                {
                    entry.CampaignSet=set;
                    entry.Tags+=Ui.T(" 地图战役 ")+set.Name+" "+entry.MapKind;
                    entry.Evidence+=Ui.T("\n按包内战役名、作者、版本及实际地图或资源关联，未合并文件。");
                }
            }
        }
        internal static void Index(ScanResult scan,CancellationToken token)
        {
            var all=new List<Piece>();
            foreach (var entry in scan.Items)
            {
                token.ThrowIfCancellationRequested();
                if (entry.Map) entry.ChaptersShown=ChapterChoice.Build(entry);
                var piece=PartOf(entry);
                if (piece!=null) all.Add(piece);
            }
            foreach (var parts in all.GroupBy(x=>new {
                Name=x.Name.ToUpperInvariant(), Author=x.Item.PackInfo.Author.ToUpperInvariant(),
                Version=x.Item.PackInfo.Version.ToUpperInvariant(),x.Count}))
            {
                token.ThrowIfCancellationRequested();
                if (!parts.Any(x=>x.Item.Map || x.Item.PackInfo.CampaignFlag || DeclaredCompanion(x))) continue;
                var rows=parts.OrderBy(x=>x.Index).ToArray();
                foreach(var row in rows)row.Item.PossibleCompanion=true;
                if (rows.GroupBy(x=>x.Index).Any(g=>g.Count()!=1)) continue;
                var linked=rows.Where(x=>x.Item.Map || x.Item.PackInfo.CampaignFlag ||
                    x.Item.PackInfo.EmbeddedVpks>0||x.Item.PackInfo.Types.Overlaps(new[]{"材质","模型","声音","粒子特效","界面或文本"})).ToArray();
                var set=new CampaignSet{Name=linked[0].Name, Total=linked[0].Count, Files=linked.Select(x=>x.Item).ToArray()};
                foreach (var item in linked)
                {
                    var entry=item.Item;
                    entry.CampaignSet=set;
                    entry.Part=item.Index;
                    entry.Tags+=Ui.T(" 地图战役 ")+entry.ListTitle+" "+entry.MapKind;
                    entry.Evidence+=Ui.T("\n按包内标题、分包编号、作者、版本与资源类型关联。每个文件仍单独管理。");
                }
            }
            NamedResources(scan);
        }
    }
}
