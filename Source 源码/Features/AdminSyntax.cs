using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // A bounded reader for the small SourceMod configuration subset used by the flat-file plugin.
    // Only derived settings and fingerprints survive a read. Never interpolate input in errors.
    internal sealed class AdminSyntax
    {
        internal sealed class Node
        {
            internal string Name,Text;
            internal readonly List<Node> Items=new List<Node>();
            internal bool Section=>Text==null;
            internal IEnumerable<Node> Named(string name)=>Items.Where(x=>Library.Ignore.Equals(x.Name,name));
            internal string Value(string name)
            {
                var found=Named(name).ToArray();
                Assert(found.Length<2 && found.All(x=>!x.Section),Ui.T("配置存在重复字段或不支持的分组。"));
                return found.Length==0?"":found[0].Text;
            }
        }
        readonly string data;
        int cursor,total;
        AdminSyntax(string data){this.data=data;}
        bool Match(char first,char second)=>cursor+1<data.Length && data[cursor]==first && data[cursor+1]==second;
        void Space()
        {
            while(cursor<data.Length)
            {
                if(char.IsWhiteSpace(data[cursor])){cursor++;continue;}
                if(Match('/','/'))
                {
                    while(cursor<data.Length && data[cursor]!='\n' && data[cursor]!='\r')cursor++;
                    continue;
                }
                if(!Match('/','*'))return;
                var end=data.IndexOf("*/",cursor+2,StringComparison.Ordinal);
                Assert(end>=0,Ui.T("配置含有未结束的注释。"));
                cursor=end+2;
            }
        }
        string Token()
        {
            Space();
            Assert(cursor<data.Length && ++total<=24000,Ui.T("配置不完整或超出解析上限。"));
            if(data[cursor]=='"')
            {
                cursor++;
                var text=new StringBuilder();
                while(cursor<data.Length)
                {
                    char c=data[cursor++];
                    if(c=='"')return text.ToString();
                    if(c=='\\' && cursor<data.Length && (data[cursor]=='\\' || data[cursor]=='"'))c=data[cursor++];
                    Assert(c!='\r' && c!='\n' && text.Length<2048,Ui.T("配置字段换行或过长。"));
                    text.Append(c);
                }
                throw new InvalidDataException(Ui.T("配置中有未结束的引号。"));
            }
            int start=cursor;
            while(cursor<data.Length && !char.IsWhiteSpace(data[cursor]) && data[cursor]!='{' &&
                data[cursor]!='}' && data[cursor]!='"' && !Match('/','/') && !Match('/','*'))cursor++;
            Assert(cursor>start && cursor-start<=2048 && data[start]!='#',Ui.T("配置存在无法解析的标记或文件引用。"));
            return data.Substring(start,cursor-start);
        }
        Node ReadNode(int level)
        {
            Assert(level<=10,Ui.T("配置的嵌套层次过多。"));
            var node=new Node{Name=Token()};
            Space();
            if(cursor==data.Length || data[cursor]!='{'){node.Text=Token();return node;}
            cursor++;
            while(true)
            {
                Space();Assert(cursor<data.Length,Ui.T("配置分组没有结束。"));
                if(data[cursor]=='}'){cursor++;return node;}
                node.Items.Add(ReadNode(level+1));
            }
        }
        internal static Node Parse(string data,string section)
        {
            var reader=new AdminSyntax(data);
            var result=reader.ReadNode(0);reader.Space();
            Assert(reader.cursor==data.Length && result.Section && result.Name==section,Ui.T("无法确认 SourceMod 配置结构。"));
            return result;
        }
    }
    internal sealed class AdminText
    {
        internal readonly string Body,NewLine;
        internal readonly Encoding Codec;
        readonly byte[] prefix;
        internal AdminText(byte[] raw)
        {
            bool bom=raw.Length>=3 && raw[0]==0xef && raw[1]==0xbb && raw[2]==0xbf;
            prefix=bom?new byte[]{0xef,0xbb,0xbf}:new byte[0];
            Codec=new UTF8Encoding(false,true);
            try{Body=Codec.GetString(raw,prefix.Length,raw.Length-prefix.Length);}
            catch(DecoderFallbackException)
            {
                Assert(!bom,Ui.T("管理员文件编码不可用。"));
                Codec=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                Body=Codec.GetString(raw);
            }
            Assert(Body.IndexOf('\0')<0 && Encode(Body).SequenceEqual(raw),Ui.T("管理员文件编码无法无损保留。"));
            NewLine=Body.Contains("\r\n")?"\r\n":Body.Contains("\n")?"\n":"\r\n";
        }
        internal byte[] Encode(string body)=>prefix.Concat(Codec.GetBytes(body)).ToArray();
        static readonly Regex Lines=new Regex(@"[^\r\n]*(?:\r\n|\n|\r|\z)");
        // SourceMod treats ; and // as comments only outside quotes.
        static readonly Regex Word=new Regex(@"(?:""(?<q>[^""]*)""|(?<v>(?:(?!//)[^"" \t;])+))",RegexOptions.CultureInvariant);
        internal IEnumerable<AdminRecord> Simple(AdminFile config)
        {
            int count=0;
            foreach(Match line in Lines.Matches(Body))
            {
                if(line.Length==0)continue;
                string text=line.Value.TrimEnd('\r','\n');
                int offset=0;
                var words=new List<Match>();
                while(offset<text.Length)
                {
                    if(text[offset]==' ' || text[offset]=='\t'){offset++;continue;}
                    if(text[offset]==';' || (text[offset]=='/' && offset+1<text.Length && text[offset+1]=='/'))break;
                    var m=Word.Match(text,offset);
                    Assert(m.Success && m.Index==offset,Ui.T("管理员简表中有未配对的引号。"));
                    offset+=m.Length;
                    Assert(offset==text.Length || text[offset]==' ' || text[offset]=='\t' || text[offset]==';' ||
                        (text[offset]=='/' && offset+1<text.Length && text[offset+1]=='/'),Ui.T("管理员字段之间缺少分隔。"));
                    words.Add(m);
                }
                if(words.Count==0)continue;
                Assert(++count<=4096 && Codec.GetByteCount(line.Value)<=253,Ui.T("管理员名单过长或存在超长条目。"));
                // All passwords, name/IP authentication and unparsed tails remain opaque.
                string auth=Value(words[0]);
                var account=SteamIdentity.Parse(auth,true);
                if(account==null)
                {
                    if(auth.StartsWith("STEAM_",StringComparison.OrdinalIgnoreCase) || auth.StartsWith("[U:",StringComparison.OrdinalIgnoreCase) ||
                        auth.StartsWith("0:") || auth.StartsWith("1:"))throw new InvalidDataException(Ui.T("有无法确认的 Steam 身份，请先核对简表。"));
                    config.Hidden++;continue;
                }
                var row=new AdminRecord {Account=account,Start=line.Index,Length=line.Length,Source="admins_simple.ini"};
                string flag=words.Count>1?Value(words[1]):"";
                if(words.Count!=2 || !config.ReadRights(flag,row) || (auth.StartsWith("STEAM_",StringComparison.OrdinalIgnoreCase) && !auth.StartsWith("STEAM_",StringComparison.Ordinal)))
                    row.Lock=Ui.T("含附加认证、特殊权限或不规范写法，保留原记录。");
                else
                {
                    row.RightsStart=line.Index+words[1].Index;row.RightsLength=words[1].Length;
                    row.Quoted=words[1].Groups["q"].Success;
                }
                yield return row;
            }
        }
        static string Value(Match m)=>m.Groups["q"].Success?m.Groups["q"].Value:m.Groups["v"].Value;
        internal byte[] Edit(AdminRecord original,SteamIdentity account,string rights,bool revoke)
        {
            string changed;
            if(revoke)changed=Body.Remove(original.Start,original.Length);
            else if(original==null)
            {
                string nl=Body.Length==0 || Body.EndsWith("\n")?"":NewLine;
                changed=Body+nl+"\""+account.Steam2+"\"\t\""+rights+"\""+NewLine;
            }
            else
            {
                var field=original.Quoted || rights.Contains(" ")?"\""+rights+"\"":rights;
                changed=Body.Remove(original.RightsStart,original.RightsLength).Insert(original.RightsStart,field);
            }
            return Encode(changed);
        }
    }
}
