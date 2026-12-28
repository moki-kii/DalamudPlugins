// Orthographic orbit. The eye is above the terrain so the highest ray hit is nearest.
let pivot=[0,0,0],ceiling=Infinity;
function focusPoint(p){
 pivot=p.slice(0,3);cx=W/2;cy=H/2;$('level').value=p[1];
 if(p[1]>ceiling)ceiling=Infinity;
 range()
}
function project(p){
 let a=p[0]-pivot[0],b=p[2]-pivot[2],c=Math.cos(rot),s=Math.sin(rot);
 return [a*c-b*s,(b*c+a*s)*Math.cos(tilt)-(p[1]-pivot[1])*Math.sin(tilt)]
}
function bounds(){
 let h=+$('level').value,r=+$('span').value/2;
 return [r?h-r-.005:-1000,Math.min(ceiling,r?h+r+.005:1000)]
}
function clip(y){ceiling=y;range()}
function orbit(x,y){
 rot=x;tilt=Math.min(1.48,Math.max(0,y));
 $('top').classList.toggle('on',!tilt);$('iso').classList.toggle('on',!!tilt);
 dirty=true;hit=null;layer=0;render()
}
const gpu=document.createElement('canvas'),gl=gpu.getContext('webgl2',{antialias:true});
let program,instances,firstMain;
function upload(){
 if(!gl)return;
 if(!program){
  program=gl.createProgram();
  function compile(type,src){
   let sh=gl.createShader(type);gl.shaderSource(sh,'#version 300 es\n'+src);gl.compileShader(sh);
   if(!gl.getShaderParameter(sh,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(sh));
   gl.attachShader(program,sh)
  }
  compile(gl.VERTEX_SHADER,`
    layout(location=0) in vec4 corner;
    layout(location=1) in vec4 tile;
    uniform vec4 camera,viewport,limits;
    uniform vec3 center;
    uniform float scale;
    out vec3 color;
    void main(){
     if((gl_VertexID>=6 && tile.w<1.5 && scale<12.)||tile.y<limits.x||tile.y>limits.y){gl_Position=vec4(2,2,2,1);return;}
     vec3 p=tile.xyz-center+corner.xyz;
     float u=p.x*camera.x-p.z*camera.y;
     float r=p.z*camera.x+p.x*camera.y;
     float v=r*camera.z-p.y*camera.w;
     float depth=r*camera.w+p.y*camera.z;
     vec2 screen=(viewport.xy+scale*vec2(u,v))/viewport.zw;
     gl_Position=vec4(2.*screen.x-1.,1.-2.*screen.y,-depth/1200.,1.);
     float h=clamp((tile.y-limits.z)/max(1.,limits.w-limits.z),0.,1.);
     vec3 base=mix(vec3(.18,.39,.62),vec3(.38,.90,.75),h);
     if(tile.w<.5)base=mix(vec3(.115,.17,.24),vec3(.22,.32,.4),h);
     if(tile.w>1.5)base=mix(base,vec3(.82,.99,.96),.32);
     color=base*corner.w;
    }`);
  compile(gl.FRAGMENT_SHADER,`
    precision highp float;
    in vec3 color;
    out vec4 frag;
    void main(){frag=vec4(color,1.);}`);
  gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);gl.enable(gl.DEPTH_TEST);
  // Side skirts only aid depth perception; only top faces can be selected.
  let verts=[],corners=[[-.15,-.15],[.15,-.15],[.15,.15],[-.15,.15]];
  for(let i of [0,1,2,0,2,3])verts.push(corners[i][0],0,corners[i][1],1);
  for(let i=0;i<4;i++)for(let j of [0,1,2,0,2,3]){
   let [x,z]=corners[(i+(j===1||j===2?1:0))%4];verts.push(x,j>1?-.16:0,z,i%2?.43:.62)
  }
  function buffer(index){
   let b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.enableVertexAttribArray(index);
   gl.vertexAttribPointer(index,4,gl.FLOAT,false,0,0);return b
  }
  buffer(0);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(verts),gl.STATIC_DRAW);
  instances=buffer(1);gl.vertexAttribDivisor(1,1);
 }
 firstMain=pts.findIndex(p=>p[3]);
 let arr=new Float32Array(4*pts.length);pts.forEach((p,i)=>arr.set(p,i*4));
 gl.bindBuffer(gl.ARRAY_BUFFER,instances);gl.bufferData(gl.ARRAY_BUFFER,arr,gl.STATIC_DRAW)
}
function drawWorld(){
 let [low,high]=bounds(),outside=$('bg').checked;
 if(!gl){
  // Back-to-front top faces for browsers without hardware acceleration.
  let a=project([pivot[0]+.151,pivot[1],pivot[2]]),b=project([pivot[0],pivot[1],pivot[2]+.151]);
  for(let p of visible){
   if(p[1]<low||p[1]>high||!outside&&!p[3])continue;
   let [x,y]=screen(p);if(x< -z||x>W+z||y< -z||y>H+z)continue;
   bc.fillStyle=p[3]?'hsl('+(212-48*(p[1]-lo)/(hi-lo||1))+' 48% '+(p[3]===2?69:52)+'%)':'#344457';
   bc.beginPath();for(let [u,v] of [[1,1],[-1,1],[-1,-1],[1,-1]])bc.lineTo(x+z*(a[0]*u+b[0]*v),y+z*(a[1]*u+b[1]*v));bc.fill()
  }return
 }
 if(gpu.width!==bg.width||gpu.height!==bg.height){gpu.width=bg.width;gpu.height=bg.height}
 gl.viewport(0,0,gpu.width,gpu.height);gl.clearColor(.047,.094,.137,1);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
 let loc=k=>gl.getUniformLocation(program,k);
 gl.uniform4f(loc('camera'),Math.cos(rot),Math.sin(rot),Math.cos(tilt),Math.sin(tilt));
 gl.uniform4f(loc('viewport'),cx,cy,W,H);gl.uniform4f(loc('limits'),low,high,lo,hi);
 gl.uniform3fv(loc('center'),pivot);gl.uniform1f(loc('scale'),z);
 let offset=outside?0:Math.max(0,firstMain);
 gl.bindBuffer(gl.ARRAY_BUFFER,instances);gl.vertexAttribPointer(1,4,gl.FLOAT,false,0,offset*16);
 gl.drawArraysInstanced(gl.TRIANGLES,0,tilt?30:6,pts.length-offset);
 bc.drawImage(gpu,0,0,W,H)
}
function pick(x,y,allow=true){
 if(allow&&!layer)for(let b of badges)if(Math.hypot(b.x-x,b.y-y)<=b.r)return {...b.o,pin:true};
 let u=(x-cx)/z,v=(y-cy)/z,c=Math.cos(rot),s=Math.sin(rot),t=Math.tan(tilt);
 let x0=pivot[0]+u*c+v*s/Math.cos(tilt),z0=pivot[2]-u*s+v*c/Math.cos(tilt);
 let at=h=>[x0+(h-pivot[1])*s*t,h,z0+(h-pivot[1])*c*t].map(a=>+a.toFixed(3));
 if(!$('snap').checked)return {p:at(+$('level').value)};
 let [low,high]=bounds(),outside=$('bg').checked,levels=[];
 for(let p of pts){
  let h=p[1];if(h<low||h>high||!outside&&!p[3])continue;
  let r=(h-pivot[1])*t;
  if(Math.abs(x0+r*s-p[0])<=.150001&&Math.abs(z0+r*c-p[2])<=.150001)levels.push(h)
 }
 levels.sort((a,b)=>b-a);
 let layers=levels.filter((a,i)=>!i||levels[i-1]-a>.08);
 return layers.length?{p:at(layers[layer%layers.length]),n:layers.length}:null
}
