using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        private string page="Library",scanStatus="";
        private bool changing,light,multi;
        private string completion="";
        private bool SameRoot=>data!=null && Library.Ignore.Equals(data.Root,root.Text.Trim().Trim('"').TrimEnd('\\'));
        private bool CanWrite=>Ready && data.LockReason=="" && data.LegacyStamp.Length!=0;
        private ComboBox Box(string name)=>Get<ComboBox>(name);
        private ListBox List(string name)=>Get<ListBox>(name);
        private void Fill(string name,params string[] choices)
        {
            var box=Box(name); box.ItemsSource=choices;box.SelectedIndex=0;
        }
        private void Tell(string text)
        {
            if(closed)return;
            Text("Status").Text=text; Text("Status").ToolTip=text;
        }
        private bool Confirm(string heading,string detail)=>MessageBox.Show(Window,detail,heading,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        private void Problem(Exception ex)
        {
            if(closed)return;
            Tell(Ui.T("未完成操作  ·  ")+ex.Message);
            MessageBox.Show(Window,ex.Message,"L4D2 Desk",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        private void Attempt(Action action)
        {
            try{action();}
            catch(Exception ex){Problem(ex);}
        }
        private void CopyText(string value)
        {
            if(!string.IsNullOrEmpty(value))Attempt(()=>{Clipboard.SetText(value);Tell(Ui.T("已复制到剪贴板"));});
        }
        private void FindRoot()
        {
            root.ToolTip=root.Text==""?Ui.T("请输入包含 left4dead2.exe 的目录"):root.Text;
            Get<System.Windows.Shapes.Ellipse>("Dot").SetResourceReference(System.Windows.Shapes.Shape.FillProperty,SameRoot && !obsolete?"Positive":"Quiet");
        }
        static readonly Dictionary<string,int> Categories=new Dictionary<string,int> {
            {"Library",0},{"Saved",14},{"WorkshopNav",3},{"Campaign",6},{"Install",-1},{"Plugins",15},{"Outputs",-1},{"Render",-1},{"Legacy",2},{"Local",11},{"Disk",-1},{"Presets",-1},{"Settings",-1},{"Admins",-1},{"Inspect",-1},{"History",-1}
        };
        static readonly string[] PageNames={"Library","Install","Disk","Presets","Settings","Admins","Inspect","History","Outputs","Render"};
        static readonly string[] ToolNames={Ui.T("内容库"),Ui.T("插件安装"),Ui.T("游戏文件"),Ui.T("玩法预设"),Ui.T("配置编辑"),Ui.T("管理员"),Ui.T("检查中心"),Ui.T("备份与撤销"),Ui.T("生成文件"),Ui.T("启动与渲染")};
        static readonly string[] ToolSearch={"Query","SetupQuery","DiskQuery","SceneQuery","ConfigQuery","AdminInput","CheckQuery","","OutputQuery",""};
        static string NavCount(int value)=>value>0?value.ToString():"";
        private void SetCounts()
        {
            Text("AllCount").Text=NavCount(data.Items.Count);
            Text("FavCount").Text=NavCount(data.Items.Concat(data.PluginFiles).Distinct().Count(i=>i.Star));
            Text("Workshop").Text=NavCount(data.Workshop);
            Text("Maps").Text=NavCount(data.Items.Count(x=>x.InCampaigns));
            Button("NavCampaign").ToolTip=Ui.T("地图战役   ·   ")+Ui.Chapters(data.Items.Sum(x=>x.ChaptersShown.Length))+"   ·   "+
                data.Items.Count(x=>x.InCampaigns && !x.Map)+Ui.T(" 个配套包");
            Text("Smx").Text=NavCount(data.PluginFiles.Count);
            Text("Smx").ToolTip=Ui.T("常规目录 ")+data.ActiveSmx+Ui.T("，停用目录 ")+data.DisabledSmx;
            Text("Packages").Text=NavCount(data.Packages);
            Text("Packages").ToolTip=Ui.T("已匹配 ")+data.MatchedPackages+Ui.T(" 包，共 ")+data.MatchedFiles.ToString("N0")+Ui.T(" 个文件");
            Text("Manual").Text=NavCount(data.Items.Count(i=>i.ImportId!=""));
            Text("SceneCount").Text=NavCount(data.Notes.Presets.Count());
            Text("ConfigCount").Text=NavCount(data.Configs.Count);
            int alerts=data.Findings.Count(f=>f.Level>0);
            Text("Alerts").Text=NavCount(alerts);Text("Alerts").SetResourceReference(TextBlock.ForegroundProperty,alerts>0?"Accent":"Quiet");
            Text("HistoryCount").Text=NavCount(data.Activity.Count);
        }
        private void Shortcuts(object sender,KeyEventArgs e)
        {
            if(QuickKeys(e)){e.Handled=true;return;}
            if(QuickActive)return;
            if(ViewKeys(e)){e.Handled=true;return;}
            if(e.Key==Key.F1){e.Handled=true;if(!e.IsRepeat)Help();return;}
            var ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if(page=="Install" && Get<StackPanel>("PackagePanel").IsVisible && e.Key==Key.Escape && work==null)
            {CollapseSource();e.Handled=true;return;}
            if(page=="Disk" && e.Key==Key.L && ctrl){EditAddress();e.Handled=true;return;}
            if(page=="Disk" && e.Key==Key.Escape && Field("DiskAddress").IsVisible){StopEditingAddress();List("DiskRows").Focus();e.Handled=true;return;}
            if(e.Key==Key.F && ctrl)
            {
                if(page=="Install"&&Ready&&!Field("SetupQuery").IsVisible)
                {
                    if(!Get<StackPanel>("PackagePanel").IsVisible)OpenSource();
                    else {Field("PackagePath").Focus();Field("PackagePath").SelectAll();}
                    e.Handled=true;return;
                }
                string target=ToolSearch[Array.IndexOf(PageNames,page)];
                if(target!=""){Field(target).Focus();Field(target).SelectAll();} e.Handled=true;
            }
            if(e.Key==Key.F5 && work==null){Start();e.Handled=true;}
            if(ctrl && e.Key==Key.A && multi && items.IsKeyboardFocusWithin){PickVisible();e.Handled=true;}
            if(e.Key==Key.Escape)
            {
                if(work!=null && !writing)work.Cancel();
                else if(fileJob!=null)CancelTools();
                else if(page=="Library" && reviewPicks)TogglePickedView();
                else if(page=="Library" && multi)BatchMode(false);
                else return;
                e.Handled=true;
            }
            if(page=="Disk" && e.Key==Key.System && Keyboard.Modifiers==ModifierKeys.Alt)
            {
                if(e.SystemKey==Key.Up)Up();
                else if(e.SystemKey==Key.Left || e.SystemKey==Key.Right)Revisit(e.SystemKey==Key.Left);
                else return;
                e.Handled=true;
            }
        }

        void ShowExtra(bool open)
        {
            Get<StackPanel>("NavExtra").Visibility=Show(open);
            Text("MoreChevron").Text=open?"\uE70E":"\uE70D";
            if(Window.IsLoaded)Adapt();
            var rail=Get<ScrollViewer>("RailScroll");
            if(open)rail.ScrollToBottom();else rail.ScrollToTop();
        }
        Button activeNav;
        bool navQueued;
        // A narrow window stacks the footer tools and shortens the navigation
        // viewport. Wait for layout and leave the user's scroll position intact
        // whenever the active item is already fully visible.
        void KeepNavVisible()
        {
            if(!Window.IsLoaded||closed||navQueued)return;
            navQueued=true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                navQueued=false;
                var nav=activeNav;
                if(closed||nav==null||!nav.IsVisible||!Equals(nav.Tag,"on"))return;
                var rail=Get<ScrollViewer>("RailScroll");
                if(rail.ScrollableHeight<=0||rail.ViewportHeight<=0)return;
                double top=nav.TranslatePoint(new Point(),rail).Y;
                if(top < -0.5 || top+nav.ActualHeight > rail.ViewportHeight+0.5)nav.BringIntoView();
            }));
        }
        private void Highlight()
        {
            string selected=page;
            if(selected=="Library")selected=Categories.FirstOrDefault(c=>c.Value==scope.SelectedIndex).Key ?? (scope.SelectedIndex==9 || scope.SelectedIndex==10?"Plugins":"Library");
            foreach(var item in Categories)
                Button("Nav"+item.Key).Tag=selected==item.Key?"on":"";
            var extra=Get<StackPanel>("NavExtra");
            activeNav=Button("Nav"+selected);
            if(extra.Children.Contains(activeNav)&&extra.Visibility!=Visibility.Visible)ShowExtra(true);
            KeepNavVisible();
            Button("ImportFolder").Visibility=Button("Import").Visibility=Show(page=="Library" && data!=null);
            Text("PageTitle").Text=page=="Library" && reviewPicks?Ui.T("已选项目"):page=="Library" && selected!="Library"?Text("Label"+selected).Text:ToolNames[Array.IndexOf(PageNames,page)];
        }
        private void LibraryMode(int index)
        {
            EndPickedView();RememberLibrary();
            SwitchLibrary(index,null);
        }
        internal void OpenPage(string value)
        {
            if((value!="Library" && data==null) || !PageNames.Contains(value))return;
            if(page!=value && Ready && scanStatus!="" && !string.IsNullOrEmpty(root.Text))Tell(scanStatus);
            page=value;
            foreach(var other in PageNames)Get<Grid>(other+"Page").Visibility=Show(page==other);
            Highlight();
            if(page=="Disk" && tree==null && fileJob==null)BrowseFolder(currentFolder);
            if(page=="Render")RefreshRender();
            if(page=="Settings")ParamStatus();
            if(page=="Admins")OpenAdmins();
            if(page=="Presets")SceneStatus();
        }
        private void ShowEntry(Entry item)
        {
            if(item==null || data==null)return;
            LibraryMode(item.Module?15:item.Source=="创意工坊"?3:0);
            if(items.Items.Contains(item)){items.SelectedItem=item;items.ScrollIntoView(item);}
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int setting,int bytes);
        private void TitleBar()
        {
            try
            {
                IntPtr handle=new WindowInteropHelper(Window).Handle;
                int mode=light?0:1;
                if(handle!=IntPtr.Zero)DwmSetWindowAttribute(handle,20,ref mode,4);
            }
            catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        }
        static readonly string[] ColorNames={"Base","Rail","Surface","Raised","Hover","Press","Line","LineSoft","Ink","Sub","Quiet","Accent","Gold","GoldInk","Warm","WarmLine","Select","Positive","Mint","Info","Blue","Dawn","Lilac","Danger","Risk","Veil"};
        static readonly string[][] Palette={
            new[]{"#101318","#171B22","#1B2028","#252B35","#303743","#3D4655","#333A46","#292F39","#F1F4F8","#C3CCD8","#98A4B5","#FFC361","#FFBF58","#201804","#392F23","#74552A","#332D24","#6ED8B4","#19362F","#89B6FF","#1C304A","#C0AFFA","#302A47","#FF9D88","#422924","#1C2026"},
            new[]{"#F3F5F8","#FFFFFF","#FFFFFF","#EFF2F6","#E4E9F1","#D6DDE8","#DCE2EA","#EAEFF5","#182335","#364457","#626F83","#955000","#FFBA4E","#291A06","#FFF0D9","#E8C280","#FFF5E6","#007552","#E0F5EE","#325EA2","#E7F1FF","#6959AE","#F1EAFF","#B1341E","#FDEBE5","#F4F6FA"}
        };
        private void ChangeTheme()
        {
            light=!light;
            for(int i=0;i<ColorNames.Length;i++)
                Window.Resources[ColorNames[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(Palette[light?1:0][i]));
            Button("Theme").Content=light?"\uE708":"\uE706";
            Button("Theme").ToolTip=light?Ui.T("切换到深色模式"):Ui.T("切换到浅色模式");
            TitleBar();
        }
        private void Adapt()
        {
            double width=Window.ActualWidth;
            bool slim=width<1110, small=width<1010, shortWindow=Window.ActualHeight<720;
            // Leave room for native window chrome even with display scaling.
            double height=Math.Min(Window.ActualHeight-34,((Grid)Window.Content).ActualHeight>0?((Grid)Window.Content).ActualHeight:Window.ActualHeight-38);
            Text("QuickLabel").Visibility=Get<Border>("QuickKeys").Visibility=Show(!slim);
            Button("QuickOpen").Height=shortWindow?35:37;
            Button("QuickOpen").Margin=new Thickness(1,0,1,shortWindow?5:9);
            Button("QuickOpen").Padding=slim?new Thickness(16,0,0,0):new Thickness(10,0,8,0);
            Get<StackPanel>("RailFooter").Margin=shortWindow?new Thickness(0,3,0,6):new Thickness(0,10,0,17);
            Button("Launch").MinHeight=shortWindow?34:42;
            Get<Border>("IdentityCard").Padding=shortWindow?new Thickness(13,7,12,8):new Thickness(17,13,15,14);
            foreach(DockPanel row in Get<StackPanel>("MyIdRows").Children)row.Height=shortWindow?26:32;
            ((Grid)Window.Content).ColumnDefinitions[0].Width=new GridLength(slim?83:Ui.English?224:204);
            Get<StackPanel>("Brand").Visibility=Text("Version").Visibility=Text("LaunchLabel").Visibility=Show(!slim);
            Text("FolderLabel").Visibility=Show(!small);
            Get<StackPanel>("RailTools").Orientation=slim?Orientation.Vertical:Orientation.Horizontal;
            Button("SwitchLanguage").Content=Ui.English?"中文":slim||width<1240?"EN":"English";
            Get<Grid>("Identity").Height=shortWindow?55:87;
            Get<StackPanel>("BrandRow").Margin=slim?new Thickness(8,0,0,0):new Thickness(7,0,0,0);
            Get<Border>("NavDivider").Margin=new Thickness(9,shortWindow?5:14,9,shortWindow?5:14);
            Get<Grid>("MainArea").Margin=new Thickness(small?15:width<1240?20:26,0,small?15:width<1240?20:26,0);
            Get<Grid>("MainArea").RowDefinitions[0].Height=new GridLength(shortWindow?64:86);
            Get<Grid>("MainArea").RowDefinitions[2].Height=new GridLength(shortWindow?36:44);
            Get<Grid>("SearchBar").Margin=new Thickness(0,0,0,shortWindow?10:16);
            Get<Border>("Art").Height=shortWindow?133:width<1270?164:192;
            Get<System.Windows.Controls.Primitives.UniformGrid>("AdminFlags").Columns=Ui.English && width<910?2:width<1120?3:4;
            AdaptOutputs(small,shortWindow);AdaptRender(small,shortWindow||height<760);
            Get<Grid>("SetupSplit").ColumnDefinitions[0].Width=new GridLength(small?43:39,GridUnitType.Star);
            Box("SetupKind").Width=small?104:111;
            Text("SetupQueryHint").Text=small || Ui.English && width<1240?Ui.T("搜索插件"):Ui.T("搜索插件或前置");
            Get<Border>("SetupTop").Padding=shortWindow?new Thickness(12,8,12,8):new Thickness(16,12,16,12);
            Get<Border>("SetupCard").Padding=small || shortWindow?new Thickness(15,13,15,12):new Thickness(22,19,22,18);
            Get<Grid>("DiskSplit").ColumnDefinitions[0].Width=new GridLength(small?176:width<1240?187:215);
            Get<Grid>("LibrarySplit").ColumnDefinitions[0].Width=new GridLength(small?48:width<1240?52:55,GridUnitType.Star);
            Get<Grid>("LibrarySplit").ColumnDefinitions[2].Width=new GridLength(small?52:width<1240?48:45,GridUnitType.Star);
            bool open=Get<StackPanel>("NavExtra").Visibility==Visibility.Visible;
            int shown=Categories.Count+1-(open?0:Get<StackPanel>("NavExtra").Children.Count);
            double rowHeight=Math.Floor((height-(shortWindow?214:314))/shown);
            foreach(var key in Categories.Keys.Concat(new[]{"More"}))
            {
                var button=Button("Nav"+key);
                button.HorizontalContentAlignment=slim?HorizontalAlignment.Center:HorizontalAlignment.Stretch;
                button.Padding=slim?new Thickness(2,0,0,0):new Thickness(12,0,10,0);
                button.Margin=shortWindow||open?new Thickness(0):new Thickness(0,1,0,1);
                button.MinHeight=Math.Max(open?28:31,Math.Min(42,rowHeight));
                Text("Label"+key).Visibility=Show(!slim);
                foreach(var label in ((Grid)button.Content).Children.OfType<TextBlock>().Where(x=>Grid.GetColumn(x)==2))
                    label.Visibility=Show(!slim);
            }
            scope.Width=small?(Ui.English?164:134):175;
            Box("SceneScope").Width=Ui.English?148:123;
            Box("StateFilter").Width=small&&!Ui.English?102:115;Box("Sort").Width=small&&!Ui.English?106:124;
            SearchHint(small);
            Text("TimeHead").Visibility=Text("LocateLabel").Visibility=Show(!small);
            Button("Reveal").ToolTip=Ui.T("在资源管理器中定位文件");
            Window.Tag=small?"slim":"normal";
        }
        private void Notice(string text,bool warning=false)
        {
            var banner=Get<Border>("Notice");
            banner.Visibility=Show(!string.IsNullOrEmpty(text));
            banner.SetResourceReference(Border.BackgroundProperty,warning?"Warm":"Mint");
            Text("NoticeText").SetResourceReference(TextBlock.ForegroundProperty,warning?"Accent":"Positive");
            Text("NoticeText").Text=text;Text("NoticeText").ToolTip=text;
            Get<Grid>("Pages").Margin=new Thickness(0,banner.Visibility==Visibility.Visible?54:0,0,0);
        }
        void SearchHint(bool small)
        {
            bool maps=scope.SelectedIndex==6 && !reviewPicks;
            string hint=maps?Ui.T("搜索战役、关卡名或 BSP 文件"):Ui.T("搜索名称、工坊 ID、文件或资源路径");
            Text("Hint").Text=small?(maps?Ui.T("搜索战役或关卡"):Ui.T("搜索名称或文件")):hint;
            query.ToolTip=hint;
        }
        private void ConnectTools()
        {
            ConnectOutputs();ConnectSetup();ConnectRender();
            Button("NavMore").Click+=delegate {
                var extra=Get<StackPanel>("NavExtra");
                ShowExtra(extra.Visibility!=Visibility.Visible);
            };
            Button("Help").Click+=delegate{Help();};
            Button("ClearNotice").Click+=delegate{Notice("");};
            Button("NoticeLink").Click+=delegate{OpenPage("History");Notice("");};
            Window.SourceInitialized+=delegate {TitleBar();};
            Window.SizeChanged+=delegate {Adapt();KeepNavVisible();};
            Button("Theme").Click+=delegate {ChangeTheme();SavePreferences();};
            Button("Launch").Click+=delegate {
                if(!Ready || !DeskIndex.Game(data.Root))return;
                if(!StockLaunchSafe()){OpenPage("Render");Tell(Ui.T("请先退出游戏并核对启动程序与临时组件是否已还原。"));return;}
                Attempt(()=>Process.Start(new ProcessStartInfo("steam://rungameid/550"){UseShellExecute=true}));
            };
            foreach(var pair in Categories)Button("Nav"+pair.Key).Click+=delegate {
                if(pair.Value>=0)VisitCategory(pair.Value);
                else OpenPage(pair.Key);
            };
            Button("Reveal").Click+=delegate {if(Selected!=null)RevealGame(Selected.Path);};
            Button("CopyPath").Click+=delegate {CopyText(Selected?.Path);};
            Button("ViewInFiles").Click+=delegate {if(Selected!=null)FindInFiles(Selected.Path);};
            Button("EnableCampaign").Click+=delegate {
                var set=Selected?.CampaignSet;
                if(!CanWrite||set==null||!set.CanActivate||multi||reviewPicks)return;
                var scan=data;
                Manage(null,false,false,t=>BatchChanges.EnableCampaign(scan,set,t));
            };
            Button("ToMainMap").Click+=delegate {
                var main=Selected?.CampaignSet?.Main;
                if (main==null || !Ready) return;
                if (!items.Items.Contains(main)) LibraryMode(6);
                items.SelectedItem=main;items.ScrollIntoView(main);
            };
            var levels=List("Chapter");
            Get<ScrollViewer>("InfoPanel").SizeChanged+=delegate(object sender,SizeChangedEventArgs e) {
                levels.MaxHeight=Math.Max(78,Math.Min(239,e.NewSize.Height-48));
            };
            levels.SelectionChanged+=delegate {
                string cmd=MapCommand((levels.SelectedItem as ChapterChoice)?.Id);
                Button("CopyMap").IsEnabled=cmd!=null;
                Button("CopyMap").ToolTip=cmd;
                UpdatePlanButton();
            };
            levels.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key!=Key.C || Keyboard.Modifiers!=ModifierKeys.Control) return;
                e.Handled=true;CopyText(MapCommand((levels.SelectedItem as ChapterChoice)?.Id));
            };
            levels.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e) {
                // Let the outer details panel scroll past the first and last chapter.
                var node=e.OriginalSource as DependencyObject;
                while (node is Visual && node!=levels && !(node is ScrollViewer)) node=VisualTreeHelper.GetParent(node);
                var viewer=node as ScrollViewer;
                if (viewer!=null && (e.Delta>0 ? viewer.VerticalOffset>0 : viewer.VerticalOffset<viewer.ScrollableHeight)) return;
                var detail=Get<ScrollViewer>("InfoPanel");
                detail.ScrollToVerticalOffset(detail.VerticalOffset-e.Delta*0.45);
                e.Handled=true;
            };
            Button("CopyMap").Click+=delegate {CopyText(MapCommand((levels.SelectedItem as ChapterChoice)?.Id));};
            Button("MoreEvidence").Click+=delegate{
                var t=Text("Evidence");t.Visibility=Show(t.Visibility!=Visibility.Visible);
                Button("MoreEvidence").Content=t.IsVisible?Ui.T("收起识别依据  ⌃"):Ui.T("查看识别依据  ⌄");
                if(t.IsVisible)t.BringIntoView();
            };
            Button("GoConfig").Click+=delegate {
                var cfg=RelatedConfig(Selected);
                if(cfg==null)return;
                ShowOptions(cfg);
            };
            Button("GoConflict").Click+=delegate {
                var target=Selected;
                var match=data.Findings.FirstOrDefault(x=>x.Group==Ui.T("资源重叠") && (x.Subject==target || x.Other==target));
                if(match==null)return;
                OpenPage("Inspect");Field("CheckQuery").Clear();Box("FindingKind").SelectedIndex=0;
                List("Problems").SelectedItem=match;List("Problems").ScrollIntoView(match);
            };
            ConnectChoices();ConnectProfiles();ConnectFiles();ConnectOptions();ConnectReports();ConnectAdmins();
        }
        internal void PickChapter(Entry entry)
        {
            var set=entry.CampaignSet;
            bool compact=set!=null && set.Main==entry && !set.Incomplete && set.Files.All(x=>x.Enabled==true);
            Text("ChapterSet").Visibility=Show(compact);
            Text("ChapterSet").Text=compact?set.Summary:"";
            Get<Border>("CampaignParts").Visibility=Show(set!=null && !compact);
            if (set!=null)
            {
                Text("PartSummary").Text=set.Summary;
                Text("PartSummary").SetResourceReference(TextBlock.ForegroundProperty,
                    set.Incomplete || set.Files.Any(x=>x.Enabled!=true) ? "Accent" : "Positive");
                Text("PartInfo").Text=entry.Map ?
                    (entry.ChaptersShown.Length>0?Ui.T("本包包含战役地图"):Ui.T("本包未识别到可复制的关卡")) :
                    (entry.MapKind+Ui.T("，不含独立关卡"));
                Button("EnableCampaign").Visibility=Show(set.CanActivate&&!multi&&!reviewPicks);
                Button("ToMainMap").Visibility=Show(set.Main!=null && set.Main!=entry && !reviewPicks);
            }
            var levels=List("Chapter");
            var choices=entry.ChaptersShown.Length==0 && entry.PackInfo==null ? ChapterChoice.Build(entry) : entry.ChaptersShown;
            levels.ItemsSource=choices;
            int target=0;
            string[] terms=SearchTerms(query.Text);
            if (terms.Length!=0 && choices.Length>1)
            {
                var matches=choices.Select(x=>x.Score(terms)).ToArray();
                target=Array.IndexOf(matches,matches.Max());
            }
            levels.SelectedIndex=choices.Length==0?-1:target;
            if (levels.SelectedItem!=null)
            {
                object row=levels.SelectedItem;
                levels.ScrollIntoView(row);
                if (target>0) levels.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                    if (!levels.IsVisible || levels.SelectedItem!=row || Selected!=entry) return;
                    levels.ScrollIntoView(row);
                    (levels.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.BringIntoView();
                }));
            }
            int total=entry.PackInfo?.Maps??entry.MapNames.Length;
            Text("ChapterCount").Text=Ui.English?Ui.Chapters(choices.Length):choices.Length+Ui.T(" 个关卡");
            Text("ChapterNote").Text=Ui.T("另有 ")+(total-choices.Length)+Ui.T(" 个 BSP 路径或名称重复或不适合生成命令，可在关联文件中查看。");
            Text("ChapterNote").Visibility=Show(total>choices.Length);
            Get<StackPanel>("Chapters").Visibility=Show(choices.Length>0 || (entry.PackInfo!=null && total>0));
            Button("CopyMap").Visibility=Show(choices.Length>0);
            UpdatePlanButton();
            if (choices.Length==0)
            {
                Button("CopyMap").IsEnabled=false;
                Button("CopyMap").ToolTip=null;
            }
        }
        internal static string MapCommand(string chapter)
        {
            if(string.IsNullOrEmpty(chapter) || !Regex.IsMatch(chapter,@"\A[A-Za-z0-9_][A-Za-z0-9_-]{0,127}\z"))return null;
            return "map "+chapter;
        }
        ConfigFile RelatedConfig(Entry e)
        {
            if(data==null || e==null)return null;
            if(e.Module)
            {
                var byFile=data.Configs.FirstOrDefault(c=>Library.Ignore.Equals(c.File,Path.ChangeExtension(e.PathName,".cfg")));
                if(byFile!=null)return byFile;
            }
            return data.Configs.FirstOrDefault(c=>e.Files.IndexOf(c.File,StringComparison.OrdinalIgnoreCase)>=0);
        }
        void ResetTools(bool changed)
        {
            ResetOutputs(changed);ResetSetup(changed);ResetFiles(changed);ResetProfiles(changed);ResetOptions();ResetReports();ClearAdmins();
        }
        void UpdateTools()
        {
            bool any=data!=null;
            Button("QuickOpen").IsEnabled=Ready;
            if(!Ready)CloseQuick(false);
            Get<StackPanel>("Navigation").IsEnabled=any && !managing;
            Get<ProgressBar>("Working").Visibility=Show(work!=null);
            UpdateStockLaunch();
            Button("NoticeLink").IsEnabled=Ready;
            Button("Multi").IsEnabled=Ready;
            Button("ExportList").IsEnabled=Button("ExportCheck").IsEnabled=Ready;
            Button("Favorite").IsEnabled=Button("EditNote").IsEnabled=Ready && !data.Notes.ReadOnly;
            Button("Withdraw").IsEnabled=CanWrite;
            Button("CleanRemnants").Visibility=Show(any && data.Remnants.Count>0);
            Button("CleanRemnants").IsEnabled=CanWrite;
            if(any)Button("CleanRemnants").Content=Ui.T("清理残留  ")+data.Remnants.Count;
            foreach(string other in PageNames.Where(x=>x!="Library"))Get<Grid>(other+"Page").IsEnabled=Ready;
            OutputAccess();SetupAccess();
            if(any){SceneStatus();ParamStatus();AdminStatus();}
            UpdateBatch();
        }
        string detected="";
        bool MayReplace(bool allowOptions=false,bool allowScene=false,bool allowAdmin=false)
        {
            if(data==null)return true;
            if((!allowOptions && data.Configs.Any(c=>c.Changed!=0)) || (!allowScene && SceneDirty) || (!allowAdmin && AdminDirty))
                return Confirm(Ui.T("有未保存的修改"),Ui.T("成功应用或重新扫描后，将丢弃尚未保存的配置、管理员或预设草稿。继续吗？"));
            return true;
        }
    }
}
