#pragma once
#ifndef SHELTERVR_SYNTHETIC
#include <stdio.h>
#include <wchar.h>
#include <stdint.h>
#include <string.h>
// Optional profiling in the pinned private player. The original OS operation
// always executes on its original thread. Retain slow calls within traced
// audio operations or the late-to-pre-cull interval on the Unity thread.
// No polling, suspension or device access.
namespace audioWait {
struct Event {
    long long begin,end,cycles;
    unsigned caller,api,argument,result,scope;
};
static Event events[4096];
static unsigned count,lost,calls[9];
// Owner thread only. Distinguish the late update from nested Play calls.
static unsigned mixerPolls;
static unsigned char* image;
static volatile LONG owner,scopeMask;
struct Import { unsigned rva; const char* name; void* replacement; void* original; };
static long long stamp() {
    LARGE_INTEGER n; QueryPerformanceCounter(&n); return n.QuadPart;
}
static long long cycles() {
    ULONG64 n=0; QueryThreadCycleTime(GetCurrentThread(),&n); return static_cast<long long>(n);
}
struct Scope {
    unsigned site,api,arg,scope=0;
    long long begin=0,used=0;
    Scope(void* caller,unsigned i,unsigned argument):site(unsigned(uintptr_t(caller)-uintptr_t(image))),api(i),arg(argument) {
        const LONG active=scopeMask;
        // Late rendering preparation enters millions of short critical
        // sections. Time those only within a specific audio operation.
        if(!active || (api==0 && !(active&1)) || site>=0x945000 || DWORD(owner)!=GetCurrentThreadId()) return;
        scope=unsigned(active);
        ++calls[api];
        DWORD error=GetLastError();
        used=cycles();begin=stamp();
        SetLastError(error);
    }
    void finish(unsigned result) {
        if(!begin)return;
        DWORD error=GetLastError();
        long long end=stamp(),spent=cycles()-used;
        if(end-begin>=10000) {
            if(api==2 && arg==10 && site==0x38f54a)mixerPolls|=(scope&1)?1u:2u;
            if(count<sizeof(events)/sizeof(events[0])) events[count++]={begin,end,spent,site,api,arg,result,scope};
            else ++lost;
        }
        SetLastError(error);
    }
};
static void WINAPI enter(LPCRITICAL_SECTION lock) {
    Scope timer(__builtin_return_address(0),0,0); EnterCriticalSection(lock);timer.finish(0);
}
static DWORD WINAPI wait(HANDLE handle,DWORD timeout) {
    Scope timer(__builtin_return_address(0),1,timeout); DWORD result=WaitForSingleObject(handle,timeout);timer.finish(result);return result;
}
static void WINAPI sleep(DWORD time) {
    Scope timer(__builtin_return_address(0),2,time); Sleep(time);timer.finish(0);
}
static DWORD WINAPI sleepEx(DWORD time,BOOL alertable) {
    Scope timer(__builtin_return_address(0),3,time); DWORD result=SleepEx(time,alertable);timer.finish(result);return result;
}
static BOOL WINAPI read(HANDLE file,LPVOID buffer,DWORD length,LPDWORD actual,LPOVERLAPPED asynchronous) {
    Scope timer(__builtin_return_address(0),4,length); BOOL result=ReadFile(file,buffer,length,actual,asynchronous);
    timer.finish(unsigned(result));return result;
}
static DWORD WINAPI waitEx(HANDLE handle,DWORD timeout,BOOL alertable) {
    Scope timer(__builtin_return_address(0),5,timeout); DWORD result=WaitForSingleObjectEx(handle,timeout,alertable);timer.finish(result);return result;
}
static DWORD WINAPI waitMultiple(DWORD n,const HANDLE* handles,BOOL all,DWORD timeout) {
    Scope timer(__builtin_return_address(0),6,timeout); DWORD result=WaitForMultipleObjects(n,handles,all,timeout);timer.finish(result);return result;
}
static HANDLE WINAPI createA(LPCSTR name,DWORD access,DWORD share,LPSECURITY_ATTRIBUTES attr,DWORD how,DWORD flags,HANDLE source) {
    Scope timer(__builtin_return_address(0),7,how);HANDLE result=CreateFileA(name,access,share,attr,how,flags,source);
    timer.finish(result!=INVALID_HANDLE_VALUE);return result;
}
static HANDLE WINAPI createW(LPCWSTR name,DWORD access,DWORD share,LPSECURITY_ATTRIBUTES attr,DWORD how,DWORD flags,HANDLE source) {
    Scope timer(__builtin_return_address(0),8,how);HANDLE result=CreateFileW(name,access,share,attr,how,flags,source);
    timer.finish(result!=INVALID_HANDLE_VALUE);return result;
}
static Import imports[]={
    {0x72532c,"EnterCriticalSection",reinterpret_cast<void*>(&enter),nullptr},
    {0x72531c,"WaitForSingleObject",reinterpret_cast<void*>(&wait),nullptr},
    {0x725354,"Sleep",reinterpret_cast<void*>(&sleep),nullptr},
    {0x725308,"SleepEx",reinterpret_cast<void*>(&sleepEx),nullptr},
    {0x7252f4,"ReadFile",reinterpret_cast<void*>(&read),nullptr},
    {0x725350,"WaitForSingleObjectEx",reinterpret_cast<void*>(&waitEx),nullptr},
    {0x7251a0,"WaitForMultipleObjects",reinterpret_cast<void*>(&waitMultiple),nullptr},
    {0x7252d8,"CreateFileA",reinterpret_cast<void*>(&createA),nullptr},
    {0x7252f8,"CreateFileW",reinterpret_cast<void*>(&createW),nullptr}
};
static bool replace(Import& item,void* from,void* to) {
    void** slot=reinterpret_cast<void**>(image+item.rva);
    DWORD protection=0;
    if(!VirtualProtect(slot,sizeof(*slot),PAGE_READWRITE,&protection)) return false;
    bool exchanged=InterlockedCompareExchangePointer(slot,to,from)==from;
    DWORD old=0;
    bool restored=VirtualProtect(slot,sizeof(*slot),protection,&old)!=0;
    return exchanged && restored;
}
static int start() {
    if(owner)return 0;
    image=reinterpret_cast<unsigned char*>(GetModuleHandleW(nullptr));
    if(!image)return 0;
    auto dos=reinterpret_cast<IMAGE_DOS_HEADER*>(image);
    if(dos->e_magic!=IMAGE_DOS_SIGNATURE || dos->e_lfanew<=0 || dos->e_lfanew>4096)return 0;
    auto pe=reinterpret_cast<IMAGE_NT_HEADERS32*>(image+dos->e_lfanew);
    const unsigned char play[]={0x55,0x8b,0xec,0x56,0x8b,0x75,0x0c,0x57};
    if(pe->Signature!=IMAGE_NT_SIGNATURE || pe->FileHeader.Machine!=IMAGE_FILE_MACHINE_I386 ||
       pe->FileHeader.TimeDateStamp!=0x50c7795d || pe->OptionalHeader.SizeOfImage!=0x945000 ||
       memcmp(image+0x257470,play,sizeof(play)))return 0;
    HMODULE kernel=GetModuleHandleW(L"kernel32.dll");
    if(!kernel)return 0;
    for(auto& item:imports) {
        item.original=reinterpret_cast<void*>(GetProcAddress(kernel,item.name));
        if(!item.original || *reinterpret_cast<void**>(image+item.rva)!=item.original)return 0;
    }
    unsigned installed=0;
    for(auto& item:imports) {
        if(!replace(item,item.original,item.replacement)) {
            // Include the current slot if protection restoration failed after exchange.
            if(*reinterpret_cast<void**>(image+item.rva)==item.replacement)replace(item,item.replacement,item.original);
            while(installed) {auto& old=imports[--installed];replace(old,old.replacement,old.original);}
            return 0;
        }
        ++installed;
    }
    InterlockedExchange(&owner,LONG(GetCurrentThreadId()));
    return 1;
}
static int stop() {
    if(DWORD(owner)!=GetCurrentThreadId())return 0;
    InterlockedExchange(&scopeMask,0);
    InterlockedExchange(&owner,0);
    bool ok=true;
    for(auto& item:imports) if(!replace(item,item.replacement,item.original))ok=false;
    wchar_t path[MAX_PATH]{};
    DWORD n=GetEnvironmentVariableW(L"SHELTERVR_G3_RUN",path,MAX_PATH);
    if(!n || n>=MAX_PATH-24)return 0;
    wcscat(path,L"\\audio-waits.csv");
    FILE* f=_wfopen(path,L"w");
    if(!f)return 0;
    fprintf(f,"begin,end,cycles,callerRva,api,argument,result,scope\n");
    for(unsigned i=0;i<count;++i) {
        const auto& e=events[i];
        fprintf(f,"%lld,%lld,%lld,%x,%s,%u,%u,%u\n",e.begin,e.end,e.cycles,e.caller,imports[e.api].name,e.argument,e.result,e.scope);
    }
    bool saved=ferror(f)==0 && !lost;
    if(fclose(f))saved=false;
    path[n]=0;
    wcscat(path,L"\\audio-wait-counts.csv");
    f=_wfopen(path,L"w");
    if(!f)return 0;
    fprintf(f,"api,calls\n");
    for(unsigned i=0;i<sizeof(imports)/sizeof(imports[0]);++i)fprintf(f,"%s,%u\n",imports[i].name,calls[i]);
    if(ferror(f))saved=false;
    if(fclose(f))saved=false;
    return ok && saved?1:0;
}
static int command(int action) {
    if(action==1)return start();
    if(action==0)return stop();
    if(DWORD(owner)!=GetCurrentThreadId() || action<2 || action>5)return 0;
    LONG bit=action<4?1:2;
    InterlockedExchange(&scopeMask,action%2==0?scopeMask|bit:scopeMask&~bit);
    if(!(action&1))mixerPolls&=~unsigned(bit);
    else if(mixerPolls&unsigned(bit))return 2;
    return 1;
}
}
#endif
