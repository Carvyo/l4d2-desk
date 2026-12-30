using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace L4D2Desk
{
    internal static class SafeFiles
    {
        public const string AdminList = AddonsDir + @"sourcemod\configs\admins_simple.ini";
        public const string Checklist = @"left4dead2\addonlist.txt";
        public const string AddonsDir = @"left4dead2\addons\";
        public const string PluginDir = AddonsDir + @"sourcemod\plugins\";
        static readonly Regex Bad = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$|(?:COM|LPT)[0-9¹²³]) *(\.|$)|[\x00-\x1f\u202a-\u202e\u2066-\u2069]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Allowed = new Regex(@"\Aleft4dead2\\(?:addons\\(?:[^\\]+\.vpk|sourcemod\\(?:plugins\\(?:disabled\\)?[^\\]+\.smx|scripting\\(?:[^\\]+\.sp|include\\[^\\]+\.inc)|(?:gamedata|translations(?:\\chi)?)\\[^\\]+\.txt))|cfg\\sourcemod\\[^\\]+\.cfg)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        public static void Assert(bool ok,string message) { if(!ok) throw new InvalidDataException(message); }
        public static void Leaf(string s)
        {
            Assert(!string.IsNullOrWhiteSpace(s) && s.Trim()==s && !s.EndsWith(".") && s.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Bad.IsMatch(s),Ui.T("不支持的文件名或路径：")+s);
        }
        public static void Dir(string p)
        {
            Assert(Directory.Exists(p) && Library.Plain(p) && new DriveInfo(Path.GetPathRoot(p)).DriveType==DriveType.Fixed,Ui.T("目录不存在、位于非固定磁盘或包含链接：")+p);
        }
        public static string Target(string root, string relative)
        {
            Assert(relative!=null && (relative==Checklist || Library.Ignore.Equals(relative, AddonsDir+@"sourcemod\data\map_changer.cfg") || Allowed.IsMatch(relative)), Ui.T("目标超出可管理范围：")+relative);
            return Inside(root,relative);
        }
        // The extra destinations never become valid import, toggle or generic config targets.
        internal static string Destination(string root,string key,string kind)
        {
            if(kind=="retire")
            {
                Assert(PluginSetup.MayRetire(key),Ui.T("不能移除共享平台或未登记的文件。"));
                return Inside(root,key);
            }
            if(kind=="activate")return PluginCatalog.SideLocation(root,key);
            if(kind=="bundle")return PluginCatalog.Location(root,key);
            if(kind!="admins" && kind!="erase")return Target(root,key);
            Assert(kind=="admins"?key==AdminList:Uninstall.Allowed(key),Ui.T("超出本次操作可管理的位置。"));
            return Inside(root,key);
        }
        static string Inside(string root,string relative)
        {
            foreach(var s in relative.Split('\\')) Leaf(s);
            var p=Path.Combine(root,relative);
            Assert(Path.GetFullPath(p)==p && p.Length<255,Ui.T("目标路径异常或过长。"));
            Dir(Path.GetDirectoryName(p));
            return p;
        }
        public static bool Exists(string p)
        {
            try { var attr=File.GetAttributes(p); Assert((attr&FileAttributes.ReparsePoint)==0,Ui.T("拒绝访问链接：")+p); return true; }
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }
        public static void Regular(string p)
        {
            Assert(p!=null && Regex.IsMatch(p,@"^[a-zA-Z]:\\") && p.IndexOf(':',2)<0 && Path.GetFullPath(p)==p && new DriveInfo(Path.GetPathRoot(p)).DriveType==DriveType.Fixed && Library.Plain(p) && File.Exists(p),Ui.T("不是可访问的本地普通文件：")+p);
            Leaf(Path.GetFileName(p));
        }
        public static string Hash(byte[] bytes) {using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","");}
        public static string Hash(string p)
        {
            Regular(p);
            using(var f=File.OpenRead(p)) using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-","");
        }
        public static string Optional(string p) { return Exists(p)?Hash(p):"-"; }
        public static string Stamp(string p) { Regular(p);var f=new FileInfo(p);return f.Length+":"+f.LastWriteTimeUtc.Ticks; }
        public static byte[] Read(string p, int cap=4194304)
        {
            Regular(p);
            using(var reader=new BinaryReader(File.OpenRead(p)))
            {
                Assert(reader.BaseStream.Length<=cap,Ui.T("文件超过读取限制：")+p);
                return reader.ReadBytes((int)reader.BaseStream.Length);
            }
        }
        public static string Legacy(string root, string lib)
        {
            string a=Optional(Path.Combine(root,"JSGME.ini"));
            if(!string.IsNullOrEmpty(lib)) {Dir(lib);a+="|"+Optional(Path.Combine(lib,"JSGME.ini"));}
            return a;
        }
        public static void Expect(string p,string expected)
        {
            Assert(Optional(p)==expected,Ui.T("文件已变化或目标被占用，请重新扫描。未强制覆盖：")+p);
        }
    }

    internal sealed class Change
    {
        internal string Kind, From="", To, Before, After, Source="", Origin="";
        internal byte[] Bytes;
        internal long Size;
        internal bool Import => Kind=="plugin" || Kind=="activate";
        internal bool Addition => Kind=="add" || Import || Kind=="bundle";
        internal bool Updating => Kind=="list" || Kind=="cfg" || Kind=="admins";
        internal bool Erasing => Kind=="erase" || Kind=="retire";
        internal bool Removing => Kind=="take" || Erasing;
        internal bool ProtectedBackup => Kind=="admins" || (Erasing && To.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase));
        internal string Destination(string root)=>SafeFiles.Destination(root,To,Kind);
        public string Detail => Erasing ? Ui.T("卸载   ")+To+"   ·   "+DeskIndex.Size(Size) : Kind=="take" ? Ui.T("移出并备份   ")+To+"  ("+DeskIndex.Size(Size)+")" : Kind=="move" ? Ui.T("移动   ")+From+"\n    →   "+To : Updating ? Ui.T("更新   ")+To : Ui.T("新增   ")+To+"  ("+Size.ToString("N0")+Ui.T(" 字节)");
    }
    internal sealed class ChangePlan
    {
        public readonly string Root, Title;
        internal readonly List<Change> Changes = new List<Change>();
        internal readonly List<string> Notes = new List<string>();
        internal readonly Dictionary<string,string> Guards = new Dictionary<string,string>(Library.Ignore);
        internal readonly HashSet<string> Targets = new HashSet<string>(Library.Ignore);
        internal bool Uninstalling, WorkshopRemoval, AdminHigh;
        internal bool Deploying=>Changes.Any(x=>x.Kind=="bundle");
        internal bool Linked;
        internal OutputModule[] PriorModules;
        internal GeneratedFile[] RetainedOutputs=new GeneratedFile[0];
        internal string OutputWarning="";
        internal readonly List<string> Packages=new List<string>();
        internal readonly List<string> NewFolders=new List<string>();
        internal Action<int,int> Progress {get;set;}
        internal void PrepareFolders()
        {
            NewFolders.Clear();
            NewFolders.AddRange(PluginCatalog.Needed(Root,Changes));
        }
        internal readonly List<Uninstall.Companion> Companions=new List<Uninstall.Companion>();
        internal readonly List<string> SubscriptionIds=new List<string>();
        internal string LegacyFolder="", LegacyHash="", HistoryId="";
        private string packageLibrary="";
        public ChangePlan(string root,string title)
        {
            Root=Path.GetFullPath(root).TrimEnd('\\');Title=Library.Clean(title,180);
            SafeFiles.Dir(Root);
        }
        public void Note(string message) {Notes.Add(message);}
        public void Require(string absolutePath,CancellationToken token=default(CancellationToken))
        {
            string hash,prev;
            if(!token.CanBeCanceled || !SafeFiles.Exists(absolutePath))hash=SafeFiles.Optional(absolutePath);
            else
            {
                SafeFiles.Regular(absolutePath);
                using(var f=File.OpenRead(absolutePath))
                using(var sha=SHA256.Create())
                {
                    var buffer=new byte[262144];
                    int read;
                    while((read=f.Read(buffer,0,buffer.Length))>0)
                    {
                        token.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer,0,read,null,0);
                    }
                    sha.TransformFinalBlock(buffer,0,0);
                    hash=BitConverter.ToString(sha.Hash).Replace("-","");
                }
            }
            if(Guards.TryGetValue(absolutePath,out prev)) SafeFiles.Assert(prev==hash,Ui.T("预览期间来源变化，请重试。"));
            Guards[absolutePath]=hash;
        }
        private string Reserve(string key,string kind="")
        {
            var p=SafeFiles.Destination(Root,key,kind);
            SafeFiles.Assert(Targets.Add(p),Ui.T("同一次操作有重名目标：")+key);
            return p;
        }
        public void Move(string fromRel,string toRel)
        {
            string src=Reserve(fromRel), dest=Reserve(toRel);
            CheckMove(fromRel,toRel);
            SafeFiles.Expect(dest,"-");
            string h=SafeFiles.Hash(src);
            Changes.Add(new Change {Kind="move",From=fromRel,To=toRel,Before=h,After=h,Size=new FileInfo(src).Length});
        }
        internal static void CheckMove(string from,string to)
        {
            string name=Path.GetFileName(from);
            string normal=SafeFiles.PluginDir+name, off=SafeFiles.PluginDir+@"disabled\"+name;
            SafeFiles.Assert(name.EndsWith(".smx",StringComparison.OrdinalIgnoreCase) && ((Library.Ignore.Equals(from,normal)&&Library.Ignore.Equals(to,off)) || (Library.Ignore.Equals(to,normal)&&Library.Ignore.Equals(from,off))),Ui.T("只能在常规与停用目录间切换同名插件。"));
        }
        public void Add(string sourceAbsolute,string targetRel)
        {
            SafeFiles.Assert(targetRel!=SafeFiles.Checklist && !targetRel.StartsWith(SafeFiles.PluginDir+@"disabled\",StringComparison.OrdinalIgnoreCase),Ui.T("此位置不允许新增文件。"));
            string p=Reserve(targetRel); SafeFiles.Expect(p,"-");
            SafeFiles.Regular(sourceAbsolute);
            Require(sourceAbsolute);
            Changes.Add(new Change {Kind="add",Source=sourceAbsolute,To=targetRel,Before="-",After=Guards[sourceAbsolute],Size=new FileInfo(sourceAbsolute).Length});
        }
        public void List(byte[] before,byte[] after)
        {
            string p=Reserve(SafeFiles.Checklist);string hash=SafeFiles.Hash(before);SafeFiles.Expect(p,hash);
            SafeFiles.Assert(!before.SequenceEqual(after),Ui.T("开关没有变化，无需写入。"));
            Changes.Add(new Change {Kind="list",To=SafeFiles.Checklist,Before=hash,After=SafeFiles.Hash(after),Bytes=after,Size=before.Length});
        }
        internal void Deploy(PluginSpec spec,string sourceRoot,string key,CancellationToken token)
        {
            string hash=spec.Files[key],source=Path.Combine(sourceRoot,key);
            SafeFiles.Assert(PluginCatalog.ByNumber[spec.Number]==spec && PluginCatalog.Approved(key,hash) &&
                (LegacyFolder!="" && Library.Ignore.Equals(Path.GetDirectoryName(sourceRoot),LegacyFolder) ||
                 packageLibrary!="" && Library.Ignore.Equals(Path.GetDirectoryName(sourceRoot),packageLibrary)),Ui.T("插件来源未通过清单核对。"));
            SafeFiles.Dir(sourceRoot);
            PluginRules.Single(source);
            Require(source,token);
            SafeFiles.Assert(Guards[source]==hash,Ui.T("原包内容发生变化，已停止安装。请核对 ")+key);
            var dest=Reserve(key,"bundle");
            SafeFiles.Expect(dest,"-");
            authorized.Add(dest,source+"|"+hash);
            Changes.Add(new Change{Kind="bundle",Before="-",After=hash,Source=source,Origin=spec.Id,To=key,Size=new FileInfo(source).Length});
        }
        internal void LoadPlugin(string source,string hash,string origin)
        {
            string key=SafeFiles.PluginDir+Path.GetFileName(source);
            SafeFiles.Assert(!source.StartsWith(Root+"\\",StringComparison.OrdinalIgnoreCase) && Linked,Ui.T("必须先完成独立插件前置检查。"));
            PluginRules.Single(source);
            string dest=Reserve(key,"activate");
            SafeFiles.Expect(dest,"-");Require(source);
            SafeFiles.Assert(Guards[source]==hash && SafeFiles.Hash(SafeFiles.Read(source,16777216))==hash,Ui.T("插件在预览时已变化。"));
            authorized.Add(dest,source+"|"+hash);
            Changes.Add(new Change{Kind="activate",Before="-",After=hash,Source=source,Origin=origin,To=key,Size=new FileInfo(source).Length});
        }
        internal void StagePlugin(string source,string key,string hash)
        {
            SafeFiles.Assert(SmxImports.PathAllowed(key) && key.StartsWith(SafeFiles.PluginDir+@"disabled\",StringComparison.Ordinal),Ui.T("独立插件必须先放在停用目录。"));
            string dest=Reserve(key);
            SafeFiles.Expect(dest,"-");Require(source);
            SafeFiles.Assert(Guards[source]==hash,Ui.T("插件在预览时已改变。"));
            Changes.Add(new Change {Kind="plugin",Source=source,To=key,Before="-",After=hash,Size=new FileInfo(source).Length});
        }
        internal void Withdraw(string key,string expected,string receipt)
        {
            string path=Reserve(key);
            SafeFiles.Assert(Journal.LocalVpk(key) || SmxImports.PathAllowed(key),Ui.T("只可移出本程序导入且经过核验的文件。"));
            SafeFiles.Expect(path,expected);
            Changes.Add(new Change {Kind="take",To=key,Before=expected,After="-",Size=new FileInfo(path).Length,Source=receipt});
        }
        internal void Config(string key,byte[] before,byte[] after)
        {
            SafeFiles.Assert(ConfigFile.Allowed(key) && !before.SequenceEqual(after),Ui.T("配置未变化或文件不支持直接编辑。"));
            string dest=Reserve(key),hash=SafeFiles.Hash(before); SafeFiles.Expect(dest,hash);
            Changes.Add(new Change {Kind="cfg",To=key,Before=hash,After=SafeFiles.Hash(after),Bytes=after,Size=before.Length});
        }
        readonly Dictionary<string,string> authorized = new Dictionary<string,string>(Library.Ignore);
        internal void RetireFile(PluginSpec spec,string key,string hash,IList<Receipt> operations)
        {
            SafeFiles.Assert(Uninstalling && PluginSetup.MatchesInstall(operations,spec,key) && hash.Length==64 &&
                (hash==spec.Files[PluginSetup.Canonical(key)] || PluginCatalog.Config(key)),Ui.T("缺少当前组件的有效安装记录。"));
            string path=Reserve(key,"retire");
            PluginRules.Single(path);authorized.Add(path,hash);
            Changes.Add(new Change{Kind="retire",To=key,Before=hash,After="-",Size=new FileInfo(path).Length});
        }
        internal void UninstallFile(string key,string expected)
        {
            string path=Reserve(key,"erase");
            SafeFiles.Assert(expected.Length==64,Ui.T("找不到待卸载的文件，请重新扫描。"));
            PluginRules.Single(path);
            authorized.Add(path,expected);
            Changes.Add(new Change {Kind="erase",To=key,Before=expected,After="-",Size=new FileInfo(path).Length});
        }
        internal void Admins(byte[] before,byte[] after)
        {
            var dest=Reserve(SafeFiles.AdminList,"admins");
            PluginRules.Single(dest);
            string original=SafeFiles.Hash(before),next=SafeFiles.Hash(after);
            SafeFiles.Assert(original!=next && after.Length<=1048576,Ui.T("没有权限变化或管理员文件太大。"));
            SafeFiles.Expect(dest,original);
            authorized.Add(dest,original+"|"+next);
            Changes.Add(new Change {Kind="admins",To=SafeFiles.AdminList,Before=original,After=next,Bytes=after,Size=before.Length});
        }
        internal void VerifyScope()
        {
            var used=new HashSet<string>(Library.Ignore);
            foreach(var c in Changes)
            {
                string path=c.Destination(Root),proof;
                SafeFiles.Assert(used.Add(path),Ui.T("重复的写入位置。"));
                if(c.Kind=="move")
                {
                    CheckMove(c.From,c.To);
                    SafeFiles.Assert(used.Add(SafeFiles.Target(Root,c.From)),Ui.T("重复的移动来源。"));
                }
                if(c.Kind=="bundle" || c.Kind=="activate")
                {
                    SafeFiles.Assert(c.Before=="-" && (c.Kind=="activate"?Linked:PluginCatalog.Approved(c.To,c.After)) &&
                        authorized.TryGetValue(path,out proof) && string.Equals(proof,c.Source+"|"+c.After,StringComparison.Ordinal),
                        Ui.T("本地包与已确认的安装清单不同。"));
                    PluginRules.Single(c.Source);continue;
                }
                if(!c.Erasing && c.Kind!="admins")continue;
                SafeFiles.Assert(authorized.TryGetValue(path,out proof) &&
                    (c.Erasing ? c.After=="-" && proof==c.Before : proof==c.Before+"|"+c.After),Ui.T("预览与确认的文件不同。"));
                PluginRules.Single(path);
            }
            SafeFiles.Assert(used.SetEquals(Targets) && authorized.Count==Changes.Count(c=>c.Erasing || c.Kind=="admins" || c.Kind=="bundle" || c.Kind=="activate"),Ui.T("变更范围与预览不符。"));
        }
        internal void Bind(ScanResult r)
        {
            SafeFiles.Assert(Root==r.Root && r.LegacyStamp.Length>0,Ui.T("旧管理器索引无法核对，已保持只读。"));
            LegacyFolder=r.LegacyFolder; LegacyHash=r.LegacyStamp;packageLibrary=r.PackageLibrary;
            SafeFiles.Assert(LegacyHash==SafeFiles.Legacy(Root,LegacyFolder),Ui.T("JSGME 索引已改变，请重新扫描。"));
            HistoryId=Journal.HeadId(Root);
            PriorModules=r.Outputs?.Modules.Values.Where(x=>x.Installed).ToArray();
        }
        public string Preview => string.Join("\n\n",Notes.Concat(Changes.Select(x=>x.Detail)));
    }
}
