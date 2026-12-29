#pragma once
#include "TextureSource.h"
#include <atomic>
#include <thread>

namespace desk {
namespace hd {
// Fixed, single-producer/single-consumer mailbox. No D3D/COM references,
// mapped levels, wire pointers or Ticket references ever enter the worker.
// The index (including its original file handles) outlives this object.
class ReadAhead {
    enum class State : U { Free, Pending, Ready, Different, Failed };
public:
    static constexpr U capacity=24, byteLimit=32u<<20, itemLimit=24u<<20;
    // A cheap rejection before reading a whole texture. A matching sample
    // never establishes identity. Every uploaded byte is still compared.
    struct Sample {
        Wide start=0;
        U bytes=0;
        std::array<Byte,4096> rows{};
    };
    struct Job {
        // Submit immutable inputs, then publish Pending. The worker publishes
        // the buffer with a release store. Only the renderer recycles slots.
        std::atomic<State> state{State::Free};
        std::atomic<bool> cancelled{false};
        const Origin* source=nullptr;
        Wide offset=0;
        U length=0,levels=0;
        Sample sample;
        bool different=false;
        U begin=0;
        Byte* pixels=nullptr;
        bool pending()const{return state.load(std::memory_order_acquire)==State::Pending;}
        const Byte* data()const{
            return state.load(std::memory_order_acquire)==State::Ready?pixels:nullptr;
        }
    };
private:
    std::array<Job,capacity> queue{};
    // One bounded allocation, shared by disjoint ranges. Releasing a hit
    // must never have to decommit megabytes from inside a draw call.
    std::unique_ptr<Byte[]> arena;
    std::array<U,capacity> order{};
    std::atomic<Wide> published{0};
    U space(U length)const{
        U at=0;
        for(;;){
            bool moved=false;
            for(const auto& j:queue){
                if(j.length&&j.begin<at+length&&j.begin+j.length>at){
                    at=j.begin+j.length;
                    if(at+length>byteLimit)return byteLimit;
                    moved=true;
                }
            }
            if(!moved)return at;
        }
    }
    Handle wake;
    std::atomic<bool> stopping{false};
    std::thread worker;
    // No counters shared by the two threads. Collect results on the renderer.
    U next=0,reserved=0,high=0;
    Wide failed=0,finished=0,total=0,abandoned=0,rejected=0,avoided=0;
    static bool read(Job& j,const std::atomic<bool>& stop)noexcept{
        auto f=j.source->file.get();
        if(stop.load()||j.cancelled.load())return false;
        Handle& h=f->prefetch;
        if(!h.h||h.h==INVALID_HANDLE_VALUE){
            // A duplicate handle would share the file position with synchronous
            // fallbacks. Reopen this exact object, never a possibly renamed path.
            h.reset(ReOpenFile(f->handle,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,FILE_FLAG_RANDOM_ACCESS));
            if(!h.h||h.h==INVALID_HANDLE_VALUE)return false;
        }
        LARGE_INTEGER pos{};
        if(j.sample.bytes){
            Byte data[4096];DWORD got=0;
            pos.QuadPart=LONGLONG(j.sample.start);
            if(!SetFilePointerEx(h,pos,nullptr,FILE_BEGIN)||
               !ReadFile(h,data,j.sample.bytes,&got,nullptr)||got!=j.sample.bytes)return false;
            if(memcmp(data,j.sample.rows.data(),j.sample.bytes)){
                j.different=true;return false;
            }
        }
        pos.QuadPart=LONGLONG(j.offset);
        if(!SetFilePointerEx(h,pos,nullptr,FILE_BEGIN))return false;
        for(U n=0;n<j.length;){
            if(j.cancelled.load()||stop.load())return false;
            DWORD count=std::min(1u<<20,j.length-n),got=0;
            if(!ReadFile(h,j.pixels+n,count,&got,nullptr)||got!=count)return false;
            n+=count;
        }
        return true;
    }
    void run()noexcept{
        SetThreadPriority(GetCurrentThread(),THREAD_PRIORITY_BELOW_NORMAL);
        Wide head=0;
        while(WaitForSingleObject(wake,INFINITE)==WAIT_OBJECT_0){
            if(stopping.load())break;
            // The renderer cannot submit more than capacity outstanding
            // requests. Consume in bind order even when the slots wrap.
            while(head!=published.load(std::memory_order_acquire)){
                auto& j=queue[order[head++%capacity]];
                bool ok=read(j,stopping);
                j.state.store(ok?State::Ready:(j.different?State::Different:State::Failed),std::memory_order_release);
                if(stopping.load())return;
            }
        }
    }
    void recycle(Job& j){
        if(j.cancelled.load())++abandoned;
        else if(j.data()){++finished;total+=j.length;}
        else if(j.state.load()==State::Different){++rejected;avoided+=j.length-j.sample.bytes;}
        else ++failed;
        reserved-=j.length;
        j.pixels=nullptr;j.source=nullptr;j.length=0;
        j.state.store(State::Free,std::memory_order_release);
    }
public:
    bool start()noexcept{
        if(stopping.load())return false;
        if(worker.joinable())return true;
        arena.reset(new(std::nothrow) Byte[byteLimit]);
        if(!arena)return false;
        wake.reset(CreateEventW(nullptr,FALSE,FALSE,nullptr));
        if(!wake.h)return false;
        try{worker=std::thread([this]{run();});return true;}
        catch(...){return false;}
    }
    bool active()const{return worker.joinable();}
    static U size(const Origin& src,U levels){
        if(!levels||levels>src.levels||levels>maxLevels||!src.file)return 0;
        Wide start=src.data[levels-1].start,at=start;
        // A partial Source mip chain ends at level 0 in the VTF. Check its
        // entire compact range before a single byte can be copied to a lock.
        for(U i=levels;i-->0;){
            const auto& a=src.data[i];
            Wide bytes=Wide(a.row)*a.rows;
            if(a.start!=at||!bytes||bytes>itemLimit||at>src.file->bytes||bytes>src.file->bytes-at)return 0;
            at+=bytes;
        }
        return at-start<=itemLimit?U(at-start):0u;
    }
    Job* submit(const Origin& src,U levels,const Sample* filter=nullptr){
        const U bytes=size(src,levels);
        if(!active()||!bytes||bytes>byteLimit-reserved)return nullptr;
        auto base=src.data[levels-1].start;
        if(filter&&(!filter->bytes||filter->bytes>filter->rows.size()||filter->bytes>bytes||
                    filter->start<base||filter->start-base>bytes-filter->bytes))return nullptr;
        U at=space(bytes);
        if(at==byteLimit)return nullptr;
        for(U i=0;i<capacity;i++){
            U pos=next++%capacity;
            auto& j=queue[pos];
            if(j.state.load()!=State::Free)continue;
            j.source=&src;j.levels=levels;j.length=bytes;j.offset=src.data[levels-1].start;
            j.begin=at;j.pixels=arena.get()+at;
            j.sample.bytes=0;j.different=false;
            if(filter)j.sample=*filter;
            j.cancelled.store(false);
            reserved+=bytes;high=std::max(high,reserved);
            j.state.store(State::Pending,std::memory_order_release);
            auto tail=published.load(std::memory_order_relaxed);
            order[tail%capacity]=pos;
            published.store(tail+1,std::memory_order_release);
            SetEvent(wake);
            return &j;
        }
        return nullptr;
    }
    // Pending reads are abandoned without waiting. A cancelled slot cannot
    // be reused until the worker has finished and published a terminal state.
    void release(Job*& slot){
        auto j=slot;slot=nullptr;
        if(!j)return;
        if(j->pending())j->cancelled.store(true);
        else recycle(*j);
    }
    void collect(){
        if(!reserved)return;
        for(auto& j:queue)if(j.cancelled.load()&&!j.pending()&&j.source)recycle(j);
    }
    U peak()const{return high;}
    U bytes()const{return reserved;}
    Wide errors()const{return failed;}
    Wide done()const{return finished;}
    Wide volume()const{return total;}
    Wide cancelled()const{return abandoned;}
    Wide skips()const{return rejected;}
    Wide saved()const{return avoided;}
    // Terminal operation. Only the owner's shutdown path may join. Once
    // joined it is safe to recycle pending slots the worker did not start.
    void close(){
        if(!worker.joinable())return;
        // Mark ownership of the cancellations *before* publishing stop.
        // The worker may otherwise exit mid-read and publish Failed before
        // close can see Pending. Completed I/O errors must remain errors.
        for(auto& j:queue)if(j.pending())j.cancelled.store(true);
        stopping.store(true);SetEvent(wake);worker.join();
        for(auto& j:queue)if(j.length)recycle(j);
    }
    ~ReadAhead(){close();}
};
} // hd
} // desk
