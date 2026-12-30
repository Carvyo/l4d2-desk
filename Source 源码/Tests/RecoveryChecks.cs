#if VERIFICATION
using System;
using System.IO;
using System.Text;
using System.Linq;
using static L4D2Desk.SafeFiles;
namespace L4D2Desk
{
    internal static class RecoveryChecks
    {
        static readonly byte[] Original=Encoding.UTF8.GetBytes("persisted bytes before update");
        static readonly byte[] NewValue=Encoding.UTF8.GetBytes("changed content");
        static int count;
        static string run;
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("FAIL "+label);
            count++;Console.WriteLine("PASS "+label);
        }
        static void Reject(Action job,string label)
        {
            try { job(); }
            catch(Exception ex) when(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            { Check(true,label);return; }
            throw new Exception("not rejected "+label);
        }
        static void Write(string root,string rel,byte[] bytes)
        {
            string p=Path.Combine(root,rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,bytes);
        }
        static string Game(int length=0)
        {
            string root=Path.Combine(run,Guid.NewGuid().ToString("N").Substring(0,8));
            if(length>0)
            {
                Assert(root.Length<=length,"shorter verification directory required");
                root=root.PadRight(length,'x');
            }
            Directory.CreateDirectory(Path.Combine(root,AddonsDir));
            Write(root,"left4dead2.exe",new byte[0]);Write(root,@"left4dead2\gameinfo.txt",new byte[0]);
            Write(root,Checklist,Original);
            return root;
        }
        static ChangePlan Plan(string root)=>new ChangePlan(root,"test"){LegacyHash=Legacy(root,""),HistoryId=Journal.HeadId(root)};
        static Receipt Apply(string root,bool addition=false,bool admin=false)
        {
            var p=Plan(root);
            if(addition)p.Add(Path.Combine(run,"fixture.vpk"),AddonsDir+"new.vpk");
            else if(admin){Write(root,AdminList,Original);p.Admins(Original,NewValue);}
            else p.List(Original,NewValue);
            Journal.Apply(p);
            return Journal.History(root).Single();
        }
        static string Stage(string root,Receipt t)=>Path.Combine(Path.GetDirectoryName(t.Steps[0].Destination(root)),".desk-"+t.Id+"-0.tmp");
        static void Reverting(Receipt t)=>File.Move(Path.Combine(t.Folder,"done"),Path.Combine(t.Folder,"reverting"));
        static void LegacyRestore(bool admin)
        {
            var root=Game();var t=Apply(root,false,admin);Reverting(t);
            var path=Stage(root,t)+".undo";
            File.WriteAllBytes(path,Original.Take(4).ToArray());
            Journal.Undo(root,t.Id);
            Check(!File.Exists(path) && File.ReadAllBytes(t.Steps[0].Destination(root)).SequenceEqual(Original) && !Journal.History(root).Any(),
                "reverted old partial .undo, protected="+admin);
        }
        static void Withdrawn(bool changed)
        {
            var root=Game();var t=Apply(root,true);Reverting(t);
            var path=Stage(root,t)+".out";string dest=t.Steps[0].Destination(root);
            File.Copy(dest,Path.Combine(t.Folder,"0.withdrawn"));File.Move(dest,path);
            if(changed)
            {
                File.WriteAllBytes(path,NewValue);
                Reject(()=>Journal.Undo(root,t.Id),"modified .out refuses completion");
                Check(File.ReadAllBytes(path).SequenceEqual(NewValue) && Journal.History(root).Single().Pending,"foreign bytes preserved");
            }
            else
            {
                Journal.Undo(root,t.Id);
                Check(!File.Exists(dest) && !File.Exists(path) && !Journal.History(root).Any(),"clean .out on resumed undo");
            }
        }
        static void PrepareFailure()
        {
            var root=Game();var p=Plan(root);p.List(Original,NewValue);
            p.Changes[0].Source=new string('x',1048576);
            Reject(()=>Journal.Apply(p),"oversized manifest refused");
            Check(!Directory.EnumerateFiles(Journal.Store(root),"*.before",SearchOption.AllDirectories).Any() &&
                !Journal.History(root).Any() && File.ReadAllBytes(Path.Combine(root,Checklist)).SequenceEqual(Original),"failed preparation never leaks a payload");
        }
        static void Start()
        {
            run=AppDomain.CurrentDomain.BaseDirectory;
            Assert(run.StartsWith(Path.Combine(Environment.CurrentDirectory,"Scratch 临时")+"\\",StringComparison.OrdinalIgnoreCase) && Library.Plain(run),"scratch only");
            Write(run,"fixture.vpk",Verify.Bundle(1,true));
        }
        static void Interrupt(Action action,string point)
        {
            Journal.InterruptAt=(name,i)=>{if(name==point)throw new Journal.Interrupted();};
            try{action();throw new Exception("missed injection: "+point);}
            catch(Journal.Interrupted){Check(true,"interrupted at "+point);}
            finally{Journal.InterruptAt=null;}
        }
        static void Preparation()
        {
            var root=Game();var p=Plan(root);p.List(Original,NewValue);
            Journal.InterruptAt=(name,i)=>{throw new IOException("fixture");};
            try{Reject(()=>Journal.Apply(p),"ordinary preparation failure");}
            finally{Journal.InterruptAt=null;}
            Check(!Directory.EnumerateFileSystemEntries(Journal.Store(root)).Any(),"failed preparation reclaimed immediately");
            Interrupt(()=>Journal.Apply(p),"backup");
            var t=Journal.History(root).Single();
            Check(t.Preparing && t.Pending && Hash(Path.Combine(root,Checklist))==Hash(Original),"preparing is visible and game is intact");
            Reject(()=>Journal.Apply(p),"no replay over incomplete preparation");
            Write(t.Folder,"foreign",NewValue);
            Reject(()=>Journal.Undo(root,t.Id),"unknown files block backup deletion");
            Check(File.Exists(Path.Combine(t.Folder,"000.before")),"check whole folder before removing backups");
            File.Delete(Path.Combine(t.Folder,"foreign"));
            File.Move(Path.Combine(t.Folder,"000.before"),Path.Combine(t.Folder,"000.before.part"));
            Journal.Undo(root,t.Id);
            Check(!Directory.Exists(t.Folder) && Journal.History(root).Count==0,"reclaim an interrupted private preparation");
            Interrupt(()=>Journal.Apply(p),"buffered");
            t=Journal.History(root).Single();
            var buffer=Path.Combine(t.Folder,"000.before.part");
            File.WriteAllBytes(buffer,new byte[]{45,101});
            Reject(()=>Journal.Undo(root,t.Id),"a foreign buffer blocks preparation cleanup");
            Check(File.Exists(buffer)&&Hash(Path.Combine(root,Checklist))==Hash(Original),"unrelated bytes and originals retained");
            File.WriteAllBytes(buffer,Original.Take(2).ToArray());
            Journal.Undo(root,t.Id);
            Check(!Directory.Exists(t.Folder),"a proven partial backup is reclaimable");
            Journal.Apply(p);Journal.Undo(root,Journal.HeadId(root));
            Check(Hash(Path.Combine(root,Checklist))==Hash(Original),"writes resume after clearing preparation");
        }
        static void LongGamePath(int length,bool reject=false)
        {
            var root=Game(length);var plan=Plan(root);
            string source=Path.Combine(run,"fixture.vpk"),target=Path.Combine(root,AddonsDir+"new.vpk"),list=Path.Combine(root,Checklist);
            plan.Add(source,AddonsDir+"new.vpk");plan.List(Original,NewValue);
            if(reject)
            {
                Reject(()=>Journal.Apply(plan),"too little room for undo staging, root length "+length);
                string store=Journal.Store(root);
                Check(!Directory.Exists(store)||!Directory.EnumerateFileSystemEntries(store).Any(),
                    "oversized path refused before creating any backup or receipt");
            }
            else
            {
                Journal.Apply(plan);
                var receipt=Journal.History(root).Single();
                Check(!receipt.Pending&&receipt.Steps.Count==2&&Hash(target)==Hash(source)&&Hash(list)==Hash(NewValue),
                    "VPK and checklist committed, root length "+length);
                Journal.UndoReviewed(root,receipt.Id,receipt.State);
            }
            Check(!Exists(target)&&Hash(list)==Hash(Original)&&Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==3&&
                !Journal.History(root).Any(),"original files and history intact, root length "+length);
        }
        static void DamagedHistory()
        {
            var root=Game();var earlier=Apply(root);
            var next=Plan(root);next.Add(Path.Combine(run,"fixture.vpk"),AddonsDir+"second.vpk");
            Journal.Apply(next);
            var latest=Journal.History(root).First();
            var file=Path.Combine(earlier.Folder,"done");
            var saved=File.ReadAllBytes(file);
            File.WriteAllBytes(file,new byte[]{1,2,3});
            Check(Journal.HeadId(root)==latest.Id,"the newest receipt remains readable when an older one is damaged");
            using(var scan=new ScanResult{Root=root})
            {
                DeskIndex.Finish(scan,System.Threading.CancellationToken.None);
                Check(!string.IsNullOrWhiteSpace(scan.LockReason)&&scan.Warnings.Count>0,
                    "an unreadable earlier receipt blocks writes and reports the problem");
            }
            File.WriteAllBytes(file,saved);
            using(var scan=new ScanResult{Root=root})
            {
                DeskIndex.Finish(scan,System.Threading.CancellationToken.None);
                Check(scan.LockReason==""&&scan.Activity.Count==2&&scan.Activity[0].Id==latest.Id,
                    "both receipts are available again after restoring the damaged record");
            }
        }
        static void PreviewRace()
        {
            var root=Game();var p=Plan(root);p.List(Original,NewValue);
            Receipt preview=null;
            Journal.InterruptAt=(name,i)=>{if(name=="backup")preview=Journal.History(root).Single();};
            try{Journal.Apply(p);}
            finally{Journal.InterruptAt=null;}
            var published=Journal.History(root).Single();
            Check(preview!=null&&preview.Preparing&&preview.Id==published.Id&&!published.Pending,
                "another window may see preparation before that same receipt is published");
            Reject(()=>Journal.UndoReviewed(root,preview.Id,preview.State),"a stale cleanup confirmation cannot revert a published operation");
            Check(Hash(Path.Combine(root,Checklist))==Hash(NewValue)&&Journal.HeadId(root)==published.Id,
                "stale confirmation leaves the game and committed receipt intact");
            Journal.UndoReviewed(root,published.Id,published.State);
            Check(Hash(Path.Combine(root,Checklist))==Hash(Original),"a matching reviewed undo succeeds");
            Interrupt(()=>Journal.Apply(p),"backup");
            var abandoned=Journal.History(root).Single();
            Journal.UndoReviewed(root,abandoned.Id,abandoned.State);
            Check(!Directory.Exists(abandoned.Folder)&&Hash(Path.Combine(root,Checklist))==Hash(Original),
                "a matching reviewed preparation only discards the unpublished backup");
        }
        static void ProtectedPreparation()
        {
            var root=Game();Write(root,AdminList,Original);
            var plan=Plan(root);plan.Admins(Original,NewValue);
            Interrupt(()=>Journal.Apply(plan),"buffered");
            var t=Journal.History(root).Single();
            var part=Path.Combine(t.Folder,"000.before.part");
            var protectedBytes=File.ReadAllBytes(part);
            File.WriteAllBytes(part,NewValue);
            Reject(()=>Journal.Undo(root,t.Id),"foreign bytes cannot pass as an incomplete encrypted backup");
            Check(Hash(part)==Hash(NewValue) && Hash(Path.Combine(root,AdminList))==Hash(Original),
                "unexpected encrypted staging file and admin list retained");
            File.WriteAllBytes(part,protectedBytes);
            Journal.Undo(root,t.Id);
            Check(!Directory.Exists(t.Folder),"only a matching protected copy is reclaimed");
            Interrupt(()=>Journal.Apply(plan),"protecting");
            t=Journal.History(root).Single();
            Check(!File.Exists(Path.Combine(t.Folder,"000.before.part")),"an interrupted encrypted write leaves no undecodable buffer");
            Journal.Undo(root,t.Id);
            Check(!Directory.Exists(t.Folder)&&Hash(Path.Combine(root,AdminList))==Hash(Original),
                "failed encrypted preparation is safely reclaimable");
        }
        static void RestoredDuringUndo()
        {
            var root=Game();var t=Apply(root,false,true);var stage=Stage(root,t)+".undo";
            Interrupt(()=>Journal.Undo(root,t.Id),"publish");
            Write(root,AdminList,Original);
            File.WriteAllBytes(stage+".part",NewValue);
            Reject(()=>Journal.Undo(root,t.Id),"mismatched stage blocks completion even after the target is back");
            Check(Hash(stage+".part")==Hash(NewValue)&&Journal.History(root).Single().Pending,
                "unknown data stays visible for review");
            File.WriteAllBytes(stage+".part",Original.Take(2).ToArray());
            File.WriteAllBytes(stage,Original);
            Journal.Undo(root,t.Id);
            Check(!Exists(stage)&&!Exists(stage+".part")&&Hash(Path.Combine(root,AdminList))==Hash(Original),
                "no plaintext staging files remain after the destination was restored by another process");
        }
        static void Resume(bool admin,bool cut)
        {
            var root=Game();var t=Apply(root,false,admin);var final=Stage(root,t)+".undo";
            Interrupt(()=>Journal.Undo(root,t.Id),"publish");
            Check(!Exists(final) && Exists(final+".part") && Hash(t.Steps[0].Destination(root))==Hash(NewValue),"only private copy exists before publication");
            if(cut)File.WriteAllBytes(final+".part",Original.Take(2).ToArray());
            Journal.Undo(root,t.Id);
            Check(!Exists(final) && !Exists(final+".part") && Hash(t.Steps[0].Destination(root))==Hash(Original),"resume staged restore protected="+admin+" partial="+cut);
        }
        static void RejectUnknown()
        {
            var root=Game();var t=Apply(root);Reverting(t);
            var path=Stage(root,t)+".undo";
            File.WriteAllBytes(path,new byte[]{0,5});
            Reject(()=>Journal.Undo(root,t.Id),"unrelated .undo content is never overwritten");
            Check(File.ReadAllBytes(path).SequenceEqual(new byte[]{0,5}) && Hash(Path.Combine(root,Checklist))==Hash(NewValue),"foreign .undo and live target unchanged");
            var another=Game();t=Apply(another,true);Interrupt(()=>Journal.Undo(another,t.Id),"out");
            path=Stage(another,t)+".out";
            var keep=Path.Combine(t.Folder,"0.withdrawn");
            File.WriteAllBytes(keep,NewValue);
            Reject(()=>Journal.Undo(another,t.Id),"corrupt withdrawn copy");
            Check(File.Exists(path) && Journal.History(another).Single().Pending,"last good file retained");
            File.WriteAllBytes(keep,File.ReadAllBytes(path));Journal.Undo(another,t.Id);
            Check(!Exists(path),"repaired withdrawn copy permits recovery");
        }
        static void WithdrawalConflicts()
        {
            var root=Game();var t=Apply(root,true);
            Interrupt(()=>Journal.Undo(root,t.Id),"out");
            string moved=Stage(root,t)+".out",intent=Path.Combine(t.Folder,"0.intent");
            string dest=t.Steps.Single().Destination(root);
            File.Delete(intent);
            Reject(()=>Journal.Undo(root,t.Id),"a matching .out alone does not prove intent");
            File.WriteAllBytes(intent,new byte[0]);
            File.Copy(moved,dest);
            Reject(()=>Journal.Undo(root,t.Id),"a recreated target blocks cleanup of its .out sibling");
            Check(Hash(dest)==Hash(moved)&&Journal.History(root).Single().Pending,"both copies retained when ownership is ambiguous");
            File.Delete(dest);
            Journal.Undo(root,t.Id);
            Check(!Exists(moved)&&!Journal.History(root).Any(),"cleanup resumes after resolving the external conflict");
        }
        static void Removed()
        {
            var root=Game();var t=Apply(root,true);
            var c=t.Steps.Single();
            var remove=Plan(root);remove.Withdraw(c.To,c.After,t.Id);
            Journal.Apply(remove);var deletion=Journal.History(root).First();
            Interrupt(()=>Journal.Undo(root,deletion.Id),"publish");
            Check(!File.Exists(c.Destination(root)),"removed file is not visible during staging");
            Journal.Undo(root,deletion.Id);
            Check(Hash(c.Destination(root))==c.After,"recover removed file from complete staged copy");
            Interrupt(()=>Journal.Undo(root,t.Id),"publish");
            var part=Path.Combine(t.Folder,"0.withdrawn.part");
            File.WriteAllBytes(part,File.ReadAllBytes(part).Take(3).ToArray());
            Journal.Undo(root,t.Id);
            Check(!File.Exists(c.Destination(root)) && !File.Exists(part),"retry partial withdrawal copy");
        }
        static int Main()
        {
            try
            {
                Start();
                LegacyRestore(false);LegacyRestore(true);Withdrawn(false);Withdrawn(true);
                PrepareFailure();Preparation();RejectUnknown();Removed();WithdrawalConflicts();
                ProtectedPreparation();RestoredDuringUndo();PreviewRace();DamagedHistory();
                LongGamePath(192);LongGamePath(195);LongGamePath(219,true);
                foreach(bool admin in new[]{false,true})foreach(bool cut in new[]{false,true})Resume(admin,cut);
                Console.WriteLine("PASS "+count+" recovery checks");return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
#endif
