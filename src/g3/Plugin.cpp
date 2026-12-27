#include "Bridge.h"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <GL/gl.h>
#include <GL/glext.h>
#include <wchar.h>
#include <stdarg.h>
#include <errno.h>
#include "Event.h"
#ifndef SHELTERVR_SYNTHETIC
#include "InterfacePanel.h"
#else
struct InterfacePanel {
    unsigned captures=0;
    GLuint source=0;
    bool setSource(GLuint texture,int w,int h,FILE*) {
        if(!texture || w<1 || h<1)return false;
        source=texture;return true;
    }
    bool capture(FILE*) {
        if(!source)return false;
        ++captures;return true;
    }
    void reset(){source=0;}
};
#endif
#include "AudioWaitTrace.h"
#include "NightOcclusion.h"
#ifndef SHELTERVR_SYNTHETIC
#include "ParticleVertices.h"
#include "GeometryStream.h"
#endif

#define EXPORT extern "C" __declspec(dllexport)
extern "C" IMAGE_DOS_HEADER __ImageBase;

#ifndef PAD_FIXTURE
#include "LivePads.h"
#endif
namespace {
Tick now() {
    LARGE_INTEGER q;
    QueryPerformanceCounter(&q);
    return q.QuadPart;
}

FILE* logFile;
char failure[256];
bool fail(const char* format,...) {
    if(!failure[0]) {
        va_list args;
        va_start(args,format);
        vsnprintf(failure,sizeof failure,format,args);
        va_end(args);
    }
    return false;
}
const char* glReason(GLenum code) {
    switch(code) {
    case GL_INVALID_ENUM: return "GL_INVALID_ENUM";
    case GL_INVALID_VALUE: return "GL_INVALID_VALUE";
    case GL_INVALID_OPERATION: return "GL_INVALID_OPERATION";
    case GL_STACK_OVERFLOW: return "GL_STACK_OVERFLOW";
    case GL_STACK_UNDERFLOW: return "GL_STACK_UNDERFLOW";
    case GL_OUT_OF_MEMORY: return "GL_OUT_OF_MEMORY";
    case GL_INVALID_FRAMEBUFFER_OPERATION: return "GL_INVALID_FRAMEBUFFER_OPERATION";
    case GL_CONTEXT_LOST: return "GL_CONTEXT_LOST";
    default: return "GL_UNKNOWN_ERROR";
    }
}
struct UnityEyes {
    GLuint tex[2]{};
    int fullW{},fullH{};
    GLint unit{},binding{},draw{},read{};
    GLsync fence{};
    GLenum error{};
    int submitting=-1;
    unsigned incoming=0;
    // Only tolerate the observed INVALID_OPERATION when already pending on
    // entry to Unity's shared context. Require a clean boundary before work.
    bool enter(int command,int frame) {
        for(int n=0;n<8;++n) {
            GLenum code=glGetError();
            if(!code) return true;
            if(++incoming<=4) fprintf(logFile,"incoming frame=%d command=%d %s (0x%04X)\n",
                frame,command,glReason(code),code);
            if(code!=GL_INVALID_OPERATION)
                return fail("callback entry %s (0x%04X)",glReason(code),code);
        }
        return fail("callback entry GL_ERROR_QUEUE_NOT_CLEAR");
    }
    PFNGLACTIVETEXTUREPROC activate{};
    PFNGLBINDFRAMEBUFFERPROC bind{};
    PFNGLFENCESYNCPROC mark{};
    PFNGLCLIENTWAITSYNCPROC poll{};
    PFNGLDELETESYNCPROC retire{};
    PFNGLGETTEXTURELEVELPARAMETERIVPROC level{};
    PFNGLGETTEXTUREPARAMETERIVPROC param{};

