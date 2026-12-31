using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Runtime view data. A display label, favorite or preset never grants write access.
    internal sealed partial class Entry : System.ComponentModel.INotifyPropertyChanged
    {
        public string Alias { get; set; } = "";
        public string Memo { get; set; } = "";
        public bool Star { get; set; }
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        bool picked;
        public bool Picked
        {
            get=>picked;
            set { if(picked==value)return;picked=value;PropertyChanged?.Invoke(this,new System.ComponentModel.PropertyChangedEventArgs(nameof(Picked))); }
        }
        public string DisplayName => Alias.Length == 0 ? Title : Alias;
        public string ItemKey => AddonKey != "" ? "v:" + AddonKey : Module ? "m:" + PathName : Source + ":" + Id;
        public string PathName => System.IO.Path.GetFileName(Path);
        public bool Module => Path.EndsWith(".smx", StringComparison.OrdinalIgnoreCase);
        internal bool DependencyBlocked;
        internal string[] LegacyPayload = new string[0];
        internal string RemovalKey = "", RemovalReason = "", RemovalRecord = "";
        public bool Removable => RemovalKey!="";
        public bool Pickable => Removable || Switchable;
        internal string PickKey => Switchable ? SwitchKey : RemovalKey;
        public string SwitchKey { get; set; } = "";
        public bool Switchable => SwitchKey.Length != 0;
        public bool? SwitchState { get; set; }
        public string StateLabel => Ui.T(StateCode);
        string StateCode => RemovalRecord!=""?"已卸载":Module ? Status=="常规目录"?"常规目录":"停用目录" : Enabled.HasValue ? (Enabled.Value ? "已启用" : "已停用") :
            SwitchState.HasValue ? (SwitchState.Value ? "已启用" : "已停用") :
            ActionName == "安装旧包" || ActionName == "安装并启用" ? "可安装" :
            Status == "完全匹配" ? "已匹配" : Status == "旧库候选" ? "未安装" : Status;
        public string Tone => Attention || Status == "索引待核对" ? "warn" :
            StateCode == "已启用" || Status == "常规目录" ? "ok" :
            StateCode == "可安装" ? "add" : StateCode == "已匹配" ? "match" : "mute";
        public string HintLine => (Star ? "★  " : "") + (AddonKey != "" ?
            (InCampaigns ? (CampaignSet!=null && Map?Ui.T("地图主包  ·  "):"")+MapKind : Ui.T(Source)) + "  ·  " + Size :
            Module ? "SourceMod  ·  " + Size : Ui.T(Category) + "  ·  " + Ui.T(Source));
        public string Size => Bytes < 0 ? "—" : DeskIndex.Size(Bytes);
        public long Bytes = -1;
        public DateTime Modified;
        public string AssetSearch = "";
        public Vpk PackInfo;
        public AssetIndex Assets;
        public int Overlaps;
        public string FileKind => Module ? "SMX" : Map ? "MAP" : AddonKey.Length > 0 ? "VPK" :
            Category == "平台" ? "SYS" : Category == "配置" ? "CFG" : Category == "插件" ? "MOD" : "PKG";
        public override string ToString() => DisplayName;
    }

    internal sealed partial class ScanResult
    {
        internal int Indexed, IndexedChars;
        internal readonly List<string> Missing = new List<string>();
        internal readonly List<Finding> Findings = new List<Finding>();
        internal readonly Dictionary<string, Entry> Switches = new Dictionary<string, Entry>(Library.Ignore);
        internal readonly Dictionary<string, Entry> Choices = new Dictionary<string, Entry>(Library.Ignore);
        internal readonly List<Uninstall.Remnant> Remnants = new List<Uninstall.Remnant>();
        internal readonly List<ConfigFile> Configs = new List<ConfigFile>();
        internal Notebook Notes;
        internal List<Receipt> Activity = new List<Receipt>();
        internal string LockReason = "";
        internal bool PartialIndex;
    }

    internal static class DeskIndex
    {
        static readonly string[] SizeUnits={"B","KB","MB","GB","TB"};
        internal static string Size(long value)
        {
            double n = Math.Max(0,value);
            int i = 0;
            while (n >= 1024 && i < SizeUnits.Length-1) {n /= 1024; i++;}
            return n.ToString(i == 0 || n >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + SizeUnits[i];
        }
        internal static bool Game(string path)
        {
            try { return !string.IsNullOrEmpty(path) && Regex.IsMatch(path, @"^[a-zA-Z]:\\") &&
                new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Fixed &&
                File.Exists(Path.Combine(path,"left4dead2.exe")) && File.Exists(Path.Combine(path,@"left4dead2\gameinfo.txt")) &&
                Library.Plain(path) && Library.Plain(Path.Combine(path,"left4dead2")); }
            catch (Exception) { return false; }
        }

        // An arbitrary folder with a copy of the game is still useful for scanning. Only
        // an install registered in a Steam library is a target for session deployment.
        internal static bool MatchesManifest(string manifest)
        {
            if(!File.Exists(manifest))return false;
            string text=Library.Decode(Read(manifest,1024*1024));
            return Regex.IsMatch(text,@"(?im)^\s*""appid""\s*""550""\s*$") &&
                Regex.IsMatch(text,@"(?im)^\s*""installdir""\s*""Left 4 Dead 2""\s*$");
        }
        internal static string Locate()
        {
            var candidates = new List<string>();
            try
            {
                string steam = (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath","") as string ?? "").Replace('/','\\');
                if (steam.Length > 0)
                {
                    candidates.Add(steam);
                    string vdf = Path.Combine(steam,@"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf))
                    {
                        string text = Library.Decode(Read(vdf,1024*1024));
                        foreach (Match m in Regex.Matches(text, @"(?im)^\s*""path""\s*""([^""\r\n]+)"""))
                            candidates.Add(m.Groups[1].Value.Replace(@"\\",@"\").Replace('/','\\'));
                    }
                }
            }
            catch (Exception) { /* Manual directory selection remains available. */ }
            foreach (string lib in candidates.Distinct(Library.Ignore))
            {
                try
                {
                    if (!Regex.IsMatch(lib,@"^[A-Za-z]:\\") || lib.IndexOf(':',2)>=0) continue;
                    string game = Path.GetFullPath(Path.Combine(lib,@"steamapps\common\Left 4 Dead 2"));
                    if (Game(game) && MatchesManifest(Path.Combine(lib,@"steamapps\appmanifest_550.acf")))
                        return char.ToUpperInvariant(game[0])+game.Substring(1);
                }
                catch (Exception) { }
            }
            return "";
        }

        internal static void Finish(ScanResult scan, CancellationToken token)
        {
            try
            {
                scan.Activity = Journal.History(scan.Root);
                if (scan.Activity.Any(t=>t.Pending)) scan.LockReason = Ui.T("上次操作未完成，请先打开备份与撤销。");
            }
            catch (Exception ex)
            {
                // A readable newest receipt does not prove the remaining history can be restored.
                scan.LockReason=Ui.T("备份记录暂不可用，请保留原文件并检查。")+Ui.Gap+ex.Message;
                scan.Warnings.Add(scan.LockReason);
            }
            try { scan.Notes=Notebook.ReadFrom(scan.Root); }
            catch (Exception ex)
            {
                scan.Notes=new Notebook{ReadOnly=true};
                scan.Warnings.Add(Ui.T("个人设置或备份不可用，保留原文件。")+Ui.Gap+ex.Message);
            }
            PluginSetup.Analyze(scan,token);
            foreach (var e in scan.Items.Concat(scan.PluginFiles).Distinct())
            {
                token.ThrowIfCancellationRequested();
                scan.Notes.ApplyLabel(e);
                try
                {
                    if (File.Exists(e.Path) && Library.Plain(e.Path))
                    {
                        var fi = new FileInfo(e.Path);
                        // Addons.Scan already counted every verified external volume.
                        if(e.PackInfo?.SeparateVolumes!=true || e.PackInfo.VolumeStamps.Count!=e.PackInfo.Volumes.Count)
                            e.Bytes=fi.Length;
                        e.Modified=fi.LastWriteTime;
                    }
                    else if (e.AddonKey == "" && !e.Module && Directory.Exists(e.Path) && Library.Plain(e.Path))
                        e.Modified = Directory.GetLastWriteTime(e.Path);
                }
                catch (Exception) { /* Decorative metadata is optional. */ }
            }
            foreach (Entry e in scan.Items)
            {
                string key = "";
                bool on = false;
                if(e.Module && e.ImportId!="" && e.ActionName!="")
                {
                    key="s:"+e.PathName+"#"+e.Stamp;
                    on=e.ActionName=="停用插件";
                }
                else if (e.AddonKey != "" && e.Enabled.HasValue && (e.ActionName != "" || BatchChanges.DependencyOnly(e)))
                {
                    key = "v:" + e.AddonKey;
                    on = e.Enabled.Value;
                }
                else if (e.AddonKey == "" && (e.ActionName == "停用插件" || e.ActionName == "恢复插件"))
                {
                    key = "p:" + e.Id;
                    on = e.ActionName == "停用插件";
                }
                if (key.Length == 0) continue;
                if (scan.Switches.ContainsKey(key)) throw new InvalidDataException(Ui.T("内容标识重复，无法确定开关归属。"));
                scan.Switches.Add(key,e);
                e.SwitchKey=key; e.SwitchState=on;
            }
            foreach (Entry file in scan.PluginFiles)
            {
                List<Entry> parents;
                if (file.ActionName == "" || !scan.Matches.TryGetValue(file.Id,out parents) || parents.Count != 1) continue;
                file.SwitchKey=parents[0].SwitchKey;
                file.SwitchState=parents[0].SwitchState;
            }
            Uninstall.Scan(scan,token);
            ConfigFile.Scan(scan,token);
            Diagnostics.Build(scan,token);
            scan.Outputs=GeneratedFiles.Build(scan,token);
        }
    }
}
