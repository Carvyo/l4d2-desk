#pragma once
#include "Objects.h"

namespace desk {
// One small time slice after a successful Present. The client publishes its
// timestamp with the command, so a slow hint that fits into real idle time is
// distinguishable from one that may have delayed the next submit.
struct HintPace {
    static constexpr U MiB=1024*1024;
    static constexpr U maxImage=24*MiB, regular=8*MiB, loadingSlice=32*MiB;
    Wide hz;
    Wide until=0,last=0,end=0,gap=0,overlap=0,peakOverlap=0,overlaps=0,cooldowns=0;
    U strikes=0;
    bool stopped=false;
    explicit HintPace(Wide rate):hz(rate){}
    // Coarse tiers only. D3D9 reports an estimate, not an allocation promise.
    static Wide allowance(U freeBytes){
        if(freeBytes<768*MiB)return 0;
        if(freeBytes<1536*MiB)return 192*MiB;
        if(freeBytes<2048*MiB)return 768*MiB;
        return 2048ull*MiB;
    }
    void next(Wide submitted,Wide frame){
        if(!last)return;
        gap=submitted>last?submitted-last:0;
        last=0;
        if(!end||submitted>=end||!submitted)return;
        auto cost=end-submitted;
        ++overlaps;overlap+=cost;peakOverlap=std::max(peakOverlap,cost);
        if(cost>=hz/4000){
            ++cooldowns;
            until=frame+(cost>=hz/125?60:cost>=hz/500?8:2);
            if(cost>=hz/125)++strikes;
            if(cost>=hz/40||strikes>=3)stopped=true;
        }
    }
    bool offer(Wide frame,Wide time,bool observed=false){
        last=time;end=0;
        return !stopped&&frame>=until&&(observed||gap>=hz/1000);
    }
    bool fits(U spent,U bytes)const{
        if(bytes>regular)return !spent&&bytes<=maxImage&&gap>=hz/200;
        return spent<=regular-bytes;
    }
    Wide budget()const{return std::min(hz/500,gap/5);}
};
// Respect an explicit eviction. Don't ask for old resources on loading
// screens. Wait for real drawing to resume, and never compete with a second
// eviction. A Reset or a failed eviction cancels the whole plan instead.
struct SceneGate {
    Wide first=0,draws=0;
    U consecutive=0;
    void wait(Wide frame,Wide total){first=frame+8;draws=total;consecutive=0;}
    bool open(bool success,Wide frame,Wide total){
        if(!first)return true;
        if(success&&total>=draws+128)++consecutive;else consecutive=0;
        draws=total;
        if(frame<first||consecutive<3)return false;
        first=0;
        return true;
    }
};
// A loading screen often polls its event query immediately after Present
// and then spends the rest of the frame elsewhere. Only use a measured
// gap *after* a completed query. Repeated evictions restart the quiet period.
struct LoadGap {
    enum class Stage { Inactive, Presented, Poll, Waiting, Preparing };
    Stage stage=Stage::Inactive;
    bool armed=false;
    void plan(U count){armed=count>=512;stage=Stage::Inactive;}
    void present(bool ok,bool resumed){
        if(!ok||resumed)armed=false;
        stage=armed?Stage::Presented:Stage::Inactive;
    }
    void begin(){
        stage=stage==Stage::Presented?Stage::Poll:Stage::Inactive;
    }
    void end(Wide frame,const SceneGate& gate,bool success){
        // SceneGate's first frame is eight presents after the last purge.
        if(stage==Stage::Poll&&success&&gate.first&&!gate.consecutive&&
            frame>=gate.first+42&&frame<=gate.first+440)stage=Stage::Waiting;
    }
    bool waiting()const{return stage==Stage::Waiting;}
    bool preparing()const{return stage==Stage::Preparing;}
    bool timeout(){
        if(!waiting())return false;
        stage=Stage::Preparing;
        return true;
    }
};
// Prepare static textures and buffers on the D3D9 device thread between
// frames. Queue entries carry only a monotonic object ID and the low 32
// bits of the frame number. No extra resource copy, pool change or AddRef.
class SceneWarmup {
    static constexpr U MiB=HintPace::MiB, capacity=8192;
    struct Entry { U id,born; };
    std::array<Entry,capacity> ring{};
    Objects& objects;
    static Wide frequency(){
        LARGE_INTEGER f{};QueryPerformanceFrequency(&f);return Wide(f.QuadPart);
    }
    HintPace pace{frequency()};
    SceneGate gate{};
    Wide requeued=0,reused=0;
    LoadGap loading{};
    Wide primeSlots=0,primedInGap=0,completed=0;
    Wide buffers=0,buffersAfterEvict=0,primed=0,bufferBytes=0;
    U texturesLeft=0;
    Wide frame=0,deadline=0,checkAt=0,nextCheck=0,ceiling=0,peakBytes=0;
    Wide planned=0,submitted=0,used=0,longest=0,limited=0,spent=0;
    U head=0,count=0,slice=0,left=0,minRoom=UINT32_MAX;
    bool armed=false,ready=false,measured=false;
    Resource* parent(U id,U& level)const{
        auto r=objects.find(id);
        if(r&&r->plan.parent){
            level=r->plan.level;
            r=objects.find(r->plan.parent);
        }
        return r;
    }
    void pop(){head=(head+1)%capacity;--count;}
    void clear(){head=count=left=0;armed=ready=false;}
    void enqueue(U id){
        if(!count)pace.gap=0;
        if(count==capacity)pop();
        ring[(head+count++)%capacity]={id,U(frame)};
    }
public:
    bool enabled=false,scene=false,recording=false;
    explicit SceneWarmup(Objects& registry):objects(registry){}
    void cancel(){clear();loading={};objects.clearHints();checkAt=0;pace.last=pace.gap=0;gate={};}
    void evicted(){
        if(pace.stopped)return;
        clear();checkAt=0;pace.last=pace.gap=0;
        gate.wait(frame,objects.stats.draws);
        objects.evicted(U(frame),[&](U id,Kind kind){
            enqueue(id);
            if(Objects::buffer(kind))++buffersAfterEvict;else ++requeued;
        });
        loading.plan(count);
        if(loading.armed){
            // Eliminate hash order. All entries have the same age here.
            std::sort(ring.begin(),ring.begin()+count,[](const Entry& a,const Entry& b){return a.id<b.id;});
        }
    }
    void reset(){cancel();scene=recording=false;}
    static U size(const Meta& m){return m.kind==Kind::Vertex?m.vertex.Size:m.index.Size;}
    void buffer(const Meta& m){
        if(pace.stopped||size(m)<256||size(m)>2*MiB)return;
        bool vertex=m.kind==Kind::Vertex;
        auto pool=vertex?m.vertex.Pool:m.index.Pool;
        auto usage=vertex?m.vertex.Usage:m.index.Usage;
        if(pool!=D3DPOOL_MANAGED||(usage&~U(D3DUSAGE_WRITEONLY)))return;
        auto r=objects.find(m.id);
        if(r)r->plan.pending=1;
    }
    // Write-only buffers usually arrive in a single Upload packet. Any
    // partial update, second edit, binding or explicit hint vetoes a new one.
    void upload(Resource& r,const Args& a,U n,HRESULT hr){
        auto& p=r.plan;
        if(!p.pending&&!p.bytes)return;
        if(FAILED(hr)||pace.stopped||p.pending!=1||p.locked||a[1]||n!=size(r.info)||(a[2]&~U(D3DLOCK_NOSYSLOCK))){
            objects.discard(r);return;
        }
        p.bytes=n;p.pending=0;
        enqueue(r.info.id);++buffers;
    }
    void created(const Meta& m){
        if(pace.stopped||m.kind!=Kind::Tex||m.surface.Pool!=D3DPOOL_MANAGED||m.surface.Usage||
            !m.levels||m.levels>16||Wide(m.surface.Width)*m.surface.Height<128u*128u)return;
        auto r=objects.find(m.id);
        if(r)r->plan.pending=(1u<<m.levels)-1;
    }
    void child(U id,U level,U view){
        auto r=objects.find(id);
        if(r&&(r->plan.pending||r->plan.bytes)){
            auto sub=objects.find(view);
            if(sub){sub->plan.parent=id;sub->plan.level=level;}
        }
    }
    void ignore(U id){
        U level=0;
        auto r=parent(id,level);
        if(r)objects.discard(*r);
    }
    void lock(const Args& a,U n,bool full){
        U level=a[1];
        auto r=parent(a[0],level);
        if(!r)return;
        auto& p=r->plan;
        if(!p.pending&&!p.bytes)return;
        if(!full||(a[3]&~U(D3DLOCK_NOSYSLOCK))||level>=16||!(p.pending&(1u<<level))||
                (p.locked&(1u<<level))||n>HintPace::maxImage-p.bytes){
            objects.discard(*r);return;
        }
        p.locked|=1u<<level;p.bytes+=n;
    }
    void unlock(const Args& a,HRESULT hr){
        U level=a[1];
        auto r=parent(a[0],level);
        if(!r)return;
        auto& p=r->plan;
        if(!p.pending&&!p.bytes)return;
        if(FAILED(hr)||a[3]||level>=16||!(p.locked&(1u<<level))){objects.discard(*r);return;}
        p.locked&=~(1u<<level);p.pending&=~(1u<<level);
        if(p.pending)return;
        bool geometry=Objects::buffer(r->info.kind);
        if(pace.stopped||(!geometry&&p.bytes<16*1024)){p={};return;}
        p.filled=U(frame);
        enqueue(r->info.id);
        if(geometry)++buffers;else ++planned;
    }
    void beginBatch(Wide sent){
        pace.next(sent,frame);
        left=0;ready=false;loading.begin();
        if(pace.stopped&&count)clear();
    }
    void present(bool ok,Wide now){
        frame=now;
        bool live=gate.open(ok,now,objects.stats.draws);
        loading.present(ok,live);
        ready=ok&&live&&!scene&&!recording&&!pace.stopped&&(armed||count>=8);
    }
    void endBatch(bool complete){
        loading.end(frame,gate,complete&&scene&&!recording&&count&&!pace.stopped&&frame>=pace.until);
    }
    bool waitingForGap()const{return loading.waiting();}
    void timeout(){
        if(!loading.timeout())return;
        ++primeSlots;
        ready=true;
        acknowledged();
    }
    void acknowledged(){
        if(!ready)return;
        armed=true;
        if(!pace.offer(frame,ticks(),loading.preparing()))return;
        // The budget limits when the next call may start. An in-progress
        // driver call cannot be interrupted; next() measures any overrun.
        left=96;texturesLeft=loading.preparing()?64:12;slice=0;deadline=0;
    }
    bool work()const{return left!=0&&count!=0;}
    // Called on a timeout *instead of* consuming an auto-reset command event
    // out of band. Recheck the wait set after each indivisible driver call.
    void idle(IDirect3DDevice9* d){
        const auto start=ticks();
        if(deadline&&start>=deadline){left=0;return;}
        tryOne(d,start);
        pace.end=ticks();
        longest=std::max(longest,pace.end-start);spent+=pace.end-start;
        if(pace.end>=deadline||slice>=(loading.preparing()?HintPace::loadingSlice:HintPace::regular))left=0;
    }
    void tryOne(IDirect3DDevice9* d,Wide start){
        if(!deadline)deadline=start+(loading.preparing()?pace.hz/200:pace.budget());
        if(used>=checkAt||frame>=nextCheck){
            U room=d->GetAvailableTextureMem();
            measured=true;minRoom=std::min(minRoom,room);
            ceiling=HintPace::allowance(room);
            if(!ceiling){++limited;pace.until=frame+180;clear();return;}
            checkAt=used+32*MiB;nextCheck=frame+120;
        }
        for(U attempt=0;attempt<32&&count;++attempt){
            auto e=ring[head];
            auto r=objects.find(e.id);
            if(!r||!r->ptr||!r->plan.bytes||r->plan.pending||r->plan.hinted||r->plan.mirrored||r->plan.bound||U(frame)-e.born>3600){pop();continue;}
            // No speculative refill on a constrained device.
            const bool geometry=Objects::buffer(r->info.kind);
            if(!geometry&&r->plan.refill&&ceiling<2048ull*MiB){pop();continue;}
            if(!geometry&&!texturesLeft){left=0;return;}
            U bytes=r->plan.bytes;
            if(!loading.preparing()&&bytes>HintPace::regular&&pace.gap<pace.hz/200){pop();continue;}
            if((loading.preparing()?(slice+bytes>HintPace::loadingSlice):!pace.fits(slice,bytes))||ticks()>=deadline){left=0;return;}
            if(objects.hinted+bytes>ceiling){++limited;pace.until=frame+120;clear();return;}
            r->plan.hinted=true;objects.hinted+=bytes;
            peakBytes=std::max(peakBytes,objects.hinted);
            pop();--left;
            if(geometry){
                if(r->info.kind==Kind::Vertex)r->as<IDirect3DVertexBuffer9>()->PreLoad();
                else r->as<IDirect3DIndexBuffer9>()->PreLoad();
                ++primed;bufferBytes+=bytes;
            }else{
                r->as<IDirect3DTexture9>()->PreLoad();
                if(r->plan.refill)++reused;
                ++submitted;--texturesLeft;
            }
            used+=bytes;slice+=bytes;
            if(loading.preparing()){++primedInGap;completed+=bytes;}
            break;
        }
        if(!count)clear();
    }
    PreparationClock clock()const{return {submitted,primed,spent,pace.overlap};}
    void report(Log& log,Wide reusedPrograms,Wide redraws,Wide peakMiB,U copies,Wide levels,Wide skipped)const{
        if(!enabled)return;
        U mode=pace.stopped?1u:(frame<pace.until&&!ceiling)?2u:gate.first?3u:frame<pace.until?4u:0u;
        log.say("warmup images=%llu buffers=%llu mode=%u programs=%llu redraws=%llu peakMiB=%llu copies=%u initial=%llu skipped=%llu",
            submitted,primed,mode,reusedPrograms,redraws,peakMiB,copies,levels,skipped);
        log.say("opening offered=%llu hints=%llu bytes=%llu",primeSlots,primedInGap,completed);
        log.say("geometry queued=%llu requeued=%llu hints=%llu bytes=%llu",buffers,buffersAfterEvict,primed,bufferBytes);
        log.say("textures queued=%llu hints=%llu bytes=%llu pending=%u maxUs=%llu totalUs=%llu limited=%llu peakBytes=%llu overlaps=%llu overlapUs=%llu maxOverlapUs=%llu cooldowns=%llu stopped=%u minRoomMiB=%d requeued=%llu reused=%llu",
            planned,submitted,used-bufferBytes,count,longest*1000000/pace.hz,spent*1000000/pace.hz,limited,peakBytes,pace.overlaps,
            pace.overlap*1000000/pace.hz,pace.peakOverlap*1000000/pace.hz,pace.cooldowns,U(pace.stopped),measured?int(minRoom/MiB):-1,requeued,reused);
    }
};
} // namespace desk
