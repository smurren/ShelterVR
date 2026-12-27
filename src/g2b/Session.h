#pragma once
#include <stddef.h>
#include <stdio.h>
#include <string.h>
#include <math.h>
#include <openvr.h>
// The generated flat header's __WIN32 branch typedefs C's bool. Keep _WIN32
// (stdcall tables) and use the compiler's native one-byte C++ bool.
#pragma push_macro("__WIN32")
#undef __WIN32
#include <openvr_capi.h>
#pragma pop_macro("__WIN32")

using Pose = HmdMatrix34_t;
using SystemTable = VR_IVRSystem_FnTable;
using Compositor = VR_IVRCompositor_FnTable;
static_assert(sizeof(void*)==4 && sizeof(bool)==1 && sizeof(EVREye)==4);
static_assert(sizeof(Texture_t)==12 && sizeof(VRTextureBounds_t)==16 && sizeof(Pose)==48);
static_assert(sizeof(TrackedDevicePose_t)==80 && offsetof(TrackedDevicePose_t,bPoseIsValid)==76);
static_assert(sizeof(VREvent_t)==sizeof(vr::VREvent_t) && offsetof(VREvent_t,data)==16);
static_assert(sizeof(Compositor_FrameTiming)==sizeof(vr::Compositor_FrameTiming));
static_assert(sizeof(Compositor_CumulativeStats)==sizeof(vr::Compositor_CumulativeStats));
static_assert(offsetof(Compositor,Submit)==20 && offsetof(SystemTable,GetEyeToHeadTransform)==16);

inline bool rigid(const Pose& p) {
    for (int i=0;i<3;i++) {
        if (!(fabsf(p.m[i][3])<1000)) return false;
        for (int j=0;j<3;j++) {
            float dot=0;
            for (int k=0;k<3;k++) dot+=p.m[i][k]*p.m[j][k];
            if (!(fabsf(dot-(i==j))<.002f)) return false;
        }
    }
    float det=0;
    for (int i=0;i<3;i++) {
        int j=(i+1)%3,k=(i+2)%3;
        det+=p.m[0][i]*(p.m[1][j]*p.m[2][k]-p.m[1][k]*p.m[2][j]);
    }
    return det>.995f;
}
inline Pose compose(const Pose& a,const Pose& b) {
    Pose c{};
    for(int i=0;i<3;i++) for(int j=0;j<4;j++) {
        for(int k=0;k<3;k++) c.m[i][j]+=a.m[i][k]*b.m[k][j];
        if(j==3) c.m[i][j]+=a.m[i][3];
    }
    return c;
}
inline Pose inverse(const Pose& p) {
    Pose r{};
    for(int i=0;i<3;i++) for(int j=0;j<3;j++) {
        r.m[i][j]=p.m[j][i];
        r.m[i][3]-=r.m[i][j]*p.m[j][3];
    }
    return r;
}
inline void matrix(const Pose& p,float *gl) {
    for(int j=0;j<4;j++) {
        for(int i=0;i<3;i++) gl[4*j+i]=p.m[i][j];
        gl[4*j+3]=(j==3);
    }
}
inline bool anchor(const Pose& head,Pose& world) {
    float x=head.m[0][2],z=head.m[2][2],len=hypotf(x,z);
    if(!(len>.85f)) return false;
    x/=len; z/=len;
    world={{{z,0,x,head.m[0][3]},{0,1,0,head.m[1][3]},{-x,0,z,head.m[2][3]}}};
    return true;
}
struct Eye {
    Pose offset;
    float l,r,t,b,projection[16];
    bool calibrate() {
        if(!rigid(offset) || !(l<0 && r>0 && t<0 && b>0 && r-l<20 && b-t<20 &&
            r-l>.1f && b-t>.1f)) return false;
        // Valve raw vertical tangents run downwards. GL bottom=-b, top=-t.
        constexpr float n=.05f,f=30;
        memset(projection,0,sizeof projection);
        projection[0]=2/(r-l); projection[5]=2/(b-t);
        projection[8]=(r+l)/(r-l); projection[9]=-(b+t)/(b-t);
        projection[10]=-(f+n)/(f-n); projection[11]=-1; projection[14]=-2*f*n/(f-n);
        return true;
    }
};

