import json,zipfile
from pathlib import Path
a=Path(__file__).resolve().parent
p=a/'成品'
s=(p/'金碟路线画板.html').read_text(encoding='utf8')
v=s.split('const maps=',1)[1].split(', $=id=>',1)[0]
assert len(json.loads(v))==29
out=p/'金碟3D路线画板.html'
out.write_text((a/'board3d.html').read_text(encoding='utf8').replace('/*MAPS*/[]',v).replace('/*ORBIT*/',(a/'orbit.js').read_text(encoding='utf8')),encoding='utf8')
with zipfile.ZipFile(a/'金碟3D路线画板.zip','w',zipfile.ZIP_DEFLATED) as f:
 f.write(out,out.name)
