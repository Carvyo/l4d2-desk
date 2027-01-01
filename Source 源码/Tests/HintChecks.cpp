// CPU-only. Simulated command timestamps make the response to pressure and
// a late driver return repeatable without changing system or GPU settings.
#include "../Bridge/SceneWarmup.h"
#include "../Bridge/RetiredTextures.h"
#include "../Bridge/RedrawBudget.h"
#include "../Bridge/LoadingSlots.h"
#include "../Bridge/LockSlots.h"
#include <thread>

using namespace desk;
static int checks=0;
#define CHECK(x) do{++checks;if(!(x)){std::fprintf(stderr,"HintPace:%d: %s\n",__LINE__,#x);return 1;}}while(0)
// Exercise both sides of the timeout race. The byte payload is written
// before a send and checked only after a successful take or the fallback
// event. Neither side touches its previous payload while it is in flight.
struct Link {
    Handoff offer{};
    Handle event{CreateEventW(nullptr,FALSE,FALSE,nullptr)};
    U value=0,caught=0;
    bool send(U n){
        value=n;
        if(offer.post()){++caught;return true;}
        return SetEvent(event)!=FALSE;
    }
    bool consume(U n,Wide window){
        if(!offer.take(window)&&WaitForSingleObject(event,3000)!=WAIT_OBJECT_0)return false;
        return value==n;
    }
};
static bool exchanges(){
    constexpr U count=24000;
    LARGE_INTEGER hz{};QueryPerformanceFrequency(&hz);
    const auto budget=Wide(hz.QuadPart)/100000;
    Link request,response;
    if(!request.event||!response.event)return false;
    bool valid=false;
    request.offer.open();
    std::thread host([&]{
        for(U i=1;i<=count;++i){
            if(!request.consume(i,i%7?budget:0))return;
            if(i%3079==0)Sleep(1);
            if(i<count)request.offer.open();
            if(!response.send(i^0x96961315))return;
        }
        valid=true;
    });
    bool ok=true;
    for(U i=1;i<=count;++i){
        if(i%1001==0)Sleep(1);
        response.offer.open();
        if(!request.send(i)||!response.consume(i^0x96961315,i%11?budget:0)){ok=false;break;}
    }
    host.join();
    if(!ok||!valid||request.offer.flag||response.offer.flag)return false;
    if(WaitForSingleObject(request.event,0)!=WAIT_TIMEOUT||WaitForSingleObject(response.event,0)!=WAIT_TIMEOUT)return false;
    std::printf("PASS %u-bit ordered handoff %u pairs, direct %u/%u\n",
        U(sizeof(void*)*8),count,request.caught,response.caught);
    return true;
}

