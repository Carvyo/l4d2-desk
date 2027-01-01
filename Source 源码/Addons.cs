using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace L4D2Desk
{
    internal static class Addons
    {
        private static IEnumerable<string> Collect(ScanResult r, string folder, string extension)
        {
            try
            {
                if (!Directory.Exists(folder)) return new string[0];
                if (!Library.Plain(folder)) { r.Warnings.Add(Ui.T("跳过链接目录：") + folder); return new string[0]; }
                return Directory.EnumerateFiles(folder, "*" + extension, SearchOption.TopDirectoryOnly)
                    .Where(p => Library.Ignore.Equals(Path.GetExtension(p), extension)).ToArray();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            { r.Warnings.Add(Ui.T("目录无法读取：") + folder + " · " + ex.Message); return new string[0]; }
        }
        static Dictionary<string,string> GetList(string file, ScanResult r)
        {
            var states = new Dictionary<string,string>(Library.Ignore);
            try
            {
                if (!File.Exists(file)) throw new InvalidDataException(Ui.T("尚无附加内容清单。请先在游戏中打开附加内容，再退出游戏重新扫描。"));
                byte[] bytes = SafeFiles.Read(file);
                var pairs = AddonListEditor.Read(bytes);
                r.ChecklistHash = SafeFiles.Hash(bytes);
                foreach (var kv in pairs) states[kv.Key] = kv.Value ? "1" : "0";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
            { r.ChecklistError = Ui.T("清单保持只读：") + ex.Message; r.Warnings.Add(r.ChecklistError); }
            return states;
        }
        internal static void Scan(ScanResult r, Action<string> progress, CancellationToken token)
        {
            string game = Path.Combine(r.Root, "left4dead2"), addonDir = Path.Combine(game, "addons");
            var states = GetList(Path.Combine(game, "addonlist.txt"), r);
            var known = new Dictionary<string, Entry>(Library.Ignore);
            foreach (var existing in r.Items)
                if (existing.Source == "JSGME" && existing.Path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
                {
                    Entry previous;
                    if (!known.TryGetValue(existing.Path, out previous) || (!previous.Deployed && existing.Deployed))
                        known[existing.Path] = existing;
                }
            var local = new HashSet<string>(Library.Ignore);
            foreach (bool workshop in new[] { false, true })
            {
                string folder = workshop ? Path.Combine(addonDir,"workshop") : addonDir;
                var volumes=new HashSet<string>(Library.Ignore);
                var claimed=new HashSet<string>(Library.Ignore);
                foreach (string path in Collect(r, folder, ".vpk").OrderByDescending(f=>f.EndsWith("_dir.vpk",StringComparison.OrdinalIgnoreCase)))
                {
                    token.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(path);
                    if(volumes.Contains(name))continue;
                    if (Regex.IsMatch(stem,@"_[0-9]{3}$") && File.Exists(Path.Combine(folder,stem.Substring(0,stem.Length-4)+"_dir.vpk")))
                    {
                        // Keep an unreferenced numbered map visible. Leave raw archive fragments alone.
                        try{if(!Vpk.HasHeader(path))continue;}
                        catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is ArgumentException||
                            ex is UnauthorizedAccessException||ex is NotSupportedException){/* report via the normal scan below */}
                    }
                    string key = (workshop ? "workshop/" : "") + name;
                    local.Add(key);
                    if(!workshop && name.StartsWith(MaterialMount.Prefix,StringComparison.OrdinalIgnoreCase)
                        && MaterialMount.Owned(r.Root,path))continue;
                    if (workshop) r.Workshop++; else r.LocalVpk++;
                    progress(Ui.T("索引 VPK · ") + (r.LocalVpk + r.Workshop) + "   " + name);
                    Entry e;
                    bool linked = known.TryGetValue(path, out e);
                    string flag;
                    states.TryGetValue(key, out flag);
                    string state = flag == "1" ? Ui.T("清单开启") : flag == "0" ? Ui.T("清单关闭") : Ui.T("开关未知");
                    if (!linked)
                    {
                        e = new Entry { Title = stem, Source = workshop ? "创意工坊" : "本地", Category = "本地模组", Status = state, Path = path,
                            Id = key, Files = @"left4dead2\addons\" + key.Replace('/', '\\'), Deployed = true };
                        r.Items.Add(e);
                    }
                    e.AddonKey = key;
                    e.Enabled = flag == "1" ? true : flag == "0" ? false : (bool?)null;
                    e.Tags += " " + state + " " + name;
                    if (workshop && Regex.IsMatch(stem, @"^[1-9][0-9]{0,19}$")) e.WorkshopId = stem;
                    if (!linked) e.Evidence = workshop ? Ui.T("工坊目录中的本地文件。未登录 Steam，账号订阅及线上版本未知。") : Ui.T("附加内容目录中的本地文件。没有可靠的下载来源证明，不能确定由谁安装。");
                    e.Evidence += Ui.T("\n游戏附加内容清单：") + state + Ui.T("。清单状态不代表实际加载。");
                    try
                    {
                        if (!Library.Plain(path)) throw new InvalidDataException(Ui.T("已跳过链接文件"));
                        e.Stamp = SafeFiles.Stamp(path);
                        var assets = new AssetIndex(r);
                        var meta = Vpk.Read(path, token, assets.Add);
                        if (SafeFiles.Stamp(path) != e.Stamp) throw new InvalidDataException(Ui.T("扫描期间文件发生变化，请重新扫描"));
                        e.Assets = assets;
                        e.PackInfo = meta;
                        e.Bytes = new FileInfo(path).Length;
                        if (assets.Truncated) r.Warnings.Add(name + Ui.T(" 的资源清单超出索引上限，仅检查已读取的部分。"));
                        e.MapNames = meta.Chapters.ToArray();
                        e.Map = meta.IsMap;
                        if (e.Map) e.Category = "地图战役";
                        else if (workshop && !linked) e.Category = "模组";
                        if (meta.Title.Length > 0 && !meta.Title.StartsWith("#"))
                        {
                            if (!linked) e.Title = meta.Title;
                            else e.Evidence += Ui.T("\n包内标题：") + meta.Title;
                        }
                        if (!linked)
                        {
                            e.Description = meta.Description.Length > 0 && !meta.Description.StartsWith("#") ? meta.Description : meta.Hint;
                            e.Origin = meta.Description.Length > 0 && !meta.Description.StartsWith("#") ? Ui.T("说明来自本地 VPK 内的作者自述。") : Ui.T("用途按包内资源类型推测。");
                        }
                        e.Author = meta.Author;
                        e.Evidence += "\n" + meta.Assets.ToString("N0") + Ui.T(" 个资源条目") + (meta.Version.Length > 0 ? Ui.T("  ·  标注版本 ") + meta.Version : "") + Ui.T("。");
                        if (meta.IsMap || meta.Description.Length > 0) e.Evidence += "\n" + meta.Hint;
                        if (meta.Chapters.Count != 0) e.Files += Ui.T("\n\n包内地图（最多列出 64 项）\n") + string.Join("\n", meta.Chapters.Select(c => c+".bsp"));
                        if(meta.SeparateVolumes)
                        {
                            if(name.EndsWith("_dir.vpk",StringComparison.OrdinalIgnoreCase)&&name.Length>8)
                                foreach(ushort number in meta.Volumes.Keys.Where(k=>k<=999))claimed.Add(Vpk.VolumeLeaf(name,number));
                            meta.CheckVolumes(path,token);
                            foreach(string volume in meta.VolumeStamps.Keys)
                            {
                                string part=Path.GetFileName(volume);
                                if(states.ContainsKey((workshop?"workshop/":"")+part))
                                    throw new InvalidDataException(Ui.T("独立开关与目录包的分卷记录冲突，请先核对。"));
                                volumes.Add(part);
                            }
                            e.Files+="\n\n"+Ui.T("索引实际引用的分卷")+"\n"+string.Join("\n",meta.VolumeStamps.Keys.Select(Path.GetFileName));
                            e.Bytes+=meta.VolumeStamps.Keys.Sum(x=>new FileInfo(x).Length);
                        }
                        if(meta.EmbeddedVpks>0)
                        {
                            e.Evidence+="\n"+meta.EmbeddedHint;
                            e.Files+="\n\n"+meta.EmbeddedHint+"\n"+string.Join("\n",meta.EmbeddedNames);
                        }
                        if(claimed.Contains(name))
                            throw new InvalidDataException(Ui.T("分卷与独立 VPK 同名，请核对原始下载。")+name);
                        if (meta.ExternalInfo) e.Evidence += Ui.T("\n说明位于外部分卷或过大，未读取。");
                        if (!linked && meta.Title.Length == 0 && e.WorkshopId.Length > 0) e.Title = Ui.T("工坊项目 ") + stem;
                        if (workshop && e.WorkshopId == "241090600" && !linked)
                        {
                            e.Tags += Ui.T(" Charger 彩虹拖尾 闪光");
                            if (stem == e.Title || e.Title == Ui.T("工坊项目 ") + stem || Library.Ignore.Equals(meta.Title,"Charger's rainbow")) e.Title = Ui.T("Charger 彩虹拖尾");
                            e.Evidence += Ui.T("\n公开条目参考：Charger's rainbow · fox.57005。按 ID 匹配，不代表文件来源已认证。");
                        }
                        if (!workshop && !linked) e.Attention = true;
                        if (meta.Missions > 0 && meta.Maps == 0) e.Attention = true;
                        string jpg = Path.ChangeExtension(path,".jpg");
                        if (File.Exists(jpg) && Library.Plain(jpg)) e.Picture = jpg;
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                    {
                        e.Attention = true; e.Status = "索引待核对";
                        e.Evidence += Ui.T("\n无法完整读取 VPK：") + ex.Message;
                        if (e.Description.Length == 0) e.Description = Ui.T("保留文件记录。文件可能下载不完整、被占用或使用其他格式。");
                        r.Warnings.Add(name + Ui.T("：") + ex.Message);
                    }
                }
            }
            foreach (var kv in states)
                if (!local.Contains(kv.Key))
                {
                    r.Missing.Add(kv.Key);
                    r.Warnings.Add(Ui.T("清单内有记录，未在常规位置找到：") + Library.Clean(kv.Key, 250));
                }
            foreach (string folder in new[] {Path.Combine(game,"maps"), Path.Combine(game,"downloads","maps")})
            foreach (string path in Collect(r, folder, ".bsp"))
            {
                token.ThrowIfCancellationRequested();
                string stem = Path.GetFileNameWithoutExtension(path);
                // 没有可信原生清单时，常见原版名称从候选列表隐藏，不凭名称判断文件真伪。
                if (Library.Ignore.Equals(folder, Path.Combine(game,"maps")) && StandardNames.Contains(stem)) continue;
                try { if (!Library.Plain(path)) { r.Warnings.Add(Ui.T("跳过链接地图：") + path); continue; } }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { r.Warnings.Add(ex.Message); continue; }
                r.Items.Add(new Entry { Id = path, Path = path, Title = stem, Category = "地图战役", Source = "本地", Status = "归属待确认", Attention = true, Deployed = true, Map = true, MapNames = new[] { stem },
                    Description = Ui.T("单独的 BSP 地图候选。没有原版清单或导入记录，不能确认是否为手动地图。"),
                    Evidence = Ui.T("按目录和扩展名识别；可能属于游戏本体、下载内容或第三方战役。不会做删除或移动。"), Files = path.Substring(r.Root.Length + 1) });
            }
        }
        static readonly HashSet<string> StandardNames = new HashSet<string>(("c1m1_hotel c1m2_streets c1m3_mall c1m4_atrium c2m1_highway c2m2_fairgrounds c2m3_coaster c2m4_barns c2m5_concert " +
            "c3m1_plankcountry c3m2_swamp c3m3_shantytown c3m4_plantation c4m1_milltown_a c4m2_sugarmill_a c4m3_sugarmill_b c4m4_milltown_b c4m5_milltown_escape " +
            "c5m1_waterfront c5m1_waterfront_sndscape c5m2_park c5m3_cemetery c5m4_quarter c5m5_bridge credits curling_stadium tutorial_standards tutorial_standards_vs").Split(' '),Library.Ignore);
    }
}
