// D3D9 only. Keep dimensions from a dense burst of releases. No texture
// pointer, content or ID survives here. A slot becomes drawable only after
// RedrawCopies::fill has uploaded and verified every level of a new image.
#pragma once
#include "Protocol.h"

namespace desk {
class LoadingSlots {
public:
    using Key=std::array<U,4>;
    struct Shape { Key key;U bytes; };
    static constexpr U minCount=384,capacity=1536;
private:
    std::vector<Shape> shapes;
    Wide observed=0,through=0,deadline=0,lastDraws=0,slice=0,total=0;
    bool closed=false;
    U strikes=0;
    Wide peak=0,rest=0;
    const char* reason="waiting";
    static Wide rate(){
        LARGE_INTEGER value{};
        QueryPerformanceFrequency(&value);
        return Wide(value.QuadPart);
    }
    const Wide hz=rate();
public:
    // This fills only the gap before a device has its first reusable pool.
    // Later changes of map can draw on real slots returned by old images.
    void stop(const char* why="cancel"){
        if(!closed)reason=why;
        closed=true;through=0;shapes.clear();
    }
    void report(Log& log,Wide reserved)const{
        log.say("slots prepared=%llu end=%s slow=%u peakUs=%llu totalUs=%llu",reserved,reason,strikes,
            hz?peak*1000000/hz:0,hz?total*1000000/hz:0);
    }
    void cancel(){if(through)stop();else shapes.clear();}
    void remember(Wide frame,const Key& key,U bytes){
        if(closed||through)return;
        if(observed!=frame){observed=frame;shapes.clear();}
        if(shapes.size()>=capacity)return;
        try{shapes.push_back({key,bytes});}
        catch(const std::bad_alloc&){stop();}
    }
    void present(Wide frame,Wide draws,bool allowed){
        const Wide delta=draws-lastDraws;lastDraws=draws;
        if(closed)return;
        slice=0;
        if(!allowed||delta>192||!hz){
            if(through)stop(allowed?"draws":"inactive");
            else shapes.clear();
            return;
        }
        if(through){
            if(frame>through||ticks()>=deadline)stop("elapsed");
            else if(rest){--rest;slice=hz;}
        }else if(shapes.size()>=minCount&&observed+1==frame){
            through=frame+24;reason="preparing";
            deadline=ticks()+hz;
        }else shapes.clear();
    }
    bool ready()const{return through&&!shapes.empty()&&slice<hz/100;}
    bool take(Shape& next){
        if(!ready())return false;
        if(ticks()>=deadline){stop("elapsed");return false;}
        next=shapes.back();shapes.pop_back();
        return true;
    }
    void spent(Wide elapsed){
        slice+=elapsed;total+=elapsed;
        peak=std::max(peak,elapsed);
        if(shapes.empty())stop("done");
        else if(total>=hz/6)stop("budget");
        else if(elapsed>=hz/125){
            // The device call itself cannot be interrupted. Leave the
            // next Present alone after one slow return. A second one,
            // or any 20 ms call, closes this one-shot opportunity.
            if(++strikes>=2||elapsed>=hz/50)stop("slow");
            else{slice=hz;rest=1;}
        }
    }
};
}
