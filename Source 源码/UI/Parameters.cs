using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        static readonly Dictionary<string,string> Equipment=new Dictionary<string,string>(Library.Ignore){
            {"bots_give_slot0",Ui.T("UZI|MP5|MAC|木喷|铁喷|M16|三连发|AK47|SG552|一代连喷|二代连喷|木狙|军狙|鸟狙|AWP|M60|榴弹")},
            {"bots_give_slot1",Ui.T("小手枪|马格南|电锯|斧头|平底锅|砍刀|棒球棒|撬棍|球拍|警棍|武士刀|吉他|小刀|球棍|铁铲|草叉|盾牌")},
            {"bots_give_slot2",Ui.T("燃烧瓶|土制炸弹|胆汁瓶")},
            {"bots_give_slot3",Ui.T("医疗包|电击器|燃烧弹药包|高爆弹药包")},
            {"bots_give_slot4",Ui.T("止痛药|肾上腺素")}
        };
        internal ConfigFile CurrentConfig=>List("Configs").SelectedItem as ConfigFile;
        private void ConnectOptions()
        {
            List("Configs").SelectionChanged+=delegate {if(!filteringOptions)BuildOptions();};
            Field("ConfigQuery").TextChanged+=delegate {if(!filteringOptions)FindOptions();};
            Button("ConfigFolder").Click+=delegate {if(data!=null)FindInFiles(Path.Combine(data.Root,@"left4dead2\cfg\sourcemod"));};
            Button("LocateConfig").Click+=delegate {if(CurrentConfig!=null)RevealGame(Path.Combine(data.Root,CurrentConfig.Relative));};
            Button("DiscardOptions").Click+=delegate {
                if(!Ready || !Confirm(Ui.T("放弃所有未保存修改"),Ui.T("撤回这次对所有配置文件的编辑，保留磁盘中的值。继续吗？")))return;
                foreach(var o in data.Configs.SelectMany(c=>c.Options))o.Draft=o.Current;BuildOptions();
            };
            Button("Defaults").Click+=delegate {
                if(!Ready || CurrentConfig==null)return;
                foreach(var o in CurrentConfig.Options)if(o.Default!="" && o.Problem(o.Default)=="")o.Draft=o.Default;
                Field("ConfigQuery").Clear();BuildOptions();Tell(Ui.T("已将本文件中提供了默认值的参数填入草稿。预览确认后才会写入。"));
            };
            Button("ApplyOptions").Click+=delegate {
                if(!CanWrite)return;
                var scan=data;
                Manage(null,false,false,ct=>ConfigFile.Plan(scan,ct),options:true);
            };
        }
        bool filteringOptions;
        string[] OptionTerms()=>Field("ConfigQuery").Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        static bool Matches(ConfigFile cfg,Option option,string[] terms)
        {
            if(terms.Length==0)return true;
            var haystack=cfg.Title+" "+cfg.File+" "+option.Key+" "+option.Description;
            return terms.All(x=>haystack.IndexOf(x,StringComparison.OrdinalIgnoreCase)>=0);
        }
        void FindOptions(bool reset=false)
        {
            if(data==null)return;
            string previous=CurrentConfig?.File;
            filteringOptions=true;
            try
            {
                if(reset)Field("ConfigQuery").Clear();
                var terms=OptionTerms();
                var files=data.Configs.Where(c=>c.Options.Any(o=>Matches(c,o,terms))).ToArray();
                int count=files.Sum(c=>c.Options.Count(o=>Matches(c,o,terms)));
                var list=List("Configs");
                list.ItemsSource=files;
                list.SelectedItem=files.FirstOrDefault(c=>c.File==previous)??files.FirstOrDefault();
                // Avoid a deferred scroll for an old selection when a hidden page is first scanned.
                if(list.IsVisible && list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                Text("OptionCount").Text=files.Length+Ui.T(" 份配置   ·   ")+count+(terms.Length==0?Ui.T(" 个数值参数"):Ui.T(" 个匹配参数"));
            }
            finally{filteringOptions=false;}
            BuildOptions();
        }
        void ShowOptions(ConfigFile cfg)
        {
            OpenPage("Settings"); Field("ConfigQuery").Clear();
            var list=List("Configs");
            list.SelectedItem=cfg;
            list.UpdateLayout();
            list.ScrollIntoView(cfg);
        }
        private void ResetOptions()
        {
            FindOptions(true);
            Get<Grid>("OptionArea").Visibility=Show(data.Configs.Count>0); Text("ConfigEmpty").Visibility=Show(data.Configs.Count==0);
            Button("ConfigFolder").IsEnabled=Directory.Exists(Path.Combine(data.Root,@"left4dead2\cfg\sourcemod"));
            ParamStatus();
        }
        static readonly Dictionary<string,string> Pickers=new Dictionary<string,string>(Library.Ignore) {
            {"l4d2_addons_eclipse",Ui.T("跟随配置|禁用|允许")},
            {"sm_firebomb_mode",Ui.T("仅目标|目标队伍|所有人")},{"sm_freezebomb_mode",Ui.T("仅目标|目标队伍|所有人")},
            {"sm_timebomb_mode",Ui.T("仅目标|目标队伍|所有人")},
            {"bots_join_flags",Ui.T("不干预|手动加入|自动加入|手动和自动")},
            {"bots_join_respawn",Ui.T("总是复活|不复活|允许复活")},
            {"bots_give_time",Ui.T("每次出生|创建或复活")},
            {"bots_give_type",Ui.T("不发装备|按槽位|按队伍水平")},
            {"bots_spec_notify",Ui.T("不提示|聊天栏|屏幕中央|弹出菜单")},
            {"l4d2_ammo_set_enabled_ammo_Ammosets",Ui.T("关闭|开启")},
            {"l4d2_ammo_set_enabled_ammo_Ammosets_switch",Ui.T("关闭|更多|无限")},
            {"lmc_blackandwhite",Ui.T("关闭|开启")},{"lmc_glow",Ui.T("关闭|开启")},
            {"lmc_aggressive_model_checks",Ui.T("兼容模式|强制显示")},
            {"lmc_noticetype",Ui.T("关闭|聊天窗|屏幕中下|游戏提示")},
            {"lmc_teamnoticetype",Ui.T("幸存者|感染者|双方")},
            {"l4d2_infectedhp_type",Ui.T("屏幕中心|屏幕中下")}
        };
        static ComboBox ParameterChoices(Option o,TextBox value)
        {
            if(!o.Integer)return null;
            string text;
            if(!Pickers.TryGetValue(o.Key,out text))
            {
                string source=o.Description.Replace(" ","");
                if(o.Min!="0" || o.Max!="1" || !source.Contains("0=禁用") || !source.Contains("1=启用"))return null;
                text=Ui.T("关闭|开启");
            }
            string[] labels=text.Split('|');
            int start=Library.Ignore.Equals(o.Key,"bots_join_respawn") || Library.Ignore.Equals(o.Key,"l4d2_addons_eclipse")?-1:0;
            var keys=Enumerable.Range(start,labels.Length).Select(n=>n.ToString(CultureInfo.InvariantCulture)).ToArray();
            if(!keys.Contains(o.Draft) || !keys.Contains(o.Current) || o.Default!="" && !keys.Contains(o.Default) || keys.Any(k=>o.Problem(k)!=""))return null;
            var picker=new ComboBox{Tag=o.Key,ToolTip=o.Description,ItemsSource=labels.Select((label,i)=>keys[i]+"   "+label).ToArray(),SelectedIndex=Array.IndexOf(keys,o.Draft)};
            picker.SelectionChanged+=delegate {if(picker.SelectedIndex>=0)value.Text=keys[picker.SelectedIndex];};
            value.TextChanged+=delegate {picker.SelectedIndex=Array.IndexOf(keys,value.Text);};
            return picker;
        }
        TextBlock Paragraph(string body,string style="Subtle")
        {
            return new TextBlock {Text=body,Style=(Style)Window.Resources[style],TextWrapping=TextWrapping.Wrap,LineHeight=20,TextTrimming=TextTrimming.None};
        }
        Button TinyAction(string title,string help)
        {
            return new Button {Content=title,Style=(Style)Window.Resources["Small"],ToolTip=help,MinHeight=27};
        }
        internal Window EquipmentPicker(Option option,TextBox value)
        {
            string[] parts=Equipment[option.Key].Split('|');
            var win=new Window {Title=Ui.T("出生装备"),Owner=Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=525,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize};
            DialogStyle(win);
            var panel=new StackPanel {Margin=new Thickness(24,21,24,22)};
            panel.Children.Add(Paragraph(option.Label,"H2"));
            var hint=Paragraph(Ui.T("勾选允许随机分配的装备。全部取消表示该槽位不发装备。"));
            hint.Margin=new Thickness(0,9,0,16);panel.Children.Add(hint);
            var choices=new UniformGrid {Columns=3};
            int mask;
            if(!int.TryParse(value.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out mask) || mask<0)mask=0;
            for(int i=0;i<parts.Length;i++)
                choices.Children.Add(new CheckBox {Tag=1<<i,Content=parts[i],IsChecked=(mask & (1<<i))!=0,Margin=new Thickness(0,7,7,7)});
            panel.Children.Add(choices);
            var footer=new DockPanel{Margin=new Thickness(0,17,0,0)};
            var apply=new Button {Content=Ui.T("填入草稿"),Style=(Style)Window.Resources["Primary"],Margin=new Thickness(9,0,0,0),IsDefault=true};
            var cancel=new Button{Content=Ui.T("取消"),IsCancel=true};
            var all=TinyAction(Ui.T("全选"),Ui.T("选中全部装备"));var none=TinyAction(Ui.T("清空"),Ui.T("不发放此类装备"));
            DockPanel.SetDock(apply,Dock.Right);DockPanel.SetDock(cancel,Dock.Right);
            footer.Children.Add(apply);footer.Children.Add(cancel);footer.Children.Add(all);
            none.HorizontalAlignment=HorizontalAlignment.Left;footer.Children.Add(none);
            all.Click+=delegate{foreach(CheckBox b in choices.Children)b.IsChecked=true;};
            none.Click+=delegate{foreach(CheckBox b in choices.Children)b.IsChecked=false;};
            apply.Click+=delegate {
                value.Text=choices.Children.Cast<CheckBox>().Where(c=>c.IsChecked==true).Sum(c=>(int)c.Tag).ToString(CultureInfo.InvariantCulture);
                win.DialogResult=true;
            };
            panel.Children.Add(footer);win.Content=panel;return win;
        }
        void BuildOptions()
        {
            var stack=Get<StackPanel>("OptionFields");stack.Children.Clear();
            var cfg=CurrentConfig;
            Button("LocateConfig").IsEnabled=cfg!=null;
            if(cfg==null)
            {
                Text("ConfigTitle").Text=Ui.T("没有匹配的参数");
                Text("ConfigFileName").Text=Ui.T("更换关键词或清除搜索，未保存的修改仍保留。");
                ParamStatus();return;
            }
            var words=OptionTerms();
            var options=cfg.Options.Where(o=>Matches(cfg,o,words)).ToArray();
            Text("ConfigTitle").Text=cfg.Title;
            Text("ConfigFileName").Text=cfg.File+"    ·    "+(words.Length==0?cfg.Summary:options.Length+" / "+cfg.Summary);
            foreach(var o in options)
            {
                var line=new Grid {Margin=new Thickness(0,13,0,14)};
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
                var left=new StackPanel{Margin=new Thickness(0,0,14,0),VerticalAlignment=VerticalAlignment.Center};
                line.Children.Add(left);
                string first=o.Label;
                var title=Paragraph(first,"BodyText");
                title.FontWeight=FontWeights.SemiBold;
                title.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                left.Children.Add(title);
                var key=Paragraph(o.Key);
                key.Margin=new Thickness(0,3,0,1);key.ToolTip=Ui.T("变量名  ·  ")+o.Key;left.Children.Add(key);
                var constraint=Paragraph(o.Condition);left.Children.Add(constraint);
                if(o.Description!="" && first!=o.Description)
                {
                    var more=TinyAction(Ui.T("参数说明  ⌄"),o.Description);
                    more.Padding=new Thickness(0,1,5,0);more.HorizontalAlignment=HorizontalAlignment.Left;
                    more.SetResourceReference(Control.ForegroundProperty,"Info");
                    var help=Paragraph(o.Description);help.Visibility=Visibility.Collapsed;help.Margin=new Thickness(0,4,0,3);
                    more.Click+=delegate {help.Visibility=Show(!help.IsVisible);more.Content=help.IsVisible?Ui.T("收起说明  ⌃"):Ui.T("参数说明  ⌄");};
                    left.Children.Add(more);left.Children.Add(help);
                }
                if(o.OtherSources.Count>0)
                {
                    var warning=Paragraph(Ui.T("其他配置也设置了此项    ")+string.Join(Ui.T("、"),o.OtherSources));
                    warning.SetResourceReference(TextBlock.ForegroundProperty,"Accent");left.Children.Add(warning);
                }
                var error=Paragraph("");error.SetResourceReference(TextBlock.ForegroundProperty,"Danger");left.Children.Add(error);
                var right=new StackPanel {VerticalAlignment=VerticalAlignment.Center,Width=129};
                Grid.SetColumn(right,1);line.Children.Add(right);
                var value=new TextBox {Text=o.Draft,Tag=o.Key,ToolTip=o.Description,MaxLength=20,TextAlignment=TextAlignment.Center,FontSize=15,
                    VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(5,3,5,3)};
                value.SetResourceReference(Control.BackgroundProperty,"Raised");
                var picker=ParameterChoices(o,value);
                if(picker!=null){right.Width=142;right.Children.Add(picker);}
                else right.Children.Add(value);
                var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,3,0,0)};
                var reset=TinyAction(Ui.T("还原"),Ui.T("还原至文件中的 ")+o.Current);
                var def=TinyAction(Ui.T("默认"),Ui.T("填入默认值 ")+o.Default);
                if(Equipment.ContainsKey(o.Key))
                {
                    var equipment=TinyAction(Ui.T("选装备"),Ui.T("按名称勾选装备，不用手算数值"));
                    equipment.SetResourceReference(Control.ForegroundProperty,"Accent");
                    equipment.Click+=delegate{EquipmentPicker(o,value).ShowDialog();};actions.Children.Add(equipment);
                }
                else if(o.Default!="" && o.Problem(o.Default)=="")actions.Children.Add(def);
                actions.Children.Add(reset);right.Children.Add(actions);
                reset.Click+=delegate{value.Text=o.Current;};
                def.Click+=delegate{value.Text=o.Default;};
                Action changed=()=>{
                    o.Draft=value.Text;
                    string issue=o.Changed?o.Problem(o.Draft):"";
                    value.SetResourceReference(Control.BorderBrushProperty,issue!=""?"Danger":o.Changed?"Accent":"Line");
                    if(picker!=null)picker.SetResourceReference(Control.BackgroundProperty,o.Changed?"Warm":"Raised");
                    reset.IsEnabled=o.Changed;def.IsEnabled=o.Draft!=o.Default;
                    error.Text=issue;error.Visibility=Show(issue!="");
                    string percent="";
                    if(o.Key.StartsWith("sm_vote_",StringComparison.OrdinalIgnoreCase) && Option.Numeric(o.Draft) && o.Problem(o.Draft)=="")
                        percent="    ·    "+(decimal.Parse(o.Draft,CultureInfo.InvariantCulture)*100m).ToString("0.######",CultureInfo.InvariantCulture)+Ui.T("% 赞成");
                    constraint.Text=o.Condition+percent+(o.Changed?Ui.T("    ·    原值 ")+o.Current:"");
                };
                value.TextChanged+=delegate {changed();ParamStatus();};changed();
                var separator=new Border {BorderThickness=new Thickness(0,0,0,1),Child=line};
                separator.SetResourceReference(Border.BorderBrushProperty,"LineSoft");stack.Children.Add(separator);
            }
            if(stack.Children.Count==0)stack.Children.Add(Paragraph(Ui.T("没有匹配的参数。")));
            Get<ScrollViewer>("ParamScroll").ScrollToTop();ParamStatus();
        }
        void ParamStatus()
        {
            if(data==null)return;
            var changed=data.Configs.Where(x=>x.Changed>0).ToArray();
            var errors=changed.SelectMany(x=>x.Options).Where(x=>x.Changed && x.Problem(x.Draft)!="").ToList();
            int count=changed.Sum(c=>c.Changed);
            Text("OptionStatus").Text=errors.Count>0?Ui.T("请检查 ")+errors.Count+Ui.T(" 个参数   ·   ")+errors.First().Key:
                count==0?Ui.T("修改后可一次预览多个文件的变更。"):changed.Length+Ui.T(" 份配置   ·   ")+count+Ui.T(" 项修改待保存");
            Text("OptionStatus").SetResourceReference(TextBlock.ForegroundProperty,errors.Count>0?"Danger":count>0?"Accent":"Quiet");
            Button("ApplyOptions").IsEnabled=CanWrite && count>0 && errors.Count==0;
            Button("DiscardOptions").IsEnabled=count>0;
            Button("Defaults").IsEnabled=CurrentConfig!=null && CurrentConfig.Options.Any(o=>o.Default!="");
        }
    }
}
