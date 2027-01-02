using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // The game rebuilds addonlist.txt in stages. Its complete copy from the
    // previous run is not a readiness signal. Only the guardian reads it here.
    internal sealed class MapStart : IDisposable
    {
        internal enum Phase { None, Waiting, Ready, Stopped }
        internal const int DeadlineMs=45000;
        const int Steps=72;
        readonly string root,token,map;
        readonly int rate;
        readonly string[] expected,unlisted;
        readonly string cfg,flag,stage;
        FileStream scriptPin,flagPin;
        string original,candidate;
        long since;
        bool incomplete;
        internal Phase State {get;private set;}
        internal string Ticket=>"MAP1|"+token+"|"+map+"|"+rate.ToString(CultureInfo.InvariantCulture);
        internal string FileName=>token+".cfg";
        string SignalName=>token+"g.cfg";
        internal string Root=>root;
        internal string Command(LaunchMap selected)
        {
            Assert(selected!=null&&selected.Id==map&&selected.Command=="map "+map,Conflict);
            return "exec "+FileName;
        }
        static string Conflict=>Ui.T("选图临时文件已变化。请保留原件，检查后再还原。");
        MapStart(string directory,string name,string level,int limit,string[] names=null,string[] pending=null)
        {
            root=directory;token=name;map=level;rate=limit;expected=names;unlisted=pending;
            Assert(Regex.IsMatch(token,@"\Ads[a-f0-9]{16}\z")&&Desktop.MapCommand(map)!=null&&
                RenderBridge.FrameLimits.Contains(rate),Conflict);
            cfg=Path.Combine(root,@"left4dead2\cfg",FileName);
            flag=Path.Combine(root,@"left4dead2\cfg",SignalName);
            stage=Path.Combine(root,@"bin\DeskRender",token+".new");
        }
        static System.Collections.Generic.IEnumerable<string> Cached(string directory)
        {
            string folder=Path.Combine(directory,AddonsDir,"workshop");
            if(!Exists(folder))yield break;
            Dir(folder);
            foreach(string path in Directory.EnumerateFiles(folder,"*.vpk",SearchOption.TopDirectoryOnly))
                yield return "workshop/"+Path.GetFileName(path);
        }
        // The Steam URL must remain self-contained. Omit the old delay only
        // when both the list and the local Workshop directory are clear.
        internal static bool SteamWait(string root)
        {
            try{return RenderBridge.EnabledWorkshop(root)?.Length!=0||Cached(root).Any();}
            catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException||
                e is System.Security.SecurityException){return true;}
        }
        internal static MapStart Prepare(string root,LaunchMap selected,int rate,string[] enabled)
        {
            if(selected==null)return null;
            Assert(selected.Command=="map "+selected.Id,Conflict);
            if(selected.Source==LaunchMap.Origin.Workshop)
                Assert(enabled!=null&&enabled.Contains(selected.Owner.AddonKey,Library.Ignore),
                    Ui.T("地图已变更、停用或存在同名冲突。请重新扫描并选图。"));
            // On first launch, or after an interrupted menu refresh, the
            // enabled set can be empty even with downloaded items present.
            // Never turn an explicitly disabled item into a requirement.
            string[] pending=Array.Empty<string>();
            if(enabled==null||enabled.Length==0)
            {
                var files=Cached(root).Where(x=>Regex.IsMatch(x,@"\Aworkshop/[1-9][0-9]{0,19}\.vpk\z",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)).ToArray();
                if(files.Length==0)return null;
                string path=Target(root,Checklist);
                var listed=enabled!=null&&Exists(path)?AddonListEditor.Read(Read(path)):null;
                pending=files.Where(x=>listed==null||!listed.ContainsKey(x)).ToArray();
                if(pending.Length==0)return null;
            }
            var item=new MapStart(root,"ds"+Guid.NewGuid().ToString("N").Substring(0,16),selected.Id,rate,
                enabled??Array.Empty<string>(),pending);
            Dir(Path.GetDirectoryName(item.cfg));
            Expect(item.cfg,"-");Expect(item.flag,"-");
            return item;
        }
        internal static MapStart Decode(string root,string line)
        {
            var fields=line.Split('|');
            Assert(fields.Length==4&&fields[0]=="MAP1",Conflict);
            int limit;
            Assert(int.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out limit),Conflict);
            var item=new MapStart(root,fields[1],fields[2],limit);
            Assert(item.Ticket==line,Conflict);
            return item;
        }

        // Finite, session-private aliases. A disabled 'wait' must not create a
        // busy loop. Only B can start a level. A advances and S stays in menu.
        // Keep the format stable for recovery of earlier MAP1 sessions.
        byte[] Script()
        {
            var text=new StringBuilder();
            string step=(rate==0?180:rate+30).ToString(CultureInfo.InvariantCulture);
            text.Append("alias "+token+"B \"map "+map+"\"\r\n");
            text.Append("alias "+token+"S \"echo Desk_workshop_not_ready\"\r\n");
            text.Append("alias "+token+"W \"wait "+step+";exec "+SignalName+"\"\r\n");
            text.Append("alias "+token+Steps+" "+token+"S\r\n");
            for(int i=Steps-1;i>=0;i--)
                text.Append("alias "+token+i+" \"alias "+token+"A "+token+(i+1)+";"+token+"W\"\r\n");
            text.Append(token+"0\r\n");
            return Encoding.ASCII.GetBytes(text.ToString());
        }
        byte[] Signal(Phase phase)=>Encoding.ASCII.GetBytes(token+
            (phase==Phase.Waiting?"A":phase==Phase.Ready?"B":"S")+"\r\n");
        void Publish(string path,byte[] bytes)
        {
            RenderBridge.Put(stage,bytes);
            File.Move(stage,path);
            Expect(path,Hash(bytes));
        }
        internal void Install()
        {
            Dir(Path.GetDirectoryName(cfg));Dir(Path.GetDirectoryName(stage));
            Publish(flag,Signal(Phase.Waiting));
            Publish(cfg,Script());
        }
        string ListStamp()
        {
            string path=Target(root,Checklist);
            return Exists(path)?Stamp(path):"-";
        }
        internal MapStart Pin()
        {
            try
            {
                Assert(expected!=null&&(expected.Length!=0||unlisted.Length!=0),Conflict);
                scriptPin=RenderBridge.Pin(cfg,Script());
                flagPin=RenderBridge.Pin(flag,Signal(Phase.Waiting));
                original=ListStamp();
                State=Phase.Waiting;
                return this;
            }
            catch { Dispose();throw; }
        }
        public void Dispose()
        {
            try{flagPin?.Dispose();}
            finally{scriptPin?.Dispose();}
        }
        bool Complete(long ms)
        {
            string stamp=ListStamp();
            if(stamp=="-"||stamp==original){candidate=null;return false;}
            if(stamp!=candidate){candidate=stamp;since=ms;incomplete=false;return false;}
            if(incomplete||ms-since<500)return false;
            // Check the actual enabled names, not just the number of entries.
            // Do not block the game's next write while inspecting a snapshot.
            var path=Target(root,Checklist);
            Regular(path);
            byte[] bytes;
            using(var reader=new BinaryReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)))
            {
                long size=reader.BaseStream.Length;
                if(size>4194304)return false;
                bytes=reader.ReadBytes((int)size);
                if(bytes.Length!=size)return false;
            }
            var current=AddonListEditor.Read(bytes);
            if(expected.Any(k=>!current.TryGetValue(k,out var on)||!on)||unlisted.Any(k=>!current.ContainsKey(k)))
            {
                incomplete=true;
                return false;
            }
            return stamp==ListStamp();
        }
        void Commit(Phase next)
        {
            // A writer held open for the whole wait prevents Source from
            // reading the signal. Stage privately, then swap complete files.
            var bytes=Signal(next);
            Dir(Path.GetDirectoryName(stage));Dir(Path.GetDirectoryName(flag));
            if(!Exists(stage))RenderBridge.Put(stage,bytes);
            Expect(stage,Hash(bytes));
            flagPin?.Dispose();flagPin=null;
            Expect(flag,Hash(Signal(Phase.Waiting)));
            File.Replace(stage,flag,null);
            State=next;
            flagPin=RenderBridge.Pin(flag,bytes);
        }
        internal void Advance(long ms)
        {
            if(State!=Phase.Waiting)return;
            try
            {
                if(ms>=DeadlineMs)
                {
                    // An earlier sharing violation must not send a late map.
                    if(Exists(stage))RenderBridge.RemoveOwned(stage,Hash(Signal(Phase.Ready)));
                    Commit(Phase.Stopped);
                }
                else if(Complete(ms))Commit(Phase.Ready);
            }
            catch(Exception e) when(!(e is OutOfMemoryException))
            {
                // A transient read/replace race can wait until the next tick.
                // Never unwind through a running game's restoration block.
                candidate=null;
                if(ms>=DeadlineMs&&State==Phase.Waiting)State=Phase.Stopped;
            }
        }
        internal Phase Observe()
        {
            var bytes=Read(flag,64);
            if(bytes.SequenceEqual(Signal(Phase.Ready)))return Phase.Ready;
            // The timeout signal itself may have been blocked by another
            // reader. Never leave a stale "loading" message for a whole run.
            if(!bytes.SequenceEqual(Signal(Phase.Waiting))||
                (DateTime.UtcNow-File.GetLastWriteTimeUtc(flag)).TotalMilliseconds>DeadlineMs+5000)
                return Phase.Stopped;
            return Phase.Waiting;
        }
        void Remove(string path,bool partial,params byte[][] known)
        {
            Dir(Path.GetDirectoryName(path));
            if(!Exists(path))return;
            var bytes=Read(path,known.Max(b=>b.Length));
            Assert(known.Any(b=>partial?bytes.SequenceEqual(b.Take(bytes.Length)):bytes.SequenceEqual(b)),Conflict);
            RenderBridge.RemoveOwned(path,Hash(bytes));
        }
        internal void Restore()
        {
            var script=Script();
            var waiting=Signal(Phase.Waiting);
            var ready=Signal(Phase.Ready);
            var stop=Signal(Phase.Stopped);
            Remove(stage,true,script,waiting,ready,stop);
            Remove(cfg,false,script);
            Remove(flag,false,waiting,ready,stop);
        }
    }
}
