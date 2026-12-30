using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // A preview owns its staging files until confirmation, cancellation or failure.
    // File names are never used as extraction paths. Only verified leaf names reach staging.
    internal sealed partial class ArchiveInput : IDisposable
    {
        sealed class Member
        {
            internal string Name,Leaf;
            internal uint Checksum;
            internal long Packed,Length;
            internal bool Selected;
        }
        const long MiB=1024*1024;
        static readonly string NormalZip=Ui.T("仅支持普通的单卷 ZIP，不能直接导入加密包、ZIP64 或损坏的目录。");
        static readonly HashSet<string> Ignore=new HashSet<string>(new[]{".txt",".md",".jpg",".jpeg",".png",".gif",".webp"},Library.Ignore);
        static readonly Encoding NonUnicode=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        static readonly Encoding Unicode=new UTF8Encoding(false,true);
        static ushort Word(byte[] b,int at)=>BitConverter.ToUInt16(b,at);
        static uint Dword(byte[] b,int at)=>BitConverter.ToUInt32(b,at);
        static readonly uint[] Table=BuildTable();
        static uint[] BuildTable()
        {
            var table=new uint[256];
            for(uint i=0;i<256;i++)
            {
                uint v=i;
                for(int n=0;n<8;n++)v=(v&1)==0?v>>1:(v>>1)^0xedb88320u;
                table[i]=v;
            }
            return table;
        }

        // PKWARE APPNOTE 4.3.12/4.3.16. Bound entry count before .NET materializes the archive.
        // https://pkware.cachefly.net/webdocs/casestudies/APPNOTE.TXT
        static List<Member> DirectoryIndex(FileStream stream,Encoding fallback,CancellationToken token,bool inspect=false)
        {
            Assert(stream.Length>=22 && stream.Length<uint.MaxValue,NormalZip);
            var rows=new List<Member>();
            using(var input=new BinaryReader(stream,Unicode,true))
            {
                Assert(input.ReadUInt32()==0x04034b50u,NormalZip);
                int length=(int)Math.Min(stream.Length,65557);
                long position=stream.Length-length;
                stream.Position=position;
                byte[] tail=input.ReadBytes(length);
                int end=tail.Length-22;
                while(end>=0 && !(Dword(tail,end)==0x06054b50u && end+22+Word(tail,end+20)==tail.Length))end--;
                Assert(end>=0 && Dword(tail,end+4)==0,NormalZip);
                int count=Word(tail,end+10);
                long size=Dword(tail,end+12),start=Dword(tail,end+16);
                Assert(count>0 && count<=(inspect?12000:1024) && Word(tail,end+8)==count && size<=4*MiB && start+size==position+end,NormalZip);
                stream.Position=start;
                for(int i=0;i<count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    byte[] h=input.ReadBytes(46);
                    Assert(h.Length==46 && Dword(h,0)==0x02014b50u && Word(h,34)==0 && Dword(h,42)<start,NormalZip);
                    int method=Word(h,10),flags=Word(h,8),filename=Word(h,28);
                    Assert((flags&~0x80e)==0 && (method==0 || method==8) && filename>0 && filename<=700,NormalZip);
                    uint attr=Dword(h,38),type=attr>>28;
                    Assert((attr&0x400)==0 && (type==0 || type==4 || type==8),Ui.T("ZIP 含链接或特殊文件，请先核对压缩包。"));
                    byte[] bytes=input.ReadBytes(filename);
                    Assert(bytes.Length==filename,NormalZip);
                    var row=new Member {Name=((flags&0x800)!=0?Unicode:fallback).GetString(bytes),
                        Checksum=Dword(h,16),Length=Dword(h,24),Packed=Dword(h,20)};
                    Assert(row.Packed<=start && row.Length<uint.MaxValue && (method!=0 || row.Packed==row.Length),NormalZip);
                    stream.Position+=Word(h,30)+Word(h,32);
                    Assert(stream.Position<=start+size,NormalZip);
                    string normalized=row.Name.Replace('\\','/');
                    bool folder=normalized.EndsWith("/",StringComparison.Ordinal);
                    if(folder)normalized=normalized.Substring(0,normalized.Length-1);
                    var parts=normalized.Split('/');
                    Assert(parts.Length<=(inspect?20:12) && parts.All(x=>x.Length<=180),Ui.T("ZIP 中的路径过长或层级过深。"));
                    foreach(string part in parts)Leaf(part);
                    row.Leaf=parts.Last();
                    if(folder)Assert(row.Length==0 && type!=8,NormalZip);
                    else
                    {
                        Assert(type!=4 && (attr&16)==0,NormalZip);
                        if(!inspect)SelectMember(row);
                        if(row.Selected)
                            Assert(row.Packed>0 && (row.Length<=8*MiB || row.Length<=200*row.Packed),Ui.T("ZIP 的展开比例异常。"));
                    }
                    rows.Add(row);
                }
                Assert(stream.Position==start+size,NormalZip);
            }
            stream.Position=0;
            return rows;
        }
        // ZIP and VPK entries both use the standard reflected CRC-32.
        internal static uint AdvanceChecksum(uint running,byte[] buffer,int count)
        {
            for(int i=0;i<count;i++)running=Table[(running^buffer[i])&255]^(running>>8);
            return running;
        }
        static void Unpack(ZipArchiveEntry entry, Member row,Stream output,CancellationToken token)
        {
            var buffer=new byte[131072];
            uint running=uint.MaxValue;
            long length=0;
            using(var source=entry.Open())
            {
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    int count=source.Read(buffer,0,buffer.Length);
                    if(count==0)break;
                    length+=count;
                    Assert(length<=row.Length,Ui.T("ZIP 实际展开量超出记录，已停止。"));
                    running=AdvanceChecksum(running,buffer,count);
                    output.Write(buffer,0,count);
                }
            }
            Assert(length==row.Length && ~running==row.Checksum,Ui.T("ZIP 中的文件未通过完整性核对    ")+row.Leaf);
        }
        internal string Folder {get;private set;}
        internal string CleanupIssue {get;private set;}="";
        readonly Dictionary<string,string> created=new Dictionary<string,string>(Library.Ignore);
        internal ChangePlan Plan(ScanResult scan,string[] sources,CancellationToken token)
        {
            if(!sources.Any(PluginArchive.Supported))return ContentActions.Import(scan,sources,token);
            Assert(Folder==null && sources.Length==1,
                Ui.English?"Select one ZIP or 7Z archive with no other files.":"每次请选择一个 ZIP 或 7Z，不能同时选择其他文件。");
            string path=sources[0];
            Regular(path);
            Assert(!path.StartsWith(scan.Root+"\\",StringComparison.OrdinalIgnoreCase),
                Ui.English?"Select an archive outside the game folder.":"请选择游戏目录外的压缩包。");
            Journal.Store(scan.Root); // verifies this portable folder is outside the game
            token.ThrowIfCancellationRequested();
            try
            {
                return PluginArchive.Seven(path)?SevenPlan(scan,path,token):ZipPlan(scan,path,token);
            }
            catch
            {
                Dispose();
                throw;
            }
        }
        ChangePlan ZipPlan(ScanResult scan,string zip,CancellationToken token)
        {
            using(var input=File.OpenRead(zip))
            {
                // Some ZIP writers use UTF-8 without setting the UTF-8 flag. Use one fallback for the entire directory.
                Encoding legacy=Unicode;
                List<Member> rows;
                try{rows=DirectoryIndex(input,legacy,token);}
                catch(DecoderFallbackException)
                {
                    legacy=NonUnicode;input.Position=0;
                    rows=DirectoryIndex(input,legacy,token);
                }
                var batch=PrepareStaging(rows,token);
                using(var archive=new ZipArchive(input,ZipArchiveMode.Read,true,legacy))
                {
                    Assert(archive.Entries.Count==rows.Count,NormalZip);
                    for(int n=0;n<rows.Count;n++)
                    {
                        token.ThrowIfCancellationRequested();
                        var row=rows[n];
                        var entry=archive.Entries[n];
                        Assert(entry.FullName==row.Name && entry.Length==row.Length && entry.CompressedLength==row.Packed,NormalZip);
                        if(row.Selected)StageFile(row,output=>Unpack(entry,row,output,token));
                    }
                }
                return FinishArchive(scan,zip,batch,token);
            }
        }
        static void SelectMember(Member row)
        {
            string ext=Path.GetExtension(row.Leaf).ToLowerInvariant();
            row.Selected=ext==".vpk" || ext==".smx";
            Assert(row.Selected || Ignore.Contains(ext),(Ui.English?
                "The archive contains an unsupported file. Check the author's instructions.  ":
                "压缩包中含有不支持的文件，已停止导入。请按作者说明核对配套文件。  ")+row.Leaf);
            if(row.Selected)
                Assert(row.Length>0 && row.Length<=(ext==".smx"?16:2048)*MiB,Ui.English?
                    "Empty or oversized file. Limit 16 MB per SMX or 2 GB per VPK.":"压缩包内的文件为空或过大。独立 SMX 限 16 MB，VPK 限 2 GB。");
        }
        Member[] PrepareStaging(List<Member> rows,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var batch=rows.Where(r=>r.Selected).ToArray();
            Assert(batch.Length>0 && batch.Length<=24,
                Ui.English?"The archive must contain 1–24 standalone VPK or SMX files.":"压缩包里需要有 1 至 24 个独立 VPK 或 SMX。");
            Assert(batch.Select(x=>Path.GetExtension(x.Leaf)).Distinct(Library.Ignore).Count()==1,
                Ui.English?"The archive mixes mods and plugins. Extract and review separately.":"压缩包同时包含模组和插件，请先解压并分批核对。");
            Assert(batch.Select(x=>x.Leaf).Distinct(Library.Ignore).Count()==batch.Length,
                Ui.English?"Duplicate file names across archive folders. Cannot merge safely.":"压缩包各目录间存在同名文件，无法安全合并。");
            long bytes=batch.Sum(x=>x.Length);
            Assert(bytes<=4096*MiB,Ui.T("一次最多展开 4 GB，请分批导入。"));
            string parent=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Dir(parent);
            var drive=new DriveInfo(Path.GetPathRoot(parent));
            Assert(drive.AvailableFreeSpace>=bytes+16*MiB,Ui.T("程序所在磁盘空间不足，无法临时展开 ")+DeskIndex.Size(bytes)+Ui.T(" 的文件。"));
            string folder=Path.Combine(parent,".desk-zip-"+Guid.NewGuid().ToString("N").Substring(0,16));
            Assert(!Exists(folder),Ui.T("临时目录已被占用。"));
            Directory.CreateDirectory(folder);Folder=folder;Dir(folder);
            return batch;
        }
        void StageFile(Member row,Action<Stream> copy)
        {
            string dest=Path.Combine(Folder,row.Leaf);
            Assert(Path.GetFullPath(dest)==dest && dest.Length<250,Ui.English?"File name too long. Extract to a shorter path.":"压缩包中的文件名过长。请先解压到较短路径。");
            Dir(Folder);
            using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created.Add(dest,"");
                copy(output);
            }
            created[dest]=Stamp(dest);
        }
        ChangePlan FinishArchive(ScanResult scan,string path,Member[] batch,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var origins=batch.ToDictionary(x=>Path.Combine(Folder,x.Leaf),x=>path+"    /    "+x.Name,Library.Ignore);
            // Staging flattens names. A directory VPK may only use chunks from its own original directory.
            foreach(var entry in batch.Where(x=>x.Leaf.EndsWith("_dir.vpk",StringComparison.OrdinalIgnoreCase)))
            {
                var meta=Vpk.Read(Path.Combine(Folder,entry.Leaf),token);
                foreach(var id in meta.Volumes.Keys)
                {
                    var name=Vpk.VolumeLeaf(entry.Leaf,id);
                    Assert(batch.Any(x=>Library.Ignore.Equals(x.Leaf,name)&&
                        Library.Ignore.Equals(Path.GetDirectoryName(entry.Name.Replace('/','\\')),Path.GetDirectoryName(x.Name.Replace('/','\\')))),
                        Ui.T("压缩包中的目录包和引用分卷必须在同一目录。")+name);
                }
            }
            var plan=ContentActions.Import(scan,batch.Select(x=>Path.Combine(Folder,x.Leaf)).ToArray(),token);
            plan.Require(path,token);
            foreach(var change in plan.Changes.Where(c=>c.Addition))
            {
                Assert(created[change.Source]==Stamp(change.Source),Ui.English?"Temporary file changed during preview. Try again.":"预览期间临时文件已变化，请重试。");
                change.Origin=origins[change.Source];
                for(int i=0;i<plan.Notes.Count;i++)
                    plan.Notes[i]=plan.Notes[i].Replace(Ui.T("来源   ")+change.Source+"\n",Ui.T("来源   ")+change.Origin+"\n");
            }
            string format=Path.GetExtension(path).Substring(1).ToUpperInvariant();
            plan.Notes.Insert(0,format+"   "+Path.GetFileName(path)+Ui.T("\n仅导入 ")+batch.Length+Ui.T(" 个同类文件    ·    ")+DeskIndex.Size(batch.Sum(x=>x.Length))+
                Ui.T("\n目录内的说明和图片不会复制。请核实作者要求的依赖。"));
            return plan;
        }

        public void Dispose()
        {
            if(Folder==null)return;
            foreach(var item in created)
            {
                try
                {
                    Dir(Folder);
                    if(!Exists(item.Key))continue;
                    Regular(item.Key);
                    if(item.Value!="" && item.Value!=Stamp(item.Key))continue;
                    File.Delete(item.Key);
                }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) {}
            }
            try
            {
                Dir(Folder);
                Directory.Delete(Folder,false);
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {CleanupIssue=(Ui.English?"Temporary archive files remain. Check    ":"压缩包临时文件未完全清理，请核对    ")+Folder;}
            Folder=null;created.Clear();
        }
    }
}
