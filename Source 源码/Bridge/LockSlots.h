// Most texture locks are released before the next one. Keep the first
// record on the device. Only simultaneous locks allocate tree nodes.
// Neither the inline lock nor any additional mapping may move while live.
#pragma once
#include "Protocol.h"
#include <map>
#include <optional>
namespace desk {
using LockKey=std::array<U,3>;
template<class V> class LockSlots {
    using Storage=std::map<LockKey,V>;
    std::optional<V> one;
    LockKey current{};
    Storage others;
public:
    bool empty()const noexcept{return !one&&others.empty();}
    V* find(const LockKey& key){
        if(one&&key==current)return &*one;
        if(others.empty())return nullptr;
        auto it=others.find(key);
        return it==others.end()?nullptr:&it->second;
    }
    V* insert(const LockKey& key){
        if(!one){
            if(!others.empty()&&others.count(key))return nullptr;
            current=key;
            return &one.emplace();
        }
        if(key==current)return nullptr;
        auto r=others.try_emplace(key);
        return r.second?&r.first->second:nullptr;
    }
    void erase(const LockKey& key){
        if(one&&current==key)one.reset();
        else others.erase(key);
    }
    // Keys are ordered by resource, then by level and face.
    template<class F> void forget(const LockKey& start,F release){
        if(one&&current[0]==start[0]){
            release(*one);one.reset();
        }
        if(others.empty())return;
        auto it=others.lower_bound(start);
        while(it!=others.end()&&it->first[0]==start[0]){
            release(it->second);
            it=others.erase(it);
        }
    }
    void clear(){one.reset();others.clear();}
};
} // namespace desk
