(()=>{
 if(window.top!==window||window.__glamAtlasBrowse)return;
 const host=location.hostname;
 const ec=host==='ffxiv.eorzeacollection.com';
 const stone=host==='ff14risingstones.web.sdo.com';
 if(!ec&&!stone&&!['mirapri.com','www.mirapri.com'].includes(host))return;
 window.__glamAtlasBrowse=true;
 if(!stone){
   const install=()=>{
     const css=document.createElement('style');
     css.textContent=`
       .c-publicity,.ad-contents,.ad-caption,.adsbygoogle,.adBanner,.adLeaderboard,.leaderboard_ad,
       .ad-unit,.ad-container,.ad-slot,[id^="div-gpt-ad"],[id^="google_ads_"],[data-ad-slot],
       .video-ad-container,.adthrive-video-player,.primis-player,#primisPlayerContainerDiv,
       [id^="pw-ad-"],.freestar-video-ad,.fs-sticky-footer,.fs-video-player,.avp-p-wrapper,
       iframe[src*="doubleclick.net"],iframe[src*="googlesyndication.com"],[data-atlas-floating-ad]
       {display:none!important;pointer-events:none!important}`;
     document.head.append(css);
     if(!ec)return;
     // Catch delayed floating video placements without hiding in-page galleries.
     function check(media){
       if(!media.isConnected)return;
       for(let p=media;p&&p!==document.body;p=p.parentElement){
         if(getComputedStyle(p).position!=='fixed')continue;
         const b=p.getBoundingClientRect();
         if(b.width>=140&&b.width<=520&&b.height>=70&&b.height<=410&&
             innerWidth-b.right<80&&innerHeight-b.bottom<150&&
             !p.closest('dialog,[role=dialog],form')&&!p.querySelector('input,select')&&
             !/captcha|challenge|turnstile|youtube|vimeo/i.test(media.src||'')){
           if(media.tagName==='VIDEO'){media.muted=true;media.pause()}
           p.setAttribute('data-atlas-floating-ad','');
         }
         break;
       }
     }
     const media='video,iframe[src*="adnxs"],iframe[src*="primis"],iframe[src*="doubleclick"],iframe[src*="player"],iframe[title*="advertisement" i]';
     const watch=new ResizeObserver(entries=>entries.forEach(e=>check(e.target)));
     function track(el){watch.observe(el);check(el)}
     document.querySelectorAll(media).forEach(track);
     document.addEventListener('play',e=>{if(e.target.tagName==='VIDEO')check(e.target)},true);
     new MutationObserver(changes=>{
       for(const r of changes)for(const n of r.addedNodes)if(n.nodeType===1){
         if(n.matches(media))track(n);
         n.querySelectorAll(media).forEach(track);
       }
     }).observe(document.body,{subtree:true,childList:true});
     if(!/^\/glamours\/?$/.test(location.pathname))return;
     const form=document.getElementById('filter_form');
     const apply=document.getElementById('filter_save');
     if(!form||!apply||apply.form!==form)return;
     const quick=document.createElement('button');
     quick.type='button';quick.id='atlas-apply';quick.textContent='应用筛选';
     quick.style.cssText='flex:0 0 auto;align-self:flex-end;margin:6px 0;padding:9px 18px;border:1px solid #f6d79c;border-radius:5px;background:#865521;color:white;font:600 15px Microsoft YaHei UI,sans-serif;white-space:nowrap;cursor:pointer';
     const row=form.querySelector('.s-filter-glamours-top-box');
     if(row){
       if(getComputedStyle(row).display==='flex')row.style.flexWrap='wrap';
       row.append(quick);
     }else (form.querySelector('#filter_gender')||apply).after(quick);
     const original=form.submit.bind(form);
     let paging=false;
     const page=document.getElementById('filter_glamour_page');
     function pending(){
       quick.style.background='#bc6720';
       quick.title='条件已更改，点击后一次应用';
     }
     // EC uses form.submit() both for instant filtering and for its page links.
     form.submit=()=>paging?original():pending();
     function wrapPages(){
       const api=window.ec;
       if(typeof api?.goToPage!=='function'||api.goToPage.atlas)return;
       const go=api.goToPage;
       api.goToPage=function(...args){paging=true;try{return go.apply(this,args)}finally{paging=false}};
       api.goToPage.atlas=true;
     }
     wrapPages();
     window.addEventListener('load',wrapPages,{once:true});
     form.addEventListener('change',pending);
     form.addEventListener('input',pending);
     form.addEventListener('submit',e=>{
       if(e.submitter===apply){if(page)page.value='1';return}
       if(!paging){e.preventDefault();pending()}
     },true);
     quick.onclick=()=>form.requestSubmit(apply);
   };
   if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',install,{once:true});else install();
   return;
 }
 const list=()=>/^#\/glamour\/?(?:\?|$)/.test(location.hash);

 const key='atlas.glamour.scroll.v2';
 const cards='.glamour__item___banner';
 let last=location.href,stop=()=>{},clicked=null;
 function imageKey(img){
   const src=img?.currentSrc||img?.src||'';
   return src.startsWith('https://')?src.split('?')[0]:'';
 }
 function scroller(node){
   for(let p=node;p&&p!==document.body;p=p.parentElement){
     if(p.scrollHeight>p.clientHeight+10&&/auto|scroll/.test(getComputedStyle(p).overflowY))return p;
   }
   return document.scrollingElement;
 }
 function remember(e){
   if(!list())return;
   const box=scroller(e.target);
   const card=e.target.closest('.glamour__item,a[href*="glamour/detail"]')||e.target.closest('[class*="glamour__item"]');
   const img=e.target.closest('img')||card?.querySelector('img')||e.target.querySelector('img');
   const entries=[...document.querySelectorAll(cards)];
   let index=entries.findIndex(n=>n.contains(e.target)||card?.contains(n));
   if(index<0)index=entries.findIndex(n=>n.getBoundingClientRect().bottom>0);
   const anchor=index>=0?entries[index]:img;
   clicked={url:location.href,y:box.scrollTop,inner:box!==document.scrollingElement,
     src:imageKey(anchor?.querySelector("img")||img),offset:anchor?.getBoundingClientRect().top||0,index,count:entries.length,time:Date.now()};
   try{sessionStorage.setItem(key,JSON.stringify(clicked))}catch{}
 }
 document.addEventListener('click',remember,true);
 function restore(){
   stop();
   let s=clicked;
   try{s??=JSON.parse(sessionStorage.getItem(key))}catch{}
   if(!s||s.url!==location.href||Date.now()-s.time>7200000||!s.y)return;
   let timer,stable=0,previous='',lastProgress=Date.now(),lastTrigger=0;
   const start=Date.now();
   const events=['wheel','pointerdown','touchstart','keydown'];
   const label=document.createElement('button');
   label.type='button';
   label.style.cssText='position:fixed;top:80px;left:50%;transform:translateX(-50%);z-index:99999;padding:8px 14px;color:white;background:#26363c;border:1px solid #c5ae78;border-radius:5px;cursor:pointer';
   stop=()=>{clearTimeout(timer);label.remove();events.forEach(n=>window.removeEventListener(n,stop,true))};
   events.forEach(n=>window.addEventListener(n,stop,true));
   function step(){
     const now=Date.now();
     if(!list()||now-start>90000||now-lastProgress>12000)return stop();
     const entries=document.querySelectorAll(cards);
     const box=s.inner?scroller(entries[0]||document.querySelector('#main')):document.scrollingElement;
     if(!box||(s.inner&&box===document.scrollingElement)){timer=setTimeout(step,200);return}
     const max=box.scrollHeight-box.clientHeight;
     const state=entries.length+':'+max;
     if(state!==previous){previous=state;lastProgress=now;stable=0}
     const img=s.src&&[...document.images].find(i=>imageKey(i)===s.src&&i.clientWidth>0);
     const anchor=img?(img.closest(cards)||img):entries[s.index];
     const needMore=!anchor && (s.index>=entries.length || (max<s.y-3 && (!s.count||entries.length<s.count)));
     if(needMore){
       stable=0;
       if(now-start>550){
         label.textContent='正在找回浏览位置 · 已加载 '+entries.length+' 项 · 点击停止';
         if(!label.isConnected)document.body.append(label);
       }
       // Advance one viewport at a time so the site's lazy loader sees the last
       // rows, even when the footer is taller than the preload threshold.
       const stride=Math.max(160,Math.floor(box.clientHeight*.72));
       const tail=entries[entries.length-1];
       const bottom=tail?box.scrollTop+tail.getBoundingClientRect().bottom-
         (box===document.scrollingElement?0:box.getBoundingClientRect().top)-box.clientHeight:0;
       const goal=bottom>box.scrollTop+12?Math.min(max,bottom):max;
       if(box.scrollTop<goal-2)box.scrollTo({top:Math.min(goal,box.scrollTop+stride),behavior:'instant'});
       else if(now-lastTrigger>1400){
         lastTrigger=now;
         const more=[...document.querySelectorAll('#main button,#main [class*="load-more"],#main [class*="load_more"]')]
           .find(el=>el.offsetHeight&&!el.disabled&&/^(加载更多|点击加载更多|查看更多幻化)$/.test(el.innerText?.trim()));
         if(more)more.click();
         else if(max>0)box.scrollTo({top:Math.max(0,max-stride),behavior:'instant'});
       }
       timer=setTimeout(step,125);
       return;
     }
     const target=anchor?box.scrollTop+anchor.getBoundingClientRect().top-s.offset:s.y;
     const y=Math.max(0,Math.min(target,max));
     if(Math.abs(box.scrollTop-y)>3){box.scrollTo({top:y,behavior:'instant'});stable=0}
     else stable++;
     if(stable>=7)return stop();
     timer=setTimeout(step,180);
   }
   timer=setTimeout(step,70);
 }
 function route(){
   if(last===location.href)return;
   const prev=new URL(last);last=location.href;stop();
   if(list()&&prev.hash.startsWith('#/glamour/detail/'))restore();
 }
 for(const method of ['pushState','replaceState']){
   const fn=history[method];
   history[method]=function(...args){const out=fn.apply(this,args);route();return out};
 }
 window.addEventListener('popstate',route);
 window.addEventListener('hashchange',route);
 window.addEventListener('pageshow',e=>{if(list()&&(e.persisted||performance.getEntriesByType('navigation')[0]?.type==='back_forward'))restore()});
})();
