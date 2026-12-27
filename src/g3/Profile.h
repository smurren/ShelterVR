// Included inside the plugin's private namespace. One in-flight sample.
// GL timestamps include possible idle time between submitted commands.
struct PairProfile {
    PFNGLGENQUERIESPROC gen{};
    PFNGLDELETEQUERIESPROC remove{};
    PFNGLQUERYCOUNTERPROC stamp{};
    PFNGLGETQUERYOBJECTIVPROC available{};
    PFNGLGETQUERYOBJECTUI64VPROC read64{};
    PFNGLGETQUERYIVPROC query{};
    PFNGLBEGINQUERYPROC start{};
    PFNGLENDQUERYPROC end{};
    GLuint names[3]{};
    struct Row {
        unsigned attempt,observed;
        int frame;
        Tick issue,finish,poll;
        GLuint64 first,last,vertices;
    } rows[capacity/31+1]{};
    unsigned count{};
    bool active{},pending{};
    template<class T> static bool find(T& fn,const char* name) {
        auto p=wglGetProcAddress(name);
        if(uintptr_t(p)<=3 || uintptr_t(p)==UINTPTR_MAX) return false;
        fn=reinterpret_cast<T>(p);
        return true;
    }
    void init(const char* version) {
        int (WINAPI *interval)()=nullptr;
        if(find(interval,"wglGetSwapIntervalEXT")) fprintf(logFile,"desktop swap interval=%d\n",interval());
        if(strncmp(version,"4.6",3) || !find(gen,"glGenQueries") || !find(remove,"glDeleteQueries") ||
           !find(stamp,"glQueryCounter") || !find(available,"glGetQueryObjectiv") ||
           !find(read64,"glGetQueryObjectui64v") || !find(query,"glGetQueryiv") ||
           !find(start,"glBeginQuery") || !find(end,"glEndQuery")) return;
        GLint bits=0,vertexBits=0;
        query(GL_TIMESTAMP,GL_QUERY_COUNTER_BITS,&bits);
        query(GL_VERTICES_SUBMITTED,GL_QUERY_COUNTER_BITS,&vertexBits);
        fprintf(logFile,"profile timestampBits=%d vertexBits=%d stride=31\n",bits,vertexBits);
        if(bits>=32 && vertexBits>=32) gen(3,names);
    }
    void begin(unsigned id,int frame) {
        if(!names[0] || active) return;
        if(pending) {
            // Check only on later frames. Never drain the pipeline to obtain a result.
            for(GLuint name:names) {
                GLint ready=0;
                available(name,GL_QUERY_RESULT_AVAILABLE,&ready);
                if(!ready) return;
            }
            Row& r=rows[count-1];
            read64(names[0],GL_QUERY_RESULT,&r.first);
            read64(names[1],GL_QUERY_RESULT,&r.last);
            read64(names[2],GL_QUERY_RESULT,&r.vertices);
            r.observed=id;
            r.poll=now();
            pending=false;
        }
        if(id%31!=1) return;
        GLint owner=0;
        query(GL_VERTICES_SUBMITTED,GL_CURRENT_QUERY,&owner);
        if(owner) return;
        Row& r=rows[count++];
        r.attempt=id;
        r.frame=frame;
        r.issue=now();
        stamp(names[0],GL_TIMESTAMP);
        start(GL_VERTICES_SUBMITTED,names[2]);
        active=true;
    }
    void finish() {
        if(!active) return;
        GLint owner=0;
        query(GL_VERTICES_SUBMITTED,GL_CURRENT_QUERY,&owner);
        if(GLuint(owner)!=names[2]) {
            active=false;
            return;
        }
        end(GL_VERTICES_SUBMITTED);
        stamp(names[1],GL_TIMESTAMP);
        rows[count-1].finish=now();
        pending=true;
        active=false;
    }
    bool close() {
        if(!names[0]) return true;
        finish();
        remove(3,names);
        return eyes.clean("profile retirement");
    }
    void write(FILE* f) {
        fprintf(f,"attempt,frame,observedAt,issue,finish,poll,firstNs,lastNs,vertices\n");
        for(unsigned i=0;i<count;++i) {
            const Row& r=rows[i];
            fprintf(f,"%u,%d,%u,%lld,%lld,%lld,%llu,%llu,%llu\n",r.attempt,r.frame,r.observed,
                r.issue,r.finish,r.poll,r.first,r.last,r.vertices);
        }
    }
};
PairProfile profile;
