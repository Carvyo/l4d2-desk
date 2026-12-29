#pragma once
#include "Objects.h"

// Only the 64-bit renderer sees this index. Never use a path from a packet,
// tree member or VTF. Only embedded members of regular local add-on VPKs are
// eligible. A directory match or a small sample is *not* a texture identity.
namespace desk {
namespace hd {
constexpr U maxLevels=14;
inline bool powerOfTwo(U x){return x&&!(x&(x-1));}
inline bool format(D3DFORMAT f){return f==D3DFMT_DXT1||f==D3DFMT_DXT3||f==D3DFMT_DXT5;}
inline bool sizeOK(U w,U h){
    return std::max(w,h)>=1024 && std::max(w,h)<=8192 && std::min(w,h)>=32 &&
        Wide(w)*h>=512*1024 && powerOfTwo(w) && powerOfTwo(h);
}
inline bool eligible(const Meta& m){
    auto& d=m.surface;
    return m.kind==Kind::Tex && d.Pool==D3DPOOL_MANAGED && !d.Usage &&
        m.levels && m.levels<=maxLevels && format(d.Format) && sizeOK(d.Width,d.Height);
}
inline U word(const Byte* p){return U(p[0])|(U(p[1])<<8);}
inline U number(const Byte* p){return word(p)|(word(p+2)<<16);}
inline bool plain(DWORD a){
    return a!=INVALID_FILE_ATTRIBUTES && !(a&(FILE_ATTRIBUTE_REPARSE_POINT|FILE_ATTRIBUTE_OFFLINE|
        FILE_ATTRIBUTE_RECALL_ON_OPEN|FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS));
}
// The game mounts both view and world models from add-ons. Common
// starting weapons may appear as one large set on the first turn. Give
// these packs a bounded first scene hint only. This never whitelists a
// path, changes eligibility, or replaces a single byte of verification.
inline bool startingGear(const char* folderName,const char* member){
    if(_stricmp(folderName,"models/w_models/weapons"))return false;
    for(auto stem:{"w_pistol","w_smg","w_pumpshotgun","w_shotgun_chrome"}){
        auto n=strlen(stem);
        if(!_strnicmp(member,stem,n)&&(member[n]=='_'||!member[n]))return true;
    }
    return !_stricmp(member,"w_shotgun");
}
struct File {
    Handle handle;
    Handle prefetch; // used only by the single background reader
    Wide bytes=0;
    bool workshop=false,starter=false;
    U images=0;
    // Device-thread hints. The reader never touches the residency policy.
    U firstScene=0;
    bool open(const std::wstring& name){
        // The handle, not the pathname, is retained. A workshop rename cannot
        // silently change the file supplying pixels. Leave writable files alone.
        handle.reset(CreateFileW(name.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,
            nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_RANDOM_ACCESS,nullptr));
        if(handle.h==INVALID_HANDLE_VALUE||GetFileType(handle)!=FILE_TYPE_DISK)return false;
        BY_HANDLE_FILE_INFORMATION info{};
        if(!GetFileInformationByHandle(handle,&info)||!plain(info.dwFileAttributes)||
           (info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY))return false;
        bytes=Wide(info.nFileSizeLow)|(Wide(info.nFileSizeHigh)<<32);
        return bytes>12 && bytes<=(Wide(8)<<30);
    }
    // Single device thread. The index and restored D3D objects are not shared
    // with the client. Use bounded reads instead of faulting an untrusted view.
    bool read(Wide at,void* dst,U count)const{
        if(at>bytes||count>bytes-at)return false;
        LARGE_INTEGER where{};where.QuadPart=LONGLONG(at);DWORD got=0;
        return SetFilePointerEx(handle,where,nullptr,FILE_BEGIN) &&
            ReadFile(handle,dst,count,&got,nullptr)&&got==count;
    }
};
struct Layer {Wide start=0;U row=0,rows=0;U bytes()const{return row*rows;}};
struct Origin {
    std::shared_ptr<File> file;
    // A session-only hint, never a replacement for a full byte match.
    mutable U usedScene=0;
    U w=0,h=0,levels=0;
    D3DFORMAT fmt=D3DFMT_UNKNOWN;
    std::array<Layer,maxLevels> data{};
    bool parse(const std::shared_ptr<File>& src,Wide at,U len){
        Byte head[80+32*8]{};
        if(len<80 || len>(128u<<20) || !src->read(at,head,std::min(len,U(sizeof(head)))))return false;
        U minor=number(head+8),hs=number(head+12);
        if(memcmp(head,"VTF\0",4)||number(head+4)!=7||minor<2||minor>5||hs<80||hs>len||
           (number(head+20)&0x4000u)||word(head+24)!=1||word(head+63)!=1)return false;
        w=word(head+16);h=word(head+18);levels=head[56];
        if(!sizeOK(w,h)||!levels||levels>maxLevels||!(std::max(w,h)>>(levels-1)))return false;
        switch(number(head+52)){
        case 13:case 20:fmt=D3DFMT_DXT1;break;
        case 14:fmt=D3DFMT_DXT3;break;
        case 15:fmt=D3DFMT_DXT5;break;
        default:return false;
        }
        Wide start=0;
        if(minor==2){
            U tw=head[61],th=head[62];
            if((tw||th) && (!tw||!th||number(head+57)!=13))return false;
            start=Wide(hs)+((tw+3)/4)*((th+3)/4)*8;
        }else{
            U n=number(head+68);
            if(n>32||80+n*8>hs)return false;
            for(U i=0;i<n;i++){
                auto entry=head+80+i*8;
                if(number(entry)!=0x30)continue;
                if(start)return false;
                start=number(entry+4);
            }
        }
        if(start<hs||start>=len)return false;
        // VTF stores the smallest image first. Source often stops its D3D
        // chain at 32x32; match exactly the levels it actually uploaded.
        for(U i=levels;i-->0;){
            Layout l=pixels(fmt,std::max(1u,w>>i),std::max(1u,h>>i));
            data[i]={at+start,l.columns*l.unit,l.rows};
            start+=data[i].bytes();
            if(start>len)return false;
        }
        file=src;
        return true;
    }
};
struct Key {
    U w,h,fmt;
    Wide first,middle;
    bool operator==(const Key& k)const{
        return w==k.w&&h==k.h&&fmt==k.fmt&&first==k.first&&middle==k.middle;
    }
};
struct KeyHash {
    size_t operator()(const Key& k)const noexcept{
        return std::hash<Wide>{}(k.first ^ (k.middle*0x9e3779b97f4a7c15ULL) ^ (Wide(k.w)<<40) ^ (Wide(k.h)<<16) ^ k.fmt);
    }
};
class Index {
    using Table=std::unordered_multimap<Key,Origin,KeyHash>;
    Table rows;
    U packs=0,attempts=0,headers=0;
    Wide dirs=0;
    DWORD started=0;
    // Stop between local reads. A slow or very large library must not turn a
    // best-effort index into a long wait for the device handshake.
    bool limited()const{return DWORD(GetTickCount()-started)>=1200;}
    static bool token(const std::vector<Byte>& tree,size_t& at,const char*& value){
        if(at>=tree.size())return false;
        value=(const char*)(tree.data()+at);
        auto end=(const char*)memchr(value,0,std::min<size_t>(4096,tree.size()-at));
        if(!end)return false;
        at+=size_t(end-value)+1;return true;
    }
    void scan(const std::wstring& path,bool workshop){
        auto f=std::make_shared<File>();
        f->workshop=workshop;
        if(!f->open(path))return;
        Byte vpk[28]{};
        if(!f->read(0,vpk,sizeof(vpk))||number(vpk)!=0x55aa1234)return;
        U ver=number(vpk+4),len=number(vpk+8),header=ver==1?12u:28u;
        if((ver!=1&&ver!=2)||!len||len>(16u<<20)||dirs+len>(128u<<20)||header+len>f->bytes)return;
        dirs+=len;
        Wide base=header+len,span=ver==2?number(vpk+12):f->bytes-base;
        if(span>f->bytes-base)return;
        std::vector<Byte> tree(len);
        if(!f->read(header,tree.data(),len))return;
        size_t pos=0;
        const char *ext,*folderName,*member;
        while(token(tree,pos,ext)&&*ext){
            bool isTexture=_stricmp(ext,"vtf")==0;
            bool isModel=_stricmp(ext,"mdl")==0;
            while(token(tree,pos,folderName)&&*folderName){
                while(token(tree,pos,member)&&*member){
                    if(tree.size()-pos<18)return;
                    const auto p=tree.data()+pos;
                    U extra=word(p+4),archive=word(p+6),offset=number(p+8),bytes=number(p+12);
                    if(word(p+16)!=0xffff || extra>tree.size()-pos-18)return;
                    pos+=18+extra;
                    if(isModel&&archive==0x7fff&&bytes&&Wide(offset)+bytes<=span&&startingGear(folderName,member))
                        f->starter=true;
                    if(!isTexture||extra||archive!=0x7fff||bytes<256*1024||Wide(offset)+bytes>span)continue;
                    if(++headers>16384||rows.size()>=8192||limited())return;
                    Origin src;
                    if(!src.parse(f,base+offset,bytes))continue;
                    auto& top=src.data[0];
                    Key key{src.w,src.h,U(src.fmt),0,0};
                    if(!f->read(top.start,&key.first,8)||
                       !f->read(top.start+Wide(top.rows/2)*top.row,&key.middle,8))continue;
                    if(f.use_count()==2)++packs;
                    ++f->images;
                    rows.emplace(key,std::move(src));
                }
            }
        }
    }
    void directory(const std::wstring& path,bool workshop){
        if(limited()||!plain(GetFileAttributesW(path.c_str())))return;
        WIN32_FIND_DATAW row{};
        HANDLE it=FindFirstFileW((path+L"\\*.vpk").c_str(),&row);
        if(it==INVALID_HANDLE_VALUE)return;
        try{
            do{
                if(attempts>=2048||headers>=16384||packs>=256||rows.size()>=8192||limited())break;
                if(!plain(row.dwFileAttributes)||(row.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY))continue;
                ++attempts;scan(path+L"\\"+row.cFileName,workshop);
            }while(FindNextFileW(it,&row));
        }catch(...){FindClose(it);throw;}
        FindClose(it);
    }
public:
    void load(const std::wstring& bin,Log& log){
        auto trim=[](const std::wstring& p)->std::wstring{auto k=p.find_last_of(L"\\");return k==p.npos?L"":p.substr(0,k);};
        auto root=trim(trim(bin));
        if(root.size()<3||root[1]!=L':'||GetDriveTypeW((root.substr(0,3)).c_str())!=DRIVE_FIXED)return;
        auto level=root+L"\\left4dead2", addons=level+L"\\addons";
        for(auto& part:{root,level,addons})if(!plain(GetFileAttributesW(part.c_str())))return;
        started=GetTickCount();
        directory(addons,false);directory(addons+L"\\workshop",true);
        log.say("hd index files=%u images=%zu ms=%lu limited=%u",packs,rows.size(),DWORD(GetTickCount()-started),unsigned(limited()));
    }
    bool empty()const{return rows.empty();}
    auto range(const Key& key)const{return rows.equal_range(key);}
};
} // hd
} // desk
