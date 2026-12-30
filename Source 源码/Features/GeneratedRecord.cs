using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This index is separate from the user's full-game inventory and from undo. Paths,
    // file sizes, times and static output declarations only. It never authorizes deletion.
    internal sealed class OutputStamp
    {
        internal long Size,Time;
        internal bool Differs(OutputStamp other)=>other.Size!=Size || other.Time!=Time;
    }

    internal sealed class OutputInventory
    {
        internal const int Maximum=40000;
        internal readonly Dictionary<string,OutputStamp> Files=new Dictionary<string,OutputStamp>(Library.Ignore);
        internal int Skipped;
        internal long GameCreated;
        internal bool Limited;
        internal bool Complete=>Skipped==0 && !Limited;
        static readonly string[] Locations={@"left4dead2",OutputHint.Cfg.TrimEnd('\\'),@"left4dead2\logs",
            OutputHint.Sm.TrimEnd('\\'),OutputHint.Sm+"configs",OutputHint.Sm+"data",OutputHint.Sm+"gamedata",
            OutputHint.Sm+"logs",OutputHint.Sm+"translations",OutputHint.Sm+"cache"};
        internal static bool Expected(Exception e)=>e is InvalidDataException || e is IOException || e is ArgumentException ||
            e is NotSupportedException || e is UnauthorizedAccessException || e is System.Security.SecurityException ||
            e is CryptographicException || e is FormatException || e is OverflowException;
        internal static OutputInventory Collect(string root,CancellationToken token)
        {
            var result=new OutputInventory();
            try{result.GameCreated=OutputRecord.Creation(root);}
            catch(Exception ex) when(Expected(ex)){result.Skipped++;return result;}
            int visited=0;
            foreach(string parent in Locations)
            {
                token.ThrowIfCancellationRequested();
                bool shallow=parent=="left4dead2" || parent==OutputHint.Sm.TrimEnd('\\');
                var stack=new Stack<string>();stack.Push(parent);
                while(stack.Count>0)
                {
                    token.ThrowIfCancellationRequested();
                    string rel=stack.Pop();
                    try
                    {
                        // Resolve each segment before enumeration, including missing roots.
                        var path=FileTree.Resolve(root,rel);
                        foreach(var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
                        {
                            if(++visited>100000 || result.Files.Count>=Maximum){result.Limited=true;return result;}
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                if((entry.Attributes&FileAttributes.ReparsePoint)!=0){result.Skipped++;continue;}
                                string name=rel+"\\"+entry.Name;
                                if(entry is DirectoryInfo)
                                {
                                    if(!shallow)
                                    {
                                        Leaf(entry.Name);
                                        if(name.Length>300 || name.Count(c=>c=='\\')>12){result.Skipped++;continue;}
                                        stack.Push(name);
                                    }
                                    continue;
                                }
                                if(shallow && !new[]{".log",".txt",".cfg",".json",".db",".sq3",".ini",".dat",".csv",".sqlite"}.Contains(entry.Extension,Library.Ignore))continue;
                                if(!OutputHint.Valid(name))continue;
                                var info=(FileInfo)entry;
                                result.Files[name]=new OutputStamp {Size=info.Length,Time=info.LastWriteTimeUtc.Ticks};
                            }
                            catch(Exception ex) when(Expected(ex)){result.Skipped++;}
                        }
                    }
                    catch(Exception ex) when(ex is FileNotFoundException || ex is DirectoryNotFoundException)
                    {if(!Library.Ignore.Equals(rel,parent))result.Skipped++;}
                    catch(Exception ex) when(Expected(ex)){result.Skipped++;}
                }
            }
            return result;
        }
    }

    internal sealed class OutputRecord
    {
        const string Format="L4D2Desk.Outputs.1";
        const int ByteLimit=16777216;
        static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
        static readonly byte[] Salt=Utf.GetBytes(Format);
        internal string Identity="-";
        internal long Time;
        internal bool Reinstalled;
        internal OutputInventory Baseline;
        internal readonly Dictionary<string,OutputModule> Modules=new Dictionary<string,OutputModule>(Library.Ignore);
        internal static string IndexPath(string root)=>Path.Combine(Journal.Store(root),"plugin-files.dat");
        internal static long Creation(string root)=>Directory.GetCreationTimeUtc(FileTree.Resolve(root,"left4dead2")).Ticks;
        internal static OutputRecord ReadFrom(string root)
        {
            var record=new OutputRecord();string file=IndexPath(root);
            if(!Exists(file))return record;
            var raw=Read(file,ByteLimit);
            record.Identity=Hash(raw);
            byte[] bytes=ProtectedData.Unprotect(raw,Salt,DataProtectionScope.CurrentUser);
            using(var r=new BinaryReader(new MemoryStream(bytes),Utf))
            {
                Assert(r.ReadString()==Format && Library.Ignore.Equals(r.ReadString(),root),Ui.T("生成文件记录不属于当前目录。"));
                long savedGame=r.ReadInt64();
                if(savedGame!=Creation(root)){record.Reinstalled=true;return record;}
                record.Time=r.ReadInt64();
                Assert(record.Time>0 && record.Time<=DateTime.MaxValue.Ticks,Ui.T("生成文件记录日期无效。"));
                int n=r.ReadInt32();Assert(n>=0 && n<=OutputInventory.Maximum,Ui.T("生成文件记录不完整。"));
                record.Baseline=new OutputInventory {GameCreated=savedGame};
                for(int i=0;i<n;i++)
                {
                    string key=r.ReadString();var stamp=new OutputStamp{Size=r.ReadInt64(),Time=r.ReadInt64()};
                    Assert(OutputHint.Valid(key) && key.IndexOfAny(new[]{'*','?'})<0 && stamp.Size>=0 && stamp.Time>=0 &&
                        stamp.Time<=DateTime.MaxValue.Ticks,Ui.T("生成文件路径或时间无效。"));
                    record.Baseline.Files.Add(key,stamp);
                }
                n=r.ReadInt32();Assert(n>=0 && n<=2048,Ui.T("插件关联记录过多。"));
                for(int i=0;i<n;i++)
                {
                    string fileName=r.ReadString(),hash=r.ReadString();Leaf(fileName);
                    Assert(PluginCatalog.IsModule(fileName) && hash.Length==64 && hash.All(Uri.IsHexDigit),Ui.T("插件标识损坏。"));
                    var module=new OutputModule(fileName,hash);
                    int hints=r.ReadInt32();Assert(hints>0 && hints<=96,Ui.T("路径线索数量异常。"));
                    for(int k=0;k<hints;k++)
                    {
                        string pattern=r.ReadString(),method=r.ReadString();
                        Assert(OutputHint.Valid(pattern) && method.Length<=88,Ui.T("路径线索无效。"));
                        module.Hints.Add(new OutputHint(pattern,method));
                    }
                    record.Modules.Add(module.Id,module);
                }
                Assert(r.BaseStream.Position==bytes.Length,Ui.T("生成文件记录末尾有多余信息。"));
            }
            return record;
        }
        void Remember(IEnumerable<OutputModule> entries)
        {
            foreach(var m in entries.Where(a=>a.Installed && a.Hints.Count>0))Modules[m.Id]=m;
        }
        void Save(string root)
        {
            Assert(Baseline!=null && Baseline.Complete && Baseline.Files.Count<=OutputInventory.Maximum &&
                Modules.Count<=2048,Ui.T("文件记录不完整或数量过多，保留原始记录。"));
            byte[] payload;
            using(var s=new MemoryStream())using(var w=new BinaryWriter(s,Utf))
            {
                Assert(Baseline.GameCreated==Creation(root),Ui.T("游戏目录已重建，请重新扫描。"));
                w.Write(Format);w.Write(root);w.Write(Baseline.GameCreated);w.Write(Time);
                w.Write(Baseline.Files.Count);
                foreach(var item in Baseline.Files)
                {w.Write(item.Key);w.Write(item.Value.Size);w.Write(item.Value.Time);}
                w.Write(Modules.Count);
                foreach(var item in Modules.Values)
                {
                    w.Write(item.FileName);w.Write(item.Digest);w.Write(item.Hints.Count);
                    foreach(var hint in item.Hints){w.Write(hint.Key);w.Write(hint.Method);}
                }
                w.Flush();Assert(s.Length<ByteLimit-1024,Ui.T("记录体积过大。"));
                payload=ProtectedData.Protect(s.ToArray(),Salt,DataProtectionScope.CurrentUser);
            }
            var final=IndexPath(root);var home=Path.GetDirectoryName(final);
            Assert(payload.Length<=ByteLimit,Ui.T("生成文件记录过大。"));
            Directory.CreateDirectory(home);Dir(home);
            var staged=Path.Combine(home,Guid.NewGuid().ToString("N")+".new");
            try
            {
                using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {output.Write(payload,0,payload.Length);output.Flush(true);}
                Expect(final,Identity);
                if(Identity=="-")File.Move(staged,final);
                else File.Replace(staged,final,null);
            }
            finally { if(Exists(staged) && Optional(staged)==Hash(payload))File.Delete(staged); }
        }
        // Called only on an explicit user action. A manual reset never erases known
        // associations for removed plugins, and never overwrites a racing writer.
        internal static void Snapshot(ScanResult scan,CancellationToken token)
        {
            var board=scan.Outputs;
            Assert(board!=null && board.Record!=null && board.Disk.Complete,Ui.T("记录不可用，请重新扫描。"));
            var record=ReadFrom(scan.Root);
            Assert(record.Identity==board.Record.Identity,Ui.T("另一个窗口已更新记录，请重新扫描。"));
            Assert(Journal.HeadId(scan.Root)==(scan.Activity.FirstOrDefault()?.Id??""),Ui.T("插件已变化，请重新扫描。"));
            record.Baseline=OutputInventory.Collect(scan.Root,token);
            record.Time=DateTime.UtcNow.Ticks;
            record.Remember(board.Modules.Values);
            token.ThrowIfCancellationRequested();
            Assert(record.Baseline.GameCreated==board.Disk.GameCreated && record.Baseline.Files.Count==board.Disk.Files.Count && record.Baseline.Files.All(p=>
                board.Disk.Files.ContainsKey(p.Key) && !board.Disk.Files[p.Key].Differs(p.Value)),Ui.T("文件在记录前已改变，请刷新列表。"));
            record.Save(scan.Root);
        }
        // A failed optional index must never change a committed installation or undo.
        internal static void AfterCommit(ChangePlan plan)
        {
            try
            {
                if(!plan.Changes.Any(c=>c.Kind=="bundle" || c.To!=null && PluginCatalog.IsModule(c.To)))return;
                var record=ReadFrom(plan.Root);
                if(record.Reinstalled){plan.OutputWarning=Ui.T("游戏目录已重建，请在生成文件页重新记录。");return;}
                int old=record.Modules.Count;
                bool first=record.Baseline==null;
                if(first)
                {
                    record.Baseline=OutputInventory.Collect(plan.Root,CancellationToken.None);
                    record.Time=DateTime.UtcNow.Ticks;
                }
                if(plan.PriorModules!=null)record.Remember(plan.PriorModules);
                foreach(var c in plan.Changes.Where(x=>!x.Removing && PluginCatalog.IsModule(x.To) &&
                    !x.To.StartsWith(PluginCatalog.Off,StringComparison.OrdinalIgnoreCase)))
                {
                    var bytes=Read(FileTree.Resolve(plan.Root,c.To),16777216);
                    if(Hash(bytes)!=c.After)continue;
                    var profile=OutputModule.Create(Path.GetFileName(c.To),c.After,SmxNeeds.Inspect(bytes));
                    profile.Active=true;
                    if(profile.Hints.Count>0)record.Modules[profile.Id]=profile;
                }
                if(first || old!=record.Modules.Count)record.Save(plan.Root);
            }
            catch(Exception){plan.OutputWarning=Ui.T("生成文件记录未更新，请到生成文件页复核。");}
        }
    }
}
