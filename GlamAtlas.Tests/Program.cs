using GlamAtlas;
using System.Text.Json;
void Check(bool ok,string what)
{
    if (!ok) throw new Exception(what);
    Console.WriteLine("PASS "+what);
}
var db=new Catalog();
var examples=Catalog.Examples().Select(db.Parse).ToArray();
foreach(var x in examples) Console.WriteLine(x.Title+" "+string.Join(",",x.Items.Select(g=>g.Label)));
Check(examples.All(x=>x.Items.Length==5),"15 pieces");
Check(examples[0].Matches(1,3,2,"前沿缎带 小黄莺") && !examples[0].Matches(1,3,1,""),"combined filters");
Check(examples[1].Matches(2,3,0,"跃舞") && !examples[1].Matches(2,3,2,""),"Japanese and unknown sex");
Check(examples[0].Items[0].Source.Contains("裁缝"),"source");
var html="""
<title>Example</title><form>ミコッテ 女性</form><img src="https://assets.mirapri.com/uploads/photo/image/a.webp">
<h2>Photo by Bob</h2><li>アウラ</li><tr><td>脚防具</td><td><a>ホロス・ボトム</a></td></tr><script>女性</script>
""";
var look=db.Parse(Web.Extract(html,"https://mirapri.com/12345"));
Check(look.Matches(2,6,0,"42674") && look.Images.Length==1 && look.Sex==0,"HTML");
Check(Web.Posts("<a href='/glamour/12/a'>x</a><a href='https://example.org/glamour/32/b'>y</a>",Web.Home[1]).Length==1,"links");
Check(!Web.Image("https://mirapri.com@example.org/image.png") && !Web.Image("file:///C:/dir"),"image validation");
Check(db.Parse(new Page("示例","","头部：前沿缎带\n身体：小黄莺上衣")).Items.Length==2,"Chinese text");
Check(JsonSerializer.Deserialize<Look>(JsonSerializer.Serialize(look))!.Items.Single().Id==42674,"cache");
Check(db.Parse(new Page("女仆","","特制女仆腕带")).Sex==0,"no inference from item name");
var ec=db.Parse(Web.Extract("<title>Set</title><div>Equipment</div><div>Frontier Ribbon</div><p>Model</p><p>Viera Male</p><p>Fits Female</p>",examples[0].Url));
Check(ec.Matches(1,8,1,"フロンティアリボン"),"model vs fits");
Check(db.Parse(new Page("搭配","https://ff14risingstones.web.sdo.com/pc/index.html#/glamour/detail/307281","拉拉菲尔族/沙漠之民/女性\n另类针织帽\n相关推荐\n人族\n前沿缎带")) is {Race:4,Sex:2,Items.Length:1},"Stone detail");
Check(db.Parse(new Page("套装","","Frontier Ribbon\nSoot Black\nSnow White\nSongbird Jacket\nUndyed")).Items[0].Dyes is ["煤烟黑","素雪白"],"double dye");
Check(db.Parse(new Page("配饰","","パラソル\nOval Spectacles")).Items.Length==2,"accessories");
Check(Web.Local(new string('a',64)+".jpg")&&!Web.Local("../test.jpg"),"local image validation");

var oldFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"XIVLauncherCN","pluginConfigs","GlamAtlas","looks.json");
if(File.Exists(oldFile))Check(JsonSerializer.Deserialize<Look[]>(File.ReadAllText(oldFile))!.All(x=>x.Items.All(g=>g.ListLine.Length>0)),"legacy archive readable");
var copy=db.Parse(new Page("双染","","前沿缎带  ·  煤烟黑 / 青柠绿\n小黄莺上衣  ·  未染色"));
Check(JsonSerializer.Deserialize<Look>(JsonSerializer.Serialize(copy))!.Items[0].Dyes is ["煤烟黑","青柠绿"] && copy.Matches(0,0,0,"青柠绿"),"copy, restore and filter dyes");
Check(new Search(3,"https://example.com/").Url()==Web.Home[3] && new Search(2,examples[1].Url).Url()==examples[1].Url,"reopen trusted details");

