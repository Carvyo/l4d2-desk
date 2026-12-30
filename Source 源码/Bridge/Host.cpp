#include "TextureDemand.h"
#include "Backend.h"
#include <psapi.h>
#pragma comment(linker,"/manifestdependency:\"type='win32' name='Microsoft.Windows.Common-Controls' version='6.0.0.0' processorArchitecture='*' publicKeyToken='6595b64144ccf1df' language='*'\"")
extern "C" { __declspec(dllexport) DWORD NvOptimusEnablement=1; __declspec(dllexport) DWORD AmdPowerXpressRequestHighPerformance=1; }

namespace desk {
struct Input {
    const Byte* ptr;
    U n;
    template<class T>const T* get(U count=1)const{
        if(Wide(sizeof(T))*count!=n)throw bad;
        return reinterpret_cast<const T*>(ptr);
    }
    template<class T>const T* optional()const{return n?get<T>():nullptr;}
};
class Renderer {
    Shared& wire;
    Reply& out;
    Counters& stats;
    Log& log;
    Backend& backend;
    Objects objects;
    Transfers transfer;
    std::unique_ptr<hd::Demand> demand;
    bool bypass=false;
    IDirect3D9* root=nullptr;
    IDirect3DDevice9* d=nullptr;
    HWND helper=nullptr, target=nullptr;
    U lastReport=0;
    bool stopping=false;
    std::array<U,U(Op::Count)> failed{}, counts{};
    Wide ordinary=0,forced=0,occlusion=0,available=0;
    bool owned(HWND w)const{
        DWORD pid=0;return w&&GetWindowThreadProcessId(w,&pid)&&pid==wire.client;
    }
    HRESULT init(const Args& a,const Options& p,bool reset){
        if(!p.windowed || (!reset && d) || (reset && !d))return bad;
        HWND window=asWindow(p.window?p.window:a[3]);
        if(!window&&reset)window=target;
        if(!owned(window))return bad;
        D3DPRESENT_PARAMETERS pp=p.unpack();
        RECT rc{};GetClientRect(window,&rc);
        if(!pp.BackBufferWidth)pp.BackBufferWidth=std::max(1L,rc.right);
        if(!pp.BackBufferHeight)pp.BackBufferHeight=std::max(1L,rc.bottom);
        if(pp.BackBufferWidth>16384||pp.BackBufferHeight>16384)return bad;
        // D3D9 owns a window on its device thread. Present uses the game's existing HWND.
        // No subclassing, input forwarding, game hooks or changes to the game's window.
        if(!helper)helper=CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE,L"STATIC",L"Desk Render Host",
            WS_POPUP,0,0,pp.BackBufferWidth,pp.BackBufferHeight,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        if(!helper)return HRESULT_FROM_WIN32(GetLastError());
        if(!root)root=backend.create();
        if(!root)return D3DERR_NOTAVAILABLE;
        pp.hDeviceWindow=helper;pp.FullScreen_RefreshRateInHz=0;
        pp.Flags&=~D3DPRESENTFLAG_DEVICECLIP;
        auto flags=(a[2] & ~(D3DCREATE_ADAPTERGROUP_DEVICE|D3DCREATE_PUREDEVICE))|D3DCREATE_NOWINDOWCHANGES;
        log.say("%s %ux%u fmt=%u depth=%u ms=%u quality=%u swap=%u interval=%u flags=%x behavior=%x",
           reset?"reset":"create",pp.BackBufferWidth,pp.BackBufferHeight,p.format,p.depthFormat,p.ms,p.quality,p.swap,p.interval,p.flags,flags);
        const auto requested=pp;
        HRESULT hr;
        if(reset&&demand)demand->clearReserve();
        if(reset)hr=d->Reset(&pp);
        else{
            D3DADAPTER_IDENTIFIER9 adapter{};
            root->GetAdapterIdentifier(a[0],0,&adapter);
            log.say("adapter=%u %s",a[0],adapter.Description);
            if(a[1]!=D3DDEVTYPE_HAL && a[1]!=D3DDEVTYPE_REF)return bad;
            hr=root->CreateDevice(a[0],D3DDEVTYPE(a[1]),helper,flags,&pp,&d);
            if(SUCCEEDED(hr)&&(!d||!backend.verify(d,log))){
                log.say("graphics device verification failed");
                if(d){d->Release();d=nullptr;}
                hr=D3DERR_NOTAVAILABLE;
            }
        }
        if(SUCCEEDED(hr)){
            target=window;
            // Don't store the Reset IN/OUT block as the active swap chain.
            // Release the temporary COM reference before returning to the client.
            D3DPRESENT_PARAMETERS mode{};
            IDirect3DSwapChain9* swap=nullptr;
            auto query=d->GetSwapChain(0,&swap);
            if(SUCCEEDED(query)&&swap)query=swap->GetPresentParameters(&mode);
            if(swap)swap->Release();
            if(FAILED(query)||!mode.BackBufferWidth||!mode.BackBufferHeight||!mode.BackBufferCount){
                log.say("active mode fallback hr=%08lx",query);
                mode=requested;
                if(!mode.BackBufferCount)mode.BackBufferCount=1;
            }
            if(mode.BackBufferFormat==D3DFMT_UNKNOWN){
                IDirect3DSurface9* back=nullptr;
                if(SUCCEEDED(d->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&back))&&back){
                    D3DSURFACE_DESC desc{};
                    if(SUCCEEDED(back->GetDesc(&desc))){
                        mode.BackBufferWidth=desc.Width;mode.BackBufferHeight=desc.Height;mode.BackBufferFormat=desc.Format;
                    }
                }
                if(back)back->Release();
            }
            pp.hDeviceWindow=mode.hDeviceWindow=target;
            out.value<DeviceModes>()={Options::pack(pp),Options::pack(mode)};
            log.say("active mode %ux%u count=%u fmt=%u",mode.BackBufferWidth,mode.BackBufferHeight,mode.BackBufferCount,U(mode.BackBufferFormat));
        }
        log.say("device hr=%08lx",hr);return hr;
    }
    template<class T,class Fn> HRESULT give(Kind kind,Fn f){
        T* ptr=nullptr;HRESULT hr=f(&ptr);
        if(FAILED(hr)){if(ptr)ptr->Release();return hr;}
        return objects.publish(ptr,kind,out.obj);
    }
    IDirect3DSurface9* surface(U id){return objects.get<IDirect3DSurface9>(id,Kind::Surface,true);}
    IDirect3DSwapChain9* chain(U id){return objects.get<IDirect3DSwapChain9>(id,Kind::Chain);}
    HRESULT render(const Args& a,Input in){
        const PairRect& r=*in.get<PairRect>();
        HWND dest=a[2]?asWindow(a[2]):target;
        if(!owned(dest))return D3DERR_DEVICELOST;
        auto src=a[0]?&r.a:nullptr;
        auto dst=a[1]?&r.b:nullptr;
        HRESULT hr=a[3]?chain(a[3])->Present(src,dst,dest,nullptr,a[4]):d->Present(src,dst,dest,nullptr);
        if(SUCCEEDED(hr)){
            ++stats.presents;
            if(demand)demand->present(stats.presents);
        }
        if(stats.presents==1||GetTickCount()-lastReport>=3000)report();
        return hr;
    }
    HRESULT resources(Op op,const Args& a,Input in){
        switch(op){
        case Op::Release:
            if(wire.primary==a[0])wire.primary=0;
            if(demand)demand->release(a[0]);
            transfer.forget(a[0]);objects.remove(a[0]);return S_OK;
        case Op::Swap:return give<IDirect3DSwapChain9>(Kind::Chain,[&](auto p){return d->GetSwapChain(a[0],p);});
        case Op::Back:return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
            return a[3]?chain(a[3])->GetBackBuffer(a[1],D3DBACKBUFFER_TYPE(a[2]),p):d->GetBackBuffer(a[0],a[1],D3DBACKBUFFER_TYPE(a[2]),p);});
        case Op::Front:return a[2]?chain(a[2])->GetFrontBufferData(surface(a[1])):d->GetFrontBufferData(a[0],surface(a[1]));
        case Op::MakeTex:{
            auto hr=give<IDirect3DTexture9>(Kind::Tex,[&](auto p){
                return d->CreateTexture(a[0],a[1],a[2],a[3],D3DFORMAT(a[4]),D3DPOOL(a[5]),p,nullptr);});
            if(demand&&SUCCEEDED(hr)&&out.obj.id)demand->created(out.obj);
            return hr;
        }
        case Op::MakeCube:return give<IDirect3DCubeTexture9>(Kind::Cube,[&](auto p){
            return d->CreateCubeTexture(a[0],a[1],a[2],D3DFORMAT(a[3]),D3DPOOL(a[4]),p,nullptr);});
        case Op::MakeVolume:return give<IDirect3DVolumeTexture9>(Kind::VolumeTex,[&](auto p){
            return d->CreateVolumeTexture(a[0],a[1],a[2],a[3],a[4],D3DFORMAT(a[5]),D3DPOOL(a[6]),p,nullptr);});
        case Op::MakeVB:return give<IDirect3DVertexBuffer9>(Kind::Vertex,[&](auto p){
            return d->CreateVertexBuffer(a[0],a[1],a[2],D3DPOOL(a[3]),p,nullptr);});
        case Op::MakeIB:return give<IDirect3DIndexBuffer9>(Kind::Index,[&](auto p){
            return d->CreateIndexBuffer(a[0],a[1],D3DFORMAT(a[2]),D3DPOOL(a[3]),p,nullptr);});
        case Op::MakeRT:return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
            return d->CreateRenderTarget(a[0],a[1],D3DFORMAT(a[2]),D3DMULTISAMPLE_TYPE(a[3]),a[4],BOOL(a[5]),p,nullptr);});
        case Op::MakeDS:return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
            return d->CreateDepthStencilSurface(a[0],a[1],D3DFORMAT(a[2]),D3DMULTISAMPLE_TYPE(a[3]),a[4],BOOL(a[5]),p,nullptr);});
        case Op::MakePlain:return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
            return d->CreateOffscreenPlainSurface(a[0],a[1],D3DFORMAT(a[2]),D3DPOOL(a[3]),p,nullptr);});
        case Op::MakeDecl:
            if(!in.n||in.n>65*sizeof(D3DVERTEXELEMENT9)||in.n%sizeof(D3DVERTEXELEMENT9))return bad;
            if(in.get<D3DVERTEXELEMENT9>(in.n/sizeof(D3DVERTEXELEMENT9))[in.n/sizeof(D3DVERTEXELEMENT9)-1].Stream!=0xff)return bad;
            return give<IDirect3DVertexDeclaration9>(Kind::Decl,[&](auto p){return d->CreateVertexDeclaration((const D3DVERTEXELEMENT9*)in.ptr,p);});
        case Op::MakeVS:case Op::MakePS:{
            auto code=in.get<DWORD>(in.n/4);
            if(in.n<8||code[in.n/4-1]!=D3DSIO_END)return bad;
            if(op==Op::MakeVS)return give<IDirect3DVertexShader9>(Kind::VS,[&](auto p){return d->CreateVertexShader(code,p);});
            return give<IDirect3DPixelShader9>(Kind::PS,[&](auto p){return d->CreatePixelShader(code,p);});
        }
        case Op::ReadShader:{
            auto& obj=objects.require(a[0]);auto& n=out.v[0];n=replyBytes;
            if(obj.info.kind==Kind::VS)return obj.as<IDirect3DVertexShader9>()->GetFunction(out.data,&n);
            if(obj.info.kind==Kind::PS)return obj.as<IDirect3DPixelShader9>()->GetFunction(out.data,&n);
            return bad;
        }
        case Op::ReadDecl:{
            auto& n=out.v[0];n=replyBytes/sizeof(D3DVERTEXELEMENT9);
            return objects.get<IDirect3DVertexDeclaration9>(a[0],Kind::Decl)->GetDeclaration((D3DVERTEXELEMENT9*)out.data,&n);
        }
        case Op::MakeQuery:if(a[1])return d->CreateQuery(D3DQUERYTYPE(a[0]),nullptr);
            return give<IDirect3DQuery9>(Kind::Query,[&](auto p){return d->CreateQuery(D3DQUERYTYPE(a[0]),p);});
        case Op::MakeState:return give<IDirect3DStateBlock9>(Kind::Block,[&](auto p){return d->CreateStateBlock(D3DSTATEBLOCKTYPE(a[0]),p);});
        case Op::BeginState:return d->BeginStateBlock();
        case Op::EndState:return give<IDirect3DStateBlock9>(Kind::Block,[&](auto p){return d->EndStateBlock(p);});
        case Op::Apply:return objects.get<IDirect3DStateBlock9>(a[0],Kind::Block)->Apply();
        case Op::Capture:return objects.get<IDirect3DStateBlock9>(a[0],Kind::Block)->Capture();
        case Op::Level:{
            if(demand)demand->access(a[0],d,false);
            auto& r=objects.require(a[0]);
            if(r.info.kind==Kind::VolumeTex)return give<IDirect3DVolume9>(Kind::Volume,[&](auto p){
                return r.as<IDirect3DVolumeTexture9>()->GetVolumeLevel(a[1],p);});
            if(r.info.kind==Kind::Cube)return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
                return r.as<IDirect3DCubeTexture9>()->GetCubeMapSurface(D3DCUBEMAP_FACES(a[2]),a[1],p);});
            if(r.info.kind==Kind::Tex){
                auto hr=give<IDirect3DSurface9>(Kind::Surface,[&](auto p){
                    return r.as<IDirect3DTexture9>()->GetSurfaceLevel(a[1],p);});
                if(demand&&SUCCEEDED(hr))demand->child(a[0],a[1],out.obj.id);
                return hr;
            }
            return bad;
        }
        case Op::Lock:{
            if(demand)demand->access(a[0],d,false);
            auto hr=transfer.lock(a,in.ptr,in.n,out);
            if(demand&&SUCCEEDED(hr))demand->upload(a,true);
            return hr;
        }
        case Op::Unlock:{
            auto hr=transfer.unlock(a);
            if(demand){
                if(SUCCEEDED(hr))demand->upload(a,false);
                else demand->access(a[0],d,true);
            }
            return hr;
        }
        case Op::Upload:{
            auto& r=objects.require(a[0]);
            auto copy=[&](auto p)->HRESULT {
                void* ptr=nullptr;
                HRESULT hr=p->Lock(a[1],in.n,&ptr,a[2]);if(FAILED(hr))return hr;
                memcpy(ptr,in.ptr,in.n);stats.upload+=in.n;return p->Unlock();
            };
            if(!in.n)return bad;
            if(r.info.kind==Kind::Vertex && Wide(a[1])+in.n<=r.info.vertex.Size)return copy(r.as<IDirect3DVertexBuffer9>());
            if(r.info.kind==Kind::Index && Wide(a[1])+in.n<=r.info.index.Size)return copy(r.as<IDirect3DIndexBuffer9>());
            return bad;
        }
        case Op::Priority:out.v[0]=objects.resource(a[0])->SetPriority(a[1]);return S_OK;
        case Op::Preload:objects.resource(a[0])->PreLoad();return S_OK;
        case Op::Lod:out.v[0]=objects.tex(a[0])->SetLOD(a[1]);return S_OK;
        case Op::AutoFilter:return objects.tex(a[0])->SetAutoGenFilterType(D3DTEXTUREFILTERTYPE(a[1]));
        case Op::Mips:objects.tex(a[0])->GenerateMipSubLevels();return S_OK;
        case Op::Dirty:{
            auto& obj=objects.require(a[0]);
            if(obj.info.kind==Kind::Tex)return obj.as<IDirect3DTexture9>()->AddDirtyRect(in.optional<RECT>());
            if(obj.info.kind==Kind::VolumeTex)return obj.as<IDirect3DVolumeTexture9>()->AddDirtyBox(in.optional<D3DBOX>());
            if(obj.info.kind==Kind::Cube)return obj.as<IDirect3DCubeTexture9>()->AddDirtyRect(D3DCUBEMAP_FACES(a[1]),in.optional<RECT>());
            return bad;
        }
        case Op::Issue:return objects.get<IDirect3DQuery9>(a[0],Kind::Query)->Issue(a[1]);
        case Op::Result:if(a[1]>replyBytes)return bad;
            {
                auto* q=objects.get<IDirect3DQuery9>(a[0],Kind::Query);
                out.v[0]=0;
                if(in.n&&(in.n%sizeof(U)||in.n>sizeof(U)*pollLimit||a[2]||a[1]!=sizeof(U)||
                    q->GetType()!=D3DQUERYTYPE_OCCLUSION))return bad;
                auto hr=q->GetData(a[1]?out.data:nullptr,a[1],a[2]);
                if(in.n&&hr==S_OK){
                    auto& batch=out.value<PollReply>();
                    auto* keys=in.get<U>(in.n/sizeof(U));
                    for(U i=0;i<in.n/sizeof(U);++i){
                        auto* pending=objects.get<IDirect3DQuery9>(keys[i],Kind::Query);
                        U count=0;
                        if(pending->GetType()==D3DQUERYTYPE_OCCLUSION&&pending->GetData(&count,sizeof(count),0)==S_OK)
                            batch.rows[out.v[0]++]={keys[i],count};
                    }
                }
                if(wire.debug){
                    if(a[2])++forced;else ++ordinary;
                    if(q->GetType()==D3DQUERYTYPE_OCCLUSION)++occlusion;
                    if(hr==S_OK)++available;
                }
                return hr;
            }
        default:return bad;
        }
    }
    HRESULT execute(const Packet& packet,Input in){
        auto op=packet.op;auto& a=packet.args;
        if(op==Op::Init||op==Op::Reset||op==Op::Apply||op==Op::BeginState||op==Op::EndState||op==Op::Present)
            wire.primary=0;
        if(op==Op::Init)return init(a,*in.get<Options>(),false);
        if(op==Op::Quit){stopping=true;return S_OK;}
        if(!d)return D3DERR_DEVICELOST;
        if(demand){
            if(op>=Op::MakeState&&op<=Op::Apply)demand->stateBlock();
            // Any external mutations, managed-resource priority/LOD, explicit
            // preloads and subresource copies opt the whole image out.
            if(op>=Op::Priority&&op<=Op::Dirty)demand->access(a[0],d,true);
            else if(op==Op::TextureUpdate||op==Op::SurfaceUpdate||op==Op::Stretch||op==Op::CopyRT){
                demand->access(a[0],d,true);demand->access(a[1],d,true);
            }else if(op==Op::Fill)demand->access(a[0],d,true);
            else if(op==Op::Front)demand->access(a[1],d,true);
        }
        auto& dw=out.value<DWORD>();
        switch(op){
        case Op::Reset:return init(a,*in.get<Options>(),true);
        case Op::Present:return render(a,in);
        case Op::Test:return d->TestCooperativeLevel();
        case Op::Caps:return d->GetDeviceCaps(&out.value<D3DCAPS9>());
        case Op::Display:return d->GetDisplayMode(a[0],&out.value<D3DDISPLAYMODE>());
        case Op::Raster:return d->GetRasterStatus(a[0],&out.value<D3DRASTER_STATUS>());
        case Op::Available:out.v[0]=d->GetAvailableTextureMem();return S_OK;
        case Op::Evict:return d->EvictManagedResources();
        case Op::Cursor:return d->SetCursorProperties(a[0],a[1],surface(a[2]));
        case Op::Show:out.v[0]=d->ShowCursor(a[0]);return S_OK;
        case Op::Move:d->SetCursorPosition(int(a[0]),int(a[1]),a[2]);return S_OK;
        case Op::ChainRaster:return chain(a[0])->GetRasterStatus(&out.value<D3DRASTER_STATUS>());
        case Op::ChainMode:return chain(a[0])->GetDisplayMode(&out.value<D3DDISPLAYMODE>());
        case Op::SurfaceUpdate:{
            auto& p=*in.get<RectPoint>();
            return d->UpdateSurface(surface(a[0]),a[2]?&p.r:nullptr,surface(a[1]),a[3]?&p.p:nullptr);
        }
        case Op::TextureUpdate:return d->UpdateTexture(objects.tex(a[0]),objects.tex(a[1]));
        case Op::CopyRT:return d->GetRenderTargetData(surface(a[0]),surface(a[1]));
        case Op::Stretch:{
            auto& p=*in.get<PairRect>();
            return d->StretchRect(surface(a[0]),a[2]?&p.a:nullptr,surface(a[1]),a[3]?&p.b:nullptr,D3DTEXTUREFILTERTYPE(a[4]));
        }
        case Op::Fill:return d->ColorFill(surface(a[0]),in.optional<RECT>(),a[1]);
        case Op::RT:{
            auto hr=d->SetRenderTarget(a[0],surface(a[1]));
            if(!a[0])wire.primary=hr==S_OK?a[1]:0;
            return hr;
        }
        case Op::GetRT:{
            auto hr=give<IDirect3DSurface9>(Kind::Surface,[&](auto p){return d->GetRenderTarget(a[0],p);});
            if(!a[0])wire.primary=hr==S_OK?out.obj.id:0;
            return hr;
        }
        case Op::DS:return d->SetDepthStencilSurface(surface(a[0]));
        case Op::GetDS:return give<IDirect3DSurface9>(Kind::Surface,[&](auto p){return d->GetDepthStencilSurface(p);});
        case Op::Begin:return d->BeginScene();
        case Op::End:return d->EndScene();
        case Op::Clear:return d->Clear(a[0],a[0]?in.get<D3DRECT>(a[0]):nullptr,a[1],a[2],real(a[3]),a[4]);
        case Op::Transform:return d->SetTransform(D3DTRANSFORMSTATETYPE(a[0]),in.get<D3DMATRIX>());
        case Op::GetTransform:return d->GetTransform(D3DTRANSFORMSTATETYPE(a[0]),&out.value<D3DMATRIX>());
        case Op::Multiply:return d->MultiplyTransform(D3DTRANSFORMSTATETYPE(a[0]),in.get<D3DMATRIX>());
        case Op::View:return d->SetViewport(in.get<D3DVIEWPORT9>());
        case Op::GetView:return d->GetViewport(&out.value<D3DVIEWPORT9>());
        case Op::Mat:return d->SetMaterial(in.get<D3DMATERIAL9>());
        case Op::GetMat:return d->GetMaterial(&out.value<D3DMATERIAL9>());
        case Op::Light:return d->SetLight(a[0],in.get<D3DLIGHT9>());
        case Op::GetLight:return d->GetLight(a[0],&out.value<D3DLIGHT9>());
        case Op::EnableLight:return d->LightEnable(a[0],a[1]);
        case Op::GetEnable:return d->GetLightEnable(a[0],&out.value<BOOL>());
        case Op::Plane:return d->SetClipPlane(a[0],in.get<float>(4));
        case Op::GetPlane:return d->GetClipPlane(a[0],(float*)out.data);
        case Op::State:return d->SetRenderState(D3DRENDERSTATETYPE(a[0]),a[1]);
        case Op::GetState:return d->GetRenderState(D3DRENDERSTATETYPE(a[0]),&dw);
        case Op::Clip:return d->SetClipStatus(in.get<D3DCLIPSTATUS9>());
        case Op::GetClip:return d->GetClipStatus(&out.value<D3DCLIPSTATUS9>());
        case Op::Texture:return demand?demand->bind(d,a[0],a[1]):d->SetTexture(a[0],objects.tex(a[1]));
        case Op::GetTexture:{
            IDirect3DBaseTexture9* t=nullptr;auto hr=d->GetTexture(a[0],&t);
            return FAILED(hr)?hr:objects.publish(t,Objects::textureKind(t),out.obj);
        }
        case Op::Stage:return d->SetTextureStageState(a[0],D3DTEXTURESTAGESTATETYPE(a[1]),a[2]);
        case Op::GetStage:return d->GetTextureStageState(a[0],D3DTEXTURESTAGESTATETYPE(a[1]),&dw);
        case Op::Sampler:return d->SetSamplerState(a[0],D3DSAMPLERSTATETYPE(a[1]),a[2]);
        case Op::GetSampler:return d->GetSamplerState(a[0],D3DSAMPLERSTATETYPE(a[1]),&dw);
        case Op::Validate:return d->ValidateDevice(&dw);
        case Op::Palette:return d->SetPaletteEntries(a[0],in.get<PALETTEENTRY>(256));
        case Op::GetPalette:return d->GetPaletteEntries(a[0],(PALETTEENTRY*)out.data);
        case Op::CurrentPalette:return d->SetCurrentTexturePalette(a[0]);
        case Op::GetCurrentPalette:return d->GetCurrentTexturePalette(&out.value<UINT>());
        case Op::Scissor:return d->SetScissorRect(in.get<RECT>());
        case Op::GetScissor:return d->GetScissorRect(&out.value<RECT>());
        case Op::SW:return d->SetSoftwareVertexProcessing(a[0]);
        case Op::GetSW:out.v[0]=d->GetSoftwareVertexProcessing();return S_OK;
        case Op::NPatch:return d->SetNPatchMode(real(a[0]));
        case Op::GetNPatch:out.v[0]=bits(d->GetNPatchMode());return S_OK;
        case Op::Draw:++stats.draws;return d->DrawPrimitive(D3DPRIMITIVETYPE(a[0]),a[1],a[2]);
        case Op::Indexed:++stats.draws;return d->DrawIndexedPrimitive(D3DPRIMITIVETYPE(a[0]),INT(a[1]),a[2],a[3],a[4],a[5]);
        case Op::UP:
            if(Wide(vertices(D3DPRIMITIVETYPE(a[0]),a[1]))*a[2]!=in.n||!in.n)return bad;
            ++stats.draws;return d->DrawPrimitiveUP(D3DPRIMITIVETYPE(a[0]),a[1],in.ptr,a[2]);
        case Op::IndexedUP:{
            U n=vertices(D3DPRIMITIVETYPE(a[0]),a[3])*(a[4]==D3DFMT_INDEX16?2:4);
            if(!n||a[1]+Wide(a[2])>batchBytes || aligned(n)+(a[1]+Wide(a[2]))*a[5]!=in.n)return bad;
            ++stats.draws;
            return d->DrawIndexedPrimitiveUP(D3DPRIMITIVETYPE(a[0]),a[1],a[2],a[3],in.ptr,D3DFORMAT(a[4]),in.ptr+aligned(n),a[5]);
        }
        case Op::Process:return d->ProcessVertices(a[0],a[1],a[2],objects.get<IDirect3DVertexBuffer9>(a[3],Kind::Vertex),
            objects.get<IDirect3DVertexDeclaration9>(a[4],Kind::Decl,true),a[5]);
        case Op::Decl:return d->SetVertexDeclaration(objects.get<IDirect3DVertexDeclaration9>(a[0],Kind::Decl,true));
        case Op::GetDecl:return give<IDirect3DVertexDeclaration9>(Kind::Decl,[&](auto p){return d->GetVertexDeclaration(p);});
        case Op::FVF:return d->SetFVF(a[0]);
        case Op::GetFVF:return d->GetFVF(&dw);
        case Op::VS:return d->SetVertexShader(objects.get<IDirect3DVertexShader9>(a[0],Kind::VS,true));
        case Op::GetVS:return give<IDirect3DVertexShader9>(Kind::VS,[&](auto p){return d->GetVertexShader(p);});
        case Op::PS:return d->SetPixelShader(objects.get<IDirect3DPixelShader9>(a[0],Kind::PS,true));
        case Op::GetPS:return give<IDirect3DPixelShader9>(Kind::PS,[&](auto p){return d->GetPixelShader(p);});
        case Op::Stream:return d->SetStreamSource(a[0],objects.get<IDirect3DVertexBuffer9>(a[1],Kind::Vertex,true),a[2],a[3]);
        case Op::GetStream:return give<IDirect3DVertexBuffer9>(Kind::Vertex,[&](auto p){return d->GetStreamSource(a[0],p,&out.v[0],&out.v[1]);});
        case Op::Frequency:return d->SetStreamSourceFreq(a[0],a[1]);
        case Op::GetFrequency:return d->GetStreamSourceFreq(a[0],&out.value<UINT>());
        case Op::Indices:return d->SetIndices(objects.get<IDirect3DIndexBuffer9>(a[0],Kind::Index,true));
        case Op::GetIndices:return give<IDirect3DIndexBuffer9>(Kind::Index,[&](auto p){return d->GetIndices(p);});
        case Op::Stats:out.value<Counters>()=stats;return S_OK;
        default:break;
        }
        if(op>=Op::VF&&op<=Op::GetPB){
            if(a[1]>replyBytes/16)return bad;
            switch(op){
#define CONST_CALL(symbol,stage,suffix,type,step) \
            case Op::symbol:return d->Set##stage##ShaderConstant##suffix(a[0],in.get<type>(a[1]*step),a[1]); \
            case Op::Get##symbol:return d->Get##stage##ShaderConstant##suffix(a[0],(type*)out.data,a[1])
            CONST_CALL(VF,Vertex,F,float,4);
            CONST_CALL(VI,Vertex,I,int,4);
            CONST_CALL(VB,Vertex,B,BOOL,1);
            CONST_CALL(PF,Pixel,F,float,4);
            CONST_CALL(PI,Pixel,I,int,4);
            CONST_CALL(PB,Pixel,B,BOOL,1);
#undef CONST_CALL
            default:return bad;
            }
        }
        return resources(op,a,in);
    }
    void report(){
        lastReport=GetTickCount();
        if(demand)demand->report();
        else if(bypass)log.say("hd bypass regular textures");
        if(wire.debug)log.say("queries normal=%llu flush=%llu occlusion=%llu ready=%llu",ordinary,forced,occlusion,available);
        PROCESS_MEMORY_COUNTERS_EX mem{};GetProcessMemoryInfo(GetCurrentProcess(),(PROCESS_MEMORY_COUNTERS*)&mem,sizeof(mem));
        log.say("api=%s frames=%llu draws=%llu calls=%llu batches=%llu live=%u created=%llu upload=%llu readback=%llu active=%u peak=%llu privateMiB=%llu errors=%llu",
                backend.name(),stats.presents,stats.draws,stats.calls,stats.batches,stats.live,stats.totalObjects,stats.upload,
                stats.readback,stats.mapped,stats.peakView,mem.PrivateUsage>>20,stats.failed);
    }
