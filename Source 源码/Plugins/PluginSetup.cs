using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;
using static L4D2Desk.PluginCatalog;

namespace L4D2Desk
{
    internal sealed partial class ScanResult
    {
        internal PluginSetup Setup;
    }
    internal sealed partial class Entry
    {
        internal bool LegacyRecorded,LegacyIncomplete;
    }

    internal enum InstallState { Missing, Conflict, Available, Disabled, Ready }

    internal sealed class Requirement
    {
        internal SetupItem Item;
        internal string Reason;
        internal bool Optional;
    }
    internal sealed class SetupItem
    {
        internal PluginSpec Spec;
        internal Entry Owner;
        internal string Name="",Problem="",Extra="",SourceFile="";
        internal InstallState State;
        internal readonly List<string> Add=new List<string>(), Move=new List<string>(), Kept=new List<string>();
        internal readonly Dictionary<string,string> Guards=new Dictionary<string,string>(Library.Ignore);
        internal readonly Dictionary<string,SmxInfo> Code=new Dictionary<string,SmxInfo>(Library.Ignore);
        internal readonly List<Requirement> Direct=new List<Requirement>();
        internal readonly List<Requirement> Needs=new List<Requirement>();
        internal readonly List<SetupItem> Order=new List<SetupItem>();
        internal string Block="";
        internal bool External=>Spec==null && Owner!=null;
        internal int Number=>Spec==null?0:Spec.Number;
        internal bool Platform=>Number==2;
        internal bool CanSwitch=>External?Owner.ImportId!="":Spec!=null && Spec.Switchable;
        internal bool CanInstall=>Block=="" && Order.Any(x=>x.Pending);
        internal bool Pending=>State==InstallState.Available || State==InstallState.Disabled;
        internal bool Active=>State==InstallState.Ready;
        internal bool Present=>Active || State==InstallState.Disabled;
        internal string Title=>Platform?Ui.T("Windows 插件平台"):Name;
        internal string Description=>Platform?Ui.T("MetaMod:Source 与 SourceMod，负责加载游戏插件。"):Owner==null?"":Owner.Description;
        internal string ButtonLabel=>!CanInstall?Block!=""?Ui.T("需要处理"):Ui.T("已就绪"):Platform?Ui.T("安装平台"):
            Active?Ui.T("补齐前置"):Order.Any(x=>x.Add.Count!=0 || x.SourceFile!="")?Ui.T("安装并启用"):Order.Count(x=>x.Pending)>1?Ui.T("一起启用"):Ui.T("启用插件");
        internal string Status=>State==InstallState.Missing?Ui.T("未导入"):State==InstallState.Conflict?Ui.T("需核对"):
            State==InstallState.Available?Ui.T("待安装"):State==InstallState.Disabled?Ui.T("已停用"):Ui.T("已就绪");
        internal string Summary
        {
            get
            {
                if(Block!="")return Block;
                int install=Order.Count(x=>x.Add.Count>0 || x.SourceFile!=""),enable=Order.Count(x=>x.Move.Count>0),ready=Order.Count(x=>x.Active && x!=this);
                var tips=new List<string>();
                if(install>0)tips.Add(Ui.English?"Install "+install:Ui.T("安装 ")+install+Ui.T(" 项"));
                if(enable>0)tips.Add(Ui.English?"Enable "+enable:Ui.T("启用 ")+enable+Ui.T(" 项"));
                if(ready>0)tips.Add(Ui.English?ready+" already active":Ui.T("跳过已就绪 ")+ready+Ui.T(" 项"));
                return tips.Count==0?Ui.T("所需文件已在启用位置"):string.Join("  ·  ",tips);
            }
        }
        internal void Link(SetupItem other,string reason,bool optional=false)
        {
            if(other==this)return;
            var edge=Direct.SingleOrDefault(x=>x.Item==other);
            if(edge==null)Direct.Add(new Requirement{Item=other,Reason=reason,Optional=optional});
            else if(edge.Optional && !optional){edge.Optional=false;edge.Reason=reason;}
        }
        internal void Reject(string reason)
        {
            Problem=Library.Clean(reason,235);
            State=InstallState.Conflict;
        }
        internal void Finish()
        {
            var seen=new HashSet<SetupItem>();
            var visiting=new HashSet<SetupItem>();
            var edges=new Dictionary<SetupItem,Requirement>();
            Action<SetupItem> visit=null;
            visit=node=>{
                if(seen.Contains(node))return;
                if(!visiting.Add(node)){if(Block=="")Block=Ui.T("前置关系形成循环，请核对 ")+node.Title;return;}
                if(Block=="" && node.Problem!="")Block=(node==this?"":node.Title+" · ")+node.Problem;
                foreach(var edge in node.Direct)
                {
                    Requirement old;
                    if(edge.Item!=this && (!edges.TryGetValue(edge.Item,out old) || old.Optional && !edge.Optional))
                        edges[edge.Item]=edge;
                    if(!edge.Optional)visit(edge.Item);
                }
                visiting.Remove(node);seen.Add(node);Order.Add(node);
            };
            visit(this);
            Needs.AddRange(Order.Where(n=>n!=this).Select(n=>edges[n]));
            Needs.AddRange(edges.Values.Where(e=>e.Optional).OrderBy(e=>e.Item.Title));
        }
    }

