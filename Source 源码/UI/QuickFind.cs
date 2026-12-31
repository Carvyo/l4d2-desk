using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        // Only navigation targets are accepted. A match cannot start an import,
        // toggle an add-on, change launch options or run a console command.
        internal sealed class QuickHit
        {
            internal string Destination,Chapter,Aliases;
            internal int Score;
            internal Entry Item;
            internal SetupItem Package;
            internal bool FullSearch;
            public string Title {get;internal set;}
            public string Detail {get;internal set;}
            public string Glyph {get;internal set;}
            public string Group {get;internal set;}
            public string Accessible=>Title+" · "+Detail+" · "+Group;
        }

        bool QuickActive=>Get<Grid>("QuickLayer").Visibility==Visibility.Visible;
        IInputElement quickReturn;
        ScanResult quickSource;
        QuickHit quickPressed;
        const int quickLimit=40;
        QuickHit Place(string area,string glyph,string summary,string aliases)
        {
            return new QuickHit{Title=Text("Label"+area).Text,Group=Ui.T("功能"),Glyph=glyph,Detail=Ui.T(summary),
                Aliases=aliases,Destination=area};
        }
        IEnumerable<QuickHit> QuickPlaces()
        {
            yield return Place("Campaign","\uE707","选择关卡，复制地图命令","地图 战役 选关 章节 map maps campaign chapter bsp");
            yield return Place("Render","\uE7F4","64 位外置渲染、尸潮与性能记录","启动 64位渲染 64-bit 64bit 64 位渲染 外置渲染 尸潮控制 大尸潮增强 多僵尸 刷怪 感染者 高清纹理按需加载 预热 帧率 卡顿 渲染自检 恢复原版 稳定性记录 launch render renderer d3d9 vulkan dxvk fps horde controls boost memory texture warmup");
            yield return Place("Install","\uE896","检查插件平台与所需前置","安装 插件 依赖 平台 旧库 整合包 检查前置 前置插件 插件包 插件平台 import install dependencies plugins js-mods jsgme smx sourcemod metamod");
            yield return Place("Settings","\uE713","搜索并编辑玩法参数","配置 编辑 设置 参数 settings options config cfg cvar");
            yield return Place("Admins","\uE77B","本机 UID、权限与管理员菜单","管理 房主 权限 菜单 管理员 添加管理员 steamid steam id admin uid permissions");
            yield return Place("Inspect","\uE9D9","查看冲突、缺失文件和建议","检查 诊断 冲突 缺失 资源重叠 conflict diagnostics issues checks inspect overlap");
            yield return Place("History","\uE7A7","查看还原点，核对恢复范围","历史 备份 撤销 回退 还原 恢复 undo backup restore history");
            yield return Place("Library","\uE80F","查看模组、导入或批量管理","模组 导入 批量 启用 停用 卸载 文件 mods library add-ons vpk import uninstall enable disable bulk");
            yield return Place("Presets","\uE81E","保存或切换一整套玩法","预设 方案 组合 64 位渲染 + 大尸潮增强 64位渲染+大尸潮增强 多僵尸模式 64-bit renderer + large hordes profiles preset loadout");
            yield return Place("WorkshopNav","\uE7B8","按名称或工坊 ID 查找","创意工坊 工坊 订阅 steam workshop");
            yield return Place("Plugins","\uE74C","查找常规和停用目录里的 SMX","插件 文件 plugins smx disabled sourcemod");
            yield return Place("Outputs","\uE8B7","追踪插件写入的文件","生成 文件 残留 清理 清理残留 残留清理 插件 output generated files cleanup");
            yield return Place("Saved","\uE734","查看标星的模组和插件","收藏 星标 favorite favourite saved star");
            yield return Place("Disk","\uE8B7","浏览目录、搜索文件和重复项","游戏 文件 浏览 重复 对比 disk browse directory files duplicates");
            yield return Place("Local","\uE7C3","查看手动导入的记录","手动 导入 本地 imports local");
            yield return Place("Legacy","\uE7B8","核对 JSGME 包和已安装文件","旧包 库 jsgme js-mods legacy");
        }

        static int TextMatch(string value,string term)
        {
            if(string.IsNullOrEmpty(value))return 0;
            int index=value.IndexOf(term,StringComparison.OrdinalIgnoreCase);
            return index<0?0:index>0?1:term.Length==value.Length?6:3;
        }
        static int Rank(string[] terms,string title,string name,string keys,string more)
        {
            int total=0;
            foreach(string term in terms)
            {
                int score=Math.Max(Math.Max(TextMatch(title,term),TextMatch(name,term)),Math.Max(TextMatch(keys,term),TextMatch(more,term)));
                if(score==0)return 0;
                total+=score;
            }
            return total;
        }
        IEnumerable<QuickHit> Matches(string[] terms)
        {
            foreach(var place in QuickPlaces())
            {
                if(terms.Length==0){yield return place;continue;}
                place.Score=Rank(terms,place.Title,null,place.Aliases,place.Detail);
                if(place.Score>0){place.Score=place.Score*10+6;yield return place;}
            }
            if(terms.Length==0)yield break;
            // Match short, already-scanned fields. Large VPK resource indexes
            // belong to the separate full-text search and never run per key here.
            foreach(var entry in data.Items.Concat(data.PluginFiles).Distinct())
            {
                string name=entry.ListTitle;
                int rank=Rank(terms,name,entry.PathName,entry.WorkshopId,entry.Title);
                if(rank==0 && entry.Alias.Length>0)rank=Rank(terms,entry.Alias,entry.Title,entry.WorkshopId,entry.PathName);
                ChapterChoice chapter=null;
                int best=0;
                foreach(var level in entry.ChaptersShown)
                {
                    int points=0;
                    foreach(string term in terms)
                    {
                        int hit=level.Match(term);
                        if(hit>0)points+=hit;
                        else if(TextMatch(name,term)==0 && TextMatch(entry.WorkshopId,term)==0){points=0;break;}
                    }
                    if(points>best){chapter=level;best=points;}
                }
                if(rank==0 && best==0)continue;
                string area=entry.InCampaigns?"Campaign":entry.Module?"Plugins":entry.WorkshopId.Length!=0?"WorkshopNav":"Library";
                string detail=chapter!=null?chapter.Hint:entry.WorkshopId!=""?"ID "+entry.WorkshopId:entry.PathName;
                yield return new QuickHit{Item=entry,Destination=area,Title=name,Detail=entry.StateLabel+"   ·   "+detail,
                    Glyph=entry.GlyphCode,Chapter=chapter?.Id,Score=Math.Max(best,rank)*10+(entry.Star?3:0)+(best>=5?4:0),
                    Group=Text("Label"+area).Text};
            }
            if(data.Setup==null)yield break;
            foreach(var node in data.Setup.Items)
            {
                if(node.Owner==null)continue;
                var row=new InstallationRow{Item=node};
                string files=row.Subtitle;
                int rank=Rank(terms,node.Title,node.Owner.Alias,files,node.Owner.Title);
                if(rank==0)continue;
                yield return new QuickHit{Package=node,Title=node.Title,Group=Text("LabelInstall").Text,
                    Detail=row.Status+"   ·   "+files,Glyph="\uE896",Score=rank*10+1};
            }
        }

        void FindQuickMatches()
        {
            if(!QuickActive || !Ready || quickSource!=data)return;
            string text=Field("QuickQuery").Text;
            var terms=SearchTerms(text);
            var results=Matches(terms).OrderByDescending(x=>x.Score).Take(quickLimit+1).ToList();
            bool any=results.Count>0,limited=results.Count>quickLimit;
            if(limited)results.RemoveAt(quickLimit);
            if(terms.Length>0)
            {
                results.Add(new QuickHit{Title=Ui.T("在内容库中深入搜索"),Detail=Ui.T("包含备注、作者和包内资源路径"),
                    Group=Text("LabelLibrary").Text,Glyph="\uE721",FullSearch=true});
            }
            Text("QuickHint").Visibility=Show(text=="");
            Text("QuickHeading").Text=terms.Length==0?Ui.T("快速前往"):!any?Ui.T("没有直接匹配项"):limited?Ui.T("前 40 项，输入更多字词可缩小范围"):Ui.T("匹配结果");
            var list=List("QuickList");
            list.ItemsSource=results;list.SelectedIndex=0;
            SizeQuickList();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        }
        void SizeQuickList()
        {
            // Keep the input at a fixed height while the results shrink.
            // No clipped half-row on a short display.
            var anchor=Get<Grid>("QuickAnchor");
            double space=anchor.ActualHeight>0?anchor.ActualHeight:508;
            int available=Math.Max(1,(int)((space-160)/58));
            Get<Border>("QuickCard").Height=Math.Min(space,160+58*Math.Min(available,List("QuickList").Items.Count));
        }
        void OpenQuick(string initial="")
        {
            if(closed || !Ready || QuickActive)return;
            quickReturn=Keyboard.FocusedElement;quickSource=data;
            var field=Field("QuickQuery");
            field.Text=initial;
            Get<Grid>("QuickLayer").Visibility=Visibility.Visible;
            FindQuickMatches();
            field.Focus();field.SelectAll();
        }
        void CloseQuick(bool restore)
        {
            if(!QuickActive)return;
            var previous=quickReturn as UIElement;
            quickReturn=null;quickPressed=null;quickSource=null;
            Get<Grid>("QuickLayer").Visibility=Visibility.Collapsed;
            List("QuickList").ItemsSource=null;
            Field("QuickQuery").Clear();
            if(restore && previous!=null && previous.IsVisible && previous.IsEnabled)previous.Focus();
        }
        internal void OpenQuickResult()
        {
            var hit=List("QuickList").SelectedItem as QuickHit;
            if(!QuickActive || hit==null)return;
            if(quickSource!=data || !Ready){CloseQuick(true);return;}
            var text=Field("QuickQuery").Text;
            CloseQuick(false);
            if(hit.FullSearch)
            {
                EndPickedView();RememberLibrary();SwitchLibrary(0,new LibraryView{Query=text});
                query.Focus();query.SelectAll();return;
            }
            if(hit.Package!=null)
            {
                if(data.Setup?.Items.Contains(hit.Package)==true)
                {
                    ChooseSetup(hit.Package);List("SetupRows").Focus();
                }
                return;
            }
            int section=Categories[hit.Destination];
            if(hit.Item==null)
            {
                if(section>=0)VisitCategory(section);else OpenPage(hit.Destination);
                activeNav?.Focus();
                return;
            }
            var entry=hit.Item;
            if(section==15 && !data.PluginFiles.Contains(entry))section=0;
            if(section!=15 && !data.Items.Contains(entry))return;
            EndPickedView();RememberLibrary();
            SwitchLibrary(section,LibraryView.For(entry,hit.Chapter));
            if(items.Items.Contains(entry))
            {
                items.SelectedItem=entry;items.ScrollIntoView(entry);
                if(hit.Chapter!=null){RestoreChapter(hit.Chapter);List("Chapter").Focus();}
                else items.Focus();
            }
        }

        bool QuickKeys(KeyEventArgs e)
        {
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.K)
            {
                if(!e.IsRepeat)
                {
                    if(QuickActive)CloseQuick(true);
                    else if(Ready)OpenQuick();
                    else if(work==null && !managing){root.Focus();root.SelectAll();}
                }
                return true;
            }
            if(!QuickActive)return false;
            if(e.Key==Key.Escape){CloseQuick(true);return true;}
            if(e.Key==Key.Enter && !Button("QuickClose").IsKeyboardFocusWithin)
            {
                if(!e.IsRepeat)OpenQuickResult();
                return true;
            }
            if((e.Key==Key.Up || e.Key==Key.Down) && Keyboard.Modifiers==ModifierKeys.None)
            {
                var list=List("QuickList");
                if(list.Items.Count>0)
                {
                    list.SelectedIndex=(list.SelectedIndex+(e.Key==Key.Up?-1:1)+list.Items.Count)%list.Items.Count;
                    list.ScrollIntoView(list.SelectedItem);
                }
                return true;
            }
            return false;
        }
        void ConnectQuick()
        {
            Button("QuickOpen").Click+=delegate{OpenQuick();};
            Button("QuickClose").Click+=delegate{CloseQuick(true);};
            Field("QuickQuery").TextChanged+=delegate{FindQuickMatches();};
            Get<Grid>("QuickAnchor").SizeChanged+=delegate{if(QuickActive)SizeQuickList();};
            var shade=Get<Grid>("QuickLayer");
            shade.PreviewMouseLeftButtonDown+=(s,e)=>{
                if(e.OriginalSource==shade || e.OriginalSource==Get<Grid>("QuickAnchor")){CloseQuick(true);e.Handled=true;}
            };
            var list=List("QuickList");
            Func<object,QuickHit> row=source=>
                (ItemsControl.ContainerFromElement(list,source as DependencyObject) as ListBoxItem)?.Content as QuickHit;
            list.PreviewMouseLeftButtonDown+=(s,e)=>{quickPressed=row(e.OriginalSource);};
            list.PreviewMouseLeftButtonUp+=(s,e)=>{
                var target=row(e.OriginalSource);
                if(target!=null && target==quickPressed)
                {
                    list.SelectedItem=target;
                    e.Handled=true;
                    OpenQuickResult();
                }
                quickPressed=null;
            };
        }
    }
}
