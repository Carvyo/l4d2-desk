using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Only the stream directory, exception, PID and module metadata are needed.
    // Never copy a dump, inspect chat/command lines or follow a module path.
    internal sealed class CrashStamp
    {
        internal DateTime Utc;
        internal int Pid;
        internal uint Code,Offset;
        internal int Access = -1;
        internal bool NullRead;
        internal string Module = "";
        internal bool CrowdSignature=>Library.Ignore.Equals(Module,"client.dll")&&Code==0xC0000005&&Offset==0x35FE1C&&NullRead;
        internal bool StackOverflow=>Code==0xC00000FD;
        internal string Hint=>CrowdSignature?Ui.T("与密集尸潮的骨骼池耗尽样本位置相同。可在匹配版本勾选「大尸潮增强」复测。"):
            StackOverflow?(Module=="shaderapivk.dll"||Module=="shaderapidx9.dll"||Module=="studiorender.dll"?
                Ui.T("渲染时线程栈耗尽。请核对本局是否已启用「大尸潮增强」的 2 MiB 栈，并记录当时的地图和视角。"):
                Ui.T("线程栈耗尽。需核对崩溃模块和复现条件，默认栈扩容不一定适用。")):
            Ui.T("异常位置不能单独确定根因。");
        internal string Location=>Module.Length==0?Ui.T("模块未识别"):Module+" + 0x"+Offset.ToString("X",CultureInfo.InvariantCulture);
        internal static string Status(uint code)
        {
            // NTSTATUS values identify a failure category, not the responsible add-on.
            switch(code)
            {
                case 0xC0000005:return Ui.T("访问异常");
                case 0xC00000FD:return Ui.T("线程栈溢出");
                case 0xC0000017:return Ui.T("内存分配失败");
                case 0xC000001D:return Ui.T("非法指令");
                case 0xC000007B:return Ui.T("程序或组件格式不兼容");
                case 0xC0000094:return Ui.T("整数除零");
                case 0xC0000135:return Ui.T("找不到所需的动态链接库");
                case 0xC0000139:return Ui.T("找不到所需的函数入口");
                case 0xC0000142:return Ui.T("动态链接库初始化失败");
                case 0xC0000374:return Ui.T("检测到堆损坏");
                case 0xC000013A:return Ui.T("进程被中止");
                default:return "";
            }
        }
        internal string Cause=>Code!=0xC0000005?(Status(Code)!=""?Status(Code):Ui.T("异常 0x")+Code.ToString("X8",CultureInfo.InvariantCulture)):
            NullRead?Ui.T("读取空地址"):Access==0?Ui.T("读取异常"):Access==1?Ui.T("写入异常"):Access==8?Ui.T("执行异常"):Ui.T("访问异常");
        internal string Display=>Utc.ToLocalTime().ToString("MM/dd  HH:mm:ss",CultureInfo.InvariantCulture)+"    "+Location+"    ·    "+Cause;
        internal bool SameAs(CrashStamp x)=>x!=null && Module.Length!=0 && Module==x.Module && Code==x.Code && Offset==x.Offset && Access==x.Access && NullRead==x.NullRead;
        static readonly string[] Names={"left4dead2.exe","client.dll","engine.dll","server.dll","tier0.dll","d3d9.dll","shaderapidx9.dll","shaderapivk.dll",
            "dxvk_d3d9.dll","studiorender.dll","materialsystem.dll","ntdll.dll","kernelbase.dll","vstdlib.dll","vphysics.dll","launcher.dll",
            "nvd3dum.dll","atidxx32.dll","igdumdim32.dll","gameoverlayrenderer.dll"};
        internal bool KnownLocation=>Module==""?Offset==0:Names.Contains(Module);
        // A session can last hours. Link an exception to exit only if the process
        // matches and the dump is close to exit. Dump timestamps have 1 s precision.
        internal bool ValidFor(Flight f)=>Code!=0&&Pid>0&&Pid==f.Pid&&Utc-f.Start>=TimeSpan.FromSeconds(-1)&&
            Utc-f.End>=TimeSpan.FromSeconds(f.Exit==0?-5:-60)&&Utc-f.End<=TimeSpan.FromSeconds(3);
        internal static CrashStamp AtExit(IEnumerable<CrashStamp> rows,Flight f)
        {
            var matches=rows.Where(x=>x.ValidFor(f)).Take(2).ToArray();
            return matches.Length==1?matches[0]:null;
        }
        static void Seek(BinaryReader input, long position,long length)
        {
            var stream=input.BaseStream;
            if(position<0 || length<0 || position>stream.Length-length)throw new InvalidDataException();
            stream.Position=position;
        }
        internal static CrashStamp ReadHeader(Stream stream)
        {
            using(var r=new BinaryReader(stream,Encoding.ASCII,true))
            {
                Seek(r,0,32);
                if(r.ReadUInt32()!=0x504d444d || r.ReadUInt16()!=0xa793)return null;
                r.ReadUInt16();
                uint count=r.ReadUInt32(),table=r.ReadUInt32();
                r.ReadUInt32();
                var result=new CrashStamp { Utc=DateTimeOffset.FromUnixTimeSeconds(r.ReadUInt32()).UtcDateTime };
                if(count<2 || count>256 || table<32)return null;
                Seek(r,table,count*12L);
                long exc=0,images=0,pid=0,bytes=0;
                for(int i=0;i<count;i++)
                {
                    var type=r.ReadUInt32();var len=r.ReadUInt32();var start=r.ReadUInt32();
                    if(type!=6&&type!=4&&type!=15)continue;
                    if(start<32||(long)start+len>stream.Length)return null;
                    if(type==6){if(exc!=0||len<56)return null;exc=start;}
                    if(type==4){if(images!=0||len<4)return null;images=start;bytes=len;}
                    if(type==15){if(pid!=0||len<12)return null;pid=start;}
                }
                if(exc<32||images<32)return null;
                if(pid>=32)
                {
                    Seek(r,pid+4,8);
                    if((r.ReadUInt32()&1)!=0)result.Pid=r.ReadInt32();
                }
                Seek(r,exc+8,48);result.Code=r.ReadUInt32();
                Seek(r,exc+24,32);ulong ip=r.ReadUInt64();uint argc=r.ReadUInt32();r.ReadUInt32();
                if(result.Code==0xC0000005&&argc>=2&&argc<=15)
                {
                    var access=r.ReadUInt64();var pointer=r.ReadUInt64();
                    result.Access=access==0||access==1||access==8?(int)access:-1;
                    result.NullRead=result.Access==0&&pointer==0;
                }
                Seek(r,images,4);uint size=r.ReadUInt32();
                if(size==0||size>2048||size*108L+4>bytes)return null;
                Seek(r,images+4,size*108L);
                for(uint i=0;i<size;i++)
                {
                    Seek(r,images+4+108L*i,24);
                    ulong start=r.ReadUInt64();uint width=r.ReadUInt32();
                    if(ip<start||ip-start>=width)continue;
                    r.ReadUInt64();long title=r.ReadUInt32();
                    Seek(r,title,4);uint n=r.ReadUInt32();
                    if(n<2||n>4096||(n&1)!=0)break;
                    Seek(r,title+4,n);
                    var path=Encoding.Unicode.GetString(r.ReadBytes((int)n)).Replace('/','\\');
                    var name=path.Substring(path.LastIndexOf('\\')+1).ToLowerInvariant();
                    if(Names.Contains(name)){result.Module=name;result.Offset=(uint)(ip-start);}
                    break;
                }
                return result;
            }
        }
        internal static CrashStamp[] Recent(string root)=>ReadSince(root,null);
        internal static CrashStamp[] ReadSince(string root,DateTime? since)
        {
            var rows=new List<CrashStamp>();
            Dir(root);
            var names=Directory.EnumerateFiles(root,"left4dead2_crash_*.mdmp",SearchOption.TopDirectoryOnly)
                .Where(f=>Regex.IsMatch(Path.GetFileName(f),@"\Aleft4dead2_crash_[0-9]{14}_[0-9]{1,5}\.mdmp\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                .OrderByDescending(p=>p,StringComparer.Ordinal).Take(24);
            foreach(string path in names)
            {
                try
                {
                    if(since.HasValue&&File.GetLastWriteTimeUtc(path)-since.Value<TimeSpan.FromSeconds(-1))continue;
                    Regular(path);
                    using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    {
                        var record=ReadHeader(file);
                        if(record!=null)rows.Add(record);
                    }
                }
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is InvalidOperationException){}
            }
            return rows.OrderByDescending(x=>x.Utc).ToArray();
        }
    }
}
