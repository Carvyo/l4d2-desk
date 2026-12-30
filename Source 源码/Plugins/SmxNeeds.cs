using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Static SourceMod metadata only. No plugin is loaded. An untrusted declaration is a
    // lookup hint, never a path or permission to copy anything from an arbitrary location.
    // See sourcepawn/include/smx and the SharedPlugin / Extension structs in core.inc.
    internal sealed class SmxNeed
    {
        internal readonly string File,LibraryName,Signal;
        internal readonly bool Required,Extension;
        internal SmxNeed(string file,bool required,bool extension,string libraryName="",string signal="")
        {File=file;Required=required;Extension=extension;LibraryName=libraryName;Signal=signal;}
    }

    internal sealed class SmxInfo
    {
        internal readonly List<SmxNeed> Needs=new List<SmxNeed>();
        internal readonly List<OutputHint> Outputs=new List<OutputHint>();
        internal readonly HashSet<string> Natives=new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> Publics=new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> Symbols=new HashSet<string>(StringComparer.Ordinal);
        internal bool Registers(string library)=>library.Length!=0 && Natives.Contains("RegPluginLibrary") && Symbols.Contains(library);
    }
    internal static class SmxNeeds
    {
        static readonly HashSet<string> WeaponForwards=new HashSet<string>(new[]{
            "WH_OnMeleeSwing","WH_OnStartThrow","WH_OnReadyingThrow","WH_OnGetRateOfFire",
            "WH_OnReloadModifier","WH_OnDeployModifier"},StringComparer.Ordinal);
        const int Limit=16*1024*1024;
        static int I(byte[] a,int p)=>BitConverter.ToInt32(a,p);
        static string CString(byte[] data,int pos,int end)
        {
            Assert(pos>=0 && end<=data.Length && pos<end,Ui.T("SMX 元数据偏移不正确。"));
            int n=Array.IndexOf(data,(byte)0,pos,Math.Min(256,end-pos));
            Assert(n>=pos,Ui.T("SMX 元数据缺少终止符。"));
            return Encoding.ASCII.GetString(data,pos,n-pos);
        }
        static byte[] Inflate(byte[] raw)
        {
            if(raw[6]==0)return raw;
            int off=I(raw,20),length=I(raw,11);
            Assert(length>off && length<=Limit && off<=raw.Length-6 && (raw[off]&15)==8 &&
                (raw[off+1]&32)==0 && (raw[off]*256+raw[off+1])%31==0,Ui.T("SMX 压缩格式不受支持。"));
            var data=new byte[length];
            Buffer.BlockCopy(raw,0,data,0,off);
            using(var stream=new MemoryStream(raw,off+2,raw.Length-off-6,false))
            using(var decoder=new DeflateStream(stream,CompressionMode.Decompress))
            {
                int p=off;
                while(p<data.Length)
                {
                    int next=decoder.Read(data,p,data.Length-p);
                    Assert(next!=0,Ui.T("SMX 压缩数据提前结束。"));p+=next;
                }
                Assert(decoder.ReadByte()==-1,Ui.T("SMX 展开数据超出目录范围。"));
            }
            uint a=1,b=0;
            for(int i=off;i<data.Length;i++){a=(a+data[i])%65521;b=(b+a)%65521;}
            int last=raw.Length-4;
            Assert(((b<<16)|a)==(uint)(raw[last]<<24|raw[last+1]<<16|raw[last+2]<<8|raw[last+3]),Ui.T("SMX 压缩数据校验失败。"));
            return data;
        }
        static void Functions(Dictionary<string,int> sections,string key,byte[] data,int names,int end,HashSet<string> dst,List<string> ordered=null)
        {
            int sec;
            if(!sections.TryGetValue(key,out sec))return;
            int start=I(data,sec),size=I(data,sec+4),stride=key==".natives"?4:8;
            Assert(size%stride==0 && size/stride<=32768,Ui.T("SMX 函数表范围异常。"));
            for(int i=start+stride-4;i<start+size;i+=stride)
            {
                int ptr=I(data,i);
                Assert(ptr>=0 && ptr<end-names,Ui.T("SMX 函数名偏移无效。"));
                string name=CString(data,names+ptr,end);
                dst.Add(name);ordered?.Add(name);
            }
        }
        // Retain only symbol-like literals. Do not expose arbitrary plugin data in the UI or logs.
        static void Literals(byte[] data,int begin,int len,HashSet<string> dst)
        {
            int start=begin;
            for(int i=begin;i<begin+len;i++)
            {
                int c=data[i];
                if(c==0 && i>start && i-start<=120 && dst.Count<16384)
                    dst.Add(Encoding.ASCII.GetString(data,start,i-start));
                if(!((c>='a' && c<='z') || (c>='A' && c<='Z') || (c>='0' && c<='9') || c=='_' || c=='.' || c=='-'))
                    start=i+1;
            }
        }
        internal static List<SmxNeed> Read(byte[] raw)=>Inspect(raw).Needs;
        internal static SmxInfo Inspect(byte[] raw)
        {
            SmxImports.Inspect(raw);
            var info=new SmxInfo();
            var list=info.Needs;
            var sections=new Dictionary<string,int>(StringComparer.Ordinal);
            int strings=I(raw,16),total=raw[15];
            for(int i=0;i<total;i++)
            {
                int p=24+12*i;
                sections.Add(CString(raw,checked(strings+I(raw,p)),raw.Length),p+4);
            }
            int v;
            byte[] data=Inflate(raw);
            int ns=sections[".names"],ds=sections[".data"];
            int names=I(data,ns),namesEnd=checked(names+I(data,ns+4));
            var imports=new List<string>();
            Functions(sections,".natives",data,names,namesEnd,info.Natives,imports);
            Functions(sections,".publics",data,names,namesEnd,info.Publics);
            int start=I(data,ds),size=I(data,ds+4);
            int table=sections.TryGetValue(".pubvars",out v)?I(data,v):0,bytes=table!=0?I(data,v+4):0;
            Assert(size>=12 && bytes>=0 && bytes<=8192*8 && bytes%8==0,Ui.T("SMX 公共变量目录不完整。"));
            int ofs=I(data,start+8),len=I(data,start);
            Assert(ofs>=12 && ofs<=size && len>=0 && len<=size-ofs,Ui.T("SMX 数据段范围不正确。"));
            int content=start+ofs;
            Literals(data,content,len,info.Symbols);
            if(sections.TryGetValue(".code",out v))PluginWrites.Inspect(info,data,content,len,v,imports.ToArray());
            for(int i=table;i<table+bytes;i+=8)
            {
                int name=I(data,i+4);
                Assert(name>=0 && name<namesEnd-names,Ui.T("SMX 变量名无效。"));
                var key=CString(data,names+name,namesEnd);
                bool ext=key.StartsWith("__ext_",StringComparison.Ordinal);
                if(!ext && !key.StartsWith("__pl_",StringComparison.Ordinal))continue;
                int ptr=I(data,i);
                Assert(ptr>=0 && ptr<=len-(ext?16:12) && list.Count<256,Ui.T("SMX 前置记录超出范围。"));
                int file=I(data,content+ptr+4),flag=I(data,content+ptr+(ext?12:8));
                Assert(file>=0 && file<len && (flag==0 || flag==1),Ui.T("SMX 前置记录无效。"));
                string label=CString(data,content+file,content+len);
                if(ext && label=="core")continue;
                Assert(Regex.IsMatch(label,@"\A[a-zA-Z0-9_][a-zA-Z0-9_+.-]{0,119}\z") && !label.Contains(".."),Ui.T("SMX 前置名称不受支持。"));
                int lib=I(data,content+ptr);
                Assert(lib>=0 && lib<len,Ui.T("SMX 库标识超出范围。"));
                var id=CString(data,content+lib,content+len);
                if(!Regex.IsMatch(id,@"\A[A-Za-z0-9_.+-]{1,100}\z"))id="";
                list.Add(new SmxNeed(label,flag==1,ext,id,ext?"扩展声明":"库声明"));
            }
            // A forward-only library may deliberately omit SharedPlugin. Only match callbacks
            // that the audited provider actually publishes, never an arbitrary WH_ prefix.
            var forward=info.Publics.FirstOrDefault(n=>WeaponForwards.Contains(n));
            if(forward!=null && !info.Registers("WeaponHandling"))
                list.Add(new SmxNeed("WeaponHandling.smx",true,false,"WeaponHandling",forward+Ui.T(" 回调")));
            return info;
        }
    }
}
