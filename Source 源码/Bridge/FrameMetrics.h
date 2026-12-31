// Times and counters live on the submitting thread under Channel::gate. A sync wait
// includes the remote work, scheduling, driver and Present. It is not pure IPC latency.
#pragma once
#include "Protocol.h"
namespace desk {
inline Wide tickRate(){
    LARGE_INTEGER hz{};QueryPerformanceFrequency(&hz);return Wide(hz.QuadPart);
}
struct FrameMetrics {
    static constexpr U capacity=8192;
    struct Row {
        Wide end,elapsed,wait,present;
        U batches,skips,uploads;
    };
    struct Totals {
        Wide elapsed=0,wait=0,present=0,skips=0,uploads=0,batches=0;
        U count=0;
        Wide slowTotal=0,slowCount=0,p99=0;
    };
    // Persistent run totals never reuse the overlapping rolling window. Include
    // loading stalls, but never invent an interval between two different devices.
    Wide frames=0,elapsed=0,waited=0,syncs=0,slow=0,stalls=0;
    U width=0,height=0,changes=0;
    void screen(U w,U h){
        if(width && (width!=w || height!=h))++changes;
        width=w;height=h;
    }
    std::array<Row,capacity> history{};
    std::array<Wide,capacity> ordered{};
    std::array<Wide,U(Op::Count)+1> costs{};
    std::array<U,U(Op::Count)+1> reasons{};
    Wide hz=tickRate(),previous=0,last=0,waiting=0,blockingPresent=0;
    U next=0,valid=0,count=0,skipped=0,uploads=0;
    bool trace=false;
    Handle file;
    bool extended=false,activity=false;
    // Only recorded with -desk-frames -desk-replay. Host time includes the driver.
    // A head start is a wall-time overlap opportunity, not CPU time saved.
    struct Detail {
        Wide host=0,swap=0,headStart=0,join=0,query=0,loading=0,evict=0;
        U parts=0,events=0,pending=0;
        // From the previous Present to the first batch, not time spent in
        // a single API. Explicit rectangles can also cover a whole level.
        Wide sent=0,received=0,rectStart=0,rectEnd=0,rectWait=0,rectBytes=0;
        U rects=0;
        static Wide since(Wide point,Wide begin){return point>begin?point-begin:0;}
        void region(Wide start,Wide end,U bytes){
            if(!rects)rectStart=start;
            ++rects;rectEnd=end;rectWait+=end-start;rectBytes+=bytes;
        }
        void batch(const ReplayClock& c,Op op,Wide blocked,Wide returned,Wide joinStart){
            if(!received)received=c.begin;
            host+=c.end-c.begin;swap+=c.swap;
            if(op==Op::Result)query+=blocked;
            // Time the entire exchange that ended in this call, never
            // attribute preceding queued work to an individual driver API.
            if(op==Op::Lock||op==Op::Level||(op>=Op::MakeTex&&op<=Op::MakeState))loading+=blocked;
            if(op==Op::Evict)evict+=blocked;
            if(returned){
                ++parts;join+=blocked;
                Wide end=std::min(c.end,joinStart),begin=std::max(c.begin,returned);
                if(end>begin)headStart+=end-begin;
            }
        }
    } detail;
    struct Snapshot {
        Wide upload=0,readback=0,objects=0,offered=0,answers=0;
        PreparationClock prep{};
    } before,diff;
    // Published by the renderer at Present, before the reply. Subtract
    // totals at consecutive frame boundaries; reset starts a new baseline.
    void progress(const Counters& c,const PreparationClock& p,Wide offered,Wide answers){
        Snapshot now{c.upload,c.readback,c.totalObjects,offered,answers,p};
        diff={now.upload-before.upload,now.readback-before.readback,now.objects-before.objects,
            offered-before.offered,answers-before.answers,{p.images-before.prep.images,p.buffers-before.prep.buffers,
            p.work-before.prep.work,p.overlap-before.prep.overlap}};
        before=now;
    }
    std::array<char,32768> csv{};
    U pos=0;
    Wide us(Wide n)const{return (n/hz)*1000000+((n%hz)*1000000+hz/2)/hz;}
    template<class Sink>void summary(Sink& log){
        if(frames&&width&&height)
            log.say("session frames=%llu us=%llu wait=%llu syncs=%llu slow=%llu stalls=%llu size=%ux%u changes=%u",
                frames,us(elapsed),us(waited),syncs,slow,stalls,width,height,changes);
    }
    void drain(Log* target=nullptr){
        if(file.h&&pos){
            if(target)target->raw(file,csv.data(),pos);
            else WriteQueue::direct(file,csv.data(),pos);
        }
        pos=0;
    }
    // Raw intervals are opt-in for development runs only. No system or account data.
    void record(const std::wstring& dir,bool replay=false,bool loads=false){
        HANDLE h=CreateFileW((dir+L"\\frames.csv").c_str(),GENERIC_WRITE,FILE_SHARE_READ,
            nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
        if(h==INVALID_HANDLE_VALUE)return;
        file.reset(h);
        extended=replay;activity=extended&&loads;
        pos=U(sprintf_s(csv.data(),csv.size(),"present_qpc,delta_us,wait_us,present_wait_us,batches,skips,uploads,hz%s%s\r\n",
            extended?",early,early_wait_us,host_us,host_present_us,head_start_us,query_wait_us,events,pending":"",
            activity?",resource_wait_us,evict_wait_us,upload_bytes,readback_bytes,created,offers,direct_replies,image_hints,buffer_hints,hint_us,overlap_us,send_us,host_start_us,rects,rect_begin_us,rect_end_us,rect_wait_us,rect_bytes":""));
    }
    ~FrameMetrics(){drain();}
    void sync(Op reason,Wide delta){
        waiting+=delta;++count;
        if(reason==Op::Present)blockingPresent+=delta;
        if(trace){costs[U(reason)]+=delta;++reasons[U(reason)];}
    }
    void clear(){
        count=skipped=uploads=0;waiting=blockingPresent=0;detail={};
    }
    void reset(){
        clear();next=valid=0;previous=last=0;
        costs.fill(0);reasons.fill(0);
    }
    Totals collect(Wide now){
        Totals t{};
        for(U i=0;i<valid;++i){
            const auto& r=history[(next+capacity-1-i)%capacity];
            // Do not carry a partly expired map-load or suspend gap into a new window.
            if(now-r.end>=5*hz || r.elapsed>5*hz-(now-r.end))break;
            t.wait+=r.wait;t.present+=r.present;t.elapsed+=r.elapsed;t.batches+=r.batches;
            t.skips+=r.skips;t.uploads+=r.uploads;ordered[t.count++]=r.elapsed;
        }
        if(!t.count)return t;
        // The 1% low is 1 / mean duration of the slowest ceil(N/100) intervals.
        std::sort(ordered.begin(),ordered.begin()+t.count);
        t.p99=ordered[(99*t.count+99)/100-1];
        if(t.count>=100){
            t.slowCount=(t.count+99)/100;
            for(U i=0;i<t.slowCount;i++)t.slowTotal+=ordered[t.count-1-i];
        }
        return t;
    }
    void report(Log& target,Wide now){
        Log::Sample log(target);
        summary(log);
        auto t=collect(now);if(!t.count||!t.elapsed)return;
        Wide fps10=(10*hz*t.count+t.elapsed/2)/t.elapsed;
        Wide low10=t.slowTotal?(10*hz*t.slowCount+t.slowTotal/2)/t.slowTotal:0;
        log.say("perf n=%u fps10=%llu low10=%llu us=%llu p99=%llu sync=%llu swap=%llu batches10=%llu saved=%llu uploads=%llu",
            t.count,fps10,low10,us(t.elapsed)/t.count,us(t.p99),us(t.wait)/t.count,us(t.present)/t.count,
            (10*t.batches+t.count/2)/t.count,t.skips,t.uploads);
        if(trace){
            char line[900]{};U n=0;
            for(U i=0;i<reasons.size()&&n<sizeof(line)-48;i++)if(reasons[i])
                n+=U(sprintf_s(line+n,sizeof(line)-n," %u:%u/%llu",i,reasons[i],us(costs[i])));
            log.say("flush count/us%s",line);
            costs.fill(0);reasons.fill(0);
        }
        drain(&target);
    }
    void finish(Log& log,Wide now){
        if(previous&&now>previous){
            Row r{now,now-previous,waiting,blockingPresent,count,skipped,uploads};
            ++frames;elapsed+=r.elapsed;waited+=r.wait;syncs+=r.batches;
            if(r.elapsed>hz/60)++slow;
            if(r.elapsed>hz/30)++stalls;
            history[next]=r;next=(next+1)%capacity;valid=std::min(capacity,valid+1);
            if(file.h){
                if(pos+(activity?768:extended?384:200)>csv.size())drain(&log);
                pos+=U(sprintf_s(csv.data()+pos,csv.size()-pos,"%llu,%llu,%llu,%llu,%u,%u,%u,%llu%s",
                    now,us(r.elapsed),us(r.wait),us(r.present),r.batches,r.skips,r.uploads,hz,extended?"":"\r\n"));
                if(extended)pos+=U(sprintf_s(csv.data()+pos,csv.size()-pos,
                    ",%u,%llu,%llu,%llu,%llu,%llu,%u,%u%s",
                    detail.parts,us(detail.join),us(detail.host),us(detail.swap),us(detail.headStart),
                    us(detail.query),detail.events,detail.pending,activity?"":"\r\n"));
                if(activity)pos+=U(sprintf_s(csv.data()+pos,csv.size()-pos,
                    ",%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%llu,%u,%llu,%llu,%llu,%llu\r\n",
                    us(detail.loading),us(detail.evict),diff.upload,diff.readback,diff.objects,diff.offered,diff.answers,
                    diff.prep.images,diff.prep.buffers,us(diff.prep.work),us(diff.prep.overlap),
                    us(detail.since(detail.sent,previous)),us(detail.since(detail.received,previous)),detail.rects,
                    us(detail.since(detail.rectStart,previous)),us(detail.since(detail.rectEnd,previous)),
                    us(detail.rectWait),detail.rectBytes));
            }
            if(now-last>=hz){report(log,now);last=now;}
        }else{last=now;costs.fill(0);reasons.fill(0);}
        clear();previous=now;
    }
};
}
