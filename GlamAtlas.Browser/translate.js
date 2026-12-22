(map=>{
 if(window.__atlasTranslation||!document.body)return;
 const key=s=>s.normalize('NFKC').replaceAll('’',"'").replace(/[\s\u00ad]/g,'').toUpperCase();
 const ui={
   'Filters':'筛选','Filter':'筛选','Apply filters':'应用筛选','Reset filters':'重置筛选','Sort':'排序','Sort by':'排序方式','Order by':'排序方式',
   'Newest':'最新','Oldest':'最早','Most Loved':'最受喜爱','Most Popular':'最热门','Most Viewed':'浏览最多','Random':'随机','Popular':'热门',
   'All-time':'不限时间','All time':'不限时间','Last day':'最近一天','Last week':'最近一周','Last month':'最近一月','Last year':'最近一年',
   'Date':'日期','Time period':'时间范围','Gender':'性别','All genders':'全部性别','Both':'不限','Male':'男性','Female':'女性','Male only':'仅男性','Female only':'仅女性',
   'Search':'搜索','Search by':'搜索条件','Keyword':'关键词','Title':'标题','Author':'作者','Tags':'标签','Select tags':'选择标签','Race':'种族','Races':'种族',
   'Hyur':'人族','Highlander':'高地之民','Elezen':'精灵族',"Miqo'te":'猫魅族','Miqote':'猫魅族','Lalafell':'拉拉菲尔族','Roegadyn':'鲁加族',
   'Au Ra':'敖龙族','Viera':'维埃拉族','Hrothgar':'硌狮族','Intended for':'适用职业','All Classes':'全部职业','Level to Equip':'装备等级',
   'Using':'使用装备','Head':'头部','Body':'身体','Hands':'手部','Legs':'腿部','Feet':'脚部','Weapon':'武器','Main hand':'主手','Offhand':'副手',
   'Off hand':'副手','Earrings':'耳坠','Necklace':'项链','Bracelets':'手镯','Ring':'戒指','Left ring':'左戒指','Right ring':'右戒指',
   'Fashion accessory':'时尚配饰','Fashion accessories':'时尚配饰','Facewear':'面部配饰','Face wear':'面部配饰','Dyes':'染剂','Dye':'染剂',
   'Exclude mogstation items':'排除商城道具','Exclude seasonal items':'排除季节活动道具','Search for option':'搜索选项','Equipment':'装备',
   'All jobs':'全部职业','Job':'职业','Class':'类别','Tank':'防护职业','Healer':'治疗职业','Melee DPS':'近战职业','Physical Ranged DPS':'远程物理职业','Magical Ranged DPS':'远程魔法职业',
   '検索する':'搜索','この条件で検索':'按此条件搜索','この装備品で検索':'用这件装备搜索','装備品名等を入力':'输入装备名等（日文）',
   '今日':'今天','週間':'本周','月間':'本月','全期間':'全部时间','イイ数が多い順':'点赞最多','PV数が多い順':'浏览最多',
   '期間指定なし':'不限时间','並び順指定なし':'默认排序','新着順':'最新发布','人気順':'按人气','古い順':'最早发布','未分類':'未分类','Color':'颜色',
   'ファイター':'战斗精英','ソーサラー':'魔法导师','クラフター':'能工巧匠','ギャザラー':'大地使者','ヒューラン':'人族','エレゼン':'精灵族',
   'ミコッテ':'猫魅族','ララフェル':'拉拉菲尔族','ルガディン':'鲁加族','アウラ':'敖龙族','ロスガル':'硌狮族','ヴィエラ':'维埃拉族','バディチョコボ':'搭档陆行鸟',
   '白・黒系':'白黑色系','赤系':'红色系','茶系':'棕色系','黄系':'黄色系','緑系':'绿色系','青系':'蓝色系','紫系':'紫色系','デフォルト':'默认颜色',
   'FAV':'收藏','ブックマークのみ':'仅看收藏','頭防具':'头部','胴防具':'身体','手防具':'手部','脚防具':'腿部','足防具':'脚部',
   'ファッションアクセサリー':'时尚配饰','フェイスアクセサリー':'面部配饰','メインアーム':'主手','サブアーム':'副手','リセット':'重置','閉じる':'关闭'
 };
 const jobs='Paladin Warrior DarkKnight Gunbreaker WhiteMage Scholar Astrologian Sage Monk Dragoon Ninja Samurai Reaper Viper Bard Machinist Dancer BlackMage Summoner RedMage Pictomancer BlueMage Beastmaster Carpenter Blacksmith Armorer Goldsmith Leatherworker Weaver Alchemist Culinarian Miner Botanist Fisher'.split(' ');
 const jp='ナイト 戦士 暗黒騎士 ガンブレイカー 白魔道士 学者 占星術師 賢者 モンク 竜騎士 忍者 侍 リーパー ヴァイパー 吟遊詩人 機工士 踊り子 黒魔道士 召喚士 赤魔道士 ピクトマンサー 青魔道士 魔獣使い 木工師 鍛冶師 甲冑師 彫金師 革細工師 裁縫師 錬金術師 調理師 採掘師 園芸師 漁師'.split(' ');
 const cn='骑士 战士 暗黑骑士 绝枪战士 白魔法师 学者 占星术士 贤者 武僧 龙骑士 忍者 武士 钐镰客 蝰蛇剑士 吟游诗人 机工士 舞者 黑魔法师 召唤师 赤魔法师 绘灵法师 青魔法师 驯兽师 刻木匠 锻铁匠 铸甲匠 雕金匠 制革匠 裁衣匠 炼金术士 烹调师 采矿工 园艺工 捕鱼人'.split(' ');
 jobs.forEach((j,i)=>{ui[j]=ui[jp[i]]=cn[i]});
 for(const [k,v] of Object.entries(ui))map[key(k)]=v;
 const lookup=s=>{
   const name=map[key(s)];
   if(typeof name==='string'&&name!==s)return name;
   const set=s.match(/^(.+) (Fending|Maiming|Striking|Scouting|Aiming|Casting|Healing)$/i);
   if(set && map[key(set[1])])return map[key(set[1])]+map[key(set[2])];
   const date=s.match(/^([A-Za-z]{3}) (\d+)(?:st|nd|rd|th)?, (\d{4})$/);
   if(date){
     const m='Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec'.split(' ').indexOf(date[1])+1;
     if(m)return date[3]+'年'+m+'月'+date[2]+'日';
   }
   const rules=[
     [/^Page\s*(\d+)\s+of\s+([\d,]+)$/i,'第 $1 页，共 $2 页'],
     [/^Page\s*(\d+)$/i,'第 $1 页'],
     [/^Latest patch\s*[-–]?\s*([\d.]+)$/i,'最新补丁 $1'],
     [/^Up to level (\d+)$/i,'不超过 $1 级'],
     [/^Submitted (\d+) (?:years?|yrs?) ago$/i,'$1 年前的投稿'],
     [/^(\d+) years? ago$/i,'$1 年前'],[/^(\d+) months? ago$/i,'$1 个月前'],
     [/^(\d+) days? ago$/i,'$1 天前'],[/^(\d+) hours? ago$/i,'$1 小时前'],
     [/^More glamours by\s+(.+)$/i,'更多搭配 · $1'],[/^All from\s+(.+)$/i,'查看 $1 的全部作品'],
     [/^Photo by\s*(.*)$/i,'摄影者 $1'],[/^Submitted by\s+(.+)$/i,'投稿者 $1'],
     [/^このミラプリ[・･.…]+イイ！\s*([\d,]*)$/,'点赞 $1'],
     [/^([\d,]+)\s*(?:likes?|loves?)$/i,'$1 次点赞'],
     [/^lvl?\.?\s*(\d+)$/i,'$1 级']
   ];
   for(const [re,v] of rules)if(re.test(s))return s.replace(re,v);
   const attached=s.match(/^(.+?)\s*(?:\(([\d,]+)\)|([▼▲]))$/);
   if(attached && map[key(attached[1])])return map[key(attached[1])]+s.slice(attached[1].length);
   const parts=s.split(/\s+/);
   if(parts.length>1 && /^(male|female)$/i.test(parts.at(-1))){
     const race=map[key(parts.slice(0,-1).join(' '))];
     if(race)return race+' '+map[key(parts.at(-1))];
   }
   return null;
 };
 const font='"Microsoft YaHei UI","Microsoft YaHei","Segoe UI","Yu Gothic UI",sans-serif';
 const style=document.createElement('style');
 style.textContent='[data-atlas-cn], select,option,input:not([type=checkbox]):not([type=radio]){font-family:'+font+'!important;letter-spacing:normal!important;font-style:normal!important}';
 document.head.append(style);
 const decorate=e=>{e.setAttribute('data-atlas-cn','');e.lang='zh-CN'};
 function attrs(el){
   if(el.tagName==='INPUT'&&el.type==='submit'&&!el.name){
     const value=lookup(el.value);
     if(value)el.value=value;
   }
   for(const attr of ['placeholder','title','alt','aria-label','data-tooltip','data-original-title','data-bs-original-title']){
     const original=el.getAttribute(attr);
     if(!original)continue;
     const any=/^any /i.test(original);
     const value=lookup(any?original.slice(4):original);
     if(value){
       if(attr==='alt')el.dataset.atlasAlt=original;
       el.setAttribute(attr,(any?'不限 · ':'')+value);
     }
   }
 }
 function translate(root){
   if(root.nodeType===1){
     if(root.matches('input,[title],[alt],[placeholder],[aria-label],[data-tooltip],[data-original-title],[data-bs-original-title]'))attrs(root);
     root.querySelectorAll('input,[title],[alt],[placeholder],[aria-label],[data-tooltip],[data-original-title],[data-bs-original-title]').forEach(attrs);
   }
   const change=n=>{
     const el=n.parentElement;
     if(!el||el.closest('script,style,textarea,[contenteditable],noscript'))return;
     const raw=n.data.trim().replace(/^[⬤◯●○«‹—–\[\s]+/,'').replace(/[▼▲:：»›—–\]\s]+$/,'').trim();
     if(!raw||raw.length>180)return;
     const name=lookup(raw);
     if(!name)return;
     if(el.tagName==='OPTION'&&!el.hasAttribute('value'))el.value=el.value;
     if(!el.hasAttribute('title')&&el.tagName!=='OPTION'&&!el.closest('nav,header,footer,form,[role=menu]'))el.title=raw;
     decorate(el);
     n.data=n.data.replace(raw,name);
   };
   if(root.nodeType===3)change(root);
   else{
     const walker=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);
     while(walker.nextNode())change(walker.currentNode);
   }
 }
 document.title=document.title.split(' | ').map(t=>lookup(t)||t).join(' | ');
 translate(document.body);
 const observer=new MutationObserver(records=>{
   observer.disconnect();
   try{
     for(const r of records){
       if(r.type==='attributes')attrs(r.target);
       else if(r.type==='characterData')translate(r.target);
       else for(const child of r.addedNodes)if(child.isConnected)translate(child);
     }
   }finally{watch()}
 });
 function watch(){observer.observe(document.body,{subtree:true,childList:true,characterData:true,attributes:true,attributeFilter:['placeholder','title','alt','aria-label','data-tooltip','data-original-title','data-bs-original-title']})}
 watch();
 window.__atlasTranslation=true;
})