var onlyPost=Web.Extract("""<img src="/glamours/123/photo.jpg"><img src="/glamours/123/avatar.png"><img src="/glamours/1234/cover.jpg">""","https://ffxiv.eorzeacollection.com/glamour/123/example");
Check(onlyPost.Images is ["https://ffxiv.eorzeacollection.com/glamours/123/photo.jpg"],"EC exact post ID in fallback");
var closet=new Wardrobe();
Check(closet.Update([33659],[17477],true,true),"first inventory sync");
Check(!closet.Update(null,null,false,false)&&closet.Location(33659,[])=="投影台"&&closet.Location(17477,[])=="收藏柜","unloaded data preserved");
Check(!closet.Update([33659],[17477],false,false),"unchanged inventory avoids writes");
Check(closet.Update([],null,false,false)&&closet.Location(33659,[])==null&&closet.Location(17477,[])=="收藏柜","removal and independent sync");
Check(closet.Location(33659,[Wardrobe.BaseId(1033659)])!=null,"HQ item");
var folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
Directory.CreateDirectory(folder);
var first=Wardrobe.FileFor(folder,112);
closet.Save(first);
Check(Wardrobe.Load(first).Cabinet.Contains(17477)&&Wardrobe.Load(Wardrobe.FileFor(folder,113)).Cabinet.Count==0,"per-character storage");
File.Delete(first);
Directory.Delete(folder);
var stock=JsonSerializer.Deserialize<Wardrobe>("{}")!;
Check(stock.Retainers.Count==0&&stock.Saddle==null,"backward compatible storage");
Check(stock.UpdateBags([100,200],[100,300],true,true),"normal and premium bags");
Check(!stock.UpdateBags(null,null,false,false)&&stock.Premium!.Items.Contains(300),"unloaded bags retained");
Check(stock.UpdateBags([],null,false,false)&&stock.Location(200,[])==null&&stock.Location(300,[])=="扩容鞍囊","empty and unavailable bags differ");
Check(!stock.UpdateRetainer(0,"无效",[1],null,true)&&!stock.UpdateRetainer(10,"甲",null,[3],true),"no partial retainer snapshots");
Check(stock.UpdateRetainer(10,"甲",[100,400],[500],true)&&stock.UpdateRetainer(11,"乙",[100,600],null,true),"two retainers");
Check(stock.Location(100,[100]) is {} info&&info.Contains("甲")&&info.Contains("乙")&&info.Contains("扩容")&&info.Contains("随身"),"all locations visible");
Check(stock.UpdateRetainer(10,"改名",[],null,false)&&stock.Location(400,[])==null&&stock.Location(500,[])!.Contains("改名")&&stock.Location(600,[])!.Contains("乙"),"rename, withdraw, preserve worn items and other retainer");
Check(!stock.UpdateRetainer(10,"改名",[],null,false),"unchanged retainer avoids write");
var reloaded=JsonSerializer.Deserialize<Wardrobe>(JsonSerializer.Serialize(stock))!;
Check(reloaded.Location(500,[])=="雇员穿戴 · 改名"&&reloaded.Location(300,[])=="扩容鞍囊","retainer and saddle persistence");
var options=new PlateSource[]{new(false,3,0,0),new(false,4,1,101),new(true,0,0,0)};
Check(options.MinBy(o=>o.Changes([1,101])).Index==4 && options[1].Changes([null,101])==0,"plate matches both dyes and ignores unspecified channel");
Check(options[1].Changes([0,101])==1 && options[0].Changes([0,null])==0,"plate explicit undyed vs omitted");
Check(PlatePlan.Normalize("特制无瑕白染剂")=="无瑕白" && PlatePlan.Normalize("无染色")=="未染色","plate stain names");
Check(PlatePlan.Slot([1,-1],[])==0 && PlatePlan.Slot([1,-1],[0])==-1,"plate excludes blocked slots");
Check(PlatePlan.Slot([0,0,0,0,0,0,0,0,0,0,1,1],[10])==11,"plate second ring");
List<(uint,int)> stacks=[(13114,1),(8732,2)];
Check(PlatePlan.Reserve(stacks,[13114,8732])==0 && PlatePlan.Reserve(stacks,[13114,8732])==1 &&
    PlatePlan.Reserve(stacks,[13114,8732])==1 && PlatePlan.Reserve(stacks,[13114,8732])==-1,"plate stack counts and alternate dye");
