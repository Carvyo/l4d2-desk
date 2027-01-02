using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        bool ExpandPool=>Get<CheckBox>("RenderPool").IsChecked==true;

        void DrawPool(RenderSample sample)
        {
            bool live=sample!=null&&sample.Running;
            var box=Get<CheckBox>("RenderPool");
            box.Visibility=Show(!live);
            var state=Text("RenderPoolLive");
            state.Visibility=Show(live&&sample.Pool!=0);
            bool confirmed=live&&sample.Pool==2&&sample.Stack!=1;
            state.Text=!live||sample.Pool==0?"":!confirmed?Ui.T("增强待确认"):
                sample.Stack==2?Ui.T("骨骼池 4 MiB · 栈 2 MiB · 已加载"):Ui.T("骨骼池 4 MiB · 已加载");
            state.SetResourceReference(TextBlock.ForegroundProperty,confirmed?"Positive":"Accent");
            bool other=IsExternal(sample);
            var warning=Text("RenderSafety");
            warning.Text=other?Ui.T("仅观察 · 启动项由游戏决定"):
                live?Ui.T("窗口模式   ·   仅限未启用 VAC 的服务器"):Ui.T("窗口模式，仅限未启用 VAC 的服务器。");
            warning.ToolTip=other?Ui.T("从外部启动的游戏不受此页选项控制。"):Ui.T("本页启动时会添加 -insecure。进入受 VAC 保护的服务器前，请退出游戏以关闭外置渲染，等待原版组件还原后，再通过 Steam 正常启动游戏。");
        }
        void OpenLaunchGuide()
        {
            var root=data?.Root;
            var dialog=LaunchGuide();
            if(dialog.ShowDialog()!=true||!Ready||!Library.Ignore.Equals(data.Root,root)||!Box("RenderBackend").IsEnabled)return;
            Box("RenderBackend").SelectedIndex=(int)dialog.Tag;
            DrawBackendTitle();
        }
        internal Window LaunchGuide()
        {
            DockPanel body;
            var dialog=RenderDialog(Ui.T("启动方式对比"),944,638,out body);
            var top=Place(body,new DockPanel(),Dock.Top);
            var badge=Place(top,MetricBand(MetricText(Ui.T("游戏本体始终是 32 位"),"Sub",12,true),"Raised"),Dock.Right);
            badge.Padding=new Thickness(11,5,11,5);
            top.Children.Add(MetricText(Ui.T("启动方式对比"),"Ink",22,true));
            var intro=Place(body,ReviewText(Ui.T("外置渲染仅限未启用 VAC 的服务器。进入受保护的服务器前，请退出游戏，等待还原后通过 Steam 启动。"),"Sub",13.5),Dock.Top);
            intro.Margin=new Thickness(0,5,0,13);
            var foot=Place(body,new DockPanel {Margin=new Thickness(0,13,0,0)},Dock.Bottom);
            var close=Place(foot,MetricButton(Ui.T("关闭"),"GuideClose","Ghost",true),Dock.Right);
            close.MinWidth=86;
            var canPick=Box("RenderBackend").IsEnabled&&!renderWorker;
            var live=observed!=null&&observed.Running;
            int current=!live?Box("RenderBackend").SelectedIndex:observed.Paired?(observed.Vulkan?1:0):
                IsNative(observed)&&!IsExternal(observed)?2:-2;
            foot.Children.Add(ReviewText(canPick?Ui.T("点击「选用」切换渲染方式。回到主界面后再启动游戏。"):Ui.T("当前仅可查看。请在游戏退出并完成还原后再选择启动方式。"),"Quiet",12.5));
            var view=new StackPanel();
            body.Children.Add(new ScrollViewer{Content=view,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            Func<Grid> line=()=>{
                var grid=new Grid();
                foreach(var w in new[]{1.13,1.62,1.93})grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(w,GridUnitType.Star)});
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(92)});
                return grid;
            };
            Action<Grid,UIElement,int> add=(g,e,i)=>{Grid.SetColumn(e,i);g.Children.Add(e);};
            var header=line();header.Margin=new Thickness(15,0,15,6);
            var labels=new[]{Ui.T("启动方式"),Ui.T("适用场景"),Ui.T("运行方式与准备")};
            for(int i=0;i<3;i++)add(header,MetricText(labels[i],"Quiet",12.5,true),i);
            view.Children.Add(header);
            var names=new[]{Ui.T("Steam 启动"),Ui.T("原版对照"),Ui.T("64 位 D3D9"),Ui.T("64 位 Vulkan")};
            var notes=new[]{Ui.T("沿用 Steam 设置"),Ui.T("原生 D3D9"),Ui.T("独立渲染"),Ui.T("独立渲染 · DXVK")};
            var why=new[]{Ui.T("正常游玩、加入服务器。"),Ui.T("保留游戏原有渲染，排查模组或崩溃。"),Ui.T("高清贴图、模型多，游戏地址空间紧张。"),Ui.T("对比两种图形接口的稳定性和帧时间。")};
            var how=new[]{Ui.T("左下角选 Steam 启动，沿用 Steam 启动项。"),Ui.T("只记录地址占用与退出情况，没有独立渲染帧率。"),Ui.T("由独立进程处理图形资源。组件已内置。"),Ui.T("需要 Vulkan 驱动和 DXVK 3.2.1 官方包。启动前自动自检。")};
            int[] modes={-1,2,0,1};
            for(int i=0;i<names.Length;i++)
            {
                int index=modes[i];
                bool picked=index>=0&&current==index;
                var grid=line();
                var tag=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                tag.Children.Add(MetricText(names[i],picked?"Positive":"Ink",14.5,true));
                var small=MetricText(notes[i],"Quiet",12);
                small.Margin=new Thickness(0,3,0,0);tag.Children.Add(small);add(grid,tag,0);
                for(int c=1;c<3;c++)
                {
                    var label=ReviewText(c==1?why[i]:how[i],"Sub",13);
                    label.Margin=new Thickness(0,0,13,0);label.VerticalAlignment=VerticalAlignment.Center;
                    add(grid,label,c);
                }
                if(index<0||picked)
                {
                    var spot=MetricText(index<0?Ui.T("左侧入口"):live?Ui.T("运行中"):Ui.T("已选择"),picked?"Positive":"Quiet",13,true);
                    spot.HorizontalAlignment=HorizontalAlignment.Center;spot.VerticalAlignment=VerticalAlignment.Center;add(grid,spot,3);
                }
                else
                {
                    var choose=MetricButton(Ui.T("选用"),"GuidePick"+index,"Small");
                    choose.IsEnabled=canPick;
                    AutomationProperties.SetName(choose,Ui.T("选用")+names[i]);
                    choose.VerticalAlignment=VerticalAlignment.Center;
                    choose.Click+=delegate{dialog.Tag=index;dialog.DialogResult=true;};
                    add(grid,choose,3);
                }
                var band=MetricBand(grid,picked?"Mint":"Base");
                band.Padding=new Thickness(15,11,15,11);band.Margin=new Thickness(0,0,0,6);
                view.Children.Add(band);
            }
            var tips=new StackPanel();
            tips.Children.Add(MetricText(Ui.T("窗口模式   ·   原版对照和两种外置渲染"),"Accent",13.5,true));
            var detail=ReviewText(Ui.T("仅限未启用 VAC 的服务器。左下角可选地图，旅馆快测已移到诊断工具。"),"Sub",13);
            detail.Margin=new Thickness(0,5,0,0);tips.Children.Add(detail);
            var pool=ReviewText(Ui.T("「大尸潮增强」临时启用 4 MiB 骨骼池和 2 MiB 默认线程栈。单独开启不改刷怪量。720 和 780 档自动开启。"),"Sub",13);
            pool.Margin=new Thickness(0,4,0,0);tips.Children.Add(pool);
            var hint=MetricBand(tips,"Warm");hint.Padding=new Thickness(15,11,15,12);hint.Margin=new Thickness(0,5,0,0);
            view.Children.Add(hint);
            return dialog;
        }
    }
}
