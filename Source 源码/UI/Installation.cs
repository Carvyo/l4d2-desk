using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace L4D2Desk
{
    internal sealed class InstallationRow
    {
        internal SetupItem Item;
        public string Label=>Item.Title;
        public string Subtitle=>Item.SourceFile!=""?"独立文件  ·  已检查":Item.Platform?"MetaMod:Source  +  SourceMod":
            Item.External?"手动导入  ·  SMX":Item.Code.Count==0?Item.Spec.HasNative?"本地扩展  ·  Windows":"本地补丁  ·  SourceScramble":
            string.Join("  ·  ",Item.Code.Keys.Select(Path.GetFileName));
        public string Status=>Item.Block!=""?"需处理":Item.Active && Item.CanInstall?"缺前置":Item.Active?"已启用":Item.State==InstallState.Disabled?"已停用":"可安装";
        public string Tone=>Item.Block!=""?"warn":Item.Active && !Item.CanInstall?"ok":Item.State==InstallState.Disabled?"off":"add";
        public string Tip=>Label+"\n"+Subtitle+"\n"+Item.Summary;
    }
    internal sealed partial class Desktop
    {
        SetupItem pickedFile;
        SetupItem CurrentSetup=>(List("SetupRows").SelectedItem as InstallationRow)?.Item;
        bool updatingSetup;
        void SourceWarning(string problem="")
        {
            var hint=Text("SourceHelp");
            string caption=problem!=""?problem:"选择 JS-MODS 或它的上一级目录，管理器只读取安装源。";
            hint.Text=caption;hint.ToolTip=caption;
            hint.SetResourceReference(TextBlock.ForegroundProperty,problem!=""?"Danger":"Quiet");
        }
        void OpenSource()
        {
            if(!Ready)return;
            Get<DockPanel>("EnvironmentBar").Visibility=Visibility.Collapsed;
            Get<StackPanel>("PackagePanel").Visibility=Visibility.Visible;
            var path=Field("PackagePath");
            path.Text=data.LibraryRequest;
            Button("SourceForget").Visibility=Show(data.LibraryRequest!="");
            SourceWarning(data.LibraryProblem);SetupAccess();
            path.Focus();path.SelectAll();
        }
        void CollapseSource()
        {
            Get<DockPanel>("EnvironmentBar").Visibility=Visibility.Visible;
            Get<StackPanel>("PackagePanel").Visibility=Visibility.Collapsed;
            SetupAccess();
        }
        void ChooseSource()
        {
            if(!Ready)return;
            using(var dlg=new System.Windows.Forms.FolderBrowserDialog{Description="选择外部插件库 JS-MODS 或包含它的目录",ShowNewFolderButton=false})
            {
                if(data.PackageLibrary!="" && data.LibraryProblem=="")dlg.SelectedPath=data.PackageLibrary;
                if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                Field("PackagePath").Text=dlg.SelectedPath;
                Start(false,dlg.SelectedPath);
            }
        }
        void ConnectSetup()
        {
            Button("SelectPackages").Click+=delegate{OpenSource();};
            Button("SourceStart").Click+=delegate{OpenSource();};
            Button("SourceClose").Click+=delegate{CollapseSource();};
            Button("SourceForget").Click+=delegate{if(Ready)Start(false,"");};
            Button("SourceBrowse").Click+=delegate{ChooseSource();};
            var path=Field("PackagePath");
            path.TextChanged+=delegate{
                Text("PackageHint").Visibility=Show(path.Text=="");
                SourceWarning();SetupAccess();
            };
            Action connect=()=>{
                if(Ready && !string.IsNullOrWhiteSpace(path.Text))Start(false,path.Text.Trim());
            };
            path.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Return){e.Handled=true;connect();}};
            Button("SourceApply").Click+=delegate{connect();};
            Fill("SetupKind","全部状态","可安装","已启用","已停用","需处理","基础组件");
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
            RoutedEventHandler pickSmx=delegate{
                if(!CanWrite || data.Setup==null)return;
                var dialog=new OpenFileDialog{Title="检查独立插件的前置",Filter="SourceMod 插件 (*.smx)|*.smx",Multiselect=false,CheckFileExists=true,RestoreDirectory=true};
                if(dialog.ShowDialog(Window)!=true)return;
                Attempt(()=>OpenSmx(dialog.FileName));
            };
            Button("ExamineSmx").Click+=pickSmx;
            Button("SourceSmx").Click+=pickSmx;
            Button("ViewPackage").Click+=delegate{
                var node=CurrentSetup;
                if(node==null || node.Owner==null)return;
                if(node.SourceFile!=""){RevealGame(node.SourceFile);return;}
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
        internal void OpenSmx(string path)
        {
            var node=data.Setup.Examine(path);
            pickedFile=node.SourceFile!=""?node:null;
            ChooseSetup(node);
            Tell(pickedFile!=null?"已检查独立 SMX，尚未写入游戏。":"已按文件内容匹配本地完整包，避免重复安装。");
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
            Text("InstallCount").ToolTip="已识别的插件、前置与平台";
            Text("EnvTitle").Text=ok?"Windows 插件平台已就绪":setup?.Base.CanInstall==true?"首次安装会自动带上平台":"需要检查 Windows 插件平台";
            var caption=ok?"已核对 MetaMod + SourceMod 文件，实际加载请在游戏中确认。":
                setup?.Base.CanInstall==true?"从下方选择插件，缺少的平台和必需前置会一起安装。":setup?.Base.Block??"请检查游戏目录和本地库。";
            bool linked=data.LibraryRequest!="",bad=data.LibraryProblem!="";
            if(bad)
            {
                Text("EnvTitle").Text="外部插件库不可用";caption=data.LibraryProblem;
            }
            else if(!ok && setup?.Base.Owner==null)
            {
                Text("EnvTitle").Text="尚未找到 Windows 插件平台";
                caption="连接包含 Windows 平台的插件库后，就能随插件一起安装。";
            }
            Text("EnvDesc").Text=caption;Text("EnvDesc").ToolTip=caption;
            string label=linked?"外部库  "+data.OutsidePackages+" 项":"本地插件";
            if(linked && data.ShadowedPackages>0)label+="  ·  优先本地 "+data.ShadowedPackages+" 项";
            Text("LocalSource").Text=bad?"本地插件":label;
            Text("LocalSource").ToolTip=linked?data.LibraryRequest:data.LegacyFolder;
            Button("SelectPackages").Content=bad?"重选插件库…":linked?"管理插件库…":"选择插件库…";
            Button("SelectPackages").ToolTip=linked?data.LibraryRequest+"\n更换或断开，不删除文件。":"从游戏外的文件夹读取插件包";
            CollapseSource();
            Get<Border>("EnvBadge").SetResourceReference(Border.BackgroundProperty,ok?"Mint":"Blue");
            Get<System.Windows.Shapes.Path>("EnvGlyph").SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,ok?"Positive":"Info");
            Button("BaseOnly").Visibility=Show(setup?.Base.Owner!=null && !ok);
            Button("BaseOnly").Content=setup?.Base.CanInstall==true?"只装平台":"查看问题";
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
            Text("SetupCount").Text=rows.Count+" 项";
            Text("SetupEmpty").Visibility=Show(rows.Count==0);
            Text("SetupEmpty").Text=ordered.Count>0?"没有匹配的插件，请换个关键词或筛选状态。":"未发现本地插件。\n也可以选择单个 SMX 检查前置。";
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
            string action=ready?"已就绪":optional?other.State==InstallState.Available?"可选装":other.Status:
                other.State==InstallState.Available?"一起安装":other.State==InstallState.Disabled?"一起启用":other.Status;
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
            Get<StackPanel>("EmptySource").Visibility=Show(empty);
            Get<Border>("SetupInventory").Visibility=Show(!empty);
            Button("SelectPackages").Visibility=Button("ExamineSmx").Visibility=Show(!empty);
            var card=Get<Border>("SetupCard");
            Grid.SetColumn(card,empty?0:2);Grid.SetColumnSpan(card,empty?3:1);
            if(empty)
            {
                bool fault=data.LibraryProblem!="";
                bool linked=data.LibraryRequest!="";
                Text("EmptySourceTitle").Text=fault?"外部插件库不可用":linked?"插件库中没有可识别的插件":"添加本地插件";
                Text("EmptySourceHint").Text=fault?data.LibraryProblem:
                    "选择 JS-MODS 文件夹，或打开一个 SMX 文件。安装前会检查平台和必需前置，原件留在游戏外。";
                Text("SourcePlatform").Text=Text("EnvTitle").Text;
                Text("SourcePlatform").ToolTip=Text("EnvDesc").Text;
                Text("SourcePlatform").Visibility=Show(!fault);
                Button("SourceStart").Content=Button("SelectPackages").Content;
            }
            Get<StackPanel>("NeedsRows").Children.Clear();Get<StackPanel>("OptionalRows").Children.Clear();
            if(item==null){SetupAccess();return;}
            Text("SetupTitle").Text=item.Title;
            Text("SetupDescription").Text=item.Description;
            Text("SetupDescription").Visibility=Show(item.Description!="");
            Button("ViewPackage").Content=item.SourceFile!=""?"定位文件":"查看文件";
            var required=item.Needs.Where(e=>!e.Optional).ToList();
            Text("NeedCount").Text=required.Count==0?"基础组件":required.Count(x=>x.Item.Active)+" / "+required.Count+"  已就绪";
            if(item.Platform)
            {
                var text=NeedText("MetaMod:Source + SourceMod 1.11  ·  Windows","Sub",13);
                text.Margin=new Thickness(0,7,0,6);Get<StackPanel>("NeedsRows").Children.Add(text);
            }
            foreach(var edge in item.Needs)NeedRow(edge);
            Get<StackPanel>("OptionalBox").Visibility=Show(item.Needs.Any(x=>x.Optional));
            string detail=item.Code.Count==0?item.Platform?"核对加载入口和平台文件。保留已有配置，不会修改游戏的启动选项。":
                item.Spec!=null && item.Spec.HasNative?"含 Windows DLL，仅在信任本地来源时安装。":"已检查本地包的补丁配置和安装位置。":
                "已检查  "+string.Join("、",item.Code.Keys.Select(Path.GetFileName))+
                (item.Needs.Any(x=>x.Reason.Contains("回调"))?"  ·  含回调接口":"  ·  SMX 声明");
            if(item.Extra!="")detail+="\n"+item.Extra;
            if(item.SourceFile!="")detail+="\n"+item.SourceFile;
            if(item.Owner?.OutsideLibrary==true)detail+="  ·  外部插件库";
            Text("CodeHint").Text=detail;
            var msg=Text("SetupSummary");msg.Text=item.Summary;msg.ToolTip=item.Summary;
            msg.SetResourceReference(TextBlock.ForegroundProperty,item.Block==""?"Ink":"Danger");
            Text("SetupFoot").Text=item.Block!=""?"处理后重新扫描，再检查前置。":item.CanInstall?"下一步预览清单，确认后写入。":"文件已核对，请在游戏中确认加载。";
            Get<ScrollViewer>("SetupScroll").ScrollToHome();SetupAccess();
        }
        void SetupAccess()
        {
            var item=CurrentSetup;
            Button("SetupOutputs").Visibility=Show(OutputKey(item)!=null);
            bool show=item!=null && item.Present && !item.CanInstall && item.Owner!=null;
            Button("SetupApply").Content=show?"查看已安装":item?.ButtonLabel??"安装并启用";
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
            Button("SourceSmx").IsEnabled=Button("ExamineSmx").IsEnabled=!editing && CanWrite && data?.Setup!=null;
        }
    }
}
