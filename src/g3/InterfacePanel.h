#pragma once
// Unity owns the source texture and renders the tracking-space panel into
// both eyes. This native seam only copies the completed desktop color buffer.
struct InterfacePanel {
    GLuint source{};
    int width{},height{};
    unsigned captures{};
    HGLRC context{};
    PFNGLBINDFRAMEBUFFERPROC bind{};
    PFNGLCOPYTEXTURESUBIMAGE2DPROC copyImage{};
    PFNGLGETTEXTURELEVELPARAMETERIVPROC level{};
    PFNGLGETTEXTUREPARAMETERIVPROC parameter{};

    template<class T> bool load(T& fn,const char* name) {
        auto p=wglGetProcAddress(name);
        if(uintptr_t(p)<=3 || uintptr_t(p)==UINTPTR_MAX)return false;
        fn=reinterpret_cast<T>(p);return true;
    }
    void reset(){source=0;width=height=0;context=nullptr;}

    bool setSource(GLuint texture,int w,int h,FILE* log){
        reset();
        if(!texture || w<320 || h<200 || w>8192 || h>8192 || !wglGetCurrentContext())return false;
        if(!load(bind,"glBindFramebuffer") || !load(copyImage,"glCopyTextureSubImage2D") ||
           !load(level,"glGetTextureLevelParameteriv") || !load(parameter,"glGetTextureParameteriv")){
            if(log)fprintf(log,"panel source required GL procedures unavailable\n");
            return false;
        }
        GLint tw=0,th=0,format=0,target=0,samples=0,compressed=0;
        bool valid=glIsTexture(texture)!=0;
        if(valid){
            parameter(texture,GL_TEXTURE_TARGET,&target);
            level(texture,0,GL_TEXTURE_WIDTH,&tw);level(texture,0,GL_TEXTURE_HEIGHT,&th);
            level(texture,0,GL_TEXTURE_INTERNAL_FORMAT,&format);
            level(texture,0,GL_TEXTURE_SAMPLES,&samples);level(texture,0,GL_TEXTURE_COMPRESSED,&compressed);
        }
        GLenum error=glGetError();
        if(log)fprintf(log,"panel source=%u expected=%dx%d actual=%dx%d target=%x format=%x samples=%d compressed=%d GL=%x\n",
            texture,w,h,tw,th,target,format,samples,compressed,error);
        if(!valid || error || tw!=w || th!=h || target!=GL_TEXTURE_2D || samples || compressed ||
           (format!=GL_RGBA && format!=GL_RGBA8))return false;
        source=texture;width=w;height=h;context=wglGetCurrentContext();
        return true;
    }
    bool capture(FILE* log){
        if(!source || !context || wglGetCurrentContext()!=context)return false;
        GLint read=0,draw=0,drawBuffer=0,sourceRead=0;
        glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING,&read);glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING,&draw);
        glGetIntegerv(GL_DRAW_BUFFER,&drawBuffer);
        if(glGetError())return false;
        bind(GL_READ_FRAMEBUFFER,draw);glGetIntegerv(GL_READ_BUFFER,&sourceRead);
        GLenum setup=glGetError();
        if(!setup){
            glReadBuffer(drawBuffer);
            copyImage(source,0,0,0,0,0,width,height);
        }
        GLenum copied=glGetError();
        if(!setup)glReadBuffer(sourceRead);
        bind(GL_READ_FRAMEBUFFER,read);
        GLenum restored=glGetError();
        if(log && (!captures || setup || copied || restored))
            fprintf(log,"interface source copy %dx%d source=%u fbo=%d setup=%x copy=%x restore=%x\n",
                width,height,source,draw,setup,copied,restored);
        if(setup || copied || restored)return false;
        ++captures;
        return true;
    }
};
