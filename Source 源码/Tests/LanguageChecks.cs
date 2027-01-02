#if VERIFICATION
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace L4D2Desk
{
    // Each package gets a fresh copy of this test assembly. Run it twice so
    // locale selection, embedded resources and static view models start cold.
    internal static class LanguageChecks
    {
        const string Worker = "L4D2_DESK_LANGUAGE_FIXTURE";
        static void Check(bool ok,string what)
        {
            if (!ok) throw new InvalidOperationException("FAIL " + what);
            Console.WriteLine("PASS " + what);
        }

        [STAThread]
        static int Main()
        {
            try
            {
                // A hidden worker has a redirected stream but no console code page.
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
                string home=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
                string scratch=Path.Combine(Environment.CurrentDirectory,@"Scratch 临时\L4D2") + "\\";
                if (!home.StartsWith(scratch,StringComparison.OrdinalIgnoreCase) ||
                    new DriveInfo(Path.GetPathRoot(home)).DriveType!=DriveType.Fixed || !Library.Plain(home))
                    throw new InvalidOperationException("Language checks require a local scratch build.");
                var args=Environment.GetCommandLineArgs();
                if (args.Length==1)
                {
                    Package(home,false);
                    Package(home,true);
                    Console.WriteLine("LANGUAGE CHECKS PASS");
                    return 0;
                }
                string id=Environment.GetEnvironmentVariable(Worker);
                Guid guid;
                if (args.Length!=3 || !Guid.TryParseExact(id,"N",out guid) || Path.GetFileName(home)!="lang-"+id ||
                    (args[1]!="first" && args[1]!="restore") || (args[2]!="en" && args[2]!="zh-CN"))
                    throw new InvalidOperationException("Invalid language fixture.");
                Probe(home,args[1]=="first",args[2]=="en");
                return 0;
            }
            catch(Exception ex) { Console.WriteLine(ex);return 1; }
        }

        static void Package(string parent,bool english)
        {
            string id=Guid.NewGuid().ToString("N");
            string home=Path.Combine(parent,"lang-"+id);
            if (Directory.Exists(home) || File.Exists(home)) throw new IOException("Fixture already exists.");
            Directory.CreateDirectory(home);
            if (!Library.Plain(home)) throw new IOException("Invalid language fixture directory.");
            string exe=Path.Combine(home,"LanguageChecks.exe");
            File.Copy(Assembly.GetExecutingAssembly().Location,exe);
            string marker=Path.Combine(home,"Language.txt");
            if (english) File.WriteAllText(marker,"en\r\n",new UTF8Encoding(false));
            Run(exe,id,"first",english);
            Run(exe,id,"restore",!english);
            Check(english ? File.ReadAllText(marker)=="en\r\n" : !File.Exists(marker),"package default left intact");
        }

        static void Run(string exe,string id,string phase,bool english)
        {
            var start=new ProcessStartInfo(exe,phase+(english?" en":" zh-CN")) {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.CurrentDirectory,
                RedirectStandardOutput=true,StandardOutputEncoding=new UTF8Encoding(false)
            };
            start.EnvironmentVariables[Worker]=id;
            using(var child=Process.Start(start))
            {
                var log=child.StandardOutput.ReadToEndAsync();
                if (!child.WaitForExit(60000))
                {
                    child.Kill();
                    throw new TimeoutException("Language probe timed out.");
                }
                Console.Write(log.GetAwaiter().GetResult());
                Check(child.ExitCode==0,phase+(english?" en":" zh-CN")+" in a separate process");
            }
        }

        static void Probe(string home,bool first,bool english)
        {
            string data=Path.Combine(home,"L4D2Desk-Data");
            string desktop=Path.Combine(data,"desktop.dat"), language=Path.Combine(data,"language.txt");
            string packages=Path.Combine(home,"JS-MODS");
            Check(first ? !Directory.Exists(data) : Library.Plain(data) && Library.Plain(desktop) && Library.Plain(language),
                "isolated portable preferences");
            Ui.SetCulture();
            string culture=english?"en-US":"zh-CN";
            Check(Ui.English==english && CultureInfo.CurrentUICulture.Name==culture &&
                CultureInfo.DefaultThreadCurrentUICulture.Name==culture,"startup language "+culture);
            var prefs=Preferences.ReadLocal();
            Check(first ? !prefs.Light && prefs.PackageLibrary=="" : prefs.Light && prefs.PackageLibrary==packages,
                "theme and package library survive language changes");
            string before=first?null:SafeFiles.Hash(desktop);
            new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var ui=new Desktop(false);
            Check(!ui.Window.IsVisible && ui.Get<TextBox>("Root").Text=="" &&
                ui.Window.Language.IetfLanguageTag.Equals(culture,StringComparison.OrdinalIgnoreCase),
                "unshown shell without game discovery");
            Shell(ui,english);
            if (first)
            {
                Fixtures(ui,home,english);
                if (english) CampaignParts(ui,home);
                MapPicker(ui,home,english);
                Check(!Directory.Exists(data),"first launch and preview do not create portable data");
                prefs.Save("",true,packages);
                before=SafeFiles.Hash(desktop);
            }
            ui.Window.Close();
            // Do not click the switch, which asks for confirmation and reopens the product.
            Preferences.SaveLanguage(!english);
            Check(Ui.English==english && Preferences.StartInEnglish()!=english &&
                File.ReadAllText(language).Trim()==(english?"zh-CN":"en"),"saved choice applies on next startup only");
            Check(SafeFiles.Hash(desktop)==before && Directory.GetFileSystemEntries(data).Length==2,
                "language save preserves desktop.dat without temporary files");
        }

        static void Shell(Desktop ui,bool en)
        {
            var toggle=ui.Get<Button>("SwitchLanguage");
            Check((string)toggle.ToolTip==(en?"Switch to Simplified Chinese":"切换到英文") &&
                AutomationProperties.GetName(toggle)==(string)toggle.ToolTip,"language switch and accessible name");
            var update=ui.Get<Button>("UpdateCheck");
            Check(!update.IsEnabled && AutomationProperties.GetName(update)==(en?"Check for updates on GitHub":"检查 GitHub 更新"),
                "localized update button stays offline in a verification shell");
            Check(ui.Get<TextBlock>("LabelLibrary").Text==(en?"Library":"内容库") &&
                ui.Get<TextBlock>("PageTitle").Text==ui.Get<TextBlock>("LabelLibrary").Text &&
                (string)ui.Get<Button>("Scan").Content==(en?"Scan now":"开始扫描") &&
                (string)ui.Get<Button>("Help").Content==(en?"User guide":"使用指南"),"XAML and controller labels");
            Check((string)ui.Get<ComboBox>("Scope").Items[6]==(en?"Maps & campaigns":"地图与战役") &&
                (string)ui.Get<ComboBox>("StateFilter").Items[2]==(en?"Disabled":"已停用") &&
                (string)ui.Get<ComboBox>("Sort").SelectedItem==(en?"Most used":"常用优先"),"filter choices");
            var backend=ui.Get<ComboBox>("RenderBackend");
            Check(AutomationProperties.GetName(backend)==(en?"Renderer":"渲染方式") &&
                (string)backend.Items[1]==(en?"64-bit Vulkan":"64 位 Vulkan") &&
                (string)backend.Items[2]==(en?"Stock baseline":"原版对照"),"renderer choices without probing");
            Topic(ui,en?"Getting started":"第一次使用",true);
        }

        static void Topic(Desktop ui,string expected,bool checkMenu=false)
        {
            // Use the F1 guide factory directly. No Show, dispatcher loop or modal interaction.
            var guide=ui.Guide();
            try
            {
                var menu=(ListBox)guide.FindName("GuideTopics");
                var body=(TextBox)guide.FindName("GuideBody");
                var search=(TextBox)guide.FindName("GuideSearch");
                if (checkMenu)
                {
                    // Check the complete set, including pages whose navigation would
                    // start a background file scan, renderer poll or Steam discovery.
                    string[] keys={"第一次使用","插件安装与前置","插件生成文件","启动与渲染","游戏文件","玩法预设","配置编辑",
                        "管理员与本机 UID","检查中心","备份与撤销","地图和战役","插件和旧包","导入 VPK 与 SMX","查找和批量切换"};
                    foreach (string key in keys)
                    {
                        string title=Ui.T(key);
                        Check((!Ui.English || title!=key) && menu.Items.Cast<string>().Count(x=>x==title)==1,
                            "unique F1 chapter "+title);
                    }
                }
                Check(!guide.IsVisible && (string)menu.SelectedItem==expected && !string.IsNullOrWhiteSpace(body.Text),
                    "F1 selects "+expected);
                string original=body.Text;
                search.Text=expected.ToUpperInvariant();
                Check((string)menu.SelectedItem==expected && body.Text==original,"guide search "+expected);
            }
            finally { guide.Close(); }
        }

        static void FileResults(Desktop ui,Entry sample,Entry other)
        {
            using(var fixture=new ScanResult())
            {
                var assets=new AssetIndex(fixture);
                for(int i=0;i<9000;i++)assets.Add("materials/test/asset_"+i.ToString("D5")+".vtf",0,i*128);
                string title=Ui.T("VPK 内部资源");
                foreach(string key in new[]{"","asset_0","TEST","asset_08999",".vtf    ·    128 B","missing","0.5 MB"," KB".Trim(),"·",title})
                {
                    var result=RelatedFiles.Build(sample.Files,assets,title,key,CancellationToken.None);
                    var expected=sample.Files.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                        .Concat(new[]{"",title}).Concat(assets.Items.Select(a=>a.Caption))
                        .Where(s=>s.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                    Check(result.Total==expected.Length && result.Body==string.Join(Environment.NewLine,expected.Take(2000)),
                        "large file view preserves count, order and display limit for ["+key+"]");
                }
                var original=sample.Assets;
                var dispatcher=ui.Window.Dispatcher;
                var sync=SynchronizationContext.Current;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                    var list=ui.Get<ListBox>("Items");
                    var body=ui.Get<TextBox>("Files");
                    var query=ui.Get<TextBox>("FileQuery");
                    list.SelectedItem=sample;sample.Assets=assets;
                    ui.Get<Button>("FilesTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(body.Text.Contains("asset_00001") && !body.Text.Contains("asset_08999"),"first page is ready before filtering");
                    var paths=ui.Get<ListBox>("RelatedRows");
                    Check(paths.Visibility==Visibility.Visible && paths.Items.Count==2000 &&
                        body.Visibility==Visibility.Collapsed,"large file list is virtualized by default");
                    var first=paths.Items.Cast<RelatedFiles.Row>().First(x=>x.PathText.EndsWith("asset_00001.vtf",StringComparison.Ordinal));
                    var last=paths.Items.Cast<RelatedFiles.Row>().First(x=>x.PathText.EndsWith("asset_00130.vtf",StringComparison.Ordinal));
                    paths.SelectedItems.Add(last);paths.SelectedItems.Add(first);
                    Check(ui.Get<Button>("CopyRelated").IsEnabled && RelatedFiles.CopyLines(paths)==first.PathText+Environment.NewLine+last.PathText,
                        "copy paths in display order without the size suffix");
                    ui.Get<Button>("FileMode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(body.Visibility==Visibility.Visible && paths.Visibility==Visibility.Collapsed && body.Text.Contains(last.Caption),
                        "plain text mode preserves the complete selectable text");
                    ui.Get<Button>("FileMode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    query.Text="asset_00";query.Text="asset_08999";
                    var frame=new DispatcherFrame();
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
                    var watch=Stopwatch.StartNew();
                    timer.Tick+=delegate{if(body.Text.Contains("asset_08999")||watch.ElapsedMilliseconds>5000)frame.Continue=false;};
                    timer.Start();
                    try{Dispatcher.PushFrame(frame);}
                    finally{timer.Stop();}
                    Check(body.Text==assets.Items.Last().Caption && paths.Items.Count==1 && paths.SelectedItems.Count==0 &&
                        !ui.Get<Button>("CopyRelated").IsEnabled,"only the latest filter can provide new paths to copy");
                    query.Text="asset_00";list.SelectedItem=other;
                    ui.Get<Button>("FilesTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(query.Text=="" && body.Text.Contains("123456.vpk") && !body.Text.Contains("asset_"),
                        "switching entries replaces pending file results");
                }
                finally{sample.Assets=original;SynchronizationContext.SetSynchronizationContext(sync);}
            }
        }

        static void Navigation(Desktop ui,ScanResult data,Entry local,Entry workshop,bool en)
        {
            var scope=ui.Get<ComboBox>("Scope");
            var rows=ui.Get<ListBox>("Items");
            var query=ui.Get<TextBox>("Query");
            var status=ui.Get<ComboBox>("StateFilter");
            var sort=ui.Get<ComboBox>("Sort");
            var root=ui.Get<TextBox>("Root");
            var files=ui.Get<TextBox>("FileQuery");
            var field=ui.Get<TextBox>("QuickQuery");
            var hits=ui.Get<ListBox>("QuickList");
            Action<string> click=name=>ui.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Func<string,Desktop.QuickHit> find=term=>{
                if(ui.Get<Grid>("QuickLayer").Visibility!=Visibility.Visible)click("QuickOpen");
                field.Text=term;
                return (Desktop.QuickHit)hits.SelectedItem;
            };
            const string url="https://steamcommunity.com/sharedfiles/filedetails/?l=english&id=123456#x";
            Check(Desktop.SearchTerms(url).Single()=="123456" &&
                Desktop.SearchTerms("steamcommunity.com/workshop/filedetails?id=123456").Single()=="123456" &&
                Desktop.SearchTerms(url.Replace(".com/",".com.example/")).Single()!="123456" &&
                Desktop.SearchTerms(url.Replace("#","&id=42#")).Single()!="123456" &&
                Desktop.SearchTerms("map demo_local").Single()=="demo_local" &&
                Desktop.SearchTerms("map demo_local;quit").Length==2,"parse only local Workshop IDs and literal map commands");
            Check(ui.Get<Border>("StartPanel").Visibility==Visibility.Collapsed &&
                Desktop.GameInput("\""+Path.Combine(data.Root,"left4dead2.exe")+"\"")==data.Root &&
                Desktop.GameInput(Path.Combine(data.Root,"left4dead2") + "\\")==data.Root &&
                Desktop.GameInput(local.Path)==local.Path,"game root from executable or content folder only");
            click("NavWorkshopNav");query.Text=url;ui.Filter();
            Check(rows.Items.Count==1 && rows.SelectedItem==workshop,"URL locates a Workshop entry without opening the link");
            status.SelectedIndex=2;sort.SelectedIndex=3;
            click("FilesTab");files.Text="demo_workshop";
            click("NavCampaign");click("Reset");
            query.Text="map demo_local";ui.Filter();
            Check(scope.SelectedIndex==6 && rows.SelectedItem==local && rows.Items.Count==1 &&
                ui.Get<Button>("PlanMap").IsEnabled,"select map by pasted command");
            click("NavWorkshopNav");
            Check(rows.SelectedItem==workshop && query.Text==url && status.SelectedIndex==2 && sort.SelectedIndex==3 &&
                ui.Get<Grid>("FilePanel").Visibility==Visibility.Visible && files.Text=="demo_workshop",
                "sidebar restores filters, order, selected entry, tab and file filter");
            ui.Display(data,0);
            Check(query.Text==url && rows.SelectedItem==workshop && files.Text=="demo_workshop" &&
                ui.Get<Grid>("FilePanel").Visibility==Visibility.Visible,"same-root refresh restores the file view");
            click("Reset");
            Check(scope.SelectedIndex==3 && status.SelectedIndex==0 && sort.SelectedIndex==0 && query.Text=="" &&
                ui.Get<Grid>("FilePanel").Visibility==Visibility.Collapsed,"reset keeps the current section");
            query.Text="unlisted_72408";ui.Filter();
            Check(rows.Items.Count==0 && ui.Get<ScrollViewer>("EmptyView").Visibility==Visibility.Visible &&
                ui.Get<Button>("EmptySecond").Visibility==Visibility.Visible,"no results offers a wider search");
            click("EmptyAction");
            Check(scope.SelectedIndex==3 && rows.SelectedItem==workshop && query.Text=="","clear query without leaving the section");
            click("NavCampaign");click("Reset");
            rows.SelectedItem=local;
            Check(ui.StageChapter() && ui.Get<TextBlock>("PlanCommand").Text=="map demo_local" &&
                ui.Get<Border>("PlannedMap").Visibility==Visibility.Visible,"enabled chapter sets launch map without launching");
            click("NavWorkshopNav");click("BackToMap");
            Check(scope.SelectedIndex==6 && rows.SelectedItem==local && (string)ui.Get<Button>("CopyMap").ToolTip=="map demo_local",
                "return to selected chapter even after changing sections");
            click("DismissPlan");
            Check(ui.Get<Border>("PlannedMap").Visibility==Visibility.Collapsed && ui.Get<TextBlock>("PlanCommand").Text=="",
                "dismissed chapter clears the command");
            Check(ui.StageChapter(),"a dismissed map can be set again");
            root.Text=data.Root+"_other";
            Check(ui.Get<Button>("RestoreRoot").Visibility==Visibility.Visible &&
                ui.Get<Border>("PlannedMap").Visibility==Visibility.Collapsed && !ui.StageChapter(),"path edit clears the selected map");
            click("RestoreRoot");
            Check(root.Text==data.Root && ui.Get<Button>("RestoreRoot").Visibility==Visibility.Collapsed,"restore scanned path");
            Check(find("").Destination=="Campaign" && hits.Items.Count==16 &&
                hits.Items.OfType<Desktop.QuickHit>().Select(h=>h.Destination).Distinct().Count()==16 &&
                (string)ui.Get<Button>("PlanMap").Content==(en?"Set launch map":"设为启动地图"),"localized quick routes and map handoff");
            Check(find("uid").Destination=="Admins" && find("vulkan").Destination=="Render" &&
                find("尸潮控制").Destination=="Render" && find("64 位渲染 + 大尸潮增强").Destination=="Presets" &&
                find("清理残留").Destination=="Outputs" && find("JSGME").Destination=="Install","feature aliases in both languages");
            Check(find(url).Item==workshop,"Workshop URL in Quick find");
            var hit=find("map demo_workshop");
            Check(hit.Chapter=="demo_workshop" && hit.Item==workshop && !hit.FullSearch,"rank exact chapter first");
            ui.OpenQuickResult();
            Check(scope.SelectedIndex==6 && rows.SelectedItem==workshop && query.Text=="" &&
                !ui.Get<Button>("PlanMap").IsEnabled && !ui.StageChapter() && ui.Get<Button>("CopyMap").IsEnabled &&
                ui.Get<Grid>("QuickLayer").Visibility==Visibility.Collapsed,"disabled map allows copying only");
            Check(find("off.smx").Item?.Module==true,"individual plugin file in Quick find");
            ui.OpenQuickResult();
            Check(scope.SelectedIndex==15 && ((Entry)rows.SelectedItem).Title=="off.smx","reveal the disabled plugin");
            var active=data.PluginFiles.Single(x=>x.Title=="active.smx");
            var twin=new Entry{Title=active.Title,Source=active.Source,Status="停用目录",Path=Path.Combine(Path.GetDirectoryName(active.Path),@"disabled\active.smx")};
            data.PluginFiles.Add(twin);
            try
            {
                ui.Filter();rows.SelectedItem=twin;
                click("FilesTab");files.Text="disabled";
                click("NavWorkshopNav");click("NavPlugins");
                Check(rows.SelectedItem==twin && files.Text=="disabled","preserve the exact plugin path when active and disabled names match");
                click("NavWorkshopNav");
            }
            finally{data.PluginFiles.Remove(twin);}
            Check(find("no_match_184602").FullSearch,"fallback to full library search");
            ui.OpenQuickResult();
            Check(scope.SelectedIndex==0 && query.Text=="no_match_184602" && rows.Items.Count==0,"carry query into full search");
            click("Reset");
            var selected=rows.SelectedItem;
            find("settings");click("QuickClose");
            Check(rows.SelectedItem==selected && ui.Get<Grid>("QuickLayer").Visibility==Visibility.Collapsed,"closing search leaves selection intact");
            click("NavWorkshopNav");click("Reset");click("Multi");
            query.Text="123456";ui.Filter();click("SelectVisible");click("ViewPicks");
            Check(scope.Visibility==Visibility.Collapsed && query.Text=="" && rows.Items.Count==1,"review picked groups");
            query.Text="unknown";ui.Filter();click("EmptyAction");
            Check(rows.Items.Count==1 && workshop.Picked,"empty review keeps selections");
            click("ViewPicks");
            Check(scope.Visibility==Visibility.Visible && rows.SelectedItem==workshop && query.Text=="123456",
                "review restores the previous query and selection");
            click("Multi");click("Reset");click("NavLibrary");click("Reset");
            FileResults(ui,local,workshop);
            ui.OpenPage("Install");
            var filter=ui.Get<TextBox>("SetupQuery");
            filter.Text="none_184602";
            click("ResetSetupSearch");
            Check(filter.Text=="" && ui.Get<ComboBox>("SetupKind").SelectedIndex==0,"clear plugin search and state together");
        }

        static void Fixtures(Desktop ui,string home,bool en)
        {
            string root=Path.Combine(home,"Fixture"), addons=Path.Combine(root,@"left4dead2\addons");
            if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Fixture already exists.");
            string workshop=Path.Combine(addons,"workshop"), plugins=Path.Combine(addons,@"sourcemod\plugins");
            Directory.CreateDirectory(workshop);
            Directory.CreateDirectory(Path.Combine(plugins,"disabled"));
            File.WriteAllText(Path.Combine(root,"left4dead2.exe"),"");
            File.WriteAllText(Path.Combine(root,@"left4dead2\gameinfo.txt"),"fixture");
            ui.DropGame(new[]{Path.Combine(plugins,"active.smx")});
            Check(ui.Get<Border>("StartPanel").Visibility==Visibility.Visible &&
                ui.Get<TextBox>("Root").Text=="","initial drop rejects content before game selection");
            File.WriteAllBytes(Path.Combine(addons,"本地战役.vpk"),Verify.Bundle(1,false,"demo_local"));
            File.WriteAllBytes(Path.Combine(workshop,"123456.vpk"),Verify.Bundle(2,true,"demo_workshop"));
            File.WriteAllText(Path.Combine(plugins,"active.smx"),"fixture");
            File.WriteAllText(Path.Combine(plugins,@"disabled\off.smx"),"fixture");
            string manifest=Path.Combine(root,SafeFiles.Checklist);
            // These UTF-8 bytes are also valid GBK with a different filename.
            // Mark the intended encoding so the manifest can safely be previewed.
            File.WriteAllText(manifest,"\"AddonList\" { \"本地战役.vpk\" \"1\" \"workshop\\123456.vpk\" \"0\" }",
                new UTF8Encoding(true,true));
            var before=Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(s=>s,s=>SafeFiles.Hash(s));
            using(var result=Library.Scan(root,s=>{},CancellationToken.None))
            {
                Check(result.ChecklistError=="","read fixture manifest "+result.ChecklistError);
                var local=result.Items.Single(x=>x.AddonKey=="本地战役.vpk");
                var mod=result.Items.Single(x=>x.WorkshopId=="123456");
                Check(local.Enabled==true && !local.Switchable && mod.Enabled==false && mod.Switchable &&
                    mod.ActionName=="启用模组" && mod.Source=="创意工坊","stable source and action identifiers");
                local.Alias="内容库";local.Memo="已停用";
                ui.Display(result,0);
                var rows=ui.Get<ListBox>("Items");
                var scope=ui.Get<ComboBox>("Scope");
                rows.SelectedItem=local;
                Check(ui.Get<TextBlock>("TitleText").Text=="内容库" && ui.Get<TextBlock>("Memo").Text=="已停用" &&
                    ui.Get<TextBox>("Location").Text==local.Path && ui.Get<TextBlock>("Badge").Text==(en?"Enabled":"已启用"),
                    "user alias, memo and file path remain literal");
                scope.SelectedIndex=3;
                Topic(ui,en?"Search & batch edit":"查找和批量切换");
                Check(rows.Items.Count==1 && rows.SelectedItem==mod && ui.Get<TextBlock>("TitleText").Text=="测试战役" &&
                    ui.Get<TextBlock>("Desc").Text=="地图简介" && ui.Get<TextBox>("Original").Text.Contains("作者甲") &&
                    ui.Get<TextBlock>("Source").Text.StartsWith(en?"Workshop":"创意工坊",StringComparison.Ordinal),
                    "Workshop filter, localized source and untouched VPK metadata");
                string state=en?"Disabled":"已停用",action=en?"Enable mod":"启用模组";
                Check(ui.Get<TextBlock>("Badge").Text==state && (string)ui.Get<Button>("Manage").Content==action+"…",
                    "localized detail state and action");
                var row=(FrameworkElement)rows.ItemTemplate.LoadContent();
                row.DataContext=mod;
                // The detached template has no presentation source. Give WPF a
                // layout pass to attach its bindings without showing a window.
                row.Measure(new Size(460,110));
                row.Arrange(new Rect(0,0,460,110));
                row.UpdateLayout();
                var badge=(TextBlock)LogicalTreeHelper.FindLogicalNode(row,"State");
                badge.GetBindingExpression(TextBlock.TextProperty).UpdateTarget();
                Check(badge.Text==state,"localized WPF item-template binding");
                var plan=ContentActions.Toggle(result,mod);
                var change=plan.Changes.Single();
                Check(plan.Title.StartsWith(action,StringComparison.Ordinal) && change.Kind=="list" &&
                    change.To==SafeFiles.Checklist && AddonListEditor.Read(change.Bytes)[mod.AddonKey],
                    "localized preview enables the same Workshop key without applying");
                scope.SelectedIndex=6;
                Topic(ui,en?"Maps & campaigns":"地图和战役");
                var query=ui.Get<TextBox>("Query");
                query.Text=state+" demo_workshop";ui.Filter();
                Check(rows.Items.Count==1 && rows.SelectedItem==mod &&
                    (string)ui.Get<Button>("CopyMap").ToolTip=="map demo_workshop","localized search and literal map command");
                query.Clear();
                scope.SelectedIndex=9;
                Check(rows.Items.Count==1 && ((Entry)rows.SelectedItem).Title=="active.smx" &&
                    ui.Get<TextBlock>("Badge").Text==(en?"Active folder":"常规目录"),"active SMX filter");
                scope.SelectedIndex=10;
                Check(rows.Items.Count==1 && ((Entry)rows.SelectedItem).Title=="off.smx" &&
                    ui.Get<TextBlock>("Badge").Text==(en?"Disabled folder":"停用目录"),"disabled SMX filter");
                Topic(ui,en?"Plugins & packages":"插件和旧包");
                scope.SelectedIndex=7;
                Topic(ui,en?"Import VPK & SMX":"导入 VPK 与 SMX");
                ui.OpenPage("Install");Topic(ui,en?"Plugin dependencies":"插件安装与前置");
                ui.OpenPage("Outputs");Topic(ui,en?"Generated files":"插件生成文件");
                ui.OpenPage("Presets");Topic(ui,en?"Presets":"玩法预设");
                ui.OpenPage("Settings");Topic(ui,en?"Settings":"配置编辑");
                ui.OpenPage("Inspect");Topic(ui,en?"Diagnostics":"检查中心");
                ui.OpenPage("History");Topic(ui,en?"Backups & undo":"备份与撤销");
                Navigation(ui,result,local,mod,en);
            }
            Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==before.Count &&
                before.All(x=>SafeFiles.Hash(x.Key)==x.Value),"synthetic files unchanged after browsing and preview");
        }

        static void MapPicker(Desktop ui,string home,bool en)
        {
            var root=Path.Combine(home,"Picker");
            string game=Path.Combine(root,"left4dead2"),addons=Path.Combine(game,"addons");
            var workshop=Directory.CreateDirectory(Path.Combine(addons,"workshop")).FullName;
            var valid=new byte[1036];Encoding.ASCII.GetBytes("VBSP").CopyTo(valid,0);
            string bsp(string folder,string id,byte[] bytes=null)
            {
                var dir=Directory.CreateDirectory(Path.Combine(root,folder,"maps")).FullName;
                var file=Path.Combine(dir,id+".bsp");
                File.WriteAllBytes(file,bytes??valid);
                return file;
            }
            bsp("left4dead2","c1m2_streets");
            bsp("left4dead2","c1m1_hotel");
            bsp("left4dead2","c1m3_mall",new byte[1036]);
            bsp("left4dead2","credits");
            bsp("left4dead2_dlc3","c13m2_southpinestream");
            bsp("left4dead2_dlc1","extra_custom");
            bsp("update","c14m2_lighthouse");
            bsp(@"left4dead2\downloads","downloaded");
            bsp("left4dead2","bad;quit");
            bsp("left4dead2","short",new byte[4]);
            var manifest=Path.Combine(game,"addonlist.txt");
            string states=@"AddonList { ""740.vpk"" ""1"" ""workshop\469986973.vpk"" ""1"" ""off.vpk"" ""0"" ""broken.vpk"" ""1"" }";
            File.WriteAllText(manifest,states);
            File.WriteAllBytes(Path.Combine(addons,"740.vpk"),CampaignChecks.Pack("AddonInfo { addontitle \"River +quit\" }",
                "mission { modes { coop { 1 { Map river_z DisplayName Bridge } 2 { Map river_a } 3 { Map phantom } } } }",
                new[]{"river_a","river_z","fail;quit"}));
            File.WriteAllBytes(Path.Combine(workshop,"469986973.vpk"),CampaignChecks.Pack("AddonInfo { addontitle 13 }",null,new[]{"range"}));
            File.WriteAllBytes(Path.Combine(addons,"off.vpk"),CampaignChecks.Pack("AddonInfo { addontitle Off }",null,new[]{"off"}));
            File.WriteAllBytes(Path.Combine(addons,"broken.vpk"),CampaignChecks.Pack(
                "AddonInfo { addontitle \"Bay Part 1/2\" addonauthor Tester }",null,new[]{"bay"}));
            var token=CancellationToken.None;
            LaunchMap[] maps()=>LaunchMap.Discover(root,token);
            void rejects(Action action,string name)
            {
                try{action();}catch(InvalidDataException){Check(true,name);return;}
                throw new InvalidOperationException(name);
            }
            var index=maps();
            Check(index.Where(x=>x.Source==LaunchMap.Origin.Official).Select(x=>x.Id).SequenceEqual(
                new[]{"c1m1_hotel","c1m2_streets","c13m2_southpinestream","c14m2_lighthouse"}),
                "only installed BSP headers from base, DLC and update in campaign order");
            Check(index.Count(x=>x.Available)==9&&index.Length==11&&
                index.Where(x=>x.Owner?.AddonKey=="740.vpk").Select(x=>x.Id).SequenceEqual(new[]{"river_z","river_a"})&&
                index.Any(x=>x.Id=="extra_custom"&&x.Source==LaunchMap.Origin.Local)&&
                index.Any(x=>x.Id=="downloaded"&&x.Available)&&index.Single(x=>x.Id=="range").Campaign!="13",
                "detected imports, Workshop catalog, manifest order, unsupported and missing names excluded");
            Check(index.Where(x=>x.Available).All(x=>LaunchMap.IsKey(x.Key))&&
                index.Where(x=>!x.Available).All(x=>x.Key==null&&x.Problem!=""),"disabled and incomplete sets cannot be launched");
            var river=index.Single(m=>m.Id=="river_z");
            Check(LaunchMap.Resolve(root,river.Key).Command=="map river_z"&&
                LaunchMap.SteamUrl(null)=="steam://rungameid/550"&&
                Uri.UnescapeDataString(LaunchMap.SteamUrl(river))=="steam://run/550//+sv_lan 1 +wait 9000 +map river_z/",
                "Steam launch uses only the actual map ID and leaves menu launches unchanged");
            var range=index.Single(m=>m.Id=="range");
            Check(Uri.UnescapeDataString(LaunchMap.SteamUrl(river,false))=="steam://run/550//+sv_lan 1 +map river_z/"&&
                Uri.UnescapeDataString(LaunchMap.SteamUrl(range,false))=="steam://run/550//+sv_lan 1 +wait 9000 +map range/"&&
                MapStart.SteamWait(root),"Steam can skip the delay only on a clear local launch, never adds a config");
            rejects(()=>MapStart.Prepare(root,range,60,Array.Empty<string>()),"refuse a Workshop map if its owner was disabled immediately before launching");
            var args=RenderBridge.BuildArgs(false,false,false,false,null,true,false,60,false,river);
            Check(args=="-insecure -windowed -vulkan -novid +fps_max 60 +sv_lan 1 +map river_z"&&
                RenderBridge.BuildArgs(false,true,false,false,null,map:river).EndsWith(" +map river_z")&&
                !RenderBridge.BuildArgs(false,false,false,true,null,map:river).Contains("-vulkan"),
                "D3D9, Vulkan and stock comparison share literal map only, no quick exit or title injection");
            rejects(()=>RenderBridge.Arguments(true,false,true,0,river),"Hotel test cannot inherit the selected map");
            rejects(()=>LaunchMap.Resolve(root,"map river_z"),"no raw map command reaches launch worker");
            var saved=SynchronizationContext.Current;
            var dispatcher=ui.Window.Dispatcher;
            void click(string id)=>ui.Get<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var levels=ui.Get<ListBox>("MapLevels");
            var search=ui.Get<TextBox>("MapSearch");
            var apply=ui.Get<Button>("MapApply");
            void open()
            {
                click("StartPlace");click("PickMap");
                var sw=Stopwatch.StartNew();
                while(!apply.IsEnabled&&sw.ElapsedMilliseconds<5000)
                {
                    var frame=new DispatcherFrame();
                    dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
                    Dispatcher.PushFrame(frame);Thread.Sleep(3);
                }
                Check(ui.Get<Grid>("MapLayer").Visibility==Visibility.Visible&&apply.IsEnabled&&
                    (string)apply.Content==(en?"Use this map":"选定地图"),"asynchronous map picker loaded and localized");
            }
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                using(var data=Library.Scan(root,s=>{},token))
                {
                    ui.Display(data,0);
                    Check(ui.Window.FindName("RenderMap")==null&&ui.Get<TextBlock>("PlaceLabel").Text==(en?"Main menu":"主菜单"),
                        "sidebar destination replaces renderer drop-down");
                    click("StartPlace");click("PickMap");click("MapCancel");
                    open();
                    click("MapsOfficial");search.Text="map c1m2_streets coop";
                    Check(levels.Items.Count==1&&((LaunchMap)levels.SelectedItem).Id=="c1m2_streets","paste console command in picker");
                    search.Clear();click("MapsWorkshop");
                    Check(levels.Items.Count==1&&((LaunchMap)levels.SelectedItem).Id=="range","Workshop filter");
                    click("MapsLocal");search.Text=@"maps\river_z.bsp";
                    Check(levels.Items.Count==1&&((LaunchMap)levels.SelectedItem).Name=="Bridge","local VPK and chapter label");
                    search.Text="unknown_726201";
                    Check(!apply.IsEnabled&&levels.Items.Count==0&&ui.Get<StackPanel>("MapsEmpty").Visibility==Visibility.Visible,
                        "empty search clears previous selection");
                    click("ShowBlocked");
                    Check(!apply.IsEnabled&&!ui.Get<Button>("MapCopy").IsEnabled&&((LaunchMap)levels.SelectedItem).Problem!="",
                        "unavailable view explains the reason without a launch action");
                    click("ShowBlocked");
                    search.Text="river_z";click("MapApply");
                    Check(ui.Get<TextBlock>("PlanCommand").Text=="map river_z"&&ui.Get<Grid>("MapLayer").Visibility==Visibility.Collapsed,
                        "apply updates only the destination");
                    ui.Display(data,0);
                    Check(ui.Get<TextBlock>("PlanCommand").Text=="map river_z","same-folder refresh keeps an unchanged choice");
                    var fresh=bsp("left4dead2","freshly_added");
                    open();search.Text="freshly_added";
                    Check(levels.Items.Count==1&&((LaunchMap)levels.SelectedItem).Id=="freshly_added","new file recognized without full library refresh");
                    var key=((LaunchMap)levels.SelectedItem).Key;
                    click("MapCancel");
                    Check(ui.Get<TextBlock>("PlanCommand").Text=="map river_z","cancel preserves previous destination");
                    File.Delete(fresh);
                    rejects(()=>LaunchMap.Resolve(root,key),"removed map rejected at launch");
                    click("StartPlace");click("PickMenu");
                    Check(ui.Get<TextBlock>("PlanCommand").Text=="","menu clears destination");
                    var duplicate=bsp("left4dead2","river_z");
                    Check(maps().Count(m=>m.Id=="river_z"&&!m.Available)==2,"conflicting map IDs blocked on both sides");
                    rejects(()=>LaunchMap.Resolve(root,river.Key),"new duplicate invalidates a selected chapter");
                    File.Delete(duplicate);
                    File.WriteAllText(manifest,states.Replace("\"740.vpk\" \"1\"","\"740.vpk\" \"0\""));
                    rejects(()=>LaunchMap.Resolve(root,river.Key),"disabling a pack invalidates a previous choice");
                    open();search.Text="downloaded";click("MapApply");
                    File.Delete(Path.Combine(game,@"downloads\maps\downloaded.bsp"));
                    using(var rescanned=Library.Scan(root,s=>{},token))
                    {
                        ui.Display(rescanned,0);
                        Check(ui.Get<TextBlock>("PlanCommand").Text==""&&ui.Get<TextBlock>("PlaceLabel").Text==(en?"Main menu":"主菜单"),
                            "rescan drops a vanishing map instead of switching to another chapter");
                    }
                }
            }
            finally{SynchronizationContext.SetSynchronizationContext(saved);}
        }

        static void CampaignParts(Desktop ui,string home)
        {
            string root=Path.Combine(home,"Parts"), addons=Path.Combine(root,@"left4dead2\addons");
            if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Fixture already exists.");
            Directory.CreateDirectory(addons);
            Action<string,string,string,string> put=(file,title,description,map)=>{
                string info="AddonInfo { addontitle \""+title+"\" addonauthor Artist addonversion 2 "+
                    "addondescription \""+description+"\" }";
                var maps=map==null?Array.Empty<string>():new[]{map};
                var bytes=CampaignChecks.Pack(info,null,maps,map==null);
                File.WriteAllBytes(Path.Combine(addons,file+".vpk"),bytes);
            };
            put("en2","Harbor (part 2 of 2)","Materials for campaign Harbor",null);
            put("zh2","海港（第2/2包）","战役海港的配套材质",null);
            put("other","Unrelated (part 2 of 2)","Materials for campaign Harbor",null);
            File.WriteAllText(Path.Combine(root,SafeFiles.Checklist),
                "AddonList { en1.vpk 1 en2.vpk 0 zh1.vpk 1 zh2.vpk 1 other.vpk 1 }");
            using(var missing=Library.Scan(root,s=>{},CancellationToken.None))
            {
                foreach (string name in new[]{"en2.vpk","zh2.vpk"})
                {
                    var part=missing.Items.Single(e=>e.AddonKey==name);
                    Check(part.PackInfo.Types.SetEquals(new[]{"材质"}) && part.PackInfo.Hint.Contains("Materials") &&
                        part.MapKind=="Materials pack" && part.ListTitle.EndsWith("Part 2",StringComparison.Ordinal),
                        "raw VPK type and English companion label "+name);
                    var set=part.CampaignSet;
                    Check(set!=null && set.Incomplete && set.Main==null && !part.Map && part.ChaptersShown.Length==0 &&
                        set.Summary.Split('·').Any(s=>s.Trim()=="Missing part 1") && set.Summary.Contains("No playable chapter found"),
                        "author declaration identifies a missing map pack "+name);
                }
                Check(!missing.Items.Single(e=>e.AddonKey=="other.vpk").InCampaigns,
                    "a declaration for another campaign does not link a texture pack");
            }
            put("en1","Harbor (part 1 of 2)","Maps","en_start");
            put("zh1","海港（第1/2包）","地图","zh_start");
            using(var complete=Library.Scan(root,s=>{},CancellationToken.None))
            {
                ui.Display(complete,0);
                ui.Get<ComboBox>("Scope").SelectedIndex=6;
                var rows=ui.Get<ListBox>("Items");
                Check(rows.Items.Count==4,"English campaign filter keeps both map packs and both companion packs");
                foreach (string prefix in new[]{"en","zh"})
                {
                    var map=complete.Items.Single(e=>e.AddonKey==prefix+"1.vpk");
                    var part=complete.Items.Single(e=>e.AddonKey==prefix+"2.vpk");
                    var set=map.CampaignSet;
                    Check(set!=null && !set.Incomplete && set.Main==map && set==part.CampaignSet &&
                        set.Files.SequenceEqual(new[]{map,part}) && map.Enabled==true && part.Enabled==(prefix=="zh") &&
                        rows.Items.Contains(map) && rows.Items.Contains(part),"complete campaign retains separate states "+prefix);
                    rows.SelectedItem=part;
                    Check(!ui.Get<Button>("CopyMap").IsEnabled && ui.Get<ListBox>("Chapter").Items.Count==0 &&
                        ui.Get<Button>("ToMainMap").Visibility==Visibility.Visible,"no fictitious companion chapter "+prefix);
                    ui.Get<Button>("ToMainMap").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(rows.SelectedItem==map && (string)ui.Get<Button>("CopyMap").ToolTip=="map "+prefix+"_start",
                        "companion navigates to the original BSP "+prefix);
                    Check(ui.StageChapter()==(prefix=="zh"),"only enabled complete campaign can be staged "+prefix);
                }
            }
        }
    }
}
#endif
