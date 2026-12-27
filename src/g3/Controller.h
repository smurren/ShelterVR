#pragma once
// Pure report transforms, shared with the synthetic fixture. Unity joystick
// order: A B X Y LB RB Back Start L3 R3. Y increases downwards.
namespace pad {
struct State {
    int buttons;
    float x,y,look,pitch,move;
};
inline float stick(float v){
    float a=v<0?-v:v;
    if(!(a>.18f && a<=1.01f))return 0;
    if(a>1)a=1;
    return (v<0?-1.f:1.f)*(a-.18f)/.82f;
}
inline float axis(int n){ return stick(float(n-128)/(n>=128?127:128)); }
// Upper bits carry menu-only directions in Windows hat order (U R D L).
inline int hat(unsigned h){
    constexpr int directions[]={1,3,2,6,4,12,8,9,0};
    return h<=8?directions[h]<<10:0;
}
inline int xboxButtons(unsigned b){
    return int((b>>12)&15) | int((b&0x300)>>4) | int(b&0xc0)<<2 |
        int((b&0x10)<<3) | int(b&0x20)<<1 |
        int((b&1)|((b&8)>>2)|((b&2)<<1)|((b&4)<<1))<<10;
}
inline bool sony(unsigned product,const unsigned char* p,unsigned n,State& out){
    out={};
    bool dual=product==0x0ce6;
    if(!p || !n || (!dual && product!=0x05c4 && product!=0x09cc))return false;
    bool extended=n==78 && (dual?p[0]==0x31:p[0]==0x11 && (p[1]&128));
    if(!extended && !(p[0]==1 && (n==64||n==10||n==78)))return false;
    auto d=p+(extended?(dual?2:3):1);
    bool full=dual && (extended||n==64);
    auto f=d+(full?7:4);
    if((f[0]&15)>8)return false;
    out.buttons=hat(f[0]&15)|((f[0]&0x20)?1:0)|((f[0]&0x40)?2:0)|((f[0]&0x10)?4:0)|
        ((f[0]&128)?8:0)|((f[1]&3)<<4)|((f[1]&240)<<2);
    out.x=axis(d[0]);out.y=axis(d[1]);out.look=axis(d[2]);out.pitch=axis(d[3]);
    out.move=(int(d[full?4:7])-int(d[full?5:8]))/255.f;
    return true;
}
static_assert(sizeof(State)==24,"Managed pad snapshot ABI");
inline State pair(const VRControllerState_t& l,const VRControllerState_t& r,bool menu){
    State s{};
    s.x=stick(l.rAxis[0].x);s.y=stick(-l.rAxis[0].y);
    s.look=stick(r.rAxis[0].x);s.pitch=stick(-r.rAxis[0].y);
    s.move=l.rAxis[1].x-r.rAxis[1].x;
    // Never forward the runtime menu button. Options is release-only.
    // The application action for Back is separate from Options.
    auto left=l.ulButtonPressed,right=r.ulButtonPressed;
    if(right&(1ULL<<7))s.buttons|=1;
    if(right&2)s.buttons|=2;
    if(left&(1ULL<<7))s.buttons|=4;
    if(left&2)s.buttons|=8;
    if(left&4)s.buttons|=16;
    if(right&4)s.buttons|=32;
    if(left&(1ULL<<32))s.buttons|=256;
    if(right&(1ULL<<32))s.buttons|=512;
    if(menu)s.buttons|=128;
    return s;
}
// Application-local OpenVR actions. Synchronize once per Unity snapshot.
// Stable handles last only for the current session.
static VR_IVRInput_FnTable* input;
static VRActiveActionSet_t set;
enum Action { Walk, Orbit, LeftClick, RightClick, Ok, Back, Square, Triangle,
              Slow, Fast, LeftGrip, RightGrip, Pause, Recenter, ActionCount };
static VRActionHandle_t actions[ActionCount];
static VRInputValueHandle_t hands[2];
inline void bind(VR_IVRInput_FnTable* table,wchar_t* path,FILE* log){
    input=nullptr;
    wchar_t* leaf=wcsrchr(path,L'\\');
    if(!leaf || leaf-path+19>=MAX_PATH)return;
    wcscpy(leaf+1,L"pad-actions.json");
    char manifest[3*MAX_PATH];
    if(!WideCharToMultiByte(CP_UTF8,0,path,-1,manifest,sizeof(manifest),nullptr,nullptr))return;
    int code=table->SetActionManifestPath(manifest);
    if(log)fprintf(log,"G4B manifest result=%d\n",code);
    if(code || table->GetActionSetHandle(const_cast<char*>("/actions/shelter"),&set.ulActionSet))return;
    const char* names[]={"walk","orbit","leftclick","rightclick","ok","back","square","triangle","slow","fast","leftgrip","rightgrip","pause","recenter"};
    static_assert(sizeof(names)/sizeof(names[0])==ActionCount,"Action list mismatch");
    for(int i=0;i<ActionCount;i++){
        char key[80];
        snprintf(key,sizeof(key),"/actions/shelter/in/%s",names[i]);
        if(table->GetActionHandle(key,&actions[i]))actions[i]=0;
    }
    char left[]="/user/hand/left",right[]="/user/hand/right";
    if(table->GetInputSourceHandle(left,hands)||table->GetInputSourceHandle(right,hands+1)||
       !hands[0]||!hands[1]||hands[0]==hands[1])return;
    input=table;
    if(log)fprintf(log,"G4B action handles ready\n");
}
// Missing optional bindings stay neutral. Read the whole set once, then
// route by action. Back can be on either hand (left grip on wand layouts).
inline bool readPair(VRControllerState_t& left,VRControllerState_t& right,bool& pause){
    left={};right={};pause=false;
    if(!input||input->UpdateActionState(&set,sizeof(set),1))return false;
    bool active=false;
    for(int i=0;i<ActionCount;i++){
        if(!actions[i])continue;
        if(i==Walk || i==Orbit || i==Slow || i==Fast){
            const int side=(i==Orbit || i==Fast)?1:0;
            const bool speed=i==Slow || i==Fast;
            InputAnalogActionData_t v{};
            if(input->GetAnalogActionData(actions[i],&v,sizeof(v),hands[side])||!v.bActive)continue;
            if(!(v.x>=-1 && v.x<=1 && v.y>=-1 && v.y<=1))continue;
            (side?right:left).rAxis[speed?1:0]={v.x,v.y};
            active=true;
            continue;
        }
        InputDigitalActionData_t v{};
        // Zero is OpenVR's unrestricted source. The binding selects the hand.
        if(input->GetDigitalActionData(actions[i],&v,sizeof(v),0)||!v.bActive)continue;
        active=true;
        if(!v.bState)continue;
        switch(i){
            case Ok:         right.ulButtonPressed|=1ULL<<7;break;
            case Back:       right.ulButtonPressed|=2;break;
            case Square:     left.ulButtonPressed|=1ULL<<7;break;
            case Triangle:   left.ulButtonPressed|=2;break;
            case LeftGrip:   left.ulButtonPressed|=4;break;
            case RightGrip:  right.ulButtonPressed|=4;break;
            case LeftClick:  left.ulButtonPressed|=1ULL<<32;break;
            case RightClick: right.ulButtonPressed|=1ULL<<32;break;
            case Pause:      pause=true;break;
            case Recenter:
                // Reuse the existing timed L3 + R3 path for a single button.
                left.ulButtonPressed|=1ULL<<32;
                right.ulButtonPressed|=1ULL<<32;
                break;
        }
    }
    return active;
}
struct Options {
    DWORD edge,last,release;
    bool armed,down,tap;
    void feed(bool value,DWORD now){
        if(now-last>100)*this={};
        last=now;
        if(!armed){armed=!value;return;}
        if(value==down)return;
        down=value;
        if(value){edge=now;tap=false;}
        else {release=now;tap=now!=edge && now-edge<=350;}
    }
    bool consume(DWORD now){
        bool result=tap && now-last<=100 && now-release<=100;
        tap=false;
        return result;
    }
};
}
