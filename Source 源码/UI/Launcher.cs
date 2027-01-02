using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        Preferences.LaunchRoute route;
        bool managedRoute,checkingLaunch;
        Button launchAnchor;
        bool launcherOpen=>launchAnchor!=null;
        bool pickingMap=>Get<Grid>("MapLayer").Visibility==Visibility.Visible;
        string DestinationTitle=>selectedMap==null?Ui.T("主菜单"):
            selectedMap.Title+"  ·  "+selectedMap.Id;
        void LoadLaunchRoute()
        {
            route=new Preferences.LaunchRoute(data.Root);
            managedRoute=route.Managed;
            UpdateLaunchCaption();
        }
        void ChooseRoute(bool desk)
        {
            CloseLauncher(true);
            if(!Ready||route==null)return;
            managedRoute=desk;
            UpdateLaunchCaption();
            UpdateStockLaunch();
            if(desk)RefreshRender();
            try
            {
                route.Save(desk);
                Tell(Ui.T("已记住启动方式")+" · "+Text("LaunchLabel").Text);
            }
            catch(Exception ex){Tell(Ui.T("偏好未保存，当前窗口仍可使用。")+ex.GetBaseException().Message);}
        }
        void LayoutLaunchBar(bool slim,bool shortWindow)
        {
            var split=Get<Grid>("LaunchBar");
            split.ColumnDefinitions[2].Width=new GridLength(slim?24:37);
            Text("PlaceLabel").Visibility=Show(!slim);
            Button("StartPlace").MinHeight=shortWindow?32:37;
            if(launcherOpen)PositionFlyout();
        }
        void PositionFlyout()
        {
            if(!launcherOpen||pickingMap)return;
            var layer=Get<Grid>("StartLayer");
            var flyout=Get<Border>(launchAnchor==Button("LaunchMode")?"RoutePopup":"PlacePopup");
            var position=launchAnchor.TranslatePoint(new Point(0,0),layer);
            flyout.Margin=new Thickness(12,0,0,Math.Max(8,layer.ActualHeight-position.Y+7));
        }
        void UpdateLaunchCaption()
        {
            var start=Button("Launch");
            string label=managedRoute?Ui.T("管理器启动"):Ui.T("Steam 启动");
            Text("LaunchLabel").Text=label;
            string backend=UseStock?Ui.T("原版对照"):BackendName;
            string mode=backend+" · "+Ui.T("仅限非 VAC 服务器");
            Text("RouteBackend").Text=mode;
            bool game=observed?.Running==true||renderWorker;
            string hint=game?Ui.T("游戏运行中"):managedRoute&&!start.IsEnabled?Ui.T("请到「启动与渲染」查看准备状态。"):
                managedRoute?mode:Ui.T("沿用 Steam 启动项，不加载外置渲染。");
            string tip=label+"  ·  "+DestinationTitle+Environment.NewLine+hint;
            if(!Equals(start.ToolTip,tip))
            {
                start.ToolTip=tip;
                AutomationProperties.SetName(start,label+" · "+DestinationTitle);
                start.SetResourceReference(Control.ForegroundProperty,managedRoute?"Accent":"Positive");
                Get<Border>("LaunchBand").SetResourceReference(Border.BackgroundProperty,managedRoute?"Warm":"Mint");
            }
            Button("PickSteam").Tag=managedRoute?"":"on";
            Button("PickDesk").Tag=managedRoute?"on":"";
            Text("SteamMark").Visibility=managedRoute?Visibility.Hidden:Visibility.Visible;
            Text("DeskMark").Visibility=managedRoute?Visibility.Visible:Visibility.Hidden;
            Button("PickMenu").Tag=selectedMap==null?"on":"";
            Button("PickMap").Tag=selectedMap!=null?"on":"";
            Text("MenuMark").Visibility=selectedMap==null?Visibility.Visible:Visibility.Hidden;
            Text("PlaceLabel").Text=selectedMap?.Title??Ui.T("主菜单");
            string place=Ui.T("启动位置")+" · "+DestinationTitle;
            Button("StartPlace").ToolTip=place;
            AutomationProperties.SetName(Button("StartPlace"),place);
        }
        void OpenLauncher(bool forRoute)
        {
            if(!Ready||QuickActive||launcherOpen)return;
            launchAnchor=Button(forRoute?"LaunchMode":"StartPlace");
            UpdateLaunchCaption();
            Get<Border>("RoutePopup").Visibility=Show(forRoute);
            Get<Border>("PlacePopup").Visibility=Show(!forRoute);
            var layer=Get<Grid>("StartLayer");
            layer.Visibility=Visibility.Visible;
            layer.UpdateLayout();
            PositionFlyout();
            Button(forRoute?(managedRoute?"PickDesk":"PickSteam"):(selectedMap==null?"PickMenu":"PickMap")).Focus();
        }
        void CloseLauncher(bool restore)
        {
            if(!launcherOpen)return;
            var anchor=launchAnchor;
            launchAnchor=null;
            CancelMapPicker();
            Get<Grid>("StartLayer").Visibility=Visibility.Collapsed;
            Get<Border>("RoutePopup").Visibility=Get<Border>("PlacePopup").Visibility=Visibility.Collapsed;
            if(restore&&anchor.IsEnabled)anchor.Focus();
        }
        void LauncherKey(KeyEventArgs e)
        {
            if(e.Key==Key.Escape){CloseLauncher(true);e.Handled=true;return;}
            if(!pickingMap)return;
            if(e.Key==Key.Enter && (Field("MapSearch").IsKeyboardFocusWithin||List("MapLevels").IsKeyboardFocusWithin||
                List("MapGroups").IsKeyboardFocusWithin))
            {
                e.Handled=true;
                if(!e.IsRepeat)ApplyMapPick();
            }
            if((e.Key==Key.Up||e.Key==Key.Down)&&Field("MapSearch").IsKeyboardFocusWithin)
            {
                e.Handled=true;
                var list=List("MapLevels");
                if(list.Items.Count==0)return;
                list.SelectedIndex=(list.SelectedIndex+list.Items.Count+(e.Key==Key.Up?-1:1))%list.Items.Count;
                list.ScrollIntoView(list.SelectedItem);
            }
        }
        // Steam remains a separate, unmodified client launch. Only an explicit
        // map selection supplies temporary arguments via the Steam run URI.
        async void StartFromRail()
        {
            if(launcherOpen||!Ready||checkingLaunch||!Button("Launch").IsEnabled||!DeskIndex.Game(data.Root))return;
            if(managedRoute)
            {
                OpenPage("Render");
                Get<ScrollViewer>("RenderScroller").ScrollToTop();
                if(Button("RenderStart").IsEnabled)LaunchRender();
                return;
            }
            var scan=data;
            var destination=selectedMap;
            checkingLaunch=true;UpdateStockLaunch();
            try
            {
                string url=LaunchMap.SteamUrl(null);
                if(destination!=null)
                {
                    Tell(Ui.T("正在核对启动地图…"));
                    url=await Task.Run(()=>LaunchMap.SteamUrl(LaunchMap.Resolve(scan.Root,destination.Key),
                        MapStart.SteamWait(scan.Root)));
                }
                if(closed||!Ready||data!=scan||destination!=selectedMap||managedRoute)return;
                if(!Library.Ignore.Equals(detected,scan.Root)||!StockLaunchSafe()||scan.LockReason!=""||RenderBridge.Busy)
                {
                    OpenPage("Render");
                    Tell(Ui.T("请先退出游戏并核对启动程序与临时组件是否已还原。"));return;
                }
                Process.Start(new ProcessStartInfo(url){UseShellExecute=true})?.Dispose();
                Tell(destination==null?Ui.T("已交给 Steam 启动。"):Ui.T("已交给 Steam，请确认启动参数并等待附加内容加载。"));
            }
            catch(Exception ex){if(!closed&&data==scan)Problem(ex);}
            finally
            {
                checkingLaunch=false;
                if(!closed){UpdateStockLaunch();RefreshRender();}
            }
        }
        void ConnectLauncher()
        {
            Button("StartPlace").Click+=delegate{OpenLauncher(false);};
            Button("LaunchMode").Click+=delegate{OpenLauncher(true);};
            Button("Launch").Click+=delegate{StartFromRail();};
            Button("PickSteam").Click+=delegate{ChooseRoute(false);};
            Button("PickDesk").Click+=delegate{ChooseRoute(true);};
            Button("GoRender").Click+=delegate{CloseLauncher(false);OpenPage("Render");};
            Button("PickMenu").Click+=delegate{CloseLauncher(true);ClearPlan();Tell(Ui.T("启动位置")+" · "+DestinationTitle);};
            Button("PickMap").Click+=delegate{OpenMapPicker();};
            var shade=Get<Grid>("StartLayer");
            shade.SizeChanged+=delegate{PositionFlyout();};
            shade.PreviewMouseLeftButtonDown+=(s,e)=>{
                if(e.OriginalSource==shade){CloseLauncher(true);e.Handled=true;}
            };
            Window.Deactivated+=delegate{if(launcherOpen&&!pickingMap)CloseLauncher(false);};
            Window.Closed+=delegate{CloseLauncher(false);};
        }
    }
}
