#pragma once
#include "Protocol.h"

namespace desk {
// Cache only successful tests. Poll again at the next Present, on device changes,
// after any backend error, or within 8 ms even if no frames are being presented.
struct CooperativeStatus {
    Wide success=0;
    bool fresh(Wide now,Wide hz) const {
        return success && now>=success && now-success<hz/125;
    }
    void clear(){ success=0; }
};

// The channel serializes all writers. COM handles increase monotonically and are
// never recycled during the device lifetime. Do not hold graphics resources here.
class StateShadow {
    struct Slot {
        U value=0;
        bool valid=false;
        bool repeat(U v) {
            if(valid&&value==v)return true;
            valid=true;value=v;return false;
        }
    };
    struct Stream {
        Slot id;
        U offset=0,stride=0;
        bool repeat(const Args& a){
            const bool same=id.repeat(a[1])&&offset==a[2]&&stride==a[3];
            offset=a[2];stride=a[3];return same;
        }
    };
    struct Values {
        Slot states[256],samplers[16][16],stages[8][34];
        Slot textures[16],vf,ps,vs,decl,indices,freq[16];
        Stream streams[16];
    } values{};
    bool recording=false;
public:
    void clear(){values=Values{};}
    void transition(Op op,HRESULT result){
        if(op==Op::BeginState&&SUCCEEDED(result))recording=true;
        if((op==Op::EndState||op==Op::Reset||op==Op::Init)&&SUCCEEDED(result))recording=false;
        if(op==Op::BeginState||op==Op::EndState||op==Op::Init||op==Op::Reset)clear();
    }
    bool redundant(Op op,const Args& a){
        if(op==Op::Apply){clear();return false;}
        if(recording)return false; // Repeated writes are part of the captured state.
        auto& v=values;
        switch(op){
        case Op::State:
            // Drivers use POINTSIZE and ADAPTIVETESS_Y as extension commands.
            return a[0]<256 && a[0]!=D3DRS_POINTSIZE && a[0]!=D3DRS_ADAPTIVETESS_Y &&
                   v.states[a[0]].repeat(a[1]);
        case Op::Sampler:return a[0]<16 && a[1]<16 && v.samplers[a[0]][a[1]].repeat(a[2]);
        case Op::Stage:return a[0]<8 && a[1]<34 && v.stages[a[0]][a[1]].repeat(a[2]);
        case Op::Texture:return a[0]<16 && v.textures[a[0]].repeat(a[1]);
        case Op::VS:return v.vs.repeat(a[0]);
        case Op::PS:return v.ps.repeat(a[0]);
        case Op::FVF:v.decl.valid=false;return v.vf.repeat(a[0]);
        case Op::Decl:v.vf.valid=false;return v.decl.repeat(a[0]);
        case Op::Indices:return v.indices.repeat(a[0]);
        case Op::Frequency:return a[0]<16 && v.freq[a[0]].repeat(a[1]);
        case Op::Stream:return a[0]<16 && v.streams[a[0]].repeat(a);
        case Op::IndexedUP:v.indices.valid=false;[[fallthrough]];
        case Op::UP:v.streams[0].id.valid=false;return false;
        default:return false;
        }
    }
};

// Reuse a bounded set of write-only staging buffers. An outstanding lock always
// owns its bytes exclusively. Large or unusually numerous locks remain one-shot.
struct UploadPool {
    static constexpr U maxBytes=256*1024;
    struct Buffer {
        std::unique_ptr<Byte[]> bytes;
        U capacity=0;
    };
    std::array<Buffer,4> buffers{};
    U hits=0;
    Buffer take(U length){
        Buffer* best=nullptr;
        if(length<=maxBytes){
            for(auto& slot:buffers)if(slot.bytes&&slot.capacity>=length&&(!best||best->capacity>slot.capacity))best=&slot;
            if(best){++hits;return std::exchange(*best,Buffer{});}
        }
        U n=length>maxBytes?length:((length+4095)&~4095u);
        return {std::unique_ptr<Byte[]>(new(std::nothrow) Byte[n]),n};
    }
    void recycle(Buffer b){
        if(!b.bytes||b.capacity>maxBytes)return;
        auto& slot=*std::min_element(buffers.begin(),buffers.end(),[](const Buffer& i,const Buffer& j){return i.capacity<j.capacity;});
        if(slot.capacity<b.capacity)slot=std::move(b);
    }
};
}
