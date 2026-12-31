// Opt-in synthetic comparison. One tile per draw, changing bindings and constants.
// Time recording through a synchronous read, separately from presentation.
// Only the public device API and the existing DeskMetrics ABI are used, so the
// exact same executable can exercise a previous pair of bridge binaries.
#pragma once

// Drive the transport directly. Force the hand-off points rather than relying
// on a slow driver or a particular scheduling interleaving to expose errors.
inline void orderCheck(Channel& c,const Meta& back){
    const auto& desc=back.surface;
    TRY(c.ask(Op::MakeRT,{desc.Width,desc.Height,desc.Format,D3DMULTISAMPLE_NONE,0,0}));
    auto id=c.reply().obj.id;VERIFY(id&&id!=back.id);
    TRY(c.ask(Op::GetRT,{0}));VERIFY(c.primary()==back.id);
    TRY(c.post(Op::State,{D3DRS_CULLMODE,D3DCULL_NONE}));VERIFY(c.sendProbe());
    TRY(c.post(Op::RT,{0,id}));VERIFY(!c.primary());
    VERIFY(c.takeProbe());VERIFY(!c.primary()); // Old answer cannot undo invalidation.
    TRY(c.ask(Op::GetRT,{0}));VERIFY(c.primary()==id&&c.reply().obj.id==id);
    TRY(c.post(Op::RT,{0,back.id}));VERIFY(c.sendProbe());
    TRY(c.post(Op::Release,{id}));
    TRY(c.ask(Op::GetRT,{0}));VERIFY(c.primary()==back.id&&c.reply().obj.id==back.id);

    for(U i=0;i<80;++i){
        U a=(i&1)?D3DCULL_NONE:D3DCULL_CW;
        TRY(c.post(Op::State,{D3DRS_CULLMODE,a}));
        VERIFY(c.sendProbe());
        TRY(c.post(Op::State,{D3DRS_CULLMODE,D3DCULL_CCW}));
        VERIFY(c.takeProbe());
        VERIFY(c.sendProbe()); // second lane, first lane is now writable again
        DWORD got=0;TRY(c.read(Op::GetState,{D3DRS_CULLMODE},&got));
        VERIFY(got==D3DCULL_CCW);
    }
    // A missing wire ID fails in the host lookup before reaching the API.
    // A later good reply must not hide that error from the state shadow.
    TRY(c.post(Op::Texture,{0,id}));
    TRY(c.post(Op::State,{D3DRS_CULLMODE,D3DCULL_CW}));VERIFY(c.sendProbe());
    DWORD got=0;TRY(c.read(Op::GetState,{D3DRS_CULLMODE},&got));VERIFY(got==D3DCULL_CW);
    U skipped=c.timing.skipped;
    TRY(c.post(Op::State,{D3DRS_CULLMODE,D3DCULL_CW}));VERIFY(c.timing.skipped==skipped);
    TRY(c.post(Op::State,{D3DRS_CULLMODE,D3DCULL_CW}));VERIFY(c.timing.skipped==skipped+1);
    TRY(c.post(Op::Release,{back.id}));VERIFY(c.sendProbe());
    Counters final{};TRY(c.read(Op::Stats,{},&final));
    VERIFY(final.failed==1&&final.live==0&&final.mapped==0);
    puts("PASS alternating lanes, target invalidation, ordered reads, stale ID and error recovery");
}
inline void replayCheck(Bench& bench){
    auto d=bench.dev.Get();
    const U cols=40,rows=30,tiles=cols*rows,n=16;
    const U size=batchBytes-sizeof(Packet); // one full legal upload, never split
    auto vs=compile("float4 shift:register(c0);float4 main(float2 p:POSITION):POSITION{return float4(p+shift.xy,0.4,1);}","vs_3_0");
    auto ps=compile("sampler2D pic:register(s0);float4 tint:register(c0);float4 main():COLOR0{return tex2D(pic,float2(.5,.5))*tint;}","ps_3_0");
    ComPtr<IDirect3DVertexShader9> vert;ComPtr<IDirect3DPixelShader9> pix;
    TRY(d->CreateVertexShader((DWORD*)vs->GetBufferPointer(),&vert));
    TRY(d->CreatePixelShader((DWORD*)ps->GetBufferPointer(),&pix));
    ComPtr<IDirect3DVertexDeclaration9> layout;
    const D3DVERTEXELEMENT9 elems[]={{0,0,D3DDECLTYPE_FLOAT2,0,D3DDECLUSAGE_POSITION,0},D3DDECL_END()};
    TRY(d->CreateVertexDeclaration(elems,&layout));
    ComPtr<IDirect3DVertexBuffer9> vb;ComPtr<IDirect3DIndexBuffer9> ib;
    TRY(d->CreateVertexBuffer(size,D3DUSAGE_DYNAMIC|D3DUSAGE_WRITEONLY,0,D3DPOOL_DEFAULT,&vb,nullptr));
    WORD indices[]={0,1,2,2,3,0};
    TRY(d->CreateIndexBuffer(sizeof(indices),D3DUSAGE_WRITEONLY,D3DFMT_INDEX16,D3DPOOL_MANAGED,&ib,nullptr));
    void* ip=nullptr;
    TRY(ib->Lock(0,0,&ip,0));memcpy(ip,indices,sizeof(indices));TRY(ib->Unlock());
    auto pattern=[](U k){return D3DCOLOR_XRGB(11*k+35,244-7*k,16*k+15);};
    ComPtr<IDirect3DTexture9> tex[n];
    for(U k=0;k<n;k++){
        TRY(d->CreateTexture(1,1,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&tex[k],nullptr));
        D3DLOCKED_RECT r{};TRY(tex[k]->LockRect(0,&r,nullptr,0));
        *static_cast<DWORD*>(r.pBits)=pattern(k);TRY(tex[k]->UnlockRect(0));
    }
    ComPtr<IDirect3DSurface9> rt,read;
    TRY(d->GetRenderTarget(0,&rt));
    TRY(d->CreateOffscreenPlainSurface(320,240,D3DFMT_X8R8G8B8,D3DPOOL_SYSTEMMEM,&read,nullptr));
    TRY(d->SetVertexDeclaration(layout.Get()));TRY(d->SetVertexShader(vert.Get()));TRY(d->SetPixelShader(pix.Get()));
    TRY(d->SetIndices(ib.Get()));TRY(d->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE));
    TRY(d->SetRenderState(D3DRS_ZENABLE,D3DZB_FALSE));
    const float xy[]={0,0,2.f/cols,0,2.f/cols,-2.f/rows,0,-2.f/rows};
    auto fill=[&](){
        void* p=nullptr;TRY(vb->Lock(0,0,&p,D3DLOCK_DISCARD));
        memset(p,0,size);
        for(U k=0;k<n;++k)memcpy(static_cast<Byte*>(p)+size-(k+1)*sizeof(xy),xy,sizeof(xy));
        TRY(vb->Unlock());
    };
    fill();
    const auto before=bench.sync();
    const U warm=24,measured=180;
    for(U count:{48u,tiles}){
        std::vector<Wide> costs;
        costs.reserve(measured);
        for(U f=0;f<warm+measured;++f){
            auto start=ticks();
            TRY(d->Clear(0,nullptr,D3DCLEAR_TARGET,0xff000000,1,0));TRY(d->BeginScene());
            for(U i=0;i<count;i++){
                // Force a lane drain while another batch can still be in flight.
                if(f==1&&i==tiles/2)fill();
                U k=(i*7+f*3)%n;
                float shift[]={-1.f+2.f*(i%cols)/cols,1.f-2.f*(i/cols)/rows,0,0};
                float tint[]={1,1,1,float(i&1)};
                TRY(d->SetTexture(0,tex[k].Get()));
                TRY(d->SetSamplerState(0,D3DSAMP_ADDRESSU,(i&1)?D3DTADDRESS_WRAP:D3DTADDRESS_CLAMP));
                TRY(d->SetSamplerState(0,D3DSAMP_ADDRESSV,(i&1)?D3DTADDRESS_CLAMP:D3DTADDRESS_WRAP));
                TRY(d->SetRenderState(D3DRS_ZWRITEENABLE,(i&1)));
                TRY(d->SetVertexShaderConstantF(0,shift,1));TRY(d->SetPixelShaderConstantF(0,tint,1));
                TRY(d->SetStreamSource(0,vb.Get(),size-(k+1)*sizeof(xy),2*sizeof(float)));
                TRY(d->DrawIndexedPrimitive(D3DPT_TRIANGLELIST,0,0,4,0,2));
            }
            TRY(d->EndScene());
            DWORD z=0;TRY(d->GetRenderState(D3DRS_ZWRITEENABLE,&z));VERIFY(z==1);
            if(f>=warm)costs.push_back(ticks()-start);
            if(f==1||f==warm+measured-1){
                TRY(d->GetRenderTargetData(rt.Get(),read.Get()));
                D3DLOCKED_RECT r{};TRY(read->LockRect(&r,nullptr,D3DLOCK_READONLY));
                U badPixels=0;
                for(U i=0;i<tiles;i++){
                    auto row=reinterpret_cast<const DWORD*>(static_cast<Byte*>(r.pBits)+(8*(i/cols)+4)*r.Pitch);
                    auto expected=i<count?pattern((i*7+f*3)%n):0;
                    if((row[8*(i%cols)+4]^expected)&0xffffff)++badPixels;
                }
                TRY(read->UnlockRect());
                VERIFY(!badPixels);
            }
            TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        }
        std::sort(costs.begin(),costs.end());
        auto us=[&](U percent){return double(costs[(measured*percent+99)/100-1])*1.e6/tickRate();};
        printf("replay draws=%u samples=%u p50us=%.3f p95us=%.3f p99us=%.3f maxus=%.3f\n",
               count,measured,us(50),us(95),us(99),us(100));
    }
    auto after=bench.sync();
    VERIFY(after.draws-before.draws==(warm+measured)*(48+tiles)&&after.presents-before.presents==2*(warm+measured)&&!after.failed);
    TRY(d->SetTexture(0,nullptr));TRY(d->SetVertexShader(nullptr));TRY(d->SetPixelShader(nullptr));
    TRY(d->SetStreamSource(0,nullptr,0,0));TRY(d->SetIndices(nullptr));
    puts("PASS replay tiles, getters, draw counts and maximum upload");
}

