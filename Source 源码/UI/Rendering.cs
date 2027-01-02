using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path=System.IO.Path;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        readonly DispatcherTimer renderTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(1500) };
        readonly List<Point> renderHistory=new List<Point>();
        readonly Stopwatch renderClock=Stopwatch.StartNew();
        bool renderWorker,renderProbe,renderRecover,renderPolling,renderPrevious,renderFailed;
        string renderNote="",renderNoteDetail="",renderCheckIssue="";
        string vulkanArchive;
        int launchLimit=-1;
        bool launchWarmup;
        ProcessorWatch processorWatch;
        static string ProcessorAdvice(int limit)=>limit==60?
            Ui.T("前台掉帧时，Windows 处理器性能读数也持续偏低。请检查供电和散热。"):
            Ui.T("前台掉帧时，Windows 处理器性能读数也持续偏低。下次可试 60 FPS，并检查供电和散热。");
        int renderGeneration,renderOwner,lastPid;
        int BeginRenderTask()=>renderOwner=++renderGeneration;
        bool FinishRenderTask(int epoch,string path)
        {
            bool current=!closed && epoch==renderGeneration && SameRoot && Library.Ignore.Equals(path,data.Root);
            ++renderGeneration;
            if(!current&&!closed)
            {
                if(!SameRoot)
                {
                    RenderButtons(false,false,false);
                    RenderStatus(Ui.T("重新扫描游戏目录  (F5)"),Ui.T("路径已改变。重新扫描前，保留原目录的只读结果。"),true);
                }
                else
                {
                    UpdateStockLaunch();
                    RefreshRender();
                }
            }
            return current;
        }
        long renderMax;
        DateTime renderNextCheck;
        RenderSample lastRender;

        void ShowRenderTools(bool open)
        {
            var box=Get<Border>("RenderUtilities");
            box.Visibility=Show(open);
            Text("RenderMoreIcon").Text=open?"\uE70E":"\uE70D";
            if(open)box.BringIntoView();
            else Get<ScrollViewer>("RenderScroller").ScrollToTop();
        }
        void LayoutLauncher(bool live)
        {
            var body=Get<Grid>("RenderBody");
            var panel=Get<Grid>("RenderPanel");
            if(live!=(panel.Visibility==Visibility.Visible))ShowRenderTools(false);
            panel.Visibility=Show(live);
            body.RowDefinitions[3].Height=live?new GridLength(1,GridUnitType.Star):GridLength.Auto;
            body.MaxWidth=live?double.PositiveInfinity:1020;
            bool tight=Window.ActualHeight<690;
            bool compact=Window.ActualHeight<810;
            bool narrow=Window.ActualWidth<1010;
            Get<StackPanel>("RenderChoices").Visibility=Show(!live);
            Get<Border>("RenderEmblem").Visibility=Show(!live&&!tight);
            // A live texture counter still fits under the heading at the minimum window size.
            var intro=Text("RenderIntro");
            bool brief=live&&Window.ActualHeight<734&&observed!=null&&observed.Paired&&observed.Texture.Mode!=0;
            intro.Visibility=Show(!live||Window.ActualHeight>=734||brief);
            intro.FontSize=brief?12:14;
            intro.LineHeight=brief?17:24;
            intro.Margin=new Thickness(0,brief?1:5,0,0);
            Button("RenderGuide").Visibility=Show(!live);
            Get<CheckBox>("RememberRender").Visibility=Show(!live);
            var top=Get<Border>("RenderTop");
            var alert=Get<Border>("RenderAlert");
            double pad=tight?15:compact?20:25;
            top.Padding=live?new Thickness(narrow?13:19,tight?7:compact?10:17,narrow?13:19,tight?7:compact?10:17)
                :new Thickness(pad,tight?12:compact?18:25,pad,tight?12:compact?18:23);
            alert.Padding=live?new Thickness(15,tight?5:compact?7:10,15,tight?5:compact?7:10)
                :new Thickness(pad,tight?9:compact?13:17,pad,tight?9:compact?13:17);
            Get<StackPanel>("RenderChoices").Margin=new Thickness(0,tight?12:compact?17:24,0,0);
            Get<Grid>("RenderOptions").Margin=new Thickness(0,tight?10:compact?13:17,0,0);
            Text("RenderHeading").FontSize=tight?18:21;
        }
        Preferences.LaunchOptions remembered;
        bool loadingChoices;
        bool RememberChoices=>Get<CheckBox>("RememberRender").IsChecked==true;
        bool ChoicesSaved=>RememberChoices&&remembered?.Enabled==true&&remembered.Backend==Box("RenderBackend").SelectedIndex&&
            remembered.Pool==ExpandPool&&remembered.Texture==UseTexture;
        void LoadChoices()
        {
            loadingChoices=true;
            try
            {
                remembered=new Preferences.LaunchOptions(data.Root);
                Get<CheckBox>("RememberRender").IsChecked=remembered.Enabled;
                LoadLaunchRoute();
                Box("RenderBackend").SelectedIndex=remembered.Backend;
                Get<CheckBox>("RenderPool").IsChecked=remembered.Pool;
                Get<CheckBox>("RenderTexture").IsChecked=remembered.Texture;
            }
            finally{loadingChoices=false;}
        }
        void SaveChoices(bool explicitClick=false)
        {
            if(loadingChoices||!Ready||remembered==null||!RememberChoices&&!explicitClick)return;
            try{remembered.Save(RememberChoices,Box("RenderBackend").SelectedIndex,ExpandPool,UseTexture);}
            catch(Exception ex)
            {
                // Never imply that a failed write changed next session's settings.
                Get<CheckBox>("RememberRender").IsChecked=remembered.Enabled;
                Tell(Ui.T("偏好未保存，当前窗口仍可使用。")+ex.Message);
            }
        }
        void SelectCrowdPreset()
        {
            OpenPage("Render");
            Get<ScrollViewer>("RenderScroller").ScrollToTop();
            if(!Ready||renderProbe||renderRecover||renderWorker||observed?.Running==true||renderPrevious)
            {
                Tell(Ui.T("本次未切换。请先检查游戏与还原状态。"));return;
            }
            loadingChoices=true;
            try
            {
                if(!UseVulkan)Box("RenderBackend").SelectedIndex=0;
                ClearPlan();
                Get<CheckBox>("RenderPool").IsChecked=true;
                Get<CheckBox>("RenderTexture").IsEnabled=Get<CheckBox>("RenderPool").IsEnabled;
            }
            finally{loadingChoices=false;}
            renderNote=renderNoteDetail="";renderFailed=false;
            Tell(Ui.T("已选择组合。要调整感染者数量，请点「尸潮控制」。"));
            SaveChoices();DrawBackendTitle();UpdatePlayLabel();RefreshRender();
        }
        void ConnectRender()
        {
            ConnectMapPlan();
            ConnectLauncher();
            Button("OpenCrowdPreset").Click+=delegate{SelectCrowdPreset();};
            Get<CheckBox>("RememberRender").Click+=delegate{SaveChoices(true);DrawBackendTitle();};
            Fill("RenderBackend",Ui.T("64 位 D3D9"),Ui.T("64 位 Vulkan"),Ui.T("原版对照"));
            Button("RenderMore").Click+=delegate{ShowRenderTools(Get<Border>("RenderUtilities").Visibility!=Visibility.Visible);};
            Button("RenderGuide").Click+=delegate{Attempt(OpenLaunchGuide);};
            Get<CheckBox>("RenderTexture").Click+=delegate{
                renderNote=renderNoteDetail="";renderFailed=false;
                SaveChoices();DrawBackendTitle();RefreshRender();
            };
            Get<CheckBox>("RenderPool").Click+=delegate{
                renderNote=renderNoteDetail="";renderFailed=false;
                SaveChoices();DrawBackendTitle();RefreshRender();
            };
            Fill("RenderPeriod",Ui.T("手动结束"),Ui.T("定时 30 秒"),Ui.T("定时 60 秒"));
            Box("RenderPeriod").SelectedIndex=1;
            Box("RenderBackend").SelectionChanged+=delegate{
                if(loadingChoices||renderWorker||renderProbe||renderRecover)return;
                if(UseStock)Get<CheckBox>("RenderTexture").IsChecked=false;
                SaveChoices();
                Get<CheckBox>("RenderTexture").IsEnabled=!UseStock&&Get<CheckBox>("RenderPool").IsEnabled;
                DrawBackendTitle();
                UpdatePlayLabel();
                ClearPlot();DrawRender(new RenderSample());
                Button("RenderCheck").Visibility=Show(!IsNative(observed));
                renderNote=renderNoteDetail="";renderFailed=false;
                ArchiveControls(UseVulkan&&Button("RenderPackage").IsEnabled,null);
                if(UseStock&&Button("RenderStart").IsEnabled)
                    RenderStatus(Ui.T("原版对照已就绪"),Ui.T("使用游戏自带的 D3D9，记录地址空间和异常退出，不替换渲染文件。"));
                RefreshRender();
            };
            Button("LabSwitch").Click+=delegate{
                preferFrames=!preferFrames;
                if(observed!=null)DrawHordeStrip(observed);
            };
            Button("RenderHorde").Click+=delegate{if(Ready)Attempt(OpenHorde);};
            Button("RenderTrace").Click+=delegate{
                if(!Ready)return;
                MarkDiagnosis(false);
                OpenTrace();
            };
            Button("RenderTextures").Click+=delegate{if(Ready)Attempt(OpenTextures);};
            Button("RenderCompare").Click+=delegate{if(Ready)Attempt(()=>OpenRuns(null));};
            Button("RenderClip").Click+=delegate{if(Ready&&lastClip!=null)Attempt(()=>OpenRuns(lastClip));};
            Button("RenderCapture").Click+=delegate{if(Ready)Attempt(MarkRun);};
            Button("RenderInfo").Click+=delegate{Help();};
            Button("RenderPackage").Click+=delegate{ChooseArchive();};
            Button("RenderRelease").Click+=delegate{
                // Only a deliberate click opens this fixed upstream page.
                // The browser handles downloads. The package still needs verification.
                Attempt(()=>Process.Start(new ProcessStartInfo(VulkanPackage.Release){UseShellExecute=true}));
            };
            Button("RenderStart").Click+=delegate{LaunchRender();};
            Button("HotelTest").Click+=delegate{LaunchRender(quick:true);};
            Button("RenderRecover").Click+=delegate{RestoreRenderer();};
            Button("RenderCheck").Click+=delegate{ProbeRenderer();};
            Get<Grid>("RenderPlot").SizeChanged+=delegate{PaintHistory();};
            captureFocus.Tick+=delegate{CheckCaptureFocus();};
            Window.Closed+=delegate{renderTimer.Stop();captureFocus.Stop();processorWatch?.Dispose();};
            renderTimer.Tick+=delegate{
                if(closed)return;
                if(page=="Render"||managedRoute||renderWorker||renderPrevious||observed?.Running==true)RefreshRender();
            };
            Window.Closing+=(sender,e)=>{
                if(renderProbe||renderRecover){e.Cancel=true;Tell(Ui.T("自检或还原正在收尾，请稍候。"));}
            };
            renderTimer.Start();
        }
        void ChooseArchive()
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{
                Title=Ui.T("选择 DXVK 官方压缩包，无需解压"),Filter="DXVK 3.2.1 (*.tar.gz)|*.tar.gz",
                FileName=VulkanPackage.Name,Multiselect=false,CheckFileExists=true,RestoreDirectory=true};
            if(dialog.ShowDialog(Window)!=true)return;
            vulkanArchive=dialog.FileName;
            renderNote=renderNoteDetail="";renderFailed=false;RefreshRender();
        }
        static string LocatedArchive(string selected)
        {
            var path=selected??VulkanPackage.Default;
            return File.Exists(path)?path:null;
        }
        void ArchiveControls(bool visible,string located)
        {
            Button("RenderPackage").Visibility=Show(visible);
            Button("RenderPackage").Content=located==null?Ui.T("选择组件包"):Ui.T("更换组件包");
            Button("RenderRelease").Visibility=Show(visible&&located==null);
        }
        void ArchiveStatus(string located)
        {
            bool found=located!=null;
            RenderStatus(found?Ui.T("Vulkan · 启动前将自动自检"):Ui.T("Vulkan 需要官方 DXVK 组件"),
                found?Ui.T("已定位 ")+Path.GetFileName(located)+Ui.T("。校验通过后才会临时加载。"):
                Ui.T("请选择 ")+VulkanPackage.Name+Ui.T("，无需解压。没有组件包时可从官方发布页获取。"),!found);
        }
        bool ResolveBackend(out string archive)
        {
            archive=null;
            if(!UseVulkan)return true;
            archive=LocatedArchive(vulkanArchive);
            if(archive==null)
            {
                ChooseArchive();
                archive=LocatedArchive(vulkanArchive);
            }
            return archive!=null;
        }
        bool UseStock=>Box("RenderBackend").SelectedIndex==2;
        string BackendName=>UseStock?Ui.T("原版 D3D9"):UseVulkan?Ui.T("64 位 Vulkan"):Ui.T("64 位 D3D9");
        void DrawBackendTitle()
        {
            var current=observed;
            LayoutLauncher(current!=null&&current.Running);
            DrawPool(current);
            Text("RenderIntro").ToolTip=null;
            if(current!=null&&current.Running)
            {
                bool external=IsExternal(current);
                Text("RenderHeading").Text=current.Paired?(current.Vulkan?Ui.T("64 位 Vulkan"):Ui.T("64 位 D3D9")):
                    external?Ui.T("游戏运行中"):IsNative(current)?Ui.T("原版对照"):Ui.T("等待连接");
                var plan=current.Plan;
                Text("RenderIntro").Text=plan!=null?plan.Label+"   ·   "+plan.Start.Title+Ui.T("   ·   同场预算 ")+plan.Cap:
                    external?Ui.T("仅观察当前游戏的地址空间。"):IsNative(current)?Ui.T("保留原版渲染，记录游戏地址空间。"):
                    current.Paired?Ui.T("图形资源由独立进程处理。"):Ui.T("正在等待独立渲染进程。");
                if(current.Paired&&!current.Vulkan&&current.Texture.Mode==0&&current.Warmup!=null)
                {
                    string status=current.Warmup.Summary;
                    var intro=Text("RenderIntro");
                    // Preserve the script name, map and limits in a horde session.
                    if(plan==null)intro.Text=status;
                    intro.ToolTip=current.Warmup.Details;
                }
                if(current.Paired&&current.Texture.Mode!=0)
                {
                    var hd=current.Texture;
                    Text("RenderIntro").Text=Window.ActualHeight<734?hd.Info(true).Replace("   ·   "," · "):
                        plan==null?hd.Info(true):plan.Label+"   ·   "+plan.Cap+Ui.T(" 只")+hd.Label;
                    Text("RenderIntro").ToolTip=hd.Info(true)+hd.Detail+Ui.T("\n按核对过的贴图数据量计算。实际内存请看渲染进程私有占用。");
                }
                if(current.Materials!="")
                {
                    var intro=Text("RenderIntro");
                    string lookup=Ui.T("材质查找优化")+" · "+MaterialMount.Describe(current.Materials);
                    if(plan==null&&current.Warmup==null&&current.Texture.Mode==0)intro.Text=lookup;
                    intro.ToolTip=lookup+(intro.ToolTip==null?"":"\n"+intro.ToolTip);
                }
                return;
            }
            Text("RenderApiName").Text=UseStock?Ui.T("原版 D3D9"):UseVulkan?"Vulkan · DXVK":"Direct3D 9";
            Text("RenderHeading").Text=UseStock?Ui.T("原版对照"):ExpandPool?BackendName+Ui.T(" · 大尸潮"):Ui.T("本地游戏");
            Text("RenderIntro").Text=UseStock?Ui.T("使用游戏自带的 D3D9，只记录内存和退出状态。"):
                ExpandPool?Ui.T("增强已选，使用管理器启动生效。主动刷怪用「尸潮控制」。"):
                UseVulkan?Ui.T("通过 DXVK 在独立进程中渲染，启动前自动自检。"):
                Ui.T("独立渲染可为高清贴图和模型腾出游戏地址空间。");
            bool saved=ChoicesSaved;
            Text("RenderOptionState").Text=saved&&ExpandPool?Ui.T("已记住"):ExpandPool?Ui.T("已选 · 仅本局"):saved?Ui.T("未选"):Ui.T("仅本局");
            Text("TextureOptionState").Text=UseStock?Ui.T("不可用"):saved?(UseTexture?Ui.T("已记住"):Ui.T("未选")):UseTexture?Ui.T("已选"):Ui.T("仅本局");
            Text("TextureOptionState").SetResourceReference(TextBlock.ForegroundProperty,UseTexture?"Accent":"Quiet");
            Text("TextureOptionText").Text=UseStock?Ui.T("支持 64 位 D3D9 和 Vulkan。"):UseTexture?
                (saved?Ui.T("预取未命中时同步补读。"):Ui.T("仅本局预取，未命中时同步补读。")):Ui.T("后台预取贴图，保留原画质。");
            Text("RenderOptionState").SetResourceReference(TextBlock.ForegroundProperty,ExpandPool?"Accent":"Quiet");
            Text("RenderOptionText").Text=ExpandPool?Ui.T("骨骼池 4 MiB，线程栈 2 MiB。"):
                Ui.T("扩展骨骼池和线程栈，保留刷怪量。");
        }
        bool UseTexture=>!UseStock&&Get<CheckBox>("RenderTexture").IsChecked==true;
        bool quickRunning;
        void UpdatePlayLabel()
        {
            Text("RenderPlayLabel").Text=renderWorker?Ui.T("本局记录中"):UseStock?Ui.T("启动原版对照"):Ui.T("管理器启动");
            Button("RenderStart").ToolTip=Ui.T("使用本页设置启动，不改变左下角的默认方式。")+"\n"+DestinationTitle;
            UpdateLaunchCaption();
        }
        bool UseVulkan=>Box("RenderBackend").SelectedIndex==1;
        void AdaptRender(bool narrow,bool compact)
        {
            bool tight=Window.ActualHeight<690;
            compact|=Window.ActualHeight<810;
            Get<DockPanel>("RenderTimeline").Visibility=Show(Window.ActualHeight>=596);
            Text("RenderUsed").FontSize=tight?23:compact?26:30;
            Text("RenderFree").FontSize=Text("RenderPeak").FontSize=tight?15:18;
            foreach(var name in new[]{"RenderGraphCard","RenderSideCard"})
                Get<Border>(name).Padding=new Thickness(narrow?13:19,tight?7:compact?10:17,narrow?13:19,tight?7:compact?10:17);
            Get<Border>("RenderRates").Padding=new Thickness(narrow?13:19,tight?5:compact?8:12,narrow?13:19,tight?5:compact?8:12);
            Get<Border>("RenderRates").Margin=new Thickness(0,tight?6:compact?9:14,0,0);
            foreach(var key in new[]{"Fps","Low","FrameMs","P99","Wait","Batches"})
                Text("Render"+key).FontSize=tight?15:narrow?17:20;
            for(int j=0;j<6;j++)Text("LabNumber"+j).FontSize=tight?15:narrow?17:20;
            Get<StackPanel>("RenderStats").Visibility=Show(Window.ActualHeight>=672&&!IsNative(observed));
            Text("RenderCount").Visibility=Show(Window.ActualHeight>=582);
            Get<Border>("RenderSummary").Padding=new Thickness(16,tight?6:compact?8:13,16,tight?6:compact?8:13);
            Get<Border>("RenderSummary").Margin=Get<Grid>("RenderPanel").Margin=new Thickness(0,tight?6:compact?9:14,0,0);
            Get<DockPanel>("RenderValue").Margin=new Thickness(0,tight?2:compact?6:13,0,tight?2:compact?6:12);
            Get<Grid>("RenderRange").Margin=new Thickness(0,tight?5:compact?9:16,0,0);
            Get<Grid>("RenderProcesses").Margin=new Thickness(0,tight?7:compact?9:17,0,0);
            Get<StackPanel>("RenderStats").Margin=new Thickness(0,tight?5:compact?8:15,0,tight?4:8);
            Get<DockPanel>("RenderApi").Visibility=Show(!compact);
            DrawBackendTitle();
            Get<Grid>("RenderPlot").MinHeight=tight?30:compact?49:80;
        }
        bool StockLaunchSafe()
        {
            if(renderWorker||renderRecover||renderProbe||data==null)return false;
            try{return !SafeFiles.Exists(Path.Combine(data.Root,@"bin\DeskRender"))&&!CrowdPool.Occupied(data.Root);}
            catch(Exception){return false;}
        }
        void UpdateStockLaunch()
        {
            bool routeReady=Ready&&!renderWorker&&!renderRecover&&!renderProbe&&!checkingLaunch;
            Button("LaunchMode").IsEnabled=Button("StartPlace").IsEnabled=routeReady;
            Button("Launch").IsEnabled=routeReady&&data.LockReason==""&&Library.Ignore.Equals(detected,data.Root)&&
                observed?.Running!=true&&StockLaunchSafe()&&(!managedRoute||Button("RenderStart").IsEnabled);
            if(!Ready)CloseLauncher(false);
            UpdateLaunchCaption();
        }
        void RefreshRenderRoot(bool changed)
        {
            ++renderGeneration;renderNextCheck=DateTime.MinValue;
            if(changed)
            {
                ClearPlot();MarkDiagnosis(false);renderNote=renderNoteDetail=renderCheckIssue="";renderFailed=false;
                LoadChoices();DrawBackendTitle();
                RenderButtons(false,false,false);RenderStatus(Ui.T("正在检查游戏目录"),Ui.T("检查原版组件及运行状态。"));
            }
            renderPrevious=data!=null&&!StockLaunchSafe();
            SetRenderTag(renderPrevious?Ui.T("查看"):"",false);
            UpdateStockLaunch();
        }
        void SetRenderTag(string status,bool tight)
        {
            var note=Text("RenderNavTag");
            note.Text=Ui.English && status!=""?(tight?"!":"●"):status;
            note.SetResourceReference(TextBlock.ForegroundProperty,tight?"Danger":"Accent");
            string description=tight?Ui.T("32 位地址空间趋紧，建议本局结束后检查贴图。"):status;
            note.ToolTip=description==""?null:description;
            Button("NavRender").ToolTip=Ui.T("启动与渲染")+(description==""?"":"  ·  "+description);
        }
        void ClearPlot()
        {
            sampler=null;observed=null;preferFrames=false;
            DisplayClip(null);
            Text("RenderActiveSize").Visibility=Box("RenderPeriod").Visibility=Button("RenderCapture").Visibility=Visibility.Collapsed;
            Button("RenderStart").Visibility=Box("RenderBackend").Visibility=Visibility.Visible;
            lastPid=0;renderMax=0;renderHistory.Clear();lastRender=null;
            PaintHistory();
        }
        void PaintHistory()
        {
            var plot=Get<Grid>("RenderPlot");
            double w=plot.ActualWidth,h=plot.ActualHeight;
            var line=Get<Polyline>("RenderLine");var area=Get<Polygon>("RenderShade");
            bool visible=renderHistory.Count>0 && w>1 && h>1;
            line.Visibility=area.Visibility=Show(visible);Text("RenderEmpty").Visibility=Show(!visible);
            if(!visible)return;
            var t=renderHistory.Last().X;
            var points=new PointCollection();
            foreach(var a in renderHistory)points.Add(new Point(Math.Max(1,w-1-(t-a.X)*(w-2)/90.0),1+(1-a.Y)*(h-2)));
            if(points.Count==1)points.Insert(0,new Point(w-3,points[0].Y));
            line.Points=points;
            var fill=new PointCollection(points);
            fill.Add(new Point(w-1,h));fill.Add(new Point(points[0].X,h));area.Points=fill;
        }
        // Highlight the existing entry until the user opens it, starts a new run
        // or changes games. Never interrupt recovery with a modal notification.
        void MarkDiagnosis(bool pending)
        {
            var trace=Button("RenderTrace");
            if(pending)trace.SetResourceReference(Control.ForegroundProperty,"Accent");
            else trace.ClearValue(Control.ForegroundProperty);
        }
        void RenderStatus(string title,string detail,bool warning=false)
        {
            Text("RenderState").Text=title;Text("RenderDetail").Text=detail;
            Text("RenderMark").Text=warning?"\uE7BA":"\uE73E";
            Text("RenderMark").SetResourceReference(TextBlock.ForegroundProperty,warning?"Accent":"Positive");
        }
        static string MemoryText(long value)=>value<(1L<<30)?(value/1048576.0).ToString("N0")+" MiB":(value/1073741824.0).ToString("0.00")+" GiB";
        static string FrameTime(long value)=>(value/1000.0).ToString(value>=100000?"0.0":"0.00")+" ms";
        void DrawRates(RenderSample latest)
        {
            var p=latest.Performance;
            Text("RenderFps").Text=p==null?"—":(p.Fps10/10.0).ToString("0.#");
            Text("RenderLow").Text=p==null||p.Low10==0?"—":(p.Low10/10.0).ToString("0.#");
            Text("RenderFrameMs").Text=p==null?"—":FrameTime(p.FrameUs);
            Text("RenderP99").Text=p==null?"—":FrameTime(p.P99Us);
            Text("RenderWait").Text=p==null?"—":FrameTime(p.WaitUs);
            Text("RenderBatches").Text=p==null?"—":(p.Batches10/10.0).ToString("0.#")+Ui.T(" 次");
            Text("RenderWait").ToolTip=p==null?null:Ui.T("含提交画面批次 ")+FrameTime(p.PresentUs)+Ui.T("。等待含渲染端工作与驱动耗时。");
            Text("RenderBatches").ToolTip=p==null?null:Ui.T("最近 5 秒内采集 ")+p.Frames.ToString("N0")+Ui.T(" 帧。合并 ")+p.Skipped.ToString("N0")+Ui.T(" 次调用，完成 ")+p.Uploads.ToString("N0")+Ui.T(" 次缓冲上传。");
        }
        internal void DrawRender(RenderSample sample)
        {
            if(sample.Running)
            {
                if(sample.Game!=lastPid)ClearPlot();
                lastPid=sample.Game;
                if(sample.HasAddress)
                {
                    double now=renderClock.Elapsed.TotalSeconds;
                    renderHistory.RemoveAll(a=>now-a.X>90);
                    renderHistory.Add(new Point(now,sample.Used/(double)RenderSample.Limit));
                    renderMax=Math.Max(renderMax,sample.Used);
                    PaintHistory();
                }
                if(sample.HasAddress||lastRender==null)lastRender=sample;
            }
            var latest=sample.Running?sample:lastRender??sample;
            UpdateMark(sample);
            DrawRates(latest);
            bool addr=latest.HasAddress;
            var head=Text("RenderLive");
            head.Text=sample.Paired?Ui.T("64 位渲染中"):sample.Running?Ui.T("游戏运行中"):renderWorker?Ui.T("启动或还原中"):lastRender!=null?Ui.T("上次观测"):Ui.T("等待启动");
            head.SetResourceReference(TextBlock.ForegroundProperty,sample.Tight?"Danger":sample.Running?"Positive":"Quiet");
            Get<Border>("RenderBadge").SetResourceReference(Border.BackgroundProperty,sample.Tight?"Risk":sample.Running?"Mint":"Raised");
            Text("RenderNow").Text=!sample.Running && lastRender!=null?Ui.T("结束"):Ui.T("当前");
            Text("RenderEmpty").Text=sample.Running?Ui.T("暂时无法获取地址空间"):Ui.T("启动游戏后显示实时占用");
            Text("RenderUsed").Text=addr?(latest.Used/1073741824.0).ToString("0.00"):"—";
            Text("RenderFree").Text=addr?MemoryText(latest.MaxFree):"—";
            Text("RenderPeak").Text=addr?MemoryText(renderMax):"—";
            Text("RenderPercent").Text=addr?(latest.Used/(double)RenderSample.Limit).ToString("P1"):"";
            bool tight=latest.Tight;
            Text("RenderPercent").SetResourceReference(TextBlock.ForegroundProperty,tight?"Accent":"Positive");
            Text("RenderGame").Text=sample.Running?"left4dead2.exe   ·   "+sample.Game:"left4dead2.exe";
            Text("RenderPrivate").Text=latest.Paired?MemoryText(latest.HostPrivate):"—";
            Text("RenderFrames").Text=latest.Paired?latest.Frames.ToString("N0"):"—";
            Text("RenderCount").Text=latest.Paired?Ui.T("当前资源 ")+latest.Resources.ToString("N0")+Ui.T("   ·   已创建 ")+latest.Created.ToString("N0")+Ui.T("   ·   错误 ")+latest.Errors.ToString("N0"):Ui.T("帧数与资源统计约每 3 秒刷新");
            Text("RenderCount").ToolTip=latest.Paired?Ui.T("当前资源为仍在使用的对象数量。已创建包括释放过的对象。累计绘制 ")+latest.Draws.ToString("N0")+Ui.T(" 次，上传 ")+MemoryText(latest.Transfer)+Ui.T("。"):Ui.T("启动独立渲染后可查看。");
            DrawBackendTitle();DrawHordeStrip(sample);DrawProcessLabels(sample);
            Get<StackPanel>("RenderStats").Visibility=Show(Window.ActualHeight>=672&&!IsNative(sample));
        }
        void RenderButtons(bool start,bool probe,bool recover,string located=null)
        {
            bool idle=Ready&&!renderWorker&&!renderRecover&&!renderProbe;
            Button("RenderHorde").IsEnabled=Button("RenderStart").IsEnabled=start&&idle&&!checkingLaunch;
            Button("HotelTest").IsEnabled=start&&idle&&!checkingLaunch&&data.LaunchMaps.Any(x=>x.Available&&x.Source==LaunchMap.Origin.Official&&x.Id=="c1m1_hotel");
            Button("RenderTrace").IsEnabled=Ready&&!renderRecover;
            Button("RenderCheck").Visibility=Show(!IsNative(observed));
            Box("RenderBackend").IsEnabled=probe&&idle;
            Get<CheckBox>("RenderPool").IsEnabled=probe&&idle;
            Get<CheckBox>("RememberRender").IsEnabled=probe&&idle;
            Get<CheckBox>("RenderTexture").IsEnabled=probe&&idle&&!UseStock;
            ArchiveControls(UseVulkan&&probe&&idle,located);
            Button("RenderPackage").IsEnabled=probe&&idle;
            Button("RenderCheck").IsEnabled=probe&&idle;
            Button("RenderCheck").Content=renderProbe?Ui.T("自检中…"):Ui.T("渲染自检");
            Button("RenderRecover").Visibility=Show(recover);
            Button("RenderRecover").IsEnabled=idle&&recover;
            ClipShortcut();
            UpdatePlanButton();
            UpdatePlayLabel();
            UpdateStockLaunch();
        }
        async void RefreshRender()
        {
            if(!Ready||closed||renderPolling)return;
            renderPolling=true;
            int epoch=renderGeneration;
            try
            {
                var bridge=new RenderBridge(data.Root);
                bool pending=bridge.Pending;
                bool check=DateTime.UtcNow>=renderNextCheck || pending!=renderPrevious;
                var selected=vulkanArchive;
                bool wantsVulkan=UseVulkan;
                var state=await Task.Run(()=>{
                    var now=RenderSample.Read(bridge,true);
                    bool busy=now.Running||RenderBridge.Busy;
                    string issue=check&&!busy&&!pending?bridge.Check():null;
                    return new{Sample=now,Busy=busy,Steam=RenderBridge.InUse("steam"),Issue=issue,
                        Archive=wantsVulkan&&!pending&&!busy?LocatedArchive(selected):null,
                        Script=FlightBook.LiveScriptProblem(bridge.Root,now)};
                });
                if(closed||!Ready||renderGeneration!=epoch||!Library.Ignore.Equals(data.Root,bridge.Root))return;
                var sample=state.Sample;
                if(state.Issue!=null){renderCheckIssue=state.Issue;renderNextCheck=DateTime.UtcNow.AddSeconds(12);}
                renderPrevious=pending;
                DrawRender(sample);
                if(processorWatch!=null&&renderOwner==epoch)
                    _=processorWatch.Sample(sample,InFront(sample.Game),renderClock.ElapsedMilliseconds);
                string tag=sample.Tight?Ui.T("紧张"):sample.Horde!=null?(sample.Horde.Warning?Ui.T("注意"):Ui.T("尸潮")):
                    sampler!=null?Ui.T("采样"):sample.Paired?(Ui.English?"Running":"运行"):pending&&!renderWorker?Ui.T("查看"):"";
                SetRenderTag(tag,sample.Tight);
                bool valid=Library.Ignore.Equals(data.Root,detected)&&data.LockReason==""&&!state.Busy&&!pending&&state.Steam&&renderCheckIssue=="";
                bool restore=pending&&!state.Busy&&!renderWorker;
                var located=wantsVulkan==UseVulkan&&selected==vulkanArchive?state.Archive:null;
                RenderButtons(valid,!pending&&!state.Busy,restore,located);
                if((renderProbe||renderRecover||renderWorker) && renderOwner!=epoch)
                    RenderStatus(Ui.T("正在等待上一次操作结束"),Ui.T("完成后会重新检查当前目录。"));
                else if(renderProbe)RenderStatus(Ui.T("正在自检"),Ui.T("比较原生和跨进程渲染画面，并检查 256 MiB 测试纹理的写入和回读。"));
                else if(renderRecover)RenderStatus(Ui.T("正在还原"),Ui.T("核对原件和本次组件的指纹。"));
                else if(sample.Running)
                {
                    if(sample.Tight)RenderStatus(Ui.T("地址空间趋紧"),Ui.T("从「诊断工具」打开「贴图排查」查看高分辨率资源，完成本局后再预览停用。"),true);
                    else if(state.Script!="")RenderStatus(state.Script,Ui.T("请在「稳定性记录」核对安装或锁定状态。"),true);
                    else if(sample.Pool==1||sample.Stack==1)RenderStatus(Ui.T("正在核对大尸潮增强"),Ui.T("等待确认扩容组件。720 和 780 档会在核对通过后开始。"),true);
                    else if(sample.MapPhase==MapStart.Phase.Waiting)RenderStatus(Ui.T("正在加载工坊内容"),Ui.T("正在核对本局启用的工坊包，清单就绪后自动进图。"));
                    else if(sample.MapPhase==MapStart.Phase.Stopped)RenderStatus(Ui.T("已停止自动进图"),Ui.T("未能确认工坊清单。请检查下载和附加内容，加载完成后可手动开图。"),true);
                    else if(sample.Plan!=null)DrawHordeStatus(sample);
                    else if(!sample.Paired&&(sample.StockLab||renderWorker&&UseStock))RenderStatus(Ui.T("原版对照中"),Ui.T("记录 32 位地址空间，游戏退出后可在「稳定性记录」中查看。原版没有桥接帧率数据。"));
                    else if(sample.Paired&&sampler?.Waiting==true)CaptureNotice();
                    else if(sample.Paired&&processorWatch?.Seen==true)
                        RenderStatus(Ui.T("本局曾持续掉帧"),ProcessorAdvice(launchLimit),true);
                    else if(sample.Paired&&renderWorker&&quickRunning)RenderStatus(Ui.T("旅馆快测中"),Ui.T("保持游戏在前台。测试结束时游戏会自动退出并还原原版组件。"));
                    else if(sample.Paired&&lastClip!=null&&sampler==null)ClipStatus();
                    else if(sample.Paired)RenderStatus((sample.Vulkan?"Vulkan":"Direct3D 9")+Ui.T(" 渲染中"),sample.Performance==null?Ui.T("正在收集帧时间。退出游戏后自动还原。"):Ui.T("性能数据取最近 5 秒。退出游戏后自动还原，关闭管理器不影响还原。"));
                    else if(renderWorker||pending)RenderStatus(Ui.T("等待独立渲染进程"),Ui.T("游戏已启动，暂未检测到渲染进程。若一直无变化，请退出游戏并检查组件。"),true);
                    else RenderStatus(Ui.T("正在观察当前游戏"),Ui.T("仅查看地址空间。切换渲染方式前请先退出游戏。"));
                }
                else if(renderWorker)RenderStatus(Ui.T("正在切换渲染组件"),Ui.T("启动和还原需要几秒钟，请勿重复打开游戏。"));
                else if(restore)RenderStatus(Ui.T("上次的临时组件尚未还原"),Ui.T("请在常规启动前完成还原。将核对启动程序、渲染文件与临时组件，遇到冲突会保留原件。"),true);
                else if(state.Busy)RenderStatus(Ui.T("运行环境正在使用"),Ui.T("请先退出游戏、专用服务器、渲染进程或 JSGME。"),true);
                else if(!Library.Ignore.Equals(data.Root,detected))RenderStatus(Ui.T("请选择 Steam 安装目录"),Ui.T("模拟目录仍可运行自检。启动游戏仅支持本机 Steam 登记的目录。"),true);
                else if(renderCheckIssue!="")RenderStatus(renderCheckIssue,Ui.T("未修改游戏目录。请按 F5 重新检查。"),true);
                else if(data.LockReason!="")RenderStatus(Ui.T("请先处理未完成的文件操作"),data.LockReason,true);
                else if(!state.Steam)RenderStatus(Ui.T("请先登录 Steam"),Ui.T("检测到 Steam 后会自动更新。也可以先运行自检。"),true);
                else if(renderNote!="")RenderStatus(renderNote,renderNoteDetail,renderFailed);
                else if(ExpandPool&&!UseVulkan)RenderStatus(Ui.T("已选大尸潮增强"),Ui.T("仅本局使用临时副本，不主动刷怪或限制数量。"));
                else if(UseStock)RenderStatus(Ui.T("原版对照已就绪"),Ui.T("使用游戏自带的 D3D9，记录地址空间和异常退出，不替换渲染文件。"));
                else if(UseVulkan)ArchiveStatus(located);
                else RenderStatus(Ui.T("原版组件已核对"),Ui.T("进入受 VAC 保护的服务器前，请退出游戏，等原版组件还原后再通过 Steam 启动。"));
            }
            catch(Exception ex){if(!closed&&SameRoot&&epoch==renderGeneration){RenderButtons(false,false,false);RenderStatus(Ui.T("暂时无法读取运行状态"),ex.GetBaseException().Message,true);}}
            finally{renderPolling=false;}
        }
        void RenderNote(string title,string description,bool problem=false)
        {
            renderNote=title;renderNoteDetail=description;renderFailed=problem;renderNextCheck=DateTime.MinValue;
            if(!closed){Tell(title);RenderStatus(title,description,problem);UpdateStockLaunch();RefreshRender();}
        }
        internal static int RenderChild(string root,bool hotel,bool quick,string archive,out string explanation,bool stock=false,HordePlan plan=null,bool crowd=false,bool texture=false,int limit=0,bool warmup=false,bool materials=false,string mapKey=null)
        {
            var app=Assembly.GetExecutingAssembly().Location;
            if(archive!=null)SafeFiles.Regular(archive);
            SafeFiles.Assert(mapKey==null||(!hotel&&!quick&&plan==null&&LaunchMap.IsKey(mapKey)),Ui.T("启动参数不正确。"));
            var psi=new ProcessStartInfo(app,"--desk-render \""+root+"\" "+(mapKey??(plan!=null?plan.Key:quick?"quick":hotel?"hotel":"menu"))+
                (stock?" --stock":archive==null?"":" --vulkan \""+archive+"\"")+(crowd?" --large-horde":"")+(texture?" --hd":"")+(warmup?" --warmup":"")+(materials?" --materials":"")+RenderBridge.LimitArgument(limit)){
                WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory,CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true};
            using(var worker=Process.Start(psi))return RenderBridge.WaitForWorker(worker,out explanation);
        }
        void ResetRunChoices(int result)
        {
            if(result<0||result==2)return;
            Get<CheckBox>("RenderPool").IsChecked=RememberChoices&&remembered?.Pool==true;
            Get<CheckBox>("RenderTexture").IsChecked=RememberChoices&&remembered?.Texture==true&&!UseStock;
            DrawBackendTitle();
        }
        async void LaunchRender(HordePlan plan=null,bool quick=false)
        {
            if(!Ready||renderWorker||renderProbe||renderRecover||checkingLaunch||launcherOpen)return;
            if(!Button("RenderStart").IsEnabled||!Library.Ignore.Equals(data.Root,detected)||!StockLaunchSafe())return;
            var scan=data;
            var path=scan.Root;
            bool stock=UseStock,hotel=quick;
            var destination=plan==null&&!quick?selectedMap:null;
            string archive;
            if(!ResolveBackend(out archive))return;
            bool crowd=ExpandPool||plan?.Dense==true,texture=UseTexture;
            int limit;bool warmup,materials;
            if(!ConfirmLaunch(stock,plan,hotel,quick,archive,crowd,out limit,out warmup,out materials))return;
            if(!Ready||data!=scan||!Button("RenderStart").IsEnabled||!StockLaunchSafe()||
                (plan==null&&!quick&&destination!=selectedMap))return;
            quickRunning=quick;
            launchWarmup=warmup;
            launchLimit=plan==null?limit:120;
            var watch=processorWatch=stock||plan!=null?null:new ProcessorWatch();
            MarkDiagnosis(false);
            renderWorker=true;int epoch=BeginRenderTask();ClearPlot();RenderButtons(false,false,false);
            RenderStatus(Ui.T("正在准备渲染组件"),materials?Ui.T("正在核对游戏文件，并为本局准备材质引用。"):Ui.T("正在校验安装目录和原版文件。"));
            string reason="";int result=-1;
            try{result=await Task.Run(()=>RenderChild(path,hotel,quick,archive,out reason,stock,plan,crowd,texture,limit,warmup,materials,destination?.Key));}
            catch(Exception ex){reason=ex.GetBaseException().Message;}
            finally{watch?.Dispose();processorWatch=null;renderWorker=false;quickRunning=false;launchLimit=-1;launchWarmup=false;}
            if(!FinishRenderTask(epoch,path))return;
            ResetRunChoices(result);
            if(result!=2&&RenderBridge.HasDiagnostic(result))MarkDiagnosis(true);
            if(result==0&&watch?.Seen==true)RenderNote(Ui.T("已还原并保存记录 · 本局曾持续掉帧"),ProcessorAdvice(limit),true);
            else if(result==0&&crowd)RenderNote(Ui.T("已还原原版文件"),Ui.T("在「稳定性记录」查看本局骨骼池、线程栈和内存记录。"));
            else if(result==RenderBridge.ScriptFailed)RenderNote(Ui.T("尸潮脚本准备失败"),reason==""?Ui.T("请在「稳定性记录」核对安装或锁定状态。"):reason,true);
            else if(result==10)RenderNote(Ui.T("工坊清单待核对"),Ui.T("未确认全部已启用的工坊条目。本局保留在「稳定性记录」，不参与自动对照。请检查工坊下载与附加内容。"),true);
            else if(result==8)RenderNote(Ui.T("未确认全部增强组件"),Ui.T("临时文件已还原。请检查本局记录和游戏版本。"),true);
            else if(result==9)RenderNote(Ui.T("原版客户端文件发生变化"),Ui.T("本次扩容副本已清理。请检查是否有 Steam 更新，暂时不要启用扩容。"),true);
            else if(result==0&&(stock||plan!=null))RenderNote(Ui.T("本局结束，记录已保存"),Ui.T("打开「稳定性记录」可查看本轮读数和历史。"));
            else if(result==6)RenderNote(Ui.T("本局已结束，稳定性记录未完整保存"),Ui.T("请检查管理器旁的数据目录，原文件保留。"),true);
            else if(result==RenderBridge.RenderWarnings)RenderNote(Ui.T("本局检测到渲染错误"),reason!=""?reason:Ui.T("原版组件已还原。「稳定性记录」中保留了错误次数，本局不参与性能和尸潮对比。"),true);
            else if(result==RenderBridge.StatsIncomplete)RenderNote(Ui.T("本局统计未完整"),reason!=""?reason:Ui.T("原版组件已还原。已保留采样记录，本局不参与性能和尸潮对比。"),true);
            else if(result==7&&plan==null)RenderNote(Ui.T("本局数据待核对"),Ui.T("请在「稳定性记录」查看本局的组件和纹理状态。"),true);
            else if(result==7)RenderNote(Ui.T("本次尸潮未完整结束"),Ui.T("请在「稳定性记录」核对脚本读数。确认已加载战役、处于本地模式且没有其他玩家加入。"),true);
            else if(result==0)RenderNote(quick?Ui.T("已还原并保存旅馆快测记录"):Ui.T("原版组件已还原，整局数据已保存"),Ui.T("打开「性能对比」，可查看最近 30 条整局与片段记录。"));
            else if(result==5)RenderNote(Ui.T("原版组件已还原，性能记录未保存"),Ui.T("可能是运行时间过短、数据不完整或本地记录文件不可写。"),true);
            else if(result==RenderBridge.DumpFound)RenderNote(Ui.T("检测到游戏转储"),reason!=""?reason:Ui.T("游戏退出码为零。请在「稳定性记录」查看异常位置。"),true);
            else if(result==3||result==4)RenderNote(result==3?Ui.T("游戏异常退出，已核对原版组件"):Ui.T("未检测到完整画面提交"),reason!=""?reason:result==3?Ui.T("打开「稳定性记录」，核对最近一次读数和本地崩溃位置。"):Ui.T("请检查窗口模式和本机显卡。"),true);
            else RenderNote(Ui.T("未能完成渲染会话"),reason==""?Ui.T("请检查运行环境和还原提示。"):reason,true);
        }
        async void RestoreRenderer()
        {
            if(!Ready||renderWorker||renderProbe||renderRecover)return;
            var path=data.Root;
            if(!Confirm(Ui.T("还原原版组件"),Ui.T("核对游戏目录内的备份，恢复启动程序和原版渲染，清理本次骨骼池副本、尸潮脚本和读数。其他文件会保留。继续吗？")))return;
            renderRecover=true;int epoch=BeginRenderTask();RenderButtons(false,false,false);
            Exception error=null;
            try{await Task.Run(()=>Journal.Exclusive(path,()=>new RenderBridge(path).Restore()));}
            catch(Exception ex){error=ex.GetBaseException();}
            finally{renderRecover=false;}
            if(!FinishRenderTask(epoch,path))return;
            if(error!=null){RenderNote(Ui.T("未能完成还原"),error.Message,true);Problem(error);}
            else RenderNote(Ui.T("已恢复原版组件"),Ui.T("可以从左下角通过 Steam 启动。"));
        }
        async void ProbeRenderer()
        {
            if(!Ready||renderWorker||renderProbe||renderRecover)return;
            var path=data.Root;
            string archive;
            if(!ResolveBackend(out archive))return;
            renderProbe=true;int epoch=BeginRenderTask();RenderButtons(false,false,false);
            RenderStatus(Ui.T("正在自检"),Ui.T("独立渲染自制图形，并核对 256 MiB 测试纹理。"));
            string report="";Exception error=null;
            try{report=await Task.Run(()=>RenderBridge.RunProbe(path,archive));}
            catch(Exception ex){error=ex.GetBaseException();}
            finally{renderProbe=false;}
            if(!FinishRenderTask(epoch,path))return;
            if(error!=null)RenderNote(Ui.T("渲染自检未通过"),error.Message,true);
            else
            {
                var m=Regex.Match(report,@"RGB different=0/(\d+)");
                var pixels=m.Success?int.Parse(m.Groups[1].Value).ToString("N0")+Ui.T(" 个像素一致"):Ui.T("画面对照通过");
                var delta=Regex.Match(report,@"native minus bridge VA growth=(-?\d+(?:\.\d+)?) MiB");
                double amount;
                string detail=pixels+Ui.T("，256 MiB 测试纹理回读正常。");
                if(delta.Success&&double.TryParse(delta.Groups[1].Value,System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,out amount))
                    detail+=Ui.T("本次测试的 32 位地址占用增量比原生")+(amount>=0?Ui.T("少"):Ui.T("多"))+Ui.T("约 ")+Math.Abs(amount).ToString("N0")+Ui.T(" MiB。");
                RenderNote((archive==null?"Direct3D 9":"Vulkan")+Ui.T(" 渲染自检通过"),detail);
            }
        }
    }
}
