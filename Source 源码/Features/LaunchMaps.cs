using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class ScanResult
    {
        internal readonly List<LaunchMap> OfficialMaps=new List<LaunchMap>();
        internal LaunchMap[] LaunchMaps=Array.Empty<LaunchMap>();
    }

    // Each option is backed by a real file, or a top-level maps/*.bsp member of
    // a mounted package. A mission label is display text, never a command.
    internal sealed class LaunchMap
    {
        internal enum Origin { Official=1, Local, Workshop }
        internal Origin Source {get; private set;}
        internal Entry Owner {get; private set;}
        internal string Key {get; private set;}
        internal string Group {get; private set;}
        internal string Problem {get; private set;}="";
        internal bool Available=>Problem=="";
        internal string Campaign {get; private set;}
        internal string Aliases {get; private set;}
        public string Id {get; private set;}
        public string Number {get; private set;}
        public string Name {get; private set;}
        public string Title=>Name==Campaign?Campaign:Campaign+" · "+Name;
        public string Detail=>Title+Environment.NewLine+Id;
        internal string SourceName=>Source==Origin.Official?Ui.T("官方"):Source==Origin.Workshop?Ui.T("创意工坊"):Ui.T("本地导入");
        internal string Badge=>Source==Origin.Official?Group:Source==Origin.Workshop?Ui.T("工坊"):Ui.T("本地");
        public override string ToString()=>Title;
        internal bool Matches(string term)
        {
            if(term.StartsWith("maps/",StringComparison.OrdinalIgnoreCase)||term.StartsWith(@"maps\",StringComparison.OrdinalIgnoreCase))
                term=term.Substring(5);
            if(term.EndsWith(".bsp",StringComparison.OrdinalIgnoreCase))term=term.Substring(0,term.Length-4);
            return term.Length!=0&&(Id.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||
                Campaign.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||Name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||
                Aliases.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
        }

        // Chapter one and the installation folder are shared with Horde controls.
        // The remaining rows use chapter order, not alphabetical filename order.
        static readonly string[][] Chapters={
            new[]{"c1m2_streets|街道|Streets","c1m3_mall|购物中心|Mall","c1m4_atrium|中庭|Atrium"},
            new[]{"c2m2_fairgrounds|游乐场|Fairgrounds","c2m3_coaster|过山车|Coaster","c2m4_barns|谷仓|Barns","c2m5_concert|音乐会|Concert"},
            new[]{"c3m2_swamp|沼泽|Swamp","c3m3_shantytown|棚户区|Shantytown","c3m4_plantation|种植园|Plantation"},
            new[]{"c4m2_sugarmill_a|糖厂|Sugar Mill","c4m3_sugarmill_b|逃离糖厂|Mill Escape","c4m4_milltown_b|返回小镇|Return to Town","c4m5_milltown_escape|逃离小镇|Town Escape"},
            new[]{"c5m2_park|公园|Park","c5m3_cemetery|墓地|Cemetery","c5m4_quarter|法语区|Quarter","c5m5_bridge|大桥|Bridge"},
            new[]{"c6m2_bedlam|地下通道|Underground","c6m3_port|港口|Port"},
            new[]{"c7m2_barge|驳船|Barge","c7m3_port|港口|Port"},
            new[]{"c8m2_subway|地铁|Subway","c8m3_sewers|下水道|Sewers","c8m4_interior|医院|Hospital","c8m5_rooftop|屋顶|Rooftop"},
            new[]{"c9m2_lots|卡车仓库|Truck Depot"},
            new[]{"c10m2_drainage|排水沟|Drains","c10m3_ranchhouse|教堂|Church","c10m4_mainstreet|小镇|Town","c10m5_houseboat|船屋|Boathouse"},
            new[]{"c11m2_offices|起重机|Crane","c11m3_garage|建筑工地|Construction Site","c11m4_terminal|航站楼|Terminal","c11m5_runway|跑道|Runway"},
            new[]{"c12m2_traintunnel|隧道|Tunnel","c12m3_bridge|桥梁|Bridge","c12m4_barn|火车站|Train Station","c12m5_cornfield|农舍|Farmhouse"},
            new[]{"c13m2_southpinestream|南松溪|South Pine Stream","c13m3_memorialbridge|纪念桥|Memorial Bridge","c13m4_cutthroatcreek|割喉溪|Cut-throat Creek"},
            new[]{"c14m2_lighthouse|灯塔|Lighthouse"}
        };
        static string Fingerprint(string id,string source)=>
            "map-"+Hash(Encoding.UTF8.GetBytes(id+"\n"+source));
        internal static bool IsKey(string key)=>key!=null&&Regex.IsMatch(key,@"\Amap-[A-F0-9]{64}\z");
        static string LooseStamp(string file)
        {
            try
            {
                if(!File.Exists(file))return null;
                var stamp=Stamp(file);
                using(var r=new BinaryReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)))
                    if(r.BaseStream.Length<1036||r.ReadUInt32()!=0x50534256)return null;
                return stamp==Stamp(file)?stamp:null;
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is InvalidDataException||
                e is ArgumentException||e is InvalidOperationException||e is System.Security.SecurityException){return null;}
        }
        // Look up labels for files found on disk. The table never creates an
        // entry by itself, and unknown files in any search path remain visible.
        static Dictionary<string,Tuple<CampaignStart,int>> IndexChapters()
        {
            var result=new Dictionary<string,Tuple<CampaignStart,int>>(Library.Ignore);
            foreach(var first in CampaignStart.All)
            {
                result.Add(first.Folder+"/"+first.Map,Tuple.Create(first,0));
                var other=Chapters[first.Id-1];
                for(int i=0;i<other.Length;i++)
                    result.Add(first.Folder+"/"+other[i].Split('|')[0],Tuple.Create(first,i+1));
            }
            return result;
        }
        static readonly Dictionary<string,Tuple<CampaignStart,int>> OfficialNames=IndexChapters();
        static readonly HashSet<string> Auxiliary=new HashSet<string>(new[]{
            "c5m1_waterfront_sndscape","credits","curling_stadium","tutorial_standards","tutorial_standards_vs"
        },Library.Ignore);
        int order;
        internal static bool ReadOfficial(ScanResult scan,string folder,string file,string id)
        {
            if(folder=="left4dead2"&&Auxiliary.Contains(id))return true;
            if(!OfficialNames.TryGetValue(folder+"/"+id,out var row))return false;
            string stamp=LooseStamp(file);
            if(stamp==null)return true;
            var first=row.Item1;
            int i=row.Item2;
            var names=first.Title.Split(new[]{" · "},StringSplitOptions.None);
            string group="C"+first.Id.ToString(CultureInfo.InvariantCulture);
            var parts=i==0?null:Chapters[first.Id-1][i-1].Split('|');
            scan.OfficialMaps.Add(new LaunchMap{Id=id,Source=Origin.Official,Group=group,Campaign=names[0],
                Name=i==0?names[1]:parts[Ui.English?2:1],Aliases=group+" "+(i==0?"":string.Join(" ",parts)),
                order=first.Id*100+i,Number=(i+1).ToString("00",CultureInfo.InvariantCulture),
                Key=Fingerprint(id,folder+"/"+stamp)});
            return true;
        }
        static string Package(Entry item)
        {
            var parts=item.CampaignSet?.Files??new[]{item};
            if(parts.Any(p=>p.Enabled!=true||p.Status=="索引待核对"||p.PackInfo==null||p.Stamp=="")||
                item.CampaignSet?.Incomplete==true)return null;
            return string.Join("\n",parts.OrderBy(p=>p.AddonKey,Library.Ignore).Select(p=>
                p.AddonKey+"|"+p.Stamp+string.Concat(p.PackInfo.VolumeStamps.OrderBy(v=>v.Key,Library.Ignore)
                    .Select(v=>"|"+Path.GetFileName(v.Key)+"|"+v.Value))));
        }
        internal static LaunchMap[] Build(ScanResult scan,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var list=scan.OfficialMaps.OrderBy(m=>m.order).ToList();
            var names=new HashSet<string>(list.Select(m=>m.Id),Library.Ignore);
            var ambiguous=new HashSet<string>(Library.Ignore);
            var numbering=new Dictionary<string,int>(Library.Ignore);
            foreach(var e in scan.Items.Where(x=>x.Map && x.ChaptersShown.Length!=0)
                .OrderBy(x=>x.Part).ThenBy(x=>x.AddonKey,Library.Ignore))
            {
                token.ThrowIfCancellationRequested();
                bool loose=e.AddonKey=="";
                string source;
                if(loose)
                {
                    var stamp=LooseStamp(e.Path);
                    if(stamp==null)continue;
                    source=e.Path.Substring(scan.Root.Length)+"|"+stamp;
                }
                else source=Package(e);
                var origin=e.AddonKey.StartsWith("workshop/",StringComparison.OrdinalIgnoreCase)?Origin.Workshop:Origin.Local;
                string group=loose?e.Path:(e.CampaignSet?.Main??e).AddonKey;
                string title=e.CampaignSet?.Name??e.DisplayName;
                string problem=source!=null?"":e.Enabled==false?Ui.T("地图已停用"):e.Status=="索引待核对"?Ui.T("索引待核对"):
                    !e.Enabled.HasValue?Ui.T("请在游戏的附加内容里确认启用后再打开选图。"):Ui.T("请补齐并启用战役分包。");
                foreach(var chapter in e.ChaptersShown)
                {
                    if(e.Enabled!=false&&!names.Add(chapter.Id))ambiguous.Add(chapter.Id);
                    int n;
                    numbering.TryGetValue(group,out n);
                    numbering[group]=++n;
                    list.Add(new LaunchMap{Id=chapter.Id,Owner=e,Source=origin,Group=group,
                        Campaign=title,Name=chapter.Label==""?chapter.Id:chapter.Label,Aliases=e.Title+" "+e.DisplayName+" "+e.WorkshopId+" "+e.Original,
                        Number=n.ToString("00",CultureInfo.InvariantCulture),Problem=problem,Key=source==null?null:Fingerprint(chapter.Id,source)});
                }
            }
            // Source resolves by name alone. Never promise one copy when another
            // enabled package could service exactly the same map command.
            foreach(var map in list.Where(m=>ambiguous.Contains(m.Id)&&m.Available))
            {
                map.Problem=Ui.T("存在同名地图，请先停用多余的版本。");
                map.Key=null;
            }
            return list.OrderBy(m=>m.Source)
                .ThenBy(m=>m.Source==Origin.Official?"":m.Campaign,Library.Ignore).ToArray();
        }

        // Rebuild just the map index under the launch guard. No plugin import,
        // user profiles, external libraries or arbitrary command text are read.
        internal static LaunchMap[] Discover(string root,CancellationToken token,Notebook labels=null)
        {
            Dir(root);Dir(Path.Combine(root,"left4dead2"));
            using(var scan=new ScanResult{Root=root})
            {
                Addons.Scan(scan,_=>{},token,true);
                CampaignSet.Index(scan,token);
                ContentActions.Annotate(scan);
                if(labels!=null)foreach(var entry in scan.Items.Where(e=>e.Map))labels.ApplyLabel(entry);
                return Build(scan,token);
            }
        }
        internal static LaunchMap Resolve(string root,string key)
        {
            Assert(IsKey(key),Ui.T("启动参数不正确。"));
            var match=Discover(root,CancellationToken.None).SingleOrDefault(m=>m.Key==key&&m.Available);
            Assert(match!=null,Ui.T("地图已变更、停用或存在同名冲突。请重新扫描并选图。"));
            return match;
        }
        internal string Command
        {
            get
            {
                var text=Desktop.MapCommand(Id);
                Assert(text!=null&&Available,Ui.T("启动参数不正确。"));
                return text;
            }
        }
        internal static string SteamUrl(LaunchMap map,bool waitForWorkshop=true)
        {
            if(map==null)return "steam://rungameid/550";
            string wait=waitForWorkshop||map.Source==Origin.Workshop?" +wait 9000":"";
            return "steam://run/550//"+Uri.EscapeDataString("+sv_lan 1"+wait+" +"+map.Command)+"/";
        }
    }
}
