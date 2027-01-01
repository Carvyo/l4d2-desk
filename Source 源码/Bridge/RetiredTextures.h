#pragma once
#include "Objects.h"

namespace desk {
// A game handle still dies at Release. At most once after a successful
// eviction, hold an extra reference to managed 2D textures in a large
// release burst. Idle releases yield to commands and cancellation on the
// same device thread. With constant traffic, drain progressively across
// the next four frames. No copies or worker threads.
class RetiredTextures {
    static constexpr Wide MiB=1024ull*1024;
    static constexpr U limit=384;
    struct Entry { IUnknown* object=nullptr; Wide bytes=0; };
    Entry pending[limit]{};
    Wide totalBytes=0;
    U held=0,accepted=0,releases=0;
    Wide room=0,eligibleUntil=0,deadline=0;
    ULONGLONG expires=0;
    bool burst=false;
public:
    RetiredTextures()=default;
    RetiredTextures(const RetiredTextures&)=delete;
    RetiredTextures& operator=(const RetiredTextures&)=delete;
    ~RetiredTextures(){clear();}
    bool accepting()const noexcept{return burst&&held<limit;}
    bool work()const noexcept{return held!=0;}
    void one()noexcept{
        if(!held)return;
        pending[--held].object->Release();
        pending[held]={};
    }
    void clear()noexcept{
        while(held)one();
        burst=false;
        eligibleUntil=0;
    }
    void evicted(Wide frame)noexcept{eligibleUntil=frame+64;}
    void start(Wide frame,bool allow,bool safe=true)noexcept{
        // If presents stop during a long loading sequence, drain at the
        // next batch boundary as well. With no traffic the idle path drains.
        if(held&&(frame>=deadline||GetTickCount64()>=expires))clear();
        // With no idle gap, avoid moving the whole wait onto frame four.
        // Only pay the outstanding part of this frame's share. Idle releases
        // already reduce the prefix sum at the top of the stack. Another
        // batch in the same frame therefore cannot spend the share twice.
        if(held&&safe&&deadline-frame<4){
            // In long size-ordered bursts a quarter of the bytes may
            // represent hundreds of calls. Count that fixed driver cost
            // as well. These weights never affect the memory allowance.
            // Use the initial count so idle work cannot change the shares.
            const Wide perObject=(accepted>=64?768ull:64ull)*1024;
            const auto target=(totalBytes+perObject*accepted)*(deadline-frame)/4;
            while(held>1&&pending[held-1].bytes+perObject*held>target)one();
        }
        burst=allow&&safe&&!held&&frame<eligibleUntil;
        releases=0;
    }
    // Padded storage estimates do not include private driver allocations.
    // Leave headroom on all three budgets, even though these are references
    // to existing objects and not newly allocated images.
    static Wide allowance(Wide gpu,Wide physical,Wide commit)noexcept{
        if(physical<4096*MiB||commit<4096*MiB)return 0;
        return std::min({448*MiB,gpu,physical/12,commit/12});
    }
    static Wide capacity(Wide gpu)noexcept{
        MEMORYSTATUSEX m{sizeof(m)};
        if(!gpu||!GlobalMemoryStatusEx(&m))return 0;
        return allowance(gpu,m.ullAvailPhys,m.ullAvailPageFile);
    }
    bool reclaim(HRESULT hr)noexcept{
        if(!held||(hr!=D3DERR_OUTOFVIDEOMEMORY&&hr!=E_OUTOFMEMORY))return false;
        clear();
        return true;
    }
    static Wide footprint(const Meta& m)noexcept{
        if(m.kind!=Kind::Tex||!m.levels||m.levels>16||m.surface.Pool!=D3DPOOL_MANAGED||
           m.surface.Usage||m.surface.Width>4096||m.surface.Height>4096)return 0;
        auto w=m.surface.Width,h=m.surface.Height;
        if(!w||!h)return 0;
        Wide bytes=0;
        try{
            for(U i=0;i<m.levels;++i){
                auto l=pixels(m.surface.Format,w,h);
                bytes+=Wide((l.unit*l.columns+255u)&~255u)*l.rows;
                w=std::max(1u,w/2);h=std::max(1u,h/2);
            }
        }catch(HRESULT){return 0;}
        return bytes<=16*MiB?bytes:0;
    }
    template<class Budget>
    void offer(const Resource* r,Wide frame,Budget budget)noexcept{
        if(!burst||++releases<24||held==limit||!r||!r->ptr||r->plan.locked||r->plan.pending)return;
        auto bytes=footprint(r->info);
        if(!bytes)return;
        if(eligibleUntil){
            eligibleUntil=0;
            room=budget();
            if(!room){burst=false;return;}
            totalBytes=0;
            accepted=0;
            deadline=frame+4;
            expires=GetTickCount64()+250;
        }
        if(bytes>room)return;
        r->ptr->AddRef();
        room-=bytes;
        totalBytes+=bytes;
        ++accepted;
        pending[held++]={r->ptr,totalBytes};
    }
};
}
