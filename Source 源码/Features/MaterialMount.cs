using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // The guardian publishes one new add-on. Source discovers it at startup.
    // The protected render ticket binds its random leaf and digest to this game.
    // Do not restore a stale addonlist: the player and Workshop may have changed it.
    internal sealed class MaterialMount
    {
        internal const string Prefix="desk_materials_";
        const string Empty="-1", Unverified="-2", Slow="-3";
        internal const string NotListed="-4";
        readonly string root,id,digest;
        readonly byte[] package;
        internal readonly string Tag;
        internal bool Ready=>digest!=null;
        internal string LeafName=>Prefix+id+".vpk";
        internal string Destination=>Target(root,AddonsDir+LeafName);
        string ListPath=>Target(root,Checklist);
        string Staging(string suffix)=>Path.Combine(root,@"bin\DeskRender",id+suffix);
        internal string Ticket=>"MAT1|"+id+"|"+Tag;
        static string Conflict=>Ui.T("临时材质包或模组清单已变化，未覆盖。请检查后再次还原。");

        MaterialMount(string game,string ident,string tag,byte[] bytes=null)
        {
            root=game; id=ident; Tag=tag; package=bytes;
            int split=tag.IndexOf(':');
            if(split>0) digest=tag.Substring(split+1);
        }
        static bool Positive(string tag)=>tag!=null && Regex.IsMatch(tag,@"\A[1-9][0-9]{0,2}:[0-9A-F]{64}\z");
        internal static bool Valid(string tag)=>tag=="" || tag==Empty || tag==Unverified ||
            tag==Slow || tag==NotListed || Positive(tag);
        internal static string Describe(string tag)
        {
            if(string.IsNullOrEmpty(tag)) return Ui.T("未选");
            if(tag==Empty) return Ui.T("已跳过，没有可用引用");
            if(tag==Slow) return Ui.T("已跳过，检查超时");
            if(tag==NotListed) return Ui.T("未确认清单已启用");
            if(!Positive(tag)) return Ui.T("已跳过，无法确认资源顺序");
            return tag.Substring(0,tag.IndexOf(':'))+Ui.T(" 条临时引用");
        }
        internal static MaterialMount Decode(string root,string record)
        {
            var parts=record.Split('|');
            Assert(parts.Length==3 && parts[0]=="MAT1" &&
                (Positive(parts[2]) ? Regex.IsMatch(parts[1],@"\A[a-f0-9]{32}\z") :
                  parts[1]=="-" && (parts[2]==Empty || parts[2]==Slow || parts[2]==Unverified)),Conflict);
            return new MaterialMount(root,parts[1],parts[2]);
        }
        internal static bool Owned(string game,string path)
        {
            try
            {
                new RenderBridge(game).Lab(out _,out _,out var mount);
                return mount?.Ready==true && Library.Ignore.Equals(mount.Destination,path) &&
                    RenderBridge.Matches(path,mount.digest);
            }
            catch(Exception){return false;} // Unrecognized add-ons remain visible.
        }
        internal static MaterialMount Prepare(string root)
        {
            try
            {
                Dir(Path.Combine(root,AddonsDir));
                string list=Target(root,Checklist);
                if(Exists(list))
                {
                    var items=AddonListEditor.Read(Read(list));
                    if((File.GetAttributes(list)&FileAttributes.ReadOnly)!=0 || items.Count>=30000 ||
                       items.Keys.Any(k=>k.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase)))
                        return new MaterialMount(root,"-",Unverified);
                }
                byte[] vpk;
                int count;
                using(var scan=new MaterialLookup(root)) vpk=scan.Build(out count);
                if(vpk==null) return new MaterialMount(root,"-",Empty);
                var mount=new MaterialMount(root,Guid.NewGuid().ToString("N"),
                    count.ToString(CultureInfo.InvariantCulture)+":"+Hash(vpk),vpk);
                Expect(mount.Destination,"-");
                return mount;
            }
            catch(TimeoutException){return new MaterialMount(root,"-",Slow);}
            catch(Exception e) when(!(e is OutOfMemoryException)){return new MaterialMount(root,"-",Unverified);}
        }
        internal void Install()
        {
            if(!Ready) return;
            string stage=Staging(".new");
            Dir(Path.GetDirectoryName(stage));
            Assert(package!=null && Hash(package)==digest,Conflict);
            Expect(Destination,"-");
            RenderBridge.Put(stage,package);
            File.Move(stage,Destination);
            Expect(Destination,digest);
        }
        internal FileStream Pin()
        {
            if(!Ready) return null;
            Assert(package!=null,Conflict);
            return RenderBridge.Pin(Destination,package);
        }
        internal string Report()
        {
            if(!Ready) return Tag;
            try
            {
                if(Exists(ListPath) && AddonListEditor.Read(Read(ListPath)).TryGetValue(LeafName,out bool on) && on)
                    return Tag;
            }
            catch(IOException) {}
            catch(InvalidDataException) {}
            catch(UnauthorizedAccessException) {}
            return NotListed;
        }

        // Recover even if a previous writer stopped midway through a staging
        // file. Only discard an exact prefix of the intended, verified output.
        static void DiscardStage(string stage,byte[] expected)
        {
            if(!Exists(stage)) return;
            Assert(expected!=null,Conflict);
            var bytes=Read(stage,expected.Length);
            Assert(bytes.SequenceEqual(expected.Take(bytes.Length)),Conflict);
            RenderBridge.RemoveOwned(stage,Hash(bytes));
        }
        internal void Restore()
        {
            if(!Ready) return;
            var stage=Staging(".new");
            Dir(Path.GetDirectoryName(stage));
            if(Exists(stage))
            {
                if(RenderBridge.Matches(stage,digest)) RenderBridge.RemoveOwned(stage,digest);
                else
                {
                    byte[] verified;
                    using(var scan=new MaterialLookup(root)) verified=scan.Build(out _);
                    Assert(verified!=null && Hash(verified)==digest,Conflict);
                    DiscardStage(stage,verified);
                }
            }
            var path=Destination;
            if(Exists(path))
            {
                Assert(RenderBridge.Matches(path,digest),Conflict);
                RenderBridge.RemoveOwned(path,digest);
            }
            var list=ListPath;
            if(!Exists(list)) return;
            var current=Read(list);
            var edited=AddonListEditor.WithoutSession(current,LeafName);
            if(ReferenceEquals(edited,current)) return;
            var temp=Staging(".list");
            DiscardStage(temp,edited);
            RenderBridge.Put(temp,edited);
            Journal.Guard(root);
            Expect(list,Hash(current));
            Expect(temp,Hash(edited));
            File.Replace(temp,list,null);
            Expect(list,Hash(edited));
        }
    }
}
