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

        static void Fixtures(Desktop ui,string home,bool en)
        {
            string root=Path.Combine(home,"Fixture"), addons=Path.Combine(root,@"left4dead2\addons");
            if (Directory.Exists(root) || File.Exists(root)) throw new IOException("Fixture already exists.");
            string workshop=Path.Combine(addons,"workshop"), plugins=Path.Combine(addons,@"sourcemod\plugins");
            Directory.CreateDirectory(workshop);
            Directory.CreateDirectory(Path.Combine(plugins,"disabled"));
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
            }
            Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==before.Count &&
                before.All(x=>SafeFiles.Hash(x.Key)==x.Value),"synthetic files unchanged after browsing and preview");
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
                }
            }
        }
    }
}
#endif
