using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        sealed class OutputChoice
        {
            internal string Key,Title;
            internal int Number;
            public override string ToString()=>Title;
        }
        static readonly string[] OutputTabs={Ui.T("运行文件"),Ui.T("安装文件"),Ui.T("预期路径"),Ui.T("未归属")};
        readonly Dictionary<string,OutputChoice> outputChoices=new Dictionary<string,OutputChoice>(Library.Ignore);
        GeneratedFile CurrentOutput=>List("OutputRows").SelectedItem as GeneratedFile;
        OutputChoice OutputSelection=>Box("OutputSource").SelectedItem as OutputChoice;
        GeneratedFile[] outputMatches=new GeneratedFile[0];
        int outputTab;
        bool updatingOutput;
        bool narrowOutput,reviewingOutputs;
        void AdaptOutputs(bool narrow,bool low)
        {
            narrowOutput=narrow;
            Get<Border>("OutputTop").Padding=low?new Thickness(12,8,12,8):new Thickness(16,12,16,12);
            Get<DockPanel>("OutputFilters").Margin=new Thickness(0,low?8:14,0,low?8:14);
            Box("OutputSource").Width=narrow?176:Window.ActualWidth<1220?209:242;
            Box("OutputState").Width=Ui.English?158:narrow?114:142;
            Get<Border>("OutputCard").Padding=low || narrow?new Thickness(13,12,13,11):new Thickness(22,20,22,18);
            Get<Grid>("OutputSplit").ColumnDefinitions[1].Width=new GridLength(narrow?10:16);
            Text("OutputQueryHint").Text=narrow?Ui.T("搜索插件或路径"):Ui.T("搜索插件、文件名或路径");
            Get<Button>("OutputBrowse").Content=narrow?Ui.T("查看目录"):Ui.T("游戏文件 ↗");
            RenderOutputTabs();
        }
        string ModuleKey(Entry entry)
        {
            OutputModule module;
            if(entry==null || data?.Outputs==null || !data.Outputs.ByEntry.TryGetValue(entry,out module))return null;
            return outputChoices.ContainsKey(module.Id)?module.Id:module.Owners.Length==1?PackageKey(module.Owners[0].Number):null;
        }
        string PackageKey(int number)=>number>0 && outputChoices.ContainsKey("#"+number)?"#"+number:null;
        string OutputKey(SetupItem item)=>item==null?null:PackageKey(item.Number)??ModuleKey(item.Owner);
        string SelectedOutputKey()
        {
            var direct=ModuleKey(Selected);SetupItem item;
            if(direct!=null)return direct;
            return Selected!=null && data?.Setup!=null && data.Setup.Index.TryGetValue(Selected,out item)?OutputKey(item):null;
        }
        void OutputAccess()
        {
            var button=Button("OpenOutputs");
            button.Visibility=Show(!multi && SelectedOutputKey()!=null);
            button.IsEnabled=Ready;
        }
        void ConnectOutputs()
        {
            Fill("OutputState",Ui.T("全部状态"),Ui.T("记录后新增"),Ui.T("已有变化"),Ui.T("插件已移除"),Ui.T("可能共用"),Ui.T("需要留意"));
            Box("OutputSource").SelectionChanged+=delegate{FilterOutputs(true);};
            Box("OutputState").SelectionChanged+=delegate{FilterOutputs(true);};
            Field("OutputQuery").TextChanged+=delegate{FilterOutputs(true);};
            for(int i=0;i<OutputTabs.Length;i++)
            {
                int tab=i;
                Button("OutputTab"+i).Click+=delegate{outputTab=tab;FilterOutputs(false);};
            }
            Button("OutputReset").Click+=delegate{ChooseOutputs("");};
            Button("OutputLeft").Click+=delegate{ChooseOutputs("",reviewingOutputs?0:3);};
            Button("OpenOutputs").Click+=delegate{ChooseOutputs(SelectedOutputKey());};
            Button("SetupOutputs").Click+=delegate{ChooseOutputs(OutputKey(CurrentSetup));};
            var list=List("OutputRows");
            list.SelectionChanged+=delegate{if(!updatingOutput)ShowOutput();};
            list.KeyDown+=(s,e)=>{if(e.Key==Key.Return && !e.IsRepeat){e.Handled=true;LocateOutput(false);}};
            Button("OutputSnapshot").Click+=delegate{RecordOutputs();};
            Button("OutputReveal").Click+=delegate{LocateOutput(false);};
            Button("OutputBrowse").Click+=delegate{LocateOutput(true);};
            Button("OutputCopy").Click+=delegate{if(Ready && CurrentOutput!=null)CopyText(Field("OutputPath").Text);};
            Button("OutputExport").Click+=delegate{
                if(!Ready || outputMatches.Length==0)return;
                Export(Ui.T("插件生成文件"),OutputHeader,OutputReport(data.Root,outputMatches));
            };
        }
        internal static readonly string[] OutputHeader={Ui.T("分类"),Ui.T("状态"),Ui.T("类型"),Ui.T("找到文件"),Ui.T("相对路径"),Ui.T("完整路径或规则"),Ui.T("字节"),Ui.T("修改时间"),Ui.T("关联来源"),Ui.T("依据"),Ui.T("清理提醒")};
        internal static IEnumerable<string[]> OutputReport(string folder,IEnumerable<GeneratedFile> rows)=>
            rows.Select(x=>new[]{x.Category==Ui.T("安装文件")?Ui.T("安装自带"):x.Category,x.State,x.Kind,x.Present?Ui.T("是"):Ui.T("否"),x.Relative,
                OutputPath(folder,x),x.Stamp?.Size.ToString()??"",x.Modified,OutputOwner(x),x.Evidence,x.Warning});
        void ChooseOutputs(string key,int state=0)
        {
            OutputChoice entry;
            if(!Ready || key==null || !outputChoices.TryGetValue(key,out entry))return;
            updatingOutput=true;
            try{Field("OutputQuery").Clear();Box("OutputState").SelectedIndex=state;Box("OutputSource").SelectedItem=entry;outputTab=0;}
            finally{updatingOutput=false;}
            OpenPage("Outputs");FilterOutputs(true);
        }
        void ResetOutputs(bool changed)
        {
            var board=data.Outputs;
            var caption=Text("OutputCaption");
            var heading=Text("OutputHeading");
            Text("OutputCount").Text=NavCount(board.Rows.Count(x=>x.Category==OutputTabs[0]));
            int fresh=board.Rows.Count(x=>x.New),edited=board.Rows.Count(x=>x.Changed);
            int remaining=board.Rows.Count(x=>x.Removed);
            Button("OutputLeft").Visibility=Show(remaining>0);
            bool issue=board.Warning!="";
            heading.Text=issue?Ui.T("部分记录需要复核"):board.HasBaseline?Ui.T("自 ")+board.When+Ui.T(" 起    ·    新增 ")+fresh+Ui.T("    ·    变化 ")+edited:Ui.T("记录游戏前的文件状态");
            caption.Text=issue?board.Warning:board.HasBaseline?remaining>0?Ui.T("有插件已移除，关联文件仍留在磁盘上。"):Ui.T("退出游戏后按 F5 对比。卸载后可筛选“插件已移除”。"):
                Ui.T("可先查看已知路径。记录后再按 F5，区分新增文件和已有文件。");
            caption.ToolTip=caption.Text;heading.ToolTip=heading.Text;
            Get<Border>("OutputMark").SetResourceReference(Border.BackgroundProperty,issue?"Warm":board.HasBaseline?"Mint":"Blue");
            Get<System.Windows.Shapes.Path>("OutputMarkLine").SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,issue?"Accent":board.HasBaseline?"Positive":"Info");
            var save=Button("OutputSnapshot");
            save.IsEnabled=board.Record!=null && board.Disk.Complete;
            save.Content=board.HasBaseline?Ui.T("更新基准"):Ui.T("记录当前");
            save.ToolTip=board.HasBaseline?Ui.T("用当前状态替换对比起点。建议先导出清单。"):Ui.T("记录文件的大小和修改时间，不会修改游戏。");
            string prior=changed?"":OutputSelection?.Key??"";
            updatingOutput=true;
            try
            {
                if(changed){Field("OutputQuery").Clear();Box("OutputState").SelectedIndex=0;outputTab=0;}
                outputChoices.Clear();
                var all=outputChoices[""]=new OutputChoice{Key="",Title=Ui.T("全部插件")};
                var numbers=new HashSet<int>(board.Rows.SelectMany(x=>x.Packages));
                foreach(var module in board.Modules.Values)
                {
                    foreach(var owner in module.Owners)numbers.Add(owner.Number);
                    if(module.Owners.Length==1 && module.Owners[0].Modules.Count()==1)continue;
                    outputChoices[module.Id]=new OutputChoice{Key=module.Id,Title=module.FileName+(module.Installed?"":"  ·  "+module.Status)};
                }
                foreach(int number in numbers)
                {
                    var package=PluginCatalog.ByNumber[number];string key="#"+number;
                    bool gone=board.Modules.Values.Any(m=>m.Archived && m.Owners.Contains(package)) &&
                        !board.Modules.Values.Any(m=>(m.Installed || m.Unclear) && m.Owners.Contains(package));
                    outputChoices[key]=new OutputChoice{Key=key,Number=number,Title=(package.Platform?Ui.T("Windows 插件平台"):package.Title)+(gone?Ui.T("  ·  已移除"):"")};
                }
                Box("OutputSource").ItemsSource=outputChoices.Values.OrderBy(x=>x==all?0:1).ThenBy(x=>x.Title).ToList();
                OutputChoice pick;Box("OutputSource").SelectedItem=outputChoices.TryGetValue(prior,out pick)?pick:all;
            }
            finally{updatingOutput=false;}
            FilterOutputs(true);
        }
        void RenderOutputTabs()
        {
            for(int i=0;i<OutputTabs.Length;i++)
            {
                var tab=Button("OutputTab"+i);
                var label=narrowOutput?new[]{Ui.T("运行"),Ui.T("随包"),Ui.T("预期"),Ui.T("未归属")}[i]:i==1?Ui.T("安装自带"):OutputTabs[i];
                if(Ui.English && Window.ActualWidth<1240)
                {
                    label=new[]{"Runtime","Bundled","Expected","Other"}[i];
                    tab.Padding=new Thickness(5,0,5,0);
                }
                else tab.ClearValue(Control.PaddingProperty);
                int count=outputMatches.Count(x=>x.Category==OutputTabs[i]);
                tab.Content=label+"  "+count;tab.Tag=outputTab==i?"on":"";
            }
        }
        static bool OutputState(GeneratedFile row,int state)
        {
            switch(state)
            {
                case 1:return row.New;
                case 2:return row.Changed;
                case 3:return row.Removed;
                case 4:return row.Shared;
                case 5:return row.Present && (row.Protected || row.Unassigned);
                default:return true;
            }
        }
        void FilterOutputs(bool follow)
        {
            if(updatingOutput || data?.Outputs==null || OutputSelection==null)return;
            var source=OutputSelection;int state=Box("OutputState").SelectedIndex;
            var words=Field("OutputQuery").Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            bool filtered=source.Key!="" || state>0 || words.Length>0;
            Button("OutputReset").IsEnabled=filtered;
            Box("OutputSource").ToolTip=source.Title;
            outputMatches=data.Outputs.Rows.Where(x=>(source.Key=="" || x.Related(source.Key,source.Number)) &&
                OutputState(x,state) && words.All(w=>x.SearchText.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            if(follow && outputMatches.Length>0 && !outputMatches.Any(x=>x.Category==OutputTabs[outputTab]))
            {
                foreach(int tab in new[]{0,2,1,3})if(outputMatches.Any(x=>x.Category==OutputTabs[tab])){outputTab=tab;break;}
            }
            reviewingOutputs=source.Key=="" && state==3 && words.Length==0 && outputTab==0;
            var remaining=Button("OutputLeft");
            remaining.Content=reviewingOutputs?Ui.T("显示全部"):Ui.T("复核残留  ")+data.Outputs.Rows.Count(x=>x.Removed);
            remaining.ToolTip=reviewingOutputs?Ui.T("返回全部插件和状态"):Ui.T("查看关联插件已移除、磁盘上仍有的文件。会清空当前搜索和插件筛选。");
            RenderOutputTabs();
            var visible=outputMatches.Where(x=>x.Category==OutputTabs[outputTab]).OrderByDescending(x=>x.Removed)
                .ThenByDescending(x=>x.New).ThenByDescending(x=>x.Changed).ThenByDescending(x=>x.Stamp?.Time??0)
                .ThenBy(x=>x.Relative,Library.Ignore).ToList();
            var list=List("OutputRows");
            string before=CurrentOutput?.Relative;
            updatingOutput=true;
            try
            {
                list.ItemsSource=visible;
                list.SelectedItem=visible.FirstOrDefault(x=>Library.Ignore.Equals(x.Relative,before))??visible.FirstOrDefault();
                if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            }
            finally{updatingOutput=false;}
            var empty=Text("OutputEmpty");
            empty.Visibility=Show(visible.Count==0);
            empty.Text=filtered && outputMatches.Length==0?Ui.T("没有符合当前条件的文件。"):new[]{
                Ui.T("暂未找到与插件写入路径匹配的文件。"),Ui.T("暂无仍在磁盘上的安装记录。"),Ui.T("没有尚未找到的预期路径。"),
                source.Key!=""?Ui.T("切到“全部插件”查看未归属文件。"):data.Outputs.HasBaseline?Ui.T("暂未发现其他变化。"):Ui.T("记录当前状态后，才能对比未知来源的变化。")}[outputTab];
            Button("OutputExport").IsEnabled=outputMatches.Length>0;
            Button("OutputExport").ToolTip=Ui.T("导出符合筛选的全部分类，共 ")+outputMatches.Length+Ui.T(" 条路径，包含关联依据。");
            Text("OutputIntroTitle").Text=source.Key==""?Ui.T("查找插件留下的文件"):source.Title;
            Text("OutputIntroText").Text=outputMatches.Length==0 && source.Key!=""?
                Ui.T("暂未找到对应的文件。部分插件的写入位置只能在运行时确定，请切到全部插件查看未归属的变化。"):
                Ui.T("运行文件与插件代码的写入位置相符。预期路径只作参考。管理器不会自动删除这些文件。");
            ShowOutput();
        }
        static string OutputOwner(GeneratedFile x)
        {
            var names=x.Sources.Select(s=>s.Label+"   ·   "+s.Status).Distinct().ToList();
            if(names.Count==0)return x.Packaged?x.InstallName:Ui.T("暂时无法确认来源");
            if(x.Packaged && x.InstallName!="" && !x.Sources.Any(s=>s.Title==x.InstallName))names.Add(Ui.T("安装包   ·   ")+x.InstallName);
            return string.Join("\n",names);
        }
        static string OutputPath(string rootFolder,GeneratedFile row)=>rootFolder.TrimEnd('\\')+"\\"+row.Relative;
        void ShowOutput()
        {
            var row=CurrentOutput;
            Get<Grid>("OutputInfo").Visibility=Show(row!=null);
            Get<ScrollViewer>("OutputIntro").Visibility=Show(row==null);
            Button("OutputCopy").IsEnabled=row!=null;
            Button("OutputReveal").IsEnabled=Button("OutputBrowse").IsEnabled=row!=null && row.Present;
            if(row==null)return;
            Text("OutputName").Text=row.Name;
            Text("OutputFlagText").Text=row.Flag;
            Get<Border>("OutputFlag").Visibility=Show(row.Flag!="");
            Text("OutputMeta").Text=row.Kind+"    ·    "+row.State+(row.Present?"    ·    "+row.Size+"    ·    "+row.Modified:"");
            Text("OutputPathLabel").Text=row.Present?Ui.T("文件位置"):row.Pattern?Ui.T("预期路径规则"):Ui.T("预期路径");
            Field("OutputPath").Text=OutputPath(data.Root,row);
            Button("OutputCopy").Content=!row.Present && row.Pattern?Ui.T("复制规则"):Ui.T("复制路径");
            Text("OutputOwnerLabel").Text=row.Unassigned?Ui.T("文件来源"):row.Packaged && row.Sources.Count==0?Ui.T("随附安装包"):Ui.T("关联插件");
            Text("OutputOwner").Text=OutputOwner(row);
            Text("OutputReason").Text=row.Evidence;
            Text("OutputAdvice").Text=row.Warning;
            bool caution=row.Protected || row.Unassigned || row.Removed;
            Get<Border>("OutputCaution").SetResourceReference(Border.BackgroundProperty,caution?"Warm":"Raised");
            Text("OutputAdviceIcon").SetResourceReference(TextBlock.ForegroundProperty,caution?"Accent":"Info");
            Get<ScrollViewer>("OutputScroll").ScrollToHome();
        }
        internal static string CheckOutputPath(string rootFolder,GeneratedFile row)
        {
            Assert(row!=null && row.Present && row.Relative.IndexOfAny(new[]{'*','?'})<0,Ui.T("预期路径没有对应的文件。"));
            string full=FileTree.Resolve(rootFolder,row.Relative);
            var info=new FileInfo(full);
            Assert(info.Exists && (info.Attributes&FileAttributes.ReparsePoint)==0 &&
                info.Length==row.Stamp.Size && info.LastWriteTimeUtc.Ticks==row.Stamp.Time,Ui.T("文件已变化，请按 F5 重新扫描。"));
            return full;
        }
        void LocateOutput(bool inside)
        {
            if(!Ready || CurrentOutput==null || !CurrentOutput.Present)return;
            Attempt(()=>{
                string full=CheckOutputPath(data.Root,CurrentOutput);
                if(inside)FindInFiles(full);else Reveal(full,true);
            });
        }
        async void RecordOutputs()
        {
            if(!Ready || data.Outputs?.Record==null || !data.Outputs.Disk.Complete)return;
            var current=data;var board=current.Outputs;
            if(board.HasBaseline && !Confirm(Ui.T("更新对比基准？"),Ui.T("将从现在开始对比，当前的新增和变化标记会重置。已记录的插件关联仍会保留。\n\n需要留存这份结果时，请先导出清单。")))return;
            if(board.Record.Reinstalled && !Confirm(Ui.T("为新的游戏目录建立记录？"),Ui.T("此目录已重新创建。继续会替换原有的生成文件记录，包括旧的插件关联。游戏文件和操作备份都不会改变。")))return;
            var job=work=new CancellationTokenSource();
            try
            {
                writing=true;RefreshActions();Button("Scan").IsEnabled=Button("Browse").IsEnabled=root.IsEnabled=false;
                Tell(Ui.T("正在记录文件大小和修改时间…"));
                var next=await Task.Run(()=>{
                    Journal.RecordOutputs(current,job.Token);
                    return GeneratedFiles.Build(current,job.Token);
                });
                if(closed || current!=data)return;
                current.Outputs=next;ResetOutputs(false);
                Tell(next.HasBaseline?Ui.T("已记录文件状态，游戏结束后按 F5 对比。"):next.Warning);
            }
            catch(Exception ex){Problem(ex);}
            finally
            {
                writing=false;work=null;job.Dispose();
                if(!closed){Button("Scan").IsEnabled=Button("Browse").IsEnabled=root.IsEnabled=true;RefreshActions();}
            }
        }
    }
}
