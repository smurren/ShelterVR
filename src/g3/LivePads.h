#pragma once
#include "Controller.h"
// Live plugin only. Message-only window on the existing game message pump.
// No subclassing, background sink, competing registration or device writes.
namespace pad {
struct Endpoint {
    HANDLE id;
    DWORD seen;
    State sample;
};
// Live only. The OS gamepad API supplies the Xbox hat and an independent
// snapshot when Unity's aggregate includes idle Sony axes. Read only.
struct XboxReport {
    DWORD packet;
    WORD buttons;
    BYTE lt,rt;
    SHORT x,y,rx,ry;
};
static_assert(sizeof(XboxReport)==16,"Windows gamepad ABI");
using ReadXbox=DWORD(WINAPI*)(DWORD,XboxReport*);
static HMODULE xboxModule;
static ReadXbox readXbox;
static DWORD nextScan;
static int xboxIndex=-1;
static bool xboxAbsent;
static bool xbox(State& state,DWORD now,FILE* log){
    if(!readXbox || (xboxAbsent && LONG(now-nextScan)<0))return false;
    XboxReport r{};
    if(xboxIndex<0 || readXbox(DWORD(xboxIndex),&r)!=ERROR_SUCCESS){
        int prior=xboxIndex;
        xboxIndex=-1;
        for(int i=0;i<4;i++)if(i!=prior && readXbox(DWORD(i),&r)==ERROR_SUCCESS){
            xboxIndex=i;break;
        }
        if(!xboxAbsent || xboxIndex>=0)if(log)fprintf(log,"G4B Xbox slot=%d\n",xboxIndex);
        xboxAbsent=xboxIndex<0;
        nextScan=now+1500;
        if(xboxAbsent)return false;
    }
    state={xboxButtons(r.buttons),stick(r.x/32768.f),stick(-r.y/32768.f),
        stick(r.rx/32768.f),stick(-r.ry/32768.f),(int(r.lt)-int(r.rt))/255.f};
    return true;
}
static Endpoint pads[2];
static Options options;
static HWND target;
static bool attempted;
static HANDLE rightDevice;
static unsigned long reports[3];
static bool pairReady;
static void receive(HRAWINPUT handle){
    alignas(RAWINPUT) BYTE bytes[4096];
    UINT size=sizeof(bytes);
    UINT count=GetRawInputData(handle,RID_INPUT,bytes,&size,sizeof(RAWINPUTHEADER));
    if(count>sizeof(bytes)||count<sizeof(RAWINPUTHEADER)+8)return;
    auto& r=*reinterpret_cast<RAWINPUT*>(bytes);
    if(r.header.dwType!=RIM_TYPEHID)return;
    auto& h=r.data.hid;
    if(!h.dwSizeHid || h.dwCount>(count-sizeof(RAWINPUTHEADER)-8)/h.dwSizeHid)return;
    RID_DEVICE_INFO info{};
    info.cbSize=size=sizeof(info);
    HANDLE id=r.header.hDevice;
    if(GetRawInputDeviceInfoW(id,RIDI_DEVICEINFO,&info,&size)==UINT(-1)||info.dwType!=RIM_TYPEHID||
       info.hid.dwVendorId!=0x054c)return;
    DWORD product=info.hid.dwProductId,now=DWORD(GetMessageTime());
    for(UINT i=0;i<h.dwCount;i++){
        auto p=h.bRawData+i*h.dwSizeHid;
        if(product==0x0e46){
            if(rightDevice!=id){options={};rightDevice=id;}
            if(h.dwSizeHid==78 && p[0]==0x31 && (p[1]&15)==1){
                options.feed((p[10]&2)!=0,now);
                ++reports[2];
            }else options={};
            continue;
        }
        State s{};
        int slot=product==0x0ce6?1:0;
        auto& e=pads[slot];
        if(e.id!=id && e.id && now-e.seen<=100)continue;
        if(sony(product,p,h.dwSizeHid,s)){
            e={id,now,s};++reports[slot];
        }else if(e.id==id)e={};
    }
}
static LRESULT CALLBACK events(HWND w,UINT msg,WPARAM wp,LPARAM lp){
    if(msg==WM_INPUT && GET_RAWINPUT_CODE_WPARAM(wp)==RIM_INPUT)receive((HRAWINPUT)lp);
    if(msg==WM_KILLFOCUS || msg==WM_CANCELMODE)options={};
    if(msg==WM_INPUT_DEVICE_CHANGE && wp==GIDC_REMOVAL){
        for(auto& e:pads)if(e.id==(HANDLE)lp)e={};
        if(rightDevice==(HANDLE)lp){options={};rightDevice=nullptr;}
    }
    return DefWindowProcW(w,msg,wp,lp);
}
static constexpr wchar_t name[]=L"ShelterVR.Input.G4B";
static bool registration(HWND expected){
    RAWINPUTDEVICE devices[64];
    UINT n=64;
    UINT count=GetRegisteredRawInputDevices(devices,&n,sizeof(devices[0]));
    if(count>64)return false;
    for(UINT i=0;i<count;i++){
        auto& d=devices[i];
        if(d.usUsagePage==1 && (d.usUsage==5||!d.usUsage))return expected&&d.hwndTarget==expected;
    }
    return !expected;
}
static void start(FILE* log){
    attempted=true;
    xboxModule=LoadLibraryExW(L"xinput1_4.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(xboxModule)readXbox=reinterpret_cast<ReadXbox>(GetProcAddress(xboxModule,"XInputGetState"));
    if(log)fprintf(log,"G4B Windows gamepad API=%d\n",readXbox!=nullptr);
    WNDCLASSW wc{};
    wc.hInstance=GetModuleHandleW(nullptr);
    wc.lpfnWndProc=events;wc.lpszClassName=name;
    if(registration(nullptr)&&RegisterClassW(&wc)){
        target=CreateWindowExW(0,name,L"",0,0,0,0,0,HWND_MESSAGE,nullptr,wc.hInstance,nullptr);
        RAWINPUTDEVICE req={1,5,RIDEV_DEVNOTIFY,target};
        if(!target||!RegisterRawInputDevices(&req,1,sizeof(req))){
            if(target)DestroyWindow(target);
            target=nullptr;
            UnregisterClassW(name,wc.hInstance);
        }
    }
    if(log)fprintf(log,"G4B foreground reports enabled=%d\n",target!=nullptr);
}
static void stop(FILE* log){
    if(log)fprintf(log,"G4B reports ds4=%lu dual=%lu options=%lu\n",reports[0],reports[1],reports[2]);
    if(xboxModule){readXbox=nullptr;FreeLibrary(xboxModule);xboxModule=nullptr;}
    if(!target)return;
    if(registration(target)){
        RAWINPUTDEVICE req={1,5,RIDEV_REMOVE,nullptr};
        RegisterRawInputDevices(&req,1,sizeof(req));
    }
    DestroyWindow(target);
    UnregisterClassW(name,GetModuleHandleW(nullptr));
    target=nullptr;
}
static int sample(SystemTable* sys,FILE* log,int* dst,int eligible){
    if(!attempted)start(log);
    DWORD now=GetTickCount();
    int mask=0;
    if(!eligible){options={};pairReady=false;return 0;}
    for(int i=0;i<2;i++){
        auto& e=pads[i];
        if(e.id && now-e.seen<=100){
            memcpy(dst+6*i,&e.sample,sizeof(State));mask|=1<<i;
        }
    }
    State xboxState{};
    if(((eligible&2) || (mask&3)) && xbox(xboxState,now,log)){
        memcpy(dst+18,&xboxState,sizeof(State));
        mask|=8;
    }
    VRControllerState_t l{},r{};
    bool pause=false;
    bool valid=sys && sys->IsInputAvailable() && readPair(l,r,pause);
    if(valid!=pairReady && log)fprintf(log,"G4B paired actions=%d\n",valid);
    pairReady=valid;
    if(!valid){options={};return mask;}
    const bool optionsTap=options.consume(now);
    State s=pair(l,r,optionsTap || pause);
    memcpy(dst+12,&s,sizeof(s));return mask|4;
}
}
