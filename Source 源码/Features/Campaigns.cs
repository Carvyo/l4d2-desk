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
        internal bool InCampaigns => Map || CampaignSet!=null;
        internal ChapterChoice[] ChaptersShown=Array.Empty<ChapterChoice>();
        public string ListTitle => CampaignSet==null || Alias.Length!=0 ? DisplayName :
            CampaignSet.Name+Ui.T("  ·  第 ")+Part+(Ui.English?"":" 包");
        internal string MapKind => Map ? (ChaptersShown.Length==0 ? Ui.T("地图战役") : Ui.Chapters(ChaptersShown.Length)) :
            PackInfo!=null && PackInfo.Types.Contains("材质") ? Ui.T("配套材质") : Ui.T("配套资源");
    }

    // A collection affects browsing only. Never combine installation, activation or removal
    // permissions based on package titles. Each file keeps its own identity and receipt.
    internal sealed class CampaignSet
    {
        internal string Name;
        internal int Total;
        internal Entry[] Files;
        internal Entry Main => Files.FirstOrDefault(e=>e.ChaptersShown.Length>0);
        internal bool Incomplete => Files.Length<Total || Main==null;
        internal string Summary
        {
            get
            {
                string line=Ui.T("已找到 ")+Files.Length+" / "+Total+Ui.T(" 个分包");
                var missing=Enumerable.Range(1,Total).Except(Files.Select(x=>x.Part)).ToArray();
                if (missing.Length>0)
                    line+=Ui.T("   ·   未找到第 ")+string.Join(Ui.T("、"),missing.Take(5))+(missing.Length>5?Ui.T(" 等"):"")+(Ui.English?"":" 包");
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
                if (rows.GroupBy(x=>x.Index).Any(g=>g.Count()!=1)) continue;
                var linked=rows.Where(x=>x.Item.Map || x.Item.PackInfo.CampaignFlag ||
                    x.Item.PackInfo.Types.Overlaps(new[]{"材质","模型","声音","粒子特效","界面或文本"})).ToArray();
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
        }
    }
}
