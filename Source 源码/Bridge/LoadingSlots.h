// D3D9 only. Queue shapes, never a texture, its pixels, an ID or a device.
// A slot is drawable only after RedrawCopies::fill has copied all new levels.
#pragma once
#include "Protocol.h"

namespace desk {
class LoadingSlots {
public:
    using Key=std::array<U,4>;
    struct Shape { Key key;U bytes; };
    static constexpr U minCount=384,capacity=1536;
private:
    enum class Phase { Collect, Waiting, Preparing, Done };
    Phase phase=Phase::Collect;
    std::vector<Shape> shapes;
    Wide observed=0,through=0,deadline=0,lastDraws=0,slice=0,total=0,work=0;
    Wide peak=0,rest=0,batches=0,resumes=0,retiredAt=0;
    U strikes=0;
    const char* reason="waiting";
    static Wide rate(){
        LARGE_INTEGER value{};
        QueryPerformanceFrequency(&value);
        return Wide(value.QuadPart);
    }
    const Wide hz=rate();

    void waitForLoad(Wide now){
        // Returning to a menu can look like the first half of a map switch.
        // Wait for a later frame that actually creates many new textures.
        phase=Phase::Waiting;reason="waiting-load";deadline=now+45*hz;
    }
public:
    void stop(const char* why="cancel"){
        if(phase!=Phase::Done)reason=why;
        phase=Phase::Done;shapes.clear();
    }
    void report(Log& log,Wide reserved)const{
        log.say("slots batches=%llu resumed=%llu waiting=%u",batches,resumes,
            phase==Phase::Waiting?U(shapes.size()):0u);
        log.say("slots prepared=%llu end=%s slow=%u peakUs=%llu totalUs=%llu",reserved,reason,strikes,
            hz?peak*1000000/hz:0,hz?total*1000000/hz:0);
    }
    void cancel(){
        if(phase==Phase::Collect)shapes.clear();
        else stop();
    }
    void remember(Wide frame,const Key& key,U bytes){
        if(phase!=Phase::Collect)return;
        if(observed!=frame){observed=frame;shapes.clear();}
        if(shapes.size()>=capacity)return;
        try{shapes.push_back({key,bytes});}
        catch(const std::bad_alloc&){stop("memory");}
    }
    // Invoked only on normal expiry, immediately before releasing real slots.
    // Count only retirements of used copies. Unused blanks cannot rearm us.
    template<class Map> void expired(const Map& vacant,Wide retired,Wide now){
        if(!hz||strikes>=2||peak>=hz/50||vacant.size()<minCount||retired<=retiredAt||
           retired-retiredAt<minCount||
           phase==Phase::Preparing||phase==Phase::Waiting)return;
        retiredAt=retired;
        shapes.clear();
        try{
            shapes.reserve(capacity);
            for(const auto& slot:vacant){
                if(shapes.size()==capacity)break;
                shapes.push_back({slot.first,slot.second.bytes});
            }
        }catch(const std::bad_alloc&){stop("memory");return;}
        ++resumes;waitForLoad(now);
    }
    void present(Wide frame,Wide draws,bool allowed,U made,Wide now=ticks()){
        const Wide delta=draws-lastDraws;lastDraws=draws;
        if(phase==Phase::Done)return;
        slice=0;
        if(!allowed||delta>192||!hz){
            if(phase==Phase::Collect)shapes.clear();
            else stop(allowed?"draws":"inactive");
            return;
        }
        if(phase==Phase::Collect){
            if(shapes.size()>=minCount&&observed+1==frame)waitForLoad(now);
            else shapes.clear();
            return;
        }
        if(now>=deadline){stop("elapsed");return;}
        if(phase==Phase::Waiting){
            if(made<32)return;
            phase=Phase::Preparing;reason="preparing";++batches;
            // Long pauses between Presents during loading are not work.
            // Keep the same per-slice and total device time caps per burst.
            through=frame+40;deadline=now+6*hz;work=rest=0;
        }else if(frame>through)stop("elapsed");
        else if(rest){--rest;slice=hz;}
    }
    bool ready()const{return phase==Phase::Preparing&&!shapes.empty()&&slice<hz/100;}
    bool take(Shape& next){
        if(!ready())return false;
        if(ticks()>=deadline){stop("elapsed");return false;}
        next=shapes.back();shapes.pop_back();
        return true;
    }
    void spent(Wide elapsed){
        slice+=elapsed;total+=elapsed;work+=elapsed;
        peak=std::max(peak,elapsed);
        if(elapsed>=hz/125){
            // Never interrupt a device call. Skip the following Present
            // after one slow return and stop on the second or any 20 ms call.
            if(++strikes>=2||elapsed>=hz/50){stop("slow");return;}
            slice=hz;rest=1;
        }
        if(shapes.empty())stop("done");
        else if(work>=hz/6)stop("budget");
    }
};
}
