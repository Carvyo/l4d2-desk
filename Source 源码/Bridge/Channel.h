#pragma once
#include "Protocol.h"
#include "FrameMetrics.h"
#include <bitset>
#include "RenderState.h"
#include <shellapi.h>
#include <processthreadsapi.h>

namespace desk {
extern HMODULE module;
inline bool option(const wchar_t* opt){
    int n=0;auto list=CommandLineToArgvW(GetCommandLineW(),&n);
    bool found=false;
    if(list)for(int i=1;i<n;i++)found|=(_wcsicmp(opt,list[i])==0);
    LocalFree(list);
    return found;
}
inline bool allowed(){
    wchar_t path[32768];
    auto n=GetModuleFileNameW(nullptr,path,_countof(path));
    if(!n || n>=_countof(path))return false;
    auto name=wcsrchr(path,L'\\');
    if(!name||(_wcsicmp(name+1,L"left4dead2.exe")&&_wcsicmp(name+1,L"DeskProbe32.exe")))return false;
    return option(L"-insecure") && !option(L"-secure") && option(L"-vulkan") &&
           (option(L"-windowed")||option(L"-window")||option(L"-sw")) &&
           !option(L"-fullscreen") && !option(L"-full");
}
class Channel {
    Handle command,answer,shared,arena,child,cancel;
    Mapping view;
    Shared* wire=nullptr;
    static constexpr U chunkDraws=96;
    U used=0,offset=0,untilKick=chunkDraws;
    bool pending=false;
    Wide returned=0,kickCost=0;
    bool broken=false;
    StateShadow states;
    CooperativeStatus deviceTest;
    Wide failures=0;
    Wide lastLoad=0,openings=0,immediate=0,fastAnswers=0;
    U streak=0,dry=0,backoff=0;
    bool burst=false;
    bool multi=false;
    // Only a burst of at least nine short resource exchanges qualifies.
    // Never spin on Present, draws, queries or an outstanding replay lane.
    bool loading(Op reason,Wide start){
        if(backoff){--backoff;return false;}
        if(!multi||used>4096||(reason!=Op::Level&&reason!=Op::Lock&&reason!=Op::MakeTex&&reason!=Op::MakeCube)){
            streak=0;return false;
        }
        if(start-lastLoad>timing.hz/5000)streak=0;
        if(streak<8){++streak;return false;}
        return true;
    }
    struct Poll { U id=0,value=0;bool ready=false; };
    // Non-owning, direct mapped slots. A collision only costs a cache hit.
    std::array<Poll,128> polls{};
    Wide combined=0;
    U confirmed=0;
    std::recursive_mutex gate;
    struct Attributes {
        std::vector<Byte> mem;
        LPPROC_THREAD_ATTRIBUTE_LIST list=nullptr;
        bool init(HANDLE* handles,size_t bytes) {
            SIZE_T size=0;
            InitializeProcThreadAttributeList(nullptr,1,0,&size);
            if(!size)return false;
            mem.resize(size);
            auto p=(LPPROC_THREAD_ATTRIBUTE_LIST)mem.data();
            if(!InitializeProcThreadAttributeList(p,1,0,&size))return false;
            list=p;
            return UpdateProcThreadAttribute(list,0,PROC_THREAD_ATTRIBUTE_HANDLE_LIST,handles,bytes,nullptr,nullptr)!=FALSE;
        }
        ~Attributes(){if(list)DeleteProcThreadAttributeList(list);}
    };
    // Never wait for a failed command channel to deliver Op::Quit. This
    // event belongs to one device only. Use the original creation handle,
    // never a PID lookup or a name, if the device thread itself is stuck.
    bool disconnect(){
        broken=true;
        if(child.h){
            SetEvent(cancel);
            if(WaitForSingleObject(child,1500)==WAIT_TIMEOUT){
                log.say("device shutdown timed out host=%lu",pid());
                if(TerminateProcess(child,12))WaitForSingleObject(child,1000);
                else log.say("shutdown failed error=%lu",GetLastError());
            }
        }
        return false;
    }
    bool wait(DWORD ms){
        HANDLE both[]={answer,child};
        DWORD r=WaitForMultipleObjects(2,both,FALSE,ms);
        if(r==WAIT_OBJECT_0 && wire->serial==wire->complete)return true;
        DWORD code=0;GetExitCodeProcess(child,&code);
        log.say("connection stopped wait=%lu exit=%lu serial=%u complete=%u",r,code,wire->serial,wire->complete);
        return disconnect();
    }
    // One producer under gate, one device thread, one outstanding command.
    // After publishing a prefix, only the other lane belongs to the producer.
    // A handoff or the original event returns the single result. Open the
    // answer slot before sending, and consume it before the next command.
    // Never poll a plain serial or overwrite a header while outstanding.
    bool publish(Wide start,bool quick=false){
        if(timing.activity&&!timing.detail.sent)timing.detail.sent=start;
        wire->submitted=start;
        wire->offset=offset;wire->batchSize=used;++wire->serial;
        used=0;untilKick=chunkDraws;
        wire->loading=U(quick);
        if(quick){wire->answer.open();++openings;}
        const bool delivered=burst&&wire->request.post();
        if(delivered)++immediate;
        burst=quick;
        return delivered||SetEvent(command)||disconnect();
    }
    bool observe(bool partial){
        const bool error=wire->metrics.failed!=failures || FAILED(wire->result.hr);
        failures=wire->metrics.failed;
        if(error){
            confirmed=0;deviceTest.clear();states.clear();polls.fill({});
        }else if(!partial){
            // A queued RT change in the other lane must survive an old answer.
            confirmed=wire->primary;
        }
        return !error;
    }
    bool collect(bool poll){
        if(!pending)return true;
        const auto start=ticks();
        if(poll){
            const auto status=WaitForSingleObject(answer,0);
            if(status==WAIT_TIMEOUT)return true; // keep recording in this lane
            if(status!=WAIT_OBJECT_0||wire->complete!=wire->serial)return disconnect();
        }else if(!wait(12000))return false;
        auto blocked=kickCost+(ticks()-start);
        timing.sync(Op::Count,blocked);
        if(wire->capture)timing.detail.batch(wire->clock,Op::Count,blocked,returned,start);
        pending=false;
        observe(true);
        return true;
    }
    bool kick(){
        // Never split a single packet. Big one-shot uploads still have the
        // original 2 MiB available, and small scenes keep the single exchange.
        if(used>laneBytes){untilKick=chunkDraws;return true;}
        if(!collect(true))return false;
        if(pending){untilKick=chunkDraws/4;return true;}
        const auto start=ticks();
        if(!publish(start))return false;
        offset=laneBytes-offset;
        returned=ticks();kickCost=returned-start;pending=true;
        return true;
    }
    bool flush(Op reason=Op::Count){
        if(broken||!wire||!collect(false))return false;
        if(!used){offset=0;return true;}
        auto start=ticks();
        bool quick=loading(reason,start);
        if(!publish(start,quick))return false;
        if(quick&&wire->answer.take(timing.hz/100000)){
            if(wire->complete!=wire->serial)return disconnect();
            ++fastAnswers;dry=0;
        }else{
            if(quick&&++dry>=32){
                dry=streak=0;
                backoff=256;
            }
            if(!wait(12000))return false;
        }
        auto end=ticks();
        lastLoad=end;
        offset=0;
        timing.sync(reason,end-start);
        if(wire->capture){
            timing.detail.batch(wire->clock,reason,end-start,0,0);
            if(timing.activity&&reason==Op::Present&&SUCCEEDED(wire->result.hr))
                timing.progress(wire->metrics,wire->preparation,openings,fastAnswers);
        }
        const bool ok=observe(false);
        if(reason==Op::Reset||reason==Op::Init)polls.fill({});
        else if(reason==Op::Present)for(auto& slot:polls)if(slot.ready)slot={};
        if(reason==Op::Present||reason==Op::Reset||reason==Op::Init)deviceTest.clear();
        if(reason==Op::Test && ok && wire->result.hr==D3D_OK)deviceTest.success=end;
        states.transition(reason,wire->result.hr);
        if(reason==Op::Present&&SUCCEEDED(wire->result.hr))timing.finish(log,end);
        if(reason==Op::Reset&&SUCCEEDED(wire->result.hr)){timing.reset();log.resetPerf();}
        return true;
    }
    bool push(Op op,const Args& a,const void* bytes,U size){
        if(broken||!wire||size>batchBytes-sizeof(Packet)||(size&&!bytes))return false;
        U span=sizeof(Packet)+aligned(size);
        // Both a pending prefix and a nonzero write offset constrain the lane.
        if(used+span>((pending||offset)?laneBytes:batchBytes)&&!flush())return false;
        auto w=wire->commands+offset+used;
        Packet p{op,size,a};
        memcpy(w,&p,sizeof(p));if(size)memcpy(w+sizeof(p),bytes,size);
        used+=span;return true;
    }
public:
    using Guard=std::unique_lock<std::recursive_mutex>;
    Guard hold(){return Guard(gate);}
    // Only the single, still-unpublished Unlock for this exact view may
    // be folded into its successor. Never cross a draw, query or handoff.
    bool lastUnlock(U id)const{
        if(broken||!wire||pending||offset||used!=sizeof(Packet))return false;
        Packet p;
        memcpy(&p,wire->commands,sizeof(p));
        return p.op==Op::Unlock&&!p.bytes&&p.args[0]==id&&!p.args[1]&&!p.args[2]&&!p.args[3];
    }
    bool reopen(U id){
        if(!lastUnlock(id))return false;
        used=0;
        return true;
    }
    bool preloadActive()const{return wire&&wire->warmup;}
    HANDLE arenaHandle() const{return arena.h;}
    Log log;
    FrameMetrics timing;
    bool trace=false;
    Reply& reply(){return wire->result;}
    U primary()const{return broken?0:confirmed;}
    DWORD pid()const{return child.h?GetProcessId(child):0;}
    bool start(){
        if(!allowed())return false;
        const std::wstring dir=folder(module)+L"\\DeskRender";
        const std::wstring path=dir+L"\\DeskRender64.exe";
        log.open(dir+L"\\client.log");
        log.say("Desk bridge x86 protocol=%u client=%lu",version,GetCurrentProcessId());
        SECURITY_ATTRIBUTES sa{sizeof(sa),nullptr,TRUE};
        shared.reset(CreateFileMappingW(INVALID_HANDLE_VALUE,&sa,PAGE_READWRITE,0,sizeof(Shared),nullptr));
        arena.reset(CreateFileMappingW(INVALID_HANDLE_VALUE,&sa,PAGE_READWRITE|SEC_RESERVE,0,arenaBytes,nullptr));
        command.reset(CreateEventW(&sa,FALSE,FALSE,nullptr));
        answer.reset(CreateEventW(&sa,FALSE,FALSE,nullptr));
        cancel.reset(CreateEventW(&sa,TRUE,FALSE,nullptr));
        Handle parent(OpenProcess(SYNCHRONIZE,TRUE,GetCurrentProcessId()));
        HANDLE handles[]={shared,arena,command,answer,parent,cancel};
        for(auto h:handles)if(!h)return false;
        if(!view.map(shared,sizeof(Shared)))return false;
        wire=(Shared*)view.p;
        wire->signature=magic;wire->revision=version;wire->client=GetCurrentProcessId();
        wire->debug=option(L"-desk-maps")?2:(option(L"-desk-trace")?1:0);
        trace=wire->debug>1;
        timing.trace=wire->debug!=0;
        if(option(L"-desk-frames"))timing.record(dir,option(L"-desk-replay"),option(L"-desk-activity"));
        wire->capture=timing.extended;
        // No spinning for HD streaming, small CPU sets or diagnostic tracing.
        DWORD_PTR affinity=0,system=0;
        multi=!option(L"-desk-hd")&&!wire->debug&&
            GetProcessAffinityMask(GetCurrentProcess(),&affinity,&system)&&
            std::bitset<sizeof(DWORD_PTR)*8>(affinity).count()>=4;
        wire->warmup=option(L"-desk-warmup")&&!option(L"-desk-vulkan")&&!option(L"-desk-hd");
        Attributes attrs;
        if(!attrs.init(handles,sizeof(handles)))return false;
        std::wstring line=L"\""+path+L"\" --desk-child";
        for(auto h:handles)line+=L" "+std::to_wstring(HandleToULong(h));
        if(option(L"-desk-vulkan"))line+=L" --desk-vulkan";
        if(option(L"-desk-hd"))line+=L" --desk-hd";
        STARTUPINFOEXW si{};
        si.StartupInfo.cb=sizeof(si);
        si.StartupInfo.dwFlags=STARTF_USESHOWWINDOW;si.StartupInfo.wShowWindow=SW_HIDE;
        si.lpAttributeList=attrs.list;
        PROCESS_INFORMATION pi{};
        if(!CreateProcessW(path.c_str(),line.data(),nullptr,nullptr,TRUE,
                EXTENDED_STARTUPINFO_PRESENT|CREATE_NO_WINDOW,nullptr,dir.c_str(),&si.StartupInfo,&pi)){
            log.say("x64 host could not start error=%lu",GetLastError());return false;
        }
        child.reset(pi.hProcess);CloseHandle(pi.hThread);
        for(auto h:handles)SetHandleInformation(h,HANDLE_FLAG_INHERIT,0);
        if(!wait(12000))return false;
        if(wire->host!=pi.dwProcessId)return disconnect();
        log.say("connected host=%lu channel=%zu bytes",pi.dwProcessId,sizeof(Shared));
        log.background(timing.file.h!=nullptr);
        return true;
    }
protected:
    // Called with gate held, including through Session's resource bindings.
    HRESULT queue(Op op,const Args& args,const void* bytes=nullptr,U size=0){
        if(broken||!wire)return D3DERR_DEVICELOST;
        if(op==Op::Release||op==Op::Issue){
            auto& slot=polls[args[0]%polls.size()];
            if(slot.id==args[0])slot={};
        }
        if(states.redundant(op,args)){++timing.skipped;return D3D_OK;}
        if(push(op,args,bytes,size)){
            if((op==Op::RT&&!args[0])||op==Op::Apply||(op==Op::Release&&args[0]==confirmed))confirmed=0;
            if((op==Op::Indexed||op==Op::Draw)&&--untilKick==0&&!kick())return D3DERR_DEVICELOST;
            return D3D_OK;
        }
        states.clear();deviceTest.clear();return D3DERR_DEVICELOST;
    }
public:
    HRESULT post(Op op,Args args={},const void* bytes=nullptr,U size=0){
        auto lk=hold();return queue(op,args,bytes,size);
    }
    HRESULT ask(Op op,Args args={},const void* bytes=nullptr,U size=0){
        auto lk=hold();
        if(op==Op::Test && !broken && deviceTest.fresh(ticks(),timing.hz)){
            ++timing.skipped;return D3D_OK;
        }
        if(!push(op,args,bytes,size)||!flush(op))return D3DERR_DEVICELOST;
        return reply().hr;
    }
    HRESULT issue(U id,U flags,U type){
        auto lk=hold();
        auto hr=queue(Op::Issue,{id,flags});
        if(hr==D3D_OK&&type==D3DQUERYTYPE_OCCLUSION&&flags==D3DISSUE_END)
            polls[id%polls.size()]={id,0,false};
        return hr;
    }
    HRESULT occlusion(U id,void* data){
        auto lk=hold();
        if(broken||!wire)return D3DERR_DEVICELOST;
        auto& slot=polls[id%polls.size()];
        if(slot.id==id&&slot.ready){
            memcpy(data,&slot.value,sizeof(U));slot={};
            ++timing.skipped;++combined;return S_OK;
        }
        U peers[pollLimit],n=0;
        for(auto& row:polls)if(row.id&&row.id!=id&&!row.ready){
            peers[n++]=row.id;
            if(n==pollLimit)break;
        }
        const auto before=failures;
        auto hr=ask(Op::Result,{id,sizeof(U),0},peers,n*sizeof(U));
        if(hr!=S_OK)return hr;
        auto& batch=reply().value<PollReply>();
        memcpy(data,&batch.value,sizeof(U));
        if(slot.id==id)slot={};
        if(before==failures && reply().v[0]<=n)for(U i=0;i<reply().v[0];++i){
            auto& row=batch.rows[i];
            auto& dst=polls[row.id%polls.size()];
            if(row.id && dst.id==row.id){dst.value=row.value;dst.ready=true;}
        }
        return hr;
    }
    template<typename T> HRESULT write(Op op,Args args,const T* p){
        return p?post(op,args,p,sizeof(T)):bad;
    }
    template<typename T> HRESULT read(Op op,Args args,T* p){
        if(!p)return bad;
        auto lk=hold();
        auto hr=ask(op,args);if(SUCCEEDED(hr))*p=reply().value<T>();
        return hr;
    }
    template<typename T> HRESULT copyOut(Op op,Args args,T* p,U n){
        if(!p || n>replyBytes/sizeof(T))return bad;
        auto lk=hold();
        auto hr=ask(op,args);if(hr==S_OK)memcpy(p,reply().data,n*sizeof(T));return hr;
    }
    U number(Op op,Args args={},U fallback=0){
        auto lk=hold();return SUCCEEDED(ask(op,args))?reply().v[0]:fallback;
    }
#ifdef DESK_CHANNEL_PROBE
    bool sendProbe(){return !pending&&used&&used<=laneBytes&&kick()&&pending;}
    bool takeProbe(){return pending&&collect(false);}
    bool timeoutProbe(){return !wait(25)&&WaitForSingleObject(child,0)==WAIT_OBJECT_0;}
#endif
    ~Channel(){
        if(openings)log.say("handoff offers=%llu requests=%llu answers=%llu",openings,immediate,fastAnswers);
        log.finish();
        // Flush the last partial trace block directly after the writer released the file.
        timing.drain(&log);
        if(timing.trace)log.say("combined queries=%llu",combined);
        timing.summary(log);
        if(child.h){
            const bool quit=!broken&&ask(Op::Quit)==S_OK;
            if(!quit||WaitForSingleObject(child,3000)!=WAIT_OBJECT_0){
                if(WaitForSingleObject(child,0)!=WAIT_OBJECT_0)disconnect();
            }else{
                DWORD code=0;
                if(GetExitCodeProcess(child,&code)&&code==0&&timing.frames&&timing.width&&timing.height)log.confirm(pid());
            }
        }
    }
};
} // namespace desk
