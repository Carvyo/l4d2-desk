using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class ArchiveInput
    {
        // Consumers can read a member only during the callback. The archive never
        // supplies a destination path to the OS, and no shell commands are used.
        internal delegate void VisitFile(string name,long length,Action<Stream> copy);

        internal static void Visit(FileStream file,CancellationToken token,VisitFile visit,bool standalone=false)
        {
            token.ThrowIfCancellationRequested();
            long total=0;
            int count=0;
            var seen=new HashSet<string>(Library.Ignore);
            VisitFile verified=(name,length,copy)=>{
                token.ThrowIfCancellationRequested();
                Assert(++count<=(standalone?1024:12000) && length>=0 && length<=2048*MiB && (total+=length)<=4096*MiB &&
                    (total<=(standalone?8:64)*MiB || total<=file.Length*200),Ui.T("压缩包过大或展开比例异常。"));
                name=name.Replace('/','\\');
                if(copy==null)name=name.TrimEnd('\\');
                Assert(name.Length<=700 && seen.Add(name),Ui.T("压缩包内的路径过长或重名。"));
                var parts=name.Split('\\');
                Assert(parts.Length<=(standalone?12:20) && parts.All(x=>x.Length<=180),Ui.T("压缩包目录层级或文件名过长。"));
                foreach(var part in parts)Leaf(part);
                if(copy!=null)visit(name,length,copy);
            };
            Assert(file.Length>0 && file.Length<uint.MaxValue,Ui.T("压缩包为空或体积超过限制。"));
            if(PluginArchive.Seven(file.Name))
            {
                try { SevenZip.Read(file.Name,token,verified); }
                catch(Exception ex) when(ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
                {throw new InvalidDataException(Ui.T("此 Windows 版本没有可用的 7Z 读取组件。请先解压，再选择整合包文件夹。"));}
                return;
            }
            var encoding=Unicode;
            file.Position=0;
            List<Member> rows;
            try {rows=DirectoryIndex(file,encoding,token,true);}
            catch(DecoderFallbackException)
            {
                encoding=NonUnicode;file.Position=0;
                rows=DirectoryIndex(file,encoding,token,true);
            }
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read,true,encoding))
            {
                Assert(zip.Entries.Count==rows.Count,NormalZip);
                for(int i=0;i<rows.Count;i++)
                {
                    var entry=zip.Entries[i];var row=rows[i];
                    Assert(entry.FullName==row.Name && entry.Length==row.Length && entry.CompressedLength==row.Packed,NormalZip);
                    if(row.Name.EndsWith("/") || row.Name.EndsWith("\\"))verified(row.Name,0,null);
                    else verified(row.Name,row.Length,dest=>Unpack(entry,row,dest,token));
                }
            }
        }

        // Windows builds that ship libarchive in System32 expose its public
        // read API here. Older builds can still open extracted folders or ZIP.
        // https://github.com/libarchive/libarchive/tree/master/libarchive
        static class SevenZip
        {
            const string Lib="archiveint.dll";
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern IntPtr archive_read_new();
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int archive_read_support_format_7zip(IntPtr a);
            [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int archive_read_open_filename_w(IntPtr a,string file,UIntPtr block);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int archive_read_next_header(IntPtr a,out IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern IntPtr archive_entry_pathname_w(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern ushort archive_entry_filetype(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern long archive_entry_size(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern IntPtr archive_entry_symlink_w(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern IntPtr archive_entry_hardlink_w(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int archive_entry_is_encrypted(IntPtr entry);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern IntPtr archive_read_data(IntPtr a,[Out] byte[] buffer,UIntPtr capacity);
            [DllImport(Lib),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int archive_read_free(IntPtr a);

            internal static void Read(string path,CancellationToken token,VisitFile visit)
            {
                string error=Ui.T("无法完整读取 7Z。请使用未加密的完整压缩包，或解压后选择文件夹。");
                IntPtr a=archive_read_new();
                Assert(a!=IntPtr.Zero,error);
                try
                {
                    Assert(archive_read_support_format_7zip(a)==0 && archive_read_open_filename_w(a,path,(UIntPtr)65536)==0,error);
                    var buffer=new byte[131072];
                    while(true)
                    {
                        token.ThrowIfCancellationRequested();
                        IntPtr entry;
                        int rc=archive_read_next_header(a,out entry);
                        if(rc==1)break;
                        Assert(rc==0 && entry!=IntPtr.Zero,error);
                        var name=Marshal.PtrToStringUni(archive_entry_pathname_w(entry));
                        int type=archive_entry_filetype(entry);long length=archive_entry_size(entry);
                        Assert(!string.IsNullOrEmpty(name) && archive_entry_is_encrypted(entry)==0 &&
                            archive_entry_symlink_w(entry)==IntPtr.Zero && archive_entry_hardlink_w(entry)==IntPtr.Zero &&
                            (type==0x8000 || type==0x4000 && length==0),error);
                        if(type==0x4000){visit(name,0,null);continue;}
                        visit(name,length,dest=>{
                            long written=0;
                            while(true)
                            {
                                token.ThrowIfCancellationRequested();
                                long n=archive_read_data(a,buffer,(UIntPtr)buffer.Length).ToInt64();
                                Assert(n>=0 && n<=buffer.Length && (written+=n)<=length,error);
                                if(n==0)break;
                                dest.Write(buffer,0,(int)n);
                            }
                            Assert(written==length,error);
                        });
                    }
                }
                finally {archive_read_free(a);}
            }
        }
    }
}
