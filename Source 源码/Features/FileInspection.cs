using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed class FileInspection
    {
        internal string Title,Info;
        internal readonly List<string> Lines=new List<string>();
        internal static bool Allowed(DiskItem item)
        {
            if(item==null || item.Missing || item.Folder)return false;
            if(item.Type=="VPK")return true;
            return item.Type=="SMX" || ConfigFile.Allowed(item.Relative) ||
                Library.Ignore.Equals(item.Relative,Checklist) || Library.Ignore.Equals(item.Relative,@"left4dead2\gameinfo.txt") ||
                item.Type=="VMT" || item.Type=="NUT" || item.Type=="SP" || item.Type=="INC";
        }
        static readonly Regex Sensitive=new Regex(@"(password|passwd|auth[_-]?key|access[_-]?key|apikey|api[_-]?key|token|private[_-]?key|login|credential|secret|rcon|steam[_-]?id|webhook|authorization|bearer|cookie|client[_-]?id|https?://[^\s]*@|密码|密钥)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static FileInspection Inspect(string root,DiskItem item,CancellationToken token)
        {
            Assert(Allowed(item),Ui.T("此文件类型仅提供定位和校验。"));
            string path=FileTree.Resolve(root,item.Relative);
            string stamp=Stamp(path);var info=new FileInfo(path);
            Assert(info.Length==item.Length && info.LastWriteTime==item.Time,Ui.T("文件已经变化，请先刷新。"));
            token.ThrowIfCancellationRequested();
            var result=new FileInspection { Title=item.Name };
            if(item.Type=="VPK")
            {
                if(Regex.IsMatch(item.Name,@"_[0-9]{3}\.vpk\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                {
                    string index=item.Name.Substring(0,item.Name.Length-7)+"dir.vpk";
                    string sibling=Path.Combine(Path.GetDirectoryName(path),index);
                    if(Exists(sibling))
                    {
                        Regular(sibling);
                        ushort number=ushort.Parse(item.Name.Substring(item.Name.Length-7,3),System.Globalization.CultureInfo.InvariantCulture);
                        Assert(!Vpk.Read(sibling,token).Volumes.ContainsKey(number),Ui.T("这是外部分卷，请打开资源目录包 ")+index);
                    }
                    Assert(Vpk.HasHeader(path),Ui.T("未找到独立的资源目录，请核对分卷和目录包。"));
                }
                var bag=new ScanResult();var entries=new AssetIndex(bag);
                var metadata=Vpk.Read(path,token,entries.Add);
                result.Info=(metadata.Title==""?Ui.T("VPK 资源目录"):metadata.Title)+"    ·    "+metadata.Assets.ToString("N0")+Ui.T(" 项    ·    只读索引")+
                    (entries.Truncated?Ui.T("（部分）"):"")+(metadata.SeparateVolumes?Ui.T("    ·    有外部分卷"):"");
                result.Lines.AddRange(entries.Items.Select(e=>e.Caption));
            }
            else if(item.Type=="SMX")
            {
                var raw=Read(path,16777216);
                result.Info="SMX    ·    "+SmxImports.Inspect(raw);
                result.Lines.Add("SHA-256    "+Hash(raw));
                result.Lines.Add(Ui.T("文件位置    ")+item.Relative);
                result.Lines.Add(Ui.T("仅核对文件头与段目录，未加载插件代码。格式有效不能证明文件可信或能在当前环境运行。"));
            }
            else if(ConfigFile.Allowed(item.Relative))
            {
                var config=ConfigFile.Parse(item.Name,Read(path,524288));
                result.Info=config.Title+Ui.T("    ·    只读数值预览");
                foreach(var value in config.Options)result.Lines.Add(value.Key+"    =    "+value.Current+"    ·    "+value.Condition);
            }
            else
            {
                var text=Library.Decode(Read(path,1048576));Assert(!text.Contains("\0"),Ui.T("内容不适合作为文本预览。"));
                result.Info=Ui.T("文本预览    ·    不执行文件中的指令");
                int n=0;
                using(var reader=new StringReader(text))
                {
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        token.ThrowIfCancellationRequested();
                        if(++n>25000){result.Info+=Ui.T("    ·    显示前 25,000 行");break;}
                        string clean=Sensitive.IsMatch(line)?Ui.T("［已隐藏可能含凭据的整行］"):Library.Clean(line,1000);
                        result.Lines.Add(n.ToString().PadLeft(5)+"    "+clean);
                    }
                }
            }
            Assert(Stamp(path)==stamp,Ui.T("预览时文件发生变化，请刷新后重试。"));
            return result;
        }
        internal string Select(string query,out int count)
        {
            string q=query.Trim();count=0;
            var output=new StringBuilder();
            foreach(string line in Lines)
            {
                if(q!="" && line.IndexOf(q,StringComparison.OrdinalIgnoreCase)<0)continue;
                if(++count<=1500 && output.Length<200000)output.AppendLine(line);
            }
            if(count==0)return Ui.T("没有找到匹配的内容。");
            if(count>1500 || output.Length>=200000)output.AppendLine(Ui.T("\n显示已截断，请进一步筛选。"));
            return output.ToString();
        }
    }

    internal sealed class EqualFiles
    {
        static bool Package(DiskItem x)=>!x.Folder && !x.Missing && x.Length>0 && (x.Type=="VPK" || x.Type=="BSP" || x.Type=="SMX");
        internal static FileTree Find(string root,string folder,CancellationToken token,Action<string> progress)
        {
            var scan=FileTree.ReadFolder(root,folder,true,token);
            var result=new FileTree {Folder=folder,Recursive=true,Limited=scan.Limited,Skipped=scan.Skipped};
            var candidates=scan.Items.Where(Package).GroupBy(x=>x.Length).Where(g=>g.Count()>1).OrderByDescending(g=>g.Key).ToList();
            int checkedFiles=0,total=candidates.Sum(g=>g.Count()),group=0;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            foreach(var bucket in candidates)
            {
                var hashes=new Dictionary<string,List<DiskItem>>(StringComparer.Ordinal);
                foreach(var item in bucket)
                {
                    token.ThrowIfCancellationRequested();
                    if(checkedFiles++==0 || clock.ElapsedMilliseconds>160)
                    {
                        progress(Ui.T("正在按内容核对  ")+checkedFiles+" / "+total+"    ·    "+item.Name);
                        clock.Restart();
                    }
                    string digest;
                    try {digest=FileTree.Fingerprint(root,item,token);}
                    catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                    {result.Skipped++;continue;}
                    List<DiskItem> members;
                    if(!hashes.TryGetValue(digest,out members))hashes[digest]=members=new List<DiskItem>();
                    members.Add(item);
                }
                foreach(var groupFiles in hashes.Values.Where(items=>items.Count>=2))
                {
                    group++;
                    foreach(var row in groupFiles)
                    {
                        row.Delta=Ui.T("相同 ")+group;row.Duplicate=group;
                        result.Items.Add(row);result.Bytes+=row.Length;
                    }
                }
            }
            return result;
        }
    }
}
