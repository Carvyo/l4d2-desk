#pragma once
#include <atomic>
#include <process.h>
#include <new>
#include <cstring>

namespace desk {
// One serialized producer (Channel::gate, or the device owner in the renderer).
// Keep the data and file handles alive until close() drains the last record.
// No D3D objects, strings, format arguments or game data pointers cross threads.
class WriteQueue {
    using N=unsigned;
    using Output=decltype(&WriteFile);
    struct Header { HANDLE file; DWORD size; };
    static_assert(std::atomic<N>::is_always_lock_free);
    static_assert(sizeof(N)==4);
    std::unique_ptr<char[]> ring;
    N room=0;
    std::atomic<N> put{0},taken{0};
    std::atomic<bool> closing{false};
    Handle signal,worker;
    N failed=0; // read after join only
    Output output=&WriteFile;
    // Opt in only for Log's two owned text streams (diagnostics and frame CSV).
    // The worker owns these slots until join. Only then can the final direct
    // writes use them. A plain WriteQueue remains byte-for-byte binary-safe.
    const bool lines;
    HANDLE incomplete[2]{};
    static bool invalidate(HANDLE file,Output sink) noexcept {
        // A bare newline could turn a truncated number into a valid, wrong one.
        constexpr char marker[]="!incomplete!\r\n";
        return direct(file,marker,DWORD(sizeof(marker)-1),sink);
    }
    bool record(HANDLE file,const char* a,DWORD n,const char* b,DWORD m,Output sink) noexcept {
        if(lines){
            for(auto& pending:incomplete)if(pending&&pending==file){
                if(!invalidate(file,sink))return false;
                pending=nullptr;
            }
            if(incomplete[0]&&incomplete[1])return false;
        }
        bool cut=false;
        if(direct(file,a,n,sink,&cut)&&(!m||direct(file,b,m,sink,&cut)))return true;
        // Preserve complete LF-terminated rows, including across a ring wrap.
        // If even the marker fails, do not append another record to that line.
        if(lines&&cut&&!invalidate(file,sink))incomplete[incomplete[0]?1:0]=file;
        return false;
    }
    static unsigned __stdcall startThread(void* object) noexcept {
        static_cast<WriteQueue*>(object)->consume();
        return 0;
    }
    void store(N at,const void* source,N bytes) noexcept {
        N offset=at&(room-1);
        N left=std::min(room-offset,bytes);
        memcpy(ring.get()+offset,source,left);
        if(bytes>left)memcpy(ring.get(),static_cast<const char*>(source)+left,bytes-left);
    }
    void consume() noexcept {
        N pos=taken.load(std::memory_order_relaxed);
        for(;;){
            if(pos==put.load(std::memory_order_acquire)){
                // close publishes the last put before setting closing. Recheck the
                // cursor after observing closing, even if the event was coalesced.
                if(closing.load(std::memory_order_acquire)){
                    if(pos==put.load(std::memory_order_acquire)){
                        // A failed last fragment may never have a following row.
                        for(auto& file:incomplete)if(file&&invalidate(file,output))file=nullptr;
                        return;
                    }
                    continue;
                }
                if(WaitForSingleObject(signal,INFINITE)!=WAIT_OBJECT_0){++failed;return;}
                continue;
            }
            Header h{};
            N offset=pos&(room-1);
            N lead=std::min(room-offset,N(sizeof(h)));
            memcpy(&h,ring.get()+offset,lead);
            if(lead<sizeof(h))memcpy(reinterpret_cast<char*>(&h)+lead,ring.get(),sizeof(h)-lead);
            pos+=N(sizeof(h));
            N first=std::min(room-(pos&(room-1)),N(h.size));
            if(!record(h.file,ring.get()+(pos&(room-1)),first,ring.get(),h.size-first,output))++failed;
            pos+=h.size;
            taken.store(pos,std::memory_order_release);
        }
    }
public:
    explicit WriteQueue(bool lineFiles=false) noexcept:lines(lineFiles){}
    WriteQueue(const WriteQueue&)=delete;
    WriteQueue& operator=(const WriteQueue&)=delete;
    ~WriteQueue(){close();}
    static bool direct(HANDLE file,const char* bytes,DWORD size,Output sink=&WriteFile,bool* cut=nullptr) noexcept {
        while(size){
            DWORD written=0;
            BOOL ok=sink(file,bytes,size,&written,nullptr);
            if(cut&&written)*cut=written>size||bytes[written-1]!='\n';
            if(!ok||!written||written>size)return false;
            bytes+=written;size-=written;
        }
        return true;
    }
    bool writeNow(HANDLE file,const char* data,DWORD size) noexcept {
        return !active()&&record(file,data,size,nullptr,0,&WriteFile);
    }
    void forgetFiles() noexcept {
        if(!active())incomplete[0]=incomplete[1]=nullptr;
    }
    bool start(bool trace=false,Output sink=&WriteFile) noexcept {
        if(worker.h||!sink)return false;
        const N size=trace?256*1024:32*1024;
        ring.reset(new(std::nothrow) char[size]);
        if(!ring)return false;
        signal.reset(CreateEventW(nullptr,FALSE,FALSE,nullptr));
        if(!signal.h){ring.reset();return false;}
        room=size;output=sink;
        failed=0;put.store(0);taken.store(0);closing.store(false);
        worker.reset(reinterpret_cast<HANDLE>(_beginthreadex(nullptr,256*1024,&startThread,this,
                                              STACK_SIZE_PARAM_IS_A_RESERVATION,nullptr)));
        if(!worker.h){signal.reset();ring.reset();return false;}
        return true;
    }
    bool active()const noexcept{return worker.h!=nullptr;}
    bool append(HANDLE file,const char* source,DWORD size) noexcept {
        if(!active()||!file||file==INVALID_HANDLE_VALUE||!source||!size||size>room-sizeof(Header))return false;
        N pos=put.load(std::memory_order_relaxed);
        N used=pos-taken.load(std::memory_order_acquire);
        const N length=N(sizeof(Header))+size;
        if(used>room-length)return false;
        Header h{file,size};
        store(pos,&h,N(sizeof(h)));
        store(pos+N(sizeof(h)),source,size);
        put.store(pos+length,std::memory_order_release);
        SetEvent(signal);
        return true;
    }
    N close() noexcept {
        if(!worker.h)return 0;
        closing.store(true,std::memory_order_release);
        SetEvent(signal);
        // No detach or timeout. Releasing the device can immediately unload the DLL.
        WaitForSingleObject(worker,INFINITE);
        worker.reset();signal.reset();ring.reset();
        return failed;
    }
};
}
