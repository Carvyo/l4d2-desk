// Exercise the real Channel destructor without starting a device, game, or child.
// Duplicate only our delete-on-close test handles to retain the bytes across ~Channel.
HANDLE edgeCopy(HANDLE source,DWORD rights=0){
    HANDLE copy=nullptr;
    CHECK(DuplicateHandle(GetCurrentProcess(),source,GetCurrentProcess(),&copy,rights,
                          FALSE,rights?0:DUPLICATE_SAME_ACCESS));
    return copy;
}
struct EdgeFixture {
    Handle log{temporary()},csv{temporary()};
    std::unique_ptr<Channel> channel=std::make_unique<Channel>();
    explicit EdgeFixture(bool record){
        channel->log.file.reset(edgeCopy(log,FILE_APPEND_DATA));
        auto& f=channel->timing;
        if(record)f.file.reset(edgeCopy(csv));
        f.hz=1000000;
        f.screen(320,180);
    }
    void first(){channel->timing.finish(channel->log,100);}
    void seconds(unsigned n){
        channel->timing.sync(Op::Present,10);
        channel->timing.finish(channel->log,100+1000000ull*n);
    }
    void tail(unsigned n){
        channel->timing.sync(Op::Present,80);
        channel->timing.finish(channel->log,10100+1000000ull*n);
    }
};
bool endsWith(const std::string& text,const std::string& suffix){
    return text.size()>=suffix.size()&&text.compare(text.size()-suffix.size(),suffix.size(),suffix)==0;
}
size_t occurrences(const std::string& text,const std::string& part){
    size_t count=0;
    for(size_t p=0;(p=text.find(part,p))!=std::string::npos;p+=part.size())++count;
    return count;
}
void edgeTail(){
    EdgeFixture x(true);
    auto& f=x.channel->timing;
    auto& log=x.channel->log;
    log.background(true);
    CHECK(log.sink.active());
    x.first();
    x.seconds(1); // a queued CSV block and sample
    CHECK(!f.pos&&f.frames==1);
    x.tail(1); // leave the second interval in the private buffer
    CHECK(f.pos>0&&f.frames==2&&f.elapsed==1010000&&f.waited==90);
    x.channel.reset(); // actual production ~Channel and ~FrameMetrics
    const auto lines=rows(contents(x.log));
    CHECK(occurrences(lines,"session frames=")==2&&occurrences(lines,"perf n=")==1);
    CHECK(endsWith(lines,"session frames=2 us=1010000 wait=90 syncs=2 slow=1 stalls=1 size=320x180 changes=0\n"));
    CHECK(lines.find("writer dropped=")==std::string::npos);
    CHECK(contents(x.csv)=="1000100,1000000,10,10,1,0,0,1000000\r\n1010100,10000,80,80,1,0,0,1000000\r\n");
    std::puts("PASS nonempty ~Channel tail: 1 queued + 1 direct CSV in order, 2 intervals, 1010000 us, wait 90 us");
}

void edgeFull(bool capture){
    Gate gate;
    EdgeFixture x(capture);
    auto& log=x.channel->log;
    auto& f=x.channel->timing;
    CHECK(log.sink.start(capture,Gate::write));
    log.say("opening");
    gate.blocked();
    x.first();
    constexpr unsigned n=1600;
    std::string expected;
    for(unsigned i=1;i<=n;++i){
        const auto lost=log.lostTrace;
        x.seconds(i);
        if(capture&&lost==log.lostTrace)expected+=std::to_string(100+1000000ull*i)+",1000000,10,10,1,0,0,1000000\r\n";
    }
    const DWORD lost=log.lostTrace,dropped=log.dropped;
    CHECK((capture?(lost>0&&lost<n):lost==0)&&dropped>0&&dropped<n);
    CHECK(!f.pos&&f.frames==n);
    x.tail(n);
    CHECK((f.pos>0)==capture&&f.frames==n+1&&f.elapsed==1600010000&&f.waited==16080);
    gate.release();
    x.channel.reset();
    CHECK(!gate.timedOut.load());
    const auto lines=rows(contents(x.log));
    const auto csv=contents(x.csv);
    if(capture)expected+="1600010100,10000,80,80,1,0,0,1000000\r\n";
    CHECK(csv==expected);
    CHECK(occurrences(lines,"perf n=")==n-dropped&&occurrences(lines,"session frames=")==n-dropped+1);
    CHECK(occurrences(lines,"writer dropped=")==1);
    CHECK(endsWith(lines,"writer dropped="+std::to_string(dropped)+" traceLost="+std::to_string(lost)+
                         " writeErrors=0\nsession frames=1601 us=1600010000 wait=16080 syncs=1601 slow=1600 stalls=1600 size=320x180 changes=0\n"));
    std::printf("PASS forced-full %uKiB queue: dropped samples=%lu CSV blocks=%lu, retained CSV rows=%lu, final 1601/1601 intervals, 1600010000 us, wait 16080 us\n",
                capture?256u:32u,dropped,lost,capture?n-lost+1:0ul);
}

