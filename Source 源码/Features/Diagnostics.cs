using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed class Asset
    {
        internal string Path;
        internal uint Crc;
        internal long Length;
        public string Caption => Path+"    ·    "+DeskIndex.Size(Length);
    }
    internal sealed class AssetIndex
    {
        readonly ScanResult scan;
        public readonly List<Asset> Items=new List<Asset>();
        internal bool Truncated;
        internal AssetIndex(ScanResult s){scan=s;}
        public void Add(string key,uint crc,long size)
        {
            if(scan.Indexed>=350000 || scan.IndexedChars+key.Length>20000000 || key.Length>1024 ||
                string.IsNullOrWhiteSpace(key) || key.Any(c=>char.IsControl(c) || c>='\u202a' && c<='\u202e' || c>='\u2066' && c<='\u2069'))
            { Truncated=true; scan.PartialIndex=true; return; }
            Items.Add(new Asset { Path=key, Crc=crc, Length=size });
            scan.Indexed++;scan.IndexedChars+=key.Length;
        }
    }
    internal sealed class Finding
    {
        public string Title {get;set;}
        public string Group {get;set;}
        public int Level {get;set;}
        public string Body {get;set;}
        public string Suggest {get;set;}
        public string SourcePath {get;set;}="";
        public Entry Subject, Other;
        public string Badge => Level==2?Ui.T("需核对"):Level==1?Ui.T("建议检查"):Ui.T("参考");
        public string Subtitle => Group+"   ·   "+Badge;
        public override string ToString()=>Title;
    }
    internal static class Diagnostics
    {
        sealed class Pair
        {
            internal Entry A,B;
            internal int Different, Equal;
            internal string Example;
            internal readonly List<string> Samples=new List<string>();
        }
        sealed class Owner
        {
            internal Entry Entry;
            internal Asset Asset;
            internal Owner Next;
            internal int Count;
        }
        static readonly HashSet<string> Ignored=new HashSet<string>(new[]{"addoninfo.txt","addonimage.jpg","addonimage.png","readme.txt","readme.md","license","license.txt","thumbs.db","desktop.ini"},Library.Ignore);
        static IEnumerable<Pair> Compare(ScanResult scan,CancellationToken token,HashSet<Entry> incoming=null)
        {
            var seen=new Dictionary<string,Owner>(Library.Ignore);
            var pairs=new Dictionary<Tuple<Entry,Entry>,Pair>();
            int checkedEntries=0;
            foreach(var e in scan.Items.Where(x=>x.Assets!=null))
            {
                var unique=new HashSet<string>(Library.Ignore);
                if(incoming==null)e.AssetSearch=string.Join("\n",e.Assets.Items.Select(a=>a.Path));
                foreach(var a in e.Assets.Items)
                {
                    if((checkedEntries++ & 255)==0)token.ThrowIfCancellationRequested();
                    if(Ignored.Contains(a.Path) || !unique.Add(a.Path))continue;
                    Owner head;
                    seen.TryGetValue(a.Path,out head);
                    if(head!=null && head.Count>=16){ scan.PartialIndex=true; continue; }
                    // For an import preview, existing enabled content precedes all incoming items.
                    for(var old=incoming==null || incoming.Contains(e)?head:null;old!=null;old=old.Next)
                    {
                        var id=Tuple.Create(old.Entry,e);
                        Pair pair;
                        if(!pairs.TryGetValue(id,out pair))
                        {
                            if(pairs.Count>=1500){scan.PartialIndex=true;break;}
                            pair=pairs[id]=new Pair {A=id.Item1,B=id.Item2};
                        }
                        bool diff=a.Crc!=old.Asset.Crc || a.Length!=old.Asset.Length;
                        if(diff){pair.Different++;if(pair.Example==null)pair.Example=a.Path;}else pair.Equal++;
                        if(pair.Samples.Count<40)pair.Samples.Add((diff?Ui.T("不同    "):Ui.T("相符    "))+a.Path);
                    }
                    seen[a.Path]=new Owner {Entry=e,Asset=a,Next=head,Count=(head==null?0:head.Count)+1};
                }
            }
            return pairs.Values;
        }
        static void CheckCampaignImport(ScanResult installed,ScanResult additions,ChangePlan plan,CancellationToken token)
        {
            // Index assigns groups, part numbers and UI labels. Project only the metadata
            // so cancelling preview cannot change the live scan or its permissions.
            var combined=new ScanResult();
            foreach(var item in additions.Items.Concat(installed.Items.Where(x=>x.PackInfo!=null)))
            {
                token.ThrowIfCancellationRequested();
                combined.Items.Add(new Entry{PackInfo=item.PackInfo,Map=item.Map,Enabled=item.Enabled,
                    AddonKey=item.AddonKey,Title=item.Title,Status=item.Status});
            }
            CampaignSet.Index(combined,token);
            foreach(var set in combined.Items.Take(additions.Items.Count).Select(x=>x.CampaignSet)
                .Where(x=>x!=null&&x.NeedsAttention).Distinct())
            {
                plan.Notes.Insert(0,set.Name+Ui.T(" · 配套文件待核对")+"\n"+set.Summary+"\n"+
                    Ui.T("请补齐分包。在「地图战役」中核对每个文件，确认后一起启用。"));
            }
        }
        internal static void WarnAboutImport(ScanResult installed,ScanResult additions,ChangePlan plan,CancellationToken token)
        {
            CheckCampaignImport(installed,additions,plan,token);
            var incoming=new HashSet<Entry>(additions.Items);
            additions.Items.InsertRange(0,installed.Items.Where(x=>x.Enabled==true && x.Assets!=null));
            var changes=Compare(additions,token,incoming).Where(x=>x.Different>0).OrderByDescending(x=>x.Different).ToList();
            if(changes.Count>0)
            {
                string list=string.Join("\n",changes.Take(10).Select(x=>"• "+x.A.DisplayName+"  /  "+x.B.DisplayName+
                    "    "+x.Different+Ui.T(" 处\n    ")+x.Example));
                plan.Notes.Insert(0,Ui.T("导入并启用后，有 ")+changes.Count+Ui.T(" 对内容可能互相覆盖。资源路径相同，但大小或目录 CRC 不同。\n")+
                    list+(changes.Count>10?Ui.T("\n仅列出前 10 对。"):"")+Ui.T("\n如有疑问，请先取消并核对来源。"));
            }
            if(installed.PartialIndex || additions.PartialIndex)plan.Note(Ui.T("本次只能检查部分资源路径，无法排除其他重叠。"));
        }
        static void Conflicts(ScanResult scan,CancellationToken token)
        {
            foreach(var x in Compare(scan,token))
            {
                bool active=x.A.Enabled==true && x.B.Enabled==true, diff=x.Different>0;
                if(diff){x.A.Overlaps++; x.B.Overlaps++;}
                string status=active?Ui.T("清单中两项都已启用。"):Ui.T("清单中至少一项已停用或状态未知。");
                scan.Findings.Add(new Finding {
                    Group=diff?Ui.T("资源重叠"):Ui.T("重复资源"), Level=active && diff?1:0,Subject=x.A,Other=x.B,
                    Title=x.A.Title+"  /  "+x.B.Title,
                    Body=status+Ui.T("\n相同路径 ")+(x.Different+x.Equal)+Ui.T(" 处。其中 ")+x.Different+Ui.T(" 处大小或目录 CRC 不同。")+
                        "\n\n"+string.Join("\n",x.Samples)+(x.Different+x.Equal>40?Ui.T("\n仅列出前 40 条。"):""),
                    Suggest=x.A.ProtectTextures||x.B.ProtectTextures?
                        Ui.T("重叠可能来自战役配套资源。请核对作者给出的完整包清单，不要单独停用地图材质包。"):
                        diff?Ui.T("若游戏表现异常，可先停用其中一项再测试。资源路径重合不能单独证明发生了冲突。"):Ui.T("目录大小与 CRC 相同。共享资源可能是作者有意打包的，通常无需处理。")});
            }
            if(scan.PartialIndex)scan.Warnings.Add(Ui.T("部分资源路径超长或超出索引上限，重叠检查结果不完整。"));
        }
        static void KnownDependencies(ScanResult scan)
        {
            var baseMod=scan.Items.FirstOrDefault(x=>x.WorkshopId==BatchChanges.Support);
            var child=scan.Items.FirstOrDefault(x=>x.WorkshopId==BatchChanges.Skin);
            if(child!=null && child.Enabled==true && (baseMod==null || baseMod.Enabled!=true))
                scan.Findings.Add(new Finding {Group=Ui.T("依赖"),Level=2,Subject=child,Other=baseMod,Title=Ui.T("Bill 外观缺少已启用的共享资源"),
                    Body=Ui.T("已识别外观 ")+BatchChanges.Skin+Ui.T(" 依赖工坊项目 ")+BatchChanges.Support+Ui.T("。"),
                    Suggest=baseMod==null?Ui.T("先在 Steam 中核对共享资源的订阅和下载。"):Ui.T("请启用依赖项，或停用此外观。")});
            foreach(var e in scan.Items.Where(x=>x.PackInfo!=null))
            {
                var v=e.PackInfo;
                var set=e.CampaignSet;
                if(set!=null&&e==(set.Main??set.Files[0])&&set.NeedsAttention)
                    scan.Findings.Add(new Finding{Group=Ui.T("地图战役"),Level=1,Subject=e,Title=set.Name+Ui.T(" · 配套文件待核对"),
                        Body=set.Summary,Suggest=Ui.T("请补齐分包。在「地图战役」中核对每个文件，确认后一起启用。")});
                if(v.Missions>0 && v.Maps==0)
                    scan.Findings.Add(new Finding {Group=Ui.T("地图战役"),Level=1,Subject=e,Title=e.Title+Ui.T("  ·  仅检测到战役清单"),Body=Ui.T("此包包含战役说明，但未发现 BSP 地图文件。"),
                        Suggest=Ui.T("请核对作者的分卷说明。分卷地图可能把清单和地图放在不同的 VPK 中。")});
                if(v.UntrustedEntry)
                    scan.Findings.Add(new Finding {Group=Ui.T("文件检查"),Level=1,Subject=e,Title=e.Title+Ui.T("  ·  特殊文件条目"),Body=Ui.T("包内目录含脚本程序、二进制文件或异常路径。管理器没有提取或运行它们。"),
                        Suggest=Ui.T("请在包内资源中核对路径和来源，仅保留可信的内容。")});
            }
            if(scan.Setup!=null)
                foreach(var item in scan.Setup.Items.Where(n=>n.Active && n.Needs.Any(e=>!e.Optional && !e.Item.Active)))
                {
                    var missing=item.Needs.Where(e=>!e.Optional && !e.Item.Active).Select(e=>e.Item.Title+Ui.T("（")+e.Item.Status+Ui.T("）"));
                    scan.Findings.Add(new Finding{Group=Ui.T("依赖"),Level=2,Subject=item.Owner,Title=item.Title+Ui.T("  ·  插件前置未就绪"),
                        Body=string.Join(Ui.T("、"),missing),Suggest=item.CanInstall?Ui.T("在插件安装中选择这个插件，预览补齐前置。"):item.Block});
                }
            foreach(var group in scan.PluginFiles.GroupBy(x=>x.PathName,Library.Ignore).Where(g=>g.Count()>1))
                scan.Findings.Add(new Finding{Group="SourceMod",Level=1,Subject=group.First(),Other=group.Skip(1).First(),
                    Title=group.Key+Ui.T("  ·  存在同名插件"),Body=string.Join("\n",group.Select(e=>e.Id)),
                    Suggest=Ui.T("核对这些文件的版本与用途，避免同名插件切换时互相覆盖。")});
        }

        // Derive plugin references only. No raw error text, chat, connection information or player identifiers are retained.
        static void Errors(ScanResult scan,CancellationToken token)
        {
            string logs=Path.Combine(scan.Root,@"left4dead2\addons\sourcemod\logs");
            if(!Directory.Exists(logs))return;
            try
            {
                Dir(logs);
                var active=new Dictionary<string,List<string>>(Library.Ignore);
                var pathByName=new Dictionary<string,string>(Library.Ignore);
                foreach(string path in Directory.EnumerateFiles(logs,"errors_*.log").Where(x=>Regex.IsMatch(Path.GetFileName(x),@"^errors_[0-9]{8}\.log$",RegexOptions.IgnoreCase)).OrderByDescending(x=>x).Take(12))
                {
                    token.ThrowIfCancellationRequested();
                    if(!Library.Plain(path) || new FileInfo(path).Length>2097152){ scan.Warnings.Add(Ui.T("已略过链接或较大的历史错误日志 ")+Path.GetFileName(path));continue; }
                    string log=Library.Decode(Read(path,2097152));
                    foreach(var m in Regex.Matches(log,@"(?i)(?<![a-z0-9_.-])([a-z0-9_.-]{1,120}\.smx)\b").Cast<Match>().GroupBy(v=>v.Groups[1].Value,Library.Ignore).Take(250))
                    {
                        List<string> references;
                        if(!active.TryGetValue(m.Key,out references))
                        {
                            active[m.Key]=references=new List<string>();
                            pathByName[m.Key]=path;
                        }
                        references.Add(Path.GetFileName(path)+Ui.T("    ·    出现 ")+m.Count()+Ui.T(" 次"));
                    }
                }
                foreach(var pair in active)
                {
                    var e=scan.PluginFiles.FirstOrDefault(x=>Library.Ignore.Equals(x.PathName,pair.Key));
                    scan.Findings.Add(new Finding {Group=Ui.T("历史日志"),Level=0,Title=pair.Key,Subject=e,SourcePath=pathByName[pair.Key],
                        Body=Ui.T("SourceMod 错误日志中提及这个文件名。出现次数包含调用栈中的重复引用。\n\n")+string.Join("\n",pair.Value),
                        Suggest=Ui.T("历史引用不代表当前故障。若仍有异常，可定位最新的相关日志并核对日期、插件版本与依赖。")});
                }
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {scan.Warnings.Add(Ui.T("部分 SourceMod 历史错误日志无法读取。"));}
        }
        internal static void Build(ScanResult scan, CancellationToken token)
        {
            Conflicts(scan,token);
            KnownDependencies(scan);
            Errors(scan,token);
            if(scan.LockReason!="")scan.Findings.Add(new Finding {Group=Ui.T("备份"),Level=2,Title=Ui.T("有变更等待核对"),Body=scan.LockReason,Suggest=Ui.T("请打开备份与撤销，核对最近的操作。")});
            foreach(string key in scan.Missing)
                scan.Findings.Add(new Finding{Group=Ui.T("清单缺失"),Level=1,Title=Library.Clean(key,250),Body=Ui.T("addonlist.txt 中登记的文件未在常规位置找到。"),
                    Suggest=scan.Remnants.Any(x=>Library.Ignore.Equals(x.Key,key))?
                        Ui.T("请先排除 Steam 尚未完成的下载。如果已卸载，可点本页的「清理残留」核对清单和配图。"):
                        Ui.T("先确认 Steam 已下载完成。暂时无法核对这条记录的归属，建议检查原始安装来源。")});
            foreach(var row in scan.Remnants.Where(x=>!x.Listed && x.HasImage))
                scan.Findings.Add(new Finding{Group=Ui.T("预览图残留"),Level=1,Title=Path.ChangeExtension(row.Key,".jpg"),
                    Body=Ui.T("在工坊目录找到了数字 ID 的预览图，没有找到对应的 VPK。"),
                    Suggest=Ui.T("确认下载已经完成后，可点「清理残留」核对并清理。")});
            foreach(string w in scan.Warnings.Distinct().Where(x=>!x.StartsWith(Ui.T("清单内有记录，未在常规位置找到"))))
                scan.Findings.Add(new Finding{Group=Ui.T("扫描提示"),Level=1,Title=Library.Clean(w,80),Body=w,Suggest=Ui.T("请检查相关文件与权限。解决后重新扫描。")});
            scan.Findings.Sort((a,b)=>a.Level==b.Level?string.Compare(a.Group,b.Group,StringComparison.CurrentCulture):b.Level.CompareTo(a.Level));
        }
    }
}
