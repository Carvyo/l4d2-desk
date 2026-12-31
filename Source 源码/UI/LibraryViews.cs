using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        // Session-only bookmarks. No scan or file handle is retained, and changing
        // the game directory drops every selection, including the chapter.
        sealed class LibraryView
        {
            internal int Scope,State,Sort;
            internal string Query,Item,Chapter,FileQuery,FilePath;
            internal bool Module,Files,FileText;
            internal static LibraryView For(Entry entry,string chapter)=>new LibraryView{
                Query="",Item=entry?.ItemKey,Module=entry?.Module==true,FilePath=entry?.Path,Chapter=chapter
            };
            // Two SMX files in regular and disabled folders may have the same
            // ItemKey. Keep a file filter attached to the exact file only.
            bool SameKey(Entry x)=>x!=null && Module==x.Module && Library.Ignore.Equals(Item,x.ItemKey);
            internal bool Matches(Entry x)=>SameKey(x) && Library.Ignore.Equals(FilePath,x.Path);
            internal int Index(List<Entry> entries)
            {
                int exact=entries.FindIndex(Matches);
                if(exact>=0 || !Module)return exact;
                int same=entries.FindIndex(SameKey);
                return same<0 || entries.FindIndex(same+1,SameKey)>=0?-1:same;
            }
        }
        readonly Dictionary<int,LibraryView> libraryViews=new Dictionary<int,LibraryView>();
        LibraryView pendingView;
        int renderedScope;
        string renderedQuery="";
        LibraryView CaptureView()
        {
            if(data==null || reviewPicks)return null;
            var x=Selected;
            return new LibraryView {
                Scope=renderedScope,State=Box("StateFilter").SelectedIndex,Sort=Box("Sort").SelectedIndex,
                Query=query.Text,Item=x?.ItemKey,Module=x?.Module==true,FilePath=x?.Path,
                Chapter=(List("Chapter").SelectedItem as ChapterChoice)?.Id,
                Files=x!=null && Get<Grid>("FilePanel").Visibility==Visibility.Visible,
                FileQuery=fileQuery.Text,FileText=fileTextMode
            };
        }
        void RememberLibrary()
        {
            var view=pendingView??CaptureView();
            if(view!=null)libraryViews[view.Scope]=view;
        }
        void VisitCategory(int index)
        {
            if(data==null)return;
            bool leavingReview=reviewPicks;
            EndPickedView();
            if(index==renderedScope)
            {
                OpenPage("Library");
                if(leavingReview || renderedQuery!=query.Text || scope.SelectedIndex!=index || items.ItemsSource==null)Filter();
                return;
            }
            RememberLibrary();
            libraryViews.TryGetValue(index,out var previous);
            SwitchLibrary(index,previous);
        }
        void SwitchLibrary(int index,LibraryView view)
        {
            changing=true;
            try
            {
                scope.SelectedIndex=index;
                query.Text=view?.Query??"";
                Box("StateFilter").SelectedIndex=view?.State??0;
                Box("Sort").SelectedIndex=view?.Sort??0;
                pendingView=view;
            }
            finally{changing=false;}
            debounce.Stop();OpenPage("Library");Filter();
        }
        void ResetLibrary()
        {
            if(reviewPicks)
            {
                query.Clear();debounce.Stop();Filter();query.Focus();return;
            }
            SwitchLibrary(scope.SelectedIndex,LibraryView.For(Selected,(List("Chapter").SelectedItem as ChapterChoice)?.Id));
            query.Focus();
        }
        // Accept only the identifier in a known Workshop URL, never follow the
        // link. Keep all other queries as literal search terms.
        static readonly Regex WorkshopLink=new Regex(
            @"\A(?:https?://)?(?:www\.)?steamcommunity\.com/(?:sharedfiles|workshop)/filedetails/?\?([^\s#]+)(?:#[^\s]*)?\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string[] SearchTerms(string input)
        {
            string text=(input??"").Trim();
            var match=WorkshopLink.Match(text);
            if(match.Success)
            {
                var ids=match.Groups[1].Value.Split('&').Where(s=>s.StartsWith("id=",StringComparison.OrdinalIgnoreCase)).ToArray();
                if(ids.Length==1 && Regex.IsMatch(ids[0].Substring(3),@"\A[1-9][0-9]{0,19}\z"))
                    return new[]{ids[0].Substring(3)};
            }
            string[] parts=text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length==2 && Library.Ignore.Equals(parts[0],"map") && MapCommand(parts[1])!=null)
                return new[]{parts[1]};
            return parts.Length>1?parts.Distinct(Library.Ignore).ToArray():parts;
        }
        void RestoreChapter(string id)
        {
            var levels=List("Chapter");
            if(string.IsNullOrEmpty(id))return;
            var row=levels.Items.OfType<ChapterChoice>().FirstOrDefault(c=>Library.Ignore.Equals(c.Id,id));
            if(row==null)return;
            levels.SelectedItem=row;
            levels.ScrollIntoView(row);
        }

        void ConnectViews()
        {
            root.SizeChanged+=delegate{ShowRoot();};
            root.IsKeyboardFocusWithinChanged+=delegate{ShowRoot();};
            Button("StartBrowse").Click+=delegate{Choose();};
            Button("StartDetected").Click+=delegate{
                if(data!=null || work!=null || detected=="")return;
                root.Text=detected;
                Start();
            };
            Button("RestoreRoot").Click+=delegate{
                if(data==null || work!=null || managing)return;
                root.Text=data.Root;
                root.Focus();root.SelectAll();
            };
            Button("EmptyAction").Click+=delegate{emptyPrimary?.Invoke();};
            Button("EmptySecond").Click+=delegate{emptySecondary?.Invoke();};
            Button("ResetSetupSearch").Click+=delegate{
                if(!Ready)return;
                updatingSetup=true;
                try{Field("SetupQuery").Clear();Box("SetupKind").SelectedIndex=0;}
                finally{updatingSetup=false;}
                FilterSetup();Field("SetupQuery").Focus();
            };
            RefreshViewState();
        }
        void RefreshViewState()
        {
            bool first=data==null,loading=work!=null;
            Get<Border>("StartPanel").Visibility=Show(first);
            Get<Grid>("SearchBar").Visibility=Get<Grid>("LibrarySplit").Visibility=Show(!first);
            ShowRoot();
            Button("RestoreRoot").Visibility=Show(!first && !SameRoot && !loading && !managing);
            if(!first)return;
            Button("Import").Visibility=Button("ImportFolder").Visibility=Visibility.Collapsed;
            Button("StartDetected").Visibility=Show(detected!="" && !Library.Ignore.Equals(detected,root.Text));
            Button("StartDetected").ToolTip=detected;
            Get<WrapPanel>("StartButtons").Visibility=Text("StartTip").Visibility=Show(!loading);
            Text("StartTitle").Text=loading?Ui.T("正在整理内容库"):Ui.T("找到你的游戏");
            Text("StartHint").Text=loading?Ui.T("正在读取本地模组、地图和插件。可随时取消扫描。"):
                Ui.T("拖入 Left 4 Dead 2 文件夹或 left4dead2.exe，也可在上方粘贴路径。");
        }
        // The game chooser accepts the executable or the content subfolder.
        // Never climb out of an arbitrary mod folder or treat input as a command.
        internal static string GameInput(string input)
        {
            var raw=(input??"").Trim().Trim('"').Replace('/','\\').TrimEnd('\\');
            if(!Regex.IsMatch(raw,@"\A[A-Za-z]:\\") || raw.IndexOf(':',2)>=0)return input;
            try
            {
                var name=Path.GetFileName(raw);
                if(!Library.Ignore.Equals(name,"left4dead2")&&!Library.Ignore.Equals(name,"left4dead2.exe"))return input;
                var parent=Path.GetDirectoryName(raw);
                if(!DeskIndex.Game(parent) || !Library.Plain(raw))return input;
                if(Library.Ignore.Equals(name,"left4dead2") && DeskIndex.Game(raw))return input;
                return parent;
            }
            catch(Exception ex) when(ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException ||
                ex is NotSupportedException || ex is System.Security.SecurityException){return input;}
        }
        bool CanDropGame=>data==null && work==null && !managing && !closed;
        internal void DropGame(string[] paths)
        {
            if(!CanDropGame)return;
            string location=paths?.Length==1?GameInput(paths[0]):null;
            if(!DeskIndex.Game(location))
            {
                Text("StartTitle").Text=Ui.T("请先选择游戏目录");
                Text("StartHint").Text=Ui.T("需要包含 left4dead2.exe 的游戏文件夹。扫描后，再把模组或插件拖到这里。");
                return;
            }
            root.Text=location;
            Start();
        }

        Action emptyPrimary,emptySecondary;
        void EmptyResults(bool empty,bool byFile,bool hasQuery)
        {
            emptyPrimary=emptySecondary=null;
            bool noPlugins=empty && byFile && data.PluginFiles.Count==0 && data.Setup!=null &&
                !hasQuery && Box("StateFilter").SelectedIndex==0;
            Get<StackPanel>("NoPlugins").Visibility=Show(noPlugins);
            Get<Border>("ContentInspect").Visibility=Show(!empty);
            Grid.SetColumnSpan(Get<Border>("ContentRows"),empty?3:1);
            Get<ScrollViewer>("EmptyView").Visibility=Text("Empty").Visibility=Show(empty && !noPlugins);
            if(!empty || noPlugins)return;
            int section=scope.SelectedIndex;
            string title,detail,glyph="\uE721",left,right=null;
            if(reviewPicks)
            {
                title=Ui.T("已选内容里没有匹配项");
                detail=Ui.T("清空搜索会显示所有已选组，勾选会保留。");
                left=Ui.T("清空搜索");emptyPrimary=ResetLibrary;
                right=Ui.T("返回原列表");emptySecondary=TogglePickedView;
            }
            else if(hasQuery || Box("StateFilter").SelectedIndex>0)
            {
                title=Ui.T("当前筛选没有结果");
                detail=Ui.T("可以单独清除搜索词或状态，也可以重置当前分类。");
                bool state=Box("StateFilter").SelectedIndex>0;
                left=state?Ui.T("清除状态筛选"):Ui.T("清空搜索");
                emptyPrimary=()=>{
                    if(state)Box("StateFilter").SelectedIndex=0;
                    else{query.Clear();Filter();}
                    query.Focus();query.SelectAll();
                };
                if(state && hasQuery)
                {
                    right=Ui.T("重置当前分类");emptySecondary=ResetLibrary;
                }
                else if(section!=0 && hasQuery)
                {
                    right=Ui.T("在全部内容中搜索");
                    emptySecondary=()=>{RememberLibrary();SwitchLibrary(0,new LibraryView{Query=query.Text});};
                }
            }
            else if(section==14)
            {
                title=Ui.T("还没有收藏");glyph="\uE734";
                detail=Ui.T("点详情右上角的星标，将常用模组和插件放在这里。");
                left=Ui.T("浏览内容库");emptyPrimary=()=>VisitCategory(0);
            }
            else if(section==2 || section==4 || section==13 || byFile)
            {
                title=Ui.T("这里还没有插件");glyph="\uE74C";
                detail=Ui.T("在插件安装中选择一个包或整套插件库，先检查前置，再预览安装。");
                left=Ui.T("去安装插件");emptyPrimary=()=>OpenPage("Install");
            }
            else if(section==0 || section==6 || section==11 || section==7)
            {
                title=section==6?Ui.T("还没有第三方地图"):section==11?Ui.T("还没有手动导入记录"):Ui.T("这里还没有内容");
                glyph=section==6?"\uE707":"\uE8B7";
                detail=section==6?Ui.T("拖入地图 VPK，或在工坊同步完成后重新扫描。"):Ui.T("拖入本地模组或插件，确认预览后再安装。工坊同步完成后可按 F5 重新扫描。");
                left=Ui.T("导入文件");emptyPrimary=()=>{if(Ready)Attempt(ChooseImportFiles);};
                right=Ui.T("扫描记录");emptySecondary=Report;
            }
            else
            {
                title=Ui.T("该分类没有内容");glyph="\uE8B7";
                detail=section==3?Ui.T("请等待 Steam 同步工坊内容，完成后按 F5 重新扫描。"):Ui.T("试试其他分类，或查看本次扫描记录。");
                left=Ui.T("浏览内容库");emptyPrimary=()=>VisitCategory(0);
                right=Ui.T("扫描记录");emptySecondary=Report;
            }
            Text("EmptyGlyph").Text=glyph;
            Text("EmptyTitle").Text=title;Text("Empty").Text=detail;
            Button("EmptyAction").Content=left;
            Button("EmptySecond").Content=right;
            Button("EmptySecond").Visibility=Show(right!=null);
        }

        void ShowRoot()
        {
            string path=root.Text;
            if(string.IsNullOrWhiteSpace(path))
            {
                Text("RootHint").Visibility=Visibility.Visible;
                Text("RootHint").Text=Ui.T("粘贴游戏路径后按 Enter");
                root.Opacity=1;
                return;
            }
            // Leave the actual editor, clipboard and accessibility value intact.
            // Abbreviate the middle, not the install name at the end.
            bool compact=!root.IsKeyboardFocusWithin && SameRoot && !obsolete;
            root.Opacity=compact?0:1;
            Text("RootHint").Visibility=Show(compact);
            if(!compact)return;
            double room=Math.Max(0,root.ActualWidth-40);
            string last=path.TrimEnd('\\');
            var hint=Text("RootHint");
            var face=new System.Windows.Media.Typeface(hint.FontFamily,hint.FontStyle,hint.FontWeight,hint.FontStretch);
            double pixels=System.Windows.Media.VisualTreeHelper.GetDpi(hint).PixelsPerDip;
            Func<string,bool> fits=s=>new System.Windows.Media.FormattedText(s,System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,face,hint.FontSize,hint.Foreground,null,System.Windows.Media.TextOptions.GetTextFormattingMode(hint),pixels).Width<=room;
            if(last.Length>3 && last[1]==':' && !fits(last))
            {
                int slash=last.LastIndexOf('\\');
                string suffix=last.Substring(slash+1);
                if(slash>2)
                {
                    string prefix=last.Substring(0,3)+"…";
                    string best=prefix+last.Substring(slash);
                    if(fits(best))
                    {
                        while((slash=last.LastIndexOf('\\',slash-1))>2)
                        {
                            string longer=prefix+last.Substring(slash);
                            if(!fits(longer))break;
                            best=longer;
                        }
                        last=best;
                    }
                    else last=suffix;
                }
            }
            hint.Text=last;
        }
        bool ViewKeys(KeyEventArgs e)
        {
            bool ctrl=Keyboard.Modifiers==ModifierKeys.Control;
            if(ctrl && e.Key==Key.L && page!="Disk" && root.IsEnabled)
            {
                root.Focus();root.SelectAll();
                return true;
            }
            if(data==null)
            {
                if(!ctrl || e.Key!=Key.F || !root.IsEnabled)return false;
                root.Focus();root.SelectAll();return true;
            }
            if(ctrl && e.Key==Key.F && page=="Library" && Get<Grid>("FilePanel").IsVisible)
            {
                fileQuery.Focus();fileQuery.SelectAll();
                return true;
            }
            if(Keyboard.Modifiers!=ModifierKeys.None || work!=null || managing)return false;
            if(e.Key==Key.Escape && e.IsRepeat)return true;
            if(e.Key==Key.Escape && root.IsKeyboardFocusWithin && !SameRoot)
            {
                root.Text=data.Root;root.SelectAll();return true;
            }
            if(e.Key==Key.Escape)
            {
                foreach(string box in new[]{"Query","FileQuery","SceneQuery","DiskQuery","ConfigQuery","CheckQuery","SetupQuery","OutputQuery"})
                {
                    var field=Field(box);
                    if(!field.IsKeyboardFocusWithin || field.Text.Length==0)continue;
                    field.Clear();if(field==query)Filter();return true;
                }
            }
            if((e.Key==Key.Enter || e.Key==Key.Down) && page=="Library" && query.IsKeyboardFocusWithin)
            {
                if(e.IsRepeat)return true;
                if(debounce.IsEnabled)Filter();
                if(Selected!=null)
                {
                    items.ScrollIntoView(Selected);items.UpdateLayout();
                    (items.ItemContainerGenerator.ContainerFromItem(Selected) as ListBoxItem)?.Focus();
                }
                return true;
            }
            return false;
        }
    }
}