    template<class T> bool load(T& fn,const char* name) {
        auto p=wglGetProcAddress(name);
        if(uintptr_t(p)<=3 || uintptr_t(p)==UINTPTR_MAX)
            return fail("wglGetProcAddress %s MISSING_PROC win32=%lu",name,GetLastError());
        fn=reinterpret_cast<T>(p);
        return true;
    }
    bool init() {
        return load(activate,"glActiveTexture") && load(bind,"glBindFramebuffer") &&
            load(mark,"glFenceSync") && load(poll,"glClientWaitSync") &&
            load(retire,"glDeleteSync") && load(level,"glGetTextureLevelParameteriv") &&
            load(param,"glGetTextureParameteriv") && clean("GL procedure setup");
    }
    bool clean(const char* operation=nullptr) {
        if(!operation) operation=submitting<0?"WaitGetPoses and prior fence":
            (submitting++==0?"Submit left":"Submit right");
        auto code=glGetError();
        if(code && !error) error=code;
        return !code || fail("%s %s (0x%04X)",operation,glReason(code),code);
    }
    bool validate(int left,int right,int width,int height,FILE* log) {
        if(left<=0 || right<=0 || left==right || width<=0 || height<=0) return fail("validate INVALID_EYE_ARGUMENTS");
        if(tex[0] && (fullW!=width || fullH!=height)) return fail("validate SUBMISSION_SIZE_CHANGED");
        if(tex[0]) return (tex[0]==unsigned(left) && tex[1]==unsigned(right)) || fail("validate TEXTURE_CHANGED");
        for(int i=0;i<2;i++) {
            GLuint name=i?right:left;
            bool valid=glIsTexture(name);
            if(!clean("glIsTexture")) return false;
            if(!valid) return fail("glIsTexture INVALID_NAME eye=%d id=%u",i,name);
            GLint target=0,w=0,h=0,format=0,samples=0,compressed=0;
            param(name,GL_TEXTURE_TARGET,&target);
            if(!clean("glGetTextureParameteriv GL_TEXTURE_TARGET")) return false;
            level(name,0,GL_TEXTURE_WIDTH,&w);
            level(name,0,GL_TEXTURE_HEIGHT,&h);
            level(name,0,GL_TEXTURE_INTERNAL_FORMAT,&format);
            level(name,0,GL_TEXTURE_SAMPLES,&samples);
            level(name,0,GL_TEXTURE_COMPRESSED,&compressed);
            fprintf(log,"eye=%d texture=%u target=%x size=%dx%d format=%x samples=%d compressed=%d\n",
                i,name,target,w,h,format,samples,compressed);
            if(!clean("glGetTextureLevelParameteriv")) return false;
            if(target!=GL_TEXTURE_2D || w!=width || h!=height || samples || compressed ||
                (format!=GL_RGBA && format!=GL_RGBA8))
                return fail("validate EYE_STORAGE_MISMATCH eye=%d expected=%dx%d",i,width,height);
        }
        tex[0]=left;
        tex[1]=right;
        fullW=width; fullH=height;
        return true;
    }
    unsigned sample() {
        if(!fence) return 0;
        auto result=poll(fence,0,0);
        if(!clean("glClientWaitSync") || result==GL_WAIT_FAILED) {
            fail("glClientWaitSync GL_WAIT_FAILED");
            result=GL_WAIT_FAILED;
        }
        retire(fence);
        fence=nullptr;
        return result;
    }
    bool markDraw() {
        fence=mark(GL_SYNC_GPU_COMMANDS_COMPLETE,0);
        return clean("glFenceSync") && (fence || fail("glFenceSync NULL_FENCE"));
    }
    bool save() {
        submitting=0;
        glGetIntegerv(GL_ACTIVE_TEXTURE,&unit);
        glGetIntegerv(GL_TEXTURE_BINDING_2D,&binding);
        glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING,&draw);
        glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING,&read);
        return clean("glGetIntegerv save bindings");
    }
    bool restore() {
        submitting=-1;
        glFlush();
        activate(unit);
        glBindTexture(GL_TEXTURE_2D,binding);
        bind(GL_DRAW_FRAMEBUFFER,draw);
        bind(GL_READ_FRAMEBUFFER,read);
        return clean("flush and restore bindings");
    }
};

#ifdef SHELTERVR_PLAYER
constexpr bool recording=false;
constexpr unsigned capacity=1; // Use the existing rolling scratch row after startup.
#else
constexpr bool recording=true;
constexpr unsigned capacity=57600;
#endif
struct Batch {
    unsigned at,count;
    Tick qpc;
    Compositor_FrameTiming data[32];
};
Attempt attempts[capacity];
Batch history[capacity/16+1];
unsigned used,batches,totalAttempts;
Attempt overflow;
Bridge bridge;
UnityEyes eyes;
InterfacePanel panel;
#include "Profile.h"
HMODULE loader;
wchar_t directory[MAX_PATH];
DWORD owner;
HGLRC context;
HDC dc;
volatile LONG deviceEpoch,renderer,deviceEvent;
InlineEvent dispatch;
LONG epoch;
int result;
bool started,closed;
int panelCopyFrame=-1;
float output[33];
struct Request {
    int op,frame,left,right,width,height;
} request;

