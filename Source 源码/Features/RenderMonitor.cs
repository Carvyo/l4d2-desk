using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace L4D2Desk
{
    // Cumulative PreLoad requests. These counts do not measure GPU residency.
    internal sealed class WarmupStatus
    {
        internal long Images, Buffers, Programs=-1;
        internal long Redraws, InitialWrites, SkippedBytes;
        internal int Mode, PeakMiB, Copies=-1;
        internal string Summary=>Progress+(Redraws>0?"   ·   "+string.Format(Ui.T("换图复用 {0:N0} 次"),Redraws):
            Programs<0?"":Ui.T("   ·   复用着色器 ")+Programs.ToString("N0"));
        internal string Details
        {
            get
            {
                var text=Summary+Ui.T("\n贴图和模型按预热请求计数，是否驻留由驱动决定。");
                if(InitialWrites>0)
                    text+="\n"+string.Format(Ui.T("贴图首次写入 {0:N0} 次，累计省去 {1:N1} MiB 回读。"),InitialWrites,SkippedBytes/1048576.0);
                if(Redraws>0&&Programs>=0)text+="\n"+string.Format(Ui.T("本局复用着色器 {0:N0} 次。"),Programs);
                if(Copies<0)return text;
                if(Copies==0)return text+"\n"+Ui.T("本机未启用贴图副本。");
                if(Copies==2)text+="\n"+Ui.T("已释放贴图副本，优先保证游戏运行。");
                if(Redraws>0)text+="\n"+Ui.T("同一张贴图在每次清理后首次再次用于绘制时计一次。");
                else if(Copies==1)text+="\n"+Ui.T("等待换图时出现重复绘制。");
                if(PeakMiB>0)text+="\n"+string.Format(Ui.T("贴图副本峰值约 {0:N0} MiB，按贴图大小估算。"),PeakMiB);
                return text;
            }
        }
        string Progress=>Mode==1?Ui.T("贴图和模型预热已自动停止，游戏继续运行。"):
            Mode==2?Ui.T("显存不足，贴图和模型预热暂缓。"):
            Mode==3?Ui.T("正在换图，预热只在空闲时进行。"):
            Mode==4?Ui.T("贴图和模型预热暂缓，优先绘制当前画面。"):
            Images+Buffers==0?Ui.T("等待空闲时间预热贴图和模型。"):
            Ui.T("预热贴图 ")+Images.ToString("N0")+Ui.T("   ·   模型缓冲区 ")+Buffers.ToString("N0");
        internal static WarmupStatus Parse(string text)
        {
            if(string.IsNullOrEmpty(text))return null;
            var m=Regex.Match(text,@"(?m)^(?:[0-9:.]{12} )?warmup images=([0-9]{1,12}) buffers=([0-9]{1,12}) mode=([0-4])(?: programs=([0-9]{1,12})(?: redraws=([0-9]{1,12}) peakMiB=([0-9]{1,4}) copies=([0-2])(?: initial=([0-9]{1,12}) skipped=([0-9]{1,18}))?)?)?\r?\n",RegexOptions.RightToLeft);
            if(!m.Success)return null;
            var status=new WarmupStatus {Images=long.Parse(m.Groups[1].Value),
                Buffers=long.Parse(m.Groups[2].Value),Mode=int.Parse(m.Groups[3].Value),
                Programs=m.Groups[4].Success?long.Parse(m.Groups[4].Value):-1};
            if(!m.Groups[7].Success)return status;
            status.Redraws=long.Parse(m.Groups[5].Value);
            status.PeakMiB=int.Parse(m.Groups[6].Value);
            status.Copies=int.Parse(m.Groups[7].Value);
            if(m.Groups[8].Success)
            {
                status.InitialWrites=long.Parse(m.Groups[8].Value);
                status.SkippedBytes=long.Parse(m.Groups[9].Value);
                // Avoid multiplying untrusted counters. The renderer counts
                // whole, tightly packed levels of 16 KiB through 16 MiB.
                if(status.InitialWrites>status.SkippedBytes/16384||
                    status.InitialWrites<(status.SkippedBytes+16777215)/16777216)return null;
            }
            if(status.PeakMiB>2048||(status.Copies==0&&status.PeakMiB!=0)||
                (status.Redraws>0&&status.PeakMiB==0))return null;
            return status;
        }
    }

    // Host reports logical bytes of absent DXT payload, never physical memory.
    // The compact history prefix is omitted for non-streamed and older sessions.
    internal struct TextureStatus
    {
        internal int Mode; // 0 off, 1 requested, 2 no eligible files, 3 active
        internal long Current,Peak,Restored,Errors;
        internal bool Prefetch;
        internal long Ready,Used,PeakUs;
        internal long Saved=>Ready+Used;
        internal long Direct=>Restored-Ready;
        internal bool Active=>Mode==3;
        internal string Setting=>Mode==0?Ui.T("关闭"):Mode==1?Ui.T("待确认"):Mode==2?Ui.T("常规加载"):Errors>0?Ui.T("恢复异常"):Prefetch?Ui.T("开启预取"):Ui.T("开启");
        internal string[] Export()=>new[]{Setting,Active?Peak.ToString():"",Active?Restored.ToString():"",Active?Errors.ToString():""};
        internal string[] Extra()=>Prefetch?new[]{Used.ToString(),Ready.ToString(),Direct.ToString(),PeakUs.ToString()}:new[]{"","","",""};
        internal bool Valid=>Mode>=0&&Mode<=3&&Current>=0&&Current<=Peak&&Peak<=(1L<<42)&&
            Restored>=0&&Restored<=1000000000&&Errors>=0&&Errors<=1000000000&&
            (Active||(Peak==0&&Restored==0&&Errors==0))&&
            (Prefetch?Active&&Ready>=0&&Ready<=Restored&&Used>=0&&Used<=1000000000&&PeakUs>=0&&PeakUs<=9999999999:
                Ready==0&&Used==0&&PeakUs==0);
        internal string Label=>Mode==1?Ui.T(" · 纹理待确认"):Mode==2?Ui.T(" · 纹理未匹配"):
            Active?(Errors>0?Ui.T(" · 纹理异常"):Prefetch?Ui.T(" · 纹理预取"):Ui.T(" · 纹理按需")):"";
        internal string Info(bool live)
        {
            if(!Active)return Mode==2?Ui.T("未找到可用贴图，已沿用常规加载。"):Mode==1?Ui.T("等待纹理读数。"):"";
            if(Prefetch&&Errors==0)
                return (live?Ui.T("已释放 "):Ui.T("释放峰值 "))+((live?Current:Peak)/1048576.0).ToString("N0")+
                    Ui.T(" MiB   ·   预取命中 ")+Saved.ToString("N0")+Ui.T(" 次   ·   同步补读 ")+Direct.ToString("N0")+Ui.T(" 次");
            return (live?Ui.T("按需纹理   ·   当前释放 "):Ui.T("按需纹理释放峰值 "))+
                ((live?Current:Peak)/1048576.0).ToString("N0")+Ui.T(" MiB   ·   恢复 ")+Restored.ToString("N0")+Ui.T(" 次")+
                (Errors>0?Ui.T("   ·   失败 ")+Errors.ToString("N0")+Ui.T(" 次"):"");
        }
        internal string Detail=>!Prefetch?"":Ui.T("\n提前备好并取用 ")+Used.ToString("N0")+Ui.T(" 次，后台读完后恢复 ")+
            Ready.ToString("N0")+Ui.T(" 次。\n单帧恢复最长 ")+(PeakUs/1000.0).ToString("N2")+Ui.T(" ms。");
        internal void Merge(TextureStatus other)
        {
            if(other.Mode<Mode||!other.Valid)return;
            Mode=other.Mode;Current=other.Current;Peak=Math.Max(Peak,other.Peak);
            Restored=Math.Max(Restored,other.Restored);Errors=Math.Max(Errors,other.Errors);
            Prefetch|=other.Prefetch;Ready=Math.Max(Ready,other.Ready);Used=Math.Max(Used,other.Used);PeakUs=Math.Max(PeakUs,other.PeakUs);
        }
        internal string Prefix()
        {
            if(!Valid)throw new InvalidDataException(Ui.T("纹理读数无效。"));
            if(Prefetch)return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "HD2:3,{0},{1},{2},{3},{4},{5}/",Peak,Restored,Errors,Ready,Used,PeakUs);
            return Mode==0?"":string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "HD1:{0},{1},{2},{3}/",Mode,Peak,Restored,Errors);
        }
        internal static bool ReadPrefix(ref string line,out TextureStatus status)
        {
            status=default(TextureStatus);
            bool isNew=line.StartsWith("HD2:",StringComparison.Ordinal);
            if(!isNew&&!line.StartsWith("HD1:",StringComparison.Ordinal))return true;
            var m=Regex.Match(line,isNew?
                @"\AHD2:(3),([0-9]{1,13}),([0-9]{1,10}),([0-9]{1,10}),([0-9]{1,10}),([0-9]{1,10}),([0-9]{1,10})/":
                @"\AHD1:([1-3]),([0-9]{1,13}),([0-9]{1,10}),([0-9]{1,10})/");
            if(!m.Success)return false;
            status=new TextureStatus {Mode=int.Parse(m.Groups[1].Value),Peak=long.Parse(m.Groups[2].Value),
                Restored=long.Parse(m.Groups[3].Value),Errors=long.Parse(m.Groups[4].Value)};
            if(isNew)
            {
                status.Prefetch=true;status.Ready=long.Parse(m.Groups[5].Value);
                status.Used=long.Parse(m.Groups[6].Value);status.PeakUs=long.Parse(m.Groups[7].Value);
            }
            if(!status.Valid||status.Prefix()!=m.Value)return false;
            line=line.Substring(m.Length);
            return true;
        }
        internal static TextureStatus Parse(string text)
        {
            if(string.IsNullOrEmpty(text))return default(TextureStatus);
            var matches=Regex.Matches(text,@"(?m)^(?:[0-9:.]{12} )?hd cold=[0-9]{1,5} bytes=([0-9]{1,13}) peak=([0-9]{1,13}) candidates=[0-9]+ checks=[0-9]+ matched=[0-9]+ evicted=[0-9]+ idle=[0-9]+ restored=([0-9]{1,10}) restoredBytes=[0-9]+ expired=[0-9]+ longestUs=[0-9]+ errors=([0-9]{1,10})\r?\n");
            if(matches.Count==0)return new TextureStatus {Mode=text.Contains("hd bypass ")?2:0};
            var m=matches[matches.Count-1];
            var status=new TextureStatus {Mode=3,Current=long.Parse(m.Groups[1].Value),Peak=long.Parse(m.Groups[2].Value),
                Restored=long.Parse(m.Groups[3].Value),Errors=long.Parse(m.Groups[4].Value)};
            // Join only the immediately preceding line. A partial later report
            // must not attach different counters to an earlier measurement.
            int start=Math.Max(0,m.Index-280);
            var extra=Regex.Match(text.Substring(start,m.Index-start),
                @"(?:^|\n)(?:[0-9:.]{12} )?hd prefetch requests=([0-9]{1,10}) ready=([0-9]{1,10}) prepared=([0-9]{1,10}) used=([0-9]{1,10}) fallback=([0-9]{1,10}) bytes=[0-9]{1,20} peakUs=([0-9]{1,10})\r?\n\z");
            if(extra.Success)
            {
                status.Prefetch=true;status.Ready=long.Parse(extra.Groups[2].Value);
                status.Used=long.Parse(extra.Groups[4].Value);status.PeakUs=long.Parse(extra.Groups[6].Value);
                if(status.Ready>long.Parse(extra.Groups[1].Value)||status.Used>long.Parse(extra.Groups[3].Value)||
                    status.Direct!=long.Parse(extra.Groups[5].Value))return default(TextureStatus);
            }
            return status.Valid?status:default(TextureStatus);
        }
    }

    // The client writes a complete integer-only record every second. Ignore
    // partial writes, pre-reset samples and invalid/overflowing counters.
    internal sealed class FrameSample
    {
        internal long Frames,Fps10,Low10,FrameUs,P99Us,WaitUs,PresentUs,Batches10,Skipped,Uploads;
        internal static FrameSample Parse(string tail,TimeSpan? clock=null)
        {
            if(string.IsNullOrEmpty(tail))return null;
            int reset=tail.LastIndexOf("perf-reset",StringComparison.Ordinal);
            if(reset>=0)tail=tail.Substring(reset);
            var found=Regex.Matches(tail,@"(?m)^(?:[0-9:.]{12} )?perf n=(\d{1,4}) fps10=(\d{1,9}) low10=(\d{1,9}) us=(\d{1,12}) p99=(\d{1,12}) sync=(\d{1,12}) swap=(\d{1,12}) batches10=(\d{1,10}) saved=(\d{1,16}) uploads=(\d{1,16})\r?\n");
            for(int i=found.Count-1;i>=0;i--)
            {
                var m=found[i];long[] v=new long[10];
                for(int j=0;j<v.Length;j++)if(!long.TryParse(m.Groups[j+1].Value,out v[j]))return null;
                if(v[0]<1||v[0]>8192||v[3]==0||v[4]==0||v[6]>v[5]||v[2]>v[1])continue;
                if(clock.HasValue)
                {
                    TimeSpan stamp;
                    if(!TimeSpan.TryParseExact(m.Value.Substring(0,12),@"hh\:mm\:ss\.fff",System.Globalization.CultureInfo.InvariantCulture,out stamp))continue;
                    var age=(clock.Value-stamp).TotalSeconds;
                    if(age< -43200)age+=86400;
                    if(age>6||age< -1)return null;
                }
                return new FrameSample {Frames=v[0], Fps10=v[1], Low10=v[0]>=100?v[2]:0, FrameUs=v[3],
                    P99Us=v[4],WaitUs=v[5],PresentUs=v[6],Batches10=v[7],Skipped=v[8],Uploads=v[9]};
            }
            return null;
        }
    }

    // VirtualQueryEx reads region metadata only. An opt-in local crowd session
    // also checks the loaded module path. No game memory is modified.
    internal sealed class RenderSample
    {
        internal const long Limit=1L<<32;
        internal int Game, Host, Pool, Stack;
        internal TextureStatus Texture;
        internal WarmupStatus Warmup;
        internal string Materials="";
        internal MapStart.Phase MapPhase;
        bool stackRegion;
        internal long Used, MaxFree, HostPrivate, Frames, Draws, Errors, Transfer, Resources, Created;
        internal bool HasAddress, Vulkan, Standalone, StockLab;
        internal HordePulse Horde;
        internal HordePlan Plan;
        internal FrameSample Performance;
        internal FrameTotals Total;
        internal bool Running => Game!=0;
        internal bool Paired => Host!=0;
        internal bool Tight => HasAddress&&(MaxFree<64L*1048576||Used>Limit*.9);
        [StructLayout(LayoutKind.Explicit,Size=48)]
        struct MemoryInfo
        {
            [FieldOffset(0)]public long Start;
            [FieldOffset(8)]public long Allocation;
            [FieldOffset(24)]public long Length;
            [FieldOffset(32)]public uint State;
            [FieldOffset(36)]public uint Protect;
            [FieldOffset(40)]public uint Type;
        }
        [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,int id);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder name,ref int characters);
        [DllImport("kernel32.dll")]static extern UIntPtr VirtualQueryEx(IntPtr process,IntPtr at,out MemoryInfo info,UIntPtr capacity);
        static bool Matches(IntPtr handle,string file)
        {
            int size=1024;var b=new StringBuilder(size);
            return handle!=IntPtr.Zero && QueryFullProcessImageNameW(handle,0,b,ref size) && Library.Ignore.Equals(file,b.ToString());
        }
        void Regions(IntPtr handle)
        {
            long free=0,largest=0,guarded=-1;
            for(long pos=0;pos<Limit;)
            {
                MemoryInfo info;
                if(VirtualQueryEx(handle,new IntPtr(pos),out info,(UIntPtr)48)==UIntPtr.Zero || info.Start!=pos ||
                    info.Length<4096 || info.Length>long.MaxValue-pos)return;
                long end=Math.Min(Limit,pos+info.Length);
                if(info.State==0x10000){free+=end-pos;largest=Math.Max(largest,end-pos);}
                // Corroborate the checked image with a live, guarded 2 MiB
                // private allocation. No claim about the exact thread's ESP.
                if(info.State==0x1000&&info.Type==0x20000&&info.Allocation>0)
                {
                    if((info.Protect&0x100)!=0)guarded=info.Allocation;
                    else if(guarded==info.Allocation&&end-guarded==GameStack.Capacity)stackRegion=true;
                }
                pos=end;
            }
            HasAddress=true;Used=Limit-free;MaxFree=largest;
        }
        internal static RenderSample Read(RenderBridge bridge,bool confirmAddons=false)
        {
            var sample=new RenderSample();
            var all=Process.GetProcessesByName("left4dead2");
            try
            {
                foreach(var p in all)
                {
                    IntPtr h=OpenProcess(0x0400,false,p.Id);
                    try
                    {
                        if(!Matches(h,bridge.Executable))continue;
                        sample.Game=p.Id;sample.Regions(h);break;
                    }
                    finally{if(h!=IntPtr.Zero)CloseHandle(h);}
                }
            }
            finally{foreach(var p in all)p.Dispose();}
            if(!sample.Running)return sample;
            if(!bridge.Pending){sample.Standalone=true;return sample;}
            try
            {
                CrowdPool pool;
                GameStack stack;
                var lab=bridge.Lab(out pool,out stack,out var mount,out var mapStart);
                // Only the background monitor uses this for interactive comparisons.
                // The separate guardian checks the final list once after exit.
                if(confirmAddons)
                {
                    sample.Materials=mount?.Report()??"";
                    if(mapStart!=null)sample.MapPhase=mapStart.Observe();
                }
                if(stack!=null)sample.Stack=sample.stackRegion&&stack.Active?2:1;
                if(pool!=null)sample.Pool=pool.Loaded(sample.Game)?2:1;
                if(lab!=null||pool!=null||mapStart!=null)
                {
                    // Native labs have a protected script ticket, but no renderer or saved DLL.
                    sample.StockLab=!SafeFiles.Exists(bridge.StockPath)&&!SafeFiles.Exists(bridge.HostPath);
                    sample.Plan=lab?.Plan;sample.Horde=lab?.Pulse();
                    if(sample.StockLab)return sample;
                }
            }
            catch(Exception){ /* The guardian can be restoring files, or the game between writes. */ }
            var log=Path.Combine(bridge.Folder,"host.log");
            if(!SafeFiles.Exists(log))return sample;
            string text=RenderBridge.Tail(log);
            var hosts=Process.GetProcessesByName("DeskRender64");
            try
            {
                foreach(var p in hosts)
                {
                    var h=OpenProcess(0x1000,false,p.Id);
                    try
                    {
                        if(!Matches(h,bridge.HostPath))continue;
                        sample.HostPrivate=p.PrivateMemorySize64;sample.Host=p.Id;break;
                    }
                    finally{if(h!=IntPtr.Zero)CloseHandle(h);}
                }
            }
            finally{foreach(var p in hosts)p.Dispose();}
            if(!sample.Paired)return sample;
            sample.Vulkan=SafeFiles.Exists(bridge.VulkanPath);
            var client=Path.Combine(bridge.Folder,"client.log");
            try
            {
                if(SafeFiles.Exists(client))
                {
                    string tail=RenderBridge.Tail(client);
                    sample.Performance=FrameSample.Parse(tail,DateTime.Now.TimeOfDay);
                    sample.Total=FrameTotals.Parse(tail);
                }

            }
            catch(IOException) { } // Renderer can finish and restore its files while sampling.
            sample.Texture=TextureStatus.Parse(text);
            if(!sample.Vulkan&&sample.Texture.Mode==0)sample.Warmup=WarmupStatus.Parse(text);
            var match=Regex.Matches(text,@"(?:(?<api>api=Vulkan|api=D3D9) )?frames=(\d+) draws=(\d+) calls=\d+ batches=\d+ live=(\d+) created=(\d+) upload=(\d+) [^\r\n]*?errors=(\d+)\r?\n").Cast<Match>().LastOrDefault();
            if(match!=null)
            {
                sample.Vulkan=match.Groups["api"].Value=="api=Vulkan";
                long.TryParse(match.Groups[1].Value,out sample.Frames);
                long.TryParse(match.Groups[2].Value,out sample.Draws);
                long.TryParse(match.Groups[3].Value,out sample.Resources);
                long.TryParse(match.Groups[4].Value,out sample.Created);
                long.TryParse(match.Groups[5].Value,out sample.Transfer);
                long.TryParse(match.Groups[6].Value,out sample.Errors);
            }
            return sample;
        }
    }
}
