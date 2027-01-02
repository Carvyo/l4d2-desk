using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        private bool managing, writing, obsolete;
        private bool Ready => !managing && !obsolete && work==null && data!=null && Library.Ignore.Equals(data.Root,root.Text.Trim().Trim('"').TrimEnd('\\'));
        private void ConnectManagement()
        {
            Window.AllowDrop=true;
            Window.PreviewDragOver+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
                e.Effects=!QuickActive && !launcherOpen && (Ready||CanDropGame)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
                e.Handled=true;
                e.Effects=!QuickActive && !launcherOpen && (Ready||CanDropGame)?DragDropEffects.Copy:DragDropEffects.None;
                if(QuickActive||launcherOpen)return;
                if(CanDropGame)Attempt(()=>DropGame(e.Data.GetData(DataFormats.FileDrop) as string[]));
                else if(Ready)Attempt(()=>ImportFiles(e.Data.GetData(DataFormats.FileDrop) as string[]));
            };
            root.TextChanged+=delegate {RefreshActions();};
            Button("Import").Click+=delegate{Attempt(ChooseImportFiles);};
            Button("ImportFolder").Click+=delegate{Attempt(ChooseSource);};
            Button("Manage").Click+=delegate {
                if(multi){TogglePickedView();return;}
                SetupItem item;
                if(Selected!=null && data?.Setup!=null && data.Setup.Index.TryGetValue(Selected,out item) && (item.CanInstall || item.Block!="" && !item.Active && data.Setup.Items.Contains(item)))
                    ChooseSetup(item);
                else Manage(null,false,false);
            };
            Button("Batch").Click+=delegate { Manage(null,true,false); };
            Button("Undo").Click+=delegate { Manage(null,false,true); };
            Window.Closing+=(s,e)=>{
                if(writing) {e.Cancel=true;Text("Status").Text=Ui.T("正在校验或写入，请等待操作完成。");}
                else if(managing) {work?.Cancel();e.Cancel=true;}
                else if(!MayReplace())e.Cancel=true;
            };
            RefreshActions();
        }
        private void RefreshActions()
        {
            var x=Selected;
            bool ready=CanWrite;
            Button("EnableCampaign").IsEnabled=ready&&!multi&&!reviewPicks&&x?.CampaignSet?.CanActivate==true;
            RefreshViewState();
            UpdatePlanButton();
            if(selectedMap!=null && (!SameRoot || obsolete))ClearPlan();
            UpdateTools();
            Button("Import").IsEnabled=Ready;
            Button("Import").ToolTip=(Ui.English?"Choose or drop one ZIP or 7Z archive, or a batch of VPK or SMX files.":"选择或拖入一个 ZIP、7Z 压缩包，或一批同类型的 VPK、SMX 文件。")+
                (ready && !supportsPluginImport?(Ui.English?"\nBatch SMX imports require SourceMod and its disabled folder.":"\n批量导入 SMX 需要先安装 SourceMod 并保留 disabled 文件夹。"):"")+
                (ready && data.ChecklistError!=""?Ui.T("\nVPK 暂不可用    ")+data.ChecklistError:"");
            Button("ImportFolder").IsEnabled=Ready;
            Button("ImportFolder").ToolTip=ImportFolderHint;
            Button("Undo").IsEnabled=Ready && data.Activity.Count!=0 && List("RestoreList").SelectedIndex==0;
            Button("Withdraw").Visibility=Show(!multi && x!=null && x.Removable);
            if(multi)return;
            bool eligible=x!=null && x.ActionName!="";
            string mapHint=eligible&&x.CampaignSet!=null&&x.Enabled.HasValue?
                CampaignSet.ToggleHint(new[]{x},!x.Enabled.Value,true):"";
            Button("Manage").IsEnabled=eligible && ready && mapHint=="";
            Button("Manage").Content=eligible?Ui.T(x.ActionName)+"…":x!=null && x.Removable?Ui.T("无法切换"):Ui.T("仅查看");
            Button("Manage").SetResourceReference(Control.BackgroundProperty,eligible?"Gold":"Raised");
            Button("Manage").SetResourceReference(Control.ForegroundProperty,eligible?"GoldInk":"Sub");
            bool batch=eligible && x.ImportId!="" && data.Items.Count(i=>i.ImportId==x.ImportId)>1;
            Button("Batch").Visibility=Show(batch);
            string batchHint=batch&&x.AddonKey!=""&&x.Enabled.HasValue?
                CampaignSet.ToggleHint(data.Items.Where(i=>i.ImportId==x.ImportId),!x.Enabled.Value):"";
            Button("Batch").IsEnabled=batch && ready && batchHint=="";
            if(x==null)return;
            string reason=x.BlockReason.Length==0?Ui.T("来源或依赖无法可靠确认，保留只读。"):x.BlockReason;
            string note=eligible ? (x.AddonKey!=""?Ui.T("先预览，只更新清单，保留订阅与文件。"):Ui.T("先核对影响，确认后再变更。")) : reason;
            if(x.Removable)
                note=!eligible?Ui.T("开关不可用，仍可核对后卸载本地副本。"):
                    x.WorkshopId!=""?Ui.T("停用保留文件。卸载只清理本地，退订请到工坊原页。"):
                    x.AddonKey!=""?Ui.T("停用保留文件。卸载会备份并清理文件及清单记录。"):
                    Ui.T("停用保留配置。卸载前可查看整组插件及关联文件。");
            if(!eligible&&x.WorkshopId!=""&&x.AddonKey!=""&&!x.Enabled.HasValue&&data!=null&&
                data.ChecklistError==""&&data.ChecklistHash.Length>0)
            {
                Button("Manage").Content=Ui.T("等待清单同步");
                note=Ui.T("清单未列出这项。等工坊加载完成，退出游戏后重新扫描。");
            }
            if(x.CampaignSet!=null&&!CampaignSet.HasMaps(x)&&x.Enabled==true&&x.CampaignSet.Files.Any(m=>CampaignSet.HasMaps(m)&&m.Enabled!=false))
                note=Ui.T("这是战役的配套资源。先停用主包，卸载时请选整套战役。");
            if(mapHint!="")note=mapHint;
            else if(batchHint!="")note=batchHint;
            if(!ready) note=work!=null || managing?Ui.T("正在处理，请稍候。"):!Ready?Ui.T("路径或内容已变化，请重新扫描。"):data.LockReason!=""?data.LockReason:Ui.T("旧管理器记录无法核对，暂时只读。");
            SetupItem node;
            if(x!=null && data?.Setup!=null && data.Setup.Index.TryGetValue(x,out node) && (node.CanInstall || node.Block!="" && !node.Active && data.Setup.Items.Contains(node)))
            {
                Button("Manage").Content=Ui.T("检查前置…");Button("Manage").IsEnabled=ready;
                if(ready)note=node.Block!=""?node.Block:node.Summary+Ui.T("。查看前置后一起启用。");
            }
            Text("ActionHint").Text=note;Text("ActionHint").ToolTip=note+(x.RemovalReason!=""?Ui.T("\n卸载保护  ")+x.RemovalReason:"");
        }
        internal Window Review(string title,string detail,string verb,bool undo,bool elevated=false,string readOnlySource=null,bool discard=false)
        {
            var win=new Window {Title=verb==null?title:undo?Ui.T("备份与撤销"):Ui.T("变更预览"),Owner=Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(720,Window.ActualWidth-30),Height=Math.Min(612,Window.ActualHeight-20),MinHeight=405,MinWidth=510,
                FontFamily=Window.FontFamily,FontSize=14,Background=(Brush)Window.Resources["Surface"],Foreground=(Brush)Window.Resources["Ink"],ShowInTaskbar=false};
            DialogStyle(win);
            var frame=new DockPanel {Margin=new Thickness(24,19,24,20)};
            win.Content=frame;
            var titleBox=new TextBlock {Text=title,FontWeight=FontWeights.Bold,FontSize=20,TextWrapping=TextWrapping.Wrap,MaxHeight=62,TextTrimming=TextTrimming.CharacterEllipsis};
            DockPanel.SetDock(titleBox,Dock.Top);frame.Children.Add(titleBox);
            var sub=new TextBlock {TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=(Brush)Window.Resources["Quiet"],Margin=new Thickness(0,8,0,13)};
            if(verb==null && readOnlySource!=null)
            {
                sub.Text=Ui.T("只读检查。未将这些插件包写入游戏。");
                if(!string.IsNullOrWhiteSpace(readOnlySource))sub.Text+="\n"+Ui.T("来源   ")+readOnlySource;
                sub.ToolTip=sub.Text;
                sub.TextTrimming=TextTrimming.CharacterEllipsis;
                sub.MaxHeight=74;
            }
            else
            {
                string backup;
                try{backup=Journal.Store(data.Root);}catch(Exception ex){backup=ex.Message;}
                sub.Text=Ui.T("游戏目录   ")+data.Root+Ui.T("\n备份目录   ")+backup;
            }
            DockPanel.SetDock(sub,Dock.Top);frame.Children.Add(sub);
            var footer=new StackPanel { Margin=new Thickness(0,13,0,0)};DockPanel.SetDock(footer,Dock.Bottom);frame.Children.Add(footer);
            var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=new Button {Content=verb==null?Ui.T("关闭"):Ui.T("取消"),IsCancel=true,MinWidth=84,Style=(Style)Window.FindResource(typeof(Button))};
            buttons.Children.Add(cancel);
            if(verb!=null)
            {
                var confirm=new Button{Content=verb,Name="Confirm",Margin=new Thickness(10,0,0,0),Foreground=(Brush)Window.Resources["GoldInk"],Background=(Brush)Window.Resources["Gold"],IsEnabled=false,Style=(Style)Window.FindResource(typeof(Button))};
                if(elevated)
                {
                    confirm.SetResourceReference(Control.ForegroundProperty,"Danger");
                    confirm.SetResourceReference(Control.BackgroundProperty,"Risk");
                }
                confirm.Click+=delegate {win.DialogResult=true;};
                var agree=new CheckBox {Name="ReviewConsent",Style=(Style)Window.FindResource(typeof(CheckBox)),Content=discard?Ui.T("只清理本次未完成的备份，不还原游戏文件。"):elevated?Ui.T("我已确认该账号需要高权限，游戏、服务端和 JSGME 均已关闭。"):undo?Ui.T("我已核对恢复范围，游戏、服务端和 JSGME 均已关闭。"):Ui.T("我已核对变更与来源，并关闭游戏、专用服务器和 JSGME。"),Margin=new Thickness(0,0,0,12),FontSize=13,VerticalContentAlignment=VerticalAlignment.Center};
                agree.Checked+=delegate {confirm.IsEnabled=true;};agree.Unchecked+=delegate {confirm.IsEnabled=false;};
                footer.Children.Add(agree);buttons.Children.Add(confirm);
            }
            footer.Children.Add(buttons);
            var box=new TextBox {Text=detail,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(14),Background=(Brush)Window.Resources["Base"],Style=(Style)Window.FindResource(typeof(TextBox)),BorderThickness=new Thickness(0),IsReadOnly=true,VerticalContentAlignment=VerticalAlignment.Top};
            box.SetValue(TextBlock.LineHeightProperty,23d);
            frame.Children.Add(box);return win;
        }
        internal Window InstallReview(ChangePlan p,string verb)
        {
            var summary=new Storage(p.Changes,false).Summary+"\n\n"+string.Join("\n\n",p.Notes)+
                Ui.T("\n\n确认后会创建一个还原点。保留旧库原件，切换回 JSGME 管理前请先按顺序撤销。");
            var win=Review(p.Title,summary,verb,false);
            var dock=(DockPanel)win.Content;
            var box=dock.Children.OfType<TextBox>().Single();
            var footer=dock.Children.OfType<StackPanel>().Single();
            var buttons=footer.Children.OfType<StackPanel>().Single();
            var files=new Button{Content=Ui.T("查看文件清单"),Name="PlanFiles",Margin=new Thickness(0,0,12,0),
                Style=(Style)Window.FindResource(typeof(Button))};
            bool showing=false;
            files.Click+=delegate{
                showing=!showing;
                box.TextWrapping=showing?TextWrapping.NoWrap:TextWrapping.Wrap;
                box.HorizontalScrollBarVisibility=showing?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
                box.Text=showing?
                    (p.NewFolders.Count==0?"":Ui.T("新建目录  ·  ")+p.NewFolders.Count+"\n"+string.Join("\n",p.NewFolders)+"\n\n")+
                        Ui.T("文件变更  ·  ")+p.Changes.Count+"\n"+string.Join("\n",p.Changes.Select(c=>c.Detail)):summary;
                files.Content=showing?Ui.T("返回摘要"):Ui.T("查看文件清单");box.ScrollToHome();
            };
            buttons.Children.Insert(0,files);
            return win;
        }
        static string Reversal(Receipt r)
        {
            if(r.Preparing)return Ui.T("准备备份时中断，尚未修改游戏。只清理此记录下的备份副本。");
            return string.Join("\n",r.Steps.AsEnumerable().Reverse().Select(c=>c.Removing? Ui.T("放回已移出的文件   ")+c.To:c.Kind=="cfg" || c.Kind=="admins"?Ui.T("还原原始配置   ")+c.To:c.Kind=="list"?Ui.T("还原清单原始字节   ")+c.To:c.Kind=="move"?Ui.T("移回   ")+c.To+"\n    →   "+c.From:Ui.T("备份后移出游戏   ")+c.To));
        }
        private async void Manage(string[] files,bool batch,bool undo, Func<CancellationToken,ChangePlan> custom=null, bool options=false,bool scene=false,bool admin=false)
        {
            if(!Ready || (!CanWrite && !undo) || !MayReplace(options,scene,admin))return;
            CancelTools();
            var scan=data;var chosen=Selected;var selectedReceipt=undo?RestorePoint:null;bool refresh=false;
            var input=files==null?null:new ArchiveInput();
            var job=work=new CancellationTokenSource();
            managing=true;
            root.IsEnabled=Button("Browse").IsEnabled=items.IsEnabled=scope.IsEnabled=query.IsEnabled=Button("Reset").IsEnabled=Button("Issues").IsEnabled=false;
            Button("Scan").Content=Ui.T("取消预览");
            Text("Status").Text=Ui.T("正在核对文件、备份与来源，尚未修改游戏…");
            RefreshActions();
            try
            {
                string title,detail,verb;
                ChangePlan plan=null;
                Action action;
                bool discard=false;
                if(undo)
                {
                    var history=await Task.Run(()=>Journal.History(scan.Root),job.Token);
                    var last=history.FirstOrDefault();
                    if(selectedReceipt?.Id!=last?.Id||selectedReceipt?.State!=last?.State)
                        throw new System.IO.InvalidDataException(Ui.T("可撤销记录已改变，请刷新后重试。"));
                    discard=last?.Preparing==true;
                    title=discard?Ui.T("清理未完成的备份"):last==null?Ui.T("当前目录暂无待撤销的操作"):last.Pending?Ui.T("恢复上次未完成的操作"):Ui.T("撤销最近一次操作");
                    detail=last==null?Ui.T("首次确认变更时才会创建备份。已撤销的记录不再参与恢复。"):last.Title+"\n\n"+Reversal(last)+Ui.T("\n\n只处理本程序记录的文件。遇到外部修改会停止，不覆盖现有内容。\n还原点：")+last.Folder;
                    if(!discard&&history.Count>1)detail+=Ui.T("\n\n更早的操作（按顺序逐次撤销）\n")+string.Join("\n",history.Skip(1).Select(x=>"•  "+x.Title));
                    verb=discard?Ui.T("确认清理备份"):last==null?null:last.Pending?Ui.T("确认恢复"):Ui.T("确认撤销");
                    action=()=>Journal.UndoReviewed(scan.Root,last.Id,last.State);
                }
                else
                {
                    ChangePlan p=await Task.Run(()=>custom!=null?custom(job.Token):files==null?ContentActions.Toggle(scan,chosen,batch):input.Plan(scan,files,job.Token),job.Token);
                    string budget=new Storage(p.Changes,false).Summary;
                    title=p.Title;detail=p.Linked?"":(budget==""?"":budget+"\n\n")+p.Preview+Ui.T("\n\n变更前会校验来源和现有文件。请保留程序旁的 L4D2Desk-Data 文件夹，不要与旧管理器同时改动。");
                    plan=p;
                    verb=p.Uninstalling?(p.Title.StartsWith(Ui.T("清理残留"))?Ui.T("备份并清理"):Ui.T("备份并卸载")):Ui.T("备份并应用");
                    if(admin)verb=p.AdminHigh?Ui.T("确认高权限授权"):p.Title.StartsWith(Ui.T("移除"))?Ui.T("确认移除管理员"):Ui.T("确认保存权限");
                    if(p.Linked)
                    {
                        verb=p.Deploying?Ui.T("确认安装"):p.Packages.All(x=>x.StartsWith(Ui.T("停用")))?Ui.T("确认停用"):Ui.T("确认启用");
                        p.Progress=(done,total)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                            if(writing && work==job)Tell(done==total?Ui.T("正在复核已写入的文件…"):Ui.T("正在应用    ")+done.ToString("N0")+" / "+total.ToString("N0")+Ui.T("    ·    请勿关闭程序或启动游戏。"));
                        }));
                    }
                    action=()=>{if(p.Uninstalling)Uninstall.IncludeChecked(p);Journal.Apply(p);};
                }
                job.Token.ThrowIfCancellationRequested();
                var dialog=plan!=null && plan.Uninstalling?RemovalReview(plan,verb):plan?.Linked==true?InstallReview(plan,verb):Review(title,detail,verb,undo,plan?.AdminHigh==true,discard:discard);
                if(dialog.ShowDialog()!=true || verb==null){Text("Status").Text=Ui.T("已关闭预览，未执行变更。");return;}
                job.Token.ThrowIfCancellationRequested();
                writing=true;obsolete=true;Button("Scan").IsEnabled=false;Button("Scan").Content=Ui.T("处理中…");
                Text("Status").Text=discard?Ui.T("正在核验未完成的备份…"):Ui.T("正在核验、备份和应用。请勿关闭程序或启动游戏。");
                await Task.Run(action);
                writing=false;refresh=true;
                if(files!=null){LibraryMode(11);}
                else if(scope.SelectedIndex==1 || scope.SelectedIndex==13 || scope.SelectedIndex==9 || scope.SelectedIndex==10)scope.SelectedIndex=0;
                completion=discard?Ui.T("已清理未完成的备份。游戏文件保持不变。"):undo?Ui.T("已撤销最近一次操作，文件已核对。"):plan.Uninstalling?
                    (plan.Changes.All(c=>c.Kind=="list")?Ui.T("已清理失效的清单记录"):Ui.T("已清理 ")+plan.Changes.Count(c=>c.Removing)+Ui.T(" 个文件")+(plan.Changes.Any(c=>c.Kind=="list")?Ui.T("，已更新清单"):""))+
                    (plan.WorkshopRemoval?Ui.T("。若仍在订阅，Steam 可能重新下载。"):Ui.T("。可在备份中撤销。")):
                    Ui.T("变更已应用，文件已核对。重启游戏后请确认实际效果。");
                if(plan!=null && plan.OutputWarning!="")completion+="  "+plan.OutputWarning;
            }
            catch(OperationCanceledException) {Text("Status").Text=Ui.T("已取消预览，未写入。");}
            catch(Exception ex)
            {
                refresh=writing;writing=false;
                Text("Status").Text=Ui.T("操作未完成，请核对提示。");
                MessageBox.Show(Window,ex.Message,Ui.T("操作未完成"),MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally
            {
                if(input!=null)await Task.Run(()=>input.Dispose());
                work=null;job.Dispose();managing=false;writing=false;
                if(!string.IsNullOrEmpty(input?.CleanupIssue))
                    MessageBox.Show(Window,input.CleanupIssue,Ui.T("需要核对临时目录"),MessageBoxButton.OK,MessageBoxImage.Warning);
                Button("Scan").Content=Ui.T("重新扫描");
                Button("Scan").IsEnabled=root.IsEnabled=Button("Browse").IsEnabled=items.IsEnabled=scope.IsEnabled=query.IsEnabled=Button("Reset").IsEnabled=Button("Issues").IsEnabled=true;
                RefreshActions(); if(refresh && !closed)Start(true);
            }
        }
    }
}
