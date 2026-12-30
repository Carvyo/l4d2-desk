using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // One known Windows build, one allocation size. Never edit an installed file.
    // A short-lived GAMEBIN override is created locally, only for an -insecure run.
    // No scanning for similar code or fallback to an unrecognised client.
    internal sealed class CrowdPool
    {
        const int OriginalSize=1<<20,Capacity=4<<20;
#if VERIFICATION
        // A non-executable fixture. Neither fingerprint matches any game file.
        internal const int Offset=8,Length=16;
        internal static byte[] Example(int size=OriginalSize)
        {
            var bytes=Encoding.ASCII.GetBytes("FAKEPOOL....TEST");
            BitConverter.GetBytes(size).CopyTo(bytes,Offset);
            return bytes;
        }
        internal static readonly string Stock=Hash(Example()),Expanded=Hash(Example(Capacity));
#else
        const int Offset=1323511,Length=8305664;
        internal const string Stock="4D01ED9FB856D57CE549B8587C386F361083EE581B001295FAC0EFF4C835D52D";
        internal const string Expanded="91577DDCB924A3E3070CC088115F2AEE0135D1FFB0DC793B398AA1E104836B4C";
#endif
        internal static readonly string Unsupported=Ui.T("当前 client.dll 与已验证的版本不符。请关闭大尸潮增强并使用常规档位。");
        internal static readonly string Conflict=Ui.T(@"left4dead2_dlc3\bin 已有 client.dll，请核对来源。管理器不会覆盖或移除其他文件。");
        internal readonly string Root,Original,Folder,Target,Stage;
        internal readonly bool MadeBin;
        internal string Ticket=>"POOL1|"+(MadeBin?"1":"0")+"|"+Expanded;
        CrowdPool(string root,bool make)
        {
            Root=root;MadeBin=make;
            Original=Path.Combine(root,@"left4dead2\bin\client.dll");
            Folder=Path.Combine(root,@"left4dead2_dlc3\bin");
            Target=Path.Combine(Folder,"client.dll");
            Stage=Path.Combine(root,@"bin\DeskRender\crowd-stage.bin");
        }
        internal static bool Occupied(string root)
        {
            var dlc=Path.Combine(root,"left4dead2_dlc3");
            if(!Exists(dlc))return false;
            Dir(dlc);
            var folder=Path.Combine(dlc,"bin");
            if(!Exists(folder))return false;
            Dir(folder);
            return Exists(Path.Combine(folder,"client.dll"));
        }
        internal static CrowdPool Prepare(string root)
        {
            Dir(root);
            var dlc=Path.Combine(root,"left4dead2_dlc3");
            Assert(Exists(dlc),Ui.T("没有找到 DLC 3 目录，请在 Steam 中检查本地文件。"));Dir(dlc);
            Assert(!Occupied(root),Conflict);
            var result=new CrowdPool(root,!Exists(Path.Combine(dlc,"bin")));
            result.VerifyOriginal();
            return result;
        }
        internal static CrowdPool Decode(string root,string record)
        {
            var result=new CrowdPool(root,record.StartsWith("POOL1|1|",StringComparison.Ordinal));
            Assert(record==result.Ticket,Ui.T("无法核对骨骼池临时文件版本，已保留现场。"));
            return result;
        }
        void VerifyOriginal()
        {
            Assert(Exists(Original)&&new FileInfo(Original).Length==Length&&Hash(Original)==Stock,Unsupported);
        }
        internal void Install()
        {
            Dir(Path.GetDirectoryName(Stage));Dir(Path.GetDirectoryName(Folder));
            Assert(!Occupied(Root),Conflict);
            var bytes=Read(Original,Length);
            Assert(BitConverter.IsLittleEndian&&bytes.Length==Length&&Hash(bytes)==Stock&&
                BitConverter.ToInt32(bytes,Offset)==OriginalSize,Unsupported);
            BitConverter.GetBytes(Capacity).CopyTo(bytes,Offset);
            Assert(Hash(bytes)==Expanded,Ui.T("扩容副本校验失败，已取消启动。"));
            using(var f=new FileStream(Stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(bytes,0,bytes.Length);f.Flush(true);}
            Expect(Stage,Expanded);
            if(MadeBin)RenderBridge.Make(Folder);
            Dir(Folder);Expect(Target,"-");VerifyOriginal();
            File.Move(Stage,Target);
            Expect(Target,Expanded);
        }
        internal FileStream Pin()
        {
            Regular(Target);
            var f=new FileStream(Target,FileMode.Open,FileAccess.Read,FileShare.Read);
            try{Expect(Target,Expanded);return f;}catch{f.Dispose();throw;}
        }
        internal void Clean()
        {
            Dir(Root);
            var parent=Path.GetDirectoryName(Folder);
            if(Exists(parent))Dir(parent);
            if(Exists(Folder))
            {
                Dir(Folder);
                if(Exists(Target))
                {
                    Assert(RenderBridge.Matches(Target,Expanded),Conflict);
                    File.Delete(Target);
                }
                if(MadeBin&&!Directory.EnumerateFileSystemEntries(Folder).Any()){Dir(Folder);Directory.Delete(Folder);}
            }
            Dir(Path.GetDirectoryName(Stage));
            if(Exists(Stage)){Expect(Stage,Expanded);File.Delete(Stage);}
        }

        // Process.Modules in the x64 .NET Framework lists the WOW64 shim for a
        // 32-bit process. Request the x86 module list explicitly. A transient
        // loader error leaves the plan pending until the next monitoring tick.
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ModuleInfo
        {
            public uint Size,Id,Pid,GlobalCount,ProcessCount;
            public IntPtr Address;
            public uint Bytes;
            public IntPtr Module;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string File;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags,int pid);
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool Module32FirstW(IntPtr snapshot,ref ModuleInfo entry);
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool Module32NextW(IntPtr snapshot,ref ModuleInfo entry);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        internal static bool HasExactModule(int pid,string file)
        {
            const uint snapModule=8,snapModule32=16;
            const int noMoreFiles=18;
            if(pid<=0||string.IsNullOrEmpty(file)||file.Length>=260)return false;
            string name=Path.GetFileName(file);
            var list=CreateToolhelp32Snapshot(snapModule|snapModule32,pid);
            if(list==IntPtr.Zero||list==new IntPtr(-1))return false;
            try
            {
                var item=new ModuleInfo {Size=(uint)Marshal.SizeOf(typeof(ModuleInfo))};
                bool found=false;
                if(!Module32FirstW(list,ref item))return false;
                do
                {
                    if(item.Pid!=pid)return false;
                    if(Library.Ignore.Equals(item.Name,name))
                    {
                        if(!Library.Ignore.Equals(item.File,file))return false;
                        found=true;
                    }
                }while(Module32NextW(list,ref item));
                return Marshal.GetLastWin32Error()==noMoreFiles&&found;
            }
            finally{CloseHandle(list);}
        }

        // Check the actual module path once per process lifetime, not just the file on disk.
        static readonly object sync=new object();
        static int confirmedPid;
        static long confirmedStart;
        static string confirmedPath;
        internal bool Loaded(int pid)
        {
            if(pid<=0)return false;
            try
            {
                using(var p=Process.GetProcessById(pid))
                {
                    var start=p.StartTime.ToUniversalTime().Ticks;
                    lock(sync)
                    {
                        if(confirmedPid==pid&&confirmedStart==start&&Library.Ignore.Equals(Target,confirmedPath))return true;
                        if(!HasExactModule(pid,Target)||!RenderBridge.Matches(Target,Expanded)||p.HasExited)return false;
                        confirmedPid=pid;confirmedStart=start;confirmedPath=Target;
                        return true;
                    }
                }
            }
            catch(Exception e) when(e is ArgumentException||e is InvalidOperationException||
                e is System.ComponentModel.Win32Exception||e is IOException||e is UnauthorizedAccessException)
            {return false;}
        }
    }
}
