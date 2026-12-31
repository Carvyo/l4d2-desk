// CPU-only. Simulated command timestamps make the response to pressure and
// a late driver return repeatable without changing system or GPU settings.
#include "../Bridge/SceneWarmup.h"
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

int main(){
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
        // Never collect enough shapes across several low-activity frames.
        const LoadingSlots::Key k{256,256,1,D3DFMT_A8R8G8B8};
        LoadingSlots::Shape candidate{};
        LoadingSlots queue;
        auto add=[&](Wide frame,U count){
            for(U i=0;i<count;i++)queue.remember(frame,k,262144);
        };
        add(20,LoadingSlots::minCount-1);add(21,1);
        queue.present(22,3,true);
        CHECK(!queue.ready()&&!queue.take(candidate));
        add(22,LoadingSlots::minCount);
        queue.present(23,196,true);
        CHECK(!queue.ready());
        add(23,LoadingSlots::minCount);
        queue.present(24,197,false);
        CHECK(!queue.ready());
        add(24,LoadingSlots::capacity+1);
        queue.present(25,198,true);
        CHECK(queue.ready()&&queue.take(candidate)&&candidate.key==k&&candidate.bytes==262144);
        queue.cancel();CHECK(!queue.ready()&&!queue.take(candidate));
        add(25,LoadingSlots::minCount);queue.present(26,199,true);
        CHECK(!queue.ready());
        LoadingSlots delayed;
        for(U i=0;i<LoadingSlots::minCount;i++)delayed.remember(30,k,262144);
        delayed.present(31,120,true);
        CHECK(delayed.ready());
        delayed.present(56,121,true);
        CHECK(!delayed.take(candidate));
        LARGE_INTEGER frequency{};CHECK(QueryPerformanceFrequency(&frequency));
        Wide tickRate=Wide(frequency.QuadPart);
        LoadingSlots pause;
        for(U i=0;i<LoadingSlots::minCount;i++)pause.remember(35,k,262144);
        pause.present(36,20,true);
        CHECK(pause.take(candidate));pause.spent(tickRate/100);
        CHECK(!pause.ready());pause.present(37,22,true);CHECK(!pause.ready());
        pause.present(38,25,true);CHECK(pause.take(candidate));
        pause.spent(tickRate/125);
        pause.present(39,26,true);pause.present(40,30,true);
        CHECK(!pause.ready());
        LoadingSlots stop;
        for(U i=0;i<LoadingSlots::minCount;i++)stop.remember(45,k,262144);
        stop.present(46,2,true);CHECK(stop.take(candidate));stop.spent(tickRate/50);
        stop.present(47,2,true);stop.present(48,2,true);CHECK(!stop.ready());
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
