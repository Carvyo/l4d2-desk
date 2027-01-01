#pragma once
#include "Objects.h"
#include "RedrawBudget.h"
#include "LoadingSlots.h"

namespace desk {
// Repeated full-image draws just after a map change follow real eviction
// requests. Preserve their pixel data in a small set of ordinary default-pool
// textures. The managed objects remain the sole application-visible owners.
// Nothing is substituted outside a draw, even for one command.
class RedrawCopies {
    using Ref=Microsoft::WRL::ComPtr<IDirect3DTexture9>;
    using Key=LoadingSlots::Key;
    LoadingSlots pool;
    Wide reserved=0;
    struct Image { Ref view; U bytes; Key key; Wide touched=0; };
    static constexpr U MiB=1024*1024, maxSlots=16, maxStaging=96*MiB;
    Objects& objects;
    RedrawBudget budget;
    std::map<Key,Ref> staging;
    std::unordered_map<U,Image> copies;
    std::multimap<Key,Image> returned;
    Wide early=UINT64_MAX,prepared=0;
    Wide saved=0,usedAgain=0,savedAt=0,retired=0,nextSweep=0;
    Wide held=0,peak=0,limit=0,checkAt=0,frame=0,purged=0,blocked=0;
    Wide opens=0,created=0,hits=0,misses=0,pressure=0,clears=0,stops=0;
    Wide generation=0,replays=0,replayed=0,retakes=0;
    U bindings[maxSlots]{},mask=0,allocated=0,peakTemp=0;
    U recent=0,previous=0,distinct=0,fresh=0,seen[16]{},failures=0;

