using FFXIVClientStructs.FFXIV.Client.Game.UI;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.Exd;
using Lumina.Excel.Sheets;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private readonly Dictionary<uint,bool?> unlocks = [];
    private long checkAfter;
    private ulong checkedCharacter;
    private readonly Dictionary<uint,bool> confirmed = [];

    private void ResetUnlocks(ulong character = 0)
    {
        unlocks.Clear();
        confirmed.Clear();
        checkedCharacter = character;
        checkAfter = 0;
    }
    private Dictionary<uint,uint>? conditionIndices;

    private uint? Condition(string title,uint id) => title switch
    {
        "铭牌底色" => data.GetSheet<CharaCardBase>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "铭牌顶部装饰" or "铭牌底部装饰" =>
            data.GetSheet<CharaCardHeader>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "铭牌花纹" or "铭牌背衬" or "肖像外框" or "铭牌外框" or "铭牌装饰物" =>
            data.GetSheet<CharaCardDecoration>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "动作" => data.GetSheet<BannerTimeline>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "表情" => data.GetSheet<BannerFacial>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "背景" => data.GetSheet<BannerBg>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "相框" => data.GetSheet<BannerFrame>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        "贴饰" => data.GetSheet<BannerDecoration>().GetRowOrDefault(id)?.UnlockCondition.RowId,
        _ => null
    };

    private bool? Unlocked(string title,uint? id)
    {
        if (id == null || !supported || !client.IsLoggedIn || !framework.IsInFrameworkUpdateThread)
            return null;
        if (id == 0) return title is "铭牌花纹" or "铭牌背衬" or "肖像外框" or "铭牌外框"
            or "铭牌装饰物" or "铭牌顶部装饰" or "铭牌底部装饰" or "铭牌底色"
            or "相框" or "贴饰" or "背景" or "表情" ? true : null;
        try
        {
            if (Condition(title,id.Value) is not uint key || key == 0) return null;
            var player = PlayerState.Instance();
            if (player == null || !player->IsLoaded || player->ContentId == 0) return null;
            if (player->ContentId != checkedCharacter) ResetUnlocks(player->ContentId);
            if (key == 1) return true;
            if (Environment.TickCount64 >= checkAfter)
            {
                unlocks.Clear();
                checkAfter = Environment.TickCount64 + 1500;
            }
            if (unlocks.TryGetValue(key,out var answer)) return answer;
            var native = NativeCondition(key);
            if (native.HasValue) confirmed[key] = native.Value;
            answer = native ?? CharacterCondition(key,player);
            if (answer == null && confirmed.TryGetValue(key,out var last)) answer = last;
            unlocks[key] = answer;
            return answer;
        }
        catch { return null; }
    }

    private bool? NativeCondition(uint key)
    {
        try
        {
            conditionIndices ??= data.GetSheet<BannerCondition>().Select((x,i)=>(x.RowId,Index:(uint)i))
                .ToDictionary(x=>x.RowId,x=>x.Index);
            if (!conditionIndices.TryGetValue(key,out var index)) return null;
            var row = ExdModule.GetBannerConditionByIndex(index);
            if (row == null)
            {
                // Lumina and the game load separate sheets. Request the game row without opening any UI.
                var game = GameFramework.Instance();
                if (game == null || game->ExdModule == null) return null;
                var module = game->ExdModule;
                var sheet = module->GetSheetByName("BannerCondition");
                if (sheet == null) return null;
                var loaded = module->GetRowBySheetAndRowId(sheet,key);
                if (loaded == null || loaded->Data == null || loaded->Sheet != sheet) return null;
                row = loaded->Data;
            }
            var state = ExdModule.GetBannerConditionUnlockState(row);
            return state < 0 ? null : state == 0;
        }
        catch { return null; }
    }

    private bool? CharacterCondition(uint key,PlayerState* player)
    {
        var ui = UIState.Instance();
        if (ui == null || data.GetSheet<BannerCondition>().GetRowOrDefault(key) is not { } c) return null;
        var first = c.UnlockCriteria1[0];
        var id = first.RowId;
        if (id == 0 || c.UnlockCriteria1[1].RowId != 0) return null;
        return c.UnlockType1 switch
        {
            4 when first.RowType == typeof(Lumina.Excel.Sheets.InstanceContent) => UIState.IsInstanceContentCompleted(id),
            5 when first.RowType == typeof(Emote) && id <= ushort.MaxValue => ui->IsEmoteUnlocked((ushort)id),
            6 when first.RowType == typeof(Companion) => ui->IsCompanionUnlocked(id),
            9 when id < player->UnlockedFramersKitsBitArray.BitCount => player->IsFramersKitUnlocked(id),
            _ => null
        };
    }
    private void Mark(string title,uint? id)
    {
        var available = Unlocked(title,id);
        float u = ImGui.GetFontSize();
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0,ImGui.GetTextLineHeight()/2 - u*0.5f);
        var draw = ImGui.GetWindowDrawList();
        float width = Math.Max(1.6f,u*0.12f);
        if (available == true)
        {
            draw.AddLine(pos+new Vector2(.10f,.52f)*u,pos+new Vector2(.39f,.80f)*u,0xff70de68,width);
            draw.AddLine(pos+new Vector2(.39f,.80f)*u,pos+new Vector2(.91f,.18f)*u,0xff70de68,width);
        }
        else if (available == false)
        {
            draw.AddLine(pos+new Vector2(.2f,.2f)*u,pos+new Vector2(.8f,.8f)*u,0xff6464ff,width);
            draw.AddLine(pos+new Vector2(.8f,.2f)*u,pos+new Vector2(.2f,.8f)*u,0xff6464ff,width);
        }
        else draw.AddText(pos,0xffacacac,"?");
        ImGui.Dummy(new(u,u));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(available switch
        {
            true => "已解锁或无需解锁。动作仍可能受职业限制。",
            false => "当前角色未满足解锁条件",
            null => "无法确认解锁状态"
        });
        ImGui.SameLine();
    }

    private void DrawDetails(Entry e)
    {
        ImGui.TextDisabled("绿勾 已解锁或无需解锁    红叉 未解锁    ? 未确认");
        ImGui.PushTextWrapPos(0);
        foreach (var line in e.Rows)
        {
            if (line.Title != null) Mark(line.Title,line.Id);
            ImGui.TextUnformatted(line.Text);
        }
        ImGui.PopTextWrapPos();
    }
}
