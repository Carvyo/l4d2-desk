using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static L4D2Desk.SafeFiles;

namespace L4D2Desk
{
    // This is a monotonic counter, not an average of overlapping five-second windows.
    internal sealed class FrameTotals
    {
        internal long Frames, Us, Wait, Syncs, Slow, Stalls, Width, Height, Changes;
        internal bool Valid => Frames>0 && Frames<=1000000000000 && Us>0 && Us<=31536000000000L &&
            Wait>=0 && Wait<=Us+1 && Syncs>=0 && Syncs<=100000000000000L && Slow>=Stalls && Stalls>=0 && Slow<=Frames &&
            Width>0 && Width<=16384 && Height>0 && Height<=16384 && Changes>=0 && Changes<=1000000;
        internal static FrameTotals Parse(string text)
        {
            if(string.IsNullOrEmpty(text))return null;
            var rows=Regex.Matches(text,@"(?m)^(?:[0-9:.]{12} )?session frames=(\d{1,15}) us=(\d{1,15}) wait=(\d{1,15}) syncs=(\d{1,15}) slow=(\d{1,15}) stalls=(\d{1,15}) size=(\d{1,5})x(\d{1,5}) changes=(\d{1,7})\r?\n");
            if(rows.Count==0)return null;
            var match=rows[rows.Count-1];
            var a=new long[9];
            for(int j=0;j<a.Length;++j)if(!long.TryParse(match.Groups[j+1].Value,out a[j]))return null;
            var result=From(a,0);
            return result.Valid?result:null;
        }
        internal static FrameTotals From(long[] a,int i)=>new FrameTotals {
            Frames=a[i],Us=a[i+1],Wait=a[i+2],Syncs=a[i+3],Slow=a[i+4],Stalls=a[i+5],
            Width=a[i+6],Height=a[i+7],Changes=a[i+8]};
        internal FrameTotals Since(FrameTotals first)
        {
            if(!Valid||first==null||!first.Valid)return null;
            var diff=new FrameTotals {Frames=Frames-first.Frames,Us=Us-first.Us,Wait=Wait-first.Wait,Syncs=Syncs-first.Syncs,
                Slow=Slow-first.Slow,Stalls=Stalls-first.Stalls,Width=Width,Height=Height,Changes=Changes-first.Changes};
            return diff.Valid?diff:null;
        }
    }

