#if VERIFICATION
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;
using static L4D2Desk.PluginCatalog;

namespace L4D2Desk
{
    // Separate test process. Only its in-memory manifest uses synthetic digests.
    internal static class SourceChecks
    {
        static readonly CancellationToken Token=CancellationToken.None;
        static string run,game;
        static int checks;
        static void Check(bool ok,string name)
        {
            if(!ok)throw new Exception("FAIL "+name);
            Console.WriteLine("PASS "+name);checks++;
        }
        static void Put(string folder,string key,byte[] bytes)
        {
            var path=Path.GetFullPath(Path.Combine(folder,key));
            Assert(path.StartsWith(run+"\\",StringComparison.OrdinalIgnoreCase),"Fixture escaped");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var file=File.Open(path,FileMode.CreateNew,FileAccess.Write))file.Write(bytes,0,bytes.Length);
        }
        static string Snapshot(string folder)=>string.Join("|",Directory.GetFileSystemEntries(folder,"*",SearchOption.AllDirectories)
            .OrderBy(x=>x).Select(x=>File.Exists(x)?x+"="+Hash(x):x+"\\"));

        // SPFF directory, empty code/data and a one-letter name. Changing the
        // name preserves length and format so only digest validation can tell.
        static byte[] Module(byte letter)
        {
            byte[] labels=Encoding.ASCII.GetBytes(".code\0.data\0.names\0");
            const int strings=24+3*12;
            int code=strings+labels.Length,data=code+16,names=data+12,end=names+2;
            using(var stream=new MemoryStream())
            using(var b=new BinaryWriter(stream))
            {
                b.Write(0x53504646);b.Write((ushort)0x0107);b.Write((byte)0);
                b.Write(end);b.Write(end);b.Write((byte)3);b.Write(strings);b.Write(code);
                b.Write(0);b.Write(code);b.Write(16);
                b.Write(6);b.Write(data);b.Write(12);
                b.Write(12);b.Write(names);b.Write(2);
                b.Write(labels);b.Write(new byte[16]);
                b.Write(0);b.Write(0);b.Write(12);b.Write(letter);b.Write((byte)0);
                return stream.ToArray();
            }
        }
        static byte[] Sample(string key)=>IsModule(key)?Module(65):Encoding.UTF8.GetBytes("fixture "+key);
        static void Prepare()
        {
            game=Path.Combine(run,"game");
            Put(game,"left4dead2.exe",new byte[0]);
            Put(game,@"left4dead2\gameinfo.txt",Sample("game"));
            Put(game,Checklist,Encoding.UTF8.GetBytes("\"AddonList\" { }"));
            Directory.CreateDirectory(Path.Combine(game,Off));
            foreach(string key in PluginSetup.Core)
            {
                var bytes=Sample(key);
                ByNumber[2].Files[key]=Hash(bytes);
                Put(game,key,bytes);
            }
            // One SMX + source and one native-only package, with real catalog layouts.
            foreach(int n in new[]{3,30})
                foreach(string key in ByNumber[n].Files.Keys.ToArray())ByNumber[n].Files[key]=Hash(Sample(key));
            Zip(@"game\embedded.zip",Package(3,"inside"));
        }
        static Dictionary<string,byte[]> Package(int n,string prefix)=>
            ByNumber[n].Files.Keys.ToDictionary(key=>Path.Combine(prefix,key),Sample);
        static string Folder(string parent,string name,int n)
        {
            var folder=Path.Combine(parent,name);
            foreach(var file in Package(n,""))Put(folder,file.Key,file.Value);
            return folder;
        }
        static ScanResult Scan(string source)=>Library.Scan(game,s=>{},Token,source);
        static void Unavailable(string source,string reason)
        {
            using(var r=Scan(source))
                Check(r.LibraryProblem!="" && r.OutsidePackages==0 && r.Staging==null &&
                    r.Setup.Base.Active && r.Setup.Items.Count==0 && r.LockReason=="",reason);
        }
        static void Preview(ScanResult r,int n,string reason)
        {
            var item=r.Setup.Packages[n];
            Check(r.LibraryProblem=="" && item.CanInstall && item.Owner.OutsideLibrary &&
                !item.Owner.LegacyRecorded && r.LegacyFolder=="",reason+" "+r.LibraryProblem+" "+item.Block);
            var plan=r.Setup.Plan(item,Token);
            plan.VerifyScope();
            Check(plan.Changes.Count==item.Spec.Files.Count && plan.Changes.All(c=>c.Kind=="bundle" &&
                c.Source==Path.Combine(item.Owner.Path,c.To) && Hash(c.Source)==item.Spec.Files[c.To] &&
                c.After==item.Spec.Files[c.To]),"verified preview for "+reason);
        }
        static void Directories()
        {
            var parent=Path.Combine(run,"下载");
            var wrapper=Path.Combine(parent,"整合包");
            var library=Path.Combine(wrapper,"JS-MODS");
            var package=Folder(library,"改名插件",3);
            Folder(library,"扩展",30);
            Put(library,"JSGME.ini",Encoding.UTF8.GetBytes("[MODS]\n改名插件=1\n"));
            Put(wrapper,"left4dead2.exe",Sample("backup"));
            Put(wrapper,@"left4dead2\gameinfo.txt",Sample("backup"));
            Directory.CreateDirectory(Path.Combine(wrapper,AddonsDir));
            string original=Snapshot(parent);
            foreach(var source in new[]{library,wrapper,"  \""+parent.Replace('\\','/')+"/\"  "})
            {
                using(var result=new ScanResult{Root=game,LibraryRequest=source})
                    Check(LegacyScanner.ResolveSource(result,s=>{},Token)==library &&
                        result.LibraryRequest==library && result.SelectedPackage=="" && result.OnlyPackage=="",
                        "resolve library "+source);
            }
            foreach(string path in new[]{package,Path.Combine(package,"left4dead2"),Path.Combine(package,PluginDir)})
            {
                using(var r=Scan(path))
                {
                    Check(r.LibraryRequest==library && r.PackageLibrary==library && r.SelectedPackage=="改名插件" &&
                        r.OnlyPackage=="" && r.OutsidePackages==2 && r.Setup.Packages[30].CanInstall,
                        "package selection preserves sibling dependencies "+path);
                    Preview(r,3,"renamed plugin");
                }
            }
            Check(original==Snapshot(parent),"source library and JSGME records untouched");
            string loose=Path.Combine(run,"loose");
            var single=Folder(loose,"one",30);
            Folder(loose,"two",3);
            using(var r=Scan(Path.Combine(single,"left4dead2","addons")))
            {
                Check(r.LibraryRequest==single && r.PackageLibrary==loose && r.OnlyPackage=="one" &&
                    r.OutsidePackages==1 && r.Setup.Packages[3].Owner==null,"loose selection cannot import siblings");
                Preview(r,30,"single native package");
            }
            using(var r=Scan(single))Check(r.OutsidePackages==1 && r.OnlyPackage=="one","reopen saved loose selection");
            var named=Folder(loose,"folder.7z",30);
            using(var r=Scan(named))Check(r.OnlyPackage=="folder.7z" && r.OutsidePackages==1,"folder type wins over archive suffix");
            Folder(Path.Combine(parent,@"another\JS-MODS"),"copy",3);
            Unavailable(parent,"ambiguous wrapped libraries");
            Unavailable(Path.Combine(run,"missing"),"missing directory");
            Unavailable(game,"current game");
            Unavailable(Path.Combine(game,"left4dead2"),"game subdirectory");
            Unavailable(Path.Combine(game,"embedded.zip"),"archive inside the game");
            Unavailable(run,"ancestor of game");
            var adjacent=Folder(run,"standalone",30);
            using(var r=Scan(adjacent))
            {
                Check(r.OnlyPackage=="standalone" && r.OutsidePackages==1,"allow a single sibling without scanning its parent");
                Preview(r,30,"standalone beside game");
            }
            var other=Folder(Path.Combine(run,"copy"),"other",3);
            Put(other,@"left4dead2\gameinfo.txt",Sample("other"));
            Unavailable(Path.Combine(other,PluginDir),"another game selected through its plugin directory");
        }
        static string Zip(string name,Dictionary<string,byte[]> files)
        {
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true,new UTF8Encoding(false)))
                    foreach(var file in files)
                        using(var entry=zip.CreateEntry(file.Key.Replace('\\','/')).Open())
                            entry.Write(file.Value,0,file.Value.Length);
                Put(run,name,stream.ToArray());
            }
            return Path.Combine(run,name);
        }
        static HashSet<string> Staging()
        {
            var home=AppDomain.CurrentDomain.BaseDirectory;
            var paths=new HashSet<string>(Directory.GetDirectories(home,".desk-zip-*"),Library.Ignore);
            var data=Path.GetDirectoryName(Journal.Store(game));
            if(Directory.Exists(data))paths.UnionWith(Directory.GetDirectories(data,"src-*"));
            return paths;
        }
        static void CancelScan(string path)
        {
            var before=Staging();
            using(var cancel=new CancellationTokenSource())
            {
                try
                {
                    // Cancel after the archive has been opened and verified, while
                    // Library.Scan owns the staging tree but has not returned it.
                    using(Library.Scan(game,s=>{
                        var folder=Staging().Except(before).SingleOrDefault();
                        var spec=ByNumber[3];
                        if(folder!=null && spec.Files.Keys.All(k=>File.Exists(Path.Combine(folder,spec.Id,k))))
                            cancel.Cancel();
                    },cancel.Token,path)){}
                }
                catch(OperationCanceledException) when(cancel.IsCancellationRequested)
                {
                    Check(before.SetEquals(Staging()),"cancelling scan releases the verified archive");
                    return;
                }
                throw new Exception("Archive scan did not honor cancellation");
            }
        }
        static void Archives()
        {
            int id=0;
            foreach(var prefix in new[]{@"整合包\JS-MODS\改名插件","单包",""})
            {
                var files=Package(3,prefix);
                files.Add("README.txt",Sample("readme"));
                if(id==0)
                {
                    foreach(var file in Package(30,@"整合包\JS-MODS\扩展"))files.Add(file.Key,file.Value);
                    files.Add(@"整合包\JS-MODS\其他包\left4dead2\addons\unknown.dll",Sample("unlisted"));
                }
                string path=Zip("source"+id+".ZIP",files);
                string original=Hash(path),staged;
                Check(PluginArchive.IsLibrary(path,game,Token),"route library "+path);
                using(var r=Scan(path))
                {
                    Check(r.LibraryRequest==path && r.Staging!=null && r.PackageLibrary==r.Staging.Folder &&
                        r.OutsidePackages==(id==0?2:1),"archive source remains reopenable "+r.LibraryProblem);
                    staged=r.Staging.Folder;
                    Preview(r,3,"ZIP "+prefix);
                    if(id==0)Preview(r,30,"ZIP native package");
                    var stagedFiles=Directory.GetFiles(staged,"*",SearchOption.AllDirectories);
                    int expected=ByNumber[3].Files.Count+(id==0?ByNumber[30].Files.Count:0);
                    Check(stagedFiles.Length==expected && stagedFiles.All(file=>
                        r.Setup.Items.Any(i=>file.StartsWith(i.Owner.Path+"\\",StringComparison.OrdinalIgnoreCase) &&
                            Approved(file.Substring(i.Owner.Path.Length+1),Hash(file)))),"only catalog entries staged");
                }
                Check(!Directory.Exists(staged) && Hash(path)==original,"release staging and preserve ZIP");
                if(id==1)CancelScan(path);
                id++;
            }
            var duplicate=Package(3,@"JS-MODS\one");
            foreach(var file in Package(3,@"JS-MODS\two"))duplicate.Add(file.Key,file.Value);
            Unavailable(Zip("duplicate.zip",duplicate),"two copies of the same plugin in one ZIP");
            var changed=Package(3,"wrong");
            var module=ByNumber[3].Modules.Single();
            changed[Path.Combine("wrong",module)]=Module(66);
            SmxNeeds.Inspect(Module(66));
            var damaged=Path.Combine(run,"damaged");
            foreach(var file in changed)Put(damaged,file.Key,file.Value);
            using(var r=Scan(Path.Combine(damaged,"wrong")))
            {
                var item=r.Setup.Packages[3];
                Check(item.Owner!=null && item.State==InstallState.Conflict && !item.CanInstall,
                    "same length and valid SMX format cannot replace the catalog digest");
            }
            var bad=Zip("wrong.zip",changed);
            Check(PluginArchive.IsLibrary(bad,game,Token),"bad digest still routes to library validation");
            Unavailable(bad,"bad ZIP cannot supply a partially verified plugin");
            var incomplete=Zip("incomplete.zip",new Dictionary<string,byte[]>{{module,Sample(module)}});
            Check(PluginArchive.IsLibrary(incomplete,game,Token),"known package path takes priority over standalone SMX");
            Unavailable(incomplete,"missing companion file blocks the package");
        }
        static void Standalone(string name,byte[] bytes,string target,string kind)
        {
            Put(run,name,bytes);
            var zip=Zip(name+".zip",new Dictionary<string,byte[]>{{"download/"+name,bytes},{"README.txt",Sample("text")}});
            Check(!PluginArchive.IsLibrary(zip,game,Token),"ordinary ZIP stays in file import "+name);
            using(var scan=Scan(""))
                foreach(string file in new[]{Path.Combine(run,name),zip})
                {
                    string temp;
                    using(var stage=new ArchiveInput())
                    {
                        var plan=stage.Plan(scan,new[]{file},Token);
                        plan.VerifyScope();
                        var change=plan.Changes.Single(c=>c.Addition);
                        temp=stage.Folder;
                        Check(change.Kind==kind && change.To==target && change.After==Hash(bytes) &&
                            (file==zip?temp!=null && change.Origin.Contains(zip) && plan.Guards[zip]==Hash(zip):
                            temp==null && change.Source==file),"ordinary preview "+Path.GetFileName(file));
                    }
                    if(temp!=null)Check(!Directory.Exists(temp),"release ordinary staging "+name);
                }
        }
        [STAThread]
        static int Main()
        {
            try
            {
                Console.OutputEncoding=new UTF8Encoding(false);
                string home=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                string scratch=Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\";
                Assert(home.StartsWith(scratch,StringComparison.OrdinalIgnoreCase) && Library.Plain(home),
                    "Run SourceChecks from a new build in Scratch 临时");
                run=Path.Combine(home,"src-"+Guid.NewGuid().ToString("N").Substring(0,12));
                Assert(!Exists(run),"Fixture already exists");
                Directory.CreateDirectory(run);
                try
                {
                    Prepare();
                    string original=Snapshot(game);
                    var folders=Staging();
                    Directories();
                    Archives();
                    Standalone("sample.vpk",Verify.Bundle(2,true),AddonsDir+"sample.vpk","add");
                    Standalone("sample.smx",Module(67),Off+"sample.smx","plugin");
                    Check(Snapshot(game)==original && !Directory.Exists(Journal.Store(game)),
                        "source selection and previews never change the game or create backups");
                    Check(folders.SetEquals(Staging()),
                        "no staging left after success or rejection");
                }
                finally
                {
                    Assert(Path.GetDirectoryName(run)==home && Library.Plain(run),"Fixture location changed");
                    Directory.Delete(run,true);
                }
                Console.WriteLine("PASS "+checks+" source checks");
                return 0;
            }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
    }
}
#endif
