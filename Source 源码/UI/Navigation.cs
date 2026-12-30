using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        sealed class Visit
        {
            internal string Folder,Search,Selection;
            internal int Kind,Order;
            internal bool Recursive;
        }
        readonly List<Visit> backVisits=new List<Visit>(), forwardVisits=new List<Visit>();
        Visit beforeResults;
        void ConnectNavigation()
        {
            Button("DiskBack").Click+=delegate{Revisit(true);};
            Button("DiskForward").Click+=delegate{Revisit(false);};
            Get<Grid>("DiskPage").PreviewMouseDown+=(sender,e)=>{
                if(e.ChangedButton!=MouseButton.XButton1 && e.ChangedButton!=MouseButton.XButton2)return;
                e.Handled=true;Revisit(e.ChangedButton==MouseButton.XButton1);
            };
            Button("EditAddress").Click+=delegate{EditAddress();};
            Field("DiskAddress").LostKeyboardFocus+=delegate{StopEditingAddress();};
            Field("DiskAddress").PreviewKeyDown+=(sender,e)=>{
                if(e.Key!=Key.Enter)return;
                e.Handled=true;
                Attempt(()=>GoToAddress(Field("DiskAddress").Text));
            };
        }
        void EditAddress()
        {
            if(!Ready || fileJob!=null || data==null)return;
            var field=Field("DiskAddress");
            if(!field.IsVisible)field.Text=Path.Combine(data.Root,currentFolder);
            field.Visibility=Visibility.Visible;Button("EditAddress").Visibility=Visibility.Collapsed;
            field.Focus();field.SelectAll();
        }
        void StopEditingAddress()
        {
            Field("DiskAddress").Visibility=Visibility.Collapsed;Button("EditAddress").Visibility=Visibility.Visible;
        }
        internal void GoToAddress(string text)
        {
            if(!Ready || fileJob!=null || data==null)return;
            string path=FileTree.Address(data.Root,text);
            Assert(Directory.Exists(path) || File.Exists(path),Ui.T("没有找到该文件或目录。"));
            StopEditingAddress();FindInFiles(path);List("DiskRows").Focus();
        }
        Visit ViewNow()
        {
            if(comparing || duplicates)return beforeResults;
            if(tree==null)return null;
            return new Visit{Folder=currentFolder,Recursive=Deep,Search=Field("DiskQuery").Text,Selection=Highlighted?.Relative,
                Kind=Box("DiskType").SelectedIndex,Order=Box("DiskSort").SelectedIndex};
        }
        static void AddVisit(List<Visit> list,Visit item)
        {
            if(item==null)return;
            list.Add(item);if(list.Count>48)list.RemoveAt(0);
        }
        void RememberView(string folder,string select)
        {
            var view=ViewNow();
            if(view!=null && (!Library.Ignore.Equals(view.Folder,folder) || view.Recursive || view.Search!="" || view.Kind>0 ||
                (select!=null && !Library.Ignore.Equals(view.Selection,select))))
            {
                AddVisit(backVisits,view);
                forwardVisits.Clear();
            }
        }
        void RestoreView(Visit view)
        {
            ChangePath(view.Folder,view.Recursive,false);
            settingPath=true;
            try
            {
                Box("DiskType").SelectedIndex=view.Kind;Box("DiskSort").SelectedIndex=view.Order;
                Field("DiskQuery").Text=view.Search;
            }
            finally{settingPath=false;}
            BrowseFolder(view.Folder,view.Selection);
        }
        bool CanVisit(Visit view)
        {
            if(view==null)return false;
            try{return Directory.Exists(FileTree.Resolve(data.Root,view.Folder));}
            catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {return false;}
        }
        void Revisit(bool back)
        {
            if(!Ready || fileJob!=null || data==null)return;
            if(back && (comparing || duplicates) && beforeResults!=null){EndResults();return;}
            var list=back?backVisits:forwardVisits;
            while(list.Count!=0)
            {
                var view=list.Last();list.RemoveAt(list.Count-1);
                if(!CanVisit(view))continue;
                AddVisit(back?forwardVisits:backVisits,ViewNow());
                RestoreView(view);return;
            }
            DiskControls(true);
        }
        void EndResults()
        {
            if(CanVisit(beforeResults))RestoreView(beforeResults);
            else MoveTo(currentFolder);
        }
        void RefreshArrows(bool ready)
        {
            Button("DiskBack").IsEnabled=ready && (backVisits.Count>0 || beforeResults!=null);
            Button("DiskForward").IsEnabled=ready && forwardVisits.Count>0;
            Button("EditAddress").IsEnabled=ready;
        }
    }
}
