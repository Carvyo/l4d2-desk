#if VERIFICATION
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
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
                        if(folder!=null && Directory.EnumerateDirectories(folder).Any(dir=>
                            spec.Files.Keys.All(k=>File.Exists(Path.Combine(dir,k)))))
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
        static void CheckLimits()
        {
            Func<string,string,ConfigFile> parse=(name,text)=>ConfigFile.Parse(name,Encoding.UTF8.GetBytes(text));
            var opts=parse("bots.cfg","// Minimum: \"3\"\n// Maximum: \"8\"\nbots_limit \"4\"\n"+
                "// Minimum: \"-70\"\n// Maximum: \"6\"\nbots_join_limit \"1\"");
            var bots=opts.Options.Single(o=>o.Key=="bots_limit");
            Check(bots.Min=="3" && bots.Max=="8" && bots.Problem("9")!="" && bots.Problem("3")=="","stricter plugin limits win");
            Check(opts.Options.Single(o=>o.Key=="bots_join_limit").Min=="-1","stricter built-in lower bound wins");
            var votes=parse("basevotes.cfg","// Minimum: \"0.60\"\n// Maximum: \"2.0\"\nsm_vote_ban \"0.7\"\n"+
                "// Maximum: \"25\"\nsm_voteban_time \"10\"");
            Check(votes.Options.Single(o=>o.Key=="sm_vote_ban").Min=="0.6" && votes.Options.Single(o=>o.Key=="sm_vote_ban").Max=="1","decimal range intersection");
            Check(votes.Options.Single(o=>o.Key=="sm_voteban_time").Problem("26")!="","one-sided built-in bound retains plugin maximum");
            var conflict=parse("bots.cfg","// Minimum: \"35\"\nbots_limit \"4\"\n// Minimum: \"1.1\"\n// Maximum: \"1.9\"\nbots_join_limit \"1\"\nbots_join_flags \"0\"");
            Check(conflict.Options.Single().Key=="bots_join_flags" && conflict.Conflicts.Count==2,"reject empty and non-integral intersections without losing unrelated controls");
        }
        static void ManagerSources()
        {
            string wrapper=Path.Combine(run,"Jsgme");
            var cfg=Path.Combine(wrapper,"JSGME.ini");
            var managed=Path.Combine(wrapper,"新库=2");
            string config="[MODS FOLDER]\nName=\"新库=2\"\n[JSGME DETAILS]\nFullPath=C:\\unknown\\JSGME.exe\n";
            Put(wrapper,"JSGME.ini",Encoding.GetEncoding(936).GetBytes(config));
            Put(wrapper,"JSGME.exe",Encoding.ASCII.GetBytes("non-executable fixture"));
            Folder(Path.Combine(wrapper,"JS-MODS"),"unrelated",3);
            var pkg=Folder(managed,"custom",30);
            Folder(managed,"renamed",3);
            Folder(managed,"!BACKUP",3);
            Put(managed,"JSGME.ini",Encoding.ASCII.GetBytes("[MODS]\nrenamed=1\n"));
            string before=Snapshot(wrapper);
            foreach(string path in new[]{wrapper,cfg,Path.Combine(wrapper,"JSGME.exe"),managed,
                Path.Combine(managed,"JSGME.ini"),Path.Combine(pkg,"left4dead2")})
            using(var r=Scan(path))
                Check(r.PackageLibrary==managed&&r.OutsidePackages==2&&r.Setup.Packages[30].CanInstall&&
                    r.Setup.Packages[3].CanInstall&&!r.Setup.Packages[3].Owner.LegacyRecorded,
                    "JSGME custom library, no inherited activation "+Path.GetFileName(path)+" "+r.LibraryProblem);
            Check(before==Snapshot(wrapper),"external manager, index and files untouched");
            File.WriteAllText(cfg,config,Encoding.Unicode);
            using(var r=Scan(cfg))Check(r.PackageLibrary==managed,"UTF-16 custom JSGME path");
            File.WriteAllText(cfg,"[MODS FOLDER]\nName=..\\JS-MODS");
            Unavailable(cfg,"JSGME Name cannot escape the selected folder");
            File.Delete(cfg);
            Folder(Path.Combine(wrapper,"MODS"),"renamed",3);
            Unavailable(wrapper,"two default libraries require an explicit choice");
            using(var r=Scan(Path.Combine(wrapper,"MODS")))Check(r.Setup.Packages[3].CanInstall,"direct MODS path");
            var loose=Path.Combine(run,"Generic","MODS");
            var single=Path.Combine(loose,"独立插件");
            var payload=new Dictionary<string,byte[]>{
                {PluginDir+"demo123.smx",Module(85)},{Sm+@"scripting\demo123.sp",Sample("test")}
            };
            Put(single,"使用说明.txt",Sample("readme"));
            foreach(var file in payload)Put(single,file.Key,file.Value);
            var zip=Zip("generic.zip",payload.ToDictionary(x=>@"MODS\独立插件\"+x.Key,x=>x.Value));
            foreach(string source in new[]{Path.GetDirectoryName(loose),single,zip})
            using(var r=Scan(source))
            {
                var item=r.Setup.Items.Single(x=>x.SourceFile!="");
                Check(item.CanInstall&&item.Needs.Any(x=>x.Item.Platform)&&item.Owner.OutsideLibrary,
                    "independent module checked with its platform "+item.Block);
                var plan=r.Setup.Plan(item,Token);plan.VerifyScope();
                var change=plan.Changes.Single();
                Check(change.Kind=="activate"&&change.To==PluginDir+"demo123.smx"&&change.After==Hash(Module(85)),
                    "independent JSGME preview only installs the SMX");
            }
            Put(single,Sm+@"translations\required.txt",Sample("sidecar"));
            Folder(loose,"other",30);
            using(var r=Scan(""))
                Check(Desktop.IdentifySource(new[]{Path.Combine(single,PluginDir+"demo123.smx")},r,Token)==single,
                    "picking an unlisted JSGME module checks its package companions");
            Unavailable(single,"do not split a plugin or fall back to a different sibling package");
            using(var r=Scan(loose))
                Check(r.Setup.Packages[30].CanInstall&&r.UnsupportedPackages==1,
                    "an explicit library selection still shows other available packages");
            var extras=new Dictionary<string,byte[]>{
                {@"MODS\bindings\left4dead2\cfg\autoexec.cfg",Sample("cfg")},
                {@"MODS\scripts_only\left4dead2\scripts\vscripts\coop.nut",Sample("vscript")},
                {@"MODS\lobby\left4dead2\addons\lobby.vpk",Sample("lobby")},
                {@"MODS\lobby\left4dead2\addons\lobby.jpg",Sample("preview")}
            };
            foreach(var file in extras)Put(Path.GetDirectoryName(loose),file.Key,file.Value);
            foreach(var file in Package(30,@"MODS\other"))extras.Add(file.Key,file.Value);
            foreach(var source in new[]{loose,Zip("extras.zip",extras)})
            using(var r=Scan(source))
                Check(r.OutsidePackages==1&&new[]{"CFG","VScript","VPK"}.All(kind=>r.SkippedPackages.Any(msg=>msg.Contains(kind))),
                    "non-plugin JSGME entries explain their content without installation");
            payload.Add(Sm+@"extensions\extra.dll",Sample("extra"));
            Unavailable(Zip("unknown-dependency.zip",payload),"an extra native library prevents loose installation");
        }
        static void IndependentInstall()
        {
            string archive=Path.Combine(run,"generic.zip");
            string key=PluginDir+"demo123.smx",target=Path.Combine(game,key);
            var original=Snapshot(game);
            string staging;
            using(var result=Scan(archive))
            {
                staging=result.Staging.Folder;
                var node=result.Setup.Items.Single(x=>x.SourceFile!="");
                var plan=result.Setup.Plan(node,Token);
                Journal.Apply(plan);
                Check(Hash(target)==Hash(Module(85)),"standalone SMX from JSGME installed into fixture after preview");
            }
            // Read the saved receipt from disk after the first staging tree is gone.
            string source=Journal.History(game).Single().Steps.Single(c=>c.To==key).Source;
            Check(!Directory.Exists(staging)&&source.Contains(Path.GetFileName(archive))&&source.Contains(Path.GetFileName(key))&&
                source.IndexOf(Path.GetFileName(staging),StringComparison.OrdinalIgnoreCase)<0,
                "archived SMX receipt keeps the ZIP and module names without a temporary staging path");
            using(var result=Scan(archive))
            {
                Check(!result.Setup.Items.Any(x=>x.SourceFile!=""&&x.CanInstall),"prevent a second installation of the same SMX");
                var row=result.PluginFiles.Single(e=>e.Id==key);
                Check(row.ImportId!=""&&row.Switchable&&row.Removable&&result.Setup.Items.Single().Active,
                    "connected source does not mask the installed SMX or its receipt");
                Journal.Apply(ContentActions.Toggle(result,row));
            }
            using(var result=Scan(archive))
            {
                var row=result.PluginFiles.Single(e=>e.Id==Off+"demo123.smx");
                Check(row.SwitchState==false&&row.Removable&&result.Setup.Items.Single().CanInstall,
                    "connected SMX stays manageable when disabled");
                Journal.Apply(result.Setup.Plan(result.Setup.Items.Single(),Token));
            }
            using(var result=Scan(archive))
            {
                Journal.Apply(Uninstall.Build(result,new[]{result.PluginFiles.Single(e=>e.Id==key)},Token));
                Check(!Exists(target),"uninstall only removes the installed copy");
                for(int i=0;i<4;i++)Journal.Undo(game,Journal.HeadId(game));
            }
            Check(!Exists(target)&&Snapshot(game)==original,"undo independently imported module after the archive is closed");
        }
        static void LongPackageNames()
        {
            string title=new string('长',109)+"名";
            // Also force the long-path branch when the checkout is close to the drive root.
            string key=PluginDir+"demo_"+new string('z',Math.Max(2,90-AppDomain.CurrentDomain.BaseDirectory.Length))+".smx";
            string collision="_p01",other=PluginDir+"normal.smx";
            foreach(int pass in new[]{0,1,2})
            {
                var files=new Dictionary<string,byte[]>();
                if(pass==2)files.Add(Path.Combine("JS-MODS",collision,other),Module(88));
                files.Add(Path.Combine("JS-MODS",title,key),Module(87));
                if(pass==1)files.Add(Path.Combine("JS-MODS",collision,other),Module(88));
                string zip=Zip("long"+pass+".zip",files),before=Hash(zip),folder;
                using(var result=Scan(zip))
                {
                    var stage=result.Staging;
                    Check(stage!=null&&result.LibraryProblem==""&&result.OutsidePackages==files.Count,
                        "long JSGME name with "+files.Count+" package(s) "+result.LibraryProblem);
                    folder=stage.Folder;
                    string preferred=pass==2?collision:title;
                    Check(stage.Preferred==preferred&&result.SelectedPackage==preferred,
                        "preferred package keeps the original logical name");
                    string physical=stage.PhysicalName(title);
                    Check(physical!=title&&stage.LogicalName(physical)==title&&
                        Directory.GetDirectories(folder).Length==files.Count,
                        "long package gets a reversible private directory name");
                    if(pass==0)collision=physical; // Exercise the actual alias as a legitimate package name.
                    else Check(!Library.Ignore.Equals(physical,stage.PhysicalName(collision))&&
                        stage.LogicalName(stage.PhysicalName(collision))==collision,
                        "an alias-shaped user package cannot collide regardless of ZIP order");
                    foreach(var file in files)
                    {
                        string id=file.Key.Split('\\')[1],module=id==title?key:other;
                        var item=result.Setup.Items.Single(x=>x.Owner.Id==id);
                        string path=Path.Combine(folder,stage.PhysicalName(id),module);
                        Check(item.Name==id&&item.Owner.Title==id&&item.CanInstall&&item.SourceFile==path&&
                            path.Length<255&&Hash(path)==Hash(file.Value),"original title and independent contents survive aliasing");
                        var plan=result.Setup.Plan(item,Token);plan.VerifyScope();
                        var change=plan.Changes.Single();
                        Check(change.Kind=="activate"&&change.To==module&&change.After==Hash(file.Value)&&change.Source==path,
                            "preview links the right private file to the original SMX name");
                    }
                }
                Check(!Directory.Exists(folder)&&Hash(zip)==before,"long-name cleanup leaves the original ZIP unchanged");
            }
        }
        static void Disambiguate()
        {
            var first=ByNumber[71];var second=ByNumber[72];
            var keys=first.Files.Keys.ToArray();
            Check(keys.Length==10 && keys.Count(k=>first.Files[k]!=second.Files[k])==7,"point shop versions have the same ten paths and seven differing digests");
            var originalA=first.Files.ToArray();var originalB=second.Files.ToArray();
            var unique=keys.Where(k=>first.Files[k]!=second.Files[k]).ToArray();
            Func<int,string,byte[]> sample=(n,k)=>Encoding.UTF8.GetBytes((unique.Contains(k)?"version "+n:"common")+" at "+k);
            try
            {
                var both=new Dictionary<string,byte[]>();
                foreach(var n in new[]{71,72})
                    foreach(var key in keys)
                    {
                        var bytes=sample(n,key);
                        ByNumber[n].Files[key]=Hash(bytes);
                        both.Add(Path.Combine("renamed"+n,key),bytes);
                    }
                using(var stage=PluginArchive.OpenLibrary(Zip("both.zip",both),game,null,Token))
                    Check(stage.Skipped==0&&Directory.GetFiles(stage.Folder,"*",SearchOption.AllDirectories).Length==20,
                        "independently match two renamed versions sharing three files in one ZIP");
                foreach(var n in new[]{71,72})
                {
                    var bytes=keys.ToDictionary(k=>k,k=>sample(n,k));
                    var path=Zip("shop"+n+".zip",bytes);
                    using(var stage=PluginArchive.OpenLibrary(path,game,null,Token))
                        Check(stage.Preferred==ByNumber[n].Id && Directory.GetFiles(stage.Folder,"*",SearchOption.AllDirectories).Length==10,
                            "identify anonymous complete package "+n+" by content");
                    var folder=Path.Combine(run,"mix","MODS","renamed"+n);
                    foreach(var file in bytes)Put(folder,file.Key,file.Value);
                    using(var scan=Scan(folder))
                        Check(scan.Setup.Packages[n].Owner?.Id=="renamed"+n,"renamed directory matches version "+n+" by digest");
                    if(n==72)
                    {
                        bytes[unique.Last()]=sample(71,unique.Last());
                        Unavailable(Zip("mixed.zip",bytes),"reject combined files from two catalog versions");
                        foreach(var key in keys)second.Files[key]=first.Files[key];
                        Unavailable(Path.Combine(run,"shop71.zip"),"reject a tie even when all digests match");
                    }
                }
            }
            finally
            {
                foreach(var p in originalA)first.Files[p.Key]=p.Value;
                foreach(var p in originalB)second.Files[p.Key]=p.Value;
            }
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
        static void PreserveChanged()
        {
            string folder,changed;
            byte[] altered;
            using(var input=Scan(Path.Combine(run,"source1.ZIP")))
            {
                folder=input.Staging.Folder;
                changed=Directory.GetFiles(folder,"*",SearchOption.AllDirectories).First();
                var time=File.GetLastWriteTimeUtc(changed);
                altered=File.ReadAllBytes(changed);
                altered[0]^=1;
                File.WriteAllBytes(changed,altered);
                File.SetLastWriteTimeUtc(changed,time);
            }
            Check(Directory.GetFiles(folder,"*",SearchOption.AllDirectories).SequenceEqual(new[]{changed})&&
                File.ReadAllBytes(changed).SequenceEqual(altered),"same-size edited staging file survives cleanup while untouched files are released");
            Assert(Staging().Contains(folder)&&Library.Plain(folder)&&changed.StartsWith(folder+"\\",StringComparison.OrdinalIgnoreCase),"fixture root");
            File.Delete(changed);
            for(string dir=Path.GetDirectoryName(changed);dir!=folder;dir=Path.GetDirectoryName(dir))Directory.Delete(dir,false);
            Directory.Delete(folder,false);
        }
        // Pause at the worker-to-dispatcher handoff. In this race a fully
        // verified scan cannot observe cancellation until it returns to the UI.
        sealed class Posted:SynchronizationContext
        {
            readonly SynchronizationContext target=SynchronizationContext.Current;
            internal ManualResetEventSlim Ready;
            public override void Post(SendOrPostCallback callback,object state)
            {
                target.Post(callback,state);
                Interlocked.Exchange(ref Ready,null)?.Set();
            }
        }
        static void CloseDuringScan(bool returning)
        {
            var before=Staging();
            var context=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            using(var scan=Scan(""))
            using(var entered=new ManualResetEventSlim())
            using(var gate=new ManualResetEventSlim())
            {
                var ui=new Desktop(false);
                bool closed=false,released=true;
                ui.Window.Closed+=delegate{closed=true;};
                scan.LibraryRequest=Path.Combine(run,returning?"source0.ZIP":"wrong.zip");
                ui.Display(scan,0);
                // Hold the worker at the failed digest's cleanup. Closing must not
                // wait for disk I/O, and shutdown must not strand that cleanup.
                PluginArchive.Releasing=folder=>{
                    if(folder==null||returning)return;
                    entered.Set();
                    if(!gate.Wait(8000))released=false;
                };
                try
                {
                    var button=ui.Get<System.Windows.Controls.Button>("Scan");
                    if(returning)SynchronizationContext.SetSynchronizationContext(new Posted{Ready=entered});
                    button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Check(entered.Wait(5000),returning?"verified scan posted to UI":"archive verification reached the cleanup gate");
                    ui.Window.Close();
                    var drain=ui.FinishCleanup();
                    Check(closed&&!drain.IsCompleted&&Staging().Except(before).Any(),
                        "close the window immediately while canceled scan cleanup is still running");
                    gate.Set();
                    var frame=new DispatcherFrame();
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
                    var limit=System.Diagnostics.Stopwatch.StartNew();
                    timer.Tick+=delegate{if(drain.IsCompleted||limit.ElapsedMilliseconds>5000)frame.Continue=false;};
                    timer.Start();
                    try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
                    Check(drain.Status==System.Threading.Tasks.TaskStatus.RanToCompletion&&released&&Staging().SetEquals(before),
                        "shutdown waits through cancellation and the final archive cleanup");
                }
                finally
                {
                    gate.Set();PluginArchive.Releasing=null;
                    SynchronizationContext.SetSynchronizationContext(context);
                }
            }
        }
        static void BackgroundRelease()
        {
            var app=new System.Windows.Application {ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
            CloseDuringScan(false);
            CloseDuringScan(true);
            var ui=new Desktop(false);
            var retired=new List<string>();
            int owner=Thread.CurrentThread.ManagedThreadId;
            bool offThread=true,released=true;
            using(var first=Scan(Path.Combine(run,"source0.ZIP")))
            using(var next=Scan(Path.Combine(run,"source1.ZIP")))
            using(var entered=new ManualResetEventSlim())
            using(var gate=new ManualResetEventSlim())
            {
                string a=first.Staging.Folder,b=next.Staging.Folder;
                ui.Display(first,0);
                var wanted=first.Setup.Items.Single(x=>x.Number==3);
                var input=ui.Get<TextBox>("QuickQuery");
                var hits=ui.Get<ListBox>("QuickList");
                string before=Snapshot(game);
                ui.Get<Button>("QuickOpen").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                input.Text=wanted.Title;
                hits.SelectedItem=hits.Items.OfType<Desktop.QuickHit>().Single(x=>x.Package==wanted);
                ui.OpenQuickResult();
                Check(ui.Get<Grid>("InstallPage").Visibility==Visibility.Visible &&
                    (ui.Get<ListBox>("SetupRows").SelectedItem as InstallationRow)?.Item==wanted && Snapshot(game)==before,
                    "Quick find opens the matching ZIP package without installing it");
                ui.Get<TextBox>("SetupQuery").Text="not_in_fixture_xyz_0123";
                Check(ui.Get<StackPanel>("SetupNoMatch").Visibility==Visibility.Visible,"plugin no-match guidance");
                ui.Get<Button>("ResetSetupSearch").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(ui.Get<StackPanel>("SetupNoMatch").Visibility==Visibility.Collapsed &&
                    ui.Get<ListBox>("SetupRows").Items.Count==first.Setup.Items.Count,"plugin filter reset restores all packages");
                ui.Get<Button>("QuickOpen").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                input.Text=wanted.Title;
                PluginArchive.Releasing=folder=>{
                    offThread&=owner!=Thread.CurrentThread.ManagedThreadId;
                    lock(retired)retired.Add(folder);
                    entered.Set();
                    if(!gate.Wait(5000))released=false;
                };
                try
                {
                    ui.Display(next,0);
                    Check(ui.Get<Grid>("QuickLayer").Visibility==Visibility.Collapsed && hits.Items.Count==0,
                        "replacing the scan drops previous package references from quick results");
                    Check(entered.Wait(3000) && first.Staging==null && !ui.CleanupFinished.IsCompleted,
                        "rescan returns while previous archive is still being verified");
                    ui.Window.Close();
                    lock(retired)Check(next.Staging==null && retired.SequenceEqual(new[]{a}) &&
                        Directory.Exists(a) && Directory.Exists(b) && !ui.CleanupFinished.IsCompleted,
                        "closing queues the last archive without waiting or running cleanups in parallel");
                }
                finally
                {
                    gate.Set();
                    bool done=ui.CleanupFinished.Wait(5000);
                    PluginArchive.Releasing=null;
                    if(!done)throw new Exception("Cleanup timeout");
                    app.Shutdown();
                }
                Check(offThread && released && retired.SequenceEqual(new[]{a,b}) &&
                    !Directory.Exists(a) && !Directory.Exists(b),"both retired trees released in order off the dispatcher");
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
                    CheckLimits();Disambiguate();
                    Directories();ManagerSources();
                    Archives();LongPackageNames();
                    PreserveChanged();
                    BackgroundRelease();
                    Standalone("sample.vpk",Verify.Bundle(2,true),AddonsDir+"sample.vpk","add");
                    Standalone("sample.smx",Module(67),Off+"sample.smx","plugin");
                    Check(Snapshot(game)==original && !Directory.Exists(Journal.Store(game)),
                        "source selection and previews never change the game or create backups");
                    Check(folders.SetEquals(Staging()),
                        "no staging left after success or rejection");
                    IndependentInstall();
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