uint[] Materials(byte color)=>color switch {0=>[5728],101=>[13114,8732],_=>[52254]};
List<(uint,int)> common=[(52254,2)];
var pair=PlatePlan.Pair(0,0,[30,60],2,common,Materials);
Check(pair[0]==new PlateDye(30,52254,0,false)&&pair[1]==new PlateDye(60,52254,0,false)&&common[0].Item2==0,"jacket both channels share stack");
pair=PlatePlan.Pair(32,0,[32,1],2,[(52254,1)],Materials);
Check(pair[0]==new PlateDye(32,52254,-1,false)&&pair[1].Apply&&pair[1].Color==1,"skirt only second channel needs dye");
pair=PlatePlan.Pair(0,0,[0,1],2,[(52254,1)],Materials);
Check(!pair[0].Apply&&pair[0].Color==0&&pair[1].Apply,"undyed first with dyed second");
pair=PlatePlan.Pair(0,60,[33,1],2,[(52254,1)],Materials);
Check(pair[0].Apply&&pair[1].Missing&&pair[1].Color==60,"preserve original color when stack exhausted");
pair=PlatePlan.Pair(30,0,[null,101],2,[(8732,1)],Materials);
Check(pair[0].Color==30&&!pair[0].Apply&&pair[1].ItemId==8732,"unspecified first and alternate second");
pair=PlatePlan.Pair(30,0,[0,1],1,[(5728,1),(52254,1)],Materials);
Check(pair[0].Apply&&pair[0].Color==0&&!pair[1].Apply,"remove first and suppress unsupported second");
var sampleTemplate=new OutfitTemplate("暖冬 · 左戒",[new(3,44651,30,60),new(11,100,0,1)]);
var code=sampleTemplate.Share();
var imported=OutfitTemplate.Parse(code);
Check(imported.Name==sampleTemplate.Name&&sampleTemplate.Pieces.SequenceEqual(imported.Pieces),"template share roundtrip with left ring");
using(var designDoc=JsonDocument.Parse(Convert.FromBase64String(code)))
{
    var root=designDoc.RootElement;
    var equipment=root.GetProperty("Equipment");
    var body=equipment.GetProperty("Body");
    Check(root.GetProperty("FileVersion").GetInt32()==1 && body.GetProperty("ItemId").GetUInt32()==44651 &&
          body.GetProperty("Stain").GetInt32()==30 && body.GetProperty("Stain2").GetInt32()==60 &&
          body.GetProperty("Apply").GetBoolean()&&body.GetProperty("ApplyStain").GetBoolean()&&
          equipment.TryGetProperty("LFinger",out _)&&!equipment.TryGetProperty("RFinger",out _)&&
          !root.GetProperty("Customize").GetProperty("BodyType").GetProperty("Apply").GetBoolean(),"Glamourer design fields");
}
var allSlots=new OutfitTemplate("十二部位",Enumerable.Range(0,12).Select(i=>new TemplatePiece(i,(uint)i+1,0,0)).ToArray());
Check(OutfitTemplate.Parse(allSlots.Share()).Pieces.SequenceEqual(allSlots.Pieces),"all twelve slot keys");
bool RejectTemplate(Action action)
{
    try{action();return false;}
    catch(Exception ex) when(ex is InvalidDataException or FormatException or JsonException or KeyNotFoundException){return true;}
}
Check(RejectTemplate(()=>OutfitTemplate.Parse("bad"))&&RejectTemplate(()=>OutfitTemplate.Parse(new string('X',33000)))&&
    RejectTemplate(()=>new OutfitTemplate("重复",[new(2,1,0,0),new(2,2,0,0)]).Share())&&
    RejectTemplate(()=>new OutfitTemplate("空",[]).Share()),"reject invalid share and duplicate positions");
