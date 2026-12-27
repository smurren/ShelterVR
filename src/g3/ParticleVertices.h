#pragma once
// Optional specialization of one mesh-particle packing call in the pinned
// private x86 player. No camera state, visibility or simulation is cached.
#include <immintrin.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

namespace foam {
struct Stream { const unsigned char* base; int stride; };
struct Vertex { float position[3],normal[3]; unsigned color; float uv[2],tangent[4]; };
static_assert(sizeof(Stream)==8 && sizeof(Vertex)==52,"Unexpected x86 vertex ABI");

#define FOAM_PARAMETERS const Stream* position,const Stream* normal,const Stream* tangent, \
    const Stream* colors,const Stream* uv,unsigned tint,const float* world,const float* basis,Vertex* out,int count
#define FOAM_INPUTS position,normal,tangent,colors,uv,tint,world,basis
using Pack=void(__cdecl*)(FOAM_PARAMETERS);
static Pack original;
static unsigned char* image;
static DWORD thread;
static bool installed,requested,control;
static bool wide;
#ifdef SHELTERVR_GUARD
static bool stockColor,stockMesh;
#endif
static unsigned packed,checks,rejected,reference;
static constexpr int size=197;
static bool compact=false;
static Vertex scratch[size];

// Unity runs this x87 loop at 53-bit precision. Round once on storage.
// Preserve the multiply/add order and the integer colour division.
static __m128 transform(const float* m,const float* v,bool point) {
    __m128d x=_mm_set1_pd(v[0]),y=_mm_set1_pd(v[1]),z=_mm_set1_pd(v[2]);
    auto pair=[&](int k) {
        auto column=[&](int offset) {
            __m128 low=_mm_setzero_ps();
            memcpy(&low,m+k+offset,2*sizeof(float));
            return _mm_cvtps_pd(low);
        };
        auto xy=_mm_add_pd(_mm_mul_pd(x,column(0)),_mm_mul_pd(y,column(4)));
        auto xyz=_mm_add_pd(xy,_mm_mul_pd(z,column(8)));
        return _mm_cvtpd_ps(point?_mm_add_pd(xyz,column(12)):xyz);
    };
    return _mm_movelh_ps(pair(0),pair(2));
}

static void prepare(FOAM_PARAMETERS) {
    const auto* w=reinterpret_cast<const unsigned char*>(&tint);
    for(int i=0;i<count;i++) {
        auto offset=i*sizeof(Vertex);
        auto vector=[&](const Stream* s){return reinterpret_cast<const float*>(s->base+offset);};
        auto p=transform(world,vector(position),true);
        auto n=transform(basis,vector(normal),false);
        auto t=transform(basis,vector(tangent),false);
        auto* c=colors->base+offset;
        memcpy(out[i].position,&p,12);
        memcpy(out[i].normal,&n,12);
        out[i].color=(w[0]*c[0]/255u)|((w[1]*c[1]/255u)<<8)|
                     ((w[2]*c[2]/255u)<<16)|((w[3]*c[3]/255u)<<24);
        memcpy(out[i].uv,uv->base+offset,8);
        memcpy(out[i].tangent,&t,12);
        out[i].tangent[3]=vector(tangent)[3];
    }
}

// Four output components per vector. No FMA or single-precision
// intermediates. The high component of each triple is overwritten below.
__attribute__((target("avx2"))) static void prepareWide(FOAM_PARAMETERS) {
    const __m128i weights=_mm_cvtepu8_epi16(_mm_cvtsi32_si128(tint));
    for(int i=0;i<count;i++){
        const int offset=i*sizeof(Vertex);
        #define VECTOR(s) reinterpret_cast<const float*>((s)->base+offset)
        #define COLUMN(m,j) _mm256_cvtps_pd(_mm_loadu_ps((m)+(j)))
        #define PRODUCT(m,j,v) _mm256_mul_pd(_mm256_set1_pd((v)[j]),COLUMN(m,4*(j)))
        #define XYZ(m,v) _mm256_add_pd(_mm256_add_pd(PRODUCT(m,0,v),PRODUCT(m,1,v)),PRODUCT(m,2,v))
        __m128 p=_mm256_cvtpd_ps(_mm256_add_pd(XYZ(world,VECTOR(position)),COLUMN(world,12)));
        __m128 n=_mm256_cvtpd_ps(XYZ(basis,VECTOR(normal)));
        __m128 t=_mm256_cvtpd_ps(XYZ(basis,VECTOR(tangent)));
        unsigned c;
        memcpy(&c,colors->base+offset,4);
        __m128i a=_mm_mullo_epi16(weights,_mm_cvtepu8_epi16(_mm_cvtsi32_si128(c)));
        __m128i scaled=_mm_mulhi_epu16(_mm_add_epi16(a,_mm_set1_epi16(1)),_mm_set1_epi16(257));
        __m128i rgba=_mm_packus_epi16(scaled,scaled);
        memcpy(&out[i],&p,16);
        n=_mm_blend_ps(n,_mm_castsi128_ps(_mm_slli_si128(rgba,12)),8);
        memcpy(reinterpret_cast<unsigned char*>(&out[i])+12,&n,16);
        memcpy(out[i].uv,uv->base+offset,8);
        _mm_storeu_ps(out[i].tangent,_mm_blend_ps(t,_mm_loadu_ps(VECTOR(tangent)),8));
        #undef VECTOR
        #undef COLUMN
        #undef PRODUCT
        #undef XYZ
    }
}
static void pack(FOAM_PARAMETERS){
    if(wide)prepareWide(FOAM_INPUTS,out,count);
    else prepare(FOAM_INPUTS,out,count);
}
static void __cdecl dispatch(FOAM_PARAMETERS) {
    unsigned short cw;
    asm volatile("fnstcw %0":"=m"(cw));
    if((count!=size && !(compact && count==39)) || GetCurrentThreadId()!=thread || rejected ||
       (cw&0xf00)!=0x200 || (_mm_getcsr()&0x6000)!=0 ||
       position->stride!=52 || normal->stride!=52 || tangent->stride!=52 ||
       colors->stride!=52 || uv->stride!=52) {
        original(FOAM_INPUTS,out,count);
        return;
    }
#ifdef SHELTERVR_GUARD
    if(control || stockMesh) {
#else
    if(control) {
#endif
        ++reference;
        original(FOAM_INPUTS,out,count);
        return;
    }
    if(packed<8 || !(packed&4095)) {
        original(FOAM_INPUTS,scratch,count);
        ++checks;
        pack(FOAM_INPUTS,out,count);
        if(memcmp(out,scratch,count*sizeof(Vertex))) {
            memcpy(out,scratch,count*sizeof(Vertex));
            ++rejected;
            return;
        }
    } else pack(FOAM_INPUTS,out,count);
    ++packed;
}
#undef FOAM_INPUTS
#undef FOAM_PARAMETERS

// The build verifies the whole file. Check the live caller, transform and
// colour helper again before touching just the aligned rel32 operand.
static unsigned fingerprint(unsigned offset,unsigned length) {
    unsigned f=2166136261u;
    for(unsigned i=0;i<length;i++)f=(f^image[offset+i])*16777619u;
    return f;
}
static bool redirect(bool enable) {
    auto* operand=reinterpret_cast<LONG*>(image+0xef650);
    auto relative=[&](Pack fn){return LONG(uintptr_t(fn)-uintptr_t(operand+1));};
    LONG from=relative(enable?original:dispatch),to=relative(enable?dispatch:original);
    if(*operand!=from)return false;
    DWORD prior=0,unused=0;
    if(!VirtualProtect(operand,4,PAGE_READWRITE,&prior))return false;
    bool changed=InterlockedCompareExchange(operand,to,from)==from;
    if(changed)installed=enable;
    bool restored=VirtualProtect(operand,4,prior,&unused)!=0;
    return changed && restored && FlushInstructionCache(GetCurrentProcess(),operand,4);
}
// Color-over-lifetime mode 1 evaluates a single gradient to RGBA8,
// converts the bytes to floats, then back to the same bytes before
// modulation. Use the original gradient and the same normalized age.
// Never share simulation state, ordering, visibility or screen positions.
namespace life {
using Apply=void(__thiscall*)(void*,void*,void*);
using Evaluate=unsigned*(__thiscall*)(void*,unsigned*,float);
static Apply stock;
static Evaluate evaluate;
static bool installed;
static unsigned calls,checks,rejected,other,peak;
static unsigned long long particles;
static constexpr unsigned limit=1024;
static unsigned proof[limit];

static void __fastcall apply(void* self,void*,void* data,void* colors) {
#ifdef SHELTERVR_GUARD
    if(stockColor)return stock(self,data,colors);
#endif
    if(GetCurrentThreadId()!=thread || control || rejected)return stock(self,data,colors);
    auto gradient=static_cast<unsigned char*>(self)+8;
    unsigned n=static_cast<unsigned*>(colors)[2];
    unsigned short cw;
    asm volatile("fnstcw %0":"=m"(cw));
    // Other gradient modes may also use an individual random factor.
    if(*reinterpret_cast<unsigned short*>(gradient+0x8c)!=1 || n<64 || n>limit ||
       (cw&0xf00)!=0x200 || (_mm_getcsr()&0x6000)!=0) {
        ++other;
        return stock(self,data,colors);
    }
    if(n>peak)peak=n;
    unsigned* dst=*static_cast<unsigned**>(colors);
    auto remain=static_cast<const float**>(data)[0x90/4];
    auto duration=static_cast<const float**>(data)[0xa0/4];
    bool compare=calls<16 || !(calls&511);
    // Check before writing any output. Keep the original evaluator on
    // invalid or denormal lifetime inputs.
    for(unsigned i=0;i<n;++i){
        if(!(duration[i]>=1e-20f && duration[i]<1e20f &&
             remain[i]>=-1e20f && remain[i]<1e20f)){
            ++other;
            return stock(self,data,colors);
        }
    }
    for(unsigned i=0;i<n;++i){
        unsigned tint;
        double life=duration[i];
        evaluate(gradient,&tint,float((life-remain[i])/life));
        unsigned c=dst[i];
        auto channel=[&](int shift){return (((c>>shift)&255)*((tint>>shift)&255)/255u)<<shift;};
        unsigned packed=channel(0)|channel(8)|channel(16)|channel(24);
        if(compare)proof[i]=packed;
        else dst[i]=packed;
    }
    if(compare){
        stock(self,data,colors);
        ++checks;
        if(memcmp(proof,dst,n*4))++rejected;
    }
    ++calls;
    particles+=n;
}

// The five-byte CALL lies within one aligned 8-byte word. Exchange
// that word atomically only when the original caller is intact.
static bool redirect(bool enable) {
    auto* site=image+0xe0d90;
    auto relative=[&](uintptr_t fn){return unsigned(fn-uintptr_t(site+5));};
    unsigned before=relative(uintptr_t(stock)),after=relative(uintptr_t(apply));
    long long expected,desired;
    memcpy(&expected,site,8);
    if(*site!=0xe8 || unsigned(expected>>8)!=(enable?before:after))return false;
    desired=expected ^ (static_cast<long long>(before^after)<<8);
    DWORD prior=0,unused=0;
    if(!VirtualProtect(site,8,PAGE_READWRITE,&prior))return false;
    bool ok=InterlockedCompareExchange64(reinterpret_cast<LONG64*>(site),desired,expected)==expected;
    if(ok)installed=enable;
    bool restored=VirtualProtect(site,8,prior,&unused)!=0;
    return ok && restored && FlushInstructionCache(GetCurrentProcess(),site,8);
}
static bool start() {
    if(fingerprint(0xe0d82,32)!=0x910a3be1 || fingerprint(0xf29c0,90)!=0xd6608659 ||
       fingerprint(0xf2920,149)!=0x6405ca6d || fingerprint(0xf1300,320)!=0x4d9d14d3 ||
       fingerprint(0x148770,820)!=0x3720665b)return true;
    evaluate=reinterpret_cast<Evaluate>(image+0x148770);
    stock=reinterpret_cast<Apply>(image+0xf29c0);
    return redirect(true);
}
static bool stop(FILE* log) {
    bool active=installed;
    bool ok=!active || redirect(false);
    if(log)fprintf(log,"particle gradients active=%d calls=%u particles=%llu peak=%u checks=%u rejected=%u other=%u restored=%d\n",
        active,calls,particles,peak,checks,rejected,other,ok);
    return ok && !rejected;
}
}

static bool start(bool enhanced=true) {
    wchar_t value[2]{};
    if(GetEnvironmentVariableW(L"SHELTERVR_PACKED_FOAM",value,2)!=1 || value[0]!=L'1')return true;
    compact=!(GetEnvironmentVariableW(L"SHELTERVR_RIVER_FOAM",value,2)==1 && value[0]==L'0');
    requested=true;
    wide=enhanced && IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE);
    image=reinterpret_cast<unsigned char*>(GetModuleHandleW(nullptr));
    if(installed || !image)return false;
    auto* dos=reinterpret_cast<IMAGE_DOS_HEADER*>(image);
    if(dos->e_magic!=IMAGE_DOS_SIGNATURE || dos->e_lfanew<=0 || dos->e_lfanew>4096)return false;
    auto* pe=reinterpret_cast<IMAGE_NT_HEADERS32*>(image+dos->e_lfanew);
    if(pe->Signature!=IMAGE_NT_SIGNATURE || pe->FileHeader.Machine!=IMAGE_FILE_MACHINE_I386 ||
       pe->FileHeader.TimeDateStamp!=0x50c7795d || pe->OptionalHeader.SizeOfImage!=0x945000 ||
       fingerprint(0xef61a,0x3a)!=0x96997401 || fingerprint(0xee970,0x1b4)!=0x610ea748 ||
       fingerprint(0xebe60,0x97)!=0xca313747)return false;
    original=reinterpret_cast<Pack>(image+0xee970);
    thread=GetCurrentThreadId();
    return redirect(true) && (!enhanced || life::start());
}
static bool stop(FILE* log) {
    if(!requested)return true;
    bool ok=thread==GetCurrentThreadId() && life::stop(log);
    ok=installed && thread==GetCurrentThreadId() && redirect(false) && ok;
    if(log)fprintf(log,"wide=%d\n",wide);
    if(log)fprintf(log,"packed particles calls=%u checks=%u mismatch=%u controls=%u restored=%d\n",
                   packed,checks,rejected,reference,ok);
    return ok;
}
}

