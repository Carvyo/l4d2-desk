using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Threading.Tasks;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        bool tracing;
        async void OpenTrace()
        {
            if(tracing||closed||!Ready)return;
            tracing=true;
            try
            {
                var root=data.Root;
                while(!closed&&Ready&&Library.Ignore.Equals(data.Root,root))
                {
                    string warning="";
                    var history=await Task.Run(()=>new FlightBook(root).List(out warning));
                    CrashStamp[] stamps;
                    try{stamps=await Task.Run(()=>CrashStamp.Recent(root));}
                    catch(Exception){stamps=Array.Empty<CrashStamp>();warning=Ui.T("无法检查游戏转储，仍可查看已保存的诊断。");}
                    if(closed||!Ready||!Library.Ignore.Equals(root,data.Root))return;
                    var dialog=TraceDialog(history,stamps,warning);
                    if(dialog.ShowDialog()!=true)return;
                    if((dialog.Tag as string)=="refresh")continue;
                    var selection=dialog.Tag as Tuple<Flight,bool,bool>;
                    if(selection!=null&&Ready&&Library.Ignore.Equals(root,data.Root))
                    {
                        if(selection.Item3)Export(Ui.T("整局资源趋势"),Flight.TrendColumns,selection.Item1.ExportTrend());
                        else Export(Ui.T("稳定性时间线"),Flight.ExportColumns,selection.Item1.ExportRows(selection.Item2));
                    }
                    return;
                }
            }
            catch(Exception e){if(!closed)Problem(e);}
            finally{tracing=false;}
        }
        static string TraceValue(int column,long value)
        {
            if(value<0)return "—";
            if(column==4||column==5)return (value/10.0).ToString("0.0")+" FPS";
            if(column==6)return FrameTime(value);
            if(Math.Abs(column)>=1&&Math.Abs(column)<=3)return MemoryText(value);
            return value.ToString("N0");
        }
        void TracePlot(Canvas graph,Flight entry,int column,TextBlock range,TextBlock caption)
        {
            graph.Children.Clear();
            bool overview=column<0;
            int slot=Math.Abs(column);
            var all=overview?entry.Trend:entry.Rows;
            var points=all.Where(row=>row[slot]>=0).ToArray();
            if(points.Length==0)
            {
                range.Text=Ui.T("暂无数据");caption.Text=Ui.T("此项没有可用读数");
                graph.Children.Add(MetricText(overview&&entry.Backend==0&&slot>=3?Ui.T("原版没有独立渲染进程"):entry.Backend==0&&column>=4&&column<=6?Ui.T("原版对照不采集桥接帧率"):Ui.T("所选时段没有有效样本"),"Quiet"));
                return;
            }
            long min=points.Min(r=>r[slot]),max=points.Max(r=>r[slot]);
            long first=points.First()[0],last=points.Last()[0];
            var scale=Math.Max(1.0,max-min);
            range.Text=Ui.T("采样最低 ")+TraceValue(column,min)+Ui.T("     采样最高 ")+TraceValue(column,max);
            caption.Text=(overview?Ui.T("整局  ·  每 ")+entry.Stride+Ui.T(" 秒   "):"")+first+" s  —  "+last+" s     ·     "+points.Length+Ui.T(" 个样本     ·     末次 ")+TraceValue(column,points.Last()[slot]);
            double width=graph.ActualWidth,height=graph.ActualHeight;
            if(width<4||height<8)return;
            for(int k=0;k<3;k++)
            {
                double y=4+(height-8)*k/2;
                graph.Children.Add(new Line{X1=0,X2=width,Y1=y,Y2=y,Stroke=(Brush)Window.Resources["LineSoft"],StrokeThickness=1});
            }
            var brush=(Brush)Window.Resources[column==1||column==2?"Info":column>=10?"Accent":"Positive"];
            var line=new Polyline {Stroke=brush,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round};
            long previous=-1;
            foreach(var row in points)
            {
                double x=3+(row[0]-first)*(width-6)/Math.Max(1L,last-first);
                double y=min==max?height/2:4+(max-row[slot])*(height-8)/scale;
                if(previous<0||row[0]-previous>(overview?entry.Stride*2:3))
                {
                    line=new Polyline {Stroke=brush,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round};
                    graph.Children.Add(line);line.Points.Add(new Point(Math.Max(0,x-1),y));
                }
                line.Points.Add(new Point(x,y));previous=row[0];
                var dot=new Ellipse {Width=10,Height=10,Fill=Brushes.Transparent,ToolTip=row[0]+" s   ·   "+TraceValue(column,row[slot])};
                Canvas.SetLeft(dot,x-5);Canvas.SetTop(dot,y-5);graph.Children.Add(dot);
            }
            var tail=line.Points.Last();
            var marker=new Ellipse{Width=6,Height=6,Fill=brush,IsHitTestVisible=false};
            Canvas.SetLeft(marker,tail.X-3);Canvas.SetTop(marker,tail.Y-3);graph.Children.Add(marker);
        }
        internal Window TraceDialog(Flight[] rows,CrashStamp[] crashes,string issue)
        {
            DockPanel body;
            var dialog=RenderDialog(Ui.T("稳定性记录"),954,714,out body);
            var heading=Place(body,new DockPanel(),Dock.Top);
            var reload=Place(heading,MetricButton(Ui.T("刷新"),"TraceReload","Small"),Dock.Right);
            reload.Click+=delegate{dialog.Tag="refresh";dialog.DialogResult=true;};
            heading.Children.Add(MetricText(Ui.T("稳定性记录"),"Ink",22,true));
            string trendHelp=Ui.T("最近 18 局。默认显示末尾 90 秒，勾选「整局趋势」可对比连续换图前后的资源。");
            var lead=Place(body,ReviewText(issue.Length>0?issue:rows.Length==0?
                Ui.T("记录按游戏目录分开保存。直接从 Steam 启动时，仅能查看游戏留下的转储。"):trendHelp,
                issue.Length>0?"Danger":"Quiet",12.5),Dock.Top);
            lead.Margin=new Thickness(0,4,0,14);
            var foot=Place(body,new DockPanel {Margin=new Thickness(0,14,0,0)},Dock.Bottom);
            var close=Place(foot,MetricButton(Ui.T("关闭"),"TraceClose","",true),Dock.Right);
            close.MinWidth=88;
            var export=Place(foot,MetricButton(Ui.T("导出本局 CSV"),"TraceExport","Primary"),Dock.Right);
            export.Margin=new Thickness(8,0,10,0);
            string exportHelp=Ui.T("仅保存在本机。导出只含数值和方案，不含转储、账号或聊天内容。");
            string copyHelp=Ui.T("管理器不会上传诊断或转储。分享前请先核对摘要。");
            var privacy=ReviewText(rows.Length==0?copyHelp:exportHelp,"Quiet",12);
            foot.Children.Add(privacy);
            var view=new StackPanel();
            body.Children.Add(new ScrollViewer{Content=view,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var section=new StackPanel();
            view.Children.Add(section);
            var activePid=lastRender?.Game??0;
            Func<Flight,bool> isLive=r=>!r.HasExitCode&&(r.Pid==activePid||renderWorker)&&DateTime.UtcNow-r.End<TimeSpan.FromSeconds(15);
            var choose=new ComboBox{Name="TraceSession",Margin=new Thickness(0,0,0,13),
                ItemsSource=rows.Select(r=>isLive(r)?r.Label.Replace(Ui.T("记录中断"),Ui.T("采集中")):r.Label).ToArray(),
                ToolTip=Ui.T("选择从管理器启动的试玩或对照记录")};
            System.Windows.Automation.AutomationProperties.SetName(choose,Ui.T("游戏记录"));
            section.Children.Add(choose);
            var grid=new Grid();section.Children.Add(grid);
            var captions=new TextBlock[4];var values=new TextBlock[4];
            for(int j=0;j<4;j++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var cell=new StackPanel();
                captions[j]=MetricText("","Quiet",12);values[j]=MetricText("","Ink",19,true);
                values[j].Margin=new Thickness(0,1,0,0);cell.Children.Add(captions[j]);cell.Children.Add(values[j]);
                var band=MetricBand(cell);band.Margin=new Thickness(j==0?0:4,0,j==3?0:4,0);
                Grid.SetColumn(band,j);grid.Children.Add(band);
            }
            var info=ReviewText("","Sub",13);info.Name="TraceSummary";info.Margin=new Thickness(0,10,0,10);section.Children.Add(info);
            // Give the selected session one diagnosis. The list of loose dumps
            // below remains separate, including for launches outside the guardian.
            var detailBox=new StackPanel();
            var card=MetricBand(detailBox,"Warm");card.Name="TraceIncident";
            card.Margin=new Thickness(0,0,0,11);card.Visibility=Visibility.Collapsed;
            section.Children.Add(card);
            var headingRow=new DockPanel();detailBox.Children.Add(headingRow);
            var copy=Place(headingRow,MetricButton(Ui.T("复制诊断"),"TraceCopy","Small"),Dock.Right);
            copy.ToolTip=Ui.T("仅复制本局摘要，不包含路径、账号、聊天或转储文件。");
            var cause=MetricText("","Ink",16,true);cause.Name="TraceCause";cause.VerticalAlignment=VerticalAlignment.Center;
            headingRow.Children.Add(cause);
            var clues=ReviewText("","Sub",12.5);clues.Name="TraceClues";clues.Margin=new Thickness(0,4,0,6);
            var advice=ReviewText("","Ink",13);advice.Name="TraceAdvice";
            detailBox.Children.Add(clues);detailBox.Children.Add(advice);
            string summary="";
            copy.Click+=delegate{
                if(summary.Length==0||card.Visibility!=Visibility.Visible)return;
                try{Clipboard.SetText(summary);copy.Content=Ui.T("已复制");}
                catch(System.Runtime.InteropServices.ExternalException){copy.Content=Ui.T("复制失败，重试");}
            };
            var plot=new StackPanel();
            var plotBand=MetricBand(plot);section.Children.Add(plotBand);
            var top=new DockPanel();plot.Children.Add(top);
            int[] columns={1,2,3,4,5,6,11,13,14,15};
            var detailAxes=new[]{Ui.T("游戏地址占用"),Ui.T("最大连续空闲"),Ui.T("渲染端私有内存"),Ui.T("帧率"),Ui.T("低 1% 帧率"),Ui.T("P99 帧时间"),Ui.T("普通感染者存活"),Ui.T("前方感染者估算"),Ui.T("近期减员预留"),Ui.T("累计生成成功")};
            var trendAxes=new[]{Ui.T("游戏地址占用"),Ui.T("最大连续空闲"),Ui.T("渲染端私有内存"),Ui.T("当前渲染资源"),Ui.T("累计创建资源")};
            var axis=Place(top,new ComboBox{Width=174,Name="TraceMeasure",ItemsSource=detailAxes},Dock.Left);
            var trend=Place(top,new CheckBox{Name="TraceLong",Content=Ui.T("整局趋势"),VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(14,0,8,0),ToolTip=Ui.T("每 10 秒保留一个读数。长局自动合并采样，最多 180 点。只有新版记录包含整局曲线。")},Dock.Left);
            System.Windows.Automation.AutomationProperties.SetName(axis,Ui.T("时间线指标"));
            var extremes=MetricText("","Quiet",12.5);extremes.HorizontalAlignment=HorizontalAlignment.Right;top.Children.Add(extremes);
            var canvas=new Canvas{Height=103,Name="TracePlot",Margin=new Thickness(0,10,0,8),ClipToBounds=true};plot.Children.Add(canvas);
            var range=MetricText("","Sub",12);plot.Children.Add(range);
            var diagnosis=ReviewText("","Sub",12.5);
            var explain=MetricBand(diagnosis,"Blue");explain.Margin=new Thickness(0,11,0,0);section.Children.Add(explain);
            if(rows.Length==0)
            {
                section.Visibility=Visibility.Collapsed;
                var label=crashes.Length>0?Ui.T("暂无管理器采样。可单独查看游戏保留的崩溃记录。"):Ui.T("暂无记录。从「启动与渲染」启动一局或运行阶梯压测即可采集。");
                view.Children.Add(MetricBand(ReviewText(label,"Sub",13.5)));
            }
            var title=MetricText(Ui.T("游戏转储文件    ")+crashes.Length,"Ink",15,true);
            title.Name="TraceDumpLabel";title.Margin=new Thickness(0,15,0,5);view.Children.Add(title);
            if(crashes.Length==0)view.Children.Add(ReviewText(Ui.T("游戏目录中没有可读的转储文件。已保存的诊断会随对应的会话保留。"),"Quiet",13));
            else
            {
                var pick=new ComboBox{Name="TraceDump",ItemsSource=crashes.Select(x=>x.Display).ToArray()};
                System.Windows.Automation.AutomationProperties.SetName(pick,Ui.T("游戏崩溃转储"));
                var repeat=ReviewText("","Quiet",12.5);repeat.Name="TraceRepeats";repeat.Margin=new Thickness(0,7,0,0);
                var files=new DockPanel();
                var copyDump=Place(files,MetricButton(Ui.T("复制转储摘要"),"TraceCopyDump","Small"),Dock.Right);
                copyDump.Margin=new Thickness(8,0,0,0);
                copyDump.ToolTip=Ui.T("仅复制时间、异常类型、已知模块和建议，不复制转储文件。");
                copyDump.Click+=delegate{
                    if(pick.SelectedIndex<0)return;
                    var d=crashes[pick.SelectedIndex];
                    try
                    {
                        Clipboard.SetText(d.Display+Environment.NewLine+Ui.T("异常码 ")+ExitEvidence.Hex(d.Code)+Environment.NewLine+d.Hint);
                        copyDump.Content=Ui.T("已复制");
                    }
                    catch(System.Runtime.InteropServices.ExternalException){copyDump.Content=Ui.T("复制失败，重试");}
                };
                files.Children.Add(pick);view.Children.Add(files);view.Children.Add(repeat);
                CrashStamp matched=null;
                Action updateDump=()=>{
                    if(pick.SelectedIndex<0)return;
                    copyDump.Content=Ui.T("复制转储摘要");
                    var hit=crashes[pick.SelectedIndex];
                    title.Text=Ui.T("游戏转储文件    ")+crashes.Length+(rows.Length==0?"":hit==matched?Ui.T("    ·    与所选记录匹配"):Ui.T("    ·    未关联到所选记录"));
                    int count=crashes.Count(x=>x.SameAs(hit));
                    repeat.Text=Ui.T("异常码 0x")+hit.Code.ToString("X8",CultureInfo.InvariantCulture)+"    ·    "+
                        (count>1?Ui.T("最近 ")+crashes.Length+Ui.T(" 份中有 ")+count+Ui.T(" 份位置与异常类型一致。"):Ui.T("仅在本机读取转储摘要。"))+Ui.Gap+hit.Hint;
                };
                pick.SelectionChanged+=delegate{updateDump();};
                pick.SelectedIndex=0;
                choose.SelectionChanged+=delegate{
                    if(choose.SelectedIndex<0)return;
                    var sel=rows[choose.SelectedIndex];matched=sel.HasExitCode?CrashStamp.AtExit(crashes,sel):null;
                    if(matched!=null)pick.SelectedIndex=Array.IndexOf(crashes,matched);
                    updateDump();
                };
            }
            export.IsEnabled=rows.Length>0;
            if(rows.Length==0)
            {
                dialog.MinHeight=crashes.Length>0?345:316;
                dialog.Height=Math.Min(dialog.Height,dialog.MinHeight);
                export.Visibility=Visibility.Collapsed;
            }
            Action draw=()=>{
                bool whole=trend.IsChecked==true;
                export.Content=whole?Ui.T("导出趋势 CSV"):Ui.T("导出末尾 CSV");
                if(choose.SelectedIndex>=0&&axis.SelectedIndex>=0)
                {
                    var entry=rows[choose.SelectedIndex];
                    TracePlot(canvas,entry,whole?-axis.SelectedIndex-1:columns[axis.SelectedIndex],extremes,range);
                    if(whole&&axis.SelectedIndex==4)range.Text+=Ui.T("   ·   含已释放对象");
                }
            };
            Action resetAxis=()=>{
                if(choose.SelectedIndex<0)return;
                var row=rows[choose.SelectedIndex];bool whole=trend.IsChecked==true;
                axis.ItemsSource=whole?trendAxes:detailAxes;
                axis.SelectedIndex=!whole&&row.Rows.Any(x=>x[11]>=0)?6:0;
                export.IsEnabled=whole?row.Trend.Count>0:row.Rows.Count>0;
                draw();
            };
            trend.Click+=delegate{resetAxis();};
            axis.SelectionChanged+=delegate{draw();};
            canvas.SizeChanged+=delegate{draw();};
            choose.SelectionChanged+=delegate{
                if(choose.SelectedIndex<0)return;
                var row=rows[choose.SelectedIndex];
                var pulse=row.Pulse;
                bool live=isLive(row);
                captions[0].Text=Ui.T("游戏地址占用峰值");values[0].Text=row.Peak>0?MemoryText(row.Peak):"—";
                captions[1].Text=Ui.T("连续空闲最低值");values[1].Text=TraceValue(2,row.Minimum);
                captions[2].Text=row.Plan==null?Ui.T("渲染端私有峰值"):Ui.T("普通感染者峰值");
                values[2].Text=row.Plan!=null?(pulse==null?"—":pulse.Peak+Ui.T(" 只")):row.Host>0?MemoryText(row.Host):"—";
                values[2].ToolTip=row.Plan==null?null:Ui.T("脚本约每 0.25 秒统计一次峰值，比每秒一次的曲线采样更密。");
                captions[3].Text=row.HasExitCode?Ui.T("游戏退出码"):Ui.T("记录状态");
                values[3].Text=row.HasExitCode?(row.Exit==0?"0":ExitEvidence.Hex(unchecked((uint)row.Exit))):live?Ui.T("采集中"):Ui.T("中断");
                values[3].ToolTip=row.HasExitCode?row.Exit.ToString(CultureInfo.InvariantCulture):null;
                var detail=row.Plan==null?(row.Backend==0?Ui.T("原版不记录桥接帧率"):row.RenderErrorCount):
                    pulse==null?Ui.T("未收到场景读数"):(row.Starved?Ui.T("读数已停止更新"):!live&&!pulse.Terminal?Ui.T("末次状态 · ")+pulse.Text:pulse.Text)+Ui.T("    ·    预算 ")+row.Plan.Cap+
                        (row.Plan.Mode==1?Ui.T("    ·    导演上限 ")+pulse.Target:
                        Ui.T("    ·    生成成功 ")+pulse.Accepted+(row.Plan.Goal>0?" / "+row.Plan.Goal:"")+Ui.T("    ·    等待 ")+pulse.Held+Ui.T(" 次"));
                info.Text=Ui.T("记录时长 ")+Math.Max(0,(long)(row.End-row.Start).TotalSeconds)+Ui.T(" 秒    ·    ")+(row.Texture.Mode!=0&&row.Plan==null?row.Texture.Info(false):detail);
                info.ToolTip=row.Texture.Mode==0?null:row.Texture.Info(false)+row.Texture.Detail+"\n"+detail+Ui.T("\n释放量是贴图数据量，并非实测显存。");
                var evidence=ExitEvidence.For(row,crashes);
                var showPlots=evidence==null||row.Rows.Count>0||row.Trend.Count>0;
                if(issue.Length==0)lead.Text=evidence!=null?Ui.T("选中异常的一局，核对退出线索。使用「复制诊断」可分享这一局的摘要。"):trendHelp;
                privacy.Text=evidence!=null?copyHelp:exportHelp;
                plotBand.Visibility=showPlots?Visibility.Visible:Visibility.Collapsed;
                export.Visibility=showPlots?Visibility.Visible:Visibility.Collapsed;
                grid.Visibility=showPlots||row.Peak>0||row.Minimum>=0?Visibility.Visible:Visibility.Collapsed;
                card.Visibility=evidence==null?Visibility.Collapsed:Visibility.Visible;
                copy.Content=Ui.T("复制诊断");
                cause.Text=evidence?.Title(row)??"";
                clues.Text=evidence?.Clues(row)??"";
                advice.Text=evidence?.Advice(row)??"";
                summary=evidence?.Summary(row)??"";
                bool tight=row.Minimum>=0&&row.Minimum<64L*1048576||row.Peak>0.9*(1L<<32);
                string note=evidence!=null?"":
                    live?Ui.T("本局仍在采集，点「刷新」查看最新记录。"):
                    row.StatsIncomplete?Ui.T("未确认最终统计写入完整。已保留采样，本局不参与性能和尸潮对比。"):
                    !row.Finished?Ui.T("未收到正常收尾记录。这里保留的是最近一次保存的采样。"):
                    !row.Restored?Ui.T("请先在「启动与渲染」检查临时文件还原状态。"):
                    row.WorkshopGap?Ui.T("未能核对启动前启用的全部工坊条目。本局保留读数，不参与自动对照。请检查附加内容和工坊下载。"):
                    pulse?.State==10?Ui.T("已手动停止本局脚本。记录只统计停止前的尸潮读数。"):
                    row.Pool==1||row.Stack==1?Ui.T("未确认所有增强组件生效。请检查游戏版本及还原状态。"):
                    row.Incomplete&&row.Plan!=null?Ui.T("未收到完整的结束标记。请检查是否进入「")+row.Plan.Start.Title+Ui.T("」、暂停游戏或提早换图。"):
                    row.Incomplete?Ui.T("本局纹理状态待核对，请查看上方读数。"):
                    row.Errors>0?Ui.T("渲染端报告过错误。请用同一场景对照原版，检查是否仍然复现。"):
                    row.Plan?.Mode==1?Ui.T("本地守护只调低当前地图的导演上限。其他脚本可以直接生成普通感染者。"):
                    row.Plan!=null?Ui.T("峰值来自实际存活读数。前方为方向估计，预留包含近期减员，生成成功不代表同时在场。"):
                    Ui.T("地址占用是游戏进程使用的虚拟地址空间。分配大块资源时还要看最大连续空闲。");
                var other=row.Counterpart(rows);
                if(other!=null&&evidence==null)
                {
                    var delta=row.Peak-other.Peak;
                    string diff=Math.Abs(delta)<1048576?Ui.T("相近"):(delta<0?Ui.T("少 "):Ui.T("多 "))+MemoryText(Math.Abs(delta));
                    note=Ui.T("同档参考    ")+other.Start.ToLocalTime().ToString("MM/dd HH:mm",CultureInfo.InvariantCulture)+"    "+other.Api+
                        Ui.T("    ·    峰值 ")+other.Pulse.Peak+Ui.T(" 只，地址占用 ")+MemoryText(other.Peak)+Ui.T("。本局地址峰值")+diff+Ui.T("。请核对模组和画质是否一致。");
                }
                diagnosis.Text=(note+(tight?Ui.T(" 本局曾出现地址空间紧张。"):"")).Trim();
                explain.Visibility=diagnosis.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
                trend.IsEnabled=row.Trend.Count!=0;
                if(!trend.IsEnabled)trend.IsChecked=false;
                resetAxis();
            };
            if(rows.Length>0)choose.SelectedIndex=0;
            export.Click+=delegate{
                if(choose.SelectedIndex<0)return;
                var chosen=rows[choose.SelectedIndex];
                dialog.Tag=Tuple.Create(chosen,isLive(chosen),trend.IsChecked==true);dialog.DialogResult=true;
            };
            return dialog;
        }
    }
}
