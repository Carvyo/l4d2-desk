using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        sealed class Record
        {
            internal Receipt Action;
            public string Title=>Action.Title;
            public string Summary {get;set;}
        }
        Finding CurrentIssue=>List("Problems").SelectedItem as Finding;
        Receipt RestorePoint=>(List("RestoreList").SelectedItem as Record)?.Action;
        void ConnectReports()
        {
            Field("CheckQuery").TextChanged+=delegate{SearchFindings();};
            Box("FindingKind").SelectionChanged+=delegate{SearchFindings();};
            List("Problems").SelectionChanged+=delegate{ShowFinding();};
            Button("FirstRelated").Click+=delegate {ShowEntry(CurrentIssue?.Subject);};
            Button("OtherRelated").Click+=delegate {ShowEntry(CurrentIssue?.Other);};
            Button("ErrorFile").Click+=delegate {if(CurrentIssue!=null)RevealGame(CurrentIssue.SourcePath);};
            Button("ExportCheck").Click+=delegate{
                var entries=List("Problems").Items.Cast<Finding>().ToList();
                Export(Ui.T("检查报告"),new[]{Ui.T("分组"),Ui.T("提示"),Ui.T("对象"),Ui.T("详情"),Ui.T("建议")},entries.Select(x=>new[]{x.Group,x.Badge,x.Title,x.Body,x.Suggest}));
            };
            Button("GoRemoval").Click+=delegate {
                if(!Ready || Selected==null || Selected.RemovalRecord=="")return;
                var list=List("RestoreList");
                var record=list.Items.Cast<Record>().FirstOrDefault(x=>x.Action.Id==Selected.RemovalRecord);
                if(record!=null){OpenPage("History");list.SelectedItem=record;list.ScrollIntoView(record);}
            };
            List("RestoreList").SelectionChanged+=delegate {RestoreDetail();};
            Button("BrowseBackup").Click+=delegate {
                if(data==null)return;
                Attempt(()=>{
                    string rootFolder=Journal.Store(data.Root);
                    if(RestorePoint==null){Reveal(rootFolder,false);return;}
                    SafeFiles.Dir(rootFolder);
                    SafeFiles.Assert(Library.Ignore.Equals(Path.GetDirectoryName(RestorePoint.Folder),rootFolder),Ui.T("无效的还原点。"));
                    Reveal(RestorePoint.Folder,false);
                });
            };
        }
        void ResetReports()
        {
            Field("CheckQuery").Clear();
            Fill("FindingKind",new[]{Ui.T("全部结果"),Ui.T("需要关注"),Ui.T("仅供参考")}.Concat(data.Findings.Select(x=>x.Group).Distinct()).ToArray());
            SearchFindings();
            var records=new List<Record>();
            foreach(var r in data.Activity)
            {
                string time="";
                try {time=File.GetLastWriteTime(Path.Combine(r.Folder,r.State)).ToString("yyyy-MM-dd  HH:mm");}
                catch(Exception){}
                records.Add(new Record {Action=r,Summary=(r.Preparing?Ui.T("待清理"):r.Pending?Ui.T("待恢复"):records.Count==0?Ui.T("最近"):Ui.T("更早"))+"  ·  "+time+"  ·  "+r.Steps.Count+Ui.T(" 项")});
            }
            var list=List("RestoreList");list.ItemsSource=records;list.SelectedIndex=records.Count==0?-1:0;
            RestoreDetail();
        }
        void SearchFindings()
        {
            if(data==null)return;
            string key=Field("CheckQuery").Text.Trim();
            int index=Box("FindingKind").SelectedIndex;
            string group=Box("FindingKind").SelectedItem as string;
            var results=data.Findings.Where(x=>
                (index<=0 || index==1 && x.Level>0 || index==2 && x.Level==0 || index>=3 && x.Group==group) &&
                (key=="" || (x.Title+" "+x.Group+" "+x.Body+" "+x.Subject?.PathName+" "+x.Other?.PathName).IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            List("Problems").ItemsSource=results;List("Problems").SelectedIndex=results.Length==0?-1:0;
            int count=results.Count(x=>x.Level>0);
            Text("CheckSummary").Text=results.Length+Ui.T(" 条结果    /    ")+count+Ui.T(" 条需关注    /    ")+(results.Length-count)+Ui.T(" 条参考");
            ShowFinding();
        }
        void ShowFinding()
        {
            var x=CurrentIssue;
            Get<StackPanel>("ClearCheck").Visibility=Show(x==null);
            var details=Get<ScrollViewer>("FindingDetails");details.Visibility=Show(x!=null);details.ScrollToTop();
            if(x==null)return;
            Text("FindingTitle").Text=x.Title;
            Text("FindingLabel").Text=x.Subtitle;
            Text("FindingLabel").SetResourceReference(TextBlock.ForegroundProperty,x.Level==2?"Danger":x.Level==1?"Accent":"Info");
            Text("FindingAdvice").Text=x.Suggest;
            Field("FindingBody").Text=x.Body;
            Text("FirstRelatedName").Text=Ui.T("查看   ")+x.Subject?.DisplayName+"   →";
            Text("OtherRelatedName").Text=Ui.T("查看   ")+x.Other?.DisplayName+"   →";
            Button("FirstRelated").Visibility=Show(x.Subject!=null);
            Button("OtherRelated").Visibility=Show(x.Other!=null);
            Button("ErrorFile").Content=x.Group==Ui.T("配置重复")?Ui.T("定位相关配置文件"):Ui.T("定位历史日志文件");
            Button("ErrorFile").Visibility=Show(x.SourcePath!="");
        }
        void RestoreDetail()
        {
            if(data==null)return;
            var r=RestorePoint;
            bool top=r!=null && r==data.Activity.FirstOrDefault();
            bool unavailable=r==null&&data.LockReason!="";
            Text("RestoreTitle").Text=unavailable?Ui.T("备份记录暂不可用"):r==null?Ui.T("尚无可撤销操作"):r.Title;
            Text("RestoreNote").Text=unavailable?Ui.T("备份记录暂不可用，请保留原文件并检查。"):r==null?Ui.T("首次确认变更前会自动备份。请保留程序旁边的 L4D2Desk-Data 文件夹，并使用同一 Windows 账户。"):
                r.Preparing?Ui.T("准备备份时中断，尚未修改游戏。只清理此记录下的备份副本。"):
                r.Pending?Ui.T("这次操作未完成。请先检查恢复范围，再尝试恢复。"):
                top?Ui.T("撤销前会检查当前文件与备份。检测到外部改动时会停止，保留现有文件。"):Ui.T("请先依次撤销更新的还原点，再处理这条记录。");
            Field("RestoreDetail").Text=r==null?data.LockReason:r.Preparing?Ui.T("待清理")+"   ·   "+r.Folder:Ui.T("恢复内容\n\n")+Reversal(r);
            try { Field("RestorePath").Text=r?.Folder??Journal.Store(data.Root);Button("BrowseBackup").IsEnabled=Directory.Exists(Field("RestorePath").Text); }
            catch(Exception ex) {Field("RestorePath").Text=ex.Message;Button("BrowseBackup").IsEnabled=false;}
            Button("Undo").IsEnabled=Ready && top;
            Button("Undo").Content=r?.Preparing==true?Ui.T("预览清理"):r!=null && r.Pending?Ui.T("预览恢复"):Ui.T("撤销最近操作");
        }
    }
}
