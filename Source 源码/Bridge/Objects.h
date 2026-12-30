#pragma once
#include "Protocol.h"
#include <bitset>
#include <map>
namespace desk {
struct Resource {
    IUnknown* ptr=nullptr;
    Meta info{};
    template<class T>T* as()const{return static_cast<T*>(ptr);}
};
class Objects {
    std::unordered_map<U,Resource> items;
    std::unordered_map<IUnknown*,U> identity;
    U seq=0;
public:
    Counters& stats;
    explicit Objects(Counters& counters):stats(counters){}
    Resource& lookup(U id){
        auto i=items.find(id);if(i==items.end())throw bad;
        return i->second;
    }
    Resource& require(U id){
        auto& r=lookup(id);if(!r.ptr)throw bad;
        return r;
    }
    // Keep the wire ID, level count and descriptors while an unbound texture
    // has no device object. Never leave a retired COM address in identity.
    void retireTexture(U id){
        auto& r=require(id);if(r.info.kind!=Kind::Tex)throw bad;
        auto p=r.ptr;identity.erase(p);r.ptr=nullptr;p->Release();
    }
    void installTexture(U id,IDirect3DTexture9* tex){
        auto& r=lookup(id);
        if(!tex||r.ptr||r.info.kind!=Kind::Tex||!identity.emplace(tex,id).second)throw bad;
        r.ptr=tex;
    }
    template<class T>T* get(U id,Kind kind,bool optional=false){
        if(optional&&id==0)return nullptr;
        auto& obj=require(id);
        if(obj.info.kind!=kind)throw bad;
        return obj.as<T>();
    }
    IDirect3DBaseTexture9* tex(U id){
        if(!id)return nullptr;
        auto& obj=require(id);
        if(obj.info.kind<Kind::Tex||obj.info.kind>Kind::VolumeTex)throw bad;
        return obj.as<IDirect3DBaseTexture9>();
    }
    IDirect3DResource9* resource(U id){
        auto& obj=require(id);auto kind=obj.info.kind;
        if(kind==Kind::Volume || kind==Kind::None || kind>Kind::Index)throw bad;
        return obj.as<IDirect3DResource9>();
    }
    static Kind textureKind(IDirect3DBaseTexture9* p){
        if(!p)return Kind::None;
        switch(p->GetType()){
        case D3DRTYPE_TEXTURE:return Kind::Tex;
        case D3DRTYPE_VOLUMETEXTURE:return Kind::VolumeTex;
        case D3DRTYPE_CUBETEXTURE:return Kind::Cube;
        default:return Kind::None;
        }
    }
    HRESULT publish(IUnknown* ptr,Kind kind,Meta& out){
        if(!ptr){out={};return S_OK;}
        auto old=identity.find(ptr);
        if(old!=identity.end()){
            ptr->Release();auto& obj=require(old->second);if(obj.info.kind!=kind)return bad;
            out=obj.info;return S_OK;
        }
        if(items.size()>=maxObjects||seq==UINT32_MAX){ptr->Release();return E_OUTOFMEMORY;}
        Resource r{ptr,{}};
        auto& m=r.info;m.id=++seq;m.kind=kind;
        HRESULT hr=S_OK;
        switch(kind){
        case Kind::Tex:hr=r.as<IDirect3DTexture9>()->GetLevelDesc(0,&m.surface);break;
        case Kind::Cube:hr=r.as<IDirect3DCubeTexture9>()->GetLevelDesc(0,&m.surface);break;
        case Kind::VolumeTex:hr=r.as<IDirect3DVolumeTexture9>()->GetLevelDesc(0,&m.volume);break;
        case Kind::Surface:{
            auto surface=r.as<IDirect3DSurface9>();
            hr=surface->GetDesc(&m.surface);
            if(SUCCEEDED(hr)&&(m.surface.Usage&D3DUSAGE_RENDERTARGET)){
                // The bridge exposes a single implicit chain. Never mistake a
                // standalone render target or texture level for its back buffer.
                IDirect3DSwapChain9* parent=nullptr;
                if(SUCCEEDED(surface->GetContainer(IID_IDirect3DSwapChain9,reinterpret_cast<void**>(&parent)))&&parent)
                    m.implicitChain=1;
                if(parent)parent->Release();
            }
            break;
        }
        case Kind::Volume:hr=r.as<IDirect3DVolume9>()->GetDesc(&m.volume);break;
        case Kind::Vertex:hr=r.as<IDirect3DVertexBuffer9>()->GetDesc(&m.vertex);break;
        case Kind::Index:hr=r.as<IDirect3DIndexBuffer9>()->GetDesc(&m.index);break;
        case Kind::Query:m.querySize=r.as<IDirect3DQuery9>()->GetDataSize();m.queryType=r.as<IDirect3DQuery9>()->GetType();break;
        case Kind::None:hr=bad;break;
        default:break;
        }
        if(FAILED(hr)){ptr->Release();return hr;}
        if(kind>=Kind::Tex && kind<=Kind::VolumeTex)m.levels=r.as<IDirect3DBaseTexture9>()->GetLevelCount();
        items.emplace(m.id,r);identity.emplace(ptr,m.id);out=m;
        ++stats.totalObjects;++stats.live;
        return hr;
    }
    void remove(U id){
        auto p=lookup(id).ptr;if(p){identity.erase(p);p->Release();}items.erase(id);--stats.live;
    }
    void clear(){
        for(auto& item:items)if(item.second.ptr)item.second.ptr->Release();
        items.clear();identity.clear();stats.live=0;
    }
    ~Objects(){clear();}
};

struct Layout { U columns,rows,unit; };
inline Layout pixels(D3DFORMAT fmt,U w,U h){
    if(!w || !h || w>65536 || h>65536)throw bad;
    switch(U(fmt)){
    case D3DFMT_DXT1:case MAKEFOURCC('A','T','I','1'):return {(w+3)/4,(h+3)/4,8};
    case D3DFMT_DXT2:case D3DFMT_DXT3:case D3DFMT_DXT4:case D3DFMT_DXT5:
    case MAKEFOURCC('A','T','I','2'):return {(w+3)/4,(h+3)/4,16};
    case D3DFMT_A8:case D3DFMT_L8:case D3DFMT_R3G3B2:case D3DFMT_P8:case D3DFMT_A4L4:return {w,h,1};
    case D3DFMT_R5G6B5:case D3DFMT_A4R4G4B4:case D3DFMT_X4R4G4B4:case D3DFMT_A1R5G5B5:
    case D3DFMT_X1R5G5B5:case D3DFMT_A8L8:case D3DFMT_A8R3G3B2:case D3DFMT_A8P8:
    case D3DFMT_L16:case D3DFMT_R16F:case D3DFMT_V8U8:case D3DFMT_L6V5U5:case D3DFMT_D16:
    case D3DFMT_D16_LOCKABLE:case D3DFMT_CxV8U8:return {w,h,2};
    case D3DFMT_R8G8B8:return {w,h,3};
    case D3DFMT_A16B16G16R16F:case D3DFMT_A16B16G16R16:case D3DFMT_G32R32F:case D3DFMT_Q16W16V16U16:return {w,h,8};
    case D3DFMT_A32B32G32R32F:return {w,h,16};
    case D3DFMT_YUY2:case D3DFMT_UYVY:case D3DFMT_R8G8_B8G8:case D3DFMT_G8R8_G8B8:return {(w+1)/2,h,4};
    case D3DFMT_A8R8G8B8:case D3DFMT_X8R8G8B8:case D3DFMT_A8B8G8R8:case D3DFMT_X8B8G8R8:
    case D3DFMT_A2B10G10R10:case D3DFMT_A2R10G10B10:case D3DFMT_G16R16:case D3DFMT_G16R16F:
    case D3DFMT_X8L8V8U8:case D3DFMT_Q8W8V8U8:case D3DFMT_V16U16:case D3DFMT_A2W10V10U10:
    case D3DFMT_D24S8:case D3DFMT_D24X8:case D3DFMT_D24X4S4:case D3DFMT_D32:
    case D3DFMT_D32F_LOCKABLE:case D3DFMT_R32F:case D3DFMT_D24FS8:return {w,h,4};
    default:throw D3DERR_NOTAVAILABLE;
    }
}

// Only open views exist in the client. The host keeps the actual devices, surfaces and texture lifetimes.
class Transfers {
    struct Slot {
        IDirect3DVertexBuffer9* vb=nullptr;
        IDirect3DIndexBuffer9* ib=nullptr;
        IDirect3DSurface9* surface=nullptr;
        IDirect3DVolume9* volume=nullptr;
        U row=0,rows=1,depth=1,gpuPitch=0,gpuSlice=0,flags=0;
        Byte* ptr=nullptr;
        LockInfo view{};
        HRESULT close(){
            HRESULT hr=S_OK;
            if(vb&&ptr)hr=vb->Unlock();
            if(ib&&ptr)hr=ib->Unlock();
            if(surface){if(ptr)hr=surface->UnlockRect();surface->Release();surface=nullptr;}
            if(volume){if(ptr)hr=volume->UnlockBox();volume->Release();volume=nullptr;}
            ptr=nullptr;return hr;
        }
        ~Slot(){close();}
    };
    using Key=std::array<U,3>;
    std::map<Key,Slot> pending;
    std::bitset<arenaBytes/page> pages;
    Byte* base;
    Objects& objects;
    Log& log;
    bool trace;
    static U blocks(U size){return (size+page-1)/page;}
    U alloc(U bytes){
        if(!bytes||bytes>arenaBytes)throw E_OUTOFMEMORY;
        U n=blocks(bytes);
        for(U k=0,run=0;k<pages.size();++k){
            run=pages[k]?0:run+1;
            if(run==n){
                U start=k+1-n;
                if(!VirtualAlloc(base+start*page,n*page,MEM_COMMIT,PAGE_READWRITE))throw E_OUTOFMEMORY;
                for(U j=start;j<=k;++j)pages.set(j);
                auto& stats=objects.stats;stats.mapped+=bytes;stats.peakView=std::max(stats.peakView,Wide(stats.mapped));
                return start*page;
            }
        }
        throw E_OUTOFMEMORY;
    }
    void release(Slot& s) {
        for(U j=0;j<blocks(s.view.bytes);j++)pages.reset(s.view.start/page+j);
        objects.stats.mapped-=s.view.bytes;
    }
    void transfer(Slot& s,bool toGpu){
        Byte* data=base+s.view.start;
        for(U z=0;z<s.depth;z++){
            Byte* a=data+z*s.view.slice;Byte* b=s.ptr+size_t(z)*s.gpuSlice;
            if(toGpu){std::swap(a,b);}
            if(s.row==s.gpuPitch && s.row==s.view.pitch)memcpy(a,b,s.view.slice);
            else for(U y=0;y<s.rows;y++)memcpy(a+(toGpu?s.gpuPitch:s.view.pitch)*size_t(y),
                    b+(toGpu?s.view.pitch:s.gpuPitch)*size_t(y),s.row);
        }
        auto& stats=objects.stats;(toGpu?stats.upload:stats.readback)+=Wide(s.row)*s.rows*s.depth;
    }
    static void check(HRESULT hr){if(FAILED(hr))throw hr;}
    void acquire(Slot& s,const Args& a,const Byte* data,U len){
        Resource& r=objects.require(a[0]);auto kind=r.info.kind;
        U level=a[1],face=a[2],flags=a[3];s.flags=flags;
        if(kind==Kind::Vertex||kind==Kind::Index){
            U amount=kind==Kind::Vertex?r.info.vertex.Size:r.info.index.Size;
            if(a[4]>=amount || a[5]>amount-a[4])throw bad;
            s.row=a[5]?a[5]:amount-a[4];s.gpuPitch=s.row;
            void* ptr=nullptr;
            if(kind==Kind::Vertex){s.vb=r.as<IDirect3DVertexBuffer9>();check(s.vb->Lock(a[4],s.row,&ptr,flags));}
            else{s.ib=r.as<IDirect3DIndexBuffer9>();check(s.ib->Lock(a[4],s.row,&ptr,flags));}
            s.ptr=(Byte*)ptr;
        } else if(kind==Kind::Volume||kind==Kind::VolumeTex){
            if(len&&len!=sizeof(D3DBOX))throw bad;
            auto box=len?reinterpret_cast<const D3DBOX*>(data):nullptr;
            if(kind==Kind::Volume){s.volume=r.as<IDirect3DVolume9>();s.volume->AddRef();}
            else check(r.as<IDirect3DVolumeTexture9>()->GetVolumeLevel(level,&s.volume));
            D3DVOLUME_DESC desc{};check(s.volume->GetDesc(&desc));
            if(box&&(box->Right>desc.Width||box->Bottom>desc.Height||box->Back>desc.Depth||
                box->Left>=box->Right||box->Top>=box->Bottom||box->Front>=box->Back))throw bad;
            auto layout=pixels(desc.Format,box?box->Right-box->Left:desc.Width,box?box->Bottom-box->Top:desc.Height);
            s.row=layout.columns*layout.unit;s.rows=layout.rows;s.depth=box?box->Back-box->Front:desc.Depth;
            D3DLOCKED_BOX v{};check(s.volume->LockBox(&v,box,flags));
            s.ptr=(Byte*)v.pBits;s.gpuPitch=v.RowPitch;s.gpuSlice=v.SlicePitch;
            if(v.SlicePitch<0||v.RowPitch<0||s.gpuSlice<Wide(s.gpuPitch)*s.rows)throw bad;
        } else {
            if(len&&len!=sizeof(RECT))throw bad;
            auto rect=len?reinterpret_cast<const RECT*>(data):nullptr;
            if(kind==Kind::Surface){s.surface=r.as<IDirect3DSurface9>();s.surface->AddRef();}
            else if(kind==Kind::Tex)check(r.as<IDirect3DTexture9>()->GetSurfaceLevel(level,&s.surface));
            else if(kind==Kind::Cube)check(r.as<IDirect3DCubeTexture9>()->GetCubeMapSurface(D3DCUBEMAP_FACES(face),level,&s.surface));
            else throw bad;
            D3DSURFACE_DESC desc{};check(s.surface->GetDesc(&desc));
            if(rect&&(rect->left<0||rect->top<0||rect->left>=rect->right||rect->top>=rect->bottom||
                U(rect->right)>desc.Width||U(rect->bottom)>desc.Height))throw bad;
            auto layout=pixels(desc.Format,rect?rect->right-rect->left:desc.Width,rect?rect->bottom-rect->top:desc.Height);
            s.row=layout.columns*layout.unit;s.rows=layout.rows;
            D3DLOCKED_RECT v{};check(s.surface->LockRect(&v,rect,flags));
            s.ptr=(Byte*)v.pBits;s.gpuPitch=v.Pitch;
            if(v.Pitch<0)throw bad;
        }
        if(!s.ptr||!s.row||s.row>s.gpuPitch||!s.depth||Wide(s.row)*s.rows*s.depth>arenaBytes)throw bad;
        U stride=s.vb||s.ib?s.row:((s.row+3)&~3u);
        Wide bytes=Wide(stride)*s.rows*s.depth;if(bytes>arenaBytes)throw E_OUTOFMEMORY;
        s.view={alloc(U(bytes)),U(bytes),stride,stride*s.rows};
        if(trace && !s.vb && !s.ib){
            U w=0,h=0,f=0;
            if(s.surface){D3DSURFACE_DESC desc{};s.surface->GetDesc(&desc);w=desc.Width;h=desc.Height;f=desc.Format;}
            auto rect=s.surface&&len?(const RECT*)data:nullptr;
            log.say("map id=%u level=%u fmt=%u full=%ux%u native=%u packed=%u rows=%u size=%u flags=%x area=%ld,%ld,%ld,%ld",
                a[0],level,f,w,h,s.gpuPitch,stride,s.rows,s.view.bytes,flags,
                rect?rect->left:0,rect?rect->top:0,rect?rect->right:0,rect?rect->bottom:0);
        }
        bool writeOnly=(s.vb && (r.info.vertex.Usage&D3DUSAGE_WRITEONLY)) || (s.ib && (r.info.index.Usage&D3DUSAGE_WRITEONLY));
        if(!(flags&(D3DLOCK_DISCARD|D3DLOCK_NOOVERWRITE))&&!writeOnly)transfer(s,false);
    }
public:
    Transfers(void* ptr,Objects& registry,Log& l,bool detailed):base((Byte*)ptr),objects(registry),log(l),trace(detailed){}
    HRESULT lock(const Args& a,const Byte* data,U len,Reply& reply){
        Key key{a[0],a[1],a[2]};
        auto [it,ok]=pending.try_emplace(key);
        if(!ok)return bad;
        try{
            acquire(it->second,a,data,len);reply.value<LockInfo>()=it->second.view;return S_OK;
        }catch(...){pending.erase(it);throw;}
    }
    HRESULT unlock(const Args& a){
        auto it=pending.find({a[0],a[1],a[2]});if(it==pending.end())return bad;
        auto& s=it->second;
        if(!(s.flags&D3DLOCK_READONLY)&&!a[3])transfer(s,true);
        release(s);auto hr=s.close();pending.erase(it);return hr;
    }
    void forget(U id){
        for(auto it=pending.lower_bound({id,0,0});it!=pending.end()&&it->first[0]==id;){
            release(it->second);it=pending.erase(it);
        }
    }
    void clear(){pending.clear();pages.reset();objects.stats.mapped=0;}
};
} // namespace desk
