#pragma once
#include "Protocol.h"
#include <bitset>
namespace desk {
// Private 64-bit host only. Borrow one live, CPU-accessible managed
// destination while the 32-bit producer fills its own separate view.
// Only read from the driver pointer. No D3D calls off the device thread.
class FirstPages {
    PTP_WORK job=nullptr;
    const Byte* source=nullptr;
    U extent=0;
    bool declined=false;
    static VOID CALLBACK touch(PTP_CALLBACK_INSTANCE,void* raw,PTP_WORK) noexcept{
        const auto& that=*static_cast<FirstPages*>(raw);
        const volatile Byte* where=that.source;
        for(U i=0;i<that.extent;i+=4096){
            const Byte value=where[i];(void)value;
        }
    }
public:
    FirstPages()=default;
    FirstPages(const FirstPages&)=delete;
    FirstPages& operator=(const FirstPages&)=delete;
    void submit(const Byte* address,U size){
        if(declined||source||!address||size<512u*1024)return;
        if(!job){
            DWORD_PTR affinity=0,system=0;
            if(GetProcessAffinityMask(GetCurrentProcess(),&affinity,&system)&&
                std::bitset<sizeof(DWORD_PTR)*8>(affinity).count()>=6)
                job=CreateThreadpoolWork(&touch,this,nullptr);
            if(!job){declined=true;return;}
        }
        source=address;extent=size;
        SubmitThreadpoolWork(job);
    }
    void finish(const Byte* address=nullptr){
        if(source&&(!address||source==address)){
            WaitForThreadpoolWorkCallbacks(job,TRUE);
            source=nullptr;
        }
    }
    ~FirstPages(){finish();if(job)CloseThreadpoolWork(job);}
};
}
