// Portable test double for the OpenVR functions used by Controller.h.
// No SteamVR installation, driver or physical device required.
#include <cassert>
#include <cstdint>
#include <cstdio>
#include <cwchar>
#include <cstring>
#include <string>
#include <map>
#include <cmath>
using DWORD=uint32_t;
constexpr int MAX_PATH=260,CP_UTF8=65001;
int WideCharToMultiByte(int,int,wchar_t* in,int,char* out,int n,void*,void*){
    return snprintf(out,n,"%ls",in);
}
using VRActionHandle_t=uint64_t;
using VRInputValueHandle_t=uint64_t;
struct VRActiveActionSet_t { uint64_t ulActionSet; };
struct Axis {float x,y;};
struct VRControllerState_t { uint64_t ulButtonPressed; Axis rAxis[5]; };
struct InputAnalogActionData_t { bool bActive; float x,y; };
struct InputDigitalActionData_t { bool bActive,bState; };
struct VR_IVRInput_FnTable {
    std::map<std::string,uint64_t> ids;
    std::map<uint64_t,int> bound;
    int updates=0;
    bool fail=false;
    uint64_t pressed=0,error=0;
    float amount=0.9f;
    int SetActionManifestPath(char* path){
        assert(std::string(path)=="VR\\pad-actions.json");return 0;
    }
    int GetActionSetHandle(char* path,uint64_t* set){
        assert(std::string(path)=="/actions/shelter"); *set=1;return 0;
    }
    int GetActionHandle(char* path,uint64_t* dst){
        const std::string prefix="/actions/shelter/in/";
        assert(std::string(path).find(prefix)==0);
        *dst=ids.size()+1;
        ids.emplace(path+prefix.size(),*dst);return 0;
    }
    int GetInputSourceHandle(char* s,uint64_t* out){
        *out=std::string(s)=="/user/hand/left"?1:2;return 0;
    }
    int UpdateActionState(VRActiveActionSet_t* s,int,int n){
        assert(n==1 && s->ulActionSet==1);++updates;return fail;
    }
    int GetDigitalActionData(uint64_t id,InputDigitalActionData_t* data,int,uint64_t h){
        data->bActive=bound.count(id) && (!h || h==uint64_t(bound.at(id)));
        data->bState=id==pressed;return id==error;
    }
    int GetAnalogActionData(uint64_t id,InputAnalogActionData_t* data,int,uint64_t h){
        data->bActive=bound.count(id) && h==uint64_t(bound.at(id));
        if(pressed==id){data->x=amount;data->y=0.5f;}
        return id==error;
    }
};
#include "Controller.h"
int main(int argc,char** argv){
    VR_IVRInput_FnTable api;
    wchar_t path[MAX_PATH]=L"VR\\ShelterVRG3.dll";
    pad::bind(&api,path,nullptr);
    assert(pad::input==&api && api.ids.size()==14);
    for(int i=1;i<argc;i++){
        std::string a=argv[i];
        api.bound[api.ids.at(a.substr(1))]=a.front()=='L'?1:2;
    }
    VRControllerState_t l{},r{};
    bool pause=false;
    auto sample=[&](const char* name){
        api.pressed=name?api.ids.at(name):0;
        int old=api.updates;
        assert(pad::readPair(l,r,pause));
        assert(api.updates==old+1);
        return pad::pair(l,r,pause);
    };
    assert(!sample(nullptr).buttons);
    auto move=sample("walk");
    assert(move.x>.8 && move.y<-.3 && !move.look);
    auto orbit=sample("orbit");
    assert(orbit.look>.8 && orbit.pitch<-.3 && !orbit.x);
    assert(sample("slow").move>.8 && sample("fast").move<-.8);
    assert(sample("ok").buttons==1 && sample("back").buttons==2);
    if(api.bound.count(api.ids.at("pause"))){
        assert(sample("pause").buttons==128 && sample("pause").buttons==128);
        assert(!sample(nullptr).buttons);
        assert(sample("recenter").buttons==768 && sample("recenter").buttons==768);
        assert(!sample(nullptr).buttons);
    }else{
        // Sense taps pause on release. A hold stays with the system.
        pad::Options opts{};
        opts.feed(false,100);opts.feed(true,120);opts.feed(false,180);
        sample(nullptr);
        assert(pad::pair(l,r,opts.consume(180)).buttons==128 && !opts.consume(181));
        for(int t=220;t<=670;t+=50)opts.feed(true,t);
        opts.feed(false,700);assert(!opts.consume(700));
    }
    if(api.bound.count(api.ids.at("leftclick"))){
        assert(sample("leftclick").buttons==256 && sample("rightclick").buttons==512);
    }
    api.bound.erase(api.ids.at("leftgrip"));
    api.error=api.ids.at("rightgrip");
    assert(sample("ok").buttons==1);
    api.error=api.ids.at("walk");
    assert(sample("walk").x==0 && sample("back").buttons==2);
    api.error=0;api.amount=NAN;
    assert(sample("walk").x==0);
    api.fail=true;
    assert(!pad::readPair(l,r,pause) && !pause);
    api.fail=false;api.bound.clear();
    assert(!pad::readPair(l,r,pause));
}
