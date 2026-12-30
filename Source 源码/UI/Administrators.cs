using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        AdminFile admins;
        AdminRecord editing;
        bool changingAdmin;
        string currentRights="",initialRights="",initialLevel="";
        readonly Dictionary<char,CheckBox> rightsBoxes=new Dictionary<char,CheckBox>();
        static readonly string[] IdNames={"UID","Steam2","Steam3","Steam64"};
        SteamIdentity MyAccount=>Box("SteamUsers").SelectedItem as SteamIdentity;
        SteamIdentity DraftAccount=>SteamIdentity.Parse(Field("AdminInput").Text);
        bool AdminDirty=>admins!=null && admins.Editable && !changingAdmin && (editing==null || editing.Writable) &&
            ((editing==null && Field("AdminInput").Text.Trim().Length!=0) ||
            initialRights!=currentRights || initialLevel!=Field("AdminLevel").Text);
        bool CanLeaveAdmin()=>!AdminDirty || Confirm(Ui.T("切换账号"),Ui.T("当前管理员草稿还没有保存。要放弃这份草稿并切换吗？"));
#if VERIFICATION
        internal Func<LocalSteam> TestSteam { get;set; }
#endif
        void ConnectAdmins()
        {
            Button("ConfigAdmins").Click+=delegate {OpenPage("Admins");};
            Button("AdminVotes").Click+=delegate {OpenAdminSettings("basevotes.cfg");};
            Button("AdminCommands").Click+=delegate {OpenAdminSettings("funcommands.cfg");};
            Button("GoAdmins").Click+=delegate {OpenPage("Admins");};
            Button("RefreshIdentity").Click+=delegate {LoadLocalIdentity();};
            Box("SteamUsers").SelectionChanged+=delegate {if(!changingAdmin)PaintIdentity();};
            foreach(string name in IdNames)Button("Copy"+name).Click+=delegate {
                if(MyAccount!=null)CopyText(IdValue(MyAccount,name));
            };
            Button("UseIdentity").Click+=delegate {
                var id=MyAccount;
                if(id==null || admins==null)return;
                if(DraftAccount?.Id==id.Id && editing==null && admins.Find(id)==null)return;
                if(CanLeaveAdmin())ShowAdmin(admins.Find(id),id);
            };
            Button("OwnerPreset").Click+=delegate {
                if(!Button("OwnerPreset").IsEnabled||DraftAccount==null)return;
                Box("AdminRole").SelectedIndex=2;
                Field("AdminLevel").BringIntoView();
            };
            Button("RestoreAdminTools").Click+=delegate {
                if(!Button("RestoreAdminTools").IsEnabled)return;
                var current=admins;var scan=data;
                Manage(null,false,false,ct=>current.RestoreTools(scan,ct));
            };
            Button("AdminFolder").Click+=delegate {
                if(!Ready)return;
                var path=Path.Combine(data.Root,editing?.Source=="admins.cfg"?AdminFile.DirectoryKey+"admins.cfg":AdminList);
                RevealGame(path);
            };
            Button("AddAdmin").Click+=delegate {
                if(CanLeaveAdmin()){ShowAdmin(null);Field("AdminInput").Focus();}
            };
            Button("ResetAdmin").Click+=delegate {ShowAdmin(editing);};
            Button("OpenExistingAdmin").Click+=delegate {
                var row=admins?.Find(DraftAccount);if(row!=null)ShowAdmin(row);
            };
            List("AdminRoster").SelectionChanged+=delegate {
                if(changingAdmin || admins==null)return;
                var row=List("AdminRoster").SelectedItem as AdminRecord;
                if(row==null || editing==row)return;
                if(CanLeaveAdmin())ShowAdmin(row);
                else
                {
                    changingAdmin=true;List("AdminRoster").SelectedItem=editing;changingAdmin=false;
                }
            };
            Field("AdminInput").TextChanged+=delegate {AdminStatus();};
            Field("AdminLevel").TextChanged+=delegate {AdminStatus();};
            Box("AdminRole").SelectionChanged+=delegate {ChooseRole();};
            Button("ApplyAdmin").Click+=delegate {PreviewAdmin(false);};
            Button("RevokeAdmin").Click+=delegate {PreviewAdmin(true);};
        }
        void OpenAdminSettings(string name)
        {
            var match=data?.Configs.FirstOrDefault(x=>Library.Ignore.Equals(x.File,name));
            if(match!=null)ShowOptions(match);
        }
        static string IdValue(SteamIdentity id,string name)
        {
            if(id==null)return "";
            switch(name)
            {
                case "UID":return id.Account;
                case "Steam2":return id.Steam2;
                case "Steam3":return id.Steam3;
                case "Steam64":return id.Steam64;
                default:return "";
            }
        }
        void LoadLocalIdentity()
        {
            changingAdmin=true;
#if VERIFICATION
            var list=TestSteam!=null?TestSteam():LocalSteam.Discover();
#else
            var list=LocalSteam.Discover();
#endif
            var box=Box("SteamUsers");
            box.ItemsSource=list.Accounts;box.SelectedItem=list.Suggested;box.IsEnabled=list.Accounts.Count>0;
            Text("LocalStatus").Text=list.Status;
            Text("SelectSteamHint").Text=list.Accounts.Count==0?Ui.T("暂无本机账号"):Ui.T("选择本机账号");
            changingAdmin=false;
            PaintIdentity();
        }
        void PaintIdentity()
        {
            var user=MyAccount;
            foreach(var field in IdNames)
            {
                string value=IdValue(user,field);
                var label=Text("Mine"+field);label.Text=value;label.ToolTip=value;
                Button("Copy"+field).IsEnabled=user!=null;
            }
            Text("SelectSteamHint").Visibility=Show(user==null);
            Get<Border>("MyIds").Visibility=Show(user!=null);
            if(!changingAdmin)AdminStatus();
        }
        void ClearAdmins()
        {
            changingAdmin=true;
            admins=null;editing=null;rightsBoxes.Clear();
            Box("SteamUsers").ItemsSource=null;
            List("AdminRoster").ItemsSource=null;
            Box("AdminRole").ItemsSource=null;
            Field("AdminInput").Clear();Text("AdminCount").Text="";
            Get<UniformGrid>("AdminFlags").Children.Clear();
            Text("AdminParsed").Text="";Text("AdminRoleHint").Text="";
            PaintIdentity();
            changingAdmin=false;
        }
        void OpenAdmins()
        {
            if(data==null)return;
            if(admins!=null){AdminStatus();return;}
            changingAdmin=true;
            admins=AdminFile.Inspect(data.Root);
            Button("AdminVotes").Visibility=Show(data.Configs.Any(x=>Library.Ignore.Equals(x.File,"basevotes.cfg")));
            Button("AdminCommands").Visibility=Show(data.Configs.Any(x=>Library.Ignore.Equals(x.File,"funcommands.cfg")));
            var list=List("AdminRoster");
            list.ItemsSource=admins.Records.OrderBy(x=>x.Account.Id).ToArray();
            string count=admins.Editable?admins.Records.Count.ToString():"";
            Text("AdminCount").Text=count=="0"?"":count;
            Text("AdminRosterCount").Text=Ui.T("管理员名单")+(count==""?"":"   "+count);
            Text("AdminProtected").Text=admins.Hidden+Ui.T(" 条其他身份记录已隐藏");
            Text("AdminProtected").Visibility=Show(admins.Hidden!=0);
            Text("NoAdmins").Text=admins.Editable?Ui.T("还没有 Steam 管理员\n从右侧添加第一个账号"):Ui.T("暂时无法读取名单");
            Text("NoAdmins").Visibility=Show(admins.Records.Count==0);
            var roles=new List<string>{Ui.T("基础管理   ·   管理菜单"),Ui.T("日常管理   ·   踢出、聊天、投票"),Ui.T("房主   ·   完整权限"),Ui.T("自定义   ·   逐项选择")};
            roles.AddRange(admins.Groups.Select(g=>Ui.T("权限组   ·   ")+g.Name));
            Box("AdminRole").ItemsSource=roles;
            var flags=Get<UniformGrid>("AdminFlags");
            foreach(var flag in admins.Definitions.Where(x=>x.Key!="root"))
            {
                var row=new StackPanel {Orientation=Orientation.Horizontal};
                var label=new TextBlock {Text=flag.Letter.ToString(),VerticalAlignment=VerticalAlignment.Center,
                    FontFamily=new FontFamily("Cascadia Mono, Consolas"),FontSize=13,Width=17};
                label.SetResourceReference(TextBlock.ForegroundProperty,flag.Sensitive?"Accent":"Quiet");
                row.Children.Add(label);
                row.Children.Add(new TextBlock {Text=flag.Label,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
                var option=new CheckBox {Content=row,Tag=flag.Letter,MinHeight=34,VerticalContentAlignment=VerticalAlignment.Center,
                    ToolTip=flag.Letter+"   "+flag.Label+"   ·   "+flag.Key+(flag.Sensitive?Ui.T("（高权限）"):"")};
                rightsBoxes.Add(flag.Letter,option);flags.Children.Add(option);
                option.Click+=delegate {
                    if(changingAdmin || !flags.IsEnabled)return;
                    currentRights=new string(admins.Definitions.Where(f=>rightsBoxes.ContainsKey(f.Letter) &&
                        rightsBoxes[f.Letter].IsChecked==true).Select(f=>f.Letter).ToArray());
                    changingAdmin=true;Box("AdminRole").SelectedIndex=3;changingAdmin=false;
                    AdminStatus();
                };
            }
            changingAdmin=false;
            LoadLocalIdentity();
            ShowAdmin(null);
        }
        string BaseFlags=>admins.FlagsFor("generic");
        string DailyFlags=>admins.FlagsFor("generic","kick","chat","vote");
        string RootFlags=>admins.FlagsFor("root");
        void ShowAdmin(AdminRecord row,SteamIdentity populate=null)
        {
            if(admins==null)return;
            changingAdmin=true;editing=row;
            List("AdminRoster").SelectedItem=row;
            if(row!=null)List("AdminRoster").ScrollIntoView(row);
            Field("AdminInput").IsReadOnly=row!=null || !admins.Editable;
            Field("AdminInput").Text=(row?.Account??populate)?.Steam2??"";
            initialLevel=Field("AdminLevel").Text=(row?.Level??0).ToString(CultureInfo.InvariantCulture);
            initialRights=currentRights=row?.Label??BaseFlags;
            var inherited=admins.Groups.FindIndex(g=>"@"+g.Name==currentRights);
            int index=inherited>=0?4+inherited:currentRights==BaseFlags?0:currentRights==DailyFlags?1:
                RootFlags!="" && currentRights.Contains(RootFlags)?2:3;
            Box("AdminRole").SelectedIndex=row!=null && !row.Writable || !admins.Editable?-1:index;
            Text("AdminHeading").Text=!admins.Editable?Ui.T("管理员设置"):row==null?Ui.T("添加管理员"):row.Writable?Ui.T("编辑管理员"):Ui.T("查看管理员");
            Text("AdminDocument").Text="SourceMod   /   "+(row?.Source??"admins_simple.ini");
            Text("AdminReason").Text=!admins.Editable?admins.Problem+Ui.T("  本机身份仍可复制。"):row?.Lock??"";
            Get<Border>("AdminAdvice").Visibility=Show(Text("AdminReason").Text!="");
            Button("AddAdmin").IsEnabled=admins.Editable;
            var doc=Path.Combine(data.Root,AdminFile.DirectoryKey,row?.Source??"admins_simple.ini");
            Button("AdminFolder").IsEnabled=File.Exists(doc);
            Get<ScrollViewer>("AdminScroll").ScrollToTop();
            changingAdmin=false;
            AdminStatus();
        }
        void ChooseRole()
        {
            if(changingAdmin || admins==null)return;
            int selected=Box("AdminRole").SelectedIndex;
            if(selected<0)return;
            changingAdmin=true;
            bool previousRoot=RootFlags!="" && currentRights.Contains(RootFlags) && !currentRights.StartsWith("@");
            switch(selected)
            {
                case 0:currentRights=BaseFlags;break;
                case 1:currentRights=DailyFlags;break;
                case 2:
                    currentRights=RootFlags;
                    if(!AdminFile.ValidLevel(Field("AdminLevel").Text)||int.Parse(Field("AdminLevel").Text,CultureInfo.InvariantCulture)<99)
                        Field("AdminLevel").Text="99";
                    break;
                case 3:
                    if(previousRoot || currentRights.StartsWith("@"))currentRights=BaseFlags;
                    break;
                default:currentRights="@"+admins.Groups[selected-4].Name;break;
            }
            if(selected!=2 && previousRoot && Field("AdminLevel").Text=="99")Field("AdminLevel").Text="0";
            changingAdmin=false;
            AdminStatus();
        }
        void AdminStatus()
        {
            if(changingAdmin || admins==null)return;
            bool writable=admins.Editable && (editing==null || editing.Writable);
            string entry=Field("AdminInput").Text.Trim(),level=Field("AdminLevel").Text;
            var target=DraftAccount;
            bool conflict=editing==null && target!=null && admins.Find(target)!=null;
            bool valid=AdminFile.ValidLevel(level);
            Text("AdminInputHint").Visibility=Show(entry=="");
            Button("OpenExistingAdmin").Visibility=Show(conflict);
            Text("AdminParsed").Text=conflict?Ui.T("此账号已在名单里，不能重复添加。"):
                entry==""?Ui.T("支持 UID、SteamID2、SteamID3、SteamID64。请勿使用临时 #userid。"):
                target==null?Ui.T("无法识别，请检查账号格式和数字范围。"):
                target.Steam3+"    ·    "+target.Steam64+(MyAccount?.Id==target.Id?Ui.T("    ·    本机匹配"):"");
            Text("AdminParsed").SetResourceReference(TextBlock.ForegroundProperty,conflict?"Accent":entry!="" && target==null?"Danger":target!=null?"Positive":"Quiet");
            bool rootRole=writable && RootFlags!="" && currentRights.Contains(RootFlags) && !currentRights.StartsWith("@");
            var group=admins.Groups.FirstOrDefault(g=>"@"+g.Name==currentRights);
            string effective=group?.Flags??currentRights;
            bool all=admins.FullAccess(currentRights);
            bool elevated=admins.Elevated(currentRights);
            var panel=Get<UniformGrid>("AdminFlags");
            panel.IsEnabled=writable && !rootRole && group==null;
            foreach(var item in rightsBoxes)item.Value.IsChecked=writable && (all || effective.Contains(item.Key));
            Text("FlagCount").Text=all?Ui.T("全部权限"):group!=null?Ui.T("继承权限组"):Ui.T("已选 ")+rightsBoxes.Count(x=>x.Value.IsChecked==true);
            Get<Grid>("RolePick").IsEnabled=writable;
            Text("AdminRoleHint").Text=!writable?Ui.T("这条记录的权限由配置文件管理。"):
                !valid?Ui.T("免疫等级应为 0 至 999 的整数。"):currentRights==""?Ui.T("请勾选至少一项权限。"):
                elevated?Ui.T("高权限   ·   ")+admins.Describe(currentRights)+Ui.T("，请确认只授予可信账号。"):
                currentRights==BaseFlags?Ui.T("基础管理仅提供通用权限。踢出、封禁等操作需要另选相应权限。"):
                admins.Describe(currentRights);
            bool warning=elevated || !valid || currentRights=="";
            Get<Border>("RightsBand").SetResourceReference(Border.BackgroundProperty,warning?"Warm":"Blue");
            Text("AdminRoleHint").SetResourceReference(TextBlock.ForegroundProperty,warning?"Accent":"Info");
            var code=valid && currentRights!=""?(level=="0"?"":level+":")+currentRights:"";
            Text("AdminFooterSummary").Text=!writable?Ui.T("仅查看"):editing!=null?"":code==""?Ui.T("请核对权限"):Ui.T("权限代码   ")+code;
            Button("ApplyAdmin").IsEnabled=CanWrite && writable && !conflict && target!=null && code!="" && AdminDirty;
            Button("RevokeAdmin").Visibility=Show(editing!=null && writable);
            Button("RevokeAdmin").IsEnabled=CanWrite && editing!=null && writable;
            Button("ResetAdmin").IsEnabled=AdminDirty;
            var own=admins.Find(MyAccount);
            var identity=Button("UseIdentity");
            identity.Content=own!=null?Ui.T("查看本机权限"):Ui.T("填入本机");
            identity.ToolTip=own!=null?Ui.T("查看本机权限"):Ui.T("将左侧账号填入草稿，尚未授权");
            System.Windows.Automation.AutomationProperties.SetName(identity,
                own!=null?Ui.T("查看本机权限"):Ui.T("填入本机 Steam 账号"));
            identity.IsEnabled=MyAccount!=null && admins.Editable && (editing==null||editing!=own);
            AccessSummary(target,writable,conflict,all);
        }
        void AccessSummary(SteamIdentity target,bool writable,bool conflict,bool full)
        {
            var existing=admins.Find(target??MyAccount);
            bool showAccount=target==null&&Field("AdminInput").Text.Trim().Length==0&&admins.Editable&&existing!=null;
            if(showAccount)
                Text("SavedAccess").Text=Ui.T("本机账号  ·  ")+admins.SavedAccess(MyAccount);
            else
            {
                string saved=admins.SavedAccess(target);
                Text("SavedAccess").Text=saved!=""?saved:Ui.T("管理员检查");
            }
            bool showFull=showAccount||conflict?existing!=null&&existing.Writable&&admins.FullAccess(existing.Label):full;
            bool present=admins.ToolStatus!="";
            string tip=!admins.Editable?Ui.T("请先核对管理员名单的读取方式。"):
                (showAccount||target!=null)&&existing!=null&&!existing.Writable?Ui.T("这条记录的权限由配置文件管理。"):
                showFull&&present?Ui.T("房主权限不会补装菜单和命令。请先核对下方组件，再重启本地游戏。"):
                showFull?Ui.T("房主包括所有 SourceMod 权限。重启本地游戏后用 sm_who 核对，用 sm_admin 打开菜单。"):
                Ui.T("基础管理只开放部分功能。提高免疫等级不会增加权限。");
            if(!showAccount&&AdminDirty&&target!=null&&!conflict)tip=Ui.T("草稿尚未应用。")+Ui.Gap+tip;
            if(admins.SeparateRoot)tip+=Ui.T("  !root 由独立插件授权，请核对 l4d2_admins_simple.cfg。");
            Text("AccessHint").Text=tip;
            Get<Border>("AccessPanel").Visibility=Show(admins.Editable||present);
            Get<DockPanel>("MenuProblem").Visibility=Show(present);
            Text("AdminTools").Text=admins.ToolStatus;
            bool restore=admins.Editable&&admins.MissingTools.Count>0&&data.Setup?.Base.Active==true;
            Button("RestoreAdminTools").Visibility=Show(restore);
            Button("RestoreAdminTools").IsEnabled=restore&&CanWrite;
            bool draft=writable&&target!=null&&!conflict&&!full&&RootFlags!="";
            Button("OwnerPreset").Visibility=Show(draft);
            Button("OwnerPreset").IsEnabled=draft&&Ready;
        }
        void PreviewAdmin(bool revoke)
        {
            if(!CanWrite || admins==null || !(revoke?Button("RevokeAdmin"):Button("ApplyAdmin")).IsEnabled)return;
            var scan=data;var source=admins;var id=DraftAccount;
            var rights=currentRights;
            int level=revoke?0:int.Parse(Field("AdminLevel").Text,CultureInfo.InvariantCulture);
            Manage(null,false,false,ct=>source.Plan(scan,id,rights,level,revoke,ct),admin:true);
        }
    }
}
