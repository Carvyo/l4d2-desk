#include "Resources.h"
namespace desk {
HMODULE module=nullptr;
static_assert(sizeof(void*)==4);
constexpr U maxCode=replyBytes/4;
static U codeBytes(const DWORD* data){
    if(!data || (data[0]>>16)<0xfffe)return 0;
    auto major=D3DSHADER_VERSION_MAJOR(*data);
    if(major==0||major>3)return 0;
    for(U at=1;at<maxCode;){
        DWORD op=data[at++];
        if(op==D3DSIO_END)return at*4;
        if((op&D3DSI_OPCODE_MASK)==D3DSIO_COMMENT)at+=(op&D3DSI_COMMENTSIZE_MASK)>>D3DSI_COMMENTSIZE_SHIFT;
        else if(major>=2)at+=(op&D3DSI_INSTLENGTH_MASK)>>D3DSI_INSTLENGTH_SHIFT;
    }
    return 0;
}
struct Device final:IDirect3DDevice9 {
    LONG refs=1;
    IDirect3D9* factory;
    Session s;
    D3DDEVICE_CREATION_PARAMETERS creation;
    D3DCAPS9 caps{};
    D3DGAMMARAMP gamma{};
    Device(IDirect3D9* f,UINT adapter,D3DDEVTYPE type,HWND w,DWORD flags):
       factory(f),s(this),creation{adapter,type,w,flags}{
        factory->AddRef();
        for(int i=0;i<256;++i)gamma.red[i]=gamma.green[i]=gamma.blue[i]=WORD(i*257);
    }
    ~Device(){factory->Release();}
    HR QueryInterface(REFIID riid,void** p)override{
        if(!p)return E_POINTER;*p=nullptr;
        if(riid!=IID_IUnknown&&riid!=IID_IDirect3DDevice9)return E_NOINTERFACE;
        *p=this;AddRef();return S_OK;
    }
    RET(ULONG) AddRef()override{return InterlockedIncrement(&refs);}
    RET(ULONG) Release()override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
    HRESULT configure(D3DPRESENT_PARAMETERS* pp,bool first){
        if(!pp||!pp->Windowed)return bad;
        auto lk=s.hold();
        if(!first)s.clearLevels();
        auto p=Options::pack(*pp);
        if(!p.window)p.window=hwndId(creation.hFocusWindow);
        HRESULT hr=s.ask(first?Op::Init:Op::Reset,{creation.AdapterOrdinal,creation.DeviceType,creation.BehaviorFlags,
            hwndId(creation.hFocusWindow)},&p,sizeof(p));
        if(FAILED(hr))return hr;
        const auto& modes=s.reply().value<DeviceModes>();
        *pp=modes.returned.unpack();
        s.present=modes.active.unpack();
        s.timing.screen(s.present.BackBufferWidth,s.present.BackBufferHeight);
        if(first)hr=s.read(Op::Caps,{},&caps);
        return hr;
    }
    HR TestCooperativeLevel()override{return s.ask(Op::Test);}
    RET(UINT) GetAvailableTextureMem()override{return s.number(Op::Available);}
    HR EvictManagedResources()override{return s.ask(Op::Evict);}
    HR GetDirect3D(IDirect3D9** p)override{return retain(factory,p);}
    HR GetDeviceCaps(D3DCAPS9* p)override{if(!p)return bad;*p=caps;return S_OK;}
    HR GetDisplayMode(UINT i,D3DDISPLAYMODE* p)override{return s.read(Op::Display,{i},p);}
    HR GetCreationParameters(D3DDEVICE_CREATION_PARAMETERS* p)override{if(!p)return bad;*p=creation;return S_OK;}
    HR SetCursorProperties(UINT x,UINT y,IDirect3DSurface9* cursor)override{return s.ask(Op::Cursor,{x,y,s.id(cursor)});}
    RET(void) SetCursorPosition(INT x,INT y,DWORD flags)override{s.post(Op::Move,{x,y,flags});}
    RET(BOOL) ShowCursor(BOOL show)override{return BOOL(s.number(Op::Show,{show}));}
    HR CreateAdditionalSwapChain(D3DPRESENT_PARAMETERS*,IDirect3DSwapChain9** p)override{if(p)*p=nullptr;return D3DERR_NOTAVAILABLE;}
    HR GetSwapChain(UINT i,IDirect3DSwapChain9** p)override{return s.fetch(p,Op::Swap,{i});}
    RET(UINT) GetNumberOfSwapChains()override{return 1;}
    HR Reset(D3DPRESENT_PARAMETERS* p)override{return configure(p,false);}
    HR Present(const RECT* src,const RECT* dst,HWND window,const RGNDATA*)override{return s.show(src,dst,window);}
    HR GetBackBuffer(UINT i,UINT n,D3DBACKBUFFER_TYPE type,IDirect3DSurface9** p)override{return s.fetch(p,Op::Back,{i,n,type});}
    HR GetRasterStatus(UINT i,D3DRASTER_STATUS* p)override{return s.read(Op::Raster,{i},p);}
    HR SetDialogBoxMode(BOOL enabled)override{return enabled?D3DERR_NOTAVAILABLE:S_OK;}
    RET(void) SetGammaRamp(UINT,DWORD,const D3DGAMMARAMP* p)override{if(p){auto lk=s.hold();gamma=*p;}}
    RET(void) GetGammaRamp(UINT,D3DGAMMARAMP* p)override{if(p){auto lk=s.hold();*p=gamma;}}
    template<class T> HRESULT create(T** p,HANDLE* shared,Op op,Args a){
        if(shared){if(p)*p=nullptr;return D3DERR_NOTAVAILABLE;}
        return s.fetch(p,op,a);
    }
    HR CreateTexture(UINT w,UINT h,UINT levels,DWORD usage,D3DFORMAT f,D3DPOOL pool,IDirect3DTexture9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeTex,{w,h,levels,usage,f,pool});
    }
    HR CreateCubeTexture(UINT w,UINT levels,DWORD usage,D3DFORMAT f,D3DPOOL pool,IDirect3DCubeTexture9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeCube,{w,levels,usage,f,pool});
    }
    HR CreateVolumeTexture(UINT w,UINT h,UINT depth,UINT levels,DWORD usage,D3DFORMAT f,D3DPOOL pool,IDirect3DVolumeTexture9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeVolume,{w,h,depth,levels,usage,f,pool});
    }
    HR CreateVertexBuffer(UINT n,DWORD usage,DWORD f,D3DPOOL pool,IDirect3DVertexBuffer9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeVB,{n,usage,f,pool});
    }
    HR CreateIndexBuffer(UINT n,DWORD usage,D3DFORMAT f,D3DPOOL pool,IDirect3DIndexBuffer9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeIB,{n,usage,f,pool});
    }
    HR CreateRenderTarget(UINT w,UINT h,D3DFORMAT f,D3DMULTISAMPLE_TYPE ms,DWORD quality,BOOL lock,IDirect3DSurface9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeRT,{w,h,f,ms,quality,lock});
    }
    HR CreateDepthStencilSurface(UINT w,UINT h,D3DFORMAT f,D3DMULTISAMPLE_TYPE ms,DWORD quality,BOOL discard,IDirect3DSurface9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakeDS,{w,h,f,ms,quality,discard});
    }
    HR CreateOffscreenPlainSurface(UINT w,UINT h,D3DFORMAT f,D3DPOOL pool,IDirect3DSurface9** p,HANDLE* sh)override{
        return create(p,sh,Op::MakePlain,{w,h,f,pool});
    }
    HR UpdateSurface(IDirect3DSurface9* a,const RECT* r,IDirect3DSurface9* b,const POINT* dest)override{
        RectPoint v{};if(r)v.r=*r;if(dest)v.p=*dest;
        return s.write(Op::SurfaceUpdate,{s.id(a),s.id(b),r!=nullptr,dest!=nullptr},&v);
    }
    HR UpdateTexture(IDirect3DBaseTexture9* a,IDirect3DBaseTexture9* b)override{return s.post(Op::TextureUpdate,{s.id(a),s.id(b)});}
    HR GetRenderTargetData(IDirect3DSurface9* a,IDirect3DSurface9* b)override{return s.ask(Op::CopyRT,{s.id(a),s.id(b)});}
    HR GetFrontBufferData(UINT i,IDirect3DSurface9* p)override{return s.ask(Op::Front,{i,s.id(p)});}
    HR StretchRect(IDirect3DSurface9* a,const RECT* src,IDirect3DSurface9* b,const RECT* dst,D3DTEXTUREFILTERTYPE f)override{
        PairRect v{};if(src)v.a=*src;if(dst)v.b=*dst;
        return s.write(Op::Stretch,{s.id(a),s.id(b),src!=nullptr,dst!=nullptr,f},&v);
    }
    HR ColorFill(IDirect3DSurface9* p,const RECT* r,D3DCOLOR color)override{return s.post(Op::Fill,{s.id(p),color},r,r?sizeof(*r):0);}
    HR SetRenderTarget(DWORD i,IDirect3DSurface9* p)override{return s.post(Op::RT,{i,s.id(p)});}
    HR GetRenderTarget(DWORD i,IDirect3DSurface9** p)override{return s.fetch(p,Op::GetRT,{i});}
    HR SetDepthStencilSurface(IDirect3DSurface9* p)override{return s.post(Op::DS,{s.id(p)});}
    HR GetDepthStencilSurface(IDirect3DSurface9** p)override{return s.fetch(p,Op::GetDS);}
    HR BeginScene()override{return s.post(Op::Begin);}
    HR EndScene()override{return s.post(Op::End);}
    HR Clear(DWORD n,const D3DRECT* p,DWORD flags,D3DCOLOR color,float z,DWORD stencil)override{
        if(n>batchBytes/sizeof(D3DRECT))return bad;
        return s.post(Op::Clear,{n,flags,color,bits(z),stencil},p,n*sizeof(D3DRECT));
    }
    HR SetTransform(D3DTRANSFORMSTATETYPE t,const D3DMATRIX* p)override{return s.write(Op::Transform,{t},p);}
    HR GetTransform(D3DTRANSFORMSTATETYPE t,D3DMATRIX* p)override{return s.read(Op::GetTransform,{t},p);}
    HR MultiplyTransform(D3DTRANSFORMSTATETYPE t,const D3DMATRIX* p)override{return s.write(Op::Multiply,{t},p);}
    HR SetViewport(const D3DVIEWPORT9* p)override{return s.write(Op::View,{},p);}
    HR GetViewport(D3DVIEWPORT9* p)override{return s.read(Op::GetView,{},p);}
    HR SetMaterial(const D3DMATERIAL9* p)override{return s.write(Op::Mat,{},p);}
    HR GetMaterial(D3DMATERIAL9* p)override{return s.read(Op::GetMat,{},p);}
    HR SetLight(DWORD i,const D3DLIGHT9* p)override{return s.write(Op::Light,{i},p);}
    HR GetLight(DWORD i,D3DLIGHT9* p)override{return s.read(Op::GetLight,{i},p);}
    HR LightEnable(DWORD i,BOOL b)override{return s.post(Op::EnableLight,{i,b});}
    HR GetLightEnable(DWORD i,BOOL* p)override{return s.read(Op::GetEnable,{i},p);}
    HR SetClipPlane(DWORD i,const float* p)override{return s.post(Op::Plane,{i},p,16);}
    HR GetClipPlane(DWORD i,float* p)override{return s.copyOut(Op::GetPlane,{i},p,4);}
    HR SetRenderState(D3DRENDERSTATETYPE t,DWORD v)override{return s.post(Op::State,{t,v});}
    HR GetRenderState(D3DRENDERSTATETYPE t,DWORD* p)override{return s.read(Op::GetState,{t},p);}
    HR CreateStateBlock(D3DSTATEBLOCKTYPE t,IDirect3DStateBlock9** p)override{return s.fetch(p,Op::MakeState,{t});}
    HR BeginStateBlock()override{return s.ask(Op::BeginState);}
    HR EndStateBlock(IDirect3DStateBlock9** p)override{return s.fetch(p,Op::EndState);}
    HR SetClipStatus(const D3DCLIPSTATUS9* p)override{return s.write(Op::Clip,{},p);}
    HR GetClipStatus(D3DCLIPSTATUS9* p)override{return s.read(Op::GetClip,{},p);}
    HR SetTexture(DWORD i,IDirect3DBaseTexture9* p)override{return s.post(Op::Texture,{i,s.id(p)});}
    HR GetTexture(DWORD i,IDirect3DBaseTexture9** p)override{return s.fetch(p,Op::GetTexture,{i});}
    HR SetTextureStageState(DWORD i,D3DTEXTURESTAGESTATETYPE t,DWORD value)override{return s.post(Op::Stage,{i,t,value});}
    HR GetTextureStageState(DWORD i,D3DTEXTURESTAGESTATETYPE t,DWORD* p)override{return s.read(Op::GetStage,{i,t},p);}
    HR SetSamplerState(DWORD i,D3DSAMPLERSTATETYPE t,DWORD value)override{return s.post(Op::Sampler,{i,t,value});}
    HR GetSamplerState(DWORD i,D3DSAMPLERSTATETYPE t,DWORD* p)override{return s.read(Op::GetSampler,{i,t},p);}
    HR ValidateDevice(DWORD* p)override{return s.read(Op::Validate,{},p);}
    HR SetPaletteEntries(UINT i,const PALETTEENTRY* p)override{return s.post(Op::Palette,{i},p,256*sizeof(PALETTEENTRY));}
    HR GetPaletteEntries(UINT i,PALETTEENTRY* p)override{return s.copyOut(Op::GetPalette,{i},p,256);}
    HR SetCurrentTexturePalette(UINT i)override{return s.post(Op::CurrentPalette,{i});}
    HR GetCurrentTexturePalette(UINT* p)override{return s.read(Op::GetCurrentPalette,{},p);}
    HR SetScissorRect(const RECT* p)override{return s.write(Op::Scissor,{},p);}
    HR GetScissorRect(RECT* p)override{return s.read(Op::GetScissor,{},p);}
    HR SetSoftwareVertexProcessing(BOOL b)override{return s.post(Op::SW,{b});}
    RET(BOOL) GetSoftwareVertexProcessing()override{return BOOL(s.number(Op::GetSW));}
    HR SetNPatchMode(float n)override{return s.post(Op::NPatch,{bits(n)});}
    RET(float) GetNPatchMode()override{return real(s.number(Op::GetNPatch));}
    HR DrawPrimitive(D3DPRIMITIVETYPE t,UINT start,UINT n)override{return s.post(Op::Draw,{t,start,n});}
    HR DrawIndexedPrimitive(D3DPRIMITIVETYPE t,INT base,UINT min,UINT count,UINT start,UINT n)override{
        return s.post(Op::Indexed,{t,base,min,count,start,n});
    }
    HR DrawPrimitiveUP(D3DPRIMITIVETYPE t,UINT n,const void* p,UINT stride)override{
        Wide len=Wide(vertices(t,n))*stride;
        if(!len||len>batchBytes-sizeof(Packet))return bad;
        return s.post(Op::UP,{t,n,stride},p,U(len));
    }
    HR DrawIndexedPrimitiveUP(D3DPRIMITIVETYPE t,UINT min,UINT count,UINT n,const void* indices,
            D3DFORMAT f,const void* data,UINT stride)override{
        if(!indices||!data||!stride||!count||min+Wide(count)>batchBytes||(f!=D3DFMT_INDEX16&&f!=D3DFMT_INDEX32))return bad;
        U idx=vertices(t,n)*(f==D3DFMT_INDEX16?2:4);
        Wide size=Wide(min+count)*stride+aligned(idx);
        if(!idx||size>batchBytes-sizeof(Packet))return bad;
        std::unique_ptr<Byte[]> pack(new(std::nothrow) Byte[U(size)]{});
        if(!pack)return E_OUTOFMEMORY;
        memcpy(pack.get(),indices,idx);
        memcpy(pack.get()+aligned(idx)+min*stride,(const Byte*)data+min*stride,count*stride);
        return s.post(Op::IndexedUP,{t,min,count,n,f,stride},pack.get(),U(size));
    }
    HR ProcessVertices(UINT start,UINT dest,UINT n,IDirect3DVertexBuffer9* v,IDirect3DVertexDeclaration9* decl,DWORD flags)override{
        return s.ask(Op::Process,{start,dest,n,s.id(v),s.id(decl),flags});
    }
    HR CreateVertexDeclaration(const D3DVERTEXELEMENT9* elem,IDirect3DVertexDeclaration9** p)override{
        if(elem)for(U n=0;n<=64;n++)if(elem[n].Stream==0xff)
            return s.fetch(p,Op::MakeDecl,{},elem,(n+1)*sizeof(*elem));
        return bad;
    }
    HR SetVertexDeclaration(IDirect3DVertexDeclaration9* p)override{return s.post(Op::Decl,{s.id(p)});}
    HR GetVertexDeclaration(IDirect3DVertexDeclaration9** p)override{return s.fetch(p,Op::GetDecl);}
    HR SetFVF(DWORD f)override{return s.post(Op::FVF,{f});}
    HR GetFVF(DWORD* p)override{return s.read(Op::GetFVF,{},p);}
    HR CreateVertexShader(const DWORD* code,IDirect3DVertexShader9** p)override{
        U len=codeBytes(code);return len?s.fetch(p,Op::MakeVS,{},code,len):bad;
    }
    HR SetVertexShader(IDirect3DVertexShader9* p)override{return s.post(Op::VS,{s.id(p)});}
    HR GetVertexShader(IDirect3DVertexShader9** p)override{return s.fetch(p,Op::GetVS);}
    HR CreatePixelShader(const DWORD* code,IDirect3DPixelShader9** p)override{
        U len=codeBytes(code);return len?s.fetch(p,Op::MakePS,{},code,len):bad;
    }
    HR SetPixelShader(IDirect3DPixelShader9* p)override{return s.post(Op::PS,{s.id(p)});}
    HR GetPixelShader(IDirect3DPixelShader9** p)override{return s.fetch(p,Op::GetPS);}