// Exercise disjoint views, offset-zero reuse under a live second view,
// reverse-order releases, a growing mapping and two independent flush paths.
void testViews(Bench& b){
    auto* d=b.dev.Get();
    ComPtr<IDirect3DTexture9> a,other;
    TRY(d->CreateTexture(1024,768,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&a,nullptr));
    TRY(d->CreateTexture(512,512,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&other,nullptr));
    D3DLOCKED_RECT x{},y{},z{};
    auto paint=[](const D3DLOCKED_RECT& q,U w,U h,U val){
        for(U k=0;k<h;k++)memset((Byte*)q.pBits+k*q.Pitch,Byte(val+k),w*4);
    };
    auto check=[](const D3DLOCKED_RECT& q,U w,U h,U val){
        for(U k=0;k<h;k++){
            auto p=(Byte*)q.pBits+k*q.Pitch;
            VERIFY(*p==Byte(val+k)&&p[w*4-1]==Byte(val+k));
        }
    };
    auto original=b.sync();
    for(U rep=0;rep<8;rep++){
        RECT patch{0,0,128,128};
        TRY(a->LockRect(0,&x,&patch,0));
        paint(x,128,128,rep+99);
        TRY(a->UnlockRect(0));
        TRY(a->LockRect(0,&x,nullptr,0));
        check(x,128,128,rep+99);
        paint(x,1024,768,rep+9);
        TRY(other->LockRect(0,&y,nullptr,0));
        VERIFY(x.pBits!=y.pBits);
        paint(y,512,512,rep+77);
        auto both=b.sync();
        VERIFY(both.mapped==4u*1024*1024);
        TRY(a->UnlockRect(0));
        check(y,512,512,rep+77);
        TRY(a->LockRect(0,&z,nullptr,D3DLOCK_READONLY));
        VERIFY(z.pBits!=y.pBits);
        check(z,1024,768,rep+9);
        check(y,512,512,rep+77);
        if(rep%2==1)TRY(other->UnlockRect(0));
        TRY(a->UnlockRect(0));
        if(rep%2==0)TRY(other->UnlockRect(0));
        if(rep==3){auto pp=b.p;TRY(d->Reset(&pp));}
        else TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        TRY(other->LockRect(0,&y,nullptr,D3DLOCK_READONLY));
        check(y,512,512,rep+77);
        TRY(other->UnlockRect(0));
    }
    auto result=b.sync();
    VERIFY(result.mapped==0&&result.failed==original.failed);
    const Wide expected=8*(128*128+1024*768+512*512)*4;
    VERIFY(result.upload-original.upload==expected);
    VERIFY(result.readback-original.readback==expected+8*(1024*768+512*512)*4);
    puts("PASS overlapping subresources, partial edits, shared view growth, reset and exact transfer counts");
}

