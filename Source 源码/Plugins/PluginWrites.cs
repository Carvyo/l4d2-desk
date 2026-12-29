using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace L4D2Desk
{
    // All plugin-supplied strings remain suggestions. No I/O is performed using a hint.
    // A path is shown as present only by joining it to an independently enumerated file.
    internal sealed class OutputHint
    {
        internal const string Cfg=@"left4dead2\cfg\", Sm=PluginCatalog.Sm;
        internal readonly string Key,Method;
        readonly string prefix;
        internal bool Template=>Key.IndexOfAny(Wild)>=0;
        static readonly char[] Wild={'*','?'};
        internal OutputHint(string key,string method)
        {
            Key=key;Method=method;
            int end=key.IndexOfAny(Wild);prefix=end>=0?key.Substring(0,end):key;
        }
        internal static bool Valid(string key)
        {
            if(string.IsNullOrEmpty(key) || key.Length>320 || key.IndexOfAny(new[]{'/','\0',':','%','"','|','<','>'})>=0 ||
               key.Contains("..") || key.Any(c=>char.IsControl(c)))return false;
            if(!key.StartsWith(Cfg,StringComparison.OrdinalIgnoreCase) && !key.StartsWith(Sm,StringComparison.OrdinalIgnoreCase) &&
                !key.StartsWith(@"left4dead2\logs\",StringComparison.OrdinalIgnoreCase) && !key.StartsWith(@"left4dead2\",StringComparison.OrdinalIgnoreCase))return false;
            if(key.StartsWith(Sm,StringComparison.OrdinalIgnoreCase))
            {
                var part=key.Substring(Sm.Length).Split('\\')[0];
                if(!new[]{"configs","data","logs","translations","gamedata","cache"}.Contains(part,Library.Ignore) &&
                    key.Substring(Sm.Length).Contains("\\"))return false;
            }
            else if(!key.StartsWith(Cfg,StringComparison.OrdinalIgnoreCase) && !key.StartsWith(@"left4dead2\logs\",StringComparison.OrdinalIgnoreCase)
                   && key.Substring(@"left4dead2\".Length).Contains("\\"))return false;
            var chunks=key.Split('\\');
            if(chunks.Length>15)return false;
            for(int i=0;i<chunks.Length;i++)
            {
                string part=chunks[i];
                if(part=="" || part.Length>180 || part=="." || part.Trim()!=part || part.EndsWith(".",StringComparison.Ordinal))return false;
                if(part.IndexOfAny(Wild)>=0)
                {
                    if(i==chunks.Length-1)
                    {
                        if(part.Count(c=>c=='*')>1 || part.TakeWhile(c=>c!='*' && c!='?').Count()<2)return false;
                    }
                    else if(part!="*" || i!=4 || !key.StartsWith(Sm+@"translations\",StringComparison.OrdinalIgnoreCase))return false;
                }
                try{SafeFiles.Leaf(part.Replace('*','X').Replace('?','1'));}catch(InvalidDataException){return false;}
            }
            var last=chunks[chunks.Length-1];
            int dot=last.LastIndexOf('.');
            if(dot<0)return key.StartsWith(Sm+@"data\",StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith(Sm+@"cache\",StringComparison.OrdinalIgnoreCase) || key.StartsWith(Sm+@"logs\",StringComparison.OrdinalIgnoreCase);
            if(dot==0 || dot==last.Length-1)return false;
            return !new[]{"smx","dll","exe","bat","ps1","com","cmd","vpk","lnk","url"}.Contains(last.Substring(dot+1),Library.Ignore);
        }
        internal bool Matches(string relative)
        {
            if(!Template)return Library.Ignore.Equals(relative,Key);
            if(!relative.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return false;
            var from=Key.Split('\\');var into=relative.Split('\\');
            if(from.Length!=into.Length)return false;
            for(int i=0;i<from.Length;i++)
            {
                string a=from[i],b=into[i];
                if(a=="*"){if(b.Length<2 || b.Length>16 || !b.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_'))return false;continue;}
                int star=a.IndexOf('*');
                if(star>=0)
                {
                    if(b.Length<a.Length-1)return false;
                    a=a.Substring(0,star)+new string('*',b.Length-a.Length+1)+a.Substring(star+1);
                }
                if(a.Length!=b.Length)return false;
                for(int j=0;j<a.Length;j++)
                    if(a[j]!='*' && (a[j]=='?'?b[j]<'0' || b[j]>'9':char.ToUpperInvariant(a[j])!=char.ToUpperInvariant(b[j])))return false;
            }
            return true;
        }
    }

    // SourcePawn v1 instructions, in 32-bit cells. Decode only straight-line operands
    // at call sites and a few well-defined wrapper patterns. Never evaluate bytecode.
    // Format: alliedmodders/sourcepawn, include/smx/smx-headers.h and smx-v1-opcodes.h.
    internal sealed class PluginWrites
    {
        const int Unknown=int.MinValue;
        readonly byte[] image;
        readonly int data,len;
        readonly string[] natives;
        readonly List<OutputHint> results=new List<OutputHint>();
        readonly Dictionary<long,string> paths=new Dictionary<long,string>();
        readonly Dictionary<long,string> formatted=new Dictionary<long,string>();
        readonly Dictionary<long,string> writers=new Dictionary<long,string>();
        readonly HashSet<int> sqlite=new HashSet<int>();
        readonly List<KeyValuePair<int,int>> calls=new List<KeyValuePair<int,int>>();
        readonly int[] stack=new int[48];
        int top,proc,pri=Unknown,alt=Unknown,budget=16384;
        bool driver,db;
        static readonly byte[] lengths=Lengths();
        static byte[] Lengths()
        {
            var size=new byte[256];
            foreach(int n in new[]{0,9,23,25,27,33,34,35,36,37,42,43,46,48,65,66,67,72,73,74,75,76,78,79,80,81,82,83,84,85,86,89,90,95,96,101,102,103,104,107,108,111,112,113,116,131,132,134,137,161,164,166})size[n]=1;
            foreach(int n in new[]{1,2,3,4,7,8,10,11,12,13,14,15,16,17,18,21,22,24,39,40,41,44,45,49,51,53,54,55,56,61,62,63,64,68,69,87,88,91,92,93,105,106,109,110,114,115,117,119,120,121,123,129,133,160,162,163})size[n]=2;
            foreach(int n in new[]{19,135,154,155,156,157})size[n]=3;
            for(int n=138;n<=153;n++)size[n]=(byte)(3+(n-138)/4);
            size[169]=size[170]=6;
            for(int n=171;n<=186;n++)size[n]=1;
            return size;
        }
        PluginWrites(byte[] bytes,int begin,int size,string[] names)
        {image=bytes;data=begin;len=size;natives=names;}
        int Value(int p)=>BitConverter.ToInt32(image,p);
        string Literal(int at)
        {
            if(at<0 || at>=len || (at&3)!=0 || --budget<0)return null;
            int n=Array.IndexOf(image,(byte)0,data+at,Math.Min(len-at,241));
            if(n<0)return null;
            return Encoding.UTF8.GetString(image,data+at,n-data-at);
        }
        // Non-negative values denote global addresses/literals. Negative addresses denote
        // local buffers, so they must never alias another function's stack frame.
        long Slot(int arg)=>arg==Unknown?long.MinValue:arg>=0?arg:((long)proc<<32)|(uint)arg;
        int Arg(int index)=>index>=top?Unknown:stack[top-1-index];
        void Push(int value){if(top>=stack.Length)top=0;stack[top++]=value;}
        void Clear(){top=0;pri=alt=Unknown;}
        void Hint(string path,string method)
        {
            if(path==null || results.Count>=64)return;
            path=path.Replace('/','\\');
            if(!OutputHint.Valid(path) || results.Any(x=>Library.Ignore.Equals(x.Key,path)))return;
            results.Add(new OutputHint(path,method));
        }
        void Database(string name)
        {
            if(string.IsNullOrWhiteSpace(name) || name.Length>100 || name.StartsWith("/") || name.StartsWith("\\") ||
                !name.All(c=>char.IsLetterOrDigit(c) || c=='-' || c=='_' || c=='/'))return;
            Hint(OutputHint.Sm+@"data\sqlite\"+name+".sq3","SQLite_UseDatabase");
        }
        string Expand(int index)
        {
            string text;
            if(!formatted.TryGetValue(Slot(Arg(index)),out text))text=Literal(Arg(index));
            if(string.IsNullOrWhiteSpace(text) || text.Length>220)return null;
            int start=0;
            for(int n=0;n<6;n++)
            {
                int mark=text.IndexOf('%',start);
                if(mark<0)return text;
                if(mark==text.Length-1 || text[mark+1]!='s')return null;
                string value;int id=Arg(index+1+n);
                if(!formatted.TryGetValue(Slot(id),out value))value=Literal(id);
                if(string.IsNullOrEmpty(value))return null;
                text=text.Substring(0,mark)+value+text.Substring(mark+2);
                if(text.Length>240)return null;
                start=mark+value.Length;
            }
            return null;
        }
        void Native(string name,int argc)
        {
            if(argc<1 || argc>stack.Length || results.Count>=64 || budget<=0)return;
            switch(name)
            {
                case "AutoExecConfig":
                    if(argc!=3 || Arg(0)!=1)return;
                    string file=Literal(Arg(1)),folder=Literal(Arg(2));
                    if(file==null || folder==null || file.Length>128 || folder.Length>112 ||
                        file.StartsWith("/") || file.StartsWith("\\") || file.Contains("*") || file.Contains("?"))return;
                    string sub=folder==""?"":folder+"\\";
                    if(file==""){Hint(OutputHint.Cfg+sub+"plugin.{module}.cfg",name);return;}
                    Hint(OutputHint.Cfg+sub+file+".cfg",name);break;
                case "SQLite_UseDatabase":
                    Database(Literal(Arg(0)));break;
                case "KeyValues.SetString":case "KvSetString":
                    if(argc!=3)break;
                    string field=Literal(Arg(1));
                    if(field=="driver" && Literal(Arg(2))=="sqlite")driver=true;
                    if(field=="database" && Arg(2)==-2)db=true;
                    break;
                case "SQL_ConnectCustom":
                    if(driver && db)sqlite.Add(proc);break;
                case "FormatTime":
                    if(Arg(0)==Unknown || formatted.Count>=1024)break;
                    string format=Literal(Arg(2));
                    if(format=="%y%m%d" || format=="%Y%m%d" || format=="%Y-%m-%d")
                        formatted[Slot(Arg(0))]=format.Replace("%y","??").Replace("%Y","????").Replace("%m","??").Replace("%d","??");
                    else formatted.Remove(Slot(Arg(0)));
                    break;
                case "Format":case "FormatEx":
                    if(Arg(0)==Unknown || formatted.Count>=1024)break;
                    string pattern=Expand(2);
                    if(pattern==null)formatted.Remove(Slot(Arg(0)));
                    else formatted[Slot(Arg(0))]=pattern;
                    break;
                case "BuildPath":
                    if(argc<4 || Arg(0)!=0 || Arg(1)==Unknown || paths.Count>=512)break;
                    string path=Expand(3);
                    if(path==null || path.StartsWith("//") || path.StartsWith(@"\\") || path.IndexOf('*')>=0)
                        paths.Remove(Slot(Arg(1)));
                    else paths[Slot(Arg(1))]=OutputHint.Sm+path.TrimStart('/','\\');
                    break;
                case "OpenFile":
                    if(argc<2)return;
                    string mode=Literal(Arg(1));
                    if(string.IsNullOrEmpty(mode) || (mode[0]!='w' && mode[0]!='a' && !mode.Contains("+")))return;
                    Writer(Arg(0),"OpenFile");break;
                case "KeyValues.ExportToFile":case "KeyValuesToFile":
                    Writer(Arg(1),"KeyValues.ExportToFile");break;
                case "LogToFileEx":case "LogToFile":
                    Writer(Arg(0),name);break;
            }
        }
        void Writer(int address,string method)
        {
            if(address==Unknown)return;
            string path;
            if(paths.TryGetValue(Slot(address),out path))Hint(path,"BuildPath + "+method);
            else
            {
                string direct=Literal(address);
                if(!string.IsNullOrEmpty(direct) && (direct.StartsWith("cfg/",StringComparison.OrdinalIgnoreCase) ||
                    direct.StartsWith("addons/sourcemod/",StringComparison.OrdinalIgnoreCase) ||
                    direct.StartsWith("logs/",StringComparison.OrdinalIgnoreCase)))Hint(@"left4dead2\"+direct,method);
                if(address>=0 && writers.Count<256)writers[address]=method;
            }
        }
        bool Decode(int begin,int end)
        {
            int steps=0;
            for(int p=begin;p<end;)
            {
                if(++steps>400000 || end-p<4)return false;
                int op=Value(p);
                if(op<0 || op>=lengths.Length)return false;
                int count=lengths[op];
                if(op==130)
                {
                    if(end-p<12 || Value(p+4)<0 || Value(p+4)>32768)return false;
                    count=3+Value(p+4)*2;
                }
                if(count==0 || count>(end-p)/4)return false;
                int a=count>1?Value(p+4):0;
                switch(op)
                {
                    case 46: proc=p-begin;driver=db=false;Clear();break;
                    case 11:pri=a>=0?a:Unknown;break;
                    case 12:alt=a>=0?a:Unknown;break;
                    case 13:pri=a<0?a:Unknown;break;
                    case 14:alt=a<0?a:Unknown;break;
                    case 3:pri=a==12?-2:Unknown;break; // first function argument, not a string
                    case 4:alt=Unknown;break;
                    case 89:pri=0;break;
                    case 90:alt=0;break;
                    case 33:pri=alt;break;
                    case 34:alt=pri;break;
                    case 35:int old=pri;pri=alt;alt=old;break;
                    case 36:Push(pri);break;
                    case 37:Push(alt);break;
                    case 39:Push(a>=0?a:Unknown);break;
                    case 40:case 41:Push(Unknown);break;
                    case 133:Push(a<0?a:Unknown);break;
                    case 49:
                        if(Arg(0)==3 && Arg(1)>=0 && calls.Count<4096)
                            calls.Add(new KeyValuePair<int,int>(a,Arg(1)));
                        Clear();break;
                    case 135:
                        if(a<0 || a>=natives.Length)return false;
                        int n=Value(p+8);
                        if(n>0 && top>0)
                        {
                            top=Math.Min(top,n);
                            Native(natives[a],n);
                        }
                        Clear();break;
                    case 134:break;
                    case 137:Clear();break;
                    default:
                        if(op>=138 && op<=153)
                        {
                            int type=(op-138)%4;
                            for(int i=1;i<count;i++)
                            {
                                int arg=Value(p+i*4);
                                Push(type==0 && arg>=0 || type==3 && arg<0?arg:Unknown);
                            }
                        }
                        else Clear();
                        break;
                }
                p+=count*4;
            }
            foreach(var call in calls)if(sqlite.Contains(call.Key))Database(Literal(call.Value));
            // Globals may be initialized in a different function than the writer.
            foreach(var address in writers)
            {
                string path;
                if(paths.TryGetValue(address.Key,out path))Hint(path,"BuildPath + "+address.Value);
            }
            return true;
        }
        internal static void Inspect(SmxInfo info,byte[] image,int data,int length,int section,string[] names)
        {
            if(section<=0 || !names.Any(n=>n=="AutoExecConfig" || n=="SQL_ConnectCustom" || n=="SQLite_UseDatabase" ||
                n=="OpenFile" || n=="LogToFile" || n=="LogToFileEx" || n=="KeyValuesToFile" || n=="KeyValues.ExportToFile"))return;
            int start=BitConverter.ToInt32(image,section),size=BitConverter.ToInt32(image,section+4);
            if(size<16 || start<0 || size>image.Length-start || image[start+4]!=4 || image[start+5]<9 || image[start+5]>14)return;
            int offset=BitConverter.ToInt32(image,start+12),bytes=BitConverter.ToInt32(image,start);
            if(offset<16 || offset>size || bytes<4 || bytes>size-offset || bytes%4!=0)return;
            var reader=new PluginWrites(image,data,length,names);
            if(reader.Decode(start+offset,start+offset+bytes))info.Outputs.AddRange(reader.results);
        }
    }
}
