using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed class InstallationRow
    {
        internal SetupItem Item;
        public string Label=>Item.Title;
        public string Subtitle=>Item.SourceFile!=""?(Item.Owner.OutsideLibrary?"JSGME  ·  "+Path.GetFileName(Item.SourceFile):Ui.T("独立文件  ·  已检查")):Item.Platform?"MetaMod:Source  +  SourceMod":
            Item.External?Ui.T("手动导入  ·  SMX"):Item.Code.Count==0?Item.Spec.HasNative?Ui.T("本地扩展  ·  Windows"):Ui.T("本地补丁  ·  SourceScramble"):
            string.Join("  ·  ",Item.Code.Keys.Select(Path.GetFileName));
        public string Status=>Item.Block!=""?Ui.T("需处理"):Item.Active && Item.CanInstall?Ui.T("缺前置"):Item.Active?Ui.T("已启用"):Item.State==InstallState.Disabled?Ui.T("已停用"):Ui.T("可安装");
        public string Tone=>Item.Block!=""?"warn":Item.Active && !Item.CanInstall?"ok":Item.State==InstallState.Disabled?"off":"add";
        public string Tip=>Label+"\n"+Subtitle+"\n"+Item.Summary;
    }
    internal sealed partial class Desktop
    {
        SetupItem pickedFile;
        SetupItem CurrentSetup=>(List("SetupRows").SelectedItem as InstallationRow)?.Item;
        bool updatingSetup;
        int sourceRevision;
        void SourceWarning(string problem="")
        {
            var hint=Text("SourceHelp");
            string caption=problem!=""?problem:Ui.English?"Choose a folder, JSGME.ini, JSGME.exe or archive. The manager will not run.":"支持文件夹、压缩包、JSGME.ini 或 JSGME.exe。只读取插件库，不启动旧管理器。";
            hint.Text=caption;hint.ToolTip=caption;
            hint.SetResourceReference(TextBlock.ForegroundProperty,problem!=""?"Danger":"Quiet");
        }
        void OpenSource(string selected=null)
        {
            if(!Ready)return;
            Get<DockPanel>("EnvironmentBar").Visibility=Visibility.Collapsed;
            Get<StackPanel>("PackagePanel").Visibility=Visibility.Visible;
            var path=Field("PackagePath");
            path.Text=selected??data.LibraryRequest;
            Button("SourceForget").Visibility=Show(data.LibraryRequest!="");
            SourceWarning(selected==null?data.LibraryProblem:"");SetupAccess();
            path.Focus();path.SelectAll();
            if(preferences!=null && path.Text=="")SuggestSource(data,++sourceRevision);
        }
        async void SuggestSource(ScanResult scan,int revision)
        {
            // Only suggest a nearby source. Never connect it or replace an edit.
            string suggestion=await Task.Run(()=>LegacyScanner.NearbySource(scan.Root));
            if(closed || !Ready || scan!=data || page!="Install" || revision!=sourceRevision || string.IsNullOrEmpty(suggestion))return;
            var path=Field("PackagePath");
            if(!path.IsVisible || path.Text!="")return;
            path.Text=suggestion;path.SelectAll();
            var hint=Text("SourceHelp");
            hint.Text=Ui.English?"Found next to the manager. Check the path before continuing.":"已找到程序旁的安装源，请核对路径后再识别。";
            hint.ToolTip=hint.Text;
        }
        void CollapseSource()
        {
            sourceRevision++;
            Get<DockPanel>("EnvironmentBar").Visibility=Visibility.Visible;
            Get<StackPanel>("PackagePanel").Visibility=Visibility.Collapsed;
            SetupAccess();
        }
        void ConnectSetup()
        {
            Button("SkippedPackages").Click+=delegate {
                if(data==null||data.UnsupportedPackages==0)return;
                Review(Ui.T("未载入的插件包"),string.Join("\n\n",data.SkippedPackages),null,false,
                    readOnlySource:data.LibraryRequest!=""?data.LibraryRequest:data.LegacyFolder).ShowDialog();
            };
            Button("SelectPackages").Click+=delegate{OpenSource();};
            Button("SourceStart").Click+=delegate{OpenSource();};
            Button("SourceClose").Click+=delegate{CollapseSource();};
            Button("SourceForget").Click+=delegate{if(Ready)Start(false,"");};
            Button("SourceBrowse").Click+=delegate{Attempt(ChooseSource);};
            Button("SourceBrowse").ToolTip=ImportFolderHint;
            var path=Field("PackagePath");
            path.TextChanged+=delegate{
                sourceRevision++;
                Text("PackageHint").Visibility=Show(path.Text=="");
                SourceWarning();SetupAccess();
            };
            Action connect=()=>{
                if(Ready && !string.IsNullOrWhiteSpace(path.Text))ImportFiles(new[]{path.Text});
            };
            path.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Return){e.Handled=true;connect();}};
            Button("SourceApply").Click+=delegate{connect();};
            Fill("SetupKind",Ui.T("全部状态"),Ui.T("可安装"),Ui.T("已启用"),Ui.T("已停用"),Ui.T("需处理"),Ui.T("基础组件"));
            Box("SetupKind").SelectionChanged+=delegate{FilterSetup();};
            Field("SetupQuery").TextChanged+=delegate{FilterSetup();};
            List("SetupRows").SelectionChanged+=delegate{if(!updatingSetup)ShowSetup();};
            Button("GoInstall").Click+=delegate{OpenPage("Install");};
            Button("BaseOnly").Click+=delegate{
                if(data?.Setup==null)return;
                var node=data.Setup.Base;
                if(node.CanInstall)Manage(null,false,false,t=>data.Setup.Plan(node,t));
                else if(node.Owner!=null)ChooseSetup(node);
            };
            Button("ExamineSmx").Click+=delegate{Attempt(ChooseImportFiles);};
            Button("SourceSmx").Click+=delegate{Attempt(ChooseImportFiles);};
            Button("ViewPackage").Click+=delegate{
                var node=CurrentSetup;
                if(node==null || node.Owner==null)return;
                if(node.SourceFile!="")
                {
                    if(Ready)Attempt(()=>Reveal(LocateSetupSource(data,node),true));
                    return;
                }
                ShowEntry(node.Owner);Tab(true);
            };
            Button("SetupApply").Click+=delegate{
                var node=CurrentSetup;
                if(node==null || data?.Setup==null)return;
                var setup=data.Setup;
                if(node.CanInstall)Manage(null,false,false,t=>setup.Plan(node,t));
                else if(node.Present && node.Owner!=null)ShowEntry(node.Owner);
            };
        }
        // The archive member is a display name. Explorer must select the
        // original local archive, never the disposable copy or a virtual path.
        internal static string LocateSetupSource(ScanResult scan,SetupItem item)
        {
            string source=item.Owner?.OutsideLibrary==true && scan.Staging!=null?scan.LibraryRequest:item.SourceFile;
            return LegacyScanner.OutsidePath(source,scan.Root,false);
        }
        internal void OpenSmx(string path)
        {
            var node=data.Setup.Examine(path);
            CollapseSource();
            pickedFile=node.SourceFile!=""&&!data.Setup.Items.Contains(node)?node:null;
            ChooseSetup(node);
            Tell(pickedFile!=null?Ui.T("已检查独立 SMX，尚未写入游戏。"):Ui.T("已按文件内容匹配本地完整包，避免重复安装。"));
        }
        internal void ChooseSetup(SetupItem node)
        {
            if(node==null)return;
            updatingSetup=true;
            try{Box("SetupKind").SelectedIndex=0;Field("SetupQuery").Clear();}
            finally{updatingSetup=false;}
            OpenPage("Install");FilterSetup(node);
        }
        void ResetSetup(bool changed)
        {
            var previous=CurrentSetup;var setup=data.Setup;
            pickedFile=null;
            if(changed){Field("SetupQuery").Clear();Box("SetupKind").SelectedIndex=0;}
            bool ok=setup!=null && setup.Base.Active;
            Text("InstallCount").Text=setup==null?"":NavCount(setup.Items.Count);
            Text("InstallCount").ToolTip=Ui.T("已识别的插件、前置与平台");
            Text("EnvTitle").Text=ok?Ui.T("Windows 插件平台已就绪"):setup?.Base.CanInstall==true?Ui.T("首次安装会自动带上平台"):Ui.T("需要检查 Windows 插件平台");
            var caption=ok?Ui.T("已核对 MetaMod + SourceMod 文件，实际加载请在游戏中确认。"):
                setup?.Base.CanInstall==true?Ui.T("从下方选择插件，缺少的平台和必需前置会一起安装。"):setup?.Base.Block??Ui.T("请检查游戏目录和本地库。");
            bool linked=data.LibraryRequest!="",bad=data.LibraryProblem!="";
            if(bad)
            {
                Text("EnvTitle").Text=Ui.T("外部插件库不可用");caption=data.LibraryProblem;
            }
            else if(!ok && setup?.Base.Owner==null)
            {
                Text("EnvTitle").Text=Ui.T("尚未找到 Windows 插件平台");
                caption=Ui.T("连接包含 Windows 平台的插件库后，就能随插件一起安装。");
            }
            Text("EnvDesc").Text=caption;Text("EnvDesc").ToolTip=caption;
            string label=linked?Ui.T("外部库  ")+data.OutsidePackages+Ui.T(" 项"):Ui.T("本地插件");
            if(linked && data.ShadowedPackages>0)label+=Ui.T("  ·  优先本地 ")+data.ShadowedPackages+Ui.T(" 项");
            var skipped=Button("SkippedPackages");
            skipped.Visibility=Show(data.UnsupportedPackages>0);
            skipped.Content=(Ui.English?"Skipped ":"跳过 ")+data.UnsupportedPackages;
            Text("LocalSource").Text=bad?Ui.T("本地插件"):data.ManagerVersion!=""?data.ManagerVersion:label;
            if(data.ManagerVersion!="")label=data.ManagerVersion+"  ·  "+label;
            Text("LocalSource").ToolTip=label+"\n"+(linked?data.LibraryRequest:data.LegacyFolder);
            Button("SelectPackages").Content=bad?Ui.T("重选插件库…"):linked?Ui.T("管理插件库…"):Ui.T("选择插件库…");
            Button("SelectPackages").ToolTip=linked?data.LibraryRequest+Ui.T("\n更换或断开，不删除文件。"):ImportFolderHint;
            CollapseSource();
            Get<Border>("EnvBadge").SetResourceReference(Border.BackgroundProperty,ok?"Mint":"Blue");
            Get<System.Windows.Shapes.Path>("EnvGlyph").SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,ok?"Positive":"Info");
            Button("BaseOnly").Visibility=Show(setup?.Base.Owner!=null && !ok);
            Button("BaseOnly").Content=setup?.Base.CanInstall==true?Ui.T("只装平台"):Ui.T("查看问题");
            var again=changed || previous==null?null:setup?.Items.FirstOrDefault(x=>x.Owner.ItemKey==previous.Owner.ItemKey);
            FilterSetup(again);
        }
        void FilterSetup(SetupItem select=null)
        {
            if(updatingSetup || data==null)return;
            var terms=Field("SetupQuery").Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            var rows=new List<InstallationRow>();
            var all=data.Setup?.Items??new List<SetupItem>();
            var ordered=all.OrderBy(n=>n.Active && !n.CanInstall?2:n.Block!=""?3:n.Platform || n.Number>=16 && n.Number<=20?1:0)
                .ThenBy(n=>n.Owner.DisplayName,StringComparer.CurrentCultureIgnoreCase).ToList();
            if(pickedFile!=null)ordered.Insert(0,pickedFile);
            int filter=Box("SetupKind").SelectedIndex;
            foreach(var item in ordered)
            {
                if(filter==1 && !item.CanInstall || filter==2 && !item.Active || filter==3 && item.State!=InstallState.Disabled ||
                   filter==4 && item.Block=="" || filter==5 && !item.Platform && (item.Number<16 || item.Number>20))continue;
                if(terms.Length>0 && !item.Owner.Search(terms))continue;
                rows.Add(new InstallationRow{Item=item});
            }
            var list=List("SetupRows");
            var keep=select??CurrentSetup;
            updatingSetup=true;
            try
            {
                list.ItemsSource=rows;
                list.SelectedItem=rows.FirstOrDefault(x=>x.Item==keep)??rows.FirstOrDefault();
                if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            }
            finally{updatingSetup=false;}
            Text("SetupCount").Text=rows.Count+Ui.T(" 项");
            Get<StackPanel>("SetupNoMatch").Visibility=Text("SetupEmpty").Visibility=Show(rows.Count==0);
            Text("SetupEmpty").Text=ordered.Count>0?Ui.T("没有匹配的插件，请换个关键词或筛选状态。"):Ui.English?"No local plugins found. Choose a folder or file.":"未发现本地插件，请选择文件夹或文件。";
            ShowSetup();
        }
        TextBlock NeedText(string value,string brush,double size,bool strong=false)
        {
            var label=new TextBlock{Text=value,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            label.SetResourceReference(TextBlock.ForegroundProperty,brush);
            return label;
        }
        void NeedRow(Requirement edge)
        {
            var other=edge.Item;bool ready=other.Active,pending=other.Pending,optional=edge.Optional;
            string ink=ready?"Positive":optional?"Quiet":pending?"Info":"Danger";
            string chip=ready?"Mint":optional?"Raised":pending?"Blue":"Risk";
            string action=ready?Ui.T("已就绪"):optional?other.State==InstallState.Available?Ui.T("可选装"):other.Status:
                other.State==InstallState.Available?Ui.T("一起安装"):other.State==InstallState.Disabled?Ui.T("一起启用"):other.Status;
            var panel=new DockPanel{Margin=new Thickness(0,7,0,7),ToolTip=other.Title+"\n"+edge.Reason+
                (other.Problem!=""?"\n"+other.Problem:other.Extra!=""?"\n"+other.Extra:"")};
            var glyph=NeedText(ready?"\uE73E":optional?"\uE946":other.State==InstallState.Disabled?"\uE768":pending?"\uE710":"\uE7BA",ink,13);
            glyph.FontFamily=new FontFamily("Segoe MDL2 Assets");
            glyph.HorizontalAlignment=HorizontalAlignment.Center;
            var box=new Border{Width=30,Height=30,CornerRadius=new CornerRadius(8),VerticalAlignment=VerticalAlignment.Center,Child=glyph,Margin=new Thickness(0,0,12,0)};
            box.SetResourceReference(Border.BackgroundProperty,chip);DockPanel.SetDock(box,Dock.Left);panel.Children.Add(box);
            var state=NeedText(action,ink,12.5,true);state.Margin=new Thickness(10,0,1,0);
            DockPanel.SetDock(state,Dock.Right);panel.Children.Add(state);
            var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            stack.Children.Add(NeedText(other.Title,"Ink",14,true));
            var reason=NeedText(edge.Reason,"Quiet",12);
            reason.Margin=new Thickness(0,4,0,0);stack.Children.Add(reason);
            panel.Children.Add(stack);
            Get<StackPanel>(optional?"OptionalRows":"NeedsRows").Children.Add(panel);
        }
        void ShowSetup()
        {
            var item=CurrentSetup;
            Get<Grid>("SetupInfo").Visibility=Show(item!=null);
            bool empty=item==null && data!=null && (data.Setup==null || data.Setup.Items.Count==0) && pickedFile==null;
            Text("SetupPlaceholder").Visibility=Show(item==null && !empty);
            if(item==null && !empty)
                Text("SetupPlaceholder").Text=Ui.T("清除左侧筛选后，选择插件查看所需前置和安装位置。");
            Get<StackPanel>("EmptySource").Visibility=Show(empty);
            Get<Border>("SetupInventory").Visibility=Show(!empty);
            Button("SelectPackages").Visibility=Button("ExamineSmx").Visibility=Show(!empty);
            var card=Get<Border>("SetupCard");
            Grid.SetColumn(card,empty?0:2);Grid.SetColumnSpan(card,empty?3:1);
            if(empty)
            {
                bool fault=data.LibraryProblem!="";
                bool linked=data.LibraryRequest!="";
                Text("EmptySourceTitle").Text=fault?Ui.T("外部插件库不可用"):linked?Ui.T("插件库中没有可识别的插件"):Ui.T("添加本地插件");
                Text("EmptySourceHint").Text=fault?data.LibraryProblem:Ui.English?
                    "Drop a JSGME folder, JSGME.ini, a plugin or left4dead2 here. ZIP, 7Z, SMX and VPK files are also supported.":
                    "拖入 JSGME 整合包、JSGME.ini、插件目录或 left4dead2，也支持 ZIP、7Z、SMX 和 VPK。";
                Text("SourcePlatform").Text=Text("EnvTitle").Text;
                Text("SourcePlatform").ToolTip=Text("EnvDesc").Text;
                Text("SourcePlatform").Visibility=Show(!fault);
                Button("SourceStart").Content=Button("SelectPackages").Content;
                Button("SourceStart").ToolTip=Button("SelectPackages").ToolTip;
            }
            Get<StackPanel>("NeedsRows").Children.Clear();Get<StackPanel>("OptionalRows").Children.Clear();
            if(item==null){SetupAccess();return;}
            Text("SetupTitle").Text=item.Title;
            Text("SetupDescription").Text=item.Description;
            Text("SetupDescription").Visibility=Show(item.Description!="");
            Button("ViewPackage").Content=item.SourceFile!=""?Ui.T("定位文件"):Ui.T("查看文件");
            var required=item.Needs.Where(e=>!e.Optional).ToList();
            Text("NeedCount").Text=required.Count==0?Ui.T("基础组件"):required.Count(x=>x.Item.Active)+" / "+required.Count+Ui.T("  已就绪");
            if(item.Platform)
            {
                var text=NeedText("MetaMod:Source + SourceMod 1.11  ·  Windows","Sub",13);
                text.Margin=new Thickness(0,7,0,6);Get<StackPanel>("NeedsRows").Children.Add(text);
            }
            foreach(var edge in item.Needs)NeedRow(edge);
            Get<StackPanel>("OptionalBox").Visibility=Show(item.Needs.Any(x=>x.Optional));
            string detail=item.Code.Count==0?item.Platform?Ui.T("核对加载入口和平台文件。保留已有配置，不会修改游戏的启动选项。"):
                item.Spec!=null && item.Spec.HasNative?Ui.T("含 Windows DLL，仅在信任本地来源时安装。"):Ui.T("已检查本地包的补丁配置和安装位置。"):
                Ui.T("已检查  ")+string.Join(Ui.T("、"),item.Code.Keys.Select(Path.GetFileName))+
                (item.Needs.Any(x=>x.Reason.Contains(Ui.T("回调")))?Ui.T("  ·  含回调接口"):Ui.T("  ·  SMX 声明"));
            if(item.Extra!="")detail+="\n"+item.Extra;
            if(item.SourceFile!="")
                detail+="\n"+(item.Owner?.OutsideLibrary==true && data.Staging!=null
                    ?data.LibraryRequest+"    /    "+data.Staging.ModuleMember(item.Owner.Id):item.SourceFile);
            if(item.Owner?.OutsideLibrary==true)detail+=Ui.T("  ·  外部插件库");
            Text("CodeHint").Text=detail;
            var msg=Text("SetupSummary");msg.Text=item.Summary;msg.ToolTip=item.Summary;
            msg.SetResourceReference(TextBlock.ForegroundProperty,item.Block==""?"Ink":"Danger");
            Text("SetupFoot").Text=item.Block!=""?Ui.T("处理后重新扫描，再检查前置。"):item.CanInstall?Ui.T("下一步预览清单，确认后写入。"):Ui.T("文件已核对，请在游戏中确认加载。");
            Get<ScrollViewer>("SetupScroll").ScrollToHome();SetupAccess();
        }
        void SetupAccess()
        {
            var item=CurrentSetup;
            Button("SetupOutputs").Visibility=Show(OutputKey(item)!=null);
            bool show=item!=null && item.Present && !item.CanInstall && item.Owner!=null;
            Button("SetupApply").Content=show?Ui.T("查看已安装"):item?.ButtonLabel??Ui.T("安装并启用");
            bool editing=Get<StackPanel>("PackagePanel").Visibility==Visibility.Visible;
            Button("SetupApply").IsEnabled=!editing && (show && Ready || item!=null && CanWrite && item.CanInstall);
            bool empty=Get<StackPanel>("EmptySource").Visibility==Visibility.Visible;
            Get<Border>("SetupTop").Visibility=Show(!empty||editing||Button("BaseOnly").Visibility==Visibility.Visible);
            Get<Grid>("SetupSplit").Visibility=Show(!empty||!editing);
            Get<Grid>("SetupSplit").Opacity=editing?0.62:1;
            Button("SelectPackages").IsEnabled=Button("SourceStart").IsEnabled=!editing && Ready;
            Get<StackPanel>("PackagePanel").IsEnabled=Ready;
            Button("SourceApply").IsEnabled=Ready && !string.IsNullOrWhiteSpace(Field("PackagePath").Text);
            Button("BaseOnly").IsEnabled=CanWrite;
            Button("SourceSmx").IsEnabled=Button("ExamineSmx").IsEnabled=!editing && Ready;
        }
    }
}