    internal sealed class RenderRun
    {
        internal DateTime End;
        internal bool Vulkan,Warmup;
        internal string Materials="";
        internal int Pool,Stack;
        internal TextureStatus Texture;
        internal string StartMap=""; // Descriptive only. Never used as input to a launch.
        internal int Scene; // 0 menu, 1 selected map, 2 marked interval, 3 hotel quick test
        internal long Peak,Private,Minimum,Samples;
        internal FrameTotals Total;
        internal string Api=>(Vulkan?"Vulkan":"D3D9")+(Pool==2?Ui.T(" · 骨骼 4 MiB"):Pool==1?Ui.T(" · 骨骼待确认"):"")+
            (Stack==2?Ui.T(" · 栈 2 MiB"):Stack==1?Ui.T(" · 栈待确认"):"")+Texture.Label;
        // Launch/session context is descriptive. It never changes the game or
        // any launch preference. Older histories have no cap or capture type.
        internal int RequestedLimit=-1,Capture;
        internal string RequestText=>RequestedLimit<0?"—":RequestedLimit==0?Ui.T("跟随游戏"):RequestedLimit+" FPS";
        internal string Kind=>Scene==3?Ui.T("旅馆快测"):Scene==2?
            (Capture==2?Ui.T("前台片段"):Capture==1?Ui.T("手动片段"):Ui.T("片段")):Scene==1?(StartMap!=""?StartMap:Ui.T("选图启动")):Ui.T("菜单起步");
        // The menu can grow wider than the selector. Keep the collapsed label
        // short; the exact cap is always visible in the comparison table.
        string Caption=>End.ToLocalTime().ToString("MM/dd HH:mm:ss",CultureInfo.InvariantCulture)+"   "+
            (Vulkan?"Vulkan":"D3D9")+" · "+Kind+(Warmup?" · "+Ui.T("场景预热"):"");
        public string Name=>Caption+(RequestedLimit>0?"  ·  "+RequestText:"");
        internal bool Matches(RenderRun other)=>other!=null&&Warmup==other.Warmup&&SameSetup(other);
        internal bool WarmupPair(RenderRun other)=>other!=null&&!Vulkan&&!other.Vulkan&&
            Warmup!=other.Warmup&&SameSetup(other);
        bool SameSetup(RenderRun other)
        {
            return RequestedLimit>=0&&(Scene!=2||Capture!=0)&&(Scene!=1||StartMap!=""&&Library.Ignore.Equals(StartMap,other.StartMap))&&
                Materials==other.Materials&&!Materials.StartsWith("-",StringComparison.Ordinal)&&
                Pool!=1&&Stack!=1&&Texture.Mode!=1&&Texture.Errors==0&&other.Texture.Errors==0&&
                Scene==other.Scene&&Pool==other.Pool&&Stack==other.Stack&&Texture.Mode==other.Texture.Mode&&
                Texture.Prefetch==other.Texture.Prefetch&&RequestedLimit==other.RequestedLimit&&Capture==other.Capture&&
                Total.Width==other.Total.Width&&Total.Height==other.Total.Height&&Total.Changes==0&&other.Total.Changes==0;
        }
        // A clip can be followed by a full session or another window's save.
        // Match the exact persisted row, never just a timestamp or array index.
        internal static RenderRun SavedClip(RenderRun[] rows,RenderRun clip)
        {
            if(clip==null||clip.Scene!=2)return null;
            string key=clip.Line();
            RenderRun found=null;
            foreach(var row in rows)
                if(row.Scene==2&&row.Line()==key)
                {
                    if(found!=null)return null;
                    found=row;
                }
            return found;
        }
        internal static int Reference(RenderRun[] rows,int selected=0)
        {
            if(rows.Length<2)return 0;
            var target=rows[selected];
            int best=-1,warm=-1;
            for(int i=0;i<rows.Length;++i)
            {
                if(i==selected)continue;
                if(target.WarmupPair(rows[i])&&warm<0)warm=i;
                if(!target.Matches(rows[i]))continue;
                if(target.Vulkan!=rows[i].Vulkan)return i;
                if(best<0)best=i;
            }
            // No equivalent opposite backend. Offer a same-setup D3D9 run
            // with just warmup toggled. Keep comparison colors neutral.
            if(warm>=0)return warm;
            return best>=0?best:selected==0?1:0;
        }
        public override string ToString()=>Caption;
        internal string Resolution=>Total.Width+" × "+Total.Height+(Total.Changes!=0?"  *":"");
        internal string Duration=>TimeSpan.FromTicks(Total.Us*10).ToString(Total.Us>=86400000000L?@"d\.hh\:mm\:ss":@"hh\:mm\:ss");
        internal double Fps=>Total.Frames*1e6/Total.Us;
        internal double Millis=>Total.Us/1000.0/Total.Frames;
        internal double WaitMs=>Total.Wait/1000.0/Total.Frames;
        internal double Batches=>Total.Syncs/(double)Total.Frames;
        internal double SlowPct=>100.0*Total.Slow/Total.Frames;
        internal double StallPct=>100.0*Total.Stalls/Total.Frames;
        internal void Observe(RenderSample sample)
        {
            if(!sample.Paired)return;
            Texture.Merge(sample.Texture);
            Pool=Math.Max(Pool,sample.Pool);Stack=Math.Max(Stack,sample.Stack);
            Private=Math.Max(Private,sample.HostPrivate);
            if(!sample.HasAddress)return;
            Peak=Math.Max(Peak,sample.Used);
            Minimum=Samples==0?sample.MaxFree:Math.Min(Minimum,sample.MaxFree);
            ++Samples;
        }
        internal bool Valid=>(StartMap==""||Scene==1&&Desktop.MapCommand(StartMap)!=null)&&MaterialMount.Valid(Materials)&&(!Warmup||(!Vulkan&&Texture.Mode==0&&RequestedLimit>=0))&&
            (RequestedLimit==-1||RenderBridge.FrameLimits.Contains(RequestedLimit))&&
            Capture>=0&&Capture<=2&&(Capture==0||Scene==2)&&Texture.Valid&&Pool>=0&&Pool<=2&&(Stack==0||(Pool!=0&&Stack>=1&&Stack<=2))&&End.Year>=2000&&End.Year<3000&&Scene>=0&&Scene<=3&&Total!=null&&Total.Valid&&
            Peak>=0&&Peak<=RenderSample.Limit&&Minimum>=0&&Minimum<=RenderSample.Limit&&
            Private>=0&&Private<=(1L<<48)&&Samples>=0&&Samples<100000000;
        internal string Line()
        {
            Assert(Valid,Ui.T("本次性能记录不完整。"));
            return Texture.Prefix()+string.Join(",",new[]{End.Ticks,Vulkan?1:0,Scene,Peak,Private,Minimum,Samples,Total.Frames,Total.Us,
                Total.Wait,Total.Syncs,Total.Slow,Total.Stalls,Total.Width,Total.Height,Total.Changes}
                .Select(x=>x.ToString(CultureInfo.InvariantCulture)))+(Pool>0?","+Pool.ToString(CultureInfo.InvariantCulture):"")+
                (Stack>0?","+Stack.ToString(CultureInfo.InvariantCulture):"");
        }
        internal static RenderRun Decode(string line)
        {
            TextureStatus texture;
            if(!TextureStatus.ReadPrefix(ref line,out texture))return null;
            var parts=line.Split(',');
            if(parts.Length<16||parts.Length>18)return null;
            long[] a=new long[parts.Length];
            for(int i=0;i<a.Length;++i)
                if(!long.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out a[i]))return null;
            if(a[0]>DateTime.MaxValue.Ticks||a[1]>1||a[2]>3||a.Length>=17&&(a[16]<1||a[16]>2)||
                a.Length==18&&(a[17]<1||a[17]>2))return null;
            var record=new RenderRun {Texture=texture,End=new DateTime(a[0],DateTimeKind.Utc),Vulkan=a[1]==1,Scene=(int)a[2],
                Pool=a.Length>=17?(int)a[16]:0,Stack=a.Length==18?(int)a[17]:0,Peak=a[3],Private=a[4],Minimum=a[5],Samples=a[6],Total=FrameTotals.From(a,7)};
            return record.Valid?record:null;
        }
    }

    internal sealed class RunSampler
    {
        RenderSample start;
        FrameTotals kept;
        long lastPoll=-1,armedAt;
        bool needBase,active,completed,sawMaterials;
        void Observe(RenderSample sample)
        {
            // A timed interval can start after the menu, or resume after
            // another add-on edit. Only compare one verified configuration.
            if(!sawMaterials)Record.Materials=sample.Materials;
            else if(Record.Materials!=sample.Materials)Record.Materials=MaterialMount.NotListed;
            sawMaterials=true;
            Record.Observe(sample);
        }
        internal readonly RenderRun Record=new RenderRun{Scene=2};
        internal int Target {get; private set;}
        internal int Game=>start.Game;
        internal bool Waiting {get; private set;}
        internal bool NeedsFocus=>Target!=0&&!completed;
        internal bool CanSave=>Elapsed>=1000000;
        internal long Elapsed=>Record.Total?.Us??0;
        internal RunSampler(RenderSample first,int seconds,long milliseconds)
        {
            Assert(first.Running&&first.Paired&&first.Total!=null&&first.Total.Valid,Ui.T("等待有效的画面统计。"));
            Assert(seconds==0||seconds==30||seconds==60,Ui.T("无效的采样长度。"));
            start=first;Record.Vulkan=first.Vulkan;Target=seconds;Record.Capture=seconds>0?2:1;
            needBase=Waiting=seconds>0;armedAt=milliseconds;
            if(!Waiting)Observe(first);
        }
        internal bool Ended(RenderSample next)=>!next.Running||next.Game!=start.Game||next.Paired&&next.Host!=start.Host;
        // Poll only during a timed capture. Losing foreground (including an
        // unobserved gap) cuts off at the last good totals. Never subtract the
        // previous foreground snapshot from one taken after an interruption.
        internal void Focus(bool gameInFront,long milliseconds)
        {
            if(!NeedsFocus)return;
            if(!gameInFront||lastPoll<0||milliseconds<lastPoll||milliseconds-lastPoll>1200)
            {
                if(!Waiting)kept=Record.Total;
                Waiting=needBase=true;
            }
            lastPoll=milliseconds;
            active=gameInFront;
        }
        internal bool Advance(RenderSample sample,long milliseconds)
        {
            if(completed||Ended(sample)||!sample.Paired||sample.Total==null||!sample.Total.Valid)return false;
            if(NeedsFocus)
            {
                if(!active||milliseconds<lastPoll||milliseconds-lastPoll>1200)
                {Focus(false,milliseconds);return false;}
                if(needBase)
                {
                    start=sample;armedAt=milliseconds;needBase=false;return false;
                }
            }
            var delta=sample.Total.Since(start.Total);
            if(Waiting)
            {
                // Require five seconds of *both* fresh game time and wall time
                // after every switch. The rolling window can include the desktop.
                if(milliseconds-armedAt<5000||delta==null||delta.Us<5000000||sample.Performance==null)return false;
                start=sample;Record.Vulkan=sample.Vulkan;Waiting=false;
                Observe(sample);return false;
            }
            if(delta==null)return false;
            if(kept!=null)
            {
                delta.Frames+=kept.Frames;delta.Us+=kept.Us;delta.Wait+=kept.Wait;
                delta.Syncs+=kept.Syncs;delta.Slow+=kept.Slow;delta.Stalls+=kept.Stalls;
                delta.Changes+=kept.Changes+((start.Total.Width!=kept.Width||start.Total.Height!=kept.Height)?1:0);
                if(!delta.Valid)return false;
            }
            if(delta.Us<=Elapsed)return false;
            Record.Total=delta;Observe(sample);
            if(Target==0||Elapsed<Target*1000000L)return false;
            Target=0;completed=true; // keep a stable result if the write needs a manual retry
            return true;
        }
    }

    internal static class RenderRuns
    {
        const string Header="L4D2Desk.RenderRuns/1";
        internal const int Limit=30;
        internal static string Location(string root)=>Path.Combine(Journal.Store(root),"render-runs.log");
        internal static RenderRun[] ReadAll(string root)
        {
            string unused;
            return LoadRows(root,out unused);
        }
        static RenderRun[] LoadRows(string root,out string context)
        {
            string file=Location(root);
            if(!Exists(file))
            {
                var empty=new RenderRun[0];
                context=ReadContext(ContextFile(file),empty);
                return empty;
            }
            var lines=Encoding.ASCII.GetString(Read(file,16384)).Split('\n');
            string message=Ui.T("性能记录不完整，已保留原文件。可先备份管理器数据目录里的 render-runs.log。");
            Assert(lines.Length>=2&&lines.Length<=Limit+1&&lines[0]==Header,message);
            var records=lines.Skip(1).Select(RenderRun.Decode).ToArray();
            Assert(records.All(x=>x!=null),message);
            context=ReadContext(ContextFile(file),records);
            return records;
        }
        internal static void Add(string root,RenderRun record)
        {
            string dest=Location(root),parent=Path.GetDirectoryName(dest);
            using(var mutex=new Mutex(false,@"Local\L4D2Desk_performance_"+Path.GetFileName(parent)))
            {
                bool entered=false;
                try
                {
                    try{entered=mutex.WaitOne(800);}catch(AbandonedMutexException){entered=true;}
                    Assert(entered,Ui.T("另一个窗口正在保存性能数据，请稍后重试。"));
                    Directory.CreateDirectory(parent);Dir(parent);
                    string context;
                    var records=LoadRows(root,out context);
                    string old=records.Length==0?"-":Hash(Encode(records));
                    var next=new[]{record}.Concat(records).OrderByDescending(x=>x.End).Take(Limit).ToArray();
                    Publish(dest,old,Encode(next));
                    try{WriteContext(ContextFile(dest),context,next);}
                    catch(Exception){ /* The original performance log is already saved. */ }
                }
                finally{if(entered)mutex.ReleaseMutex();}
            }
        }
        // Keep the original log byte-compatible with older releases. Optional
        // context is keyed by the entire row, never by a mutable row position.
        // A missing/stale companion must not affect recovery or the FPS log.
        const string ContextHeader="L4D2Desk.RunContext/1",ContextWarm="L4D2Desk.RunContext/2",ContextMaterials="L4D2Desk.RunContext/3",ContextMap="L4D2Desk.RunContext/4";
        static string ContextFile(string path)=>Path.Combine(Path.GetDirectoryName(path),"render-context.log");
        static string Key(RenderRun row)=>Hash(Encoding.ASCII.GetBytes(row.Line()));
        static string ReadContext(string file,RenderRun[] rows)
        {
            try
            {
                if(!Exists(file))return "-";
                var bytes=Read(file,16384);
                var lines=Encoding.ASCII.GetString(bytes).Split('\n');
                bool maps=lines[0]==ContextMap;
                bool materials=maps||lines[0]==ContextMaterials;
                bool extended=materials||lines[0]==ContextWarm;
                if(lines.Length>Limit+1||(!extended&&lines[0]!=ContextHeader))return null;
                var tags=new Dictionary<string,Tuple<int,int,bool,string,string>>(StringComparer.Ordinal);
                foreach(string line in lines.Skip(1))
                {
                    var fields=line.Split(',');
                    int cap,source;
                    if(fields.Length!=(maps?6:materials?5:extended?4:3)||(materials&&!MaterialMount.Valid(fields[4]))||
                        (maps&&fields[5]!=""&&Desktop.MapCommand(fields[5])==null)||
                        !Regex.IsMatch(fields[0],@"\A[A-F0-9]{64}\z")||tags.ContainsKey(fields[0])||
                        !int.TryParse(fields[1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out cap)||
                        (cap!=-1&&!RenderBridge.FrameLimits.Contains(cap))||cap.ToString(CultureInfo.InvariantCulture)!=fields[1]||
                        !int.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out source)||
                        source>2||fields[2].Length!=1||(extended&&fields[3]!="0"&&fields[3]!="1"))return null;
                    tags.Add(fields[0],Tuple.Create(cap,source,extended&&fields[3]=="1",materials?fields[4]:"",maps?fields[5]:""));
                }
                // Older versions can rewrite the main log without touching the
                // companion. Never attach a tag to ambiguous duplicate rows.
                foreach(var group in rows.GroupBy(Key).Where(g=>g.Count()==1))
                {
                    var row=group.First();
                    Tuple<int,int,bool,string,string> tag;
                    if(tags.TryGetValue(group.Key,out tag)&&(row.Scene==2||tag.Item2==0)&&(row.Scene==1||tag.Item5=="")&&
                        (!tag.Item3||(!row.Vulkan&&row.Texture.Mode==0&&tag.Item1>=0)))
                    {row.RequestedLimit=tag.Item1;row.Capture=tag.Item2;row.Warmup=tag.Item3;row.Materials=tag.Item4;row.StartMap=tag.Item5;}
                }
                return Hash(bytes);
            }
            catch(Exception){return null;}
        }
        static void WriteContext(string file,string old,RenderRun[] records)
        {
            if(old==null)return; // preserve unknown or damaged metadata
            // Keep the v1 companion when there is no launch to mark.
            bool maps=records.Any(x=>x.StartMap!="");
            bool materials=maps||records.Any(x=>x.Materials!="");
            bool extended=materials||records.Any(x=>x.Warmup);
            var tags=records.GroupBy(Key)
                .Where(g=>g.Count()==1&&(g.First().RequestedLimit>=0||g.First().Capture!=0)).Select(g=>g.Key+","+g.First().RequestedLimit.ToString(CultureInfo.InvariantCulture)+","+
                    g.First().Capture.ToString(CultureInfo.InvariantCulture)+(extended?(g.First().Warmup?",1":",0"):"")+
                    (materials?","+g.First().Materials:"")+(maps?","+g.First().StartMap:"")).ToArray();
            if(tags.Length==0&&old=="-")return;
            var payload=Encoding.ASCII.GetBytes(string.Join("\n",new[]{maps?ContextMap:materials?ContextMaterials:extended?ContextWarm:ContextHeader}.Concat(tags)));
            if(old!=Hash(payload))Publish(file,old,payload);
        }
        static void Publish(string dest,string old,byte[] payload)
        {
            string temp=Path.Combine(Path.GetDirectoryName(dest),Guid.NewGuid().ToString("N")+".run");
            string digest=Hash(payload);
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(payload,0,payload.Length);f.Flush(true);}
            try
            {
                Expect(dest,old);
                if(old=="-")File.Move(temp,dest);else File.Replace(temp,dest,null);
            }
            finally{if(Exists(temp)&&Optional(temp)==digest)File.Delete(temp);}
        }
        static byte[] Encode(IEnumerable<RenderRun> records)=>Encoding.ASCII.GetBytes(Header+"\n"+string.Join("\n",records.Select(x=>x.Line())));
    }
}
