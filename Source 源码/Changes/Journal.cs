using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // All history is local to this copy of the program. No game writes during scan/preview.
    internal sealed class Receipt
    {
        internal string Id, Folder, Title, State, LegacyFolder, LegacyHash;
        internal readonly List<string> NewFolders=new List<string>();
        internal readonly List<Change> Steps = new List<Change>();
        internal bool Preparing => State=="preparing";
        internal bool Pending => State != "done";
        internal string Describe => (Pending ? Ui.T("[未完成] ") : "") + Title + "\n" + string.Join("\n",Steps.Select(x => x.Detail));
    }
    internal static class Journal
    {
        static readonly byte[] Salt = Encoding.UTF8.GetBytes("L4D2Desk | manifest v2");
        static string Key(string root) => Hash(Encoding.UTF8.GetBytes(root.ToUpperInvariant())).Substring(0,24);
        public static string Store(string root)
        {
            string home=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Dir(home);
            Assert(!(home+"\\").StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("请把管理器解压到游戏目录之外，保留旁边的备份文件夹。"));
            var top=Path.Combine(home,"L4D2Desk-Data");
            var folder=Path.Combine(top,Key(root));
            Assert(!(root+"\\").StartsWith(top+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("备份区与游戏目录重叠。"));
            if(Exists(top)) Dir(top);
            if(Exists(folder)) Dir(folder);
            return folder;
        }
        static string[] Folders(string root)
        {
            string parent=Store(root);
            if(!Exists(parent)) return new string[0];
            return Directory.GetDirectories(parent).Where(d=>Regex.IsMatch(Path.GetFileName(d),@"^\d{16}-[a-f0-9]{16}$"))
                .OrderByDescending(d=>d,StringComparer.Ordinal).ToArray();
        }
        static string Status(string folder)
        {
            Dir(folder);
            var states=new[]{"done","pending","reverting","undone","preparing"}.Where(x=>Exists(Path.Combine(folder,x))).ToArray();
            Assert(states.Length<=1,Ui.T("备份状态冲突，已停止。"));
            return states.FirstOrDefault(); // no manifest: interrupted before game operations began
        }
        public static string HeadId(string root)=>HeadId(root,null);
        static string HeadId(string root,Receipt preparing)
        {
            foreach(var dir in Folders(root))
            {
                var state=Status(dir);
                if(state==null || state=="undone" || (state=="preparing" && preparing?.Folder==dir))continue;
                Assert(state=="done",Ui.T("上次操作未完成。请先进入“备份与撤销”恢复。"));
                return Load(root,dir,state).Id;
            }
            return "";
        }
        static Receipt Load(string root,string folder,string state)
        {
            var bytes=ProtectedData.Unprotect(Read(Path.Combine(folder,state),1024*1024),Salt,DataProtectionScope.CurrentUser);
            using(var reader=new BinaryReader(new MemoryStream(bytes),Encoding.UTF8))
            {
                var t=new Receipt {Id=Path.GetFileName(folder),Folder=folder,State=state};
                var version=reader.ReadString();
                Assert((version=="L4D2.2" || version=="L4D2.3") && Library.Ignore.Equals(reader.ReadString(),root) && reader.ReadString()==t.Id,Ui.T("还原点与当前目录不匹配。"));
                t.Title=reader.ReadString();t.LegacyFolder=reader.ReadString();t.LegacyHash=reader.ReadString();
                int n=reader.ReadInt32(); Assert(n>0 && n<=(version=="L4D2.3"?2048:512),Ui.T("还原点数据无效。"));
                for(int i=0;i<n;i++)
                {
                    var c=new Change {Kind=reader.ReadString(),From=reader.ReadString(),To=reader.ReadString(),Before=reader.ReadString(),After=reader.ReadString(),Size=reader.ReadInt64(),Source=reader.ReadString()};
                    Assert(c.Kind=="move" || c.Updating || c.Addition || (c.Removing && c.After=="-" && c.Before.Length==64 &&
                        (c.Kind=="retire"?PluginSetup.MayRetire(c.To):c.Kind=="erase"?Uninstall.Allowed(c.To):LocalVpk(c.To) || SmxImports.PathAllowed(c.To))),Ui.T("无效的操作记录。"));
                    if(c.Kind=="bundle")Assert(version=="L4D2.3" && c.Before=="-" && PluginCatalog.Approved(c.To,c.After),Ui.T("安装还原点与清单不一致。"));
                    else Assert((c.Kind=="admins")==Library.Ignore.Equals(c.To,AdminList),Ui.T("管理员操作与目标不符。"));
                    Assert((c.Kind=="list")== (c.To==Checklist),Ui.T("目标与操作不符。"));
                    if(c.Kind=="activate")PluginCatalog.SideLocation(root,c.To);
                    if(c.Kind=="plugin")Assert(SmxImports.PathAllowed(c.To) && c.To.StartsWith(PluginDir+@"disabled\",StringComparison.Ordinal),Ui.T("插件导入目标无效。"));
                    if(c.Kind=="cfg") Assert(ConfigFile.Allowed(c.To),Ui.T("配置文件超出允许范围。"));
                    if(c.Kind=="move") ChangePlan.CheckMove(c.From,c.To);
                    t.Steps.Add(c);
                }
                if(version=="L4D2.3")
                {
                    var possible=new HashSet<string>(t.Steps.Where(c=>c.Kind=="bundle").SelectMany(c=>PluginCatalog.Parents(c.To)),Library.Ignore);
                    int count=reader.ReadInt32();
                    Assert(possible.Count>0 && count>=0 && count<=possible.Count,Ui.T("安装还原点的目录数有误。"));
                    for(int i=0;i<count;i++)
                    {
                        var rel=reader.ReadString();
                        Assert(PluginCatalog.Folders.Contains(rel) && possible.Remove(rel),Ui.T("还原点中存在范围外的目录。"));
                        t.NewFolders.Add(rel);
                    }
                }
                Assert(reader.BaseStream.Position==reader.BaseStream.Length,Ui.T("还原点有多余数据。"));return t;
            }
        }
        public static List<Receipt> History(string root)
        {
            var result=new List<Receipt>();
            foreach(string folder in Folders(root))
            {
                string state=Status(folder);
                if(state!=null && state!="undone")result.Add(Load(root,folder,state));
            }
            return result;
        }
        internal static bool LocalVpk(string name) => name.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase) &&
            Library.Ignore.Equals(name,AddonsDir+Path.GetFileName(name));
        internal static bool Authorizes(List<Receipt> active,string id,string key,string hash)
        {
            if(SmxImports.PathAllowed(key))
            {
                bool latestMove=true;
                foreach(var row in active.Where(x=>!x.Pending))
                {
                    var step=row.Steps.FirstOrDefault(c=>SmxImports.PathAllowed(c.To) && Library.Ignore.Equals(Path.GetFileName(c.To),Path.GetFileName(key)));
                    if(step==null)continue;
                    if(step.Kind=="move")
                    {
                        if(step.After!=hash || latestMove && !Library.Ignore.Equals(step.To,key))return false;
                        latestMove=false;continue;
                    }
                    return step.Import && row.Id==id && step.After==hash && (!latestMove || Library.Ignore.Equals(step.To,key));
                }
                return false;
            }
            if(!LocalVpk(key))return false;
            foreach(var t in active.Where(x=>!x.Pending))
            {
                var c=t.Steps.FirstOrDefault(x=>Library.Ignore.Equals(x.To,key) && (x.Removing || x.Kind=="add"));
                if(c!=null)return c.Kind=="add" && t.Id==id && c.After==hash;
            }
            return false;
        }
        public static void Annotate(ScanResult r)
        {
            try
            {
                var active=History(r.Root);
                if(active.Any(t=>t.Pending))r.Warnings.Add(Ui.T("有未完成的变更。请打开“备份与撤销”检查恢复计划。"));
                SmxImports.Annotate(r,active);
                var imported=active.Where(x=>!x.Pending).SelectMany(t=>t.Steps.Where(c=>c.Kind=="add" && c.To.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase)).Select(c=>new {Op=t,Item=c}));
                foreach(var pair in imported)
                {
                    var c=pair.Item;
                    if(!Authorizes(active,pair.Op.Id,c.To,c.After))continue;
                    var e=r.Items.FirstOrDefault(x=>Library.Ignore.Equals(x.Path,Path.Combine(r.Root,c.To)));
                    if(e==null || e.Source!="本地")continue;
                    if(Hash(e.Path)!=c.After){e.Attention=true;e.Evidence+=Ui.T("\n与导入记录的指纹不符，来源待核实。");continue;}
                    if(e.PackInfo?.SeparateVolumes==true&&(e.PackInfo.Volumes.Count!=e.PackInfo.VolumeStamps.Count||
                        e.PackInfo.VolumeStamps.Keys.Any(file=>!Authorizes(active,pair.Op.Id,AddonsDir+Path.GetFileName(file),Hash(file)))))
                    {
                        e.Attention=true;e.Evidence+=Ui.T("\n分卷与导入记录不一致，请先核对整包。");continue;
                    }
                    e.Source="手动导入";e.Attention=e.Status=="索引待核对" || !e.Enabled.HasValue;
                    e.ImportId=pair.Op.Id;
                    e.Evidence=Ui.T("由本程序导入，文件内容与记录一致。\n原文件：")+c.Source+Ui.T("\n批次：")+pair.Op.Title+Ui.T("\n清单状态不代表实际加载。\n")+e.Evidence.Substring(Math.Max(0,e.Evidence.IndexOf('\n'))).Trim();
                    e.Tags+=" 手动导入 "+c.Source;
                }
            }
            catch(Exception ex){r.Warnings.Add(Ui.T("未能读取本机备份记录：")+ex.Message);}
        }
        static void Fresh(string path,byte[] bytes)
        {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
        }
        static void Copy(string src,string dest,string hash)
        {
            Regular(src);
            using(var input=File.OpenRead(src)) using(var output=new FileStream(dest, FileMode.CreateNew, FileAccess.Write,FileShare.None))
            {input.CopyTo(output);output.Flush(true);}
            Expect(dest,hash);
        }
        static void Persist(ChangePlan p,Receipt t)
        {
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream,Encoding.UTF8))
            {
                writer.Write(p.Deploying?"L4D2.3":"L4D2.2");writer.Write(p.Root);writer.Write(t.Id);writer.Write(p.Title);writer.Write(p.LegacyFolder);writer.Write(p.LegacyHash);writer.Write(t.Steps.Count);
                foreach(var c in t.Steps)
                {writer.Write(c.Kind);writer.Write(c.From);writer.Write(c.To);writer.Write(c.Before);writer.Write(c.After);writer.Write(c.Size);writer.Write(c.Addition && c.Origin!="" ? c.Origin : c.Source);}
                if(p.Deploying)
                {
                    writer.Write(t.NewFolders.Count);
                    foreach(var dir in t.NewFolders)writer.Write(dir);
                }
                writer.Flush();
                string file=Path.Combine(t.Folder,"manifest.new");
                var body=ProtectedData.Protect(stream.ToArray(),Salt,DataProtectionScope.CurrentUser);
                Assert(body.Length<1048576,Ui.T("变更记录过大。"));Fresh(file,body);
                File.Move(file,Path.Combine(t.Folder,t.State));
            }
        }
        static void Mark(Receipt t,string state)
        {
            Dir(t.Folder);File.Move(Path.Combine(t.Folder,t.State),Path.Combine(t.Folder,state));t.State=state;
        }
        internal static void Guard(string root)
        {
            Dir(root);Regular(Path.Combine(root,"left4dead2.exe"));Regular(Path.Combine(root,@"left4dead2\gameinfo.txt"));
#if VERIFICATION
            var permitted=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"Scratch 临时"))+"\\";
            Assert(root.StartsWith(permitted,StringComparison.OrdinalIgnoreCase),Ui.T("测试程序不允许对真实安装写入。"));
