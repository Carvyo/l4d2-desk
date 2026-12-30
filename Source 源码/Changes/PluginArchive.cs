using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Keep the user's archive as the permanent source. The transient tree only
    // contains files whose *paths and digests* are in the Windows manifest.
    internal sealed class PluginArchive : IDisposable
    {
        readonly List<string> directories=new List<string>();
        readonly Dictionary<string,string> staged=new Dictionary<string,string>(Library.Ignore);
        internal string Folder {get;private set;}
        internal string Preferred {get;private set;}
        internal int Skipped {get;private set;}

        internal static bool Seven(string path)=>path.EndsWith(".7z",StringComparison.OrdinalIgnoreCase);
        internal static bool Supported(string path)=>!string.IsNullOrEmpty(path) &&
            (Seven(path) || path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase));

        // Group by the directory containing left4dead2. Wrapper names and the
        // language of JS-MODS do not determine what can be installed.
        sealed class Group
        {
            internal string Label;
            internal readonly Dictionary<string,string> Paths=new Dictionary<string,string>(Library.Ignore);
            internal bool LibraryLayout;
            internal PluginSpec Match()
            {
                PluginSpec named;
                IEnumerable<PluginSpec> choices=PluginCatalog.ById.TryGetValue(Label,out named)?
                    new[]{named}.AsEnumerable():PluginCatalog.All;
                var matches=choices.Where(x=>x.Files.Count==Paths.Count && x.Files.Keys.All(Paths.ContainsKey)).Take(2).ToArray();
                return matches.Length==1?matches[0]:null;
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
                if(PluginCatalog.Ignored(key))return;
                Group group;
                if(!groups.TryGetValue(prefix,out group))
                {
                    string label=Path.GetFileName(prefix);
                    groups.Add(prefix,group=new Group{Label=label,
                        LibraryLayout=PluginCatalog.ById.ContainsKey(label) ||
                            prefix.Split('\\').Contains("JS-MODS",Library.Ignore)});
                }
                group.Paths.Add(key,name);
                if(PluginCatalog.ByPath.ContainsKey(key))group.LibraryLayout=true;
            });
            return groups.Values.Where(g=>g.LibraryLayout);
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
                    foreach(var group in Index(file,token))
                    {
                        token.ThrowIfCancellationRequested();
                        var spec=group.Match();
                        if(spec==null){session.Skipped++;continue;}
                        Assert(packages.Add(spec.Id),Ui.T("压缩包内同一插件有多个副本。请解压后选择其中一个。"));
                        if(spec.Platform || packages.Count==1)session.Preferred=spec.Id;
                        foreach(var pair in spec.Files)
                            planned.Add(group.Paths[pair.Key],new KeyValuePair<string,string>(Path.Combine(spec.Id,pair.Key),pair.Value));
                    }
                    Assert(planned.Count!=0,Ui.T("压缩包内没有匹配清单的完整 Windows 插件包。请核对版本或解压后选择安装源。"));
                    string home=Path.GetDirectoryName(Journal.Store(root));
                    Directory.CreateDirectory(home);Dir(home);
                    session.Folder=Path.Combine(home,"src-"+Guid.NewGuid().ToString("N").Substring(0,16));
                    Assert(!Exists(session.Folder),Ui.T("临时目录已存在，请重试。"));
                    session.Create(session.Folder);
                    int count=0;
                    ArchiveInput.Visit(file,token,(name,length,copy)=>{
                        KeyValuePair<string,string> entry;
                        if(!planned.TryGetValue(name,out entry))return;
                        progress?.Invoke(Ui.T("正在核对压缩包文件 ")+(++count)+" / "+planned.Count);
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
            string path=Path.Combine(Folder,key);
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
        public void Dispose()
        {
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
