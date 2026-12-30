using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        void Help()
        {
            if(!writing) Attempt(()=>Guide().ShowDialog());
        }
        string HelpSection()
        {
            switch(page)
            {
                case "Render": return Ui.T("启动与渲染");
                case "Outputs": return Ui.T("插件生成文件");
                case "Install": return Ui.T("插件安装与前置");
                case "Disk": return Ui.T("游戏文件");
                case "Presets": return Ui.T("玩法预设");
                case "Settings": return Ui.T("配置编辑");
                case "Admins": return Ui.T("管理员与本机 UID");
                case "Inspect": return Ui.T("检查中心");
                case "History": return Ui.T("备份与撤销");
                default:
                    switch(scope.SelectedIndex)
                    {
                        case 6: return Ui.T("地图和战役");
                        case 1: case 2: case 4: case 9: case 10: case 13: case 15: return Ui.T("插件和旧包");
                        case 7: case 11: return Ui.T("导入 VPK 与 SMX");
                        default: return multi || scope.SelectedIndex>0 ? Ui.T("查找和批量切换") : Ui.T("第一次使用");
                    }
            }
        }
        internal Window Guide()
        {
            string content;
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream(Ui.English ? "Help.en.txt" : "Help.txt"))
            using(var reader=new StreamReader(file,Encoding.UTF8,true))content=reader.ReadToEnd().Replace("\r","");
            var sections=content.Split('【').Skip(1).Select(part=>part.Split(new[]{'】'},2)).ToArray();
            var guide=new Window {Owner=Window.IsLoaded?Window:null,Title=Ui.T("L4D2 Desk   ·   使用指南"),WindowStartupLocation=WindowStartupLocation.CenterOwner,
                MinWidth=635,MinHeight=380,Width=Math.Min(838,Math.Max(635,Window.ActualWidth-40)),Height=Math.Min(644,Math.Max(380,Window.ActualHeight-30))};
            DialogStyle(guide);
            var container=new DockPanel{Margin=new Thickness(23,19,23,17)};
            var head=new DockPanel{Margin=new Thickness(0,0,0,17)};
            var search=new TextBox{Name="GuideSearch",MaxLength=128,Width=212,ToolTip=Ui.T("按标题或正文搜索  (Ctrl + F)"),Background=(Brush)Window.Resources["Raised"]};
            DockPanel.SetDock(search,Dock.Right);head.Children.Add(search);
            var label=new TextBlock{Text=Ui.T("搜索指南"),Margin=new Thickness(0,0,11,0),Style=(Style)Window.Resources["Subtle"],VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(label,Dock.Right);head.Children.Add(label);
            head.Children.Add(new TextBlock{Text=Ui.T("使用指南"),VerticalAlignment=VerticalAlignment.Center,FontSize=22,FontWeight=FontWeights.SemiBold});
            DockPanel.SetDock(head,Dock.Top);container.Children.Add(head);
            var foot=new DockPanel{Margin=new Thickness(0,15,0,0)};
            var close=new Button{Content=Ui.T("关闭"),IsCancel=true,MinWidth=82};
            DockPanel.SetDock(close,Dock.Right);foot.Children.Add(close);
            foot.Children.Add(new TextBlock{Text=content.Split('\n')[0],Style=(Style)Window.Resources["Subtle"],VerticalAlignment=VerticalAlignment.Center});
            DockPanel.SetDock(foot,Dock.Bottom);container.Children.Add(foot);
            var menu=new ListBox{Name="GuideTopics",Width=Ui.English?205:187,Margin=new Thickness(0,0,15,0)};
            DockPanel.SetDock(menu,Dock.Left);container.Children.Add(menu);
            var detail=new DockPanel();
            var heading=new TextBlock{FontSize=18,FontWeight=FontWeights.SemiBold,Foreground=(Brush)Window.Resources["Accent"],Margin=new Thickness(0,0,0,15)};
            DockPanel.SetDock(heading,Dock.Top);detail.Children.Add(heading);
            var body=new TextBox{Name="GuideBody",Style=(Style)Window.Resources["Copyable"],FontSize=14,
                Foreground=(Brush)Window.Resources["Ink"],VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(0,0,8,0)};
            TextBlock.SetLineHeight(body,23);
            detail.Children.Add(body);
            container.Children.Add(new Border{Background=(Brush)Window.Resources["Base"],CornerRadius=new CornerRadius(10),Padding=new Thickness(20,21,12,18),Child=detail});
            guide.Content=container;
            NameScope.SetNameScope(guide,new NameScope());
            guide.RegisterName(search.Name,search);guide.RegisterName(menu.Name,menu);guide.RegisterName(body.Name,body);
            menu.SelectionChanged+=delegate{
                var match=sections.FirstOrDefault(x=>x[0]==(string)menu.SelectedItem);
                heading.Text=match==null?Ui.T("没有找到相关章节"):match[0];
                body.Text=match==null?Ui.T("换一个关键词，或清空搜索框查看全部章节。"):match[1].Trim().Replace("\n","\r\n");
                body.ScrollToHome();
            };
            Action load=()=>{
                string current=(string)menu.SelectedItem ?? HelpSection();
                var words=search.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                var found=sections.Where(part=>words.All(w=>part.Any(s=>s.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0))).Select(s=>s[0]).ToArray();
                menu.ItemsSource=found;
                menu.SelectedItem=found.Contains(current)?current:found.FirstOrDefault();
                if(menu.SelectedItem!=null)menu.ScrollIntoView(menu.SelectedItem);
            };
            search.TextChanged+=delegate{load();};
            guide.PreviewKeyDown+=(sender,e)=>{
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}
            };
            guide.Loaded+=delegate{if(menu.SelectedItem!=null)menu.ScrollIntoView(menu.SelectedItem);};
            load();
            return guide;
        }
    }
}
