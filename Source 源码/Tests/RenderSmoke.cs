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
        Check(Label("RenderPlayLabel")=="启动游戏"&&ButtonFor("RenderCheck").IsVisible,"bridge controls restored");Click("RenderMore");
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
        Check(Label("RenderHeading")=="64 位 D3D9"&&!api.IsVisible&&!Field<ComboBox>("RenderMap").IsVisible,"running game hides next launch choices");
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
        Check(api.IsVisible&&Field<ComboBox>("RenderMap").IsVisible&&Label("RenderHeading")=="本地游戏"&&!Field<Grid>("RenderPanel").IsVisible&&
            Label("RenderApiName")=="Direct3D 9","next launch selections restored after exit");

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
            var app=new Application();
            var type=asm.GetType("L4D2Desk.Desktop");
            var ui=Activator.CreateInstance(type,true);
            window=(Window)type.GetField("Window",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(ui);
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-6000;window.Top=0;
            window.ShowActivated=false;window.ShowInTaskbar=false;window.WindowState=WindowState.Normal;
            window.Width=1310;window.Height=842;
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
                        Check(!ButtonFor("RenderStart").IsVisible&&!Field<ComboBox>("RenderMap").IsVisible&&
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
                        var scene=Field<ComboBox>("RenderMap");
                        Check(scene.SelectedIndex==0&&scene.Items.Count==3,"menu remains the default");
                        scene.SelectedIndex=2;
                        Check(Label("RenderPlayLabel")=="开始旅馆快测"&&ButtonFor("RenderStart").ToolTip.ToString().Contains("自动退出"),"quick run discloses exit");
                        state=20;return;
                    }
                    else if(state==20)
                    {
                        if(!Label("RenderState").Contains("自动退出"))return;
                        Snapshot("quick");
                        var scene=Field<ComboBox>("RenderMap");
                        scene.SelectedIndex=1;
                        Check(Label("RenderPlayLabel")=="启动游戏","ordinary campaign launch restored");
                        scene.SelectedIndex=0;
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
