using FFXIVClientStructs.FFXIV.Component.GUI;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private static AtkEvent* RegisteredClick(AtkUnitBase* window,AtkResNode* node)
    {
        var evt=node->AtkEventManager.Event;
        for (int i=0;evt!=null && i<64;i++,evt=evt->NextEvent)
            if (evt->State.EventType==AtkEventType.ButtonClick && evt->Listener==&window->AtkEventListener)
                return evt;
        return null;
    }

    private readonly record struct ButtonBox(float X,float Y,float Width,float Height,nint Node);
    private static nint FindNext(List<ButtonBox> buttons,float start,float end,bool backwards=false)
    {
        // Use the pitch between two labels. The visual circle can be much smaller than its hit area.
        var pitch=end-start;
        if (!float.IsFinite(pitch) || pitch<=0) return 0;
        var row=buttons.Where(b=>b.Y>start+pitch*.15f && b.Y<end-pitch*.1f &&
            b.Width>0 && b.Height>0 && b.Width<pitch*1.1f && b.Height<pitch*1.1f)
            .OrderBy(b=>b.X).ToArray();
        nint result=0;
        for (int i=1;i<row.Length;i++)
        {
            var left=row[i-1];
            var right=row[i];
            float gap=(right.X-left.X)/pitch;
            if (gap is <.38f or >.72f || Math.Abs(right.Y-left.Y)>pitch*.14f ||
                Math.Abs(left.Width-right.Width)>pitch*.12f ||
                Math.Abs(left.Height-right.Height)>pitch*.12f) continue;
            if (result!=0) return 0;
            result=backwards ? left.Node : right.Node;
        }
        return result;
    }

    private static List<nint> FieldComponents(AtkUnitBase* window,float start,float end)
    {
        var result=new List<nint>();
        var seen=new HashSet<nint>();
        var scale=window->GetScale();
        int budget=2048;
        void Visit(AtkUldManager* manager,int depth)
        {
            if (depth>5 || manager->NodeList==null || manager->NodeListCount>2048) return;
            for (int i=0;i<manager->NodeListCount;i++)
            {
                if (--budget<0) return;
                var n=manager->NodeList[i];
                if (n==null || (int)n->Type<1000 || !n->IsVisible() || !seen.Add((nint)n)) continue;
                var comp=((AtkComponentNode*)n)->Component;
                if (comp==null) continue;
                var y=n->ScreenY+n->Height*scale*.5f;
                if (y>start && y<end) result.Add((nint)n);
                var type=comp->GetComponentType();
                if (type is ComponentType.Base or ComponentType.DropDownList or ComponentType.NumericInput
                    or ComponentType.Multipurpose or ComponentType.Tab)
                    Visit(&comp->UldManager,depth+1);
            }
        }
        Visit(&window->UldManager,0);
        if (budget<0) result.Clear();
        return result;
    }

    private static AtkEvent* ArrowEvent(AtkResNode* node)
    {
        foreach (var type in new[]{AtkEventType.ButtonClick,AtkEventType.ButtonPress,AtkEventType.MouseClick})
        {
            var evt=node->AtkEventManager.Event;
            for(int i=0;evt!=null && i<64;i++,evt=evt->NextEvent)
                if (evt->State.EventType==type && evt->Listener!=null) return evt;
        }
        return null;
    }

    private static bool Bounds(AtkUnitBase* window,string title,out float start,out float end)
    {
        start=end=0;
        var nodes=window->UldManager.NodeList;
        var count=window->UldManager.NodeListCount;
        var scale=window->GetScale();
        if (nodes==null || count>2048 || !(scale>0)) return false;
        var captions=new Dictionary<string,float>();
        for (int i=0;i<count;i++)
        {
            var n=nodes[i];
            if (n==null || !n->IsVisible() || n->Type!=NodeType.Text) continue;
            var name=((AtkTextNode*)n)->NodeText.ToString().Trim();
            if (name is "铭牌底色" or "铭牌花纹" or "铭牌背衬" or "铭牌顶部装饰" or "铭牌底部装饰"
                or "肖像外框" or "铭牌外框" or "铭牌装饰物" or "布局")
                if (!captions.TryAdd(name,n->ScreenY+n->Height*scale/2)) return false;
        }
        if (!captions.TryGetValue(title,out var top)) return false;
        start=top;
        end=captions.Values.Where(y=>y>top).DefaultIfEmpty(top).Min();
        return end>start;
    }

    private string fieldReport="";
    private bool Arrow(AtkUnitBase* window,Part current,Part target,Application job,out string problem)
    {
        var title=target.Title;
        problem="没有找到标题";
        if (!Bounds(window,title,out var start,out var end)) return false;
        var scale=window->GetScale();
        var buttons=new List<ButtonBox>();
        var fields=FieldComponents(window,start,end);
        var detail=new List<string>();
        foreach (var ptr in fields)
        {
            var n=(AtkResNode*)ptr;
            var comp=((AtkComponentNode*)n)->Component;
            var type=comp->GetComponentType();
            var drop=n->GetAsAtkComponentDropdownList();
            if (drop!=null && (drop->IsOpen || drop->OpenStateChangePending))
            { problem="请关闭下拉菜单"; return false; }
            var evt=ArrowEvent(n);
            var bound=RegisteredClick(window,n);
            var box=new ButtonBox(n->ScreenX+n->Width*scale/2,n->ScreenY+n->Height*scale/2,
                n->Width*scale,n->Height*scale,ptr);
            detail.Add($"{n->NodeId} {type} {box.X:F0},{box.Y:F0} {box.Width:F0}x{box.Height:F0} {(evt==null ? "-" : evt->State.EventType.ToString())} {(bound==null ? "" : $"窗口事件 {bound->Param}")}");
            if (type==ComponentType.Button && bound!=null) buttons.Add(box);
        }
        if (!job.Cycling) job.Left=PlanDirection(fields,current,target);
        fieldReport=$"{lastMenu}\n{window->NameString} {title} Y={start:F0}~{end:F0}\n"+string.Join("\n",detail);
        var next=(AtkResNode*)FindNext(buttons,start,end,job.Left);
        if (next==null) { problem=$"未匹配箭头，控件 {fields.Count}，按钮 {buttons.Count}"; return false; }
        var button=next->GetAsAtkComponentButton();
        if (button!=null && !button->IsEnabled && job.Left)
        {
            job.Left=false;
            job.Seen.Clear();
            next=(AtkResNode*)FindNext(buttons,start,end);
            if (next==null) return false;
            button=next->GetAsAtkComponentButton();
        }
        if (button!=null && !button->IsEnabled) { problem="箭头不可用"; return false; }
        var click=RegisteredClick(window,next);
        if (click==null) { problem="没有编辑窗口注册的按钮事件"; return false; }
        fieldReport+=$"\n{(job.Left ? "左" : "右")}箭头 #{next->NodeId} → 窗口 ButtonClick，参数 {click->Param}";
        window->ReceiveEvent(AtkEventType.ButtonClick,(int)click->Param,click);
        return true;
    }
}
