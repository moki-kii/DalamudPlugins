using BagBatch;

int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new Exception(label);
    checks++;
}

var cell=new Cell(139,new(110,220),new(150,260));
Check(cell.Hit(new(110,220)) && !cell.Hit(new(150,260)),"cell edges");
Check(cell.Intersects(new(120,225),new(120,225)),"click");
Check(cell.Intersects(new(200,300),new(80,120)),"reverse selection");
Check(!cell.Intersects(new(150,220),new(160,280)),"adjacent slot");
Check(cell.Intersects(new(80,240),new(180,240)),"horizontal drag");
Check(cell.Intersects(new(130,190),new(130,300)),"vertical drag");
Check(Grid.FirstPage(1,3)==3 && Grid.FirstPage(1,4)==-1,"normal tabs");
Check(Grid.FirstPage(2,1)==2 && Grid.FirstPage(2,2)==-1,"large tabs");
Check(Grid.FirstPage(4,0)==0 && Grid.FirstPage(4,1)==-1,"expanded tabs");
Check(Grid.Physical(4,0)==-1 && Grid.Physical(1,35)==-1,"invalid order entry");
var sorted=Enumerable.Range(0,140).Reverse().Select(i=>Grid.Physical(i/35,i%35)).ToArray();
Check(sorted[0]==139 && sorted[139]==0 && sorted.Distinct().Count()==140,"reordered slots");
var iconItem=new StackItem(0,17,13,new Info("A",52,12,false,false),false,false,0,0,0,0,0,0,0);
Check(Grid.Matches(iconItem,52) && !Grid.Matches(iconItem,53),"icon mismatch");
Check(Grid.Matches(iconItem with {Hq=true},1000052),"HQ icon");
Check(!Grid.Matches(null,52) && !Grid.Matches(iconItem,0),"empty slot");
var a=new StackItem(0,17,13,new Info("A",0,12,false,false),false,false,0,0,0,0,0,0,0);
var b=a with {Index=139,Count=1};
var slots=new StackItem?[140];
slots[0]=a; slots[139]=b;
var batch=new Batch();
var noPrice=a with {Index=17, Info=a.Info with {Price=0}};
var mixed=new[]{a,noPrice,b};
foreach(bool unlock in new[]{false,true})
{
    var selected=mixed.Where(s=>s.Allowed(unlock)).ToArray();
    Check(selected.SequenceEqual(new[]{a,b}),"skip unpriced in mixed selection");
    Check(!noPrice.Allowed(unlock),"skip unpriced on click and ctrl append");
    foreach(var sale in new[]{Operation.Npc,Operation.Retainer})
    {
        batch.Review(selected,sale,unlock);
        Check(batch.State==Phase.Review && batch.Plan.SequenceEqual(new[]{a,b}),"sell remaining items");
        batch.Stop("");
    }
}
Check(noPrice.Allowed(false,true),"explicit discard mode");
Check(!(noPrice with {Info=noPrice.Info with {Locked=true}}).Allowed(true,true),"locked always excluded");
Check(!(noPrice with {Hq=true}).Allowed(false,true),"discard still honors protection");
batch.Review([noPrice],Operation.Discard,false);
Check(batch.State==Phase.Review,"discard unpriced item");
batch.Stop("");
foreach(var item in new[]{a with {Hq=true},a with {Special=true},a with {Materia=1},
    a with {Info=a.Info with {Valuable=true}},a with {Glamour=1},a with {Dyes=1}})
{
    batch.Review([item],Operation.Discard,false);
    Check(batch.State==Phase.Idle && item.Allowed(true),"protected");
}
batch.Review([a with {Info=a.Info with {Locked=true}}],Operation.Discard,true);
Check(batch.State==Phase.Idle,"locked");
batch.Review([a with {Info=a.Info with {Price=0}}],Operation.Npc,true);
Check(batch.State==Phase.Idle,"no sale");
batch.Review([b,a],Operation.Discard,false);
Check(!batch.Tick(slots,0),"require confirmation");
batch.Confirm(1);
Check(batch.Tick(slots,2) && batch.Current==a,"first");
batch.Sent(2);
Check(!batch.Tick(slots,999),"no retry");
slots[0]=null;
Check(batch.Tick(slots,1000) && batch.Current==b,"no fixed discard delay");

