using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace L4D2Desk
{
    // Test assembly only. Construct independent states; no Move, Apply, Undo or game access.
    internal static class PluginRuleChecks
    {
        private const string Health = "自选-击杀特感和女巫奖励血量(v1.1.4)(豆瓣酱な)";
        private const string Vote = "自选-换图类(投票换图)(v1.1)(fdxx, sorallll, HatsuneImagine)";
        private const string Dual = "自选-M60正常化(可更换弹夹和拾取弹药)(v1.0.7)+榴弹发射器拾取弹药(v1.0)(Lux)";
        private const string Normal = SafeFiles.PluginDir;
        private const string Disabled = Normal + @"disabled\";
        private const string Scripts = @"left4dead2\addons\sourcemod\scripting\";
        private const string Cfg = @"left4dead2\cfg\sourcemod\";
        private const string Hp = "l4d2_health_rewards.smx";
        private const string Setting = Cfg + "l4d2_health_rewards.cfg";
        private const string Script = Scripts + "l4d2_health_rewards.sp";
        private const string First = "l4d2_M60_nodrop_ammopile_patch.smx";
        private const string Second = "l4d2_GrenadeLauncher_AmmoPile_patch.smx";

        private static string Create(string parent, string leaf)
        {
            SafeFiles.Leaf(leaf);
            string path = Path.Combine(parent, leaf);
            SafeFiles.Assert(Library.Plain(parent) && !SafeFiles.Exists(path), "模拟目录必须是未占用的新目录。");
            Directory.CreateDirectory(path);
            SafeFiles.Dir(path);
            return path;
        }

        private static string Fixture(string parent, string id)
        {
            string root = Create(parent, id);
            foreach (string dir in new[] { Disabled, Scripts, Cfg, "JS-MODS" })
                Directory.CreateDirectory(Path.Combine(root, dir));
            return root;
        }

        private static string Source(string root, string label)
        {
            return Path.Combine(root, "JS-MODS", label);
        }

        private static void Put(string root, string rel, string value)
        {
            string path = Path.GetFullPath(Path.Combine(root, rel));
            SafeFiles.Assert(path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase), "模拟路径越界。");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SafeFiles.Dir(Path.GetDirectoryName(path));
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                f.Write(bytes, 0, bytes.Length);
        }

        private static ScanResult Scan(string root, bool known = true)
        {
            var result = new ScanResult { Root = root };
            LegacyScanner.Scan(root, result, null, CancellationToken.None);
            foreach (var e in result.Items.Where(x => x.Source == "JSGME"))
            {
                e.Original = e.Id;
                e.Catalogued = known;
            }
            result.LegacyStamp = SafeFiles.Legacy(root, result.LegacyFolder);
            PluginDetails.Describe(result);
            PluginRules.Annotate(result);
            return result;
        }

        private static Entry Owner(ScanResult r, string id = Health) => r.Items.Single(e => e.Id == id);

        private static ChangePlan Preview(ScanResult r, Entry e)
        {
            var p = new ChangePlan(r.Root, e.Title);
            PluginRules.Plan(r, e, p);
            return p;
        }

        private static bool Refused(ScanResult r, Entry e)
        {
            try { Preview(r, e); return false; }
            catch (InvalidDataException) { return true; }
        }

        private static bool Blocked(ScanResult r)
        {
            return r.Items.Count > 0 && r.Items.Concat(r.PluginFiles).All(e =>
                e.ActionName == "" && e.BlockReason.Length != 0 && Refused(r, e));
        }

        private static void HealthFiles(string root, bool disabled)
        {
            string source = Source(root, Health);
            Put(source, Normal + Hp, "same");
            Put(source, Script, "source");
            Put(source, Setting, "default");
            Put(root, (disabled ? Disabled : Normal) + Hp, "same");
            Put(root, Script, "source");
            Put(root, Setting, "personal");
        }

        public static void Run(string scratch, Action<bool, string> check)
        {
            string allowed = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "Scratch 临时"));
            string parent = Path.GetFullPath(scratch).TrimEnd('\\');
            SafeFiles.Assert((Library.Ignore.Equals(parent, allowed) || parent.StartsWith(allowed + "\\", StringComparison.OrdinalIgnoreCase)) &&
                Library.Plain(parent), "插件规则测试只允许使用指定的工作区临时目录。");
            SafeFiles.Dir(parent);
            string home = Create(parent, "pr-" + Guid.NewGuid().ToString("N").Substring(0, 10));

            string root = Fixture(home, "a");
            HealthFiles(root, false);
            var r = Scan(root);
            var pkg = Owner(r);
            var row = r.PluginFiles.Single();
            var p = Preview(r, row);
            var move = p.Changes.Single();
            check(pkg.ActionName == "停用插件" && row.ActionName == pkg.ActionName && move.Kind == "move" &&
                move.From == Normal + Hp && move.To == Disabled + Hp, "插件规则：回血从文件视图仅预览移动 SMX");
            check(p.Guards.ContainsKey(Path.Combine(Source(root, Health), Normal + Hp)) && p.Guards.ContainsKey(Path.Combine(root, Setting)) &&
                File.ReadAllText(Path.Combine(root, Setting)) == "personal" && !File.Exists(Path.Combine(root, Disabled + Hp)) &&
                Preview(r, pkg).Changes.Single().From == move.From, "插件规则：旧包来源和配置锁定，整包预览不改磁盘");
            check(Refused(r, new Entry { Id = pkg.Id, ActionName = pkg.ActionName, Path = pkg.Path }), "插件规则：不接受伪造条目");
            check(Blocked(Scan(root, false)), "插件规则：仅包名相符但未命中内置目录不可操作");
            Put(root, Disabled + Hp, "same");
            check(Refused(r, pkg) && Blocked(Scan(root)), "插件规则：目标被占用或双份同名均拒绝");

            root = Fixture(home, "b");
            HealthFiles(root, true);
            r = Scan(root);
            pkg = Owner(r);
            row = r.PluginFiles.Single();
            move = Preview(r, pkg).Changes.Single();
            check(row.Source == "JSGME" && row.Original == Health && !r.Items.Contains(row) && r.Matches[Disabled + Hp].Single() == pkg &&
                row.Status == "停用目录" && pkg.ActionName == "恢复插件" && row.ActionName == pkg.ActionName && move.From == Disabled + Hp &&
                move.To == Normal + Hp && Preview(r, row).Changes.Count == 1, "插件规则：停用后按哈希重建唯一归属，双视图可恢复");
            Put(Source(root, Health), Scripts + "extra.sp", "unexpected");
            check(Refused(r, row), "插件规则：预览前旧包新增文件需重扫");

            root = Fixture(home, "c");
            Put(Source(root, Health), Normal + Hp, "same");
            Put(root, Disabled + Hp, "fake");
            check(Blocked(Scan(root)), "插件规则：同长不同内容的停用文件不能恢复");

            root = Fixture(home, "d");
            const string voteSmx = Normal + "l4d2_map_vote.smx";
            const string voteSp = Scripts + "l4d2_map_vote.sp";
            Put(Source(root, Vote), voteSmx, "vote");
            Put(Source(root, Vote), voteSp, "source");
            r = Scan(root);
            pkg = Owner(r, Vote);
            p = Preview(r, pkg);
            check(pkg.ActionName == "安装旧包" && p.Changes.Count == 2 && p.Changes.All(c => c.Kind == "add" &&
                c.Source == Path.Combine(Source(root, Vote), c.To) && p.Guards[c.Source] == c.After && !File.Exists(Path.Combine(root, c.To))) &&
                p.Changes.Last().To == voteSmx, "插件规则：换图候选只预览新增，配套文件先于插件");
            Put(root, voteSp, "existing");
            check(Refused(r, pkg) && Blocked(Scan(root)), "插件规则：不覆盖已有文件，不自动补残包");

            root = Fixture(home, "e");
            Put(Source(root, Dual), Normal + First, "one");
            Put(Source(root, Dual), Normal + Second, "two");
            Put(root, Normal + First, "one");
            Put(root, Normal + Second, "two");
            r = Scan(root);
            p = Preview(r, r.PluginFiles.First());
            check(p.Changes.Count == 2 && p.Changes.All(c => c.Kind == "move" && c.To == Disabled + Path.GetFileName(c.From)),
                "插件规则：选择单个组件也只能预览整组切换");
            root = Fixture(home, "f");
            Put(Source(root, Dual), Normal + First, "one");
            Put(Source(root, Dual), Normal + Second, "two");
            Put(root, Normal + First, "one");
            Put(root, Disabled + Second, "two");
            check(Blocked(Scan(root)), "插件规则：多插件混合状态不拆分");

            root = Fixture(home, "g");
            Put(Source(root, Health), Normal + Hp, "same");
            Put(Source(root, "其他旧包"), Disabled + Hp, "diff");
            Put(root, Normal + Hp, "same");
            check(Blocked(Scan(root)), "插件规则：另一包占有停用同名路径也冲突");
            root = Fixture(home, "h");
            Put(Source(root, Health), Normal + Hp, "same");
            Put(Source(root, Health), Normal + "LMCCore.smx", "core");
            Put(Source(root, Vote), Normal + "unknown.smx", "unknown");
            Put(Source(root, "自选-管理员菜单"), Normal + "admin.smx", "admin");
            Put(Source(root, "自选-保存玩家聊天记录"), Normal + "savechat.smx", "chat");
            Put(Source(root, "必选-功能类插件"), Normal + "library.smx", "base");
            Put(Source(root, "自选-动态大厅(二选一)"), Normal + "lobby.smx", "lobby");
            Put(root, Disabled + "unmanaged.smx", "unknown");
            check(Blocked(Scan(root)), "插件规则：共享核心、未知模块、敏感功能、互斥包与无归属文件保持只读");
            root = Fixture(home, "i");
            Put(Source(root, Health), Normal + Hp, "same");
            Put(Source(root, Health), Scripts + "hidden.dll", "invalid");
            Put(Source(root, Vote), voteSmx, "vote");
            Put(Source(root, Vote), @"left4dead2\cfg\autoexec.cfg", "outside");
            check(Blocked(Scan(root)), "插件规则：禁止 DLL 和范围外配置");
            root = Fixture(home, "j");
            HealthFiles(root, false);
            r = Scan(root);
            pkg = Owner(r);
            pkg.Path = Source(Path.Combine(home, "b"), Health);
            check(Refused(r, pkg), "插件规则：旧包路径不可替换成另一安装目录");
        }
    }
}
