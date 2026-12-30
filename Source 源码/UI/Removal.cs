using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        TextBlock ReviewText(string text,string color="Sub",double size=13)
        {
            var t=new TextBlock {Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,LineHeight=Math.Ceiling(size*1.55)};
            t.SetResourceReference(TextBlock.ForegroundProperty,color);return t;
        }
        Border ReviewBand(UIElement content,string color)
        {
            var panel=new Border {Child=content,Padding=new Thickness(12,9,12,9),CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,0,10)};
            panel.SetResourceReference(Border.BackgroundProperty,color);return panel;
        }
        static string FileRole(string name)
        {
            switch(Path.GetExtension(name).ToLowerInvariant())
            {
                case ".vpk":return Ui.T("模组");
                case ".smx":return Ui.T("插件");
                case ".jpg":return Ui.T("预览图");
                case ".cfg":return Ui.T("配置");
                case ".sp":case ".inc":return Ui.T("源码");
                case ".txt":return name.IndexOf(@"\translations\",StringComparison.OrdinalIgnoreCase)>=0?Ui.T("翻译"):Ui.T("数据");
                default:return Ui.T("文件");
            }
        }
        UIElement RemovalLine(string path,string role,string size,bool edit)
        {
            var row=new DockPanel {Margin=new Thickness(4,6,5,6)};
            var tag=ReviewText(role,edit?"Info":"Danger",12);tag.Width=60;DockPanel.SetDock(tag,Dock.Left);row.Children.Add(tag);
            var bytes=ReviewText(size,"Quiet",12);bytes.Margin=new Thickness(12,0,0,0);DockPanel.SetDock(bytes,Dock.Right);row.Children.Add(bytes);
            var key=ReviewText(path,"Ink");row.Children.Add(key);
            return row;
        }

        internal Window RemovalReview(ChangePlan p,string verb)
        {
            var win=Review(p.Title,"",verb,false);
            win.Height=Math.Min(680,Window.ActualHeight-18);
            var frame=(DockPanel)win.Content;
            frame.Children.RemoveAt(frame.Children.Count-1);
            var footer=frame.Children.OfType<StackPanel>().Last();
            var agree=footer.Children.OfType<CheckBox>().Single();
            agree.Content=Ui.T("已核对清理范围，并关闭游戏、专用服务器和 JSGME。");
            var confirm=footer.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Last();
            confirm.SetResourceReference(Control.ForegroundProperty,"Danger");
            confirm.SetResourceReference(Control.BackgroundProperty,"Risk");
            var scroll=new ScrollViewer {VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            var detail=new StackPanel{Margin=new Thickness(0,0,7,0)};scroll.Content=detail;
            var controls=new DockPanel{Margin=new Thickness(0,0,0,11)};
            DockPanel.SetDock(controls,Dock.Top);frame.Children.Add(controls);
            var summary=ReviewText("","Ink",14);summary.FontWeight=FontWeights.SemiBold;
            var hint=ReviewText(Ui.T("会先备份，可撤销"),"Positive",12);
            hint.ToolTip=Ui.T("先将文件备份到程序旁的 L4D2Desk-Data。与游戏同盘时，磁盘空间不会等量增加。");DockPanel.SetDock(hint,Dock.Right);
            controls.Children.Add(hint);controls.Children.Add(summary);
            Action update=()=>{
                var extra=p.Companions.Where(x=>x.Selected).ToList();
                long bytes=p.Changes.Sum(x=>x.Size)+extra.Sum(x=>x.Bytes);
                var total=p.Changes.Count(x=>x.Removing)+extra.Count;
                summary.Text=(total==0?Ui.T("仅清理失效的清单记录"):Ui.T("移除 ")+total+Ui.T(" 个文件")+
                    (p.Changes.Any(x=>x.Kind=="list")?Ui.T("   ·   更新清单"):""))+Ui.T("   ·   备份约 ")+DeskIndex.Size(bytes);
                agree.IsChecked=false;
            };
            update();
            if(p.WorkshopRemoval)
            {
                var steam=new DockPanel();
                var open=new Button {Content=Ui.T("前往退订  ↗"),Style=(Style)Window.Resources["Small"],Name="OpenSubscription",Margin=new Thickness(10,0,0,0)};
                open.SetResourceReference(Control.ForegroundProperty,"Accent");
                var idList=new ComboBox{Width=128,ItemsSource=p.SubscriptionIds,SelectedIndex=0,Margin=new Thickness(11,0,0,0),VerticalAlignment=VerticalAlignment.Center};
                open.Click+=delegate {OpenWorkshopItem((string)idList.SelectedItem);};
                DockPanel.SetDock(open,Dock.Right);steam.Children.Add(open);
                if(p.SubscriptionIds.Count>1){DockPanel.SetDock(idList,Dock.Right);steam.Children.Add(idList);}
                steam.Children.Add(ReviewText(Ui.T("仅清理本地文件。保留订阅时 Steam 可能重新下载，请在工坊原页取消订阅。"),"Accent"));
                var warning=ReviewBand(steam,"Warm");
                DockPanel.SetDock(warning,Dock.Top);frame.Children.Add(warning);
            }
            if(p.RetainedOutputs.Length>0)
            {
                var kept=new StackPanel();
                var files=p.RetainedOutputs;
                kept.Children.Add(ReviewText(Ui.T("本次保留   ·   ")+files.Length+Ui.T(" 个关联文件   ·   可在“生成文件”中复核"),"Info"));
                foreach(var file in files.Take(3))
                {
                    var path=ReviewText(file.Relative+(file.Shared?Ui.T("    可能共用"):""),"Sub",12);
                    path.Margin=new Thickness(0,4,0,0);
                    kept.Children.Add(path);
                }
                if(files.Length>3)kept.Children.Add(ReviewText(Ui.T("另有 ")+(files.Length-3)+Ui.T(" 个文件也会保留。"),"Quiet",12));
                detail.Children.Add(ReviewBand(kept,"Blue"));
            }
            if(p.Companions.Count!=0)
            {
                var extra=new StackPanel();
                extra.Children.Add(ReviewText(Ui.T("同名附属文件   ·   未确认归属，勾选后才会一并移除"),"Accent"));
                foreach(var f in p.Companions)
                {
                    var item=new CheckBox{Tag=f,Content=ReviewText(f.Key+"     "+DeskIndex.Size(f.Bytes),"Ink",12),Margin=new Thickness(0,6,0,1)};
                    item.Checked+=delegate {f.Selected=true;update();};
                    item.Unchecked+=delegate {f.Selected=false;update();};
                    extra.Children.Add(item);
                }
                detail.Children.Add(ReviewBand(extra,"Warm"));
            }
            var rows=new StackPanel();
            foreach(var c in p.Changes.OrderBy(x=>x.Kind=="list"?1:0))
                rows.Children.Add(RemovalLine(c.To,c.Kind=="list"?Ui.T("更新清单"):FileRole(c.To),DeskIndex.Size(c.Size),c.Kind=="list"));
            detail.Children.Add(ReviewBand(rows,"Base"));
            foreach(string note in p.Notes)
            {
                var text=ReviewText(note,"Sub",12);text.Margin=new Thickness(2,2,3,5);
                detail.Children.Add(text);
            }
            frame.Children.Add(scroll);
            return win;
        }

        internal Window RemnantPicker(ScanResult scan)
        {
            var win=new Window {Owner=Window,Width=Math.Min(660,Window.ActualWidth-32),Height=Math.Min(588,Window.ActualHeight-30),
                MinWidth=530,MinHeight=390,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title=Ui.T("选择残留")};
            DialogStyle(win);
            var frame=new DockPanel{Margin=new Thickness(24,19,24,20)};win.Content=frame;
            var title=ReviewText(Ui.T("清理残留"),"Ink",20);title.FontWeight=FontWeights.Bold;
            DockPanel.SetDock(title,Dock.Top);frame.Children.Add(title);
            var hint=ReviewText(Ui.T("这里只列出主文件已缺失的项目。请先确认下载或同步已经结束。"));
            hint.Margin=new Thickness(0,7,0,15);DockPanel.SetDock(hint,Dock.Top);frame.Children.Add(hint);
            var footer=new DockPanel{Margin=new Thickness(0,15,0,0)};
            DockPanel.SetDock(footer,Dock.Bottom);frame.Children.Add(footer);
            var all=new Button {Name="AllRemnants",Content=Ui.T("全选"),Margin=new Thickness(0,0,8,0)};
            var clear=new Button {Name="ClearRemnants",Content=Ui.T("清空已选")};
            var next=new Button {Name="PreviewRemnants",Style=(Style)Window.Resources["Primary"],Margin=new Thickness(8,0,0,0)};
            var cancel=new Button{Content=Ui.T("取消"),IsCancel=true};
            foreach(var b in new[]{next,cancel,all,clear}){DockPanel.SetDock(b,b==next||b==cancel?Dock.Right:Dock.Left);footer.Children.Add(b);}
            footer.Children.Add(new Border());
            var bar=new DockPanel{Margin=new Thickness(0,0,0,12)};
            DockPanel.SetDock(bar,Dock.Top);frame.Children.Add(bar);
            var pageInfo=ReviewText("","Quiet",12);pageInfo.Margin=new Thickness(12,0,10,0);
            var forward=new Button {Name="NextRemnants",Content=Ui.T("下一页"),Style=(Style)Window.Resources["Small"]};
            var back=new Button {Name="PrevRemnants",Content=Ui.T("上一页"),Style=(Style)Window.Resources["Small"]};
            foreach(FrameworkElement element in new FrameworkElement[]{forward,pageInfo,back}){DockPanel.SetDock(element,Dock.Right);bar.Children.Add(element);}
            var search=new Grid{Margin=new Thickness(0,0,8,0)};bar.Children.Add(search);
            var query=new TextBox {Name="SearchRemnants",MaxLength=255,Padding=new Thickness(11,4,10,4),ToolTip=Ui.T("按文件名或工坊 ID 搜索，切换筛选会保留选择。")};
            var placeholder=ReviewText(Ui.T("搜索文件名或工坊 ID"),"Quiet",13);placeholder.Margin=new Thickness(12,0,6,0);
            placeholder.IsHitTestVisible=false;search.Children.Add(query);search.Children.Add(placeholder);
            var rows=new StackPanel();
            var scroll=new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            frame.Children.Add(ReviewBand(scroll,"Base"));
            const int span=64,limit=256;
            int page=0,count=0;
            foreach(var row in scan.Remnants)row.Selected=false;
            var matches=scan.Remnants.ToArray();
            Action update=()=>{
                int more=matches.Count(x=>!x.Selected),shown=matches.Length-more;
                next.Content=Ui.T("预览清理   ")+count;next.IsEnabled=count>0 && count<=limit;clear.IsEnabled=count>0;
                all.Content=count<limit && more>limit-count?(count==0?Ui.T("选前 "):Ui.T("再选 "))+(limit-count)+Ui.T(" 项"):query.Text.Trim().Length==0?Ui.T("全选"):Ui.T("全选匹配");
                all.IsEnabled=more!=0 && count<limit;
                hint.Text=count>=limit?Ui.T("已选满 256 项。请先清理这一批，或取消部分勾选。"):
                    shown<count?Ui.T("已选 ")+count+Ui.T(" 项，含搜索结果外的 ")+(count-shown)+Ui.T(" 项。预览会列出所有选中项目。"):
                    Ui.T("这里只列出主文件已缺失的项目。请先确认下载或同步已经结束。");
                foreach(var item in rows.Children.OfType<CheckBox>())
                    item.IsEnabled=count<limit || item.IsChecked==true;
            };
            Action render=()=>{
                int pages=Math.Max(1,(matches.Length+span-1)/span);
                page=Math.Max(0,Math.Min(page,pages-1));
                pageInfo.Text=matches.Length+Ui.T(" 项")+(pages>1?"    "+(page+1)+" / "+pages:"");
                back.Visibility=forward.Visibility=Show(pages>1);back.IsEnabled=page>0;forward.IsEnabled=page+1<pages;
                rows.Children.Clear();
                foreach(var row in matches.Skip(page*span).Take(span))
                {
                    var info=new StackPanel();info.Children.Add(ReviewText(row.Label,"Ink",14));info.Children.Add(ReviewText(row.Description,"Quiet",12));
                    var check=new CheckBox{Tag=row,Content=info,IsChecked=row.Selected,Margin=new Thickness(4,7,9,7),HorizontalContentAlignment=HorizontalAlignment.Stretch};
                    check.Checked+=delegate {row.Selected=true;count++;update();};
                    check.Unchecked+=delegate {row.Selected=false;count--;update();};
                    rows.Children.Add(check);
                }
                if(matches.Length==0)rows.Children.Add(ReviewText(Ui.T("没有匹配的残留文件。")));
                update();scroll.ScrollToTop();
            };
            query.TextChanged+=delegate {
                placeholder.Visibility=Show(query.Text.Length==0);page=0;
                string term=query.Text.Trim();
                matches=scan.Remnants.Where(x=>x.Key.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                render();
            };
            forward.Click+=delegate {page++;render();};back.Click+=delegate {page--;render();};
            all.Click+=delegate {
                foreach(var row in matches.Where(x=>!x.Selected).Take(limit-count)){row.Selected=true;count++;}
                render();
            };
            clear.Click+=delegate {foreach(var row in scan.Remnants)row.Selected=false;count=0;render();};
            next.Click+=delegate {win.DialogResult=true;};render();
            return win;
        }
        void ChooseRemnants()
        {
            if(!CanWrite || data.Remnants.Count==0)return;
            var scan=data;
            if(RemnantPicker(scan).ShowDialog()!=true)return;
            var selected=scan.Remnants.Where(x=>x.Selected).ToArray();
            Manage(null,false,false,ct=>Uninstall.Clean(scan,selected,ct));
        }
    }
}