batch.Sent(1000);
Check(!batch.Tick(slots,1000),"no repeat on same frame");
slots[139]=null;
Check(!batch.Tick(slots,2000) && batch.Done==2 && !batch.Running,"finish");
slots[0]=a; slots[139]=b;
batch.Review([a,b],Operation.Npc,false);
batch.Confirm(0);
batch.Sent(1);
Check(batch.State==Phase.Menu && batch.Tick(slots,2),"menu");
batch.Sent(3);
Check(!batch.Tick(slots,30004) && !batch.Running,"timeout");
foreach(var change in new[]{b with {Count=2},b with {Id=18},b with {Hq=true},b with {Crafter=77},null})
{
    batch.Review([a,b],Operation.Discard,false);
    batch.Confirm(0);
    slots[139]=change;
    Check(!batch.Tick(slots,1) && !batch.Running,"changed stack");
}
batch.Review([a],Operation.Npc,false);
batch.Confirm(0);
batch.Stop("stop");
Check(!batch.Tick(slots,1),"cancel");
Check(batch.MenuText=="出售","npc menu");
var session=new RetainerSession(42,12);
Check(session.Matches(new(42,12)),"same retainer");
Check(!session.Matches(new(41,12)) && !session.Matches(new(42,13)),"retainer or window changed");
Check(!default(RetainerSession).Matches(default),"no retainer");
batch.Review([a with {Info=a.Info with {Price=0}}],Operation.Retainer,true);
Check(batch.State==Phase.Idle,"retainer no price");
batch.Review([a with {Hq=true}],Operation.Retainer,false);
Check(batch.State==Phase.Idle,"retainer protected");
slots[139]=b;
batch.Review([a,b],Operation.Retainer,false);
Check(batch.State==Phase.Review && batch.MenuText=="委托雇员出售物品","direct retainer sale only");
batch.Confirm(0);
Check(batch.Tick(slots,1),"retainer open");
batch.Sent(1);
Check(batch.State==Phase.Menu && batch.Tick(slots,2),"must use menu");
batch.Sent(2);
Check(batch.State==Phase.Waiting && !batch.Tick(slots,3),"wait for sale");
slots[0]=null;
Check(!batch.Tick(slots,4) && batch.Current==b,"retainer settle");
Check(batch.Tick(slots,304),"retainer next item");
batch.Sent(304);
Check(!batch.Tick(slots,3100) && !batch.Running,"retainer missing menu timeout");
foreach(var mode in Enum.GetValues<Operation>())
{
    slots[0]=a;
    slots[139]=b;
    batch.Review([a,b],mode,false);
    batch.Confirm(0);
    Check(batch.Tick(slots,0),"immediate start");
    batch.Sent(0);
    if(mode!=Operation.Discard)
    {
        Check(batch.Tick(slots,1) && batch.State==Phase.Menu,"menu next frame");
        batch.Sent(1);
    }
    Check(!batch.Tick(slots,1),"wait for empty slot");
    slots[0]=null;
    Check(!batch.Tick(slots,2,true) && batch.Done==1 && batch.Running,"closing UI blocks next item");
    if(mode==Operation.Discard)
        Check(batch.Tick(slots,3) && batch.Current==b,"discard resumes immediately");
    else
    {
        Check(!batch.Tick(slots,301),"sale gap");
        Check(!batch.Tick(slots,302,pending:true) && batch.Done==1,"pending beyond gap");
        Check(!batch.Tick(slots,600,true),"popup still visible");
        Check(batch.Tick(slots,601) && batch.Current==b,"resume after pending");
        batch.Sent(601);
        Check(batch.Tick(slots,617) && batch.State==Phase.Menu,"second menu");
        batch.Sent(617);
        Check(!batch.Tick(slots,640),"no duplicate sale");
        slots[139]=null;
        Check(!batch.Tick(slots,720) && batch.Done==2 && !batch.Running,"second sale confirmed");
    }
    batch.Stop("");
    slots[0]=a;
    batch.Review([a,b],mode,false);
    batch.Confirm(0);
    batch.Sent(0);
    if(mode!=Operation.Discard) batch.Sent(0);
    slots[0]=null;
    slots[139]=b with {Count=2};
    Check(!batch.Tick(slots,1) && !batch.Running,"recheck on same frame");
    slots[139]=b;
    batch.Review([b],mode,false);
    batch.Confirm(0);
    Check(!batch.Tick(slots,5001,true) && !batch.Running,"blocked UI timeout");
}
var stacks=Enumerable.Range(0,140).Select(i=>a with {Index=i}).ToArray();
var bags=stacks.Cast<StackItem?>().ToArray();
foreach(var mode in Enum.GetValues<Operation>())
{
    stacks.CopyTo(bags,0);
    batch.Review(stacks,mode,false);
    batch.Confirm(0);
    int ms=0;
    for(int i=0;i<140;i++)
    {
        if(i!=0 && mode!=Operation.Discard)
        {
            if(batch.Tick(bags,ms)) throw new Exception("sale sent too soon");
            ms+=Batch.SaleGapMs;
        }
        if(!batch.Tick(bags,ms) || batch.Current.Index!=i) throw new Exception("unexpected delay");
        batch.Sent(ms);
        if(mode!=Operation.Discard)
        {
            ms+=16;
            if(!batch.Tick(bags,ms)) throw new Exception("menu blocked");
            batch.Sent(ms);
        }
        bags[i]=null;
        ms+=100;
    }
    Check(!batch.Tick(bags,ms) && batch.Done==140 && !batch.Running,"140 stacks in order");
}
slots[0]=a;
slots[139]=b;
batch.Review([a,b],Operation.Retainer,false);
batch.Confirm(0);
batch.Sent(0);
Check(!batch.UnavailableMenu(120) && batch.State==Phase.Menu,"allow late menu entry");
Check(batch.UnavailableMenu(450) && batch.Done==0,"reopen without sale");
Check(!batch.Tick(slots,1049) && !batch.Tick(slots,1050,true),"delay and wait for close");
Check(!batch.Tick(slots,1060,pending:true),"pending blocks retry");
Check(batch.Tick(slots,1100) && batch.Current==a,"retry same stack");
batch.Sent(1100);
batch.Sent(1120);
Check(!batch.UnavailableMenu(2000) && !batch.Tick(slots,2200),"never retry submitted sale");
slots[0]=null;
Check(!batch.Tick(slots,2300) && batch.Tick(slots,2600),"advance after verified sale");
batch.Sent(2600);
Check(batch.UnavailableMenu(3100) && batch.Tick(slots,3700),"reset retry budget per stack");
batch.Sent(3700);
Check(batch.UnavailableMenu(4200) && batch.Tick(slots,5400),"second retry");
batch.Sent(5400);
Check(!batch.UnavailableMenu(5900) && !batch.Running && batch.Done==1,"bounded retries");
batch.Review([b],Operation.Retainer,false);
batch.Confirm(0);
batch.Sent(0);
batch.UnavailableMenu(500);
slots[139]=b with {Count=2};
Check(!batch.Tick(slots,1100) && !batch.Running,"changed stack cancels retry");
Console.WriteLine($"{checks} checks passed");
