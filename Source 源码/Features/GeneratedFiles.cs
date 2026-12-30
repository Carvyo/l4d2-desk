using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal sealed partial class ScanResult
    {
        internal GeneratedFiles Outputs;
    }

    internal sealed partial class PluginSetup
    {
        internal static IEnumerable<OutputModule> OutputModules(ScanResult scan,CancellationToken token)
        {
            // Installed SMX files remain inspectable even if a broken legacy index disables setup.
            foreach(var entry in scan.PluginFiles)
            {
                token.ThrowIfCancellationRequested();
                Module module;
                if(scan.Setup==null || !scan.Setup.modules.TryGetValue(entry.Id,out module))module=ReadInstalled(entry);
                if(module.Code==null || module.Hash=="")continue;
                var result=OutputModule.Create(module.Row.PathName,module.Hash,module.Code);
                result.Installed=true;
                result.Active=!module.Row.Id.StartsWith(PluginCatalog.Off,StringComparison.OrdinalIgnoreCase);
                result.Entry=module.Row;
                yield return result;
            }
        }
    }

    internal sealed class OutputModule
    {
        internal readonly string FileName,Digest;
        internal bool Installed,Active,Archived,Unclear;
        internal Entry Entry;
        internal readonly List<OutputHint> Hints=new List<OutputHint>();
        static readonly Dictionary<string,PluginSpec[]> Packages=PluginCatalog.All.SelectMany(p=>p.Modules.Select(k=>new {Hash=p.Files[k],Package=p}))
            .GroupBy(x=>x.Hash).ToDictionary(g=>g.Key,g=>g.Select(x=>x.Package).Distinct().ToArray());
        internal readonly PluginSpec[] Owners;
        internal OutputModule(string fileName,string hash)
        {
            FileName=fileName;Digest=hash;
            PluginSpec[] found;
            Owners=Packages.TryGetValue(hash,out found)?found:new PluginSpec[0];
        }
        internal string Id=>Digest+"/"+FileName;
        internal string Title=>Owners.Length==0 || Owners[0].Platform?FileName:Owners[0].Title;
        internal string Status=>Installed?Active?Ui.T("在启用目录"):Ui.T("已停用"):Unclear?Ui.T("同名插件待核对"):Archived?Ui.T("已移除"):Ui.T("未安装");
        internal string Label=>Title+(Title==FileName?"":"  ·  "+FileName);
        internal static OutputModule Create(string name,string hash,SmxInfo info)
        {
            var result=new OutputModule(name,hash);
            foreach(var hint in info.Outputs)
            {
                var key=hint.Key.Replace("{module}",Path.GetFileNameWithoutExtension(name));
                if(OutputHint.Valid(key))result.Hints.Add(new OutputHint(key,hint.Method));
            }
            // The exact reviewed map vote version builds translation paths through a
            // helper taking a language code. Never generalize these hints by file name.
            if(result.Owners.Any(p=>p.Number==60) && info.Natives.Contains("KeyValues.ExportToFile"))
            {
                foreach(string leaf in new[]{"missions.phrases.txt","chapters.phrases.txt"})
                    if(info.Symbols.Contains(leaf))
                    {
                        result.Hints.Add(new OutputHint(PluginCatalog.Sm+@"translations\"+leaf,"BuildPhrasePath + KeyValues.ExportToFile"));
                        result.Hints.Add(new OutputHint(PluginCatalog.Sm+@"translations\*\"+leaf,"BuildPhrasePath + KeyValues.ExportToFile"));
                    }
            }
            foreach(var hint in result.Hints.Where(h=>h.Key.EndsWith(".sq3",StringComparison.OrdinalIgnoreCase)).ToArray())
                foreach(string ext in new[]{"-journal","-shm","-wal"})
                    if(result.Hints.Count<96 && OutputHint.Valid(hint.Key+ext))result.Hints.Add(new OutputHint(hint.Key+ext,"SQLite 辅助文件"));
            return result;
        }
    }

    internal sealed class GeneratedFile
    {
        internal string Relative,Kind="",Evidence="",Status="",Warning="",Category="",InstallName="";
        internal bool New,Changed,Shared,Removed,Packaged,Protected,Pattern;
        internal OutputStamp Stamp;
        internal readonly List<OutputModule> Sources=new List<OutputModule>();
        internal readonly HashSet<int> Packages=new HashSet<int>();
        internal readonly HashSet<string> Methods=new HashSet<string>(StringComparer.Ordinal);
        internal bool Present=>Stamp!=null;
        internal bool Unassigned=>Sources.Count==0 && !Packaged;
        internal bool Related(string id,int number)=>number!=0?Packages.Contains(number):Sources.Any(s=>Library.Ignore.Equals(s.Id,id));
        public string Name=>Relative.Substring(Relative.LastIndexOf('\\')+1);
        public string Location=>Relative.Substring(0,Relative.LastIndexOf('\\'));
        public string PathText=>Relative;
        public string FileType=>Kind;
        public string State=>Status;
        public string Folder=>Location.StartsWith(PluginCatalog.Sm,StringComparison.OrdinalIgnoreCase)?
            Location.Substring(PluginCatalog.Sm.Length):Location.StartsWith(@"left4dead2\",StringComparison.OrdinalIgnoreCase)?
            Location.Substring(@"left4dead2\".Length):Location;
        public string Subtitle=>Unassigned?Location:Folder+"   ·   "+Origin;
        public string Badge=>Removed?Ui.T("插件已移除"):Status;
        public string Origin=>Sources.Count==0?Packaged?InstallName:Ui.T("尚未确定"):Sources[0].Title+(Sources.Count>1?Ui.T(" 等 ")+Sources.Count+Ui.T(" 个"):"");
        public string Size=>Stamp==null?"—":DeskIndex.Size(Stamp.Size);
        public string Modified=>Stamp==null?"—":new DateTime(Stamp.Time,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        public string Tone=>Removed?"removed":New?"new":Changed?"changed":!Present?"pending":"default";
        public string Flag=>Removed?Ui.T("插件已移除"):Shared?Ui.T("可能共用"):Protected?Ui.T("谨慎处理"):"";
        public string Tip=>Relative+"\n"+Origin+"  ·  "+State;
        internal string SearchText;
        internal void Describe(OutputRecord record)
        {
            bool database=Relative.IndexOf(@"\data\sqlite\",StringComparison.OrdinalIgnoreCase)>=0 ||
                new[]{".db",".db3",".sq3",".sqlite",".sqlite3"}.Contains(Path.GetExtension(Name),Library.Ignore);
            bool log=Relative.IndexOf(@"\logs\",StringComparison.OrdinalIgnoreCase)>=0 || Name.EndsWith(".log",StringComparison.OrdinalIgnoreCase);
            bool admin=Name.StartsWith("admin",StringComparison.OrdinalIgnoreCase) || Name.StartsWith("banned",StringComparison.OrdinalIgnoreCase) ||
                new[]{"databases.cfg","server.cfg","autoexec.cfg","config.cfg","core.cfg","plugin_settings.cfg"}.Contains(Name,Library.Ignore);
            bool local=Name.StartsWith("sourcemod-local.sq3",StringComparison.OrdinalIgnoreCase) ||
                Name.StartsWith("clientprefs-sqlite.sq3",StringComparison.OrdinalIgnoreCase);
            Kind=database?Ui.T("数据库"):log?Ui.T("日志"):Relative.IndexOf(@"\translations\",StringComparison.OrdinalIgnoreCase)>=0?Ui.T("翻译"):
                Relative.IndexOf(@"\gamedata\",StringComparison.OrdinalIgnoreCase)>=0?Ui.T("游戏数据"):
                Name.EndsWith(".cfg",StringComparison.OrdinalIgnoreCase) || Relative.IndexOf(@"\configs\",StringComparison.OrdinalIgnoreCase)>=0?Ui.T("配置"):
                Name.EndsWith(".smx",StringComparison.OrdinalIgnoreCase)?Ui.T("插件"):Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)?Ui.T("组件"):Ui.T("数据文件");
            Shared=local || Sources.Any(x=>x.Unclear) || Sources.Count>1 || Packages.Count>1 || database && Sources.Any(s=>s.Owners.Any(o=>o.Number==71 || o.Number==72));
            Protected=Shared || database || admin || log || Packaged;
            Removed=Present && !Packaged && !Unassigned && Sources.All(x=>x.Archived && !x.Installed && !x.Unclear);
            var baseline=record?.Baseline;OutputStamp previous=null;
            if(baseline!=null)
            {
                bool existed=baseline.Files.TryGetValue(Relative,out previous);
                New=Present && !Packaged && !existed;
                Changed=Present && existed && previous.Differs(Stamp);
            }
            Status=!Present?previous!=null?Ui.T("已不在"):Ui.T("未发现"):Packaged?Changed?Ui.T("随包有变化"):Ui.T("安装自带"):
                New?Ui.T("记录后新增"):Changed?Ui.T("已有变化"):baseline!=null?Ui.T("记录时已有"):Ui.T("已存在");
            Category=!Present?Ui.T("预期路径"):Packaged?Ui.T("安装文件"):Unassigned?Ui.T("未归属"):Ui.T("运行文件");
            string how=string.Join(Ui.T("、"),Methods.OrderBy(x=>x,StringComparer.Ordinal));
            if(Packaged)Evidence=Ui.T("管理器的安装记录包含这个文件。")+(how!=""?Ui.T("插件也有写入线索，可能在运行时更新。\n")+how:"");
            else if(Unassigned)Evidence=Ui.T("此文件在记录后出现变化，未匹配到已知写入路径。可能来自游戏、其他插件或手动操作。");
            else Evidence=(!Present?Ui.T("代码指向该路径，当前未找到对应文件。"):New?Ui.T("在记录后出现，路径与插件的写入调用一致。"):
                Changed?Ui.T("记录时就有此文件，之后大小或修改时间发生变化。"):Ui.T("路径与插件写入调用一致，无法确认最初由谁创建。"))+
                (Pattern?Ui.T("\n按动态路径规则匹配。"):"")+"\n"+how;
            if(Sources.Any(x=>x.Unclear))Evidence+=Ui.T("\n发现同名插件，但当前版本或内容无法与旧记录对应。请核对后再处理。");
            if(Present && !Packaged && !Unassigned && PluginCatalog.ByPath.ContainsKey(Relative))
                Evidence+=Ui.T("\n已知安装包也含此路径，请核实原件。");
            if(Removed)Warning=Ui.T("关联插件已从磁盘移除。");
            if(Shared)Warning+=Ui.T("可能由多个插件或版本共用。");
            if(!Present)Warning+=Pattern?Ui.T("这是动态路径。? 表示一位数字，* 表示可变部分。游戏结束后按 F5 核对实际位置。"):
                Ui.T("当前没有可定位的文件。是否生成还取决于插件设置、加载状态和触发条件。");
            else if(database)Warning+=Ui.T("数据库可能保存玩家进度，请先完整备份。");
            else if(admin)Warning+=Ui.T("可能包含权限或服务器设置，请保留。");
            else if(log)Warning+=Ui.T("日志可能包含玩家信息，本页不读取正文。");
            else if(Packaged)Warning+=Ui.T("请通过插件卸载或备份与撤销处理。");
            else if(Unassigned)Warning+=Ui.T("归属不明，先核对用途。");
            if(Warning=="")Warning=Ui.T("路径关联无法证明写入者。清理前请退出游戏并保留备份。");
            SearchText=string.Join(" ",new[]{Relative,Origin,Status,Kind,Flag,how,InstallName,string.Join(" ",Sources.Select(s=>s.Status)),string.Join(" ",Sources.Select(s=>s.Label))});
        }
    }

    internal sealed class GeneratedFiles
    {
        internal readonly List<GeneratedFile> Rows=new List<GeneratedFile>();
        internal readonly Dictionary<string,OutputModule> Modules=new Dictionary<string,OutputModule>(Library.Ignore);
        internal readonly Dictionary<Entry,OutputModule> ByEntry=new Dictionary<Entry,OutputModule>();
        internal readonly OutputInventory Disk;
        internal OutputRecord Record;
        internal string Warning="";
        readonly Dictionary<string,string[]> matches=new Dictionary<string,string[]>(Library.Ignore);
        int matchBudget=4000000,associationBudget=150000;
        internal bool HasBaseline=>Record?.Baseline!=null;
        internal string When=>HasBaseline?new DateTime(Record.Time,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm",CultureInfo.InvariantCulture):"";
        readonly Dictionary<string,GeneratedFile> files=new Dictionary<string,GeneratedFile>(Library.Ignore);
        GeneratedFiles(OutputInventory disk){Disk=disk;}
        GeneratedFile Get(string key)
        {
            GeneratedFile row;
            if(!files.TryGetValue(key,out row))
            {
                OutputStamp stamp;Disk.Files.TryGetValue(key,out stamp);
                files.Add(key,row=new GeneratedFile{Relative=key,Stamp=stamp});
            }
            return row;
        }
        void Claim(OutputModule module,OutputHint hint,string file)
        {
            var row=Get(file);
            if(!row.Sources.Contains(module))row.Sources.Add(module);
            foreach(var owner in module.Owners)row.Packages.Add(owner.Number);
            row.Pattern|=hint.Template;
            row.Methods.Add(Ui.T(hint.Method)+(hint.Template && file!=hint.Key?"  ·  "+hint.Key:""));
        }
        void Connect(OutputModule module,CancellationToken token)
        {
            foreach(var hint in module.Hints)
            {
                token.ThrowIfCancellationRequested();
                if(hint.Method=="SQLite 辅助文件" && !Disk.Files.ContainsKey(hint.Key))continue;
                if(!hint.Template){Claim(module,hint,hint.Key);continue;}
                string[] hits;
                if(!matches.TryGetValue(hint.Key,out hits))
                {
                    matchBudget-=Disk.Files.Count;
                    if(matchBudget<0){Warning=Ui.T("动态路径过多，只列出已核对的部分。");continue;}
                    var found=new List<string>();
                    foreach(string key in Disk.Files.Keys)
                    {
                        token.ThrowIfCancellationRequested();
                        if(hint.Matches(key))found.Add(key);
                    }
                    matches[hint.Key]=hits=found.ToArray();
                }
                associationBudget-=hits.Length;
                if(associationBudget<0){Warning=Ui.T("关联文件过多，只列出已核对的部分。");continue;}
                if(hits.Length==0)Claim(module,hint,hint.Key);
                foreach(string key in hits)Claim(module,hint,key);
            }
        }
        void ActiveSources(ScanResult scan,CancellationToken token)
        {
            foreach(var module in PluginSetup.OutputModules(scan,token))
            {
                ByEntry[module.Entry]=module;
                OutputModule other;
                if(Modules.TryGetValue(module.Id,out other))other.Active|=module.Active;
                else Modules.Add(module.Id,module);
            }
            if(Record!=null)
                foreach(var old in Record.Modules.Values)
                {
                    if(Modules.ContainsKey(old.Id) || Modules.Values.Any(m=>m.Digest==old.Digest && m.Installed))continue;
                    old.Unclear=scan.PluginFiles.Any(x=>Library.Ignore.Equals(x.PathName,old.FileName));
                    old.Archived=true;Modules.Add(old.Id,old);
                }
            foreach(var module in Modules.Values.OrderByDescending(m=>m.Active).ThenByDescending(m=>m.Installed))
                Connect(module,token);
        }
        void Receipts(ScanResult scan,CancellationToken token)
        {
            // Follow moves from the original receipt to the current active or disabled location.
            // A later uninstall consumes the old receipt, even when the path is later reused.
            var receipts=new Dictionary<string,Change>(Library.Ignore);
            foreach(var step in scan.Activity.Where(t=>!t.Pending).Reverse().SelectMany(t=>t.Steps))
            {
                token.ThrowIfCancellationRequested();
                if(step.Removing)receipts.Remove(step.To);
                else if(step.Kind=="move")
                {
                    Change previous;
                    receipts.Remove(step.To);
                    if(receipts.TryGetValue(step.From,out previous) && previous.After==step.After)receipts[step.To]=previous;
                    receipts.Remove(step.From);
                }
                else if(step.Kind=="bundle" || step.Import)receipts[step.To]=step;
            }
            var installed=ByEntry.ToDictionary(p=>p.Key.Id,p=>p.Value,Library.Ignore);
            foreach(var pair in receipts)
            {
                token.ThrowIfCancellationRequested();
                var key=pair.Key;var change=pair.Value;
                PluginSpec spec=null;
                if(change.Kind=="bundle" && (!PluginCatalog.ById.TryGetValue(change.Source,out spec) ||
                    !spec.Files.ContainsKey(change.To) || spec.Files[change.To]!=change.After))continue;
                OutputModule linked=null;
                if(PluginCatalog.IsModule(key) && (!installed.TryGetValue(key,out linked) || linked.Digest!=change.After))continue;
                OutputStamp stamp;
                if(!Disk.Files.TryGetValue(key,out stamp))
                {
                    try
                    {
                        var path=FileTree.Resolve(scan.Root,key);var info=new FileInfo(path);
                        if(!info.Exists)continue;
                        stamp=new OutputStamp{Size=info.Length,Time=info.LastWriteTimeUtc.Ticks};
                    }
                    catch(Exception error) when(OutputInventory.Expected(error)){continue;}
                }
                var row=Get(key);row.Packaged=true;row.Stamp=stamp;
                row.InstallName=spec==null?Path.GetFileName(key):spec.Title;
                if(spec!=null)row.Packages.Add(spec.Number);
                if(linked!=null)
                {
                    if(!row.Sources.Contains(linked))row.Sources.Add(linked);
                    foreach(var owner in linked.Owners)row.Packages.Add(owner.Number);
                }
            }
        }
        // Display only. Count matched files that are neither a planned deletion nor
        // an opt-in companion. Static hints never extend the scope of an uninstall.
        internal GeneratedFile[] RetainedFor(ChangePlan plan)
        {
            var removed=new HashSet<string>(plan.Changes.Where(c=>c.Removing).Select(c=>c.To),Library.Ignore);
            var ids=new HashSet<string>(ByEntry.Where(x=>removed.Contains(x.Key.Id)).Select(x=>x.Value.Id),Library.Ignore);
            if(ids.Count==0)return new GeneratedFile[0];
            removed.UnionWith(plan.Companions.Select(c=>c.Key));
            return Rows.Where(x=>x.Present && !removed.Contains(x.Relative) && x.Sources.Any(m=>ids.Contains(m.Id)))
                .OrderByDescending(x=>x.Shared).ThenBy(x=>x.Relative,Library.Ignore).ToArray();
        }
        internal static GeneratedFiles Build(ScanResult scan,CancellationToken token)
        {
            var view=new GeneratedFiles(OutputInventory.Collect(scan.Root,token));
            try{view.Record=OutputRecord.ReadFrom(scan.Root);}
            catch(Exception e) when(OutputInventory.Expected(e))
            {view.Warning=Ui.T("生成文件记录无法读取，已保留原件。仍可查看当前路径。");}
            if(view.Record!=null && view.Record.Reinstalled)view.Warning=Ui.T("游戏目录已重建，之前的记录未参与对比。");
            if(!view.Disk.Complete)view.Warning=Ui.T("部分位置无法核对。已跳过链接、无权访问或超出范围的文件，列表可能不完整。");
            view.ActiveSources(scan,token);
            view.Receipts(scan,token);
            if(view.HasBaseline)
                foreach(var pair in view.Disk.Files)
                {
                    OutputStamp prev;
                    if(!view.Record.Baseline.Files.TryGetValue(pair.Key,out prev) || prev.Differs(pair.Value))view.Get(pair.Key);
                }
            foreach(var row in view.files.Values)
            {
                token.ThrowIfCancellationRequested();
                row.Describe(view.Record);
                view.Rows.Add(row);
            }
            return view;
        }
    }
}