// A bulk reply must never take ownership of an existing surface.
// Exercise unread and borrowed IDs through collisions, reset and presentation.
void testLoadBursts(Bench& b){
    auto* d=b.dev.Get();
    auto base=b.sync();
    {
        ComPtr<IDirect3DTexture9> texture;
        TRY(d->CreateTexture(32,32,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&texture,nullptr));
        D3DLOCKED_RECT r{};
        TRY(texture->LockRect(0,&r,nullptr,0));
        for(U y=0;y<32;++y)memset((Byte*)r.pBits+r.Pitch*y,0,32*4);
        TRY(texture->UnlockRect(0));
        for(U i=0;i<4096;++i){
            LONG x=LONG(i%32),y=LONG((i/32)%32);
            RECT one{x,y,x+1,y+1};
            TRY(texture->LockRect(0,&r,&one,D3DLOCK_NOSYSLOCK));
            auto* word=static_cast<DWORD*>(r.pBits);
            VERIFY(*word==(i<1024?0u:i-1023));
            *word=i+1;
            TRY(texture->UnlockRect(0));
            // Force the ordinary wait path as well as the quick path. No
            // timing assertion: a single CPU or a busy machine may miss all.
            if(i%331==0)Sleep(1);
            if(i%509==0)TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        }
        TRY(texture->LockRect(0,&r,nullptr,D3DLOCK_READONLY));
        for(U y=0;y<32;++y)for(U x=0;x<32;++x)
            VERIFY(((DWORD*)((Byte*)r.pBits+r.Pitch*y))[x]==3073+32*y+x);
        TRY(texture->UnlockRect(0));
    }
    auto after=b.sync();
    VERIFY(after.live==base.live&&after.failed==base.failed&&!after.mapped);
    puts("PASS 4096 ordered load round trips, pauses, readback and partial updates");
}
void testLevelTail(Bench& b){
    auto* d=b.dev.Get();
    auto make=[&]{
        ComPtr<IDirect3DTexture9> t;
        TRY(d->CreateTexture(256,128,0,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&t,nullptr));
        VERIFY(t->GetLevelCount()==9);
        return t;
    };
    auto get=[](IDirect3DTexture9* t,U level){
        ComPtr<IDirect3DSurface9> p;
        TRY(t->GetSurfaceLevel(level,&p));
        ComPtr<IDirect3DTexture9> owner;
        TRY(p->GetContainer(IID_IDirect3DTexture9,(void**)&owner));
        VERIFY(owner.Get()==t);
        D3DSURFACE_DESC desc{};TRY(p->GetDesc(&desc));
        VERIFY(desc.Width==std::max(1u,256u>>level)&&desc.Height==std::max(1u,128u>>level));
        return p;
    };
    auto initial=b.sync();
    {
        auto a=make();
        get(a.Get(),0);get(a.Get(),1);
        auto before=b.sync();
        for(U i:{8u,3u,2u,4u,7u,5u,6u})get(a.Get(),i);
        auto after=b.sync();
        VERIFY(after.batches==before.batches+1);
        auto prior=get(a.Get(),5);
        get(a.Get(),1);
        auto sub=get(a.Get(),4);
        D3DLOCKED_RECT view{};
        TRY(sub->LockRect(&view,nullptr,0));
        *static_cast<DWORD*>(view.pBits)=0xaa112233u;
        sub.Reset();
        // Starting a different chain evicts only *unclaimed* handles.
        auto other=make();
        get(other.Get(),0);get(other.Get(),1);
        VERIFY(get(a.Get(),5).Get()==prior.Get());
        TRY(get(a.Get(),4)->UnlockRect());
        TRY(a->LockRect(4,&view,nullptr,D3DLOCK_READONLY));
        VERIFY(*static_cast<DWORD*>(view.pBits)==0xaa112233u);
        TRY(a->UnlockRect(4));
        auto live=get(other.Get(),3);
        TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        VERIFY(get(other.Get(),3).Get()==live.Get());
        get(other.Get(),1);
        auto pp=b.p;TRY(d->Reset(&pp));
        VERIFY(get(other.Get(),3).Get()==live.Get());
        get(a.Get(),0);get(a.Get(),1);
        a.Reset();prior.Reset();
        get(other.Get(),0);get(other.Get(),1);
    }
    auto end=b.sync();
    VERIFY(end.live==initial.live&&end.failed==initial.failed&&!end.mapped);
    puts("PASS mip level tail, borrowed handles, parent identity and early disposal");
}