// Assemble a whole optical pair before publishing it. The controller/UI
// event payload alone cannot supply projections or render dimensions.
struct Optics {
    unsigned w=0,h=0;
    Eye eye[2]{};
    bool read(SystemTable* sys,FILE* log=nullptr) {
        sys->GetRecommendedRenderTargetSize(&w,&h);
        if(log)fprintf(log,"recommended=%ux%u\n",w,h);
        if(!w || !h || w>16384 || h>16384)return false;
        for(int i=0;i<2;i++){
            auto& e=eye[i];
            e.offset=sys->GetEyeToHeadTransform(EVREye(i));
            sys->GetProjectionRaw(EVREye(i),&e.l,&e.r,&e.t,&e.b);
            if(log){
                fprintf(log,"eye=%d raw=%g,%g,%g,%g eyeToHead=",i,e.l,e.r,e.t,e.b);
                for(auto& row:e.offset.m)for(float a:row)fprintf(log," %.9g",a);
                fprintf(log,"\n");
            }
            if(!e.calibrate())return false;
        }
        float dx=eye[1].offset.m[0][3]-eye[0].offset.m[0][3];
        if(log)fprintf(log,"horizontal separation=%g m\n",dx);
        return dx>.035f && dx<.095f;
    }
};

struct Loader {
    decltype(&vr::VR_InitInternal2) init;
    decltype(&vr::VR_GetInitToken) token;
    decltype(&vr::VR_GetGenericInterface) table;
    decltype(&vr::VR_ShutdownInternal) shutdown;
};
enum class State { Ready, Tracking, Focus, Lost, Quit, Changed, Error, Submitted };
struct Frame {
    long long waitStart=0,waitEnd=0,submitStart=0,leftEnd=0,rightEnd=0;
    unsigned id=0,pair=0,renderId=0,gameId=0,focus=0,event=0;
    int wait=-1,prediction=-1,left=-1,right=-1;
    TrackedDevicePose_t pose{};
    State state=State::Error;
};
struct Session : Optics {
    long long (*clock)()=nullptr;
    Loader api{};
    SystemTable* sys=nullptr;
    Compositor* comp=nullptr;
    unsigned token=0,last=0;
    bool initialized=false,published=false;
    Frame* pending=nullptr;
    bool current() const { return initialized && token && api.token()==token; }
    bool start(Loader loader,FILE* log) {
        if(initialized || !loader.init || !loader.token || !loader.table || !loader.shutdown) return false;
        api=loader;
        vr::EVRInitError err{};
        fprintf(log,"START VR_InitInternal2 Scene\n");
        token=api.init(&err,vr::VRApplication_Scene,"");
        initialized=!err;
        fprintf(log,"init=%d token=%u\n",int(err),token);
        if(!current()) return false;
        fprintf(log,"START FnTable:%s\n",IVRSystem_Version);
        sys=(SystemTable*)api.table("FnTable:IVRSystem_022",&err);
        if(err || !sys) { fprintf(log,"system error=%d\n",int(err)); return false; }
        fprintf(log,"START FnTable:%s\n",IVRCompositor_Version);
        comp=(Compositor*)api.table("FnTable:IVRCompositor_028",&err);
        if(err || !comp) { fprintf(log,"compositor error=%d\n",int(err)); return false; }
        if(!sys->GetRecommendedRenderTargetSize || !sys->GetEyeToHeadTransform || !sys->GetProjectionRaw ||
           !sys->PollNextEvent || !sys->AcknowledgeQuit_Exiting || !sys->ShouldApplicationPause ||
           !comp->SetTrackingSpace || !comp->GetTrackingSpace || !comp->WaitGetPoses ||
           !comp->GetCurrentSceneFocusProcess || !comp->Submit || !comp->ClearLastSubmittedFrame ||
           !comp->GetLastPosePredictionIDs || !comp->GetFrameTimings || !comp->GetCumulativeStats) return false;
        fprintf(log,"START standing space and optics\n");
        constexpr auto standing=ETrackingUniverseOrigin_TrackingUniverseStanding;
        comp->SetTrackingSpace(standing);
        if(comp->GetTrackingSpace()!=standing) return false;
        return read(sys,log);
    }
    void clear() {
        pending=nullptr;
        if(published && current()) comp->ClearLastSubmittedFrame();
        published=false;
    }
    void stop() {
        clear();
        if(initialized) api.shutdown();
        *this=Session{};
    }
    // The standalone probe keeps its original strict boundary. The game
    // consumes optical changes after a fresh, eligible pose in the same loop.
    static bool headsetProperty(const VREvent_t& e) {
        return e.eventType==EVREventType_VREvent_PropertyChanged &&
            (e.trackedDeviceIndex==0 || e.trackedDeviceIndex==0xffffffffu);
    }
    static bool opticalEvent(const VREvent_t& e) {
        switch(e.eventType){
        case EVREventType_VREvent_IpdChanged:
        case EVREventType_VREvent_LensDistortionChanged:
        case EVREventType_VREvent_LeaveStandbyMode:
        case EVREventType_VREvent_Compositor_DisplayReconnected:
        case EVREventType_VREvent_SteamVRSectionSettingChanged:
        case EVREventType_VREvent_AnyDriverSettingsChanged:
            return true;
        case EVREventType_VREvent_TrackedDeviceActivated:
        case EVREventType_VREvent_TrackedDeviceUpdated:
        case EVREventType_VREvent_WirelessReconnect:
            return e.trackedDeviceIndex==0;
        case EVREventType_VREvent_PropertyChanged: {
            if(!headsetProperty(e))return false;
            auto p=e.data.property.prop;
            return p==ETrackedDeviceProperty_Prop_UserIpdMeters_Float ||
                p==ETrackedDeviceProperty_Prop_UserHeadToEyeDepthMeters_Float ||
                p==ETrackedDeviceProperty_Prop_DisplayFrequency_Float ||
                p==ETrackedDeviceProperty_Prop_Hmd_EnableParallelRenderCameras_Bool ||
                p==ETrackedDeviceProperty_Prop_Hmd_MaxDistortedTextureWidth_Int32 ||
                p==ETrackedDeviceProperty_Prop_Hmd_MaxDistortedTextureHeight_Int32 ||
                p==ETrackedDeviceProperty_Prop_DistortionMeshResolution_Int32 ||
                (p>=ETrackedDeviceProperty_Prop_LensCenterLeftU_Float && p<=ETrackedDeviceProperty_Prop_LensCenterRightV_Float) ||
                (p>=ETrackedDeviceProperty_Prop_FieldOfViewLeftDegrees_Float && p<=ETrackedDeviceProperty_Prop_FieldOfViewBottomDegrees_Float);
        }
        default:return false;
        }
    }
    State acquire(Frame& f,unsigned pid,unsigned* opticsNotice=nullptr) {
        if(!current() || !comp) return State::Lost;
        if(pending || f.id<=last || f.pair) return State::Error;
        last=f.id;
        VREvent_t e{};
        for(int n=0;n<128 && sys->PollNextEvent(&e,sizeof e);n++) {
            f.event=e.eventType;
            if(e.eventType==EVREventType_VREvent_Quit) { sys->AcknowledgeQuit_Exiting(); return State::Quit; }
            if(e.eventType==EVREventType_VREvent_DriverRequestedQuit ||
               e.eventType==EVREventType_VREvent_RestartRequested) return State::Lost;
            if(opticsNotice && headsetProperty(e) &&
               e.data.property.prop==ETrackedDeviceProperty_Prop_CurrentUniverseId_Uint64)return State::Changed;
            if(opticsNotice && opticalEvent(e)){
                *opticsNotice=e.eventType;
                continue;
            }
            if(e.eventType==EVREventType_VREvent_StandingZeroPoseReset ||
               e.eventType==EVREventType_VREvent_ChaperoneUniverseHasChanged ||
               e.eventType==EVREventType_VREvent_IpdChanged) return State::Changed;
        }
        if(clock) f.waitStart=clock();
        f.wait=comp->WaitGetPoses(&f.pose,1,nullptr,0);
        if(clock) f.waitEnd=clock();
        if(!current()) return State::Lost;
        if(f.wait==EVRCompositorError_VRCompositorError_DoNotHaveFocus) return State::Focus;
        if(f.wait) return State::Lost;
        f.prediction=comp->GetLastPosePredictionIDs(&f.renderId,&f.gameId);
        f.focus=comp->GetCurrentSceneFocusProcess();
        if(f.focus && f.focus!=pid) return State::Lost;
        if(sys->ShouldApplicationPause()) return State::Focus;
        if(!f.pose.bDeviceIsConnected || !f.pose.bPoseIsValid ||
           f.pose.eTrackingResult!=ETrackingResult_TrackingResult_Running_OK ||
           !rigid(f.pose.mDeviceToAbsoluteTracking)) return State::Tracking;
        pending=&f;
        return State::Ready;
    }
    // Graphics owns the context and texture lifetimes, including on partial failure.
    template<class Graphics> State submit(Frame& f,Graphics& g) {
        if(!current()) return State::Lost;
        if(pending!=&f || f.id!=last) return State::Error;
        pending=nullptr;
        if(f.pair!=last) return State::Error;
        if(!g.tex[0] || !g.tex[1] || g.tex[0]==g.tex[1] || !g.save()) return State::Error;
        State result=State::Submitted;
        for(int i=0;i<2;i++) {
            Texture_t texture{(void*)(uintptr_t)g.tex[i],ETextureType_TextureType_OpenGL,EColorSpace_ColorSpace_Gamma};
            VRTextureBounds_t bounds{0,0,1,1};
            published=true;
            if(!i && clock) f.submitStart=clock();
            int code=comp->Submit(EVREye(i),&texture,&bounds,EVRSubmitFlags_Submit_Default);
            if(clock) (i?f.rightEnd:f.leftEnd)=clock();
            (i?f.right:f.left)=code;
            if(!g.clean()) { result=State::Error; break; }
            if(!current()) { result=State::Lost; break; }
            if(code) {
                result=code==EVRCompositorError_VRCompositorError_DoNotHaveFocus?State::Focus:State::Error;
                break;
            }
        }
        return g.restore()?result:State::Error;
    }
};
