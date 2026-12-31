#pragma once
#include "Protocol.h"
#include <dxgi1_4.h>
#include <wrl/client.h>

namespace desk {
// Use logical texture sizes as a ceiling, never as a measurement of
// physical memory. Leave room for the game's own allocations and any
// system-memory-backed transfers. Missing measurements disable copies.
struct RedrawLimits {
    static constexpr Wide MiB=1024*1024, maximum=2048*MiB;
    static bool dedicated(Wide bytes){return bytes>=6144*MiB;}
    static Wide allowance(Wide total,Wide used,Wide system,Wide commit){
        if(total<5120*MiB||used>=total||total-used<1536*MiB||
            system<2048*MiB||commit<2048*MiB)return 0;
        return std::min({maximum,total/4,total-used-1280*MiB});
    }
    static bool burst(U previous,U current){return previous+current>=96;}
    static bool expired(Wide now,Wide frame,Wide until,Wide tick){
        return now-frame>240||tick>=until;
    }
};

// Only the process budget on an unambiguous, dedicated D3D9 adapter counts.
// Do not change reservations. No estimate, no extra copies.
class RedrawBudget {
    HMODULE dxgi=nullptr;
    Microsoft::WRL::ComPtr<IDXGIAdapter3> adapter;
public:
    RedrawBudget()=default;
    RedrawBudget(const RedrawBudget&)=delete;
    RedrawBudget& operator=(const RedrawBudget&)=delete;
    ~RedrawBudget(){adapter.Reset();if(dxgi)FreeLibrary(dxgi);}
    bool select(const D3DADAPTER_IDENTIFIER9& d){
        adapter.Reset();
        Microsoft::WRL::ComPtr<IDXGIFactory1> factory;
        if(!d.VendorId||!d.DeviceId)return false;
        if(!dxgi)dxgi=LoadLibraryExW(L"dxgi.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!dxgi)return false;
        auto create=(decltype(&CreateDXGIFactory1))(void*)GetProcAddress(dxgi,"CreateDXGIFactory1");
        if(!create||FAILED(create(IID_PPV_ARGS(factory.GetAddressOf())))||!factory)return false;
        Microsoft::WRL::ComPtr<IDXGIAdapter3> found;
        for(U i=0;i<64;i++){
            Microsoft::WRL::ComPtr<IDXGIAdapter1> dev;
            auto hr=factory->EnumAdapters1(i,dev.GetAddressOf());
            if(hr==DXGI_ERROR_NOT_FOUND){adapter=std::move(found);return bool(adapter);}
            if(FAILED(hr)||!dev)return false;
            DXGI_ADAPTER_DESC1 m{};
            if(FAILED(dev->GetDesc1(&m)))return false;
            if(d.VendorId!=m.VendorId||d.DeviceId!=m.DeviceId||(m.Flags&DXGI_ADAPTER_FLAG_SOFTWARE))continue;
            if(found||!RedrawLimits::dedicated(m.DedicatedVideoMemory)||FAILED(dev.As(&found)))return false;
        }
        return false;
    }
    Wide available()const{
        MEMORYSTATUSEX mem{sizeof(mem)};
        DXGI_QUERY_VIDEO_MEMORY_INFO local{};
        if(!adapter||FAILED(adapter->QueryVideoMemoryInfo(0,DXGI_MEMORY_SEGMENT_GROUP_LOCAL,&local))||
            !GlobalMemoryStatusEx(&mem))return 0;
        return RedrawLimits::allowance(local.Budget,local.CurrentUsage,mem.ullAvailPhys,mem.ullAvailPageFile);
    }
};

} // namespace desk