#define DESK_CONSTANT(symbol,stage,suffix,type,step) \
    HR Set##stage##ShaderConstant##suffix(UINT start,const type* p,UINT n)override{ \
        if(!p||n>replyBytes/16)return bad;return s.post(Op::symbol,{start,n},p,n*step*sizeof(type));} \
    HR Get##stage##ShaderConstant##suffix(UINT start,type* p,UINT n)override{ \
        if(!p||n>replyBytes/16)return bad;return s.copyOut(Op::Get##symbol,{start,n},p,n*step);}
    DESK_CONSTANT(VF,Vertex,F,float,4)
    DESK_CONSTANT(VI,Vertex,I,int,4)
    DESK_CONSTANT(VB,Vertex,B,BOOL,1)
    DESK_CONSTANT(PF,Pixel,F,float,4)
    DESK_CONSTANT(PI,Pixel,I,int,4)
    DESK_CONSTANT(PB,Pixel,B,BOOL,1)
#undef DESK_CONSTANT
    HR SetStreamSource(UINT i,IDirect3DVertexBuffer9* p,UINT off,UINT stride)override{return s.post(Op::Stream,{i,s.id(p),off,stride});}
    HR GetStreamSource(UINT i,IDirect3DVertexBuffer9** p,UINT* off,UINT* stride)override{
        if(!off||!stride)return bad;
        auto lk=s.hold();auto hr=s.fetch(p,Op::GetStream,{i});
        if(SUCCEEDED(hr)){*off=s.reply().v[0];*stride=s.reply().v[1];}return hr;
    }
    HR SetStreamSourceFreq(UINT i,UINT f)override{return s.post(Op::Frequency,{i,f});}
    HR GetStreamSourceFreq(UINT i,UINT* p)override{return s.read(Op::GetFrequency,{i},p);}
    HR SetIndices(IDirect3DIndexBuffer9* p)override{return s.post(Op::Indices,{s.id(p)});}
    HR GetIndices(IDirect3DIndexBuffer9** p)override{return s.fetch(p,Op::GetIndices);}
    HR DrawRectPatch(UINT,const float*,const D3DRECTPATCH_INFO*)override{return D3DERR_NOTAVAILABLE;}
    HR DrawTriPatch(UINT,const float*,const D3DTRIPATCH_INFO*)override{return D3DERR_NOTAVAILABLE;}
    HR DeletePatch(UINT)override{return D3DERR_NOTAVAILABLE;}
    HR CreateQuery(D3DQUERYTYPE type,IDirect3DQuery9** p)override{
        return p?s.fetch(p,Op::MakeQuery,{type,0}):s.ask(Op::MakeQuery,{type,1});
    }
};
struct Factory final:IDirect3D9 {
    LONG refs=1;
    IDirect3D9* caps;
    explicit Factory(IDirect3D9* local):caps(local){}
    ~Factory(){caps->Release();}
    HR QueryInterface(REFIID iid,void** p)override{
        if(!p)return E_POINTER;*p=nullptr;
        if(iid!=IID_IUnknown&&iid!=IID_IDirect3D9)return E_NOINTERFACE;
        *p=this;AddRef();return S_OK;
    }
    RET(ULONG) AddRef()override{return InterlockedIncrement(&refs);}
    RET(ULONG) Release()override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
    HR RegisterSoftwareDevice(void*)override{return D3DERR_NOTAVAILABLE;}
    RET(UINT) GetAdapterCount()override{return caps->GetAdapterCount();}
    HR GetAdapterIdentifier(UINT i,DWORD f,D3DADAPTER_IDENTIFIER9* p)override{return caps->GetAdapterIdentifier(i,f,p);}
    RET(UINT) GetAdapterModeCount(UINT i,D3DFORMAT f)override{return caps->GetAdapterModeCount(i,f);}
    HR EnumAdapterModes(UINT i,D3DFORMAT f,UINT m,D3DDISPLAYMODE* p)override{return caps->EnumAdapterModes(i,f,m,p);}
    HR GetAdapterDisplayMode(UINT i,D3DDISPLAYMODE* p)override{return caps->GetAdapterDisplayMode(i,p);}
    HR CheckDeviceType(UINT i,D3DDEVTYPE t,D3DFORMAT f,D3DFORMAT g,BOOL w)override{return caps->CheckDeviceType(i,t,f,g,w);}
    HR CheckDeviceFormat(UINT i,D3DDEVTYPE t,D3DFORMAT f,DWORD u,D3DRESOURCETYPE r,D3DFORMAT g)override{
        return caps->CheckDeviceFormat(i,t,f,u,r,g);
    }
    HR CheckDeviceMultiSampleType(UINT i,D3DDEVTYPE t,D3DFORMAT f,BOOL w,D3DMULTISAMPLE_TYPE ms,DWORD* p)override{
        return caps->CheckDeviceMultiSampleType(i,t,f,w,ms,p);
    }
    HR CheckDepthStencilMatch(UINT i,D3DDEVTYPE t,D3DFORMAT f,D3DFORMAT g,D3DFORMAT h)override{return caps->CheckDepthStencilMatch(i,t,f,g,h);}
    HR CheckDeviceFormatConversion(UINT i,D3DDEVTYPE t,D3DFORMAT f,D3DFORMAT g)override{return caps->CheckDeviceFormatConversion(i,t,f,g);}
    HR GetDeviceCaps(UINT i,D3DDEVTYPE t,D3DCAPS9* p)override{return caps->GetDeviceCaps(i,t,p);}
    RET(HMONITOR) GetAdapterMonitor(UINT i)override{return caps->GetAdapterMonitor(i);}
    HR CreateDevice(UINT i,D3DDEVTYPE type,HWND hwnd,DWORD flags,D3DPRESENT_PARAMETERS* pp,IDirect3DDevice9** out)override{
        if(!out)return bad;
        *out=nullptr;
        if(!pp||!pp->Windowed)return D3DERR_NOTAVAILABLE;
        try{
            auto dev=std::make_unique<Device>(this,i,type,hwnd,flags);
            if(!dev->s.start())return D3DERR_NOTAVAILABLE;
            auto hr=dev->configure(pp,true);
            if(SUCCEEDED(hr))*out=dev.release();
            return hr;
        }catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
    }
};
}
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,LPVOID){
    if(reason==DLL_PROCESS_ATTACH)desk::module=h;
    return TRUE;
}
extern "C" IDirect3D9* WINAPI DeskD3D(UINT sdk){
    if(!desk::allowed())return nullptr;
    auto local=Direct3DCreate9(sdk);
    if(!local)return nullptr;
    auto result=new(std::nothrow) desk::Factory(local);
    if(!result)local->Release();
    return result;
}
extern "C" HRESULT WINAPI DeskEx(UINT,IDirect3D9Ex** p){if(p)*p=nullptr;return D3DERR_NOTAVAILABLE;}
extern "C" HRESULT WINAPI DeskMetrics(IDirect3DDevice9* p,desk::Counters* c,UINT size,DWORD* pid){
    if(!p||!c||size!=sizeof(*c)||!pid)return E_INVALIDARG;
    auto& session=static_cast<desk::Device*>(p)->s;*pid=session.pid();
    return session.read(desk::Op::Stats,{},c);
}
extern "C" int WINAPI DeskBegin(D3DCOLOR,LPCWSTR){return -1;}
extern "C" int WINAPI DeskEnd(){return -1;}
extern "C" DWORD WINAPI DeskZero(){return 0;}
extern "C" void WINAPI DeskMarker(D3DCOLOR,LPCWSTR){}
extern "C" void WINAPI DeskOptions(DWORD){}
