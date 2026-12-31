using System;
using System.Linq;
using System.Windows.Controls;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        // A local reminder, never a launch argument. Closing, rescanning or
        // picking a different start location discards the pinned chapter.
        Entry plannedEntry;
        string plannedChapter;
        bool EligibleMap(Entry entry)
        {
            if(entry==null || !entry.Map || entry.Enabled==false || (entry.AddonKey!="" && entry.Enabled!=true))return false;
            var set=entry.CampaignSet;
            return set==null || (!set.Incomplete && set.Files.All(x=>x.Enabled==true));
        }
        bool CanPlan=>Ready && !multi && !reviewPicks && !renderProbe && !renderRecover && !renderWorker &&
            observed?.Running!=true && !renderPrevious;
        void UpdatePlanButton()
        {
            var entry=Selected;
            var button=Button("PlanMap");
            var row=List("Chapter").SelectedItem as ChapterChoice;
            button.Visibility=Show(entry?.Map==true && row!=null && !multi && !reviewPicks);
            if(entry==null || row==null){button.IsEnabled=false;return;}
            bool eligible=EligibleMap(entry);
            button.IsEnabled=eligible && CanPlan && MapCommand(row.Id)!=null;
            button.ToolTip=!eligible?Ui.T("请先启用地图并补齐、启用它的所有分包。"):
                !CanPlan?Ui.T("请等待扫描、游戏或还原结束，再去启动页。"):
                Ui.T("把关卡命令带到启动页，启动位置设为游戏主菜单。不会自动启动或执行命令。");
        }
        void ConnectMapPlan()
        {
            Button("PlanMap").Click+=delegate{
                if(!StageChapter())return;
                OpenPage("Render");
                Get<ScrollViewer>("RenderScroller").ScrollToTop();
                Button("CopyPlan").Focus();
            };
            Button("CopyPlan").Click+=delegate{
                if(PlanAvailable())CopyText(MapCommand(plannedChapter));
            };
            Button("BackToMap").Click+=delegate{
                if(!PlanAvailable())return;
                EndPickedView();
                if(Selected==plannedEntry && Get<Grid>("FilePanel").Visibility!=System.Windows.Visibility.Visible)
                    OpenPage("Library");
                else
                {
                    RememberLibrary();
                    SwitchLibrary(6,LibraryView.For(plannedEntry,plannedChapter));
                }
                RestoreChapter(plannedChapter);
                List("Chapter").Focus();
                List("Chapter").BringIntoView();
            };
            Button("DismissPlan").Click+=delegate{ClearPlan();};
            Box("RenderMap").SelectionChanged+=delegate{
                if(Box("RenderMap").SelectedIndex!=0)ClearPlan();
            };
        }
        bool PlanAvailable()
        {
            if(plannedEntry==null || !Ready)return false;
            if(!data.Items.Contains(plannedEntry) || !EligibleMap(plannedEntry) || Box("RenderMap").SelectedIndex!=0)
            {
                ClearPlan();return false;
            }
            return true;
        }
        internal bool StageChapter()
        {
            var entry=Selected;
            var row=List("Chapter").SelectedItem as ChapterChoice;
            string command=MapCommand(row?.Id);
            if(!CanPlan || command==null || !EligibleMap(entry) || !data.Items.Contains(entry))return false;
            var choices=entry.ChaptersShown;
            if(choices.Length==0 && entry.PackInfo==null)choices=ChapterChoice.Build(entry);
            if(!choices.Any(x=>Library.Ignore.Equals(x.Id,row.Id)))return false;
            Box("RenderMap").SelectedIndex=0;
            plannedEntry=entry;plannedChapter=row.Id;
            Text("PlanCommand").Text=command;
            Text("PlanTitle").Text=entry.DisplayName;
            Get<Border>("PlannedMap").ToolTip=entry.DisplayName+Environment.NewLine+command;
            Get<Border>("PlannedMap").Visibility=Show(true);
            return true;
        }
        void ClearPlan()
        {
            plannedEntry=null;plannedChapter=null;
            Get<Border>("PlannedMap").Visibility=Show(false);
            Get<Border>("PlannedMap").ToolTip=null;
            Text("PlanCommand").Text=Text("PlanTitle").Text="";
        }
    }
}