FILE* openEvidence(const wchar_t* file) {
    wchar_t path[MAX_PATH];
    if(swprintf(path,MAX_PATH,L"%ls\\%ls",directory,file)<0) return nullptr;
    return _wfopen(path,L"wx");
}
void stats() {
    Compositor_CumulativeStats c{};
    bridge.session.comp->GetCumulativeStats(&c,sizeof c);
    fprintf(logFile,"stats qpc=%lld pid=%u submits=%u presents=%u dropped=%u reprojected=%u\n",
        now(),c.m_nPid,c.m_nNumFrameSubmits,c.m_nNumFramePresents,c.m_nNumDroppedFrames,c.m_nNumReprojectedFrames);
}
void sampleHistory() {
    if(!recording)return;
    if(batches>=capacity/16+1)return;
    Batch& b=history[batches++];
    b.at=used;
    b.qpc=now();
    b.data[0].m_nSize=sizeof(Compositor_FrameTiming);
    b.count=bridge.session.comp->GetFrameTimings(b.data,32);
}
void poseCsv(FILE* f,const Pose& p) {
    for(auto& r:p.m) for(float v:r) fprintf(f,",%.9g",v);
    fputc('\n',f);
}
bool flushTrace() {
    if(!recording)return true;
    FILE* f=openEvidence(L"producer.csv");
    if(!f) return false;
    fprintf(f,"attempt,unityFrame,generation,panelMode,dispatch,waitStart,waitEnd,waitResult,predictionResult,renderId,gameId,focus,event,connected,valid,tracking,state,priorPair,fenceStatus,checked,pair,rendered,submitStart,left,leftEnd,right,rightEnd,end,h00,h01,h02,h03,h10,h11,h12,h13,h20,h21,h22,h23\n");
    for(unsigned i=0;i<used;i++) {
        auto& a=attempts[i];
        fprintf(f,"%u,%d,%d,%d,%lld,%lld,%lld,%d,%d,%u,%u,%u,%u,%d,%d,%d,%d,%u,%u,%lld,%u,%lld,%lld,%d,%lld,%d,%lld,%lld",
            a.id,a.unityFrame,a.generation,a.panelMode,a.dispatch,a.waitStart,a.waitEnd,a.wait,a.prediction,a.renderId,a.gameId,
            a.focus,a.event,int(a.pose.bDeviceIsConnected),int(a.pose.bPoseIsValid),int(a.pose.eTrackingResult),int(a.state),
            a.previous,a.fence,a.ready,a.pair,a.rendered,a.submitStart,a.left,a.leftEnd,a.right,a.rightEnd,a.done);
        poseCsv(f,a.pose.mDeviceToAbsoluteTracking);
    }
    bool ok=!ferror(f);
    if(fclose(f) || !ok) return false;
    f=openEvidence(L"history.csv");
    if(!f) return false;
    fprintf(f,"sampleAtAttempt,qpc,count,index,systemSeconds,presents,misPresented,dropped,flags,readyVsyncs,firstViewVsyncs,gpuMs,intervalMs,waitMs,posesMs,newFrameMs,submitMs,valid,h00,h01,h02,h03,h10,h11,h12,h13,h20,h21,h22,h23,postGpu,totalGpu,compositorGpu,compositorCpu\n");
    for(unsigned i=0;i<batches;i++) {
        auto& b=history[i];
        if(!b.count) fprintf(f,"%u,%lld,0\n",b.at,b.qpc);
        if(b.count>32) { ok=false; break; }
        for(unsigned j=0;j<b.count;j++) {
            auto& t=b.data[j];
            fprintf(f,"%u,%lld,%u,%u,%.12f,%u,%u,%u,%u,%u,%u,%g,%g,%g,%g,%g,%g,%d",b.at,b.qpc,b.count,
                t.m_nFrameIndex,t.m_flSystemTimeInSeconds,t.m_nNumFramePresents,t.m_nNumMisPresented,
                t.m_nNumDroppedFrames,t.m_nReprojectionFlags,t.m_nNumVSyncsReadyForUse,t.m_nNumVSyncsToFirstView,
                t.m_flPreSubmitGpuMs,t.m_flClientFrameIntervalMs,t.m_flWaitGetPosesCalledMs,t.m_flNewPosesReadyMs,
                t.m_flNewFrameReadyMs,t.m_flSubmitFrameMs,int(t.m_HmdPose.bPoseIsValid));
            for(auto& r:t.m_HmdPose.mDeviceToAbsoluteTracking.m) for(float v:r) fprintf(f,",%.9g",v);
            fprintf(f,",%g,%g,%g,%g\n",t.m_flPostSubmitGpuMs,t.m_flTotalRenderGpuMs,
                t.m_flCompositorRenderGpuMs,t.m_flCompositorRenderCpuMs);
        }
    }
    ok=ok && !ferror(f);
    if(fclose(f) || !ok) return false;
    f=openEvidence(L"gpu.csv");
    if(!f) return false;
    profile.write(f);
    ok=!ferror(f);
    return !fclose(f) && ok;
}

