(()=>{
 const root=document.querySelector('#main')||document.querySelector('main')||document.querySelector('article')||document.body;
 const stop=/相关推荐|OTHER POSTS|Similar Glamours|More from this creator|其他投稿|类似搭配|相似搭配|更多搭配 ·|作者的其他搭配/;
 const Text=root.innerText.split(stop)[0].slice(0,85000);
 const title=Text.split('生成图片')[0].trim().split('\n').at(-1);
 const Title=location.hash.startsWith('#/glamour/')&&Text.includes('生成图片')?title:document.title;
 const Images=[];
 function add(raw){
   if(!raw)return;
   try{const src=new URL(raw,location.href).href;
     if(!/brightness-|default-avatar|placeholder|\/logo[-.]/i.test(src)&&src.startsWith('https:')&&!Images.includes(src))Images.push(src);
   }catch{}
 }
 // EC also renders other outfits as full-size gallery cards, often with no section heading.
 // Require evidence for this post before sending any URL to the local JPEG writer.
 const post=new URL(location.href);
 const ec=post.hostname==='ffxiv.eorzeacollection.com' && post.pathname.match(/^\/glamour\/(\d+)(?:\/|$)/);
 if(ec){
   const id=ec[1];
   const reject=/avatar|portrait|profile|gravatar|userpic|headshot|author|creator|recommend|related|similar|other[-_ ]?glamour|comment|sponsor|glamour[-_ ]?card/i;
   const blocked='header,nav,footer,aside,[role="complementary"]';
   const gallery=/gallery|lightbox|fancybox|swiper|carousel|glamour[-_ ]?(?:image|photo|slide|preview|picture)/i;
   const boundary=/^(?:equipment|装备|creator|作者|搭配说明|投稿时间|about this glamour|submitted on:?|more (?:from|by|like)|similar glamours|related glamours|other glamours|you may also like|相关推荐|类似搭配)(?:\s|$)/i;
   const sourceId=path=>path.match(/^\/(\d+)\//)?.[1]||path.match(/\/(?:glamours?|glamour-images)\/(\d+)(?=[/_.-]|$)/i)?.[1];
   const candidates=[];
   const og=document.querySelector('meta[property="og:image"]')?.content;
   let started=false;
   for(const e of root.querySelectorAll('img, [style*="background"],h2,h3,h4,h5,section,div,span,p,strong')){
     if(e.closest(blocked))continue;
     if(e.tagName!=='IMG'&&!e.style.backgroundImage){
       if(e.childElementCount<3 && (e.tagName!=='DIV'||e.childElementCount===0)){
         const label=e.textContent.trim();
         if(label.length<100 && boundary.test(label) && (started || /^(equipment|装备|submitted on:?)$/i.test(label)))break;
       }
       continue;
     }
     const img=e.tagName==='IMG';
     const raw=img?(e.currentSrc||e.src||e.dataset.src):e.style.backgroundImage.match(/url\(["']?([^"')]+)/)?.[1];
     if(!raw)continue;
     let u;
     try{u=new URL(raw,post)}catch{continue}
     const path=u.pathname;
     const owner=sourceId(path);
     if(owner && owner!==id)continue;
     const link=e.closest('a[href]');
     if(link && /\/(?:user|profile|creator|character|author)s?\//i.test(link.pathname))continue;
     if(link && /^\/glamour\//.test(link.pathname) && sourceId(link.pathname)!==id)continue;
     let context='';
     for(let node=e;node&&node!==root;node=node.parentElement){
       context+=' '+node.className+' '+node.id;
     }
     const alt=(e.dataset.atlasAlt||e.alt||'').trim();
     if(reject.test(context+' '+alt+' '+path))continue;
     if(alt && /^(?:profile picture|user image|character image|author image|creator image)$/i.test(alt))continue;
     const main=/^glamour image(?:\s+\d+)?$/i.test(alt);
     const thumb=/^(cover|second|third|fourth) image$/i.test(alt)||/thumb(nail)?/i.test(context+' '+path);
     const belongs=owner===id || u.href===og || main || (gallery.test(context)&&!link?.pathname?.startsWith('/glamour/'));
     if(!belongs && !thumb)continue;
     if(!belongs && thumb && !gallery.test(context) && !/^(cover|second|third|fourth) image$/i.test(alt))continue;
     if(img && e.naturalWidth && Math.min(e.naturalWidth,e.naturalHeight)<220)continue;
     if(img && !owner && !main && e.naturalWidth && e.naturalWidth===e.naturalHeight && e.naturalWidth<=320)continue;
     started=true;
     candidates.push({url:u.href,thumb});
   }
   const full=candidates.filter(c=>!c.thumb);
   for(const c of full.length?full:candidates)add(c.url);
   if(!Images.length && og){
     try{
       const path=new URL(og,post).pathname;
       if(sourceId(path)===id&&!reject.test(path))add(og);
     }catch{}
   }
   return {Title,Text,Images:Images.slice(0,12)};
 }
 const end=[...root.querySelectorAll('h1,h2,h3,h4,span,div,p')].find(n=>n.childElementCount===0&&stop.test(n.textContent));
 for(const e of root.querySelectorAll('img,[style*="background"],[class*="slide"],[class*="photo"],[class*="preview"]')){
   if(end&&(end.compareDocumentPosition(e)&Node.DOCUMENT_POSITION_FOLLOWING))break;
   if(e.closest('header,nav,footer,[class*="avatar"],[class*="recommend"],[class*="comment"]'))continue;
   if(e.tagName==='IMG'){
     if(Math.min(e.naturalWidth,e.naturalHeight)>=240){
       add(e.currentSrc||e.src);
     }else if(e.dataset.src)add(e.dataset.src);
   }else if(e.offsetWidth>=230 || e.closest('[class*="swiper"],[class*="gallery"]')){
     const m=getComputedStyle(e).backgroundImage.match(/url\(["']?([^"')]+)/);
     if(m)add(m[1]);
   }
 }
 if(!Images.length)add(document.querySelector('meta[property="og:image"]')?.content);
 return {Title,Text,Images:Images.filter(x=>!x.includes('_thumb.')||!Images.includes(x.replace('_thumb.','_watermark.'))).slice(0,12)};
})()

