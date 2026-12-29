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
                    Assert(version==Format || version==WithLibrary,"设置版本不符");
                    bool light=r.ReadBoolean();string root=r.ReadString();
                    string library=version==WithLibrary?r.ReadString():"";
                    Assert(r.BaseStream.Position==payload.Length && root.Length<1024 && library.Length<1024,"设置不完整");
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
            Assert(library.Length<1024,"插件库目录过长。");
            Assert(!invalid,"偏好文件格式不可用。本次选择仅在当前窗口生效。");
            if(!string.IsNullOrEmpty(root)){Assert(DeskIndex.Game(root),"请先选择游戏目录。");Journal.Store(root);}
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
            string temp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(payload,0,payload.Length);f.Flush(true);}
            try
            {
                Expect(Filename,original);
                if(original=="-")File.Move(temp,Filename);else File.Replace(temp,Filename,null);
            }
            finally {if(Exists(temp) && Optional(temp)==Hash(payload))File.Delete(temp);}
            GameRoot=root??"";Light=light;PackageLibrary=library;original=Hash(payload);
        }
    }
}
