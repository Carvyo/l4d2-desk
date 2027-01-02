using System;
using System.IO;
using System.Text;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This file is local to the portable folder. Automatic scans never write preferences.
    internal sealed class Preferences
    {
        const string Format="L4D2Desk.Options.1", WithLibrary="L4D2Desk.Options.2";
        public string GameRoot="", PackageLibrary="";
        public bool Light;
        string original="-";
        bool invalid;
        static string Folder=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"L4D2Desk-Data");
        static string Filename=>Path.Combine(Folder,"desktop.dat");
        // Kept out of desktop.dat so that older releases still read the same
        // game, library and theme. A package default never wins over a saved choice.
        static string LanguageFile=>Path.Combine(Folder,"language.txt");
        static bool ReadEnglish(string path, out string hash)
        {
            var bytes=Read(path,32);
            string code=Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Trim();
            Assert(code=="en" || code=="zh-CN", Ui.English?"Unknown language setting.":"语言设置格式不符。");
            hash=Hash(bytes);
            return code=="en";
        }
        internal static bool StartInEnglish()
        {
            string unused;
            try
            {
                if(Exists(Folder))
                {
                    Dir(Folder);
                    if(Exists(LanguageFile))return ReadEnglish(LanguageFile,out unused);
                }
            }
            catch(Exception) { /* Preserve unfamiliar preferences. */ }
            try
            {
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Language.txt");
                return Exists(path) && ReadEnglish(path,out unused);
            }
            catch(Exception) { return false; }
        }
        internal static void SaveLanguage(bool english)
        {
            Dir(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
            Directory.CreateDirectory(Folder);Dir(Folder);
            string expected="-";
            if(Exists(LanguageFile))ReadEnglish(LanguageFile,out expected);
            WritePreference(LanguageFile,expected,Encoding.UTF8.GetBytes(english?"en\n":"zh-CN\n"));
        }
        // The sidebar route is independent from the optional renderer preset.
        // An older version can keep using its launch file without losing either setting.
        internal sealed class LaunchRoute
        {
            const string Header="L4D2Desk.Route.1\n";
            readonly string target;
            string expected="-";
            bool invalid;
            internal bool Managed {get;private set;}
            internal LaunchRoute(string root)
            {
                try
                {
                    target=Path.Combine(Folder,"route-"+Path.GetFileName(Journal.Store(root))+".txt");
                    if(!Exists(target))return;
                    var raw=Read(target,64);
                    string value=Encoding.UTF8.GetString(raw);
                    Assert(value==Header+"desk"||value==Header+"steam",Ui.T("设置版本不符"));
                    Managed=value==Header+"desk";expected=Hash(raw);
                }
                catch(Exception){invalid=true;}
            }
            internal void Save(bool managed)
            {
                Assert(!invalid,Ui.T("偏好文件格式不可用。本次选择仅在当前窗口生效。"));
                var bytes=Encoding.UTF8.GetBytes(Header+(managed?"desk":"steam"));
                Dir(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
                Directory.CreateDirectory(Folder);Dir(Folder);
                if(expected!=Hash(bytes))WritePreference(target,expected,bytes);
                else Expect(target,expected);
                Managed=managed;expected=Hash(bytes);
            }
        }
        // Only the renderer and two switches belong to a remembered launch.
        // Never persist map names, command lines, paths, timers or horde scripts.
        internal sealed class LaunchOptions
        {
            const string Header="L4D2Desk.Launch.1\n";
            string target,expected="-";
            internal int Backend { get; private set; }
            internal bool Pool { get; private set; }
            internal bool Texture { get; private set; }
            internal bool Enabled { get; private set; }
            internal bool Invalid { get; private set; }
            internal LaunchOptions(string root)
            {
                try
                {
                    target=Path.Combine(Folder,"launch-"+Path.GetFileName(Journal.Store(root))+".txt");
                    if(!Exists(target))return;
                    var bytes=Read(target,64);
                    var text=Encoding.UTF8.GetString(bytes);
                    if(text!=Header+"-")
                    {
                        Assert(text.Length==Header.Length+3&&text.StartsWith(Header,StringComparison.Ordinal),Ui.T("设置版本不符"));
                        string flags=text.Substring(Header.Length);
                        Assert(flags[0]>='0'&&flags[0]<='2'&&(flags[1]=='0'||flags[1]=='1')&&
                               (flags[2]=='0'||flags[2]=='1'&&flags[0]!='2'),Ui.T("设置版本不符"));
                        Backend=flags[0]-'0';Pool=flags[1]=='1';Texture=flags[2]=='1';Enabled=true;
                    }
                    expected=Hash(bytes);
                }
                catch(Exception){Invalid=true;}
            }
            internal void Save(bool enabled,int backend,bool pool,bool texture)
            {
                Assert(!Invalid&&backend>=0&&backend<=2&&!(backend==2&&texture),Ui.T("偏好文件格式不可用。本次选择仅在当前窗口生效。"));
                string flags=enabled?backend.ToString(System.Globalization.CultureInfo.InvariantCulture)+(pool?"1":"0")+(texture?"1":"0"):"-";
                var bytes=Encoding.UTF8.GetBytes(Header+flags);
                if(expected==Hash(bytes))return;
                Dir(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
                Directory.CreateDirectory(Folder);Dir(Folder);
                WritePreference(target,expected,bytes);
                expected=Hash(bytes);Enabled=enabled;
                Backend=enabled?backend:0;Pool=enabled&&pool;Texture=enabled&&texture;
            }
        }
        internal static Preferences ReadLocal()
        {
            var prefs=new Preferences();
            try
            {
                if(!Exists(Folder))return prefs;
                Dir(Folder);
                if(!Exists(Filename))return prefs;
                byte[] payload=Read(Filename,8192);
                using(var r=new BinaryReader(new MemoryStream(payload),new UTF8Encoding(false,true)))
                {
                    string version=r.ReadString();
                    Assert(version==Format || version==WithLibrary,Ui.T("设置版本不符"));
                    bool light=r.ReadBoolean();string root=r.ReadString();
                    string library=version==WithLibrary?r.ReadString():"";
                    Assert(r.BaseStream.Position==payload.Length && root.Length<1024 && library.Length<1024,Ui.T("设置不完整"));
                    prefs.PackageLibrary=library;
                    prefs.Light=light;
                    if(DeskIndex.Game(root))prefs.GameRoot=root;
                    prefs.original=Hash(payload);
                }
            }
            catch(Exception){prefs.invalid=true;}
            return prefs;
        }
        internal void Save(string root,bool light,string library=null)
        {
            library=library??PackageLibrary;
            if(light==Light && Library.Ignore.Equals(root,GameRoot) && Library.Ignore.Equals(library,PackageLibrary))return;
            Assert(library.Length<1024,Ui.T("插件库目录过长。"));
            Assert(!invalid,Ui.T("偏好文件格式不可用。本次选择仅在当前窗口生效。"));
            if(!string.IsNullOrEmpty(root)){Assert(DeskIndex.Game(root),Ui.T("请先选择游戏目录。"));Journal.Store(root);}
            Dir(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
            Directory.CreateDirectory(Folder);Dir(Folder);Expect(Filename,original);
            byte[] payload;
            using(var ms=new MemoryStream())
            using(var w=new BinaryWriter(ms,new UTF8Encoding(false,true)))
            {
                w.Write(library==""?Format:WithLibrary);w.Write(light);w.Write(root??"");
                if(library!="")w.Write(library);
                w.Flush();payload=ms.ToArray();
            }
            WritePreference(Filename,original,payload);
            GameRoot=root??"";Light=light;PackageLibrary=library;original=Hash(payload);
        }
        internal static void WritePreference(string target,string expected,byte[] payload)
        {
            string temp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(payload,0,payload.Length);f.Flush(true);}
            try
            {
                Expect(target,expected);
                if(expected=="-")File.Move(temp,target);else File.Replace(temp,target,null);
            }
            finally {if(Exists(temp) && Optional(temp)==Hash(payload))File.Delete(temp);}
        }
    }
}
