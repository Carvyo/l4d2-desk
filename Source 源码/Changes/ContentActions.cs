using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static class ContentActions
    {
        static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
        static readonly Dictionary<string,string[]> Hints = Load();
        static Dictionary<string,string[]> Load()
        {
            var rows = new Dictionary<string,string[]>();
            using (var rd = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("WorkshopCatalog.tsv"), Encoding.UTF8))
            {
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    var fields = line.Split('\t');
                    if(fields.Length == 4) rows.Add(fields[0],fields);
                }
            }
            return rows;
        }
        public static void Annotate(ScanResult r)
        {
            foreach(var e in r.Items.Where(x=>x.AddonKey.Length!=0))
            {
                string[] v;
                if (Hints.TryGetValue(e.WorkshopId,out v))
                {
                    e.Original = e.Title;
                    e.Title = Ui.T(v[1]); e.Tags += " " + v[3] + " " + v[1];
                    if(e.Origin.Contains(Ui.T("作者自述")))e.Evidence += Ui.T("\n包内原说明：") + e.Description;
                    e.Description = Ui.T(v[2]);
                    e.Origin = Ui.T("按工坊 ID 匹配的中文参考说明，未验证线上版本。");
                }
                e.ActionName = ""; e.BlockReason = ""; e.DependencyBlocked = false;
                if(r.ChecklistError.Length>0) e.BlockReason=r.ChecklistError;
                else if(e.Status=="索引待核对" || e.Stamp=="") e.BlockReason=Ui.T("包索引异常，无法安全切换。");
                else if(!e.Enabled.HasValue) e.BlockReason=Ui.T("清单未登记此文件。请在游戏附加内容中确认后再扫描。");
                else if(e.AddonKey.Contains("/") && e.WorkshopId=="") e.BlockReason=Ui.T("工坊文件缺少有效的数字 ID。");
                else if(e.Source=="本地" && e.ImportId=="")e.BlockReason=Ui.T("下载来源不明，保留只读。");
                else if(e.Source=="JSGME" && !e.Deployed) e.BlockReason=Ui.T("旧包仅部分匹配，请先核对。");
                else if(e.WorkshopId=="3638290061" && e.Enabled.Value && r.Items.Any(x=>x.WorkshopId=="3638345557" && x.Enabled!=false)) { e.DependencyBlocked = true; e.BlockReason=Ui.T("请先停用依赖此共享资源的 Bill 外观。"); }
                else if(e.WorkshopId=="3638345557" && !e.Enabled.Value && !r.Items.Any(x=>x.WorkshopId=="3638290061" && x.Enabled==true)){ e.DependencyBlocked = true; e.BlockReason=Ui.T("请先启用对应的共享资源包。"); }
                else e.ActionName=e.Enabled.Value?"停用模组":"启用模组";
            }
        }
        internal static byte[] ChecklistBytes(ScanResult r)
        {
            Assert(r.ChecklistError=="" && r.ChecklistHash.Length==64, r.ChecklistError==""?Ui.T("请先在游戏中生成有效的附加内容清单。"):r.ChecklistError);
            var before=Read(Target(r.Root,Checklist));
            Assert(Hash(before)==r.ChecklistHash,Ui.T("附加内容清单在扫描后发生变化，请重新扫描。"));
            return before;
        }
        internal static ChangePlan Toggle(ScanResult r,Entry entry,bool group=false)
        {
            Assert(entry!=null && (r.Items.Contains(entry)||r.PluginFiles.Contains(entry)),Ui.T("该条目不属于当前扫描结果。"));
            Assert(entry.ActionName!="",entry.BlockReason.Length>0?entry.BlockReason:Ui.T("此内容仅供查看。"));
            if(entry.Module && entry.ImportId!="")
            {
                var related=group?r.Items.Where(x=>x.ImportId==entry.ImportId).ToArray():new[]{entry};
                var receipt=Journal.History(r.Root).Single(x=>x.Id==entry.ImportId && !x.Pending);
                if(group)Assert(related.Length==receipt.Steps.Count(c=>c.Import),Ui.T("同一批的插件有文件缺失或变化。"));
                Assert(related.All(e=>e.Module && e.Switchable),Ui.T("请重新扫描插件状态。"));
                return BatchChanges.Build(r,related.ToDictionary(x=>x.SwitchKey,x=>!entry.SwitchState.Value,CI),Ui.T(entry.ActionName)+"   /   "+entry.Title,CancellationToken.None);
            }
            var p=new ChangePlan(r.Root,Ui.T(entry.ActionName)+(group?Ui.T(" · 整批"):"")+"  /  "+entry.Title);
            if(entry.AddonKey.Length==0)
            {
                p.Bind(r);
                if(r.Setup!=null && r.Setup.Toggle(entry,p,CancellationToken.None))return p;
                PluginRules.Plan(r,entry,p);
                Assert(p.Changes.Count>0,Ui.T("没有需要变更的插件文件。"));
                p.Note(Ui.T("只处理列出的文件。旧管理器索引不随之更新，切勿交替使用；换回 JSGME 前请按顺序撤销。插件含可执行逻辑，请仅使用可信来源。依赖与实际加载仍需进游戏确认。"));
                return p;
            }
            var toSet=new List<Entry> {entry};
            if(group)
            {
                Assert(entry.ImportId!="",Ui.T("只有由本程序同批导入的文件才可打包切换。"));
                var receipt=Journal.History(r.Root).Single(x=>x.Id==entry.ImportId && !x.Pending);
                toSet=r.Items.Where(x=>x.ImportId==entry.ImportId).ToList();
                Assert(toSet.Count==receipt.Steps.Count(c=>c.Kind=="add"),Ui.T("本批有文件丢失或内容已变化，请先核对。"));
            }
            Assert(entry.Enabled.HasValue && toSet.All(x=>x.Switchable && x.Enabled.HasValue && x.AddonKey!="" &&
                r.Switches.ContainsKey(x.SwitchKey) && r.Switches[x.SwitchKey]==x),Ui.T("开关状态或文件无法核对，请重新扫描。"));
            return BatchChanges.Build(r,toSet.ToDictionary(x=>x.SwitchKey,x=>!entry.Enabled.Value,CI),p.Title,CancellationToken.None);
        }
        static bool Independent(string file) => !Regex.IsMatch(file,@"_(dir|[0-9]{3})\.vpk$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static ChangePlan Import(ScanResult r, string[] sources, CancellationToken token)
        {
            if(sources!=null && sources.Length>0 && sources.Any(x=>x!=null && x.EndsWith(".smx",StringComparison.OrdinalIgnoreCase)))
            {
                Assert(sources.All(x=>x!=null && x.EndsWith(".smx",StringComparison.OrdinalIgnoreCase)),Ui.T("请将 SMX 和 VPK 分成两批导入。"));
                return SmxImports.Import(r,sources,token);
            }
            Assert(sources!=null && sources.Length>0 && sources.Length<=24,Ui.T("请选择 1 到 24 个独立 VPK 文件。单次选择按一个批次记录。"));
            var p=new ChangePlan(r.Root,Ui.T("手动导入 ")+sources.Length+Ui.T(" 个 VPK  /  ")+Path.GetFileName(sources[0]));
            p.Bind(r);
            var original=ChecklistBytes(r);var states=AddonListEditor.Read(original);
            var changes=new Dictionary<string,bool>(CI);var hashes=new HashSet<string>(CI);
            var mapNames=new HashSet<string>(r.Items.SelectMany(x=>x.MapNames),CI);
            var additions=new ScanResult();
            foreach(string src in sources)
            {
                token.ThrowIfCancellationRequested();
                Regular(src); string name=Path.GetFileName(src);
                Assert(!src.StartsWith(r.Root+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("请选择游戏目录以外的原始下载文件，不能从旧库或工坊目录重复导入。"));
                Assert(name.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase) && Independent(name),Ui.T("支持独立 VPK、SMX 和普通 ZIP。散装地图及 _dir / _000 外部分卷暂不支持。"));
                Assert(!states.ContainsKey(name)&&!changes.ContainsKey(name),Ui.T("清单中已有同名条目或选择了同名文件：")+name);
                using(var locked=File.OpenRead(src))
                {
                    var index=new AssetIndex(additions);
                    var v=Vpk.Read(src,token,index.Add);
                    additions.Items.Add(new Entry{Title=name,Enabled=true,Assets=index});
                    Assert(v.Assets>0 && v.ContentBytes>0 && !v.UntrustedEntry && !v.SeparateVolumes,Ui.T("包目录为空、有外部分卷、异常路径或不支持的程序文件：")+name);
                    Assert(v.Maps<=64,Ui.T("地图数量超出可核对范围，已停止导入。"));
                    foreach(string chapter in v.Chapters)
                    {
                        Leaf(chapter);
                        Assert(mapNames.Add(chapter) && !File.Exists(Path.Combine(r.Root,@"left4dead2\maps",chapter+".bsp")),Ui.T("发现同名地图关卡，已阻止重复导入：")+chapter);
                    }
                    p.Add(src,AddonsDir+name);
                    string hash=p.Guards[src];
                    Assert(hashes.Add(hash),Ui.T("本批文件内容重复：")+name);
                    foreach(var found in r.Items.Where(x=>x.AddonKey!=""))
                    {
                        token.ThrowIfCancellationRequested();
                        if(new FileInfo(found.Path).Length==locked.Length && Hash(found.Path)==hash)
                            throw new InvalidDataException(Ui.T("与现有包内容相同：")+found.Title+Ui.T("。已跳过整批导入。"));
                    }
                    p.Note(Ui.T("来源   ")+src+"\n"+(v.Title.Length==0?name:v.Title)+"  ·  "+v.Hint+"\nSHA-256   "+hash);
                }
                changes.Add(name,true);
            }
            Diagnostics.WarnAboutImport(r,additions,p,token);
            p.List(original,AddonListEditor.Set(original,changes,true));
            p.Note(Ui.T("复制到本地 addons 并在清单中开启。原下载文件保留。多包按同一次选择归组，不保证战役分卷齐全。VPK 可能含游戏脚本，仅导入你信任的文件。"));
            return p;
        }
    }
}
