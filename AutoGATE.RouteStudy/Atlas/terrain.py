"""Build walkable samples from our offline Atlas. No external nav files."""
import base64, gzip, json, struct, zipfile
from pathlib import Path
root=Path(__file__).resolve().parent
text=(root/'成品/金碟路线画板.html').read_text(encoding='utf8')
maps=json.loads(text.split('const maps=',1)[1].split(', $=id=>',1)[0])
assert len(maps)==29
with zipfile.ZipFile(root.parent/'CourseGrid.zip','w',zipfile.ZIP_DEFLATED,compresslevel=8) as out:
 for m in maps:
  if m['desk']: continue
  buf=bytearray(struct.pack('<II',m['duty'],m['filter']))
  for p in (m['path'][0]['p'],m['path'][-1]['p']):buf.extend(struct.pack('<fff',*p))
  assert len(m['trophies'])==16
  for t in m['trophies']:buf.extend(struct.pack('<Ifff',t['id'],*t['p']))
  buf.extend(struct.pack('<I',len(m['links'])))
  for a,b in m['links']:buf.extend(struct.pack('<ffffff',*a,*b))
  samples=list(struct.iter_unpack('<hhhB',gzip.decompress(base64.b64decode(m['data']))))
  cells=[(x,y,z) for x,y,z,f in samples if f]
  assert len(cells)==m['main']
  # Keep intermediate platforms within two jumps of a known surface.
  bins={(x//500,y//200,z//500) for x,y,z in cells}
  nearby={(a+i,b+j,c+k) for a,b,c in bins for i in range(-2,3) for j in range(-2,3) for k in range(-2,3)}
  if m['duty'] in (604,605,708,709,710,927,928,929,931,932):
   def extra(x,y,z):
    if m['duty'] in (708,709,710) and 6500<x<12500 and 11800<y<15800 and 9500<z<17000:return True
    if m['duty']==931 and 5000<x<10500 and 1800<y<4500 and -10000<z<-4000:return True
    return (x//500,y//200,z//500) in nearby
   cells.extend((x,y,z) for x,y,z,f in samples if not f and extra(x,y,z))
  for c in cells:buf.extend(struct.pack('<hhh',*c))
  ent=zipfile.ZipInfo(str(m['duty']))
  ent.compress_type=zipfile.ZIP_DEFLATED
  out.writestr(ent,buf)
