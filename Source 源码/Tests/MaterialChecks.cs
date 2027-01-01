#if VERIFICATION
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static partial class RenderChecks
    {
        const string Common="models/infected/common/";
        const string TestList="\"AddonList\"\r\n{\r\n\t\"keep.vpk\"\t\t\"1\"\r\n}\r\n";
        static byte[] ModelTable(string first,string fallback)
        {
            byte[] model=new byte[640];
            void Int(int pos,int value)=>BitConverter.GetBytes(value).CopyTo(model,pos);
            void Str(int pos,string value)=>Encoding.ASCII.GetBytes(value).CopyTo(model,pos);
            Str(0,"IDST");Int(204,1);Int(208,224);Int(212,2);Int(216,288);
            Int(224,96);Int(288,360);Int(292,460);Str(320,"desk");
            Str(360,first);Str(460,fallback);
            return model;
        }
        // Hand-made directory tree. Exercise inline payloads and a model table
        // straddling its preload prefix and a separate physical volume.
        static void FixturePack(string file,bool split,params (string name,byte[] data)[] entries)
        {
            using(var tree=new MemoryStream())
            using(var body=new MemoryStream())
            using(var b=new BinaryWriter(tree))
            using(var h=new BinaryWriter(File.Create(file)))
            {
                void W(string key)=>b.Write(Encoding.ASCII.GetBytes(key+'\0'));
                foreach(var e in entries)
                {
                    int n=e.name.LastIndexOf('/');
                    W(Path.GetExtension(e.name).Substring(1));W(n<0?" ":e.name.Substring(0,n));
                    W(Path.GetFileNameWithoutExtension(e.name));
                    int pre=split?Math.Min(210,e.data.Length/2):0;
                    b.Write(~ArchiveInput.AdvanceChecksum(uint.MaxValue,e.data,e.data.Length));
                    b.Write((ushort)pre); b.Write((ushort)(split?0:0x7fff));
                    b.Write((int)body.Length); b.Write(e.data.Length-pre);b.Write(ushort.MaxValue);
                    b.Write(e.data,0,pre);body.Write(e.data,pre,e.data.Length-pre); W("");W("");
                }
                W("");
                h.Write(0x55aa1234);h.Write(split?2:1);h.Write((int)tree.Length);
                if(split) h.Write(new byte[16]);
                tree.WriteTo(h.BaseStream);
                if(split) File.WriteAllBytes(file.Replace("_dir.vpk","_000.vpk"),body.ToArray());
                else body.WriteTo(h.BaseStream);
            }
        }
        static byte[] MapArchive(string entry,byte[] data)
        {
            using(var bytes=new MemoryStream())
            {
                using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true))
                using(var f=zip.CreateEntry(entry).Open())f.Write(data,0,data.Length);
                byte[] bsp=new byte[1036+bytes.Length];
                Encoding.ASCII.GetBytes("VBSP").CopyTo(bsp,0);bsp[4]=21;
                BitConverter.GetBytes(1036).CopyTo(bsp,8+40*16);
                BitConverter.GetBytes((int)bytes.Length).CopyTo(bsp,12+40*16);
                bytes.ToArray().CopyTo(bsp,1036);return bsp;
            }
        }
        static void CheckMaterials(string parent,byte[] vk)
        {
            var root=Path.Combine(parent,"Material fixture");
            Directory.CreateDirectory(Path.Combine(root,"bin"));
            string game=Path.Combine(root,"left4dead2"),addons=Path.Combine(game,"addons");
            string workshop=Path.Combine(addons,"workshop");
            Directory.CreateDirectory(workshop);
            string info=Path.Combine(game,"gameinfo.txt");
            var search="SearchPaths { Game update Game left4dead2_dlc3 Game left4dead2_dlc2 Game left4dead2_dlc1 Game |gameinfo_path|. Game hl2 }";
            File.WriteAllText(info,search);
            File.WriteAllBytes(Path.Combine(root,"left4dead2.exe"),GameStack.Fixture());
            var b=new RenderBridge(root);
            File.WriteAllBytes(b.Engine,Encoding.ASCII.GetBytes("DESK STOCK"));
            string list=Path.Combine(root,Checklist);
            File.WriteAllText(list,TestList,Encoding.ASCII);
            var stock=Path.Combine(game,"pak01_dir.vpk");
            var other=Path.Combine(workshop,"102.vpk");
            var mdl=ModelTable(Common+"missing",Common);
            string missing="materials/"+Common+"missing/desk.vmt",target="materials/"+Common+"desk.vmt";
            byte[] plain=Encoding.ASCII.GetBytes("\"Infected\" { \"test\" \"1\" }");
            void Stock(byte[] vmt)=>FixturePack(stock,true,("models/infected/common_test.mdl",mdl),(target,vmt));
            bool Skipped()=>!MaterialMount.Prepare(root).Ready;
            Stock(plain);
            var prepared=MaterialMount.Prepare(root);
            Test(prepared.Ready&&prepared.Tag.StartsWith("1:")&&!File.Exists(prepared.Destination),"generate from a split VPK without publishing");
            Test(prepared.Tag==MaterialMount.Prepare(root).Tag,"identical material set has a deterministic comparison key");
            var distant=new byte[8192];
            mdl.CopyTo(distant,0);
            BitConverter.GetBytes(2240).CopyTo(distant,208);
            BitConverter.GetBytes(2310).CopyTo(distant,216);
            BitConverter.GetBytes(5980-2240).CopyTo(distant,2240);
            BitConverter.GetBytes(6200).CopyTo(distant,2310);
            BitConverter.GetBytes(8112).CopyTo(distant,2314);
            Encoding.ASCII.GetBytes("desk").CopyTo(distant,5980);
            Encoding.ASCII.GetBytes(Common+"missing").CopyTo(distant,6200);
            Encoding.ASCII.GetBytes(Common).CopyTo(distant,8112);
            FixturePack(stock,true,("models/infected/common_test.mdl",distant),(target,plain));
            Test(prepared.Tag==MaterialMount.Prepare(root).Tag,"lookup reads across preload, cache misses and final short window");
            var part=stock.Replace("_dir.vpk","_000.vpk");
            using(var truncated=File.OpenWrite(part))truncated.SetLength(415);
            Test(Skipped(),"truncated volume cannot be served by an earlier lookup");
            Stock(plain);
            File.WriteAllText(info,search.Replace("Game update","Game custom Game update"));
            Test(Skipped(),"custom search precedence fails closed");
            File.WriteAllText(info,search);
            Stock(Encoding.ASCII.GetBytes("infected { proxies {} }"));Test(Skipped(),"dynamic shader veto");
            Stock(Encoding.ASCII.GetBytes("patch { include \"materials/../b.vmt\" }"));Test(Skipped(),"unsafe patch reference veto");
            var baseVmt="materials/"+Common+"base.vmt";
            var patch=Encoding.ASCII.GetBytes("Patch { include \""+baseVmt+"\" }");
            FixturePack(stock,true,(baseVmt,plain),(target,patch),("models/infected/common_test.mdl",mdl));
            Test(!Skipped(),"single stock patch with a verified shader is eligible");
            FixturePack(other,false,(baseVmt,plain));
            Test(Skipped(),"a Workshop override of an indirect include vetoes the alias");
            Stock(plain);
            FixturePack(other,false,(missing,plain));Test(Skipped(),"unlisted add-on owns the missing path");
            FixturePack(other,false,(target,plain));Test(Skipped(),"Workshop overrides destination");
            FixturePack(other,false,("models/other.mdl",ModelTable(Common+"missing","not_found")));
            Test(Skipped(),"an unresolved declaration vetoes the alias");
            FixturePack(other,false,("maps/friend.bsp",MapArchive(missing,plain)));
            Test(Skipped(),"embedded BSP material veto");
            FixturePack(other,false,("maps/friend.bsp",MapArchive("models/popup.mdl",ModelTable(Common+"missing","another"))));
            Test(Skipped(),"embedded deflated model can veto a reference");
            FixturePack(other,false,("maps/friend.bsp",MapArchive("materials/other.vmt",plain)));
            Test(!Skipped(),"independent map add-on remains eligible");
            var direct=MapArchive("materials/other.vmt",plain);
            byte[] brush=Encoding.ASCII.GetBytes(Common+"missing/desk\0");
            BitConverter.GetBytes(direct.Length).CopyTo(direct,8+43*16);
            BitConverter.GetBytes(brush.Length).CopyTo(direct,12+43*16);
            FixturePack(other,false,("maps/friend.bsp",direct.Concat(brush).ToArray()));
            Test(Skipped(),"embedded brush directly uses the missing material");
            foreach(int kind in new[]{40,43,45})
            {
                var lump=new byte[20];
                BitConverter.GetBytes(kind).CopyTo(lump,4);
                FixturePack(other,false,("maps/friend_l_0.lmp",lump));
                Test(Skipped()==(kind!=45),"external BSP lump "+kind+" respects competing map data");
            }
            File.WriteAllText(other,"broken");
            var skipped=b.Deploy(materials:true);
            Test(!skipped.Ready && b.Pending && !File.Exists(skipped.Destination),"invalid add-on skips lookup without cancelling external rendering");
            b.Restore();File.Delete(other);
            string loose=Path.Combine(game,missing.Replace('/','\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(loose));File.WriteAllBytes(loose,plain);
            Test(Skipped(),"loose material veto");File.Delete(loose);
            string stray=Path.Combine(addons,MaterialMount.Prefix+"user.vpk");
            File.WriteAllBytes(stray,plain);Test(Skipped()&&Hash(stray)==Hash(plain),"foreign temporary-looking package retained");
            File.Delete(stray);
            ExpectStop(()=>MaterialMount.Decode(root,"MAT1|..|"+prepared.Tag),"reject traversal in the recovery marker");
            ExpectStop(()=>b.Deploy(stock:true,materials:true),"no lookup on native control route");

            File.SetAttributes(list,FileAttributes.ReadOnly);
            try{Test(Skipped(),"read-only addon list skips temporary additions");}
            finally{File.SetAttributes(list,FileAttributes.Normal);}
            File.WriteAllText(list,TestList.Replace("keep.vpk",MaterialMount.Prefix+"old.vpk"));
            Test(Skipped(),"leftover registration remains untouched");
            File.Delete(list);
            var emptyList=b.Deploy(materials:true);
            Test(emptyList.Ready&&emptyList.Report()==MaterialMount.NotListed,"no activation assumed before game registration");
            b.Restore();
            Test(!b.Pending&&!File.Exists(list)&&!File.Exists(emptyList.Destination),"exit before the first addon list leaves none behind");
            File.WriteAllText(list,TestList,Encoding.ASCII);

            foreach(var backend in new[]{null,vk})
            {
                var mounted=b.Deploy(backend,materials:true);
                string path=mounted.Destination,name=mounted.LeafName;
                using(mounted.Pin())
                {
                    var keys=new System.Collections.Generic.List<string>();
                    Vpk.Read(path,default(System.Threading.CancellationToken),(key,crc,length)=>keys.Add(key));
                    Test(keys.SequenceEqual(new[]{"addoninfo.txt",missing}) && mounted.Tag.EndsWith(Hash(path)) &&
                         MaterialMount.Owned(root,path),"only one owned alias and metadata, verified ticket");
                }
                string edited=TestList.Replace("\"1\"","\"0\"")
                    .Replace("}", "\t// keep this note\r\n\t\"new.vpk\" \"1\"\r\n}");
                string row="\t\""+name+"\"\t\"1\"\r\n";
                byte[] current=Encoding.ASCII.GetBytes(edited.Replace("{\r\n","{\r\n"+row));
                File.WriteAllBytes(list,current);
                Test(mounted.Report()==mounted.Tag,"current list confirms new local add-on");
                File.WriteAllText(list,edited.Replace("{\r\n","{\r\n"+row.Replace("\"1\"","\"0\"")),Encoding.ASCII);
                Test(mounted.Report()==MaterialMount.NotListed,"disabled lookup never claims activation");
                File.WriteAllBytes(list,current);
                foreach(var codec in new Encoding[]{Encoding.ASCII,Encoding.Unicode,Encoding.BigEndianUnicode})
                {
                    Func<string,byte[]> encode=s=>codec.GetPreamble().Concat(codec.GetBytes(s)).ToArray();
                    var inline=edited.Replace("}",row.TrimEnd()+" // keep inline\r\n}");
                    var cleaned=AddonListEditor.WithoutSession(encode(inline),name);
                    Test(!AddonListEditor.Read(cleaned).ContainsKey(name)&&codec.GetString(cleaned).Contains("// keep inline"),
                         "preserve comments and byte order during cleanup "+codec.CodePage);
                }
                new RenderBridge(root).Restore();b.Restore();
                Test(!b.Pending&&!File.Exists(path)&&Hash(b.Engine)==RenderBridge.Stock&&
                    Read(list).SequenceEqual(Encoding.ASCII.GetBytes(edited)),"guardian recovery preserves toggles, order, additions and comments");
                File.WriteAllText(list,TestList,Encoding.ASCII);
            }
            var attempt=b.Deploy(materials:true);
            var bytes=Read(attempt.Destination);
            var id=attempt.Ticket.Split('|')[1];
            File.Delete(attempt.Destination);
            File.WriteAllBytes(Path.Combine(b.Folder,id+".new"),bytes.Take(15).ToArray());
            new RenderBridge(root).Restore();
            Test(!b.Pending&&Hash(b.Engine)==RenderBridge.Stock,"retry an interrupted partial creation");
            attempt=b.Deploy(materials:true);
            File.WriteAllText(list,TestList.Replace("}","\t\""+attempt.LeafName+"\" \"1\"\r\n}"),Encoding.ASCII);
            File.Delete(attempt.Destination);
            File.WriteAllBytes(Path.Combine(b.Folder,attempt.Ticket.Split('|')[1]+".list"),Encoding.ASCII.GetBytes(TestList.Substring(0,3)));
            new RenderBridge(root).Restore();
            Test(!b.Pending&&File.ReadAllText(list)==TestList,"resume after package removal and interrupted list staging");
            attempt=b.Deploy(materials:true);
            File.WriteAllText(attempt.Destination,"external");
            bool kept=false;
            try{b.Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&Hash(b.Engine)==RenderBridge.Stock&&File.ReadAllText(attempt.Destination)=="external",
                 "changed VPK stays untouched, native renderer already restored");
            File.WriteAllBytes(attempt.Destination,bytes);b.Restore();
            Test(!b.Pending&&!File.Exists(attempt.Destination),"retry after resolving conflicting file");
            attempt=b.Deploy(materials:true);
            File.WriteAllText(list,"partial");
            kept=false;
            try{b.Restore();}catch(IOException){kept=true;}
            Test(kept&&b.Pending&&File.ReadAllText(list)=="partial"&&!File.Exists(attempt.Destination),
                 "never rewrite a damaged game checklist");
            File.WriteAllText(list,TestList,Encoding.ASCII);b.Restore();
            Test(!b.Pending,"resume when the checklist is readable again");
        }
    }
}
#endif
