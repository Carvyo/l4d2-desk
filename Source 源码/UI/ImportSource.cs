using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace L4D2Desk
{
    internal sealed partial class Desktop
    {
        static string ImportFolderHint=>Ui.English?
            "Choose or drop JS-MODS, MODS, a JSGME folder, a plugin folder, left4dead2 or addons.":
            "选择或拖入 JS-MODS、MODS、JSGME 整合包、插件文件夹、left4dead2 或 addons。";

        void ChooseSource()
        {
            if(!Ready)return;
            // A connected archive has a temporary extraction directory. Show its original location instead.
            string start=data.LibraryProblem==""?data.LibraryRequest:"";
            if(PluginArchive.Supported(start)||LegacyScanner.ManagerFile(start))start=Path.GetDirectoryName(start);
            if(!string.IsNullOrEmpty(start))
            {
                try{start=LegacyScanner.OutsidePath(start,data.Root);}
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException){start="";}
            }
            string folder=ImportFolderPicker.Select(Window,Ui.English?"Choose a plugin folder or library":"选择插件文件夹或插件库",start);
            if(!string.IsNullOrEmpty(folder))ImportFiles(new[]{folder});
        }

        void ChooseImportFiles()
        {
            if(!Ready)return;
            var dialog=new OpenFileDialog {
                Title=Ui.English?"Choose JSGME.ini, JSGME.exe, an archive or a batch of VPK or SMX files":"选择 JSGME.ini、JSGME.exe、压缩包，或一批同类型的 VPK、SMX 文件",
                Filter=Ui.English?
                    "Supported files|*.zip;*.7z;*.smx;*.vpk;JSGME.ini;JSGME.exe|JSGME library|JSGME.ini;JSGME.exe|Archives (*.zip, *.7z)|*.zip;*.7z|SourceMod plugins (*.smx)|*.smx|Maps and mods (*.vpk)|*.vpk":
                    "全部支持的文件|*.zip;*.7z;*.smx;*.vpk;JSGME.ini;JSGME.exe|JSGME 插件库|JSGME.ini;JSGME.exe|压缩包 (*.zip, *.7z)|*.zip;*.7z|独立插件 (*.smx)|*.smx|地图与模组 (*.vpk)|*.vpk",
                Multiselect=true,CheckFileExists=true,RestoreDirectory=true,DereferenceLinks=false
            };
            if(dialog.ShowDialog(Window)==true)ImportFiles(dialog.FileNames);
        }

        static string SmxPackage(string path,ScanResult scan)
        {
            // Picking an SMX inside a JSGME library must not bypass its package
            // checks, even when the module is new and absent from the catalog.
            int start=path.LastIndexOf("\\"+SafeFiles.PluginDir,StringComparison.OrdinalIgnoreCase);
            if(start<=2)return null;
            string key=path.Substring(start+1),folder=path.Substring(0,start);
            var parent=new DirectoryInfo(folder).Parent;
            if(parent!=null&&LegacyScanner.DeclaredLibrary(parent,scan.Root))
                return LegacyScanner.OutsidePath(folder,scan.Root);
            if(!PluginCatalog.ByPath.ContainsKey(key))return null;
            if(SmxImports.PathAllowed(key) && scan.Setup?.Items.Any(x=>Library.Ignore.Equals(x.Owner?.Path,folder))==true)
                return null; // OpenSmx already knows how to select the existing complete package.
            string file=LegacyScanner.OutsidePath(path,scan.Root,false);
            PluginRules.Single(file);
            return PluginCatalog.Approved(key,SafeFiles.Hash(SafeFiles.Read(file,16777216)))?folder:null;
        }

        // Return the installation source, or null to keep the existing loose-file preview.
        internal static string IdentifySource(string[] paths,ScanResult scan,CancellationToken token)
        {
            SafeFiles.Assert(paths.Length<=24,Ui.English?"Choose up to 24 files at once.":"一次最多选择 24 个文件。");
            foreach(var path in paths)
            {
                token.ThrowIfCancellationRequested();
                // Reject network and relative paths before even probing whether this is a directory.
                SafeFiles.Assert(Regex.IsMatch(path,@"^[A-Za-z]:\\") && path.IndexOf(':',2)<0 &&
                    new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed,
                    Ui.English?"Choose a file or folder on a local fixed drive.":"请选择本机固定磁盘上的文件或文件夹。");
                SafeFiles.Assert(Library.Plain(path),Ui.T("拒绝访问链接：")+path);
                bool folder=(File.GetAttributes(path)&FileAttributes.Directory)!=0;
                if(folder || LegacyScanner.ManagerFile(path) || PluginArchive.Supported(path))
                {
                    SafeFiles.Assert(paths.Length==1,Ui.English?"Choose one folder or archive at a time.":"文件夹或压缩包请一次选择一个，不能与其他文件混选。");
                    return folder || LegacyScanner.ManagerFile(path) || PluginArchive.IsLibrary(path,scan.Root,token)?path:null;
                }
                bool smx=path.EndsWith(".smx",StringComparison.OrdinalIgnoreCase);
                if(smx)
                {
                    var package=SmxPackage(Path.GetFullPath(path),scan);
                    if(package!=null)
                    {
                        SafeFiles.Assert(paths.Length==1,Ui.English?"Select a plugin package separately.":"整套插件请单独选择，避免拆散配套文件。");
                        return package;
                    }
                    if(paths.Length==1)return null;
                }
                SafeFiles.Assert(smx || path.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase),
                    Ui.English?"Choose an existing plugin folder or a ZIP, 7Z, SMX or VPK file.":"请选择已有的插件文件夹，或 ZIP、7Z、SMX、VPK 文件。");
            }
            return null;
        }

        // Drag/drop, the two file pickers and the editable path all use the same classification.
        // Release the identification job before Start or Manage takes ownership of the progress bar.
        internal async void ImportFiles(string[] files)
        {
            if(!Ready || closed || files==null || files.Length==0)return;
            var scan=data;
            var paths=files.Select(p=>(p??"").Trim().Trim('"').Replace('/','\\')).ToArray();
            try
            {
                string source;
                var job=work=new CancellationTokenSource();
                managing=true;
                try
                {
                    CancelTools();
                    root.IsEnabled=Button("Browse").IsEnabled=false;
                    Button("Scan").Content=Ui.English?"Cancel":"取消识别";
                    Tell(Ui.English?"Identifying the source. No changes have been made.":"正在识别安装源，尚未修改游戏…");
                    RefreshActions();
                    source=await Task.Run(()=>IdentifySource(paths,scan,job.Token),job.Token);
                    job.Token.ThrowIfCancellationRequested();
                }
                finally
                {
                    work=null;job.Dispose();managing=false;
                    Button("Scan").Content=Ui.T("重新扫描");
                    Button("Scan").IsEnabled=Button("Browse").IsEnabled=root.IsEnabled=true;
                    RefreshActions();
                }
                if(closed || data!=scan || !Ready)return;
                Tell(scanStatus); // Start or Manage may stop at the unsaved-edits prompt.
                if(source!=null)
                {
                    OpenPage("Install");OpenSource(source);Start(false,source);
                }
                else if(paths.Length==1 && paths[0].EndsWith(".smx",StringComparison.OrdinalIgnoreCase) && scan.Setup!=null)OpenSmx(paths[0]);
                else if(!CanWrite)Tell(scan.LockReason!=""?scan.LockReason:Ui.T("旧管理器记录无法核对，暂时只读。"));
                else Manage(paths,false,false);
            }
            catch(OperationCanceledException){Tell(Ui.English?"Identification canceled. No changes were made.":"已取消识别，未修改游戏。");}
            catch(Exception ex)
            {
                if(closed)return;
                if(page=="Install" && Get<StackPanel>("PackagePanel").Visibility==Visibility.Visible)
                {
                    if(paths.Length==1)Field("PackagePath").Text=paths[0];
                    SourceWarning(ex.Message);Tell(Ui.T("未更换插件库，保留原扫描结果。"));
                }
                else Problem(ex);
            }
        }
    }

    // .NET Framework 4.8 has no WPF folder picker. Use the Windows file dialog in
    // folder mode, including its address bar, and keep the legacy picker as a fallback.
    internal sealed class ImportFolderPicker : Forms.IWin32Window
    {
        public IntPtr Handle {get;private set;}

        internal static string Select(Window owner,string title,string start)
        {
            var parent=new ImportFolderPicker{Handle=new WindowInteropHelper(owner).Handle};
            try{return parent.Pick(title,start);}
            catch(Exception ex) when(ex is COMException || ex is InvalidCastException || ex is EntryPointNotFoundException ||
                ex is DllNotFoundException || ex is PlatformNotSupportedException)
            {
                using(var dialog=new Forms.FolderBrowserDialog{Description=title,ShowNewFolderButton=false,SelectedPath=start??""})
                    return dialog.ShowDialog(parent)==Forms.DialogResult.OK?dialog.SelectedPath:null;
            }
        }

        string Pick(string title,string start)
        {
            const uint NoChangeDir=0x8,PickFolders=0x20,ForceFileSystem=0x40,PathMustExist=0x800,NoDereferenceLinks=0x100000,FileSystemPath=0x80058000;
            const int Cancelled=unchecked((int)0x800704C7);
            var dialog=(IFileDialog)new FileOpenDialog();
            IShellItem initial=null,result=null;
            try
            {
                uint flags;
                dialog.GetOptions(out flags);
                dialog.SetOptions(flags|NoChangeDir|PickFolders|ForceFileSystem|PathMustExist|NoDereferenceLinks);
                dialog.SetTitle(title);
                var iid=typeof(IShellItem).GUID;
                if(!string.IsNullOrEmpty(start) && SHCreateItemFromParsingName(start,IntPtr.Zero,ref iid,out initial)==0)
                    dialog.SetFolder(initial);
                int hr=dialog.Show(Handle);
                if(hr==Cancelled)return null;
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out result);
                string path;
                result.GetDisplayName(FileSystemPath,out path);
                return path;
            }
            finally
            {
                if(result!=null)Marshal.ReleaseComObject(result);
                if(initial!=null)Marshal.ReleaseComObject(initial);
                Marshal.ReleaseComObject(dialog);
            }
        }

        // Windows SDK ShObjIdl_core.h. Preserve the vtable order through the last method used.
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IShellItem item);

        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog {}

        [ComImport,Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig]int Show(IntPtr owner);
            void SetFileTypes(uint count,IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events,out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint flags);
            void GetOptions(out uint flags);
            void SetDefaultFolder(IShellItem folder);
            void SetFolder(IShellItem folder);
            void GetFolder(out IShellItem folder);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint mode,[MarshalAs(UnmanagedType.LPWStr)] out string path);
        }
    }
}