// Launch.ps1 already checked uniqueness and session twice. Recheck the exact
// live identities when the player reaches the cave, before loading OpenVR.
bool authorized() {
    wchar_t text[320];
    DWORD length=GetEnvironmentVariableW(L"SHELTERVR_G3_ID",text,320);
    DWORD session=0;
    LaunchIdentity identity;
    if(!length || length>=320 || !ProcessIdToSessionId(GetCurrentProcessId(),&session) ||
       !identity.parse(text) || identity.session!=session) return false;
    for(int i=0;i<3;i++) {
        HANDLE proc=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION|SYNCHRONIZE,FALSE,identity.ids[i]);
        if(!proc) return fail("OpenProcess RUNTIME_IDENTITY pid=%lu win32=%lu",identity.ids[i],GetLastError());
        FILETIME t,e,k,u;
        DWORD found=0;
        bool ok=GetProcessTimes(proc,&t,&e,&k,&u) && ProcessIdToSessionId(identity.ids[i],&found) &&
            identity.matches(i,found,t) && WaitForSingleObject(proc,0)==WAIT_TIMEOUT;
        CloseHandle(proc);
        if(!ok) return false;
    }
    return true;
}
Loader liveApi;
decltype(&vr::VR_GetVRInitErrorAsSymbol) initSymbol;
void initFailure(const char* stage,vr::EVRInitError error) {
    const char* name=initSymbol?initSymbol(error):nullptr;
    fail("%s %s (%d)",stage,name?name:"VR_INIT_ERROR",int(error));
}
bool initialize() {
    DWORD length=GetEnvironmentVariableW(L"SHELTERVR_G3_RUN",directory,MAX_PATH);
    if(!length || length>=MAX_PATH) return fail("initialize INVALID_RUN_PATH");
    if(!(logFile=openEvidence(L"native.log"))) return fail("open native.log IO_ERROR errno=%d",errno);
    setvbuf(logFile,nullptr,_IONBF,0);
    wchar_t expected[MAX_PATH],actual[MAX_PATH];
    length=GetEnvironmentVariableW(L"SHELTERVR_G3_PLUGIN",expected,MAX_PATH);
    DWORD n=GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase),actual,MAX_PATH);
    if(!length || length>=MAX_PATH || !n || n>=MAX_PATH || _wcsicmp(expected,actual)) return fail("initialize PLUGIN_PATH_MISMATCH");
    LARGE_INTEGER freq;
    QueryPerformanceFrequency(&freq);
    fprintf(logFile,"module=%ls pid=%lu owner=%lu WGL=%p dc=%p epoch=%ld qpcHz=%lld\n",
        actual,GetCurrentProcessId(),owner,context,dc,epoch,freq.QuadPart);
    fprintf(logFile,"inline event=%d publisher=%lu frame=%d renderer=%ld\n",dispatch.last,dispatch.thread,request.frame,renderer);
    if(!eyes.enter(0,request.frame)) return false;
    auto version=glGetString(GL_VERSION);
    if(!eyes.clean("glGetString GL_VERSION") || !version) return fail("glGetString NULL_VERSION");
    fprintf(logFile,"GL=%s\n",version);
    if(!eyes.init()) return false;
    if(recording) profile.init(reinterpret_cast<const char*>(version));
    if(!eyes.clean("profile setup")) return false;
    if(!authorized()) return fail("initialize RUNTIME_IDENTITY_MISMATCH");
    length=GetEnvironmentVariableW(L"SHELTERVR_G3_LOADER",expected,MAX_PATH);
    if(!length || length>=MAX_PATH) return fail("initialize INVALID_LOADER_PATH");
    if(GetModuleHandleW(L"openvr_api.dll") || GetModuleHandleW(L"vrclient.dll")) return fail("initialize VR_MODULE_PRELOADED");
    fprintf(logFile,"START loader %ls\n",expected);
    loader=LoadLibraryExW(expected,nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!loader) return fail("LoadLibraryExW OPENVR_LOAD_FAILED win32=%lu",GetLastError());
    n=GetModuleFileNameW(loader,actual,MAX_PATH);
    if(!n || n>=MAX_PATH || _wcsicmp(expected,actual)) return fail("initialize LOADER_PATH_MISMATCH");
