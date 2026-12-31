#pragma once
// Synthetic resource traffic on the real client and real device. Do not
// infer a lock's contents from a name, a texture size or a Level number.
inline void firstWrites(Bench& bench,bool fast){
    auto d=bench.dev.Get();
    auto initial=bench.sync();
    using Tex=ComPtr<IDirect3DTexture9>;
    using Surf=ComPtr<IDirect3DSurface9>;
    auto create=[&](Tex& t,U levels=1){
        TRY(d->CreateTexture(256,256,levels,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&t,nullptr));
    };
    auto fill=[](const D3DLOCKED_RECT& r,U size,U value){
        VERIFY(r.pBits&&r.Pitch>=int(size*4));
        for(U y=0;y<size;y++)memset((Byte*)r.pBits+r.Pitch*y,value,size*4);
    };
    auto expect=[](const D3DLOCKED_RECT& r,U size,U value){
        VERIFY(r.pBits&&r.Pitch>=int(size*4));
        for(U y=0;y<size;y++){
            auto row=(Byte*)r.pBits+r.Pitch*y;
            for(U x=0;x<size*4;x++)VERIFY(row[x]==value);
        }
    };
    // Reuse a dirty staging area, and alternate between the child surface
    // and parent. A repeated full write may still inspect previous pixels.
    constexpr U fullBytes=256*256*4;
    {
        Tex t;create(t,3);
        Surf surf;TRY(t->GetSurfaceLevel(0,&surf));
        D3DLOCKED_RECT v{};
        auto start=bench.sync();
        TRY(surf->LockRect(&v,nullptr,0));
        if(fast)expect(v,256,0);
        fill(v,256,0x53);TRY(surf->UnlockRect());
        VERIFY(bench.sync().readback-start.readback==(fast?0:fullBytes));
        TRY(t->LockRect(0,&v,nullptr,0));expect(v,256,0x53);
        *(Byte*)v.pBits=0x77;TRY(t->UnlockRect(0));
        TRY(surf->LockRect(&v,nullptr,D3DLOCK_READONLY));
        VERIFY(*(Byte*)v.pBits==0x77&&*((Byte*)v.pBits+v.Pitch*71+124)==0x53);
        TRY(surf->UnlockRect());
        TRY(t->LockRect(1,&v,nullptr,0));fill(v,128,0x65);TRY(t->UnlockRect(1));
        TRY(t->GetSurfaceLevel(1,&surf));
        TRY(surf->LockRect(&v,nullptr,D3DLOCK_NOSYSLOCK));
        expect(v,128,0x65);TRY(surf->UnlockRect());
    }
    {
        Tex t;create(t,3);D3DLOCKED_RECT v{};
        RECT whole{0,0,256,256};
        auto start=bench.sync();
        TRY(t->LockRect(0,&v,&whole,D3DLOCK_NOSYSLOCK));
        if(fast)expect(v,256,0);
        fill(v,256,0x12);TRY(t->UnlockRect(0));
        Surf face;TRY(t->GetSurfaceLevel(1,&face));
        TRY(face->LockRect(&v,nullptr,0));
        if(fast)expect(v,128,0);
        fill(v,128,0x98);TRY(face->UnlockRect());
        TRY(t->LockRect(2,&v,nullptr,0));fill(v,64,0x32);TRY(t->UnlockRect(2));
        VERIFY(bench.sync().readback-start.readback==(fast?0:fullBytes+fullBytes/4+fullBytes/16));
        const U bytes[]={0x12,0x98,0x32};
        for(U level=0;level<3;level++){
            TRY(t->LockRect(level,&v,nullptr,0));expect(v,256u>>level,bytes[level]);TRY(t->UnlockRect(level));
        }
    }
    {
        // A partial first write must disqualify the subsequent full write.
        Tex t;create(t);Surf face;TRY(t->GetSurfaceLevel(0,&face));
        D3DLOCKED_RECT v{};RECT rect{23,10,43,30};
        auto start=bench.sync();
        TRY(face->LockRect(&v,&rect,0));fill(v,20,0xac);TRY(face->UnlockRect());
        TRY(t->LockRect(0,&v,nullptr,0));
        VERIFY(*((Byte*)v.pBits+v.Pitch*10+4*23)==0xac);
        fill(v,256,0xf9);TRY(t->UnlockRect(0));
        VERIFY(bench.sync().readback-start.readback==fullBytes+20*20*4);
        TRY(face->LockRect(&v,nullptr,D3DLOCK_READONLY));expect(v,256,0xf9);TRY(face->UnlockRect());
    }
    {
        // Lock four complete levels before inspecting any of them. A read
        // also cancels all remaining first-write opportunities. The sizes
        // straddle the 16 KiB threshold on both sides, including equality.
        for(auto fmt:{D3DFMT_DXT1,D3DFMT_DXT3,D3DFMT_DXT5,D3DFMT_X8R8G8B8}){
            Tex t;TRY(d->CreateTexture(256,256,4,0,fmt,D3DPOOL_MANAGED,&t,nullptr));
            const U block=fmt==D3DFMT_X8R8G8B8?1:4;
            const U blockBytes=block==1?4:fmt==D3DFMT_DXT1?8:16;
            const auto start=bench.sync();
            Wide total=0,expected=0;
            for(U level=0;level<4;level++){
                U rows=(256u>>level)/block,row=rows*blockBytes,amount=rows*row;
                D3DLOCKED_RECT area{};
                Surf face;
                if(level%2){
                    TRY(t->GetSurfaceLevel(level,&face));
                    TRY(face->LockRect(&area,nullptr,0));
                }else TRY(t->LockRect(level,&area,nullptr,0));
                VERIFY(area.pBits&&area.Pitch>=int(row));
                for(U y=0;y<rows;y++){
                    auto line=static_cast<Byte*>(area.pBits)+area.Pitch*y;
                    for(U x=0;x<row;x++){
                        if(fast&&amount>=16384)VERIFY(line[x]==0);
                        line[x]=Byte(block==1&&x%4==3?255:(x*21+y*7+level*41)&255);
                    }
                }
                if(face){TRY(face->UnlockRect());}else{TRY(t->UnlockRect(level));}
                total+=amount;
                if(!fast||amount<16384)expected+=amount;
            }
            auto written=bench.sync();
            VERIFY(written.upload-start.upload==total&&written.readback-start.readback==expected);
            for(U level=0;level<4;level++){
                D3DLOCKED_RECT area{};TRY(t->LockRect(level,&area,nullptr,D3DLOCK_READONLY));
                U rows=(256u>>level)/block,row=rows*blockBytes;
                VERIFY(area.pBits&&area.Pitch>=int(row));
                for(U y=0;y<rows;y++){
                    auto line=static_cast<Byte*>(area.pBits)+area.Pitch*y;
                    for(U x=0;x<row;x++)VERIFY(line[x]==Byte(block==1&&x%4==3?255:(x*21+y*7+level*41)&255));
                }
                TRY(t->UnlockRect(level));
            }
            auto read=bench.sync();
            VERIFY(read.readback-written.readback==total&&read.upload==written.upload);
        }
        Tex t;
        TRY(d->CreateTexture(256,256,1,0,D3DFMT_A8R8G8B8,D3DPOOL_SYSTEMMEM,&t,nullptr));
        auto initialMemory=bench.sync();D3DLOCKED_RECT area{};
        TRY(t->LockRect(0,&area,nullptr,0));fill(area,256,0x76);TRY(t->UnlockRect(0));
        VERIFY(bench.sync().readback-initialMemory.readback==fullBytes);
        TRY(t->LockRect(0,&area,nullptr,D3DLOCK_READONLY));expect(area,256,0x76);TRY(t->UnlockRect(0));
        printf("PASS four mip levels, DXT1/3/5, X8R8G8B8, 16 KiB boundary and system pool\n");
    }
    for(int test=0;test<3;test++){
        Tex t;create(t);D3DLOCKED_RECT v{};
        auto start=bench.sync();
        if(test==0){TRY(t->LockRect(0,&v,nullptr,D3DLOCK_READONLY));TRY(t->UnlockRect(0));}
        if(test==1){TRY(d->SetTexture(0,t.Get()));TRY(d->SetTexture(0,nullptr));}
        if(test==2){TRY(t->AddDirtyRect(nullptr));}
        TRY(t->LockRect(0,&v,nullptr,0));fill(v,256,46);TRY(t->UnlockRect(0));
        VERIFY(bench.sync().readback-start.readback==fullBytes*(test==0?2:1));
    }
    {
        // Eight real concurrent mappings. Free the first one and ensure
        // the fallback map still rejects a second lock of an active ID.
        std::array<Tex,8> textures{};
        D3DLOCKED_RECT lock[8]{};
        for(UINT i=0;i<textures.size();i++){
            create(textures[i]);TRY(textures[i]->LockRect(0,&lock[i],nullptr,0));fill(lock[i],256,0x48+i);
        }
        TRY(textures[0]->UnlockRect(0));
        D3DLOCKED_RECT duplicate{};
        VERIFY(textures[4]->LockRect(0,&duplicate,nullptr,0)==D3DERR_INVALIDCALL);
        TRY(textures[0]->LockRect(0,&lock[0],nullptr,0));expect(lock[0],256,0x48);
        for(U i:{4u,0u,2u,1u,7u,6u,3u,5u}){
            expect(lock[i],256,0x48+i);TRY(textures[i]->UnlockRect(0));
        }
        for(UINT i=0;i<textures.size();i++){
            TRY(textures[i]->LockRect(0,&lock[i],nullptr,D3DLOCK_READONLY));expect(lock[i],256,0x48+i);TRY(textures[i]->UnlockRect(0));
        }
    }
    {
        Tex a,b;create(a);create(b);
        GUID key{0x109ab674,1,0,{8,3,9,4,0,0,0,1}};
        DWORD count=sizeof(void*);
        IUnknown* item=nullptr;
        VERIFY(a->GetPrivateData(key,&item,&count)==D3DERR_NOTFOUND&&a->FreePrivateData(key)==D3DERR_NOTFOUND);
        TRY(a->SetPrivateData(key,b.Get(),sizeof(void*),D3DSPD_IUNKNOWN));
        TRY(a->GetPrivateData(key,&item,&count));VERIFY(item==b.Get());item->Release();
        U stamp=0x5798;TRY(a->SetPrivateData(key,&stamp,sizeof(stamp),0));
        U out=0;count=sizeof(out);
        TRY(a->GetPrivateData(key,&out,&count));VERIFY(out==stamp);
        TRY(a->FreePrivateData(key));
    }
    {
        // >512 KiB. Retire, relock and read each new level while two
        // independent managed textures are mapped at the same time.
        std::array<Tex,2> set;
        D3DLOCKED_RECT region[2]{};
        for(U i=0;i<2;i++){
            TRY(d->CreateTexture(512,512,2,0,D3DFMT_A8R8G8B8,D3DPOOL_MANAGED,&set[i],nullptr));
            TRY(set[i]->LockRect(0,&region[i],nullptr,D3DLOCK_NOSYSLOCK));
            if(fast)expect(region[i],512,0);
            fill(region[i],512,0x47+i);
        }
        for(U i=0;i<2;i++){
            TRY(set[i]->UnlockRect(0));
            TRY(set[i]->LockRect(0,&region[i],nullptr,D3DLOCK_READONLY));
            expect(region[i],512,0x47+i);TRY(set[i]->UnlockRect(0));
        }
    }
    {
        // An uninterrupted burst of tiny writes may share one mapping.
        // A submitted command, a changed view or a read is a barrier.
        Tex t;create(t);
        Surf s;TRY(t->GetSurfaceLevel(0,&s));
        D3DLOCKED_RECT v{};
        TRY(t->LockRect(0,&v,nullptr,0));fill(v,256,0x21);TRY(t->UnlockRect(0));
        std::vector<Byte> pixels(256*256,0x21);
        auto verify=[&](D3DLOCKED_RECT area,const RECT& r){
            VERIFY(area.pBits&&area.Pitch>=4*(r.right-r.left));
            for(LONG y=r.top;y<r.bottom;y++){
                Byte* line=static_cast<Byte*>(area.pBits)+(y-r.top)*area.Pitch;
                for(LONG x=r.left;x<r.right;x++)
                    for(int k=0;k<4;k++)VERIFY(line[(x-r.left)*4+k]==pixels[y*256+x]);
            }
        };
        auto start=bench.sync();
        for(LONG i=0;i<98;i++){
            LONG x=i==97?244:(i*13)%244,y=i==97?244:(i*17)%244;
            RECT rect{x,y,x+12,y+12};
            TRY(s->LockRect(&v,&rect,0));verify(v,rect);
            fill(v,12,0x42+i);TRY(s->UnlockRect());
            for(LONG j=y;j<y+12;j++)memset(&pixels[j*256+x],0x42+i,12);
        }
        auto finish=bench.sync();
        const Wide whole=31*12*12*4+fullBytes,plain=98*12*12*4;
        const Wide reads=finish.readback-start.readback;
        VERIFY((reads==plain||(fast&&reads==whole))&&finish.upload-start.upload==reads);
        VERIFY(finish.batches-start.batches>=30);
        TRY(t->LockRect(0,&v,nullptr,D3DLOCK_READONLY));
        RECT all{0,0,256,256};verify(v,all);TRY(t->UnlockRect(0));
        // The same ID cannot reuse an old lock after an intervening command.
        RECT corner{244,244,256,256};
        TRY(s->LockRect(&v,&corner,D3DLOCK_NOSYSLOCK));verify(v,corner);
        fill(v,12,0x9a);TRY(s->UnlockRect());
        TRY(t->LockRect(0,&v,&corner,D3DLOCK_READONLY));expect(v,12,0x9a);TRY(t->UnlockRect(0));
        printf("tile burst logical=%llu staged=%llu calls=%llu\n",plain,reads,finish.batches-start.batches);
    }
    auto end=bench.sync();
    VERIFY(!end.failed&&!end.mapped&&initial.live==end.live);
    printf("PASS first writes, aliases, user data, exact readbacks and eight simultaneous locks, fresh=%u\n",U(fast));
}
