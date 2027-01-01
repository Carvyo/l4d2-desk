#if VERIFICATION
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace L4D2Desk
{
    internal static class VolumeChecks
    {
        // Independently compute each member's VPK CRC, not the CRC of the containing ZIP or volume.
        static uint Crc(byte[] bytes)
        {
            uint n=uint.MaxValue;
            foreach(byte b in bytes)
            {
                n^=b;
                for(int i=0;i<8;i++)n=(n&1)==1?(n>>1)^0xEDB88320u:n>>1;
            }
            return ~n;
        }

        // The external volume starts with an entire VPK. The following bytes belong to the outer map.
        static byte[] Index(int version,byte[] inner,byte[] level)
        {
            using(var tree=new MemoryStream())
            using(var b=new BinaryWriter(tree))
            {
                void Word(string s){b.Write(Encoding.UTF8.GetBytes(s));b.Write((byte)0);}
                void Member(string ext,string dir,string name,byte[] data,int offset)
                {
                    Word(ext);Word(dir);Word(name);
                    b.Write(Crc(data));b.Write((ushort)0);b.Write((ushort)0);
                    b.Write((uint)offset);b.Write((uint)data.Length);b.Write((ushort)0xffff);
                    Word("");Word("");
                }
                Member("VPK","addons","embedded",inner,0);
                Member("bsp","maps","outer",level,inner.Length);
                Word("");
                using(var file=new MemoryStream())
                using(var writer=new BinaryWriter(file))
                {
                    writer.Write(0x55aa1234u);writer.Write(version);writer.Write((uint)tree.Length);
                    if(version==2)writer.Write(new byte[16]);
                    writer.Write(tree.ToArray());
                    return file.ToArray();
                }
            }
        }

        internal static void Run(string parent,Action<bool,string> check)
        {
            string scratch=Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\";
            if(!Library.Plain(parent)||!Path.GetFullPath(parent).StartsWith(scratch,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Volume tests require a scratch directory");
            Directory.CreateDirectory(parent);
            var wordTest=Path.Combine(parent,"vpk-word-"+Guid.NewGuid().ToString("N")+".vpk");
            void WriteWord(int length,bool complete)
            {
                using(var b=new BinaryWriter(File.Create(wordTest)))
                {
                    b.Write(0x55aa1234u);b.Write(1);b.Write(length+(complete?3:0));
                    b.Write(Enumerable.Repeat((byte)'A',length).ToArray());
                    if(complete)b.Write(new byte[3]);
                }
            }
            WriteWord(2048,true);
            check(Vpk.Read(wordTest,CancellationToken.None).Assets==0,"accept longest complete directory word");
            foreach(bool complete in new[]{true,false})
            {
                WriteWord(complete?2049:24,complete);bool rejected=false;
                try{Vpk.Read(wordTest,CancellationToken.None);}catch(InvalidDataException){rejected=true;}
                check(rejected,"reject long or incomplete directory words");
            }
            foreach(var encoding in new[]{Encoding.UTF8,Encoding.Unicode,Encoding.BigEndianUnicode,Encoding.GetEncoding(936)})
            {
                var word=encoding.GetPreamble().Concat(encoding.GetBytes("测试")).ToArray();
                var tree=new byte[]{7,0,33}.Concat(word).Concat(new byte[]{0,29}).ToArray();
                check(Library.DecodeRange(tree,3,word.Length)=="测试","directory slice decoding preserves text and boundaries");
            }
            foreach(int version in new[]{1,2})
            foreach(bool zip in new[]{false,true})
            {
                string home=Path.Combine(parent,"vol-"+Guid.NewGuid().ToString("N").Substring(0,16));
                if(Directory.Exists(home))throw new IOException("Existing volume fixture");
                Test(home,version,zip,(ok,label)=>check(ok,label+" / VPK "+version+(zip?" ZIP":" files")));
            }
        }

        static void Test(string home,int version,bool zip,Action<bool,string> check)
        {
            var token=CancellationToken.None;
            string root=Path.Combine(home,"game"),game=Path.Combine(root,"left4dead2"),files=Path.Combine(game,"addons");
            Directory.CreateDirectory(files);
            File.WriteAllText(Path.Combine(root,"left4dead2.exe"),"fixture");
            File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"fixture");
            string list=Path.Combine(game,"addonlist.txt");
            File.WriteAllText(list,"AddonList { }");
            string dir=Path.Combine(home,"Town_DIR.VPK"),part=Path.Combine(home,"TOWN_000.VPK"),other=Path.Combine(home,"Town_001.vpk");
            string owner=Path.Combine(files,"Town_dir.vpk"),chunk=Path.Combine(files,"Town_000.vpk"),loose=Path.Combine(files,"Town_001.vpk");
            var inner=Verify.Bundle(version,true,"inner");
            var different=Verify.Bundle(version,true,"other");
            var level=Encoding.ASCII.GetBytes("outer map fixture");
            var outer=Index(version,inner,level);
            var contents=inner.Concat(level).ToArray();
            ScanResult Scan()=>Library.Scan(root,s=>{},token);
            void Undo()=>Journal.Undo(root,Journal.HeadId(root));
            void Refuse(Action op,string label)
            {
                try{op();}
                catch(Exception ex)when(ex is InvalidDataException||ex is IOException){check(true,label);return;}
                check(false,label);
            }
            string[] Sources(string name,string folder="set")
            {
                var paths=new[]{other,part,dir};
                if(!zip)return paths;
                string archive=Path.Combine(home,name+".zip");
                using(var output=new ZipArchive(File.Create(archive),ZipArchiveMode.Create))
                foreach(string path in paths)
                using(var entry=output.CreateEntry((path==part?folder:"set")+"/"+Path.GetFileName(path)).Open())
                using(var source=File.OpenRead(path))source.CopyTo(entry);
                return new[]{archive};
            }
            File.WriteAllBytes(part,contents);File.WriteAllBytes(dir,outer);File.WriteAllBytes(other,different);
            using(var input=new ArchiveInput())
            {
                var p=input.Plan(Scan(),Sources("good"),token);
                check(p.Changes.Count==4&&p.Changes.Count(c=>c.Addition)==3&&!File.Exists(owner),"split and independent batch preview");
                Journal.Apply(p);
            }
            var result=Scan();
            var index=result.Items.Single(x=>x.MapNames.Contains("outer"));
            var independent=result.Items.Single(x=>x.MapNames.Contains("other"));
            check(result.Items.Count==2&&index.PackInfo.EmbeddedVpks==1&&index.PackInfo.VolumeStamps.Count==1&&
                  index.Switchable&&index.Removable&&independent.Switchable&&independent.Removable,
                  "an embedded header does not turn a volume into a standalone map");
            check(File.ReadAllBytes(chunk).SequenceEqual(contents)&&File.ReadAllBytes(owner).SequenceEqual(outer)&&
                !File.ReadAllText(list).Contains("_000"),"embedded bytes and outer payload are intact with one switch");
            var tree=FileTree.ReadFolder(root,@"left4dead2\addons",false,token);
            FileInspection Preview(string path)=>FileInspection.Inspect(root,tree.Items.Single(x=>Library.Ignore.Equals(x.Name,Path.GetFileName(path))),token);
            check(Preview(owner).Lines.Any(x=>x.Contains("embedded.vpk"))&&Preview(loose).Lines.Any(x=>x.Contains("other.bsp")),
                "file preview distinguishes the directory index from an independent numbered VPK");
            Refuse(()=>Preview(chunk),"a physical volume with an embedded header directs previews to its index");
            Journal.Apply(ContentActions.Toggle(result,index,true));
            check(Scan().Items.All(e=>e.Enabled==false),"batch toggles both packages but never a raw volume");
            Undo();
            result=Scan();
            Journal.Apply(Uninstall.Build(result,result.Items.Where(x=>x.MapNames.Contains("outer")),token));
            check(File.ReadAllBytes(loose).SequenceEqual(different)&&!File.Exists(owner)&&!File.Exists(chunk),
                "split uninstall preserves independent numbered map");
            Undo();Undo();
            check(!Directory.GetFiles(files).Any()&&File.ReadAllBytes(part).SequenceEqual(contents)&&File.ReadAllBytes(dir).SequenceEqual(outer)&&
                File.ReadAllText(list)=="AddonList { }","split rollback restores list and keeps source copies");
            if(zip)
                using(var input=new ArchiveInput())
                    Refuse(()=>input.Plan(Scan(),Sources("siblings","second"),token),"same stem in distinct ZIP folders cannot supply an embedded volume");

            // Both files remain parseable and the lengths agree. Only the nested member's CRC differs.
            var wrong=different.Concat(level).ToArray();
            check(wrong.Length==contents.Length&&Crc(inner)!=Crc(different),"same-size collision fixture");
            File.WriteAllBytes(part,wrong);
            using(var input=new ArchiveInput())
                Refuse(()=>input.Plan(Scan(),Sources("bad"),token),"reject a different map at the head of a numbered volume");
            File.WriteAllBytes(chunk,wrong);File.WriteAllBytes(owner,outer);
            File.WriteAllText(list,"AddonList { \"Town_dir.vpk\" \"1\" }");
            result=Scan();
            index=result.Items.Single(x=>x.MapNames.Contains("outer"));
            check(!index.Removable&&result.Items.Any(x=>x.MapNames.Contains("other")),
                "conflicting volume leaves the separate map visible and the index protected");
            Refuse(()=>Uninstall.Build(result,new[]{index},token),"uninstall cannot take an unrelated numbered VPK");

            // A matching identifier still cannot override an independent switch already present in the game.
            File.WriteAllBytes(chunk,contents);
            File.WriteAllText(list,"AddonList { \"Town_dir.vpk\" \"1\" \"Town_000.vpk\" \"0\" }");
            result=Scan();
            check(result.Items.Count==2&&result.Items.Any(x=>x.MapNames.Contains("inner")&&x.Enabled==false)&&
                result.Items.All(x=>!x.Switchable&&!x.Removable),"even a disabled separate entry prevents automatic volume ownership");
            Refuse(()=>Uninstall.Build(result,result.Items,token),"conflicting checklist entries block a joint uninstall");
            check(File.ReadAllBytes(chunk).SequenceEqual(contents)&&File.ReadAllBytes(owner).SequenceEqual(outer)&&
                Journal.History(root).Count==0,"conflict checks leave both files and history intact");
        }
    }
}
#endif