#define ENTRY(field,name) if(!(liveApi.field=reinterpret_cast<decltype(liveApi.field)>(GetProcAddress(loader,name)))) \
    return fail("GetProcAddress %s MISSING_EXPORT win32=%lu",name,GetLastError())
    ENTRY(init,"VR_InitInternal2");
    ENTRY(token,"VR_GetInitToken");
    ENTRY(table,"VR_GetGenericInterface");
    ENTRY(shutdown,"VR_ShutdownInternal");
#undef ENTRY
    initSymbol=reinterpret_cast<decltype(initSymbol)>(GetProcAddress(loader,"VR_GetVRInitErrorAsSymbol"));
    Loader api=liveApi;
    api.init=[](vr::EVRInitError* err,vr::EVRApplicationType app,const char* info) {
        auto value=liveApi.init(err,app,info);
        if(*err) initFailure("VR_InitInternal2",*err);
        return value;
    };
    api.table=[](const char* name,vr::EVRInitError* err) {
        auto table=liveApi.table(name,err);
        if(*err) initFailure(name,*err);
        else if(!table) fail("%s NULL_INTERFACE",name);
        return table;
    };
    auto& s=bridge.session;
    s.clock=now;
    if(!s.start(api,logFile)) return fail("Session.start INVALID_TOKEN_INTERFACE_OR_OPTICS");
#ifndef PAD_FIXTURE
    vr::EVRInitError inputError{};
    auto inputTable=liveApi.table("FnTable:IVRInput_010",&inputError);
    if(!inputError && inputTable)pad::bind((VR_IVRInput_FnTable*)inputTable,actual,logFile);