struct CountedTexture final: IUnknown {
    ULONG refs=1;
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID,void** v)override{
        if(!v)return E_POINTER;
        *v=nullptr;return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef()override{return ++refs;}
    ULONG STDMETHODCALLTYPE Release()override{return --refs;}
};
static int retiredChecks(){
    constexpr Wide MiB=1024*1024;
    using T=RetiredTextures;
    CHECK(!T::allowance(900*MiB,4096*MiB,4095*MiB));
    CHECK(!T::allowance(900*MiB,2048*MiB,8192*MiB));
    CHECK(!T::allowance(0,8192*MiB,8192*MiB));
    CHECK(T::allowance(73*MiB,8192*MiB,8192*MiB)==73*MiB);
    CHECK(T::allowance(905*MiB,4200*MiB,8192*MiB)==350*MiB);
    CHECK(T::allowance(905*MiB,8192*MiB,8192*MiB)==448*MiB);
    CountedTexture texture;
    Resource r{};
    r.ptr=&texture;
    auto& m=r.info;
    m.kind=Kind::Tex;m.levels=1;
    m.surface={D3DFMT_A8R8G8B8,D3DRTYPE_SURFACE,0,D3DPOOL_MANAGED,
               D3DMULTISAMPLE_NONE,0,512,512};
    CHECK(T::footprint(m)==MiB);
    auto s=m;
    s.levels=2;CHECK(T::footprint(s)==MiB+MiB/4);
    s.surface.Format=D3DFMT_DXT1;CHECK(T::footprint(s)==128*1024+32*1024);
    s.levels=1;s.surface.Width=7;s.surface.Height=5;CHECK(T::footprint(s)==512);
    s.surface.Format=D3DFMT_UNKNOWN;CHECK(!T::footprint(s));
    s=m;s.surface.Width=0;CHECK(!T::footprint(s));
    s=m;s.levels=17;CHECK(!T::footprint(s));
    s=m;s.surface.Width=4096;s.surface.Height=4096;CHECK(!T::footprint(s));
    s=m;s.surface.Pool=D3DPOOL_DEFAULT;CHECK(!T::footprint(s));
    s=m;s.surface.Usage=D3DUSAGE_DYNAMIC;CHECK(!T::footprint(s));
    s=m;s.kind=Kind::Cube;CHECK(!T::footprint(s));
    U queries=0;
    Wide allowed=2*MiB;
    auto room=[&]{++queries;return allowed;};
    {
        T q;
        auto submit=[&](U n,Wide frame){
            for(U i=0;i<n;++i)q.offer(&r,frame,room);
        };
        q.start(30,true);submit(100,30);
        CHECK(!queries&&!q.work()&&texture.refs==1);
        q.evicted(30);q.start(30,false);submit(100,30);
        q.start(94,true);submit(100,94);
        CHECK(!queries&&!q.work());
        q.evicted(100);q.start(110,true);submit(23,110);
        CHECK(!queries&&!q.work());
        r.plan.locked=1;submit(1,110);r.plan.locked=0;
        r.plan.pending=1;submit(1,110);r.plan.pending=0;
        CHECK(!queries&&!q.work());
        submit(10,110);
        CHECK(queries==1&&texture.refs==3&&q.work());
        q.one();
        CHECK(texture.refs==2&&q.work());
        q.start(111,true);submit(80,111);
        CHECK(queries==1&&texture.refs==2);
        q.start(113,true);CHECK(q.work());
        q.start(114,true);CHECK(!q.work()&&texture.refs==1);
        q.evicted(155);allowed=0;q.start(156,true);submit(100,156);
        CHECK(queries==2&&!q.work());
        allowed=8*MiB;q.start(157,true);submit(60,157);
        CHECK(queries==2&&!q.work());
        q.evicted(175);q.start(176,true);submit(100,176);
        CHECK(queries==3&&texture.refs==9);
        CHECK(!q.reclaim(D3DERR_INVALIDCALL)&&q.work());
        CHECK(q.reclaim(D3DERR_OUTOFVIDEOMEMORY)&&!q.work()&&texture.refs==1);
        CHECK(!q.reclaim(E_OUTOFMEMORY));
        q.evicted(180);q.start(180,true);submit(100,180);
        CHECK(q.work());Sleep(280);q.start(180,true);
        CHECK(!q.work()&&texture.refs==1);
        q.evicted(190);q.start(190,true);submit(200,190);
        CHECK(q.reclaim(E_OUTOFMEMORY)&&!q.work()&&texture.refs==1);
        q.evicted(195);q.start(195,true);submit(100,195);
        q.clear();q.clear();q.one();
        CHECK(!q.work()&&texture.refs==1);
        // With no idle time the debt falls in four steps, even in
        // small batches. A partial idle drain must count toward the quota.
        q.evicted(200);q.start(200,true);allowed=448*MiB;submit(600,200);
        CHECK(texture.refs==385);
        q.start(200,false);CHECK(texture.refs==385);
        q.start(201,false,false);CHECK(texture.refs==385);
        q.start(201,false);CHECK(texture.refs==289);
        q.start(201,true);CHECK(texture.refs==289);
        for(U i=0;i<100;++i)q.one();
        q.start(202,true);CHECK(texture.refs==189);
        q.start(203,false);CHECK(texture.refs==97);
        q.start(204,false);CHECK(texture.refs==1&&!q.work());
        // Smaller textures should not count as full-size ones. The
        // first quarter only touches the thirteen newest small images.
        q.evicted(205);q.start(205,true);submit(27,205);
        CHECK(texture.refs==5);
        m.surface.Width=128;m.surface.Height=128;submit(16,205);
        CHECK(texture.refs==21);
        q.start(206,false);CHECK(texture.refs==8);
        q.start(207,false);CHECK(texture.refs==3);
        q.start(208,false);CHECK(texture.refs==2);
        q.start(209,false);CHECK(texture.refs==1);

        // The same 256 small / 48 large textures in opposite orders.
        // A byte-only quota can strand over 250 releases in one frame.
        // The scheduling weights must not affect eligibility or the cap.
        for(U reverse=0;reverse<2;++reverse){
            const Wide f=220+10*reverse;
            q.evicted(f);q.start(f,true);
            allowed=448*MiB;
            submit(23,f);
            auto mix=[&](U size,U count){
                m.surface.Width=m.surface.Height=size;
                submit(count,f);
            };
            if(reverse){mix(1024,48);mix(64,256);}
            else {mix(64,256);mix(1024,48);}
            CHECK(texture.refs==305);
            for(U j=1;j<=4;++j){
                const auto before=texture.refs;
                q.start(f+j,true);
                const auto after=texture.refs;
                CHECK(before>after&&before-after<=140);
                q.start(f+j,true);
                CHECK(texture.refs==after);
            }
            CHECK(!q.work()&&texture.refs==1);
        }
        // Idle work can take the group below the large-burst threshold.
        // Re-entering this frame must not change its original split.
        q.evicted(250);q.start(250,true);
        m.surface.Width=m.surface.Height=512;submit(23+8,250);
        m.surface.Width=m.surface.Height=64;submit(64,250);
        CHECK(texture.refs==73);
        for(U i=0;i<12;++i)q.one();
        q.start(251,true);
        CHECK(texture.refs==52);
        q.start(251,true);
        CHECK(texture.refs==52);
        q.start(252,true);
        CHECK(texture.refs==31);
        q.start(253,true);
        CHECK(texture.refs==11);
        q.start(254,true);
        CHECK(!q.work()&&texture.refs==1);
        // The scheduler's per-object weight cannot consume the memory
        // allowance. Cross its threshold with exactly enough storage,
        // then interrupt the drain with a busy transfer and a reset.
        m.surface.Width=m.surface.Height=128;
        for(U count=63;count<=65;++count){
            const Wide f=260+10*(count-63);
            allowed=Wide(count)*64*1024;
            q.evicted(f);q.start(f,true);submit(23+count+5,f);
            CHECK(texture.refs==count+1);
            q.start(f+1,false,false);
            CHECK(texture.refs==count+1);
            q.start(f+1,false);
            CHECK(texture.refs==1+(count*3)/4);
            q.clear();
            CHECK(!q.work()&&texture.refs==1);
        }
        m.surface.Width=512;m.surface.Height=512;
        q.evicted(290);q.start(290,true);allowed=448*MiB;submit(700,290);
        CHECK(texture.refs==385);
    }
    CHECK(texture.refs==1);
    return 0;
}