public:
    Renderer(Shared& s,void* arena,Log& l,Backend& api):wire(s),out(s.result),stats(s.metrics),log(l),backend(api),objects(stats),transfer(arena,objects,l,s.debug>1){}
    void enableDemand(){
        try{
            auto hd=std::make_unique<hd::Demand>(objects,log);
            if(hd->available()){demand=std::move(hd);log.say("hd enabled");}
            else log.say("hd bypass no verified sources");
        }catch(const std::bad_alloc&){log.say("hd bypass index memory");}
        bypass=!demand;
    }
    bool batch(){
        U n=wire.batchSize;
        if(n>batchBytes||n==0)return false;
        ++stats.batches;
        if(demand)demand->begin(wire.commands,n);
        for(U at=0;at<n;){
            if(n-at<sizeof(Packet))return false;
            Packet p;memcpy(&p,wire.commands+at,sizeof(p));at+=sizeof(Packet);
            U code=U(p.op);
            if(code>=U(Op::Count)||p.bytes>n-at||aligned(p.bytes)>n-at)return false;
            Input in{wire.commands+at,p.bytes};at+=aligned(p.bytes);
            stats.lastOp=code;++stats.calls;auto times=++counts[code];
            if(wire.debug && times==1)log.say("first op=%u arg=%x,%x,%x bytes=%u",code,p.args[0],p.args[1],p.args[2],in.n);
            out.obj.id=0;
            try{out.hr=execute(p,in);}
            catch(HRESULT hr){out.hr=hr;}
            catch(const std::bad_alloc&){out.hr=E_OUTOFMEMORY;}
            stats.lastHR=out.hr;
            if(FAILED(out.hr))wire.primary=0;
            if(FAILED(out.hr)&&out.hr!=D3DERR_NOTFOUND&&out.hr!=D3DERR_WASSTILLDRAWING){
                ++stats.failed;
                if(++failed[code]<=6)log.say("failed op=%u hr=%08lx args=%x,%x,%x,%x,%x,%x,%x size=%u",
                    code,out.hr,p.args[0],p.args[1],p.args[2],p.args[3],p.args[4],p.args[5],p.args[6],p.bytes);
            }
            if(stopping)break;
        }
        wire.complete=wire.serial;return true;
    }
    void idle(){if(demand&&!stopping)demand->idle(d);}
    bool running()const{return !stopping;}
    ~Renderer(){
        log.finish();
        if(demand)demand->finish();
        report();demand.reset();transfer.clear();objects.clear();if(d)d->Release();if(root)root->Release();if(helper)DestroyWindow(helper);
        if(stopping)log.confirm(GetCurrentProcessId());
        log.say("closed");
    }
};
int serve(int argc,wchar_t** argv){
    if(argc<8||argc>10||wcscmp(argv[1],L"--desk-child"))return 2;
    bool useVk=false,useHd=false;
    for(int i=8;i<argc;++i){
        if(!useVk&&wcscmp(argv[i],L"--desk-vulkan")==0)useVk=true;
        else if(!useHd&&wcscmp(argv[i],L"--desk-hd")==0)useHd=true;
        else return 2;
    }
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    Handle h[6];
    for(int i=0;i<6;i++){
        U value=wcstoul(argv[i+2],nullptr,10);if(!value)return 3;
        h[i].reset(ULongToHandle(value));
    }
    Mapping view,pool;
    if(!view.map(h[0],sizeof(Shared))||!pool.map(h[1],arenaBytes))return 4;
    auto& wire=*(Shared*)view.p;
    if(wire.signature!=magic||wire.revision!=version||!wire.client)return 5;
    Log log;log.open(folder()+L"\\host.log");
    wire.host=GetCurrentProcessId();
    log.say("x64 D3D9 protocol=%u pid=%u client=%u",version,wire.host,wire.client);
    Backend api;
    if(!api.select(useVk,log))return 10;
    Renderer render(wire,pool.p,log,api);
    if(useHd)render.enableDemand();
    log.background();
    if(!SetEvent(h[3]))return 6;
    // Per-device cancellation outranks a stale batch, even if the client
    // process remains alive and starts another renderer.
    HANDLE events[]={h[5],h[4],h[2]};
    while(render.running()){
        DWORD r=MsgWaitForMultipleObjectsEx(3,events,INFINITE,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
        if(r==WAIT_OBJECT_0||r==WAIT_OBJECT_0+1)break;
        if(r==WAIT_OBJECT_0+2){
            if(!render.batch()||!SetEvent(h[3]))return 7;
            if(WaitForSingleObject(h[5],0)!=WAIT_OBJECT_0)render.idle();
        }else if(r!=WAIT_OBJECT_0+3)return 8;
        MSG m;while(PeekMessageW(&m,nullptr,0,0,PM_REMOVE)){TranslateMessage(&m);DispatchMessageW(&m);}
    }
    return 0;
}
}
int wmain(int argc,wchar_t** argv){
    static_assert(sizeof(void*)==8);
    try{return desk::serve(argc,argv);}catch(...){return 9;}
}
