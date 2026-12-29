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
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("L4D2 Desk · 求生之路 2 文件管理器")]
[assembly: AssemblyDescription("外置文件管理、模组与插件、玩法预设、配置、检查与还原")]
[assembly: AssemblyProduct("L4D2 Desk")]
[assembly: AssemblyVersion("0.14.3.0")]
namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        internal readonly Window Window;
        internal T Get<T>(string key) where T : FrameworkElement
        {
            return (T)(Window.FindName(key) ?? throw new InvalidOperationException("界面缺少控件：" + key));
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
        Entry Selected => items.SelectedItem as Entry;
        static readonly string[] Modes = { "全部内容", "旧库 · 文件匹配", "旧库 · 全部包", "Steam 创意工坊", "插件与平台", "配置文件", "地图与战役", "本地附加内容", "待核对", "常规插件文件", "停用插件文件", "手动导入记录", "可切换的内容", "可安装的旧包", "我的收藏", "全部插件文件", "有资源重叠" };


        [STAThread]
        static int Main()
        {
            try
            {
                var argv=Environment.GetCommandLineArgs();
                if(argv.Length>1 && argv[1]=="--desk-render")return RenderBridge.Worker(argv);
                var app = new Application();
                var controller = new Desktop(true);
                controller.Window.Loaded += delegate { if (DeskIndex.Game(controller.root.Text)) controller.Start(); };
                return app.Run(controller.Window);
            }
            catch (Exception ex)
            {
                MessageBox.Show("程序未能继续运行。"+ex.GetBaseException().Message, "L4D2 Desk", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        readonly Preferences preferences;
        internal Desktop():this(false) {}
        internal Desktop(bool remember)
        {
            if(remember)preferences=Preferences.ReadLocal();
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) Window = (Window)XamlReader.Load(s);
            var area = SystemParameters.WorkArea;
            Window.Width = Math.Min(Window.Width, area.Width - 16);
            Window.Height = Math.Min(Window.Height, area.Height - 16);
            if (area.Width < 960 || area.Height < 640) Window.WindowState = WindowState.Maximized;
            root = Field("Root"); query = Field("Query"); fileQuery = Field("FileQuery");
            items = Get<ListBox>("Items"); scope = Get<ComboBox>("Scope");
            detected=DeskIndex.Locate();
            root.Text=preferences!=null && preferences.GameRoot!=""?preferences.GameRoot:detected;
            FindRoot();
            scope.ItemsSource = Modes; scope.SelectedIndex = 0;
            Fill("Sort","常用优先","名称排序","最近修改","文件大小");
            Fill("StateFilter","全部状态","已启用","已停用","可切换","可安装","仅查看","可卸载","已卸载");
            scope.SelectionChanged += delegate { if(!changing){OpenPage("Library"); Filter();} };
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
            root.TextChanged += delegate {FindRoot(); if(data!=null)Tell(SameRoot?"已恢复当前游戏目录。":"路径已改变。重新扫描前，保留原目录的只读结果。");};
            Button("InfoTab").Click += delegate { Tab(false); };
            Button("FilesTab").Click += delegate { Tab(true); };
            Button("Browse").Click += delegate { Choose(); };
            Button("Steam").Click += delegate { OpenSteam(); };
            Button("Issues").Click += delegate { Report(); };
            Button("Reset").Click += delegate { LibraryMode(0,true); };
            Button("Scan").Click += delegate
            {
                if(work==null)Start();
                else if(!writing){work.Cancel(); Button("Scan").IsEnabled = false; Tell("正在取消…");}
            };
            Window.PreviewKeyDown+=Shortcuts;
            Window.Closed+=delegate {closed=true;debounce.Stop();work?.Cancel();CancelTools();};
            ConnectTools();
            ConnectManagement();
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
            catch(Exception ex){Tell("偏好未保存，当前窗口仍可使用。"+ex.Message);}
        }
        private void Choose()
        {
            using (var dlg = new Forms.FolderBrowserDialog { Description = "选择包含 left4dead2.exe 的游戏根目录", ShowNewFolderButton = false })
            {
                if (DeskIndex.Game(root.Text)) dlg.SelectedPath=root.Text;
                if (dlg.ShowDialog() == Forms.DialogResult.OK)
                {
                    string path=dlg.SelectedPath;
                    if(Library.Ignore.Equals(Path.GetFileName(path),"left4dead2") && DeskIndex.Game(Path.GetDirectoryName(path)))path=Path.GetDirectoryName(path);
                    root.Text=path;
                    Start();
                }
            }
        }
        private void OpenSteam()=>OpenWorkshopItem(Selected?.WorkshopId);
        private void OpenWorkshopItem(string id)
        {
            if (id == null || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,19}\z")) return;
            try
            {
                string url = "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id + "&l=schinese";
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { Text("Status").Text = "无法打开 Steam 原页：" + ex.Message; }
        }
        private async void Start(bool applied=false,string selectedLibrary=null)
        {
            if (managing || work != null || (!applied && !MayReplace())) return;
            CancelTools();
            if(!applied){completion="";Notice("");}
            string directory = root.Text;
            var job = work = new CancellationTokenSource();
            RefreshActions();
            Button("Browse").IsEnabled = root.IsEnabled = false;
            Button("Scan").Content = "取消扫描";
            Text("Status").Text = "正在核对目录。扫描期间仍可查看上一次结果。";
            if (data == null) Text("Empty").Text = "正在读取本地文件…";
            var clock = Stopwatch.StartNew();
            long last = -200;
            Action<string> progress = message =>
            {
                long now = clock.ElapsedMilliseconds;
                if (now - last < 100 || job.IsCancellationRequested) return;
                last = now;
                Window.Dispatcher.BeginInvoke(new Action(() => { if (work == job && !closed && !job.IsCancellationRequested) Text("Status").Text = message; }));
            };
            try
            {
                string source=selectedLibrary??data?.LibraryRequest??preferences?.PackageLibrary??"";
                var scanned = await Task.Run(() => Library.Scan(directory, progress, job.Token,source), job.Token);
                job.Token.ThrowIfCancellationRequested();
                if (!closed)
                {
                    bool manual=data!=null && !Library.Ignore.Equals(scanned.Root,data.Root) ||
                        data==null && !Library.Ignore.Equals(scanned.Root,detected) && preferences?.GameRoot!=scanned.Root;
                    if(selectedLibrary!=null && scanned.LibraryProblem!="")
                    {
                        SourceWarning(scanned.LibraryProblem);
                        Tell("未更换插件库，保留原扫描结果。");
                        return;
                    }
                    if(scanned.PackageLibrary!="" && scanned.LibraryProblem=="")scanned.LibraryRequest=scanned.PackageLibrary;
                    Display(scanned, clock.Elapsed.TotalSeconds);
                    if(selectedLibrary!=null)
                    {
                        CollapseSource();OpenPage("Install");
                        Tell(selectedLibrary==""?"已断开外部插件库，游戏和安装源文件均未改动。":"已连接外部插件库，尚未安装任何文件。");
                    }
                    if((manual || selectedLibrary!=null) && DeskIndex.Game(scanned.Root))SavePreferences();
                }
            }
            catch (OperationCanceledException) { Text("Status").Text = "扫描已取消。" + (data != null ? "仍显示上一份结果：" + data.Root : ""); }
            catch (Exception ex)
            {
                string error = ex.GetBaseException().Message;
                Text("Status").Text = data != null ? "扫描失败，仍显示：" + data.Root : "扫描失败，请核对路径。";
                if(applied && completion!="")Notice(completion+"   请重新扫描。",true);
                if (!closed) MessageBox.Show(Window, error, "扫描未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                work = null; job.Dispose();
                RefreshActions();
                Button("Scan").Content = data == null ? "开始扫描" : "重新扫描";
                FindRoot();
                Button("Scan").IsEnabled = Button("Browse").IsEnabled = root.IsEnabled = true;
                if (data == null) Text("Empty").Text = "请确认游戏路径后开始扫描";
            }
        }
        internal void Display(ScanResult result, double seconds)
        {
            bool changed = data == null || !Library.Ignore.Equals(data.Root, result.Root);
            CancelTools();
            changing=true;
            data=result;obsolete=false;root.Text=result.Root;
            supportsPluginImport=SmxImports.HasShelf(data.Root);
            FindRoot();
            SetCounts();
            Button("Issues").IsEnabled=true;
            Button("Scan").Content="重新扫描";
            EndPickedView();multi=false;items.Tag=null;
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
            Tell(scanStatus=data.LockReason!=""?data.LockReason: DateTime.Now.ToString("HH:mm:ss")+"   ·   扫描完成  "+seconds.ToString("0.0")+" 秒     /     "+result.Items.Count+
                " 项内容     /     "+result.Switches.Count+" 组可切换     /     "+result.Indexed.ToString("N0")+" 个包内资源");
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
            string[] keys=query.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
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
            int next=previous==null?-1:rows.FindIndex(x=>Library.Ignore.Equals(x.ItemKey,previous.ItemKey) && x.Module==previous.Module);
            // A material path can match a map query too. Prefer a real chapter without
            // hiding the other results, reordering an explicit sort or selecting a batch.
            if (campaigns && keys.Length>0 && rows.Count>0)
            {
                var scores=rows.Select(e=>e.ChaptersShown.Length==0?0:e.ChaptersShown.Max(c=>c.Score(keys))).ToArray();
                int best=scores.Max();
                if (best>0 && (next<0 || scores[next]<best)) next=Array.IndexOf(scores,best);
            }
            Text("Total").Text=campaigns ? rows.Count+" 个文件   ·   "+rows.Sum(x=>x.ChaptersShown.Length)+" 关" :
                rows.Count+" "+(reviewPicks?"组已选内容":byFile?"个插件文件":"项内容");
            SearchHint(Window.ActualWidth<1010);
            changing=true;
            items.ItemsSource=rows;
            items.SelectedIndex=rows.Count==0?-1:Math.Max(next,0);
            changing=false;
            if(Selected!=null)items.ScrollIntoView(Selected);
            bool emptyPlugins=byFile && data.PluginFiles.Count==0 && data.Setup!=null && rows.Count==0 && keys.Length==0;
            Get<StackPanel>("NoPlugins").Visibility=Show(emptyPlugins);
            Get<Border>("ContentInspect").Visibility=Show(!emptyPlugins);
            Grid.SetColumnSpan(Get<Border>("ContentRows"),emptyPlugins?3:1);
            Text("Empty").Visibility=Show(rows.Count==0 && !emptyPlugins);
            Text("Empty").Text=reviewPicks?"已选内容里没有匹配项。可以清空搜索或返回原列表。":data.Items.Count==0?"没有找到受支持的内容，请核对游戏目录和扫描记录。":
                keys.Length==0 && scope.SelectedIndex==14?"点详情右上角的星标，将常用模组和插件放在这里。":
                keys.Length==0 && scope.SelectedIndex==11?"拖入可信的 VPK、SMX 或 ZIP，也可用右上角的导入按钮。":"没有匹配的结果。请尝试更短的关键词或重置筛选。";
            if(page=="Library")Highlight();
            Details();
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
            if(file)Files();
        }
        private void Files()
        {
            var x=Selected;
            if(x==null || Get<Grid>("FilePanel").Visibility!=Visibility.Visible)return;
            string key=fileQuery.Text.Trim();
            var lines=x.Files.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries).AsEnumerable();
            if(x.Assets!=null)lines=lines.Concat(new[]{"","VPK 内部资源"}).Concat(x.Assets.Items.Select(a=>a.Caption));
            string[] matched=lines.Where(v=>v.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            Text("FileTotal").Text=matched.Length+" 行"+(matched.Length>2000?"  ·  显示前 2,000 行，请缩小范围":"")+(x.Assets!=null && x.Assets.Truncated?"  ·  部分索引":"");
            Field("Files").Text=matched.Length==0?"没有对应文件记录。":string.Join(Environment.NewLine,matched.Take(2000));
            Field("Files").ScrollToHome();
        }
        private void Details()
        {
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
            Text("Desc").Text=x.Description.Length>0?x.Description:"尚无可靠的功能说明。";
            Text("Origin").Text=x.Origin;
            Text("Origin").Visibility=Show(x.Origin!="");
            Text("Memo").Text=x.Memo;
            Get<Border>("MemoPanel").Visibility=Show(x.Memo!="");
            string original=string.Join("\r\n",new[]{x.Alias=="" && x.CampaignSet==null?"":x.Title,x.Original,x.Author==""?"":"作者标注  "+x.Author}.Where(v=>v!="").Distinct());
            Text("OriginalHead").Visibility=Field("Original").Visibility=Show(original.Length>0);
            Field("Original").Text=original;
            Text("Evidence").Text=x.Evidence;
            Text("Evidence").Visibility=Visibility.Collapsed;
            Button("MoreEvidence").Content="查看识别依据  ⌄";
            Button("MoreEvidence").Visibility=Show(x.Evidence!="");
            Field("Location").Text=x.Path;
            Text("Meta").Text=string.Join("    ·    ",new[]{x.Bytes<0?"":x.Size,x.PackInfo==null?"":x.PackInfo.Assets.ToString("N0")+" 个资源",x.Modified==default(DateTime)?"":"修改于 "+x.Modified.ToString("yyyy-MM-dd")}.Where(v=>v!=""));
            Text("Meta").Visibility=Show(Text("Meta").Text!="");
            Button("Steam").Visibility=Show(x.WorkshopId.Length>0);
            Button("GoConflict").Visibility=Show(x.Overlaps>0);
            Button("GoConflict").Content=x.Overlaps+" 项资源重叠  →";
            Button("GoConfig").Visibility=Show(RelatedConfig(x)!=null);
            PickChapter(x);
            Button("Withdraw").Visibility=Show(!multi && x.Removable);
            Button("GoRemoval").Visibility=Show(x.RemovalRecord!="");
            Button("GoAdmins").Visibility=Show(x.Module && (x.PathName.StartsWith("admin",StringComparison.OrdinalIgnoreCase) || Library.Ignore.Equals(x.PathName,"basebans.smx")));
            Button("Favorite").Content=x.Star?"\uE735":"\uE734";
            Button("Favorite").ToolTip=x.Star?"取消收藏":"加入收藏";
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
            string body=data.Root+"\r\n\r\nJSGME 旧包 "+data.Packages+"   ·   已匹配 "+data.MatchedPackages+" 包 / "+data.MatchedFiles+" 个文件"+
                "\r\nSourceMod 常规目录 "+data.ActiveSmx+"   ·   停用目录 "+data.DisabledSmx+"\r\n工坊本地包 "+data.Workshop+"   ·   本地附加包 "+data.LocalVpk+
                "\r\n可编辑配置 "+data.Configs.Count+" 份   ·   "+data.Configs.Sum(c=>c.Options.Count)+" 个参数\r\n包内资源 "+data.Indexed+" 条"+(data.PartialIndex?"（部分索引）":"")+
                "\r\n\r\n同一项可能出现在多个分类中。开关以清单或插件目录为准，未验证实际加载或线上订阅。常见原版地图默认从内容库隐藏，仍可在游戏文件中查找。"+
                "\r\n\r\n"+(data.Warnings.Count==0?"扫描无额外提示。资源重叠和历史日志请查看检查中心。":string.Join("\r\n\r\n",data.Warnings));
            Review("本次扫描记录",body,null,false).ShowDialog();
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
