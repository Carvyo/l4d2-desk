#pragma once
#include "Channel.h"
#include <map>
namespace desk {
template<class T> HRESULT retain(T* p,T** output){
    if(!output)return bad;
    *output=p;
    if(p)p->AddRef();
    return S_OK;
}
struct Session:Channel {
    IDirect3DDevice9* device;
    D3DPRESENT_PARAMETERS present{};
    UploadPool streaming;
    // Source repeatedly requests, binds and drops level zero of a small set of
    // 2D render textures. Lease the host handle only while its parent lives.
    // No COM wrapper, client-side allocation or parent AddRef in this cache.
    struct Level { U parent=0;Meta meta{}; };
    std::array<Level,64> levels{};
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
            auto& row=levels[handle%levels.size()];
            if(row.parent==handle)evict(row);
        }
        if(kind!=Kind::Surface||!lease(handle))post(Op::Release,{handle});
    }
    std::unordered_map<U,IUnknown*> ids;
    std::unordered_map<IUnknown*,U> refs;
    explicit Session(IDirect3DDevice9* dev):device(dev){}
    U id(IUnknown* p){
        if(!p)return 0;
        auto lk=hold();
        auto f=refs.find(p);return f!=refs.end()?f->second:UINT32_MAX;
    }
    HRESULT show(const RECT* a,const RECT* b,HWND dest,U chain=0,DWORD flags=0){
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
        if(level && row.parent==args[0] && row.meta.id){
            m=row.meta;++timing.skipped;
        }else if(!m.id){
            hr=ask(op,args,data,len);if(FAILED(hr))return hr;
            m=reply().obj;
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
        }catch(const std::bad_alloc&){if(!cached)post(Op::Release,{m.id});return E_OUTOFMEMORY;}
    }
};
struct GuidLess { bool operator()(const GUID& a,const GUID& b)const{return memcmp(&a,&b,sizeof(GUID))<0;} };
struct HiddenData {
    std::vector<Byte> bytes;
    IUnknown* object=nullptr;
    ~HiddenData(){if(object)object->Release();}
};
struct View { Mapping map; };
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
    std::map<GUID,HiddenData,GuidLess> attributes;
    std::map<Wide,View> locks;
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
        Wide key=(Wide(face)<<32)|level;
        if constexpr(buffer){
            if(stream.staging.bytes||!locks.empty())return bad;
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
        auto result=locks.try_emplace(key);
        if(!result.second)return bad;
        auto& v=result.first->second;
        auto hr=s.ask(Op::Lock,{id,level,face,flags,offset,length},region,bytes);
        if(FAILED(hr)){locks.erase(key);return hr;}
        auto info=s.reply().value<LockInfo>();
        if(!info.bytes||Wide(info.start)+info.bytes>arenaBytes||!v.map.map(s.arenaHandle(),info.bytes,info.start)){
            s.ask(Op::Unlock,{id,level,face,1});locks.erase(key);return E_OUTOFMEMORY;
        }
        if(s.trace && m.kind==Kind::Surface&&m.surface.Format==D3DFMT_A16B16G16R16)s.log.say("wide lock id=%u parent=%u bytes=%u",id,s.id(owner),info.bytes);
        // A level can be released and reacquired through its parent while still mapped.
        if(owner)++refs;
        *address=v.map.p;if(pitch)*pitch=info.pitch;if(slice)*slice=info.slice;return S_OK;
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
        auto it=locks.find((Wide(face)<<32)|level);
        if(it==locks.end())return bad;
        auto hr=s.post(Op::Unlock,{id,level,face});
        locks.erase(it);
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
        s.ids.emplace(id,this);
        try{s.refs.emplace(this,id);}catch(...){s.ids.erase(id);throw;}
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
            if(s.trace && owner && !locks.empty() && refs==2)s.log.say("surface kept through lock id=%u parent=%u",id,s.id(owner));
            if(--refs)return refs;
            if constexpr(buffer)if(stream.staging.bytes)s.log.say("release streaming lock id=%u",id);
            if(!locks.empty())s.log.say("release locked id=%u kind=%u parent=%u",id,U(m.kind),s.id(owner));
            s.refs.erase(this);s.ids.erase(id);s.drop(id,m.kind);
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
        auto& v=attributes[k];
        if(flags)static_cast<IUnknown*>(const_cast<void*>(data))->AddRef();
        if(v.object)v.object->Release();
        v.object=flags?static_cast<IUnknown*>(const_cast<void*>(data)):nullptr;
        if(!flags)v.bytes.assign((const Byte*)data,(const Byte*)data+size);
        return S_OK;
    }
    HR GetPrivateData(REFGUID k,void* data,DWORD* size){
        if(!size)return bad;
        auto lk=s.hold();auto i=attributes.find(k);
        if(i==attributes.end())return D3DERR_NOTFOUND;
        auto& v=i->second;DWORD n=v.object?sizeof(void*):DWORD(v.bytes.size());
        if(!data||*size<n){*size=n;return D3DERR_MOREDATA;}
        if(v.object){v.object->AddRef();memcpy(data,&v.object,n);}else memcpy(data,v.bytes.data(),n);
        *size=n;return S_OK;
    }
    HR FreePrivateData(REFGUID k){auto lk=s.hold();return attributes.erase(k)?S_OK:D3DERR_NOTFOUND;}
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
        auto hr=s.ask(Op::Result,{id,n,flags});if(hr==S_OK&&n)memcpy(p,s.reply().data,n);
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
