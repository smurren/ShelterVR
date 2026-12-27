#pragma once
#include <math.h>

// Pure CPU query. No Unity pointers or retained state. Each leaf is an
// opaque triangle with three indices into the same reverse-edge table.
namespace night {
struct V {
    float x,y,z;
    V operator-(V b)const{return {x-b.x,y-b.y,z-b.z};}
    V operator+(V b)const{return {x+b.x,y+b.y,z+b.z};}
    V operator*(float k)const{return {x*k,y*k,z*k};}
    float dot(V v)const{return x*v.x+y*v.y+z*v.z;}
    V cross(V v)const{return {y*v.z-z*v.y,z*v.x-x*v.z,x*v.y-y*v.x};}
};
inline V vec(const float* p){return {p[0],p[1],p[2]};}

struct Query {
    const float* faces;
    const int* links;
    int count;
    V origin, axis, inv;
    float stop, slope;
    static constexpr float margin=.52f;
    int patch[144], used;

    // All eligible segments from an eye to the target lie inside this
    // widening cone. Test the quadratic along the entire edge, not its ends.
    bool edge(V a,V b,float u,float v,int neighbour) {
        V p=a-axis*u, d=(b-axis*v)-p;
        float r=margin+slope*(u+margin), dr=slope*(v-u);
        float A=d.dot(d)-dr*dr, B=p.dot(d)-r*dr, C=p.dot(p)-r*r;
        if(C>.02f && A+2*B+C>.02f && !(B<0 && -B<A && C-B*B/A<=.02f))return true;
        if(neighbour<0 || neighbour>=count)return false;
        for(int i=0;i<used;i++)if(patch[i]==neighbour)return true;
        if(used==144)return false;
        patch[used++]=neighbour;
        return true;
    }

    bool covers(int id){
        const float* start=faces+12*id;
        V a=vec(start)-origin, n=vec(start+9);
        float h=-a.dot(n), den=-axis.dot(n);
        if(!(h>margin && h<den*stop))return false;
        V p=axis*(h/den), b=vec(start+3)-origin, c=vec(start+6)-origin;
        if((b-a).cross(p-a).dot(n)<=0 || (c-b).cross(p-b).dot(n)<=0 ||
           (a-c).cross(p-c).dot(n)<=0)return false;
        // The centre ray crosses the patch toward its back. Rule out any
        // reverse crossing of that ray. Signed intersection count then stays
        // positive for the entire cone unless a ray escapes through a boundary
        // or an endpoint. Follow all possibly crossed edges, including folds.
        used=1;
        patch[0]=id;
        for(int i=0;i<used;i++){
            int k=patch[i];
            const float* f=faces+12*k;
            V x=vec(f)-origin,y=vec(f+3)-origin,z=vec(f+6)-origin;
            float u=x.dot(axis), v=y.dot(axis), w=z.dot(axis);
            if(!(u>1 && v>1 && w>1 && u<stop && v<stop && w<stop))return false;
            // A back-facing crossing projects with positive winding. Demand
            // a separating edge with slack if the face is even nearly tangent.
            V normal=vec(f+9);
            if(!(normal.dot(normal)>.99f))return false;
            if(axis.dot(normal)>=-.0001f && !(x.cross(y).dot(axis)<-.02f ||
               y.cross(z).dot(axis)<-.02f || z.cross(x).dot(axis)<-.02f))return false;
            if(!edge(x,y,u,v,links[k*3]) || !edge(y,z,v,w,links[k*3+1]) ||
               !edge(z,x,w,u,links[k*3+2]))return false;
        }
        return true;
    }

    static bool clip(float a,float b,float pos,float d,float& nearT,float& farT){
        if(!d)return pos>=a && pos<=b;
        float l=((d>0?a:b)-pos)*d, r=((d>0?b:a)-pos)*d;
        if(l>nearT)nearT=l;
        if(r<farT)farT=r;
        return nearT<=farT;
    }

    // The hierarchy is flattened in pre-order. A miss skips a whole branch.
    int find(const float* tree,int nodes,V center,float radius,int seed){
        V delta=center-origin;
        float len=sqrtf(delta.dot(delta));
        if(!(len>60 && radius>0 && len>3*radius && len<750))return -1;
        axis=delta*(1/len);stop=len-radius;
        // Enclose both endpoint balls with the common outside tangent.
        // r(u) = margin + slope*(u+margin) in edge() adds slack at the
        // eye end. The distance to the cone wall at the target is at
        // least margin + slope*len/sqrt(1+slope*slope).
        float dr=radius>margin ? radius-margin : 0;
        slope=dr/sqrtf(len*len-dr*dr);
        if(seed>=0 && seed<count && covers(seed))return seed;
        inv={axis.x?1/axis.x:0,axis.y?1/axis.y:0,axis.z?1/axis.z:0};
        for(int i=0;i<nodes;){
            const float* b=tree+9*i;
            float l=0,r=stop;
            if(!clip(b[0],b[3],origin.x,inv.x,l,r) || !clip(b[2],b[5],origin.z,inv.z,l,r) ||
               !clip(b[1],b[4],origin.y,inv.y,l,r)){
                int next=(int)b[8];
                if(next<=i)return -1;
                i=next;
                continue;
            }
            int first=(int)b[6],end=(int)b[7];
            if(first<0 || end>count)return -1;
            for(int k=first;k<end;k++)if(covers(k))return k;
            ++i;
        }
        return -1;
    }
};
}

extern "C" __declspec(dllexport) int __cdecl NightOcclusion(
    const float* faces,const int* links,int count,const float* tree,int nodes,
    const float* targets,int* hits,int size,int first,int stride,float x,float y,float z){
    if(!faces || !links || !tree || !targets || !hits || count<=0 || count>65536 ||
       nodes<=0 || nodes>131072 || size<1 || size>8192 || first<0 || first>=stride ||
       stride>64)return 0;
    night::Query q{};
    q.faces=faces;q.links=links;q.count=count;q.origin={x,y,z};
    for(int i=first;i<size;i+=stride){
        // Only postpone fresh searches for *visible* objects. A retained
        // hidden result always requires a current certificate for both eyes.
        if(hits[i]<-1){++hits[i];continue;}
        int id=q.find(tree,nodes,night::vec(targets+4*i),targets[4*i+3],hits[i]);
        hits[i]=id<0?-3:id;
    }
    return 1;
}
