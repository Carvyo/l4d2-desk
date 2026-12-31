// CPU-only x86/x64 tests. No graphics device or game process is opened.
// Only this test translation unit interposes the two calls in WriteQueue.
// Refuse the real thread-creation site without starting a worker. Count only
// calls by the current thread, so successful background writes are independent.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <process.h>
#undef NOMINMAX
#undef WIN32_LEAN_AND_MEAN
namespace queueFault {
thread_local bool deny=false;
thread_local unsigned refused=0,writes=0;
uintptr_t __cdecl start(void* attr,unsigned stack,unsigned (__stdcall* entry)(void*),
                        void* arg,unsigned flags,unsigned* tid){
    if(deny){++refused;return 0;}
    return _beginthreadex(attr,stack,entry,arg,flags,tid);
}
BOOL WINAPI write(HANDLE file,LPCVOID data,DWORD n,LPDWORD count,LPOVERLAPPED ov){
    ++writes;
    return WriteFile(file,data,n,count,ov);
}
}
#define _beginthreadex queueFault::start
#define WriteFile queueFault::write
#include "../Bridge/Protocol.h"
#undef WriteFile
#undef _beginthreadex
#include "../Bridge/FrameMetrics.h"
#include "../Bridge/Channel.h"
#include <cstdlib>

