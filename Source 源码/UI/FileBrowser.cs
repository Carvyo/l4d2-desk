using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        static readonly Dictionary<string,string> Places=new Dictionary<string,string> {
            {Ui.T("游戏根目录"),""},{Ui.T("游戏数据"),@"left4dead2"},{Ui.T("本地模组"),@"left4dead2\addons"},{Ui.T("创意工坊"),@"left4dead2\addons\workshop"},
            {Ui.T("战役地图"),@"left4dead2\maps"},{Ui.T("下载地图"),@"left4dead2\downloads\maps"},{Ui.T("游戏配置"),@"left4dead2\cfg"},
            {Ui.T("插件配置"),@"left4dead2\cfg\sourcemod"},{Ui.T("插件目录"),@"left4dead2\addons\sourcemod\plugins"},
            {Ui.T("停用插件"),@"left4dead2\addons\sourcemod\plugins\disabled"},{Ui.T("插件日志"),@"left4dead2\addons\sourcemod\logs"},
            {Ui.T("媒体文件"),@"left4dead2\media"}
        };
        readonly DispatcherTimer diskDebounce=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(180)};
        internal FileTree tree;
        string currentFolder="";
        CancellationTokenSource fileJob;
        bool settingPath,comparing,duplicates;
        DiskItem Highlighted=>List("DiskRows").SelectedItem as DiskItem;
        bool Deep=>Get<CheckBox>("Deep").IsChecked==true;
        void ConnectFiles()
        {
            ConnectNavigation();
            Fill("DiskSort",Ui.T("按名称"),Ui.T("最大优先"),Ui.T("最新优先"),Ui.T("按类型"));
            Fill("DiskType",Ui.T("所有类型"),"VPK","SMX","CFG","BSP","SP","TXT","VMT","VTF","MDL","WAV","DEM","LOG","DLL","VDF","NAV");
            Box("DiskType").SelectionChanged+=delegate {if(!settingPath)RefreshDisk();};
            Box("DiskSort").SelectionChanged+=delegate {if(!settingPath)RefreshDisk();};
            Field("DiskQuery").TextChanged+=delegate{diskDebounce.Stop();if(!settingPath)diskDebounce.Start();};
            diskDebounce.Tick+=delegate{diskDebounce.Stop();RefreshDisk();};
            Get<CheckBox>("Deep").Click+=delegate {BrowseFolder(currentFolder);};
            Button("DiskUp").Click+=delegate{Up();};
            Button("DiskReload").Click+=delegate {BrowseFolder(currentFolder);};
            Button("OpenDir").Click+=delegate {if(data!=null)Attempt(()=>Reveal(FileTree.Resolve(data.Root,currentFolder),false));};
            Button("DiskReveal").Click+=delegate {var x=Highlighted;if(x!=null && !x.Missing)RevealGame(Path.Combine(data.Root,x.Relative));};
            Button("DiskSave").Click+=delegate {
                if(tree==null || fileJob!=null)return;
                var rows=List("DiskRows").Items.Cast<DiskItem>().ToArray();
                Export(Ui.T("游戏文件"),new[]{Ui.T("相对路径"),Ui.T("类型"),Ui.T("字节"),Ui.T("修改时间"),Ui.T("变化")},rows.Select(x=>new[]{x.Relative,x.Type,x.Folder?"":x.Length.ToString(),x.Modified,x.Delta}));
            };
            Button("DiskCopy").Click+=delegate {if(Highlighted!=null)CopyText(Path.Combine(data.Root,Highlighted.Relative));};
            Button("DiskCancel").Click+=delegate {fileJob?.Cancel();};
            Button("LinkDesk").Click+=delegate {
                var entry=LinkedItem(Highlighted);
                if(entry!=null)ShowEntry(entry);
                else
                {
                    var cfg=SelectedConfig();
                    if(cfg!=null){ShowOptions(cfg);}
                }
            };
            Button("Snapshot").Click+=delegate{
                if(!Ready || fileJob!=null)return;
                var when=FileTree.BaselineTime(data.Root);
                if(!Confirm(Ui.T("记录文件状态"),Ui.T("记录游戏目录中每个文件的相对路径、大小和修改时间。记录用于对比，不含可以还原的文件内容。")+
                    (when.HasValue?Ui.T("\n\n将替换 ")+when.Value.ToString("yyyy-MM-dd HH:mm")+Ui.T(" 的上次记录。"):"")+Ui.T("\n\n开始记录吗？")))return;
                BrowseFolder("",null,1);
            };
            Button("EndCompare").Click+=delegate {EndResults();};
            Button("ReadFile").Click+=delegate {if(Highlighted!=null)InspectFile(Highlighted);};
            Button("Duplicates").Click+=delegate {if(Ready && fileJob==null)BrowseFolder(currentFolder,null,3);};
            Button("Compare").Click+=delegate{BrowseFolder("",null,2);};
            Button("Digest").Click+=delegate {if(Highlighted!=null)Digest(Highlighted);};
            List("DiskRows").SelectionChanged+=delegate {DiskSelection();};
            List("DiskRows").MouseDoubleClick+=(s,e)=>{
                var origin=e.OriginalSource as DependencyObject;
                if(origin!=null && ItemsControl.ContainerFromElement(List("DiskRows"),origin) is ListBoxItem)OpenDiskRow();
            };
            List("DiskRows").PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Enter){e.Handled=true;OpenDiskRow();}
                else if(e.Key==Key.Space && Highlighted!=null && FileInspection.Allowed(Highlighted)){e.Handled=true;InspectFile(Highlighted);}
                else if(e.Key==Key.Back){e.Handled=true;Up();}
            };
        }
        void ResetFiles(bool changed)
        {
            CancelTools();fileJob=null;
            tree=null;comparing=duplicates=false;beforeResults=null;
            StopEditingAddress();
            if(changed){backVisits.Clear();forwardVisits.Clear();}
            List("DiskRows").ItemsSource=null;
            var panel=Get<StackPanel>("Places");panel.Children.Clear();
            foreach(var pair in Places)
            {
                try
                {
                    string p=FileTree.Resolve(data.Root,pair.Value);
                    if(!Directory.Exists(p))continue;
                    Place(pair.Key,pair.Value);
                }
                catch(Exception) { /* Hide absent or unsafe optional directories. */ }
            }
            if(data.LegacyFolder!="")try { Place(Ui.T("JSGME 旧包"),FileTree.Relative(data.Root,data.LegacyFolder)); }catch(Exception){}
            if(changed)currentFolder="";
            if(currentFolder!="")
                try{Dir(FileTree.Resolve(data.Root,currentFolder));}catch(Exception){currentFolder="";}
            if(changed)ChangePath("",false,true);
            SnapshotLabel();DiskControls(true);
        }
        void Place(string name,string folder)
        {
            var btn=new Button {Content=name,Tag=folder,Style=(Style)Window.Resources["Ghost"],HorizontalContentAlignment=HorizontalAlignment.Left,
                FontWeight=FontWeights.Normal,Padding=new Thickness(12,0,7,0),ToolTip=folder==""?data.Root:folder,MinHeight=34};
            btn.Click+=delegate {MoveTo(folder);};Get<StackPanel>("Places").Children.Add(btn);
        }
        private void SnapshotLabel()
        {
            var time=FileTree.BaselineTime(data.Root);
            Text("SnapshotHint").Text=time.HasValue?Ui.T("上次记录  ")+time.Value.ToString("MM-dd HH:mm"):Ui.T("记录路径、大小与时间，对比之后的文件变化。");
            Button("Compare").IsEnabled=time.HasValue && fileJob==null;
        }
        void OpenDiskRow()
        {
            var item=Highlighted;
            if(item==null || fileJob!=null || item.Missing)return;
            if(item.Folder)MoveTo(item.Relative);
            else RevealGame(Path.Combine(data.Root,item.Relative));
        }
        void Up()
        {
            if(currentFolder!="" && fileJob==null)MoveTo(Path.GetDirectoryName(currentFolder)??"",currentFolder);
        }
        void ChangePath(string folder,bool deep,bool reset)
        {
            settingPath=true;
            currentFolder=folder;
            Get<CheckBox>("Deep").IsChecked=deep;
            if(reset){Field("DiskQuery").Clear();Box("DiskType").SelectedIndex=0;}
            diskDebounce.Stop();settingPath=false;
        }
        void MoveTo(string folder,string select=null)
        {
            RememberView(folder,select);
            ChangePath(folder,false,true);
            BrowseFolder(folder,select);
        }
        internal void FindInFiles(string full)
        {
            Attempt(()=>{
                string rel=FileTree.Relative(data.Root,full);
                bool directory=Directory.Exists(full);
                MoveTo(directory?rel:Path.GetDirectoryName(rel)??"",directory?null:rel);
                OpenPage("Disk");
            });
        }
        void CancelTools()
        {
            fileJob?.Cancel();diskDebounce.Stop();
        }
        void DiskControls(bool ready)
        {
            foreach(var name in new[]{"DiskSave","DiskReload","Snapshot","OpenDir","Duplicates"})Button(name).IsEnabled=ready;
            RefreshArrows(ready);
            Button("DiskUp").IsEnabled=ready && currentFolder!="";
            Button("DiskCancel").Visibility=Show(!ready);
            Button("Compare").IsEnabled=ready && data!=null && FileTree.BaselineTime(data.Root).HasValue;
            DiskSelection();
        }
        internal async void BrowseFolder(string folder,string select=null,int operation=0)
        {
            if(data==null || managing)return;
            CancelTools();
            var job=fileJob=new CancellationTokenSource();
            var scan=data;
            StopEditingAddress();
            var here=ViewNow();
            if(operation==1)RememberView(folder,null);
            beforeResults=operation==2 || operation==3?here:null;
            if(operation!=0)ChangePath(folder,true,true);
            currentFolder=folder;
            bool deep=Deep;
            comparing=operation==2;duplicates=operation==3;
            Button("EndCompare").Visibility=Show(comparing || duplicates);
            Button("EndCompare").Content=duplicates?Ui.T("退出查重"):Ui.T("退出对比");
            tree=null;List("DiskRows").ItemsSource=null;
            DiskControls(false);
            Text("DiskPath").Text=folder==""?Ui.T("游戏根目录"):Ui.T("根目录   /   ")+folder.Replace(@"\","   /   ");
            Text("DiskPath").ToolTip=Path.Combine(scan.Root,folder);
            Text("DiskEmpty").Visibility=Visibility.Visible;
            Text("DiskEmpty").Text=duplicates?Ui.T("正在核对当前目录及子目录的模组、插件和地图…"):operation==1?Ui.T("正在记录全目录文件状态…"):operation==2?Ui.T("正在比对游戏文件…"):Ui.T("正在读取目录…");
            Text("DiskCount").Text=Ui.T("正在读取  ·  可随时取消");
            foreach(var btn in Get<StackPanel>("Places").Children.OfType<Button>())
            {
                bool same=Library.Ignore.Equals(currentFolder,btn.Tag as string);
                btn.SetResourceReference(Control.BackgroundProperty,same?"Warm":"Surface");
                btn.SetResourceReference(Control.ForegroundProperty,same?"Accent":"Sub");
            }
            try
            {
                var when=FileTree.BaselineTime(scan.Root);
                var result=await Task.Run(()=>{
                    if(operation==3)return EqualFiles.Find(scan.Root,folder,job.Token,msg=>
                        Window.Dispatcher.BeginInvoke(new Action(()=>{if(fileJob==job && !closed)Text("DiskCount").Text=msg;})));
                    var t=FileTree.ReadFolder(scan.Root,folder,deep,job.Token,n=>{
                        Window.Dispatcher.BeginInvoke(new Action(()=>{if(fileJob==job && !closed)Text("DiskCount").Text=Ui.T("已读取 ")+n.ToString("N0")+Ui.T(" 个文件");}));
                    });
                    if(operation==1)t.Snapshot(scan.Root,when,job.Token);
                    if(operation==2)t.Compare(scan.Root,job.Token);
                    return t;
                },job.Token);
                if(closed || fileJob!=job || data!=scan)return;
                job.Token.ThrowIfCancellationRequested();
                tree=result;
                if(operation==1)Tell(Ui.T("已记录 ")+tree.Items.Count.ToString("N0")+Ui.T(" 个文件的状态，未复制游戏文件。"));
                RefreshDisk(select);
                SnapshotLabel();
            }
            catch(OperationCanceledException) {if(!closed && fileJob==job){Text("DiskEmpty").Text=Ui.T("读取已取消，可点击刷新。");Text("DiskCount").Text=Ui.T("已取消");}}
            catch(Exception ex){ if(!closed && fileJob==job){Text("DiskEmpty").Text=ex.Message;Text("DiskCount").Text=Ui.T("无法完整读取，未产生对比结果。");}}
            finally
            {
                if(fileJob==job){fileJob=null;if(!closed)DiskControls(true);}
                job.Dispose();
            }
        }
        void RefreshDisk(string select=null)
        {
            if(tree==null)return;
            string type=Box("DiskType").SelectedIndex>0?(string)Box("DiskType").SelectedItem:"";
            var rows=tree.Filter(Field("DiskQuery").Text,type,Box("DiskSort").SelectedIndex,comparing).ToList();
            var list=List("DiskRows");list.Tag=tree.Recursive?"deep":"";
            var previous=select??Highlighted?.Relative;
            list.ItemsSource=rows;
            var current=rows.FirstOrDefault(x=>Library.Ignore.Equals(x.Relative,previous));
            if(current!=null){list.SelectedItem=current;list.ScrollIntoView(current);}
            int folders=rows.Count(x=>x.Folder);
            Text("DiskEmpty").Visibility=Show(rows.Count==0);
            Text("DiskEmpty").Text=duplicates?Ui.T("此范围没有匹配的重复包。"):comparing?Ui.T("当前筛选范围没有变化。"):Ui.T("此目录为空或没有符合筛选条件的文件。");
            Text("DiskCount").Text=(duplicates?rows.Select(x=>x.Duplicate).Distinct().Count()+Ui.T(" 组相同内容    ·    ")+rows.Count+Ui.T(" 个文件    ·    旧库副本可能仍有用途"):comparing?Ui.T("与记录对比    新增 ")+rows.Count(x=>x.Delta==Ui.T("新增"))+Ui.T("    变化 ")+rows.Count(x=>x.Delta==Ui.T("变化"))+Ui.T("    缺失 ")+rows.Count(x=>x.Missing):
                (folders>0?Ui.English && folders==1?"1 folder    /    ":folders+Ui.T(" 个文件夹    /    "):"")+
                (Ui.English && rows.Count-folders==1?"1 file    /    ":(rows.Count-folders).ToString("N0")+Ui.T(" 个文件    /    "))+DeskIndex.Size(rows.Sum(x=>x.Length)))+
                (tree.Skipped>0?Ui.T("    ·    跳过 ")+tree.Skipped+Ui.T(" 个不可访问项"):"")+(tree.Limited?Ui.T("    ·    已到索引上限"):"");
            Text("DiskCount").ToolTip=Text("DiskCount").Text;
            DiskSelection();
        }
        ConfigFile SelectedConfig()=>data?.Configs.FirstOrDefault(x=>Library.Ignore.Equals(x.Relative,Highlighted?.Relative));
        Entry LinkedItem(DiskItem row)
        {
            if(row==null || row.Missing || data==null)return null;
            string full=Path.Combine(data.Root,row.Relative);
            var found=data.PluginFiles.Concat(data.Items).FirstOrDefault(x=>Library.Ignore.Equals(x.Path,full));
            if(found!=null)return found;
            List<Entry> owners;
            if(data.Matches.TryGetValue(row.Relative,out owners) && owners.Count==1)return owners[0];
            return data.Items.FirstOrDefault(x=>x.Source=="JSGME" && full.StartsWith(x.Path+"\\",StringComparison.OrdinalIgnoreCase));
        }
        void DiskSelection()
        {
            var item=Highlighted;
            bool available=item!=null && !item.Missing && fileJob==null;
            Button("DiskReveal").IsEnabled=available;
            Button("Digest").IsEnabled=available && !item.Folder;
            Button("DiskCopy").IsEnabled=item!=null;
            Button("ReadFile").Visibility=Show(FileInspection.Allowed(item));
            Button("ReadFile").IsEnabled=available;
            var cfg=SelectedConfig();
            Button("LinkDesk").Visibility=Show(available && (LinkedItem(item)!=null || cfg!=null));
            Button("LinkDesk").Content=cfg!=null && LinkedItem(item)==null?Ui.T("编辑参数"):Ui.T("查看所属内容");
            Text("DiskSelected").Text=item==null?Ui.T("双击进入文件夹或定位文件"):item.Relative;
            Text("DiskSelected").ToolTip=Text("DiskSelected").Text;
            Field("HashResult").Visibility=Visibility.Collapsed;
        }
        internal Window PreviewFile(FileInspection preview)
        {
            var win=new Window {Owner=Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Title=Ui.T("只读预览"),Width=Math.Min(920,Window.ActualWidth-35),Height=Math.Min(720,Window.ActualHeight-25),MinWidth=510,MinHeight=360};
            DialogStyle(win);
            var layout=new DockPanel {Margin=new Thickness(22,18,22,18)};
            var heading=new StackPanel();
            heading.Children.Add(new TextBlock{Text=preview.Title,Style=(Style)Window.Resources["H2"]});
            var sub=Paragraph(preview.Info);
            sub.Margin=new Thickness(0,6,0,16);heading.Children.Add(sub);
            var filter=new TextBox {Background=(Brush)Window.Resources["Raised"],MaxLength=180,MinWidth=180,ToolTip=Ui.T("按行筛选文本或内部文件名")};
            var controls=new DockPanel {Margin=new Thickness(0,0,0,10)};
            var label=Paragraph(Ui.T("筛选内容"));label.Margin=new Thickness(0,0,10,0);
            controls.Children.Add(label);controls.Children.Add(filter);heading.Children.Add(controls);
            DockPanel.SetDock(heading,Dock.Top);layout.Children.Add(heading);
            var footer=new DockPanel {Margin=new Thickness(0,12,0,0)};
            var close=new Button {Content=Ui.T("关闭"),IsCancel=true,MinWidth=86};
            var total=Paragraph("");DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);footer.Children.Add(total);
            DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);
            var body=new TextBox {FontFamily=new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),IsReadOnly=true,FontSize=13,
                Background=(Brush)Window.Resources["Base"],TextWrapping=TextWrapping.Wrap,Padding=new Thickness(15,12,15,12),
                BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            body.SetValue(TextBlock.LineHeightProperty,21d);
            layout.Children.Add(body);win.Content=layout;
            Action render=()=>{
                int count;body.Text=preview.Select(filter.Text,out count);
                total.Text=Ui.T("匹配 ")+count.ToString("N0")+Ui.T(" 行    /    共 ")+preview.Lines.Count.ToString("N0")+Ui.T(" 行");
                body.ScrollToHome();
            };
            var clock=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(150)};
            clock.Tick+=delegate {clock.Stop();render();};
            filter.TextChanged+=delegate {clock.Stop();clock.Start();};
            win.Closed+=delegate {clock.Stop();};
            win.Loaded+=delegate {filter.Focus();};
            render();return win;
        }
        async void InspectFile(DiskItem item)
        {
            if(!Ready || fileJob!=null || !FileInspection.Allowed(item))return;
            var job=fileJob=new CancellationTokenSource();
            DiskControls(false);
            try
            {
                string home=data.Root;
                var result=await Task.Run(()=>FileInspection.Inspect(home,item,job.Token),job.Token);
                if(!closed && fileJob==job && !job.IsCancellationRequested && page=="Disk" && item==Highlighted)PreviewFile(result).ShowDialog();
            }
            catch(OperationCanceledException){ }
            catch(Exception ex){if(!closed && fileJob==job)Problem(ex);}
            finally
            {
                if(fileJob==job){fileJob=null;if(!closed)DiskControls(true);}
                job.Dispose();
            }
        }
        async void Digest(DiskItem item)
        {
            if(data==null || fileJob!=null || item.Folder || item.Missing)return;
            var job=fileJob=new CancellationTokenSource();
            DiskControls(false);
            string rootPath=data.Root,answer="";
            try
            {
                Tell(Ui.T("计算 SHA-256   ·   ")+item.Name);
                answer=await Task.Run(()=>FileTree.Fingerprint(rootPath,item,job.Token),job.Token);
                if(!closed && fileJob==job)Tell(Ui.T("已计算 SHA-256   ·   ")+item.Name);
            }
            catch(OperationCanceledException){if(!closed && fileJob==job)Tell(Ui.T("已取消指纹计算。"));}
            catch(Exception ex){if(!closed && fileJob==job)Problem(ex);}
            finally
            {
                if(fileJob==job)
                {
                    fileJob=null;
                    if(!closed)
                    {
                        DiskControls(true);
                        if(answer!="" && item==Highlighted)
                        {
                            Field("HashResult").Text="SHA-256  "+answer;
                            Field("HashResult").Visibility=Visibility.Visible;
                        }
                    }
                }
                job.Dispose();
            }
        }
    }
}
