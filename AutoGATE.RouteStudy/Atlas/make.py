import json,base64,struct,gzip,sys,csv,math
from pathlib import Path
from collections import defaultdict
here=Path(__file__).resolve().parent
src=Path(sys.argv[1])
out=here/'成品'
out.mkdir(exist_ok=True)
maps=[]
routes=json.loads(gzip.decompress((here.parent/'LeapPaths.gz').read_bytes()))
def export(m):
 pts=list(struct.iter_unpack('<hhh',(src/(str(m['duty'])+'.bin')).read_bytes()))
 cells=defaultdict(list)
 for i,(x,y,z) in enumerate(pts):cells[x,z].append(i)
 def near(p,dx=.55,dy=.4):
  x,y,z=[v*100 for v in p]
  r=math.ceil(dx*100/30)
  for a in range(-r,r+1):
   for b in range(-r,r+1):
    for i in cells.get(((round(x/30)+a)*30,(round(z/30)+b)*30),()):
     u,v,w=pts[i]
     if abs(v-y)<=dy*100 and (u-x)**2+(w-z)**2<=(dx*100)**2:yield i
 for t in m['trophies']:t['verified']=any(True for i in near(t['p']))
 # Emphasize continuous patches reached by route, device and trophy seeds.
 seeds=[s['p'] for s in m['path']]+[t['p'] for t in m['trophies']]+m['pads']+m['exits']+[m['start'],m['finish']]
 for r in routes:
  if r['Duty']==m['duty'] and r['Collect']:
   seeds.extend([[v['Point'][k] for k in ('X','Y','Z')] for v in r['Steps']])
 seen=set(i for p in seeds for i in near(p,1.25,1.2))
 q=list(seen)
 for i in q:
  x,y,z=pts[i]
  for k in [(x-30,z),(x+30,z),(x,z+30),(x,z-30)]:
   for j in cells.get(k,()):
    if j not in seen and abs(pts[j][1]-y)<=32:
     seen.add(j);q.append(j)
 m['n']=len(pts)
 m['main']=len(seen)
 b=bytearray()
 for i,(x,y,z) in sorted(enumerate(pts),key=lambda p:(p[1][2],p[1][0],p[1][1])):
  flag=0
  if i in seen:
   flag=1
   for k in [(x-30,z),(x+30,z),(x,z-30),(x,z+30)]:
    if not any(abs(pts[j][1]-y)<=23 for j in cells.get(k,())):
     flag=2
     break
  b+=struct.pack('<hhhB',x,y,z,flag)
 m['data']=base64.b64encode(gzip.compress(b,5,mtime=0)).decode()
 print(m['duty'],len(seen),len(pts),sum(t['verified'] for t in m['trophies']))
for p in sorted(src.glob('*.json')):
 m=json.loads(p.read_text(encoding='utf8'))
 export(m)
 maps.append(m)
maps.sort(key=lambda m:(m['zone']==144,m['zone'],m['duty']))
assert len(maps)==29 and len(set(m['duty'] for m in maps))==29 and sum(len(m['trophies']) for m in maps)==432
with (out/'全部点位.csv').open('w',newline='',encoding='utf-8-sig') as f:
 w=csv.writer(f)
 w.writerow(['场地','课程','区域','副本或报名ID','图层或雏鸟ID','类型','图中编号','触发区ID','X','Y 高度','Z','附近站立面'])
 for m in maps:
  def row(k,tag,p,id='',state=''):w.writerow([m['name'],m['course'],m['zone'],m['duty'],m['filter'],k,tag,id,*p,state])
  row('起点','S',m['start']);row('雏鸟' if m['desk'] else '终点','F',m['finish'])
  if m['desk']:row('报名','N',m['desk'])
  for i,t in enumerate(m['trophies'],1):row('奖杯候选',f'T{i:02}',t['p'],t['id'],'有' if t['verified'] else '待核对')
  for i,p in enumerate(m['pads'],1):row('装置','P'+str(i),p)
  for i,p in enumerate(m['exits'],1):row('出口','E'+str(i),p)
(out/'地图索引.json').write_text(json.dumps([{k:v for k,v in m.items() if k!='data'} for m in maps],ensure_ascii=False,indent=1),encoding='utf8')
(here/'成品'/'金碟路线画板.html').write_text((here/'board.html').read_text(encoding='utf8').replace('/*MAPS*/[]',json.dumps(maps,ensure_ascii=False,separators=(',',':'))),encoding='utf8')
