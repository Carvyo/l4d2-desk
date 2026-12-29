// CPU-only injections, private memory sinks and private temporary handles.
// Test the exact bytes and line structure, including every cut inside CRLF.
struct CutSink {
    std::string text;
    enum Mode { normal,failAfter,zeroAfter,failWithCount } mode=normal;
    DWORD at=0,calls=0;
    static BOOL WINAPI write(HANDLE h,LPCVOID ptr,DWORD n,LPDWORD count,LPOVERLAPPED){
        auto& self=*static_cast<CutSink*>(h);
        ++self.calls;
        *count=0;
        if(self.mode!=normal&&self.calls==1){
            if(!self.at)return FALSE;
            *count=std::min(n,self.at);
            self.text.append(static_cast<const char*>(ptr),*count);
            return self.mode==failWithCount?FALSE:TRUE;
        }
        if(self.at&&self.calls==2&&(self.mode==failAfter||self.mode==zeroAfter))
            return self.mode==zeroAfter?TRUE:FALSE;
        *count=n;
        self.text.append(static_cast<const char*>(ptr),n);
        return TRUE;
    }
};
void eachBoundary(){
    const std::string payload="12,345,678\r\n90,12,345\r\n";
    const std::string next="567,8,9012\r\n";
    unsigned cases=0;
    for(bool wrapPayload:{false,true})
    for(auto mode:{CutSink::failAfter,CutSink::zeroAfter,CutSink::failWithCount})
    for(DWORD cut=wrapPayload?1u:0u;cut<payload.size();++cut){
        CutSink prefix,damaged;
        damaged.at=cut;damaged.mode=mode;
        WriteQueue q(true);
        CHECK(q.start(false,CutSink::write));
        if(wrapPayload){
            const std::string pad(room-2*header-cut,'X');
            CHECK(q.append(&prefix,pad.data(),DWORD(pad.size())));
        }
        waitUntil([&]{return q.append(&damaged,payload.data(),DWORD(payload.size()));});
        waitUntil([&]{return q.append(&damaged,next.data(),DWORD(next.size()));});
        CHECK(q.close()==1&&q.close()==0);
        const auto expected=payload.substr(0,cut)+
            (cut&&payload[cut-1]!='\n'?"!incomplete!\r\n":"")+next;
        CHECK(damaged.text==expected);
        if(wrapPayload)CHECK(prefix.text==std::string(room-2*header-cut,'X'));
        ++cases;
    }
    std::printf("PASS %u contiguous and ring-wrap cuts: failure, zero progress, failure reporting bytes; complete LF rows preserved, partial rows invalidated\n",cases);
}

// Sequence: write two bytes, fail continuation, write one byte of the marker,
// fail marker continuation, fail next recovery attempt, finally recover.
struct RetrySink {
    std::string text;
    DWORD calls=0;
    bool terminal=false;
    static BOOL WINAPI write(HANDLE h,LPCVOID ptr,DWORD n,LPDWORD count,LPOVERLAPPED){
        auto& s=*static_cast<RetrySink*>(h);
        ++s.calls;
        *count=0;
        if(s.calls==2||(s.terminal?s.calls==3:(s.calls==4||s.calls==5)))return FALSE;
        *count=s.calls==1?std::min(n,2ul):s.calls==3?std::min(n,1ul):n;
        s.text.append(static_cast<const char*>(ptr),*count);
        return TRUE;
    }
};
void retryBoth(){
    RetrySink first,second;
    WriteQueue q(true);
    CHECK(q.start(false,RetrySink::write));
    CHECK(q.append(&first,"12,34\r\n",7));
    CHECK(q.append(&second,"56,78\r\n",7));
    CHECK(q.append(&first,"DROP1\r\n",7));
    CHECK(q.append(&second,"DROP2\r\n",7));
    CHECK(q.append(&first,"NEXT1\r\n",7));
    CHECK(q.append(&second,"NEXT2\r\n",7));
    CHECK(q.close()==4);
    CHECK(first.calls==7&&second.calls==7);
    CHECK(first.text=="12!!incomplete!\r\nNEXT1\r\n");
    CHECK(second.text=="56!!incomplete!\r\nNEXT2\r\n");
    RetrySink last;last.terminal=true;
    CHECK(q.start(false,RetrySink::write));
    CHECK(q.append(&last,"12,34\r\n",7));
    CHECK(q.close()==1);
    CHECK(last.calls==4&&last.text=="12!incomplete!\r\n");
    std::puts("PASS simultaneous partial markers: blocked rows rejected per file, both recovered separately; closing retries the final marker");
}
struct UntilJoin {
    static inline HANDLE file=nullptr,csv=nullptr;
    static inline DWORD logCalls=0,csvCalls=0;
    static BOOL WINAPI write(HANDLE h,LPCVOID ptr,DWORD n,LPDWORD count,LPOVERLAPPED ov){
        *count=0;
        if(h!=file&&h!=csv)return FALSE;
        auto& calls=h==file?logCalls:csvCalls;
        ++calls;
        if(calls!=1||n<2)return FALSE;
        return WriteFile(h,ptr,2,count,ov);
    }
};
void recoveryAtExit(){
    EdgeFixture x(true);
    auto& log=x.channel->log;
    UntilJoin::file=log.file.h;UntilJoin::csv=x.channel->timing.file.h;
    UntilJoin::logCalls=UntilJoin::csvCalls=0;
    CHECK(log.sink.start(true,UntilJoin::write));
    x.first();x.seconds(1);x.tail(1);
    CHECK(x.channel->timing.pos);
    x.channel.reset();
    CHECK(UntilJoin::logCalls==4&&UntilJoin::csvCalls==4);
    CHECK(contents(x.csv)=="10!incomplete!\r\n1010100,10000,80,80,1,0,0,1000000\r\n");
    const std::string marker="!incomplete!\r\n";
    const auto raw=contents(x.log);
    CHECK(raw.find(marker)==2);
    CHECK(rows(raw.substr(2+marker.size()))=="writer dropped=0 traceLost=0 writeErrors=2\n"
           "session frames=2 us=1010000 wait=90 syncs=2 slow=1 stalls=1 size=320x180 changes=0\n");
    std::puts("PASS repeated write denial until worker join: real ~Channel direct writes repair both streams, preserve last CSV and cumulative summary");
}
void binaryUnchanged(){
    WriteQueue q;
    CutSink dest;
    dest.at=2;dest.mode=CutSink::failAfter;
    CHECK(q.start(false,CutSink::write));
    CHECK(q.append(&dest,"a\0\rb\n",5));
    CHECK(q.append(&dest,"cd",2));
    CHECK(q.close()==1);
    CHECK(dest.text==std::string("a\0cd",4));
    std::puts("PASS raw queue remains binary-safe, no recovery bytes added");
}
void boundaryTests(){
    eachBoundary();retryBoth();recoveryAtExit();binaryUnchanged();
}
