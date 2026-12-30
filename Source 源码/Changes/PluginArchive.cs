using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Keep the user's archive as the permanent source. The transient tree only
    // contains verified Windows catalog files or a separately validated loose
    // SMX. A loose module never acquires Windows catalog privileges.
    internal sealed class PluginArchive : IDisposable
    {
        readonly List<string> directories=new List<string>();
        readonly Dictionary<string,string> staged=new Dictionary<string,string>(Library.Ignore);
        // The logical package name is used for catalog and JSGME identity. Only
        // our private staging tree can use a shorter, per-archive directory name.
        readonly Dictionary<string,string> physicalById=new Dictionary<string,string>(Library.Ignore);
        readonly Dictionary<string,string> idByPhysical=new Dictionary<string,string>(Library.Ignore);
        // Preserve the original member for receipts even after the verified copy is released.
        readonly Dictionary<string,string> moduleMembers=new Dictionary<string,string>(Library.Ignore);
        internal string ModuleMember(string id)=>moduleMembers[id];
        internal string PhysicalName(string id)=>physicalById.TryGetValue(id,out string value)?value:"";
        internal string LogicalName(string folder)=>idByPhysical.TryGetValue(folder,out string value)?value:"";
        void AssignFolders(HashSet<string> packages,IEnumerable<string> planned)
        {
            var reserved=new HashSet<string>(packages,Library.Ignore);
            int next=0;
            foreach(var group in planned.GroupBy(k=>k.Substring(0,k.IndexOf('\\')),Library.Ignore))
            {
                string id=group.Key,folder=id;
                Leaf(id);
                int length=Folder.Length+1+group.Max(k=>k.Length);
                if(length>=255)
                {
                    do {folder="_p"+(++next).ToString("D2",System.Globalization.CultureInfo.InvariantCulture);}
                    while(!reserved.Add(folder));
                    Assert(length-id.Length+folder.Length<255,Ui.T("暂存路径过长或无效。请把管理器放在较短的路径下再试。"));
                }
                physicalById.Add(id,folder);
                idByPhysical.Add(folder,id);
            }
        }
        internal string Folder {get;private set;}
        internal string Preferred {get;private set;}
        internal readonly List<string> SkippedDetails=new List<string>();
        internal int Skipped=>SkippedDetails.Count;

        internal static bool Seven(string path)=>path.EndsWith(".7z",StringComparison.OrdinalIgnoreCase);
        internal static bool Supported(string path)=>!string.IsNullOrEmpty(path) &&
            (Seven(path) || path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase));

        // Group by the directory containing left4dead2. Wrapper names and the
        // language of JS-MODS do not determine what can be installed.
        sealed class Group
        {
            internal string Label;
            internal readonly Dictionary<string,string> Paths=new Dictionary<string,string>(Library.Ignore);
            internal bool LibraryLayout,HasExcluded;
            internal string Excluded;
            internal string Module,ModuleDigest;
            internal PluginSpec[] Candidates()
            {
                PluginSpec named;
                IEnumerable<PluginSpec> choices=PluginCatalog.ById.TryGetValue(Label,out named)?
                    new[]{named}.AsEnumerable():PluginCatalog.All;
                return choices.Where(x=>x.Files.Count==Paths.Count && x.Files.Keys.All(Paths.ContainsKey)).ToArray();
            }
        }
        static IEnumerable<Group> Index(FileStream file,CancellationToken token)
        {
            var groups=new Dictionary<string,Group>(Library.Ignore);
            ArchiveInput.Visit(file,token,(name,length,copy)=>{
                string full="\\"+name;
                int start=full.IndexOf(@"\left4dead2\",StringComparison.OrdinalIgnoreCase);
                if(start<0)return;
                string prefix=start==0?"":name.Substring(0,start-1);
                string key=name.Substring(start);
                if(prefix.Split('\\').Any(part=>part.StartsWith("!",StringComparison.Ordinal)))return;
                Group group;
                if(!groups.TryGetValue(prefix,out group))
                {
                    string label=Path.GetFileName(prefix);
                    groups.Add(prefix,group=new Group{Label=label,
                        LibraryLayout=PluginCatalog.ById.ContainsKey(label) ||
                            prefix.Split('\\').Any(part=>Library.Ignore.Equals(part,"JS-MODS")||Library.Ignore.Equals(part,"MODS"))});
                }
                if(PluginCatalog.Ignored(key)){group.HasExcluded=true;group.Excluded=key;return;}
                group.Paths.Add(key,name);
                if(PluginCatalog.ByPath.ContainsKey(key)||PluginCatalog.IsModule(key))group.LibraryLayout=true;
            });
            return groups.Values.Where(g=>g.LibraryLayout&&g.Paths.Count!=0);
        }

        // Ambiguous layouts and independent modules need another pass. Filter using
        // every member, including the members shared by multiple versions.
        static IEnumerable<PluginSpec> Resolve(FileStream file,Group[] groups,CancellationToken token)
        {
            var choices=groups.Select(g=>g.Candidates().ToList()).ToArray();
            var compare=new Dictionary<string,Action<string>>(Library.Ignore);
            var independent=new Dictionary<string,Group>(Library.Ignore);
            for(int i=0;i<groups.Length;i++)
            {
                var matches=choices[i];
                var group=groups[i];
                if(matches.Count==0&&!group.HasExcluded)
                {
                    group.Module=PluginCatalog.IndependentModule(group.Label,group.Paths.Keys);
                    if(group.Module!=null)independent.Add(group.Paths[group.Module],group);
                }
                if(matches.Count<2)continue;
                foreach(var pair in groups[i].Paths)
                    compare.Add(pair.Value,digest=>matches.RemoveAll(c=>c.Files[pair.Key]!=digest));
            }
            if(compare.Count!=0||independent.Count!=0)
            {
                ArchiveInput.Visit(file,token,(name,length,copy)=>{
                    Group group;
                    if(independent.TryGetValue(name,out group))
                    {
                        independent.Remove(name);
                        if(length<=0||length>16L*1024*1024)return;
                        using(var memory=new MemoryStream((int)length))
                        {
                            copy(memory);
                            Assert(memory.Length==length,Ui.T("压缩包内容发生变化，请重新选择。"));
                            var bytes=memory.GetBuffer();
                            try{SmxNeeds.Inspect(bytes);}
                            catch(InvalidDataException){return;}
                            group.ModuleDigest=Hash(bytes);
                        }
                        return;
                    }
                    Action<string> filter;
                    if(!compare.TryGetValue(name,out filter))return;
                    Assert(length<=128L*1024*1024,Ui.T("插件包中的文件过大。"));
                    using(var sha=SHA256.Create())
                    using(var sink=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write))
                    {
                        copy(sink);sink.FlushFinalBlock();
                        filter(BitConverter.ToString(sha.Hash).Replace("-",""));
                    }
                    compare.Remove(name);
                });
                Assert(compare.Count==0&&independent.Count==0,Ui.T("压缩包内容发生变化，请重新选择。"));
            }
            return choices.Select(c=>c.Count==1?c[0]:null);
        }

        static FileStream ReadSource(string path,string root)
        {
            string source=LegacyScanner.OutsidePath(path,root,false);
            Regular(source);
            Assert(Supported(source),Ui.T("请选择 ZIP 或 7Z 压缩包。"));
            return File.OpenRead(source);
        }
        internal static bool IsLibrary(string path,string root,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using(var file=ReadSource(path,root))return Index(file,token).Any();
        }

        internal static PluginArchive OpenLibrary(string path,string root,Action<string> progress,CancellationToken token)
        {
            var session=new PluginArchive();
            try
            {
                token.ThrowIfCancellationRequested();
                using(var file=ReadSource(path,root))
                {
                    progress?.Invoke(Ui.T("正在识别压缩包中的插件…"));
                    var packages=new HashSet<string>(Library.Ignore);
                    var planned=new Dictionary<string,KeyValuePair<string,string>>(Library.Ignore);
                    var groups=Index(file,token).ToArray();
                    var matches=Resolve(file,groups,token).ToArray();
                    for(int i=0;i<groups.Length;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var group=groups[i];
                        var spec=matches[i];
                        if(spec==null)
                        {
                            if(group.ModuleDigest==null)
                            {
                                session.SkippedDetails.Add(ScanResult.ExplainSkipped(group.Label,
                                    group.HasExcluded?group.Paths.Keys.Concat(new[]{group.Excluded}):group.Paths.Keys,group.HasExcluded));
                                continue;
                            }
                            string id=string.IsNullOrEmpty(group.Label)?Path.GetFileName(group.Module):group.Label;
                            Leaf(id);
                            Assert(packages.Add(id),Ui.T("压缩包内同一插件有多个副本。请解压后选择其中一个。"));
                            if(packages.Count==1)session.Preferred=id;
                            session.moduleMembers.Add(id,group.Paths[group.Module]);
                            planned.Add(group.Paths[group.Module],new KeyValuePair<string,string>(
                                Path.Combine(id,group.Module),group.ModuleDigest));
                            continue;
                        }
                        Assert(packages.Add(spec.Id),Ui.T("压缩包内同一插件有多个副本。请解压后选择其中一个。"));
                        if(spec.Platform || packages.Count==1)session.Preferred=spec.Id;
                        foreach(var pair in spec.Files)
                            planned.Add(group.Paths[pair.Key],new KeyValuePair<string,string>(Path.Combine(spec.Id,pair.Key),pair.Value));
                    }
                    Assert(planned.Count!=0,session.Skipped==1?session.SkippedDetails[0].Replace("\n","  ·  "):
                        Ui.T("压缩包内没有匹配清单的完整 Windows 插件包。请核对版本或解压后选择安装源。"));
                    string home=Path.GetDirectoryName(Journal.Store(root));
                    Directory.CreateDirectory(home);Dir(home);
                    session.Folder=Path.Combine(home,"src-"+Guid.NewGuid().ToString("N").Substring(0,16));
                    Assert(!Exists(session.Folder),Ui.T("临时目录已存在，请重试。"));
                    session.AssignFolders(packages,planned.Values.Select(p=>p.Key));
                    session.Create(session.Folder);
                    int count=0;
                    ArchiveInput.Visit(file,token,(name,length,copy)=>{
                        KeyValuePair<string,string> entry;
                        if(!planned.TryGetValue(name,out entry))return;
                        count++;
                        progress?.Invoke(Ui.T("正在核对压缩包文件 ")+count+" / "+planned.Count);
                        Assert(length<=128L*1024*1024,Ui.T("插件包中的文件过大。"));
                        using(var memory=new MemoryStream((int)length))
                        {
                            copy(memory);
                            token.ThrowIfCancellationRequested();
                            Assert(memory.Length==length && Hash(memory.GetBuffer())==entry.Value,
                                Ui.T("插件包文件与内置清单不符，未写入游戏。")+Path.GetFileName(entry.Key));
                            session.Write(entry.Key,entry.Value,memory);
                        }
                    });
                    Assert(count==planned.Count,Ui.T("压缩包内容发生变化，请重新选择。"));
                    token.ThrowIfCancellationRequested();
                }
                return session;
            }
            catch {session.Dispose();throw;}
        }

        void Create(string path)
        {
            if(path!=Folder)
            {
                string parent=Path.GetDirectoryName(path);
                if(!Exists(parent))Create(parent);
                else Dir(parent);
            }
            Directory.CreateDirectory(path);
            Dir(path);
            directories.Add(path);
        }
        void Write(string key,string hash,MemoryStream memory)
        {
            int end=key.IndexOf('\\');
            string folder=PhysicalName(key.Substring(0,end));
            Assert(folder!="",Ui.T("无法核对本地包路径。"));
            string path=Path.Combine(Folder,folder,key.Substring(end+1));
            Assert(path.Length<255 && Path.GetFullPath(path)==path && path.StartsWith(Folder+"\\",StringComparison.OrdinalIgnoreCase),
                Ui.T("暂存路径过长或无效。请把管理器放在较短的路径下再试。"));
            string parent=Path.GetDirectoryName(path);
            if(!Exists(parent))Create(parent);
            else Dir(parent);
            bool opened=false;
            try
            {
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    opened=true;
                    memory.WriteTo(output);
                }
                staged.Add(path,hash);
            }
            catch
            {
                if(opened)try{Regular(path);File.Delete(path);}catch(Exception){}
                throw;
            }
        }

        // Only remove files we created, and never traverse or remove a user
        // directory tree. Leave changed or locked files in place.
#if VERIFICATION
        internal static Action<string> Releasing {get;set;}
#endif
        public void Dispose()
        {
#if VERIFICATION
            Releasing?.Invoke(Folder);
#endif
            foreach(var pair in staged)
            {
                try { if(Hash(pair.Key)==pair.Value)File.Delete(pair.Key); }
                catch(Exception){}
            }
            staged.Clear();
            for(int i=directories.Count-1;i>=0;i--)
            {
                try { Dir(directories[i]);Directory.Delete(directories[i],false); }
                catch(Exception){}
            }
            directories.Clear();
        }
    }
}
