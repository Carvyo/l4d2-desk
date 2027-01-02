using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("L4D2 Desk")]
[assembly: AssemblyDescription("64-bit external rendering and mod management for Left 4 Dead 2")]
[assembly: AssemblyProduct("L4D2 Desk")]
[assembly: AssemblyVersion("0.16.0.0")]
namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        internal readonly Window Window;
        internal T Get<T>(string key) where T : FrameworkElement
        {
            return (T)(Window.FindName(key) ?? throw new InvalidOperationException(Ui.T("界面缺少控件：") + key));
        }
        private TextBlock Text(string name) => Get<TextBlock>(name);
        private TextBox Field(string name) => Get<TextBox>(name);
        private Button Button(string name) => Get<Button>(name);
        private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
        readonly ListBox items;
        readonly ComboBox scope;
        readonly TextBox root, query, fileQuery;
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        ScanResult data;
        CancellationTokenSource work;
        bool closed,supportsPluginImport;
        Task scanning=Task.CompletedTask;
        Entry Selected => items.SelectedItem as Entry;
        static readonly string[] Modes = { Ui.T("全部内容"), Ui.T("旧库 · 文件匹配"), Ui.T("旧库 · 全部包"), Ui.T("Steam 创意工坊"), Ui.T("插件与平台"), Ui.T("配置文件"), Ui.T("地图与战役"), Ui.T("本地附加内容"), Ui.T("待核对"), Ui.T("常规插件文件"), Ui.T("停用插件文件"), Ui.T("手动导入记录"), Ui.T("可切换的内容"), Ui.T("可安装的旧包"), Ui.T("我的收藏"), Ui.T("全部插件文件"), Ui.T("有资源重叠") };


        [STAThread]
        static int Main()
        {
            var phase=ManagerFailure.Stage.Startup;
            bool desktop=false;
            try
            {
                var argv=Environment.GetCommandLineArgs();
                if(argv.Length>1 && argv[1]=="--desk-render")return RenderBridge.Worker(argv);
                desktop=true;
                AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e) {
                    if(e.IsTerminating)ManagerFailure.Record(e.ExceptionObject as Exception,ManagerFailure.Stage.Background);
                };
                Ui.SetCulture();
                var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var controller = new Desktop(true);
                controller.Window.Loaded += delegate { if (DeskIndex.Game(controller.root.Text)) controller.Start(); };
                // The window disappears immediately. Keep the dispatcher alive
                // until the last verified staging cleanup has finished off-thread.
                controller.Window.Closed+=async delegate {
                    try { await controller.FinishCleanup(); }
                    finally { app.Shutdown(); }
                };
                phase=ManagerFailure.Stage.Window;
                int result = app.Run(controller.Window);
                phase=ManagerFailure.Stage.Restart;
                if (controller.reopen)
                    Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) {
                        UseShellExecute=false, WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
                    });
                return result;
            }
            catch (Exception ex)
            {
                bool recorded=desktop&&ManagerFailure.Record(ex,phase);
                string location=recorded?Environment.NewLine+Ui.T("管理器错误摘要已保存至 ")+@"L4D2Desk-Data\"+ManagerFailure.Name:"";
                MessageBox.Show(Ui.T("程序未能继续运行。")+ex.GetBaseException().Message+location, "L4D2 Desk", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        readonly Preferences preferences;
        internal Desktop():this(false) {}
        internal Desktop(bool remember)
        {
            if(remember)preferences=Preferences.ReadLocal();
            Window = Ui.LoadShell();
            var area = SystemParameters.WorkArea;
            Window.Width = Math.Min(Window.Width, area.Width - 16);
            Window.Height = Math.Min(Window.Height, area.Height - 16);
            if (area.Width < 960 || area.Height < 640) Window.WindowState = WindowState.Maximized;
            root = Field("Root"); query = Field("Query"); fileQuery = Field("FileQuery");
            items = Get<ListBox>("Items"); scope = Get<ComboBox>("Scope");
            detected=remember?DeskIndex.Locate():"";
            root.Text=preferences!=null && preferences.GameRoot!=""?preferences.GameRoot:detected;
            FindRoot();
            scope.ItemsSource = Modes; scope.SelectedIndex = 0;
            Fill("Sort",Ui.T("常用优先"),Ui.T("名称排序"),Ui.T("最近修改"),Ui.T("文件大小"));
            Fill("StateFilter",Ui.T("全部状态"),Ui.T("已启用"),Ui.T("已停用"),Ui.T("可切换"),Ui.T("可安装"),Ui.T("仅查看"),Ui.T("可卸载"),Ui.T("已卸载"));
            scope.SelectionChanged += delegate { if(!changing){RememberLibrary();OpenPage("Library"); Filter();} };
            Box("StateFilter").SelectionChanged+=delegate {if(!changing)Filter();};
            Box("Sort").SelectionChanged+=delegate {if(!changing)Filter();};
            foreach(var search in new[]{"Query","FileQuery","SceneQuery","DiskQuery","ConfigQuery","CheckQuery","SetupQuery","OutputQuery"})
            {
                var field=Field(search);
                field.TextChanged+=delegate {
                    Text(search=="Query"?"Hint":search+"Hint").Visibility=Show(field.Text.Length==0);
                    Button(search+"Clear").Visibility=Show(field.Text.Length>0);
                };
                Button(search+"Clear").Click+=delegate{field.Clear(); field.Focus();};
            }
            query.TextChanged += delegate {debounce.Stop();debounce.Start();};
            debounce.Tick += delegate {debounce.Stop();Filter();};
            items.SelectionChanged += delegate { if(!changing)Details(); };
            fileQuery.TextChanged += delegate { Files(); };
            root.KeyDown += (s,e) => { if (e.Key == Key.Return && work == null) { e.Handled = true; Start(); } };
            root.TextChanged += delegate {if(!SameRoot)++renderGeneration; FindRoot(); if(data!=null)Tell(SameRoot?Ui.T("已恢复当前游戏目录。"):Ui.T("路径已改变。重新扫描前，保留原目录的只读结果。"));};
            Button("InfoTab").Click += delegate { Tab(false); };
            Button("FilesTab").Click += delegate { Tab(true); };
            Button("Browse").Click += delegate { Choose(); };
            Button("Steam").Click += delegate { OpenSteam(); };
            Button("Issues").Click += delegate { Report(); };
            Button("Reset").Click += delegate { ResetLibrary(); };
            Button("Scan").Click += delegate
            {
                if(work==null)Start();
                else if(!writing){work.Cancel(); Button("Scan").IsEnabled = false; Tell(Ui.T("正在取消…"));}
            };
            Window.PreviewKeyDown+=Shortcuts;
            Window.Closed+=delegate {closed=true;CancelRelated();debounce.Stop();work?.Cancel();CancelTools();ReleaseSource(data);};
            ConnectTools();
            ConnectManagement();
            ConnectViews();
            ConnectRelated();
            ConnectQuick();
            ConnectLanguage();
            ConnectUpdates();
            OpenPage("Library");
            if(preferences!=null && preferences.Light)ChangeTheme();
        }
        void SavePreferences()
        {
            if(preferences==null)return;
            try
            {
                string folder=data!=null && SameRoot?data.Root:preferences.GameRoot;
                if(!string.IsNullOrEmpty(detected))Journal.Store(detected);
                preferences.Save(folder,light,data?.LibraryRequest);
            }
            catch(Exception ex){Tell(Ui.T("偏好未保存，当前窗口仍可使用。")+ex.Message);}
        }
        private void Choose()
        {
            if(work!=null || managing)return;
            Attempt(()=>{
                string path=GameInput(root.Text);
                string start=DeskIndex.Game(path)?path:data?.Root;
                string folder=ImportFolderPicker.Select(Window,Ui.T("选择包含 left4dead2.exe 的游戏根目录"),start);
                if(string.IsNullOrEmpty(folder))return;
                root.Text=GameInput(folder);
                Start();
            });
        }
        private void OpenSteam()=>OpenWorkshopItem(Selected?.WorkshopId);
        private void OpenWorkshopItem(string id)
        {
            if (id == null || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,19}\z")) return;
            try
            {
                string url = "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id + (Ui.English ? "&l=english" : "&l=schinese");
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Text("Status").Text = Ui.T("无法打开 Steam 原页：") + ex.Message; }
        }
        private async void Start(bool applied=false,string selectedLibrary=null)
        {
            if (closed || managing || work != null || (!applied && !MayReplace())) return;
            scanning=ScanAsync(applied,selectedLibrary);
            await scanning;
        }
        async Task ScanAsync(bool applied,string selectedLibrary)
        {
            CancelTools();
            if(!applied){completion="";Notice("");}
            string directory = root.Text;
            var job = work = new CancellationTokenSource();
            RefreshActions();
            Button("Browse").IsEnabled = root.IsEnabled = false;
            Button("Scan").Content = Ui.T("取消扫描");
            Text("Status").Text = Ui.T("正在核对目录。扫描期间仍可查看上一次结果。");
            if (data == null) Text("Empty").Text = Ui.T("正在读取本地文件…");
            var clock = Stopwatch.StartNew();
            long last = -200;
            Action<string> progress = message =>
            {
                long now = clock.ElapsedMilliseconds;
                if (now - last < 100 || job.IsCancellationRequested) return;
                last = now;
                Window.Dispatcher.BeginInvoke(new Action(() => { if (work == job && !closed && !job.IsCancellationRequested) Text("Status").Text = message; }));
            };
            ScanResult scanned=null;
            try
            {
                string source=selectedLibrary??data?.LibraryRequest??preferences?.PackageLibrary??"";
                scanned = await Task.Run(() => Library.Scan(GameInput(directory), progress, job.Token,source), job.Token);
                job.Token.ThrowIfCancellationRequested();
                if (!closed)
                {
                    bool manual=data!=null && !Library.Ignore.Equals(scanned.Root,data.Root) ||
                        data==null && !Library.Ignore.Equals(scanned.Root,detected) && preferences?.GameRoot!=scanned.Root;
                    if(selectedLibrary!=null && scanned.LibraryProblem!="")
                    {
                        SourceWarning(scanned.LibraryProblem);
                        Tell(Ui.T("未更换插件库，保留原扫描结果。"));
                        return;
                    }
                    Display(scanned, clock.Elapsed.TotalSeconds);
                    if(selectedLibrary!=null)
                    {
                        CollapseSource();OpenPage("Install");
                        if(selectedLibrary!="" && scanned.Setup!=null)
                        {
                            var selected=scanned.Setup.Items.FirstOrDefault(item=>item.Owner!=null &&
                                Library.Ignore.Equals(item.Owner.Id,scanned.SelectedPackage));
                            if(selected==null && scanned.SelectedPackage=="" && !scanned.Setup.Base.Active &&
                               scanned.Setup.Base.Owner!=null)selected=scanned.Setup.Base;
                            ChooseSetup(selected);
                        }
                        Tell(selectedLibrary==""?Ui.T("已断开外部插件库，游戏和安装源文件均未改动。"):
                            scanned.OutsidePackages==0?Ui.T("已连接外部插件库，尚未安装任何文件。"):
                            Ui.English?"Packages found · "+scanned.OutsidePackages+"    Review before installing.":
                            "已识别 "+scanned.OutsidePackages+" 个插件包，尚未安装。可在右侧检查前置并预览。");
                    }
                    if((manual || selectedLibrary!=null) && DeskIndex.Game(scanned.Root))SavePreferences();
                }
            }
            catch (OperationCanceledException) { if(!closed)Text("Status").Text = Ui.T("扫描已取消。") + (data != null ? Ui.T("仍显示上一份结果：") + data.Root : ""); }
            catch (Exception ex)
            {
                if(closed)return;
                string error = ex.GetBaseException().Message;
                Text("Status").Text = data != null ? Ui.T("扫描失败，仍显示：") + data.Root : Ui.T("扫描失败，请核对路径。");
                if(applied && completion!="")Notice(completion+Ui.T("   请重新扫描。"),true);
                MessageBox.Show(Window, error, Ui.T("扫描未完成"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if(!ReferenceEquals(scanned,data))ReleaseSource(scanned);
                work=null;job.Dispose();
                if(!closed)
                {
                    RefreshActions();
                    if(managedRoute&&Ready)RefreshRender();
                    Button("Scan").Content = data == null ? Ui.T("开始扫描") : Ui.T("重新扫描");
                    FindRoot();
                    Button("Scan").IsEnabled = Button("Browse").IsEnabled = root.IsEnabled = true;
                    if (data == null) Text("Empty").Text = Ui.T("请确认游戏路径后开始扫描");
                }
            }
        }
        internal Task CleanupFinished {get;private set;}=Task.CompletedTask;
        internal async Task FinishCleanup()
        {
            // Closing cancels the worker, but a completed scan may still be on
            // its way back to the dispatcher. Wait for its finally block first.
            try { await scanning; }
            finally { await CleanupFinished; }
        }
        // Called on the dispatcher. Detach the retired tree once, then serialize
        // disk I/O on the thread pool, even when rescans finish in quick succession.
        void ReleaseSource(ScanResult retired)
        {
            var archive=retired?.Staging;
            if(archive==null)return;
            retired.Staging=null;
            CleanupFinished=CleanupFinished.ContinueWith(_=>archive.Dispose(),
                CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
        }
        internal void Display(ScanResult result, double seconds)
        {
            bool changed = data == null || !Library.Ignore.Equals(data.Root, result.Root);
            CloseQuick(false);CloseLauncher(false);
            // Keep the same physical map through an F5 refresh. A new copy
            // with the same filename, or a switch to another game, needs a fresh choice.
            string destination=changed?null:selectedMap?.Key;
            SetDestination(destination==null?null:result.LaunchMaps.FirstOrDefault(x=>x.Available&&x.Key==destination));
            EndPickedView();
            pendingView=changed?null:pendingView??CaptureView();
            if(changed)libraryViews.Clear();
            CancelTools();
            changing=true;
            if(!ReferenceEquals(result,data))ReleaseSource(data);
            data=result;obsolete=false;root.Text=result.Root;
            supportsPluginImport=SmxImports.HasShelf(data.Root);
            FindRoot();
            SetCounts();
            Button("Issues").IsEnabled=true;
            Button("Scan").Content=Ui.T("重新扫描");
            multi=false;items.Tag=null;
            if(changed)
            {
                query.Clear();scope.SelectedIndex=0;Box("StateFilter").SelectedIndex=Box("Sort").SelectedIndex=0;
                page="Library";
            }
            changing=false;
            ResetTools(changed);
            RefreshRenderRoot(changed);
            debounce.Stop(); Filter();
            OpenPage(page);
            Notice(data.LockReason!=""?data.LockReason:completion,data.LockReason!="");completion="";
            RefreshActions();
            Tell(scanStatus=data.LockReason!=""?data.LockReason:destination!=null&&selectedMap==null?
                Ui.T("之前的地图已变化，启动位置已恢复为主菜单。"): DateTime.Now.ToString("HH:mm:ss")+Ui.T("   ·   扫描完成  ")+seconds.ToString("0.0")+Ui.T(" 秒     /     ")+result.Items.Count+
                Ui.T(" 项内容     /     ")+result.Switches.Count+Ui.T(" 组可切换     /     ")+result.Indexed.ToString("N0")+Ui.T(" 个包内资源"));
        }
        private bool InScope(Entry x)
        {
            switch (scope.SelectedIndex)
            {
                case 1: return x.Source == "JSGME" && x.Deployed;
                case 2: return x.Source == "JSGME";
                case 3: return x.Source == "创意工坊";
                case 4: return x.Category == "插件" || x.Category == "平台";
                case 5: return x.Category == "配置";
                case 6: return x.InCampaigns;
                case 7: return x.Source == "本地" || x.Source == "手动导入" || (x.Source == "JSGME" && x.Category == "本地模组");
                case 8: return x.Attention;
                case 9: return x.Status == "常规目录";
                case 10: return x.Status == "停用目录";
                case 11: return x.ImportId.Length != 0;
                case 12: return x.Switchable;
                case 13: return x.ActionName == "安装旧包" || x.ActionName=="安装并启用";
                case 14: return x.Star;
                case 15: return x.Module;
                case 16: return x.Overlaps>0;
                default: return true;
            }
        }
        bool ByState(Entry e)
        {
            switch(Box("StateFilter").SelectedIndex)
            {
                case 1:return e.SwitchState==true || e.Enabled==true || (e.Module && e.Status=="常规目录");
                case 2:return e.SwitchState==false || e.Enabled==false || (e.Module && e.Status=="停用目录");
                case 3:return e.Switchable;
                case 4:return e.ActionName=="安装旧包" || e.ActionName=="安装并启用";
                case 5:return !e.Pickable && e.ActionName=="";
                case 6:return e.Removable;
                case 7:return e.RemovalRecord!="";
                default:return true;
            }
        }
        static int Priority(Entry e)=>e.Star?0:e.WorkshopId.Length>0?1:e.Switchable?2:e.Deployed?3:e.ActionName!=""?4:5;
        internal void Filter()
        {
            if(data==null || changing)return;
            debounce.Stop();
            var restored=pendingView;
            pendingView=null;
            bool sameView=scope.SelectedIndex==renderedScope && query.Text==renderedQuery;
            var focus=restored??(sameView?CaptureView():null);
            renderedScope=scope.SelectedIndex;renderedQuery=query.Text;
            string[] keys=SearchTerms(query.Text);
            bool byFile=!reviewPicks && (scope.SelectedIndex==9 || scope.SelectedIndex==10 || scope.SelectedIndex==15);
            var pool=byFile?data.PluginFiles:scope.SelectedIndex==14?data.Items.Concat(data.PluginFiles).Distinct().ToList():data.Items;
            IEnumerable<Entry> source=reviewPicks?Picked().Where(x=>x.Search(keys)):pool.Where(x=>InScope(x) && ByState(x) && x.Search(keys));
            bool campaigns=!reviewPicks && scope.SelectedIndex==6;
            switch(Box("Sort").SelectedIndex)
            {
                case 1:source=source.OrderBy(x=>x.DisplayName,StringComparer.CurrentCultureIgnoreCase);break;
                case 2:source=source.OrderByDescending(x=>x.Modified);break;
                case 3:source=source.OrderByDescending(x=>x.Bytes);break;
                default:
                    if (campaigns)
                        source=source.OrderByDescending(x=>x.CampaignSet?.Files.Any(y=>y.Star)??x.Star)
                            .ThenBy(x=>(x.CampaignSet?.Files[0]??x).Source=="本地"?0:1)
                            .ThenBy(x=>x.CampaignSet?.Name??x.DisplayName,StringComparer.CurrentCultureIgnoreCase)
                            .ThenBy(x=>x.Part);
                    else source=source.OrderBy(Priority).ThenBy(x=>x.DisplayName,StringComparer.CurrentCultureIgnoreCase);
                    break;
            }
            var rows=source.ToList();
            var previous=Selected;
            int next=restored!=null?restored.Index(rows):previous==null?-1:rows.IndexOf(previous);
            // A material path can match a map query too. Prefer a real chapter without
            // hiding the other results, reordering an explicit sort or selecting a batch.
            if (campaigns && keys.Length>0 && rows.Count>0 && (next<0 || focus==null))
            {
                var scores=rows.Select(e=>e.ChaptersShown.Length==0?0:e.ChaptersShown.Max(c=>c.Score(keys))).ToArray();
                int best=scores.Max();
                if (best>0 && (next<0 || scores[next]<best)) next=Array.IndexOf(scores,best);
            }
            Text("Total").Text=campaigns ? (Ui.English && rows.Count==1?"1 file   ·   ":rows.Count+Ui.T(" 个文件   ·   "))+Ui.Chapters(rows.Sum(x=>x.ChaptersShown.Length)) :
                rows.Count+" "+(reviewPicks?Ui.T("组已选内容"):byFile?Ui.T("个插件文件"):Ui.T("项内容"));
            SearchHint(Window.ActualWidth<1010);
            changing=true;
            items.ItemsSource=rows;
            items.SelectedIndex=rows.Count==0?-1:Math.Max(next,0);
            changing=false;
            if(Selected!=null)items.ScrollIntoView(Selected);
            EmptyResults(rows.Count==0,byFile,keys.Length>0);
            if(page=="Library")Highlight();
            Details();
            if(focus!=null && focus.Matches(Selected))
            {
                RestoreChapter(focus.Chapter);
                if(focus.Files)
                {
                    fileTextMode=focus.FileText;
                    fileQuery.Text=focus.FileQuery;
                    Tab(true);
                }
            }
        }
        private void Tab(bool file)
        {
            Get<Grid>("FilePanel").Visibility=Show(file);
            Get<ScrollViewer>("InfoPanel").Visibility=Show(!file);
            foreach(string tab in new[]{"InfoTab","FilesTab"})
            {
                bool active=(tab=="FilesTab")==file;
                Button(tab).SetResourceReference(Control.BackgroundProperty,active?"Raised":"Surface");
                Button(tab).SetResourceReference(Control.ForegroundProperty,active?"Ink":"Quiet");
            }
            LayoutFilePanel();
            if(file)Files();else CancelRelated();
        }
        private void Details()
        {
            CancelRelated();
            fileTextMode=false;
            List("RelatedRows").ItemsSource=null;
            var x=Selected;
            Get<Grid>("Details").Visibility=Show(x!=null);
            Get<StackPanel>("Welcome").Visibility=Show(x==null);
            RefreshActions();
            if(x==null)return;
            Text("TitleText").Text=x.ListTitle;
            Text("TitleText").ToolTip=x.DisplayName;
            Text("Source").Text=x.Label+(x.WorkshopId==""?"":"   /   "+x.WorkshopId);
            Text("Source").ToolTip=Text("Source").Text;
            Text("Badge").Text=x.StateLabel;
            Text("Badge").SetResourceReference(TextBlock.ForegroundProperty,x.Tone=="warn"?"Accent":x.Tone=="ok"?"Positive":x.Tone=="mute"?"Quiet":"Info");
            Text("Desc").Text=x.Description.Length>0?x.Description:Ui.T("尚无可靠的功能说明。");
            Text("Origin").Text=x.Origin;
            Text("Origin").Visibility=Show(x.Origin!="");
            Text("Memo").Text=x.Memo;
            Get<Border>("MemoPanel").Visibility=Show(x.Memo!="");
            string original=string.Join("\r\n",new[]{x.Alias=="" && x.CampaignSet==null?"":x.Title,x.Original,x.Author==""?"":Ui.T("作者标注  ")+x.Author}.Where(v=>v!="").Distinct());
            Text("OriginalHead").Visibility=Field("Original").Visibility=Show(original.Length>0);
            Field("Original").Text=original;
            Text("Evidence").Text=x.Evidence;
            Text("Evidence").Visibility=Visibility.Collapsed;
            Button("MoreEvidence").Content=Ui.T("查看识别依据  ⌄");
            Button("MoreEvidence").Visibility=Show(x.Evidence!="");
            Field("Location").Text=x.Path;
            Text("Meta").Text=string.Join("    ·    ",new[]{x.Bytes<0?"":x.Size,x.PackInfo==null?"":x.PackInfo.Assets.ToString("N0")+Ui.T(" 个资源"),x.Modified==default(DateTime)?"":Ui.T("修改于 ")+x.Modified.ToString("yyyy-MM-dd")}.Where(v=>v!=""));
            Text("Meta").Visibility=Show(Text("Meta").Text!="");
            Button("Steam").Visibility=Show(x.WorkshopId.Length>0);
            Button("GoConflict").Visibility=Show(x.Overlaps>0);
            Button("GoConflict").Content=x.Overlaps+Ui.T(" 项资源重叠  →");
            Button("GoConfig").Visibility=Show(RelatedConfig(x)!=null);
            PickChapter(x);
            Button("Withdraw").Visibility=Show(!multi && x.Removable);
            Button("GoRemoval").Visibility=Show(x.RemovalRecord!="");
            Button("GoAdmins").Visibility=Show(x.Module && (x.PathName.StartsWith("admin",StringComparison.OrdinalIgnoreCase) || Library.Ignore.Equals(x.PathName,"basebans.smx")));
            Button("Favorite").Content=x.Star?"\uE735":"\uE734";
            Button("Favorite").ToolTip=x.Star?Ui.T("取消收藏"):Ui.T("加入收藏");
            Button("Favorite").SetResourceReference(Control.ForegroundProperty,x.Star?"Accent":"Sub");
            var pic=Get<Image>("Cover");
            pic.Source=x.Thumb;
            Get<Image>("BackCover").Source=pic.Source;
            Get<Border>("Art").Visibility=Show(pic.Source!=null);
            Tab(false); fileQuery.Clear();
            Get<ScrollViewer>("InfoPanel").ScrollToTop();
        }
        internal static BitmapSource Picture(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (!Library.Plain(path)) return null;
                using (var s = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (s.Length > 33554432 || s.Length < 12) return null;
                    int a = s.ReadByte(), b = s.ReadByte();
                    if (!((a == 255 && b == 216) || (a == 137 && b == 80) || (a == 71 && b == 73))) return null;
                    s.Position = 0;
                    var frame = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                    int w=frame.PixelWidth, h=frame.PixelHeight;
                    if (h > 4096 || w > 4096 || w<1 || h<1) return null;
                    s.Position = 0;
                    var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad;
                    img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    img.StreamSource = s;
                    if (w >= h) img.DecodePixelWidth = Math.Min(582,w); else img.DecodePixelHeight = Math.Min(460,h);
                    img.EndInit(); img.Freeze(); return img;
                }
            }
            catch (Exception) { return null; } // 无效封面不能阻断其余内容的浏览。
        }
        private void Report()
        {
            if(data==null)return;
            string body=data.Root+Ui.T("\r\n\r\nJSGME 旧包 ")+data.Packages+Ui.T("   ·   已匹配 ")+data.MatchedPackages+Ui.T(" 包 / ")+data.MatchedFiles+Ui.T(" 个文件")+
                Ui.T("\r\nSourceMod 常规目录 ")+data.ActiveSmx+Ui.T("   ·   停用目录 ")+data.DisabledSmx+Ui.T("\r\n工坊本地包 ")+data.Workshop+Ui.T("   ·   本地附加包 ")+data.LocalVpk+
                Ui.T("\r\n可编辑配置 ")+data.Configs.Count+Ui.T(" 份   ·   ")+data.Configs.Sum(c=>c.Options.Count)+Ui.T(" 个参数\r\n包内资源 ")+data.Indexed+Ui.T(" 条")+(data.PartialIndex?Ui.T("（部分索引）"):"")+
                Ui.T("\r\n\r\n同一项可能出现在多个分类中。开关以清单或插件目录为准，未验证实际加载或线上订阅。常见原版地图默认从内容库隐藏，仍可在游戏文件中查找。")+
                "\r\n\r\n"+(data.Warnings.Count==0?Ui.T("扫描无额外提示。资源重叠和历史日志请查看检查中心。"):string.Join("\r\n\r\n",data.Warnings));
            Review(Ui.T("本次扫描记录"),body,null,false).ShowDialog();
        }
    }

    internal sealed partial class Entry
    {
        bool readImage;
        BitmapSource thumb;
        public BitmapSource Thumb
        {
            get
            {
                if(!readImage){thumb=Desktop.Picture(Picture);readImage=true;}
                return thumb;
            }
        }
        public string GlyphCode=>Module?"\uE74C":Map?"\uE707":Category=="平台"?"\uE968":Category=="配置"?"\uE713":Category=="插件"?"\uE74C":"\uE7B8";
    }
}
