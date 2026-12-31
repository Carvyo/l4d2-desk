#pragma once
// Real bridge test, including adapters where the private copies are disabled.
// Draw independently verifiable mip colors. Same descriptors, different maps.
inline void testRedraw(Bench& b){
    auto d=b.dev.Get();
    constexpr U count=112,levels=4;
    std::array<ComPtr<IDirect3DTexture9>,count> images{};
    D3DFORMAT formats[]{D3DFMT_A8R8G8B8,D3DFMT_DXT1,D3DFMT_X8R8G8B8,D3DFMT_DXT3,D3DFMT_DXT5};
    auto color=[](U index,U level,U map){return (index+map*2+level)%6;};
    constexpr WORD packed[]={0xf800,0x07e0,0x001f,0xffe0,0x07ff,0xf81f};
    constexpr DWORD rgb[]={0xff0000,0x00ff00,0x0000ff,0xffff00,0x00ffff,0xff00ff};
    auto fill=[&](U index,U level,U map,bool surface){
        auto format=formats[index%_countof(formats)];
        auto tex=images[index].Get();
        ComPtr<IDirect3DSurface9> view;
        D3DLOCKED_RECT lock{};
        U side=256u>>level;
        RECT full{0,0,LONG(side),LONG(side)};
        if(surface){
            TRY(tex->GetSurfaceLevel(level,&view));
            TRY(view->LockRect(&lock,&full,D3DLOCK_NOSYSLOCK));
        }else TRY(tex->LockRect(level,&lock,nullptr,0));
        auto sample=color(index,level,map);
        if(format==D3DFMT_X8R8G8B8||format==D3DFMT_A8R8G8B8){
            for(U y=0;y<side;++y){
                auto row=reinterpret_cast<DWORD*>(static_cast<Byte*>(lock.pBits)+lock.Pitch*y);
                std::fill(row,row+side,0xff000000u|rgb[sample]);
            }
        }else{
            U block=format==D3DFMT_DXT1?8u:16u;
            for(U y=0;y<side/4;++y){
                auto row=static_cast<Byte*>(lock.pBits)+lock.Pitch*y;
                for(U x=0;x<side/4;++x){
                    auto dst=row+x*block;
                    memset(dst,0xff,block-8);memset(dst+block-8,0,8);
                    memcpy(dst+block-8,&packed[sample],2);
                }
            }
        }
        if(view)TRY(view->UnlockRect());else TRY(tex->UnlockRect(level));
    };
    // A partial lock must invalidate the whole copy but preserve its
    // untouched neighbors. Only uncompressed images are used for this test.
    auto patch=[&](U index,U map,bool throughSurface){
        auto tex=images[index].Get();
        ComPtr<IDirect3DSurface9> view;
        D3DLOCKED_RECT lock{};
        constexpr U mip=2;
        RECT part{12,12,20,20};
        if(throughSurface){
            TRY(tex->GetSurfaceLevel(mip,&view));
            TRY(view->LockRect(&lock,&part,D3DLOCK_NOSYSLOCK));
        }else TRY(tex->LockRect(mip,&lock,&part,0));
        for(U y=0;y<8;++y){
            auto row=reinterpret_cast<DWORD*>(static_cast<Byte*>(lock.pBits)+lock.Pitch*y);
            std::fill(row,row+8,0xff000000u|rgb[color(index,mip,map)]);
        }
        if(view)TRY(view->UnlockRect());else TRY(tex->UnlockRect(mip));
    };
    auto vs=compile("float4 main(float2 p:POSITION):POSITION{return float4(p,0.4,1);}","vs_3_0");
    auto ps=compile("sampler2D s:register(s0);float4 coord:register(c0);"
                    "float4 main():COLOR0{return tex2Dlod(s,coord);}","ps_3_0");
    ComPtr<IDirect3DVertexShader9> vert;ComPtr<IDirect3DPixelShader9> pix;
    TRY(d->CreateVertexShader((DWORD*)vs->GetBufferPointer(),&vert));
    TRY(d->CreatePixelShader((DWORD*)ps->GetBufferPointer(),&pix));
    D3DVERTEXELEMENT9 decl[]={{0,0,D3DDECLTYPE_FLOAT2,D3DDECLMETHOD_DEFAULT,D3DDECLUSAGE_POSITION,0},D3DDECL_END()};
    ComPtr<IDirect3DVertexDeclaration9> layout;
    TRY(d->CreateVertexDeclaration(decl,&layout));
    ComPtr<IDirect3DVertexBuffer9> vb;ComPtr<IDirect3DIndexBuffer9> ib;
    const float vertices[]={-1,1,1,1,1,-1,-1,-1};
    const WORD indices[]={0,1,2,2,3,0};
    TRY(d->CreateVertexBuffer(sizeof(vertices),D3DUSAGE_WRITEONLY,0,D3DPOOL_MANAGED,&vb,nullptr));
    TRY(d->CreateIndexBuffer(sizeof(indices),D3DUSAGE_WRITEONLY,D3DFMT_INDEX16,D3DPOOL_MANAGED,&ib,nullptr));
    void* ptr=nullptr;
    TRY(vb->Lock(0,0,&ptr,0));memcpy(ptr,vertices,sizeof(vertices));TRY(vb->Unlock());
    TRY(ib->Lock(0,0,&ptr,0));memcpy(ptr,indices,sizeof(indices));TRY(ib->Unlock());
    TRY(d->SetRenderState(D3DRS_CULLMODE,D3DCULL_NONE));
    TRY(d->SetRenderState(D3DRS_ZENABLE,FALSE));
    TRY(d->SetVertexDeclaration(layout.Get()));TRY(d->SetVertexShader(vert.Get()));TRY(d->SetPixelShader(pix.Get()));
    TRY(d->SetStreamSource(0,vb.Get(),0,2*sizeof(float)));TRY(d->SetIndices(ib.Get()));
    TRY(d->SetSamplerState(0,D3DSAMP_MIPFILTER,D3DTEXF_POINT));
    ComPtr<IDirect3DSurface9> target,read;
    TRY(d->GetRenderTarget(0,&target));
    TRY(d->CreateOffscreenPlainSurface(320,240,D3DFMT_X8R8G8B8,D3DPOOL_SYSTEMMEM,&read,nullptr));

    U samples=0;
    for(U map=0;map<3;++map){
        for(U i=0;i<count;++i){
            TRY(d->CreateTexture(256,256,levels,0,formats[i%_countof(formats)],
                D3DPOOL_MANAGED,&images[i],nullptr));
            for(U n=0;n<levels;++n)fill(i,n,map,i%2==0);
        }
        for(U pass=0;pass<7;++pass){
            if(pass<=2)TRY(d->EvictManagedResources());
            if(pass==0)TRY(d->EvictManagedResources());
            if(pass==2){
                // The old image must never come back after a surface write,
                // even if this stage hasn't received another binding.
                TRY(d->SetTexture(0,images[96].Get()));
                fill(96,pass,map+1,true);
                fill(91,pass,map+1,false);
                patch(95,map+1,true);
                patch(97,map+1,false);
                images[98]->SetPriority(2);
                images[99]->PreLoad();
                images[100]->SetLOD(1);
                images[100]->SetLOD(0);
            }
            D3DVIEWPORT9 full{0,0,320,240,0,1};
            TRY(d->SetViewport(&full));
            TRY(d->Clear(0,nullptr,D3DCLEAR_TARGET,0xff000000,1,0));
            TRY(d->BeginScene());
            U level=pass%levels;
            float coord[4]={.25f,.25f,0,float(level)};
            if(pass==6)coord[0]=coord[1]=.75f;
            TRY(d->SetPixelShaderConstantF(0,coord,1));
            for(U at=0;at<count;++at){
                U i=pass==2?(at+96)%count:at;
                D3DVIEWPORT9 cell{i%16*20,i/16*20,20,20,0,1};
                TRY(d->SetViewport(&cell));
                if(pass!=2||at)TRY(d->SetTexture(0,images[i].Get()));
                if(pass==3&&i==51){
                    ComPtr<IDirect3DStateBlock9> state;
                    TRY(d->BeginStateBlock());TRY(d->SetTexture(0,images[i].Get()));TRY(d->EndStateBlock(&state));
                    TRY(d->SetTexture(0,images[i+1].Get()));
                    TRY(state->Apply());
                }
                TRY(d->DrawIndexedPrimitive(D3DPT_TRIANGLELIST,0,0,4,0,2));
                if(i%13==0||i==96){
                    ComPtr<IDirect3DBaseTexture9> same;
                    TRY(d->GetTexture(0,&same));
                    VERIFY(same.Get()==images[i].Get());
                }
            }
            TRY(d->EndScene());
            TRY(d->SetTexture(0,nullptr));
            TRY(d->GetRenderTargetData(target.Get(),read.Get()));
            D3DLOCKED_RECT lock{};
            TRY(read->LockRect(&lock,nullptr,D3DLOCK_READONLY));
            for(U i=0;i<count;++i){
                auto row=reinterpret_cast<DWORD*>(static_cast<Byte*>(lock.pBits)+lock.Pitch*(i/16*20+10));
                const bool fullEdit=(i==96||i==91)&&level==2;
                const bool partEdit=(i==95||i==97)&&pass==2;
                U generation=map+((fullEdit||partEdit)?1:0);
                DWORD actual=row[i%16*20+10]&0xffffffu,expected=rgb[color(i,level,generation)];
                if(actual!=expected)
                    std::fprintf(stderr,"redraw map=%u pass=%u i=%u actual=%lx expected=%lx\n",map,pass,i,actual,expected);
                VERIFY(actual==expected);
                ++samples;
            }
            TRY(read->UnlockRect());
            TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
        }
        if(map<2)for(auto& t:images)t.Reset();
    }
    TRY(d->SetIndices(nullptr));TRY(d->SetStreamSource(0,nullptr,0,0));
    TRY(d->SetVertexShader(nullptr));TRY(d->SetPixelShader(nullptr));
    TRY(d->SetVertexDeclaration(nullptr));target.Reset();read.Reset();
    layout.Reset();vert.Reset();pix.Reset();ib.Reset();vb.Reset();
    // Reset while managed textures are still alive. Any leaked default-pool
    // copies prevent D3D9 from resetting the device.
    auto before=b.sync();
    auto mode=b.p;mode.BackBufferWidth=352;mode.BackBufferHeight=256;
    TRY(d->Reset(&mode));
    auto after=b.sync();
    std::printf("pixel reset: live=%u after=%u mapped=%llu errors=%llu\n",before.live,after.live,Wide(after.mapped),after.failed);
    // Surface-level caching can retain one device reference per slot. Reset
    // must drop every such reference, leaving just the game-owned images.
    VERIFY(before.live>=count&&before.live<=count+64&&!before.mapped&&!before.failed);
    VERIFY(after.live==count&&!after.mapped&&!after.failed);
    for(auto& t:images)t.Reset();
    std::printf("PASS redraw colors, mips, surface edits, identity, states and Reset (%u pixels)\n",samples);
}