    internal sealed partial class PluginSetup
    {
        internal readonly List<SetupItem> Items=new List<SetupItem>();
        internal readonly Dictionary<Entry,SetupItem> Index=new Dictionary<Entry,SetupItem>();
        internal readonly Dictionary<int,SetupItem> Packages=new Dictionary<int,SetupItem>();
        internal SetupItem Base=>Packages[2];
        readonly Dictionary<string,SetupItem> builtins=new Dictionary<string,SetupItem>(Library.Ignore);
        readonly Dictionary<string,SetupItem> unknown=new Dictionary<string,SetupItem>(Library.Ignore);
        readonly ScanResult scan;
        readonly CancellationToken token;
        readonly Dictionary<string,Module> modules=new Dictionary<string,Module>(Library.Ignore);
        readonly HashSet<Entry> owned=new HashSet<Entry>();
        readonly Dictionary<SetupItem,HashSet<string>> exports=new Dictionary<SetupItem,HashSet<string>>();
        // Strings from .data also include optional imports from shared headers. Narrow the
        // evidence to actual CreateNative calls in fingerprinted source files, cross-checked
        // against the provider's compiled data and the consumer's .natives table.
        static readonly Regex Creates=new Regex(@"(?m)^[ \t]*CreateNative\s*\(\s*""([A-Za-z_][A-Za-z0-9_.]{0,119})""\s*,",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
        HashSet<string> Exports(SetupItem provider)
        {
            HashSet<string> result;
            if(exports.TryGetValue(provider,out result))return result;
            result=new HashSet<string>(StringComparer.Ordinal);exports.Add(provider,result);
            if(provider.Spec==null || provider.Code.Count==0)return result;
            foreach(var pair in provider.Spec.Files.Where(x=>IsSource(x.Key) && x.Key.EndsWith(".sp",StringComparison.OrdinalIgnoreCase)))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var source=Path.Combine(provider.Owner?.Path??scan.Root,pair.Key);
                    if(!Exists(source))continue;
                    PluginRules.Single(source);
                    var bytes=Read(source);
                    if(Hash(bytes)!=pair.Value)continue;
                    foreach(Match m in Creates.Matches(Encoding.UTF8.GetString(bytes)))
                    {
                        string name=m.Groups[1].Value;
                        if(provider.Code.Values.Any(code=>code.Natives.Contains("CreateNative") && code.Symbols.Contains(name)))result.Add(name);
                    }
                }
                catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is RegexMatchTimeoutException)
                { /* Optional corroboration only. Retain the compiled declaration. */ }
            }
            return result;
        }
        internal sealed class Module
        {
            internal Entry Row;
            internal string Hash="",Error="";
            internal SmxInfo Code;
        }
        internal static readonly string[] Core={
            AddonsDir+"metamod.vdf",AddonsDir+@"metamod\bin\server.dll",AddonsDir+@"metamod\bin\metamod.2.l4d2.dll",
            AddonsDir+@"metamod\sourcemod.vdf",Sm+@"bin\sourcemod_mm.dll",Sm+@"bin\sourcemod.2.l4d2.dll",
            Sm+@"bin\sourcemod.logic.dll",Sm+@"bin\sourcepawn.jit.x86.dll"
        };
        internal static void Analyze(ScanResult r,CancellationToken token)
        {
            if(r.LegacyStamp=="")return;
            var setup=new PluginSetup(r,token);
            setup.Describe();
            r.Setup=setup;
        }
        static Module ReadInstalled(Entry entry)
        {
            var module=new Module{Row=entry};
            try
            {
                PluginRules.Single(entry.Path);
                byte[] image=Read(entry.Path,16777216);
                module.Hash=Hash(image);
                module.Code=SmxNeeds.Inspect(image);
            }
            catch(Exception ex) when(!(ex is OperationCanceledException)){module.Error=Library.Clean(ex.Message,125);}
            return module;
        }
        PluginSetup(ScanResult result,CancellationToken cancel)
        {
            scan=result;token=cancel;
            foreach(var entry in scan.PluginFiles)
            {
                token.ThrowIfCancellationRequested();
                modules.Add(entry.Id,ReadInstalled(entry));
            }
            var candidates=scan.Items.Where(x=>x.Source=="JSGME" && x.LegacyPayload.Length>0).ToList();
            var named=candidates.ToDictionary(x=>x.Id,Library.Ignore);
            var aliases=new Dictionary<PluginSpec,List<Entry>>();
            foreach(var candidate in candidates.Where(e=>!ById.ContainsKey(e.Id)))
            {
                token.ThrowIfCancellationRequested();
                var matches=All.Where(spec=>SameFiles(candidate,spec)).ToList();
                if(matches.Count>1)
                {
                    try
                    {
                        // Identical paths are common between neighbouring releases.
                        // Filter by every digest before assigning this source to any version.
                        foreach(var path in matches[0].Files.Keys)
                        {
                            token.ThrowIfCancellationRequested();
                            var file=Path.Combine(candidate.Path,path);
                            PluginRules.Single(file);
                            Assert(new FileInfo(file).Length<=128L*1024*1024,Ui.T("插件包中的文件过大。"));
                            string digest=Hash(file);
                            matches.RemoveAll(x=>x.Files[path]!=digest);
                            if(matches.Count==0)break;
                        }
                    }
                    catch(Exception ex) when(ex is InvalidDataException||ex is IOException||ex is UnauthorizedAccessException)
                    {matches.Clear();}
                }
                if(matches.Count!=1)continue;
                List<Entry> owners;
                if(!aliases.TryGetValue(matches[0],out owners))aliases.Add(matches[0],owners=new List<Entry>());
                owners.Add(candidate);
            }
            foreach(var spec in All)
            {
                token.ThrowIfCancellationRequested();
                Entry owner;
                if(!named.TryGetValue(spec.Id,out owner))
                {
                    List<Entry> matching;
                    if(aliases.TryGetValue(spec,out matching)&&matching.Count==1)owner=matching[0];
                }
                var item=new SetupItem{Spec=spec,Owner=owner,Name=spec.Title};
                Packages.Add(spec.Number,item);
                if(owner!=null){Index.Add(owner,item);Items.Add(item);}
                try { InspectPackage(item); }
                catch(Exception ex) when(!(ex is OperationCanceledException)){item.Reject(ex.Message);}
            }
            foreach(var item in Packages.Values)
                if(item.Present && item.Owner!=null)foreach(var module in item.Code.Keys)
                {
                    Module deployed;
                    if(modules.TryGetValue(module,out deployed) && deployed.Row.ImportId=="")owned.Add(deployed.Row);
                }
            foreach(var pair in modules.Where(p=>!owned.Contains(p.Value.Row)))
            {
                var m=pair.Value;var e=m.Row;
                if(Index.ContainsKey(e) || !scan.Items.Contains(e))continue;
                var node=new SetupItem{Owner=e,Name=e.Title};
                if(m.Code==null)node.Reject(Ui.T("SMX 元数据未通过检查。")+m.Error);
                else
                {
                    node.Code.Add(e.Id,m.Code);node.Guards.Add(e.Path,m.Hash);
                    string alt=Path.Combine(scan.Root,Alternate(e.Id));
                    if(modules.ContainsKey(Alternate(e.Id)))node.Reject(Ui.T("常规与停用目录存在同名文件，请手动核对。"));
                    else if(!Library.Ignore.Equals(e.Id,PluginDir+e.PathName) && !Library.Ignore.Equals(e.Id,Off+e.PathName))
                        node.Reject(Ui.T("位于插件子目录，请按原包说明核对。"));
                    else
                    {
                        node.Guards.Add(alt,"-");
                        if(e.Id.StartsWith(Off,StringComparison.OrdinalIgnoreCase))
                        {
                            if(e.ImportId=="")node.Reject(Ui.T("缺少本机导入记录，请先核对该文件的来源。"));
                            else {node.State=InstallState.Disabled;node.Move.Add(e.Id);}
                        }
                        else node.State=InstallState.Ready;
                    }
                }
                Index.Add(e,node);
                if(e.ImportId!="")Items.Add(node);
            }
            var loose=scan.Items.Where(e=>e.OutsideLibrary&&e.Source=="外部文件"&&!e.LegacyIncomplete).ToArray();
            foreach(var owner in loose)
            {
                token.ThrowIfCancellationRequested();
                var key=IndependentModule(owner.Id,owner.LegacyPayload);
                if(key==null)continue;
                var source=Path.Combine(owner.Path,key);
                var node=new SetupItem{Owner=owner,Name=owner.Id,SourceFile=source,State=InstallState.Available};
                try
                {
                    Regular(source);PluginRules.Single(source);
                    byte[] bytes=Read(source,16777216);
                    string digest=Hash(bytes),file=Path.GetFileName(key);
                    var code=SmxNeeds.Inspect(bytes);
                    var local=modules.Values.FirstOrDefault(m=>m.Row.ImportId!=""&&m.Hash==digest&&Library.Ignore.Equals(m.Row.PathName,file));
                    if(local!=null&&Index.TryGetValue(local.Row,out var installed))
                    {
                        // Reuse the installed row instead of presenting the same SMX as
                        // a conflicting second download. Its journal remains authoritative.
                        installed.Name=owner.Id;
                        local.Row.Tags+=" "+owner.Id;
                        if(Library.Ignore.Equals(scan.SelectedPackage,owner.Id))scan.SelectedPackage=local.Row.Id;
                        scan.Items.Remove(owner);
                        continue;
                    }
                    Assert(!modules.Values.Any(m=>Library.Ignore.Equals(m.Row.PathName,file)||m.Hash==digest),
                        Ui.T("已存在同名或同内容的插件，请从列表中选择。"));
                    Assert(!candidates.Concat(loose).Any(e=>e!=owner&&e.LegacyPayload.Any(path=>Library.Ignore.Equals(path,key))) &&
                        !All.Any(spec=>spec.Modules.Any(path=>spec.Files[path]==digest)),
                        Ui.T("本地已登记同名组件，内容不同。请核对原包版本。"));
                    node.Code.Add(PluginDir+file,code);node.Guards[source]=digest;
                    node.Guards[Path.Combine(scan.Root,PluginDir+file)]="-";
                    node.Guards[Path.Combine(scan.Root,Off+file)]="-";
                    owner.Description=Ui.T("JSGME 独立插件。只安装已检查的 SMX，不复制源码或管理器。请确认来源可信。");
                }
                catch(Exception ex) when(!(ex is OperationCanceledException)){node.Reject(ex.Message);}
                Index.Add(owner,node);Items.Add(node);
            }
            foreach(var item in Packages.Values.Concat(Index.Values.Where(x=>x.External)).Distinct())
                if(!item.Platform && item.State!=InstallState.Missing)References(item);
            foreach(var item in Packages.Values.Concat(Index.Values).Distinct())item.Finish();
        }
        static bool SameFiles(Entry owner,PluginSpec spec)
        {
            if(owner.LegacyPayload.Length<spec.Files.Count)return false;
            return !owner.LegacyIncomplete && new HashSet<string>(owner.LegacyPayload.Where(k=>!Ignored(k)),Library.Ignore).SetEquals(spec.Files.Keys);
        }
        string Check(SetupItem item,string path)
        {
            token.ThrowIfCancellationRequested();
            string result;
            if(!item.Guards.TryGetValue(path,out result))
            {
                if(Exists(path))PluginRules.Single(path);
                item.Guards.Add(path,result=Optional(path));
            }
            return result;
        }
        static string Missing(SetupItem item)=>item.Platform?Ui.T("需要导入 Windows 版 MetaMod 与 SourceMod。"):Ui.T("本地库中没有这个前置，请先导入对应的完整插件包。");
        void InspectPackage(SetupItem item)
        {
            var spec=item.Spec;var owner=item.Owner;
            if(spec.Platform)
            {
                int found=0;
                foreach(var key in Core)
                {
                    string value=Check(item,Location(scan.Root,key));
                    if(value=="-")continue;
                    Assert(value==spec.Files[key],Ui.T("已有其他版本的平台文件，无法确认兼容性。保留 ")+Path.GetFileName(key));
                    found++;
                }
                if(found==Core.Length && SmxImports.HasShelf(scan.Root))
                {
                    item.State=InstallState.Ready;item.Extra=Ui.T("已核对 MetaMod、SourceMod 及加载入口");return;
                }
            }
            else if(owner==null && !spec.Files.Keys.Where(k=>!IsSource(k) && !Config(k)).Any(k=>
                Exists(Path.Combine(scan.Root,k)) || IsModule(k) && modules.Values.Any(m=>m.Hash==spec.Files[k])))
            {
                item.State=InstallState.Missing;item.Problem=Missing(item);return;
            }
            if(owner!=null)
            {
                Assert(SameFiles(owner,spec),Ui.T("安装源与清单不一致，可能缺文件、增加了组件或目录含链接。"));
                Assert(scan.MatchesSource(owner),Ui.T("无法核对本地包路径。"));
                Dir(owner.Path);
            }
            int active=0;
            foreach(var pair in spec.Files)
            {
                token.ThrowIfCancellationRequested();
                string key=pair.Key,dest=Location(scan.Root,key),digest=pair.Value;
                bool module=IsModule(key);
                string present=Check(item,dest);
                if(module)
                {
                    string alternate=Alternate(key);
                    var matches=modules.Values.Where(m=>m.Hash==digest).ToList();
                    Assert(matches.Count<=1,Ui.T("发现相同内容的多份插件，请保留一个版本。")+Path.GetFileName(key));
                    Assert(!modules.ContainsKey(key) || !modules.ContainsKey(alternate),Ui.T("常规与停用目录同时存在 ")+Path.GetFileName(key));
                    if(present=="-" && matches.Count==1 && !spec.Platform)
                    {
                        var match=matches[0];string actual=match.Row.Id;
                        Assert(Library.Ignore.Equals(actual,PluginDir+match.Row.PathName) || Library.Ignore.Equals(actual,Off+match.Row.PathName),
                            Ui.T("同一插件已放在子目录，请先手动核对。"));
                        Assert(match.Code!=null,Ui.T("已安装插件的代码信息无法读取。"));
                        Assert(Check(item,match.Row.Path)==digest && Check(item,Path.Combine(scan.Root,Alternate(actual)))=="-",Ui.T("同一插件出现多个版本。"));
                        Assert(Library.Ignore.Equals(actual,alternate) || Check(item,Path.Combine(scan.Root,alternate))=="-",Ui.T("停用目录中有同名文件。"));
                        if(actual.StartsWith(Off,StringComparison.OrdinalIgnoreCase))
                            item.Move.Add(actual);
                        else active++;
                        item.Code.Add(actual,match.Code);
                        if(!Library.Ignore.Equals(actual,alternate))item.Extra=Ui.T("已根据内容识别改名文件 ")+match.Row.PathName;
                        continue;
                    }
                    Assert(Check(item,Path.Combine(scan.Root,alternate))=="-",Ui.T("另一目录有不同版本的 ")+Path.GetFileName(key));
                    if(present=="-" && matches.Count>0)throw new InvalidDataException(Ui.T("发现已改名的内置模块，请先核对平台文件。"));
                }
                if(present!="-")
                {
                    if(Config(key)){item.Kept.Add(key);continue;}
                    Assert(present==digest,Ui.T("已存在不同内容，请先核对 ")+Path.GetFileName(key));
                    if(module && !spec.Platform)
                    {
                        Module m;
                        Assert(modules.TryGetValue(key,out m) && m.Code!=null && m.Hash==digest,Ui.T("已安装插件的代码信息无法确认。"));
                        item.Code.Add(key,m.Code);active++;
                    }
                    continue;
                }
                if(owner==null)
                {
                    if(IsSource(key) || Config(key))continue;
                    item.State=InstallState.Missing;item.Problem=Ui.T("缺少 ")+Path.GetFileName(key)+Ui.T("，请导入完整本地包。");return;
                }
                if(!spec.Platform && IsSource(key) && spec.Modules.Any() && spec.Modules.All(k=>modules.Values.Any(m=>m.Hash==spec.Files[k])))
                    continue;
                var source=Path.Combine(owner.Path,key);
                Assert(Check(item,source)==digest,Ui.T("来源内容与清单不同，未授权自动写入 ")+Path.GetFileName(key));
                if(module && !spec.Platform)item.Code.Add(key,SmxNeeds.Inspect(Read(source,16777216)));
                item.Add.Add(key);
            }
            if(!spec.Platform && spec.Modules.Any())
                Assert(item.Code.Count==spec.Modules.Count() && (item.Move.Count==0 || item.Move.Count==item.Code.Count && active==0),Ui.T("包内有混合的停用、启用或缺失状态，请先核对。"));
            if((item.Add.Count>0 || item.Move.Count>0) && owner!=null && owner.LegacyRecorded)
                Assert(scan.Activity.Any(t=>!t.Pending && t.LegacyHash==scan.LegacyStamp && Library.Ignore.Equals(t.LegacyFolder,scan.LegacyFolder) &&
                    (t.Steps.Any(c=>c.Erasing && Library.Ignore.Equals(c.Source,"JSGME/"+owner.Id)) ||
                     item.Add.Count==0 && item.Move.Count>0 && item.Move.All(key=>t.Steps.Any(c=>c.Kind=="move" &&
                        Library.Ignore.Equals(c.To,key) && c.After==item.Guards[Path.Combine(scan.Root,key)])))),
                    Ui.T("JSGME 仍有启用记录，先在原管理器核对，避免两边同时管理。"));
            if(owner!=null && owner.LegacyRecorded && item.Add.Count==0 && item.Move.Count>0)
                Assert(!spec.HasNative,Ui.T("前置由旧管理器接管，请先在原管理器核对。"));
            if(item.Add.Count!=0)item.State=InstallState.Available;
            else if(item.Move.Count!=0)item.State=InstallState.Disabled;
            else item.State=InstallState.Ready;
            if(item.Move.Count!=0)Assert(item.CanSwitch || item.Number==16,Ui.T("此组件需要按原包整组启用。"));
        }
        SetupItem Absent(string label,string problem)
        {
            SetupItem item;
            if(!unknown.TryGetValue(label,out item))
            {
                item=new SetupItem{Name=label,State=InstallState.Missing,Problem=problem};
                unknown.Add(label,item);
            }
            return item;
        }
        static string Bare(string name)
        {
            var id=Path.GetFileNameWithoutExtension(name);
            return id==""?name:id;
        }
        // Resolve a compiled declaration to a validated provider, not a path supplied by the consumer.
        // Known providers are authenticated by the exact installed SMX digest. Third-party
        // pairs require the provider to import RegPluginLibrary AND contain the requested ID.
        SetupItem Provider(SetupItem consumer,SmxNeed dep)
        {
            string id=dep.LibraryName;
            if(!dep.Extension)
            {
                if(consumer.Code.Any(p=>Library.Ignore.Equals(Path.GetFileName(p.Key),dep.File) && p.Value.Registers(id)))return consumer;
                var specs=Packages.Values.Where(x=>x.Spec.Modules.Any(k=>Library.Ignore.Equals(Path.GetFileName(k),dep.File))).ToArray();
                var declared=Packages.Values.Where(x=>!x.Platform && x.State!=InstallState.Missing &&
                    x.Code.Values.Any(m=>m.Registers(id))).ToArray();
                if(specs.Length==0 && declared.Length==1)specs=declared;
                if(specs.Length==1)
                {
                    var node=specs[0];
                    if(node.Platform)return BuiltIn(consumer,dep);
                    if(node.State!=InstallState.Missing)
                    {
                        if(node.State!=InstallState.Conflict && id!="" && !node.Code.Values.Any(c=>c.Registers(id)))
                            return Absent(dep.File,Ui.T("库声明与实际提供的接口不匹配，请核对版本。"));
                        if(node.Owner==null && node.Code.Count==1)
                        {
                            Module mounted;SetupItem recorded;
                            if(modules.TryGetValue(node.Code.Keys.Single(),out mounted) && Index.TryGetValue(mounted.Row,out recorded))return recorded;
                        }
                        return node;
                    }
                }
                var providers=Index.Values.Where(x=>x!=consumer && x.External && x.Code.Values.Any(m=>m.Registers(id))).Distinct().ToArray();
                if(providers.Length==1)return providers[0];
                if(providers.Length>1)return Absent(dep.File,Ui.T("有多个文件声明了同一个库，请只保留一份。"));
                if(specs.Length==1)return specs[0];
                if(specs.Length>1)return specs.Count(x=>x.Active)==1?specs.First(x=>x.Active):Absent(dep.File,Ui.T("存在多种可选版本，请先单独选装其中一个。"));
                return Absent(dep.File,Ui.T("未找到能提供此库的插件，请导入作者指定的 SMX。"));
            }
            if(Library.Ignore.Equals(dep.File,"sourcescramble.ext"))return Packages[16];
            return BuiltIn(consumer,dep);
        }
        SetupItem BuiltIn(SetupItem consumer,SmxNeed dep)
        {
            string key=Base.Spec.Files.Keys.FirstOrDefault(k=>dep.Extension?
                Library.Ignore.Equals(k,Ext+dep.File+".dll") || Library.Ignore.Equals(k,Ext+dep.File+".2.l4d2.dll"):
                Library.Ignore.Equals(k,PluginDir+dep.File));
            if(key==null)return Absent(dep.File,Ui.T("内置平台不含这项扩展或默认将其停用，需按作者说明核对。"));
            if(Base.Active)
            {
                try
                {
                    var current=Check(consumer,Location(scan.Root,key));
                    // Only the stock menu/communication providers can be reactivated
                    // here. Never switch admin databases or other platform modules.
                    if(current=="-" && (key==PluginDir+"adminmenu.smx" || key==PluginDir+"basecomm.smx"))
                    {
                        string off=Alternate(key);
                        Module m;
                        if(modules.TryGetValue(off,out m) && m.Hash==Base.Spec.Files[key] && m.Code!=null && m.Code.Registers(dep.LibraryName))
                        {
                            SetupItem saved;
                            if(!builtins.TryGetValue(key,out saved))
                            {
                                saved=new SetupItem{Name=Path.GetFileName(key)+Ui.T("  ·  平台组件"),State=InstallState.Disabled};
                                builtins.Add(key,saved);
                                saved.Move.Add(off);
                                saved.Guards[Path.Combine(scan.Root,key)]="-";
                                saved.Guards[m.Row.Path]=m.Hash;
                                saved.Code.Add(off,m.Code);
                                References(saved);
                            }
                            return saved;
                        }
                    }
                    if(current!=Base.Spec.Files[key])
                        return Absent(dep.File,Ui.T("平台组件缺失、已停用或版本不同，请核对 ")+Path.GetFileName(key));
                    if(IsModule(key) && Check(consumer,Path.Combine(scan.Root,Alternate(key)))!="-")
                        return Absent(dep.File,Ui.T("停用目录中有同名平台组件，请核对。"));
                }
                catch(Exception ex) when(!(ex is OperationCanceledException)){return Absent(dep.File,Library.Clean(ex.Message,150));}
            }
            return Base;
        }
        void References(SetupItem item)
        {
            item.Link(Base,"MetaMod + SourceMod");
            var components=new HashSet<string>(Library.Ignore);
            if(item.Spec!=null && item.Spec.Files.Keys.Any(k=>k.StartsWith(Sm+@"configs\sourcescramble\",StringComparison.OrdinalIgnoreCase)))
                item.Link(Packages[16],Ui.T("SourceScramble 补丁配置"));
            foreach(var pair in item.Code)
            {
                var info=pair.Value;
                foreach(var dep in info.Needs)
                {
                    var provider=Provider(item,dep);
                    if(provider==Base){if(dep.Required)components.Add(Bare(dep.File));continue;}
                    string proof=Ui.T(dep.Signal);
                    if(!dep.Extension && dep.Signal=="库声明")
                    {
                        var symbol=info.Natives.Where(Exports(provider).Contains)
                            .OrderBy(n=>n.Length).ThenBy(n=>n,StringComparer.Ordinal).FirstOrDefault();
                        if(symbol!=null)proof=Ui.T("接口 ")+symbol;
                    }
                    var actual=provider.Code.Count==1 && !dep.Extension?Path.GetFileName(provider.Code.Keys.Single()):dep.File;
                    item.Link(provider,proof+" · "+actual,!dep.Required);
                }
                // Some plugins import a native directly and deliberately do not include
                // SharedPlugin. In the audited .sp files these are marked optional.
                if(info.Natives.Contains("GetWitchNumber") && info.Natives.Contains("LibraryExists") &&
                    info.Symbols.Contains("l4d2_GetWitchNumber"))
                    item.Link(Packages[103],Ui.T("接口 GetWitchNumber · 脚本按需调用"),true);
                if(info.Natives.Contains("MC_SetNextMap") && info.Natives.Contains("MarkNativeAsOptional") &&
                    info.Symbols.Contains("MC_SetNextMap"))
                    item.Link(Packages[61],Ui.T("接口 MC_SetNextMap · 脚本按需调用"),true);
                if(info.Natives.Contains("FindConVar") && info.Symbols.Contains("sv_maxplayers"))
                    item.Link(Packages[30],Ui.T("访问 sv_maxplayers，需按服务器环境核对"),true);
            }
            if(components.Count!=0)item.Direct.First(x=>x.Item==Base).Reason=Ui.T("内置 ")+string.Join(Ui.T("、"),components.OrderBy(x=>x));
            int other=item.Number==38?39:item.Number==39?38:item.Number==71?72:item.Number==72?71:0;
            if(other>0)
            {
                var alt=Packages[other];
                if(alt.Present)item.Reject(Ui.T("已安装互斥版本 ")+alt.Name+Ui.T("，请先卸载该版本。"));
                else if(item.Number==38 || item.Number==39)
                    foreach(string key in alt.Spec.Modules.SelectMany(k=>new[]{k,Alternate(k)}))
                        if(Check(item,Path.Combine(scan.Root,key))!="-")item.Reject(Ui.T("已发现另一种动态大厅组件，请先核对。"));
            }
        }
        void Describe()
        {
            foreach(var item in Items)
            {
                var owner=item.Owner;
                if(!item.External && item.Spec!=null && !owner.Catalogued && item.State!=InstallState.Conflict)
                {
                    owner.Title=item.Name;owner.Original=owner.Id;
                    owner.Origin=Ui.T("已按包内文件清单及 SHA-256 识别改名目录。");
                }
                string why=item.Block;
                string action=item.CanInstall?item.Active?"补齐前置":item.State==InstallState.Disabled?"恢复插件":"安装并启用":"";
                if(item.External)
                {
                    if(item.State==InstallState.Disabled)action=item.CanInstall?"启用插件":"";
                    if(item.Active)action="停用插件";
                }
                if(item.Active && !item.External && item.CanSwitch && SmxImports.HasShelf(scan.Root) && !item.CanInstall)action="停用插件";
                if(item.State==InstallState.Disabled && !item.CanSwitch && item.CanInstall)action="一起启用";
                if(item.Present && !item.External)
                {
                    owner.Deployed=true;
                    owner.Attention=item.Block!="";
                    owner.Status=item.Active?"已启用":"已停用";
                    if(!item.CanSwitch && why=="")why=item.Platform?Ui.T("基础平台已就绪。若由本工具安装，可在备份与撤销中回退。"):Ui.T("组件包含扩展或补丁，不能只移动 SMX。");
                }
                if(item.State==InstallState.Disabled && action=="")owner.SwitchState=false;
                owner.ActionName=action;
                owner.BlockReason=why;
                owner.Tags+=" "+string.Join(" ",item.Needs.Select(x=>x.Item.Title+" "+x.Reason));
                owner.Evidence+=Ui.T("\n前置检查   ")+item.Summary;
                if(item.Extra!="")owner.Evidence+="\n"+item.Extra;
                if(item.External)continue;
                foreach(var key in item.Code.Keys)
                {
                    Module module;
                    if(!item.Present || !modules.TryGetValue(key,out module))continue;
                    var row=module.Row;
                    if(row.ImportId!="")continue;
                    row.ActionName=action;row.BlockReason=why;row.Source="JSGME";
                    row.Description=owner.Description;row.Original=owner.Id;row.Attention=owner.Attention;
                    row.Evidence=Ui.T("已按 SMX 内容核对所属包「")+item.Title+Ui.T("」。\n前置检查   ")+item.Summary;
                    row.Tags+=" "+owner.Title;
                    scan.Matches[key]=new List<Entry>{owner};
                    scan.Items.Remove(row);Index[row]=item;
                }
            }
            foreach(var e in scan.Items.Where(x=>x.Source=="JSGME" && x.ActionName=="" && !Index.ContainsKey(x)))
            {
                if(e.LegacyPayload.Any(k=>Library.Ignore.Equals(k,Sm+@"configs\l4d2_admins_simple.cfg")))
                    e.BlockReason=Ui.T("包内附有管理员账号及权限设置，已保护。请先在管理员页核对自己的 Steam 身份。");
                if(e.LegacyPayload.Any(k=>Library.Ignore.Equals(k,PluginDir+"basebans.smx")) && e.Category!="平台")
                    e.BlockReason=Ui.T("此包替换内置封禁插件并带数据库，请先手动核对现有数据。");
            }
        }
        internal SetupItem Examine(string source)
        {
            Regular(source);PluginRules.Single(source);
            Assert(!source.StartsWith(scan.Root+"\\",StringComparison.OrdinalIgnoreCase),Ui.T("请从游戏目录外选择独立 SMX，已有文件请在列表中选择。"));
            string file=Path.GetFileName(source),key=PluginDir+file;
            Assert(SmxImports.PathAllowed(key),Ui.T("此名称受保护，或文件类型不受支持。"));
            byte[] image=Read(source,16777216);
            string digest=Hash(image);
            var info=SmxNeeds.Inspect(image);
            // Prefer the complete audited local package over installing a duplicate,
            // even if the picked file was renamed or is just one module of a bundle.
            var connected=Items.FirstOrDefault(i=>i.SourceFile!=""&&Library.Ignore.Equals(i.SourceFile,source));
            if(connected!=null)return connected;
            var same=Items.Where(i=>i.Spec!=null && i.Spec.Modules.Any(k=>i.Spec.Files[k]==digest)).ToArray();
            if(same.Length==1)return same[0];
            Assert(same.Length==0,Ui.T("本地有多个匹配版本，请从列表中手动选一个。"));
            Assert(!ByPath.ContainsKey(key) && !scan.Items.Any(x=>x.Source=="JSGME" && x.LegacyPayload.Any(k=>Library.Ignore.Equals(k,key))),
                Ui.T("本地已登记同名组件，内容不同。请核对原包版本。"));
            Assert(!modules.Values.Any(m=>Library.Ignore.Equals(m.Row.PathName,file) || m.Hash==digest),Ui.T("已存在同名或同内容的插件，请从列表中选择。"));
            var item=new SetupItem{SourceFile=source,Name=file,State=InstallState.Available,
                Owner=new Entry{Title=file,Description=Ui.T("独立插件 · 仅检查静态声明与已知接口，请确认来源可信。"),Id=key,Path=source,Source="外部文件"}};
            item.Code.Add(key,info);item.Guards[source]=digest;
            item.Guards[Path.Combine(scan.Root,key)]="-";
            item.Guards[Path.Combine(scan.Root,Off+file)]="-";
            References(item);item.Finish();return item;
        }
        internal ChangePlan Plan(SetupItem item,CancellationToken cancel)
        {
            Assert(item.SourceFile!="" || Items.Contains(item) && Index[item.Owner]==item,Ui.T("请重新选择本机插件。"));
            var plan=new ChangePlan(scan.Root,item.ButtonLabel+"    /    "+item.Title);
            plan.Bind(scan);Append(plan,new[]{item},new SetupItem[0],cancel);
            return plan;
        }
        internal bool Toggle(Entry entry,ChangePlan p,CancellationToken cancel)
        {
            SetupItem node;
            if(!Index.TryGetValue(entry,out node))return false;
            Assert(entry.ActionName!="" && entry.ActionName==node.Owner.ActionName,Ui.T("插件状态已变化。"));
            if(entry.ActionName=="停用插件")Append(p,new SetupItem[0],new[]{node},cancel);
            else Append(p,new[]{node},new SetupItem[0],cancel);
            return true;
        }
        internal void ValidateUse(IEnumerable<Entry> removing)
        {
            var nodes=removing.Where(Index.ContainsKey).Select(e=>Index[e]).Distinct().ToArray();
            CheckUsers(nodes);
        }
        void CheckUsers(SetupItem[] off)
        {
            if(off.Length==0)return;
            // A renamed standalone SMX can also match the digest of an absent library
            // package. Count the actual mounted file only once, using its current owner.
            var users=Index.Values.Distinct().Where(x=>x.Active && !off.Contains(x)).ToArray();
            foreach(var provider in off)
            {
                var live=users.Where(x=>x.Needs.Any(e=>!e.Optional && e.Item==provider)).Select(x=>x.Name).Distinct().ToList();
                Assert(live.Count==0,Ui.T("「")+provider.Title+Ui.T("」仍被 ")+string.Join(Ui.T("、"),live.Take(3))+Ui.T(" 使用，请先停用依赖它的插件，或将它们一起选中。"));
            }
        }
        internal void BindFiles(SetupItem node,ChangePlan p,CancellationToken cancel)
        {
            Assert(p.Root==scan.Root && p.LegacyHash==scan.LegacyStamp && Journal.HeadId(scan.Root)==(scan.Activity.FirstOrDefault()?.Id??""),Ui.T("安装环境已变化，请重新扫描。"));
            if(node.Owner!=null && node.External && node.Owner.ImportId!="")SmxImports.Validate(scan,node.Owner,p);
            foreach(var pair in node.Guards)
            {
                cancel.ThrowIfCancellationRequested();
                if(pair.Value!="-")PluginRules.Single(pair.Key);
                if(!p.Guards.ContainsKey(pair.Key))p.Require(pair.Key,cancel);
                Assert(p.Guards[pair.Key]==pair.Value,Ui.T("扫描后文件发生变化，请重新检查。")+Path.GetFileName(pair.Key));
            }
        }
        internal void Append(ChangePlan p,SetupItem[] on,SetupItem[] off,CancellationToken cancel)
        {
            p.Linked=true;CheckUsers(off);
            foreach(var item in on)
                Assert(item.CanInstall,item.Block==""?Ui.T("文件已经就绪，无需重复安装。"):item.Block);
            var order=on.SelectMany(n=>n.Order).Distinct().ToArray();
            Assert(!(order.Contains(Packages[38]) && order.Contains(Packages[39])) &&
                !(order.Contains(Packages[71]) && order.Contains(Packages[72])),Ui.T("不能同时安装两种互斥版本，请保留一种。"));
            Assert(!order.Intersect(off).Any(),Ui.T("同一批次要求启用和停用同一个前置，请调整选择。"));
            if(order.Any(n=>n.Add.Count>0 && n.Owner?.OutsideLibrary==true))p.Note(Ui.T("外部插件库    ")+scan.LibraryRequest+Ui.T("\n只复制本次选用的文件，保留外部原件。"));
            if(off.Length>0)p.Note(Ui.T("仅移到停用目录，保留配置和其他配套文件。"));
            foreach(var node in off)
            {
                Assert(node.Active && node.CanSwitch && node.Owner.ActionName=="停用插件",Ui.T("当前插件不可停用。"));
                BindFiles(node,p,cancel);
                foreach(var key in node.Code.Keys)
                {
                    p.Move(key,Alternate(key));
                    Assert(p.Changes.Last().Before==node.Guards[Path.Combine(scan.Root,key)],Ui.T("插件已变化。"));
                }
                p.Packages.Add(Ui.T("停用    ")+node.Title);
            }
            foreach(var node in order)
            {
                BindFiles(node,p,cancel);
                if(node.Active){p.Packages.Add(Ui.T("保留    ")+node.Title+Ui.T("    ·    已就绪"));continue;}
                Assert(node.Pending,Ui.T("前置不完整，已停止。"));
                if(node.SourceFile!="")
                {
                    string hash=node.Guards[node.SourceFile];
                    string origin=node.Owner?.OutsideLibrary==true && scan.Staging!=null
                        ?scan.LibraryRequest+"    /    "+scan.Staging.ModuleMember(node.Owner.Id)
                        :node.SourceFile;
                    p.LoadPlugin(node.SourceFile,hash,origin);
                    p.Packages.Add(Ui.T("安装    ")+node.Title+Ui.T("    ·    独立 SMX"));
                    p.Note(Ui.T("来源   ")+origin+"\nSHA-256   "+hash+Ui.T("\n仅安装此文件及已识别的必需前置。额外配置、动态依赖和游戏版本仍需核对作者说明。"));
                }
                if(node.Add.Count>0)
                {
                    foreach(var key in node.Add.OrderBy(k=>Native(k)?2:IsModule(k)?1:0))
                        p.Deploy(node.Spec,node.Owner.Path,key,cancel);
                    p.Packages.Add(Ui.T("安装    ")+node.Title+"    ·    "+node.Add.Count+Ui.T(" 个文件"));
                    if(node.Kept.Count>0)p.Note(Ui.T("保留已有配置    ")+string.Join(Ui.T("、"),node.Kept.Select(Path.GetFileName)));
                }
                if(node.Move.Count>0)
                {
                    foreach(var key in node.Move)
                    {
                        p.Move(key,Alternate(key));
                        Assert(p.Changes.Last().Before==node.Guards[Path.Combine(scan.Root,key)],Ui.T("停用插件在预览期间发生变化。"));
                    }
                    p.Packages.Add(Ui.T("启用    ")+node.Title+Ui.T("    ·    从停用目录移回"));
                }
            }
            if(order.Any(n=>n.Add.Any(Native)))
                p.Note(Ui.T("含本机 DLL 和加载配置。仅在信任来源时确认。不会运行插件、下载文件或更改 Steam 启动选项。"));
            if(on.Any(n=>n.Needs.Any(x=>x.Optional)))
                p.Note(Ui.T("可选项保持原状。已就绪表示磁盘文件通过核对，游戏内加载仍需单独确认。"));
            if(p.Deploying)
            {
                // Publish loader entry points last, after binaries, dependencies and plugin files.
                var loaders=p.Changes.Where(x=>x.Kind=="bundle" && x.To.EndsWith(".vdf",StringComparison.OrdinalIgnoreCase))
                    .OrderBy(c=>c.To==AddonsDir+"metamod.vdf"?1:0).ToArray();
                foreach(var change in loaders){p.Changes.Remove(change);p.Changes.Add(change);}
                p.PrepareFolders();
            }
            p.Note(Ui.T("按清单操作    ")+p.Changes.Count+Ui.T(" 个文件")+(p.NewFolders.Count>0?Ui.T("  ·  新建 ")+p.NewFolders.Count+Ui.T(" 个目录"):"")+
                "\n"+string.Join("\n",p.Packages));
            Assert(p.Changes.Count>0,Ui.T("没有需要写入的文件。"));
        }
    }
}
