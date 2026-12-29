#pragma once
// Called only by the isolated renderer probe with the synthetic VPKs.
static void testDemand(IDirect3DDevice9* dev){
    using Image=ComPtr<IDirect3DTexture9>;
    auto build=[&](bool dxt1,bool mismatch,bool dxt3=false,bool body=false){
        Image image;
        const U n=dxt1?5u:4u;
        TRY(dev->CreateTexture(dxt1?2048:1024,1024,n,0,dxt1?D3DFMT_DXT1:(dxt3?D3DFMT_DXT3:D3DFMT_DXT5),
                              D3DPOOL_MANAGED,&image,nullptr));
        for(U i=0;i<n;i++){
            D3DLOCKED_RECT rect{};
            TRY(image->LockRect(i,&rect,nullptr,D3DLOCK_NOSYSLOCK));
            for(U row=0;row<(256u>>i);row++)memset((Byte*)rect.pBits+size_t(row)*rect.Pitch,
                43+7*i,4096u>>i);
            if(body&&!i)((Byte*)rect.pBits)[size_t(rect.Pitch)*12+64]^=1;
            if(mismatch&&i==n-1)((Byte*)rect.pBits)[51]^=1;
            TRY(image->UnlockRect(i));
        }
        return image;
    };
    auto verify=[](Image& image,bool mismatch,bool body=false){
        U n=image->GetLevelCount();
        for(U i=0;i<n;i++){
            D3DLOCKED_RECT rect{};
            TRY(image->LockRect(i,&rect,nullptr,D3DLOCK_READONLY));
            for(U y=0;y<(256u>>i);y++){
                auto row=(Byte*)rect.pBits+size_t(y)*rect.Pitch;
                for(U x=0;x<(4096u>>i);x++)
                    VERIFY(row[x]==((43+7*i)^U((mismatch&&i==n-1&&!y&&x==51)||(body&&!i&&y==12&&x==64))));
            }
            TRY(image->UnlockRect(i));
        }
    };
    Image hot=build(false,false),a=build(false,false),b=build(true,false),
          mismatch=build(true,true),drop=build(true,false),held=build(false,false),
          alpha=build(false,false,true),edited=build(false,false,true),
          cohort=build(false,false),later=build(false,false,true),body=build(false,false,false,true);
    // Exercise multiple writes. This object must not be released even if the
    // second write happens to leave the final data identical to the VPK.
    D3DLOCKED_RECT update{};
    TRY(edited->LockRect(1,&update,nullptr,D3DLOCK_NOSYSLOCK));
    TRY(edited->UnlockRect(1));
    // A large burst during loading must not evict the first visible set.
    // The uninitialized handles below must never be matched.
    for(int i=0;i<100;i++){
        Image temp;
        TRY(dev->CreateTexture(1024,512,1,0,D3DFMT_DXT1,D3DPOOL_MANAGED,&temp,nullptr));
    }
    ComPtr<IDirect3DSurface9> surface;
    TRY(held->GetSurfaceLevel(1,&surface));
    TRY(dev->SetTexture(1,hot.Get()));
    for(int i=0;i<14;i++)TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
    Sleep(1500); // pass the cold grace interval and render a busy scene
    struct Point {float x,y,z,rhw;DWORD color;};
    const Point pts[]={{1,1,.5f,1,0xffffffff},{1,3,.5f,1,0xffffffff},{3,1,.5f,1,0xffffffff}};
    TRY(dev->SetFVF(D3DFVF_XYZRHW|D3DFVF_DIFFUSE));
    auto settle=[&](){
        for(int k=0;k<110;k++){
            if(k>=60)Sleep(2); // allow the worker to publish on an uncapped device
            TRY(dev->BeginScene());
            for(int j=0;j<161;j++)TRY(dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST,1,pts,sizeof(Point)));
            TRY(dev->EndScene());
            TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
        }
    };
    settle();
    drop.Reset();
    // Two later binds in the same command batch are safe read-ahead
    // candidates. A fast caller must also work when the reads finish late.
    TRY(dev->SetTexture(0,a.Get()));
    TRY(dev->SetTexture(2,cohort.Get()));
    TRY(dev->SetTexture(3,later.Get()));
    ComPtr<IDirect3DBaseTexture9> bound;
    TRY(dev->GetTexture(0,&bound));VERIFY(bound.Get()==a.Get());
    TRY(dev->SetTexture(0,nullptr));TRY(dev->SetTexture(1,nullptr));
    TRY(dev->SetTexture(2,nullptr));TRY(dev->SetTexture(3,nullptr));
    bound.Reset();
    verify(cohort,false);
    verify(later,false);
    verify(body,false,true);
    verify(a,false);
    verify(mismatch,true);
    verify(hot,false);
    D3DLOCKED_RECT locked{};
    TRY(surface->LockRect(&locked,nullptr,D3DLOCK_READONLY));
    VERIFY(((Byte*)locked.pBits)[218]==50);
    TRY(surface->UnlockRect());surface.Reset();
    verify(held,false);
    // A read through a surface view also has to wake a cold parent.
    TRY(b->GetSurfaceLevel(2,&surface));
    TRY(surface->LockRect(&locked,nullptr,D3DLOCK_READONLY));
    VERIFY(((Byte*)locked.pBits)[70]==57);
    TRY(surface->UnlockRect());surface.Reset();
    verify(b,false);
    verify(edited,false);
    alpha->PreLoad();
    verify(alpha,false);
    // The identical replacement was just used. After the next upload and
    // grace interval it should be prepared once, never discarded and reread.
    auto recent=build(false,false);
    Sleep(1500);settle();
    TRY(dev->SetTexture(0,recent.Get()));
    TRY(dev->SetTexture(0,nullptr));
    verify(recent,false);
    puts("PASS batched prefetch, hot reuse and rejection beyond the quick sample");
    puts("PASS DXT1/DXT3/DXT5 exact mips, edits, preload, changed tail, bound texture, leased surface, unbound release and COM identity");
}

