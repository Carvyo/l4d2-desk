using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // Local user data only. Switch IDs are resolved against a new scan at preview time.
    internal sealed class Preset
    {
        public string Name {get; private set;}
        public DateTime Updated {get; private set;}
        public readonly Dictionary<string,bool> Flags;
        public readonly Dictionary<string,string> Values;
        public int Enabled => Flags.Count(x=>x.Value);
        public string Summary => Enabled+Ui.T(" 开启   ·   ")+(Flags.Count-Enabled)+Ui.T(" 停用");
        public Preset(string name, IDictionary<string,bool> flags, DateTime updated, IDictionary<string,string> parameters=null)
        {
            Name=Library.Clean(name,42);
            Assert(Name.Length>0 && Name.Length<=42,Ui.T("请输入 1 到 42 个字符的名称。"));
            Flags=new Dictionary<string,bool>(flags,Library.Ignore);
            Values=parameters==null?new Dictionary<string,string>(Library.Ignore):new Dictionary<string,string>(parameters,Library.Ignore);
            Assert(Flags.Count+Values.Count>0 && Flags.Count<=10000 && Values.Count<=500 && Values.All(x=>Option.Numeric(x.Value)),Ui.T("请选择有效的开关或数值参数。"));
            Assert(Flags.Keys.All(k=>k!=null && k.Length<=1024 && !k.Any(char.IsControl)) && Values.Keys.All(k=>!string.IsNullOrWhiteSpace(k) && k.Length<=256 && !k.Any(char.IsControl)),Ui.T("预设标识无效。"));
            Updated=updated;
        }
        public override string ToString()=>Name;
    }

    internal sealed class Notebook
    {
        sealed class Mark
        {
            internal string Name, Memo;
            internal bool Star;
        }
        const string Magic="L4D2Desk/Notebook/2";
        static readonly Encoding Strict=new UTF8Encoding(false,true);
        Dictionary<string,Mark> marks=new Dictionary<string,Mark>(Library.Ignore);
        Dictionary<string,Preset> scenes=new Dictionary<string,Preset>(Library.Ignore);
        internal IEnumerable<Preset> Presets=>scenes.Values.OrderByDescending(x=>x.Updated);
        internal bool ReadOnly;
        string fingerprint="-";
        static string Filename(string root)=>Path.Combine(Journal.Store(root),"library.dat");

        static int Count(BinaryReader b,int max)
        {
            int n=b.ReadInt32();
            Assert(n>=0 && n<=max, Ui.T("个人设置的项目数量不正确。"));
            return n;
        }
        static string ID(string key)
        {
            Assert(!string.IsNullOrWhiteSpace(key) && key.Length<=1024 && key.All(c=>!char.IsControl(c)),Ui.T("无效的内容标识。"));
            return key;
        }
        internal static Notebook ReadFrom(string root)
        {
            var book=new Notebook();
            string path=Filename(root);
            if(!Exists(path))return book;
            var raw=Read(path,8388608);
            book.fingerprint=Hash(raw);
            using(var r=new BinaryReader(new MemoryStream(raw,false),Strict))
            {
                string version=r.ReadString();
                Assert(version==Magic || version=="L4D2Desk/Notebook/1",Ui.T("个人设置格式不同，无法安全修改。"));
                int n=Count(r,20000);
                for(int i=0;i<n;i++)
                {
                    string key=ID(r.ReadString());
                    book.marks.Add(key,new Mark {Star=r.ReadBoolean(),Name=Library.Clean(r.ReadString(),64), Memo=Library.Clean(r.ReadString(),500)});
                }
                n=Count(r,150);
                for(int i=0;i<n;i++)
                {
                    string name=r.ReadString();
                    var when=DateTime.FromBinary(r.ReadInt64());
                    int m=Count(r,10000);
                    var flags=new Dictionary<string,bool>(Library.Ignore);
                    for(int j=0;j<m;j++)flags.Add(ID(r.ReadString()),r.ReadBoolean());
                    var values=new Dictionary<string,string>(Library.Ignore);
                    int parameters=version==Magic?Count(r,500):0;
                    for(int j=0;j<parameters;j++)values.Add(ID(r.ReadString()),r.ReadString());
                    var p=new Preset(name,flags,when,values);
                    book.scenes.Add(p.Name,p);
                }
                Assert(r.BaseStream.Position==r.BaseStream.Length,Ui.T("个人设置存在无法识别的额外数据。"));
            }
            return book;
        }
        byte[] Serialize()
        {
            Assert(marks.Count<=20000 && scenes.Count<=150,Ui.T("已达到 20,000 项标记或 150 套预设的上限。"));
            using(var bytes=new MemoryStream())
            using(var w=new BinaryWriter(bytes,Strict))
            {
                w.Write(Magic); w.Write(marks.Count);
                foreach(var m in marks)
                {
                    w.Write(ID(m.Key));w.Write(m.Value.Star);w.Write(m.Value.Name);w.Write(m.Value.Memo);
                }
                w.Write(scenes.Count);
                foreach(var p in Presets)
                {
                    w.Write(p.Name);w.Write(p.Updated.ToBinary());w.Write(p.Flags.Count);
                    foreach(var flag in p.Flags){w.Write(ID(flag.Key));w.Write(flag.Value);}
                    w.Write(p.Values.Count);
                    foreach(var option in p.Values){w.Write(ID(option.Key));w.Write(option.Value);}
                    Assert(bytes.Length<=8388608,Ui.T("个人设置已超过 8 MB，请精简预设。"));
                }
                w.Flush();
                Assert(bytes.Length<=8388608,Ui.T("个人设置已超过 8 MB。"));
                return bytes.ToArray();
            }
        }
        // Never overwrite another instance's newer settings. Only commit in memory after a successful save.
        void Update(string root, Action<Notebook> edit)
        {
            Assert(!ReadOnly,Ui.T("个人设置不可写，请检查备份目录并重新扫描。"));
            string dest=Filename(root);
            var next=new Notebook {
                marks=new Dictionary<string,Mark>(marks,Library.Ignore),
                scenes=new Dictionary<string,Preset>(scenes,Library.Ignore)
            };
            edit(next);
            byte[] bytes=next.Serialize();
            using(var gate=new Mutex(false,@"Local\L4D2Desk.Book."+Hash(Strict.GetBytes(dest.ToUpperInvariant())).Substring(0,32)))
            {
                bool entered=false;
                try
                {
                    try { entered=gate.WaitOne(0); } catch(AbandonedMutexException) { entered=true; }
                    Assert(entered,Ui.T("其他窗口正在保存，请稍后重试。"));
                    string dir=Journal.Store(root);
                    Directory.CreateDirectory(dir); Dir(dir);
                    Expect(dest,fingerprint);
                    string tmp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                    using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    { f.Write(bytes,0,bytes.Length);f.Flush(true); }
                    try
                    {
                        Expect(dest,fingerprint);
                        if(fingerprint=="-")File.Move(tmp,dest); else File.Replace(tmp,dest,null);
                    }
                    catch { try { if(Optional(tmp)==Hash(bytes))File.Delete(tmp); } catch(IOException) {} throw; }
                    fingerprint=Hash(bytes); marks=next.marks;scenes=next.scenes;
                }
                finally { if(entered)gate.ReleaseMutex(); }
            }
        }
        internal void ApplyLabel(Entry e)
        {
            Mark m;
            if(!marks.TryGetValue(e.ItemKey,out m)) m=new Mark {Name="",Memo=""};
            e.Star=m.Star; e.Alias=m.Name; e.Memo=m.Memo;
        }
        internal void SaveLabel(ScanResult scan, Entry e, string name,string memo,bool star)
        {
            Assert(scan.Notes==this && (scan.Items.Contains(e)||scan.PluginFiles.Contains(e)),Ui.T("请在当前内容库中选择条目。"));
            var m=new Mark {Name=Library.Clean(name,64),Memo=Library.Clean(memo,500),Star=star};
            string key=e.ItemKey;
            Update(scan.Root,book=>{
                if(!m.Star && m.Name=="" && m.Memo=="")book.marks.Remove(key);
                else book.marks[key]=m;
            });
            foreach(var row in scan.Items.Concat(scan.PluginFiles).Where(x=>Library.Ignore.Equals(x.ItemKey,key)))ApplyLabel(row);
        }
        internal void SavePreset(string root, string name, IDictionary<string,bool> flags, bool replace, IDictionary<string,string> values=null)
        {
            var preset=new Preset(name,flags,DateTime.Now,values);
            Assert(replace || !scenes.ContainsKey(preset.Name),Ui.T("已有同名预设，请更换名称。"));
            Update(root,book=>book.scenes[preset.Name]=preset);
        }
        internal void Drop(string root, string name)
        {
            Update(root,book=>Assert(book.scenes.Remove(name),Ui.T("找不到这套预设，请重新扫描。")));
        }
    }
}
