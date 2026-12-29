// x64-only offline mailbox tests. No renderer, game process or Steam needed.
#include "../Bridge/TextureReader.h"

using namespace desk;
using namespace desk::hd;
#define CHECK(e) do{if(!(e)){fprintf(stderr,"line %d: %s\n",__LINE__,#e);return 1;}}while(0)
static int test(){
    static_assert(sizeof(void*)==8);
    CHECK(startingGear("models/w_models/weapons","w_pumpshotgun_a"));
    CHECK(startingGear("Models/W_Models/Weapons","W_SMG"));
    CHECK(!startingGear("models/w_models/weapons","w_smgunrelated"));
    CHECK(!startingGear("materials","w_pistol"));
    CHECK(!startingGear("models/w_models/weapons","w"));
    Index index;
    Log quiet;
    index.load(folder()+L"\\DeskRender",quiet);
    auto range=index.range({2048,1024,U(D3DFMT_DXT1),0x2b2b2b2b2b2b2b2bULL,0x2b2b2b2b2b2b2b2bULL});
    CHECK(range.first!=range.second);
    const Origin& src=range.first->second;
    CHECK(src.levels==5&&src.file->workshop);
    ReadAhead io;
    CHECK(!io.submit(src,5));
    CHECK(io.start()&&io.start());
    CHECK(!io.submit(src,0)&&!io.submit(src,6));
    Origin invalid=src;
    ++invalid.data[1].start;CHECK(!io.submit(invalid,2));
    invalid=src;invalid.data[0].start=UINT64_MAX;CHECK(!io.submit(invalid,1));
    invalid=src;invalid.file=std::make_shared<File>();
    invalid.file->bytes=src.file->bytes;
    auto malformed=invalid;
    malformed.data[0]={0,65537,65536}; // 32-bit row products would wrap to 64 KiB
    CHECK(!ReadAhead::size(malformed,1));
    malformed.file->bytes=100u<<20;
    malformed.data[0]={0,1024,24577};
    CHECK(!ReadAhead::size(malformed,1));
    auto badFile=io.submit(invalid,3);
    CHECK(badFile);
    const ULONGLONG end=GetTickCount64()+12000;
    while(badFile->pending()&&GetTickCount64()<end)Sleep(1);
    CHECK(!badFile->pending()&&!badFile->data());
    io.release(badFile);
    CHECK(io.errors()==1&&!io.bytes());
    ReadAhead::Sample invalidSample{};
    invalidSample.start=UINT64_MAX;invalidSample.bytes=1;
    CHECK(!io.submit(src,2,&invalidSample));
    invalidSample.start=src.data[0].start;
    invalidSample.bytes=4097;
    CHECK(!io.submit(src,2,&invalidSample));
    invalidSample.bytes=128;
    auto different=io.submit(src,2,&invalidSample);
    CHECK(different);
    while(different->pending()&&GetTickCount64()<end)Sleep(1);
    CHECK(!different->pending()&&!different->data());
    io.release(different);
    CHECK(io.skips()==1&&io.errors()==1&&io.saved()>0&&!io.bytes());
    for(U pass=0;pass<4;pass++){
        std::array<ReadAhead::Job*,ReadAhead::capacity> jobs{};
        for(U i=0;i<jobs.size();i++){
            jobs[i]=io.submit(src,1+(i%5));
            CHECK(jobs[i]&&io.bytes()<=ReadAhead::byteLimit);
        }
        CHECK(!io.submit(src,5));
        for(U i=0;i<jobs.size();i+=2)io.release(jobs[i]);
        for(U i=1;i<jobs.size();i+=2){
            auto& j=jobs[i];
            // Force foreground seeks throughout the worker's larger reads.
            do{
                Byte v[1024];
                U mip=i%5;
                CHECK(src.file->read(src.data[mip].start,v,sizeof(v)));
                for(auto b:v)CHECK(b==43+7*mip);
                SwitchToThread();
            }while(j->pending()&&GetTickCount64()<end);
            CHECK(j->data()&&j->levels==1+i%5&&j->source==&src);
            for(U level=0;level<j->levels;level++){
                const auto& a=src.data[level];
                const Byte* p=j->data()+(a.start-j->offset);
                for(U k=0;k<a.bytes();k++)CHECK(p[k]==43+7*level);
            }
            io.release(j);CHECK(!j);
        }
        while(io.bytes()&&GetTickCount64()<end){io.collect();Sleep(1);}
        CHECK(io.bytes()==0&&io.peak()<=ReadAhead::byteLimit);
    }
    CHECK(io.done()+io.cancelled()==96&&io.done()>=48&&io.errors()==1);
    // Fill the byte budget long before the slot count. Reuse a hole in the
    // middle while the flanking jobs still own their complete mip chains.
    auto large=index.range({2048,2048,U(D3DFMT_DXT5),0x5b5b5b5b5b5b5b5bULL,0x5b5b5b5b5b5b5b5bULL});
    CHECK(large.first!=large.second);
    const auto& texture=large.first->second;
    std::array<ReadAhead::Job*,6> pool{};
    for(auto& j:pool){j=io.submit(texture,4);CHECK(j);}
    CHECK(!io.submit(texture,4)&&io.bytes()<=ReadAhead::byteLimit);
    auto at=pool[2]->begin;
    while(pool[2]->pending()&&GetTickCount64()<end)Sleep(1);
    CHECK(pool[2]->data()!=nullptr);
    io.release(pool[2]);
    pool[2]=io.submit(texture,4);
    CHECK(pool[2]&&pool[2]->begin==at);
    for(auto& j:pool){
        while(j->pending()&&GetTickCount64()<end)Sleep(1);
        auto ptr=j->data();
        CHECK(ptr&&ptr[0]==112&&ptr[j->length-1]==91);
        io.release(j);
    }
    CHECK(!io.bytes()&&io.done()+io.cancelled()==103);
    // Shutdown with outstanding requests must join before the index dies.
    for(U i=0;i<ReadAhead::capacity;i++)CHECK(io.submit(src,5));
    io.close();io.close();
    CHECK(!io.active()&&!io.bytes()&&!io.start()&&!io.submit(src,1));
    CHECK(io.done()+io.cancelled()==103+ReadAhead::capacity&&io.errors()==1);
    // Exercise the handoff at different points in publication, including
    // a finished, uncollected read error next to the cancelled jobs.
    for(U round=0;round<32;round++){
        auto r=std::make_unique<ReadAhead>();
        CHECK(r->start());
        auto unreadable=r->submit(invalid,3);
        CHECK(unreadable);
        const auto deadline=GetTickCount64()+3000;
        while(unreadable->pending()&&GetTickCount64()<deadline)Sleep(1);
        CHECK(!unreadable->pending()&&!unreadable->data());
        U qty=1+round%(ReadAhead::capacity-1);
        for(U j=0;j<qty;j++)CHECK(r->submit(src,5));
        if(round&1)SwitchToThread();
        r->close();
        CHECK(r->errors()==1&&r->done()+r->cancelled()==qty);
        CHECK(!r->active()&&!r->bytes());
    }
    printf("PASS asynchronous VPK reader: exact partial mip chains, independent seeks, bad handle, bounds, byte budget, full queue, arena reuse, cancellation and shutdown\n");
    return 0;
}
int wmain(){return test();}
