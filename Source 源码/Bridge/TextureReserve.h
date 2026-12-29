#pragma once
#include "TextureSource.h"

namespace desk {
namespace hd {
// Device-thread only. Empty MANAGED textures with backed CPU pages avoid
// paying the first allocation and page faults inside a series of draws.
// No texture ever exposed to the application may come back into this pool.
class TextureReserve {
    struct Blank {
        IDirect3DTexture9* ptr=nullptr;
        U w=0,h=0,levels=0,bytes=0;
        D3DFORMAT format=D3DFMT_UNKNOWN;
        bool matches(const Meta& m)const{
            const auto& d=m.surface;
            return ptr&&w==d.Width&&h==d.Height&&levels==m.levels&&format==d.Format;
        }
        void reset(){if(ptr){ptr->Release();ptr=nullptr;}}
        ~Blank(){reset();}
    };
    std::array<Blank,24> slots{};
    Wide held=0,peak=0,used=0,filled=0,prepared=0,worst=0,next=0,skipped=0;
    static Wide limit(Wide retired){return std::min<Wide>(24u<<20,retired/6);}
    static bool same(const Meta& a,const Meta& b){
        const auto& p=a.surface;const auto& q=b.surface;
        return p.Width==q.Width&&p.Height==q.Height&&p.Format==q.Format&&a.levels==b.levels;
    }
    static bool make(Blank& slot,IDirect3DDevice9* d,const Meta& meta,const Origin& source,U bytes){
        auto& desc=meta.surface;
        // Same model as the cold restore. Never expose this storage before
        // a full overwrite from a verified source on the device thread.
        Blank temp;
        if(FAILED(d->CreateTexture(desc.Width,desc.Height,meta.levels,0,desc.Format,
                 D3DPOOL_MANAGED,&temp.ptr,nullptr))||!temp.ptr||temp.ptr->GetLevelCount()!=meta.levels)return false;
        for(U i=0;i<meta.levels;i++){
            const auto& a=source.data[i];
            D3DLOCKED_RECT view{};
            if(FAILED(temp.ptr->LockRect(i,&view,nullptr,D3DLOCK_NOSYSLOCK)))return false;
            bool ok=view.pBits&&view.Pitch>0&&U(view.Pitch)>=a.row;
            if(ok){
                if(U(view.Pitch)==a.row)memset(view.pBits,0,a.bytes());
                else for(U y=0;y<a.rows;y++)memset((Byte*)view.pBits+size_t(y)*view.Pitch,0,a.row);
            }
            if(FAILED(temp.ptr->UnlockRect(i))||!ok)return false;
        }
        slot.w=desc.Width;slot.h=desc.Height;slot.levels=meta.levels;
        slot.format=desc.Format;slot.bytes=bytes;
        slot.ptr=temp.ptr;temp.ptr=nullptr;
        return true;
    }
public:
    TextureReserve()=default;
    TextureReserve(const TextureReserve&)=delete;
    TextureReserve& operator=(const TextureReserve&)=delete;
    Wide bytes()const{return held;}
    void trim(Wide retired){
        const Wide budget=limit(retired);
        for(auto& s:slots){
            if(held<=budget)return;
            if(s.ptr){s.reset();held-=s.bytes;}
        }
    }
    IDirect3DTexture9* take(const Meta& target){
        if(held)for(auto& s:slots)if(s.matches(target)){
            auto p=s.ptr;s.ptr=nullptr;
            held-=s.bytes;++used;filled+=s.bytes;
            return p;
        }
        return nullptr;
    }
    template<typename Set>
    void prepare(IDirect3DDevice9* device,const Set& tickets,Wide retired,Wide frame,Wide frequency){
        const auto budget=limit(retired);
        if(!device||frame<next||held+(512u<<10)>budget)return;
        next=frame+4;
        Blank* slot=nullptr;
        for(auto& s:slots)if(!s.ptr){slot=&s;break;}
        if(!slot){next=frame+45;return;}
        using Entry=typename Set::mapped_type;
        struct Shape {const Entry* sample=nullptr;U count=0,ready=0;};
        // Only consider formats which are actually missing in this scene.
        // Favor shapes that account for most of the remaining cold bytes.
        std::array<Shape,16> shapes{};
        for(const auto& pair:tickets){
            const auto& t=pair.second;
            if(!t.cold||!t.origin||t.bytes>(6u<<20)||t.bytes+held>budget)continue;
            for(auto& shape:shapes){
                if(shape.sample&&!same(t.meta,shape.sample->meta))continue;
                shape.sample=&t;++shape.count;break;
            }
        }
        Wide best=0;
        const Entry* match=nullptr;
        for(auto& shape:shapes)if(shape.sample){
            const auto& t=*shape.sample;
            for(const auto& s:slots)if(s.matches(t.meta))++shape.ready;
            if(shape.ready>=shape.count)continue;
            Wide score=t.bytes*(shape.count-shape.ready)/(shape.ready+1);
            if(score>best){best=score;match=&t;}
        }
        if(!match){next=frame+45;return;}
        LARGE_INTEGER a{},b{};QueryPerformanceCounter(&a);
        if(!make(*slot,device,match->meta,*match->origin,U(match->bytes))){
            ++skipped;trim(0);next=frame+1200;return;
        }
        held+=slot->bytes;++prepared;peak=std::max(peak,held);
        QueryPerformanceCounter(&b);
        Wide us=Wide(b.QuadPart-a.QuadPart)*1000000/frequency;
        worst=std::max(worst,us);
        if(us>=1500)next=frame+600;
    }
    void report(Log& log)const{
        log.say("hd reserve bytes=%llu peak=%llu prepared=%llu used=%llu filled=%llu worstUs=%llu skipped=%llu",
                held,peak,prepared,used,filled,worst,skipped);
    }
};
} // hd
} // desk
