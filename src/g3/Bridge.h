#pragma once
#include "Tracking.h"

using Tick=long long;
struct Attempt : Frame {
    int unityFrame=0, generation=0;
    int panelMode=0;
    bool standingReset=false;
    unsigned opticsEvent=0;
    bool opticsApplied=false;
    Tick dispatch=0,ready=0,rendered=0,done=0;
    unsigned previous=0,fence=0;
};

// Only the verified Unity callback thread touches the session. No waits on
// managed work. Exactly one acquisition and at most one submit per frame.
struct Bridge {
    Session session;
    PairOrder order;
    Reference reference, interfaceReference;
    Attempt* active=nullptr;
    unsigned prior=0;
    bool loading=false;
    unsigned pendingOptics=0;
    bool confirming=false;
    Optics candidate{};

    // Only read on a pending change. Compare both complete eyes before
    // committing any new projection or transform.
    bool matches(const Optics& next) const {
        if(candidate.w!=next.w || candidate.h!=next.h)return false;
        constexpr float epsilon=.00001f;
        for(int i=0;i<2;i++){
            const auto& a=candidate.eye[i];
            const auto& b=next.eye[i];
            if(fabsf(a.l-b.l)>epsilon || fabsf(a.r-b.r)>epsilon ||
               fabsf(a.t-b.t)>epsilon || fabsf(a.b-b.b)>epsilon)return false;
            for(int j=0;j<3;j++)for(int k=0;k<4;k++)
                if(fabsf(a.offset.m[j][k]-b.offset.m[j][k])>epsilon)return false;
        }
        return true;
    }
    void refresh(Attempt& row,float* output) {
        Optics next{};
        bool valid=next.read(session.sys);
        if(!session.current()){row.state=State::Lost;return;}
        const bool resize=valid && (next.w!=session.w || next.h!=session.h);
        if(valid && !resize){
            // Compatible targets can use this pose. Verify in the same
            // acquisition so we never clear a good publication just to wait.
            candidate=next;
            next=Optics{};
            valid=next.read(session.sys);
            if(!session.current()){row.state=State::Lost;return;}
        }
        if(!valid || (resize && !confirming) || !matches(next)){
            // Only replacement storage requires confirmation across waits.
            confirming=resize;
            candidate=next;
            row.state=State::Changed;
            return;
        }
        static_cast<Optics&>(session)=next;
        row.opticsApplied=true;
        row.opticsEvent=pendingOptics;
        pendingOptics=0;
        confirming=false;
        if(resize){
            output[0]=float(next.w);
            output[1]=float(next.h);
            row.state=State::Changed;
        }
    }

    // The compositor owns this solid fade even when Unity is inside its
    // loader. No borrowed texture or render callback is required to set it.
    bool conceal() {
        if(loading)return true;
        if(!session.current() || !session.comp->FadeToColor)return false;
        session.comp->FadeToColor(0,0,0,0,1,true);
        session.comp->FadeToColor(0,0,0,0,1,false);
        loading=true;
        return true;
    }
    void reveal() {
        if(!loading)return;
        if(session.current()) {
            session.comp->FadeToColor(0,0,0,0,0,false);
            session.comp->FadeToColor(0,0,0,0,0,true);
        }
        loading=false;
    }

    template<class Graphics>
    int acquire(Graphics& gl,Attempt& row,int frame,unsigned id,unsigned pid,bool recenter,float* output,bool panel=false) {
        if(!order.begin(frame)) return -1;
        active=&row;
        row.id=id;
        row.unityFrame=frame;
        row.panelMode=panel?1:0;
        row.dispatch=session.clock();
        row.state=session.acquire(row,pid,&row.opticsEvent);
        if(row.opticsEvent)pendingOptics=row.opticsEvent;
        if(row.state!=State::Ready)confirming=false;
        // An origin change is delivered before WaitGetPoses. Never reuse a pre-reset head.
        // Close this attempt and use the next ordinary acquisition. Both
        // anchors are stale even when only the menu is currently visible.
        if(row.state==State::Changed && (row.event==EVREventType_VREvent_StandingZeroPoseReset ||
           row.event==EVREventType_VREvent_ChaperoneUniverseHasChanged ||
           row.event==EVREventType_VREvent_PropertyChanged)){ // only CurrentUniverseId returns Changed
            row.standingReset=true;
            reference.needsOrigin=interfaceReference.needsOrigin=true;
        }
        row.previous=prior;
        prior=0;
        row.fence=gl.sample();
        row.ready=session.clock();
        if(!gl.clean() || row.fence==0x911D) row.state=State::Error;
        if(row.state==State::Ready && pendingOptics)refresh(row,output);
        if(row.state==State::Ready) {
            Reference& reference=panel?interfaceReference:this->reference;
            if(reference.needsOrigin && session.comp->GetTrackingSpace()!=ETrackingUniverseOrigin_TrackingUniverseStanding){
                row.state=State::Tracking;
            }else if(reference.locate(session,row.pose.mDeviceToAbsoluteTracking,recenter,output)) {
                row.generation=reference.generation;
                return 1;
            }else row.state=State::Tracking;
        }
        order.take(frame);
        row.done=session.clock();
        // No pose or source copy on the boundary. Keep the compositor
        // publication and the loading veil under their existing owners.
        if(row.standingReset && row.state==State::Changed)return 2;
        if(row.state==State::Changed && (pendingOptics || row.opticsApplied)){
            session.clear();
            return row.opticsApplied?4:2; // resize before the next acquisition
        }
        if(row.state==State::Tracking || row.state==State::Focus) {
            session.clear();
            if(row.state==State::Focus)reveal();
            return 2;
        }
        return -2;
    }

    template<class Graphics>
    int submit(Graphics& gl,int frame) {
        if(!active || !order.take(frame)) return -3;
        Attempt& row=*active;
        row.rendered=session.clock();
        if(!gl.markDraw()) { row.state=State::Error; return -4; }
        prior=row.pair=row.id;
        row.state=session.submit(row,gl);
        row.done=session.clock();
        if(row.state==State::Submitted) return 1;
        if(row.state==State::Focus) { session.clear(); reveal(); return 2; }
        return -5;
    }
    void pause(bool retainLoading=false) {
        confirming=false;
        order.pending=-1;
        session.clear();
        active=nullptr;
        if(!retainLoading)reveal();
    }
};
