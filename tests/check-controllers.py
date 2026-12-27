"""Run with Python 3 and a C++17 compiler. Uses only local source files."""
import json, subprocess, os, tempfile, re
from pathlib import Path
root=Path(__file__).resolve().parents[1]
g=root/'tools/g3'
m=json.loads((g/'pad-actions.json').read_text())
actions={a['name'].split('/')[-1]:a['type'] for a in m['actions']}
assert len(actions)==len(m['actions'])==14
native=(root/'src/g3/Controller.h').read_text()
names=re.search(r'const char\* names\[\]=\{(.*?)\};',native).group(1)
assert set(json.loads('['+names+']'))==set(actions)
assert len(m['default_bindings'])==9
expected={
 'playstation_vr2_sense':('joystick','Rcross','Rcircle',None,None),
 'oculus_touch':('joystick','Ra','Rb','Ly','Lx'),
 'knuckles':('thumbstick','Ra','Rb','Lb','La'),
 'frame_controller':('thumbstick','Ra','Rb','Rmenu','Lview'),
 'vive_controller':('trackpad','Rgrip','Lgrip','Rapplication_menu','Lapplication_menu'),
 'vive_cosmos_controller':('joystick','Ra','Rb','Ly','Lx'),
 'vive_focus3_controller':('joystick','Ra','Rb','Ly','Lx'),
 'holographic_controller':('joystick','Rgrip','Lgrip','Rapplication_menu','Lapplication_menu'),
 'pico_controller':('joystick','Ra','Rb','Ly','Lx')}
assert {b['controller_type'] for b in m['default_bindings']}==set(expected)
assert {p.name for p in g.glob('pad-*.json')}=={'pad-actions.json'}|{b['binding_url'] for b in m['default_bindings']}
with tempfile.TemporaryDirectory() as td:
    exe=Path(td)/'test.exe'
    subprocess.run([os.getenv('CXX','g++'),'-std=c++17','-Wall','-Wextra','-Werror','-I'+str(root/'src/g3'),str(root/'tests/controller.cpp'),'-o',str(exe)],check=True)
    for entry in m['default_bindings']:
        t=entry['controller_type']
        assert entry['binding_url']=='pad-'+('psvr2_sense_controller' if t=='playstation_vr2_sense' else t)+'.json'
        profile=json.loads((g/entry['binding_url']).read_text())
        assert profile['controller_type']==t
        used=set()
        found={}
        for src in profile['bindings']['/actions/shelter']['sources']:
            _,user,hand,side,component,button=src['path'].split('/')
            assert (user,hand,component)==('user','hand','input') and side in ('left','right')
            assert button!='system'
            if t=='playstation_vr2_sense':
                button={side+'_stick':'joystick',side[0]+'2':'trigger',side[0]+'1':'grip',
                        'cross':'cross','circle':'circle','square':'square','triangle':'triangle'}[button]
            for slot,info in src['inputs'].items():
                key=src['path'],slot
                assert key not in used
                used.add(key)
                action=info['output'].split('/')[-1]
                assert info['output']=='/actions/shelter/in/'+action and action not in found
                assert actions[action]==dict(position='vector2',pull='vector1',click='boolean')[slot]
                assert src['mode']=={'trigger':'trigger','trackpad':'trackpad','joystick':'joystick','thumbstick':'joystick'}.get(button,'button')
                found[action]=side[0].upper()+button
        axis,*buttons=expected[t]
        assert (found['walk'],found['orbit'])==('L'+axis,'R'+axis)
        assert (found['slow'],found['fast'])==('Ltrigger','Rtrigger')
        assert [found.get(a) for a in ('ok','back','pause','recenter')]==buttons
        if axis!='trackpad':
            assert [found[k+'click'] for k in ('left','right')]==['L'+axis,'R'+axis]
        subprocess.run([str(exe)]+[v[0]+k for k,v in found.items()],check=True)
        print('PASS',t)
print('9 binding files checked. Synthetic OpenVR input only.')
