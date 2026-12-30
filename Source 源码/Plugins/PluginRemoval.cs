using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static L4D2Desk.SafeFiles;
using static L4D2Desk.PluginCatalog;

namespace L4D2Desk
{
    // A catalog entry alone cannot authorize removing a shared file. A deployment receipt
    // must identify the same package, target and original digest. A later removal wins.
    internal sealed partial class PluginSetup
    {
        internal static string Canonical(string key)=>key.StartsWith(Off,StringComparison.OrdinalIgnoreCase) && IsModule(key)?
            PluginDir+Path.GetFileName(key):key;
        internal static bool MayRetire(string key)
        {
            if(string.IsNullOrEmpty(key))return false;
            string canonical=Canonical(key);
            List<PluginSpec> items;
            return (key==canonical || key==Off+Path.GetFileName(canonical)) && ByPath.TryGetValue(canonical,out items) && items.All(x=>!x.Platform);
        }
        internal static bool MatchesInstall(IList<Receipt> operations,PluginSpec spec,string key)
        {
            if(spec==null || spec.Platform || !MayRetire(key))return false;
            string normal=Canonical(key);
            if(!spec.Files.ContainsKey(normal))return false;
            var step=operations.Where(t=>!t.Pending).SelectMany(t=>t.Steps).FirstOrDefault(c=>
                (c.Addition || c.Removing) && Library.Ignore.Equals(Canonical(c.To),normal));
            return step!=null && step.Kind=="bundle" && step.Source==spec.Id && step.After==spec.Files[normal];
        }
        internal bool Owns(Entry e)
        {
            SetupItem item;
            return Index.TryGetValue(e,out item) && e==item.Owner && item.Present && !item.Platform && !item.External &&
                scan.Activity.Count>0 && item.Spec.Files.Keys.Any(k=>MatchesInstall(scan.Activity,item.Spec,k));
        }
        internal string[] FilesToRemove(Entry e,List<string> retained)
        {
            var item=Index[e];
            var result=new List<string>();
            foreach(var pair in item.Spec.Files)
            {
                string key=pair.Key;
                if(IsModule(key))
                {
                    var actual=item.Code.Keys.SingleOrDefault(k=>Library.Ignore.Equals(Canonical(k),key));
                    Assert(actual!=null,Ui.T("已部署模块被改名，请先核对原始版本。"));
                    key=actual;
                }
                string path=Path.Combine(scan.Root,key),hash;
                if(!item.Guards.TryGetValue(path,out hash) || hash=="-")continue;
                if(MatchesInstall(scan.Activity,item.Spec,key))
                {
                    Assert(MayRetire(key) && (hash==pair.Value || Config(key)),Ui.T("组件内容已改变，无法确认所有权。"));
                    result.Add(key);
                }
                else
                {
                    Assert(!IsModule(key) && !Native(key),Ui.T("原有插件或扩展与本次安装共用文件，请通过备份与撤销回退。"));
                    retained.Add(key);
                }
            }
            Assert(result.Count>0,Ui.T("没有本工具安装的可移除文件。"));
            return result.ToArray();
        }
        internal void Retire(Entry e,Dictionary<string,string> files,ChangePlan p,CancellationToken cancel)
        {
            var item=Index[e];BindFiles(item,p,cancel);
            var check=FilesToRemove(e,new List<string>());
            Assert(new HashSet<string>(check,Library.Ignore).SetEquals(files.Keys),Ui.T("部署清单发生变化，请重新检查。"));
            bool edited=false;
            foreach(var pair in files.OrderByDescending(x=>x.Key.EndsWith(".vdf",StringComparison.OrdinalIgnoreCase)))
            {
                cancel.ThrowIfCancellationRequested();
                string dest=Path.Combine(p.Root,pair.Key),hash=p.Guards[dest];
                Assert(Stamp(dest)==pair.Value && hash==item.Guards[dest] &&
                    (File.GetAttributes(dest)&(FileAttributes.ReadOnly|FileAttributes.System))==0,Ui.T("组件已变化或受保护，请重新扫描。"));
                if(hash!=item.Spec.Files[Canonical(pair.Key)])edited=true;
                p.RetireFile(item.Spec,pair.Key,hash,scan.Activity);
            }
            if(edited)p.Note(Ui.T("这组包含修改过的专属配置，将加密备份后移除。"));
        }
    }
}