    bool enabled=false,scanning=false;
    void finishBatch(){
        scanning=false;distinct=fresh=failures=0;
        staging.clear();allocated=0;
    }
    void trim(Wide need=RedrawLimits::maximum){
        while(!returned.empty()&&held+need>limit){
            auto pos=std::prev(returned.end());
            held-=pos->second.bytes;saved-=pos->second.bytes;
            returned.erase(pos);
        }
    }
    void discardViews(){
        forget();objects.dirtyViews=false;
        if(copies.empty())return;
        ++clears;
        for(auto& entry:copies){
            auto r=objects.find(entry.first);
            if(r)r->plan.mirrored=false;
        }
        copies.clear();held=saved;
    }
    // A write or a change to an image immediately cancels its plan.
    // Stage bindings also check it before every draw. Free any other
    // obsolete views here, even if they are never bound again.
    void sweep(){
        objects.dirtyViews=false;
        for(auto it=copies.begin();it!=copies.end();){
            auto r=objects.find(it->first);
            if(valid(r)&&r->plan.mirrored)++it;
            else{
                held-=it->second.bytes;
                it=copies.erase(it);
            }
        }
    }
    void clear(){
        pool.stop();
        finishBatch();discardViews();
        returned.clear();saved=held=checkAt=limit=0;early=UINT64_MAX;
    }
    void pause(){
        clear();++stops;blocked=frame+300;
    }
    bool room(){
        auto available=budget.available();
        if(!available){++pressure;pause();return false;}
        // Reclaim vacant slots first. Never outlive a shrinking process budget.
        limit=available;
        if(held>limit)trim(0);
        if(held>limit){++pressure;pause();return false;}
        checkAt=held+32*MiB;
        return true;
    }
    static bool supported(D3DFORMAT f){
        return f==D3DFMT_DXT1||f==D3DFMT_DXT3||f==D3DFMT_DXT5||
            f==D3DFMT_A8R8G8B8||f==D3DFMT_X8R8G8B8;
    }
    static bool valid(const Resource* r){
        return r&&r->ptr&&r->info.kind==Kind::Tex&&r->plan.bytes&&
            !r->plan.pending&&!r->plan.locked;
    }
    // Always unlock both resources, including failed copy and pitch checks.
    static bool copyLevel(IDirect3DTexture9* from,IDirect3DTexture9* to,U level,Layout l){
        D3DLOCKED_RECT a{},b{};
        if(from->LockRect(level,&a,nullptr,D3DLOCK_READONLY|D3DLOCK_NOSYSLOCK)!=D3D_OK)return false;
        bool copied=false;
        if(to->LockRect(level,&b,nullptr,D3DLOCK_NOSYSLOCK)==D3D_OK){
            U bytes=l.columns*l.unit;
            copied=a.pBits&&b.pBits&&a.Pitch>=0&&b.Pitch>=0&&U(a.Pitch)>=bytes&&U(b.Pitch)>=bytes;
            if(copied){
                if(U(a.Pitch)==bytes&&U(b.Pitch)==bytes)memcpy(b.pBits,a.pBits,size_t(bytes)*l.rows);
                else for(size_t row=0;row<l.rows;++row)
                    memcpy(static_cast<Byte*>(b.pBits)+row*b.Pitch,static_cast<Byte*>(a.pBits)+row*a.Pitch,bytes);
            }
            if(to->UnlockRect(level)!=D3D_OK)copied=false;
        }
        return from->UnlockRect(level)==D3D_OK&&copied;
    }
    bool fill(IDirect3DDevice9* d,Resource& r){
        const auto& m=r.info;
        const auto& s=m.surface;
        const auto n=m.levels;
        const auto bytes=r.plan.bytes;
        auto native=r.as<IDirect3DTexture9>();
        if(!n||n>16||s.Pool!=D3DPOOL_MANAGED||s.Usage||!supported(s.Format)||
                !s.Width||!s.Height||s.Width>16384||s.Height>16384||
                bytes>24*MiB||native->GetLOD())return false;
        const Key key={s.Width,s.Height,n,U(s.Format)};
        Ref temp,view;
        auto slot=returned.find(key);
        if(slot!=returned.end()){
            view=std::move(slot->second.view);
            saved-=slot->second.bytes;held-=slot->second.bytes;
            returned.erase(slot);
        }
        bool reuse=bool(view);
        auto found=staging.find(key);
        if(found!=staging.end())temp=found->second;
        else{
            if(allocated+bytes>maxStaging||staging.size()>=128){staging.clear();allocated=0;}
            if(d->CreateTexture(s.Width,s.Height,n,0,s.Format,D3DPOOL_SYSTEMMEM,&temp,nullptr)!=D3D_OK||!temp)
                return false;
            allocated+=bytes;peakTemp=std::max(peakTemp,allocated);
            staging.emplace(key,temp);
        }
        for(U k=0;k<n;++k){
            auto l=pixels(s.Format,std::max(1u,s.Width>>k),std::max(1u,s.Height>>k));
            if(!copyLevel(native,temp.Get(),k,l))return false;
        }
        if(temp->AddDirtyRect(nullptr)!=D3D_OK||
            (!view&&d->CreateTexture(s.Width,s.Height,n,0,s.Format,D3DPOOL_DEFAULT,&view,nullptr)!=D3D_OK)||!view||
            d->UpdateTexture(temp.Get(),view.Get())!=D3D_OK)return false;
        if(!copies.emplace(m.id,Image{std::move(view),bytes,key}).second)return false;
        r.plan.mirrored=true;
        if(reuse)++usedAgain;
        held+=bytes;peak=std::max(peak,held);++created;
        return true;
    }
    bool make(IDirect3DDevice9* d,Resource& r,bool vacantOnly){
        if((!limit||held>=checkAt)&&!room())return false;
        const auto& s=r.info.surface;
        const Key key={s.Width,s.Height,r.info.levels,U(s.Format)};
        if(returned.find(key)==returned.end()){
            if(vacantOnly)return false;
            if(held+r.plan.bytes>limit)trim(r.plan.bytes);
            if(held+r.plan.bytes>limit||copies.size()+returned.size()>=3072)return false;
        }
        try{
            if(fill(d,r)){failures=0;return true;}
        }catch(const std::bad_alloc&){pause();return false;}
        if(++failures>=4)pause();
        return false;
    }
    // Do not copy on an eviction alone. Require a burst of new textures and
    // 16 distinct fully uploaded images in indexed draws in this frame.
    void prepare(IDirect3DDevice9* d){
        U candidates=fresh&mask;fresh=0;
        for(U slot=0;candidates;++slot,candidates>>=1){
            if(!(candidates&1))continue;
            U id=bindings[slot];
            if(copies.count(id))continue;
            mask&=~(1u<<slot);
            auto r=objects.find(id);
            if(!valid(r)||U(frame)-r->plan.filled>2||!supported(r->info.surface.Format))continue;
            if(distinct<_countof(seen)){
                if(std::find(seen,seen+distinct,id)==seen+distinct)seen[distinct++]=id;
                continue;
            }
            bool added=make(d,*r,false);
            if(!scanning)return;
            if(added)mask|=1u<<slot;
        }
    }
public:
    explicit RedrawCopies(Objects& registry):objects(registry){}
    void select(const D3DADAPTER_IDENTIFIER9& id){enabled=budget.select(id);}
    Wide retirementBudget()const{return enabled&&frame>=blocked?budget.available():0;}
    void forget(){mask=fresh=0;}
    Wide redraws()const{return replays;}
    Wide peakMiB()const{return (peak+MiB-1)/MiB;}
    U mode()const{return !enabled?0u:frame<blocked?2u:1u;}
    void reset(){clear();recent=previous=0;blocked=purged=0;}
    // Retry only an allocation that failed before it could publish a resource.
    bool reclaim(HRESULT hr){
        if((hr!=D3DERR_OUTOFVIDEOMEMORY&&hr!=E_OUTOFMEMORY)||(!held&&!allocated))return false;
        ++retakes;pause();return true;
    }
    void failed(HRESULT hr){
        if(hr==D3DERR_DEVICELOST||hr==D3DERR_DEVICENOTRESET||hr==D3DERR_OUTOFVIDEOMEMORY||
            hr==E_OUTOFMEMORY)pause();
    }
    bool canPrepare()const{return enabled&&pool.ready();}
    // One D3D call per idle dispatch. Always poll for game commands before
    // another. Never call a device method from a worker thread.
    void prepareSlot(IDirect3DDevice9* d){
        LoadingSlots::Shape shape{};
        if(!pool.take(shape))return;
        const auto start=ticks();
        if(!enabled||!d||scanning||frame<blocked||
            ((!limit||held>=checkAt)&&!room())||held+shape.bytes>limit||
            copies.size()+returned.size()>=3072){
            pool.stop("limit");return;
        }
        auto& k=shape.key;
        Ref view;
        auto hr=d->CreateTexture(k[0],k[1],k[2],0,D3DFORMAT(k[3]),D3DPOOL_DEFAULT,&view,nullptr);
        if(hr!=D3D_OK||!view){pool.stop("device");failed(hr);return;}
        try{
            if(returned.empty()){savedAt=frame;nextSweep=GetTickCount64()+20000;}
            returned.emplace(k,Image{std::move(view),shape.bytes,k});
        }catch(const std::bad_alloc&){pool.stop("memory");return;}
        saved+=shape.bytes;held+=shape.bytes;peak=std::max(peak,held);++reserved;
        pool.spent(ticks()-start);
    }
    void made(const Meta& m){
        if(enabled&&m.kind==Kind::Tex&&m.surface.Pool==D3DPOOL_MANAGED&&!m.surface.Usage&&
            supported(m.surface.Format)&&m.levels&&m.levels<=16&&
            Wide(m.surface.Width)*m.surface.Height>=128u*128u&&recent<96)++recent;
    }
    void uploaded(IDirect3DDevice9* d,U id){
        if(returned.empty()||frame<blocked||recent<80||scanning||!enabled)return;
        auto r=objects.find(id);
        if(r&&r->plan.parent)r=objects.find(r->plan.parent);
        if(!valid(r)||!supported(r->info.surface.Format)||copies.count(r->info.id))return;
        const auto& s=r->info.surface;
        if(returned.find({s.Width,s.Height,r->info.levels,U(s.Format)})==returned.end())return;
        if(early!=frame){
            if(!room())return;
            if(frame-purged>120)discardViews();
            early=frame;
        }
        if(make(d,*r,true))++prepared;
    }
    void evicted(){
        if(!enabled)return;
        pool.cancel();
        finishBatch();
        if(early!=frame&&frame-purged>120)discardViews();
        purged=frame;++generation;
        if(frame<blocked)return;
        const bool burst=RedrawLimits::burst(previous,recent);
        if((burst||held)&&!room())return;
        if(burst){scanning=true;++opens;}
    }
    void present(Wide n,Wide draws,bool main){
        frame=n;
        if(!enabled)return;
        pool.present(n,draws,main&&!scanning&&n>=blocked,recent);
        previous=recent;recent=0;
        if(scanning||!staging.empty()||failures)finishBatch();
        if(objects.dirtyViews)sweep();
        if(held&&n%30==0)room();
        if(!returned.empty()&&RedrawLimits::expired(n,savedAt,nextSweep,GetTickCount64())){
            if(main&&!scanning&&n>=blocked&&returned.size()>=LoadingSlots::minCount)
                pool.expired(returned,retired,ticks());
            trim();
        }
    }
    void release(U id,bool keep=true){
        if(keep&&enabled&&!created&&opens&&!scanning&&frame>=blocked&&frame-purged>=48){
            auto r=objects.find(id);
            if(valid(r)&&r->plan.bytes>=16384&&r->plan.bytes<=24*MiB&&r->info.levels&&r->info.levels<=16){
                const auto& s=r->info.surface;
                if(s.Pool==D3DPOOL_MANAGED&&!s.Usage&&supported(s.Format))
                    pool.remember(frame,{s.Width,s.Height,r->info.levels,U(s.Format)},r->plan.bytes);
            }
        }
        if(copies.empty())return;
        auto found=copies.find(id);
        if(found!=copies.end()){
            auto r=objects.find(id);
            if(r)r->plan.mirrored=false;
            if(keep&&valid(r)){
                try{
                    auto size=found->second.bytes;
                    if(returned.empty()){savedAt=frame;nextSweep=GetTickCount64()+20000;}
                    returned.emplace(found->second.key,std::move(found->second));
                    saved+=size;++retired;
                    copies.erase(found);
                    return;
                }catch(const std::bad_alloc&){}
            }
            held-=found->second.bytes;copies.erase(found);
        }
    }
    void bound(U slot,U id){
        if(slot>=maxSlots||(!scanning&&copies.empty()&&!mask))return;
        U bit=1u<<slot;
        bindings[slot]=id;
        if(id&&(scanning||copies.count(id))){mask|=bit;fresh|=bit;}
        else{mask&=~bit;fresh&=~bit;}
    }
    bool any()const{return mask!=0;}
    // Resolve IDs again after every possible mutation. Any write, subresource
    // copy, priority, explicit preload, filter or LOD change cancels the plan.
    // The native texture stays bound across the entire wire protocol.
    template<class Draw> HRESULT draw(IDirect3DDevice9* d,bool indexed,Draw submit){
        if(indexed&&scanning&&fresh)prepare(d);
        if(!mask||copies.empty())return submit();
        IDirect3DBaseTexture9* restore[maxSlots];
        Image* active[maxSlots];
        U replaced=0;
        for(U slot=0,bits=mask;bits;++slot,bits>>=1){
            if(!(bits&1))continue;
            auto id=bindings[slot];
            auto it=copies.find(id);
            auto r=objects.find(id);
            if(it==copies.end()||!valid(r)||!r->plan.mirrored){mask&=~(1u<<slot);release(id,false);continue;}
            auto original=r->as<IDirect3DTexture9>();
            IDirect3DBaseTexture9* current=nullptr;
            auto check=d->GetTexture(slot,&current);
            bool same=check==D3D_OK&&current==original;
            if(current)current->Release();
            if(!same||d->SetTexture(slot,it->second.view.Get())!=D3D_OK){
                ++misses;mask&=~(1u<<slot);continue;
            }
            restore[slot]=original;replaced|=1u<<slot;
            active[slot]=&it->second;
        }
        auto hr=submit();
        const bool drawn=SUCCEEDED(hr);
        for(U slot=0;replaced;++slot,replaced>>=1){
            if(!(replaced&1))continue;
            if(drawn){
                auto& image=*active[slot];
                if(image.touched!=generation){
                    if(image.touched){++replays;replayed+=image.bytes;}
                    image.touched=generation;
                }
                ++hits;
            }
            auto undo=d->SetTexture(slot,restore[slot]);
            if(FAILED(undo)){++misses;d->SetTexture(slot,nullptr);hr=undo;}
        }
        return hr;
    }
    void report(Log& log)const{
        pool.report(log,reserved);
        log.say("redraw replays=%llu replayBytes=%llu recovery=%llu",replays,replayed,retakes);
        log.say("redraw slots=%u retired=%llu reused=%llu reserve=%llu ahead=%llu",U(returned.size()),retired,usedAgain,saved,prepared);
        log.say("redraw enabled=%u bursts=%llu created=%llu uses=%llu live=%u bytes=%llu peak=%llu scratch=%u misses=%llu pressure=%llu cleared=%llu stopped=%llu",
            U(enabled),opens,created,hits,U(copies.size()),held,peak,peakTemp,misses,pressure,clears,stops);
    }
};
} // namespace desk
