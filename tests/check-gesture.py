"""Exercise a C++ translation of the two small C# routing/timing blocks.
This checks the state transitions only and does not compile the Unity mod.
"""
import os, tempfile, subprocess
from pathlib import Path
f=Path(__file__).resolve().parents[1]/'src/g3/GamepadMenu.cs'
cs=f.read_text()
route=cs[cs.index('private static bool Routed'):cs.index('private static void SampleCore')]
route=route.replace('private static ','').replace('ref int buttons','int& buttons').replace('Mathf.Abs','std::fabs')
route='\n'.join(l for l in route.splitlines() if 'Evidence.Write' not in l)
gesture=cs[cs.index('bool l=Held(8)'):cs.index('internal static bool Recenter()')].rstrip()
assert gesture.endswith('}')
gesture=gesture[:-1].replace('Time.realtimeSinceStartup','now')
cpp="""
#include <cmath>
#include <cassert>
bool gameInput,ready[4],active[4],armed=true,focused=true,runtimeReady=true,oldEdgeReset;
bool chordReleased,recenter;
float raw[5],smooth[5],chordSince=-1,repeatAt;
int ownerSlot,wire[24],held,pressed,released,direction;
bool Held(int i){return (held & (1<<i))!=0;}
float Decode(int x){assert(x==0);return 0;}
"""+route+"""
bool sample(float now,int vr,int conventional=0,int mask=4){
    oldEdgeReset=false;
    wire[12]=vr;
    Route(mask,conventional);
    held=conventional;
    recenter=false;
"""+gesture+"""
    return recenter;
}
int main(){
    for(bool world : {false,true}){
        gameInput=world;
        ownerSlot=0;
        assert(!sample(0,0));
        assert(!sample(1,768) && ownerSlot==3);
        assert(!sample(1.64f,768));
        assert(sample(1.66f,768));
        assert(!sample(2.5f,768));
        assert(!sample(3,0));
        assert(!sample(4,768));
        assert(!sample(4.3f,0));
        assert(!sample(5,768));
        assert(!sample(5.2f,0,1) && ownerSlot==0);
        assert(!sample(5.3f,0));
        assert(!sample(5.4f,768) && ownerSlot==3);
        assert(!sample(5.8f,768));
        assert(sample(6.1f,768));
        assert(!sample(7,0));
        assert(!sample(8,128) && held==128);
        assert(!sample(9,0));
        assert(!sample(10,768));
        assert(!sample(10.2f,0,0,0) && ownerSlot==0);
        assert(!sample(11,768) && ownerSlot==0);
        assert(!sample(12,0));
    }
}
"""
with tempfile.TemporaryDirectory() as td:
    p=Path(td)/'route.cpp'
    p.write_text('#include <initializer_list>\n'+cpp)
    out=Path(td)/'route.exe'
    subprocess.run([os.getenv('CXX','g++'),'-std=c++17','-Wall','-Wextra','-Werror',str(p),'-o',str(out)],check=True)
    subprocess.run([str(out)],check=True)
print('PASS translated recenter timing, source changes, disconnect, game and menu masks')
