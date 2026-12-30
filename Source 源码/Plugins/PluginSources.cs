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

        // A library one wrapper below the chosen directory is common for unzipped
        // downloads. Look for explicit names only, never recurse through a drive.
        static string WrappedLibrary(string parent,CancellationToken token)
        {
            var named=Path.Combine(parent,"JS-MODS");
            if(FolderAt(named))return named;
            string candidate=null;
            int checkedFolders=0;
            foreach(var child in new DirectoryInfo(parent).EnumerateDirectories())
            {
                token.ThrowIfCancellationRequested();
                if(++checkedFolders>256)return null;
                if(!Component(child.Name) || child.Name.StartsWith("!",CI) || ExcludedDirs.Contains(child.Name) ||
                    Ignore.Equals(child.Name,"L4D2Desk-Data") || (child.Attributes & FileAttributes.ReparsePoint)!=0)continue;
                string nested=Path.Combine(child.FullName,"JS-MODS");
                bool found;
                try{found=FolderAt(nested);}
                catch(Exception ex) when(Recoverable(ex)){continue;}
                if(!found)continue;
                if(candidate!=null)throw new InvalidDataException(Ui.T("找到多个 JS-MODS，请选择要连接的那一个。"));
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
            if((File.GetAttributes(selected)&FileAttributes.Directory)==0)
            {
                scan.Staging=PluginArchive.OpenLibrary(selected,root,progress,token);
                if(scan.Staging.Skipped>0)scan.Warnings.Add(Ui.T("已跳过未匹配 Windows 清单的插件包。数量为 ")+scan.Staging.Skipped);
                scan.LibraryRequest=selected;
                scan.SelectedPackage=scan.Staging.Preferred;
                return OutsidePath(scan.Staging.Folder,root);
            }

            var dir=new DirectoryInfo(selected);
            if(!LibraryName(dir.Name))
            {
                // A backup can contain a game and its library side by side.
                // Only enter the explicit JS-MODS directory in that case.
                string nested=Path.Combine(selected,"JS-MODS");
                if(FolderAt(nested))
                {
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
                    if(!LibraryName(owner.Parent.Name))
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
            scan.LibraryRequest=selected;
            return selected;
        }
    }
}
