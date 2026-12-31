using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace L4D2Desk
{
    // Only compiled into the separate test executable. Fixture writes are restricted to a new scratch directory.
    internal static class Verify
    {
        static int checks;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAIL: " + name);
            checks++; Console.WriteLine("PASS " + name);
        }
        static ScanResult Scan(string root) => Library.Scan(root, s => {}, CancellationToken.None);
        internal static byte[] Bundle(int version, bool inline, string chapter = "demo_chapter")
        {
            var meta = Encoding.UTF8.GetBytes("\"AddonInfo\" {\n// title\n addonTitle \"测试战役\"\n addonAuthor \"作者甲\" addonDescription \"地图简介\" }");
            using (var tree = new MemoryStream())
            using (var b = new BinaryWriter(tree))
            {
                Action<string> word = x => { b.Write(Encoding.UTF8.GetBytes(x)); b.Write((byte)0); };
                Action<string,string,string,byte[]> add = (ext,dir,file,bytes) =>
                {
                    word(ext); word(dir); word(file); b.Write((uint)0);
                    b.Write((ushort)(inline ? bytes.Length : 0)); b.Write((ushort)0x7fff);
                    b.Write((uint)0); b.Write((uint)(inline ? 0 : bytes.Length)); b.Write((ushort)0xffff);
                    if (inline) b.Write(bytes);
                    word(""); word("");
                };
                add("txt", " ", "addoninfo", meta);
                add("bsp", "maps", chapter, new byte[0]);
                word("");
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write((uint)0x55aa1234); writer.Write(version); writer.Write((uint)tree.Length);
                    if (version == 2) { writer.Write(inline ? 0 : meta.Length); writer.Write(new byte[12]); }
                    writer.Write(tree.ToArray()); if (!inline) writer.Write(meta);
                    return stream.ToArray();
                }
            }
        }
        static string Snapshot(string root)
        {
            using (var sha = SHA256.Create())
                return string.Join("|", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x=>x).Select(p=>p+File.GetLastWriteTimeUtc(p).Ticks+Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(p)))));
        }
        static void Fixtures(string parent)
        {
            var root = Path.Combine(parent, "case-" + Guid.NewGuid().ToString("N"));
            if (!Library.Plain(parent) || !parent.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\", StringComparison.OrdinalIgnoreCase) || Directory.Exists(root))
                throw new InvalidOperationException("测试目录必须位于当前工作区的 Scratch 临时 下");
            string game = Path.Combine(root, "left4dead2");
            Directory.CreateDirectory(game);
            var blank = Scan(root);
            Check(blank.Items.Count == 0 && blank.Packages == 0, "empty install, no JSGME");
            var dir = Path.Combine(game, "addons");
            var ws = Path.Combine(dir, "workshop");
            Directory.CreateDirectory(ws);
            Directory.CreateDirectory(Path.Combine(game,"maps"));
            File.WriteAllBytes(Path.Combine(dir, "本地战役.vpk"), Bundle(1, false));
            File.WriteAllBytes(Path.Combine(ws, "123456.vpk"), Bundle(2, true));
            File.WriteAllBytes(Path.Combine(ws, "123457.vpk"), new byte[]{1,2,3});
            File.WriteAllText(Path.Combine(game, "addonlist.txt"), "\"AddonList\" { \"本地战役.vpk\" \"1\" \"workshop\\123456.vpk\" \"0\" \"absent.vpk\" \"1\" }", Encoding.GetEncoding(936));
            File.WriteAllBytes(Path.Combine(game, "maps", "manual_test.bsp"), new byte[0]);
            File.WriteAllBytes(Path.Combine(game, "maps", "c1m1_hotel.bsp"), new byte[0]);
            var sm = Path.Combine(game,@"addons\sourcemod\plugins");
            Directory.CreateDirectory(Path.Combine(sm,"disabled"));
            File.WriteAllText(Path.Combine(sm,"manual.smx"),"unsigned sample");
            File.WriteAllText(Path.Combine(sm,"disabled","off.smx"),"unsigned sample");
            var mods = Path.Combine(root,"JS-MODS");
            var legacy = Path.Combine(mods,"旧包甲",@"left4dead2\cfg");
            Directory.CreateDirectory(legacy);
            Directory.CreateDirectory(Path.Combine(game,"cfg"));
            File.WriteAllText(Path.Combine(root,"JSGME.ini"),"[MODS FOLDER]\r\nName=JS-MODS\r\n",Encoding.ASCII);
            File.WriteAllText(Path.Combine(mods,"JSGME.ini"),"[MODS]\r\n旧包甲=1\r\n",Encoding.GetEncoding(936));
            string cfg = Path.Combine(game,"cfg","test.cfg");
            File.WriteAllText(Path.Combine(legacy,"test.cfg"),"one"); File.WriteAllText(cfg,"two");
            string before = Snapshot(root);
            var result = Scan(root);
            Check(before == Snapshot(root), "test directory unchanged after scan");
            Check(result.Packages == 1 && result.MatchedPackages == 0, "same-size edited config not classified as match");
            Check(result.ActiveSmx == 1 && result.DisabledSmx == 1, "unmanaged and disabled SMX");
            Check(result.PluginFiles.Count == 2 && result.PluginFiles.All(x=>x.Source == "本地" && x.Attention), "unmatched files retain uncertain provenance");
            Check(result.Items.Any(e=>e.Title == "测试战役" && e.Source == "本地" && e.Status == "清单开启" && e.Map && e.Author == "作者甲" && e.Files.Contains("demo_chapter")),"v1 metadata and GBK addon list");
            Check(result.Items.Any(e=>e.Title == "测试战役" && e.WorkshopId == "123456" && e.Status == "清单关闭" && e.Map),"v2 preload, same title, separate workshop entry");
            Check(result.Items.Any(e=>e.WorkshopId == "123457" && e.Attention) && result.Warnings.Any(w=>w.Contains("absent.vpk")),"broken VPK and missing file are isolated");
            Check(result.Items.Count(x=>x.Map)==3 && result.Items.Any(x=>x.Title=="manual_test" && x.Attention), "loose BSP and stock-name exclusion");
            File.WriteAllText(cfg,"one");
            Check(Scan(root).MatchedPackages == 1,"exact match independent of install log");
            File.WriteAllText(Path.Combine(legacy,"missing.cfg"),"absent");
            Check(Scan(root).MatchedPackages == 0,"missing expected file");
            try { Library.Scan(root, p=>{}, new CancellationToken(true)); throw new Exception("cancellation ignored"); }
            catch (OperationCanceledException) { Check(true, "cancellation"); }
            try { Scan(@"\\invalid\share"); throw new Exception("network path accepted"); }
            catch (InvalidDataException) { Check(true,"reject UNC input"); }
            Console.WriteLine("fixture " + root);
        }
        static void Local(Desktop ui)
        {
            var timer = Stopwatch.StartNew();
            var r = Scan(Library.DefaultRoot);
            Console.WriteLine("JSGME={0}; matched={1}; files={2}; SMX={3}+{4}; workshop={5}; localVPK={6}; descriptions={7}; rows={8}; warnings={9}; maps={10}", r.Packages,r.MatchedPackages,r.MatchedFiles,r.ActiveSmx,r.DisabledSmx,r.Workshop,r.LocalVpk,r.Described,r.Items.Count,r.Warnings.Count,r.Items.Count(e=>e.Map));
            foreach(var line in r.Warnings.Take(15)) Console.WriteLine("NOTE " + line);
            foreach(var group in r.Items.GroupBy(x=>x.Source+" / "+x.Status)) Console.WriteLine(group.Key+": "+group.Count());
            foreach(var e in r.Items.Where(x=>x.Source=="创意工坊")) Console.WriteLine("VPK "+e.WorkshopId+" | "+e.Title+" | "+e.Status);
            Check(r.Packages == 109 && r.Described == 109 && r.Setup!=null && r.Setup.Items.Count==99, "local reference package snapshot");
            Check(r.ActiveSmx+r.DisabledSmx == r.PluginFiles.Count && r.Workshop == 40 && r.LocalVpk<=1, "local reference file counts");
            Check(r.Items.Count(e=>e.Path.EndsWith("8人大厅新版可单人开始.vpk",StringComparison.OrdinalIgnoreCase)) == r.LocalVpk, "no duplicate local lobby VPK");
            Check(r.Items.Where(e=>e.Source=="JSGME" && e.Deployed).All(e=>e.Status=="完全匹配" || e.Status=="已启用" || e.Status=="已停用"), "matched scope aligned with installed files");
            Check(!r.Items.Any(e=>e.Deployed && e.Title.Contains("Linux 版")), "Linux package not misclassified");
            Check(r.Items.Any(e=>e.WorkshopId=="241090600" && e.Status=="清单开启"),"workshop ID and list match");
            ui.Display(r, timer.Elapsed.TotalSeconds);
            var filter = ui.Get<ComboBox>("Scope"); var list=ui.Get<ListBox>("Items"); var query=ui.Get<TextBox>("Query");
            filter.SelectedIndex = 9;
            Check(list.Items.Count == r.ActiveSmx && list.Items.Cast<Entry>().All(x=>x.Status=="常规目录"), "WPF regular SMX and attribution");
            filter.SelectedIndex = 10;
            Check(list.Items.Count == r.DisabledSmx && list.Items.Cast<Entry>().All(x=>x.Status=="停用目录"), "WPF disabled SMX and attribution");
            if(r.DisabledSmx>0)Check(list.Items.Cast<Entry>().Any(x => x.Title == "mapchooser.smx" && x.Description.Contains("投票") && x.Original.Contains("插件平台")), "platform module help");
            filter.SelectedIndex = 1;
            Check(list.Items.Count == r.Items.Count(x=>x.Deployed && x.Source=="JSGME"),"WPF matched scope");
            filter.SelectedIndex=2;
            query.Text = "回血"; ui.Filter();
            Check(list.Items.Cast<Entry>().Any(e=>e.Files.Contains("l4d2_health_rewards.smx")), "Chinese synonym search");
            query.Text = "bots.smx"; ui.Filter();
            Check(list.Items.Cast<Entry>().Any(e=>e.Title.Contains("SuperVersus")), "SMX reverse search");
            query.Clear(); filter.SelectedIndex = 3; ui.Filter();
            Check(list.Items.Count==40,"WPF Workshop filter");
            int pictures=0;
            for(int i=0;i<list.Items.Count;i++) { list.SelectedIndex=i; if(ui.Get<Image>("Cover").Source!=null) pictures++; }
            Console.WriteLine("decoded covers: "+pictures);
            query.Text="241090600"; ui.Filter();
            Check(list.Items.Count == 1 && ui.Get<Button>("Steam").Visibility == Visibility.Visible, "workshop ID search and Steam button (not launched)");
            ui.Get<Button>("FilesTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(ui.Get<TextBox>("Files").Text.Contains("241090600.vpk"),"linked files tab");
            ui.Get<Button>("Reset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(filter.SelectedIndex==3 && list.Items.Count==40 && query.Text=="","reset filters within Workshop");
            ui.Get<Button>("NavLibrary").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(filter.SelectedIndex==0 && list.Items.Count==r.Items.Count,"return to all content");
            ui.Window.UpdateLayout();
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                var app = new Application();
                var ui = new Desktop();
                ui.Window.ShowInTaskbar = false; ui.Window.ShowActivated = false; ui.Window.Opacity = 0;
                ui.Window.Show(); ui.Window.UpdateLayout();
                Check(ui.Window.IsLoaded && ui.Get<Button>("Scan").IsEnabled,"WPF shell initialized");
                if (args.Length != 0)
                {
                    Fixtures(Path.GetFullPath(args[0]));
                    CampaignChecks.Run(ui,Path.GetFullPath(args[0]),Check);
                    VolumeChecks.Run(Path.GetFullPath(args[0]),Check);
                }
                if (args.Length == 2 && args[1] == "--local") Local(ui);
                ui.Window.Close();
                Console.WriteLine("done: " + checks); return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
