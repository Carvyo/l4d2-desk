#pragma once
#include "TextureReader.h"
#include "TextureReserve.h"

namespace desk {
namespace hd {
// Single-threaded residency policy in the x64 device process. A texture starts
// out entirely native. We replace only byte-identical, idle D3DPOOL_MANAGED
// images. Critical path for a hot material: one lookup, no disk or pixel work.
class Demand {
    struct Ticket {
        Meta meta{};
        const Origin* origin=nullptr; // the index is immutable after load()
        U borrowed=0,uploaded=0,locks=0,cycles=0;
        Wide last=0,bytes=0;
        DWORD time=0;
        ReadAhead::Job* job=nullptr;
        Wide requested=0,hint=0;
        U tried=0;
        bool seen=false,cold=false,warm=false,staged=false,started=false;
    };
    struct Child {U parent,level;};
    struct ScopedTexture {
        IDirect3DTexture9* p=nullptr;
        ~ScopedTexture(){if(p)p->Release();}
    };
    struct Lock {
        IDirect3DTexture9* tex; U level; D3DLOCKED_RECT data{};
        bool locked=false;
        Lock(IDirect3DTexture9* t,U n,DWORD flags):tex(t),level(n){
            locked=SUCCEEDED(tex->LockRect(n,&data,nullptr,flags));
        }
        bool fits(U n)const{return locked&&data.pBits&&data.Pitch>0&&U(data.Pitch)>=n;}
        bool done(){if(!locked)return false;locked=false;return SUCCEEDED(tex->UnlockRect(level));}
        ~Lock(){if(locked)tex->UnlockRect(level);}
    };
    Objects& objects;
    Log& log;
    Index index;
    ReadAhead reader;
    TextureReserve reserve;
    std::vector<Byte> scratch;
    std::unordered_map<U,Ticket> tickets;
    std::unordered_map<U,Child> children;
    std::array<U,21> bindings{};
    Wide coldBytes=0,peak=0,restoredBytes=0,checks=0,freed=0,wakes=0,errors=0,returns=0;
    Wide candidates=0,matched=0,frame=0,slowest=0,expired=0;
    LARGE_INTEGER frequency{};
    DWORD now=0;
    Wide lastDraws=0;
    Wide workshopDrops=0,workshopWakes=0,maxCheckUs=0;
    Wide frameWakes=0,frameUs=0,peakFrameUs=0;
    U sceneFrames=0,wakeNotes=0;
    bool states=false,scan=true;
    U count=0;
    static int slot(U s){
        if(s<16)return int(s);
        if(s>=D3DDMAPSAMPLER&&s<=D3DVERTEXTEXTURESAMPLER3)return int(s-D3DDMAPSAMPLER+16);
        return -1;
    }
    static U mask(const Ticket& t){return (1u<<t.meta.levels)-1;}
    void stamp(Ticket& t){t.last=frame;t.time=now;}
    using Tickets=std::unordered_map<U,Ticket>;
    static constexpr Wide warmLimit=96ull<<20;
    U epoch=0,workNotes=0;
    Wide loadMark=0,hint=0;
    Wide requests=0,hits=0,ioBytes=0,validationReads=0,staged=0,consumed=0,cooled=0;
    Wide warmBytes=0,warmPeak=0,keepUs=0,scanUs=0,starterCount=0,starterUsed=0;
    bool pendingFrame=false;
    const Byte* commands=nullptr;
    U length=0;
    void unstage(Ticket& t,bool used){
        if(!t.warm)return;
        t.warm=false;warmBytes-=t.bytes;
        if(used){
            if(t.origin->file->starter)++starterUsed;
            ++consumed;t.origin->usedScene=epoch;
        }
        else ++cooled;
    }
    void forget(Tickets::iterator i){
        auto& t=i->second;
        reader.release(t.job);unstage(t,false);
        if(t.cold){coldBytes-=t.bytes;--count;++expired;}
        tickets.erase(i);
    }
    void fail(U id,HRESULT hr){
        ++errors;scan=false;
        if(errors<=4)log.say("hd restore failure id=%u result=%08lx",id,hr);
    }
    // Pitches need not match the archive. For a ready job, use only the
    // contiguous, checked range of the exact mip chain that was requested.
    bool copy(const Origin& src,U level,Lock& v,bool write,const ReadAhead::Job* job){
        const auto& a=src.data[level];
        if(!v.fits(a.row))return false;
        auto ptr=(Byte*)v.data.pBits;
        if(job){
            auto bytes=job->data();
            if(!bytes||job->source!=&src||level>=job->levels||a.start<job->offset||
               a.bytes()>job->length||a.start-job->offset>job->length-a.bytes())return false;
            bytes+=a.start-job->offset;
            U rows=U(v.data.Pitch)==a.row?1:a.rows;
            U n=rows==1?a.bytes():a.row;
            for(U y=0;y<rows;y++){
                auto dest=ptr+size_t(y)*v.data.Pitch;
                auto p=bytes+size_t(y)*n;
                if(write)memcpy(dest,p,n);
                else if(memcmp(dest,p,n))return false;
            }
            return true;
        }
        if(!write)return false;
        if(U(v.data.Pitch)==a.row)return src.file->read(a.start,ptr,a.bytes());
        const U rows=U(scratch.size())/a.row;
        if(!rows)return false;
        for(U y=0;y<a.rows;y+=rows){
            U n=std::min(rows,a.rows-y);
            if(!src.file->read(a.start+Wide(y)*a.row,scratch.data(),n*a.row))return false;
            for(U j=0;j<n;j++)
                memcpy(ptr+Wide(y+j)*v.data.Pitch,scratch.data()+size_t(j)*a.row,a.row);
        }
        return true;
    }
    // A sample selects candidates only. All bytes of every mip must then
    // match while this unmodified native texture is still available.
    // Prefer a small, complete mip for the preliminary comparison. A top
    // corner is often the same transparent border on unrelated materials.
    bool swatch(IDirect3DTexture9* tex,const Origin& src,U levels,ReadAhead::Sample& s){
        U level=0;
        while(level+1<levels&&src.data[level].bytes()>s.rows.size())++level;
        const auto& a=src.data[level];
        Lock v(tex,level,D3DLOCK_READONLY|D3DLOCK_NOSYSLOCK);
        if(!v.fits(a.row))return false;
        U n=std::min(U(s.rows.size()),a.row);
        U rows=std::min(U(s.rows.size())/n,a.rows);
        U first=(a.rows-rows)/2;
        U x=(a.row-n)/2;
        s.start=a.start+Wide(first)*a.row+x;s.bytes=rows*n;
        for(U i=0;i<rows;++i)
            memcpy(s.rows.data()+i*n,(Byte*)v.data.pBits+size_t(first+i)*v.data.Pitch+x,n);
        return v.done();
    }
    enum class Check { Next, Skip, Verified };
    Check match(Ticket& t){
        auto tex=objects.require(t.meta.id).as<IDirect3DTexture9>();
        if(t.job){
            if(t.job->pending())return Check::Next;
            const Origin* src=t.job->source;
            bool ok=t.job->data()!=nullptr;
            for(U level=0;ok&&level<t.meta.levels;++level){
                Lock v(tex,level,D3DLOCK_READONLY|D3DLOCK_NOSYSLOCK);
                if(!v.locked)return Check::Skip;
                ok=copy(*src,level,v,false,t.job);
                if(!v.done())return Check::Skip;
            }
            if(ok){
                t.origin=src;t.bytes=t.job->length;++matched;
                reader.release(t.job);
                return Check::Verified;
            }
            reader.release(t.job);
            if(t.tried>=8)return Check::Skip;
        }
        if(!t.started){++checks;t.started=true;}
        auto& d=t.meta.surface;
        Lock first(tex,0,D3DLOCK_READONLY|D3DLOCK_NOSYSLOCK);
        auto top=pixels(d.Format,d.Width,d.Height);
        if(!first.fits(top.columns*top.unit))return Check::Skip;
        Key key{d.Width,d.Height,U(d.Format),0,0};
        memcpy(&key.first,first.data.pBits,8);
        memcpy(&key.middle,(Byte*)first.data.pBits+size_t(top.rows/2)*first.data.Pitch,8);
        if(!first.done())return Check::Skip;
        auto span=index.range(key);
        U n=0;
        for(auto i=span.first;i!=span.second&&n<8;++i){
            const Origin& src=i->second;
            if(++n<=t.tried||!ReadAhead::size(src,t.meta.levels))continue;
            ReadAhead::Sample filter;
            if(!swatch(tex,src,t.meta.levels,filter))return Check::Skip;
            t.job=reader.submit(src,t.meta.levels,&filter);
            if(t.job){t.tried=n;++validationReads;}
            return Check::Next;
        }
        return Check::Skip;
    }
    // The first cold bind reveals a batch of future uses. Look ahead only
    // inside this command buffer and only once. Hints cannot create objects,
    // execute a packet or designate a file; IDs must already be verified.
    std::array<U,ReadAhead::capacity*3> plan{};
    U nextHint=0,plans=0;
    // A weapon or prop may cross many wire batches in the same frame.
    // Follow at most two small packs per frame. Only previously verified
    // and retired IDs are eligible. Never let a guess outrank a known bind.
    std::array<U,36> family{};
    U member=0,members=0,clusters=0;
    Wide neighboring=0,opportunistic=0,predicted=0;
    const File* picked=nullptr;
    void neighbors(const Ticket& first){
        auto pack=first.origin->file.get();
        if(!pack||pack==picked||pack->images<3||pack->images>48||clusters>=2)return;
        picked=pack;++clusters;
        member=members=0;
        for(auto& [id,t]:tickets){
            if(!t.cold||t.job||!t.origin||t.origin->file.get()!=pack||id==first.meta.id)continue;
            family[members++]=id;
            if(members==family.size())break;
        }
        std::sort(family.begin(),family.begin()+members);
    }
    void advance(){
        if(nextHint==plans&&member==members)return;
        reader.collect();
        while(nextHint<plans){
            // A release, lock or other packet may have invalidated an old
            // prediction. Keep only IDs in the plan and validate again.
            auto i=tickets.find(plan[nextHint]);
            if(i!=tickets.end()){
                auto& t=i->second;
                if(t.hint==hint&&t.cold&&!t.job&&t.origin){
                    t.job=reader.submit(*t.origin,t.meta.levels);
                    if(!t.job)return;
                    ++requests;t.requested=frame;
                }
            }
            ++nextHint;
        }
        while(member<members){
            auto it=tickets.find(family[member]);
            if(it!=tickets.end()){
                auto& t=it->second;
                if(t.cold&&t.origin&&!t.job&&t.origin->file.get()==picked&&predicted+t.bytes<=(40u<<20)){
                    t.job=reader.submit(*t.origin,t.meta.levels);
                    if(!t.job)break;
                    t.requested=frame;++requests;++neighboring;opportunistic+=t.bytes;predicted+=t.bytes;
                }
            }
            ++member;
        }
    }
    void anticipate(U first){
        U end=length;length=0;++hint;
        for(U at=0;at<end;){
            if(end-at<sizeof(Packet))break;
            Packet p;memcpy(&p,commands+at,sizeof(p));at+=sizeof(p);
            if(U(p.op)>=U(Op::Count)||p.bytes>end-at||aligned(p.bytes)>end-at)break;
            at+=aligned(p.bytes);
            if(p.op!=Op::Texture||p.bytes||!p.args[1]||p.args[1]==first)continue;
            auto it=tickets.find(p.args[1]);
            if(it==tickets.end())continue;
            auto& t=it->second;
            if(!t.cold||t.job||!t.origin||t.hint==hint)continue;
            t.hint=hint;plan[plans++]=p.args[1];
            if(plans==plan.size())break;
        }
        // If a large batch arrives and no neighboring file reads are active,
        // leave an extra synchronous head start for the reader.
        if(plans>=12&&!members)nextHint=1;
        // Refill the bounded window as each image is consumed. A burst
        // larger than the arena never requires enlarging it or stalling.
        advance();
    }
    HRESULT restore(Ticket& t,IDirect3DDevice9* device){
        if(!t.cold)return S_OK;
        LARGE_INTEGER start{},end{};QueryPerformanceCounter(&start);
        const auto& d=t.meta.surface;
        ScopedTexture tex;
        tex.p=reserve.take(t.meta);
        if(!tex.p){
            auto create=[&]{return device->CreateTexture(d.Width,d.Height,t.meta.levels,0,d.Format,D3DPOOL_MANAGED,&tex.p,nullptr);};
            auto hr=create();
            if((hr==D3DERR_OUTOFVIDEOMEMORY||hr==E_OUTOFMEMORY)&&!tex.p&&reserve.bytes()){
                clearReserve();
                hr=create();
            }
            if(FAILED(hr))return hr;
        }
        if(!tex.p||tex.p->GetLevelCount()!=t.meta.levels||!t.origin)return E_FAIL;
        ReadAhead::Job* ready=nullptr;
        for(U i=0;i<t.meta.levels;i++){
            Lock v(tex.p,i,D3DLOCK_NOSYSLOCK);
            if(i==0&&t.job){
                if(t.job->data())ready=t.job;
                else reader.release(t.job); // let the worker move on to later binds
            }
            if(!copy(*t.origin,i,v,true,ready)||!v.done())return E_FAIL;
        }
        // Do not make a partially filled texture observable even on allocation
        // failure. Failed restorations leave the exact source available to retry.
        try{objects.installTexture(t.meta.id,tex.p);}
        catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
        catch(HRESULT error){return error;}
        if(t.origin->file->workshop)++workshopWakes;
        if(ready){++hits;ioBytes+=t.bytes;}
        reader.release(t.job);
        t.origin->usedScene=epoch;
        tex.p=nullptr;t.cold=false;++wakes;--count;
        coldBytes-=t.bytes;restoredBytes+=t.bytes;
        QueryPerformanceCounter(&end);
        Wide us=Wide(end.QuadPart-start.QuadPart)*1000000/Wide(frequency.QuadPart);
        slowest=std::max(slowest,us);
        ++frameWakes;frameUs+=us;
        return S_OK;
    }
    void ensure(Ticket& t,IDirect3DDevice9* device){
        HRESULT hr=restore(t,device);
        if(FAILED(hr)){reader.release(t.job);fail(t.meta.id,hr);throw hr;}
        unstage(t,true);
    }
public:
    Demand(Objects& registry,Log& logger):objects(registry),log(logger){
        QueryPerformanceFrequency(&frequency);
        scratch.resize(512*1024);
        index.load(folder(),log);
        if(!index.empty()&&!reader.start())log.say("hd bypass reader unavailable");
        now=GetTickCount();
    }
    bool available()const{return reader.active();}
    void created(const Meta& m){
        if(!scan||!eligible(m)||tickets.size()>=8192)return;
        try{
            auto& t=tickets.try_emplace(m.id).first->second;
            t.meta=m;stamp(t);++candidates;
        }catch(const std::bad_alloc&){scan=false;}
    }
    void release(U id){
        auto a=children.find(id);
        if(a!=children.end()){
            auto p=tickets.find(a->second.parent);
            if(p!=tickets.end()){
                auto& t=p->second;
                if(t.locks&(1u<<a->second.level))forget(p);
                else --t.borrowed;
            }
            children.erase(a);
            return;
        }
        auto p=tickets.find(id);
        if(p!=tickets.end())forget(p);
    }
    // An exposed level holds its parent. Both directly obtained surfaces and
    // the client's level-zero lease block eviction until Release reaches us.
    void child(U id,U level,U view){
        auto p=tickets.find(id);if(p==tickets.end()||!view)return;
        if(level>=p->second.meta.levels){forget(p);return;}
        try{
            if(children.try_emplace(view,Child{id,level}).second)++p->second.borrowed;
        }catch(const std::bad_alloc&){scan=false;forget(p);}
    }
    void upload(const Args& a,bool open){
        U id=a[0],level=a[1];
        auto c=children.find(id);
        if(c!=children.end()){id=c->second.parent;level=c->second.level;}
        auto i=tickets.find(id);if(i==tickets.end())return;
        auto& t=i->second;
        if(level>=t.meta.levels||t.origin||t.seen){forget(i);return;}
        U b=1u<<level;
        if(open){
            if((a[3]&~U(D3DLOCK_NOSYSLOCK))||(t.uploaded&b)||(t.locks&b)){forget(i);return;}
            t.locks|=b;
        }else{
            if(a[3]||!(t.locks&b)){forget(i);return;}
            t.locks&=~b;t.uploaded|=b;stamp(t);
        }
    }
    void access(U id,IDirect3DDevice9* d,bool abandon){
        auto c=children.find(id);
        if(c!=children.end())id=c->second.parent;
        auto i=tickets.find(id);if(i==tickets.end())return;
        auto& t=i->second;
        ensure(t,d);
        if(abandon||t.origin||t.seen)forget(i);
    }
    HRESULT bind(IDirect3DDevice9* d,U stage,U id){
        auto i=tickets.find(id);
        if(i!=tickets.end()){
            auto& t=i->second;
            bool wasCold=t.cold;
            if((wasCold||t.warm)&&length&&scan){
                if(t.origin)neighbors(t);
                anticipate(id);
            }
            ensure(t,d);
            if(wasCold&&(nextHint<plans||member<members))advance();
            if(t.job)reader.release(t.job);
            t.seen=true;stamp(t);
        }
        auto hr=d->SetTexture(stage,objects.tex(id));
        int k=slot(stage);
        if(SUCCEEDED(hr)){
            if(k>=0)bindings[k]=id;
            else states=true;
        }
        return hr;
    }
    void stateBlock(){states=true;}
    // Native objects can be prepared only by the D3D9 device thread. Keep a
    // small, bounded window of dense material sets and recently requested
    // images ready for turns. Never evict an image just to recreate it.
    bool stage(Ticket& t){
        auto& pack=*t.origin->file;
        if(!pack.firstScene)pack.firstScene=epoch;
        if(t.seen||t.staged||t.bytes>warmLimit-warmBytes||t.bytes>(6u<<20))return false;
        // Favor short-lived, collectively drawn sets. A pack first introduced
        // by a later level has no history yet. Give it one bounded trial.
        bool fresh=epoch>1&&pack.firstScene==epoch;
        bool recent=t.origin->usedScene&&epoch-t.origin->usedScene<=1;
        bool dense=pack.images>=64&&t.bytes<=(1536u<<10);
        bool gear=epoch==1&&pack.starter&&t.bytes>=(2u<<20);
        if(!fresh&&!recent&&!dense&&!gear)return false;
        if(pack.starter)++starterCount;
        LARGE_INTEGER before{},after{};QueryPerformanceCounter(&before);
        objects.require(t.meta.id).as<IDirect3DTexture9>()->PreLoad();
        QueryPerformanceCounter(&after);
        keepUs=std::max(keepUs,Wide(after.QuadPart-before.QuadPart)*1000000/Wide(frequency.QuadPart));
        t.staged=t.warm=true;t.time=now;
        ++staged;warmBytes+=t.bytes;warmPeak=std::max(warmPeak,warmBytes);
        return true;
    }
    Wide savedBytes()const{return coldBytes>reserve.bytes()?coldBytes-reserve.bytes():0;}
    void tick(IDirect3DDevice9* device){
        // A change of scene or lower cold volume releases unused blanks.
        reserve.trim(scan&&sceneFrames?coldBytes:0);
        peak=std::max(peak,savedBytes());
        reader.collect();
        if(!scan||sceneFrames<48){
            // On a loading screen, let unused predictions go even when the
            // normal retirement scan is suspended.
            if(count&&reader.bytes())for(auto& [id,t]:tickets){
                if(t.cold&&t.job&&frame-t.requested>=2)reader.release(t.job);
            }
            return;
        }
        LARGE_INTEGER start{};QueryPerformanceCounter(&start);
        int budget=4;
        for(auto i=tickets.begin();i!=tickets.end()&&budget>0;){
            auto here=i++;
            auto& t=here->second;
            if(t.cold){
                if(t.job&&frame-t.requested>=2)reader.release(t.job);
                continue;
            }
            if(t.borrowed||t.locks||t.uploaded!=mask(t))continue;
            if(t.seen){
                // State blocks hold opaque references. Never retire a sampled
                // object while a state block or the binding table can own it.
                if(states||t.cycles>=2){forget(here);continue;}
                if(std::find(bindings.begin(),bindings.end(),here->first)!=bindings.end()){stamp(t);continue;}
                if(frame-t.last<600||DWORD(now-t.time)<60000)continue;
            }else if(t.warm){
                if(DWORD(now-t.time)<60000)continue;
                unstage(t,false);
            }else if(frame-t.last<60||DWORD(now-t.time)<1400)continue;
            if(t.job&&t.job->pending())continue;
            --budget;
            auto check=t.origin?Check::Verified:match(t);
            if(check==Check::Skip)forget(here);
            else if(check==Check::Verified){
                if(stage(t))budget=0;
                else{
                    objects.retireTexture(here->first);
                    t.cold=true;++t.cycles;++freed;++count;
                    if(t.origin->file->workshop)++workshopDrops;
                    if(t.seen)++returns;
                    coldBytes+=t.bytes;peak=std::max(peak,savedBytes());
                    if(t.bytes>=(4u<<20))budget=0;
                }
            }
            LARGE_INTEGER end{};QueryPerformanceCounter(&end);
            Wide us=Wide(end.QuadPart-start.QuadPart)*1000000/Wide(frequency.QuadPart);
            maxCheckUs=std::max(maxCheckUs,us);
            if(us>=450)break;
        }
        LARGE_INTEGER end{};QueryPerformanceCounter(&end);
        Wide us=Wide(end.QuadPart-start.QuadPart)*1000000/Wide(frequency.QuadPart);
        // Only use idle device time left after file validation and staging.
        if(us<180&&sceneFrames>=62&&count>=3){
            reserve.prepare(device,tickets,coldBytes,frame,Wide(frequency.QuadPart));
            QueryPerformanceCounter(&end);
            us=Wide(end.QuadPart-start.QuadPart)*1000000/Wide(frequency.QuadPart);
            maxCheckUs=std::max(maxCheckUs,us);
        }
        scanUs+=us;
        if(us>=2500&&workNotes<64){
            ++workNotes;
            log.say("hd idle after=%llu workUs=%llu",frame,us);
        }
    }
public:
    void begin(const Byte* ptr,U bytes){commands=ptr;length=bytes;nextHint=plans=0;}
    void present(Wide frames){
        member=members=clusters=0;picked=nullptr;predicted=0;
        frame=frames;now=GetTickCount();
        if(frameWakes){
            peakFrameUs=std::max(peakFrameUs,frameUs);
            if(frameUs>=2500&&wakeNotes<64){
                ++wakeNotes;
                log.say("hd frame=%llu reads=%llu restoreUs=%llu",frame,frameWakes,frameUs);
            }
            frameWakes=frameUs=0;
        }
        // Do not page out unseen textures while the loading screen is still
        // up. Many of these are all bound together by the first actual view.
        Wide draws=objects.stats.draws;
        sceneFrames=draws-lastDraws>=160?std::min(sceneFrames+1,64u):0;
        lastDraws=draws;
        if(sceneFrames==48&&(!epoch||candidates-loadMark>=96)){
            ++epoch;loadMark=candidates;
        }
        pendingFrame=true;
    }
    void idle(IDirect3DDevice9* device){
        if(!pendingFrame)return;
        pendingFrame=false;
        try{tick(device);}
        catch(...){scan=false;log.say("hd stopped background checks");}
    }
    void clearReserve(){reserve.trim(0);peak=std::max(peak,savedBytes());}
    void finish(){reader.close();clearReserve();}
    void report()const{
        log.say("hd reader jobs=%llu verifiedReads=%llu cancelled=%llu bytes=%llu peak=%u reserved=%u failures=%llu skipped=%llu saved=%llu",
            reader.done(),validationReads,reader.cancelled(),reader.volume(),reader.peak(),reader.bytes(),reader.errors(),reader.skips(),reader.saved());
        reserve.report(log);
        log.say("hd group requests=%llu bytes=%llu",neighboring,opportunistic);
        log.say("hd work scanUs=%llu longestPrepareUs=%llu warmBytes=%llu peakWarm=%llu expired=%llu gear=%llu gearUsed=%llu",
            scanUs,keepUs,warmBytes,warmPeak,cooled,starterCount,starterUsed);
        log.say("hd source local=%llu workshop=%llu readLocal=%llu readWorkshop=%llu early=0 readEarly=0 longestScanUs=%llu hotKept=%llu peakFrameUs=%llu",
            freed-workshopDrops,workshopDrops,wakes-workshopWakes,workshopWakes,maxCheckUs,staged,peakFrameUs);
        Log::Sample pair(log);
        pair.say("hd prefetch requests=%llu ready=%llu prepared=%llu used=%llu fallback=%llu bytes=%llu peakUs=%llu",
            requests,hits,staged,consumed,wakes-hits,ioBytes,peakFrameUs);
        pair.say("hd cold=%u bytes=%llu peak=%llu candidates=%llu checks=%llu matched=%llu evicted=%llu idle=%llu restored=%llu restoredBytes=%llu expired=%llu longestUs=%llu errors=%llu",
            count,savedBytes(),peak,candidates,checks,matched,freed,returns,wakes,restoredBytes,expired,slowest,errors);
    }
};
} // hd
} // desk
