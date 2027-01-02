using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        int labMode=2,labCap=1,labGoal,labCampaign=CampaignStart.Highway;
        int pulsePid,pulseStep;
        DateTime pulseChanged;

        bool ConfirmLaunch(bool stock,HordePlan plan,bool hotel,bool quick,string archive,bool crowd,out int limit,out bool warmup,out bool materials)
        {
            var dialog=LaunchReview(stock,plan,hotel,quick,archive!=null,crowd);
            var option=LogicalTreeHelper.FindLogicalNode(dialog,"LaunchWarmup") as CheckBox;
            var lookup=LogicalTreeHelper.FindLogicalNode(dialog,"LaunchMaterials") as CheckBox;
            bool approved=dialog.ShowDialog()==true;
            materials=approved&&lookup?.IsChecked==true;
            warmup=approved&&option?.IsChecked==true;
            limit=approved&&plan==null&&dialog.Tag is int?(int)dialog.Tag:0;
            return approved;
        }
        internal Window LaunchReview(bool stock,HordePlan plan,bool hotel,bool quick,bool vulkan,bool crowd)
        {
            DockPanel body;
            var dialog=RenderDialog(Ui.T("确认本局设置"),650,490,out body);
            dialog.MinWidth=506;dialog.MinHeight=294;dialog.Width=592;
            dialog.MaxHeight=Math.Max(320,Window.ActualHeight-24);
            dialog.SizeToContent=SizeToContent.Height;
            var header=Place(body,new DockPanel(),Dock.Top);
            var chip=Place(header,MetricBand(MetricText(stock?Ui.T("原版 D3D9"):vulkan?Ui.T("64 位 Vulkan"):Ui.T("64 位 D3D9"),"Sub",12.5,true),"Raised"),Dock.Right);
            chip.Padding=new Thickness(11,5,11,5);
            header.Children.Add(MetricText(plan?.Label??(quick?Ui.T("旅馆快测"):Ui.T("确认本局设置")),"Ink",21,true));
            var bottom=Place(body,new DockPanel {Margin=new Thickness(0,15,0,0)},Dock.Bottom);
            var play=Place(bottom,MetricButton(quick?Ui.T("开始快测"):plan!=null?Ui.T("启动尸潮"):Ui.T("启动游戏"),"LaunchApprove","Primary"),Dock.Right);
            play.MinWidth=116;play.Click+=delegate{dialog.DialogResult=true;};
            var cancel=Place(bottom,MetricButton(Ui.T("返回"),"LaunchCancel","Ghost",true),Dock.Right);
            cancel.Margin=new Thickness(0,0,10,0);cancel.MinWidth=68;
            bottom.Children.Add(ReviewText(Ui.T("运行中请勿更新或验证游戏文件。"),"Quiet",12.5));
            var list=new StackPanel();
            body.Children.Add(new ScrollViewer {Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var place=plan!=null?plan.Start.Title:hotel?Ui.T("死亡中心 · 旅馆"):DestinationTitle;
            var summary=ReviewText(place+(plan!=null?Ui.T("   ·   同场预算 ")+plan.Cap+Ui.T(" 只"):"")+
                (quick||plan?.Mode==3?Ui.T("   ·   测试后自动退出"):"")+(vulkan?Ui.T("   ·   启动前自检"):""),"Sub",14);
            summary.Name="LaunchDestination";
            summary.Margin=new Thickness(0,5,0,12);list.Children.Add(summary);
            if(plan==null&&!hotel&&selectedMap!=null)
            {
                var wait=ReviewText(Ui.T("启用工坊包时，清单就绪后自动进图。45 秒内未确认则留在主菜单。临时选图配置会在退出时清理。"),"Sub",13);
                wait.Margin=new Thickness(0,0,0,10);list.Children.Add(wait);
            }
            var caution=MetricBand(ReviewText(Ui.T("本局以窗口模式运行，仅限未启用 VAC 的服务器。进入受 VAC 保护的服务器前，请退出游戏，等原版文件还原后再通过 Steam 启动。"),"Accent",13),"Warm");
            caution.Padding=new Thickness(13,9,13,9);list.Children.Add(caution);
            if(plan==null)
            {
                var block=MetricBand(new DockPanel(),"Base");
                block.Margin=new Thickness(0,11,0,0);
                block.Padding=new Thickness(13,9,13,9);
                var area=(DockPanel)block.Child;
                var limits=RenderBridge.FrameLimits;
                var choice=Place(area,new ComboBox{Name="LaunchFrameLimit",Width=141,VerticalAlignment=VerticalAlignment.Center,
                    Margin=new Thickness(14,0,0,0),ItemsSource=limits.Select(n=>n==0?Ui.T("跟随游戏"):n+" FPS").ToArray(),
                    SelectedIndex=0},Dock.Right);
                AutomationProperties.SetName(choice,Ui.T("本局帧率上限"));
                var explain=new StackPanel();
                explain.Children.Add(MetricText(Ui.T("本局帧率上限"),"Ink",14,true));
                var hint=ReviewText(Ui.T("帧率反复骤降时，可以先试 60 FPS。"),"Sub",12.5);
                hint.Margin=new Thickness(0,3,0,0);
                explain.Children.Add(hint);area.Children.Add(explain);
                dialog.Tag=0;
                choice.SelectionChanged+=delegate{
                    int selected=choice.SelectedIndex;
                    play.IsEnabled=selected>=0&&selected<limits.Count;
                    dialog.Tag=play.IsEnabled?limits[selected]:0;
                    hint.Text=selected<=0?Ui.T("帧率反复骤降时，可以先试 60 FPS。"):Ui.T("仅这次启动使用，不改 Steam 启动项。");
                };
                list.Children.Add(block);
            }
            Action<string,string,string,bool> option=(name,title,hint,selected)=>{
                var content=new StackPanel();
                content.Children.Add(MetricText(title,"Ink",14,true));
                var detail=ReviewText(hint,"Sub",12.5);
                detail.Name=name=="LaunchWarmup"?"LaunchWarmDetail":"LaunchMaterialsDetail";
                detail.Margin=new Thickness(0,3,0,0);
                content.Children.Add(detail);
                var toggle=new CheckBox{Name=name,IsChecked=selected,Content=content,
                    VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                AutomationProperties.SetName(toggle,title);
                AutomationProperties.SetHelpText(toggle,detail.Text);
                var band=MetricBand(toggle,"Base");
                band.Margin=new Thickness(0,9,0,0);
                band.Padding=new Thickness(13,9,13,9);
                list.Children.Add(band);
            };
            if(!stock)
                option("LaunchMaterials",Ui.T("材质查找优化"),Ui.T("减少换图时的感染者材质查找。启动时在 addons 生成临时包，跳过冲突，退出后自动清理。"),true);
            if(!stock&&!vulkan&&!UseTexture)
                option("LaunchWarmup",Ui.T("场景预热   ·   仅本局"),Ui.T("加载时准备贴图和模型，换图时减少重复上传。可能多占内存和显存。"),false);
            Action<string,string> row=(title,text)=>{
                var label=MetricText(title,"Ink",14,true);label.Margin=new Thickness(0,12,0,4);list.Children.Add(label);
                list.Children.Add(ReviewText(text,"Sub",13));
            };
            if(plan!=null)row(Ui.T("尸潮规则"),(plan.Mode==1?Ui.T("调低过高的导演上限，不刷怪、不清场。换图后守护结束。"):
                (plan.Mode==3?Ui.T("分三档加压，队友暂停开火。"):plan.Detail+Ui.T("。"))+Ui.Gap+Ui.T("无敌、无限弹药，停止导演刷怪。"))+
                Ui.Gap+Ui.T("本局开启作弊指令，临时运行 VScript，帧率上限 120。"));
            bool rememberBoost=ChoicesSaved&&ExpandPool;
            bool rememberTexture=ChoicesSaved&&!stock&&UseTexture;
            if(crowd)row(rememberBoost?Ui.T("大尸潮增强   ·   已记住"):Ui.T("大尸潮增强   ·   仅本局"),Ui.T("骨骼池扩至 4 MiB，默认线程栈扩至 2 MiB。")+Ui.Gap+
                (plan?.Dense==true?Ui.T("确认两项生效后才运行脚本。"):plan==null?Ui.T("不改变刷怪量。"):"")+Ui.Gap+Ui.T("高负载仍可能卡顿或崩溃。"));
            if(!stock&&UseTexture)
            {
                row(rememberTexture?Ui.T("高清纹理按需加载   ·   已记住"):Ui.T("高清纹理按需加载   ·   仅本局"),
                    Ui.T("首屏加载后再回收闲置贴图。后台预取下一批原图，错过时同步补读，仍可能短暂停顿。不匹配的贴图照常加载。"));
                if(!vulkan)
                {
                    var note=ReviewText(Ui.T("想试场景预热？请返回关闭「高清纹理按需加载」。"),"Sub",12.5);
                    note.Name="WarmupUnavailable";
                    note.Margin=new Thickness(0,2,0,0);
                    list.Children.Add(note);
                }
            }
            if(crowd||!stock)
            {
                var files=stock?"left4dead2.exe":crowd?Ui.T(@"left4dead2.exe 和 bin\dxvk_d3d9.dll"):@"bin\dxvk_d3d9.dll";
                row(Ui.T("退出后自动还原"),Ui.T("临时替换 ")+files+Ui.T(@"，原件保存在 bin\DeskRender。")+
                    (crowd?Ui.Gap+Ui.T("客户端另用临时副本。"):"")+Ui.Gap+Ui.T("中断后可在启动页还原。")+
                    (rememberBoost||rememberTexture?Ui.Gap+Ui.T("已记住的选项下次仍会勾选，临时游戏文件照常还原。"):""));
            }
            return dialog;
        }

        // The launch picker describes the next game. A running game can belong to
        // another manager instance, so derive its labels from observed files/processes.
        bool IsNative(RenderSample sample)=>sample!=null&&sample.Running
            ?!sample.Paired&&(sample.StockLab||sample.Standalone):UseStock;
        bool IsExternal(RenderSample sample)=>sample!=null&&sample.Running&&!sample.Paired&&sample.Standalone&&!(renderWorker&&UseStock);
        bool preferFrames;
        void DrawHordeStrip(RenderSample sample)
        {
            var plan=sample.Plan;
            var h=sample.Horde;
            var live=sample.Running&&plan!=null;
            bool display=live&&(!preferFrames||!sample.Paired);
            var tab=Button("LabSwitch");
            tab.Visibility=Show(live&&sample.Paired);
            tab.Content=display?Ui.T("查看帧率"):Ui.T("查看尸潮");
            Button("RenderHorde").Visibility=Show(!sample.Running);
            Get<Border>("LabStrip").Visibility=Show(display);
            Get<Border>("RenderRates").Visibility=Show(sample.Running&&!display&&!IsNative(sample));
            if(!display)return;
            bool stale=h!=null&&(h.Terminal||pulsePid==sample.Game&&pulseStep==h.Tick&&DateTime.UtcNow-pulseChanged>TimeSpan.FromSeconds(10));
            Text("LabKey0").Text=stale?Ui.T("末次存活"):Ui.T("当前存活");
            Text("LabKey4").Text=plan.Mode==1?Ui.T("导演上限"):Ui.T("生成成功");
            int?[] numbers={h?.Live,h?.Peak,h?.Front,h?.Recent,plan.Mode==1?h?.Target:h?.Accepted,plan.Cap};
            for(int n=0;n<numbers.Length;n++)
                Text("LabNumber"+n).Text=numbers[n]?.ToString("N0")??"—";
        }
        void DrawProcessLabels(RenderSample sample)
        {
            bool separate=sample.Paired;
            bool native=IsNative(sample),external=IsExternal(sample);
            Text("RenderHostLabel").Text=external?Ui.T("游戏内渲染   ·   32 位"):native?Ui.T("原版渲染   ·   32 位"):Ui.T("独立渲染   ·   64 位");
            Text("RenderHost").Text=external?Ui.T("未连接独立进程"):native?Ui.T("随游戏进程运行"):separate?"DeskRender64.exe   ·   "+sample.Host:"DeskRender64.exe";
            Text("RenderApiName").Text=external?Ui.T("未检测"):native?Ui.T("原版 D3D9"):sample.Running&&!separate?Ui.T("等待连接"):
                (separate?sample.Vulkan:UseVulkan)?"Vulkan · DXVK":"Direct3D 9";
            if(native)
            {
                Text("RenderCount").Text=external?Ui.T("仅查看游戏地址空间"):Ui.T("原版对照仅记录游戏地址空间");
                Text("RenderCount").ToolTip=Ui.T("未连接独立渲染组件，无法读取桥接帧率。");
            }
        }
        void DrawHordeStatus(RenderSample sample)
        {
            var h=sample.Horde;var plan=sample.Plan;
            if(h==null)
            {
                RenderStatus(plan.Label+Ui.T(" · 等待本地战役"),Ui.T("先在主菜单等待工坊加载，再进图。暂停、读图或脚本未就绪时可能没有读数。"));return;
            }
            if(pulsePid!=sample.Game||pulseStep!=h.Tick)
            {pulsePid=sample.Game;pulseStep=h.Tick;pulseChanged=DateTime.UtcNow;}
            bool stale=DateTime.UtcNow-pulseChanged>TimeSpan.FromSeconds(10)&&!h.Terminal;
            string progress=plan.Mode==2?Ui.T("   ·   已生成 ")+h.Accepted+" / "+plan.Goal:plan.Mode==3?Ui.T("   ·   目标 ")+h.Target:Ui.T("   ·   导演上限 ")+h.Target;
            var label=stale?Ui.T("读数暂停"):h.State==3&&plan.Mode==3?Ui.T("阶梯完成，等待游戏退出"):h.Text;
            RenderStatus(plan.Label+" · "+label, (stale||h.Terminal?Ui.T("末次 "):"")+Ui.T("存活 ")+h.Live+Ui.T("   ·   峰值 ")+h.Peak+
                Ui.T("   ·   前方 ")+h.Front+Ui.T("   ·   预留 ")+h.Recent+progress,h.Warning||stale);
        }
        void OpenHorde()
        {
            if(!Ready||renderWorker||renderProbe||renderRecover||!Button("RenderHorde").IsEnabled)return;
            string root=data.Root;
            var dialog=HordeDialog();
            if(dialog.ShowDialog()!=true||!Ready||!Library.Ignore.Equals(data.Root,root)||!Button("RenderHorde").IsEnabled)return;
            LaunchRender((HordePlan)dialog.Tag);
        }
        internal Window HordeDialog()
        {
            DockPanel body;
            var dialog=RenderDialog(Ui.T("尸潮控制"),872,592,out body);
            var title=Place(body,new DockPanel(),Dock.Top);
            var api=Place(title,MetricBand(MetricText(BackendName,"Positive",12.5,true),"Mint"),Dock.Right);
            api.Padding=new Thickness(12,4,12,4);
            title.Children.Add(MetricText(Ui.T("尸潮控制"),"Ink",22,true));
            var sub=Place(body,ReviewText("","Quiet",13),Dock.Top);
            sub.Margin=new Thickness(0,5,0,17);
            var footer=Place(body,new DockPanel {Margin=new Thickness(0,16,0,0)},Dock.Bottom);
            var start=Place(footer,MetricButton(Ui.T("检查并启动"),"HordeContinue","Primary"),Dock.Right);
            start.MinWidth=132;
            var cancel=Place(footer,MetricButton(Ui.T("取消"),"HordeCancel","Ghost",true),Dock.Right);
            cancel.Margin=new Thickness(8,0,12,0);
            footer.Children.Add(ReviewText(Ui.T("仅本次关闭 VAC，启用本地作弊指令。退出后清理脚本。"),"Quiet",12.5));
            var view=new StackPanel();
            body.Children.Add(new ScrollViewer {Content=view,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            var modes=new Grid();
            view.Children.Add(modes);
            var buttons=new Button[3];
            var lines=new[]{Ui.T("不额外刷怪，只限制导演生成。"),Ui.T("边打边补充，直到达到总数。"),Ui.T("分三档加压，结束后自动退出。")};
            var icons=new[]{"\uE72E","\uE768","\uE9D9"};
            int selected=labMode;
            var markers=new TextBlock[3];
            for(int i=0;i<3;i++)
            {
                modes.ColumnDefinitions.Add(new ColumnDefinition());
                var wrap=new StackPanel();
                var icon=new DockPanel();
                markers[i]=Place(icon,MetricText("","Accent",12,true),Dock.Right);
                var glyph=MetricText(icons[i],"Accent",19);
                glyph.FontFamily=new FontFamily("Segoe MDL2 Assets");
                icon.Children.Add(glyph);
                wrap.Children.Add(icon);
                var label=MetricText(HordePlan.Titles[i+1],"Ink",16,true);
                label.Margin=new Thickness(0,7,0,4);wrap.Children.Add(label);
                var desc=ReviewText(lines[i],"Sub",12.5);desc.FontWeight=FontWeights.Normal;wrap.Children.Add(desc);
                var button=new Button{Name="HordeMode"+(i+1),Content=wrap,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    VerticalContentAlignment=VerticalAlignment.Top,Padding=new Thickness(15,12,15,12),Margin=new Thickness(i==0?0:5,0,i==2?0:5,0)};
                AutomationProperties.SetName(button,HordePlan.Titles[i+1]);
                buttons[i]=button;Grid.SetColumn(button,i);modes.Children.Add(button);
            }
            var settings=new Grid{Margin=new Thickness(0,17,0,16)};
            settings.ColumnDefinitions.Add(new ColumnDefinition());settings.ColumnDefinitions.Add(new ColumnDefinition());
            var caps=new ComboBox{Name="HordeCap",ItemsSource=new[]{Ui.T("180  ·  轻量"),Ui.T("300  ·  均衡"),Ui.T("420  ·  高负载"),Ui.T("720  ·  自动增强"),Ui.T("780  ·  自动增强")},SelectedIndex=labCap};
            var totals=new ComboBox{Name="HordeGoal",ItemsSource=HordePlan.Goals.Select(v=>v.ToString("N0")+Ui.T(" 只")).ToArray(),SelectedIndex=labGoal};
            var starts=CampaignStart.All.Where(m=>m.Available(data.Root)).ToArray();
            var fixedMap=starts.FirstOrDefault(m=>m.Id==CampaignStart.Highway);
            var preferred=starts.FirstOrDefault(m=>m.Id==labCampaign)??fixedMap??starts.FirstOrDefault();
            var locations=new ComboBox{Name="HordeCampaign",ItemsSource=starts,SelectedItem=preferred,MaxDropDownHeight=330};
            AutomationProperties.SetName(locations,Ui.T("战役起点"));
            var mapColumn=new StackPanel();
            var mapLabel=MetricText(Ui.T("战役起点"),"Sub",13,true);mapLabel.Margin=new Thickness(0,0,0,5);
            mapColumn.Children.Add(mapLabel);mapColumn.Children.Add(locations);
            var second=new StackPanel();
            var value=MetricText(Ui.T("预计三档"),"Quiet",12.5);
            var summary=MetricText("","Ink",15,true);
            summary.Margin=new Thickness(0,7,0,0);
            for(int i=0;i<2;i++)
            {
                var col=new StackPanel{Margin=i==0?new Thickness(0,0,7,0):new Thickness(7,0,0,0)};
                var label=MetricText(i==0?Ui.T("同场预算"):Ui.T("计划总数"),"Sub",13,true);
                label.Margin=new Thickness(0,0,0,5);
                var target=i==0?caps:totals;AutomationProperties.SetName(target,label.Text);
                if(i==0){col.Children.Add(label);col.Children.Add(caps);}
                else
                {
                    second.Children.Add(label);second.Children.Add(totals);
                    col.Children.Add(second);col.Children.Add(mapColumn);col.Children.Add(value);col.Children.Add(summary);
                }
                Grid.SetColumn(col,i);settings.Children.Add(col);
            }
            view.Children.Add(settings);
            var help=new StackPanel();
            var statement=MetricText("","Accent",14,true);statement.Name="HordeStatement";help.Children.Add(statement);
            var details=ReviewText("","Sub",13);details.Margin=new Thickness(0,6,0,0);help.Children.Add(details);
            var box=MetricBand(help);box.Padding=new Thickness(16,12,16,13);view.Children.Add(box);
            var last=ReviewText("","Quiet",12.5);last.Name="HordeTip";last.Margin=new Thickness(0,11,0,0);view.Children.Add(last);
            Action paint=()=>{
                int limit=HordePlan.Caps[Math.Max(0,caps.SelectedIndex)];
                int goal=HordePlan.Goals[Math.Max(0,totals.SelectedIndex)];
                bool dense=limit>420,expanded=ExpandPool||dense;
                for(int k=0;k<3;k++)
                {
                    bool active=k+1==selected;
                    markers[k].Text=active?Ui.T("已选"):"";
                    buttons[k].SetResourceReference(Control.BackgroundProperty,active?"Warm":"Raised");
                    buttons[k].SetResourceReference(Control.BorderBrushProperty,active?"Accent":"LineSoft");
                    AutomationProperties.SetHelpText(buttons[k],(active?Ui.T("当前选择。"):"")+lines[k]);
                }
                bool wave=selected==2;
                second.Visibility=Show(wave);
                mapColumn.Visibility=Show(selected==1);
                var map=selected==1?locations.SelectedItem as CampaignStart:fixedMap;
                start.IsEnabled=map!=null;
                sub.Text=(selected==1?Ui.T("本机战役起点  ")+starts.Length+Ui.T(" 个"):CampaignStart.Find(CampaignStart.Highway).Title)+
                    Ui.T("     ·     本地单人     ·     ")+(UseStock?Ui.T("原版对照"):Ui.T("独立渲染"))+Ui.T("     ·     沿用已启用的模组");
                summary.Visibility=value.Visibility=Show(selected==3);
                value.Text=Ui.T("三档目标");
                summary.Text=limit/3+"    →    "+limit*2/3+"    →    "+limit;
                statement.Text=selected==1?Ui.T("只调低过大的上限，保留更低的设置"):wave?Ui.T("累计 ")+goal.ToString("N0")+Ui.T(" 只，分批进入战场"):(dense?Ui.T("约 42 秒游戏时间，逐档增加负载"):Ui.T("约 32 秒游戏时间，逐档增加负载"));
                details.Text=selected==1?
                    Ui.T("不主动刷怪，不清场。存活和近 6 秒减员共用预算。其他脚本可能绕过导演上限。只守护选定的第一张地图，换图后结束。"):
                    (wave?Ui.T("每批最多尝试 ")+(dense?24:8)+Ui.T(" 只。存活量与近 6 秒减员合计达到预算后暂停补充。打完由你退出，长时间没有进展会停止。"):
                    Ui.T("队友停止移动和开火，测试结束后等待游戏自动退出。读图和等待时间取决于帧率，未达到目标会保留实际读数。"))+
                    Ui.T(" 本局启用无敌和无限弹药，停止导演自动刷怪。");
                last.Text=(expanded?(dense?Ui.T("本局自动启用 4 MiB 骨骼池和 2 MiB 线程栈。"):Ui.T("本局启用大尸潮增强。")):"")+
                    (limit>=420?Ui.T("高负载仍可能卡顿或崩溃。"):"")+
                    (wave&&goal<limit?Ui.T("累计目标小于同场预算。"):Ui.T("请等待工坊加载和自动进图。"));
                if(map==null)last.Text=selected==1?Ui.T("未找到可用的战役起点。请在 Steam 核对本地文件。"):Ui.T("缺少可用的高速公路地图。请先核对游戏文件，或在本地守护选择其他起点。");
                last.SetResourceReference(TextBlock.ForegroundProperty,limit>=420||map==null?"Danger":"Quiet");
                start.Content=selected==3?Ui.T("核对压测设置"):Ui.T("核对启动设置");
            };
            for(int i=0;i<buttons.Length;i++){int k=i+1;buttons[i].Click+=delegate{selected=k;paint();};}
            totals.SelectionChanged+=delegate{paint();};caps.SelectionChanged+=delegate{paint();};locations.SelectionChanged+=delegate{paint();};
            start.Click+=delegate{
                var map=selected==1?locations.SelectedItem as CampaignStart:fixedMap;
                if(map==null)return;
                if(selected==1)labCampaign=map.Id;
                labMode=selected;labGoal=Math.Max(totals.SelectedIndex,0);labCap=Math.Max(caps.SelectedIndex,0);
                dialog.Tag=new HordePlan(selected,HordePlan.Caps[labCap],selected==2?HordePlan.Goals[labGoal]:0,map.Id);
                dialog.DialogResult=true;
            };
            paint();return dialog;
        }
    }
}