namespace {
using namespace desk;
unsigned checks=0;
void test(bool pass,const char* condition,int line){
    ++checks;
    if(!pass){
        std::fprintf(stderr,"WriteQueue:%d failed: %s\n",line,condition);
        std::fflush(stderr);
        std::_Exit(1);
    }
}
#define CHECK(expr) test(bool(expr),#expr,__LINE__)

struct HeaderShape { HANDLE file; DWORD bytes; };
constexpr DWORD header=DWORD(sizeof(HeaderShape)),room=32u*1024,largeRoom=256u*1024;

unsigned __stdcall watch(void* stop){
    if(WaitForSingleObject(stop,16000)!=WAIT_OBJECT_0){
        std::fputs("WriteQueue timed out in test process\n",stderr);
        std::fflush(stderr);
        std::_Exit(124);
    }
    return 0;
}
template<class Try>void waitUntil(Try succeeds){
    ULONGLONG end=GetTickCount64()+2500;
    while(!succeeds()){
        if(GetTickCount64()>=end){CHECK(false);return;}
        Sleep(1);
    }
}
// The only filesystem operations use fresh, delete-on-close test files beside
// the test executable. Never truncate a pre-existing file.
HANDLE temporary(){
    static unsigned number=0;
    auto name=folder()+L"\\queue-test-"+std::to_wstring(GetCurrentProcessId())+
               L"-"+std::to_wstring(++number)+L".tmp";
    auto h=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE|DELETE,0,nullptr,CREATE_NEW,
        FILE_ATTRIBUTE_TEMPORARY|FILE_FLAG_DELETE_ON_CLOSE|FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
    CHECK(h!=INVALID_HANDLE_VALUE);
    return h;
}
std::string contents(HANDLE h){
    LARGE_INTEGER size{};
    CHECK(GetFileSizeEx(h,&size)&&size.QuadPart>=0&&size.QuadPart<1024*1024);
    CHECK(SetFilePointerEx(h,{},nullptr,FILE_BEGIN));
    std::string value(size_t(size.QuadPart),'\0');
    DWORD bytes=0;
    CHECK(ReadFile(h,value.data(),DWORD(value.size()),&bytes,nullptr)&&bytes==value.size());
    return value;
}
std::string rows(const std::string& text){
    // Strip timestamps only after checking punctuation, digits and CRLF.
    std::string out;
    for(size_t pos=0;pos<text.size();){
        const auto end=text.find("\r\n",pos);
        CHECK(end!=std::string::npos&&end>=pos+13&&end-pos<1024);
        for(unsigned j=0;j<13;++j){
            const char c=text[pos+j];
            CHECK((j==2||j==5)?c==':':j==8?c=='.':j==12?c==' ':c>='0'&&c<='9');
        }
        out.append(text,pos+13,end-(pos+13));out+='\n';pos=end+2;
    }
    return out;
}

struct Memory {
    std::string text;
    std::vector<DWORD> calls;
    DWORD chunk=0;
    enum Mode {ok,zero,tooMuch,fail,afterPartial} mode=ok;
    static BOOL WINAPI write(HANDLE dest,LPCVOID data,DWORD length,LPDWORD count,LPOVERLAPPED){
        auto& m=*static_cast<Memory*>(dest);
        m.calls.push_back(length);
        if(m.mode==zero){*count=0;return TRUE;}
        if(m.mode==tooMuch){*count=length+1;return TRUE;}
        if(m.mode==fail||(m.mode==afterPartial&&m.calls.size()==2))return FALSE;
        *count=m.chunk?std::min(length,m.chunk):length;
        m.text.append(static_cast<const char*>(data),*count);
        return TRUE;
    }
};
void directAndErrors(){
    Memory m;
    m.chunk=2;
    CHECK(WriteQueue::direct(&m,"A\0BCD",5,Memory::write));
    CHECK(m.text==std::string("A\0BCD",5)&&m.calls==std::vector<DWORD>({5,3,1}));
    for(auto mode:{Memory::zero,Memory::tooMuch,Memory::fail,Memory::afterPartial}){
        m={};m.mode=mode;m.chunk=2;
        CHECK(!WriteQueue::direct(&m,"abcde",5,Memory::write));
        CHECK(m.calls.size()==(mode==Memory::afterPartial?2u:1u));
    }
    WriteQueue q;
    CHECK(!q.active()&&q.close()==0&&!q.start(false,nullptr));
    CHECK(!q.append(&m,"x",1));
    CHECK(q.start(false,Memory::write)&&!q.start(true,Memory::write));
    CHECK(!q.append(nullptr,"x",1)&&!q.append(INVALID_HANDLE_VALUE,"x",1));
    CHECK(!q.append(&m,nullptr,1)&&!q.append(&m,"x",0)&&!q.append(&m,"x",MAXDWORD));
    Memory brokenSinks[4],good;
    brokenSinks[0].mode=Memory::zero;brokenSinks[1].mode=Memory::tooMuch;
    brokenSinks[2].mode=Memory::fail;brokenSinks[3].mode=Memory::afterPartial;brokenSinks[3].chunk=2;
    for(auto& sink:brokenSinks)CHECK(q.append(&sink,"abcde",5));
    good.chunk=3;
    CHECK(q.append(&good,"trailing",8));
    CHECK(q.close()==4&&!q.active()&&q.close()==0);
    CHECK(brokenSinks[3].text=="ab"&&good.text=="trailing"&&good.calls.size()==3);
    CHECK(q.start(true,Memory::write));
    CHECK(q.append(&good,"!",1));
    CHECK(q.close()==0&&good.text=="trailing!");
}

void splitFailure(){
    WriteQueue q;
    Memory prefix,wrapped,next;
    wrapped.mode=Memory::afterPartial;
    CHECK(q.start(false,Memory::write));
    std::string padding(room-2*header-2,'P');
    CHECK(q.append(&prefix,padding.data(),DWORD(padding.size())));
    // Only the last two payload bytes before the wrap can be written.
    // The second fragment fails. The consumer must still retire that record.
    waitUntil([&]{return q.append(&wrapped,"abcde",5);});
    waitUntil([&]{return q.append(&next,"tail",4);});
    CHECK(q.close()==1&&q.close()==0);
    CHECK(prefix.text==padding&&wrapped.calls==std::vector<DWORD>({2,3}));
    CHECK(wrapped.text=="ab"&&next.text=="tail");
}

void wrap(bool trace){
    WriteQueue q;Memory dest;
    const DWORD capacity=trace?largeRoom:room;
    CHECK(q.start(trace,Memory::write));
    CHECK(!q.append(&dest,"x",capacity-header+1));
    DWORD pos=0,seq=0;
    std::string expected;
    std::vector<DWORD> chunks;
    auto emit=[&](DWORD n){
        std::string bytes(n,'\0');
        ++seq;
        for(DWORD k=0;k<n;++k)bytes[k]=char((k+seq*17u)&255u);
        expected+=bytes;
        const DWORD left=capacity-((pos+header)%capacity);
        chunks.push_back(std::min(n,left));
        if(n>left)chunks.push_back(n-left);
        waitUntil([&]{return q.append(&dest,bytes.data(),n);});
        std::fill(bytes.begin(),bytes.end(),'X'); // The producer no longer owns the queued copy.
        pos=(pos+header+n)%capacity;
    };
    auto seek=[&](DWORD target){
        DWORD span=(target+capacity-pos)%capacity;
        if(span&&span<=header){
            emit(header+1);span=(target+capacity-pos)%capacity;
        }
        if(span)emit(span-header);
        CHECK(pos==target);
    };
    emit(capacity-header);CHECK(pos==0);
    if(!trace){
        // Every possible split of the private {HANDLE,DWORD} header.
        for(DWORD i=1;i<header;++i){seek(capacity-i);emit(9);}
        // Data starting exactly at zero, ending exactly at capacity and all
        // splits of a seven-byte payload. Compare underlying write sizes too.
        for(DWORD i=0;i<=7;++i){seek(capacity-header-i);emit(7);}
    }
    seek(capacity-1);emit(31);emit(5);
    CHECK(q.close()==0&&dest.text==expected&&dest.calls==chunks);
}

// A private hook, fixed before starting the one consumer and cleared after join.
struct Gate {
    Handle entered{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    Handle permit{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    Handle csvDone{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    std::atomic<bool> timedOut{false};
    std::atomic<DWORD> writer{0};
    static inline Gate* current=nullptr;
    Gate(){
        CHECK(entered.h&&permit.h&&csvDone.h&&!current);
        current=this;
    }
    ~Gate(){current=nullptr;}
    static BOOL WINAPI write(HANDLE dest,LPCVOID ptr,DWORD n,LPDWORD wrote,LPOVERLAPPED ov){
        Gate& g=*current;
        if(!g.writer){
            g.writer=GetCurrentThreadId();
            SetEvent(g.entered);
            if(WaitForSingleObject(g.permit,3500)!=WAIT_OBJECT_0){
                g.timedOut.store(true);return FALSE;
            }
        }
        if(n==4&&!memcmp(ptr,"FAIL",4))return FALSE;
        BOOL ok=WriteFile(dest,ptr,n,wrote,ov);
        if(n==4&&!memcmp(ptr,"CSV\n",4))SetEvent(g.csvDone);
        return ok;
    }
    void blocked(){
        CHECK(WaitForSingleObject(entered,2000)==WAIT_OBJECT_0);
        CHECK(writer!=GetCurrentThreadId());
    }
    void release(){
        // A blocking producer would only get here after the worker timed out.
        CHECK(!timedOut.load()&&WaitForSingleObject(permit,0)==WAIT_TIMEOUT);
        CHECK(SetEvent(permit));
    }
};
void overload(bool resume){
    Gate gate;
    Handle csv{temporary()};
    Log log;log.file.reset(temporary());
    CHECK(log.sink.start(false,Gate::write));
    const std::string before="before\r\n";
    log.publish(before.data(),DWORD(before.size()));
    gate.blocked();
    CHECK(log.send(log.file,"FAIL",4)); // A real failed record must be reported once.
    const DWORD available=room-(header+DWORD(before.size()))-(header+4);
    // Leave room for a short line, but not for the pending reset marker.
    std::string filler(available-header-(header+4),'x');
    std::string pending=filler;
    CHECK(log.send(log.file,pending.data(),DWORD(pending.size())));
    std::fill(pending.begin(),pending.end(),'!'); // The blocked sink must still see the original bytes.
    log.resetPerf();log.resetPerf();
    CHECK(log.boundarySize&&log.dropped==0);
    log.publish("X",1);
    {
        Log::Sample sample(log);
        sample.say("session blocked");
        sample.say("perf blocked");
    }
    CHECK(log.dropped==2&&log.boundarySize);
    log.raw(csv,"CSV\n",4);
    CHECK(log.lostTrace==0);
    log.raw(csv,"lost\n",5);
    CHECK(log.lostTrace==1&&!log.sink.append(log.file,"Z",1));
    CHECK(WaitForSingleObject(gate.csvDone,0)==WAIT_TIMEOUT);
    gate.release();
    if(resume){
        CHECK(WaitForSingleObject(gate.csvDone,2500)==WAIT_OBJECT_0);
        log.say("restored %u",7u);
        CHECK(!log.boundarySize&&log.dropped==2);
    }
    log.finish();log.finish();
    CHECK(!log.confirm(1234));
    CHECK(!log.sink.active()&&!log.boundarySize&&!log.dropped&&!log.lostTrace);
    CHECK(!gate.timedOut.load()&&contents(csv)=="CSV\n");
    const auto result=contents(log.file),prefix=before+filler;
    CHECK(result.compare(0,prefix.size(),prefix)==0);
    auto wanted=std::string("perf-reset\n")+(resume?"restored 7\n":"")+
                "writer dropped=2 traceLost=1 writeErrors=1\n";
    CHECK(rows(result.substr(prefix.size()))==wanted);
}

void formats(){
    auto frame=std::make_unique<FrameMetrics>();
    frame->file.reset(temporary());
    frame->hz=1000000;frame->width=320;frame->height=180;frame->trace=true;
    Log log;log.file.reset(temporary());
    log.say("sync %s","opening");
    log.background(true);log.background(true);
    CHECK(log.sink.active());
    frame->finish(log,100);
    frame->sync(Op::Result,200);frame->sync(Op::Present,300);
    frame->skipped=2;frame->uploads=3;
    frame->finish(log,10100);
    frame->report(log,10100);
    frame->reset();log.resetPerf();
    frame->finish(log,30000);
    frame->sync(Op::Present,80);
    frame->finish(log,50000);
    frame->report(log,50000);
    frame->drain(&log);log.finish();log.finish();
    const std::string expected=
        "sync opening\n"
        "session frames=1 us=10000 wait=500 syncs=2 slow=0 stalls=0 size=320x180 changes=0\n"
        "perf n=1 fps10=1000 low10=0 us=10000 p99=10000 sync=500 swap=300 batches10=20 saved=2 uploads=3\n"
        "flush count/us 4:1/300 46:1/200\n"
        "perf-reset\n"
        "session frames=2 us=30000 wait=580 syncs=3 slow=1 stalls=0 size=320x180 changes=0\n"
        "perf n=1 fps10=500 low10=0 us=20000 p99=20000 sync=80 swap=80 batches10=10 saved=0 uploads=0\n"
        "flush count/us 4:1/80\n";
    CHECK(rows(contents(log.file))==expected);
    CHECK(!log.confirm(0));
    CHECK(log.confirm(1234)&&!log.confirm(1234));
    CHECK(rows(contents(log.file))==expected+"writer ok host=1234\n");
    CHECK(contents(frame->file)=="10100,10000,500,300,2,2,3,1000000\r\n50000,20000,80,80,1,0,0,1000000\r\n");
}
void replayFormat(){
    auto f=std::make_unique<FrameMetrics>();
    f->file.reset(temporary());f->hz=1000000;f->extended=true;
    Log log;
    f->finish(log,100);
    f->sync(Op::Count,80);f->sync(Op::Result,20);f->sync(Op::Present,100);
    f->detail.batch({110,840,0},Op::Count,80,150,770);
    f->detail.batch({850,860,0},Op::Result,20,0,0);
    f->detail.batch({890,970,70},Op::Present,100,0,0);
    f->detail.events=2;f->detail.pending=1;
    f->finish(log,1100);
    f->sync(Op::Present,60);f->finish(log,2100);
    f->drain();
    CHECK(contents(f->file)=="1100,1000,200,100,3,0,0,1000000,1,80,820,70,620,20,2,1\r\n"
                             "2100,1000,60,60,1,0,0,1000000,0,0,0,0,0,0,0,0\r\n");
}
void immediateClose(){
    // Exercise the empty-to-nonempty transition without producer sleeps.
    Memory dest;
    WriteQueue q;
    for(unsigned pass=0;pass<8;++pass){
        CHECK(q.start(false,Memory::write));
        for(unsigned n=0;n<120;++n)CHECK(q.append(&dest,"z",1));
        CHECK(q.close()==0&&q.close()==0);
    }
    CHECK(dest.text==std::string(8*120,'z'));
}
#include "QueueEdges.h"
#include "BoundaryTests.h"
void refuseWriter(Log& log,bool trace){
    auto n=queueFault::refused;
    queueFault::deny=true;
    log.background(trace);
    log.background(trace); // repeated request must not retry in the same session
    queueFault::deny=false;
    CHECK(queueFault::refused==n+1&&!log.sink.active()&&log.incomplete);
}
void csvHeader(EdgeFixture& x){
    auto& f=x.channel->timing;
    constexpr char headerLine[]="present_qpc,delta_us,wait_us,present_wait_us,batches,skips,uploads,hz\r\n";
    f.pos=U(sizeof(headerLine)-1);
    std::memcpy(f.csv.data(),headerLine,f.pos);
}
void noWorker(bool trace){
    EdgeFixture x(trace);
    auto& log=x.channel->log;
    auto& f=x.channel->timing;
    if(trace)csvHeader(x);
    log.say("initial");
    CHECK(rows(contents(x.log))=="initial\n");
    const auto writes=queueFault::writes;
    refuseWriter(log,trace);
    x.first();x.seconds(1);
    log.resetPerf();log.say("skipped");x.tail(1);
    CHECK(f.frames==2&&f.elapsed==1010000&&f.waited==90&&f.syncs==2);
    CHECK(log.dropped==2&&log.lostTrace==(trace?1u:0u)&&log.boundarySize);
    CHECK(!log.confirm(1234)&&queueFault::writes==writes);
    x.channel.reset();
    auto result=rows(contents(x.log));
    CHECK(result.find("initial\nperf-reset\nwriter unavailable, live samples skipped")==0);
    CHECK(occurrences(result,"writer unavailable")==1);
    CHECK(result.find("writer ok")==std::string::npos);
    CHECK(endsWith(result,std::string(trace?", trace discarded\n":"skipped\n")+
          "writer dropped=2 traceLost="+(trace?"1":"0")+" writeErrors=0\n"
          "session frames=2 us=1010000 wait=90 syncs=2 slow=1 stalls=1 size=320x180 changes=0\n"));
    CHECK(contents(x.csv).empty()); // no orphan tail after losing the first CSV block
}
void fallbackCases(){
    noWorker(false);noWorker(true);
    {
        EdgeFixture x(true);
        csvHeader(x);
        auto& log=x.channel->log;
        auto writes=queueFault::writes;
        refuseWriter(log,true);
        x.first();x.tail(0); // no periodic block lost, header and data still together
        CHECK(queueFault::writes==writes);
        log.finish();
        CHECK(!log.confirm(1234));
        x.channel.reset();
        CHECK(contents(x.csv)=="present_qpc,delta_us,wait_us,present_wait_us,batches,skips,uploads,hz\r\n"
                               "10100,10000,80,80,1,0,0,1000000\r\n");
        CHECK(occurrences(rows(contents(x.log)),"writer unavailable")==1);
    }
    {
        EdgeFixture x(true);
        csvHeader(x);
        auto& log=x.channel->log;
        log.file.reset(INVALID_HANDLE_VALUE);
        log.background(true);
        CHECK(!log.ready()&&log.sink.active());
        auto writes=queueFault::writes;
        x.first();x.seconds(1);x.tail(1);
        CHECK(queueFault::writes==writes&&!log.lostTrace);
        x.channel.reset();
        CHECK(contents(x.csv)=="present_qpc,delta_us,wait_us,present_wait_us,batches,skips,uploads,hz\r\n"
                               "1000100,1000000,10,10,1,0,0,1000000\r\n1010100,10000,80,80,1,0,0,1000000\r\n");
    }
    std::puts("PASS unavailable writer: no frame-path writes, summary retained, trace-only worker and partial tail");
}
}
int main(){
    Handle stop{CreateEventW(nullptr,TRUE,FALSE,nullptr)};
    CHECK(stop.h);
    Handle guard{reinterpret_cast<HANDLE>(_beginthreadex(nullptr,0,watch,stop.h,0,nullptr))};
    CHECK(guard.h);
    directAndErrors();splitFailure();
    wrap(false);wrap(true);
    overload(true);overload(false);
    formats();replayFormat();immediateClose();
    queueEdges();boundaryTests();fallbackCases();
    {
        Log log;
        CHECK(!log.confirm(1234));
        log.file.reset(temporary());
        log.background();CHECK(log.sink.active()&&!log.confirm(1234));
        log.finish();
        log.raw(INVALID_HANDLE_VALUE,"a",1);
        CHECK(!log.confirm(1234));
        log.finish();log.finish();
        CHECK(!log.confirm(1234)&&rows(contents(log.file))=="writer dropped=0 traceLost=1 writeErrors=0\n");
    }
    CHECK(SetEvent(stop)&&WaitForSingleObject(guard,2000)==WAIT_OBJECT_0);
    std::printf("PASS WriteQueue %s (%u checks, %lu-byte header)\n",sizeof(void*)==4?"x86":"x64",checks,header);
    return 0;
}
