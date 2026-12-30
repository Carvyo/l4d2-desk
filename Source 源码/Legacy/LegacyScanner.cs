using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace L4D2Desk
{
    internal static partial class LegacyScanner
    {
        private const string Sm = @"left4dead2\addons\sourcemod\";
        private const string Plugins = Sm + @"plugins\";
        private const StringComparison CI = StringComparison.OrdinalIgnoreCase;
        private static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;
        private static readonly char[] BadChars = Path.GetInvalidFileNameChars();
        private static readonly Regex Device = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly HashSet<string> ContentTypes = new HashSet<string>(
            (".smx .sp .inc .dll .so .cfg .ini .vdf .txt .nut .vpk .jpg .jpeg .png .bsp .nav .vmt .vtf " +
             ".mdl .vvd .vtx .phy .wav .mp3 .res .pcf .zip .rar .bak").Split(' '), Ignore);
        private static readonly HashSet<string> ExcludedDirs = new HashSet<string>(
            "logs log saves save userdata screenshots demos chat chats credentials passwords cookies cache backups workshop".Split(' '), Ignore);

        public static void Scan(string root, ScanResult result, Action<string> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            root = (root ?? "").Replace('/', '\\').TrimEnd('\\');
            try
            {
                if (!Regex.IsMatch(root, @"^[A-Za-z]:\\") || new DriveInfo(root.Substring(0, 3)).DriveType == DriveType.Network)
                    throw new IOException(Ui.T("需要本地游戏根目录"));
                Check(Path.Combine(root, "left4dead2"), true);
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                result.Warnings.Add(Ui.T("无法安全访问游戏目录：") + ex.Message);
                return;
            }
            var scan = new Session(root, result, progress, token);
            try { scan.Packages(); }
            catch (Exception ex) when (Recoverable(ex)) { result.Warnings.Add(Ui.T("旧库读取中断：") + ex.Message); }
            if(!string.IsNullOrWhiteSpace(result.LibraryRequest))
            {
                try { scan.OutsidePackages(); }
                catch(Exception ex) when(Recoverable(ex) || ex is InvalidDataException)
                {
                    result.Dispose();
                    result.LibraryProblem=Library.Clean(ex.Message,160);
                    result.Warnings.Add(Ui.T("外部插件库不可用。")+result.LibraryProblem);
                }
            }
            scan.PluginsOnDisk();
        }

        internal static string OutsidePath(string value,string root,bool? directory=true)
        {
            string input=(value??"").Trim().Trim('"').Replace('/','\\');
            if(!Regex.IsMatch(input,@"^[a-zA-Z]:\\") || input.IndexOf(':',2)>=0 ||
                new DriveInfo(input.Substring(0,3)).DriveType!=DriveType.Fixed)
                throw new IOException(Ui.T("请选择本机固定磁盘上的插件库文件夹。"));
            string folder=Path.GetFullPath(input).TrimEnd('\\');
            if(folder.Length<4 || (folder+"\\").StartsWith(root+"\\",CI) || (root+"\\").StartsWith(folder+"\\",CI))
                throw new IOException(Ui.T("外部库需与游戏目录分开。游戏内的 JS-MODS 已自动扫描。"));
            Check(folder,directory);
            return folder;
        }

        private static bool Recoverable(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException ||
                   ex is ArgumentException || ex is NotSupportedException || ex is CryptographicException;
        }

        private static bool Missing(Exception ex)
        {
            return ex is FileNotFoundException || ex is DirectoryNotFoundException;
        }

        private static bool Component(string s)
        {
            return !string.IsNullOrEmpty(s) && s.IndexOfAny(BadChars) < 0 && !s.EndsWith(".", CI) &&
                   !s.EndsWith(" ", CI) && !Device.IsMatch(s);
        }

        // Check from the volume down, never probing a descendant through a known junction.
        // All callers construct paths from checked directory entries, not from manifest paths.
        private static void Check(string path, bool? directory)
        {
            string current = path.Substring(0, 3);
            foreach (string part in path.Substring(3).Split('\\'))
            {
                if (!Component(part)) throw new IOException(Ui.T("不安全的路径分段"));
                current = Path.Combine(current, part);
                FileAttributes a = File.GetAttributes(current);
                if ((a & FileAttributes.ReparsePoint) != 0) throw new IOException(Ui.T("跳过重解析点：") + current);
                bool isFolder=(a & FileAttributes.Directory)!=0;
                if (current.Length<path.Length?!isFolder:directory.HasValue && isFolder!=directory.Value)
                    throw new IOException(Ui.T("文件与目录类型不符：") + current);
            }
        }

        private static bool IsPlugin(string relative)
        {
            return relative.StartsWith(Plugins, CI) && relative.EndsWith(".smx", CI);
        }

        private static bool Disabled(string relative)
        {
            return relative.IndexOf(@"\disabled\", CI) >= 0;
        }

        // Hash only package payloads, never arbitrary paths taken from the index/logs.
        // SQL initializers are distributed templates, not the live SourceMod databases.
        private static bool Payload(string relative)
        {
            string file = Path.GetFileName(relative);
            if (Regex.IsMatch(file, @"(password|credential|secret|apikey|access_token|^config\.cfg$|^chat[_.-].*\.txt$|^chat\.txt$|^loginusers\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            // The Windows platform also ships this source-code sample outside the SQL template folder.
            if (Ignore.Equals(relative, Sm + @"scripting\testsuite\sqltest.sql")) return true;
            if (relative.StartsWith(Sm + @"configs\sql-init-scripts\", CI))
                return file.EndsWith(".sql", CI) || file.EndsWith(".sq3", CI);
            if (relative.StartsWith(Sm + @"data\", CI))
                return file.EndsWith(".cfg", CI) && Ignore.Equals(Path.GetDirectoryName(relative), Sm + "data");
            if (relative.StartsWith(Sm + @"configs\geoip\", CI)) return file.EndsWith(".mmdb", CI);
            if (relative.StartsWith(Sm + @"scripting\", CI) && Regex.IsMatch(file, @"^(?:compile\.(?:exe|sh)|spcomp(?:64)?(?:\.exe)?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
            return ContentTypes.Contains(Path.GetExtension(file));
        }

        static string ReadLegacy(string path)
        {
            Check(path, false);
            using (var input = new BinaryReader(File.OpenRead(path)))
            {
                if (input.BaseStream.Length > 4 * 1024 * 1024) throw new IOException(Ui.T("旧索引或日志过大"));
                byte[] bytes = input.ReadBytes((int)input.BaseStream.Length);
                if (bytes.Length >= 2 && bytes[0] == 255 && bytes[1] == 254) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
                if (bytes.Length >= 2 && bytes[0] == 254 && bytes[1] == 255) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
                try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
                catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(bytes); }
            }
        }
        static Dictionary<string,string> ParseSection(string text,string section)
        {
            var values = new Dictionary<string, string>(Ignore);
            if (text == null) return values;
            bool inside = false;
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.StartsWith("[", CI) && line.EndsWith("]", CI)) inside = Ignore.Equals(line, section);
                    else if (inside && !line.StartsWith(";", CI) && !line.StartsWith("#", CI))
                    {
                        int i = Ignore.Equals(section,"[MODS]") ? line.LastIndexOf('=') : line.IndexOf('=');
                        if (i > 0) values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
            }
            return values;
        }

        private sealed class Session
        {
            private readonly string root;
            private readonly ScanResult result;
            private readonly Action<string> progress;
            private readonly CancellationToken token;
            private readonly HashSet<string> fullPaths = new HashSet<string>(Ignore);
            private readonly byte[] buffer = new byte[128 * 1024];

            internal Session(string root, ScanResult result, Action<string> progress, CancellationToken token)
            {
                this.root = root;
                this.result = result;
                this.progress = progress;
                this.token = token;
            }

            private void Warn(string path, Exception ex)
            {
                result.Warnings.Add(Ui.T("未能核对 ") + path + Ui.T("：") + ex.Message);
            }

            private string Text(string path)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    return ReadLegacy(path);
                }
                catch (Exception ex) when (Missing(ex)) { return null; }
                catch (Exception ex) when (Recoverable(ex)) { Warn(path, ex); return null; }
            }

            private Dictionary<string, string> Section(string folder, string section)
            {
                return ParseSection(Text(Path.Combine(folder, "JSGME.ini")),section);
            }

            private string LibraryFolder()
            {
                string name;
                bool configured = Section(root, "[MODS FOLDER]").TryGetValue("Name", out name);
                foreach (string candidate in configured ? new[] { name.Trim('"') } : new[] { "JS-MODS", "MODS" })
                {
                    if (!Component(candidate) || ExcludedDirs.Contains(candidate) || Ignore.Equals(candidate, "left4dead2"))
                        throw new IOException(Ui.T("旧库位置必须是游戏根目录内独立的一级子目录"));
                    string path = Path.Combine(root, candidate);
                    try { Check(path, true); return path; }
                    catch (Exception ex) when (!configured && Missing(ex)) { }
                }
                return null;
            }

            internal void Packages()
            {
                string folder = LibraryFolder();
                if (folder == null) return;
                result.LegacyFolder = folder;
                if(string.IsNullOrWhiteSpace(result.LibraryRequest))NoteManager(result,root);
                var index = Section(folder, "[MODS]");
                var packages = new DirectoryInfo(folder).GetDirectories().Where(d => !d.Name.StartsWith("!", CI)).OrderBy(d => d.Name, Ignore).ToArray();
                int number = 0;
                foreach (DirectoryInfo dir in packages)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke(Ui.T("旧库核对  ") + (++number) + " / " + packages.Length + "  ·  " + dir.Name);
                    try
                    {
                        if (!Component(dir.Name) || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                            throw new IOException(Ui.T("跳过链接或异常目录名"));
                        string value;
                        int order;
                        string serial = index.TryGetValue(dir.Name, out value) && int.TryParse(value, out order) ? order.ToString() : null;
                        string log = Text(Path.Combine(folder, "!INSTLOGS", dir.Name + " install.log"));
                        Package(dir, serial, log);
                    }
                    catch (Exception ex) when (Recoverable(ex)) { Warn(dir.FullName, ex); }
                }
            }

            // Staged archive folders can be shortened to keep every path within
            // Windows limits. Only the name recorded for this scan can own a package.
            private string ExternalName(DirectoryInfo dir)=>result.Staging?.LogicalName(dir.Name)??dir.Name;
            private static bool ValidPackageName(string name)=>
                Component(name)&&!name.StartsWith("!",CI)&&!ExcludedDirs.Contains(name);
            private string SourceLabel(DirectoryInfo dir,string name)=>
                result.Staging==null?dir.FullName:result.LibraryRequest+"  /  "+name;

            // An alternate installation source never supplies live JSGME index/log data.
            // Only examine immediate package folders containing a game addon layout, and
            // leave any locally managed package, including its recorded state, in charge.
            internal void OutsidePackages()
            {
                string selected=ResolveSource(result,progress,token);
                var local=new HashSet<string>(result.Items.Where(x=>x.Source=="JSGME").Select(x=>x.Id),Ignore);
                if(result.LegacyFolder!="")
                    local.UnionWith(Section(result.LegacyFolder,"[MODS]").Keys);
                var found=new List<DirectoryInfo>();
                bool library=result.Staging==null&&result.OnlyPackage==""&&DeclaredLibrary(new DirectoryInfo(selected),root);
                var candidates=result.OnlyPackage==""?new DirectoryInfo(selected).EnumerateDirectories():
                    new[]{new DirectoryInfo(Path.Combine(selected,result.OnlyPackage))};
                foreach(var dir in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    string name=ExternalName(dir);
                    if(!ValidPackageName(dir.Name)||!ValidPackageName(name)||
                        (result.Staging!=null&&result.Staging.PhysicalName(name)!=dir.Name)||
                        (dir.Attributes & FileAttributes.ReparsePoint)!=0)continue;
                    try
                    {
                        if(!PackageAt(dir.FullName)&&(!library||
                            !FolderAt(Path.Combine(dir.FullName,@"left4dead2\cfg"))&&
                            !FolderAt(Path.Combine(dir.FullName,@"left4dead2\scripts"))))continue;
                        if(local.Contains(name) || result.LegacyFolder!="" &&
                            (SafeFiles.Exists(Path.Combine(result.LegacyFolder,name)) ||
                             Text(Path.Combine(result.LegacyFolder,"!INSTLOGS",name+" install.log"))!=null))
                        { result.ShadowedPackages++;continue; }
                        found.Add(dir);
                        if(found.Count>1024)throw new InvalidDataException(Ui.T("一次最多选择含 1024 个插件包的目录。"));
                    }
                    catch(Exception ex) when(Missing(ex)){}
                    catch(Exception ex) when(Recoverable(ex)){Warn(SourceLabel(dir,name),ex);}
                }
                if(found.Count==0 && result.ShadowedPackages==0)
                    throw new IOException(Ui.T("未找到插件包。请选择整合包、JS-MODS、插件目录或其中的 left4dead2。"));
                result.PackageLibrary=selected;
                int processed=0;
                foreach(var dir in found.OrderByDescending(x=>Ignore.Equals(ExternalName(x),result.SelectedPackage)).ThenBy(ExternalName,Ignore))
                {
                    token.ThrowIfCancellationRequested();
                    string name=ExternalName(dir);
                    progress?.Invoke(Ui.T("核对外部插件库  ")+(++processed)+" / "+found.Count+"  ·  "+name);
                    try { Package(dir,null,null,true); }
                    catch(Exception ex) when(Recoverable(ex)){Warn(SourceLabel(dir,name),ex);}
                    // An explicitly chosen unsupported package must not silently
                    // turn into another selectable item from the same library.
                    if(Ignore.Equals(name,result.SelectedPackage)&&result.OutsidePackages==0)break;
                }
                if(result.OutsidePackages==0 && (result.ShadowedPackages==0||result.UnsupportedPackages>0))
                    throw new IOException(result.UnsupportedPackages>0?
                        string.Join("  /  ",result.SkippedPackages.Take(3).Select(s=>s.Replace("\n","  ·  "))):
                        Ui.T("此处没有识别出可用的 Windows 安装包，请检查插件库层级。"));
            }

            // Only enumerate package trees and the actual plugins directory. Entries skipped
            // during enumeration must not turn a partially readable package into a full match.
            private List<string> Tree(string start, bool package, List<string> skipped)
            {
                var files = new List<string>();
                var pending = new Stack<string>();
                pending.Push(start);
                while (pending.Count != 0)
                {
                    token.ThrowIfCancellationRequested();
                    string folder = pending.Pop();
                    try
                    {
                        Check(folder, true);
                        foreach (FileSystemInfo item in new DirectoryInfo(folder).GetFileSystemInfos())
                        {
                            token.ThrowIfCancellationRequested();
                            string rel = item.FullName.Substring(start.Length + 1);
                            if (!Component(item.Name) || (item.Attributes & FileAttributes.ReparsePoint) != 0)
                            {
                                skipped.Add(rel + Ui.T("  ·  已跳过链接或异常路径"));
                                result.Warnings.Add(Ui.T("已跳过链接或异常路径：") + item.FullName);
                                continue;
                            }
                            if (item is DirectoryInfo)
                            {
                                if (ExcludedDirs.Contains(item.Name) || (package && folder == start && !Ignore.Equals(item.Name, "left4dead2")))
                                {
                                    // Stock packages may contain empty logs directories.
                                    if (package && Directory.EnumerateFileSystemEntries(item.FullName).Any()) skipped.Add(rel + Ui.T(@"\  ·  范围外，未核验"));
                                    continue;
                                }
                                pending.Push(item.FullName);
                            }
                            else if (package || item.Name.EndsWith(".smx", CI)) files.Add(rel);
                        }
                    }
                    catch (Exception ex) when (Recoverable(ex))
                    {
                        if (!package && folder == start && Missing(ex)) break;
                        skipped.Add((folder == start ? "." : folder.Substring(start.Length + 1)) + Ui.T("  ·  目录未能读取"));
                        Warn(folder, ex);
                    }
                }
                files.Sort(Ignore);
                return files;
            }

            private byte[] Digest(Stream file)
            {
                using (var sha = SHA256.Create())
                {
                    int count;
                    while ((count = file.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer, 0, count, buffer, 0);
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    return sha.Hash;
                }
            }

            private enum Match { Equal, Different, Absent, Unknown }

            private Match Compare(string package, string rel)
            {
                if (!Regex.IsMatch(rel, @"^left4dead2\\(?:addons|cfg|scripts|maps|materials|models|sound|particles|resource)\\", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase) || !Payload(rel))
                    return Match.Unknown;
                string target = Path.Combine(root, rel);
                string source = Path.Combine(package, rel);
                try
                {
                    try { Check(target, false); }
                    catch (Exception ex) when (Missing(ex)) { return Match.Absent; }
                    Check(source, false);
                    using (var a = File.OpenRead(source))
                    using (var b = File.OpenRead(target))
                    {
                        return a.Length == b.Length && Digest(a).SequenceEqual(Digest(b)) ? Match.Equal : Match.Different;
                    }
                }
                catch (Exception ex) when (Recoverable(ex)) { Warn(rel, ex); return Match.Unknown; }
            }

            private void Package(DirectoryInfo dir, string serial, string log, bool outside=false)
            {
                var lines = new List<string>();
                var files = Tree(dir.FullName, true, lines);
                int unknown = lines.Count, absent = 0, different = 0, regular = 0, disabled = 0;
                string name = outside?ExternalName(dir):dir.Name;
                var paths = new HashSet<string>(files, Ignore);
                bool win = paths.Contains(Sm + @"bin\sourcemod_mm.dll") || paths.Contains(@"left4dead2\addons\metamod\bin\server.dll");
                bool unix = paths.Contains(Sm + @"bin\sourcemod_mm.so") || paths.Contains(@"left4dead2\addons\metamod\bin\server.so");
                bool platform = win || unix || name.IndexOf("插件平台", CI) >= 0;
                bool history = !win && (unix || (platform && name.IndexOf("linux", CI) >= 0));
                var logged = new HashSet<string>(Ignore);
                using (var reader = new StringReader(log ?? ""))
                {
                    string s;
                    while ((s = reader.ReadLine()) != null)
                    {
                        s = s.Trim().Replace('/', '\\');
                        if (s.StartsWith(@"left4dead2\", CI) && !s.EndsWith("\\", CI)) logged.Add(s);
                    }
                }
                int logHits = logged.Count(paths.Contains);
                var same = new List<string>();
                string vpk = null;
                foreach (string rel in files)
                {
                    token.ThrowIfCancellationRequested();
                    string state;
                    switch (Compare(dir.FullName, rel))
                    {
                        case Match.Equal:
                            same.Add(rel);
                            state = Ui.T("一致");
                            if (!history && IsPlugin(rel))
                            {
                                if (Disabled(rel)) { disabled++; state += Ui.T(" · 停用目录"); }
                                else { regular++; state += Ui.T(" · 常规目录"); }
                            }
                            if (!history && vpk == null && rel.EndsWith(".vpk", CI) && Ignore.Equals(Path.GetDirectoryName(rel), @"left4dead2\addons"))
                                vpk = Path.Combine(root, rel);
                            break;
                        case Match.Absent: absent++; state = Ui.T("目标缺失"); break;
                        case Match.Different: different++; state = Ui.T("内容不同"); break;
                        default: unknown++; state = Ui.T("未核验"); break;
                    }
                    lines.Add(rel + "  ·  " + state);
                }
                bool independent=false;
                if(outside)
                {
                    if(files.Any(f=>f.EndsWith(".vpk",CI)))
                    {
                        result.SkippedPackages.Add(ScanResult.ExplainSkipped(name,files));
                        return;
                    }
                    if(!PluginCatalog.ById.ContainsKey(name))
                    {
                        var payload=new HashSet<string>(files.Where(f=>!PluginCatalog.Ignored(f)),Ignore);
                        independent=lines.Count==files.Count && PluginCatalog.IndependentModule(name,files)!=null;
                        if(!independent&&!PluginCatalog.All.Any(p=>p.Files.Count==payload.Count && payload.SetEquals(p.Files.Keys)))
                        {
                            result.SkippedPackages.Add(ScanResult.ExplainSkipped(name,files));
                            return;
                        }
                    }
                }
                bool recorded = serial != null || log != null;
                bool full = !history && unknown == 0 && files.Count > 0 && same.Count == files.Count;
                if (full)
                {
                    result.MatchedPackages++;
                    foreach (string path in same) if (fullPaths.Add(path)) result.MatchedFiles++;
                }
                string category = platform ? "平台" : files.Any(f => f.EndsWith(".vpk", CI)) ? "本地模组" :
                    files.Any(f => f.StartsWith(Sm, CI) || f.EndsWith(".dll", CI) || f.EndsWith(".so", CI)) ? "插件" :
                    files.Any(f => f.EndsWith(".cfg", CI)) ? "配置" : "其他";
                string status = history ? "Linux 历史线索" : full ? "完全匹配" : same.Count > 0 ? "部分匹配" :
                    unknown > 0 || files.Count == 0 ? "未能核验" : different > 0 ? "内容不同" : recorded ? "记录待核对" : "旧库候选";
                string evidence = Ui.T("JSGME 旧包：") + name + "\n[MODS] " + (serial == null ? Ui.T("未见有效序号") : Ui.T("序号 ") + serial) +
                    "  ·  " + (log == null ? Ui.T("未见可读安装日志") : Ui.T("安装日志与包内路径相符 ") + logHits + " / " + logged.Count + Ui.T(" 条")) +
                    Ui.T("\n同路径、长度及 SHA-256 一致 ") + same.Count + " / " + lines.Count + Ui.T(" 项") +
                    Ui.T("  ·  缺少 ") + absent + Ui.T("  ·  不同 ") + different + Ui.T("  ·  未核验 ") + unknown + Ui.T("。");
                if(outside)evidence=Ui.T("外部插件库  ·  ")+SourceLabel(dir,name)+Ui.T("\n同路径、长度及 SHA-256 一致 ")+same.Count+" / "+lines.Count+Ui.T(" 项")+
                    Ui.T("  ·  缺少 ")+absent+Ui.T("  ·  不同 ")+different+Ui.T("  ·  未核验 ")+unknown+Ui.T("。");
                if (regular + disabled > 0) evidence += Ui.T("\n匹配 SMX：常规目录 ") + regular + Ui.T("，停用目录 ") + disabled + Ui.T("。");
                evidence += history ? Ui.T("\nLinux 平台发行记录仅作历史线索，不计入当前 Windows 平台或插件归属。") : Ui.T("\n文件一致不代表已在游戏中加载。");
                result.Items.Add(new Entry
                {
                    // A standalone source does not own the game copy. Keep that copy
                    // visible to the import journal, including after it is disabled.
                    Title = name, Category = category, Source = independent?"外部文件":"JSGME", Status = status, Id = name, OutsideLibrary=outside,
                    Description = (outside?Ui.T("来自外部插件库  ·  "):Ui.T("来自 JSGME 旧库：")) + name, Evidence = evidence, Path = vpk ?? dir.FullName,
                    Files = string.Join("\n", lines), Tags = name + " " + string.Join(" ", files.Select(f => Path.GetFileName(f)).Distinct(Ignore)),
                    Deployed = full, LegacyPayload = files.ToArray(), LegacyRecorded=recorded, LegacyIncomplete=lines.Count!=files.Count,
                    Attention = !history && ((!full && (recorded || same.Count > 0 || unknown > 0 || files.Count == 0)) ||
                                             (log != null && (logHits != logged.Count || logHits != files.Count)))
                });
                var owner = result.Items[result.Items.Count - 1];
                if (!history&&!independent)
                {
                    foreach (var rel in same.Where(IsPlugin))
                    {
                        List<Entry> owners;
                        if (!result.Matches.TryGetValue(rel, out owners))
                            result.Matches[rel] = owners = new List<Entry>();
                        owners.Add(owner);
                    }
                }
                if(outside)result.OutsidePackages++;
                result.Packages++;
            }

            internal void PluginsOnDisk()
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke(Ui.T("反查 SourceMod 常规与停用目录…"));
                string start = Path.Combine(root, Plugins.TrimEnd('\\'));
                foreach (string name in Tree(start, false, new List<string>()))
                {
                    token.ThrowIfCancellationRequested();
                    string rel = Plugins + name;
                    bool disabled = Disabled(rel);
                    if (disabled) result.DisabledSmx++; else result.ActiveSmx++;
                    string state = disabled ? "停用目录" : "常规目录";
                    var file = new Entry
                    {
                        Title = Path.GetFileName(name), Category = "插件", Source = "本地", Status = state,
                        Description = Ui.T("SourceMod 插件，旧包归属待确认。"), Id = rel, Path = Path.Combine(root, rel),
                        Files = rel + "  ·  " + Ui.T(state), Tags = name + " SourceMod SMX", Deployed = true, Attention = true,
                        Evidence = Ui.T("未在可核验的 Windows 旧包中找到同路径、同内容的文件。目录位置不代表实际加载状态。")
                    };
                    result.PluginFiles.Add(file);
                    if (!result.Matches.ContainsKey(rel)) result.Items.Add(file);
                }
            }
        }
    }
}
