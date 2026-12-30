using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        Window RenderDialog(string title,int width,int height,out DockPanel content)
        {
            content=new DockPanel {Margin=new Thickness(22,17,22,18)};
            var view=new Window {Owner=Window,Title=title,Width=Math.Min(width,Window.ActualWidth-24),Height=Math.Min(height,Window.ActualHeight-22),
                MinWidth=720,MinHeight=460,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Content=new Border {Background=(Brush)Window.Resources["Surface"],Child=content}};
            DialogStyle(view);
            return view;
        }
        T Place<T>(DockPanel parent,T child,Dock dock) where T:UIElement
        { DockPanel.SetDock(child,dock);parent.Children.Add(child);return child; }
        TextBlock MetricText(string value,string color="Sub",double size=13,bool bold=false)
        {
            var label=ReviewText(value,color,size);
            label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
            if(bold)label.FontWeight=FontWeights.SemiBold;
            return label;
        }
        Button MetricButton(string title,string key="",string style="",bool cancel=false)
        {
            var b=new Button {Content=title,Name=key,IsCancel=cancel};
            if(style!="")b.Style=(Style)Window.Resources[style];
            return b;
        }
        Border MetricBand(UIElement view,string color="Base")
        {
            var b=ReviewBand(view,color);b.Margin=new Thickness(0);b.CornerRadius=new CornerRadius(10);
            return b;
        }
        internal Window TextureDialog(ScanResult scan)
        {
            DockPanel body;
            var win=RenderDialog(Ui.T("贴图排查"),982,708,out body);
            var header=Place(body,new DockPanel(),Dock.Top);
            var how=Place(header,MetricButton(Ui.T("导出列表"),"TexturesExport","Small"),Dock.Right);
            how.IsEnabled=false;
            header.Children.Add(MetricText(Ui.T("贴图排查"),"Ink",21,true));
            var desc=Place(body,MetricText(Ui.T("正在读取 VPK 里的贴图信息…"),"Sub"),Dock.Top);
            desc.Name="TexturesSummary";desc.Margin=new Thickness(0,4,0,13);
            var filters=Place(body,new DockPanel {Margin=new Thickness(0,0,0,12),IsEnabled=false},Dock.Top);
            var states=Place(filters,new ComboBox{Name="TextureState",Width=116,ItemsSource=new[]{Ui.T("已启用"),Ui.T("全部状态"),Ui.T("已停用"),Ui.T("开关未知")},SelectedIndex=0},Dock.Left);
            var quality=Place(filters,new ComboBox{Name="TextureSize",Width=135,ItemsSource=new[]{Ui.T("不限贴图类型"),Ui.T("含 2K 及以上"),Ui.T("含 4K 及以上"),Ui.T("含动画贴图"),Ui.T("未能识别")},SelectedIndex=0,Margin=new Thickness(9,0,10,0)},Dock.Left);
            var query=new TextBox{Name="TextureQuery",ToolTip=Ui.T("搜索模组名、VPK 文件名或工坊编号")};
            var search=new Grid();
            var hint=MetricText(Ui.T("搜索模组名、文件名或工坊编号"),"Quiet");
            hint.IsHitTestVisible=false;hint.Margin=new Thickness(12,0,8,0);
            search.Children.Add(query);search.Children.Add(hint);filters.Children.Add(search);
            var foot=Place(body,new DockPanel{Margin=new Thickness(0,14,0,0)},Dock.Bottom);
            var next=Place(foot,MetricButton(Ui.T("预览停用"),"TexturesOff","Primary"),Dock.Right);
            next.Margin=new Thickness(8,0,0,0);next.IsEnabled=false;
            Place(foot,MetricButton(Ui.T("关闭"),"","",true),Dock.Right);
            var pick=Place(foot,MetricButton(Ui.T("全选匹配"),"TexturesPick","Small"),Dock.Left);
            pick.IsEnabled=false;pick.ToolTip=Ui.T("勾选当前筛选内可停用的模组，保留筛选外的选择");
            var reset=Place(foot,MetricButton(Ui.T("清空选择"),"TexturesClear","Small"),Dock.Left);
            reset.Visibility=Visibility.Collapsed;
            var summary=MetricText(Ui.T("只读取文件，不会解压贴图或更改模组。"),"Quiet",12.5);
            summary.TextWrapping=TextWrapping.Wrap;
            summary.Name="TexturesNote";summary.Margin=new Thickness(0,0,10,0);foot.Children.Add(summary);
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.15,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(grid);
            var list=new ListBox {Name="TextureRows",ItemTemplate=(DataTemplate)Window.Resources["TextureRow"]};
            var left=new DockPanel();
            var heading=Place(left,MetricText(Ui.T("按包内贴图体积排序"),"Quiet",12.5),Dock.Top);
            heading.Margin=new Thickness(8,4,0,6);
            var stack=new Grid();stack.Children.Add(list);left.Children.Add(stack);
            var empty=ReviewText(Ui.T("正在扫描…"),"Quiet");empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.TextAlignment=TextAlignment.Center;stack.Children.Add(empty);
            var a=MetricBand(left);a.Padding=new Thickness(7,7,7,7);grid.Children.Add(a);
            var detail=new DockPanel();
            var b=MetricBand(detail);b.Padding=new Thickness(15,11,13,13);
            Grid.SetColumn(b,2);grid.Children.Add(b);
            var locate=Place(detail,MetricButton(Ui.T("在内容库定位"),"TexturesLocate"),Dock.Bottom);
            locate.IsEnabled=false;locate.Margin=new Thickness(0,8,0,0);
            var right=new StackPanel{Margin=new Thickness(1,0,8,0)};
            detail.Children.Add(new ScrollViewer{Content=right,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            bool available=CanWrite&&!renderWorker&&!renderProbe&&!renderRecover&&!RenderBridge.Busy;
            var cts=new CancellationTokenSource();
            bool gone=false,clearing=false,scanning=true;
            win.Closed+=delegate{gone=true;if(scanning)cts.Cancel();};
            TexturePack[] all=new TexturePack[0],shown=all;
            Action update=()=>{
                if(clearing)return;
                var picked=all.Where(x=>x.Chosen).ToArray();
                int count=picked.Length,hidden=count-shown.Count(x=>x.Chosen);
                next.Content=count==0?Ui.T("预览停用"):Ui.T("预览停用  ")+count;next.IsEnabled=count>0&&available;
                reset.Visibility=Show(count!=0);
                pick.IsEnabled=available&&shown.Any(x=>x.Available&&!x.Chosen);
                pick.Visibility=Show(available);
                summary.Text=count>0?Ui.T("已选 ")+count+Ui.T(" 个，合计 ")+TexturePack.Size(picked.Sum(x=>x.Bytes))+(hidden==0?"":Ui.T("，含筛选外 ")+hidden+Ui.T(" 个")):
                    !available?Ui.T("当前仅查看。请在游戏退出且内容库可写时预览停用。"):Ui.T("勾选要排查的模组，再预览停用。不会卸载文件。");
                summary.ToolTip=summary.Text;
            };
            Action select=()=>{
                right.Children.Clear();
                var pack=list.SelectedItem as TexturePack;
                locate.IsEnabled=pack!=null;
                if(pack==null)
                {
                    right.Children.Add(ReviewText(Ui.T("选择左侧模组，查看体积最大的贴图。"),"Quiet"));
                    return;
                }
                (right.Parent as ScrollViewer)?.ScrollToTop();
                var name=MetricText(pack.Title,"Ink",16,true);name.ToolTip=pack.Title;right.Children.Add(name);
                var file=MetricText(pack.Source.PathName,"Quiet",12);file.ToolTip=pack.Source.AddonKey;right.Children.Add(file);
                if(pack.Problem!=""){right.Children.Add(ReviewText(pack.Problem,"Danger"));return;}
                if(!pack.Available)right.Children.Add(ReviewText(pack.ActionHint,"Quiet",12));
                var count=ReviewText(pack.Count+Ui.T(" 张贴图   ·   ")+pack.High+Ui.T(" 张 ≥ 2K   ·   ")+pack.Ultra+Ui.T(" 张 ≥ 4K"),"Positive");
                count.Margin=new Thickness(0,12,0,2);right.Children.Add(count);
                right.Children.Add(ReviewText(Ui.T("动画 ")+pack.Animations+Ui.T(" 张   ·   尺寸未知 ")+pack.Unknown+Ui.T(" 张"),"Sub",12.5));
                if(pack.Unknown>0)right.Children.Add(ReviewText(Ui.T("部分文件头或分卷不可用，仅计入目录标记的体积。"),"Accent",12));
                var peak=MetricText(Ui.T("体积最大")+(pack.Count>8?Ui.T("的 8 张"):Ui.T("的贴图")),"Quiet",12.5);
                peak.Margin=new Thickness(0,17,0,3);right.Children.Add(peak);
                foreach(var tex in pack.Largest)
                {
                    var row=new DockPanel {Margin=new Thickness(0,6,0,0),ToolTip=tex.Member};
                    Place(row,MetricText(TexturePack.Size(tex.Bytes),"Ink",13,true),Dock.Right);
                    var label=MetricText(tex.Member.Substring(tex.Member.LastIndexOf('/')+1),"Sub");
                    label.Margin=new Thickness(0,0,10,0);row.Children.Add(label);
                    right.Children.Add(row);right.Children.Add(MetricText(tex.Detail,"Quiet",12));
                }
                var note=ReviewText(Ui.T("按长边 2048 / 4096 像素分组，4K 计入 2K 及以上。体积按 VPK 目录统计，实际占用取决于加载场景和画质。"),"Quiet",12);
                note.Margin=new Thickness(0,12,0,0);right.Children.Add(note);
            };
            Action filter=()=>{
                string text=query.Text.Trim();
                hint.Visibility=Show(query.Text.Length==0);
                var old=list.SelectedItem as TexturePack;
                shown=all.Where(x=>
                    (states.SelectedIndex==1||states.SelectedIndex==0&&x.Source.Enabled==true||
                    states.SelectedIndex==2&&x.Source.Enabled==false||states.SelectedIndex==3&&!x.Source.Enabled.HasValue)&&
                    (quality.SelectedIndex==0||quality.SelectedIndex==1&&x.High>0||quality.SelectedIndex==2&&x.Ultra>0||
                    quality.SelectedIndex==3&&x.Animations>0||quality.SelectedIndex==4&&(x.Unknown!=0||x.Problem!=""))&&
                    (text.Length==0||(x.Title+"\n"+x.Source.AddonKey).IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
                list.ItemsSource=shown;
                list.SelectedIndex=shown.Length==0?-1:Math.Max(0,Array.IndexOf(shown,old));
                if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                heading.Text=shown.Length+Ui.T(" 个模组   ·   按包内贴图体积从大到小");
                int bad=shown.Count(x=>x.Problem!=""),missed=all.Length-shown.Length;
                desc.Text=Ui.T("包内 ")+TexturePack.Size(shown.Sum(x=>x.Bytes))+"    /    "+shown.Sum(x=>(long)x.Count).ToString("N0")+Ui.T(" 张贴图    /    ")+
                    shown.Sum(x=>(long)x.High).ToString("N0")+Ui.T(" 张 ≥ 2K    /    ")+shown.Sum(x=>(long)x.Ultra).ToString("N0")+Ui.T(" 张 ≥ 4K")+
                    (bad>0?"    /    "+bad+Ui.T(" 个包读取失败"):"")+Ui.T("      ·      体积不代表内存用量");
                desc.ToolTip=desc.Text;
                empty.Text=missed==0?Ui.T("未在附加内容 VPK 中找到贴图"):Ui.T("没有匹配的模组\n可切换状态、分辨率或清空搜索");
                empty.Visibility=Show(shown.Length==0);
                how.IsEnabled=shown.Length>0;select();update();
            };
            query.TextChanged+=delegate{filter();};states.SelectionChanged+=delegate{filter();};
            quality.SelectionChanged+=delegate{filter();};list.SelectionChanged+=delegate{select();};
            pick.Click+=delegate{clearing=true;foreach(var p in shown)if(p.Available)p.Chosen=true;clearing=false;list.Items.Refresh();update();};
            reset.Click+=delegate{clearing=true;foreach(var p in all)p.Chosen=false;clearing=false;list.Items.Refresh();update();};
            locate.Click+=delegate{var p=list.SelectedItem as TexturePack;if(p!=null){win.Tag=p.Source;win.DialogResult=true;}};
            next.Click+=delegate{win.Tag=all.Where(x=>x.Chosen&&x.CanDisable).ToArray();win.DialogResult=true;};
            how.Click+=delegate{win.Tag=shown;win.DialogResult=false;};
            win.Loaded+=async delegate{
                var progress=new Progress<string>(s=>{if(!gone&&!filters.IsEnabled){desc.Text=s;desc.ToolTip=s;}});
                try
                {
                    all=await Task.Run(()=>TextureReview.Read(scan,cts.Token,progress));
                    if(gone)return;
                    foreach(var row in all){row.Available=available&&row.CanDisable;row.Changed=update;}
                    if(!all.Any(p=>p.Source.Enabled==true))states.SelectedIndex=1;
                    filters.IsEnabled=true;filter();
                }
                catch(OperationCanceledException){}
                catch(Exception ex){if(!gone){desc.Text=Ui.T("排查未完成");empty.Text=ex.GetBaseException().Message;}}
                finally{scanning=false;cts.Dispose();}
            };
            return win;
        }
        void OpenTextures()
        {
            var scan=data;
            var dialog=TextureDialog(scan);
            bool confirm=dialog.ShowDialog()==true;
            if(!Ready||scan!=data||dialog.Tag==null)return;
            if(dialog.Tag is Entry){ShowEntry((Entry)dialog.Tag);return;}
            var rows=(TexturePack[])dialog.Tag;
            if(!confirm)
            {
                Export(Ui.T("贴图排查"),new[]{Ui.T("模组"),Ui.T("文件"),Ui.T("清单状态"),Ui.T("包内贴图字节"),Ui.T("贴图数"),Ui.T("长边≥2048"),Ui.T("长边≥4096"),Ui.T("动画"),Ui.T("尺寸未知"),Ui.T("最大贴图"),Ui.T("读取问题")},
                    rows.Select(x=>new[]{x.Title,x.Source.AddonKey,x.Source.Enabled==true?Ui.T("启用"):x.Source.Enabled==false?Ui.T("停用"):Ui.T("未知"),x.Bytes.ToString(),
                        x.Count.ToString(),x.High.ToString(),x.Ultra.ToString(),x.Animations.ToString(),x.Unknown.ToString(),x.Largest.FirstOrDefault()?.Member??"",x.Problem}));
                return;
            }
            if(rows.Length==0||!CanWrite||RenderBridge.Busy||renderWorker){Tell(Ui.T("游戏或内容库正在使用，未停用任何模组。"));return;}
            var desired=rows.ToDictionary(x=>x.Source.SwitchKey,x=>false,Library.Ignore);
            Manage(null,false,false,ct=>BatchChanges.Build(scan,desired,Ui.T("排查贴图 · 停用所选模组"),ct));
        }

        RenderSample observed;
        RunSampler sampler;
        void UpdateMark(RenderSample current)
        {
            if(sampler!=null&&sampler.Ended(current))
            {
                sampler=null;Tell(Ui.T("本次渲染已结束，未完成的片段未保存。"));
            }
            observed=current;
            bool live=current.Paired&&current.Total!=null;
            bool waiting=sampler!=null&&sampler.Waiting;
            if(sampler!=null&&live&&sampler.Advance(current,renderClock.ElapsedMilliseconds))
            {
                try{FinishRun();}
                catch(Exception ex){Tell(Ui.T("保存采样失败，可点击结束采样重试。")+ex.GetBaseException().Message);}
            }
            if(waiting&&sampler!=null&&!sampler.Waiting)
                Tell(Ui.T("正在采样   ·   ")+sampler.Target+Ui.T(" 秒后自动保存，无需切回管理器。"));
            Text("RenderActiveSize").Visibility=Show(current.Running);
            Text("RenderActiveSize").Text=live?(current.Vulkan?"Vulkan":"D3D9")+"   ·   "+current.Total.Width+" × "+current.Total.Height:
                IsExternal(current)?Ui.T("仅观察地址空间"):IsNative(current)?Ui.T("原版 D3D9   ·   仅记录地址空间"):Ui.T("等待帧数据");
            Button("RenderCapture").Visibility=Show(live||sampler!=null);
            Button("RenderCapture").IsEnabled=live||sampler!=null&&sampler.Waiting;
            Box("RenderPeriod").Visibility=Show(live&&sampler==null);
            Button("RenderStart").Visibility=Box("RenderBackend").Visibility=Box("RenderMap").Visibility=Show(!current.Running&&sampler==null);
            Button("RenderCapture").Content=sampler==null?Ui.T("开始采样"):sampler.Waiting?Ui.T("准备中  ·  取消"):
                sampler.Target!=0?Ui.T("提前结束   ")+(sampler.Elapsed/1000000)+" / "+sampler.Target+Ui.T(" 秒"):Ui.T("结束采样   ")+(sampler.Elapsed/1000000)+Ui.T(" 秒");
            Button("RenderCapture").ToolTip=sampler==null?Ui.T("手动采样建议持续 30 秒以上。定时采样会先等待 5 秒再计时。"):
                sampler.Waiting?Ui.T("等待切回游戏，点击可取消。"):Ui.T("结束后保存这段数据。在「性能对比」中查看。");
        }
        void FinishRun()
        {
            var run=sampler.Record;
            if(run.Total==null||run.Total.Us<1000000){Tell(Ui.T("尚无足够帧数据，请等待下一次刷新。"));return;}
            run.End=DateTime.UtcNow;RenderRuns.Add(data.Root,run);sampler=null;
            Tell(Ui.T("片段已保存   ·   ")+run.Duration+"   ·   "+run.Fps.ToString("N1")+Ui.T(" FPS   ·   点击「性能对比」查看"));
        }
        void MarkRun()
        {
            if(sampler!=null&&sampler.Waiting)
            {sampler=null;UpdateMark(observed);Tell(Ui.T("已取消本次定时采样。"));return;}
            if(observed==null||observed.Total==null||!observed.Paired)return;
            if(sampler==null)
            {
                int index=Box("RenderPeriod").SelectedIndex;
                sampler=new RunSampler(observed,index==1?30:index==2?60:0,renderClock.ElapsedMilliseconds);
                Tell(sampler.Waiting?Ui.T("请切回游戏。5 秒后开始定时采样，完成后自动保存。"):Ui.T("采样已开始，建议持续 30 秒以上。完成后点击「结束采样」。"));
            }
            else FinishRun();
            UpdateMark(observed);
        }
        void OpenRuns()
        {
            var rows=RenderRuns.ReadAll(data.Root);
            var dialog=RunDialog(rows);
            if(dialog.ShowDialog()!=true||rows.Length==0)return;
            bool hd=rows.Any(x=>x.Texture.Mode!=0),pre=rows.Any(x=>x.Texture.Prefetch);
            Export(Ui.T("性能记录"),new[]{Ui.T("本机结束时间"),Ui.T("接口"),Ui.T("采样范围"),Ui.T("分辨率"),Ui.T("尺寸切换数"),Ui.T("帧间隔数"),Ui.T("累计微秒"),Ui.T("等待微秒"),Ui.T("同步次数"),
                Ui.T("超过1/60秒"),Ui.T("超过1/30秒"),Ui.T("地址占用峰值字节"),Ui.T("最小连续空闲字节"),Ui.T("渲染端私有峰值字节"),Ui.T("地址采样次数"),Ui.T("平均FPS")}
                    .Concat(hd?new[]{Ui.T("高清纹理按需加载"),Ui.T("本局贴图释放峰值字节"),Ui.T("本局累计恢复次数"),Ui.T("本局累计恢复失败次数")}:new string[0])
                    .Concat(pre?new[]{Ui.T("本局预备贴图取用次数"),Ui.T("本局预读完成后恢复次数"),Ui.T("本局同步补读次数"),Ui.T("单帧纹理恢复峰值微秒")}:new string[0]).ToArray(),
                rows.Select(x=>new[]{x.End.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),x.Api,x.Kind,x.Resolution,x.Total.Changes.ToString(),
                    x.Total.Frames.ToString(),x.Total.Us.ToString(),x.Total.Wait.ToString(),x.Total.Syncs.ToString(),x.Total.Slow.ToString(),
                    x.Total.Stalls.ToString(),x.Samples>0?x.Peak.ToString():"",x.Samples>0?x.Minimum.ToString():"",
                    x.Private>0?x.Private.ToString():"",x.Samples.ToString(),x.Fps.ToString("0.00",CultureInfo.InvariantCulture)}
                    .Concat(hd?x.Texture.Export():new string[0]).Concat(pre?x.Texture.Extra():new string[0]).ToArray()));
        }
        static void MetricColumns(Grid grid)
        {
            foreach(double width in new[]{1.25,1.08,1.08,.84})grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(width,GridUnitType.Star)});
        }
        static void MetricColumn(Grid grid,FrameworkElement view,int column)
        {
            Grid.SetColumn(view,column);view.Margin=new Thickness(8,0,8,0);grid.Children.Add(view);
        }
        internal Window RunDialog(RenderRun[] rows)
        {
            DockPanel content;
            var win=RenderDialog(Ui.T("性能对比"),916,727,out content);
            var title=Place(content,new DockPanel(),Dock.Top);
            var close=Place(title,MetricButton(Ui.T("关闭"),"","",true),Dock.Right);
            close.Margin=new Thickness(10,0,0,0);
            var save=Place(title,MetricButton(Ui.T("导出全部"),"RunsExport","Small"),Dock.Right);
            save.Click+=delegate{win.DialogResult=true;};save.IsEnabled=rows.Length>0;
            title.Children.Add(MetricText(Ui.T("性能对比"),"Ink",21,true));
            if(rows.Length==0)
            {
                var instructions=new StackPanel {VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
                instructions.Children.Add(MetricText(Ui.T("还没有渲染记录"),"Ink",19,true));
                var note=ReviewText(Ui.T("从管理器启动 64 位渲染，正常退出后会自动记录整局数据。\n只想对比实战表现，可以进图后点「开始采样」，在同一路段运行一段时间再结束。\n\n记录仅保存在本机，按游戏目录分别保留最近 30 条。"),"Sub",14);
                note.Margin=new Thickness(0,12,0,0);instructions.Children.Add(note);content.Children.Add(instructions);
                return win;
            }
            var prompt=Place(content,MetricText(Ui.T("最近 ")+rows.Length+Ui.T(" 条   ·   选择相同场景和画质。整局数据含菜单与读图，片段按最近一次刷新的计数截取。"),"Quiet",12.5),Dock.Top);
            prompt.Margin=new Thickness(0,2,0,13);
            var selectors=Place(content,new Grid{Margin=new Thickness(0,0,0,12)},Dock.Top);
            selectors.ColumnDefinitions.Add(new ColumnDefinition());
            selectors.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            selectors.ColumnDefinitions.Add(new ColumnDefinition());
            var swap=MetricButton(Ui.T("交换"),"RunsSwap","Small");MetricColumn(selectors,swap,1);
            var left=new ComboBox{Name="RunA",DisplayMemberPath="Name",ItemsSource=rows};
            var right=new ComboBox{Name="RunB",DisplayMemberPath="Name",ItemsSource=rows};
            left.IsSynchronizedWithCurrentItem=right.IsSynchronizedWithCurrentItem=false;
            selectors.Children.Add(left);Grid.SetColumn(right,2);selectors.Children.Add(right);
            if(rows.Length==1)
            {
                right.IsEnabled=false;
                MetricColumn(selectors,MetricText(Ui.T("等待第二次采样"),"Quiet"),2);
            }
            var footer=Place(content,new StackPanel {Margin=new Thickness(0,11,0,0)},Dock.Bottom);
            var noteLine=ReviewText("","Sub",12.5);noteLine.Name="RunsHint";
            footer.Children.Add(noteLine);
            footer.Children.Add(ReviewText(Ui.T("帧率按累计间隔计算。内存约每 1.5 秒观察一次，单位 MiB。绿色代表该指标方向更好。"),"Quiet",12));
            var table=new StackPanel();
            var scroll=new ScrollViewer {Content=table,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            content.Children.Add(MetricBand(scroll));
            Action draw=()=>{
                table.Children.Clear();
                var a=left.SelectedItem as RenderRun;var b=right.SelectedItem as RenderRun;
                if(a==null)return;
                bool pair=b!=null&&a!=b;
                if(!pair)b=null;
                swap.IsEnabled=pair;
                var columns=new Grid {Margin=new Thickness(0,4,0,8)};
                MetricColumns(columns);
                MetricColumn(columns,MetricText(Ui.T("观测指标"),"Quiet",13,true),0);
                MetricColumn(columns,MetricText("A   "+a.Api,"Info",14,true),1);
                MetricColumn(columns,MetricText(pair?"B   "+b.Api:Ui.T("待对比"),"Dawn",14,true),2);
                MetricColumn(columns,MetricText(Ui.T("B 相对 A"),"Quiet",13,true),3);
                table.Children.Add(columns);
                Action<string,string,string,string,string,bool> line=(name,x,y,delta,color,strong)=>{
                    var grid=new Grid {Margin=new Thickness(0,6,0,6)};
                    MetricColumns(grid);
                    MetricColumn(grid,MetricText(name,"Sub",13),0);
                    MetricColumn(grid,MetricText(x,"Ink",strong?17:14,strong),1);
                    MetricColumn(grid,MetricText(y,"Ink",strong?17:14,strong),2);
                    MetricColumn(grid,MetricText(delta,color,13.5,true),3);
                    var edge=new Border{Child=grid,BorderThickness=new Thickness(0,1,0,0)};
                    edge.SetResourceReference(Border.BorderBrushProperty,"LineSoft");
                    table.Children.Add(edge);
                };
                bool showHd=a.Texture.Mode!=0||pair&&b.Texture.Mode!=0;
                if(showHd)
                {
                    line(Ui.T("高清纹理按需加载"),a.Texture.Setting,pair?b.Texture.Setting:"—","—","Quiet",false);
                }
                line(Ui.T("分辨率"),a.Resolution,pair?b.Resolution:"—","—","Quiet",false);
                line(Ui.T("累计时长"),a.Duration,pair?b.Duration:"—","—","Quiet",false);
                Action<string,Func<RenderRun,double>,string,string,bool> metric=(name,read,format,unit,higher)=>{
                    double x=read(a),y=pair?read(b):double.NaN;
                    // Match the displayed precision so that subtracting the two columns reproduces the difference.
                    int decimals=format[1]-'0';
                    x=Math.Round(x,decimals,MidpointRounding.AwayFromZero);
                    y=Math.Round(y,decimals,MidpointRounding.AwayFromZero);
                    double delta=y-x;
                    bool valid=pair&&!double.IsNaN(delta);
                    string first=double.IsNaN(x)?"—":x.ToString(format)+unit,second=double.IsNaN(y)?"—":y.ToString(format)+unit;
                    bool different=valid&&Math.Abs(delta).ToString(format)!=0d.ToString(format);
                    string sign=different?(delta>0?"+":"−"):"";
                    string change=valid?sign+Math.Abs(delta).ToString(format)+(unit=="%"?Ui.T(" 个百分点"):unit):"—";
                    string color=different?((delta>0)==higher?"Positive":"Danger"):"Quiet";
                    line(name,first,second,change,color,name==Ui.T("平均 FPS")||name==Ui.T("游戏地址占用峰值"));
                };
                metric(Ui.T("平均 FPS"),x=>x.Fps,"N1","",true);
                metric(Ui.T("平均帧时间"),x=>x.Millis,"N2"," ms",false);
                metric(Ui.T("超过 16.67 ms"),x=>x.SlowPct,"N2","%",false);
                metric(Ui.T("超过 33.33 ms"),x=>x.StallPct,"N2","%",false);
                metric(Ui.T("每帧同步等待"),x=>x.WaitMs,"N2"," ms",false);
                metric(Ui.T("每帧同步次数"),x=>x.Batches,"N1","",false);
                metric(Ui.T("游戏地址占用峰值"),x=>x.Samples>0?x.Peak/1048576.0:double.NaN,"N0","",false);
                metric(Ui.T("最小连续空闲区"),x=>x.Samples>0?x.Minimum/1048576.0:double.NaN,"N0","",true);
                metric(Ui.T("渲染端私有峰值"),x=>x.Private>0?x.Private/1048576.0:double.NaN,"N0","",false);
                if(showHd)
                {
                    // HD counters come from the device's lifetime. A marked
                    // interval can start long after some of these releases.
                    Func<RenderRun,string> size=r=>r!=null&&r.Texture.Active?(r.Texture.Peak/1048576.0).ToString("N0")+" MiB":"—";
                    Func<RenderRun,string> reads=r=>r!=null&&r.Texture.Active?r.Texture.Restored.ToString("N0")+Ui.T(" 次"):"—";
                    line(Ui.T("本局贴图释放峰值"),size(a),size(b),Ui.T("贴图数据量"),"Quiet",false);
                    line(Ui.T("本局累计恢复"),reads(a),reads(b),"—","Quiet",false);
                    if(a.Texture.Prefetch||pair&&b.Texture.Prefetch)
                    {
                        Func<RenderRun,string> pre=r=>r!=null&&r.Texture.Prefetch?r.Texture.Saved.ToString("N0")+Ui.T(" 次"):"—";
                        Func<RenderRun,string> sync=r=>r!=null&&r.Texture.Prefetch?r.Texture.Direct.ToString("N0")+Ui.T(" 次"):"—";
                        Func<RenderRun,string> peak=r=>r!=null&&r.Texture.Prefetch?(r.Texture.PeakUs/1000.0).ToString("N2")+" ms":"—";
                        line(Ui.T("本局预取命中"),pre(a),pre(b),"—","Quiet",false);
                        line(Ui.T("本局同步补读"),sync(a),sync(b),"—","Quiet",false);
                        line(Ui.T("单帧恢复最长"),peak(a),peak(b),"—","Quiet",false);
                    }
                }
                bool mixed=pair&&(a.Scene!=b.Scene||a.Pool!=b.Pool||a.Stack!=b.Stack||a.Texture.Mode!=b.Texture.Mode||a.Texture.Prefetch!=b.Texture.Prefetch||a.Total.Width!=b.Total.Width||a.Total.Height!=b.Total.Height||a.Total.Changes!=0||b.Total.Changes!=0);
                noteLine.Text=!pair?(rows.Length==1?Ui.T("目前只有一条记录。再次采样后即可对比。"):Ui.T("请选择两条不同的记录。")):
                    pair&&a.Texture.Mode!=b.Texture.Mode?Ui.T("按需加载状态不同。比较内存请看渲染端私有峰值，并核对场景、画质和增强选项。"):
                    pair&&a.Texture.Prefetch!=b.Texture.Prefetch?Ui.T("预取状态不同。未记录的指标显示为横线。请结合慢帧和私有占用比较。"):
                    mixed?Ui.T("场景、增强选项或分辨率不同。星号表示途中改过分辨率，比较时请核对设置。"):
                    a.Scene==3?Ui.T("快测包含启动和读图。请保持相同画质、模组与前台状态，地图中途退出会缩短记录。"):
                    a.Total.Us<30000000||b.Total.Us<30000000?Ui.T("有片段不足 30 秒，建议延长采样。"):Ui.T("请核对场景、模组和限帧设置。接口并非影响帧率的唯一因素。");
                noteLine.SetResourceReference(TextBlock.ForegroundProperty,mixed?"Accent":"Sub");
            };
            int other=Array.FindIndex(rows,1,x=>x.Scene==rows[0].Scene&&x.Pool==rows[0].Pool&&x.Stack==rows[0].Stack&&x.Total.Width==rows[0].Total.Width&&x.Total.Height==rows[0].Total.Height);
            left.SelectedIndex=other>0?other:rows.Length>1?1:0;right.SelectedIndex=rows.Length>1?0:-1;
            left.SelectionChanged+=delegate{draw();};right.SelectionChanged+=delegate{draw();};
            swap.Click+=delegate{int first=left.SelectedIndex;left.SelectedIndex=right.SelectedIndex;right.SelectedIndex=first;};
            draw();return win;
        }
    }
}