#endif
    started=true;
    output[0]=float(s.w);
    output[1]=float(s.h);
    if(s.sys->GetFloatTrackedDeviceProperty) {
        ETrackedPropertyError err{};
        float hz=s.sys->GetFloatTrackedDeviceProperty(0,ETrackedDeviceProperty_Prop_DisplayFrequency_Float,&err);
        fprintf(logFile,"refresh=%g error=%d\n",hz,int(err));
    }
    stats();
    return eyes.clean("OpenVR startup");
}
bool sameDevice() {
    return owner==GetCurrentThreadId() && epoch==deviceEpoch && context==wglGetCurrentContext() &&
        dc==wglGetCurrentDC() && context && dc;
}
int execute() {
    if(closed) return -10;
    if(request.op==0 && !owner) {
        owner=GetCurrentThreadId();
        epoch=deviceEpoch;
        context=wglGetCurrentContext();
        dc=wglGetCurrentDC();
        if(!sameDevice() || !epoch || renderer!=0 || deviceEvent!=0) return -11;
        return initialize()?1:-12;
    }
    if(!started || !sameDevice()) return -13;
    if(!eyes.enter(request.op,request.frame)) return -17;
    if(request.op==1 || request.op==2 || request.op==5 || request.op==6) {
        unsigned id=++totalAttempts;
        Attempt& sample=used<capacity?attempts[used++]:overflow;
        if(&sample==&overflow)sample=Attempt{};
        int code=bridge.acquire(eyes,sample,request.frame,id,GetCurrentProcessId(),request.op==2 || request.op==6,output,request.op>=5);
        if(sample.standingReset){
#ifndef PAD_FIXTURE
            pad::options={};
#endif
            if(logFile)fprintf(logFile,"standing reset attempt=%u frame=%d panel=%d result=%d generation=%d event=%u\n",
                id,request.frame,sample.panelMode,code,sample.generation,sample.event);
        }
        if(sample.opticsEvent && logFile){
            auto& s=bridge.session;
            fprintf(logFile,"optics attempt=%u frame=%d panel=%d event=%u applied=%d result=%d current=%ux%u\n",
                id,request.frame,sample.panelMode,sample.opticsEvent,int(sample.opticsApplied),code,s.w,s.h);
            if(sample.opticsApplied)for(int i=0;i<2;i++){
                const auto& eye=s.eye[i];
                fprintf(logFile,"refreshed eye=%d raw=%g,%g,%g,%g eyeToHead=",i,eye.l,eye.r,eye.t,eye.b);
                for(auto& row:eye.offset.m)for(float value:row)fprintf(logFile," %.9g",value);
                fprintf(logFile,"\n");
            }
        }
        if(code==4){
            // The publication has been cleared. Only eye storage depends
            // on the optical size. The interface source remains valid.
            eyes.tex[0]=eyes.tex[1]=0;
            eyes.fullW=eyes.fullH=0;
            panelCopyFrame=-1;
        }
        if(recording && code==1 && id<=capacity) profile.begin(id,request.frame);
        if(code==1 && request.op>=5){
            if(panel.source==unsigned(request.left) || panel.source==unsigned(request.right) ||
               !panel.capture(logFile)){
                fail("interface SOURCE_COPY_FAILED");return -18;
            }
            panelCopyFrame=request.frame;
        }
        if(code==2 && id%16==0) sampleHistory();
        return code;
    }
    if(request.op==9) {
        panelCopyFrame=-1;
        if(!panel.setSource(request.left,request.width,request.height,logFile)){
            fail("interface SOURCE_STORAGE_MISMATCH_OR_COPY_CAPABILITY");return -18;
        }
        return 1;
    }
    if(request.op==7) {
        if(panelCopyFrame!=request.frame || !bridge.active || !bridge.active->panelMode){
            fail("interface SOURCE_GENERATION_OR_FRAME_MISMATCH");return -18;
        }
        panelCopyFrame=-1;
        if(!eyes.validate(request.left,request.right,request.width,request.height,logFile))return -15;
        profile.finish();
        int code=bridge.submit(eyes,request.frame);
        if(code==1 && bridge.loading){
            bridge.reveal();
            fprintf(logFile,"loading reveal frame=%d role=panel qpc=%lld\n",request.frame,now());
        }
        if(code>0 && totalAttempts%16==0)sampleHistory();
        return code;
    }
    if(request.op==3) {
        profile.finish();
        if(!eyes.clean("profile finish")) return -18;
        if(!eyes.validate(request.left,request.right,request.width,request.height,logFile)) return -15;
        int code=bridge.submit(eyes,request.frame);
        if(code==1 && bridge.loading){
            bridge.reveal();
            fprintf(logFile,"loading reveal frame=%d role=world qpc=%lld\n",request.frame,now());
        }
        if(code>0 && totalAttempts%16==0) sampleHistory();
        if(totalAttempts==1) fprintf(logFile,"first pair result=%d frame=%d\n",code,request.frame);
        return code;
    }
    if(request.op==4) { panelCopyFrame=-1;bridge.pause();return 1; }
    if(request.op==8) return 1;
    if(request.op==10) {
        // Scene loading invalidates Unity RT storage. Clear the previous
        // published image, then allow a new explicitly realized pair.
        unsigned focus=bridge.session.comp->GetCurrentSceneFocusProcess();
        if(!focus || focus==GetCurrentProcessId()){
            if(!bridge.conceal())return -18;
        }
        bridge.pause(true);
        if(eyes.sample()==GL_WAIT_FAILED)return -18;
        eyes.tex[0]=eyes.tex[1]=0;
        eyes.fullW=eyes.fullH=0;
        panel.reset();panelCopyFrame=-1;
        fprintf(logFile,"interface target generation retired frame=%d\n",request.frame);
        return 1;
    }
    return -16;
}
const char* compositorReason(int code) {
    switch(code) {
    case 1: return "RequestFailed";
    case 100: return "IncompatibleVersion";
    case 101: return "DoNotHaveFocus";
    case 102: return "InvalidTexture";
    case 103: return "IsNotSceneApplication";
    case 104: return "TextureIsOnWrongDevice";
    case 105: return "TextureUsesUnsupportedFormat";
    case 106: return "SharedTexturesNotSupported";
    case 107: return "IndexOutOfRange";
    case 108: return "AlreadySubmitted";
    case 109: return "InvalidBounds";
    case 110: return "AlreadySet";
    default: return "UnknownCompositorError";
    }
}
void report() {
    switch(result) {
    case -1: fail("acquire INVALID_FRAME_ORDER"); break;
    case -3: fail("submit NO_MATCHING_ACQUISITION"); break;
    case -10: fail("dispatch SESSION_CLOSED"); break;
    case -11: fail("initialize INVALID_UNITY_DEVICE renderer=%ld event=%ld epoch=%ld",renderer,deviceEvent,epoch); break;
    case -13: fail("dispatch OWNER_DEVICE_OR_SESSION_CHANGED"); break;
    case -14: fail("acquire TRACE_CAPACITY"); break;
    case -16: fail("dispatch UNKNOWN_COMMAND"); break;
    }
    if((result==-2 || result==-5) && used) {
        const auto& row=totalAttempts>capacity?overflow:attempts[used-1];
        if(row.wait>0) fail("WaitGetPoses %s (%d)",compositorReason(row.wait),row.wait);
        if(row.left>0) fail("Submit left %s (%d)",compositorReason(row.left),row.left);
        if(row.right>0) fail("Submit right %s (%d)",compositorReason(row.right),row.right);
        const char* reason=row.state==State::Changed?"REFERENCE_CHANGED":row.state==State::Quit?"QUIT":
            row.state==State::Lost?"SESSION_OR_FOCUS_LOST":"PIPELINE_ERROR";
        fail("%s %s event=%u focus=%u",result==-2?"acquire":"submit",reason,row.event,row.focus);
    }
    if(!failure[0]) fail("dispatch UNCLASSIFIED_ERROR");
    if(logFile) fprintf(logFile,"failure frame=%d command=%d result=%d %s targets=%d/%d size=%dx%d unit=%x binding=%d draw=%d read=%d\n",
        request.frame,request.op,result,failure,request.left,request.right,request.width,request.height,
        eyes.unit,eyes.binding,eyes.draw,eyes.read);
}
}

