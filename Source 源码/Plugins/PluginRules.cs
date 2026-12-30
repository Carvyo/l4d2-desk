using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static class PluginRules
    {
        private const string Disable = "停用插件", Restore = "恢复插件", Install = "安装旧包";
        private const string Sm = @"left4dead2\addons\sourcemod\";
        private const string Off = PluginDir + @"disabled\";
        private const StringComparison CI = StringComparison.OrdinalIgnoreCase;
        private static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;
        private static readonly Dictionary<string, string> Layout = new Dictionary<string, string>(Ignore)
        {
            { PluginDir, ".smx" }, { Sm + @"scripting\", ".sp" }, { Sm + @"scripting\include\", ".inc" },
            { Sm + @"gamedata\", ".txt" }, { Sm + @"translations\", ".txt" }, { Sm + @"translations\chi\", ".txt" },
            { @"left4dead2\cfg\sourcemod\", ".cfg" }, { Sm + @"data\", ".cfg" }
        };

        // Catalogued means an exact embedded catalog hit, not a signature. Also require the
        // expected modules for the selected feature. Do not infer permission from 自选 alone.
        private static readonly Dictionary<string, string[]> Features = new Dictionary<string, string[]>(Ignore)
        {
            { "自选-击杀特感和女巫奖励血量", new[] { "l4d2_health_rewards" } },
            { "自选-后备弹药插件", new[] { "l4d2_ammo_set" } },
            { "自选-坦克或女巫出现时根据生还者人数增加血量", new[] { "l4d2_tank_announce" } },
            { "自选-坦克特感女巫血量显示和坦克死亡提示", new[] { "l4d2_infected_hp" } },
            { "自选-幸存者死亡和被制服提示", new[] { "l4d2_player_status" } },
            { "自选-扔投掷物提示", new[] { "l4d_throwable_announcer" } },
            { "自选-根据人数设置医疗物品倍数", new[] { "l4d2_more_medical" } },
            { "自选-点燃或打爆物品提示", new[] { "l4d_explosion_announcer" } },
            { "自选-生还者触发警报车提示", new[] { "l4d2_create_panic" } },
            { "自选-M60正常化", new[] { "l4d2_M60_nodrop_ammopile_patch", "l4d2_GrenadeLauncher_AmmoPile_patch" } },
            { "可选-修复类(v1.2.5)(修复生还者过关后装备或属性混乱)", new[] { "transition_restore_fix" } },
            { "可选-修复类(v1.1)(修复部分情况下角色对话跟模型不一致)", new[] { "l4d2_vocalizebasedmodel" } },
            { "自选-玩家转换队伍提示", new[] { "l4d2_player_team" } },
            { "自选-生还者或感染者使用喷漆时提示", new[] { "l4d2_player_decal" } },
            { "自选-生还者对女巫的伤害排名", new[] { "l4d2_witch_ranking" } },
            { "自选-生还者对坦克的伤害排名", new[] { "l4d2_tank_ranking" } },
            { "自选-幸存者闲置状态快速双击鼠标右键使用自由视角", new[] { "l4d2_SpecPrevFreePerspective" } },
            { "自选-显示幸存者开关安全门或次数限制", new[] { "l4d2_saferoomdoor" } },
            { "自选-阻止游戏自带的部分提示", new[] { "l4d2_PZDmgMsg" } }
        };
        private static readonly Regex MapName = new Regex(@"\A(?:(?:l4d2?|sm)_?)?(?:vote_?(?:change_?)?(?:level|map|campaign)s?|(?:map|campaign)_?vote|change_?(?:map|level)|map_?changer|menu_?vote)(?:_?menu)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private sealed class Bundle
        {
            internal Entry Owner;
            internal string Folder, Action;
            internal bool CustomConfig;
            internal readonly List<string> Files = new List<string>();
            internal readonly List<string> Modules = new List<string>();
            internal readonly Dictionary<string, string> Fingerprints = new Dictionary<string, string>(Ignore);
            internal readonly Dictionary<Entry, string> Rows = new Dictionary<Entry, string>();
        }

        // Private, per-scan authorization. UI strings and the displayed file list alone can
        // never authorize a plan. Replacing a scan releases its snapshots with that scan.
        private static readonly ConditionalWeakTable<ScanResult, Dictionary<Entry, Bundle>> Snapshots =
            new ConditionalWeakTable<ScanResult, Dictionary<Entry, Bundle>>();

        private static bool Candidate(Entry e, out bool map, out string[] wanted)
        {
            map = false;
            wanted = null;
            if (!e.Catalogued || e.Source != "JSGME" || e.Category != "插件" || string.IsNullOrEmpty(e.Id) ||
                !Ignore.Equals(e.Original, e.Id) || e.AddonKey.Length != 0) return false;
            map = e.Id.StartsWith("自选-换图类(投票换图)(", CI) || e.Id.StartsWith("自选-换图类(自动换图)(", CI);
            if (map) return true;
            foreach (var feature in Features)
                if (e.Id.StartsWith(feature.Key + "(", CI)) { wanted = feature.Value; return true; }
            return false;
        }

        private static IEnumerable<string> Inventory(Entry e)
        {
            // Only use scan lines to detect conflicts and check completeness. Never open a
            // displayed path: source names come from a separately validated directory walk.
            foreach (string line in e.Files.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int end = line.IndexOf("  ·  ", StringComparison.Ordinal);
                yield return (end < 0 ? line : line.Substring(0, end)).Replace('/', '\\');
            }
        }

        private static string Claim(string rel)
        {
            // A disabled SMX also reserves its normal name, irrespective of the package.
            if (rel.StartsWith(PluginDir, CI) && rel.EndsWith(".smx", CI))
                return PluginDir + rel.Substring(rel.LastIndexOf('\\') + 1);
            return rel;
        }

        private static Dictionary<string, Entry> Ownership(ScanResult r)
        {
            var owners = new Dictionary<string, Entry>(Ignore);
            foreach (var e in r.Items.Where(x => x.Source == "JSGME" && !r.PluginFiles.Contains(x)))
            foreach (var rel in Inventory(e))
            {
                string key = Claim(rel);
                owners[key] = owners.ContainsKey(key) ? null : e;
            }
            return owners;
        }

        private static void Walk(string path, string prefix, Bundle bundle)
        {
            Assert(Library.Plain(path), Ui.T("旧包目录包含链接，不能操作。"));
            foreach (var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                Leaf(item.Name);
                Assert((item.Attributes & FileAttributes.ReparsePoint) == 0, Ui.T("旧包内包含链接，不能操作。"));
                string rel = prefix + item.Name;
                if (item is DirectoryInfo)
                {
                    Assert(Layout.Keys.Any(p => p.StartsWith(rel + "\\", CI)), Ui.T("包内有不受支持的目录：") + rel);
                    Walk(item.FullName, rel + "\\", bundle);
                    continue;
                }
                string ext;
                if (Ignore.Equals(prefix, Sm + @"data\"))
                    Assert(bundle.Owner.Id.StartsWith("自选-换图类(自动换图)(", CI) && Ignore.Equals(item.Name, "map_changer.cfg"),
                        Ui.T("仅允许自动换图的专用数据配置。"));
                Assert(Layout.TryGetValue(prefix, out ext) && Ignore.Equals(item.Extension, ext) && item.Name.Length > ext.Length,
                    Ui.T("包内有不受支持的路径或类型：") + rel);
                Assert(bundle.Files.Count < 64 && !bundle.Files.Contains(rel, Ignore), Ui.T("包内文件过多或重名。"));
                bundle.Files.Add(rel);
                if (Ignore.Equals(prefix, PluginDir)) bundle.Modules.Add(rel);
            }
        }

        // FileAttributes.ReparsePoint does not detect NTFS hard links. Inspect the actual
        // read-only handle used to hash each file, including existing companion files.
        [StructLayout(LayoutKind.Sequential)]
        private struct HandleInfo
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);

        internal static void Single(string path)
        {
            Regular(path);
            using(var input=File.OpenRead(path))
            {
                HandleInfo info;
                Assert(GetFileInformationByHandle(input.SafeFileHandle,out info) && info.Links==1 &&
                    (info.Attributes & (uint)FileAttributes.ReparsePoint)==0,Ui.T("文件存在硬链接或无法核验：")+Path.GetFileName(path));
            }
        }
        private static string Pin(Bundle bundle, string absolute, bool required)
        {
            string hash = "-";
            if (required || Exists(absolute))
            {
                Regular(absolute);
                using (var input = File.OpenRead(absolute))
                using (var sha = SHA256.Create())
                {
                    HandleInfo info;
                    Assert(GetFileInformationByHandle(input.SafeFileHandle, out info) && info.Links == 1 &&
                        (info.Attributes & (uint)FileAttributes.ReparsePoint) == 0, Ui.T("文件为链接或无法验证链接数：") + Path.GetFileName(absolute));
                    Assert(input.Length <= 16 * 1024 * 1024 && (input.Length > 0 || !absolute.EndsWith(".smx", CI)), Ui.T("文件异常过大或插件为空。"));
                    hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                }
            }
            Assert(!bundle.Fingerprints.ContainsKey(absolute), Ui.T("发现重复的插件路径。"));
            bundle.Fingerprints.Add(absolute, hash);
            return hash;
        }

        private static string Destination(string root, string rel)
        {
            string dir = Path.GetDirectoryName(Path.Combine(root, rel));
            Assert(Library.Plain(dir), Ui.T("目标目录不存在或包含链接：") + rel);
            return Target(root, rel);
        }

        private static Bundle Inspect(ScanResult r, Entry owner, Dictionary<string, Entry> owners)
        {
            bool map;
            string[] wanted;
            Assert(Candidate(owner, out map, out wanted), Ui.T("此包不属于允许操作的普通插件。"));
            string originFolder = r.SourceRoot(owner);
            Assert(!string.IsNullOrEmpty(r.LegacyStamp) && !string.IsNullOrEmpty(originFolder), Ui.T("无法核对旧库索引，请重新扫描。"));
            Leaf(owner.Id);
            string lib = Path.GetFileName(originFolder);
            bool single=owner.OutsideLibrary && r.OnlyPackage!="";
            if(!single)Leaf(lib);
            bool valid = single ? Ignore.Equals(owner.Id,r.OnlyPackage) && Ignore.Equals(owner.Path,LegacyScanner.OutsidePath(owner.Path,r.Root)) :
                owner.OutsideLibrary ? Ignore.Equals(originFolder, LegacyScanner.OutsidePath(originFolder,r.Root)) :
                !Ignore.Equals(lib, "left4dead2") && Ignore.Equals(originFolder, Path.Combine(r.Root, lib));
            Assert(valid && Ignore.Equals(owner.Path, Path.Combine(originFolder, owner.Id)) && Path.GetFullPath(owner.Path) == owner.Path,
                Ui.T("旧包目录与扫描时的库位置不符。"));
            var bundle = new Bundle { Owner = owner, Folder = owner.Path };
            Walk(owner.Path, "", bundle);
            Assert(bundle.Modules.Count > 0 && new HashSet<string>(Inventory(owner), Ignore).SetEquals(bundle.Files), Ui.T("包内文件不完整或已变化，请重新扫描。"));
            var names = new HashSet<string>(bundle.Modules.Select(x => Path.GetFileNameWithoutExtension(x)), Ignore);
            Assert(map ? names.Count == 1 && MapName.IsMatch(names.First()) && names.Contains(owner.Id.StartsWith("自选-换图类(自动换图)(", CI) ? "map_changer" : "l4d2_map_vote") : names.SetEquals(wanted),
                Ui.T("插件文件与目录记录的功能不符，或包含共享核心、额外插件。"));
            foreach (string rel in bundle.Files)
            {
                Entry unique;
                Assert(owners.TryGetValue(Claim(rel), out unique) && unique == owner, Ui.T("多个包争用同一文件：") + rel);
                string stem = Path.GetFileNameWithoutExtension(rel);
                if (stem.EndsWith(".phrases", CI)) stem = Path.GetFileNameWithoutExtension(stem);
                bool pairedData = names.Count == 2 && names.Contains("l4d2_M60_nodrop_ammopile_patch") &&
                    Ignore.Equals(rel, Sm + @"gamedata\l4d2_M60_GrenadeLauncher_patches.txt");
                Assert(names.Contains(stem) || pairedData, Ui.T("关联文件与插件不对应：") + rel);
            }

            // Establish the state from the complete set of real modules, not from a label,
            // the old installation log, or whether an entry was previously marked deployed.
            foreach (string rel in bundle.Modules)
            {
                string off = Off + Path.GetFileName(rel);
                string original = Pin(bundle, Path.Combine(owner.Path, rel), true);
                string onHash = Pin(bundle, Destination(r.Root, rel), false);
                string offHash = Pin(bundle, Destination(r.Root, off), false);
                Assert(onHash == "-" || offHash == "-", Ui.T("常规和停用目录同时有同名插件，不能覆盖。"));
                string action = onHash != "-" ? Disable : offHash != "-" ? Restore : Install;
                Assert(bundle.Action == null || bundle.Action == action, Ui.T("同一功能的插件分散在不同状态，不能拆分操作。"));
                bundle.Action = action;
                var rows = r.PluginFiles.Where(f => Ignore.Equals(Claim(f.Id), rel)).ToArray();
                if (action == Install)
                {
                    Assert(rows.Length == 0 && owner.Status == "旧库候选" && !owner.Deployed && !owner.Attention,
                        Ui.T("不自动修复残缺包、未知文件或旧管理器已有安装记录的包。"));
                    continue;
                }
                Assert(original == (action == Disable ? onHash : offHash), Ui.T("同名插件的 SHA-256 与旧包不同，保留只读。"));
                string live = action == Restore ? off : rel;
                Assert(rows.Length == 1 && Ignore.Equals(rows[0].Id, live) && Ignore.Equals(rows[0].Path, Path.Combine(r.Root, live)),
                    Ui.T("插件位置有冲突或在扫描后发生变化。"));
                List<Entry> matches;
                if (r.Matches.TryGetValue(live, out matches))
                    Assert(matches.Count == 1 && matches[0] == owner, Ui.T("插件归属不唯一。"));
                bundle.Rows.Add(rows[0], live);
            }
            foreach (string rel in bundle.Files.Except(bundle.Modules, Ignore))
            {
                string source = Pin(bundle, Path.Combine(owner.Path, rel), true);
                string current = Pin(bundle, Destination(r.Root, rel), false);
                if (bundle.Action == Install) Assert(current == "-", Ui.T("保留现有文件，不覆盖或合并安装：") + rel);
                else if (rel.EndsWith(".cfg", CI) && current != "-") bundle.CustomConfig |= source != current;
                else Assert(current == source, Ui.T("关联文件缺失或内容不同：") + rel);
            }
            return bundle;
        }

        private static bool Expected(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is SecurityException ||
                ex is ArgumentException || ex is NotSupportedException || ex is CryptographicException || ex is ExternalException ||
                ex is EntryPointNotFoundException || ex is DllNotFoundException;
        }

        private static void Enable(Entry entry, Bundle bundle, Dictionary<Entry, Bundle> ready)
        {
            ready.Add(entry, bundle);
            entry.BlockReason = "";
            entry.ActionName = bundle.Action;
        }

        public static void Annotate(ScanResult r)
        {
            var ready = new Dictionary<Entry, Bundle>();
            Snapshots.Remove(r);
            var owners = Ownership(r);
            foreach (var e in r.Items.Concat(r.PluginFiles))
            {
                e.ActionName = "";
                e.BlockReason = e.Category == "平台" ? Ui.T("基础平台及其自带组件受保护。") :
                    e.Category != "插件" ? Ui.T("此内容不使用插件开关。") : e.Source != "JSGME" || !e.Catalogued ? Ui.T("旧包来源无法唯一核验，仅供查看。") :
                    Ui.T("仅支持已核对的普通可选功能；基础库、敏感操作、互斥版本及复杂包受保护。");
            }
            foreach (var owner in r.Items.Where(x => x.Source == "JSGME" && x.Category == "插件" && x.Catalogued).ToArray())
            {
                bool map;
                string[] names;
                if (!Candidate(owner, out map, out names)) continue;
                Bundle b;
                try { b = Inspect(r, owner, owners); }
                catch (Exception ex) when (Expected(ex)) { owner.BlockReason = Ui.T("保留只读：") + ex.Message; continue; }
                Enable(owner, b, ready);
                if (b.Action == Restore)
                {
                    owner.Status = "已停用";
                    owner.Attention = b.CustomConfig;
                    string detail = Ui.T("\n已在停用目录核对同名 SMX，SHA-256 与旧包常规目录一致：\n") + string.Join("\n", b.Rows.Values);
                    if (!owner.Evidence.Contains(detail)) owner.Evidence += detail;
                }
                foreach (var pair in b.Rows)
                {
                    var row = pair.Key;
                    if (b.Action == Restore)
                    {
                        row.Source = "JSGME";
                        row.Original = owner.Id;
                        row.Description = owner.Description;
                        row.Origin = Ui.T("按停用文件与旧包常规目录的内容匹配，用途来自旧包说明。");
                        row.Evidence = Ui.T("停用目录中的同名 SMX 与旧包「") + owner.Title + Ui.T("」的常规插件 SHA-256 一致。恢复会处理整组插件。");
                        row.Tags = row.Id + " SourceMod SMX " + owner.Title + " " + owner.Tags;
                        row.Attention = b.CustomConfig;
                        r.Matches[pair.Value] = new List<Entry> { owner };
                        // The scanner emitted an extra local overview row for the displaced SMX.
                        r.Items.Remove(row);
                    }
                    Enable(row, b, ready);
                }
            }
            foreach (var row in r.PluginFiles.Where(e => e.ActionName.Length == 0))
            {
                List<Entry> found;
                if (r.Matches.TryGetValue(row.Id, out found) && found.Count == 1 && found[0].BlockReason.Length != 0)
                    row.BlockReason = found[0].BlockReason;
            }
            Snapshots.Add(r, ready);
        }

        static Bundle Recheck(ScanResult r, Entry selected, ChangePlan plan)
        {
            Dictionary<Entry, Bundle> ready;
            Bundle saved;
            if (r == null || selected == null || plan == null || !Snapshots.TryGetValue(r, out ready) || !ready.TryGetValue(selected, out saved))
                throw new InvalidDataException(Ui.T("所选插件不属于本次可操作的扫描结果。"));
            Assert(plan.Root == r.Root && r.Items.Contains(saved.Owner) && (selected == saved.Owner || r.PluginFiles.Contains(selected)) &&
                selected.ActionName == saved.Action && saved.Owner.ActionName == saved.Action && saved.Folder == saved.Owner.Path,
                Ui.T("所选插件、位置或操作已改变，请重新扫描。"));
            // Ownership only reads the immutable scan listing; Inspect reopens just this bundle and its destinations.
            Bundle now = Inspect(r, saved.Owner, Ownership(r));
            Assert(now.Action == saved.Action && now.Rows.Count == saved.Rows.Count && now.Rows.All(x => saved.Rows.ContainsKey(x.Key) && saved.Rows[x.Key] == x.Value) &&
                now.Fingerprints.Count == saved.Fingerprints.Count, Ui.T("插件状态或文件数量已变化，请重新扫描。"));
            foreach (var file in saved.Fingerprints)
            {
                string current;
                Assert(now.Fingerprints.TryGetValue(file.Key, out current) && file.Value == current, Ui.T("扫描后文件已变化，请重新扫描：") + Path.GetFileName(file.Key));
            }
            foreach (var file in saved.Fingerprints)
            {
                plan.Require(file.Key);
                Assert(plan.Guards[file.Key] == file.Value, Ui.T("预览时文件发生了变化，请重新扫描。"));
            }
            return now;
        }
        internal static string[] InstalledFiles(ScanResult r, Entry entry)
        {
            Dictionary<Entry, Bundle> ready;
            Bundle b;
            if(!Snapshots.TryGetValue(r,out ready) || !ready.TryGetValue(entry,out b) || b.Action==Install) return null;
            return b.Rows.Values.Concat(b.Files.Except(b.Modules,Ignore)).ToArray();
        }
        internal static void CheckInstalled(ScanResult r,Entry entry,ChangePlan p)
        {
            var current=Recheck(r,entry,p);
            Assert(current.Action!=Install,Ui.T("仅可卸载已部署的插件。"));
            if(current.CustomConfig)p.Note(Ui.T("此组有修改过的配置。完整卸载会同时备份并移除它们。"));
        }
        public static void Plan(ScanResult r, Entry selected, ChangePlan plan)
        {
            var now=Recheck(r,selected,plan);
            plan.Note(Ui.T("本地旧包：") + now.Owner.Id + Ui.T("\n已核对本次扫描的 SHA-256；本地匹配不能验证作者身份或插件安全性。"));
            if (now.Action == Install)
            {
                plan.Note(Ui.T("仅新增本包所列的缺失文件；不覆盖原文件，不安装额外依赖。"));
                foreach (string rel in now.Files.OrderBy(f => f.EndsWith(".smx", CI))) plan.Add(Path.Combine(now.Folder, rel), rel);
            }
            else
            {
                plan.Note(Ui.T("整组切换 ") + now.Modules.Count + Ui.T(" 个 SMX；配置、源码与其他关联文件留在原位。") + (now.CustomConfig ? Ui.T("已检测到自定义配置，保留修改。") : ""));
                foreach (string rel in now.Modules)
                {
                    string off = Off + Path.GetFileName(rel);
                    if (now.Action == Disable) plan.Move(rel, off); else plan.Move(off, rel);
                }
            }
        }
    }
}
