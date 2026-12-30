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
        internal bool Vulkan;
        internal int Pool,Stack;
        internal TextureStatus Texture;
        internal int Scene; // 0 menu, 1 hotel, 2 marked interval, 3 hotel quick test
        internal long Peak,Private,Minimum,Samples;
        internal FrameTotals Total;
        internal string Api=>(Vulkan?"Vulkan":"D3D9")+(Pool==2?Ui.T(" · 骨骼 4 MiB"):Pool==1?Ui.T(" · 骨骼待确认"):"")+
            (Stack==2?Ui.T(" · 栈 2 MiB"):Stack==1?Ui.T(" · 栈待确认"):"")+Texture.Label;
        internal string Kind=>Scene==3?Ui.T("旅馆快测"):Scene==2?Ui.T("片段"):Scene==1?Ui.T("旅馆起步"):Ui.T("菜单起步");
        public string Name=>End.ToLocalTime().ToString("MM/dd  HH:mm:ss",CultureInfo.InvariantCulture)+"    "+Api+"  ·  "+Kind;
        public override string ToString()=>Name;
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
        internal bool Valid=>Texture.Valid&&Pool>=0&&Pool<=2&&(Stack==0||(Pool!=0&&Stack>=1&&Stack<=2))&&End.Year>=2000&&End.Year<3000&&Scene>=0&&Scene<=3&&Total!=null&&Total.Valid&&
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
        readonly long armedAt;
        internal readonly RenderRun Record=new RenderRun{Scene=2};
        internal int Target {get; private set;}
        internal bool Waiting {get; private set;}
        internal long Elapsed=>Record.Total?.Us??0;
        internal RunSampler(RenderSample first,int seconds,long milliseconds)
        {
            Assert(first.Running&&first.Paired&&first.Total!=null&&first.Total.Valid,Ui.T("等待有效的画面统计。"));
            Assert(seconds==0||seconds==30||seconds==60,Ui.T("无效的采样长度。"));
            start=first;Record.Vulkan=first.Vulkan;Target=seconds;
            Waiting=seconds>0;armedAt=milliseconds;
            if(!Waiting)Record.Observe(first);
        }
        internal bool Ended(RenderSample next)=>!next.Running||next.Game!=start.Game||next.Paired&&next.Host!=start.Host;
        internal bool Advance(RenderSample sample,long milliseconds)
        {
            if(Ended(sample)||!sample.Paired||sample.Total==null)return false;
            var delta=sample.Total.Since(start.Total);
            if(Waiting)
            {
                // Wait both on the monotonic wall clock and for new presentations.
                // Alt-tab and a previously frozen device should not enter the sample.
                if(milliseconds-armedAt<5000||delta==null||delta.Us<5000000||sample.Performance==null)return false;
                start=sample;Record.Vulkan=sample.Vulkan;Waiting=false;
                Record.Observe(sample);return false;
            }
            if(delta==null||delta.Us<=Elapsed)return false;
            Record.Total=delta;Record.Observe(sample);
            if(Target==0||Elapsed<Target*1000000L)return false;
            Target=0; // on a failed write, do not retry repeatedly on the timer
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
            string file=Location(root);
            if(!Exists(file))return new RenderRun[0];
            var lines=Encoding.ASCII.GetString(Read(file,16384)).Split('\n');
            string message=Ui.T("性能记录不完整，已保留原文件。可先备份管理器数据目录里的 render-runs.log。");
            Assert(lines.Length>=2&&lines.Length<=Limit+1&&lines[0]==Header,message);
            var records=lines.Skip(1).Select(RenderRun.Decode).ToArray();
            Assert(records.All(x=>x!=null),message);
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
                    var records=ReadAll(root);
                    string old=records.Length==0?"-":Hash(Encode(records));
                    var payload=Encode(new[]{record}.Concat(records).OrderByDescending(x=>x.End).Take(Limit));
                    string temp=Path.Combine(parent,Guid.NewGuid().ToString("N")+".run");
                    using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {f.Write(payload,0,payload.Length);f.Flush(true);}
                    try
                    {
                        Expect(dest,old);
                        if(old=="-")File.Move(temp,dest);else File.Replace(temp,dest,null);
                    }
                    finally{if(Exists(temp)&&Optional(temp)==Hash(payload))File.Delete(temp);}
                }
                finally{if(entered)mutex.ReleaseMutex();}
            }
        }
        static byte[] Encode(IEnumerable<RenderRun> records)=>Encoding.ASCII.GetBytes(Header+"\n"+string.Join("\n",records.Select(x=>x.Line())));
    }
}
