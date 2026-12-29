#pragma once
#include "Protocol.h"

namespace desk {
// ABI from DXVK 3.2.1, src/d3d9/d3d9_interfaces.h. The first method returns
// dispatchable Vulkan handles. Do not assume a driver merely because a DLL loaded.
struct __declspec(uuid("2eaa4b89-0107-4bdb-87f7-0f541c493ce0")) VkDeviceInfo: IUnknown {
    virtual void STDMETHODCALLTYPE GetVulkanHandles(void** instance,void** adapter,void** device)=0;
};

class Backend {
    decltype(&Direct3DCreate9) make=&Direct3DCreate9;
    HMODULE provider=nullptr;
public:
    Backend()=default;
    Backend(const Backend&)=delete;
    Backend& operator=(const Backend&)=delete;
    ~Backend(){if(provider)FreeLibrary(provider);}
    bool select(bool vulkan,Log& log){
        if(!vulkan)return true;
        // Private renderer process only. The supervisor has verified the exact
        // upstream archive and holds the extracted file read-only for the session.
        const auto name=folder()+L"\\DeskVk64.dll";
        auto attr=GetFileAttributesW(name.c_str());
        if(attr==INVALID_FILE_ATTRIBUTES||(attr&(FILE_ATTRIBUTE_REPARSE_POINT|FILE_ATTRIBUTE_DIRECTORY))){
            log.say("missing verified Vulkan provider");return false;
        }
        if(!SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32))return false;
        SetEnvironmentVariableW(L"DXVK_LOG_PATH",L"none");
        SetEnvironmentVariableW(L"DXVK_SHADER_CACHE",L"0");
        SetEnvironmentVariableW(L"DXVK_CONFIG_FILE",L"NUL");
        SetEnvironmentVariableW(L"DXVK_CONFIG",nullptr);
        SetEnvironmentVariableW(L"DXVK_HUD",nullptr);
        provider=LoadLibraryExW(name.c_str(),nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!provider){log.say("Vulkan provider load failed error=%lu",GetLastError());return false;}
        make=(decltype(make))(void*)GetProcAddress(provider,"Direct3DCreate9");
        if(!make)log.say("invalid Vulkan provider");
        return make!=nullptr;
    }
    const char* name()const{return provider?"Vulkan":"D3D9";}
    IDirect3D9* create()const{return make(D3D_SDK_VERSION);}
    bool verify(IDirect3DDevice9* d,Log& log)const{
        if(!provider){log.say("verified backend=D3D9");return true;}
        VkDeviceInfo* info=nullptr;
        if(FAILED(d->QueryInterface(__uuidof(VkDeviceInfo),reinterpret_cast<void**>(&info)))||!info)return false;
        void *instance=nullptr,*adapter=nullptr,*device=nullptr;
        info->GetVulkanHandles(&instance,&adapter,&device);
        info->Release();
        if(!instance||!adapter||!device)return false;
        log.say("verified backend=Vulkan");return true;
    }
};
}