// Normal transfers and readbacks must also work through both upload paths
// when the host is allowed to warm a burst between two presents.
void testWarmup(Bench& b){
    auto* d=b.dev.Get();
    auto base=b.sync();
    std::array<ComPtr<IDirect3DTexture9>,24> images{};
    for(U i=0;i<images.size();++i){
        auto& t=images[i];
        TRY(d->CreateTexture(256,256,4,0,D3DFMT_A8R8G8B8,i==0?D3DPOOL_SYSTEMMEM:D3DPOOL_MANAGED,&t,nullptr));
        if(i==1)t->SetPriority(3);
        if(i==2)t->PreLoad();
        for(U level=0;level<(i==3?3u:4u);++level){
            LONG side=256>>level;
            const RECT rect{0,0,side,side};
            D3DLOCKED_RECT lock{};
            ComPtr<IDirect3DSurface9> surface;
            auto area=i%3==1?&rect:nullptr;
            if(i%2==1){
                TRY(t->GetSurfaceLevel(level,&surface));
                TRY(surface->LockRect(&lock,area,D3DLOCK_NOSYSLOCK));
            }else TRY(t->LockRect(level,&lock,area,0));
            for(LONG y=0;y<side;y++)memset((Byte*)lock.pBits+lock.Pitch*y,i+level,side*4);
            if(surface)TRY(surface->UnlockRect());else TRY(t->UnlockRect(level));
            if(!level&&i==4){
                const RECT part{0,0,4,4};
                TRY(t->LockRect(0,&lock,&part,0));TRY(t->UnlockRect(0));
            }
        }
        if(i==5)t.Reset();
        if(i==6)t->PreLoad();
        if(i==7){TRY(d->SetTexture(0,t.Get()));TRY(d->SetTexture(0,nullptr));}
        if(i==8)t->SetLOD(1);
        if(i==9){
            D3DLOCKED_RECT lock{};
            TRY(t->LockRect(1,&lock,nullptr,D3DLOCK_READONLY));TRY(t->UnlockRect(1));
        }
    }
    for(int pass=0;pass<10;++pass){
        TRY(d->Clear(0,nullptr,D3DCLEAR_TARGET,D3DCOLOR_XRGB(0,0,0),1,0));
        TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        Sleep(4);
    }
    std::array<ComPtr<IDirect3DVertexBuffer9>,12> vertices{};
    std::array<ComPtr<IDirect3DIndexBuffer9>,12> indices{};
    auto fill=[](auto p,U count,U i){
        void* mem=nullptr;TRY(p->Lock(0,count,&mem,0));memset(mem,i,count);
        TRY(p->Unlock());
    };
    for(U i=0;i<12;++i){
        auto& v=vertices[i];auto& ix=indices[i];
        TRY(d->CreateVertexBuffer(4096,i%2?D3DUSAGE_WRITEONLY:0,0,i?D3DPOOL_MANAGED:D3DPOOL_SYSTEMMEM,&v,nullptr));
        TRY(d->CreateIndexBuffer(1024,i%2?D3DUSAGE_WRITEONLY:0,D3DFMT_INDEX16,D3DPOOL_MANAGED,&ix,nullptr));
        if(i==1)v->SetPriority(2);
        fill(v.Get(),i==2?2048:4096,i);
        fill(ix.Get(),1024,i);
        if(i==3)fill(v.Get(),256,i+1);
        if(i==4)v.Reset();
        if(i==5)v->PreLoad();
    }
    // Image 7 was bound earlier. Bind 13 more, but leave the last one
    // unseen, as on a fresh map. All 15 must survive both evictions as
    // candidates. Seven get a real binding before the idle window opens.
    for(U i=10;i+1<images.size();++i)TRY(d->SetTexture(0,images[i].Get()));
    TRY(d->SetTexture(0,nullptr));
    TRY(d->EvictManagedResources());
    TRY(d->EvictManagedResources());
    TRY(d->SetStreamSource(0,vertices[6].Get(),0,8));TRY(d->SetStreamSource(0,nullptr,0,0));
    TRY(d->SetIndices(indices[0].Get()));TRY(d->SetIndices(nullptr));
    for(U i=10;i<17;++i)TRY(d->SetTexture(0,images[i].Get()));
    TRY(d->SetTexture(0,nullptr));
    for(int pass=0;pass<12;++pass){
        TRY(d->Clear(0,nullptr,D3DCLEAR_TARGET,0xff000000,1,0));
        TRY(d->BeginScene());
        struct Vertex {float x,y,z,w; DWORD color;};
        Vertex point{2,2,0.5f,1,0xffffffff};
        TRY(d->SetFVF(D3DFVF_XYZRHW|D3DFVF_DIFFUSE));
        for(int j=0;j<128;j++)TRY(d->DrawPrimitiveUP(D3DPT_POINTLIST,1,&point,sizeof(point)));
        TRY(d->EndScene());
        TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        Sleep(4);
    }
    auto check=[](auto p,U count,U i){
        void* mem=nullptr;TRY(p->Lock(0,count,&mem,D3DLOCK_READONLY));
        VERIFY(*(Byte*)mem==i&&((Byte*)mem)[count-1]==i);
        TRY(p->Unlock());
    };
    check(vertices[8].Get(),4096,8);check(indices[2].Get(),1024,2);
    for(auto& v:vertices)v.Reset();
    for(auto& ix:indices)ix.Reset();
    for(U i=0;i<images.size();++i)if(images[i]){
        for(U level=0;level<(i==3?3u:4u);++level){
            D3DLOCKED_RECT r{};
            TRY(images[i]->LockRect(level,&r,nullptr,D3DLOCK_READONLY));
            U side=256>>level;
            VERIFY(*(Byte*)r.pBits==i+level&&*((Byte*)r.pBits+(side-1)*r.Pitch+side*4-1)==i+level);
            TRY(images[i]->UnlockRect(level));
        }
        images[i].Reset();
    }
    auto end=b.sync();
    VERIFY(end.live==base.live&&!end.mapped&&end.failed==base.failed);
    puts("PASS idle scene warmup, buffer and image eligibility, repeated eviction, readback and cancellation");
}
