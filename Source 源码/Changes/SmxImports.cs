using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This code never loads the plugin. It checks the outer SPFF directory and manages only copies with receipts.
    internal static class SmxImports
    {
        const string Shelf=PluginDir+@"disabled\";
        static readonly HashSet<string> Reserved=new HashSet<string>(
            ("admin-flatfile admin-sql-prefetch admin-sql-threaded adminhelp adminmenu antiflood basebans basechat basecomm basecommands basetriggers basevotes "+
            "clientprefs funcommands funvotes mapchooser nextmap nominations playercommands randomcycle reservedslots rockthevote sounds testsuite sql-admin-manager "+
            "left4dhooks LMCCore sourcescramble_manager l4d2_source_keyvalues l4d2_nativevote").Split(' '),Library.Ignore);
        internal static bool PathAllowed(string rel)
        {
            if(string.IsNullOrEmpty(rel))return false;
            string name=Path.GetFileName(rel);
            return name.Length>4 && name.EndsWith(".smx",StringComparison.OrdinalIgnoreCase) &&
                !Reserved.Contains(Path.GetFileNameWithoutExtension(name)) &&
                (Library.Ignore.Equals(rel,PluginDir+name) || Library.Ignore.Equals(rel,Shelf+name));
        }
        internal static bool HasShelf(string root)
        {
            string folder=Path.Combine(root,PluginDir.TrimEnd('\\'));
            try
            {
                return Directory.Exists(folder) && Library.Plain(folder) &&
                    Directory.GetDirectories(folder,"disabled").Any(x=>Path.GetFileName(x)=="disabled" && Library.Plain(x));
            }
            catch(Exception){return false;}
        }

        // SPFF v1: https://github.com/alliedmodders/sourcepawn/blob/master/include/smx/smx-headers.h
        // This check only validates section ranges. SmxNeeds can separately read bounded metadata.
        internal static string Inspect(byte[] raw)
        {
            Assert(raw!=null && raw.Length>=24 && raw.Length<=16777216,Ui.T("没有可用的 SMX 文件头，或文件超过 16 MB。"));
            using(var b=new BinaryReader(new MemoryStream(raw,false)))
            {
                Assert(b.ReadUInt32()==0x53504646,Ui.T("这不是已识别的 SourcePawn 插件文件。"));
                int version=b.ReadUInt16(),zip=b.ReadByte();
                Assert((version==0x0101 || version==0x0102 || version==0x0107 || version==0x0113) && zip<=1,Ui.T("暂不支持此 SMX 版本或压缩格式。"));
                uint disk=b.ReadUInt32(),image=b.ReadUInt32();int count=b.ReadByte();
                uint strings=b.ReadUInt32(),offset=b.ReadUInt32();
                Assert(count>=3 && strings>=24+12*count && strings<raw.Length && image<=67108864,Ui.T("SMX 目录越界。"));
                Assert(zip==0?image==raw.Length:disk==raw.Length && offset>strings && offset<disk && offset<image,Ui.T("SMX 文件长度与目录不符。"));
                var sections=new HashSet<string>(StringComparer.Ordinal);
                uint limit=zip==1?offset:image;
                for(int i=0;i<count;i++)
                {
                    uint name=b.ReadUInt32(),begin=b.ReadUInt32(),size=b.ReadUInt32();
                    Assert(begin>=strings && (long)begin+size<=image && (long)strings+name<limit,Ui.T("SMX 段范围不正确。"));
                    if(zip==1)Assert(begin>=offset,Ui.T("SMX 数据覆盖了目录。"));
                    int start=(int)(strings+name),end=start;
                    while(end<limit && end-start<128 && raw[end]!=0)end++;
                    Assert(end>start && end<limit && raw[end]==0,Ui.T("SMX 段名损坏。"));
                    var label=Encoding.ASCII.GetString(raw,start,end-start);
                    Assert(sections.Add(label),Ui.T("SMX 目录含重复段。"));
                    if(label==".code")Assert(size>=16,Ui.T("SMX 缺少代码段。"));
                }
                Assert(sections.Contains(".code") && sections.Contains(".data") && sections.Contains(".names"),Ui.T("SMX 缺少必需的段。"));
                return "SPFF 0x"+version.ToString("X4")+"  ·  "+count+Ui.T(" 个段  ·  ")+DeskIndex.Size(raw.Length);
            }
        }
        internal static ChangePlan Import(ScanResult r,string[] files,CancellationToken token)
        {
            Assert(files!=null && files.Length>0 && files.Length<=24,Ui.T("一次可导入 1 至 24 个独立 SMX。"));
            Assert(HasShelf(r.Root),Ui.T("请先确认本机已安装 SourceMod，并存在小写的 plugins\\disabled 目录。"));
            var p=new ChangePlan(r.Root,Ui.T("导入到停用目录   /   ")+files.Length+Ui.T(" 个 SMX"));p.Bind(r);
            var hashes=new HashSet<string>(Library.Ignore);
            p.Note(Ui.T("本次只复制到 SourceMod 的 disabled 目录。需要时再手动启用。不会安装依赖、读取脚本正文或运行插件。"));
            foreach(var path in files)
            {
                token.ThrowIfCancellationRequested();
                Regular(path);string name=Path.GetFileName(path);
                Assert(!path.StartsWith(r.Root+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("请从游戏目录外选择源文件，避免重复管理。"));
                Assert(PathAllowed(Shelf+name),Ui.T("基础插件名称受保护，或文件类型不受支持。"));
                Assert(!r.Items.Any(e=>e.Source=="JSGME" && e.Files.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0),Ui.T("旧包库已有同名插件，请从旧包库核对该文件。"));
                string active=Target(r.Root,PluginDir+name);
                p.Require(active);Assert(p.Guards[active]=="-",Ui.T("常规目录存在同名插件。"));
                var file=Read(path,16777216);
                string description=Inspect(file),hash=Hash(file);
                Assert(hashes.Add(hash),Ui.T("本批存在内容相同的插件。"));
                foreach(var old in r.PluginFiles)
                {
                    token.ThrowIfCancellationRequested();
                    Assert(!Library.Ignore.Equals(old.PathName,name),Ui.T("插件目录中存在同名插件。"));
                    if(old.Bytes==file.Length)Assert(Hash(old.Path)!=hash,Ui.T("目录中已存在同内容插件   ")+old.PathName);
                }
                p.StagePlugin(path,Shelf+name,hash);
                p.Note(Ui.T("来源   ")+path+"\n"+description+"\nSHA-256   "+hash);
            }
            p.Note(Ui.T("SMX 是可执行的游戏插件。格式和指纹核对不能证明可信或兼容。含多个依赖、扩展或配置文件的整套插件需要按作者的安装说明处理。"));
            return p;
        }
        internal static void Annotate(ScanResult scan,List<Receipt> active)
        {
            if(!active.Any(x=>x.Steps.Any(c=>c.Import)) || !HasShelf(scan.Root))return;
            foreach(var item in scan.PluginFiles.Where(e=>e.Source=="本地" && scan.Items.Contains(e) && PathAllowed(e.Id)))
            {
                if(scan.PluginFiles.Count(e=>Library.Ignore.Equals(e.PathName,item.PathName))!=1)continue;
                string name=item.PathName;
                var source=active.FirstOrDefault(t=>!t.Pending && t.Steps.Any(c=>(c.Import || c.Removing) && Library.Ignore.Equals(Path.GetFileName(c.To),name)));
                if(source==null || source.Steps.Any(c=>c.Removing && Library.Ignore.Equals(Path.GetFileName(c.To),name)))continue;
                if(scan.Items.Any(e=>e.Source=="JSGME" && e.Files.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0))continue;
                byte[] bytes=Read(item.Path,16777216);
                string hash=Hash(bytes);
                if(!Journal.Authorizes(active,source.Id,item.Id,hash))
                {
                    item.Evidence+=Ui.T("\n文件与最新导入记录不一致，保留只读。");continue;
                }
                bool on=Library.Ignore.Equals(item.Id,PluginDir+name);
                item.Stamp=hash;item.Source="手动导入";item.ImportId=source.Id;
                item.Description=Ui.T("由 L4D2 Desk 导入的独立 SourceMod 插件。请按作者说明核对依赖及游戏兼容性。");
                string original=source.Steps.First(c=>c.Import && Library.Ignore.Equals(Path.GetFileName(c.To),name)).Source;
                item.Evidence=Inspect(bytes)+Ui.T("\n原文件   ")+original+"\nSHA-256   "+hash+Ui.T("\n内容与本机导入记录一致。插件加载结果需要在游戏中确认。");
                item.ActionName=on?"停用插件":"启用插件";item.Attention=false;item.BlockReason="";
                item.Origin=Ui.T("当前位于")+(on?Ui.T("常规"):Ui.T("停用"))+Ui.T("目录。");
            }
        }
        internal static void Validate(ScanResult r, Entry e, ChangePlan p)
        {
            Assert(r.Items.Contains(e) && r.PluginFiles.Contains(e) && HasShelf(r.Root) && e.Source=="手动导入" &&
                e.ImportId!="" && PathAllowed(e.Id) && Library.Ignore.Equals(Target(r.Root,e.Id),e.Path) &&
                Journal.Authorizes(Journal.History(r.Root),e.ImportId,e.Id,e.Stamp),Ui.T("独立插件的身份或导入记录无法核对。"));
            p.Require(e.Path);
            Assert(p.Guards[e.Path]==e.Stamp,Ui.T("插件内容发生变化，请重新扫描。"));
            string other=Target(r.Root,(e.SwitchState==true?Shelf:PluginDir)+e.PathName);
            p.Require(other);Assert(p.Guards[other]=="-",Ui.T("另一个插件目录已存在同名文件。"));
        }
        internal static void Plan(ScanResult scan,Entry e,ChangePlan p)
        {
            Validate(scan,e,p);
            string to=(e.SwitchState==true?Shelf:PluginDir)+e.PathName;
            p.Move(e.Id,to);
            Assert(p.Changes.Last().Before==e.Stamp,Ui.T("预览期间插件已变化。"));
            p.Note((e.SwitchState==true?Ui.T("停用    "):Ui.T("启用    "))+e.PathName+"\nSHA-256   "+e.Stamp);
        }
    }
}
