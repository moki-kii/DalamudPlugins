using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private static bool HasStyleFields(AtkUnitBase* w)
    {
        if (w==null || !w->IsVisible || !w->IsReady || w->UldManager.NodeList==null ||
            w->UldManager.NodeListCount is < 8 or > 2048) return false;
        int seen=0;
        for (var i=0;i<w->UldManager.NodeListCount;i++)
        {
            var n=w->UldManager.NodeList[i];
            if (n==null || n->Type!=NodeType.Text || !n->IsVisible()) continue;
            seen |= ((AtkTextNode*)n)->NodeText.ToString().Trim() switch
            {
                "铭牌底色"=>1, "铭牌花纹"=>2, "铭牌背衬"=>4, "铭牌装饰物"=>8, _=>0
            };
        }
        return seen==15;
    }

    private static AtkUnitBase* PlateWindow(out ulong character,out string issue,ushort expected=0)
    {
        character=0;
        issue="角色尚未加载。";
        var player=PlayerState.Instance();
        if (player==null || !player->IsLoaded || player->ContentId==0) return null;
        var a=AgentCharaCard.Instance();
        var c=a!=null && a->IsAgentActive() ? a->Data : null;
        issue="未读取到自己的可编辑铭牌，请打开自己的冒险者铭牌。";
        if (c==null || !c->CanEdit || c->IsNotCreated) return null;
        issue="当前铭牌与登录角色不一致。";
        if (c->ContentId!=0 && c->ContentId!=player->ContentId) return null;
        character=player->ContentId;
        var stage=AtkStage.Instance();
        issue="游戏界面未就绪。";
        if (stage==null || stage->RaptureAtkUnitManager==null) return null;
        var manager=stage->RaptureAtkUnitManager;
        var w=expected==0 ? manager->GetAddonByName("CharaCardDesignSetting",1) : manager->GetAddonById(expected);
        if (!HasStyleFields(w) && expected==0)
        {
            // The agent may point to a parent menu. Identify the actual CN style page by its fields.
            var windows=manager->AllLoadedUnitsList.Entries;
            w=null;
            for (int i=0;i<Math.Min((int)manager->AllLoadedUnitsList.Count,windows.Length);i++)
            {
                var item=windows[i].Value;
                if (item==null || !item->IsVisible || !item->IsReady ||
                    (!item->NameString.Contains("CharaCard",StringComparison.Ordinal) && item->Id!=c->EditAddonId)) continue;
                if (!HasStyleFields(item)) continue;
                if (w!=null) { issue="发现多个样式页面，未操作。"; return null; }
                w=item;
            }
        }
        issue="没找到样式编辑页的底色、花纹、背衬、装饰物控件。请展开样式编辑页。";
        if (!HasStyleFields(w)) return null;
        issue="样式编辑页有阻挡弹窗，请先关闭弹窗。";
        if (w->NumBlockingAddons!=0) return null;
        issue="";
        return w;
    }

    private void StartPlate(Entry entry)
    {
        fieldReport=lastMenu="";
        messageOwner=entry.Index;
        plateMessage="当前无法在游戏线程读取编辑器。";
        try
        {
            if (!supported || !framework.IsInFrameworkUpdateThread || !client.IsLoggedIn || entry.Design==null) return;
            var w=PlateWindow(out var character,out var problem);
            if (w==null) { plateMessage=problem; return; }
            var target=Design(entry.Design);
            var own=CurrentDesign();
            if (own==null || !target.Complete || target.Parts.Length!=9 || own.Parts.Length!=9)
            { plateMessage="无法完整识别样式，未修改。"; return; }
            applying=new(entry,target,own,w->Id,character);
            plateMessage="正在套用，请暂时不要操作编辑器。";
        }
        catch (Exception ex) { plateMessage=$"读取样式编辑页失败（{ex.GetType().Name}）。"; }
    }

    private static bool SameField(float captionCenter,float controlCenter,float rowHeight)
    {
        var offset=controlCenter-captionCenter;
        return float.IsFinite(offset) && rowHeight>0 && offset>=-0.3f*rowHeight && offset<1.55f*rowHeight;
    }
}
