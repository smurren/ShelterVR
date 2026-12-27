#pragma once
#include "../g2b/Session.h"

// Rows contain the relative eye's right, up, forward columns and position
// in Unity coordinates, followed by the four asymmetric projection terms.
struct Reference {
    Pose origin{};
    int generation=0;
    bool needsOrigin=false;

    bool locate(const Session& session,const Pose& head,bool recenter,float* output) {
        if(!rigid(head)) return false;
        if(!generation || recenter || needsOrigin) {
            Pose candidate{};
            if(anchor(head,candidate)) {
                origin=candidate;
                needsOrigin=false;
                ++generation;
            } else if(!generation || needsOrigin) return false;
        }
        Pose relative=compose(inverse(origin),head);
        for(int i=0;i<2;i++) {
            const Eye& eye=session.eye[i];
            Pose view=compose(relative,eye.offset);
            float* dst=output+i*16;
            // Flip local and world Z for rotation, world Z only for translation.
            for(int row=0;row<3;row++)
                for(int col=0;col<4;col++)
                    dst[row*4+col]=(row==2)!=(col==2)?-view.m[row][col]:view.m[row][col];
            dst[12]=eye.projection[0];
            dst[13]=eye.projection[5];
            dst[14]=eye.projection[8];
            dst[15]=eye.projection[9];
        }
        output[32]=float(generation);
        return true;
    }
};

struct PairOrder {
    int lastFrame=-1;
    int pending=-1;
    bool begin(int frame) {
        if(frame<=lastFrame || pending>=0) return false;
        pending=lastFrame=frame;
        return true;
    }
    bool take(int frame) {
        if(frame<0 || frame!=pending) return false;
        pending=-1;
        return true;
    }
};
