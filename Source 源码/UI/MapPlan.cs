using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        LaunchMap selectedMap;
        LaunchMap[] availableMaps=Array.Empty<LaunchMap>();
        readonly string[] mapTabs={"MapsAll","MapsOfficial","MapsLocal","MapsWorkshop"};
        int mapSource;
        bool filteringMaps,showBlocked;
        CancellationTokenSource mapDiscovery;

        sealed class MapGroup
        {
            internal LaunchMap[] Levels;
            public string Name=>Levels[0].Campaign;
            public string Badge=>Levels[0].Badge;
            public bool Workshop=>Levels[0].Source==LaunchMap.Origin.Workshop;
            public bool Local=>Levels[0].Source==LaunchMap.Origin.Local;
            public int Count=>Levels.Length;
            public string Detail=>Name+" · "+Levels[0].SourceName+" · "+Ui.Chapters(Count);
        }
        LaunchMap ChosenChapter()
        {
            var entry=Selected;
            var row=List("Chapter").SelectedItem as ChapterChoice;
            if(entry==null||row==null||data==null)return null;
            return data.LaunchMaps.FirstOrDefault(m=>m.Owner==entry && Library.Ignore.Equals(m.Id,row.Id));
        }
        bool CanPlan=>Ready&&!multi&&!reviewPicks&&!renderProbe&&!renderRecover&&!renderWorker&&!checkingLaunch;
        void UpdatePlanButton()
        {
            var button=Button("PlanMap");
            var map=ChosenChapter();
            button.Visibility=Show(Selected?.Map==true && List("Chapter").SelectedItem!=null && !multi && !reviewPicks);
            button.IsEnabled=CanPlan&&map?.Available==true;
            button.ToolTip=map==null?Ui.T("请先启用地图并补齐、启用它的所有分包。"):
                !map.Available?map.Problem:!CanPlan?Ui.T("请等待扫描、游戏或还原结束后再选图。"):
                Ui.T("将此关设为左下角的启动地图，不会立即启动游戏。");
        }
        void SetDestination(LaunchMap map)
        {
            selectedMap=map;
            Text("PlanCommand").Text=map?.Command??"";
            Text("PlanTitle").Text=map?.Title??"";
            Get<Border>("PlannedMap").Visibility=Show(map!=null);
            Get<Border>("PlannedMap").ToolTip=map?.Detail;
            Button("BackToMap").Visibility=Show(map?.Owner!=null);
            UpdatePlayLabel();
        }
        void ClearPlan()=>SetDestination(null);
        internal bool StageChapter()
        {
            var map=ChosenChapter();
            if(!CanPlan||map?.Available!=true||!data.Items.Contains(map.Owner))return false;
            SetDestination(map);
            return true;
        }
        void BackToChapter()
        {
            CloseLauncher(false);
            if(!Ready||selectedMap?.Owner==null)return;
            var map=selectedMap;
            var entry=data.LaunchMaps.FirstOrDefault(m=>m.Key==map.Key)?.Owner;
            if(entry==null)
            {
                VisitCategory(6);Tell(Ui.T("地图清单已变化，请按 F5 刷新内容库。"));return;
            }
            EndPickedView();
            if(Selected==entry && Get<Grid>("FilePanel").Visibility!=Visibility.Visible)OpenPage("Library");
            else
            {
                RememberLibrary();
                SwitchLibrary(6,LibraryView.For(entry,map.Id));
            }
            RestoreChapter(map.Id);
            List("Chapter").Focus();
            List("Chapter").BringIntoView();
        }

        // Reopen with a fresh read of just the game maps and enabled packages.
        // A completed read must never populate a different folder or a newer picker.
        async void OpenMapPicker()
        {
            if(!Ready||!launcherOpen||pickingMap)return;
            var scan=data;
            var request=mapDiscovery=new CancellationTokenSource();
            var token=request.Token;
            Get<Grid>("StartLayer").Visibility=Visibility.Collapsed;
            Get<Grid>("MapLayer").Visibility=Visibility.Visible;
            mapSource=0;showBlocked=false;
            Field("MapSearch").Clear();
            Field("MapSearch").Focus();
            availableMaps=Array.Empty<LaunchMap>();
            FilterMaps();
            try
            {
                var maps=await Task.Run(()=>LaunchMap.Discover(scan.Root,token,scan.Notes),token);
                if(closed||!Ready||data!=scan||request!=mapDiscovery||!pickingMap)return;
                availableMaps=maps;
                mapDiscovery=null;
                FilterMaps(selectedMap?.Key);
            }
            catch(OperationCanceledException){}
            catch(Exception ex)
            {
                if(closed||request!=mapDiscovery||!pickingMap)return;
                mapDiscovery=null;
                FilterMaps();
                Text("MapEmptyTitle").Text=Ui.T("暂时无法读取地图");
                Text("MapEmptyHint").Text=ex.GetBaseException().Message;
            }
            finally
            {
                if(mapDiscovery==request)mapDiscovery=null;
                request.Dispose();
            }
        }
        void CancelMapPicker()
        {
            if(!pickingMap)return;
            Get<Grid>("MapLayer").Visibility=Visibility.Collapsed;
            var request=mapDiscovery;
            mapDiscovery=null;
            request?.Cancel();
            availableMaps=Array.Empty<LaunchMap>();
            List("MapGroups").ItemsSource=null;
            List("MapLevels").ItemsSource=null;
        }
        static string[] MapTerms(string raw)
        {
            var parts=SearchTerms(raw);
            if(parts.Length==3 && Library.Ignore.Equals(parts[0],"map") &&
                MapCommand(parts[1])!=null && Library.Ignore.Equals(parts[2],"coop"))return new[]{parts[1]};
            return parts;
        }
        void FilterMaps(string preferred=null)
        {
            if(!pickingMap)return;
            bool scanning=mapDiscovery!=null;
            var query=Field("MapSearch");
            Text("MapSearchHint").Visibility=Show(query.Text=="");
            Button("ClearMapSearch").Visibility=Show(query.Text!="");
            var terms=MapTerms(query.Text);
            var titles=new[]{Ui.T("全部地图"),Ui.T("官方"),Ui.T("本地导入"),Ui.T("创意工坊")};
            var byState=availableMaps.Where(x=>x.Available!=showBlocked).ToArray();
            for(int i=0;i<mapTabs.Length;i++)
            {
                var button=Button(mapTabs[i]);
                button.Tag=i==mapSource?"on":"";
                button.Content=titles[i]+(scanning?"":"  "+(i==0?byState.Length:byState.Count(x=>(int)x.Source==i)));
            }
            int blocked=availableMaps.Count(x=>!x.Available);
            Button("ShowBlocked").Visibility=Show(blocked>0);
            Button("ShowBlocked").Content=showBlocked?Ui.T("返回可用地图"):Ui.T("查看不可用")+"  "+blocked;
            Text("MapCountHint").Text=scanning?Ui.T("正在识别地图…"):showBlocked?Ui.T("不可用关卡"):Ui.T("仅显示可用关卡");
            var matches=byState.Where(m=>(mapSource==0||(int)m.Source==mapSource)&&terms.All(m.Matches)).ToArray();
            var groups=matches.GroupBy(x=>new{x.Source,x.Group}).Select(g=>new MapGroup{Levels=g.ToArray()}).ToArray();
            var left=List("MapGroups");
            var previous=List("MapLevels").SelectedItem as LaunchMap;
            string key=preferred??previous?.Key;
            var target=key==null?null:matches.FirstOrDefault(x=>x.Key==key);
            if(terms.Length==1)
                target=matches.FirstOrDefault(x=>Library.Ignore.Equals(x.Id,terms[0]))??target;
            filteringMaps=true;
            try
            {
                left.ItemsSource=groups;
                left.SelectedItem=groups.FirstOrDefault(g=>target!=null&&g.Levels.Contains(target))??groups.FirstOrDefault();
                if(left.SelectedItem!=null)left.ScrollIntoView(left.SelectedItem);
            }
            finally{filteringMaps=false;}
            SelectMapGroup(target);
            Text("MapGroupLabel").Text=(Ui.English&&groups.Length!=1?"Campaigns":Ui.T("战役"))+"  ·  "+groups.Length;
            bool empty=matches.Length==0;
            Text("MapGroupLabel").Visibility=Text("MapLevelLabel").Visibility=Show(!empty);
            Get<StackPanel>("MapsEmpty").Visibility=Show(empty);
            Text("MapEmptyTitle").Text=scanning?Ui.T("正在识别地图…"):terms.Length!=0?Ui.T("没有匹配的地图"):Ui.T("这里还没有可用地图");
            Text("MapEmptyHint").Text=scanning?"":terms.Length!=0?Ui.T("换个名称或地图代码试试。"):Ui.T("请检查地图是否已启用，战役分包是否齐全。");
            Button("MapEmptyAction").Visibility=Show(!scanning);
            Button("MapEmptyAction").Content=terms.Length!=0||mapSource!=0?Ui.T("清除筛选"):Ui.T("地图战役");
        }
        void SelectMapGroup(LaunchMap preferred=null)
        {
            var group=List("MapGroups").SelectedItem as MapGroup;
            var list=List("MapLevels");
            list.ItemsSource=group?.Levels;
            if(group!=null)
            {
                list.SelectedItem=preferred??group.Levels[0];
                list.ScrollIntoView(list.SelectedItem);
                Text("MapLevelLabel").Text=(Ui.English&&group.Count==1?"Chapter":Ui.T("关卡"))+"  ·  "+group.Count;
            }
            UpdateMapSummary();
        }
        void UpdateMapSummary()
        {
            var map=List("MapLevels").SelectedItem as LaunchMap;
            Text("MapSummary").Text=map?.Title??"";
            Text("MapSummary").ToolTip=map?.Detail;
            var hint=Text("MapSummaryHint");
            hint.Text=map==null?"":map.Available?Ui.T("选定后回到原页面，点击左下角按钮启动。"):map.Problem;
            hint.ToolTip=hint.Text;
            hint.SetResourceReference(TextBlock.ForegroundProperty,map!=null&&!map.Available?"Accent":"Quiet");
            Button("MapCopy").IsEnabled=Button("MapApply").IsEnabled=map?.Available==true&&mapDiscovery==null;
            Button("MapCopy").ToolTip=map?.Available==true?map.Command:null;
        }
        void ApplyMapPick()
        {
            var map=List("MapLevels").SelectedItem as LaunchMap;
            if(!Ready||!pickingMap||mapDiscovery!=null||map?.Available!=true||!availableMaps.Contains(map))return;
            SetDestination(map);
            CloseLauncher(true);
            Tell(Ui.T("启动位置")+" · "+DestinationTitle);
        }
        void ConnectMapPlan()
        {
            Button("PlanMap").Click+=delegate{
                if(!StageChapter())return;
                Button("StartPlace").Focus();
                Tell(Ui.T("启动位置")+" · "+DestinationTitle);
            };
            Button("CopyPlan").Click+=delegate{
                CloseLauncher(true);
                if(Ready&&selectedMap!=null)CopyText(selectedMap.Command);
            };
            Button("BackToMap").Click+=delegate{BackToChapter();};
            Button("DismissPlan").Click+=delegate{CloseLauncher(true);ClearPlan();};
            Button("MapClose").Click+=delegate{CloseLauncher(true);};
            Button("MapCancel").Click+=delegate{CloseLauncher(true);};
            Button("MapApply").Click+=delegate{ApplyMapPick();};
            Button("MapCopy").Click+=delegate{
                var map=List("MapLevels").SelectedItem as LaunchMap;
                if(map?.Available!=true)return;
                Attempt(()=>{
                    Clipboard.SetText(map.Command);
                    Text("MapSummaryHint").Text=Ui.T("已复制到剪贴板")+" · "+map.Command;
                    Text("MapSummaryHint").ToolTip=map.Command;
                });
            };
            var layer=Get<Grid>("MapLayer");
            foreach(var name in new[]{"MapGroups","MapLevels"})
            {
                var list=List(name);
                list.SizeChanged+=delegate{
                    if(pickingMap&&list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                };
            }
            layer.PreviewMouseLeftButtonDown+=(s,e)=>{
                if(e.OriginalSource==layer){CloseLauncher(true);e.Handled=true;}
            };
            for(int i=0;i<mapTabs.Length;i++)
            {
                int index=i;
                Button(mapTabs[i]).Click+=delegate{mapSource=index;FilterMaps();};
            }
            Button("ShowBlocked").Click+=delegate{showBlocked=!showBlocked;mapSource=0;Field("MapSearch").Clear();FilterMaps();};
            Button("ClearMapSearch").Click+=delegate{Field("MapSearch").Clear();Field("MapSearch").Focus();};
            Button("MapEmptyAction").Click+=delegate{
                if(mapSource==0&&MapTerms(Field("MapSearch").Text).Length==0){CloseLauncher(false);VisitCategory(6);return;}
                mapSource=0;Field("MapSearch").Clear();FilterMaps();
            };
            Field("MapSearch").TextChanged+=delegate{FilterMaps();};
            List("MapGroups").SelectionChanged+=delegate{if(!filteringMaps&&pickingMap)SelectMapGroup();};
            var chapters=List("MapLevels");
            chapters.SelectionChanged+=delegate{if(pickingMap)UpdateMapSummary();};
            chapters.MouseDoubleClick+=(s,e)=>{
                if(e.ChangedButton!=MouseButton.Left||!(e.OriginalSource is DependencyObject source))return;
                if(!(ItemsControl.ContainerFromElement(chapters,source) is ListBoxItem row)||row.Content!=chapters.SelectedItem)return;
                e.Handled=true;ApplyMapPick();
            };
        }
    }
}
