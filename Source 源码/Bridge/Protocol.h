// L4D2 Desk. The wire format never contains a COM pointer or a size_t.
#pragma once
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d9.h>
#include <cstdint>
#include <cstdio>
#include <string>
#include <vector>
#include <array>
#include <algorithm>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <limits>
#include <cstring>
#include <cwchar>
#include <stdexcept>
#include <cstdarg>
#include <utility>
#include <type_traits>

namespace desk {
using U = uint32_t;
using Byte = unsigned char;
using Wide = uint64_t;
constexpr U magic=0x44535231, version=12, batchBytes=2*1024*1024, replyBytes=65536;
constexpr U laneBytes=batchBytes/2;
static_assert(laneBytes%64==0 && 2*laneBytes==batchBytes);
inline Wide ticks(){
    LARGE_INTEGER now{};QueryPerformanceCounter(&now);return Wide(now.QuadPart);
}
constexpr U page=65536, arenaBytes=256*1024*1024, maxObjects=262144;
constexpr HRESULT bad=D3DERR_INVALIDCALL;
enum class Op:U {
    Init, Quit, Release, Reset, Present, Test, Caps, Display, Raster, Available, Evict, Cursor, Show, Move,
    Swap, Back, Front, MakeTex, MakeCube, MakeVolume, MakeVB, MakeIB, MakeRT, MakeDS, MakePlain, MakeDecl,
    MakeVS, MakePS, MakeQuery, MakeState, BeginState, EndState, Capture, Apply, Level, Desc, Lock, Unlock,
    Upload, Priority, Preload, Lod, AutoFilter, Mips, Dirty, Issue, Result, SurfaceUpdate, TextureUpdate,
    CopyRT, Stretch, Fill, RT, GetRT, DS, GetDS, Begin, End, Clear, Transform, GetTransform, Multiply, View,
    GetView, Mat, GetMat, Light, GetLight, EnableLight, GetEnable, Plane, GetPlane, State, GetState, Clip,
    GetClip, Texture, GetTexture, Stage, GetStage, Sampler, GetSampler, Validate, Palette, GetPalette,
    CurrentPalette, GetCurrentPalette, Scissor, GetScissor, SW, GetSW, NPatch, GetNPatch, Draw, Indexed, UP,
    IndexedUP, Process, Decl, GetDecl, FVF, GetFVF, VS, GetVS, PS, GetPS, Stream, GetStream, Frequency,
    GetFrequency, Indices, GetIndices, VF, VI, VB, PF, PI, PB, GetVF, GetVI, GetVB, GetPF, GetPI, GetPB,
    ChainRaster, ChainMode, ReadShader, ReadDecl, Stats, Count
};
enum class Kind:U { None, Tex, Cube, VolumeTex, Surface, Volume, Vertex, Index, Decl, VS, PS, Query, Block, Chain };
struct Args {
    U words[10]{};
    Args()=default;
    template<typename... T> Args(T... vals):words{static_cast<U>(vals)...} { static_assert(sizeof...(T)<=10); }
    U operator[](size_t i) const { return words[i]; }
};
struct Packet {
    Op op;
    U bytes;
    Args args;
};
inline U aligned(U n){return (n+7)&~7u;}
inline U bits(float f){U n;memcpy(&n,&f,4);return n;}
inline float real(U n){float f;memcpy(&f,&n,4);return f;}
inline U hwndId(HWND w){return HandleToULong(w);}
inline HWND asWindow(U id){return reinterpret_cast<HWND>(ULongToHandle(id));}
struct Options {
    U w,h,format,count,ms,quality,swap,window,windowed,depth,depthFormat,flags,hz,interval;
    static Options pack(const D3DPRESENT_PARAMETERS& p) {
        return {p.BackBufferWidth,p.BackBufferHeight,U(p.BackBufferFormat),p.BackBufferCount,
            U(p.MultiSampleType),p.MultiSampleQuality,U(p.SwapEffect),hwndId(p.hDeviceWindow),
            U(p.Windowed),U(p.EnableAutoDepthStencil),U(p.AutoDepthStencilFormat),p.Flags,
            p.FullScreen_RefreshRateInHz,p.PresentationInterval};
    }
    D3DPRESENT_PARAMETERS unpack() const {
        return {w,h,D3DFORMAT(format),count,D3DMULTISAMPLE_TYPE(ms),quality,D3DSWAPEFFECT(swap),
            asWindow(window),BOOL(windowed),BOOL(depth),D3DFORMAT(depthFormat),flags,hz,interval};
    }
};
// Reset's IN/OUT block can be zeroed by the runtime. The active mode is
// queried separately. All HWNDs on the wire refer to the client window.
struct DeviceModes { Options returned,active; };
struct PairRect { RECT a{},b{}; };
struct RectPoint { RECT r{}; POINT p{}; };
struct LockInfo { U start,bytes,pitch,slice; };
struct Meta {
    Kind kind;
    U id,levels,queryType,querySize,implicitChain;
    union {
        D3DSURFACE_DESC surface;
        D3DVOLUME_DESC volume;
        D3DVERTEXBUFFER_DESC vertex;
        D3DINDEXBUFFER_DESC index;
    };
};
// A request for level one may bring back the remaining levels too.
// Only freshly published handles may be transferred this way.
struct LevelTail { U count; Meta surfaces[14]; };
static_assert(sizeof(LevelTail)<=replyBytes);
struct Counters {
    Wide calls, draws, presents, upload, readback, peakView, totalObjects, failed, batches;
    U live, mapped, lastOp, lastHR;
};
// An ordinary 4-byte occlusion poll may ask about up to 32 other ended
// queries. Their data follows the requested DWORD, and only S_OK is copied.
constexpr U pollLimit=32;
struct PollReply {
    U value;
    struct Pair { U id,value; } rows[pollLimit];
};
static_assert(sizeof(PollReply)<=replyBytes);
struct alignas(8) Reply {
    HRESULT hr;
    U v[5];
    Meta obj;
    alignas(8) Byte data[replyBytes];
    template<class T>T& value(){static_assert(sizeof(T)<=replyBytes);return *reinterpret_cast<T*>(data);}
};
// Optional timestamps share the same counter as the presenting process.
struct ReplayClock { Wide begin,end,swap; };
struct PreparationClock { Wide images,buffers,work,overlap; };
// One writer and one listener at a time. The listener can offer a very
// short handoff during bursts of synchronous texture work. If the writer
// misses it, the exchange uses the original auto-reset event. Closing the
// offer and delivering the reply race on the SAME interlocked word.
struct Handoff {
    volatile LONG flag; // 0 closed, 1 offered, 2 delivered
    void open(){InterlockedExchange(&flag,1);}
    bool post(){return InterlockedCompareExchange(&flag,2,1)==1;}
    bool take(Wide window){
        // A relaxed hint only. Only the exchange below consumes a delivery.
        const auto start=ticks();
        for(U i=0;i<384&&ReadNoFence(&flag)==1;++i){
            YieldProcessor();
            if((i&31)==31&&ticks()-start>=window)break;
        }
        return InterlockedExchange(&flag,0)==2;
    }
};
struct alignas(64) Shared {
    U signature,revision,client,batchSize,serial,complete,host,debug;
    Counters metrics;
    Reply result;
    U primary; // last confirmed slot-zero target. No ownership or host pointer.
    U offset,capture,warmup;
    alignas(8) ReplayClock clock;
    Wide submitted;
    Byte gap[8];
    alignas(64) Byte commands[batchBytes];
    Handoff request,answer;
    U loading;
    PreparationClock preparation;
};
static_assert(offsetof(Shared,request)==65792+batchBytes&&sizeof(Handoff)==4);
static_assert(offsetof(Shared,preparation)==65792+batchBytes+16);
static_assert(sizeof(Packet)==48 && sizeof(Options)==56 && sizeof(DeviceModes)==112 && sizeof(Meta)==56 && sizeof(Counters)==88);
static_assert(sizeof(D3DCAPS9)==304 && offsetof(Shared,commands)==65792);
struct Handle {
    HANDLE h=nullptr;
    Handle()=default;
    explicit Handle(HANDLE value):h(value){}
    Handle(const Handle&)=delete;
    Handle& operator=(const Handle&)=delete;
    operator HANDLE()const{return h;}
    void reset(HANDLE value=nullptr){if(h && h!=INVALID_HANDLE_VALUE)CloseHandle(h);h=value;}
    ~Handle(){reset();}
};
struct Mapping {
    void* p=nullptr;
    Mapping()=default;
    Mapping(const Mapping&)=delete;
    bool map(HANDLE h,U n,U offset=0){
        p=MapViewOfFile(h,FILE_MAP_ALL_ACCESS,0,offset,n);
        return p!=nullptr;
    }
    ~Mapping(){if(p)UnmapViewOfFile(p);}
};
inline std::wstring folder(HMODULE mod=nullptr){
    wchar_t path[32768];
    DWORD n=GetModuleFileNameW(mod,path,_countof(path));
    if(!n||n>=_countof(path))return L"";
    std::wstring f(path,n);return f.substr(0,f.find_last_of(L'\\'));
}
}
#include "WriteQueue.h"
namespace desk {
struct Log {
    Handle file;
    mutable WriteQueue sink{true};
    mutable DWORD dropped=0,lostTrace=0;
    mutable char boundary[64]{};
    mutable DWORD boundarySize=0;
    bool incomplete=false,confirmed=false;
    bool skipLive=false,discardTraceTail=false;
    ~Log(){finish();}
    void open(const std::wstring& path){
        finish();
        sink.forgetFiles();
        incomplete=confirmed=discardTraceTail=false;
        file.reset(CreateFileW(path.c_str(),FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
                              nullptr,CREATE_ALWAYS,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_OPEN_REPARSE_POINT,nullptr));
    }
    bool ready()const{return file.h&&file.h!=INVALID_HANDLE_VALUE;}
    void background(bool trace=false){
        // A valid CSV can outlive a failed log open. Never make the frame
        // producer wait for file I/O if even the private worker cannot start.
        if((ready()||trace)&&!skipLive&&!sink.active()&&!sink.start(trace))
            skipLive=incomplete=true;
    }
    static DWORD line(char (&s)[1024],const char* format,va_list args){
        SYSTEMTIME t;GetLocalTime(&t);
        int n=sprintf_s(s,"%02d:%02d:%02d.%03d ",t.wHour,t.wMinute,t.wSecond,t.wMilliseconds);
        _vsnprintf_s(s+n,sizeof(s)-n-3,_TRUNCATE,format,args);
        strcat_s(s,"\r\n");
        return DWORD(strlen(s));
    }
    bool send(HANDLE dest,const char* data,DWORD length)const noexcept{
        if(skipLive)return false;
        if(!sink.active())return sink.writeNow(dest,data,length);
        return sink.append(dest,data,length);
    }
    bool resetLine()const noexcept{
        if(!boundarySize)return true;
        if(!send(file,boundary,boundarySize))return false;
        boundarySize=0;return true;
    }
    void resetPerf()const{
        if(!ready())return;
        // Coalesce consecutive resets when the queue is full. A post-reset sample
        // must never overtake the reset marker, even after an extended I/O stall.
        SYSTEMTIME t;GetLocalTime(&t);
        boundarySize=DWORD(sprintf_s(boundary,"%02d:%02d:%02d.%03d perf-reset\r\n",
                               t.wHour,t.wMinute,t.wSecond,t.wMilliseconds));
        resetLine();
    }
    void raw(HANDLE dest,const char* data,DWORD length)const noexcept{
        if(!discardTraceTail&&!send(dest,data,length))++lostTrace;
    }
    void publish(const char* data,DWORD length)const{
        if(ready()&&(!resetLine()||!send(file,data,length)))++dropped;
    }
    void say(const char* fmt,...)const{
        if(!ready())return;
        char text[1024];
        va_list a;va_start(a,fmt);DWORD n=line(text,fmt,a);va_end(a);
        publish(text,n);
    }
    // A session row and its matching perf row enter the queue together.
    struct Sample {
        const Log& log;
        char data[3*1024];
        DWORD used=0;
        explicit Sample(const Log& l):log(l){}
        void say(const char* fmt,...){
            char text[1024];
            va_list a;va_start(a,fmt);DWORD n=line(text,fmt,a);va_end(a);
            if(used+n<=sizeof(data)){memcpy(data+used,text,n);used+=n;}
        }
        ~Sample(){if(used)log.publish(data,used);}
    };
    void finish(){
        auto failed=sink.close();
        const bool unavailable=std::exchange(skipLive,false);
        if(boundarySize&&!resetLine()){boundarySize=0;++dropped;}
        if(unavailable){
            // The first skipped CSV block owned its header. Do not write a
            // headerless tail from ~Channel. A still-intact first block is safe.
            discardTraceTail=lostTrace!=0;
            say("writer unavailable, live samples skipped%s",discardTraceTail?", trace discarded":"");
        }
        if(failed||dropped||lostTrace){
            incomplete=true;
            say("writer dropped=%lu traceLost=%lu writeErrors=%u",dropped,lostTrace,failed);
            dropped=lostTrace=0;
        }
    }
    // End-of-session receipt, after the worker has joined and the final
    // counters have been written. Never bless a stale or truncated sample.
    bool confirm(DWORD host){
        if(!host||confirmed||!ready()||sink.active()||incomplete||dropped||lostTrace||boundarySize)return false;
        say("writer ok host=%lu",host);
        confirmed=dropped==0;
        return confirmed;
    }
};
inline U vertices(D3DPRIMITIVETYPE type,U n){
    if(!n || n>batchBytes)return 0;
    switch(type){
    case D3DPT_POINTLIST:return n;
    case D3DPT_LINELIST:return 2*n;
    case D3DPT_LINESTRIP:return n+1;
    case D3DPT_TRIANGLELIST:return 3*n;
    case D3DPT_TRIANGLESTRIP:case D3DPT_TRIANGLEFAN:return n+2;
    default:return 0;
    }
}
} // namespace desk
