using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace L4D2Desk
{
    internal sealed partial class ScanResult : IDisposable
    {
        // The persistent request is a folder or the original archive, never a
        // session directory. Single loose packages must not expose siblings.
        internal string SelectedPackage="", OnlyPackage="";
        internal PluginArchive Staging;
        internal string ManagerVersion="";
        internal readonly List<string> SkippedPackages=new List<string>();
        internal int UnsupportedPackages=>SkippedPackages.Count;
        internal static string ExplainSkipped(string name,IEnumerable<string> files,bool excluded=false)
        {
            var keys=files.ToArray();
            string reason;
            if(keys.Any(k=>k.EndsWith(".so",StringComparison.OrdinalIgnoreCase)))
                reason=Ui.T("包含 Linux 组件，请选择 Windows 版本。");
            else if(keys.Any(k=>k.EndsWith(".sq3",StringComparison.OrdinalIgnoreCase)||k.EndsWith(".sqlite",StringComparison.OrdinalIgnoreCase)))
                reason=Ui.T("含数据库文件，保留本机数据，不直接替换。");
            else if(keys.Any(k=>k.EndsWith(@"\l4d2_admins_simple.cfg",StringComparison.OrdinalIgnoreCase)||
                k.EndsWith(@"\admins_simple.ini",StringComparison.OrdinalIgnoreCase)))
                reason=Ui.T("含管理员授权配置，请在「管理员」核对本机权限。");
            else if(excluded||keys.Any(PluginCatalog.Native))
                reason=Ui.T("含扩展或程序文件，需要完整匹配已核对的 Windows 清单。");
            else if(keys.Length>0&&keys.All(k=>k.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase)))
                reason=Ui.T("这是 CFG 配置包，请核对原文件后手动合并。");
            else if(keys.Length>0&&keys.All(k=>k.EndsWith(".nut",StringComparison.OrdinalIgnoreCase)))
                reason=Ui.T("这是 VScript 脚本包，请按作者说明核对安装。");
            else if(keys.Any(k=>k.EndsWith(".vpk",StringComparison.OrdinalIgnoreCase))&&
                keys.All(k=>new[]{".vpk",".jpg",".jpeg",".png"}.Contains(Path.GetExtension(k),Library.Ignore)))
                reason=Ui.T("这是 VPK 模组，请单独选择 VPK 文件导入。");
            else if(keys.Any(PluginCatalog.IsModule)&&keys.Any(k=>!PluginCatalog.IsModule(k)&&!PluginCatalog.IsSource(k)))
                reason=Ui.T("含配套文件，未匹配完整清单。请按原包说明核对版本，不能只装其中的 SMX。");
            else reason=Ui.T("版本或文件组合无法唯一确认。请核对插件包结构及 SMX。");
            return (string.IsNullOrWhiteSpace(name)?"left4dead2":Library.Clean(name,180))+"\n"+reason;
        }
        public void Dispose()
        {
            if(Staging==null)return;
            Staging.Dispose();
            Staging=null;
        }
    }

    internal static partial class LegacyScanner
    {
        static bool FolderAt(string path)
        {
            try { Check(path,true);return true; }
            catch(Exception e) when(Missing(e)){return false;}
        }

        static bool PackageAt(string path)=>FolderAt(Path.Combine(path,SafeFiles.AddonsDir.TrimEnd('\\')));
        static bool LibraryName(string name)=>Ignore.Equals(name,"JS-MODS") || Ignore.Equals(name,"MODS");

        internal static bool ManagerFile(string path)
        {
            var name=Path.GetFileName(path);
            return Ignore.Equals(name,"JSGME.ini")||Ignore.Equals(name,"JSGME.exe");
        }
        static string ConfiguredLibrary(string parent)
        {
            string file=Path.Combine(parent,"JSGME.ini");
            string text;
            try{text=ReadLegacy(file);}
            catch(Exception ex) when(Missing(ex)){return null;}
            string name;
            if(!ParseSection(text,"[MODS FOLDER]").TryGetValue("Name",out name))return null;
            name=name.Trim('"');
            // Ignore stale [JSGME DETAILS] FullPath fields in redistributed packs.
            // Only a single ordinary child can be selected by [MODS FOLDER].
            if(!Component(name)||name.StartsWith("!",CI)||ExcludedDirs.Contains(name)||
                Ignore.Equals(name,"left4dead2")||Ignore.Equals(name,"L4D2Desk-Data")||name!=name.Trim())
                throw new InvalidDataException(Ui.T("JSGME 的 Name 只能指定同目录下的一个插件库文件夹。"));
            return Path.Combine(parent,name);
        }
        static string DirectLibrary(string parent)
        {
            var configured=ConfiguredLibrary(parent);
            if(configured!=null)
            {
                if(!FolderAt(configured))throw new InvalidDataException(Ui.T("找不到 JSGME.ini 指定的插件库，请核对 Name 或直接选择插件库。"));
                return configured;
            }
            var first=Path.Combine(parent,"JS-MODS");
            var other=Path.Combine(parent,"MODS");
            bool js=FolderAt(first),mods=FolderAt(other);
            if(js&&mods)throw new InvalidDataException(Ui.T("找到多个 JSGME 插件库，请直接选择其中一个。"));
            return js?first:mods?other:null;
        }
        internal static bool DeclaredLibrary(DirectoryInfo candidate,string root)
        {
            if(LibraryName(candidate.Name))return true;
            var parent=candidate.Parent;
            if(parent==null)return false;
            // Reading a package alone does not authorize scanning neighbouring
            // folders unless this is explicitly a JSGME library.
            try
            {
                var path=OutsidePath(parent.FullName,root);
                return Ignore.Equals(candidate.FullName,ConfiguredLibrary(path));
            }
            catch(Exception ex) when(Recoverable(ex)||ex is InvalidDataException){return false;}
        }
        static void NoteManager(ScanResult scan,string parent)
        {
            if(string.IsNullOrEmpty(parent))return;
            try
            {
                string file=Path.Combine(parent,"JSGME.exe");
                Check(file,false);
                // Read the file's version resource only. Never launch it or follow
                // paths from another machine that may still be in the INI.
                var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
                scan.ManagerVersion=version.FileMajorPart==0?"JSGME":"JSGME "+new Version(
                    version.FileMajorPart,version.FileMinorPart,version.FileBuildPart,version.FilePrivatePart);
            }
            catch(Exception ex) when(Recoverable(ex)||ex is System.ComponentModel.Win32Exception){}
        }

        // A library one wrapper below the chosen directory is common for unzipped
        // downloads. Look for explicit names only, never recurse through a drive.
        static string WrappedLibrary(string parent,CancellationToken token)
        {
            var named=DirectLibrary(parent);
            if(named!=null)return named;
            string candidate=null;
            int checkedFolders=0;
            foreach(var child in new DirectoryInfo(parent).EnumerateDirectories())
            {
                token.ThrowIfCancellationRequested();
                if(++checkedFolders>256)return null;
                if(!Component(child.Name) || child.Name.StartsWith("!",CI) || ExcludedDirs.Contains(child.Name) ||
                    Ignore.Equals(child.Name,"L4D2Desk-Data") || (child.Attributes & FileAttributes.ReparsePoint)!=0)continue;
                string nested;
                try{nested=DirectLibrary(child.FullName);}
                catch(Exception ex) when(Recoverable(ex)){continue;}
                if(nested==null)continue;
                if(candidate!=null)throw new InvalidDataException(Ui.T("找到多个 JSGME 插件库，请直接选择其中一个。"));
                candidate=nested;
            }
            return candidate;
        }

        // Used only as a suggestion in the connection panel. Never auto-import
        // adjacent content or select between competing sources.
        internal static string NearbySource(string root)
        {
            try
            {
                string parent=OutsidePath(AppDomain.CurrentDomain.BaseDirectory,root);
                string folder=WrappedLibrary(parent,CancellationToken.None);
                if(folder!=null)return OutsidePath(folder,root);
                var files=new DirectoryInfo(parent).EnumerateFiles().Take(128)
                    .Where(x=>(x.Attributes & FileAttributes.ReparsePoint)==0 && PluginArchive.Supported(x.Name)).Take(2).ToArray();
                if(files.Length==1)return files[0].FullName;
            }
            catch(Exception ex) when(Recoverable(ex)||ex is InvalidDataException){}
            return "";
        }

        internal static string ResolveSource(ScanResult scan,Action<string> progress,CancellationToken token)
        {
            string raw=scan.LibraryRequest.Trim().Trim('"').Replace('/','\\').TrimEnd('\\');
            string root=scan.Root;
            token.ThrowIfCancellationRequested();
            string selected=OutsidePath(raw,root,null);
            bool manager=(File.GetAttributes(selected)&FileAttributes.Directory)==0 && ManagerFile(selected);
            if(manager)
            {
                string parent=OutsidePath(Path.GetDirectoryName(selected),root);
                string folder=DirectLibrary(parent);
                if(folder==null && (LibraryName(Path.GetFileName(parent))||
                    DeclaredLibrary(new DirectoryInfo(parent),root)))folder=parent;
                SafeFiles.Assert(folder!=null,Ui.T("找不到 JSGME.ini 指定的插件库，请核对 Name 或直接选择插件库。"));
                NoteManager(scan,folder==parent?Path.GetDirectoryName(parent):parent);
                scan.LibraryRequest=selected;
                return OutsidePath(folder,root);
            }
            if((File.GetAttributes(selected)&FileAttributes.Directory)==0)
            {
                scan.Staging=PluginArchive.OpenLibrary(selected,root,progress,token);
                scan.SkippedPackages.AddRange(scan.Staging.SkippedDetails);
                if(scan.Staging.Skipped>0)scan.Warnings.Add(Ui.T("已跳过未匹配 Windows 清单的插件包。数量为 ")+scan.Staging.Skipped);
                scan.LibraryRequest=selected;
                scan.SelectedPackage=scan.Staging.Preferred;
                return OutsidePath(scan.Staging.Folder,root);
            }

            var dir=new DirectoryInfo(selected);
            if(!LibraryName(dir.Name))
            {
                // A backup can contain a game and its library side by side.
                // A configured folder wins over a stale default folder.
                string nested=DirectLibrary(selected);
                if(nested!=null)
                {
                    NoteManager(scan,selected);
                    scan.LibraryRequest=OutsidePath(nested,root);
                    return scan.LibraryRequest;
                }
                // Walk upward only to left4dead2 or the selected package. This
                // handles its addons, sourcemod, plugins, cfg and other children.
                var owner=PackageAt(selected)?dir:null;
                for(var p=dir;owner==null && p!=null && p.FullName.Length>=selected.Length-240;p=p.Parent)
                {
                    if(LibraryName(p.Name))break;
                    if(Ignore.Equals(p.Name,"left4dead2") && p.Parent!=null && PackageAt(p.Parent.FullName))
                        owner=p.Parent;
                }
                if(owner!=null)
                {
                    string package=OutsidePath(owner.FullName,root);
                    if(owner.Parent==null || owner.Name.StartsWith("!",CI) || ExcludedDirs.Contains(owner.Name) ||
                       File.Exists(Path.Combine(package,"left4dead2.exe")) || File.Exists(Path.Combine(package,@"left4dead2\gameinfo.txt")))
                        throw new InvalidDataException(Ui.T("请选择安装源，不能把另一份游戏当成插件包。"));
                    scan.SelectedPackage=owner.Name;
                    if(!DeclaredLibrary(owner.Parent,root))
                    {
                        // Only the checked package is a source. Its parent may
                        // also contain the game and must never be enumerated.
                        scan.OnlyPackage=owner.Name;
                        scan.LibraryRequest=package;
                        return owner.Parent.FullName;
                    }
                    selected=OutsidePath(owner.Parent.FullName,root);
                }
                else
                {
                    var wrapper=WrappedLibrary(selected,token);
                    if(wrapper!=null)selected=OutsidePath(wrapper,root);
                }
            }
            var resolved=new DirectoryInfo(selected);
            if(DeclaredLibrary(resolved,root))NoteManager(scan,resolved.Parent?.FullName);
            scan.LibraryRequest=selected;
            return selected;
        }
    }
}
