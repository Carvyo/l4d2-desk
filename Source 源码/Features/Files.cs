using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed class DiskItem
    {
        public string Name {get;set;}
        public string Relative {get;set;}
        public string Type {get;set;}
        public string Location=>Path.GetDirectoryName(Relative)==""?Ui.T("游戏根目录"):Path.GetDirectoryName(Relative);
        public bool Folder {get;set;}
        public long Length {get;set;}
        public DateTime Time {get;set;}
        public string Modified=>Time.ToString("yyyy-MM-dd  HH:mm");
        public string Size=>Folder?"":DeskIndex.Size(Length);
        public string Mark=>Folder?"\uE8B7":Type=="VPK"?"\uE7B8":Type=="CFG"?"\uE713":Type=="BSP"?"\uE707":Type=="SMX"?"\uE74C":"\uE7C3";
        public string Delta {get;set;}="";
        public int Duplicate {get;set;}
        public bool Missing=>Delta==Ui.T("缺失");
        public override string ToString()=>Name;
    }
    internal sealed class FileTree
    {
        public readonly List<DiskItem> Items=new List<DiskItem>();
        public string Folder;
        public bool Recursive;
        public int Skipped;
        public long Bytes;
        public bool Limited;
        const int Limit=250000;

        // Physical paths used for navigation or shell selection must still be inside this exact installation.
        internal static string Resolve(string root,string relative)
        {
            Dir(root);
            if(string.IsNullOrEmpty(relative))return root;
            Assert(!Path.IsPathRooted(relative) && relative.Length<=1024,Ui.T("仅可浏览游戏目录内的普通文件。"));
            foreach(var piece in relative.Split('\\'))Leaf(piece);
            string path=Path.GetFullPath(Path.Combine(root,relative));
            Assert(path==root+"\\"+relative && Library.Plain(path),Ui.T("目录外的文件或链接不可打开。"));
            return path;
        }
        // Interpret addresses against the selected game root, never against the process directory or the network.
        internal static string Address(string root,string text)
        {
            string path=(text??"").Trim();
            if(path.Length>=2 && path[0]=='"' && path[path.Length-1]=='"')path=path.Substring(1,path.Length-2);
            path=path.Replace('/','\\');
            Assert(!path.StartsWith("\\",StringComparison.Ordinal),Ui.T("请输入当前游戏目录内的路径。"));
            path=path.TrimEnd('\\');
            if(Library.Ignore.Equals(path,root) || path=="")return Resolve(root,"");
            if(path.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))path=path.Substring(root.Length+1);
            Assert(!Path.IsPathRooted(path) && !path.Contains(":"),Ui.T("地址必须位于当前游戏目录内。"));
            return Resolve(root,path);
        }
        internal static string Relative(string root,string full)
        {
            Assert(!string.IsNullOrWhiteSpace(full),Ui.T("没有关联文件。"));
            var dest=Path.GetFullPath(full).TrimEnd('\\');
            if(Library.Ignore.Equals(dest,root))return "";
            Assert(dest.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("关联文件位于当前游戏目录之外。"));
            string rel=dest.Substring(root.Length+1);
            Resolve(root,rel);
            return rel;
        }
        static bool Expected(Exception ex)=>ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException;
        internal static FileTree ReadFolder(string root,string relative,bool recursive,CancellationToken token,Action<int> progress=null)
        {
            token.ThrowIfCancellationRequested();
            string start=Resolve(root,relative);Dir(start);
            var tree=new FileTree{Folder=relative,Recursive=recursive};
            var todo=new Stack<string>();
            todo.Push(start);
            while(todo.Count!=0)
            {
                token.ThrowIfCancellationRequested();
                string next=todo.Pop();
                try
                {
                    if(!Library.Plain(next)){tree.Skipped++;continue;}
                    foreach(var info in new DirectoryInfo(next).EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            Leaf(info.Name);
                            if((info.Attributes&FileAttributes.ReparsePoint)!=0) {tree.Skipped++;continue;}
                            bool folder=(info.Attributes&FileAttributes.Directory)!=0;
                            string name=info.Name, path=info.FullName;
                            if(folder && recursive)todo.Push(path);
                            if(folder && recursive)continue;
                            var extension=info.Extension.TrimStart('.').ToUpperInvariant();
                            tree.Items.Add(new DiskItem {Name=name,Relative=path.Substring(root.Length+1),
                                Folder=folder,Type=folder?Ui.T("文件夹"):extension.Length>0?extension:Ui.T("文件"),
                                Length=folder?0:((FileInfo)info).Length,Time=info.LastWriteTime});
                            tree.Bytes+=tree.Items.Last().Length;
                            if((tree.Items.Count&4095)==0)progress?.Invoke(tree.Items.Count);
                            if(tree.Items.Count>=Limit){ tree.Limited=true;return tree; }
                        }
                        catch(Exception ex) when(Expected(ex)) {tree.Skipped++;}
                    }
                }
                catch(Exception ex) when(Expected(ex))
                {
                    if(next==start)throw;
                    tree.Skipped++;
                }
            }
            return tree;
        }

        internal IEnumerable<DiskItem> Filter(string query,string type,int order,bool differences)
        {
            var keys=query.Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            IEnumerable<DiskItem> rows=Items;
            if(differences)rows=rows.Where(x=>x.Delta!="");
            if(!string.IsNullOrEmpty(type))rows=rows.Where(x=>x.Type==type);
            foreach(var raw in keys)
            {
                var term=raw;
                if(term.StartsWith("ext:",StringComparison.OrdinalIgnoreCase))rows=rows.Where(x=>Library.Ignore.Equals(x.Type,term.Substring(4).TrimStart('.')));
                else rows=rows.Where(x=>x.Relative.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
            }
            var sorted=rows.OrderByDescending(x=>x.Folder).ThenBy(x=>x.Duplicate);
            if(order==1)sorted=sorted.ThenByDescending(x=>x.Length);
            if(order==2)sorted=sorted.ThenByDescending(x=>x.Time);
            if(order==3)sorted=sorted.ThenBy(x=>x.Type);
            return sorted.ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);
        }
        internal static string Fingerprint(string root,DiskItem item,CancellationToken token)
        {
            Assert(item!=null && !item.Missing && !item.Folder,Ui.T("请选择普通文件。"));
            string path=Resolve(root,item.Relative),before=Stamp(path);
            var fi=new FileInfo(path);
            Assert(fi.Length==item.Length && fi.LastWriteTime==item.Time,Ui.T("文件已变，请刷新目录。"));
            using(var h=SHA256.Create())
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,262144,FileOptions.SequentialScan))
            {
                var buf=new byte[262144]; int n;
                while((n=f.Read(buf,0,buf.Length))>0)
                {
                    token.ThrowIfCancellationRequested();
                    h.TransformBlock(buf,0,n,buf,0);
                }
                h.TransformFinalBlock(buf,0,0);
                Assert(before==Stamp(path),Ui.T("读取过程中发生变化，请重试。"));
                return BitConverter.ToString(h.Hash).Replace("-","");
            }
        }

        // Metadata-only snapshots cannot restore a file and never authorize writes to a game directory.
        static string Baseline(string root)=>Path.Combine(Journal.Store(root),"files.index");
        internal static DateTime? BaselineTime(string root)
        {
            try { string p=Baseline(root); if(Exists(p))return File.GetLastWriteTime(p); } catch(Exception ex) when(Expected(ex)) {}
            return null;
        }
        internal void Snapshot(string root,DateTime? expected,CancellationToken token)
        {
            Assert(Recursive && Folder=="" && !Limited && Skipped==0,Ui.T("需完整扫描游戏目录后才能记录文件状态。"));
            var dest=Baseline(root);
            string parent=Path.GetDirectoryName(dest);
            Directory.CreateDirectory(parent);Dir(parent);
            string stage=Path.Combine(parent,Guid.NewGuid().ToString("N")+".new");
            try
            {
                using(var f=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var w=new BinaryWriter(f,new UTF8Encoding(false,true)))
                {
                    w.Write("L4D2Desk/Files/1");w.Write(Items.Count);
                    foreach(var d in Items)
                    {
                        token.ThrowIfCancellationRequested();
                        Assert(!d.Folder && !d.Missing,Ui.T("请刷新后再记录状态。"));
                        w.Write(d.Relative);w.Write(d.Length);w.Write(d.Time.ToUniversalTime().Ticks);
                    }
                    w.Flush();f.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                Assert(BaselineTime(root)==expected,Ui.T("已有其他窗口更新了文件记录。"));
                if(expected.HasValue){Regular(dest);File.Replace(stage,dest,null);}
                else File.Move(stage,dest);
            }
            finally { if(Exists(stage))File.Delete(stage); }
        }
        internal void Compare(string root,CancellationToken token)
        {
            Assert(Recursive && Folder=="" && !Limited && Skipped==0,Ui.T("目录扫描不完整，暂不判断缺失。"));
            var old=new Dictionary<string,DiskItem>(Library.Ignore);
            using(var reader=new BinaryReader(new MemoryStream(Read(Baseline(root),67108864)),new UTF8Encoding(false,true)))
            {
                Assert(reader.ReadString()=="L4D2Desk/Files/1",Ui.T("无法识别原有文件记录。"));
                int n=reader.ReadInt32();
                Assert(n>=0 && n<=Limit,Ui.T("文件记录已损坏。"));
                for(int i=0;i<n;i++)
                {
                    token.ThrowIfCancellationRequested();
                    string rel=reader.ReadString();
                    Assert(rel.Length<1024 && !Path.IsPathRooted(rel),Ui.T("无效的文件记录。"));
                    foreach(string piece in rel.Split('\\'))Leaf(piece);
                    old.Add(rel,new DiskItem {Name=Path.GetFileName(rel),Relative=rel,Type=Path.GetExtension(rel).TrimStart('.').ToUpperInvariant(),
                        Delta=Ui.T("缺失"),Length=reader.ReadInt64(),Time=new DateTime(reader.ReadInt64(),DateTimeKind.Utc).ToLocalTime()});
                }
                Assert(reader.BaseStream.Position==reader.BaseStream.Length,Ui.T("原有文件记录不完整。"));
            }
            foreach(var item in Items)
            {
                DiskItem previous;
                if(!old.TryGetValue(item.Relative,out previous)){item.Delta=Ui.T("新增");continue;}
                if(previous.Length!=item.Length || previous.Time!=item.Time)item.Delta=Ui.T("变化");
                old.Remove(item.Relative);
            }
            Items.AddRange(old.Values);
        }
    }

    internal static class Inventory
    {
        internal static string Cell(string value)
        {
            string s=Library.Clean(value,2000);
            if(s.Length>0 && "=+-@＝＋－＠".Contains(s[0]))s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        internal static string Export(string root,string type,IEnumerable<string[]> rows,CancellationToken token)
        {
            string home=Journal.Store(root);
            Directory.CreateDirectory(home);Dir(home);
            string folder=Path.Combine(home,"Reports");Directory.CreateDirectory(folder);Dir(folder);
            Leaf(type);
            string name=type+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+".csv";
            string path=Path.Combine(folder,name);
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var w=new StreamWriter(f,new UTF8Encoding(true)))
                {
                    foreach(var row in rows)
                    {
                        token.ThrowIfCancellationRequested();
                        w.WriteLine(string.Join(",",row.Select(Cell)));
                    }
                }
                File.Move(temp,path);return path;
            }
            finally { if(Exists(temp))File.Delete(temp); }
        }
    }
}
