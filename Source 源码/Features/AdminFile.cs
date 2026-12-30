using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed class AdminRecord
    {
        internal SteamIdentity Account;
        internal string Source,Flags="",Group="",Lock="";
        internal int Start,Length,RightsStart,RightsLength,Level;
        internal bool Quoted;
        internal bool Writable=>Lock=="";
        internal string Label=>Group!=""?"@"+Group:Flags;
        public string Title=>Account.Steam2;
        public string Summary=>Writable?(Group==""?Ui.T("权限  ")+Flags:Ui.T("组  ")+Group)+Ui.T("   ·   免疫 ")+Level:Ui.T("只读   ·   ")+Source;
    }
    internal sealed class AdminFlag
    {
        internal string Key,Label;
        internal char Letter;
        internal bool Sensitive=>Key=="root" || Key=="rcon" || Key=="config" || Key=="cheats" || Key=="cvars" || Key=="password";
    }
    internal sealed class AdminGroup
    {
        internal string Name,Flags;
        internal int Level;
    }
    internal sealed class AdminFile
    {
        internal const string DirectoryKey=AddonsDir+@"sourcemod\configs\";
        const string Complex=DirectoryKey+"admins.cfg",GroupsFile=DirectoryKey+"admin_groups.cfg",LevelFile=DirectoryKey+"admin_levels.cfg";
        static readonly string[] Keys=("reservation generic kick ban unban slay changemap cvars config chat vote password rcon cheats "+
            "custom1 custom2 custom3 custom4 custom5 custom6 root").Split(' ');
        static readonly string[] Names=("预留位置 基础管理 踢出玩家 封禁玩家 解除封禁 处置玩家 更换地图 修改变量 执行配置 管理聊天 发起投票 设置密码 "+
            "远程控制 作弊命令 自定义1 自定义2 自定义3 自定义4 自定义5 自定义6 全部权限").Split(' ');
        internal readonly List<AdminFlag> Definitions=new List<AdminFlag>();
        internal readonly List<AdminRecord> Records=new List<AdminRecord>();
        internal readonly List<AdminGroup> Groups=new List<AdminGroup>();
        readonly Dictionary<string,string> stamps=new Dictionary<string,string>(Library.Ignore);
        internal string Problem="",Root;
        internal int Hidden;
        internal bool Editable=>Problem=="";
        internal AdminRecord Find(SteamIdentity account)=>account==null?null:Records.FirstOrDefault(x=>x.Account.Id==account.Id);
        internal string FlagsFor(params string[] keys)=>new string(Definitions.Where(f=>keys.Contains(f.Key)).Select(f=>f.Letter).ToArray());
        internal string Describe(string value)
        {
            if(value.StartsWith("@",StringComparison.Ordinal))
            {
                var g=Groups.FirstOrDefault(x=>"@"+x.Name==value);
                if(g==null)return Ui.T("未识别的组");
                return Ui.T("继承「")+g.Name+Ui.T("」  ·  ")+Describe(g.Flags)+Ui.T("  ·  组免疫 ")+g.Level;
            }
            if(Definitions.Any(f=>f.Key=="root" && value.Contains(f.Letter)))return Ui.T("全部权限（包括远程控制）");
            return string.Join(Ui.T("、"),Definitions.Where(f=>value.Contains(f.Letter)).Select(f=>f.Label));
        }
        internal bool FullAccess(string rights)
        {
            if(string.IsNullOrEmpty(rights))return false;
            if(rights.StartsWith("@",StringComparison.Ordinal))
                rights=Groups.FirstOrDefault(g=>"@"+g.Name==rights)?.Flags??"";
            return Definitions.Any(f=>f.Key=="root" && rights.Contains(f.Letter));
        }
        internal string SavedAccess(SteamIdentity target)
        {
            if(!Editable||target==null)return "";
            var row=Find(target);
            if(row==null)return Ui.T("名单中尚无这个账号。");
            if(!row.Writable)return row.Lock;
            var role=FullAccess(row.Label)?Ui.T("房主权限"):Ui.T("部分权限");
            return Ui.T("已保存  ·  ")+role+"  ·  "+(row.Level>0?row.Level+":":"")+row.Label;
        }

        // These are optional commands, not authorization providers. Restoring
        // them must never activate an admin database or change anyone's roles.
        static readonly string[] Tools={"adminmenu.smx","basecommands.smx"};
        internal readonly List<string> MissingTools=new List<string>();
        internal string ToolStatus="";
        internal bool SeparateRoot;
        void CheckTools()
        {
            bool conflict=false;
            var report=new List<string>();
            foreach(var name in Tools)
            {
                try
                {
                    string active=Path.Combine(Root,PluginDir+name);
                    string disabled=Path.Combine(Root,PluginCatalog.Off+name);
                    if(Exists(active))
                    {
                        Regular(active);
                        if(Exists(disabled)||new FileInfo(active).Length==0)
                        {
                            conflict=true;
                            report.Add(name+Ui.T(" 文件异常或有重复副本"));
                        }
                        continue;
                    }
                    MissingTools.Add(name);
                    report.Add(name+(Exists(disabled)?Ui.T(" 已停用"):Ui.T(" 缺失")));
                }
                catch(Exception){conflict=true;report.Add(name+Ui.T(" 无法核对"));}
            }
            if(conflict)MissingTools.Clear();
            ToolStatus=string.Join("  ·  ",report);
            try{SeparateRoot=Exists(Path.Combine(Root,PluginDir+"l4d2_admins_simple.smx"));}
            catch(Exception){SeparateRoot=false;}
        }
        internal ChangePlan RestoreTools(ScanResult scan,CancellationToken token)
        {
            Assert(Editable&&scan.Root==Root&&MissingTools.Count>0&&scan.Setup?.Base.Active==true,
                Ui.T("请先核对管理员配置和 Windows 插件平台。"));
            var p=new ChangePlan(Root,Ui.T("恢复管理员菜单与命令")){Linked=true};
            p.Bind(scan);
            RequireAdminFiles(p,token);
            var platform=scan.Setup.Base;
            foreach(var key in PluginSetup.Core)
            {
                var path=Path.Combine(Root,key);
                PluginRules.Single(path);p.Require(path,token);
                Assert(p.Guards[path]==platform.Spec.Files[key],Ui.T("现用平台版本与清单不同，未混装管理组件。"));
            }
            foreach(string name in Tools)
            {
                string key=PluginDir+name,off=PluginCatalog.Off+name;
                string active=Path.Combine(Root,key),disabled=Path.Combine(Root,off);
                p.Require(active,token);p.Require(disabled,token);
                if(!MissingTools.Contains(name))
                {
                    Assert(p.Guards[active]!="-"&&p.Guards[disabled]=="-",Ui.T("管理员文件或插件已变化，请重新扫描。"));
                    continue;
                }
                Assert(p.Guards[active]=="-",Ui.T("管理员文件或插件已变化，请重新扫描。"));
                if(p.Guards[disabled]!="-")
                {
                    PluginRules.Single(disabled);
                    Assert(p.Guards[disabled]==platform.Spec.Files[key],Ui.T("停用的管理组件与平台版本不同，已保留原件。"));
                    p.Move(off,key);
                    Assert(p.Changes.Last().Before==platform.Spec.Files[key],Ui.T("管理员文件或插件已变化，请重新扫描。"));
                }
                else
                {
                    Assert(platform.Owner!=null,Ui.T("请先从「插件安装」连接含 Windows 平台的 JSGME 插件库。"));
                    p.Deploy(platform.Spec,platform.Owner.Path,key,token);
                }
                p.Packages.Add(Ui.T("恢复    ")+name);
            }
            p.PrepareFolders();
            p.Note(Ui.T("只恢复缺少的管理命令。不会修改权限、账号或认证插件。"));
            return p;
        }
        internal bool Elevated(string value)
        {
            if(value.StartsWith("@",StringComparison.Ordinal))value=Groups.FirstOrDefault(g=>"@"+g.Name==value)?.Flags??"";
            return Definitions.Any(f=>f.Sensitive && value.Contains(f.Letter));
        }
        internal static bool ValidLevel(string text)=>text!=null && Regex.IsMatch(text,@"\A(?:0|[1-9][0-9]{0,2})\z");
        bool ValidFlags(string value)=>value!="" && value.Length<=Definitions.Count && value.Distinct().Count()==value.Length && value.All(c=>Definitions.Any(f=>f.Letter==c));
        internal bool ReadRights(string value,AdminRecord row)
        {
            var m=Regex.Match(value,@"\A(?:(?<i>[0-9]{1,3}):?)?(?<p>[a-z]+|@[^:]+)\z");
            if(!m.Success)return false;
            var immunity=m.Groups["i"].Success?m.Groups["i"].Value:"0";
            if(!ValidLevel(immunity))return false;
            row.Level=int.Parse(immunity,CultureInfo.InvariantCulture);
            var rights=m.Groups["p"].Value;
            if(rights.StartsWith("@",StringComparison.Ordinal))
            {
                var group=Groups.SingleOrDefault(x=>"@"+x.Name==rights);
                if(group==null)return false;
                row.Group=group.Name;
            }
            else
            {
                if(!ValidFlags(rights))return false;
                row.Flags=rights;
            }
            return true;
        }
        void ReadLevels(AdminSyntax.Node root)
        {
            var list=root.Named("Flags").Where(n=>n.Section).ToList();
            Assert(list.Count==1,Ui.T("找不到完整的权限字母表。"));
            var flags=list[0];
            for(int i=0;i<Keys.Length;i++)
            {
                var value=flags.Value(Keys[i]);
                Assert(value.Length==1 && value[0]>='a' && value[0]<='z' && !Definitions.Any(x=>x.Letter==value[0]),Ui.T("权限字母有缺失、重复或无法识别的映射。"));
                Definitions.Add(new AdminFlag{Key=Keys[i],Label=Ui.T(Names[i]),Letter=value[0]});
            }
            Assert(flags.Items.Count==Definitions.Count,Ui.T("权限字母表中有额外定义，无法确认映射。"));
        }
        void ReadGroups(AdminSyntax.Node root)
        {
            foreach(var node in root.Items.Where(x=>x.Section))
            {
                // Only simple, uniquely named groups can be assigned. Their definition is never rewritten.
                if(!Regex.IsMatch(node.Name,@"\A[A-Za-z0-9_\p{L}][A-Za-z0-9_\p{L} .-]{0,29}\z") ||
                    node.Name.Trim()!=node.Name || Encoding.UTF8.GetByteCount(node.Name)>48 || root.Named(node.Name).Count()!=1)continue;
                if(node.Items.Any(x=>x.Name!="flags" && x.Name!="immunity" && !(x.Section && x.Name=="Overrides" && x.Items.Count==0)))continue;
                string flags=node.Value("flags"),level=node.Value("immunity");
                if(level=="")level="0";
                if(!ValidFlags(flags) || !ValidLevel(level))continue;
                Groups.Add(new AdminGroup{Name=node.Name,Flags=flags,Level=int.Parse(level,CultureInfo.InvariantCulture)});
            }
        }
        void ReadComplex(AdminSyntax.Node root)
        {
            foreach(var node in root.Items)
            {
                Assert(node.Section,Ui.T("admins.cfg 中有未知的顶层项目。"));
                string auth=node.Value("auth");
                if(!Library.Ignore.Equals(auth,"steam")){Hidden++;continue;}
                var key=node.Value("identity");
                var account=SteamIdentity.Parse(key,true)??(key.Length==17?SteamIdentity.Parse(key):null);
                Assert(account!=null,Ui.T("admins.cfg 含有无法核对的 Steam 身份。"));
                Records.Add(new AdminRecord {Account=account,Source="admins.cfg",Lock=Ui.T("由 admins.cfg 管理。请在原文件里调整，避免重复授权。")});
            }
        }
        string Fingerprint(string key,bool required)
        {
            string path=Path.Combine(Root,key);
            Assert(!required || Exists(path),Ui.T("缺少 ")+Path.GetFileName(key)+Ui.T("。"));
            if(Exists(path))
            {
                Regular(path);
                Assert(new FileInfo(path).Length<=16777216,Ui.T("插件文件过大。"));
            }
            return stamps[key]=Optional(path);
        }
        byte[] Load(string key,bool required)
        {
            string path=Path.Combine(Root,key);
            if(!required && !Exists(path)){stamps[key]="-";return null;}
            Assert(Exists(path),Ui.T("缺少 ")+Path.GetFileName(key)+Ui.T("。"));
            if(key==AdminList)PluginRules.Single(path);
            byte[] bytes=Read(path,1048576);
            stamps[key]=Hash(bytes);return bytes;
        }
        void ReadConfig(string key,string root,bool required,Action<AdminSyntax.Node> interpret)
        {
            try
            {
                var raw=Load(key,required);
                if(raw==null || (!required && raw.Length==0))return;
                var body=new AdminText(raw).Body;
                interpret(AdminSyntax.Parse(body,root));
            }
            catch(Exception){throw new InvalidDataException(Ui.T("无法完整核对 ")+Path.GetFileName(key)+Ui.T("，已保留原文件。"));}
        }
        void Initialize(out byte[] raw)
        {
            if(!Exists(Path.Combine(Root,PluginDir+"admin-flatfile.smx"))&&Exists(Path.Combine(Root,PluginCatalog.Off+"admin-flatfile.smx")))
                throw new InvalidDataException(Ui.T("admin-flatfile.smx 已停用，本机管理员名单不会由它加载。请先核对服务器使用的认证方式。"));
            Assert(Fingerprint(PluginDir+"admin-flatfile.smx",true)!="-" && new FileInfo(Path.Combine(Root,PluginDir+"admin-flatfile.smx")).Length>0,
                Ui.T("未找到标准的本地管理员读取插件。"));
            foreach(string name in new[]{@"disabled\admin-flatfile.smx","admin-sql-prefetch.smx","admin-sql-threaded.smx"})
                Assert(Fingerprint(PluginDir+name,false)=="-",Ui.T("同时检测到其他管理员加载方式或重复插件，无法确认授权来源。"));
            ReadConfig(LevelFile,"Levels",true,ReadLevels);
            ReadConfig(GroupsFile,"Groups",false,ReadGroups);
            ReadConfig(Complex,"Admins",false,ReadComplex);
            raw=Load(AdminList,true);
            var simple=new AdminText(raw);
            Records.AddRange(simple.Simple(this));
            foreach(var group in Records.GroupBy(x=>x.Account.Id).Where(x=>x.Count()>1))
                foreach(var row in group)row.Lock=Ui.T("同一个账号有重复记录。请先核对两份管理员文件。");
        }
        internal static AdminFile Inspect(string root)
        {
            var file=new AdminFile{Root=root};
            file.CheckTools();
            try
            {
                byte[] raw;file.Initialize(out raw);
            }
            catch(InvalidDataException ex){file.Problem=ex.Message;}
            catch(Exception){file.Problem=Ui.T("管理员配置不可读或编码不受支持。请核对 SourceMod 安装。");}
            if(!file.Editable){file.Records.Clear();file.Groups.Clear();}
            return file;
        }
        // Keep the selected authorization method unchanged until the preview
        // is applied, even when only the optional menu is being restored.
        void RequireAdminFiles(ChangePlan plan,CancellationToken token)
        {
            foreach(var pair in stamps)
            {
                token.ThrowIfCancellationRequested();
                string file=Path.Combine(Root,pair.Key);plan.Require(file,token);
                Assert(plan.Guards[file]==pair.Value,Ui.T("预览时配置有变化，请重新扫描。"));
            }
        }
        internal ChangePlan Plan(ScanResult scan,SteamIdentity target,string rights,int level,bool revoke,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert(Editable && scan.Root==Root && target!=null,Ui.T("管理员页面已过期，请重新扫描。"));
            var original=Find(target);
            Assert((original!=null || !revoke) && (original==null || original.Writable),Ui.T("这条管理员记录不可直接调整。"));
            string action=revoke?Ui.T("移除管理员"):original==null?Ui.T("添加管理员"):Ui.T("修改管理员权限");
            var plan=new ChangePlan(scan.Root,action+"   ·   SourceMod");plan.Bind(scan);
            var fresh=new AdminFile{Root=Root};
            byte[] raw;fresh.Initialize(out raw);
            Assert(stamps.Count==fresh.stamps.Count && stamps.All(x=>fresh.stamps.ContainsKey(x.Key) && fresh.stamps[x.Key]==x.Value),
                Ui.T("管理员文件或插件已变化，请重新扫描。"));
            RequireAdminFiles(plan,token);
            original=fresh.Find(target);
            Assert(original==null || original.Writable,Ui.T("记录由其他认证方式管理，无法修改。"));
            string compiled=(level==0?"":level.ToString(CultureInfo.InvariantCulture)+":")+rights;
            var next=new AdminRecord();
            if(!revoke)
            {
                Assert(level>=0 && level<=999 && fresh.ReadRights(compiled,next) && next.Level==level && next.Label==rights &&
                    Encoding.UTF8.GetByteCount(compiled)<64,Ui.T("权限组合或免疫等级不正确。"));
                Assert(original==null || next.Level!=original.Level || next.Label!=original.Label,Ui.T("没有权限改动。"));
            }
            var editor=new AdminText(raw);
            byte[] changed=editor.Edit(original,target,compiled,revoke);
            var after=new AdminText(changed).Simple(fresh).Where(x=>x.Account.Id==target.Id).ToList();
            Assert(revoke?after.Count==0:after.Count==1 && after[0].Writable && after[0].Level==level && after[0].Label==rights,
                Ui.T("无法无损生成管理员记录。"));
            plan.Admins(raw,changed);
            plan.Note(Ui.T("目标账号    ")+target.Steam2+"    /    "+target.Steam64);
            if(original!=null)plan.Note(Ui.T("原权限    ")+original.Label+Ui.T("    ·    免疫 ")+original.Level+"    ·    "+fresh.Describe(original.Label));
            if(!revoke)
            {
                plan.Note(Ui.T("新权限    ")+rights+Ui.T("    ·    免疫 ")+level+"    ·    "+fresh.Describe(rights));
                plan.AdminHigh=fresh.Elevated(rights);
                if(plan.AdminHigh)
                    plan.Note(Ui.T("包含高权限。请确认账号归属，并核对是否确实需要这些权限。"));
            }
            plan.Note(Ui.T("仅修改本机 admins_simple.ini 中该账号的记录。管理员文件的备份由当前 Windows 账户加密。游戏重启后请用 sm_admin 核实菜单和实际权限。"));
            return plan;
        }
    }
}
