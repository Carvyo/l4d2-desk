using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq;
namespace L4D2Desk.LocalDrops
{
    internal static class Check {
        static int n;
        static void Expect(bool ok,string s) {
            if(!ok)throw new InvalidOperationException(s);
            n++;
        }
        static void Refuse(Action f,string s){
            try { f(); } catch(Exception e)when(e is IOException||e is InvalidOperationException){n++;return;}
            throw new InvalidOperationException("Expected refusal "+s);
        }
        static void CreateFile(string p, string s) {
            using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var t=Encoding.UTF8.GetBytes(s);
                f.Write(t,0,t.Length);
            }
        }
        static string Home {get{return Path.GetDirectoryName(typeof(Check).Assembly.Location);}}
        static int Main(string[] args) {
            try {
                if(args.Length==2&&args[0]=="--fixture") {
                    using(var l=Lease.LiveTest(args[1])) {
                        string flag=Path.Combine(Home,args[1]);
                        CreateFile(flag+".ready",l.Command+"\n"+l.FileName);
                        var t=Stopwatch.StartNew();
                        while(!l.Ended&&t.Elapsed.TotalSeconds<560) System.Threading.Thread.Sleep(150);
                        bool ended=l.Ended;
                        l.Dispose();
                        Expect(ended&&!l.LeftFile&&!File.Exists(l.FileName),"game lifetime cleanup");
                        CreateFile(flag+".complete","ok");
                        return 0;
                    }
                }
                Expect(args.Length==0,"no arguments");
                Expect(Lease.Mode("\"X:\\Test Game\\left4dead2.exe\" -insecure -windowed +sv_lan 1"),"insecure");
                Expect(Lease.Mode("left4dead2.exe \"-InSeCuRe\""),"quoted");
                foreach(string s in new[]{"","-insecure","left4dead2.exe","test -insecurex","test +connect x","test -secure -insecure","test -insecure -game xxx","test -dedicated -insecure","test \"xyz -insecure\""})Expect(!Lease.Mode(s),s);
                var full=Path.Combine(Home,"Test-"+Guid.NewGuid().ToString("N"));
                string product=Path.Combine(full,"left4dead2"),scripts=Path.Combine(product,"scripts"),vs=Path.Combine(scripts,"vscripts");
                Directory.CreateDirectory(product);
                string id="desk_drop15_8c95f9acd123",file=Path.Combine(vs,id+".nut");
                var original=Lease.Script();
                Expect(original.Length>5000&&original.Length<24000,"script length");
                foreach(string s in new[]{"..\\desk_drop15_8c95f9acd123",id+"\n","other",id+".nut","desk_drop15_123"})Refuse(()=>Lease.ForTest(full,s),"invalid name");
                using(var l=Lease.ForTest(full,id)) {
                    Expect(l.Command=="script_execute "+id&&file==l.FileName,"command");
                    Expect(File.ReadAllBytes(file).SequenceEqual(original),"roundtrip");
                    Refuse(()=>Lease.ForTest(full,id),"no overwrite");
                    Refuse(()=>{using(File.OpenWrite(file)){}}, "read lock");
                    Expect(File.Exists(file),"preserve existing");
                    l.Dispose();l.Dispose();
                    Expect(!l.LeftFile&&!l.LeftFolder&&!Directory.Exists(scripts),"empty directory cleanup");
                }
                Directory.CreateDirectory(scripts);
                using(var l=Lease.ForTest(full,id)){
                    CreateFile(Path.Combine(vs,"keep.txt"),"keep");
                    l.Dispose();
                    Expect(!File.Exists(file)&&!l.LeftFile&&l.LeftFolder&&File.ReadAllText(Path.Combine(vs,"keep.txt"))=="keep","unrelated directory contents");
                }
                using(var l=Lease.ForTest(full,id)){
                    l.UnpinForTest();File.AppendAllText(file,"any");
                    l.Dispose();
                    Expect(l.LeftFile&&File.ReadAllText(file).EndsWith("any"),"preserve modified file");
                }
                using(var l=Lease.ForTest(full,"desk_drop15_0123456789ab")){
                    l.UnpinForTest();
                    File.Move(l.FileName,l.FileName+".mine");
                    File.Copy(l.FileName+".mine",l.FileName,false);
                    l.Dispose();
                    Expect(l.LeftFile&&File.Exists(l.FileName),"preserve replacement");
                }
                Console.WriteLine("lease tests passed "+n);
                return 0;
            } catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
