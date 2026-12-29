using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("L4D2 Desk · 堆枪分散实验")]
[assembly: AssemblyProduct("L4D2 Desk 本地工具")]
[assembly: AssemblyVersion("1.0.0.0")]
namespace L4D2Desk.LocalDrops
{
    internal sealed class Panel {
        readonly Window window;
        readonly TextBlock step,how,status,foot;
        readonly TextBox command;
        readonly Button action,exit;
        readonly DispatcherTimer timer;
        Lease session;
        bool showCommand;
        T Field<T>(string name) where T:class {
            var c=window.FindName(name) as T;
            if(c==null)throw new InvalidOperationException("界面组件不可用。");
            return c;
        }
        internal Panel(){
            using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("DropUI.xaml"))
                window=(Window)XamlReader.Load(xml);
            step=Field<TextBlock>("Step");how=Field<TextBlock>("How");status=Field<TextBlock>("Status");
            foot=Field<TextBlock>("Foot");command=Field<TextBox>("Cmd");
            action=Field<Button>("Action");exit=Field<Button>("ExitButton");
            timer=new DispatcherTimer(DispatcherPriority.Background) {Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=(s,e)=>Observe();
            action.Click+=(s,e)=>Run();
            exit.Click+=(s,e)=>window.Close();
            window.Closing+=(s,e)=>{
                if(session!=null&&!Ended()&&MessageBox.Show(window,
                    "退出工具会移除命令文件。如果控制台最后一次提示 ON，请先再执行一次命令，确认显示 OFF。直接退出后，本关中已开启的效果可能持续到换图。\n\n确定退出吗？",
                    "退出堆枪分散",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) {
                    e.Cancel=true;
                    return;
                }
                Finish();
            };
        }
        bool Ended(){
            try{return session==null||session.Ended;}catch{return true;}
        }
        void Note(string message,bool bad=false) {
            status.Text=message;
            status.Foreground=bad?new SolidColorBrush(Color.FromRgb(163,63,23)):new SolidColorBrush(Color.FromRgb(32,101,76));
        }
        void Ready(string text) {
            step.Text="在游戏控制台执行命令";
            how.Text="看到 Local drop spacing ON 表示开启。请以最后一次提示为准，ON 时再执行可关闭。";
            command.Text=text;
            command.Visibility=Visibility.Visible;
            action.Content="复制命令";
            exit.Content="退出工具";
            Note("临时文件已准备。此窗口不会读取控制台，也不会替你开启。");
            foot.Text="请保留此窗口。条件变化时会自动停止，再执行一次会确认 OFF。换图需重新开启。退出工具会移除脚本，已挪动的枪不会移回。";
            showCommand=true;
        }
        void Run(){
            if(session==null&&!showCommand) {
                action.IsEnabled=false;
                try {
                    session=Lease.Prepare();
                    Ready(session.Command);
                    timer.Start();
                } catch(Exception e) {
                    Finish();
                    Note(e is InvalidOperationException||e is IOException?e.Message:"无法核对当前游戏。请检查游戏进程和目录权限。",true);
                } finally {action.IsEnabled=true;}
                return;
            }
            if(Ended()){Observe();return;}
            try{Clipboard.SetText(command.Text);Note("已复制。请返回游戏，打开控制台粘贴并回车。");}
            catch{command.Focus();command.SelectAll();Note("剪贴板暂时被占用，命令已选中。可以按 Ctrl+C 复制。",true);}
        }
        void Observe(){
            if(session==null||!Ended())return;
            bool ok=Finish();
            step.Text="这一局已经结束";
            how.Text=ok?"已移除临时脚本。下次进图后可以重新准备。":"工具已停止。请检查下方的文件提示。";
            command.Text="";command.Visibility=Visibility.Collapsed;
            showCommand=false;
            action.Content="重新准备脚本";exit.Content="关闭";
            foot.Text="仅供 -insecure 本地合作战役使用。需要 sv_lan 1 和 sv_cheats 1。";
            if(ok)Note("旧命令已失效，游戏配置保持原样。");
        }
        bool Finish() {
            timer.Stop();
            if(session==null)return true;
            var current=session;session=null;
            current.Dispose();
            if(!current.LeftFile&&!current.LeftFolder)return true;
            var label=current.LeftFile?"文件被替换、修改或正被占用，已保留。请检查\n"+current.FileName:
                "脚本已移除。目录中可能有其他文件，已保留目录。\n"+Path.GetDirectoryName(current.FileName);
            Note(label,true);
            MessageBox.Show(window,label,"清理提示",MessageBoxButton.OK,MessageBoxImage.Information);
            return false;
        }

#if VERIFICATION
        void Picture(string mode) {
            var v=(FrameworkElement)window.Content;
            int w=566,h=509;
            v.Width=w;v.Height=h;
            ((ScrollViewer)v).Background=window.Background;
            v.Measure(new Size(w,h));v.Arrange(new Rect(0,0,w,h));v.UpdateLayout();
            var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            image.Render(v);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using(var file=new FileStream(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Check-"+mode+".png"),FileMode.CreateNew))png.Save(file);
            var scroll=(ScrollViewer)v;
            if(scroll.ScrollableWidth>0||scroll.ScrollableHeight>0)throw new InvalidOperationException("overflow "+scroll.ScrollableHeight);
        }
#endif
        [STAThread]
        static int Main(){
#if VERIFICATION
            var demo=new Panel();
            demo.Picture("initial");
            demo.Ready("script_execute desk_drop15_fedc4231aacc");
            demo.Picture("prepared");
            Console.WriteLine("PASS both layouts.");
            return 0;
#else
            bool first;
            using(var m=new Mutex(true,@"Local\L4D2Desk_LocalDrops_v1",out first)) {
                if(!first){
                    MessageBox.Show("本桌面已有一个窗口，请切换到那个窗口。","堆枪分散");
                    return 1;
                }
                Panel app=null;
                try {
                    app=new Panel();
                    app.window.ShowDialog();
                    return 0;
                } catch {
                    MessageBox.Show("无法继续，请检查本地游戏和用户权限。","堆枪分散");
                    return 1;
                } finally {
                    app?.Finish();
                    m.ReleaseMutex();
                }
            }
#endif
        }
    }
}
