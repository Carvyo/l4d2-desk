using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Collections.Generic;
using System.Management;
using System.Text;

namespace L4D2Desk.LocalDrops
{
    // A local game owns the lifetime of a single temporary VScript. Never write an existing path.
    // A UI action is required. No command injection, simulated keystrokes, process or configuration writes.
    internal sealed class Lease : IDisposable
    {
        const string Original="C1007187E05ED681173B1C44C043980EDF72DFCB2183AD90EC8E6D874D1B14E3";
        const string Expanded="3BD609063369E1610A4E8A23EFB7021AEE642FEB5C94407C49154242DB2450D6";
        const uint AttrOpen=0x00200000,Backup=0x02000000,AttrReparse=1024;
        const uint ReadAttributes=128,Delete=65536,Read=0x80000000;
        [StructLayout(LayoutKind.Sequential)]
        struct Info {
            public uint Flags,C0,C1,A0,A1,W0,W1,Volume,High,Low,Links,IndexHigh,IndexLow;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CommandLineToArgvW(string s,out int n);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint mode,uint attr,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info data);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int what,ref int data,uint size);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateDirectoryW(string path,IntPtr unused);
        static void Require(bool ok,string msg) { if(!ok)throw new InvalidOperationException(msg); }
        static string Digest(Stream s) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");
        }
        static string Digest(string path) {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))return Digest(f);
        }
        internal static bool Mode(string cmd) {
            if(string.IsNullOrWhiteSpace(cmd))return false;
            int n; IntPtr a=CommandLineToArgvW(cmd,out n);
            if(a==IntPtr.Zero)return false;
            try {
                bool local=false;
                for(int j=1;j<n;j++){
                    string key=Marshal.PtrToStringUni(Marshal.ReadIntPtr(a,j*IntPtr.Size));
                    if(string.Equals(key,"-insecure",StringComparison.OrdinalIgnoreCase))local=true;
                    if(string.Equals(key,"-secure",StringComparison.OrdinalIgnoreCase)||
                       string.Equals(key,"-game",StringComparison.OrdinalIgnoreCase)||
                       string.Equals(key,"-dedicated",StringComparison.OrdinalIgnoreCase))return false;
                }
                return local;
            } finally { LocalFree(a); }
        }
        static Process Current(out string root) {
            root=null;
            var all=Process.GetProcessesByName("left4dead2");
            Process keep=null;
            try {
                Require(all.Length==1,all.Length==0?"请先从管理器启动本地非 VAC 游戏，再回来准备脚本。":"发现多个游戏进程。请只保留一个本地游戏。");
                var p=all[0];
                Require(!p.HasExited && p.SessionId==Process.GetCurrentProcess().SessionId,"请在同一个桌面会话中打开游戏和工具。");
                string exe=p.MainModule.FileName;
                Require(string.Equals(Path.GetFileName(exe),"left4dead2.exe",StringComparison.OrdinalIgnoreCase),"游戏路径无法核实。");
                using(var w=new ManagementObject("Win32_Process.Handle='"+p.Id+"'")){
                    w.Get();
                    Require(!p.HasExited && string.Equals(exe,w["ExecutablePath"] as string,StringComparison.OrdinalIgnoreCase) && Mode(w["CommandLine"] as string),
                         "仅支持使用 -insecure 启动的本地游戏。请使用管理器里的独立渲染模式。");
                }
                var h=Digest(exe);
                Require(h==Original||h==Expanded,"当前游戏版本尚未验证。没有写入文件。");
                root=Path.GetDirectoryName(exe);
                Require(Path.IsPathRooted(root)&&root.Length>3&&root[1]==':'&&new DriveInfo(root.Substring(0,3)).DriveType==DriveType.Fixed,"仅支持固定磁盘中的游戏。");
                Require(File.Exists(Path.Combine(root,@"left4dead2\bin\server.dll")),"未找到本地战役组件。");
                keep=p;return p;
            } finally { foreach(var p in all)if(p!=keep)p.Dispose(); }
        }
        internal static byte[] Script() {
            using(var f=Assembly.GetExecutingAssembly().GetManifestResourceStream("DeskDrop15.nut"))
            using(var ms=new MemoryStream()){
                Require(f!=null&&f.Length>=1500&&f.Length<24000,"内置脚本不完整。");
                f.CopyTo(ms);return ms.ToArray();
            }
        }
        readonly List<SafeFileHandle> dirs=new List<SafeFileHandle>();
        readonly List<SafeFileHandle> created=new List<SafeFileHandle>();
        Process game;
        FileStream pin;
        Info id;
        string sum;
        bool wrote,done;
        internal string FileName {get;private set;}
        internal string Command => "script_execute "+Path.GetFileNameWithoutExtension(FileName);
        internal bool Ended=>game==null||game.HasExited;
        internal int GameId=>game==null?0:game.Id;

        void PinDir(string path,bool allowNew) {
            bool made=false;
            if(allowNew&&!Directory.Exists(path)){
                if(CreateDirectoryW(path,IntPtr.Zero)) made=true;
                else Require(Marshal.GetLastWin32Error()==183,"不能创建脚本目录。");
            }
            var dir=CreateFileW(path,ReadAttributes|(made?Delete:0u),3,IntPtr.Zero,3,Backup|AttrOpen,IntPtr.Zero);
            dirs.Add(dir);
            Info info;
            bool known=!dir.IsInvalid&&GetFileInformationByHandle(dir,out info)&&(info.Flags&(AttrReparse|16))==16;
            if(made&&!known)LeftFolder=true;
            Require(known,"目录不可用或包含链接。未替换现有文件。");
            if(made)created.Add(dir);
        }
        bool Same(SafeFileHandle r) {
            Info value;
            return GetFileInformationByHandle(r,out value)&&value.Links==1&&
                (value.Flags&(AttrReparse|16))==0&&value.Volume==id.Volume&&value.IndexHigh==id.IndexHigh&&value.IndexLow==id.IndexLow&&value.C0==id.C0&&value.C1==id.C1;
        }
        static string IdName() { return "desk_drop15_"+Guid.NewGuid().ToString("N").Substring(0,12); }
        void Place(string root,string name,byte[] data) {
            Require(System.Text.RegularExpressions.Regex.IsMatch(name,@"\Adesk_drop15_[a-f0-9]{12}\z"),"脚本名不合规。");
            string dir=Path.GetFullPath(root);
            var chain=new Stack<string>();
            for(var d=new DirectoryInfo(dir);d!=null&&d.Parent!=null;d=d.Parent)chain.Push(d.FullName);
            foreach(string parent in chain)PinDir(parent,false);
            dir=Path.Combine(dir,"left4dead2");PinDir(dir,false);
            foreach(string part in new[]{"scripts","vscripts"}){dir=Path.Combine(dir,part);PinDir(dir,true);}
            FileName=Path.Combine(dir,name+".nut");
            using(var buffer=new MemoryStream(data,false))sum=Digest(buffer);
            using(var write=new FileStream(FileName,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                Require(GetFileInformationByHandle(write.SafeFileHandle,out id)&&id.Links==1,"无法确认新文件的标识。");
                wrote=true;write.Write(data,0,data.Length);write.Flush(true);
            }
            pin=new FileStream(FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            Require(Same(pin.SafeFileHandle)&&Digest(pin)==sum,"写入后校验失败。");
        }

        internal bool LeftFile {get; private set;}
        internal bool LeftFolder {get;private set;}
        internal static Lease Prepare() {
            return Start(IdName());
        }
        static Lease Start(string name) {
            var l=new Lease();
            try {
                string root;
                l.game=Current(out root);
                l.Place(root,name,Script());
                Require(!l.Ended,"游戏已退出。请重新打开游戏再试。");
                return l;
            } catch(Exception ex) {
                l.Dispose();
                if(l.LeftFile||l.LeftFolder){
                    string note=l.LeftFile?"请检查文件 "+l.FileName+"。":"";
                    if(l.LeftFolder)note+="请核对游戏 left4dead2 目录下的 scripts 和 vscripts 是否留下空目录。";
                    throw new IOException("准备失败。"+note,ex);
                }
                throw;
            }
        }
        static bool Mark(SafeFileHandle h) {
            int yes=1;
            return SetFileInformationByHandle(h,4,ref yes,sizeof(int)); // FileDispositionInfo
        }
        void RemoveScript() {
            // Bind both verification and deletion to one handle; never delete a replacement by path.
            if(pin!=null)pin.Dispose();
            if(!wrote)return;
            using(var h=CreateFileW(FileName,Read|Delete,1,IntPtr.Zero,3,AttrOpen,IntPtr.Zero)) {
                if(h.IsInvalid) {
                    int code=Marshal.GetLastWin32Error();
                    LeftFile=code!=2&&code!=3;
                    return;
                }
                if(!Same(h))return;
                using(var f=new FileStream(h,FileAccess.Read)) {
                    if(f.Length>24000||Digest(f)!=sum||!Same(h))return;
                    LeftFile=!Mark(h);
                }
            }
        }
        public void Dispose() {
            if(done)return;
            done=true;
            LeftFile=wrote;
            try { RemoveScript(); } catch { LeftFile=true; }
            for(int i=dirs.Count-1;i>=0;--i) {
                var d=dirs[i];
                try {
                    // Only directories successfully created and pinned by this instance.
                    // Deletion via a directory handle refuses nonempty directories.
                    if(created.Contains(d)&&!Mark(d))LeftFolder=true;
                } catch { LeftFolder=true; }
                finally { d.Dispose(); }
            }
            if(game!=null)game.Dispose();
        }
#if VERIFICATION
        internal static Lease ForTest(string root,string name) {
            var l=new Lease();
            try { l.Place(root,name,Script());return l; }
            catch { l.Dispose();throw; }
        }
        internal static Lease LiveTest(string name){return Start(name);}
        internal void UnpinForTest(){if(pin!=null)pin.Dispose();}
#endif
    }
}
