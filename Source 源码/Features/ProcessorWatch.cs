using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace L4D2Desk
{
    // A hint for a sustained change in the same session. It cannot diagnose
    // heat, power limits or the cause of a single hitch. Retain no time series.
    internal sealed class ProcessorTrend
    {
        int game,host,low;
        long lastTime,lastUs,firstLow;
        bool baseline;
        internal bool Seen {get;private set;}
        internal void Break()
        {
            lastTime=lastUs=0;low=0;
        }
        internal void Observe(RenderSample s,long now,double performance)
        {
            if(Seen)return;
            if(s==null||!s.Paired||!s.Running){Break();return;}
            if(s.Game!=game||s.Host!=host)
            {
                game=s.Game;host=s.Host;baseline=false;Break();
            }
            var p=s.Performance;
            // Ignore startup, a single loading frame, a missing counter,
            // incomplete rolling windows and telemetry that has stopped.
            if(p==null||s.Total==null||!(performance>0&&performance<1000)||
                p.Frames*p.FrameUs<3500000||p.Frames*p.FrameUs>5100000||p.Fps10<=0)
            {Break();return;}
            if(s.Total.Us<=lastUs){Break();return;}
            if(lastTime==0||now-lastTime<900||now-lastTime>3500||s.Total.Us-lastUs>4000000)low=0;
            lastTime=now;lastUs=s.Total.Us;
            if(performance>=80&&p.Fps10>=500)baseline=true;
            if(!baseline||performance>=40||p.Fps10>=400){low=0;return;}
            if(low++==0)firstLow=now;
            if(low>=3&&now-firstLow>=2800)Seen=true;
        }
    }

    // Owned by a single Desktop launch. Poll the local Windows aggregate
    // independently of the game and of the restoration worker. At most one
    // read can be in flight. All continuations return to the WPF dispatcher.
    internal sealed class ProcessorWatch : IDisposable
    {
        readonly ProcessorTrend trend=new ProcessorTrend();
        readonly ProcessorCounter counter=new ProcessorCounter();
        bool reading,closed;
        int interval;
        internal bool Seen=>trend.Seen;
        internal async Task Sample(RenderSample state,bool inFront,long now)
        {
            if(closed||Seen)return;
            if(!inFront||!state.Paired||state.Performance==null||state.Total==null||reading)
            {
                ++interval;trend.Break();return;
            }
            reading=true;
            int token=interval;
            try
            {
                var ratio=await Task.Run(()=>counter.Read());
                if(!closed&&token==interval)trend.Observe(state,now,ratio);
            }
            catch(Exception){closed=true;} // Optional measurement. Never affect launch or exit.
            finally
            {
                reading=false;
                if(closed||Seen)Dispose();
            }
        }
        public void Dispose()
        {
            closed=true;
            if(!reading)counter.Dispose();
        }
    }

    internal sealed class ProcessorCounter : IDisposable
    {
        // Windows PDH_FMT_COUNTERVALUE contains a DWORD followed by an
        // aligned union. Use English counter paths even on localized Windows.
        [StructLayout(LayoutKind.Explicit,Size=16)]
        struct Value
        {
            [FieldOffset(0)] internal uint Status;
            [FieldOffset(8)] internal double Number;
        }
        const uint AsDouble=0x200,NoCap100=0x8000;
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("pdh.dll",ExactSpelling=true)]
        static extern uint PdhOpenQueryW(IntPtr source,UIntPtr data,out IntPtr query);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("pdh.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern uint PdhAddEnglishCounterW(IntPtr query,string path,UIntPtr data,out IntPtr counter);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("pdh.dll",ExactSpelling=true)]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("pdh.dll",ExactSpelling=true)]
        static extern uint PdhGetFormattedCounterValue(IntPtr counter,uint format,IntPtr type,out Value result);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("pdh.dll",ExactSpelling=true)]
        static extern uint PdhCloseQuery(IntPtr query);
        IntPtr query,counter;
        internal double Read()
        {
            bool first=query==IntPtr.Zero;
            if(first)
            {
                IntPtr handle;
                if(PdhOpenQueryW(IntPtr.Zero,UIntPtr.Zero,out handle)!=0||handle==IntPtr.Zero)
                    throw new InvalidOperationException();
                query=handle;
                if(PdhAddEnglishCounterW(query,@"\Processor Information(_Total)\% Processor Performance",UIntPtr.Zero,out counter)!=0)
                    throw new InvalidOperationException();
            }
            if(PdhCollectQueryData(query)!=0)throw new InvalidOperationException();
            Value value;
            if(first||PdhGetFormattedCounterValue(counter,AsDouble|NoCap100,IntPtr.Zero,out value)!=0||
                value.Status>1||value.Number<=0)return double.NaN;
            return value.Number;
        }
        public void Dispose()
        {
            if(query==IntPtr.Zero)return;
            try{PdhCloseQuery(query);}catch(Exception){}
            query=counter=IntPtr.Zero;
        }
    }
}