#endif
            foreach(string name in new[]{"left4dead2","left4dead2_x64","srcds","srcds_win64","JSGME"})
            {
                var running=Process.GetProcessesByName(name);
                foreach(var p in running)p.Dispose();
                Assert(running.Length==0,Ui.T("请先关闭游戏、专用服务器和 JSGME。检查到：")+name);
            }
        }
        internal static void RecordOutputs(ScanResult scan,CancellationToken token)
        {
            WithLock(scan.Root,()=>OutputRecord.Snapshot(scan,token));
        }
        internal static void Exclusive(string root,Action body)
        {
            WithLock(root,()=>{Guard(root);body();});
        }
        static void WithLock(string root,Action body)
        {
            using(var gate=new Mutex(false,@"Local\L4D2Desk_"+Key(root)))
            {
                bool locked=false;
                try
                {
                    try{locked=gate.WaitOne(0);}catch(AbandonedMutexException){locked=true;}
                    Assert(locked,Ui.T("另一个管理器窗口正在操作，请稍后重新扫描。"));body();
                }
                finally{if(locked)gate.ReleaseMutex();}
            }
        }
        static string Backup(Receipt t,int i)=>Path.Combine(t.Folder,i.ToString("D3")+".before");
        // A destination that fits MAX_PATH may have no room for the old ".tmp.undo.part".
        // Choose each name independently so that any shorter legacy siblings survive a retry.
        // The compact form keeps all 64 random bits, the step and a distinct file role.
        sealed class StepPaths
        {
            internal readonly string Temp,Withdrawal,Restore,Buffer;
            internal StepPaths(string dest,Receipt t,int i)
            {
                string parent=Path.GetDirectoryName(dest);
                string legacy=parent+@"\.desk-"+t.Id+"-"+i+".tmp";
                string compact=parent+@"\.desk-"+t.Id.Substring(17)+i.ToString("x3");
                Temp=legacy.Length<260?legacy:compact+"t.tmp";
                Withdrawal=legacy.Length+4<260?legacy+".out":compact+"w.tmp";
                Restore=legacy.Length+5<260?legacy+".undo":compact+"r.tmp";
                Buffer=legacy.Length+10<260?legacy+".undo.part":compact+"p.tmp";
                Assert(Buffer.Length<260,Ui.T("游戏目录过深，无法安全暂存撤销文件。请使用较短的游戏路径。"));
            }
        }
        // A SourceMod admin list may contain unrelated password-based entries. Protect the
        // entire original with the current Windows account. Never put its text in the manifest.
        static byte[] OpenBackup(Receipt t,int index,string path=null)
        {
            var c=t.Steps[index];
            byte[] plain;
            try {plain=ProtectedData.Unprotect(Read(path??Backup(t,index),16785408),Salt,DataProtectionScope.CurrentUser);}
            catch(CryptographicException){throw new InvalidDataException(Ui.T("备份已损坏，或当前 Windows 账户无法读取。"));}
            Assert(plain.LongLength==c.Size && Hash(plain)==c.Before,Ui.T("备份内容不匹配，已停止。"));
            return plain;
        }
        static void VerifyBackup(Receipt t,int index)
        {
            var c=t.Steps[index];
            if(c.ProtectedBackup)OpenBackup(t,index);
            else Expect(Backup(t,index),c.Before);
        }
        // A truncated DPAPI blob cannot be authenticated. Ask Windows to discard
        // this *new* file on handle close until the entire ciphertext is durable.
        [System.Runtime.InteropServices.DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
        static extern bool SetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,
            int infoClass,ref byte delete,uint size);
        static void WriteProtected(string path,byte[] bytes,int index)
        {
            const int FileDispositionInfo=4;
            const FileSystemRights rights=FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.Synchronize;
            using(var file=new FileStream(path,FileMode.CreateNew,rights,FileShare.None,4096,FileOptions.None))
            {
                byte delete=1;
                if(!SetFileInformationByHandle(file.SafeFileHandle,FileDispositionInfo,ref delete,1))
                    throw new IOException(new System.ComponentModel.Win32Exception().Message);
                file.Write(bytes,0,bytes.Length);
                file.Flush(true);
#if VERIFICATION
                InterruptAt?.Invoke("protecting",index);
#endif
                delete=0;
                if(!SetFileInformationByHandle(file.SafeFileHandle,FileDispositionInfo,ref delete,1))
                    throw new IOException(new System.ComponentModel.Win32Exception().Message);
            }
        }
        static void SaveBackup(string root,Receipt t,int index)
        {
            var c=t.Steps[index];
            string source=c.Kind=="move"?Target(root,c.From):c.Destination(root);
            string file=Backup(t,index),part=file+".part";
            if(!c.ProtectedBackup)Copy(source,part,c.Before);
            else
            {
                var raw=Read(source,16777216);
                Assert(Hash(raw)==c.Before,Ui.T("预览之后配置有变动。"));
                WriteProtected(part,ProtectedData.Protect(raw,Salt,DataProtectionScope.CurrentUser),index);
            }
#if VERIFICATION
            InterruptAt?.Invoke("buffered",index);
#endif
            File.Move(part,file);
            if(c.ProtectedBackup)VerifyBackup(t,index);
        }
        // Only a preparing receipt belongs here. No recursive deletion, no
        // guessing at legacy folders without an authenticated ownership record.
        static void DiscardPreparation(string root,Receipt requested)
        {
            string folder=requested.Folder;
            Assert(Status(folder)=="preparing",Ui.T("备份状态冲突，已停止。"));
            var t=Load(root,folder,"preparing");
            string marker=Path.Combine(folder,t.State);
            PluginRules.Single(marker);
            var files=new HashSet<string>(StringComparer.Ordinal){marker};
            for(int i=0;i<t.Steps.Count;i++)
            {
                var c=t.Steps[i];
                if(c.Addition)continue;
                string path=Backup(t,i),part=path+".part";
                if(Exists(path))
                {
                    PluginRules.Single(path);VerifyBackup(t,i);files.Add(path);
                }
                else if(Exists(part))
                {
                    PluginRules.Single(part);
                    if(c.ProtectedBackup)
                    {
                        // An interruption before the deletion flag is set can only leave
                        // an empty file. Authenticate every nonempty replacement.
                        if(new FileInfo(part).Length!=0)OpenBackup(t,i,part);
                    }
                    else CheckStage(part,c.Before,c.Size,()=>{
                        string original=c.Kind=="move"?Target(root,c.From):c.Destination(root);
                        Expect(original,c.Before);
                        return File.OpenRead(original);
                    },false);
                    files.Add(part);
                }
            }
            Assert(files.SetEquals(Directory.EnumerateFileSystemEntries(folder)),Ui.T("备份目录中有未登记的文件，已停止清理。"));
            foreach(var path in files.Where(f=>f!=marker))
            {
                PluginRules.Single(path);File.Delete(path);
            }
            Assert(Status(folder)=="preparing" && Directory.EnumerateFileSystemEntries(folder).SequenceEqual(new[]{marker}),
                Ui.T("备份状态冲突，已停止。"));
            File.Delete(marker);
            Directory.Delete(folder,false);
        }
        static void Validate(ChangePlan p,Receipt preparing=null)
        {
            Assert(p.Changes.Count>0 && p.Changes.Count<=(p.Deploying?2048:p.Uninstalling?512:128),Ui.T("变更为空或超过单批上限。"));
            Assert(HeadId(p.Root,preparing)==p.HistoryId && p.LegacyHash==Legacy(p.Root,p.LegacyFolder),Ui.T("管理记录或 JSGME 索引已变化，请重新扫描。"));
            p.VerifyScope();
            if(p.Deploying)Assert(p.NewFolders.SequenceEqual(PluginCatalog.Needed(p.Root,p.Changes),Library.Ignore),Ui.T("预览后目录已有变化，请重新检查前置。"));
            foreach(var g in p.Guards) Expect(g.Key,g.Value);
            foreach(var c in p.Changes)
            {
                var dest=c.Destination(p.Root);
                Expect(dest,c.Updating || c.Removing?c.Before:"-");
                if(c.Kind=="move")Expect(Target(p.Root,c.From),c.Before);
                else if(c.Kind=="take") Assert(c.After=="-" && Authorizes(History(p.Root),c.Source,c.To,c.Before),Ui.T("导入凭据已变化，不能移出。"));
                else if(c.Erasing)Assert(c.Before.Length==64 && c.After=="-",Ui.T("卸载目标已变化。"));
                else if(c.Updating)Assert((c.Kind=="cfg"?ConfigFile.Allowed(c.To):c.Kind=="admins"?c.To==AdminList:c.To==Checklist) && Hash(c.Bytes)==c.After,Ui.T("文件预览已失效。"));
                else
                {
                    Assert(c.Addition && p.Guards[c.Source]==c.After,Ui.T("新增项来源无效。"));
                    if(c.Kind=="activate")
                    {
                        Assert(SmxImports.HasShelf(p.Root) || p.Changes.Any(x=>x.Kind=="bundle" && x.To==AddonsDir+"metamod.vdf"),Ui.T("缺少已核对的插件平台。"));
                        Expect(Path.Combine(p.Root,PluginCatalog.Off+Path.GetFileName(c.To)),"-");
                        SmxNeeds.Inspect(Read(c.Source,16777216));
                    }
                    if(c.Kind=="plugin")
                    {
                        Assert(SmxImports.HasShelf(p.Root) && SmxImports.PathAllowed(c.To) && c.To.StartsWith(PluginDir+@"disabled\",StringComparison.Ordinal),Ui.T("插件停用目录异常。"));
                        Expect(Target(p.Root,PluginDir+Path.GetFileName(c.To)),"-");
                    }
                }
            }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
        static extern bool CreateDirectoryW(string path,IntPtr security);
        static void Prepare(string root,Receipt t)
        {
            for(int i=0;i<t.NewFolders.Count;i++)
            {
                var path=PluginCatalog.Location(root,t.NewFolders[i],true);
                Dir(Path.GetDirectoryName(path));
                Assert(!Exists(path) && CreateDirectoryW(path,IntPtr.Zero),Ui.T("无法新建目录或目录已被占用。请重新扫描。"));
                Dir(path);
                Fresh(Path.Combine(t.Folder,i+".created"),new byte[0]);
            }
        }
        static void ClearEmpty(string root,Receipt t)
        {
            for(int i=t.NewFolders.Count-1;i>=0;i--)
            {
                if(!Exists(Path.Combine(t.Folder,i+".created")))continue;
                var path=PluginCatalog.Location(root,t.NewFolders[i],true);
                if(!Exists(path))continue;
                Dir(path);
                if(!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path,false);
            }
        }
        static bool NativeGuard(Change c,Stopwatch clock)=>!clock.IsRunning || clock.ElapsedMilliseconds>=150 || c.To.EndsWith(".vdf",StringComparison.OrdinalIgnoreCase);
        static void ApplyStep(string root, Receipt t, int index,Stopwatch clock)
        {
            var c=t.Steps[index];var dest=c.Destination(root);
            string tmp=c.Kind=="move"?null:new StepPaths(dest,t,index).Temp;
            if(c.Addition) Copy(c.Source,tmp,c.After);
            if(c.Updating){ Fresh(tmp,c.Bytes);Expect(tmp,c.After); }
            if(c.Kind!="bundle" || NativeGuard(c,clock)){Guard(root);clock.Restart();}
            Dir(t.Folder);Dir(Path.GetDirectoryName(dest));
            Expect(dest,c.Updating || c.Removing?c.Before:"-");
            if(c.Kind=="move")Expect(Target(root,c.From),c.Before);
            Fresh(Path.Combine(t.Folder,index+".intent"),new byte[0]);
            if(c.Kind=="move")File.Move(Target(root,c.From),dest);
            else if(c.Removing)
            {
                VerifyBackup(t,index);
                if(c.Erasing)PluginRules.Single(dest);
                File.Move(dest,tmp);
                try { Expect(tmp,c.Before);File.Delete(tmp); }
                catch { if(!Exists(dest) && Exists(tmp))File.Move(tmp,dest);throw; }
            }
            else if(c.Updating)File.Replace(tmp,dest,null);
            else File.Move(tmp,dest);
            Expect(dest,c.After);
        }
#if VERIFICATION
        internal static Action<int> AfterStep {get;set;}
        internal static Action<string,int> InterruptAt {get;set;}
        internal sealed class Interrupted : Exception { }
#endif
        public static void Apply(ChangePlan p)
        {
            Exclusive(p.Root,()=>{
                Validate(p);
                var home=Store(p.Root);
                new Storage(p.Changes,false).Verify(p.Root,home);
                Directory.CreateDirectory(home); Dir(home);
                long last=0;string previous=Folders(p.Root).FirstOrDefault();
                if(previous!=null) last=long.Parse(Path.GetFileName(previous).Substring(0,16),System.Globalization.CultureInfo.InvariantCulture);
                long seq=Math.Max(last+1,DateTime.UtcNow.Ticks/1000);
                Assert(seq<10000000000000000L,Ui.T("备份编号超出范围。"));
                string id=seq.ToString("D16",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,16);
                var t=new Receipt{Id=id,Folder=Path.Combine(home,id),Title=p.Title,State="preparing",LegacyFolder=p.LegacyFolder,LegacyHash=p.LegacyHash};
                t.Steps.AddRange(p.Changes);t.NewFolders.AddRange(p.NewFolders);
                // Preflight the entire transaction, including names used only by Undo.
                Assert(t.Folder.Length<248 && t.Folder.Length+@"\2047.withdrawn.part".Length<260,
                    Ui.T("备份路径过长。请把管理器放在较短的路径下再试。"));
                for(int i=0;i<t.Steps.Count;i++)
                {
                    var step=t.Steps[i];
                    if(step.Kind=="move")continue;
                    var stage=new StepPaths(step.Destination(p.Root),t,i);
                    Assert(!Exists(stage.Temp)&&!Exists(stage.Withdrawal)&&!Exists(stage.Restore)&&!Exists(stage.Buffer),
                        Ui.T("备份状态冲突，已停止。"));
                }
                Assert(CreateDirectoryW(t.Folder,IntPtr.Zero),Ui.T("备份目录已存在。"));Dir(t.Folder);
                // Publish an authenticated receipt before creating any payload. The
                // game is untouchable until the atomic preparing -> pending rename.
                try
                {
                    Persist(p,t);
                    for(int i=0;i<t.Steps.Count;i++)
                    {
                        if(!t.Steps[i].Addition)SaveBackup(p.Root,t,i);
#if VERIFICATION
                        InterruptAt?.Invoke("backup",i);
#endif
                    }
                    Validate(p,t);
                    Mark(t,"pending");
                }
#if VERIFICATION
                catch(Interrupted){throw;}
#endif
                catch(Exception error)
                {
                    try
                    {
                        string state=Status(t.Folder);
                        if(state=="preparing")DiscardPreparation(p.Root,t);
                        else if(state==null)
                        {
                            string file=Path.Combine(t.Folder,"manifest.new");
                            if(Exists(file)){PluginRules.Single(file);File.Delete(file);}
                            Directory.Delete(t.Folder,false);
                        }
                    }
                    catch(Exception cleanup)
                    {
                        throw new IOException(Ui.T("备份准备中断，请到“备份与撤销”检查。")+"\n"+error.Message+"\n"+cleanup.Message,error);
                    }
                    throw;
                }
                try
                {
                    Guard(p.Root);Prepare(p.Root,t);
                    var clock=new Stopwatch();
                    for(int i=0;i<t.Steps.Count;i++)
                    {
                        ApplyStep(p.Root,t,i,clock);
                        if((i+1)%40==0 || i+1==t.Steps.Count)p.Progress?.Invoke(i+1,t.Steps.Count);
#if VERIFICATION
                        AfterStep?.Invoke(i);
#endif
                    }
                    foreach(var c in t.Steps) Assert(Position(p.Root,c)==1,Ui.T("应用后校验失败。"));
                    // A sync tool may recreate a formerly missing file during the batch.
                    // Also re-check authorization sources we did not intentionally replace.
                    if(p.Uninstalling || p.Linked || p.Deploying || t.Steps.Any(c=>c.Kind=="admins"))
                        foreach(var guard in p.Guards.Where(g=>!p.Targets.Contains(g.Key)))Expect(guard.Key,guard.Value);
                    Guard(p.Root);
                    Assert(Legacy(p.Root,p.LegacyFolder)==p.LegacyHash,Ui.T("旧管理器记录已变化。"));Mark(t,"done");
                }
#if VERIFICATION
                catch(Interrupted){throw;}
#endif
                catch(Exception error)
                {
                    try { Revert(p.Root,t); }
                    catch(Exception recover){throw new IOException(Ui.T("操作未完成，请保留备份，在“备份与撤销”中检查。\n")+error.Message+"\n"+recover.Message);}
                    throw new IOException(Ui.T("操作未完成，已回退本次变更。\n")+error.Message);
                }
                OutputRecord.AfterCommit(p);
            });
        }
        static int Position(string root,Change c)
        {
            string dest=Optional(c.Destination(root));
            if(c.Kind=="move")
            {
                string src=Optional(Target(root,c.From));
                if(src==c.Before && dest=="-")return 0;
                if(src=="-" && dest==c.After)return 1;
            }
            else if(dest==c.Before)return 0;
            else if(dest==c.After)return 1;
            throw new IOException(Ui.T("外部修改或文件缺失，停止恢复，不覆盖当前内容：")+c.To);
        }
        // Old releases could crash while writing the final .undo. Only reclaim
        // a shorter, byte-for-byte prefix of this step's verified backup.
        static bool CheckStage(string path,string hash,long length,Func<Stream> original,bool discardPartial=true)
        {
            if(!Exists(path))return false;
            PluginRules.Single(path);
            if(new FileInfo(path).Length==length){Expect(path,hash);return true;}
            string conflict=Ui.T("恢复暂存文件与备份不符，已保留原文件。")+path;
            Assert(original!=null,conflict);
            using(var part=File.OpenRead(path))
            using(var source=original())
            {
                Assert(part.Length<length && source.Length==length,conflict);
                var a=new byte[65536];var b=new byte[a.Length];
                int n;
                while((n=part.Read(a,0,a.Length))>0)
                {
                    int offset=0;
                    while(offset<n)
                    {
                        int got=source.Read(b,offset,n-offset);Assert(got>0,conflict);offset+=got;
                    }
                    for(int k=0;k<n;k++)Assert(a[k]==b[k],conflict);
                }
            }
            if(discardPartial)File.Delete(path);
            return false;
        }
        static bool StageReady(Receipt t,int i,string final,string hash,Func<Stream> original,string buffer=null)
        {
            var length=t.Steps[i].Size;
            bool ready=CheckStage(final,hash,length,original);
            string part=buffer??(final+".part");
            if(CheckStage(part,hash,length,original))
            {
                if(ready)File.Delete(part);
                else File.Move(part,final);
                return true;
            }
            return ready;
        }
        static void PublishCopy(string final,string hash,Action<string> create,int i,string buffer=null)
        {
            if(!Exists(final))
            {
                string part=buffer??(final+".part");
                create(part);
                Expect(part,hash);
#if VERIFICATION
                InterruptAt?.Invoke("publish",i);
#endif
                File.Move(part,final);
            }
            Expect(final,hash);
        }
        static void CheckWithdrawal(Receipt t,int i,string dest,string withdrawn)
        {
            var c=t.Steps[i];
            Assert(t.State=="reverting" && c.Addition && !Exists(dest),Ui.T("文件已被其他程序还原或移走，请先核对。"));
            string keep=Path.Combine(t.Folder,i+".withdrawn");
            PluginRules.Single(keep);Expect(keep,c.After);
            PluginRules.Single(withdrawn);Expect(withdrawn,c.After);
        }
        static void Revert(string root,Receipt t)
        {
            Guard(root);Dir(t.Folder);
            Assert(Legacy(root,t.LegacyFolder)==t.LegacyHash,Ui.T("旧管理器索引已变，不能自动撤销。请先核对旧库与备份。"));
            var indexes=new List<int>();
            var remaining=new List<Change>();
            var withdrawals=new List<int>();
            for(int i=t.Steps.Count-1;i>=0;i--)
            {
                var c=t.Steps[i];
                string intent=Path.Combine(t.Folder,i+".intent");
                string dest=c.Destination(root);
                var stage=c.Kind=="move"?null:new StepPaths(dest,t,i);
                if(!Exists(intent))
                {
                    Assert(t.State!="done" && (stage==null || !Exists(stage.Withdrawal)),Ui.T("备份标记缺失。"));
                    continue;
                }
                Regular(intent);Assert(new FileInfo(intent).Length==0,Ui.T("备份标记缺失。"));
                if(!c.Addition)VerifyBackup(t,i);
                int where=Position(root,c);
                Assert(t.State!="done" || where==1,Ui.T("文件已被其他程序还原或移走，请先核对。"));
                if(c.Kind=="move")
                {
                    if(where==1)indexes.Add(i);
                    continue;
                }
                if(Exists(stage.Withdrawal))
                {
                    CheckWithdrawal(t,i,dest,stage.Withdrawal);
                    withdrawals.Add(i);
                }
                if(where==0)
                {
                    // The target may have been restored independently while a
                    // previous attempt still had plaintext in a staging file.
                    if(Exists(stage.Restore) || Exists(stage.Buffer))
                    {
                        Assert(t.State=="reverting" && !c.Addition && c.Kind!="move",Ui.T("备份状态冲突，已停止。"));
                        foreach(var path in new[]{stage.Restore,stage.Buffer})
                            if(CheckStage(path,c.Before,c.Size,()=>File.OpenRead(dest)))File.Delete(path);
                    }
                    continue;
                }
                indexes.Add(i);
                if(c.Addition)
                {
                    if(!StageReady(t,i,Path.Combine(t.Folder,i+".withdrawn"),c.After,()=>File.OpenRead(dest)))remaining.Add(c);
                }
                else
                {
                    string undo=stage.Restore;
                    Assert(t.State=="reverting" || (!Exists(undo) && !Exists(stage.Buffer)),Ui.T("备份状态冲突，已停止。"));
                    int index=i;
                    if(!StageReady(t,i,undo,c.Before,()=>c.ProtectedBackup?(Stream)new MemoryStream(OpenBackup(t,index)):
                        File.OpenRead(Backup(t,index)),stage.Buffer))remaining.Add(c);
                }
            }
            // Reserve space only for missing copies, after checking partial files.
            new Storage(remaining,true).Verify(root,t.Folder);
            // Back up all additions before undoing any of them. Never touch imported originals.
            foreach(int i in indexes)
            {
                var c=t.Steps[i];if(!c.Addition)continue;
                string keep=Path.Combine(t.Folder,i+".withdrawn");
                PublishCopy(keep,c.After,part=>Copy(c.Destination(root),part,c.After),i);
            }
            if(t.State!="reverting")Mark(t,"reverting");
            foreach(int i in withdrawals)
            {
                Guard(root);
                string dest=t.Steps[i].Destination(root),withdrawn=new StepPaths(dest,t,i).Withdrawal;
                CheckWithdrawal(t,i,dest,withdrawn);
                File.Delete(withdrawn);
            }
            var clock=new Stopwatch();
            foreach(int i in indexes)
            {
                var c=t.Steps[i];if(c.Kind!="bundle" || NativeGuard(c,clock)){Guard(root);clock.Restart();}
                Dir(t.Folder);string dest=c.Destination(root);
                Assert(Position(root,c)==1,Ui.T("恢复期间文件已改变。"));
                if(c.Kind=="move") File.Move(dest,Target(root,c.From));
                else if(c.Addition)
                {
                    string keep=Path.Combine(t.Folder,i+".withdrawn"); Expect(keep,c.After); Expect(dest,c.After);
                    // Renaming first prevents deletion of a file swapped by another application.
                    string withdrawn=new StepPaths(dest,t,i).Withdrawal;
                    File.Move(dest,withdrawn);
#if VERIFICATION
                    InterruptAt?.Invoke("out",i);
#endif
                    try { Expect(withdrawn,c.After); File.Delete(withdrawn); }
                    catch { if(!Exists(dest)&&Exists(withdrawn)) File.Move(withdrawn,dest);throw; }
                }
                else
                {
                    var stage=new StepPaths(dest,t,i);
                    string tmp=stage.Restore;
                    PublishCopy(tmp,c.Before,part=>{
                        if(c.ProtectedBackup)Fresh(part,OpenBackup(t,i));
                        else Copy(Backup(t,i),part,c.Before);
                    },i,stage.Buffer);
                    Expect(dest,c.After);
                    if(c.Removing)File.Move(tmp,dest);else File.Replace(tmp,dest,null);
                }
                Assert(Position(root,c)==0,Ui.T("恢复后校验失败。"));
            }
            for(int i=0;i<t.Steps.Count;i++)
            {
                if(t.Steps[i].Kind=="move")continue;
                var stage=new StepPaths(t.Steps[i].Destination(root),t,i);
                string tmp=stage.Temp;
                Assert(!Exists(stage.Withdrawal)&&!Exists(stage.Restore)&&!Exists(stage.Buffer),Ui.T("恢复期间文件已改变。"));
                if(Exists(tmp) && Optional(tmp)==(t.Steps[i].Removing?t.Steps[i].Before:t.Steps[i].After))File.Delete(tmp);
            }
            ClearEmpty(root,t);
            Mark(t,"undone");
        }
        public static void Undo(string root,string id)=>UndoReviewed(root,id,null);
        // A different window can publish the same preparing receipt while
        // the cleanup preview is open. Never change the approved operation.
        internal static void UndoReviewed(string root,string id,string expectedState)
        {
            Exclusive(root,()=>{
                var t=History(root).FirstOrDefault();
                Assert(t!=null && t.Id==id && (expectedState==null || expectedState==t.State),
                    Ui.T("可撤销记录已改变，请刷新后重试。"));
                if(t.Preparing)DiscardPreparation(root,t);
                else Revert(root,t);
            });
        }
    }
}
