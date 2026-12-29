using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        void DialogStyle(Window win)
        {
            win.Resources.MergedDictionaries.Add(Window.Resources);
            win.Background=(Brush)Window.Resources["Surface"];
            win.Foreground=(Brush)Window.Resources["Ink"];
            win.FontFamily=Window.FontFamily;win.FontSize=14;
            win.ShowInTaskbar=false;
        }
        internal Window NoteDialog(Entry x)
        {
            var dialog=new Window {Owner=Window,Width=Math.Min(520,Window.ActualWidth-36),SizeToContent=SizeToContent.Height,Title="别名和备注",
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
            DialogStyle(dialog);
            var sp=new StackPanel{Margin=new Thickness(24,20,24,22)};
            sp.Children.Add(new TextBlock{Text=x.Title,FontSize=18,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            sp.Children.Add(new TextBlock{Text="仅保存在本机，原始文件名保持不变。",Style=(Style)Window.Resources["Subtle"],Margin=new Thickness(0,7,0,8)});
            var alias=new TextBox {Name="Alias",MaxLength=64,Text=x.Alias,Background=(Brush)Window.Resources["Raised"]};
            var memo=new TextBox {Name="Memo",MaxLength=500,Text=x.Memo,MinHeight=94,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=146,Padding=new Thickness(10),Background=(Brush)Window.Resources["Raised"]};
            sp.Children.Add(new TextBlock {Text="显示名称  ·  留空使用原名",Margin=new Thickness(0,12,0,7)});
            sp.Children.Add(alias);
            sp.Children.Add(new TextBlock {Text="备注  ·  可在内容库搜索",Margin=new Thickness(0,15,0,7)});
            sp.Children.Add(memo);
            var row=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
            row.Children.Add(new Button {Content="取消",IsCancel=true,MinWidth=80});
            var save=new Button {Content="保存",IsDefault=true,Style=(Style)Window.Resources["Primary"],Margin=new Thickness(9,0,0,0),MinWidth=80};
            save.Click+=delegate{Attempt(()=>{UpdateLabel(x,alias.Text,memo.Text,x.Star);dialog.DialogResult=true;});};
            row.Children.Add(save);sp.Children.Add(row);dialog.Content=sp;
            dialog.Loaded+=delegate {alias.Focus();alias.SelectAll();};
            return dialog;
        }
        void UpdateLabel(Entry x,string alias,string memo,bool favorite)
        {
            if(x==null || !Ready)return;
            data.Notes.SaveLabel(data,x,alias,memo,favorite);
            SetCounts();Filter();RefreshSceneRows();
            Tell("已保存到本机   ·   "+x.DisplayName);
        }
        private void ConnectChoices()
        {
            Button("EditNote").Click+=delegate {if(Ready && Selected!=null)NoteDialog(Selected).ShowDialog();};
            Button("Favorite").Click+=delegate {var x=Selected;if(x!=null)Attempt(()=>UpdateLabel(x,x.Alias,x.Memo,!x.Star));};
            Button("Multi").Click+=delegate {BatchMode(!multi);};
            Button("ViewPicks").Click+=delegate {TogglePickedView();};
            items.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((sender,args)=>{
                var box=args.OriginalSource as CheckBox;
                var row=box?.DataContext as Entry;
                if(row==null || data==null || !multi || !row.Pickable)return;
                ChangePicks(new[]{row.PickKey},box.IsChecked==true);
            }));
            Button("SelectVisible").Click+=delegate {PickVisible();};
            Button("ClearPicks").Click+=delegate {if(data!=null)ChangePicks(data.Choices.Keys,false);};
            Button("ManyOn").Click+=delegate {PreviewBatch(true);};
            Button("ManyOff").Click+=delegate {PreviewBatch(false);};
            Button("CleanRemnants").Click+=delegate {ChooseRemnants();};
            Button("ManyOut").Click+=delegate {PreviewWithdraw(Picked());};
            Button("Withdraw").Click+=delegate {if(Selected!=null)PreviewWithdraw(new[]{Selected});};
            Button("ExportList").Click+=delegate {
                if(!Ready)return;
                var selected=items.Items.Cast<Entry>().ToList();
                var rows=selected.Select(x=>new[]{x.DisplayName,x.Title,x.Source,x.Category,x.StateLabel,x.WorkshopId,x.PathName,x.Bytes<0?"":x.Bytes.ToString(),x.Switchable?"是":"否",x.Star?"是":"否"});
                Export("内容清单",new[]{"名称","原名","来源","类别","状态","工坊 ID","文件或文件夹","大小（字节）","可切换","已收藏"},rows);
            };
        }
        bool reviewPicks;
        string previousQuery="";
        void EndPickedView()
        {
            if(!reviewPicks)return;
            reviewPicks=false;
            query.Text=previousQuery;debounce.Stop();
            scope.Visibility=Box("StateFilter").Visibility=Visibility.Visible;
        }
        void TogglePickedView()
        {
            if(!Ready || !multi)return;
            if(reviewPicks)EndPickedView();
            else
            {
                if(!Picked().Any())return;
                reviewPicks=true;previousQuery=query.Text;
                query.Clear();debounce.Stop();
                scope.Visibility=Box("StateFilter").Visibility=Visibility.Collapsed;
            }
            Filter();
        }
        void BatchMode(bool on)
        {
            if(!on)EndPickedView();
            multi=on;
            if(!on && data!=null){ChangePicks(data.Choices.Keys,false);Tell(scanStatus);}
            if(on)Tell("已选项目跨筛选保留。同组插件按一组计算，确认前可核对完整列表。");
            Filter();
        }
        internal void ChangePicks(IEnumerable<string> keys,bool flag)
        {
            var set=new HashSet<string>(keys.Where(k=>k!=""),Library.Ignore);
            foreach(var x in data.Items.Concat(data.PluginFiles))
                if(set.Contains(x.PickKey))x.Picked=flag;
            if(reviewPicks)
            {
                if(!Picked().Any())EndPickedView();
                Filter();
            }
            else UpdateBatch();
        }
        void PickVisible()=>ChangePicks(items.Items.Cast<Entry>().Where(x=>x.Pickable).Select(x=>x.PickKey),true);
        Entry[] Picked()=>data==null?new Entry[0]:data.Choices.Values.Where(x=>x.Picked).ToArray();
        private void UpdateBatch()
        {
            Get<Border>("BatchBar").Visibility=Show(multi);
            items.Tag=multi?"multi":"";
            Button("Multi").Content=multi?"退出多选":"批量管理";
            if(!multi)return;
            var chosen=Picked();
            int here=items.Items.Cast<Entry>().Where(e=>e.Picked).Select(e=>e.PickKey).Distinct(Library.Ignore).Count();
            int hidden=Math.Max(0,chosen.Length-here);
            Text("PickedCount").Text=reviewPicks?"返回原列表  ↩":"已选 "+chosen.Length+" 组"+(hidden==0?"":"  ·  本页 "+here);
            Button("ViewPicks").IsEnabled=Ready && (reviewPicks || chosen.Length>0);
            Button("ViewPicks").ToolTip=reviewPicks?"返回之前的分类和搜索结果":"只看已选项目，跨分类合并同组插件";
            var primary=Button("Manage");
            primary.Content=reviewPicks?"返回原列表":"只看已选"+(chosen.Length>0?"    "+chosen.Length+" 组":"");
            primary.IsEnabled=Button("ViewPicks").IsEnabled;
            primary.SetResourceReference(Control.BackgroundProperty,"Warm");
            primary.SetResourceReference(Control.ForegroundProperty,"Accent");
            Button("Batch").Visibility=Visibility.Collapsed;
            Text("ActionHint").Text=hidden>0?"还有 "+hidden+" 组在当前列表外，批量操作会包含所有已选组。":
                chosen.Length>0?"在列表上方统一启停或卸载。退出多选后可单独管理。":"勾选列表中的项目。一个功能包只计算一组。";
            Text("ActionHint").ToolTip=Text("ActionHint").Text;
            Button("ManyOn").IsEnabled=CanWrite && chosen.All(x=>x.Switchable) && chosen.Any(x=>x.SwitchState==false);
            Button("ManyOff").IsEnabled=CanWrite && chosen.All(x=>x.Switchable) && chosen.Any(x=>x.SwitchState==true);
            if(chosen.Any(x=>!x.Switchable))
            {
                Text("ActionHint").Text="已选 "+chosen.Length+" 组，含 "+chosen.Count(x=>!x.Switchable)+" 组仅可卸载的内容。移出这些组后可批量启停。";
                Text("ActionHint").ToolTip=Text("ActionHint").Text;
            }
            if(chosen.Length>256)Text("ActionHint").Text="已选 "+chosen.Length+" 组，每批最多卸载 256 组，请减少选择。";
            Button("ManyOut").Visibility=Show(chosen.Length>0);
            Button("ManyOut").IsEnabled=CanWrite && chosen.Length>0 && chosen.Length<=256 && chosen.All(x=>x.Removable);
            Button("ManyOut").ToolTip=chosen.Length>256?"一次最多卸载 256 组，请分批选择。":chosen.Any(x=>!x.Removable)?"选择中含受保护的项目，请先取消勾选。":"卸载所选各组并清理已确认的关联文件";
            Button("ClearPicks").IsEnabled=Ready && chosen.Length!=0;
            Button("SelectVisible").Visibility=Show(!reviewPicks);
            Button("SelectVisible").IsEnabled=Ready && !reviewPicks && items.Items.Cast<Entry>().Any(x=>x.Pickable && !x.Picked);
        }
        void PreviewBatch(bool enabled)
        {
            if(!CanWrite)return;
            var flags=Picked().ToDictionary(x=>x.SwitchKey,x=>enabled,Library.Ignore);
            var scan=data;
            Manage(null,false,false,ct=>BatchChanges.Build(scan,flags,enabled?"批量启用":"批量停用",ct));
        }
        void PreviewWithdraw(Entry[] chosen)
        {
            if(!CanWrite || chosen.Length==0 || chosen.Any(x=>!x.Removable))return;
            var scan=data;
            Manage(null,false,false,ct=>Uninstall.Build(scan,chosen,ct));
        }

        private void RevealGame(string full)
        {
            Attempt(()=>{
                string rel=FileTree.Relative(data.Root,full);
                Reveal(FileTree.Resolve(data.Root,rel),true);
            });
        }
        private static void Reveal(string path,bool select)
        {
            if(Directory.Exists(path))Dir(path);else Regular(path);
            Assert(!path.Contains("\"") && !path.Any(char.IsControl),"无效的文件路径。");
            string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            Process.Start(new ProcessStartInfo(exe,(select?"/select,":"")+"\""+path+"\""){UseShellExecute=false});
        }
        async void Export(string label,string[] header,IEnumerable<string[]> rows)
        {
            if(!Ready)return;
            try
            {
                string home=data.Root;
                var lines=new[]{header}.Concat(rows);
                Tell("正在导出  ·  "+label);
                string report=await Task.Run(()=>Inventory.Export(home,label,lines,CancellationToken.None));
                if(closed)return;
                Tell("已导出   "+report);
                if(Confirm("已导出 "+label,"文件已保存到\n"+report+"\n\n在资源管理器中定位此文件吗？"))Reveal(report,true);
            }
            catch(Exception ex){ Problem(ex); }
        }
    }
}