// Same-sized burst on every run, independent of the Director's random items.
// Timing is observed in the host log. Only correctness is a pass condition.
static void testBurst(IDirect3DDevice9* dev,bool grouped=false){
    using Image=ComPtr<IDirect3DTexture9>;
    std::array<Image,20> images;
    U sizes[20]{};
    const U total=grouped?10u:20u;
    const U pin=grouped?130u:91u;
    Wide bytes=0;
    for(U i=0;i<total;++i){
        U size=i%5<2?2048u:1024u;
        sizes[i]=size;
        TRY(dev->CreateTexture(size,size,4,0,D3DFMT_DXT5,D3DPOOL_MANAGED,&images[i],nullptr));
        for(U level=0;level<4;level++){
            D3DLOCKED_RECT r{};
            TRY(images[i]->LockRect(level,&r,nullptr,D3DLOCK_NOSYSLOCK));
            U row=(size*4)>>level,rows=size>>(2+level);
            for(U y=0;y<rows;y++)memset((Byte*)r.pBits+size_t(y)*r.Pitch,pin+i+7*level,row);
            bytes+=Wide(row)*rows;
            TRY(images[i]->UnlockRect(level));
        }
    }
    Sleep(1550);
    struct Point {float x,y,z,rhw;DWORD color;};
    const Point pts[]={{1,1,.5f,1,0xffffffff},{1,3,.5f,1,0xffffffff},{3,1,.5f,1,0xffffffff}};
    TRY(dev->SetFVF(D3DFVF_XYZRHW|D3DFVF_DIFFUSE));
    for(int k=0;k<190;k++){
        TRY(dev->BeginScene());
        for(int j=0;j<161;j++)TRY(dev->DrawPrimitiveUP(D3DPT_TRIANGLELIST,1,pts,sizeof(Point)));
        TRY(dev->EndScene());
        TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
        if(k>=56)Sleep(3);
    }
    LARGE_INTEGER a{},b{},hz{};
    QueryPerformanceFrequency(&hz);QueryPerformanceCounter(&a);
    for(U i=0;i<total;i++){
        TRY(dev->SetTexture(0,images[i].Get()));
        if(grouped){
            // Force a synchronous reply between binds so no same-batch
            // prediction can stand in for related-image read-ahead.
            ComPtr<IDirect3DTexture9> split;
            TRY(dev->CreateTexture(16,16,1,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&split,nullptr));
        }
    }
    TRY(dev->SetTexture(0,nullptr));
    TRY(dev->Present(nullptr,nullptr,nullptr,nullptr));
    QueryPerformanceCounter(&b);
    for(U i=0;i<total;++i){
        for(U level=0;level<4;level++){
            D3DLOCKED_RECT r{};
            TRY(images[i]->LockRect(level,&r,nullptr,D3DLOCK_READONLY));
            U row=(sizes[i]*4)>>level,rows=sizes[i]>>(2+level);
            for(U y=0;y<rows;y++){
                auto p=(Byte*)r.pBits+size_t(y)*r.Pitch;
                for(U x=0;x<row;x++)VERIFY(p[x]==pin+i+7*level);
            }
            TRY(images[i]->UnlockRect(level));
        }
    }
    printf("PASS %s images=%u bytes=%llu submitUs=%llu\n",grouped?"group":"burst",total,bytes,
        Wide(b.QuadPart-a.QuadPart)*1000000/Wide(hz.QuadPart));
}
