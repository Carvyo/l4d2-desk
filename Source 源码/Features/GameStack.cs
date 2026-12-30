using System;
using System.IO;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // The reserve comes from the PE32 EXE. Enlarging a DLL's stack field or the
    // exception handling guarantee cannot change the initial game thread's stack.
    // Change only two data fields in a private, fingerprinted copy of one build.
    internal sealed class GameStack
    {
        internal const int Capacity=2*1024*1024;
        const int Initial=1024*1024, ReserveAt=320, SumAt=312, StockSum=0x616C1;
#if VERIFICATION
        // A non-executable byte array for validation and interrupted launch tests.
        internal const int Size=384;
        internal static byte[] Fixture(bool larger=false)
        {
            var bytes=new byte[Size];
            BitConverter.GetBytes(larger?Capacity:Initial).CopyTo(bytes,ReserveAt);
            BitConverter.GetBytes(4096).CopyTo(bytes,ReserveAt+4);
            BitConverter.GetBytes(larger?0x616D1:StockSum).CopyTo(bytes,SumAt);
            return bytes;
        }
        internal static readonly string Original=Hash(Fixture()),Expanded=Hash(Fixture(true));
#else
        internal const int Size=365056;
        internal const string Original="C1007187E05ED681173B1C44C043980EDF72DFCB2183AD90EC8E6D874D1B14E3";
        internal const string Expanded="3BD609063369E1610A4E8A23EFB7021AEE642FEB5C94407C49154242DB2450D6";
#endif
        internal static readonly string Unsupported=Ui.T("启动程序和已验证版本不匹配，无法临时扩容线程栈。");
        internal static readonly string Conflict=Ui.T("启动文件或备份与本局不符，已保留现场。请检查 bin\\DeskRender 中的原件。");
        internal readonly string Root,Exe,Backup,Stage;
        internal string Ticket=>"STACK1|"+Expanded;
        internal GameStack(string root)
        {
            Root=root;
            Exe=Path.Combine(root,"left4dead2.exe");
            var folder=Path.Combine(root,@"bin\DeskRender");
            Backup=Path.Combine(folder,"launcher-original.bin");
            Stage=Path.Combine(folder,"launcher-stage.bin");
        }
        internal static GameStack Decode(string root,string line)
        {
            var stack=new GameStack(root);
            Assert(line==stack.Ticket,Ui.T("无法核对启动副本版本，保留原件与还原记录。"));
            return stack;
        }
        static bool Match(string path,string fingerprint)
        {
            return Exists(path)&&new FileInfo(path).Length==Size&&Hash(path)==fingerprint;
        }
        internal static byte[] CopyOf(byte[] original)
        {
            Assert(BitConverter.IsLittleEndian&&original.Length==Size&&Hash(original)==Original&&
                   BitConverter.ToInt32(original,ReserveAt)==Initial&&BitConverter.ToInt32(original,ReserveAt+4)==4096&&
                   BitConverter.ToInt32(original,SumAt)==StockSum,Unsupported);
            var copy=(byte[])original.Clone();
            // This one known image changes only the high word of the reserve.
            // The result must byte-match the local EDITBIN /STACK /RELEASE reference.
            BitConverter.GetBytes(Capacity).CopyTo(copy,ReserveAt);
            BitConverter.GetBytes(StockSum+((Capacity-Initial)>>16)).CopyTo(copy,SumAt);
            Assert(Hash(copy)==Expanded,Ui.T("线程栈副本校验失败，未启动游戏。"));
            return copy;
        }
        internal void Install()
        {
            Dir(Path.GetDirectoryName(Backup));
            Expect(Backup,"-");Expect(Stage,"-");
            var bytes=CopyOf(Read(Exe,Size));
            using(var f=new FileStream(Stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(bytes,0,bytes.Length);f.Flush(true);}
            Journal.Guard(Root);
            Expect(Stage,Expanded);Expect(Exe,Original);Expect(Backup,"-");
            // Keep the EXE's identity and working directory. The source file
            // is never opened for writing. ReplaceFile keeps the exact original.
            File.Replace(Stage,Exe,Backup);
            Assert(Match(Backup,Original)&&Match(Exe,Expanded),Conflict);
        }
        internal FileStream Pin()=>PinVerified(Exe,Expanded);
        internal FileStream PinBackup()=>PinVerified(Backup,Original);
        static FileStream PinVerified(string path,string digest)
        {
            Regular(path);
            var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            try{Assert(Match(path,digest),Conflict);return file;}
            catch{file.Dispose();throw;}
        }
        internal bool Active=>Match(Exe,Expanded)&&Match(Backup,Original);
        static void Drop(string path,string hash)
        {
            if(!Exists(path))return;
            Assert(Match(path,hash),Conflict);File.Delete(path);
        }
        internal void Restore()
        {
            Dir(Root);Dir(Path.GetDirectoryName(Backup));
            // Conflicting data must never be installed or overwritten. Restore
            // the EXE before handling unrelated staging files and renderer state.
            if(Match(Exe,Expanded))
            {
                Assert(Match(Backup,Original),Conflict);
                Expect(Exe,Expanded);File.Replace(Backup,Exe,null);
            }
            Assert(Match(Exe,Original),Conflict);
            Drop(Backup,Original);Drop(Stage,Expanded);
        }
    }
}
