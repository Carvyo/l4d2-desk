using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    internal static class BatchChanges
    {
        internal static bool DependencyOnly(Entry e)=>e.DependencyBlocked && (e.WorkshopId==Support || e.WorkshopId==Skin);
        internal const string Support="3638290061", Skin="3638345557";

        internal static Dictionary<string,bool> Capture(ScanResult scan)=>scan.Switches.ToDictionary(x=>x.Key,x=>x.Value.SwitchState.Value,Library.Ignore);
        internal static bool Result(Entry e, IDictionary<string,bool> desired)
        {
            bool on;
            return e!=null && (desired.TryGetValue(e.SwitchKey,out on) ? on : e.Enabled!=false);
        }
        static void Need(ScanResult scan, Entry e, ChangePlan p, Dictionary<string,bool> states,CancellationToken token)
        {
            Assert(e.Status!="索引待核对",Ui.T("包索引异常，无法安全切换。"));
            bool on;
            Assert(e.Enabled.HasValue && states.TryGetValue(e.AddonKey,out on) && on==e.Enabled.Value,Ui.T("模组状态无法确认，请重新扫描。"));
            Assert(Library.Ignore.Equals(e.Path, Path.Combine(scan.Root,AddonsDir+e.AddonKey.Replace('/','\\'))) && Stamp(e.Path)==e.Stamp,
                Ui.T("文件在扫描后发生变化，请重新扫描。"));
            p.Require(e.Path,token);
            if(e.PackInfo?.SeparateVolumes==true)
            {
                Assert(e.PackInfo.VolumeStamps.Count==e.PackInfo.Volumes.Count,Ui.T("分卷缺失或不完整。"));
                foreach(var volume in e.PackInfo.VolumeStamps)
                {
                    Assert(!states.ContainsKey(Path.GetFileName(volume.Key)),Ui.T("无法确认分卷归属。")+Path.GetFileName(volume.Key));
                    Assert(Stamp(volume.Key)==volume.Value,Ui.T("分卷已发生变化，请重新扫描。"));
                    p.Require(volume.Key,token);
                }
            }
            else Vpk.CheckIndependent(e.Path,token,p);
            if(e.ImportId!="")
            {
                var receipt=Journal.History(scan.Root).Single(x=>x.Id==e.ImportId && !x.Pending);
                Assert(receipt.Steps.Any(c=>c.Kind=="add" && Library.Ignore.Equals(c.To,AddonsDir+e.AddonKey) && c.After==p.Guards[e.Path]),Ui.T("导入文件已被修改。"));
                if(e.PackInfo?.SeparateVolumes==true)
                    foreach(string part in e.PackInfo.VolumeStamps.Keys)
                        Assert(receipt.Steps.Any(c=>c.Kind=="add"&&Library.Ignore.Equals(c.To,AddonsDir+Path.GetFileName(part))&&c.After==p.Guards[part]),
                            Ui.T("导入文件已被修改。"));
            }
        }
        internal static ChangePlan Withdraw(ScanResult scan, IEnumerable<Entry> selected, CancellationToken token)
        {
            var rows=selected.Distinct().ToArray();
            Assert(rows.Length>0 && rows.Length<=24,Ui.T("一次请选择 1 至 24 个由本程序导入的文件。"));
            scan.Setup?.ValidateUse(rows);
            CampaignSet.CheckRemoval(rows);
            var p=new ChangePlan(scan.Root,Ui.T("移出手动导入的内容   ·   ")+rows.Length+Ui.T(" 项"));p.Bind(scan);
            var active=Journal.History(scan.Root);
            var mods=rows.Where(x=>!x.Module).ToArray();
            Dictionary<string,bool> states=null;
            p.Note(Ui.T("先备份游戏内的副本。移出 VPK 时会撤去对应的本地清单项。保留导入来源和工坊内容，可从最近的备份撤销。"));
            if(mods.Length>0)
            {
                var original=ContentActions.ChecklistBytes(scan);
                states=AddonListEditor.Read(original);
                p.List(original,AddonListEditor.Without(original,mods.Select(x=>x.AddonKey)));
            }
            foreach(var e in rows)
            {
                token.ThrowIfCancellationRequested();
                if(e.Module)
                {
                    SmxImports.Validate(scan,e,p);
                    p.Withdraw(e.Id,e.Stamp,e.ImportId);
                    continue;
                }
                Assert(scan.Items.Contains(e) && e.ImportId!="" && e.Source=="手动导入" && e.Switchable && !e.AddonKey.Contains("/"),Ui.T("只能移出本程序导入且指纹和清单均可核验的本地 VPK。"));
                Need(scan,e,p,states,token);
                string dest=AddonsDir+e.AddonKey,hash=p.Guards[e.Path];
                Assert(Journal.Authorizes(active,e.ImportId,dest,hash),Ui.T("导入记录已失效，请重新扫描。"));
                p.Withdraw(dest,hash,e.ImportId);
                if(e.PackInfo?.SeparateVolumes==true)
                    foreach(string part in e.PackInfo.VolumeStamps.Keys)
                    {
                        string key=AddonsDir+Path.GetFileName(part);
                        Assert(Journal.Authorizes(active,e.ImportId,key,p.Guards[part]),Ui.T("导入记录已失效，请重新扫描。"));
                        p.Withdraw(key,p.Guards[part],e.ImportId);
                    }
            }
            p.Note(Ui.T("备份所需空间约 ")+DeskIndex.Size(p.Changes.Sum(x=>x.Size))+Ui.T("，不含历史备份。"));
            return p;
        }
        internal static ChangePlan EnableCampaign(ScanResult scan,CampaignSet set,CancellationToken token)
        {
            Assert(set!=null&&set.CanActivate&&set.Files.All(e=>scan.Items.Contains(e)&&e.CampaignSet==set),
                Ui.T("请先补齐地图分包，并核对每个文件的开关权限。"));
            return Build(scan,set.Files.Where(e=>e.Enabled==false).ToDictionary(e=>e.SwitchKey,e=>true,Library.Ignore),
                Ui.T("预览启用整套战役 · ")+set.Name,token);
        }
        internal static ChangePlan Build(ScanResult scan, IDictionary<string,bool> switches, string title, CancellationToken token, IDictionary<string,string> parameters=null)
        {
            var desired=new Dictionary<string,bool>(switches,Library.Ignore);
            var p=new ChangePlan(scan.Root,title);p.Bind(scan);
            var actual=new List<Entry>();
            var unknown=desired.Keys.Where(s=>!scan.Switches.ContainsKey(s)).ToList();
            if(unknown.Count>0)p.Note(unknown.Count+Ui.T(" 项缺失或受保护，保持不变。\n")+string.Join("\n",unknown.Take(20).Select(k=>Library.Clean(k,120))));
            foreach(var row in scan.Switches)
            {
                bool wanted;
                if(!desired.TryGetValue(row.Key,out wanted) || wanted==row.Value.SwitchState)continue;
                var entry=row.Value;
                Assert(row.Key==entry.SwitchKey && scan.Items.Contains(entry) && entry.SwitchState.HasValue,Ui.T("原扫描结果已失效。"));
                actual.Add(entry);
            }
            Assert(actual.Count>0 || (parameters!=null && parameters.Count>0),Ui.T("可切换项目的状态已一致，无需写入。"));
            p.Note(Ui.T("启用 ")+actual.Count(x=>desired[x.SwitchKey])+Ui.T(" 项    /    停用 ")+actual.Count(x=>!desired[x.SwitchKey])+Ui.T(" 项"));
            var vpk=actual.Where(x=>x.AddonKey!="").ToArray();
            if(vpk.Length>0)
            {
                byte[] before=ContentActions.ChecklistBytes(scan);
                var states=AddonListEditor.Read(before);
                var changes=new Dictionary<string,bool>(Library.Ignore);
                CampaignSet.CheckChanges(vpk,desired);
                foreach(var group in vpk.Where(x=>x.CampaignSet!=null).Select(x=>x.CampaignSet).Distinct())
                {
                    p.Note(group.Name+"   ·   "+group.Summary);
                    // Verify unchanged companions too when this operation relies on them.
                    foreach(var other in group.Files.Where(x=>!vpk.Contains(x)&&x.Enabled.HasValue))
                    {
                        token.ThrowIfCancellationRequested();
                        Need(scan,other,p,states,token);
                    }
                }
                if(vpk.Any(x=>x.WorkshopId==Skin || x.WorkshopId==Support))
                {
                    var baseMod=scan.Items.SingleOrDefault(x=>x.WorkshopId==Support);
                    var child=scan.Items.SingleOrDefault(x=>x.WorkshopId==Skin);
                    if(Result(child,desired) && (vpk.Contains(child) || !Result(baseMod,desired)))
                    {
                        Assert(baseMod!=null && Result(baseMod,desired) && baseMod.Enabled.HasValue && baseMod.Switchable,
                            Ui.T("Bill 外观需要共享资源。请把两者一起启用，或先停用外观。"));
                        if(!vpk.Contains(baseMod))Need(scan,baseMod,p,states,token);
                    }
                    if(baseMod!=null && !Result(baseMod,desired))
                        Assert(!states.Any(k=>k.Value && Library.Ignore.Equals(k.Key,"workshop/"+Skin+".vpk") && child==null),
                            Ui.T("清单中仍有依赖此资源的外观，文件暂时缺失。请先核对。"));
                }
                foreach(var e in vpk)
                {
                    token.ThrowIfCancellationRequested();
                    Assert((e.ActionName!="" || DependencyOnly(e)) && e.SwitchKey=="v:"+e.AddonKey && e.Enabled==e.SwitchState,Ui.T("条目不允许切换。"));
                    Need(scan,e,p,states,token);
                    bool on=desired[e.SwitchKey];
                    changes.Add(e.AddonKey,on);
                    p.Note((on?Ui.T("启用    "):Ui.T("停用    "))+e.DisplayName+"   ·   "+e.AddonKey);
                }
                p.List(before,AddonListEditor.Set(before,changes,false));
                p.Note(Ui.T("一次更新附加内容清单，保留 VPK 和 Steam 订阅。Steam 或游戏可能重新生成清单。"));
                var conflict=scan.Findings.Where(x=>x.Other!=null && x.Subject!=null && x.Group==Ui.T("资源重叠") &&
                    (vpk.Contains(x.Subject)||vpk.Contains(x.Other)) && Result(x.Subject,desired) && Result(x.Other,desired)).ToArray();
                if(conflict.Length>0)p.Note(Ui.T("操作后有 ")+conflict.Length+Ui.T(" 对资源可能互相覆盖。请在检查中心核对。\n")+
                    string.Join("\n",conflict.Take(12).Select(x=>x.Title)));
            }
            var plugins=actual.Where(x=>x.AddonKey=="").ToList();
            if(plugins.Count!=0)
            {
                p.Note(Ui.T("将整组切换列出的 SMX。保留配置与旧管理器索引，回到 JSGME 前请按顺序撤销。请只启用来源可信的插件。"));
                if(scan.Setup!=null)
                {
                    var linked=plugins.Where(e=>scan.Setup.Index.ContainsKey(e)).ToArray();
                    if(linked.Length>0)
                    {
                        scan.Setup.Append(p,linked.Where(x=>desired[x.SwitchKey]).Select(x=>scan.Setup.Index[x]).Distinct().ToArray(),
                            linked.Where(x=>!desired[x.SwitchKey]).Select(x=>scan.Setup.Index[x]).Distinct().ToArray(),token);
                        plugins.RemoveAll(x=>linked.Contains(x));
                    }
                }
                foreach(var plugin in plugins)
                {
                    token.ThrowIfCancellationRequested();
                    if(plugin.Module)
                    {
                        SmxImports.Plan(scan,plugin,p);
                        continue;
                    }
                    Assert(plugin.SwitchKey=="p:"+plugin.Id && plugin.ActionName==(desired[plugin.SwitchKey]?"恢复插件":"停用插件"),
                        Ui.T("插件记录与请求的开关不一致。"));
                    PluginRules.Plan(scan,plugin,p);
                }
            }
            if(parameters!=null && parameters.Count>0)ConfigFile.Append(scan,p,parameters,token);
            Assert(p.Changes.Count>0,Ui.T("预设与当前状态相同，无需写入。"));
            Assert(p.Changes.Count<=(p.Deploying?2048:128),Ui.T("变更超过单批上限，请减少选择。"));
            return p;
        }
    }
}