EXPORT void __cdecl UnitySetGraphicsDevice(void*,int api,int event) {
    InterlockedExchange(&renderer,api);
    InterlockedExchange(&deviceEvent,event);
    InterlockedIncrement(&deviceEpoch);
}
EXPORT int __cdecl G3Arm(int token,int op,int frame,int left,int right,int w,int h) {
    if(dispatch.queued || closed) return 0;
    request={op,frame,left,right,w,h};
    return dispatch.arm(token)?1:0;
}
EXPORT void __cdecl UnityRenderEvent(int token) {
    if(!dispatch.claim(token)) return;
    failure[0]=0;
    result=execute();
    if(result>0 && !eyes.clean("callback exit")) result=-18;
    if(result<0) report();
    dispatch.complete();
}
EXPORT const char* __cdecl G3Failure() { return failure; }
// Called on the verified Unity thread immediately before the original load
// request. It is compositor control only, with no GL or texture access.
EXPORT int __cdecl G3Loading(int frame) {
    if(closed || !started){fail("loading SESSION_NOT_ACTIVE");return 0;}
    if(owner!=GetCurrentThreadId()){fail("loading WRONG_CALLBACK_THREAD");return 0;}
    if(!bridge.session.current()){fail("loading RUNTIME_IDENTITY_LOST");return 0;}
    unsigned focus=bridge.session.comp->GetCurrentSceneFocusProcess();
    if(focus && focus!=GetCurrentProcessId())return 2;
    if(!bridge.conceal()){fail("loading FADE_UNAVAILABLE");return 0;}
    if(logFile)fprintf(logFile,"loading veil frame=%d qpc=%lld\n",frame,now());
    return 1;
}
EXPORT int __cdecl G3Finish(int token,float* data,int length) {
    if(!data || length!=33) return -20;
    // A deferred event loses its claim. Never spin or draw with a previous pose.
    if(!dispatch.finish(token)) return -21;
#ifndef SHELTERVR_SYNTHETIC
    static bool configured=false,trial=false;
    static int remaining=0;
    static bool nextBoth=false;
    if(result==1 && !configured && (request.op==8 || (request.op==0 && !geometry::enabled(L"SHELTERVR_G4")))) {
        configured=true;
        bool ok=foam::start() && geometry::start(false);
        trial=ok && geometry::enabled(L"SHELTERVR_G4_TRANSFER_TRIAL");
        if(ok && !trial && geometry::enabled(L"SHELTERVR_DRAW_TRACE")){
            geometry::beginTrace();
            auto pixelFormat=reinterpret_cast<int (WINAPI*)(HDC)>(GetProcAddress(GetModuleHandleW(L"gdi32.dll"),"GetPixelFormat"));
            if(logFile)fprintf(logFile,"draw trace early frame=%d pixelFormat=%d\n",request.frame,pixelFormat?pixelFormat(dc):0);
        }
        if(ok && geometry::context && logFile)
            fprintf(logFile,"world transfers frame=%d skin=%d client=%d trial=%d trace=%d\n",
                request.frame,geometry::staged,geometry::client,trial,geometry::trace);
        if(foam::requested && logFile) fprintf(logFile,"packed particles installed=%d\n",ok);
        if(!ok) {
            fail("initialize PARTICLE_OR_STREAM_IDENTITY_OR_SETUP");
            return -22;
        }
    }
    if(result==1 && request.op==3)geometry::observe(request.frame);
    // Only the private trial alternates policy between completed pairs.
    if(trial && result==1 && request.op==3 && geometry::observed==8192) {
        if(!remaining) {
            if(geometry::selectTransfers(nextBoth,request.frame,logFile)) {
                nextBoth=!nextBoth;
                remaining=360;
            } else {
                fprintf(logFile,"transfer trial stopped at unsafe boundary frame=%d\n",request.frame);
                trial=false;
            }
        }
        if(remaining)--remaining;
    }
#endif
    if((result==1 || result==4) && (request.op<=2 || request.op==5 || request.op==6)) memcpy(data,output,sizeof output);
    return result;
}
EXPORT int __cdecl G3AudioTrace(int enabled) {
#ifdef SHELTERVR_SYNTHETIC
    return enabled>=0 && enabled<=5 ? 1 : 0;
#else
    return audioWait::command(enabled);
#endif
}
#ifndef PAD_FIXTURE
EXPORT int __cdecl G4Pads(int* data,int size,int foreground){
    if(!data||size!=24||closed||!started||owner!=GetCurrentThreadId())return 0;
    return pad::sample(bridge.session.sys,logFile,data,foreground);
}
#endif
EXPORT int __cdecl G3Stop() {
    if(closed) return 1;
    dispatch.finish(dispatch.last);
    if(dispatch.queued || (owner && owner!=GetCurrentThreadId())) return 0;
    closed=true;
#ifndef PAD_FIXTURE
    pad::stop(logFile);
#endif
    auto& s=bridge.session;
    bool ok=true;
#ifndef SHELTERVR_SYNTHETIC
    ok=geometry::stop(logFile);
    ok=foam::stop(logFile) && ok;
#endif
    if(started && s.current()) {
        sampleHistory();
        stats();
    }
    if(logFile) fprintf(logFile,"stop attempts=%u batches=%u result=%d sameDevice=%d pluginGL=0x%04X incoming=%u\n",
        totalAttempts,batches,result,sameDevice(),eyes.error,eyes.incoming);
    if(sameDevice()) { if(!profile.close())ok=false; }
    if(logFile)fprintf(logFile,"interface source copies=%u trace omitted=%u\n",panel.captures,recording?totalAttempts-used:0);
    bridge.reveal();
    s.stop();
    panel.reset();
    if(eyes.fence && sameDevice()) eyes.retire(eyes.fence);
    if(loader && !FreeLibrary(loader)) ok=false;
    if(logFile) {
        bool saved=flushTrace();
        fprintf(logFile,"client released=%d trace=%d\n",ok,saved);
        fclose(logFile);
        if(!saved) return -1;
    }
    return ok?1:-1;
}
