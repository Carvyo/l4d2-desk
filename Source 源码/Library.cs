using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace L4D2Desk
{
    internal sealed partial class Entry
    {
        public string Title = "", Category = "", Source = "", Status = "", Description = "", Evidence = "", Path = "", Files = "", Tags = "", Id = "";
        public bool Attention;
        public string WorkshopId = "", Picture = "", Author = "", Original = "", Origin = "";
        public bool Map, Deployed, Catalogued;
        internal bool OutsideLibrary;
        public string ActionName = "", BlockReason = "", AddonKey = "", Stamp = "", ImportId = "";
        public bool? Enabled;
        public string[] MapNames = new string[0];
        public string Name { get { return Title; } }
        public string Label { get { return Ui.T(Source) + "   /   " + (InCampaigns && !Map ? Ui.T("地图战役   ·   ")+MapKind : Ui.T(Category)); } }
        public string State => Ui.T(Status)+(Source=="JSGME" && Enabled.HasValue?(Enabled.Value?Ui.T(" · 开"):Ui.T(" · 关")):"");
        public bool Warn { get { return Attention; } }
        public bool Present { get { return Deployed; } }
        public string Glyph { get { return Map ? Ui.T("图") : Source == "创意工坊" ? Ui.T("坊") : Category == "配置" ? Ui.T("设") : Category == "平台" ? Ui.T("基") : Category == "插件" ? Ui.T("件") : Ui.T("包"); } }
        public bool Search(string[] keys)
        {
            foreach (var k in keys)
            {
                if (!ChaptersShown.Any(c=>c.Match(k)>0) && !new[] { Title, Category, Source, Status, Label, State, Description, Original, Author, Tags, Id, Path, Files, WorkshopId, Origin, Alias, Memo, AssetSearch, StateLabel }
                    .Any(x => x != null && x.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            }
            return true;
        }
    }

    internal sealed partial class ScanResult
    {
        public List<Entry> Items = new List<Entry>();
        // Alternate view of actual SMX files, not extra rows in the package overview.
        public List<Entry> PluginFiles = new List<Entry>();
        public Dictionary<string, List<Entry>> Matches = new Dictionary<string, List<Entry>>(StringComparer.OrdinalIgnoreCase);
        public List<string> Warnings = new List<string>();
        public int Packages, MatchedPackages, MatchedFiles, ActiveSmx, DisabledSmx;
        public int Workshop, Described, LocalVpk;
        // A removable, read-only source of package payloads. Keep it out of the game's
        // JSGME identity so local undo is independent of where the installer lives.
        internal string LibraryRequest="", PackageLibrary="", LibraryProblem="";
        internal int OutsidePackages, ShadowedPackages;
        internal string SourceRoot(Entry entry)=>entry.OutsideLibrary?PackageLibrary:LegacyFolder;
        internal bool MatchesSource(Entry entry)
        {
            string root=SourceRoot(entry),name=entry.Id;
            if(string.IsNullOrEmpty(root))return false;
            if(entry.OutsideLibrary&&Staging!=null)
            {
                name=Staging.PhysicalName(entry.Id);
                if(name==""||!Library.Ignore.Equals(root,Staging.Folder)||
                    !Library.Ignore.Equals(entry.Id,Staging.LogicalName(name)))return false;
            }
            return Library.Ignore.Equals(entry.Path,Path.Combine(root,name));
        }
        public string Root = "", ChecklistHash = "", ChecklistError = "", LegacyFolder = "", LegacyStamp = "";
    }

    internal static class Library
    {
#if VERIFICATION
        // Optional historical fixtures only. Never assume a developer's Steam path.
        public static string DefaultRoot
        {
            get
            {
                var path=Environment.GetEnvironmentVariable("L4D2_DESK_TEST_ROOT");
                if(!DeskIndex.Game(path))
                    throw new InvalidDataException("请为旧版实机样本测试指定 L4D2_DESK_TEST_ROOT。");
                return Path.GetFullPath(path).TrimEnd('\\');
            }
        }
#endif
        public static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;
        public static bool Plain(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            string full = Path.GetFullPath(path);
            if (!Regex.IsMatch(full, @"^[a-zA-Z]:\\") || full.IndexOf(':', 2) >= 0) return false;
            string p = Path.GetPathRoot(full);
            foreach (string part in full.Substring(p.Length).Split(new[] {'\\'},StringSplitOptions.RemoveEmptyEntries))
            {
                p = Path.Combine(p, part);
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        static readonly Encoding StrictUtf8=new UTF8Encoding(false,true);
        public static string Decode(byte[] bytes)=>DecodeRange(bytes,0,bytes.Length);
        internal static string DecodeRange(byte[] bytes,int start,int length)
        {
            if (length >= 2 && bytes[start] == 255 && bytes[start+1] == 254) return Encoding.Unicode.GetString(bytes,start+2,length-2);
            if (length >= 2 && bytes[start] == 254 && bytes[start+1] == 255) return Encoding.BigEndianUnicode.GetString(bytes,start+2,length-2);
            try
            {
                var value=StrictUtf8.GetString(bytes,start,length);
                return value.Length>0&&value[0]=='\uFEFF'?value.TrimStart('\uFEFF'):value;
            }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(bytes,start,length); }
        }
        public static string Clean(string text, int max)
        {
            var b = new StringBuilder(); bool blank = false;
            foreach (char c in text ?? "")
            {
                if (b.Length >= max) break;
                if (char.IsWhiteSpace(c)) { blank = true; continue; }
                if (char.IsControl(c) || (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')) continue;
                if (blank && b.Length != 0) b.Append(' ');
                blank = false; b.Append(c);
            }
            if (b.Length > 0 && char.IsHighSurrogate(b[b.Length - 1])) b.Length--;
            return b.ToString();
        }
        public static ScanResult Scan(string path, Action<string> progress, CancellationToken token, string packageLibrary="")
        {
            string input = (path ?? "").Trim().Trim('"').Replace('/','\\');
            if (!Regex.IsMatch(input, @"^[a-zA-Z]:\\") || input.IndexOf(':',2) >= 0)
                throw new InvalidDataException(Ui.T(@"请输入本地绝对路径，例如 D:\SteamLibrary\steamapps\common\Left 4 Dead 2"));
            string root = Path.GetFullPath(input).TrimEnd('\\');
            if (root.Length < 4 || new DriveInfo(root.Substring(0,3)).DriveType == DriveType.Network || !Plain(root) ||
                !Directory.Exists(Path.Combine(root, "left4dead2")) || !Plain(Path.Combine(root, "left4dead2")))
                throw new InvalidDataException(Ui.T("请选择本地游戏根目录（内含 left4dead2 子目录）。不扫描网络、符号链接或联接路径。"));
            var r = new ScanResult { Root = root, LibraryRequest = packageLibrary??"" };
            try { return ScanInto(r,progress,token); }
            catch { r.Dispose();throw; }
        }
        static ScanResult ScanInto(ScanResult r, Action<string> progress,CancellationToken token)
        {
            string root=r.Root;
            progress(Ui.T("读取 JSGME 与 SourceMod…"));
            LegacyScanner.Scan(root, r, progress, token);
            token.ThrowIfCancellationRequested();
            Catalog(r);
            PluginDetails.Describe(r);
            try { r.LegacyStamp = SafeFiles.Legacy(root, r.LegacyFolder); }
            catch (Exception ex) { r.Warnings.Add(Ui.T("旧管理器索引不可用，保持只读：") + ex.Message); }
            PluginRules.Annotate(r);
            progress(Ui.T("检查附加内容与战役…"));
            Addons.Scan(r, progress, token);
            CampaignSet.Index(r, token);
            Journal.Annotate(r);
            ContentActions.Annotate(r);
            progress(Ui.T("整理开关、资源覆盖与本地设置…"));
            DeskIndex.Finish(r, token);
            r.LaunchMaps=LaunchMap.Build(r,token);
            token.ThrowIfCancellationRequested();
            r.Items = r.Items.OrderByDescending(x => x.Deployed).ThenBy(x => x.Source == "JSGME" ? 0 : 1)
                .ThenBy(x => x.Category == "插件" ? 0 : 1).ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            return r;
        }
        private static void Catalog(ScanResult r)
        {
            var names = new Dictionary<string,string[]>(Ignore);
            using (var sr = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("LegacyCatalog.tsv"), Encoding.UTF8))
            {
                string s;
                while ((s = sr.ReadLine()) != null)
                {
                    var v = s.Split('\t');
                    if (v.Length == 4 && v[0].Length > 0 && !names.ContainsKey(v[0])) names.Add(v[0],v);
                }
            }
            foreach (var e in r.Items.Where(x => x.Source == "JSGME"))
            {
                string[] line;
                if (!names.TryGetValue(e.Id, out line))
                {
                    e.Description = Ui.T("此旧包还没有中文用途说明，请核对原包名与关联文件。");
                    e.Original = e.Id;
                    continue;
                }
                e.Original = e.Id;
                e.Tags += " " + e.Title + " " + line[3];
                e.Title = Ui.T(line[1]); e.Description = Ui.T(line[2]); e.Catalogued = true;
                e.Origin = Ui.T("用途根据旧包标签整理，非本次游戏加载结果。");
                r.Described++;
            }
        }
    }
}
