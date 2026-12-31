using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace L4D2Desk
{
    // The index is immutable after a scan. Count every matching line but
    // format at most one page unless the query can also match a size.
    internal sealed class RelatedFiles
    {
        internal const int Limit=2000;
        internal int Total {get;private set;}
        internal sealed class Row
        {
            readonly Asset asset;
            public string Caption {get;}
            public string PathText=>asset?.Path??Caption;
            public string SizeText=>asset==null?"":DeskIndex.Size(asset.Length);
            internal Row(string text,Asset item=null){Caption=text;asset=item;}
        }
        internal readonly List<Row> Rows=new List<Row>();
        internal string Body=>string.Join(Environment.NewLine,Rows.Select(line=>line.Caption));
        internal static string CopyLines(ListBox list)
        {
            var chosen=new HashSet<Row>(list.SelectedItems.Cast<Row>());
            return string.Join(Environment.NewLine,list.Items.Cast<Row>().Where(chosen.Contains).Select(line=>line.PathText));
        }
        void Add(string line,string key,Asset asset=null)
        {
            if(key.Length!=0 && line.IndexOf(key,StringComparison.OrdinalIgnoreCase)<0)return;
            if(Total++<Limit)Rows.Add(new Row(line,asset));
        }
        internal static RelatedFiles Build(string files,AssetIndex assets,string heading,string key,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var result=new RelatedFiles();
            foreach(var line in files.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries))
                result.Add(line,key);
            if(assets==null)return result;
            result.Add("",key);result.Add(heading,key);
            if(key.Length==0)
            {
                int take=Math.Min(assets.Items.Count,Limit-result.Total);
                for(int i=0;i<take;i++)result.Rows.Add(new Row(assets.Items[i].Caption,assets.Items[i]));
                result.Total+=assets.Items.Count;
                return result;
            }
            // A term crossing from a path into its size must include the
            // separator, since the search box strips surrounding whitespace.
            bool withSize=key.IndexOf('·')>=0 || key.All(c=>"0123456789. BKMGT".IndexOf(char.ToUpperInvariant(c))>=0);
            for(int i=0;i<assets.Items.Count;i++)
            {
                if((i&255)==0)token.ThrowIfCancellationRequested();
                var asset=assets.Items[i];
                if(withSize)result.Add(asset.Caption,key,asset);
                else if(asset.Path.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0)
                {
                    if(result.Total++<Limit)result.Rows.Add(new Row(asset.Caption,asset));
                }
            }
            return result;
        }
    }

    internal sealed partial class Desktop
    {
        CancellationTokenSource relatedSearch;
        bool fileTextMode;
        void LayoutFilePanel()
        {
            double height=Get<Grid>("Details").ActualHeight;
            bool file=Get<Grid>("FilePanel").Visibility==Visibility.Visible;
            Get<Border>("LibraryActions").Visibility=Show(!file || height<=0 || height>=480);
        }
        void RelatedSelection()
        {
            var list=List("RelatedRows");
            int count=list.SelectedItems.Count;
            Button("CopyRelated").IsEnabled=count>0;
            Text("FileSelection").Visibility=Show(count>0 && list.Visibility==Visibility.Visible);
            Text("FileSelection").Text=string.Format(Ui.T("选中 {0} 行"),count);
        }
        void ConnectRelated()
        {
            Get<Grid>("Details").SizeChanged+=delegate{LayoutFilePanel();};
            var list=List("RelatedRows");
            Button("FileMode").Click+=delegate{
                fileTextMode=!fileTextMode;
                DrawRelatedMode();
                if(fileTextMode)Field("Files").Focus();else list.Focus();
            };
            list.SelectionChanged+=delegate{RelatedSelection();};
            Button("CopyRelated").Click+=delegate{CopyText(RelatedFiles.CopyLines(list));};
            list.PreviewKeyDown+=(sender,e)=>{
                if(Keyboard.Modifiers!=ModifierKeys.Control)return;
                if(e.Key==Key.A){e.Handled=true;if(!e.IsRepeat)list.SelectAll();}
                if(e.Key==Key.C){e.Handled=true;if(!e.IsRepeat)CopyText(RelatedFiles.CopyLines(list));}
            };
        }
        void DrawRelatedMode()
        {
            var list=List("RelatedRows");
            bool switchable=list.Items.Count!=0,rows=switchable && !fileTextMode;
            Get<StackPanel>("FileActions").Visibility=Show(switchable);
            list.Visibility=Button("CopyRelated").Visibility=Show(rows);
            Field("Files").Visibility=Show(!rows);
            Button("FileMode").Content=rows?Ui.T("文本视图"):Ui.T("列表视图");
            RelatedSelection();
        }
        void CancelRelated()
        {
            relatedSearch?.Cancel();
            relatedSearch=null;
        }
        async void Files()
        {
            CancelRelated();
            var entry=Selected;
            if(closed || entry==null || Get<Grid>("FilePanel").Visibility!=Visibility.Visible)return;
            var files=entry.Files;
            var assets=entry.Assets;
            string key=fileQuery.Text.Trim(),heading=Ui.T("VPK 内部资源");
            RelatedFiles page;
            if((key!="" && assets!=null && assets.Items.Count>8000) || files.Length>512000)
            {
                Text("FileTotal").ToolTip=null;
                Text("FileTotal").Text=Ui.T("正在筛选关联文件…");
                List("RelatedRows").ItemsSource=null;
                Field("Files").Clear();DrawRelatedMode();
                using(var job=new CancellationTokenSource())
                {
                    relatedSearch=job;
                    try
                    {
                        var token=job.Token;
                        if(key!="")await Task.Delay(120,token);
                        page=await Task.Run(()=>RelatedFiles.Build(files,assets,heading,key,token),token);
                        if(relatedSearch!=job || closed || Selected!=entry || job.IsCancellationRequested)return;
                    }
                    catch(OperationCanceledException) when(job.IsCancellationRequested){return;}
                    finally{if(relatedSearch==job)relatedSearch=null;}
                }
            }
            else page=RelatedFiles.Build(files,assets,heading,key,CancellationToken.None);
            bool limited=page.Total>RelatedFiles.Limit;
            string total=page.Total.ToString("N0")+Ui.T(" 行");
            string partial=assets?.Truncated==true?Ui.T("  ·  部分索引"):"";
            Text("FileTotal").Text=(limited?RelatedFiles.Limit.ToString("N0")+" / ":"")+total+partial;
            Text("FileTotal").ToolTip=total+(limited?Ui.T("  ·  显示前 2,000 行，请缩小范围"):"")+partial;
            // A wrapped TextBox lays out all 2,000 lines at once. Keep the
            // original selectable text but defer laying it out until requested.
            var list=List("RelatedRows");
            list.ItemsSource=page.Total>0 && (page.Total>128 || assets?.Items.Count>0)?page.Rows:null;
            DrawRelatedMode();
            Field("Files").Text=page.Total==0?Ui.T("没有对应文件记录。"):page.Body;
            if(list.Visibility==Visibility.Visible)list.ScrollIntoView(list.Items[0]);
            else Field("Files").ScrollToHome();
        }
    }
}
