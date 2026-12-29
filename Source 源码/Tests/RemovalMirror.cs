#if VERIFICATION
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Optional, disk-intensive integration test. Only copy reviewed deployment targets and
    // matching legacy sources. No real game binary, Steam account, backups or admin files.
    internal static class RemovalMirror
    {
        static readonly CancellationToken Token=CancellationToken.None;
        static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
        static ScanResult Scan(string root)=>Library.Scan(root,_=>{},Token);
        static ChangePlan Review(ScanResult scan)=>Uninstall.Build(scan,scan.Items.Where(x=>x.Removable),Token);
        static Dictionary<string,string> Fingerprints(string root)=>Directory.GetFiles(root,"*",SearchOption.AllDirectories)
            .ToDictionary(x=>x.Substring(root.Length+1),x=>Hash(x),Eq);
        static void Same(Dictionary<string,string> previous,Dictionary<string,string> current)
        {
            Assert(previous.Count==current.Count && previous.All(x=>current.ContainsKey(x.Key) && current[x.Key]==x.Value),
                "Mirror file names, count or checksums do not match.");
        }
        static string Inside(string root,string key)
        {
            foreach(string part in key.Split('\\'))Leaf(part);
            string file=Path.GetFullPath(Path.Combine(root,key));
            Assert(file.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),"Unexpected destination");
            var parent=Path.GetDirectoryName(file);Directory.CreateDirectory(parent);Dir(parent);
            Assert(!Exists(file),"Mirror was not clean");return file;
        }
        static void Stub(string root,string key)
        {
            using(File.Open(Inside(root,key),FileMode.CreateNew,FileAccess.Write)){}
        }
        static int Main(string[] args)
        {
            try
            {
                var parent=Path.GetFullPath(args.Single()).TrimEnd('\\');
                Dir(parent);
                Assert(parent.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时","L4D2")+"\\",StringComparison.OrdinalIgnoreCase) &&
                    Eq.Equals(parent,AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')),"Expected a dedicated test build directory");
                var root=Path.Combine(parent,"Replica");
                Assert(!Exists(root),"Use a fresh test folder");
                var live=Scan(Library.DefaultRoot);
                var preview=Review(live);
                var reviewed=preview.Changes.ToDictionary(c=>c.To,c=>c.Before,Eq);
                var source=new Dictionary<string,string>(Eq);
                foreach(var c in preview.Changes)
                {
                    Assert(c.Kind=="erase" && Uninstall.Allowed(c.To) || c.Kind=="list" && c.To==Checklist,"Unexpected target in mirror test");
                    source.Add(c.To,c.Destination(live.Root));
                }
                foreach(var package in live.Items.Where(e=>e.Source=="JSGME" && e.Removable && !e.Module))
                {
                    Leaf(package.Id);
                    foreach(var key in package.LegacyPayload)
                    {
                        Assert(Uninstall.Allowed(key),"Unexpected legacy member");
                        string file=Path.Combine(live.LegacyFolder,package.Id,key);
                        Regular(file);source.Add(Path.Combine("JS-MODS",package.Id,key),file);
                    }
                }
                long total=source.Values.Sum(x=>new FileInfo(x).Length);
                Assert(total>0 && total<12L*1024*1024*1024 && new DriveInfo(Path.GetPathRoot(parent)).AvailableFreeSpace>4*total+1073741824,
                    "The optional sample is too large for this test volume.");
                Console.WriteLine("Read-only scope: groups="+live.Choices.Values.Count(x=>x.Removable)+
                    " deployed="+preview.Changes.Count(x=>x.Removing)+" checklist="+preview.Changes.Count(x=>x.Kind=="list")+
                    " legacy sources="+(source.Count-reviewed.Count)+" total bytes="+total);
                Directory.CreateDirectory(root);Dir(root);
                Stub(root,"left4dead2.exe");Stub(root,@"left4dead2\gameinfo.txt");
                Stub(root,PluginDir+"admin-flatfile.smx");
                Stub(root,@"left4dead2\cfg\server.cfg");
                Directory.CreateDirectory(Path.Combine(root,PluginDir,"disabled"));
                foreach(var kv in source)
                {
                    Regular(kv.Value);
                    var dest=Inside(root,kv.Key);
                    File.Copy(kv.Value,dest,false);
                }
                var initial=Fingerprints(root);
                Assert(reviewed.All(pair=>initial[pair.Key]==pair.Value),"Incomplete copy of the reviewed files");
                var copy=Scan(root);
                var plan=Review(copy);
                Assert(plan.Root==root && !Eq.Equals(plan.Root,live.Root),"Unverified mirror root");
                Same(reviewed,plan.Changes.ToDictionary(x=>x.To,x=>x.Before,Eq));
                Console.WriteLine("PASS isolated scan produced identical target paths and SHA-256 hashes");
                var remaining=new Dictionary<string,string>(initial,Eq);
                foreach(var change in plan.Changes)
                {
                    if(change.Removing)remaining.Remove(change.To);
                    else remaining[change.To]=change.After;
                }
                Journal.Apply(plan);
                Same(remaining,Fingerprints(root));
                var fresh=Scan(root);
                Assert(fresh.Workshop==0 && fresh.LocalVpk==0 && fresh.Remnants.Count==0 && fresh.Missing.Count==0 &&
                    fresh.PluginFiles.Count==1 && fresh.PluginFiles[0].PathName=="admin-flatfile.smx" && fresh.Activity.Count==1,
                    "A package, orphan or dangling reference survived cleanup");
                Console.WriteLine("PASS one approved batch removed all selected files, no stale entries or thumbnails; retained protected and source files intact");
                Journal.Undo(root,fresh.Activity.Single().Id);
                Same(initial,Fingerprints(root));
                var restored=Scan(root);
                Assert(restored.Activity.Count==0 && restored.Remnants.Count==0 && restored.Workshop==live.Workshop &&
                    restored.Choices.Values.Count(e=>e.Removable)==live.Choices.Values.Count(e=>e.Removable),"Restored index differs");
                Console.WriteLine("PASS undo matched "+initial.Count+" file hashes and restored all removable groups");
                Console.WriteLine("REMOVAL MIRROR PASS");return 0;
            }
            catch(Exception error){Console.WriteLine(error);return 1;}
        }
    }
}
#endif