int main(){
    if(retiredChecks())return 1;
    Handoff h{};
    CHECK(!h.post());
    h.open();CHECK(h.post()&&!h.post());CHECK(h.take(0));
    h.open();CHECK(!h.take(0));CHECK(!h.post());
    CHECK(exchanges());
    // Loading may upload the map's textures before a chain of evictions.
    // Reconsider only intact images. A retry cannot keep renewing its age.
    WarmupPlan image{};
    CHECK(!image.onEvict(Kind::Tex,1));
    image.bytes=65536;image.filled=7;image.hinted=true;
    CHECK(image.onEvict(Kind::Tex,8)&&image.refill&&!image.hinted&&!image.bound);
    CHECK(image.onEvict(Kind::Tex,127)&&!image.onEvict(Kind::Tex,128));
    image.pending=2;
    CHECK(!image.onEvict(Kind::Tex,7));
    image.pending=0;image.locked=1;
    CHECK(!image.onEvict(Kind::Tex,7));
    image.locked=0;image.filled=UINT32_MAX-30;
    CHECK(image.onEvict(Kind::Tex,88)&&!image.onEvict(Kind::Tex,90));
    image.bound=image.seen=true;
    CHECK(image.onEvict(Kind::Tex,300)&&!image.bound&&image.seen);
    WarmupPlan buffer{};
    buffer.bytes=256;
    CHECK(buffer.onEvict(Kind::Vertex,255)&&buffer.onEvict(Kind::Index,255)&&!buffer.refill);
    CHECK(!buffer.onEvict(Kind::Volume,255)&&!buffer.onEvict(Kind::Cube,255)&&!buffer.onEvict(Kind::Surface,255));
    SceneGate gate;
    CHECK(gate.open(true,1,0));
    gate.wait(1,0);
    for(Wide f=2;f<9;++f)CHECK(!gate.open(true,f,f*200));
    CHECK(!gate.open(false,9,1800));
    CHECK(!gate.open(true,10,2000));CHECK(!gate.open(true,11,2200));
    CHECK(!gate.open(true,12,2300));
    CHECK(!gate.open(true,13,2500));CHECK(!gate.open(true,14,2700));
    CHECK(gate.open(true,15,2900)&&gate.open(true,16,2901));
    gate.wait(16,2901);
    for(U f=17;f<37;++f)CHECK(!gate.open(true,f,2901));
    constexpr U MiB=HintPace::MiB;
    // The load screen can be preparing the next map for hundreds of
    // presents. Only one completed query followed by real idle time counts.
    LoadGap gap;
    gap.plan(511);gap.present(true,false);gap.begin();gap.end(75,gate,true);
    CHECK(!gap.timeout()&&!gap.preparing());
    gap.plan(512);
    auto poll=[&](U frame,bool ok){
        gap.present(true,false);gap.begin();gap.end(frame,gate,ok);
    };
    poll(65,true);CHECK(!gap.waiting());
    poll(66,false);CHECK(!gap.waiting());
    poll(66,true);CHECK(gap.waiting());
    gap.begin();CHECK(!gap.timeout()&&!gap.preparing());
    gap.end(66,gate,true);CHECK(!gap.timeout());
    poll(67,true);CHECK(gap.timeout()&&gap.preparing()&&!gap.timeout());
    gap.begin();CHECK(!gap.preparing());
    poll(464,true);CHECK(gap.waiting());
    poll(465,true);CHECK(!gap.waiting());
    gate.wait(70,2901);poll(72,true);CHECK(!gap.waiting());
    gate.consecutive=1;poll(128,true);CHECK(!gap.waiting());
    gate.consecutive=0;gap.present(true,true);poll(129,true);CHECK(!gap.timeout());
    gap.plan(900);gap.present(false,false);poll(130,true);CHECK(!gap.waiting());
    constexpr Wide GB=1024ull*MiB;
    CHECK(!RedrawLimits::dedicated(6*GB-1)&&RedrawLimits::dedicated(6*GB));
    CHECK(RedrawLimits::allowance(0,0,8*GB,8*GB)==0);
    CHECK(RedrawLimits::allowance(4*GB,0,8*GB,8*GB)==0);
    CHECK(RedrawLimits::allowance(6*GB,6*GB,8*GB,8*GB)==0);
    CHECK(RedrawLimits::allowance(6*GB,9*GB,8*GB,8*GB)==0);
    CHECK(RedrawLimits::allowance(6*GB,5*GB,8*GB,8*GB)==0);
    CHECK(RedrawLimits::allowance(6*GB,2*GB,2*GB-1,4*GB)==0);
    CHECK(RedrawLimits::allowance(6*GB,2*GB,4*GB,2*GB-1)==0);
    CHECK(RedrawLimits::allowance(6*GB,2*GB,2*GB,2*GB)==1536*MiB);
    CHECK(RedrawLimits::allowance(8*GB,6*GB,4*GB,4*GB)==768*MiB);
    CHECK(RedrawLimits::allowance(16*GB,4*GB,4*GB,4*GB)==2*GB);
    CHECK(RedrawLimits::allowance(UINT64_MAX,0,4*GB,4*GB)==2*GB);
    {
        const auto when=ticks();
        LARGE_INTEGER frequency{};CHECK(QueryPerformanceFrequency(&frequency));
        const Wide hz=Wide(frequency.QuadPart);
        const LoadingSlots::Key k{256,256,1,D3DFMT_A8R8G8B8};
        LoadingSlots::Shape candidate{};
        constexpr auto count=LoadingSlots::minCount;
        auto add=[&](LoadingSlots& q,Wide frame,U size=LoadingSlots::minCount){
            for(U i=0;i<size;i++)q.remember(frame,k,262144);
        };
        LoadingSlots queue;
        add(queue,20,count-1);add(queue,21,1);
        queue.present(22,3,true,64,when);
        queue.present(23,4,true,64,when);
        CHECK(!queue.ready()&&!queue.take(candidate));
        add(queue,23);
        queue.present(24,197,true,64,when);
        add(queue,24);
        queue.present(25,198,false,64,when);
        queue.present(26,199,true,64,when);
        CHECK(!queue.ready());

        // A long menu must not keep any D3D objects alive. Only the next
        // burst of actual creations opens the queue.
        add(queue,26,LoadingSlots::capacity+1);
        queue.present(27,200,true,64,when);
        CHECK(!queue.ready());
        queue.present(807,202,true,31,when+15*hz);
        CHECK(!queue.take(candidate));
        queue.present(808,203,true,32,when+16*hz);
        CHECK(queue.ready()&&queue.take(candidate)&&candidate.key==k&&candidate.bytes==262144);
        queue.present(809,205,true,0,when+18*hz);
        CHECK(queue.ready());
        queue.cancel();CHECK(!queue.ready()&&!queue.take(candidate));
        add(queue,810);queue.present(811,210,true,64,when+19*hz);
        CHECK(!queue.ready());

        auto arm=[&](LoadingSlots& q){
            add(q,30);q.present(31,4,true,0,when);
        };
        LoadingSlots stale,playing,invalid,reset,delayed,timed,pause;
        arm(stale);stale.present(1800,5,true,45,when+45*hz);
        arm(playing);playing.present(32,197,true,45,when);
        arm(invalid);invalid.present(32,5,false,45,when);
        arm(reset);reset.cancel();reset.present(32,5,true,45,when);
        CHECK(!stale.ready()&&!playing.ready()&&!invalid.ready()&&!reset.ready());
        arm(delayed);delayed.present(32,5,true,32,when);
        CHECK(delayed.ready());
        delayed.present(73,10,true,32,when);
        CHECK(!delayed.take(candidate));
        arm(timed);timed.present(32,5,true,32,when);
        timed.present(33,10,true,32,when+6*hz);
        CHECK(!timed.ready());
        arm(pause);pause.present(32,5,true,32,when);
        CHECK(pause.take(candidate));pause.spent(hz/100);
        CHECK(!pause.ready());pause.present(33,22,true,32,when);CHECK(!pause.ready());
        pause.present(34,25,true,32,when);CHECK(pause.take(candidate));
        pause.spent(hz/125);
        pause.present(35,26,true,32,when);pause.present(36,30,true,32,when);
        CHECK(!pause.ready());

        // A real retirement group is eligible once. Evicting unused
        // preparation alone can never sustain a cycle of new allocations.
        std::vector<std::pair<LoadingSlots::Key,LoadingSlots::Shape>> vacant;
        for(U i=0;i<count;i++)vacant.emplace_back(k,LoadingSlots::Shape{k,262144});
        LoadingSlots replay;
        replay.expired(vacant,count-1,when);replay.present(20,1,true,32,when);
        CHECK(!replay.ready());
        replay.expired(vacant,count,when);replay.present(21,2,true,32,when);
        CHECK(replay.take(candidate)&&candidate.key==k&&candidate.bytes==262144);
        replay.cancel();replay.expired(vacant,count,when);replay.present(22,3,true,32,when);
        CHECK(!replay.ready());
        replay.expired(vacant,count*2,when);replay.present(23,4,true,32,when);
        CHECK(replay.take(candidate));
        replay.spent(hz/50);replay.expired(vacant,count*3,when);
        replay.present(24,5,true,32,when);CHECK(!replay.ready());

        LoadingSlots bounded;
        add(bounded,70,LoadingSlots::capacity+1);
        bounded.present(71,4,true,0,when);bounded.present(72,5,true,32,when);
        U taken=0;
        while(bounded.take(candidate)){++taken;bounded.spent(0);}
        CHECK(taken==LoadingSlots::capacity&&!bounded.ready());

        LoadingSlots budgeted;
        arm(budgeted);budgeted.present(32,5,true,32,when);
        U spends=0;
        for(U i=0;i<24;i++){
            budgeted.present(33+i,7+i,true,32,when);
            while(budgeted.take(candidate)){++spends;budgeted.spent(hz/200);}
        }
        CHECK(spends>=33&&spends<=35&&!budgeted.ready());
    }
    {
        LockSlots<int> slots;
        LockKey first{1,3,0},second{1,2,0},other{2,3,0};
        auto i=slots.insert(first);auto j=slots.insert(second);
        CHECK(i&&j&&i!=j&&!slots.insert(first));
        *i=3;*j=9;
        slots.erase(first);
        CHECK(!slots.insert(second)&&slots.find(second)==j&&*j==9);
        CHECK(slots.insert(other));
        int forgotten=0;
        slots.forget({1,0,0},[&](int& v){forgotten+=v;});
        CHECK(forgotten==9&&!slots.find(second)&&slots.find(other));
        slots.clear();CHECK(slots.empty());
    }
    CHECK(!RedrawLimits::burst(47,48)&&RedrawLimits::burst(48,48));
    CHECK(!RedrawLimits::expired(245,5,30000,29999));
    CHECK(RedrawLimits::expired(246,5,30000,29999));
    CHECK(RedrawLimits::expired(12,5,30000,30000));
    CHECK(HintPace::allowance(0)==0);
    CHECK(HintPace::allowance(768*MiB-1)==0);
    CHECK(HintPace::allowance(768*MiB)==192*MiB);
    CHECK(HintPace::allowance(1536*MiB)==768*MiB);
    CHECK(HintPace::allowance(2048*MiB)==2048ull*MiB);
    CHECK(HintPace::allowance(UINT32_MAX)==2048ull*MiB);
    // One tick per microsecond. A brand-new burst learns the gap first.
    HintPace p(1000000);
    CHECK(!p.offer(1,1000));p.next(1999,1);
    CHECK(!p.offer(2,3000));p.next(4000,2);
    CHECK(p.offer(3,5000)&&p.budget()==200);
    CHECK(!p.fits(0,9*MiB)&&p.fits(4*MiB,4*MiB)&&!p.fits(4*MiB,4*MiB+1));
    p.end=5200;p.next(9500,3);
    CHECK(p.overlap==0&&p.gap==4500&&p.budget()==900);
    CHECK(p.offer(4,10000));p.end=14500;p.next(16000,4);
    CHECK(p.fits(0,24*MiB)&&!p.fits(0,24*MiB+1)&&!p.fits(16*MiB,32)&&!p.fits(1,24*MiB));
    CHECK(p.overlap==0&&p.cooldowns==0);
    // A later submit overlaps just the tail of an indivisible call.
    CHECK(p.offer(5,20000));p.end=27888;p.next(25222,5);
    CHECK(p.overlap==2666&&p.peakOverlap==2666&&p.overlaps==1&&p.until==13);
    p.next(26000,5);
    CHECK(p.overlaps==1&&!p.offer(12,34000));
    p.next(44000,12);
    CHECK(p.offer(13,45000));
    p.end=55020;p.next(55000,13);
    CHECK(p.overlaps==2&&p.overlap==2686&&p.cooldowns==1&&!p.stopped);
    for(U i=1;i<=3;++i){
        Wide now=100000*i;
        CHECK(p.offer(i*100,now));
        p.end=now+18000;p.next(now+10000,i*100);
        CHECK(p.strikes==i&&p.until==i*100+60&&p.stopped==(i==3));
    }
    CHECK(!p.offer(500,600000));
    HintPace cap(10000000);
    cap.gap=166667;
    CHECK(cap.budget()==20000);
    cap.gap=50000;
    CHECK(cap.budget()==10000);
    HintPace q(10000000);
    CHECK(!q.offer(1,1000));q.next(101000,1);
    CHECK(q.offer(2,105000));
    q.end=420000;q.next(160000,2);
    CHECK(q.stopped&&!q.offer(800,910000));
    std::printf("PASS texture warmup budget, short gaps and contention (%d checks)\n",checks);
    return 0;
}