// Only the queue's one writer invokes this hook. It runs on a real private file.
// Record #1 succeeds. Record #2 writes two bytes, then returns success or fails
// once with ERROR_DISK_FULL. Record #3 writes normally to the exact same handle.
struct EdgeFault {
    static inline bool fail=false;
    static inline DWORD calls=0;
    static inline HANDLE file=nullptr;
    static inline HANDLE passthrough=nullptr;
    static BOOL WINAPI write(HANDLE dst,LPCVOID ptr,DWORD n,LPDWORD wrote,LPOVERLAPPED ov){
        if(dst==passthrough)return WriteFile(dst,ptr,n,wrote,ov);
        if(dst!=file)return FALSE;
        ++calls;
        if(calls==2&&n>2)return WriteFile(dst,ptr,2,wrote,ov);
        if(calls==3&&fail){*wrote=0;SetLastError(ERROR_DISK_FULL);return FALSE;}
        return WriteFile(dst,ptr,n,wrote,ov);
    }
};
void edgeShort(bool fail){
    EdgeFixture x(false);
    auto& log=x.channel->log;
    EdgeFault::calls=0;EdgeFault::fail=fail;EdgeFault::file=log.file.h;EdgeFault::passthrough=nullptr;
    CHECK(log.sink.start(false,EdgeFault::write));
    x.first();
    x.seconds(1);x.seconds(2);x.seconds(3);
    x.tail(3); // distinguish the final summary from recovered sample #3
    x.channel.reset();
    CHECK(EdgeFault::calls==(fail?5u:4u));
    const auto raw=contents(x.log);
    const auto session3=raw.find("session frames=3 us=3000000 wait=30 ");
    CHECK(session3!=std::string::npos);
    const auto newline=raw.rfind('\n',session3);
    CHECK(newline!=std::string::npos);
    const auto prefix=session3-newline-1;
    // A timestamp at the beginning of a record is 13 bytes including its space.
    CHECK(prefix==13u);
    CHECK(occurrences(raw,"!incomplete!\r\n")==(fail?1u:0u));
    CHECK(occurrences(raw,"session frames=2 ")==(fail?0u:1u));
    CHECK(occurrences(raw,"writer dropped=0 traceLost=0 writeErrors=1\r\n")==(fail?1u:0u));
    CHECK(occurrences(raw,"session frames=")==(fail?3u:4u));
    CHECK(occurrences(raw,"perf n=")==(fail?2u:3u));
    const auto last=raw.find("session frames=4 ");
    CHECK(last!=std::string::npos&&last>=15&&raw.compare(last-15,2,"\r\n")==0);
    CHECK(rows(raw.substr(last-13))=="session frames=4 us=3010000 wait=110 syncs=4 slow=3 stalls=3 size=320x180 changes=0\n");
    if(fail){
        std::puts("PASS injected failure: damaged row marked invalid; session #3 has a clean 13-byte timestamp, writeErrors=1, direct final summary #4 complete");
    }else{
        CHECK(occurrences(rows(raw),"session frames=")==4);
        std::puts("PASS same-file short write without failure: retried remaining bytes, all periodic rows and final summary complete");
    }
}

void edgeShortCsv(){
    EdgeFixture x(true);
    auto& log=x.channel->log;
    EdgeFault::calls=0;EdgeFault::fail=true;
    EdgeFault::file=x.channel->timing.file.h;EdgeFault::passthrough=log.file.h;
    CHECK(log.sink.start(true,EdgeFault::write));
    x.first();x.seconds(1);x.seconds(2);x.seconds(3);x.tail(3);
    x.channel.reset();
    CHECK(EdgeFault::calls==5);
    CHECK(contents(x.csv)=="1000100,1000000,10,10,1,0,0,1000000\r\n"
                           "20!incomplete!\r\n"
                           "3000100,1000000,10,10,1,0,0,1000000\r\n"
                           "3010100,10000,80,80,1,0,0,1000000\r\n");
    const auto text=rows(contents(x.log));
    CHECK(endsWith(text,"writer dropped=0 traceLost=0 writeErrors=1\n"
                       "session frames=4 us=3010000 wait=110 syncs=4 slow=3 stalls=3 size=320x180 changes=0\n"));
    std::puts("PASS injected CSV failure: partial 20 explicitly invalid; next QPC 3000100 remains separate, writeErrors=1, final summary intact");
}
void edgeDeniedFinal(){
    EdgeFixture x(false);
    auto& log=x.channel->log;
    log.background(false);
    CHECK(log.sink.active());
    x.first();
    x.seconds(1);
    x.tail(1);
    log.finish(); // isolate the synchronous exit write after the queue has drained
    const auto previous=contents(x.log);
    CHECK(previous.find("session frames=1 us=1000000 ")!=std::string::npos);
    // Substitute only a read-only duplicate of this private file. This models an
    // unavailable sink for the direct final write, not a real full disk.
    log.file.reset(edgeCopy(x.log,FILE_READ_DATA));
    CHECK(log.ready()&&!log.sink.active());
    x.channel.reset();
    CHECK(contents(x.log)==previous);
    std::puts("LIMIT injected final write denial: earlier 1-interval session remains on disk out of 2 actual intervals; manager outside this test");
}
void queueEdges(){
    edgeTail();
    edgeFull(false);
    edgeFull(true);
    edgeShort(false);
    edgeShort(true);
    edgeShortCsv();
    edgeDeniedFinal();
}
