using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Load the finished assembly without using its worker branch. The UI can read the selected
// game directory and run a synthetic graphics probe. This test never starts a game.
internal static class RenderSmoke
{
    static Window window;
    static T Field<T>(string key)where T:class=>window.FindName(key) as T;
    static Button ButtonFor(string key)=>Field<Button>(key);
    static string Label(string key)=>Field<TextBlock>(key).Text;
    static double GetNavEnd()=>ButtonFor("NavAdmins").TranslatePoint(new Point(0,ButtonFor("NavAdmins").ActualHeight),Field<ScrollViewer>("RailScroll")).Y;
    static void Click(string key)
    {
        var button=ButtonFor(key);
        if(!button.IsEnabled)throw new InvalidOperationException(key+" disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
        window.UpdateLayout();
    }
    static T Find<T>(DependencyObject node,string name)where T:FrameworkElement
    {
        var value=node as T;
        if(value!=null&&value.Name==name)return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);++i){
            var next=Find<T>(VisualTreeHelper.GetChild(node,i),name);
            if(next!=null)return next;
        }
        return null;
    }
    static void ShowOffscreen(Window view)
    {
        view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-6000;view.Top=0;
        view.ShowActivated=false;view.ShowInTaskbar=false;view.Show();view.UpdateLayout();
    }
    static void Snapshot(string name,Window view=null)
    {
        view=view??window;
        view.UpdateLayout();
        var visual=(FrameworkElement)view.Content;
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Open(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"),FileMode.CreateNew))encoder.Save(f);
    }
    static void Check(bool value,string title)
    {
        if(!value)throw new Exception(title);
        Console.WriteLine("PASS "+title);
    }
    static void CheckStability(Assembly asm,Type type,object ui,string path)
    {
        const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
        const BindingFlags shared=BindingFlags.Static|BindingFlags.NonPublic;
        Check(ButtonFor("RenderHorde").IsEnabled&&ButtonFor("RenderTrace").IsEnabled,"stability and horde controls available");
        Check(!ButtonFor("Import").IsVisible&&!ButtonFor("NavSettings").IsVisible&&!ButtonFor("NavOutputs").IsVisible&&
            ButtonFor("NavMore").IsVisible,"quiet navigation and no competing import action");
        Click("NavMore");
        Check(ButtonFor("NavOutputs").IsVisible&&ButtonFor("NavSettings").IsVisible,"more management entries discoverable");
        Snapshot("advanced");
        Check(GetNavEnd()<=Field<ScrollViewer>("RailScroll").ActualHeight+1,"expanded navigation fits standard window");
        Click("NavMore");
        Check(!ButtonFor("NavPlugins").IsVisible&&!Field<Border>("RenderRates").IsVisible&&
            !Field<Grid>("RenderPanel").IsVisible&&!ButtonFor("RenderCheck").IsVisible,"idle state has no counters or diagnostics clutter");
        Click("RenderMore");
        Check(ButtonFor("RenderCheck").IsVisible&&ButtonFor("RenderCompare").IsVisible&&
            ButtonFor("RenderTextures").IsVisible&&ButtonFor("RenderInfo").IsVisible,"one click reveals all diagnostics");
        Snapshot("diagnostics");Click("RenderMore");
        var api=Field<ComboBox>("RenderBackend");
        Check(api.Items.Count==3,"three backend choices");
        // Synthetic on/off rows exercise the HD comparison layout only.
        var runType=asm.GetType("L4D2Desk.RenderRun");
        var decoder=runType.GetMethod("Decode",shared);
        var demo=Array.CreateInstance(runType,2);
        const string sampleRow="639000000000000000,0,3,0,0,0,0,3600,30000000,0,0,0,0,2560,1440,0";
        demo.SetValue(decoder.Invoke(null,new object[]{"HD2:3,524288000,108,0,82,70,4739/"+sampleRow}),0);
        demo.SetValue(decoder.Invoke(null,new object[]{sampleRow}),1);
        Check(Field<ComboBox>("RenderPeriod").SelectedIndex==1,"30-second foreground clip is the default");
        var compared=(Window)type.GetMethod("RunDialog",instance).Invoke(ui,new object[]{demo});
        ShowOffscreen(compared);
        Check(Find<TextBlock>(compared,"RunsHint").Text.Contains("按需加载状态不同"),"HD comparison explicitly separates logical release and process metrics");
        Snapshot("hd-comparison-fixture",compared);
        compared.Close();
        var pool=Field<CheckBox>("RenderPool");
        Check(pool.IsVisible&&pool.IsEnabled&&pool.IsChecked==false&&ButtonFor("RenderGuide").IsEnabled&&Label("LaunchLabel").Contains("Steam"),
            "opt in to expansion independently of Steam");
        var hd=Field<CheckBox>("RenderTexture");
        Check(hd.IsVisible&&hd.IsEnabled&&hd.IsChecked==false&&Label("TextureOptionText").Contains("原画质"),
            "HD demand paging is available and opt-in");
        var guide=(Window)type.GetMethod("LaunchGuide",instance).Invoke(ui,null);
        ShowOffscreen(guide);
        Check(Find<Button>(guide,"GuidePick1").IsEnabled&&Find<Button>(guide,"GuidePick2").IsEnabled&&Find<Button>(guide,"GuidePick0")==null,
            "choose Vulkan or native while D3D9 is selected");
        Snapshot("launch-guide",guide);
        guide.Width=730;guide.Height=468;Snapshot("guide-small",guide);
        guide.Close();
        hd.IsChecked=true;hd.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,hd));window.UpdateLayout();
        Check(pool.IsChecked==false&&Label("TextureOptionText").Contains("仅本局")&&Label("TextureOptionState")=="已选",
            "HD can be selected without crowd expansion");
        Snapshot("hd-selected");
        Click("Theme");Snapshot("hd-alternate");Click("Theme");
        window.Width=870;window.Height=553;window.UpdateLayout();
        Check(hd.IsVisible&&hd.ActualWidth>=20&&pool.IsVisible&&pool.ActualWidth>=20,"both options fit a compact window");
        Snapshot("hd-small");
        window.Width=1310;window.Height=842;window.UpdateLayout();
        api.SelectedIndex=1;window.UpdateLayout();
        Check(hd.IsEnabled&&hd.IsChecked==true&&pool.IsChecked==false,"Vulkan keeps HD enabled");
        api.SelectedIndex=0;window.UpdateLayout();
        pool.IsChecked=true;pool.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,pool));window.UpdateLayout();
        Check(Label("RenderOptionText").Contains("4 MiB")&&Label("RenderOptionText").Contains("2 MiB")&&api.SelectedIndex==0,"independent option describes the next run");
        Snapshot("crowd",window);
        var review=type.GetMethod("LaunchReview",instance);
        var confirm=(Window)review.Invoke(ui,new object[]{false,null,false,false,false,true});
        ShowOffscreen(confirm);
        Check(Find<Button>(confirm,"LaunchApprove").IsEnabled&&Find<Button>(confirm,"LaunchCancel").IsCancel&&
            !Find<Button>(confirm,"LaunchApprove").IsDefault,"enhanced launch review requires explicit approval");
        var rate=Find<ComboBox>(confirm,"LaunchFrameLimit");
        Check(rate.SelectedIndex==0&&(int)confirm.Tag==0,"explicit game default, independent of remembered options");
        rate.SelectedIndex=1;confirm.UpdateLayout();
        Check((int)confirm.Tag==60,"per-run 60 FPS selected before launch");
        Snapshot("launch-confirm",confirm);confirm.Close();
        var trial=asm.GetType("L4D2Desk.HordePlan").GetMethod("Decode",shared).Invoke(null,new object[]{"horde-3-780-0"});
        confirm=(Window)review.Invoke(ui,new object[]{false,trial,false,false,true,true});
        ShowOffscreen(confirm);Snapshot("trial-confirm",confirm);confirm.Close();
        pool.IsChecked=false;pool.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,pool));window.UpdateLayout();
        Click("RenderMore");api.SelectedIndex=2;window.UpdateLayout();
        Check(Label("RenderPlayLabel")=="启动原版对照"&&Label("RenderHeading")=="原版对照"&&!ButtonFor("RenderCheck").IsVisible&&
            !Field<Border>("RenderRates").IsVisible&&Label("RenderHostLabel").Contains("原版"),"native route has no bridge probe");
        Check(!hd.IsEnabled&&hd.IsChecked==false&&Label("TextureOptionState")=="不可用","native clears HD");
        Snapshot("native");
        api.SelectedIndex=0;window.UpdateLayout();
        Check(Label("RenderPlayLabel")=="管理器启动"&&ButtonFor("RenderCheck").IsVisible,"bridge controls restored");Click("RenderMore");
        var panel=(Window)type.GetMethod("HordeDialog",instance).Invoke(ui,null);
        ShowOffscreen(panel);
        var caps=Find<ComboBox>(panel,"HordeCap");
        var totals=Find<ComboBox>(panel,"HordeGoal");
        var next=Find<Button>(panel,"HordeContinue");
        var maps=Find<ComboBox>(panel,"HordeCampaign");
        Check(!maps.IsVisible&&next.IsEnabled,"practice only offers a fixed, available location");
        Check(caps.Items.Count==5&&caps.SelectedIndex==1&&totals.IsVisible&&totals.SelectedIndex==0&&totals.Items.Count==4,"balanced practice defaults");
        Snapshot("waves",panel);
        Action<int> chooseMode=mode=>{
            var button=Find<Button>(panel,"HordeMode"+mode);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));panel.UpdateLayout();
        };
        totals.SelectedIndex=3;caps.SelectedIndex=2;chooseMode(3);
        Check(!totals.IsVisible&&next.Content.ToString().Contains("压测"),"no irrelevant practice goal in stress test");
        Snapshot("steps",panel);
        caps.SelectedIndex=4;panel.UpdateLayout();
        Check(Find<TextBlock>(panel,"HordeTip").Text.Contains("4 MiB")&&Find<TextBlock>(panel,"HordeStatement").Text.Contains("42")&&
            caps.SelectedItem.ToString().Contains("780")&&next.IsEnabled,"dense trial discloses automatic expansion");
        Snapshot("dense",panel);
        caps.SelectedIndex=3;panel.UpdateLayout();
        Check(Find<TextBlock>(panel,"HordeTip").Text.Contains("4 MiB")&&caps.SelectedItem.ToString().Contains("720"),"both high presets use verified capacity");
        chooseMode(1);caps.SelectedIndex=0;panel.UpdateLayout();
        Check(!totals.IsVisible&&!next.Content.ToString().Contains("压测"),"guard launch");
        Check(maps.IsVisible&&maps.Items.Count>=1&&maps.Items.Count<=14&&maps.SelectedItem.ToString().Contains("高速公路"),"only installed guard starts with highway selected");
        Console.WriteLine("Local campaign starts "+maps.Items.Count);
        maps.SelectedIndex=maps.Items.Count-1;panel.UpdateLayout();
        Check(next.IsEnabled&&maps.SelectedIndex==maps.Items.Count-1,"alternative campaign start is selectable");
        Snapshot("guard",panel);
        var chosen=maps.SelectedItem;
        chooseMode(3);Check(!maps.IsVisible&&next.IsEnabled,"guard map cannot override the benchmark");
        chooseMode(1);Check(maps.IsVisible&&maps.SelectedItem==chosen,"guard selection retained");
        chooseMode(2);
        Check(!maps.IsVisible&&totals.IsVisible&&totals.SelectedIndex==3,"practice selection survives mode switching");
        panel.Width=726;panel.Height=465;Snapshot("waves-small",panel);
        Check(next.IsVisible&&next.ActualWidth>=120&&next.TranslatePoint(new Point(0,next.ActualHeight),panel).Y<=panel.ActualHeight,"small control footer reachable");
        panel.Close();
        var bookType=asm.GetType("L4D2Desk.FlightBook");
        var book=Activator.CreateInstance(bookType,instance,null,new object[]{path},null);
        var listArgs=new object[]{""};
        var all=(Array)bookType.GetMethod("List",instance).Invoke(book,listArgs);
        var crashType=asm.GetType("L4D2Desk.CrashStamp");
        var crashes=(Array)crashType.GetMethod("Recent",shared).Invoke(null,new object[]{path});
        var flightType=asm.GetType("L4D2Desk.Flight");
        Check(all.Length>0&&listArgs[0].ToString()=="","load recorded sessions from isolated app data");
        Console.WriteLine("sessions "+all.Length+" dumps "+crashes.Length);
        foreach(object crash in crashes)
            Console.WriteLine("Stamp "+crashType.GetProperty("Display",instance).GetValue(crash)+" PID "+crashType.GetField("Pid",instance).GetValue(crash));
        Func<Array,Array,Window> trace=(rows,stamps)=>(Window)type.GetMethod("TraceDialog",instance).Invoke(ui,new object[]{rows,stamps,""});
        panel=trace(Array.CreateInstance(flightType,0),Array.CreateInstance(crashType,0));
        ShowOffscreen(panel);
        Check(!Find<Button>(panel,"TraceExport").IsEnabled,"no empty exports");
        Snapshot("trace-empty",panel);panel.Close();
        panel=trace(Array.CreateInstance(flightType,0),crashes);
        ShowOffscreen(panel);Snapshot("trace-old",panel);panel.Close();
        panel=trace(all,crashes);ShowOffscreen(panel);
        var select=Find<ComboBox>(panel,"TraceSession");
        var axis=Find<ComboBox>(panel,"TraceMeasure");
        var graph=Find<Canvas>(panel,"TracePlot");
        Check(select.Items.Count==all.Length&&axis.Items.Count>=10&&graph.ActualWidth>300&&Find<Button>(panel,"TraceExport").IsEnabled,"session selection, plot and CSV");
        if(crashes.Length>0)Check(Find<ComboBox>(panel,"TraceDump").Items.Count==crashes.Length&&Find<TextBlock>(panel,"TraceRepeats").Text.Contains("异常码"),"inspect real dump metadata");
        if(crashes.Length>0)
        {
            var dump=Find<ComboBox>(panel,"TraceDump");
            var caption=Find<TextBlock>(panel,"TraceDumpLabel");
            var help=Find<TextBlock>(panel,"TraceRepeats");
            int original=dump.SelectedIndex;
            Check(caption.Text.Contains("所选记录"),"label explains whether the selected crash belongs to this run");
            for(int i=0;i<crashes.Length;i++)
            {
                dump.SelectedIndex=i;
                var c=crashes.GetValue(i);
                if((bool)crashType.GetProperty("StackOverflow",instance).GetValue(c))
                    Check(help.Text.Contains("线程栈")&&!help.Text.Contains("骨骼池耗尽"),"stack overflow has separate guidance");
                if((bool)crashType.GetProperty("CrowdSignature",instance).GetValue(c))
                    Check(help.Text.Contains("骨骼池耗尽"),"known client null read retains guidance");
            }
            dump.SelectedIndex=original;
        }
        Snapshot("trace",panel);
        var trend=Find<CheckBox>(panel,"TraceLong");
        if(trend.IsEnabled)
        {
            trend.IsChecked=true;
            trend.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,trend));panel.UpdateLayout();
            Check(axis.Items.Count==5&&Find<Button>(panel,"TraceExport").Content.ToString().Contains("趋势"),"whole-run resource controls and export");
            for(int i=0;i<5;i++){
                axis.SelectedIndex=i;panel.UpdateLayout();
                Check(graph.Children.Count>0,"trend axis "+i);
                if(i==3)Snapshot("resource-history",panel);
            }
            var columns=(string[])flightType.GetField("TrendColumns",shared).GetValue(null);
            var trendRaw=(System.Collections.Generic.IEnumerable<string[]>)flightType.GetMethod("ExportTrend",instance).Invoke(all.GetValue(0),null);
            var values=new System.Collections.Generic.List<string[]>{columns};values.AddRange(trendRaw);
            var trendCsv=(string)asm.GetType("L4D2Desk.Inventory").GetMethod("Export",shared).Invoke(null,
                new object[]{path,"整局资源趋势",values,System.Threading.CancellationToken.None});
            Check(File.ReadAllLines(trendCsv,Encoding.UTF8).Length==values.Count&&columns.Length==9&&values.Count>1,"trend CSV created from real data");
            trend.IsChecked=false;
            trend.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,trend));panel.UpdateLayout();
            Check(axis.Items.Count==10,"return to last 90 seconds");
        }
        for(int i=0;i<select.Items.Count;++i){
            select.SelectedIndex=i;panel.UpdateLayout();
            Console.WriteLine("Session "+select.SelectedItem+" "+Find<TextBlock>(panel,"TraceSummary").Text);
            for(int j=0;j<axis.Items.Count;j++){
                axis.SelectedIndex=j;panel.UpdateLayout();
                if(graph.Children.Count==0)throw new Exception("no plot or empty message");
                if(j==3&&select.SelectedItem.ToString().Contains("原版"))
                    Check(graph.Children[0] is TextBlock,"stock missing frame data is explicit");
                if(j==3&&select.SelectedItem.ToString().Contains("64 位")&&i==0)Snapshot("trace-frame",panel);
            }
        }
        Check(true,"all graphs render across recorded runs");
        var csvFields=(string[])flightType.GetField("ExportColumns",shared).GetValue(null);
        var rawRows=(System.Collections.Generic.IEnumerable<string[]>)flightType.GetMethod("ExportRows",instance)
            .Invoke(all.GetValue(0),new object[]{false});
        var cells=new System.Collections.Generic.List<string[]>{csvFields};cells.AddRange(rawRows);
        string csv=(string)asm.GetType("L4D2Desk.Inventory").GetMethod("Export",shared).Invoke(null,
            new object[]{path,"稳定性时间线",cells,System.Threading.CancellationToken.None});
        var dumped=File.ReadAllLines(csv,Encoding.UTF8);
        Check(csv.StartsWith(AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)&&
            dumped.Length>1&&dumped.Length<=91&&dumped.Length==cells.Count&&dumped[0].Contains("游戏已用地址_字节")&&
            !File.ReadAllText(csv).Contains(path)&&csvFields.Length==26,"real CSV exporter, local scope and bounded rows");
        select.SelectedIndex=0;axis.SelectedIndex=0;panel.UpdateLayout();Snapshot("address",panel);
        panel.Width=727;panel.Height=467;Snapshot("trace-small",panel);
        Check(Find<Button>(panel,"TraceClose").IsVisible,"small trace footer reachable");
        panel.Close();
        // Resizing with a live chart used to give the *previous* polygon height to
        // the ScrollViewer. The buttons were then pushed below the viewport.
        var sampleType=asm.GetType("L4D2Desk.RenderSample");
        var replay=Activator.CreateInstance(sampleType,true);
        var example=all.GetValue(0);
        sampleType.GetField("Game",instance).SetValue(replay,73);
        sampleType.GetField("Host",instance).SetValue(replay,74);
        sampleType.GetField("HasAddress",instance).SetValue(replay,true);
        sampleType.GetField("Used",instance).SetValue(replay,1379901440L);
        var statsType=asm.GetType("L4D2Desk.WarmupStatus");
        var currentWarmup=Activator.CreateInstance(statsType,true);
        statsType.GetField("Images",instance).SetValue(currentWarmup,23L);
        statsType.GetField("Buffers",instance).SetValue(currentWarmup,44L);
        statsType.GetField("Programs",instance).SetValue(currentWarmup,317L);
        sampleType.GetField("Warmup",instance).SetValue(replay,currentWarmup);
        var showHints=type.GetMethod("DrawRender",instance);
        showHints.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderIntro").Contains("23")&&Label("RenderIntro").Contains("44")&&Label("RenderIntro").Contains("317"),
            "live scene prep reports both request counters and actual shader reuses");
        statsType.GetField("Redraws",instance).SetValue(currentWarmup,773L);
        statsType.GetField("PeakMiB",instance).SetValue(currentWarmup,1780);
        statsType.GetField("Copies",instance).SetValue(currentWarmup,1);
        showHints.Invoke(ui,new object[]{replay});window.UpdateLayout();
        var reused=(TextBlock)window.FindName("RenderIntro");
        Check(reused.Text.Contains("773")&&reused.ToolTip.ToString().Contains("317")&&
            reused.ToolTip.ToString().Contains("MiB"),"redraws, shaders and logical texture size are distinguishable");
        statsType.GetField("Mode",instance).SetValue(currentWarmup,1);
        showHints.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderIntro").Contains("自动停止"),"warmup safety stop is visible");
        sampleType.GetField("Warmup",instance).SetValue(replay,null);
        sampleType.GetField("MaxFree",instance).SetValue(replay,1812604928L);
        sampleType.GetField("Plan",instance).SetValue(replay,flightType.GetField("Plan",instance).GetValue(example));
        sampleType.GetField("Horde",instance).SetValue(replay,flightType.GetField("Pulse",instance).GetValue(example));
        var draw=type.GetMethod("DrawRender",instance);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Field<Border>("LabStrip").IsVisible&&Field<Grid>("RenderPanel").IsVisible&&!Field<StackPanel>("RenderChoices").IsVisible,"live only counters");
        sampleType.GetField("Pool",instance).SetValue(replay,2);
        sampleType.GetField("Stack",instance).SetValue(replay,1);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderPoolLive").Contains("待确认"),"live checkbox never fakes stack confirmation");
        sampleType.GetField("Stack",instance).SetValue(replay,2);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderPoolLive").Contains("2 MiB"),"confirmed stack badge");
        sampleType.GetField("Pool",instance).SetValue(replay,0);sampleType.GetField("Stack",instance).SetValue(replay,0);
        Check(Label("RenderHeading")=="64 位 D3D9"&&!api.IsVisible&&!Field<StackPanel>("RenderChoices").IsVisible,"running game hides next launch choices");
        sampleType.GetField("Vulkan",instance).SetValue(replay,true);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderHeading")=="64 位 Vulkan"&&Label("RenderApiName").Contains("Vulkan"),"live Vulkan overrides default D3D9");
        sampleType.GetField("Host",instance).SetValue(replay,0);
        sampleType.GetField("StockLab",instance).SetValue(replay,true);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderHeading")=="原版对照"&&Label("RenderHostLabel").Contains("原版")&&
            !Field<StackPanel>("RenderStats").IsVisible&&!ButtonFor("LabSwitch").IsVisible,"stock lab overrides default renderer");
        sampleType.GetField("StockLab",instance).SetValue(replay,false);
        sampleType.GetField("Standalone",instance).SetValue(replay,true);
        sampleType.GetField("Plan",instance).SetValue(replay,null);
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        Check(Label("RenderApiName")=="未检测"&&!Field<Border>("RenderRates").IsVisible&&
            !Label("RenderHost").Contains(".exe"),"external game does not claim an API or renderer");
        sampleType.GetField("Standalone",instance).SetValue(replay,false);
        sampleType.GetField("Host",instance).SetValue(replay,74);
        sampleType.GetField("Plan",instance).SetValue(replay,flightType.GetField("Plan",instance).GetValue(example));
        draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        window.Width=870;window.Height=553;window.UpdateLayout();
        var foot=Field<Border>("RenderSummary");
        Check(foot.TranslatePoint(new Point(0,foot.ActualHeight),Field<Grid>("RenderPage")).Y<=Field<Grid>("RenderPage").ActualHeight+1,"resized chart does not push summary out of view");
        var textureField=sampleType.GetField("Texture",instance);
        var texture=Activator.CreateInstance(textureField.FieldType);
        textureField.FieldType.GetField("Mode",instance).SetValue(texture,3);
        textureField.FieldType.GetField("Peak",instance).SetValue(texture,520093696L);
        textureField.FieldType.GetField("Current",instance).SetValue(texture,520093696L);
        textureField.FieldType.GetField("Restored",instance).SetValue(texture,11L);
        textureField.SetValue(replay,texture);
        window.Width=860;window.Height=550;draw.Invoke(ui,new object[]{replay});window.UpdateLayout();
        var intro=Field<TextBlock>("RenderIntro");
        Check(intro.IsVisible&&intro.Text.Contains("496 MiB")&&intro.Text.Contains("恢复 11 次")&&intro.ActualHeight<=22,
            "minimum height retains a single line for the HD counters");
        Check(foot.TranslatePoint(new Point(0,foot.ActualHeight),Field<Grid>("RenderPage")).Y<=Field<Grid>("RenderPage").ActualHeight+1,
            "minimum height retains the summary with HD and horde controls");
        window.Width=1310;window.Height=842;window.UpdateLayout();
        type.GetMethod("ClearPlot",instance).Invoke(ui,null);
        draw.Invoke(ui,new[]{Activator.CreateInstance(sampleType,true)});window.UpdateLayout();
        Check(api.IsVisible&&Field<StackPanel>("RenderChoices").IsVisible&&Label("RenderHeading")=="本地游戏"&&!Field<Grid>("RenderPanel").IsVisible&&
            Label("RenderApiName")=="Direct3D 9","next launch selections restored after exit");

    }
    static void LiveFixture(Assembly asm,Type type,object ui,bool en)
    {
        // Use the existing visual tree with made-up process identifiers.
        // No session, discovery, foreground switch, storage or renderer.
        const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
        const BindingFlags shared=BindingFlags.Static|BindingFlags.NonPublic;
        Field<Grid>("LibraryPage").Visibility=Visibility.Collapsed;
        Field<Grid>("RenderPage").Visibility=Visibility.Visible;
        Field<Grid>("RenderPage").IsEnabled=true;
        type.GetField("page",instance).SetValue(ui,"Render");
        type.GetMethod("Highlight",instance).Invoke(ui,null);
        window.UpdateLayout();
        var api=Field<ComboBox>("RenderBackend");
        api.SelectedIndex=1;
        var packages=type.GetMethod("ArchiveControls",instance);
        packages.Invoke(ui,new object[]{true,null});
        var status=type.GetMethod("RenderStatus",instance);
        type.GetMethod("ArchiveStatus",instance).Invoke(ui,new object[]{null});
        Check(Label("RenderDetail").Contains("dxvk-3.2.1.tar.gz")&&
            Label("RenderState").Contains("DXVK")&&ButtonFor("RenderRelease").IsVisible,"missing DXVK is actionable");
        Snapshot("optional-package");
        packages.Invoke(ui,new object[]{false,null});
        var t=asm.GetType("L4D2Desk.RenderSample");
        var sample=Activator.CreateInstance(t,true);
        Action<string,object> set=(name,value)=>t.GetField(name,instance).SetValue(sample,value);
        set("Game",int.MaxValue);set("Host",int.MaxValue-1);set("HasAddress",true);
        set("Vulkan",true);set("Used",1379901440L);set("MaxFree",1812604928L);
        set("Frames",3001L);set("HostPrivate",4146696256L);
        set("Resources",5521L);set("Created",17550L);
        var fps=asm.GetType("L4D2Desk.FrameSample").GetMethod("Parse",shared).Invoke(null,new object[]{
            "perf n=300 fps10=600 low10=486 us=16667 p99=19620 sync=443 swap=103 batches10=112 saved=50000 uploads=100\n",null});
        var counters=asm.GetType("L4D2Desk.FrameTotals").GetMethod("Parse",shared).Invoke(null,new object[]{
            "session frames=3000 us=50000000 wait=2000000 syncs=33000 slow=1460 stalls=5 size=2560x1440 changes=0\n"});
        Check(fps!=null&&counters!=null,"fixture counters decoded");
        set("Performance",fps);set("Total",counters);
        var draw=type.GetMethod("DrawRender",instance);
        draw.Invoke(ui,new object[]{sample});
        status.Invoke(ui,new object[]{"Vulkan","2560 × 1440",false});
        window.UpdateLayout();
        var button=ButtonFor("RenderCapture");
        Snapshot("live-fixture");
        Check(button.IsVisible&&button.IsEnabled&&Field<ComboBox>("RenderPeriod").IsVisible&&
            Label("RenderFps")=="60"&&!ButtonFor("RenderStart").IsVisible,"running game offers a timed foreground capture");

        window.Width=980;window.Height=674;window.UpdateLayout();
        var mark=type.GetMethod("MarkRun",instance);
        mark.Invoke(ui,null);
        type.GetMethod("CaptureNotice",instance).Invoke(ui,null);
        window.UpdateLayout();
        Check(button.IsEnabled&&!Field<ComboBox>("RenderPeriod").IsVisible&&
            Label("RenderState").Contains(en?"focus":"前台"),"visible instructions to switch to the game");
        Snapshot("waiting-small");
        mark.Invoke(ui,null);window.UpdateLayout();
        Check(Field<ComboBox>("RenderPeriod").IsVisible,"cancel returns to period selection");
        var hint=type.GetMethod("ProcessorAdvice",shared).Invoke(null,new object[]{120});
        status.Invoke(ui,new object[]{"Vulkan",hint,true});
        window.UpdateLayout();Snapshot("hint-small");
        Check(Label("RenderDetail").Contains("60 FPS"),"power hint offers lower cap");
        var steady=(string)type.GetMethod("ProcessorAdvice",shared).Invoke(null,new object[]{60});
        Check(!steady.Contains("60 FPS"),"no duplicate 60 FPS suggestion at that cap");
        var shortcut=ButtonFor("RenderClip");
        Check(!shortcut.IsVisible,"no shortcut before saving");
        var result=asm.GetType("L4D2Desk.RenderRun");
        var saved=result.GetMethod("Decode",shared).Invoke(null,new object[]{
            "639000000000000000,1,2,1471873024,1906214912,1367344128,21,1791,30000000,2104112,38644,840,7,2560,1440,0"});
        result.GetField("Capture",instance).SetValue(saved,2);
        type.GetMethod("DisplayClip",instance).Invoke(ui,new object[]{saved});
        type.GetMethod("ClipStatus",instance).Invoke(ui,null);
        window.UpdateLayout();
        Check(shortcut.IsVisible&&shortcut.Content.ToString().Contains(en?"View clip":"查看片段")&&
            Label("RenderDetail").Contains("59")&&Label("RenderDetail").Contains("7 / ")&&
            Label("RenderState").Contains(en?"Focused clip":"前台片段"),"last clip summary and shortcut");
        Check(Label("Status").Contains(en?"View clip":"查看片段"),"footer links to the saved capture");
        Snapshot("saved-small");
        mark.Invoke(ui,null);window.UpdateLayout();Check(!shortcut.IsVisible,"do not show a previous result while capturing");
        mark.Invoke(ui,null);window.UpdateLayout();Check(shortcut.IsVisible,"cancelling a new capture keeps the saved clip");
        draw.Invoke(ui,new object[]{Activator.CreateInstance(t,true)});window.UpdateLayout();
        type.GetMethod("RenderButtons",instance).Invoke(ui,new object[]{true,true,false,"dxvk-3.2.1.tar.gz"});
        packages.Invoke(ui,new object[]{true,"dxvk-3.2.1.tar.gz"});
        type.GetMethod("ClipShortcut",instance).Invoke(ui,null);
        status.Invoke(ui,new object[]{en?"Stock files restored":"原版组件已还原",en?"Session saved":"整局数据已保存",false});
        type.GetMethod("Tell",instance).Invoke(ui,new object[]{en?"Stock files restored":"原版组件已还原"});
        window.UpdateLayout();
        Check(shortcut.IsVisible&&ButtonFor("RenderPackage").IsVisible,"keep the last clip when the Vulkan launch controls return");
        Snapshot("saved-exit");
        ButtonFor("RenderRecover").Visibility=Visibility.Visible;
        type.GetMethod("ClipShortcut",instance).Invoke(ui,null);
        Check(!shortcut.IsVisible,"prioritize an outstanding restore over a capture shortcut");
        ButtonFor("RenderRecover").Visibility=Visibility.Collapsed;
        type.GetMethod("ClearPlot",instance).Invoke(ui,null);window.UpdateLayout();
        Check(!shortcut.IsVisible&&shortcut.ToolTip==null,"reset clears the clip on game or path changes");
    }

    // Exercise the two release languages without discovering Steam, opening
    // game files, launching a worker or starting application polling.
    static void Dialogs(Assembly asm,Type type,object ui,bool en)
    {
        const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
        const BindingFlags shared=BindingFlags.Static|BindingFlags.NonPublic;
        var markButton=type.GetMethod("MarkDiagnosis",instance);
        var traceButton=ButtonFor("RenderTrace");
        markButton.Invoke(ui,new object[]{true});
        Check(traceButton.ReadLocalValue(Control.ForegroundProperty)!=DependencyProperty.UnsetValue&&
            traceButton.Foreground==traceButton.FindResource("Accent"),"highlight the existing log button after an incident");
        markButton.Invoke(ui,new object[]{false});
        Check(traceButton.ReadLocalValue(Control.ForegroundProperty)==DependencyProperty.UnsetValue,
            "clear the diagnosis marker without changing the button style");
        // Synthetic rows keep UI verification independent of personal sessions and dumps.
        var flightType=asm.GetType("L4D2Desk.Flight");
        var crashType=asm.GetType("L4D2Desk.CrashStamp");
        var evidenceType=asm.GetType("L4D2Desk.ExitEvidence");
        var sessions=Array.CreateInstance(flightType,4);
        var localDumps=Array.CreateInstance(crashType,1);
        var empty=Array.CreateInstance(crashType,0);
        Action<object,string,object> set=(obj,key,value)=>obj.GetType().GetField(key,instance).SetValue(obj,value);
        var when=new DateTime(2026,12,31,12,0,0,DateTimeKind.Utc);
        for(int i=0;i<sessions.Length;i++)
        {
            var row=Activator.CreateInstance(flightType,true);
            set(row,"Pid",371+i);set(row,"Backend",1);set(row,"Finished",true);set(row,"Restored",true);
            set(row,"Start",when.AddMinutes(-10-i));set(row,"End",when.AddMinutes(-i));
            if(i==0)
            {
                set(row,"Exit",unchecked((int)0xC0000005));
                var d=Activator.CreateInstance(crashType,true);
                set(d,"Utc",when);set(d,"Pid",371);set(d,"Module","client.dll");set(d,"Code",0xC0000005u);
                set(d,"Offset",0x35FE1Cu);set(d,"Access",0);set(d,"NullRead",true);
                var evidence=Activator.CreateInstance(evidenceType,true);set(evidence,"Dump",d);set(row,"Evidence",evidence);
                localDumps.SetValue(d,0);
            }
            else if(i==2)set(row,"Exit",unchecked((int)0xC0000017));
            else if(i==3)
            {
                var e=Activator.CreateInstance(evidenceType,true);
                set(e,"Fault",Enum.Parse(evidenceType.GetField("Fault",instance).FieldType,"Timeout"));
                set(e,"Detail",258u);set(row,"Evidence",e);
            }
            sessions.SetValue(row,i);
        }
        var trace=(Window)type.GetMethod("TraceDialog",instance).Invoke(ui,new object[]{sessions,empty,""});
        ShowOffscreen(trace);
        var action=Find<Button>(trace,"TraceCopy");
        Check(action.IsVisible&&action.Content.ToString()==(en?"Copy diagnosis":"复制诊断")&&
            Find<TextBlock>(trace,"TraceClues").Text.Contains("client.dll + 0x35FE1C")&&
            Find<TextBlock>(trace,"TraceAdvice").Text.Contains(en?"pool":"骨骼池"),"stored crash card without original dump");
        Snapshot("exit-diagnosis",trace);
        var choices=Find<ComboBox>(trace,"TraceSession");
        choices.SelectedIndex=1;trace.UpdateLayout();
        Check(!action.IsVisible&&Find<TextBlock>(trace,"TraceClues").Text=="","clear prior diagnosis on clean session");
        choices.SelectedIndex=2;trace.UpdateLayout();
        Check(action.IsVisible&&Find<TextBlock>(trace,"TraceClues").Text.Contains("0xC0000017")&&
            Find<TextBlock>(trace,"TraceCause").Text.Contains(en?"Memory allocation":"内存分配失败"),"exit-code fallback without minidump");
        choices.SelectedIndex=3;trace.UpdateLayout();
        Check(action.IsVisible&&Find<TextBlock>(trace,"TraceClues").Text.Contains(en?"Renderer response timed out":"等待渲染器响应超时")&&
            !Find<TextBlock>(trace,"TraceClues").Text.Contains("0xC0000017"),"renderer timeout does not reuse a previous game exit");
        choices.SelectedIndex=0;trace.Width=724;trace.Height=464;trace.UpdateLayout();
        Check(action.IsVisible&&Find<Button>(trace,"TraceClose").IsVisible,"small crash view keeps its controls");
        Snapshot("exit-compact",trace);trace.Close();
        var standalone=(Window)type.GetMethod("TraceDialog",instance).Invoke(ui,new object[]{Array.CreateInstance(flightType,0),localDumps,""});
        ShowOffscreen(standalone);
        var copyFile=Find<Button>(standalone,"TraceCopyDump");
        Check(copyFile.IsVisible&&copyFile.Content.ToString()==(en?"Copy dump summary":"复制转储摘要")&&
            Find<TextBlock>(standalone,"TraceRepeats").Text.Contains("0xC0000005"),"game dump without a monitored session");
        Check(Find<TextBlock>(standalone,"TraceRepeats").Text.Contains(en?"locally. Matches":"摘要。与密集"),
            "standalone summary and suggestion use locale spacing");
        Snapshot("exit-standalone",standalone);standalone.Close();
        var archives=type.GetMethod("ArchiveControls",instance);
        var page=ButtonFor("RenderRelease");var picker=ButtonFor("RenderPackage");
        archives.Invoke(ui,new object[]{true,null});
        Check(page.Visibility==Visibility.Visible&&page.Content.ToString().Contains(en?"Official release":"官方发布页")&&
            picker.Content.ToString().Contains(en?"Select package":"选择组件包"),"missing Vulkan archive offers an explicit upstream link");
        archives.Invoke(ui,new object[]{true,"test.tar.gz"});
        Check(page.Visibility==Visibility.Collapsed&&picker.Visibility==Visibility.Visible,"located package needs no extra button");
        archives.Invoke(ui,new object[]{false,null});
        Check(picker.Visibility==Visibility.Collapsed&&page.Visibility==Visibility.Collapsed,"no DXVK actions for other backends");
        var period=Field<ComboBox>("RenderPeriod");
        Check(period.SelectedIndex==1&&period.SelectedItem.ToString()==(en?"30 seconds":"定时 30 秒"),
            "localized foreground clip by default");
        var review=type.GetMethod("LaunchReview",instance);
        var cap=(Window)review.Invoke(ui,new object[]{false,null,false,false,true,false});
        ShowOffscreen(cap);
        var drop=Find<ComboBox>(cap,"LaunchFrameLimit");
        var play=Find<Button>(cap,"LaunchApprove");
        Check(drop!=null&&drop.SelectedIndex==0&&(int)cap.Tag==0&&
            drop.SelectedItem.ToString()==(en?"Game setting":"跟随游戏"),"localized game default");
        Check(play.IsEnabled&&!play.IsDefault&&Find<Button>(cap,"LaunchCancel").IsCancel,
            "never auto-confirm a launch");
        Check(Find<CheckBox>(cap,"LaunchWarmup")==null,"Vulkan has no extra texture warmup");
        Check(Find<CheckBox>(cap,"LaunchMaterials")?.IsChecked==true,"Vulkan enables lookup by default");
        Snapshot("confirm-default",cap);
        drop.SelectedIndex=-1;
        Check(!play.IsEnabled,"missing cap disables approval");
        int[] available={0,60,90,120,144,165};
        Check(drop.Items.Count==available.Length,"only reviewed caps");
        for(int i=0;i<available.Length;i++){
            drop.SelectedIndex=i;
            Check(play.IsEnabled&&(int)cap.Tag==available[i],"selection "+i);
        }
        drop.SelectedIndex=1;cap.SizeToContent=SizeToContent.Manual;cap.Width=510;cap.Height=412;
        Snapshot("confirm-small",cap);
        Check(drop.ActualWidth>=120&&play.IsVisible,"selector and launch action fit");
        cap.Close();
        var hdToggle=Field<CheckBox>("RenderTexture");
        var initialHd=hdToggle.IsChecked;
        hdToggle.IsChecked=false;
        Func<bool,Window> nativeReview=stock=>(Window)review.Invoke(ui,new object[]{stock,null,false,false,false,false});
        var native=nativeReview(false);
        var lookup=LogicalTreeHelper.FindLogicalNode(native,"LaunchMaterials") as CheckBox;
        Check(lookup?.IsChecked==true,"D3D9 enables lookup");
        lookup.IsChecked=false;
        var idle=LogicalTreeHelper.FindLogicalNode(native,"LaunchWarmup") as CheckBox;
        Check(idle!=null&&idle.IsChecked==false,"native warmup is opt-in and reachable before confirmation");
        ShowOffscreen(native);
        Check(System.Windows.Automation.AutomationProperties.GetName(idle).Contains(en?"Scene warmup":"场景预热")&&
            System.Windows.Automation.AutomationProperties.GetHelpText(idle).Contains(en?"video memory":"显存"),
            "localized warmup and memory hint");
        Check(System.Windows.Automation.AutomationProperties.GetName(lookup).Contains(en?"Material lookup":"材质查找优化")&&
            System.Windows.Automation.AutomationProperties.GetHelpText(lookup).Contains("addons")&&
            System.Windows.Automation.AutomationProperties.GetHelpText(lookup).Contains(en?"exit":"退出"),
            "localized lookup scope and removal hint");
        Check(lookup.ActualWidth>=330&&lookup.ActualHeight>=30&&lookup.IsVisible,"lookup row visible and selectable");
        Check(idle.ActualWidth>=330&&idle.ActualHeight>=30&&idle.IsVisible,"warmup row fits");
        Snapshot("confirm-warmup",native);
        idle.IsChecked=true;
        native.Width=510;native.SizeToContent=SizeToContent.Manual;native.Height=480;
        Snapshot("confirm-warmup-small",native);
        var detail=Find<TextBlock>(idle,"LaunchWarmDetail");
        Check(detail!=null&&detail.TextWrapping==TextWrapping.Wrap&&
            detail.TranslatePoint(new Point(detail.ActualWidth,0),idle).X<=idle.ActualWidth+1&&
            (!en||detail.ActualHeight>=35),"the memory warning wraps inside a narrow confirmation");
        native.Close();
        var next=nativeReview(false);
        Check(((CheckBox)LogicalTreeHelper.FindLogicalNode(next,"LaunchMaterials")).IsChecked==true,"lookup opt-out is per launch");
        Check(((CheckBox)LogicalTreeHelper.FindLogicalNode(next,"LaunchWarmup")).IsChecked==false,
            "warmup only applies to one launch");
        next.Close();
        var stockReview=nativeReview(true);
        Check(LogicalTreeHelper.FindLogicalNode(stockReview,"LaunchMaterials")==null,"stock has no lookup");
        Check(LogicalTreeHelper.FindLogicalNode(stockReview,"LaunchWarmup")==null,"stock has no warmup");
        stockReview.Close();
        hdToggle.IsChecked=true;
        var onDemand=nativeReview(false);
        Check(LogicalTreeHelper.FindLogicalNode(onDemand,"LaunchWarmup")==null,"no simultaneous on-demand paging and warmup");
        ShowOffscreen(onDemand);
        var unavailable=Find<TextBlock>(onDemand,"WarmupUnavailable");
        Check(unavailable!=null&&unavailable.Text.Contains(en?"Scene warmup":"场景预热")&&
            unavailable.Text.Contains(en?"HD textures":"高清纹理"),"explain how to switch to warmup");
        Snapshot("confirm-hd-instead-of-warmup",onDemand);
        onDemand.Close();
        var hdVk=(Window)review.Invoke(ui,new object[]{false,null,false,false,true,false});
        Check(LogicalTreeHelper.FindLogicalNode(hdVk,"WarmupUnavailable")==null&&
            LogicalTreeHelper.FindLogicalNode(hdVk,"LaunchWarmup")==null,"no misleading warmup instructions for Vulkan");
        hdVk.Close();
        hdToggle.IsChecked=initialHd;
        var plan=asm.GetType("L4D2Desk.HordePlan").GetMethod("Decode",shared).Invoke(null,new object[]{"horde-3-780-0"});
        var trial=(Window)review.Invoke(ui,new object[]{false,plan,false,false,false,true});
        ShowOffscreen(trial);
        Check(Find<ComboBox>(trial,"LaunchFrameLimit")==null,"no cap selector for a scripted horde");
        trial.Close();
        var run=asm.GetType("L4D2Desk.RenderRun");
        var parse=run.GetMethod("Decode",shared);
        var history=Array.CreateInstance(run,4);
        for(int i=0;i<history.Length;i++){
            var line=(639000000000000000L-i*600000000L)+","+(i%2)+",2,1471873024,1906214912,1367344128,21,"+
                (i==0?"1791,30000000,2104112,38644,840,7":"1802,30100000,3537002,25712,866,18")+",2560,1440,0";
            var row=parse.Invoke(null,new object[]{line});
            if(i<3){
                run.GetField("RequestedLimit",instance).SetValue(row,i==1?120:60);
                run.GetField("Capture",instance).SetValue(row,2);
            }
            history.SetValue(row,i);
        }
        var dialog=type.GetMethod("RunDialog",instance);
        var view=(Window)dialog.Invoke(ui,new object[]{history});
        ShowOffscreen(view);
        var left=Find<ComboBox>(view,"RunA");var right=Find<ComboBox>(view,"RunB");
        var swap=Find<Button>(view,"RunsSwap");var hint=Find<TextBlock>(view,"RunsHint");
        Check(left.SelectedIndex==2&&right.SelectedIndex==0&&swap.IsEnabled,"pick compatible settings over a different cap");
        Snapshot("compare",view);
        var clips=Find<Button>(view,"RunsFocused");
        Check(clips.IsVisible&&clips.Content.ToString().Contains(en?"Focused clips":"只看前台片段"),"localized clip filter");
        left.SelectedIndex=1;view.UpdateLayout();
        Check(hint.Text.Contains(en?"Frame caps differ":"帧率上限不同"),"visible mixed-settings warning");
        swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,swap));
        Check(left.SelectedIndex==0&&right.SelectedIndex==1,"swap distinct records");
        view.Width=725;view.Height=493;Snapshot("compare-small",view);
        clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));
        view.UpdateLayout();
        Check(left.Items.Count==3&&right.Items.Count==3&&left.SelectedIndex==2&&right.SelectedIndex==0&&
            clips.Content.ToString().Contains(en?"All records":"查看全部记录"),"filter out legacy clips and preserve automatic matching");
        Check(Find<TextBlock>(view,"RunsScope").Text.Contains(en?"focused clips":"前台片段"),"scope always visible");
        Snapshot("compare-clips",view);
        swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,swap));
        for(int i=0;i<3;i++){
            clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));
            Check(left.Items.Count==4&&left.SelectedIndex==0&&right.SelectedIndex==1,"restore unfiltered choices");
            clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));
            Check(left.Items.Count==3&&left.SelectedIndex==0&&right.SelectedIndex==2,"restore focused choices");
        }
        clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));
        left.SelectedIndex=1;view.UpdateLayout();
        Check(!swap.IsEnabled&&hint.Text.Contains(en?"different":"不同"),"duplicate selection has no rating");
        view.Close();
        var direct=type.GetMethod("Comparison",instance);
        view=(Window)direct.Invoke(ui,new object[]{history,history.GetValue(2)});ShowOffscreen(view);
        left=Find<ComboBox>(view,"RunA");right=Find<ComboBox>(view,"RunB");
        Check(right.Items.Count==3&&right.SelectedItem==history.GetValue(2)&&left.SelectedItem==history.GetValue(0),
            "saved clip shortcut starts filtered with its exact row and a matched partner");
        clips=Find<Button>(view,"RunsFocused");
        clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));view.UpdateLayout();
        Check(right.Items.Count==4&&right.SelectedItem==history.GetValue(2),"clip still selected in all records");view.Close();
        var subset=Array.CreateInstance(run,2);
        subset.SetValue(history.GetValue(3),0);subset.SetValue(history.GetValue(0),1);
        view=(Window)direct.Invoke(ui,new object[]{subset,history.GetValue(0)});ShowOffscreen(view);
        Check(Find<ComboBox>(view,"RunA").SelectedItem==history.GetValue(0)&&!Find<ComboBox>(view,"RunB").IsVisible,
            "one focused clip opens by itself even when an unrelated session exists");view.Close();
        view=(Window)dialog.Invoke(ui,new object[]{subset});ShowOffscreen(view);
        clips=Find<Button>(view,"RunsFocused");
        clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));view.UpdateLayout();
        Check(!Find<ComboBox>(view,"RunB").IsVisible&&!Find<Button>(view,"RunsSwap").IsEnabled&&
            Find<TextBlock>(view,"RunsHint").Text.Contains(en?"One focused clip":"只有一个前台片段"),"one filtered clip");
        clips.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clips));view.UpdateLayout();
        Check(Find<ComboBox>(view,"RunB").IsVisible&&Find<Button>(view,"RunsSwap").IsEnabled,"unfilter restores comparison");
        view.Close();
        var one=Array.CreateInstance(run,1);
        one.SetValue(history.GetValue(3),0);
        view=(Window)dialog.Invoke(ui,new object[]{one});ShowOffscreen(view);
        Check(!Find<Button>(view,"RunsSwap").IsEnabled,"one record never compares with itself");
        Check(!Find<Button>(view,"RunsFocused").IsVisible,"legacy records do not show a dead filter");
        Snapshot("compare-single",view);view.Close();
        view=(Window)dialog.Invoke(ui,new object[]{Array.CreateInstance(run,0)});ShowOffscreen(view);
        Check(!Find<Button>(view,"RunsExport").IsEnabled,"empty history has no export action");
        Snapshot("compare-empty",view);view.Close();
        LiveFixture(asm,type,ui,en);
    }
    [STAThread]static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding=new UTF8Encoding(false);
            bool stockHorde=args.Length>0&&args[0]=="--stock-horde";
            bool vkHorde=args.Length>0&&args[0]=="--vulkan-horde";
            bool timed=args.Length>0&&args[0]=="--timed";
            bool observe=timed||args.Length>0&&args[0]=="--observe";
            bool positive=args.Length>0&&args[0]=="--vulkan";
            var home=AppDomain.CurrentDomain.BaseDirectory;
            Check(home.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase),"isolated UI");
            var asm=Assembly.LoadFrom(Path.Combine(home,"L4D2Desk.exe"));
            bool dialogs=args.Length==2&&args[0]=="--dialogs";
            if(dialogs)asm.GetType("L4D2Desk.Ui").GetMethod("SetCulture",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
            var app=new Application();
            var type=asm.GetType("L4D2Desk.Desktop");
            var ui=Activator.CreateInstance(type,true);
            window=(Window)type.GetField("Window",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(ui);
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-6000;window.Top=0;
            window.ShowActivated=false;window.ShowInTaskbar=false;window.WindowState=WindowState.Normal;
            window.Width=1310;window.Height=842;
            if(dialogs)
            {
                ShowOffscreen(window);
                try{Dialogs(asm,type,ui,args[1]=="en");}finally{window.Close();}
                Console.WriteLine("RENDER DIALOGS PASS "+args[1]);return 0;
            }
            window.Loaded+=delegate{
                type.GetMethod("Start",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(ui,new object[]{false,null});
            };
            const BindingFlags instance=BindingFlags.Instance|BindingFlags.NonPublic;
            Window pop=null;
            Func<Window> compare=()=>{
                var history=asm.GetType("L4D2Desk.RenderRuns");
                var runs=(Array)history.GetMethod("ReadAll",BindingFlags.Static|BindingFlags.NonPublic)
                    .Invoke(null,new object[]{Field<TextBox>("Root").Text.Trim()});
                Console.WriteLine("records "+runs.Length);
                return (Window)type.GetMethod("RunDialog",instance).Invoke(ui,new object[]{runs});
            };
            var clock=Stopwatch.StartNew();int state=0;double at=0;
            Exception problem=null;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            timer.Tick+=delegate{
                try{
                    if(clock.Elapsed.TotalSeconds>80)throw new Exception("UI timeout "+state+" "+Label("RenderState")+" "+Label("RenderDetail"));
                    if(!window.IsLoaded||!ButtonFor("NavRender").IsEnabled||!Field<TextBox>("Root").IsEnabled)return;
                    if(state==0)
                    {
                        if(args.Length>0&&args[0]=="--stability")
                        {
                            Snapshot("library");
                            Click("NavInstall");Snapshot("installer");
                            if(Field<StackPanel>("EmptySource").IsVisible)
                            {
                                Check(ButtonFor("SourceStart").IsVisible&&ButtonFor("SourceSmx").IsVisible&&!ButtonFor("SelectPackages").IsVisible&&
                                    !Field<TextBox>("SetupQuery").IsVisible,"no duplicate sources or filters in empty installer");
                                Click("SourceStart");
                                Check(Field<TextBox>("PackagePath").IsVisible&&!Field<Grid>("SetupSplit").IsVisible,"source chooser has no empty columns");
                                Click("SourceClose");
                                Check(!Field<TextBox>("PackagePath").IsVisible&&ButtonFor("SourceStart").IsVisible,"return to both import choices");
                            }
                        }
                        Click("NavRender");state++;return;
                    }
                    if(state==1)
                    {
                        Check(Field<Grid>("RenderPage").IsVisible,"new render page");
                        state++;return;
                    }
                    if(stockHorde||vkHorde||args.Length>0&&args[0]=="--horde")
                    {
                        if(!Field<Border>("LabStrip").IsVisible||Label("LabNumber0")=="—"||!Label("RenderLive").Contains(stockHorde?"游戏运行中":"渲染中"))return;
                        if(Label("LabNumber0")=="0"&&Label("LabKey4")!="导演上限")return;
                        if(state==2){at=clock.Elapsed.TotalSeconds;state++;return;}
                        if(clock.Elapsed.TotalSeconds-at<(Label("LabNumber5")=="780"||Label("LabNumber5")=="720"?23:16)&&!Label("RenderState").Contains("守护"))return;
                        Check(!ButtonFor("Launch").IsEnabled&&!ButtonFor("RenderStart").IsEnabled&&ButtonFor("RenderTrace").IsEnabled,"no duplicate launch during a live horde");
                        Check(ButtonFor("LabSwitch").IsVisible!=stockHorde&&!ButtonFor("RenderHorde").IsVisible&&Label("LabNumber5")!="—","live population and controls");
                        Console.WriteLine(Label("RenderState")+" "+Label("RenderDetail"));
                        if(Label("LabNumber5")=="780"||Label("LabNumber5")=="720")
                            Check(!Field<CheckBox>("RenderPool").IsVisible&&Field<TextBlock>("RenderPoolLive").IsVisible&&Label("RenderPoolLive").Contains("已加载")&&Label("RenderPoolLive").Contains("2 MiB"),
                                "live target labels require observed 4 MiB client");
                        Console.WriteLine(Label("RenderHeading")+" / "+Label("RenderApiName")+" / "+Label("RenderHostLabel")+" / "+Label("RenderIntro"));
                        Check(!ButtonFor("RenderStart").IsVisible&&!Field<StackPanel>("RenderChoices").IsVisible&&
                            !Field<ComboBox>("RenderBackend").IsVisible&&Label("RenderIntro").Contains("同场预算"),"no launch choices inside running game");
                        Snapshot("horde-live");
                        if(stockHorde)
                        {
                            Check(Label("RenderHeading")=="原版对照"&&Label("RenderApiName")=="原版 D3D9"&&Label("RenderHostLabel").Contains("原版")&&
                                !ButtonFor("RenderCheck").IsVisible&&!Field<Border>("RenderRates").IsVisible&&!Field<StackPanel>("RenderStats").IsVisible,
                                "reopened stock game uses native labels with no renderer counters");
                        }
                        else
                        {
                            Check(Label("RenderHeading")==(vkHorde?"64 位 Vulkan":"64 位 D3D9")&&Label("RenderApiName")== (vkHorde?"Vulkan · DXVK":"Direct3D 9")&&
                                Label("RenderHost").Contains("DeskRender64.exe"),"reopened game uses the running graphics API");
                            Click("LabSwitch");
                            Check(Field<Border>("RenderRates").IsVisible&&!Field<Border>("LabStrip").IsVisible&&Label("RenderFps")!="—","FPS available during a horde");
                            Snapshot("horde-perf");Click("LabSwitch");
                            Check(Field<Border>("LabStrip").IsVisible,"restore live population");
                        }
                        window.Width=870;window.Height=553;Snapshot("horde-small");
                        var strip=Field<Border>("RenderSummary");var space=Field<Grid>("RenderPage");
                        Check(strip.TranslatePoint(new Point(0,strip.ActualHeight),space).Y<=space.ActualHeight+1,"compact horde summary visible");
                    }
                    else if(args.Length>0&&args[0]=="--observe-hd")
                    {
                        var caption=Label("RenderIntro");
                        if(!Label("RenderLive").Contains("渲染中")||!caption.Contains("MiB")||caption.Contains("释放 0 MiB"))return;
                        Check(caption.Contains("预取命中")&&caption.Contains("同步补读")&&!caption.Contains("失败")&&Label("RenderPrivate")!="—",
                            "actual HD reads and measured private memory are distinct");
                        Check(!Field<StackPanel>("RenderChoices").IsVisible&&!ButtonFor("RenderStart").IsEnabled,
                            "next launch controls hidden during HD session");
                        Console.WriteLine(caption+" / "+Label("RenderPrivate"));
                        Snapshot("hd-live");
                        window.Width=870;window.Height=553;Snapshot("hd-live-small");
                        var info=Field<TextBlock>("RenderIntro");
                        Check(info.IsVisible&&info.Text.Contains("释放")&&info.Text.Contains("预取命中")&&info.ActualHeight<=22,
                            "real HD counters visible in compact view");
                    }
                    else if(observe)
                    {
                        if(state==2&&Label("RenderLive").Contains("渲染中")&&Label("RenderUsed")!="—")
                        {
                            Check(!ButtonFor("Launch").IsEnabled&&!ButtonFor("RenderStart").IsEnabled,"original and bridge launch disabled during session");
                            at=clock.Elapsed.TotalSeconds;state++;return;
                        }
                        if(state==3&&clock.Elapsed.TotalSeconds-at>=11&&ButtonFor("RenderCapture").IsVisible){
                            Check(Field<ComboBox>("RenderPeriod").IsVisible,"sampling periods visible");
                            Field<ComboBox>("RenderPeriod").SelectedIndex=1;
                            Click("RenderCapture");Check(ButtonFor("RenderCapture").Content.ToString().Contains("取消"),"delay and cancel");
                            Click("RenderCapture");Check(ButtonFor("RenderCapture").Content.ToString().Contains("开始"),"no record on cancel");
                            if(timed){Click("RenderCapture");state=4;return;}
                            Field<ComboBox>("RenderPeriod").SelectedIndex=0;
                            Click("RenderCapture");Check(ButtonFor("RenderCapture").Content.ToString().Contains("结束"),"interval started");
                            state=4;return;
                        }
                        if(state<4||clock.Elapsed.TotalSeconds-at<21)return;
                        if(timed){
                            if(state==4&&ButtonFor("RenderCapture").Content.ToString().Contains("提前")){
                                Snapshot("timed");state=5;
                            }
                            if(state!=5||!ButtonFor("RenderCapture").Content.ToString().Contains("开始"))return;
                            Check(clock.Elapsed.TotalSeconds-at>=45,"30 seconds including countdown");
                        }
                        Check(Label("RenderFrames")!="—"&&Label("RenderPrivate")!="—","live counters and memory");
                        Check(Label("RenderFps")!="—"&&Label("RenderLow")!="—"&&Label("RenderWait").Contains("ms")&&Label("RenderP99").Contains("ms")&&Label("RenderBatches").Contains("次"),"live timing and tail parser");
                        Console.WriteLine("FPS "+Label("RenderFps")+"  low "+Label("RenderLow")+"  avg "+Label("RenderFrameMs")+"  P99 "+Label("RenderP99")+"  sync "+Label("RenderWait")+"  batches "+Label("RenderBatches"));
                        Snapshot("live");
                        if(!timed)Click("RenderCapture");
                        Check(ButtonFor("RenderCapture").Content.ToString().Contains("开始"),"interval saved");
                        pop=compare();ShowOffscreen(pop);Snapshot("runs",pop);
                        var select=Find<ComboBox>(pop,"RunA");
                        Check(select!=null&&select.Items.Count>0,"record available in comparison");
                        Check(!select.SelectedItem.ToString().Contains("L4D2Desk.")&&select.SelectedItem.ToString().Contains("片段"),"human readable run name");
                        if(select.Items.Count>=2){
                            var swap=Find<Button>(pop,"RunsSwap");
                            int old=select.SelectedIndex;
                            swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,swap));pop.UpdateLayout();
                            Check(select.SelectedIndex!=old,"swap records");
                            pop.Width=754;pop.Height=497;Snapshot("runs-small",pop);
                        }
                        pop.Close();
                        Console.WriteLine("Used "+Label("RenderUsed")+" Free "+Label("RenderFree")+" Host "+Label("RenderPrivate"));
                    }
                    else if(state==2)
                    {
                        if(Label("RenderState").Contains("正在检查"))return;
                        Check(ButtonFor("RenderStart").IsEnabled,"recognized game ready: "+Label("RenderState"));
                        Check(ButtonFor("Launch").IsEnabled,"original path available");
                        Check(Field<ComboBox>("RenderBackend").SelectedIndex==0&&Label("RenderFps")=="—","native D3D9 default and no fabricated metrics");
                        Snapshot("start");
                        if(args.Length>0&&args[0]=="--stability")CheckStability(asm,type,ui,Field<TextBox>("Root").Text.Trim());
                        Check(Label("PlaceLabel")=="主菜单"&&ButtonFor("LaunchMode").IsVisible&&ButtonFor("StartPlace").IsEnabled,
                            "sidebar destination starts at the menu");
                        Click("StartPlace");Click("PickMap");
                        state=20;return;
                    }
                    else if(state==20)
                    {
                        if(!ButtonFor("MapApply").IsEnabled)return;
                        Check(Field<ListBox>("MapGroups").Items.Count>0&&Field<ListBox>("MapLevels").Items.Count>0,
                            "map picker discovers installed campaigns");
                        Snapshot("map-picker");
                        Click("MapApply");
                        Check(Label("PlaceLabel")!="主菜单"&&Label("RenderPlayLabel")=="管理器启动","map selection does not auto-launch");
                        Click("StartPlace");Click("PickMenu");
                        Check(Label("PlaceLabel")=="主菜单" && ButtonFor("HotelTest").ToolTip.ToString().Contains("自动退出"),
                            "quick run discloses exit separately");
                        Check(ButtonFor("RenderTextures").IsEnabled&&ButtonFor("RenderCompare").IsEnabled,"diagnostic entries");
                        pop=compare();ShowOffscreen(pop);Snapshot("history",pop);pop.Close();
                        pop=(Window)type.GetMethod("TextureDialog",instance).Invoke(ui,new[]{type.GetField("data",instance).GetValue(ui)});
                        ShowOffscreen(pop);state=21;return;
                    }
                    else if(state==21)
                    {
                        var filter=Find<ComboBox>(pop,"TextureState");
                        if(filter==null||!filter.IsEnabled)return;
                        var rows=Find<ListBox>(pop,"TextureRows");
                        var meta=Find<TextBlock>(pop,"TexturesSummary");
                        Check(rows!=null&&meta!=null,"texture ranking mounted");
                        Console.WriteLine(meta.Text+" visible="+rows.Items.Count);
                        Snapshot("textures",pop);
                        if(rows.Items.Count>0){
                            var row=rows.Items[0];var ty=row.GetType();
                            if((bool)ty.GetProperty("Available").GetValue(row)){
                                ty.GetProperty("Chosen").SetValue(row,true);
                                Check(Find<Button>(pop,"TexturesOff").IsEnabled,"enabled mod may be previewed");
                            }
                            var query=Find<TextBox>(pop,"TextureQuery");
                            query.Text="__NO_RESULT_23487234872__";pop.UpdateLayout();
                            Check(rows.Items.Count==0,"filter empty");
                            query.Text="";pop.UpdateLayout();
                            if((bool)ty.GetProperty("Available").GetValue(row)){
                                var clear=Find<Button>(pop,"TexturesClear");
                                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,clear));
                                Check(!Find<Button>(pop,"TexturesOff").IsEnabled,"clear selection without changing game");
                            }
                            filter.SelectedIndex=1;
                            Find<ComboBox>(pop,"TextureSize").SelectedIndex=2;
                            pop.UpdateLayout();
                            Console.WriteLine("4K "+meta.Text+" visible="+rows.Items.Count);
                            var pick=Find<Button>(pop,"TexturesPick");
                            if(pick.IsEnabled){
                                pick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,pick));
                                pop.UpdateLayout();
                                Check(Find<Button>(pop,"TexturesOff").IsEnabled,"mark filtered eligible packs");
                                query.Text="__NO_RESULTHERE__";pop.UpdateLayout();
                                Check(Find<TextBlock>(pop,"TexturesNote").Text.Contains("筛选外"),"hidden choices disclosed");
                                query.Text="";
                                var reset=Find<Button>(pop,"TexturesClear");
                                reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,reset));
                                pop.UpdateLayout();
                            }
                            pop.Width=758;pop.Height=513;Snapshot("textures-small",pop);
                        }
                        pop.Close();
                        Field<ComboBox>("RenderBackend").SelectedIndex=1;state=10;return;
                    }
                    else if(state==10)
                    {
                        if(!Label("RenderState").Contains("Vulkan"))return;
                        Check(ButtonFor("RenderPackage").IsVisible&&ButtonFor("RenderPackage").IsEnabled,"optional Vulkan package control");
                        Check(Label("RenderDetail").Contains("dxvk-3.2.1.tar.gz"),"official Vulkan package hint");
                        Snapshot("vulkan");
                        if(positive){Click("RenderMore");Click("RenderCheck");state=15;return;}
                        Field<ComboBox>("RenderBackend").SelectedIndex=0;state=11;return;
                    }
                    else if(state==15)
                    {
                        if(!ButtonFor("RenderCheck").IsEnabled)return;
                        Check(Label("RenderState").Contains("Vulkan 渲染自检通过"),"Vulkan self-check: "+Label("RenderDetail"));
                        Snapshot("vulkan-ok");
                        Field<ComboBox>("RenderBackend").SelectedIndex=0;state=11;return;
                    }
                    else if(state==11)
                    {
                        if(Label("RenderState").Contains("Vulkan"))return;
                        Check(!ButtonFor("RenderPackage").IsVisible,"D3D9 has no external dependency control");
                        if(!ButtonFor("RenderCheck").IsVisible)Click("RenderMore");
                        Click("RenderCheck");state=3;return;
                    }
                    else if(state==3)
                    {
                        if(!ButtonFor("RenderCheck").IsEnabled)return;
                        Check(Label("RenderState").Contains("自检通过"),"self-check: "+Label("RenderState")+" "+Label("RenderDetail"));
                        Check(Label("RenderDetail").Contains("32 位地址占用") && Label("RenderDetail").Contains("256 MiB"),"reports the probe comparison");
                        Snapshot("probe");Click("RenderMore");Click("Theme");window.Width=1060;window.Height=728;state++;return;
                    }
                    else if(state==4)
                    {
                        Snapshot("light");
                        var box=Field<Border>("RenderSummary");
                        Check(box.TranslatePoint(new Point(0,box.ActualHeight),Field<Grid>("RenderPage")).Y<=Field<Grid>("RenderPage").ActualHeight+1,"medium self-check visible");
                        window.Width=860;window.Height=550;state++;return;
                    }
                    else
                    {
                        Snapshot("small");Check(ButtonFor("RenderStart").ActualWidth>100,"compact layout");
                        var summary=Field<Border>("RenderSummary");var render=Field<Grid>("RenderPage");
                        Check(summary.TranslatePoint(new Point(0,summary.ActualHeight),render).Y<=render.ActualHeight+1,"compact self-check visible");
                        Click("NavMore");Click("NavOutputs");Check(Field<Grid>("OutputsPage").IsVisible&&!ButtonFor("Import").IsVisible,"outputs page retained without a competing import action");
                        Click("NavRender");Click("NavMore");Click("NavLibrary");
                        Check(ButtonFor("Import").IsVisible,"import available on library page");
                        type.GetMethod("OpenPage",instance).Invoke(ui,new object[]{"Outputs"});window.UpdateLayout();
                        Check(ButtonFor("NavOutputs").IsVisible&&Field<Grid>("OutputsPage").IsVisible,"deep links reveal their parent navigation");
                    }
                    timer.Stop();window.Close();
                }
                catch(Exception ex){problem=ex;timer.Stop();app.Shutdown(1);}
            };
            timer.Start();app.Run(window);
            if(problem!=null)throw problem;
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
