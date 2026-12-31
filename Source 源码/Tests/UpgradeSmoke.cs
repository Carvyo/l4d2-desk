// Run a verified earlier build and the current candidate in separate processes using only a new local fixture.
// No game path is accepted from the command line or from Steam discovery.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

internal static class UpgradeSmoke
{
    const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static Assembly product;
    static readonly byte[] Checklist=Encoding.ASCII.GetBytes("\"AddonList\" {\r\n  // preserve me\r\n}\r\n");
    static void Require(bool value,string detail)
    {
        if(!value)throw new InvalidOperationException(detail);
        Console.WriteLine("PASS "+detail);
    }
    static object Call(string owner,string method,params object[] args)=>
        product.GetType("L4D2Desk."+owner,true).GetMethod(method,Flags).Invoke(null,args);
    static object Field(object owner,string name)=>
        owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(owner);
    static object Scan(string root)
    {
        Action<string> progress=s=>{};
        return Call("Library","Scan",root,progress,CancellationToken.None,Type.Missing);
    }
    static void Create(string name,byte[] bytes)
    {
        using(var output=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes,0,bytes.Length);
    }
    static byte[] Fixture()
    {
        var info=Encoding.UTF8.GetBytes("\"AddonInfo\" { addonTitle \"Upgrade check\" }");
        using(var ms=new MemoryStream())
        using(var b=new BinaryWriter(ms))
        {
            byte[] item=Encoding.UTF8.GetBytes("txt\0 \0addoninfo\0");
            b.Write(0x55aa1234);b.Write(1);b.Write(item.Length+18+info.Length+3);
            b.Write(item);b.Write(0u);b.Write((ushort)info.Length);b.Write((ushort)0x7fff);
            b.Write(0);b.Write(0);b.Write((ushort)0xffff);b.Write(info);b.Write(new byte[3]);
            return ms.ToArray();
        }
    }
    [STAThread]
    static int Main()
    {
        try
        {
            var dir=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            var parent=dir.Parent;
            string allowed=Path.Combine(Environment.CurrentDirectory,"Scratch 临时","L4D2")+"\\";
            Require(parent.FullName.StartsWith(allowed,StringComparison.OrdinalIgnoreCase) && parent.Name=="Upgrade" &&
                (dir.Name=="Before" || dir.Name=="After"),"isolated upgrade folder");
            bool before=dir.Name=="Before";
            string root=Path.Combine(parent.FullName,"TestGame");
            string content=Path.Combine(root,"left4dead2"),list=Path.Combine(content,"addonlist.txt");
            string package=Path.Combine(parent.FullName,"upgrade.vpk");
            string dest=Path.Combine(content,"addons","upgrade.vpk");
            var sample=Fixture();
            product=Assembly.LoadFrom(Path.Combine(dir.FullName,"L4D2Desk.exe"));
            Require(product.GetName().Version.ToString()==(before?parent.Parent.Name+".0":"0.15.7.0"),"version "+product.GetName().Version);
            if(before)
            {
                Require(!Directory.Exists(root) && !File.Exists(package),"empty scope");
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Create(Path.Combine(root,"left4dead2.exe"),new byte[0]);
                Create(Path.Combine(content,"gameinfo.txt"),Encoding.ASCII.GetBytes("fixture"));
                Create(list,Checklist);Create(package,sample);
                var plan=Call("ContentActions","Import",Scan(root),new[]{package},CancellationToken.None);
                Call("Journal","Apply",plan);
                Require(File.ReadAllBytes(dest).SequenceEqual(sample) && !File.ReadAllBytes(list).SequenceEqual(Checklist),"previous build wrote a reversible fixture import");
            }
            else
            {
                var scanned=Scan(root);
                var receipt=((IList)Call("Journal","History",root)).Cast<object>().Single();
                string id=(string)Field(receipt,"Id");
                var file=((IList)Field(scanned,"Items")).Cast<object>().Single(e=>(string)Field(e,"ImportId")==id);
                Require((string)Field(file,"Path")==dest && (bool)Field(file,"Enabled"),"0.15.7 recognizes original receipt");
                Call("Journal","Undo",root,id);
                Require(!File.Exists(dest) && File.ReadAllBytes(package).SequenceEqual(sample) && File.ReadAllBytes(list).SequenceEqual(Checklist),
                    "0.15.7 undo restores original checklist and keeps download");
                Require(((IList)Call("Journal","History",root)).Count==0,"no remaining operation");
                Console.WriteLine("UPGRADE SMOKE PASS");
            }
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
