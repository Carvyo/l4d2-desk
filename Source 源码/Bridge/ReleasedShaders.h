#pragma once
#include "Objects.h"
#include <iterator>
#include <list>
#include <type_traits>
#include <string_view>
#include <wrl/client.h>

namespace desk {
// Keep a small pool of shader objects after removal from the bridge.
// Only exact SM3 programs on this device qualify. A retained object cannot
// be in use by the game, a state block or a shader slot. No file I/O.
class ReleasedShaders {
    using Ref=Microsoft::WRL::ComPtr<IUnknown>;
    struct Saved;
    using Queue=std::list<Saved>;
    using Index=std::multimap<std::string_view,Queue::iterator,std::less<>>;
    struct Saved {
        std::string code;
        Ref shader;
        Index::iterator key;
        Wide frame=0;
        ULONGLONG time=0;
        bool used=false;
    };
    struct Program { std::string code;bool used=false; };
    // The memory limit includes keys for both live and retired programs.
    // Driver memory is separate. The count and expiry also bound driver objects.
    static constexpr U limit=1536, maxBytes=8*1024*1024;
    Queue ready;
    Index index;
    std::unordered_map<U,Program> tracked;
    U bytes=0,highest=0,sample=0;
    Wide suspend=0,selected=0,reused=0,retained=0,reusedHot=0,ignored=0,expired=0,pressure=0;
    bool blocks=false;
    void backOff(Wide frame)noexcept{
        flush();suspend=frame+300;
    }
    bool enough(Wide frame)noexcept{
        if(frame<suspend)return false;
        if(sample){--sample;return true;}
        MEMORYSTATUSEX s{sizeof(s)};
        constexpr auto floor=2048ull*1024*1024;
        if(!GlobalMemoryStatusEx(&s)||s.ullAvailPhys<=floor||s.ullAvailPageFile<=floor){
            backOff(frame);++pressure;return false;
        }
        sample=127;return true;
    }
    void remember(U id,std::string_view text)noexcept{
        if(tracked.size()>=2048||text.size()>maxBytes-bytes)return;
        try{
            if(tracked.emplace(id,Program{std::string(text)}).second)bytes+=U(text.size());
        }catch(const std::bad_alloc&){flush();}
    }
    static bool stale(const Saved& s,Wide frame,ULONGLONG now){
        return frame-s.frame>240||now-s.time>45000;
    }
    void remove(Queue::iterator i)noexcept{
        bytes-=U(i->code.size());
        index.erase(i->key);ready.erase(i);
    }
    static bool detached(IDirect3DDevice9* d,const Resource& r)noexcept{
        if(r.info.kind==Kind::PS){
            Microsoft::WRL::ComPtr<IDirect3DPixelShader9> shader;
            return d->GetPixelShader(&shader)==D3D_OK&&shader.Get()!=r.ptr;
        }
        Microsoft::WRL::ComPtr<IDirect3DVertexShader9> shader;
        return d->GetVertexShader(&shader)==D3D_OK&&shader.Get()!=r.ptr;
    }
    IUnknown* take(IDirect3DDevice9* d,std::string_view text,Wide frame)noexcept{
        auto r=index.equal_range(text);
        if(r.first==r.second)return nullptr;
        auto now=GetTickCount64();
        // Prefer a previously bound object. Bound this search even when a
        // material pack creates thousands of duplicates. Entries are consumed
        // once, preserving separate identities for simultaneous creations.
        auto choice=ready.end();
        for(U scan=0;r.first!=r.second&&scan<12;++scan){
            auto saved=(r.first++)->second;
            if(stale(*saved,frame,now)){remove(saved);++expired;continue;}
            if(saved->used){choice=saved;break;}
            if(choice==ready.end())choice=saved;
        }
        if(choice==ready.end())return nullptr;
        if(d->TestCooperativeLevel()!=D3D_OK){backOff(frame);return nullptr;}
        auto ptr=choice->shader.Detach();
        if(choice->used)++reusedHot;
        ++reused;remove(choice);
        return ptr;
    }
public:
    ReleasedShaders()=default;
    ReleasedShaders(const ReleasedShaders&)=delete;
    ReleasedShaders& operator=(const ReleasedShaders&)=delete;
    void flush()noexcept{
        tracked.clear();index.clear();ready.clear();bytes=sample=0;
    }
    // State blocks are opaque. After the first block operation we stop
    // retaining anything that has ever been passed to Set*Shader.
    void state()noexcept{
        if(!blocks){blocks=true;flush();}
    }
    void tick(Wide frame)noexcept{
        if(ready.empty())return;
        auto now=GetTickCount64();
        for(U k=0;k<12&&!ready.empty()&&stale(ready.front(),frame,now);++k){
            remove(ready.begin());++expired;
        }
    }
    void bound(U id)noexcept{
        if(!id||tracked.empty())return;
        auto i=tracked.find(id);
        if(i!=tracked.end())i->second.used=true;
    }
    void release(Objects& objects,IDirect3DDevice9* d,U id)noexcept{
        if(tracked.empty())return;
        auto it=tracked.find(id);
        if(it==tracked.end())return;
        auto token=tracked.extract(it);
        auto& program=token.mapped();
        U n=U(program.code.size());bytes-=n;
        auto r=objects.find(id);
        if(!r||!r->ptr||(r->info.kind!=Kind::PS&&r->info.kind!=Kind::VS))return;
        // No pure device assumptions. A failed binding check keeps this object
        // on the original Release path. Never retain bound/captured objects.
        if(program.used&&(blocks||!detached(d,*r))){++ignored;return;}
        auto frame=objects.stats.presents;
        if(!enough(frame))return;
        try{
            ready.emplace_back();
            auto i=std::prev(ready.end());
            i->shader=r->ptr;
            i->code=std::move(program.code);
            i->frame=frame;i->time=GetTickCount64();i->used=program.used;
            i->key=index.emplace(i->code,i);
            bytes+=n;++retained;
            if(ready.size()>limit)remove(ready.begin());
            highest=std::max(highest,U(ready.size()));
        }catch(const std::bad_alloc&){flush();}
    }
    template<class T> HRESULT make(Objects& objects,IDirect3DDevice9* d,const DWORD* code,U size,Meta& out){
        static_assert(std::is_same_v<T,IDirect3DPixelShader9>||std::is_same_v<T,IDirect3DVertexShader9>);
        constexpr Kind kind=std::is_same_v<T,IDirect3DPixelShader9>?Kind::PS:Kind::VS;
        auto frame=objects.stats.presents;
        auto key=std::string_view(reinterpret_cast<const char*>(code),size);
        bool candidate=size>=16&&size<=8192&&!(size%4)&&
            code[0]==(kind==Kind::PS?D3DPS_VERSION(3,0):D3DVS_VERSION(3,0))&&enough(frame);
        if(candidate)++selected;
        auto ptr=static_cast<T*>(candidate&&!ready.empty()?take(d,key,frame):nullptr);
        if(!ptr){
            auto create=[&](){
                if constexpr(kind==Kind::PS)return d->CreatePixelShader(code,&ptr);
                else return d->CreateVertexShader(code,&ptr);
            };
            auto hr=create();
            if(!ready.empty()&&(hr==E_OUTOFMEMORY||hr==D3DERR_OUTOFVIDEOMEMORY)){
                if(ptr){ptr->Release();ptr=nullptr;}
                backOff(frame);++pressure;
                hr=create();
            }
            if(FAILED(hr)){
                if(ptr)ptr->Release();
                backOff(frame);return hr;
            }
        }
        auto created=objects.stats.totalObjects;
        auto hr=objects.publish(ptr,kind,out);
        if(SUCCEEDED(hr)&&out.id&&candidate&&frame>=suspend){
            if(objects.stats.totalObjects!=created)remember(out.id,key);
            else bound(out.id);
        }
        return hr;
    }
    Wide hits()const{return reused;}
    void report(Log& log)const{
        log.say("programs candidates=%llu saved=%llu reused=%llu bound=%llu rejected=%llu expired=%llu pressure=%llu blocks=%u peak=%u size=%zu bytes=%u",
            selected,retained,reused,reusedHot,ignored,expired,pressure,blocks?1u:0u,highest,ready.size(),bytes);
    }
};
} // namespace desk
