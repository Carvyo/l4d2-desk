#pragma once
#include "Channel.h"
#include "LockSlots.h"
#include <map>
namespace desk {
template<class T> HRESULT retain(T* p,T** output){
    if(!output)return bad;
    *output=p;
    if(p)p->AddRef();
    return S_OK;
}
struct View {
    Mapping map;
    U reusable=0;
    struct Atlas { U id=0,flags=0,run=0,pitch=0,bytes=0; } atlas;
};
struct Session:Channel {
    IDirect3DDevice9* device;
    D3DPRESENT_PARAMETERS present{};
    UploadPool streaming;
    // On scene loads the host reuses the first arena pages for most
    // subresources. Retain at most one unlocked mapping until the next
    // Present or Reset. A live lock always owns its own view.
    View spare;
    LockSlots<View> views;
    DWORD memoryCheck=0;
    bool space=false;
    bool roomForView(){
        DWORD now=GetTickCount();
        if(!memoryCheck||now-memoryCheck>=1000){
            MEMORYSTATUSEX state{sizeof(state)};
            space=GlobalMemoryStatusEx(&state)&&state.ullAvailVirtual>256u*1024*1024;
            memoryCheck=now;
        }
        return space;
    }
    void trimView(){
        if(spare.map.p){UnmapViewOfFile(spare.map.p);spare.map.p=nullptr;spare.reusable=0;spare.atlas={};}
    }
    bool acquire(View& lockView,const LockInfo& info,bool image){
        if(!info.bytes || Wide(info.start)+info.bytes>arenaBytes)return false;
        if(image && !info.start && info.bytes<=16u*1024*1024 && roomForView()){
            if(info.bytes<=spare.reusable){
                std::swap(lockView.map.p,spare.map.p);
                std::swap(lockView.reusable,spare.reusable);
                return true;
            }
            lockView.reusable=info.bytes;
        }
        // Drop the previous reservation before asking 32-bit Windows for a
        // larger or unrelated view, including concurrent and buffer locks.
        trimView();
        return lockView.map.map(arenaHandle(),info.bytes,info.start);
    }
    void recycle(View& lockView){
        if(lockView.reusable){
            std::swap(lockView.map.p,spare.map.p);
            std::swap(lockView.reusable,spare.reusable);
        }
    }
    // Keep the caller's rectangle and pitch semantics. Only promote a
    // sustained, uninterrupted run on the same small managed surface.
    // At most one larger view per frame. A submitted Unlock ends the run.
    Wide atlasMaps=0,atlasSaved=0;
    bool promoted=false;
    bool tile(View& atlasView,const Meta& m,U flags,const RECT& rect){
        if(!preloadActive())return false;
        if(m.kind!=Kind::Surface&&(m.kind!=Kind::Tex||m.levels!=1))return false;
        const auto& s=m.surface;
        if(s.Pool!=D3DPOOL_MANAGED||s.Usage||s.Width!=256||s.Height!=256||
            (s.Format!=D3DFMT_A8R8G8B8&&s.Format!=D3DFMT_X8R8G8B8)||
            (flags&~U(D3DLOCK_NOSYSLOCK))||rect.left<0||rect.top<0||
            rect.right<=rect.left||rect.bottom<=rect.top||U(rect.right)>s.Width||U(rect.bottom)>s.Height||
            rect.right-rect.left>64||rect.bottom-rect.top>64)return false;
        auto& last=spare.atlas;
        const U payload=4*U(rect.right-rect.left)*U(rect.bottom-rect.top);
        atlasView.atlas={m.id,flags,1,0,payload};
        if(m.id!=last.id||last.flags!=flags||!spare.map.p||!lastUnlock(m.id))return false;
        atlasView.atlas.run=std::min(32u,last.run+1);
        atlasView.atlas.bytes=std::min(16384u,last.bytes+payload);
        // A full 256 KiB staging view does not pay off for tiny edits.
        if(atlasView.atlas.run<32||atlasView.atlas.bytes<16384)return false;
        if(last.pitch==s.Width*4&&last.pitch*s.Height<=spare.reusable&&reopen(m.id)){
            atlasView.atlas.pitch=last.pitch;
            std::swap(atlasView.map.p,spare.map.p);
            std::swap(atlasView.reusable,spare.reusable);
            ++atlasSaved;
            return true;
        }
        if(promoted||!roomForView())return false;
        promoted=true;
        return true;
    }
    ~Session(){
        if(atlasMaps)log.say("atlas full=%llu joined=%llu",atlasMaps,atlasSaved);
    }
    // Source repeatedly requests, binds and drops level zero of a small set of
    // 2D render textures. Lease the host handle only while its parent lives.
    // No COM wrapper, client-side allocation or parent AddRef in this cache.
    struct Level { U parent=0;Meta meta{}; };
    std::array<Level,64> levels{};
    // Only one outstanding tail per device. The client owns each unclaimed
    // host ID until the actual GetSurfaceLevel transfers it to a wrapper.
    LevelTail tail{};
    U tailParent=0;
    void clearTail(){
        for(U i=0;i<tail.count;i++){
            U subId=tail.surfaces[i].id;
            if(subId&&!ids.count(subId))post(Op::Release,{subId});
        }
        tail.count=tailParent=0;
    }
    Level* lease(U handle){
        for(auto& row:levels)if(row.meta.id==handle&&handle)return &row;
        return nullptr;
    }
    void evict(Level& row){
        if(row.parent && !ids.count(row.meta.id))post(Op::Release,{row.meta.id});
        row={};
    }
    void clearLevels(){for(auto& row:levels)evict(row);}
    void drop(U handle,Kind kind){
        if(kind==Kind::Tex){
            if(tailParent==handle)clearTail();
            auto& row=levels[handle%levels.size()];
            if(row.parent==handle)evict(row);
        }
        if(kind!=Kind::Surface||!lease(handle))post(Op::Release,{handle});
    }
    std::unordered_map<U,IUnknown*> ids;
    std::unordered_map<IUnknown*,U> refs;
    // Recycle up to 64 pairs of detached map nodes per device. Neither node
    // keeps a pointer, an object ID or an extra COM reference.
    struct Pair {
        decltype(ids)::node_type id;
        decltype(refs)::node_type ref;
    };
    std::array<Pair,64> idle{};
    size_t freeCount=0;
    void remember(U id,IUnknown* p){
        Pair cached;
        if(freeCount)cached=std::move(idle[--freeCount]);
        if(cached.id){
            cached.id.key()=cached.ref.mapped()=id;
            cached.ref.key()=cached.id.mapped()=p;
        }
        if(!(cached.id?ids.insert(std::move(cached.id)).inserted:ids.emplace(id,p).second))throw bad;
        try{
            if(!(cached.ref?refs.insert(std::move(cached.ref)).inserted:refs.emplace(p,id).second))throw bad;
        }catch(...){ids.erase(id);throw;}
    }
    void forget(U id,IUnknown* p){
        if(freeCount==idle.size()){refs.erase(p);ids.erase(id);return;}
        auto& row=idle[freeCount];
        row.id=ids.extract(id);
        row.ref=refs.extract(p);
        if(!row.id||!row.ref){row={};return;}
        row.id.key()=row.ref.mapped()=0;
        row.ref.key()=row.id.mapped()=nullptr;
        ++freeCount;
    }
    explicit Session(IDirect3DDevice9* dev):device(dev){}
private:
    U lookup(IUnknown* p)const{
        if(!p)return 0;
        auto f=refs.find(p);return f!=refs.end()?f->second:UINT32_MAX;
    }
public:
    U id(IUnknown* p){
        if(!p)return 0;
        auto lk=hold();return lookup(p);
    }
    HRESULT bind(Op op,IUnknown* p){
        auto lk=hold();return queue(op,{lookup(p)});
    }
    HRESULT bind(Op op,U slot,IUnknown* p,U off=0,U stride=0){
        auto lk=hold();return queue(op,{slot,lookup(p),off,stride});
    }
    HRESULT show(const RECT* a,const RECT* b,HWND dest,U chain=0,DWORD flags=0){
        auto lk=hold();
        trimView();clearTail();promoted=false;
        PairRect rects{};if(a)rects.a=*a;if(b)rects.b=*b;
        return ask(Op::Present,{a!=nullptr,b!=nullptr,hwndId(dest),chain,flags},&rects,sizeof(rects));
    }
    IUnknown* wrap(const Meta& m,IUnknown* container);
    template<class T> HRESULT fetch(T** output,Op op,Args args={},const void* data=nullptr,U len=0,IUnknown* container=nullptr,bool retainLevel=false){
        if(!output)return bad;
        *output=nullptr;
        auto lk=hold();
        const bool level=retainLevel && op==Op::Level && args[1]==0 && container;
        auto& row=levels[args[0]%levels.size()];
        HRESULT hr=S_OK;
        Meta m{};
        // Reuse only a binding confirmed by the host in a finished batch. A
        // queued bind invalidates it. Neither the wrapper nor its owner is pinned.
        const U bound=op==Op::GetRT&&!args[0]?primary():0;
        if(bound){
            auto live=ids.find(bound);
            if(live!=ids.end()){++timing.skipped;return retain(static_cast<T*>(live->second),output);}
            auto cached=lease(bound);
            if(cached){m=cached->meta;++timing.skipped;}
        }
        if(retainLevel && tailParent==args[0] && args[1]>=2 && args[1]-2<tail.count){
            auto& slot=tail.surfaces[args[1]-2];
            if(slot.id){m=slot;slot.id=0;++timing.skipped;}
        }
        if(level && row.parent==args[0] && row.meta.id){
            m=row.meta;++timing.skipped;
        }else if(!m.id){
            // Wait for observed sequential access; a level-zero-only lookup
            // (including a render target) never asks for speculative surfaces.
            const bool bulk=retainLevel && op==Op::Level && args[1]==1 && row.parent==args[0] &&
                row.meta.surface.Pool==D3DPOOL_MANAGED && !row.meta.surface.Usage;
            if(bulk){clearTail();args.words[3]=1;}
            hr=ask(op,args,data,len);if(FAILED(hr))return hr;
            m=reply().obj;
            if(bulk){
                auto& extra=reply().value<LevelTail>();
                if(extra.count && extra.count<=_countof(tail.surfaces)){
                    tailParent=args[0];tail.count=extra.count;
                    std::copy_n(extra.surfaces,tail.count,tail.surfaces);
                }
            }
        }
        if(!m.id)return hr;
        auto it=ids.find(m.id);
        if(it!=ids.end())return retain(static_cast<T*>(it->second),output);
        // A leased surface may also be reacquired via GetRenderTarget.
        auto cached=m.kind==Kind::Surface?lease(m.id):nullptr;
        if(cached){
            auto parent=ids.find(cached->parent);
            if(parent==ids.end()){evict(*cached);return bad;}
            container=parent->second;
        }
        // GetRenderTarget(0), GetBackBuffer and the chain must agree even
        // when the very first reference came through the device. A surface
        // holds the chain, never the other way round.
        struct ChainRef {
            IDirect3DSwapChain9* ptr=nullptr;
            ~ChainRef(){if(ptr)ptr->Release();}
        } parent;
        if(!container && m.kind==Kind::Surface && (op==Op::Back||m.implicitChain)){
            auto status=fetch(&parent.ptr,Op::Swap,{0});
            if(FAILED(status)||!parent.ptr){
                post(Op::Release,{m.id});
                return FAILED(status)?status:bad;
            }
            container=parent.ptr;
        }
        try{
            IUnknown* ptr=wrap(m,container);
            if(!ptr){if(!cached)post(Op::Release,{m.id});return bad;}
            if(level&&!cached){evict(row);row={args[0],m};}
            *output=static_cast<T*>(ptr);return hr;
        }catch(HRESULT code){if(!cached)post(Op::Release,{m.id});return code;}
        catch(const std::bad_alloc&){if(!cached)post(Op::Release,{m.id});return E_OUTOFMEMORY;}
    }
};
struct GuidLess { bool operator()(const GUID& a,const GUID& b)const{return memcmp(&a,&b,sizeof(GUID))<0;} };
struct HiddenData {
    std::vector<Byte> bytes;
    IUnknown* object=nullptr;
    ~HiddenData(){if(object)object->Release();}
};
struct StreamLock {
    UploadPool::Buffer staging;
    U n=0,offset=0,flags=0;
};
inline UINT mip(UINT size,UINT level){return level>=32?1:std::max(1u,size>>level);}
#define HR HRESULT STDMETHODCALLTYPE
#define RET(T) T STDMETHODCALLTYPE
// Each specialization has only the COM vtable defined by its Windows SDK interface.
// Shared methods implement the common resource, texture and subresource contracts.
template<class Interface,const IID* iface>
class Remote final:public Interface {
    Session& s;
    const Meta m;
    const U id;
    IUnknown* owner;
    ULONG refs=1;
    U priority=0,lod=0;
    D3DTEXTUREFILTERTYPE filter=D3DTEXF_LINEAR;
    using ExtraData=std::map<GUID,HiddenData,GuidLess>;
    std::unique_ptr<ExtraData> attributes;
    U activeLocks=0;
    // Streaming buffers have one lock at offset zero in the subresource map.
    // Keep its staging metadata inline to avoid a heap node per draw upload.
    struct Empty {};
    static constexpr bool buffer=std::is_same_v<Interface,IDirect3DVertexBuffer9>||
                                 std::is_same_v<Interface,IDirect3DIndexBuffer9>;
    std::conditional_t<buffer,StreamLock,Empty> stream;
    HRESULT lock(U level,U face,U flags,const void* region,U bytes,void** address,INT* pitch,INT* slice,U offset=0,U length=0){
        if(!address)return bad;
        *address=nullptr;
        auto lk=s.hold();
        const LockKey key{id,level,face};
        if constexpr(buffer){
            if(stream.staging.bytes||activeLocks!=0)return bad;
            U size=m.kind==Kind::Vertex?m.vertex.Size:m.index.Size;
            U usage=m.kind==Kind::Vertex?m.vertex.Usage:m.index.Usage;
            if(offset>=size || length>size-offset)return bad;
            if(!length)length=size-offset;
            if((usage&D3DUSAGE_WRITEONLY)&&!(flags&D3DLOCK_READONLY)&&length<=batchBytes-sizeof(Packet)){
                stream.staging=s.streaming.take(length);
                if(!stream.staging.bytes)return E_OUTOFMEMORY;
                stream.n=length;stream.offset=offset;stream.flags=flags;
                *address=stream.staging.bytes.get();return S_OK;
            }
        }
        View* acquired;
        try{acquired=s.views.insert(key);}catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
        if(!acquired)return bad;
        auto& v=*acquired;
        const bool measure=s.timing.activity&&region&&bytes==sizeof(RECT)&&
            (m.kind==Kind::Tex||m.kind==Kind::Surface);
        const auto started=measure?ticks():0;
        const auto rect=!buffer&&!face&&!level&&region&&bytes==sizeof(RECT)?static_cast<const RECT*>(region):nullptr;
        bool whole=rect&&s.tile(v,m,flags,*rect);
        LockInfo info{};
        if(!v.atlas.pitch){
            auto hr=s.ask(Op::Lock,{id,level,face,flags,offset,length},whole?nullptr:region,whole?0:bytes);
            if(whole&&(hr==E_OUTOFMEMORY||hr==D3DERR_OUTOFVIDEOMEMORY)){
                v.atlas={};whole=false;
                hr=s.ask(Op::Lock,{id,level,face,flags,offset,length},region,bytes);
            }
            if(FAILED(hr)){s.views.erase(key);return hr;}
            info=s.reply().value<LockInfo>();
            if(whole&&(info.pitch!=m.surface.Width*4||info.bytes!=info.pitch*m.surface.Height||
                       !s.acquire(v,info,true))){
                // The original smaller region may still fit a fragmented
                // address space. Cancel the unexposed lock before retrying.
                auto cancel=s.ask(Op::Unlock,{id,level,face,1});
                if(FAILED(cancel)){s.views.erase(key);return cancel;}
                v.reusable=0;v.atlas={};whole=false;
                hr=s.ask(Op::Lock,{id,level,face,flags,offset,length},region,bytes);
                if(FAILED(hr)){s.views.erase(key);return hr;}
                info=s.reply().value<LockInfo>();
            }
            if(!whole&&!s.acquire(v,info,!buffer)){
                s.ask(Op::Unlock,{id,level,face,1});s.views.erase(key);return E_OUTOFMEMORY;
            }
            if(whole){v.atlas.pitch=info.pitch;++s.atlasMaps;}
        }else info.pitch=v.atlas.pitch;
        if(s.trace && m.kind==Kind::Surface&&m.surface.Format==D3DFMT_A16B16G16R16)s.log.say("wide lock id=%u parent=%u bytes=%u",id,s.id(owner),info.bytes);
        if(measure)s.timing.detail.region(started,ticks(),whole?U(rect->right-rect->left)*U(rect->bottom-rect->top)*4:info.bytes);
        // A level can be released and reacquired through its parent while still mapped.
        ++activeLocks;
        if(owner)++refs;
        *address=whole?static_cast<Byte*>(v.map.p)+rect->top*info.pitch+rect->left*4:v.map.p;
        if(pitch)*pitch=info.pitch;if(slice)*slice=info.slice;return S_OK;
    }
    HRESULT unlock(U level,U face=0){
        auto lk=s.hold();
        if constexpr(buffer){
            if(stream.staging.bytes){
                auto hr=s.post(Op::Upload,{id,stream.offset,stream.flags},stream.staging.bytes.get(),stream.n);
                if(SUCCEEDED(hr))++s.timing.uploads;
                s.streaming.recycle(std::move(stream.staging));return hr;
            }
        }
        const LockKey key{id,level,face};
        auto view=s.views.find(key);
        if(!view)return bad;
        auto hr=s.post(Op::Unlock,{id,level,face});
        if(SUCCEEDED(hr)){
            s.spare.atlas=view->reusable?view->atlas:View::Atlas{};
            s.recycle(*view);
        }
        s.views.erase(key);
        --activeLocks;
        if(owner){lk.unlock();Release();}
        return hr;
    }
    HRESULT readFunction(Op op,void* data,UINT* size,U unit){
        if(!size)return bad;
        auto lk=s.hold();auto hr=s.ask(op,{id});if(FAILED(hr))return hr;
        U n=s.reply().v[0];if(n>replyBytes/unit)return bad;
        if(data&&*size<n){*size=n;return D3DERR_MOREDATA;}
        *size=n;if(data)memcpy(data,s.reply().data,n*unit);
        return hr;
    }
public:
    Remote(Session& session,const Meta& meta,IUnknown* parent):s(session),m(meta),id(meta.id),owner(parent){
        s.remember(id,this);
        s.device->AddRef();if(owner)owner->AddRef();
    }
    HR QueryInterface(REFIID iid,void** out)override{
        if(!out)return E_POINTER;*out=nullptr;
        if(iid==IID_IUnknown||iid==*iface||
           (iid==IID_IDirect3DResource9 && m.kind>=Kind::Tex&&m.kind<=Kind::Index&&m.kind!=Kind::Volume)||
           (iid==IID_IDirect3DBaseTexture9 && m.kind>=Kind::Tex&&m.kind<=Kind::VolumeTex)){
            *out=static_cast<Interface*>(this);AddRef();return S_OK;
        }
        return E_NOINTERFACE;
    }
    RET(ULONG) AddRef()override{auto lk=s.hold();return ++refs;}
    RET(ULONG) Release()override{
        {
            auto lk=s.hold();
            if(s.trace && owner && activeLocks!=0 && refs==2)s.log.say("surface kept through lock id=%u parent=%u",id,s.id(owner));
            if(--refs)return refs;
            if constexpr(buffer)if(stream.staging.bytes)s.log.say("release streaming lock id=%u",id);
            if(activeLocks){
                s.log.say("release locked id=%u kind=%u parent=%u",id,U(m.kind),s.id(owner));
                s.views.forget({id,0,0},[](View&){});
            }
            s.forget(id,this);s.drop(id,m.kind);
        }
        auto dev=s.device;auto container=owner;
        delete this;
        if(container)container->Release();
        dev->Release();return 0;
    }
    HR GetDevice(IDirect3DDevice9** p){return retain(s.device,p);}
    HR GetContainer(REFIID iid,void** p){
        return owner?owner->QueryInterface(iid,p):s.device->QueryInterface(iid,p);
    }
    HR SetPrivateData(REFGUID k,const void* data,DWORD size,DWORD flags){
        if(!data||!size||(flags&&flags!=D3DSPD_IUNKNOWN)||(flags&&size!=sizeof(void*)))return bad;
        auto lk=s.hold();
        HiddenData next;
        try{
            if(flags){
                next.object=static_cast<IUnknown*>(const_cast<void*>(data));
                next.object->AddRef();
            }else next.bytes.assign((const Byte*)data,(const Byte*)data+size);
            if(!attributes)attributes=std::make_unique<ExtraData>();
            auto& v=(*attributes)[k];
            std::swap(v.object,next.object);v.bytes.swap(next.bytes);
        }catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
        catch(const std::length_error&){return E_OUTOFMEMORY;}
        return S_OK;
    }
    HR GetPrivateData(REFGUID k,void* data,DWORD* size){
        if(!size)return bad;
        auto lk=s.hold();if(!attributes)return D3DERR_NOTFOUND;
        auto i=attributes->find(k);
        if(i==attributes->end())return D3DERR_NOTFOUND;
        auto& v=i->second;DWORD n=v.object?sizeof(void*):DWORD(v.bytes.size());
        if(!data||*size<n){*size=n;return D3DERR_MOREDATA;}
        if(v.object){v.object->AddRef();memcpy(data,&v.object,n);}else memcpy(data,v.bytes.data(),n);
        *size=n;return S_OK;
    }
    HR FreePrivateData(REFGUID k){auto lk=s.hold();return attributes&&attributes->erase(k)?S_OK:D3DERR_NOTFOUND;}
    RET(DWORD) SetPriority(DWORD p){auto lk=s.hold();s.post(Op::Priority,{id,p});return std::exchange(priority,p);}
    RET(DWORD) GetPriority(){auto lk=s.hold();return priority;}
    RET(void) PreLoad(){s.post(Op::Preload,{id});}
    using Type=std::conditional_t<std::is_same_v<Interface,IDirect3DQuery9>,D3DQUERYTYPE,D3DRESOURCETYPE>;
    RET(Type) GetType(){
        if constexpr(std::is_same_v<Interface,IDirect3DQuery9>)return D3DQUERYTYPE(m.queryType);
        else{
            switch(m.kind){
                case Kind::Tex:return D3DRTYPE_TEXTURE;
                case Kind::Cube:return D3DRTYPE_CUBETEXTURE;
                case Kind::VolumeTex:return D3DRTYPE_VOLUMETEXTURE;
                case Kind::Vertex:return D3DRTYPE_VERTEXBUFFER;
                case Kind::Index:return D3DRTYPE_INDEXBUFFER;
                case Kind::Volume:return D3DRTYPE_VOLUME;
                default:return D3DRTYPE_SURFACE;
            }
        }
    }
    RET(DWORD) SetLOD(DWORD n){
        auto lk=s.hold();s.post(Op::Lod,{id,n});return std::exchange(lod,std::min(U(n),m.levels-1));
    }
    RET(DWORD) GetLOD(){auto lk=s.hold();return lod;}
    RET(DWORD) GetLevelCount(){return m.levels;}
    HR SetAutoGenFilterType(D3DTEXTUREFILTERTYPE f){
        auto lk=s.hold();HRESULT hr=s.ask(Op::AutoFilter,{id,f});if(SUCCEEDED(hr))filter=f;return hr;
    }
    RET(D3DTEXTUREFILTERTYPE) GetAutoGenFilterType(){auto lk=s.hold();return filter;}
    RET(void) GenerateMipSubLevels(){s.post(Op::Mips,{id});}
    HR GetDesc(D3DSURFACE_DESC* p){if(!p)return bad;*p=m.surface;return S_OK;}
    HR GetDesc(D3DVOLUME_DESC* p){if(!p)return bad;*p=m.volume;return S_OK;}
    HR GetDesc(D3DVERTEXBUFFER_DESC* p){if(!p)return bad;*p=m.vertex;return S_OK;}
    HR GetDesc(D3DINDEXBUFFER_DESC* p){if(!p)return bad;*p=m.index;return S_OK;}
    HR GetLevelDesc(UINT n,D3DSURFACE_DESC* p){
        if(n>=m.levels||!p)return bad;
        *p=m.surface;p->Width=mip(p->Width,n);p->Height=mip(p->Height,n);return S_OK;
    }
    HR GetLevelDesc(UINT n,D3DVOLUME_DESC* p){
        if(n>=m.levels||!p)return bad;
        *p=m.volume;p->Width=mip(p->Width,n);p->Height=mip(p->Height,n);p->Depth=mip(p->Depth,n);return S_OK;
    }
    HR GetSurfaceLevel(UINT n,IDirect3DSurface9** p){return s.fetch(p,Op::Level,{id,n},nullptr,0,this,true);}
    HR GetVolumeLevel(UINT n,IDirect3DVolume9** p){return s.fetch(p,Op::Level,{id,n},nullptr,0,this);}
    HR GetCubeMapSurface(D3DCUBEMAP_FACES f,UINT n,IDirect3DSurface9** p){return s.fetch(p,Op::Level,{id,n,f},nullptr,0,this);}
    HR LockRect(D3DLOCKED_RECT* p,const RECT* r,DWORD flags){return LockRect(0,p,r,flags);}
    HR LockRect(UINT n,D3DLOCKED_RECT* p,const RECT* r,DWORD flags){return LockRect(D3DCUBEMAP_FACE_POSITIVE_X,n,p,r,flags);}
    HR LockRect(D3DCUBEMAP_FACES f,UINT n,D3DLOCKED_RECT* p,const RECT* r,DWORD flags){
        return p?lock(n,f,flags,r,r?sizeof(RECT):0,&p->pBits,&p->Pitch,nullptr):bad;
    }
    HR UnlockRect(){return unlock(0);}
    HR UnlockRect(UINT n){return unlock(n);}
    HR UnlockRect(D3DCUBEMAP_FACES f,UINT n){return unlock(n,f);}
    HR LockBox(D3DLOCKED_BOX* p,const D3DBOX* b,DWORD flags){return LockBox(0,p,b,flags);}
    HR LockBox(UINT n,D3DLOCKED_BOX* p,const D3DBOX* b,DWORD flags){
        return p?lock(n,0,flags,b,b?sizeof(D3DBOX):0,&p->pBits,&p->RowPitch,&p->SlicePitch):bad;
    }
    HR UnlockBox(){return unlock(0);}
    HR UnlockBox(UINT n){return unlock(n);}
    HR AddDirtyRect(const RECT* p){return s.post(Op::Dirty,{id},p,p?sizeof(*p):0);}
    HR AddDirtyRect(D3DCUBEMAP_FACES f,const RECT* p){return s.post(Op::Dirty,{id,f},p,p?sizeof(*p):0);}
    HR AddDirtyBox(const D3DBOX* b){return s.post(Op::Dirty,{id},b,b?sizeof(*b):0);}
    HR Lock(UINT off,UINT len,void** p,DWORD flags){return lock(0,0,flags,nullptr,0,p,nullptr,nullptr,off,len);}
    HR Unlock(){return unlock(0);}
    HR GetDC(HDC* p){if(p)*p=nullptr;return D3DERR_NOTAVAILABLE;}
    HR ReleaseDC(HDC){return bad;}
    HR GetFunction(void* p,UINT* n){return readFunction(Op::ReadShader,p,n,1);}
    HR GetDeclaration(D3DVERTEXELEMENT9* p,UINT* n){return readFunction(Op::ReadDecl,p,n,sizeof(*p));}
    HR Capture(){return s.post(Op::Capture,{id});}
    HR Apply(){return s.post(Op::Apply,{id});}
    RET(DWORD) GetDataSize(){return m.querySize;}
    HR Issue(DWORD flags){return s.issue(id,flags,m.queryType);}
    HR GetData(void* p,DWORD n,DWORD flags){
        if(n>replyBytes || (n&&!p))return bad;
        auto lk=s.hold();
        if(flags==0&&n==sizeof(U)&&m.queryType==D3DQUERYTYPE_OCCLUSION&&m.querySize==n)
            return s.occlusion(id,p);
        auto hr=s.ask(Op::Result,{id,n,flags});
        if(m.queryType==D3DQUERYTYPE_EVENT&&s.timing.extended){
            ++s.timing.detail.events;
            if(hr==S_FALSE)++s.timing.detail.pending;
        }
        if(hr==S_OK&&n)memcpy(p,s.reply().data,n);
        return hr;
    }
    HR Present(const RECT* a,const RECT* b,HWND h,const RGNDATA*,DWORD flags){return s.show(a,b,h,id,flags);}
    HR GetFrontBufferData(IDirect3DSurface9* p){return s.ask(Op::Front,{0,s.id(p),id});}
    HR GetBackBuffer(UINT n,D3DBACKBUFFER_TYPE t,IDirect3DSurface9** p){return s.fetch(p,Op::Back,{0,n,t,id},nullptr,0,this);}
    HR GetRasterStatus(D3DRASTER_STATUS* p){return s.read(Op::ChainRaster,{id},p);}
    HR GetDisplayMode(D3DDISPLAYMODE* p){return s.read(Op::ChainMode,{id},p);}
    HR GetPresentParameters(D3DPRESENT_PARAMETERS* p){if(!p)return bad;auto lk=s.hold();*p=s.present;return S_OK;}
};
inline IUnknown* Session::wrap(const Meta& m,IUnknown* container){
    switch(m.kind){
#define NEW_OBJECT(kind,iface) case Kind::kind:return new Remote<iface,&IID_##iface>(*this,m,container)
    NEW_OBJECT(Tex,IDirect3DTexture9);
    NEW_OBJECT(Cube,IDirect3DCubeTexture9);
    NEW_OBJECT(VolumeTex,IDirect3DVolumeTexture9);
    NEW_OBJECT(Surface,IDirect3DSurface9);
    NEW_OBJECT(Volume,IDirect3DVolume9);
    NEW_OBJECT(Vertex,IDirect3DVertexBuffer9);
    NEW_OBJECT(Index,IDirect3DIndexBuffer9);
    NEW_OBJECT(VS,IDirect3DVertexShader9);
    NEW_OBJECT(PS,IDirect3DPixelShader9);
    NEW_OBJECT(Decl,IDirect3DVertexDeclaration9);
    NEW_OBJECT(Query,IDirect3DQuery9);
    NEW_OBJECT(Block,IDirect3DStateBlock9);
    NEW_OBJECT(Chain,IDirect3DSwapChain9);
#undef NEW_OBJECT
    default:return nullptr;
    }
}
} // namespace desk
