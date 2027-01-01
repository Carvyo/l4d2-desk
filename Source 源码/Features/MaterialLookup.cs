using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Source resolves a texture by trying a model's CD-material directories in order.
    // Only a missing first choice, with a single known stock destination across ALL
    // declarations, can be shortened. User files can veto an alias but never supply it.
    internal sealed class MaterialLookup : IDisposable
    {
        const string Infected = "materials/models/infected/";
        static readonly string[] Search = { "update", "left4dead2_dlc3", "left4dead2_dlc2",
                                             "left4dead2_dlc1", "left4dead2", "hl2" };
        static readonly StringComparer Ord = StringComparer.Ordinal;
        readonly string root;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Dictionary<string,Reader> readers = new Dictionary<string,Reader>(Library.Ignore);
        readonly Dictionary<string,Asset> official = new Dictionary<string,Asset>(Ord);
        readonly HashSet<string> overrides = new HashSet<string>(Ord);
        readonly List<Asset> models = new List<Asset>();
        readonly List<Asset> maps = new List<Asset>();
        readonly Dictionary<string,string> choices = new Dictionary<string,string>(Ord);
        readonly HashSet<string> wanted = new HashSet<string>(Ord);
        long retained, visited, bytesRead, attempts;
        internal MaterialLookup(string path) { root=path; }
        public void Dispose()
        {
            foreach(var f in readers.Values) f.Dispose();
            readers.Clear();
        }

        static void Require(bool ok)
        {
            if(!ok) throw new InvalidDataException(Ui.T("无法确认材质查找顺序，已跳过优化。"));
        }
        void Budget()
        {
            if(clock.ElapsedMilliseconds>8000) throw new TimeoutException();
        }
        // One read window per scan. A model's texture names and search folders
        // tend to sit together. Never share bytes between assets or between runs.
        sealed class Reader : IDisposable
        {
            internal readonly FileStream File;
            internal readonly long Length;
            internal Reader(string path)
            {
                File=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.RandomAccess);
                try{Length=File.Length;}catch{File.Dispose();throw;}
            }
            public void Dispose()=>File.Dispose();
        }
        Reader Open(string path)
        {
            if(!readers.TryGetValue(path,out var reader))
            {
                Require(readers.Count<512);
                Regular(path);
                reader=new Reader(path);
                readers.Add(path,reader);
            }
            return reader;
        }

        readonly byte[] window=new byte[2048];
        Asset windowAsset;
        long windowStart,extraRead;
        int windowSize;
        static void Fetch(FileStream file,long position,byte[] data,int offset,int count)
        {
            file.Position=position;
            while(count>0)
            {
                int n=file.Read(data,offset,count);
                if(n<=0)throw new EndOfStreamException();
                offset+=n;count-=n;
            }
        }
        // Never pass a virtual name from a model, map or VPK to the filesystem.
        // 'Path' is always a real enumerated file or a strictly derived volume leaf.
        sealed class Asset
        {
            internal string Path,Key;
            internal long Start,Length;
            internal byte[] Prefix;
            internal uint Crc;
            internal bool Stock;
            internal long Size => Length+(Prefix==null?0:Prefix.Length);
        }
        byte[] Part(Asset a,long at,int size)
        {
            Require(at>=0 && size>=0 && size<=4*1024*1024 && at+size<=a.Size &&
                    (bytesRead+=size)<=256L*1024*1024);
            int pre=a.Prefix==null?0:a.Prefix.Length;
            int copied=(int)Math.Min(size,Math.Max(0,pre-at));
            byte[] bytes=new byte[size];
            if(copied>0) Buffer.BlockCopy(a.Prefix,(int)at,bytes,0,copied);
            if(copied==size) return bytes;
            long offset=at+copied-pre;
            int need=size-copied;
            if(a==windowAsset&&offset>=windowStart&&offset+need<=windowStart+windowSize)
            {
                Buffer.BlockCopy(window,(int)(offset-windowStart),bytes,copied,need);
                return bytes;
            }
            var reader=Open(a.Path);
            Require(a.Start>=0&&a.Length<=reader.Length-a.Start);
            if(need<=512&&extraRead<=64L*1024*1024-window.Length)
            {
                windowAsset=null;
                windowStart=offset;
                windowSize=(int)Math.Min(window.Length,a.Length-windowStart);
                extraRead+=windowSize-need;
                Fetch(reader.File,a.Start+windowStart,window,0,windowSize);
                windowAsset=a;
                Buffer.BlockCopy(window,(int)(offset-windowStart),bytes,copied,need);
            }
            else Fetch(reader.File,a.Start+offset,bytes,copied,need);
            return bytes;
        }
        static int Number(byte[] data,int offset) => BitConverter.ToInt32(data,offset);
        static int Small(byte[] data,int offset) => BitConverter.ToUInt16(data,offset);
        static string Canon(string value)
        {
            value=value.Replace('\\','/').ToLowerInvariant().Trim('/');
            while(value.Contains("//")) value=value.Replace("//","/");
            Require(value.Length>0 && value.Length<=1024 && !value.Contains("\0") &&
                    !value.Contains("/../") && !value.Contains("/./") && !value.StartsWith("../",StringComparison.Ordinal));
            return value;
        }
        static bool Suffix(string text,string suffix) => text.EndsWith(suffix,StringComparison.Ordinal);
        static bool Begins(string text,string prefix) => text.StartsWith(prefix,StringComparison.Ordinal);
        void Register(Asset a)
        {
            if(!a.Stock) overrides.Add(a.Key);
            else if(!official.ContainsKey(a.Key)) official.Add(a.Key,a);
            if(Suffix(a.Key,".mdl") && Begins(a.Key,"models/")) models.Add(a);
            if(Suffix(a.Key,".bsp") && Begins(a.Key,"maps/")) maps.Add(a);
            Require(models.Count<=32000 && maps.Count<=512 && overrides.Count+official.Count<=240000);
        }

        void Index(string path,bool stock)
        {
            Budget();
            var directory=Path.GetDirectoryName(path);
            var leaf=Path.GetFileName(path);
            var entryNames=new HashSet<string>(Ord);
            var volumes=new Dictionary<ushort,string>();
            Vpk.Read(path,CancellationToken.None,visit:(dir,name,ext,tree,front,preload,archive,position,length,crc)=>
            {
                if((++visited&2047)==0) { Require(visited<=2000000); Budget(); }
                if(ext!="mdl" && ext!="vmt" && ext!="bsp" && ext!="lmp") return;
                var key=Canon((dir==" "?"":dir+"/")+name+"."+ext);
                Require(entryNames.Add(key));
                string source=path;
                if(archive!=0x7fff&&length>0&&!volumes.TryGetValue(archive,out source))
                {
                    source=Path.Combine(directory,Vpk.VolumeLeaf(leaf,archive));
                    volumes.Add(archive,source);
                }
                var asset=new Asset { Path=source,
                    Key=key,Start=position,Length=length,Stock=stock,Crc=crc };
                if(preload>0 && (ext!="vmt" || stock))
                {
                    Require((retained+=preload)<=32*1024*1024);
                    asset.Prefix=new byte[preload];
                    Buffer.BlockCopy(tree,front,asset.Prefix,0,preload);
                }
                if(ext=="lmp") InspectLump(asset);
                else Register(asset);
            });
        }

        void CheckSearch()
        {
            string config=Library.Decode(Read(Path.Combine(root,@"left4dead2\gameinfo.txt"),262144));
            var tokens=ValveText.Tokens(config.ToLowerInvariant()).ToList();
            int i=tokens.IndexOf("searchpaths");
            Require(i>=0 && tokens.LastIndexOf("searchpaths")==i && !tokens.Contains("#base") &&
                    !tokens.Contains("#include") && tokens[++i]=="{");
            foreach(string path in Search)
            {
                Require(tokens[++i]=="game" && tokens[++i]==(path=="left4dead2"?"|gameinfo_path|.":path));
            }
            Require(tokens[++i]=="}");
        }
        static bool Volume(string leaf)
        {
            int p=leaf.Length-8;
            return p>0 && leaf[p]=='_' && leaf.Substring(p+1,3).All(c=>c>='0' && c<='9') && Suffix(leaf,".vpk");
        }
        // Only descend real directories. Include disabled packages as possible vetoes
        // so an in-game toggle cannot introduce an overlooked override.
        IEnumerable<string> Files(string folder,bool recurse,int depth=0)
        {
            Require(depth<=12);
            if(!Exists(folder)) yield break;
            Dir(folder);
            foreach(string file in Directory.EnumerateFileSystemEntries(folder))
            {
                Budget();
                var attr=File.GetAttributes(file);
                Require((attr&FileAttributes.ReparsePoint)==0);
                if((attr&FileAttributes.Directory)==0) yield return file;
                else if(recurse)
                    foreach(var nested in Files(file,true,depth+1)) yield return nested;
            }
        }
        IEnumerable<string> Inventory(bool inspect)
        {
            CheckSearch();
            var addons=Path.Combine(root,@"left4dead2\addons");
            int count=0;
            foreach(string folder in Search.Select(s=>Path.Combine(root,s)).Concat(
                new[]{addons,Path.Combine(addons,"workshop")}))
            {
                bool stock=!folder.StartsWith(addons,StringComparison.OrdinalIgnoreCase);
                foreach(string p in Files(folder,false))
                {
                    string name=Path.GetFileName(p).ToLowerInvariant();
                    if(!Suffix(name,".vpk")) continue;
                    Require(++count<=4096 && !Begins(name,MaterialMount.Prefix));
                    bool part=Volume(name);
                    if(stock) Require(name=="pak01_dir.vpk" || (part && Begins(name,"pak01_")));
                    yield return p+"|"+Stamp(p);
                    if(!inspect) continue;
                    if(part && Exists(p.Substring(0,p.Length-7)+"dir.vpk") && (stock || !Vpk.HasHeader(p))) continue;
                    Index(p,stock);
                }
                if(!stock) continue;
                foreach(string sub in new[]{"materials","models","maps"})
                {
                    foreach(string p in Files(Path.Combine(folder,sub),true))
                    {
                        var key=Canon(p.Substring(folder.Length+1));
                        if(Suffix(key,".vmt.disabled")) key=key.Substring(0,key.Length-9);
                        if(!Suffix(key,".vmt") && !Suffix(key,".mdl") && !Suffix(key,".bsp") && !Suffix(key,".lmp")) continue;
                        Require(++count<=16000);
                        yield return p+"|"+Stamp(p);
                        if(!inspect) continue;
                        var a=new Asset { Key=key,Path=p,Length=new FileInfo(p).Length };
                        if(Suffix(key,".lmp")) InspectLump(a);
                        else Register(a);
                    }
                }
            }
        }

        // Lump 40 is the map's own ZIP. Read its central directory, never extract it.
        // Unknown or compressed indexes disable the optional optimization for this run.
        void InspectLump(Asset a)
        {
            var h=Part(a,0,20);
            // A sidecar can replace the map archive or its material name table.
            int kind=Number(h,4);
            Require(kind!=40 && kind!=43);
        }
        void Map(Asset a)
        {
            Budget();
            var h=Part(a,0,1036);
            Require(Number(h,0)==0x50534256 && (Number(h,4)==20 || Number(h,4)==21));
            // Also veto names used directly by brush faces. A root-level
            // texture reference may otherwise supply a missing world material.
            const int tex=8+43*16;
            int first=Number(h,tex),numberOfBytes=Number(h,tex+4);
            if(first<=1024 && numberOfBytes>=1036) {first=numberOfBytes;numberOfBytes=Number(h,tex+8);}
            if(numberOfBytes!=0)
            {
                Require(first>=1036 && Number(h,tex+12)==0);
                var names=Part(a,first,numberOfBytes);
                foreach(string name in Encoding.UTF8.GetString(names).Split('\0'))
                {
                    if(name.Length==0) continue;
                    string material=Canon("materials/"+name);
                    if(!Suffix(material,".vmt"))material+=".vmt";
                    if(Candidate(material))overrides.Add(material);
                }
            }
            const int i=8+40*16;
            int o=Number(h,i),n=Number(h,i+4);
            if(o<=1024 && n>=1036) {o=n;n=Number(h,i+8);}
            if(n==0) return;
            Require(o>=1036 && n>=22 && (long)o+n<=a.Size && Number(h,i+12)==0);
            int tail=Math.Min(65580,n);
            var top=Part(a,(long)o+n-tail,tail);
            int z=tail-22;
            while(z>=0 && Number(top,z)!=0x06054b50) z--;
            Require(z>=0 && Number(top,z+4)==0);
            int count=Small(top,z+10),size=Number(top,z+12),start=Number(top,z+16);
            Require(count<65535 && count==Small(top,z+8) && start>=0 && size>=0 &&
                    (long)start+size<=n-tail+z);
            var cd=Part(a,(long)o+start,size);
            int pos=0;
            for(int j=0;j<count;j++)
            {
                Require(pos+46<=size && Number(cd,pos)==0x02014b50);
                int length=Small(cd,pos+28);
                int next=pos+46+length+Small(cd,pos+30)+Small(cd,pos+32);
                Require(next<=size && length>0 && length<=1024);
                string key=Canon(Encoding.UTF8.GetString(cd,pos+46,length));
                if(Suffix(key,".vmt") || Suffix(key,".mdl"))
                {
                    overrides.Add(key);
                    Require(overrides.Count<=200000);
                    // A packed custom model's search table must agree too.
                    if(Begins(key,"models/") && Suffix(key,".mdl")) MapModel(a,o,start,cd,pos,key);
                }
                pos=next;
            }
            Require(pos==size);
        }

        void MapModel(Asset a,int mapOffset,int boundary,byte[] cd,int pos,string key)
        {
            int method=Small(cd,pos+10),compressed=Number(cd,pos+20),size=Number(cd,pos+24),at=Number(cd,pos+42);
            Require(at>=0 && at+30L<=boundary && (Small(cd,pos+8)&1)==0 &&
                    (method==0 || method==8) && compressed>0 && size>=220 && size<=4*1024*1024);
            var local=Part(a,(long)mapOffset+at,30);
            long start=(long)at+30+Small(local,26)+Small(local,28);
            Require(Number(local,0)==0x04034b50 && Small(local,8)==method && start+compressed<=boundary);
            var data=Part(a,mapOffset+start,compressed);
            if(method==8)
            {
                using(var source=new MemoryStream(data,false))
                using(var zip=new System.IO.Compression.DeflateStream(source,System.IO.Compression.CompressionMode.Decompress))
                using(var reader=new BinaryReader(zip))
                {
                    data=reader.ReadBytes(size);
                    Require(zip.ReadByte()==-1);
                }
            }
            Require(data.Length==size && Crc(data)==BitConverter.ToUInt32(cd,pos+16) &&
                    (retained+=size)<=64*1024*1024 && models.Count<32000);
            models.Add(new Asset { Key=key,Prefix=data });
        }

        string Name(Asset a,long at)
        {
            Require(at>0 && at<a.Size);
            byte[] b=Part(a,at,(int)Math.Min(512,a.Size-at));
            int n=Array.IndexOf(b,(byte)0);
            Require(n>=0);
            return Encoding.UTF8.GetString(b,0,n).Trim('/','\\');
        }
        void Model(Asset a)
        {
            Budget();
            var h=Part(a,0,220);
            int textures=Number(h,204),t=Number(h,208),paths=Number(h,212),d=Number(h,216);
            Require(Number(h,0)==0x54534449 && textures>=0 && textures<512 && paths>=0 && paths<512 &&
                    (attempts+=(long)textures*paths)<=2000000);
            if(paths==0 || textures==0) return;
            var folders=new string[paths];
            var index=Part(a,d,paths*4);
            for(int i=0;i<paths;i++) folders[i]=Name(a,Number(index,i*4));
            bool common=a.Stock && Begins(a.Key,"models/infected/") && a.Key.Contains("common") &&
                !overrides.Contains(a.Key) && official[a.Key]==a;
            var table=Part(a,t,textures*64);
            var sequence=new string[paths];
            for(int i=0;i<textures;i++)
            {
                string name=Name(a,(long)t+i*64+Number(table,i*64));
                int missing=0;
                string found=null;
                bool blocked=false;
                foreach(var dir in folders)
                {
                    string candidate=("materials/"+dir+"/"+name+".vmt").Replace('\\','/');
                    // Some stock MDLs use relative CD-materials. Resolve only in
                    // virtual space, never emit a reference from such a chain.
                    if(candidate.Contains("/../") || candidate.Contains("/./"))
                    {
                        blocked=true;
                        var parts=new List<string>();
                        foreach(string s in candidate.Split('/'))
                        {
                            if(s=="." || s.Length==0) continue;
                            if(s=="..")
                            {
                                Require(parts.Count>0);
                                parts.RemoveAt(parts.Count-1);
                            }
                            else parts.Add(s);
                        }
                        candidate=string.Join("/",parts);
                    }
                    string key=Canon(candidate);
                    if(overrides.Contains(key)) blocked=true;
                    if(official.ContainsKey(key)) { found=blocked?null:key; break; }
                    sequence[missing++]=key;
                }
                if(missing==0) continue;
                if(common && found!=null) wanted.Add(sequence[0]);
                // Include all failed attempts, even on other characters and maps.
                // A conflicting or unresolved chain permanently vetoes this alias.
                for(int j=0;j<missing;j++)
                {
                    string key=sequence[j];
                    if(!Candidate(key)) continue;
                    if(!choices.TryGetValue(key,out string previous)) choices.Add(key,found);
                    else if(previous!=found) choices[key]=null;
                    Require(choices.Count<=64000);
                }
            }
        }

        static bool Candidate(string name) => Begins(name,Infected+"common/") ||
            (Begins(name,"materials/") && name.IndexOf('/',10)<0);
        static bool Valid(string name)
        {
            if(name==null || !Suffix(name,".vmt") || name.Length>=190) return false;
            foreach(string part in name.Substring(0,name.Length-4).Split('/'))
            {
                if(part.Length==0 || part.Any(c=>!(c>='a' && c<='z' || c>='0' && c<='9' || c=='_' || c=='-'))) return false;
                Leaf(part);
            }
            return true;
        }
        bool Eligible(string key)
        {
            for(int depth=0;depth<=2;depth++)
            {
                if(!Valid(key) || !Begins(key,Infected) || overrides.Contains(key) || !official.TryGetValue(key,out var a) ||
                   a.Size<8 || a.Size>=16384) return false;
                var b=Part(a,0,(int)a.Size);
                if(Crc(b)!=a.Crc) return false;
                var words=ValveText.Tokens(Encoding.ASCII.GetString(b).ToLowerInvariant()).ToList();
                if(words.Count<3 || words[1]!="{" || words.Last()!="}" || words.Contains("proxies") ||
                   words.Contains("fallbackmaterial") || words.Any(w=>w.StartsWith("#",StringComparison.Ordinal))) return false;
                if(words[0]=="infected") return true;
                if(words[0]!="patch") return false;
                int i=words.IndexOf("include");
                if(i<2 || words.LastIndexOf("include")!=i || i+1>=words.Count) return false;
                key=words[i+1].Replace('\\','/');
            }
            return false;
        }
        static uint Crc(byte[] b) => ~ArchiveInput.AdvanceChecksum(uint.MaxValue,b,b.Length);
        internal byte[] Build(out int count)
        {
            count=0;
            var snapshot=Inventory(true).OrderBy(x=>x,Ord).ToArray();
            foreach(var map in maps) Map(map);
            foreach(var model in models) Model(model);
            var entries=new SortedDictionary<string,string>(Ord);
            foreach(string key in wanted)
            {
                if(!Valid(key) || !Candidate(key) || overrides.Contains(key) || official.ContainsKey(key) ||
                   !choices.TryGetValue(key,out var dest) || !Eligible(dest)) continue;
                entries.Add(key,dest);
            }
            if(entries.Count==0) return null;
            Require(entries.Count<1000 && snapshot.SequenceEqual(Inventory(false).OrderBy(x=>x,Ord)));
            Budget();
            count=entries.Count;
            return Pack(entries);
        }

        static void Word(BinaryWriter writer,string text)
        {
            writer.Write(Encoding.ASCII.GetBytes(text));
            writer.Write((byte)0);
        }
        static void Member(BinaryWriter index,BinaryWriter payload,string name,string text)
        {
            var bytes=Encoding.ASCII.GetBytes(text);
            Word(index,name);
            index.Write(Crc(bytes));
            index.Write((ushort)0);
            index.Write((ushort)0x7fff);
            index.Write((uint)payload.BaseStream.Position);
            index.Write(bytes.Length);
            index.Write(ushort.MaxValue);
            payload.Write(bytes);
        }
        // The new VPK contains only local references, never original material values.
        static byte[] Pack(SortedDictionary<string,string> entries)
        {
            using(var tree=new MemoryStream())
            using(var data=new MemoryStream())
            using(var file=new MemoryStream())
            using(var b=new BinaryWriter(tree))
            using(var p=new BinaryWriter(data))
            using(var h=new BinaryWriter(file))
            {
                Word(b,"txt");Word(b," ");
                Member(b,p,"addoninfo","\"AddonInfo\"\n{\n \"addonSteamAppID\" \"550\"\n "+
                    "\"addontitle\" \"L4D2 Desk - Temporary material lookup\"\n \"addonversion\" \"1\"\n "+
                    "\"addonauthor\" \"L4D2 Desk\"\n \"addonDescription\" \"Local material references. Removed after the game exits.\"\n "+
                    "\"addonContent_Skin\" \"1\"\n}\n");
                Word(b,"");Word(b,"");
                Word(b,"vmt");
                foreach(var group in entries.GroupBy(x=>x.Key.Substring(0,x.Key.LastIndexOf('/'))).OrderBy(x=>x.Key,Ord))
                {
                    Word(b,group.Key);
                    foreach(var pair in group.OrderBy(x=>x.Key.Substring(0,x.Key.Length-4),Ord))
                    {
                        int start=group.Key.Length+1;
                        Member(b,p,pair.Key.Substring(start,pair.Key.Length-start-4),
                            "\"Patch\"\n{\n\t\"include\" \""+pair.Value+"\"\n\t\"insert\" { }\n}\n");
                    }
                    Word(b,"");
                }
                Word(b,"");Word(b,"");
                h.Write(0x55aa1234);
                h.Write(1);
                h.Write((int)tree.Length);
                tree.WriteTo(file);
                data.WriteTo(file);
                return file.ToArray();
            }
        }
    }
}