var templateDir=Directory.CreateTempSubdirectory("GlamAtlas-test-");
var templatePath=Path.Combine(templateDir.FullName,"templates.json");
var store=new TemplateStore(templatePath);
var batch=Enumerable.Range(1,24).Select(i=>sampleTemplate with{Name="模板 "+i}).ToArray();
Check(store.Add(batch)==24 && store.Add(batch)==0,"more than 20 templates and repeat backup");
Check(store.Add([sampleTemplate])==1&&store.Add([imported])==0,"repeat import ignores local timestamp");
var reopened=new TemplateStore(templatePath);
reopened.Load();
Check(reopened.Items.Length==25&&reopened.Items[0].Share()==code&&reopened.Items[0].SavedAt==sampleTemplate.SavedAt,"reload template library");
var prior=new TemplateStore(templatePath+".bak");
prior.Load();
Check(prior.Items.Length==24,"previous template library retained");
reopened.Commit(reopened.Items.Skip(1).ToArray());
var afterDelete=new TemplateStore(templatePath);
afterDelete.Load();
Check(afterDelete.Items.Length==24&&afterDelete.Items.All(t=>t.Name!=sampleTemplate.Name),"delete and reload");
File.Delete(templatePath);
File.Delete(templatePath+".bak");
templateDir.Delete();
var coat=WearModel.FromItem(6197UL|(1UL<<16),30,60);
Check(coat==new WearModel(6197,1,30,60),"local wear model variant and dual dye");
Check(WearModel.FromItem(0,1,2)==null&&WearModel.FromItem(1UL|(256UL<<16),1,2)==null,"reject invalid display models");
var actualGear=new WearModel(123,2,0,0);
var previousLook=new WearModel(224,1,3,4);
var replacement=new WearModel(345,2,11,1);
var displayChange=new WearChange(1,previousLook,coat!.Value,actualGear);
Check(displayChange.Restore(coat.Value,actualGear)==previousLook,"restore original visible appearance");
Check(displayChange.Restore(coat.Value,replacement)==replacement,"respect actual gear change during preview");
Check(displayChange.Restore(replacement,actualGear)==null,"do not overwrite subsequent appearance change");
var blade=HandModel.FromItem(1801UL|(122UL<<16)|(1UL<<32),30,60);
Check(blade==new HandModel(1801,122,1,30,60),"main weapon model fields and two dyes");
Check(blade.Companion(1851UL|(122UL<<16)|(1UL<<32))==new HandModel(1851,122,1,30,60),"paired daggers preserve offhand and dyes");
var bow=new HandModel(632,1,1,101,0);
Check(bow.Companion(698UL|(120UL<<16)|(2UL<<32))==new HandModel(698,120,2,101,0),"bow uses quiver model and variant");
Check(new HandModel(1609,1,1,32,1).Companion(8819UL|(1UL<<16))==new HandModel(1659,1,1,32,1),"fist glove is not used as a weapon");
Check(new HandModel(401,31,1,30,60).Companion(0)==default,"two-handed weapon clears unused hand");
var shield=HandModel.FromItem(101UL|(7UL<<16)|(2UL<<32),0,1);
Check(shield==new HandModel(101,7,2,0,1),"independent shield second dye");
var beforeShield=new HandModel(101,1,1,0,0);
var otherShield=new HandModel(101,2,2,3,4);
var handChange=new HandChange(1,beforeShield,shield,beforeShield);
Check(handChange.Restore(shield,beforeShield)==beforeShield && handChange.Restore(null,beforeShield)==beforeShield,"restore visible or hidden offhand");
Check(handChange.Restore(shield,otherShield)==otherShield && handChange.Restore(otherShield,beforeShield)==null,"respect changed weapon or external appearance");
Check(displayChange.Restore(coat.Value,coat.Value)==null,"gearset matching preview finishes restoration");
Check(displayChange.Restore(coat.Value,coat.Value,true)==null,"SAM to WHM matching preview needs no redraw");
Check(displayChange.Restore(coat.Value,actualGear,true)==actualGear,"job swap discards prior job appearance even with shared gear");
Check(displayChange.Restore(replacement,actualGear,true)==null,"job swap leaves refreshed model untouched");
var katana=new HandModel(2201,85,1,30,60);
var staff=new HandModel(828,1,1,0,0);
var oldSword=new HandModel(2201,4,1,1,0);
var samPreview=new HandChange(0,oldSword,katana,oldSword);
Check(samPreview.Restore(katana,oldSword,true)==null,"do not reload SAM weapon before WHM weapon data arrives");
Check(samPreview.Restore(katana,staff,true)==staff&&samPreview.Restore(staff,staff,true)==null,"swap to WHM without restoring SAM weapon");
Check(samPreview.Restore(null,staff,true)==null,"do not replace a hidden weapon during job change");
