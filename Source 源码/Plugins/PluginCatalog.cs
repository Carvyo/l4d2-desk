using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // The manifest contains paths and digests only. It is not a source of binaries.
    internal sealed class PluginSpec
    {
        internal int Number;
        internal string Id,Title;
        internal readonly Dictionary<string,string> Files=new Dictionary<string,string>(Library.Ignore);
        internal IEnumerable<string> Modules=>Files.Keys.Where(PluginCatalog.IsModule);
        internal bool Platform=>Number==2;
        internal bool HasNative=>Files.Keys.Any(PluginCatalog.Native);
        internal bool Switchable=>!Platform && !HasNative && Modules.Any();
    }
    internal static class PluginCatalog
    {
        internal const string Sm=AddonsDir+@"sourcemod\";
        internal const string Off=PluginDir+@"disabled\";
        internal const string Ext=Sm+@"extensions\";
        internal static readonly List<PluginSpec> All=new List<PluginSpec>();
        internal static readonly Dictionary<int,PluginSpec> ByNumber=new Dictionary<int,PluginSpec>();
        internal static readonly Dictionary<string,PluginSpec> ById=new Dictionary<string,PluginSpec>(Library.Ignore);
        internal static readonly Dictionary<string,List<PluginSpec>> ByPath=new Dictionary<string,List<PluginSpec>>(Library.Ignore);
        internal static readonly HashSet<string> Folders=new HashSet<string>(Library.Ignore);
        internal static bool IsModule(string key)=>key.EndsWith(".smx",StringComparison.OrdinalIgnoreCase);
        internal static bool Native(string key)=>key.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || key.EndsWith(".vdf",StringComparison.OrdinalIgnoreCase);
        internal static bool Config(string key)=>key.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase) || key.EndsWith(".ini",StringComparison.OrdinalIgnoreCase);
        // Documentation next to left4dead2 is outside the package payload,
        // just as in an archive. Files inside the game tree must still match.
        static bool Documentation(string key)=>Path.GetFileName(key)==key&&
            (key.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||key.EndsWith(".md",StringComparison.OrdinalIgnoreCase));
        internal static bool Ignored(string key)=>Documentation(key)||Regex.IsMatch(key,@"\.(so|bak|zip|rar|exe|sq3)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool IsSource(string key)=>key.StartsWith(Sm+@"scripting\",StringComparison.OrdinalIgnoreCase);
        internal static string Alternate(string key)=>key.StartsWith(Off,StringComparison.OrdinalIgnoreCase)?PluginDir+Path.GetFileName(key):Off+Path.GetFileName(key);
        // Unknown JSGME bundles may only use the existing standalone SMX
        // workflow. Never split a known package, native extension or a plugin
        // with runtime sidecars. Source files are not installed.
        internal static string IndependentModule(string name,IEnumerable<string> files)
        {
            if(ById.ContainsKey(name))return null;
            string module=null;
            foreach(string key in files)
            {
                if(Documentation(key))continue;
                if(IsSource(key)&&(key.EndsWith(".sp",StringComparison.OrdinalIgnoreCase)||
                    key.EndsWith(".inc",StringComparison.OrdinalIgnoreCase)))continue;
                if(module!=null||!Library.Ignore.Equals(key,PluginDir+Path.GetFileName(key))||
                    !SmxImports.PathAllowed(key)||ByPath.ContainsKey(key))return null;
                module=key;
            }
            return module;
        }
        internal static bool Approved(string key,string hash)
        {
            List<PluginSpec> specs;
            return ByPath.TryGetValue(key,out specs) && specs.Any(x=>x.Files[key]==hash);
        }
        static PluginCatalog()
        {
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Install.tsv"),Encoding.UTF8))
            {
                string line;PluginSpec spec=null;
                while((line=reader.ReadLine())!=null)
                {
                    string[] fields=line.Split('\t');
                    if(line.StartsWith("@",StringComparison.Ordinal))
                    {
                        spec=new PluginSpec{Number=int.Parse(fields[0].Substring(1)),Id=fields[1],Title=Ui.T(fields[2])};
                        Leaf(spec.Id);
                        All.Add(spec);ByNumber.Add(spec.Number,spec);ById.Add(spec.Id,spec);continue;
                    }
                    string key=fields[0];
                    Assert(spec!=null && fields.Length==2 && Regex.IsMatch(fields[1],@"\A[0-9A-F]{64}\z") &&
                           (key.StartsWith(AddonsDir,StringComparison.Ordinal) || key.StartsWith(@"left4dead2\cfg\sourcemod\",StringComparison.Ordinal)) &&
                           !Ignored(key) && (!IsModule(key) || key==PluginDir+Path.GetFileName(key) || key==Off+Path.GetFileName(key)),Ui.T("内置安装清单无效。"));
                    foreach(var part in key.Split('\\'))Leaf(part);
                    spec.Files.Add(key,fields[1]);
                    List<PluginSpec> alternatives;
                    if(!ByPath.TryGetValue(key,out alternatives))ByPath.Add(key,alternatives=new List<PluginSpec>());
                    alternatives.Add(spec);
                    foreach(var dir in Parents(key))Folders.Add(dir);
                }
            }
        }
        internal static IEnumerable<string> Parents(string key)
        {
            for(string dir=Path.GetDirectoryName(key);!string.IsNullOrEmpty(dir) && dir!="left4dead2";dir=Path.GetDirectoryName(dir))
                yield return dir;
        }
        // Unlike ordinary edits this destination may not yet have a parent. Validate each
        // existing component from the game directory outwards, also for pending recovery.
        internal static string SideLocation(string root,string key)
        {
            string file=Path.GetFileName(key);Leaf(file);
            Assert(SmxImports.PathAllowed(key) && key==PluginDir+file && !ByPath.ContainsKey(key),Ui.T("禁止写入受保护的插件。"));
            var p=Path.Combine(root,key);
            Assert(Path.GetFullPath(p)==p && p.Length<255,Ui.T("独立插件目标过长。"));
            Location(root,PluginDir.TrimEnd('\\'),true);
            return p;
        }
        internal static string Location(string root,string key,bool directory=false)
        {
            Assert(directory?Folders.Contains(key):ByPath.ContainsKey(key),Ui.T("文件不在内置安装清单。"));
            var path=Path.Combine(root,key);
            Assert(path==Path.GetFullPath(path) && path.Length<255,Ui.T("安装目标路径异常或过长。"));
            var folder=Path.Combine(root,"left4dead2");Dir(folder);
            var relative=directory?key:Path.GetDirectoryName(key);
            foreach(var part in relative.Split('\\').Skip(1))
            {
                folder=Path.Combine(folder,part);
                if(!Exists(folder))break;
                Assert(Directory.Exists(folder),Ui.T("同名文件占用安装目录。"));
            }
            return path;
        }
        internal static List<string> Needed(string root,IEnumerable<Change> changes)
        {
            var result=new List<string>();
            foreach(string dir in changes.Where(c=>c.Kind=="bundle").SelectMany(c=>Parents(c.To)).Distinct(Library.Ignore)
                .OrderBy(x=>x.Length).ThenBy(x=>x,Library.Ignore))
                if(!Exists(Location(root,dir,true)))result.Add(dir);
            return result;
        }
    }
}
