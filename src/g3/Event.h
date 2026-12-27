#pragma once
#include <wchar.h>

// Get-ReadyIdentity serializes UTC DateTime ticks, not native FILETIME ticks.
struct LaunchIdentity {
    DWORD session=0, ids[3]{};
    long long ticks[3]{};
    bool parse(const wchar_t* text) {
        wchar_t extra;
        return swscanf(text,L"%lu vrserver=%lu/%lld vrcompositor=%lu/%lld vrmonitor=%lu/%lld%lc",
            &session,&ids[0],&ticks[0],&ids[1],&ticks[1],&ids[2],&ticks[2],&extra)==7 &&
            session && ids[0] && ids[1] && ids[2] && ids[0]!=ids[1] && ids[1]!=ids[2] && ids[0]!=ids[2];
    }
    bool matches(int i,DWORD found,FILETIME time) const {
        return session==found && ticks[i]==504911232000000000LL+
            (static_cast<long long>(time.dwHighDateTime)<<32)+time.dwLowDateTime;
    }
};

// Single managed publisher. The callback atomically claims its own token.
// Only an inline callback on the publishing thread can enter the bridge.
struct InlineEvent {
    volatile LONG queued=0;
    int last=0;
    int consumed=0;
    DWORD thread=0;
    static bool valid(int id) { return id>=0x300001 && id<0x400000; }
    bool arm(int id) {
        if(!valid(id) || id<=last || queued) return false;
        thread=GetCurrentThreadId();
        last=id;
        InterlockedExchange(&queued,id);
        return true;
    }
    bool claim(int id) {
        if(!valid(id) || InterlockedCompareExchange(&queued,-id,id)!=id) return false;
        if(thread==GetCurrentThreadId()) return true;
        InterlockedExchange(&queued,-1);
        return false;
    }
    void complete() { InterlockedExchange(&queued,0); }
    bool finish(int id) {
        if(!valid(id) || id!=last || id==consumed) return false;
        consumed=id;
        LONG state=InterlockedCompareExchange(&queued,0,id);
        if(state==-1) InterlockedExchange(&queued,0);
        return state==0;
    }
};
