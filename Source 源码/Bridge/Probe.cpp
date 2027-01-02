#include "Protocol.h"
#include "FrameMetrics.h"
#include "RenderState.h"
#define DESK_CHANNEL_PROBE
#include "Channel.h"
namespace desk { HMODULE module=nullptr; }
#include <d3dcompiler.h>
#include <psapi.h>
#include <wrl/client.h>
#include <set>
using namespace desk;
using Microsoft::WRL::ComPtr;
static_assert(sizeof(void*)==4);
#define VERIFY(c) do{ if(!(c)){fprintf(stderr,"line %d: %s\n",__LINE__,#c);throw 1;} }while(0)
#define TRY(c) do{const HRESULT r_=(c);if(FAILED(r_)){fprintf(stderr,"line %d: %s hr=%08lx\n",__LINE__,#c,r_);throw 1;}}while(0)
#include "../Tests/TextureProbe.h"
void localChecks(){
    auto f=std::make_unique<FrameMetrics>();
    Log quiet;
    f->hz=1000000;
    f->screen(1280,720);f->screen(1280,720);
    VERIFY(!f->changes&&f->us(86400000000000ull)==86400000000000ull);
    Wide now=100;
    f->finish(quiet,now);
    for(int i=0;i<100;i++){
        f->sync(Op::Test,150);f->sync(Op::Present,350);
        f->finish(quiet,now+=i==99?50000:10000);
    }
    auto t=f->collect(now);
    VERIFY(t.count==100 && t.elapsed==1040000 && t.slowCount==1 && t.slowTotal==50000 && t.p99==10000);
    VERIFY(t.wait==50000 && t.present==35000 && t.batches==200);
    VERIFY(f->collect(now+5000000).count==0);
    f->finish(quiet,now+=6000000);
    f->finish(quiet,now+=10000);
    VERIFY(f->collect(now).count==1);
    f->reset();
    VERIFY(!f->valid&&!f->previous);
    f->screen(1920,1080);
    VERIFY(f->frames==102&&f->elapsed==7050000&&f->changes==1&&f->waited==50000&&f->syncs==200);
    VERIFY(f->slow==2&&f->stalls==2);
    for(U i=0;i<10000;++i)f->finish(quiet,now+=500);
    t=f->collect(now);
    VERIFY(t.count==FrameMetrics::capacity && t.slowCount==82 && t.slowTotal==41000);
    Counters activity{};
    activity.upload=20;activity.totalObjects=40;activity.readback=30;
    f->progress(activity,{2,3,17,4},20,19);
    activity.upload+=12;activity.totalObjects+=3;activity.readback+=6;
    f->progress(activity,{2,5,19,5},60,25);
    VERIFY(f->diff.upload==12&&f->diff.readback==6&&f->diff.objects==3);
    VERIFY(f->diff.offered==40&&f->diff.answers==6&&f->diff.prep.images==0&&
        f->diff.prep.buffers==2&&f->diff.prep.work==2&&f->diff.prep.overlap==1);
    f->detail.batch({300,340,0},Op::MakeTex,55,0,0);
    f->detail.batch({355,360,0},Op::Level,21,0,0);
    f->detail.batch({380,400,0},Op::Evict,26,0,0);
    f->detail.batch({410,415,0},Op::Present,11,0,0);
    VERIFY(f->detail.loading==76&&f->detail.evict==26);
    f->clear();
    VERIFY(!f->detail.loading&&!f->detail.evict);
    CooperativeStatus status{};
    VERIFY(!status.fresh(200,1000000));
    status.success=100;
    VERIFY(status.fresh(8099,1000000)&&!status.fresh(8100,1000000)&&!status.fresh(50,1000000));
    status.clear();VERIFY(!status.fresh(200,1000000));
    StateShadow sh;
    const Args arg{D3DRS_CULLMODE,D3DCULL_NONE};
    VERIFY(!sh.redundant(Op::State,arg)&&sh.redundant(Op::State,arg));
    sh.transition(Op::BeginState,S_OK);
    VERIFY(!sh.redundant(Op::State,arg)&&!sh.redundant(Op::State,arg));
    sh.transition(Op::EndState,S_OK);
    VERIFY(!sh.redundant(Op::State,arg)&&sh.redundant(Op::State,arg));
    VERIFY(!sh.redundant(Op::Apply,{5})&&!sh.redundant(Op::State,arg));
    VERIFY(!sh.redundant(Op::Stream,{0,22,4,16})&&sh.redundant(Op::Stream,{0,22,4,16}));
    VERIFY(!sh.redundant(Op::Indices,{45})&&!sh.redundant(Op::IndexedUP,{}));
    VERIFY(!sh.redundant(Op::Indices,{45})&&!sh.redundant(Op::Stream,{0,22,4,16}));
    VERIFY(!sh.redundant(Op::Decl,{7})&&!sh.redundant(Op::FVF,{42})&&!sh.redundant(Op::Decl,{7}));
    VERIFY(!sh.redundant(Op::Sampler,{256,1,2})&&!sh.redundant(Op::Sampler,{256,1,2}));
    VERIFY(!sh.redundant(Op::State,{D3DRS_POINTSIZE,1})&&!sh.redundant(Op::State,{D3DRS_POINTSIZE,1}));
    VERIFY(!sh.redundant(Op::Texture,{0,12})&&sh.redundant(Op::Texture,{0,12}));
    sh.transition(Op::Reset,D3DERR_DEVICELOST);
    VERIFY(!sh.redundant(Op::Texture,{0,12}));
    UploadPool pool;
    auto x=pool.take(112),y=pool.take(224);
    VERIFY(x.bytes&&y.bytes&&x.bytes.get()!=y.bytes.get());
    auto old=x.bytes.get();pool.recycle(std::move(x));
    auto z=pool.take(512);VERIFY(z.bytes.get()==old&&pool.hits==1);
    pool.recycle(pool.take(UploadPool::maxBytes+1));
    for(const auto& a:pool.buffers)VERIFY(a.capacity<=UploadPool::maxBytes);
    puts("PASS frame timing, slowest 1%, P99, 5s expiry, ring wrap, state invalidation and upload reuse");
}
struct Memory {Wide used=0,largest=0,priv=0;};
Memory memory(){
    Memory m{};
    MEMORY_BASIC_INFORMATION info{};
    for(uintptr_t it=0;VirtualQuery((void*)it,&info,sizeof(info))==sizeof(info);){
        if(info.State==MEM_FREE)m.largest=std::max(m.largest,Wide(info.RegionSize));
        else m.used+=info.RegionSize;
        uintptr_t next=uintptr_t(info.BaseAddress)+info.RegionSize;
        if(next<=it)break;
        it=next;
    }
    PROCESS_MEMORY_COUNTERS_EX p{};
    GetProcessMemoryInfo(GetCurrentProcess(),(PROCESS_MEMORY_COUNTERS*)&p,sizeof(p));m.priv=p.PrivateUsage;
    return m;
}
ComPtr<ID3DBlob> compile(const char* code,const char* type){
    ComPtr<ID3DBlob> blob,errors;
    auto hr=D3DCompile(code,strlen(code),"desk",nullptr,nullptr,"main",type,D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&blob,&errors);
    if(errors)fprintf(stderr,"%s",(char*)errors->GetBufferPointer());
    TRY(hr);return blob;
}
using Info=HRESULT (WINAPI*)(IDirect3DDevice9*,Counters*,UINT,DWORD*);
struct Bench {
    bool bridge;
    Info info;
    ComPtr<IDirect3D9> root;
    ComPtr<IDirect3DDevice9> dev;
    D3DPRESENT_PARAMETERS p{};
    HWND window;
    U bytes=0;
    long long increase=0;
    void start(IDirect3D9* f,HWND w,Info fn){
        bridge=fn!=nullptr;info=fn;
        VERIFY(f!=nullptr);
        root.Attach(f);window=w;
        p.Windowed=TRUE;p.SwapEffect=D3DSWAPEFFECT_DISCARD;p.hDeviceWindow=w;
        p.BackBufferWidth=320;p.BackBufferHeight=240;p.BackBufferCount=1;
        p.BackBufferFormat=D3DFMT_X8R8G8B8;p.PresentationInterval=D3DPRESENT_INTERVAL_IMMEDIATE;
        p.EnableAutoDepthStencil=TRUE;p.AutoDepthStencilFormat=D3DFMT_D24S8;
        TRY(root->CreateDevice(0,D3DDEVTYPE_HAL,w,D3DCREATE_HARDWARE_VERTEXPROCESSING|D3DCREATE_FPU_PRESERVE,&p,&dev));
        D3DCAPS9 caps{};TRY(dev->GetDeviceCaps(&caps));VERIFY(caps.MaxTextureWidth>=2048);
        D3DADAPTER_IDENTIFIER9 adapter{};TRY(root->GetAdapterIdentifier(0,0,&adapter));
        printf("%s x86=%lu adapter=%s\n",bridge?"bridge":"native",GetCurrentProcessId(),adapter.Description);
    }
    Counters sync(){
        Counters c{};
        if(info){
            DWORD pid=0;TRY(info(dev.Get(),&c,sizeof(c),&pid));VERIFY(pid!=GetCurrentProcessId()&&pid);
        }else TRY(dev->TestCooperativeLevel());
        return c;
    }
    void maps(){
        ComPtr<IDirect3DTexture9> img;
        TRY(dev->CreateTexture(18,10,0,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&img,nullptr));
        D3DSURFACE_DESC desc{};TRY(img->GetLevelDesc(1,&desc));VERIFY(desc.Width==9&&desc.Height==5);
        D3DLOCKED_RECT l{};
        TRY(img->LockRect(0,&l,nullptr,0));
        for(int r=0;r<10;r++)memset((Byte*)l.pBits+r*l.Pitch,r,18*4);
        TRY(img->UnlockRect(0));
        ComPtr<IDirect3DSurface9> level;TRY(img->GetSurfaceLevel(0,&level));
        ComPtr<IDirect3DTexture9> parent;TRY(level->GetContainer(IID_IDirect3DTexture9,(void**)parent.GetAddressOf()));
        VERIFY(parent.Get()==img.Get());
        RECT rect{3,3,12,7};TRY(level->LockRect(&l,&rect,0));
        VERIFY(*(Byte*)l.pBits==3);memset(l.pBits,0x51,36);TRY(level->UnlockRect());
        TRY(img->LockRect(0,&l,nullptr,D3DLOCK_READONLY));
        auto row=(Byte*)l.pBits+3*l.Pitch;VERIFY(row[11]==3&&row[12]==0x51&&row[47]==0x51&&row[48]==3);
        TRY(img->UnlockRect(0));
        // Source releases the level COM pointer while it is still writing the lightmap.
        TRY(level->LockRect(&l,nullptr,0));level.Reset();
        if(bridge)VERIFY(sync().mapped>0);
        memset(l.pBits,0x7a,18*4);
        TRY(img->GetSurfaceLevel(0,&level));TRY(level->UnlockRect());
        TRY(img->LockRect(0,&l,nullptr,D3DLOCK_READONLY));VERIFY(*(Byte*)l.pBits==0x7a);TRY(img->UnlockRect(0));
        if(bridge)VERIFY(sync().mapped==0);
        auto key=IID_IDirect3DTexture9;DWORD a=234,b=0,len=sizeof(a);
        TRY(img->SetPrivateData(key,&a,sizeof(a),0));TRY(img->GetPrivateData(key,&b,&len));VERIFY(a==b);
        TRY(img->FreePrivateData(key));
        ComPtr<IDirect3DCubeTexture9> cube;
        TRY(dev->CreateCubeTexture(32,1,0,D3DFMT_DXT5,D3DPOOL_SYSTEMMEM,&cube,nullptr));
        TRY(cube->LockRect(D3DCUBEMAP_FACE_NEGATIVE_Y,0,&l,nullptr,0));
        VERIFY(l.Pitch>=128);memset((Byte*)l.pBits+7*l.Pitch,0x97,128);
        TRY(cube->UnlockRect(D3DCUBEMAP_FACE_NEGATIVE_Y,0));
        TRY(cube->LockRect(D3DCUBEMAP_FACE_NEGATIVE_Y,0,&l,nullptr,D3DLOCK_READONLY));
        VERIFY(((Byte*)l.pBits)[7*l.Pitch+127]==0x97);
        TRY(cube->UnlockRect(D3DCUBEMAP_FACE_NEGATIVE_Y,0));
        ComPtr<IDirect3DVolumeTexture9> vol;
        TRY(dev->CreateVolumeTexture(16,16,4,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&vol,nullptr));
        D3DLOCKED_BOX box{};TRY(vol->LockBox(0,&box,nullptr,0));
        memset((Byte*)box.pBits+box.SlicePitch*3+box.RowPitch*12,0xb1,64);
        TRY(vol->UnlockBox(0));
        TRY(vol->LockBox(0,&box,nullptr,D3DLOCK_READONLY));
        VERIFY(((Byte*)box.pBits)[box.SlicePitch*3+box.RowPitch*12+63]==0xb1);
        TRY(vol->UnlockBox(0));
        ComPtr<IDirect3DVertexBuffer9> buf;
        TRY(dev->CreateVertexBuffer(1024,0,0,D3DPOOL_SYSTEMMEM,&buf,nullptr));
        void* dst=nullptr;TRY(buf->Lock(192,128,&dst,0));memset(dst,178,128);TRY(buf->Unlock());
        TRY(buf->Lock(0,0,&dst,D3DLOCK_READONLY));VERIFY(((Byte*)dst)[319]==178);TRY(buf->Unlock());
        ComPtr<IDirect3DStateBlock9> block;TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_CW));
        TRY(dev->CreateStateBlock(D3DSBT_ALL,&block));TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE));
        TRY(block->Apply());DWORD value=0;TRY(dev->GetRenderState(D3DRS_CULLMODE,&value));VERIFY(value==D3DCULL_CW);
        ComPtr<IDirect3DStateBlock9> saved;
        TRY(dev->BeginStateBlock());
        TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_CW));
        TRY(dev->EndStateBlock(&saved));
        TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_CCW));TRY(saved->Apply());
        TRY(dev->GetRenderState(D3DRS_CULLMODE,&value));VERIFY(value==D3DCULL_CW);
        TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_CCW));
        TRY(dev->GetRenderState(D3DRS_CULLMODE,&value));VERIFY(value==D3DCULL_CCW);
        printf("PASS partial/level, DXT5 cube, volume, buffer readback, state blocks\n");
    }
    void repeated(){
        auto prior=sync();
        for(U i=0;i<500;++i){
            TRY(dev->TestCooperativeLevel());
            TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE));
            TRY(dev->SetSamplerState(0,D3DSAMP_ADDRESSU,D3DTADDRESS_WRAP));
            TRY(dev->SetTexture(0,nullptr));
        }
        auto after=sync();
        if(bridge){
            auto n=after.calls-prior.calls;
            VERIFY(n<100);
            printf("PASS 2000 repeated calls plus stats -> %llu host commands, %llu batches\n",n,after.batches-prior.batches);
        }
        // Reacquire inactive and live level wrappers, including cache collisions.
        std::vector<ComPtr<IDirect3DTexture9>> images(80);
        std::vector<ComPtr<IDirect3DSurface9>> held(80);
        for(U i=0;i<images.size();i++){
            TRY(dev->CreateTexture(32,32,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&images[i],nullptr));
            TRY(images[i]->GetSurfaceLevel(0,&held[i]));
            if(i%2)held[i].Reset();
        }
        for(U i=0;i<images.size();i++){
            ComPtr<IDirect3DSurface9> again;TRY(images[i]->GetSurfaceLevel(0,&again));
            if(held[i])VERIFY(again.Get()==held[i].Get());
            held[i].Reset();images[i].Reset();
            D3DSURFACE_DESC desc{};TRY(again->GetDesc(&desc));VERIFY(desc.Width==32);
        }
        ComPtr<IDirect3DTexture9> tex;
        TRY(dev->CreateTexture(32,32,1,D3DUSAGE_RENDERTARGET,D3DFMT_A8R8G8B8,D3DPOOL_DEFAULT,&tex,nullptr));
        ComPtr<IDirect3DSurface9> orig,level;
        TRY(dev->GetRenderTarget(0,&orig));
        auto before=sync();
        for(U i=0;i<200;++i){
            TRY(tex->GetSurfaceLevel(0,&level));
            if(i==199)TRY(dev->SetRenderTarget(0,level.Get()));
            level.Reset();
        }
        auto done=sync();
        if(bridge)VERIFY(done.calls-before.calls<10);
        TRY(dev->GetRenderTarget(0,&level));
        ComPtr<IDirect3DTexture9> parent;
        TRY(level->GetContainer(IID_IDirect3DTexture9,(void**)parent.GetAddressOf()));
        VERIFY(parent.Get()==tex.Get());
        auto checkpoint=sync();
        for(int i=0;i<100;++i){
            ComPtr<IDirect3DSurface9> current;TRY(dev->GetRenderTarget(0,&current));
            VERIFY(current.Get()==level.Get());
        }
        if(bridge)VERIFY(sync().calls-checkpoint.calls<5);
        TRY(dev->SetRenderTarget(0,orig.Get()));
        ComPtr<IDirect3DSurface9> back;TRY(dev->GetRenderTarget(0,&back));VERIFY(back.Get()==orig.Get());
        puts("PASS bounded level leases, collisions, live handles and render-target parent");
    }
    std::vector<DWORD> draw(){
        auto vs=compile("float4 shift:register(c0);float4 main(float2 p:POSITION,float2 t:TEXCOORD0,out float2 u:TEXCOORD0):POSITION{u=t;return float4(p+shift.xy,0.4,1);}","vs_3_0");
        auto ps=compile("sampler2D pic:register(s0); float4 tint:register(c0);float4 main(float2 uv:TEXCOORD0):COLOR0{return tex2D(pic,uv)*tint;}","ps_3_0");
        ComPtr<IDirect3DVertexShader9> vert;ComPtr<IDirect3DPixelShader9> pix;
        TRY(dev->CreateVertexShader((DWORD*)vs->GetBufferPointer(),&vert));
        TRY(dev->CreatePixelShader((DWORD*)ps->GetBufferPointer(),&pix));
        auto readCode=[&](auto* shader,ID3DBlob* input){
            UINT n=0;
            TRY(shader->GetFunction(nullptr,&n));
            VERIFY(n==input->GetBufferSize()&&n>0);
            std::vector<Byte> code(n+16,0xa5);
            if(bridge){
                UINT shortSize=n-1;
                VERIFY(shader->GetFunction(code.data(),&shortSize)==D3DERR_MOREDATA&&shortSize==n);
                VERIFY(std::all_of(code.begin(),code.end(),[](Byte b){return b==0xa5;}));
            }
            for(UINT limit:{n,n+16}){
                TRY(shader->GetFunction(code.data(),&limit));
                VERIFY(limit==n&&!memcmp(code.data(),input->GetBufferPointer(),n));
                VERIFY(std::all_of(code.begin()+n,code.end(),[](Byte b){return b==0xa5;}));
            }
        };
        readCode(vert.Get(),vs.Get());
        readCode(pix.Get(),ps.Get());
        ComPtr<IDirect3DVertexDeclaration9> layout;
        D3DVERTEXELEMENT9 elems[]={{0,0,D3DDECLTYPE_FLOAT2,0,D3DDECLUSAGE_POSITION,0},
            {0,8,D3DDECLTYPE_FLOAT2,0,D3DDECLUSAGE_TEXCOORD,0},D3DDECL_END()};
        TRY(dev->CreateVertexDeclaration(elems,&layout));
        UINT cnt=0;TRY(layout->GetDeclaration(nullptr,&cnt));VERIFY(cnt==3);
        D3DVERTEXELEMENT9 layoutCopy[4]{};
        if(bridge){
            UINT shortSize=2;
            VERIFY(layout->GetDeclaration(layoutCopy,&shortSize)==D3DERR_MOREDATA&&shortSize==cnt);
        }
        layoutCopy[3].Offset=0x1234;
        UINT capacity=_countof(layoutCopy);
        TRY(layout->GetDeclaration(layoutCopy,&capacity));
        VERIFY(capacity==cnt&&!memcmp(layoutCopy,elems,sizeof(elems))&&layoutCopy[3].Offset==0x1234);
        puts("PASS exact shader bytecode and declaration lengths");
        ComPtr<IDirect3DTexture9> tex;
        TRY(dev->CreateTexture(32,32,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&tex,nullptr));
        D3DLOCKED_RECT lock{};
        TRY(tex->LockRect(0,&lock,nullptr,0));
        for(int y=0;y<32;y++)for(int x=0;x<32;x++)
            ((DWORD*)((Byte*)lock.pBits+y*lock.Pitch))[x]=D3DCOLOR_XRGB(x*7,y*7,0xba);
        TRY(tex->UnlockRect(0));
        ComPtr<IDirect3DVertexBuffer9> vb;ComPtr<IDirect3DIndexBuffer9> ib;
        float points[]={-.82f,.90f,0,0,.84f,.82f,1,0,.85f,-.8f,1,1,-.75f,-.9f,0,1};
        WORD inds[]={0,1,2,2,3,0};
        TRY(dev->CreateVertexBuffer(sizeof(points),D3DUSAGE_DYNAMIC|D3DUSAGE_WRITEONLY,0,D3DPOOL_DEFAULT,&vb,nullptr));
        TRY(dev->CreateIndexBuffer(sizeof(inds),D3DUSAGE_DYNAMIC|D3DUSAGE_WRITEONLY,D3DFMT_INDEX16,D3DPOOL_DEFAULT,&ib,nullptr));
        void *v=nullptr,*i=nullptr;TRY(vb->Lock(0,0,&v,D3DLOCK_DISCARD));TRY(ib->Lock(0,0,&i,D3DLOCK_DISCARD));
        memcpy(v,points,sizeof(points));memcpy(i,inds,sizeof(inds));TRY(vb->Unlock());TRY(ib->Unlock());
        TRY(dev->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE));
        TRY(dev->SetVertexDeclaration(layout.Get()));TRY(dev->SetVertexShader(vert.Get()));TRY(dev->SetPixelShader(pix.Get()));
        TRY(dev->SetStreamSource(0,vb.Get(),0,16));TRY(dev->SetIndices(ib.Get()));TRY(dev->SetTexture(0,tex.Get()));
        ComPtr<IDirect3DBaseTexture9> same;TRY(dev->GetTexture(0,&same));VERIFY(same.Get()==tex.Get());
        ComPtr<IDirect3DSurface9> back,rt,read;
        TRY(dev->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&back));TRY(dev->GetRenderTarget(0,&rt));VERIFY(back.Get()==rt.Get());
        D3DSURFACE_DESC desc{};TRY(back->GetDesc(&desc));
        TRY(dev->CreateOffscreenPlainSurface(desc.Width,desc.Height,desc.Format,D3DPOOL_SYSTEMMEM,&read,nullptr));
        float tint[4]={1,.8f,.9f,1},shift[4]={.02f,-.04f,0,0};
        TRY(dev->SetVertexShaderConstantF(0,shift,1));TRY(dev->SetPixelShaderConstantF(0,tint,1));
        ComPtr<IDirect3DQuery9> q;TRY(dev->CreateQuery(D3DQUERYTYPE_EVENT,&q));
        ComPtr<IDirect3DQuery9> samples[8];
        for(auto& sample:samples)TRY(dev->CreateQuery(D3DQUERYTYPE_OCCLUSION,&sample));
        std::vector<DWORD> pixels(desc.Width*desc.Height);
        for(U tick=0;tick<5;tick++){
            TRY(dev->Clear(0,nullptr,D3DCLEAR_TARGET|D3DCLEAR_ZBUFFER,0xff081023,1,0));
            TRY(dev->BeginScene());
            for(U j=0;j<8;++j){
                TRY(samples[j]->Issue(D3DISSUE_BEGIN));
                if((j+tick)&1)TRY(dev->DrawIndexedPrimitive(D3DPT_TRIANGLELIST,0,0,4,0,2));
                TRY(samples[j]->Issue(D3DISSUE_END));
            }
            for(int k=0;k<124;k++)TRY(dev->DrawIndexedPrimitive(D3DPT_TRIANGLELIST,0,0,4,0,2));
            TRY(dev->EndScene());
            TRY(q->Issue(D3DISSUE_END));BOOL ok=FALSE;
            for(int k=0;k<1000;k++){
                auto hr=q->GetData(&ok,sizeof(ok),D3DGETDATA_FLUSH);TRY(hr);if(hr==S_OK&&ok)break;
                if(k%8==0)Sleep(1);
            }
            VERIFY(ok);
            for(U j=0;j<7;++j){
                DWORD count=UINT_MAX;
                auto hr=samples[j]->GetData(&count,sizeof(count),j==5?D3DGETDATA_FLUSH:0);
                if(hr==S_FALSE)hr=samples[j]->GetData(&count,sizeof(count),D3DGETDATA_FLUSH);
                VERIFY(hr==S_OK&&count!=UINT_MAX&&((count!=0)==bool((j+tick)&1)));
                if(j==1){
                    // Replace an unread (possibly coalesced) result with an empty query.
                    TRY(samples[7]->Issue(D3DISSUE_BEGIN));TRY(samples[7]->Issue(D3DISSUE_END));
                }
            }
            DWORD empty=UINT_MAX;
            HRESULT ready=samples[7]->GetData(&empty,sizeof(empty),0);
            for(int j=0;j<150&&ready==S_FALSE;++j){
                ready=samples[7]->GetData(&empty,sizeof(empty),D3DGETDATA_FLUSH);
                if(ready==S_FALSE)Sleep(1);
            }
            VERIFY(ready==S_OK&&empty==0);
            if(!tick){
                TRY(dev->GetRenderTargetData(rt.Get(),read.Get()));
                TRY(read->LockRect(&lock,nullptr,D3DLOCK_READONLY));
                for(U y=0;y<desc.Height;y++)memcpy(pixels.data()+y*desc.Width,(Byte*)lock.pBits+y*lock.Pitch,desc.Width*4);
                TRY(read->UnlockRect());
            }
            TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
        }
        TRY(dev->SetTexture(0,nullptr));TRY(dev->SetVertexShader(nullptr));TRY(dev->SetPixelShader(nullptr));
        TRY(dev->SetStreamSource(0,nullptr,0,0));TRY(dev->SetIndices(nullptr));
        auto distinct=std::set<DWORD>(pixels.begin(),pixels.end()).size();
        printf("render %ux%u colors=%zu\n",desc.Width,desc.Height,distinct);VERIFY(distinct>900);return pixels;
    }
    void parents(){
        for(int order=0;order<3;++order){
            ComPtr<IDirect3DSurface9> one,two,three;
            ComPtr<IDirect3DSwapChain9> chain,actual;
            if(order==0)TRY(dev->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&one));
            if(order==1)TRY(dev->GetRenderTarget(0,&one));
            if(order==2){
                TRY(dev->GetSwapChain(0,&chain));
                TRY(chain->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&one));
            }
            TRY(one->GetContainer(IID_IDirect3DSwapChain9,reinterpret_cast<void**>(actual.GetAddressOf())));
            if(!chain)TRY(dev->GetSwapChain(0,&chain));
            VERIFY(chain.Get()==actual.Get());
            ComPtr<IUnknown> rootOfSurface,rootOfChain;
            TRY(one->GetContainer(IID_IUnknown,reinterpret_cast<void**>(rootOfSurface.GetAddressOf())));
            TRY(chain.As(&rootOfChain));
            VERIFY(rootOfSurface.Get()==rootOfChain.Get());
            rootOfSurface.Reset();rootOfChain.Reset();
            TRY(dev->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&two));
            TRY(chain->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&three));
            VERIFY(one.Get()==two.Get()&&two.Get()==three.Get());
            auto saved=chain.Get();actual.Reset();chain.Reset();
            TRY(two->GetContainer(IID_IDirect3DSwapChain9,reinterpret_cast<void**>(actual.GetAddressOf())));
            VERIFY(saved==actual.Get());
        }
        if(bridge)VERIFY(sync().live==0);
        ComPtr<IDirect3DSurface9> plain;
        TRY(dev->CreateRenderTarget(64,64,D3DFMT_X8R8G8B8,D3DMULTISAMPLE_NONE,0,FALSE,&plain,nullptr));
        ComPtr<IDirect3DDevice9> device;
        TRY(plain->GetContainer(IID_IDirect3DDevice9,reinterpret_cast<void**>(device.GetAddressOf())));
        VERIFY(device.Get()==dev.Get());
        puts("PASS back buffer parent via device, render target and swap chain");
    }
    void resetCheck(){
        auto in=p;
        in.BackBufferWidth=352;in.BackBufferHeight=256;
        TRY(dev->Reset(&in));
        ComPtr<IDirect3DSwapChain9> swap;
        TRY(dev->GetSwapChain(0,&swap));
        D3DPRESENT_PARAMETERS mode{};
        TRY(swap->GetPresentParameters(&mode));
        VERIFY(mode.hDeviceWindow==window&&mode.BackBufferWidth==352&&mode.BackBufferHeight==256&&
            mode.BackBufferCount&&mode.BackBufferFormat!=D3DFMT_UNKNOWN);
        ComPtr<IDirect3DSurface9> back;
        TRY(swap->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&back));
        D3DSURFACE_DESC desc{};
        TRY(back->GetDesc(&desc));
        VERIFY(mode.BackBufferWidth==desc.Width&&mode.BackBufferHeight==desc.Height&&mode.BackBufferFormat==desc.Format);
        back.Reset();swap.Reset();
        parents();
        for(int i=0;i<3;++i){
            TRY(dev->Clear(0,nullptr,D3DCLEAR_TARGET,0xff003040,1.f,0));
            TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
        }
        printf("PASS Reset returned=%ux%u active=%ux%u count=%u\n",
            in.BackBufferWidth,in.BackBufferHeight,mode.BackBufferWidth,mode.BackBufferHeight,mode.BackBufferCount);
    }
    void stress(){
        std::vector<ComPtr<IDirect3DTexture9>> batch(16);
        auto before=memory();
        for(UINT k=0;k<batch.size();++k){
            TRY(dev->CreateTexture(2048,2048,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&batch[k],nullptr));
            D3DLOCKED_RECT rect{};
            TRY(batch[k]->LockRect(0,&rect,nullptr,0));
            for(UINT y=0;y<2048;y++)memset((Byte*)rect.pBits+y*rect.Pitch,k+1,8192);
            TRY(batch[k]->UnlockRect(0));
        }
        auto c=sync();auto after=memory();
        for(UINT k=0;k<batch.size();++k){
            RECT edge{2047,2047,2048,2048};D3DLOCKED_RECT rect{};
            TRY(batch[k]->LockRect(0,&rect,&edge,D3DLOCK_READONLY));VERIFY(*(Byte*)rect.pBits==k+1);
            TRY(batch[k]->UnlockRect(0));
        }
        increase=static_cast<long long>(after.used)-before.used;
        printf("texture load=256 MiB client VA delta=%.2f MiB private delta=%.2f MiB largest free=%.1f MiB live=%u peakViews=%.1f MiB\n",
            increase/1048576.,(double(after.priv)-double(before.priv))/1048576.,after.largest/1048576.,c.live,c.peakView/1048576.);
        if(info)VERIFY(c.live==batch.size()&&c.mapped==0&&c.peakView<=16*1048576&&increase<64*1048576);
    }
    void large(){
        MEMORYSTATUSEX m{sizeof(m)};VERIFY(GlobalMemoryStatusEx(&m));
        if(m.ullAvailPhys<(Wide(12)<<30)||m.ullAvailPageFile<(Wide(12)<<30)){puts("SKIP large, insufficient free memory");return;}
        std::vector<ComPtr<IDirect3DTexture9>> textures(260);
        auto before=memory();
        for(U i=0;i<textures.size();i++){
            TRY(dev->CreateTexture(2048,2048,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&textures[i],nullptr));
            D3DLOCKED_RECT row{};TRY(textures[i]->LockRect(0,&row,nullptr,0));
            for(int y=0;y<2048;y++)memset((Byte*)row.pBits+y*row.Pitch,(i+y)%251,8192);
            TRY(textures[i]->UnlockRect(0));
        }
        auto stats=sync();
        auto after=memory();
        for(U i=0;i<textures.size();i++){
            RECT border{2047,2047,2048,2048};D3DLOCKED_RECT row{};
            TRY(textures[i]->LockRect(0,&row,&border,D3DLOCK_READONLY));
            VERIFY(*(Byte*)row.pBits==(i+2047)%251);
            TRY(textures[i]->UnlockRect(0));
        }
        printf("PASS x64 %u simultaneous system textures, payload=%u MiB, x86 VA growth=%.2f MiB, max open view=%.2f MiB\n",
               stats.live,stats.live*16,(double(after.used)-double(before.used))/1048576.,stats.peakView/1048576.);
        VERIFY(stats.live==260&&stats.mapped==0&&after.used<before.used+64*1048576);
    }
    void close(){
        auto c=sync();
        if(bridge){
            printf("host frames=%llu draws=%llu calls=%llu batches=%llu live=%u errors=%llu\n",
                c.presents,c.draws,c.calls,c.batches,c.live,c.failed);
            VERIFY(c.live==0&&c.failed==0&&c.mapped==0&&c.draws>=640&&c.presents>=5);
        }
        VERIFY(dev.Reset()==0);root.Reset();
    }
};
#include "../Tests/ReplayProbe.h"
#include "../Tests/ProgramIdentity.h"
#include "../Tests/RedrawProbe.h"
#include "../Tests/FirstWrites.h"
static void testAfterRelease(Bench& b){
    using Image=ComPtr<IDirect3DTexture9>;
    for(auto round=0u;round<10;++round){
        const UINT total=round==0?10:round==1?100:round==2?420:342;
        std::vector<Image> batch(total);
        for(U i=0;i<total;++i){
            TRY(b.dev->CreateTexture(256,256,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&batch[i],nullptr));
            D3DLOCKED_RECT r{};
            TRY(batch[i]->LockRect(0,&r,nullptr,0));
            for(int row=0;row<256;++row)memset((Byte*)r.pBits+row*r.Pitch,(i+row+round)%251,1024);
            TRY(batch[i]->UnlockRect(0));
        }
        TRY(b.dev->SetTexture(0,batch[total/2].Get()));
        auto point=b.sync();
        VERIFY(point.live==total&&point.mapped==0&&!point.failed);
        TRY(b.dev->EvictManagedResources());
        auto before=ticks();
        for(auto& item:batch)item.Reset();
        Image extra;
        TRY(b.dev->CreateTexture(128,128,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&extra,nullptr));
        auto after=ticks();
        ComPtr<IDirect3DBaseTexture9> current;
        TRY(b.dev->GetTexture(0,&current));
        VERIFY(current!=nullptr);
        Image same;
        TRY(current.As(&same));
        TRY(b.dev->SetTexture(0,nullptr));
        D3DLOCKED_RECT r{};
        TRY(same->LockRect(0,&r,nullptr,D3DLOCK_READONLY));
        VERIFY(((Byte*)r.pBits)[19*r.Pitch+49]==(total/2+19+round)%251);
        TRY(same->UnlockRect(0));
        current.Reset();same.Reset();extra.Reset();
        if(round%4==0)b.resetCheck();
        if(round%4==1)TRY(b.dev->EvictManagedResources());
        if(round%4==2)(void)b.dev->GetAvailableTextureMem();
        for(U j=0;j<6;++j){
            TRY(b.dev->Clear(0,nullptr,D3DCLEAR_TARGET,0xff003344,1,0));
            TRY(b.dev->Present(nullptr,nullptr,nullptr,nullptr));
        }
        auto end=b.sync();
        VERIFY(!end.live&&!end.mapped&&!end.failed);
        printf("DRAIN n=%u mode=%u first=%.3f window=%.3f\n",total,round%4,(after-before)*1000.0/tickRate(),(ticks()-before)*1000.0/tickRate());
    }
}
int wmain(int argc,wchar_t** argv){
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    setvbuf(stdout,nullptr,_IONBF,0);
    try{
        auto lib=LoadLibraryExW((folder()+L"\\dxvk_d3d9.dll").c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        VERIFY(lib);
        auto factory=(decltype(&Direct3DCreate9))(void*)GetProcAddress(lib,"Direct3DCreate9");
        auto info=(Info)(void*)GetProcAddress(lib,"DeskMetrics");
        VERIFY(factory&&info);
        if(argc>1&&!wcscmp(argv[1],L"--expect-closed")){
            VERIFY(!factory(D3D_SDK_VERSION));printf("PASS guarded entry\n");FreeLibrary(lib);return 0;
        }
        HWND w=CreateWindowW(L"STATIC",L"L4D2 Desk test",WS_POPUP,0,0,320,240,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
        VERIFY(w);
        if(argc>1&&!wcscmp(argv[1],L"--drain-test")){
            Bench trial{};trial.start(factory(D3D_SDK_VERSION),w,info);
            testAfterRelease(trial);
            trial.draw();trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        if(argc>1&&!wcscmp(argv[1],L"--initial-test")){
            Bench trial{};trial.start(factory(D3D_SDK_VERSION),w,info);
            firstWrites(trial,option(L"-desk-warmup")&&!option(L"-desk-vulkan")&&!option(L"-desk-hd"));
            trial.draw();trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        if(argc>1&&!wcscmp(argv[1],L"--redraw-test")){
            Bench trial{};
            trial.start(factory(D3D_SDK_VERSION),w,info);
            testRedraw(trial);
            trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        if(argc>1&&!wcscmp(argv[1],L"--history-test")){
            Bench trial{};trial.start(factory(D3D_SDK_VERSION),w,info);
            testMapLifetime(trial);
            testProgramIdentity(trial,true);testProgramIdentity(trial);
            trial.draw();trial.resetCheck();trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        if(argc>1&&!wcscmp(argv[1],L"--warmup-test")){
            Bench trial{};
            trial.start(factory(D3D_SDK_VERSION),w,info);
            testProgramIdentity(trial);
            testWarmup(trial);
            trial.draw();trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        if(argc>1&&!wcscmp(argv[1],L"--replay-test")){
            Bench trial{};
            trial.start(factory(D3D_SDK_VERSION),w,info);
            replayCheck(trial);
            testViews(trial);testLevelTail(trial);testLoadBursts(trial);
            trial.resetCheck();trial.close();
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        const bool lanes=argc>1&&!wcscmp(argv[1],L"--lanes-test");
        if(lanes||(argc>1&&!wcscmp(argv[1],L"--channel-test"))){
            // Keep two real devices and a back-buffer reference alive during
            // cancellation. A parent-process-only shutdown would leak the first
            // device, a process-wide shutdown would also kill the second one.
            auto device=std::make_unique<Channel>();
            VERIFY(device->start());
            Options requested{};
            requested.window=hwndId(w);requested.windowed=TRUE;
            requested.swap=D3DSWAPEFFECT_DISCARD;requested.interval=D3DPRESENT_INTERVAL_IMMEDIATE;
            TRY(device->ask(Op::Init,{0,D3DDEVTYPE_HAL,D3DCREATE_HARDWARE_VERTEXPROCESSING,hwndId(w)},&requested,sizeof(requested)));
            const auto active=device->reply().value<DeviceModes>().active;
            VERIFY(active.w&&active.h&&active.count&&active.format!=D3DFMT_UNKNOWN&&active.window==hwndId(w));
            TRY(device->ask(Op::Back,{0,0,D3DBACKBUFFER_TYPE_MONO}));
            const auto back=device->reply().obj;
            VERIFY(back.id&&back.implicitChain&&back.surface.Width==active.w&&back.surface.Height==active.h&&U(back.surface.Format)==active.format);
            if(lanes){
                orderCheck(*device,back);
                device.reset();DestroyWindow(w);FreeLibrary(lib);return 0;
            }
            Bench peer{};
            peer.start(factory(D3D_SDK_VERSION),w,info);
            Counters before{};DWORD peerPid=0;
            TRY(info(peer.dev.Get(),&before,sizeof(before),&peerPid));
            VERIFY(peerPid&&device->pid()!=peerPid);
            Handle child(OpenProcess(SYNCHRONIZE|PROCESS_QUERY_LIMITED_INFORMATION,FALSE,device->pid()));
            VERIFY(child.h&&WaitForSingleObject(child,0)==WAIT_TIMEOUT);
            VERIFY(device->timeoutProbe()); // No request is pending. The answer cannot arrive.
            DWORD code=0;
            VERIFY(GetExitCodeProcess(child,&code)&&code==0);
            VERIFY(device->ask(Op::Test)==D3DERR_DEVICELOST);
            device.reset();
            VERIFY(WaitForSingleObject(child,0)==WAIT_OBJECT_0);
            TRY(peer.dev->Clear(0,nullptr,D3DCLEAR_TARGET,0xff003040,1.f,0));
            TRY(peer.dev->Present(nullptr,nullptr,nullptr,nullptr));
            const auto after=peer.sync();
            VERIFY(after.presents==before.presents+1&&!after.failed&&!after.live);
            VERIFY(peer.dev.Reset()==0);peer.root.Reset();
            puts("PASS timed out channel closed only its host while the client stayed alive");
            puts("PASS independent peer rendered after cancellation with a live back buffer");
            DestroyWindow(w);FreeLibrary(lib);return 0;
        }
        localChecks();
        Bench native{},bridge{};
        native.start(Direct3DCreate9(D3D_SDK_VERSION),w,nullptr);native.maps();native.repeated();auto a=native.draw();
        native.resetCheck();native.stress();native.close();
        bridge.start(factory(D3D_SDK_VERSION),w,info);
        if(argc>1&&!wcscmp(argv[1],L"--stream-test"))testDemand(bridge.dev.Get());
        if(argc>1&&!wcscmp(argv[1],L"--burst-test"))testBurst(bridge.dev.Get());
        if(argc>1&&!wcscmp(argv[1],L"--group-test"))testBurst(bridge.dev.Get(),true);
        bridge.maps();bridge.repeated();auto b=bridge.draw();
        bridge.resetCheck();bridge.stress();if(argc>1&&!wcscmp(argv[1],L"--large"))bridge.large();bridge.close();
        bool vk=false;
        for(int i=1;i<argc;++i)vk|=_wcsicmp(argv[i],L"-desk-vulkan")==0;
        size_t diff=0;VERIFY(a.size()==b.size());
        for(size_t i=0;i<a.size();++i)diff+=((a[i]^b[i])&0xffffff)!=0;
        printf("RGB different=%zu/%zu native minus bridge VA growth=%.2f MiB\n",diff,a.size(),(native.increase-bridge.increase)/1048576.);
        if(vk){
            // Cross-API interpolation/rounding differences are expected. Reject
            // broad colour shifts, missing geometry and visibly damaged output.
            Wide error=0,visible=0;
            for(size_t i=0;i<a.size();++i){
                U worst=0;
                for(U shift=0;shift<24;shift+=8){
                    int delta=int((a[i]>>shift)&255)-int((b[i]>>shift)&255);
                    U change=U(abs(delta));error+=change;worst=std::max(worst,change);
                }
                if(worst>3)++visible;
            }
            printf("Vulkan badPixels=%llu meanRGB=%.4f\n",visible,double(error)/(3*a.size()));
            VERIFY(visible*200<=a.size()&&error<=a.size()*3);
            puts("PASS Vulkan comparison");
        }else VERIFY(diff==0);
        DestroyWindow(w);FreeLibrary(lib);
        puts("PASS renderer");return 0;
    }catch(...){return 1;}
}
