using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Only a scan-owned group can propose an uninstall. A display string, a VPK's internal
    // resource paths, a link, or the contents of a Steam/JSGME manifest cannot supply a path.
    internal static class Uninstall
    {
        const string Sm=AddonsDir+@"sourcemod\", Cfg=@"left4dead2\cfg\sourcemod\", Workshop=AddonsDir+@"workshop\";
        const StringComparison CI=StringComparison.OrdinalIgnoreCase;
        static readonly StringComparer Eq=Library.Ignore;
        static readonly Regex Id=new Regex(@"\A[1-9][0-9]{0,19}\z",RegexOptions.CultureInvariant);
        static readonly Regex PartName=new Regex(@"_(?:dir|[0-9]{3,5})\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Language=new Regex(@"\A[a-z]{2,5}\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly HashSet<string> Keep=new HashSet<string>(
            ("admins admins_simple admin_groups admin_overrides admin_levels adminmenu_cfgs adminmenu_custom adminmenu_sorting "+
             "sourcemod sourcemod_mm server listenserver autoexec config core all maplists admin adminmenu settings "+
             "gameinfo game steam steam_api databases passwords passwords_admin translation common plugin game.left4dead2 "+
             "core.phrases common.phrases sourcemod-common plugin_settings metamod clientprefs sdkhooks sdktools "+
             "sm_warmode_on sm_warmode_off sourcemod.official sourcemod.games").Split(' '),Eq);

        // Stricter than the import whitelist. No binaries other than an individual .smx or .vpk.
        internal static bool Allowed(string key)
        {
            if(string.IsNullOrEmpty(key) || key.Contains("/") || key.Length>=255)return false;
            string file=Path.GetFileName(key),folder=key.Substring(0,key.Length-file.Length);
            string name=Path.GetFileNameWithoutExtension(file),ext=Path.GetExtension(file).ToLowerInvariant();
            if(string.IsNullOrWhiteSpace(name) || name!=name.Trim(' ','.') || name.Contains("~") && Regex.IsMatch(name,@"~[0-9]+\z"))return false;
            if(Eq.Equals(folder,Workshop))return Id.IsMatch(name) && (ext==".vpk" || ext==".jpg");
            if(Eq.Equals(folder,AddonsDir))return (ext==".vpk" || ext==".jpg") && !name.StartsWith("pak01",CI);
            if(name.EndsWith(".phrases",CI) && ext==".txt")name=Path.GetFileNameWithoutExtension(name);
            if(Keep.Contains(name) || !SmxImports.PathAllowed(PluginDir+name+".smx") ||
                Regex.IsMatch(name,@"password|secret|credential|apikey|access_token",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return false;
            if(ext==".smx")return SmxImports.PathAllowed(key);
            if(ext==".cfg")return Eq.Equals(folder,Cfg) || Eq.Equals(key,Sm+@"data\map_changer.cfg");
            if(ext==".sp")return Eq.Equals(folder,Sm+@"scripting\");
            if(ext==".inc")return Eq.Equals(folder,Sm+@"scripting\include\");
            if(ext!=".txt")return false;
            if(Eq.Equals(folder,Sm+@"gamedata\") || Eq.Equals(folder,Sm+@"translations\"))return true;
            string translations=Sm+@"translations\";
            return folder.StartsWith(translations,CI) && folder.EndsWith("\\") &&
                Language.IsMatch(folder.Substring(translations.Length).TrimEnd('\\')) &&
                folder.Substring(translations.Length).Count(c=>c=='\\')==1;
        }

        internal sealed class Remnant
        {
            internal string Key;
            internal bool Listed,HasImage;
            internal string ImageStamp;
            public string Label=>Key;
            public string Description=>(Listed?Ui.T("缺失文件的清单记录"):"")+(Listed && HasImage?"   +   ":"")+(HasImage?Ui.T("同名预览图"):"");
            public bool Selected { get; set; }
        }
        sealed class Unit
        {
            internal Entry Main;
            internal string Kind,Identity,Receipt,Key,WorkshopId,Owner,Folder,Switch;
            internal readonly Dictionary<string,string> Files=new Dictionary<string,string>(Eq);
            internal readonly Dictionary<string,string> Extras=new Dictionary<string,string>(Eq);
            internal readonly List<string> Retained=new List<string>();
        }
        static readonly ConditionalWeakTable<ScanResult,Dictionary<Entry,Unit>> Index=new ConditionalWeakTable<ScanResult,Dictionary<Entry,Unit>>();
        static string AddonPath(string key)=>AddonsDir+key.Replace('/','\\');
        static string FileStamp(string root,string rel)
        {
            string path=Path.Combine(root,rel);
            if(!Exists(path))return "-";
            Assert(Allowed(rel),Ui.T("文件不在卸载范围内。"));
            string canonical=Destination(root,rel,"erase");
            Regular(canonical);
            // Do not accept an 8.3 alias, a junction, or one of two case-sensitive twins.
            var matches=Directory.EnumerateFiles(Path.GetDirectoryName(canonical),Path.GetFileName(canonical))
                .Where(x=>Eq.Equals(Path.GetFileName(x),Path.GetFileName(canonical))).Take(2).Count();
            Assert(matches==1,Ui.T("无法确认文件的原始名称。"));
            return Stamp(canonical);
        }
        static void Include(ScanResult r,Unit u,string rel,bool required)
        {
            Assert(Allowed(rel),Ui.T("共享或受保护文件不会卸载。"));
            string stamp=FileStamp(r.Root,rel);
            Assert(!required || stamp!="-",Ui.T("关联文件缺失，请重新扫描。"));
            Assert(!u.Files.ContainsKey(rel),Ui.T("存在重复的部署文件。"));
            u.Files.Add(rel,stamp);
        }
        static void AddPackage(ScanResult r,Unit u,Dictionary<string,List<Entry>> owners)
        {
            Entry e=u.Main;
            string primary=AddonPath(e.AddonKey),stem=Path.GetFileNameWithoutExtension(primary);
            Assert(e.Status!="索引待核对" && e.PackInfo!=null && e.Stamp!="" && Eq.Equals(e.Path,Path.Combine(r.Root,primary)),Ui.T("包索引不完整，请先核对。"));
            Assert(e.Source!="JSGME" || (e.Deployed && e.Category=="本地模组" && e.LegacyPayload.Contains(primary,Eq) &&
                e.LegacyPayload.All(k=>Eq.Equals(k,primary) || (Eq.Equals(k,AddonsDir+Path.GetFileName(k)) && k.EndsWith(".jpg",CI) &&
                    !r.Items.Any(other=>other!=e && other.AddonKey!="" && Eq.Equals(Path.ChangeExtension(AddonPath(other.AddonKey),".jpg"),k))))),
                Ui.T("旧包包含其他内容或没有完整匹配。"));
            Assert(r.ChecklistHash!="" || !Exists(Path.Combine(r.Root,Checklist)),Ui.T("附加内容清单异常，暂不卸载。"));
            Assert((e.WorkshopId=="" && Eq.Equals(primary,AddonsDir+Path.GetFileName(primary))) ||
                (Id.IsMatch(e.WorkshopId) && Eq.Equals(primary,Workshop+e.WorkshopId+".vpk")),Ui.T("工坊文件名不是数字 ID。"));
            if(e.Source=="本地")
            {
                var latest=r.Activity.Where(t=>!t.Pending).SelectMany(t=>t.Steps)
                    .FirstOrDefault(c=>(c.Kind=="add" || c.Removing) && Eq.Equals(c.To,primary));
                Assert(latest==null || latest.Removing,Ui.T("文件与导入记录不一致，请先核对来源。"));
            }
            Include(r,u,primary,true);
            Assert(u.Files[primary]==e.Stamp,Ui.T("模组在扫描期间发生变化。"));
            Include(r,u,Path.ChangeExtension(primary,".jpg"),false);
            if(e.Source=="JSGME")
                foreach(string rel in e.LegacyPayload.Where(k=>!u.Files.ContainsKey(k)))Include(r,u,rel,true);
            if(e.PackInfo.SeparateVolumes)
            {
                Assert(stem.EndsWith("_dir",CI) && e.WorkshopId=="" && e.PackInfo.Volumes.Count<500,Ui.T("无法确认分卷归属。"));
                foreach(var part in e.PackInfo.Volumes)
                {
                    Assert(part.Key<=999,Ui.T("不支持此分卷编号。"));
                    string leaf=Vpk.VolumeLeaf(Path.GetFileName(primary),part.Key),rel=AddonsDir+leaf;
                    // A new directory index must never adopt another package's installed file.
                    Assert(!r.Missing.Contains(leaf,Eq)&&!r.Items.Any(x=>Eq.Equals(x.AddonKey,leaf)),
                        Ui.T("无法确认分卷归属。")+leaf);
                    if(e.ImportId=="")
                    {
                        var owner=r.Activity.Where(t=>!t.Pending).SelectMany(t=>t.Steps)
                            .FirstOrDefault(c=>(c.Kind=="add"||c.Removing)&&Eq.Equals(c.To,rel));
                        Assert(owner==null||owner.Removing,Ui.T("文件与导入记录不一致，请先核对来源。"));
                    }
                    Include(r,u,rel,true);
                    string path=Path.Combine(r.Root,rel);
                    Assert(e.PackInfo.VolumeStamps.TryGetValue(path,out string stamp)&&stamp==u.Files[rel],Ui.T("分卷已发生变化，请重新扫描。"));
                }
            }
            else Assert(!Regex.IsMatch(stem,@"_[0-9]{4,5}\z") || !Exists(Path.Combine(r.Root,AddonsDir+stem.Substring(0,stem.LastIndexOf('_'))+"_dir.vpk")),Ui.T("分卷请从目录包卸载。"));
            foreach(var file in u.Files.Keys)
                Assert(!owners.ContainsKey(file) || owners[file].All(x=>x==e),Ui.T("存在另一个旧包声明同一文件。"));
            if(e.Source=="JSGME" && e.Picture=="")
            {
                string picture=e.LegacyPayload.FirstOrDefault(k=>k.EndsWith(".jpg",CI));
                if(picture!=null)e.Picture=Path.Combine(r.Root,picture);
            }
        }
        static void AddCompanions(ScanResult r,Unit u,string module,Dictionary<string,List<Entry>> owners)
        {
            string stem=Path.GetFileNameWithoutExtension(module);
            var paths=new List<string> { Cfg+stem+".cfg", Sm+@"scripting\"+stem+".sp",
                Sm+@"gamedata\"+stem+".txt", Sm+@"translations\"+stem+".phrases.txt" };
            string translations=Path.Combine(r.Root,Sm+"translations");
            if(Directory.Exists(translations) && Library.Plain(translations))
            {
                foreach(var path in Directory.EnumerateDirectories(translations).Take(64))
                {
                    string lang=Path.GetFileName(path);
                    if(Language.IsMatch(lang) && Library.Plain(path))paths.Add(Sm+@"translations\"+lang+"\\"+stem+".phrases.txt");
                }
            }
            foreach(string key in paths)
            {
                if(u.Files.ContainsKey(key) || u.Extras.ContainsKey(key) || !Allowed(key))continue;
                string stamp=FileStamp(r.Root,key);
                if(stamp=="-") {u.Extras.Add(key,stamp);continue;}
                if(owners.ContainsKey(key) || new FileInfo(Path.Combine(r.Root,key)).Length>16777216)
                {
                    u.Retained.Add(key);continue;
                }
                // A name match alone does not prove ownership. Offer these files separately.
                u.Extras.Add(key,stamp);
            }
        }
        static void AddPlugin(ScanResult r,Unit u,string[] bundle,Dictionary<string,List<Entry>> owners)
        {
            if(bundle!=null)
            {
                foreach(string key in bundle)Include(r,u,key,true);
                foreach(string file in bundle.Where(k=>k.EndsWith(".smx",CI)))AddCompanions(r,u,file,owners);
                return;
            }
            Entry e=u.Main;
            Assert(e.Module && (e.Source=="手动导入" || e.Source=="本地") &&
                Eq.Equals(e.Path,Path.Combine(r.Root,e.Id)) && SmxImports.PathAllowed(e.Id) && Allowed(e.Id) &&
                r.PluginFiles.Count(x=>Eq.Equals(x.PathName,e.PathName))==1 &&
                !owners.ContainsKey(PluginDir+e.PathName) && !owners.ContainsKey(PluginDir+@"disabled\"+e.PathName),Ui.T("组件归属不唯一或属于基础平台。"));
            if(e.ImportId=="")
            {
                var latest=r.Activity.Where(t=>!t.Pending).SelectMany(t=>t.Steps)
                    .FirstOrDefault(c=>(c.Import || c.Removing) && Eq.Equals(Path.GetFileName(c.To),e.PathName));
                Assert(latest==null || latest.Removing,Ui.T("插件与历史导入记录不一致，请先核对。"));
                byte[] bytes=Read(e.Path,16777216);
                SmxImports.Inspect(bytes);
                u.Identity=Hash(bytes);
            }
            Include(r,u,e.Id,true);
            AddCompanions(r,u,e.Id,owners);
        }
        internal static void Scan(ScanResult r,CancellationToken token)
        {
            var index=new Dictionary<Entry,Unit>();
            Index.Add(r,index);
            foreach(var pair in r.Switches)r.Choices.Add(pair.Key,pair.Value);
            var owners=r.Items.Where(e=>e.Source=="JSGME").SelectMany(e=>e.LegacyPayload.Select(k=>new {k,e}))
                .GroupBy(x=>x.k,Eq).ToDictionary(g=>g.Key,g=>g.Select(v=>v.e).Distinct().ToList(),Eq);
            foreach(var e in r.Items)
            {
                token.ThrowIfCancellationRequested();
                bool recorded=r.Setup!=null && r.Setup.Owns(e);
                string[] bundle=recorded?new string[0]:PluginRules.InstalledFiles(r,e);
                if(e.AddonKey=="" && !e.Module && bundle==null)continue;
                try
                {
                    var unit=new Unit{Main=e,Kind=e.AddonKey!=""?"vpk":recorded?"recorded":bundle!=null?"bundle":"smx",Identity=e.Stamp,
                        Receipt=e.ImportId,Key=e.AddonKey,WorkshopId=e.WorkshopId,Owner=e.Source,Folder=e.Path,Switch=e.SwitchKey};
                    if(recorded)
                    {
                        foreach(string deployed in r.Setup.FilesToRemove(e,unit.Retained))
                            unit.Files.Add(deployed,Stamp(Destination(r.Root,deployed,"retire")));
                        foreach(string file in unit.Files.Keys.Where(PluginCatalog.IsModule))AddCompanions(r,unit,file,owners);
                    }
                    else if(unit.Kind=="vpk")AddPackage(r,unit,owners);else AddPlugin(r,unit,bundle,owners);
                    string key=e.Switchable?e.SwitchKey:"remove:"+e.ItemKey;
                    Assert(!r.Choices.ContainsKey(key) || r.Choices[key]==e,Ui.T("卸载分组存在同名内容。"));
                    r.Choices[key]=e;e.RemovalKey=key;
                    index[e]=unit;
                    if(bundle!=null)
                    {
                        foreach(var row in r.PluginFiles.Where(x=>x.SwitchKey==key))
                        {
                            row.RemovalKey=key;index[row]=unit;
                        }
                    }
                }
                catch(Exception ex) when(!(ex is OperationCanceledException))
                {
                    e.RemovalReason=Library.Clean(ex.Message,170);
                }
            }
            RecognizeRemoved(r);
            ScanRemnants(r,token);
        }

        // Retained legacy source folders are not residual installations. Require a receipt
        // from this game, the same JSGME index, and absence of every verified destination.
        static void RecognizeRemoved(ScanResult r)
        {
            if(!r.Activity.Any(t=>t.Steps.Any(c=>c.Erasing)))return;
            foreach(var e in r.Items.Where(x=>x.Source=="JSGME" && !x.Deployed && x.AddonKey=="" &&
                !x.Module && x.LegacyPayload.Length>0 && x.LegacyPayload.Length<=128))
            {
                string owner="JSGME/"+e.Id;
                var point=r.Activity.FirstOrDefault(t=>!t.Pending && t.Steps.Any(c=>c.Erasing && Eq.Equals(c.Source,owner)));
                if(point==null || point.LegacyHash!=r.LegacyStamp || !Eq.Equals(point.LegacyFolder,r.LegacyFolder))continue;
                var removed=new HashSet<string>(point.Steps.Where(c=>c.Erasing && Eq.Equals(c.Source,owner)).Select(c=>c.To),Eq);
                try
                {
                    if(!e.LegacyPayload.Where(k=>!PluginCatalog.Ignored(k)).All(k=>{
                        if((!Allowed(k) && !PluginSetup.MayRetire(k)) || Exists(Path.Combine(r.Root,k)))return false;
                        if(!k.EndsWith(".smx",CI))return removed.Contains(k);
                        var off=PluginDir+@"disabled\"+Path.GetFileName(k);
                        return (removed.Contains(k)||removed.Contains(off)) && !Exists(Path.Combine(r.Root,off));
                    }))continue;
                    e.RemovalRecord=point.Id;e.Attention=false;e.Status="已卸载";
                    e.Evidence=Ui.T("本管理器已卸载部署文件。旧包安装源仍保留，可从备份与撤销核对。\n")+e.Evidence;
                    e.BlockReason=Ui.T("当前仅保留旧包安装源。可从卸载记录查看恢复范围。");
                    e.Tags+=" 已卸载";
                }
                catch(Exception){/* An inaccessible path is never evidence of a completed uninstall. */}
            }
        }

        static void ScanRemnants(ScanResult r,CancellationToken token)
        {
            var installed=new HashSet<string>(r.Items.Where(x=>x.AddonKey!="").Select(x=>x.AddonKey),Eq);
            var missing=new HashSet<string>(r.Missing,Eq);
            var candidates=new HashSet<string>(missing,Eq);
            string folder=Path.Combine(r.Root,Workshop);
            try
            {
                if(r.ChecklistHash=="" && Exists(Path.Combine(r.Root,Checklist)))return;
                if(Directory.Exists(folder) && Library.Plain(folder))
                    foreach(string file in Directory.EnumerateFiles(folder,"*.jpg"))
                    {
                        token.ThrowIfCancellationRequested();
                        var stem=Path.GetFileNameWithoutExtension(file);
                        if(Id.IsMatch(stem) && Eq.Equals(Path.GetExtension(file),".jpg"))candidates.Add("workshop/"+stem+".vpk");
                    }
                foreach(string key in candidates.OrderBy(x=>x,Eq))
                {
                    token.ThrowIfCancellationRequested();
                    string main=AddonPath(key);
                    if(!Allowed(main) || PartName.IsMatch(Path.GetFileNameWithoutExtension(main)) ||
                        installed.Contains(key))continue;
                    try
                    {
                        if(Exists(Path.Combine(r.Root,main)))continue;
                        string image=Path.ChangeExtension(main,".jpg");
                        string stamp=FileStamp(r.Root,image);
                        if(!missing.Contains(key) && stamp=="-")continue;
                        r.Remnants.Add(new Remnant{Key=key,Listed=missing.Contains(key),HasImage=stamp!="-",ImageStamp=stamp});
                    }
                    catch(Exception ex) when(!(ex is OperationCanceledException)){/* Uncertain entries remain protected. */}
                }
            }
            catch(Exception ex) when(!(ex is OperationCanceledException)){r.Warnings.Add(Ui.T("残留检查未完成，已跳过无法确认的项目。"));}
        }
        static void RequireFile(ChangePlan p,string key,string stamp,CancellationToken token,bool extra=false)
        {
            token.ThrowIfCancellationRequested();
            Assert(Allowed(key),Ui.T("文件超出卸载范围。"));
            var path=Path.Combine(p.Root,key);
            Assert(FileStamp(p.Root,key)==stamp,Ui.T("文件已变化，请重新扫描：")+key);
            if(stamp!="-")
            {
                PluginRules.Single(path);
                Assert((File.GetAttributes(path)&(FileAttributes.ReadOnly|FileAttributes.System))==0,Ui.T("文件只读或属于系统，请先核对：")+key);
            }
            if(!p.Guards.ContainsKey(path))p.Require(path,token);
            if(stamp=="-"){Assert(p.Guards[path]=="-",Ui.T("发现新文件，请重新扫描。"));return;}
            Assert(p.Guards[path]!="-" && Stamp(path)==stamp,Ui.T("检查期间文件有变，请重新扫描。"));
            if(extra)p.Companions.Add(new Companion {Key=key,Hash=p.Guards[path],Bytes=new FileInfo(path).Length});
            else p.UninstallFile(key,p.Guards[path]);
        }
        internal sealed class Companion
        {
            internal string Key,Hash;
            internal long Bytes;
            internal bool Selected {get;set;}
        }
        internal static void IncludeChecked(ChangePlan p)
        {
            Assert(p.Uninstalling,Ui.T("请先预览卸载范围。"));
            foreach(var item in p.Companions.Where(f=>f.Selected))p.UninstallFile(item.Key,item.Hash);
            Assert(p.Changes.Count<=512,Ui.T("选择超过 512 项文件变更，请分批处理。"));
        }
        static void ChecklistChanges(ScanResult r,ChangePlan p,IEnumerable<string> keys)
        {
            var set=new HashSet<string>(keys,Eq);
            if(set.Count==0)return;
            var states=new Dictionary<string,bool>(Eq);
            byte[] list=null;
            string full=Path.Combine(r.Root,Checklist);
            if(r.ChecklistHash.Length!=0)
            {
                list=ContentActions.ChecklistBytes(r);
                states=AddonListEditor.Read(list);
            }
            else Assert(!Exists(full),Ui.T("清单解析失败或已变化，请先核对。"));
            p.Require(full);
            Assert(p.Guards[full]==(list==null?"-":Hash(list)),Ui.T("预览时清单已改变。"));
            string skin="workshop/"+BatchChanges.Skin+".vpk",support="workshop/"+BatchChanges.Support+".vpk";
            if(set.Contains(support) && !set.Contains(skin))
            {
                string other=Path.Combine(r.Root,AddonPath(skin));
                Assert(!states.ContainsKey(skin) && !Exists(other),Ui.T("Bill 外观仍依赖这组共享资源，请同时选择外观或保留共享资源。"));
                p.Require(other);
                Assert(p.Guards[other]=="-",Ui.T("检测到新的依赖项，请重新扫描。"));
            }
            foreach(string key in set.Where(k=>k.StartsWith("workshop/",CI)))
            {
                string id=Path.GetFileNameWithoutExtension(key);
                Assert(Id.IsMatch(id),Ui.T("工坊编号不正确。"));
                p.SubscriptionIds.Add(id);
            }
            p.WorkshopRemoval=p.SubscriptionIds.Count>0;
            var cut=set.Where(x=>states.ContainsKey(x)).ToArray();
            if(cut.Length!=0)
            {
                p.List(list,AddonListEditor.Without(list,cut,true));
                p.Note(Ui.T("移除 ")+cut.Length+Ui.T(" 条附加内容记录，其他开关与注释保持原样。"));
            }
            else p.Note(Ui.T("没有需要移除的清单记录。"));
        }
        internal static ChangePlan Clean(ScanResult r,IEnumerable<Remnant> selected,CancellationToken token)
        {
            var rows=selected.Distinct().ToArray();
            Assert(rows.Length>0 && rows.Length<=256 && rows.All(r.Remnants.Contains),Ui.T("请选择本次检查发现的 1 至 256 项残留。"));
            var p=new ChangePlan(r.Root,Ui.T("清理残留   ·   ")+rows.Length+Ui.T(" 项")){Uninstalling=true};p.Bind(r);
            ChecklistChanges(r,p,rows.Select(x=>x.Key));
            foreach(var row in rows)
            {
                string rel=AddonPath(row.Key);
                RequireFile(p,rel,"-",token);
                RequireFile(p,Path.ChangeExtension(rel,".jpg"),row.ImageStamp,token);
                p.Note(row.Key+"   ·   "+row.Description);
            }
            Assert(p.Changes.Count>0,Ui.T("未找到可清理的文件或记录。"));
            return p;
        }
        internal static ChangePlan Build(ScanResult r,IEnumerable<Entry> selected,CancellationToken token)
        {
            Dictionary<Entry,Unit> index;
            Assert(Index.TryGetValue(r,out index),Ui.T("请使用当前的扫描结果。"));
            var rows=selected.Distinct().ToArray();
            Assert(rows.Length>0 && rows.All(x=>x!=null && index.ContainsKey(x)),Ui.T("包含受保护或不属于本次扫描的项目。"));
            var units=rows.Select(x=>index[x]).Distinct().ToArray();
            r.Setup?.ValidateUse(units.Select(u=>u.Main));
            CampaignSet.CheckRemoval(units.Select(u=>u.Main));
            Assert(units.Length<=256,Ui.T("请分批卸载，每批最多 256 组。"));
            var p=new ChangePlan(r.Root,Ui.T("卸载并清理   ·   ")+units.Length+Ui.T(" 组")){Uninstalling=true};
            p.Bind(r);
            ChecklistChanges(r,p,units.Where(u=>u.Kind=="vpk").SelectMany(u=>u.Files.Keys.Where(k=>k.EndsWith(".vpk",CI)))
                .Select(k=>k.Substring(AddonsDir.Length).Replace('\\','/')));
            if(units.Any(u=>u.Owner=="JSGME"))
                p.Note(Ui.T("仅卸载已部署的副本。保留旧包库、安装日志和 JSGME 索引。交回旧管理器前，请先在此撤销卸载。"));
            foreach(var unit in units)
            {
                token.ThrowIfCancellationRequested();
                Entry entry=unit.Main;
                Assert(r.Items.Contains(entry) && entry.AddonKey==unit.Key && entry.WorkshopId==unit.WorkshopId && entry.Source==unit.Owner &&
                    entry.ImportId==unit.Receipt && entry.SwitchKey==unit.Switch && entry.Path==unit.Folder,Ui.T("项目身份已改变，请重新扫描。"));
                if(unit.Kind=="bundle")PluginRules.CheckInstalled(r,entry,p);
                if(unit.Kind=="smx")
                {
                    if(unit.Receipt!="")SmxImports.Validate(r,entry,p);
                    else
                    {
                        string normal=Path.Combine(r.Root,PluginDir+entry.PathName);
                        string off=Path.Combine(r.Root,PluginDir+@"disabled\"+entry.PathName);
                        string other=Eq.Equals(normal,unit.Folder)?off:normal;
                        p.Require(other);
                        Assert(p.Guards[other]=="-",Ui.T("另一目录出现同名插件。"));
                    }
                }
                int first=p.Changes.Count;
                if(unit.Kind=="recorded")r.Setup.Retire(entry,unit.Files,p,token);
                else foreach(var pair in unit.Files)RequireFile(p,pair.Key,pair.Value,token);
                if(unit.Owner=="JSGME")
                    foreach(var change in p.Changes.Skip(first))change.Source="JSGME/"+entry.Id;
                foreach(var pair in unit.Extras)RequireFile(p,pair.Key,pair.Value,token,true);
                if(unit.Kind=="smx")Assert(p.Guards[entry.Path]==unit.Identity,Ui.T("SMX 已被替换，请重新扫描。"));
                if(unit.Kind=="vpk")
                {
                    if(unit.Receipt!="")
                    {
                        var history=Journal.History(r.Root);
                        foreach(string file in unit.Files.Keys.Where(x=>x.EndsWith(".vpk",CI)))
                            Assert(Journal.Authorizes(history,unit.Receipt,file,p.Guards[Path.Combine(r.Root,file)]),Ui.T("导入记录与文件不符。"));
                    }
                    if(unit.Owner=="JSGME")
                    {
                        Leaf(entry.Id);
                        foreach(string rel in entry.LegacyPayload)
                        {
                            Assert(unit.Files.ContainsKey(rel),Ui.T("旧包清单已改变。"));
                            string source=Path.Combine(r.LegacyFolder,entry.Id,rel);
                            p.Require(source,token);
                            Assert(p.Guards[source]==p.Guards[Path.Combine(r.Root,rel)],Ui.T("旧包来源与目标已不一致。"));
                        }
                    }
                    if(entry.PackInfo.SeparateVolumes)
                    {
                        var now=Vpk.Read(entry.Path,token);
                        now.CheckVolumes(entry.Path,token);
                        Assert(now.Volumes.Count==entry.PackInfo.Volumes.Count && now.Volumes.All(x=>
                            entry.PackInfo.Volumes.ContainsKey(x.Key) && entry.PackInfo.Volumes[x.Key]==x.Value),Ui.T("包引用的分卷已经改变。"));
                    }
                    else Vpk.CheckIndependent(entry.Path,token,p);
                }
                if(unit.Retained.Count>0)p.Note(Ui.T("保留共享或无法确认的文件\n")+string.Join("\n",unit.Retained));
                p.Note(entry.DisplayName+"    ·    "+unit.Files.Count(x=>x.Value!="-")+Ui.T(" 个部署文件"));
            }
            Assert(p.Changes.Count<=512,Ui.T("本次涉及超过 512 个文件，请分批选择。"));
            if(r.Outputs!=null)p.RetainedOutputs=r.Outputs.RetainedFor(p);
            p.Note(Ui.T("文件先备份至程序旁，随后从游戏目录移除。卸载不清空备份、下载源、个人预设及其他程序的记录。"));
            return p;
        }
    }
}
