using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace PlateAlbum;

public sealed unsafe partial class Plugin
{
    private sealed class Application(Entry owner, Style target, Style original, uint addon, ulong character)
    {
        public readonly Entry Owner = owner;
        public readonly Style Target = target;
        public readonly uint Addon = addon;
        public readonly ulong Character = character;
        public readonly uint[] Expected = original.Parts.Select(x=>x.Id).ToArray();
        public readonly List<string> Skips = [];
        public readonly uint[] Initial = original.Parts.Select(x=>x.Id).ToArray();
        public readonly string[] Reports = new string[9];
        public bool Left;
        public int Index, Applied;
        public long WaitUntil, Next;
        public bool Cycling;
        public readonly List<uint> Seen = [];
        public int Retries;
        public uint? Candidate;
        public long Since;
        public readonly List<string> History = [];
    }

    private Application? applying;
    private string plateMessage = "";
    private int messageOwner;
    private string lastMenu="";

    private void ApplyControl(Entry entry)
    {
        if (applying is { } job)
        {
            if (ImGui.Button("停止套用")) StopPlate("已停止");
            ImGui.SameLine();
            if (job.Index==9) ImGui.TextUnformatted("正在复核全部九项…");
            else ImGui.TextUnformatted($"{job.Target.Parts[job.Index].Title}  {job.Index+1}/9  已切换 {job.Seen.Count} 次");
        }
        else if (ImGui.Button("一键套用铭牌"))
        {
            StartPlate(entry);
        }
        if (messageOwner == entry.Index && plateMessage != "")
        {
            ImGui.TextWrapped(plateMessage);
            if (applying==null && fieldReport!="" && ImGui.CollapsingHeader("全部项目诊断"))
            {
                if (ImGui.SmallButton("复制控件诊断")) ImGui.SetClipboardText(fieldReport);
                ImGui.TextUnformatted(fieldReport);
            }
        }
    }

    private void StopPlate(string reason)
    {
        if (applying is not { } job) return;
        if (job.Index<9) RecordField(job);
        fieldReport=string.Join("\n",job.Reports.Where(x=>!string.IsNullOrEmpty(x)))+"\n"+reason;
        applying = null;
        plateMessage = $"{reason}，已核对改动 {job.Applied} 项。" +
            (job.Skips.Count > 0 ? " 已跳过 " + string.Join("、",job.Skips) + "。" : "") +
            " 请检查预览，手动保存或取消。";
    }

    private void TickPlate(long now)
    {
        if (applying is not { } job) return;
        try
        {
            if (!open || !client.IsLoggedIn || !entries.Contains(job.Owner))
            { StopPlate("相册或角色状态变化"); return; }
            var window = PlateWindow(out var character,out var issue,(ushort)job.Addon);
            if (window == null || window->Id != job.Addon || character != job.Character)
            { StopPlate(issue.Length>0 ? issue : "编辑器已切换"); return; }
            if (now < job.Next) return;
            var own = CurrentDesign();
            if (own == null || own.Parts.Length != 9) { StopPlate("当前设计无法读取"); return; }
            int i = job.Index;
            if (i==9)
            {
                var different = Differences(job.Target,own);
                job.Reports[8]+="\n最终复核 "+string.Join("，",own.Parts.Select(x=>$"{x.Title} #{x.Id}"));
                StopPlate(different.Length==0 ? "九项均与目标一致" : "仍有差异："+string.Join("、",different));
                return;
            }
            var target = job.Target.Parts[i];
            var decision = Evaluate(job,own,now);
            if (decision==Step.Wait) { job.Candidate=null; return; }
            if (job.WaitUntil!=0 && (decision==Step.Advance || decision==Step.Done) &&
                !Stable(job,own.Parts[i].Id,now)) return;
            if (job.WaitUntil!=0)
                job.History.Add($"{target.Title} {job.Expected[i]} → {own.Parts[i].Id}，目标 {target.Id}，{decision}");
            if (decision==Step.Stop)
            {
                if (!Retryable(job,own,now))
                {
                    StopPlate($"{target.Title} 读回异常或其他项变化，已停止（当前 #{own.Parts[i].Id}，目标 #{target.Id}）");
                    return;
                }
                if (job.Left)
                {
                    job.Left=false;
                    job.Seen.Clear();
                    job.History.Add("左箭头未响应，改用右箭头");
                }
                job.Retries++;
                job.Cycling=true;
                job.WaitUntil=0;
                job.Next=now+150;
                return;
            }
            if (decision == Step.Advance)
            {
                job.Expected[i] = own.Parts[i].Id;
                job.WaitUntil = 0;
                job.Retries=0;
                if (ReturnedToStart(job.Seen,job.Expected[i]))
                {
                    job.Skips.Add($"{target.Title}（已返回原选项，{job.Seen.Count} 步未见 #{target.Id}）");
                    NextField(job,now);
                    return;
                }
                if (job.Seen.Count>=512)
                {
                    StopPlate(target.Title+"达到切换上限，请检查当前值");
                    return;
                }
            }
            if (decision == Step.Done)
            {
                if (job.WaitUntil != 0) job.Applied++;
                job.Expected[i] = target.Id;
            }
            else
            {
                var allowed = target.Title == "布局" ? true : Unlocked(target.Title,target.Id);
                var skip = SkipReason(allowed);
                string problem = "未匹配到选项";
                if (skip != null) job.Skips.Add(target.Title+skip);
                else if (i==8 && ChooseLayout(window,own.Parts[i],target))
                {
                    job.WaitUntil = now+1200;
                    return;
                }
                else if (i < 8 && Arrow(window,own.Parts[i],target,job,out problem))
                {
                    job.Cycling=true;
                    if (job.Seen.Count==0 || job.Seen[^1]!=own.Parts[i].Id) job.Seen.Add(own.Parts[i].Id);
                    job.Candidate=null;
                    job.Next=now+100;
                    job.WaitUntil=now+1200;
                    return;
                }
                else if (i < 8)
                {
                    if (job.Cycling) { StopPlate(target.Title+"切换中断，请检查当前值"); return; }
                    job.Skips.Add(target.Title+"（"+problem+"）");
                }
                else job.Skips.Add("布局（未匹配到可用复选框）");
            }
            NextField(job,now);
        }
        catch { StopPlate("控件读取异常，已停止"); }
    }

    private static string[] Differences(Style target,Style actual) =>
        target.Parts.Where((part,i)=>part.Id!=actual.Parts[i].Id).Select(p=>p.Title).ToArray();

    private void RecordField(Application job)
    {
        int i=job.Index;
        var target=job.Target.Parts[i];
        var skip=job.Skips.LastOrDefault(x=>x.StartsWith(target.Title,StringComparison.Ordinal));
        var state=skip ?? (job.Expected[i]!=target.Id ? "未完成" : job.Initial[i]==target.Id ? "原本一致" : "已改动");
        job.Reports[i]=$"{target.Title} #{job.Initial[i]} → #{job.Expected[i]} 目标 #{target.Id} {state}\n"+
            fieldReport+"\n"+string.Join("\n",job.History.TakeLast(6));
    }

    private void NextField(Application job,long now)
    {
        RecordField(job);
        job.History.Clear();
        fieldReport=lastMenu="";
        job.Left=false;
        job.WaitUntil=0;
        job.Retries=0;
        job.Candidate=null;
        job.Cycling=false;
        job.Seen.Clear();
        job.Next=now+100;
        if (++job.Index==job.Target.Parts.Length) job.Next=now+400;
    }

    private static bool Stable(Application job,uint id,long now)
    {
        if (job.Candidate!=id) { job.Candidate=id; job.Since=now; return false; }
        return now-job.Since>=50;
    }

    private static bool ReturnedToStart(List<uint> seen,uint id) => seen.Count>1 && seen[0]==id;

    private static bool Retryable(Application job,Style own,long now) =>
        job.Index<8 && job.WaitUntil!=0 && now>=job.WaitUntil && job.Retries<2 &&
        own.Parts.Select(p=>p.Id).SequenceEqual(job.Expected);

    private enum Step { Select, Wait, Done, Stop, Advance }
    private static Step Evaluate(Application job,Style own,long now)
    {
        var i = job.Index;
        for (int k=0;k<own.Parts.Length;k++)
        {
            if (k == i && job.WaitUntil != 0) continue;
            if (own.Parts[k].Id != job.Expected[k]) return Step.Stop;
        }
        if (own.Parts[i].Id == job.Target.Parts[i].Id) return Step.Done;
        if (job.WaitUntil == 0) return Step.Select;
        if (own.Parts[i].Id != job.Expected[i]) return job.Cycling ? Step.Advance : Step.Stop;
        return now >= job.WaitUntil ? Step.Stop : Step.Wait;
    }

    private static string? SkipReason(bool? allowed) => allowed switch
    {
        true => null,
        false => "（未解锁）",
        null => "（无法确认）"
    };

    private static string OptionName(Part part) => part.Name.Split("  #")[0].Trim();

    private static int UniqueOption(string[] labels,int current,string before,string after)
    {
        if ((uint)current >= labels.Length || labels[current] != before ||
            before == after || after.Length == 0 || after.StartsWith("未解析")) return -1;
        var index = Array.IndexOf(labels,after);
        return index >= 0 && Array.LastIndexOf(labels,after)==index ? index : -1;
    }

    // No callback numbers or precomputed list indices. Match the actual CN labels on the visible page.
    private bool ChooseLayout(AtkUnitBase* window,Part current,Part target)
    {
        var nodes = window->UldManager.NodeList;
        var count = window->UldManager.NodeListCount;
        if (nodes == null || count is 0 or > 2048) return false;
        AtkResNode* caption = null;
        AtkResNode* button = null;
        bool checkedLayout = false;

        for (int i=0;i<count;i++)
        {
            var n = nodes[i];
            if (n == null || !n->IsVisible()) continue;
            if (n->Type == NodeType.Text && ((AtkTextNode*)n)->NodeText.ToString().Trim()==target.Title)
            {
                if (caption != null) return false;
                caption = n;
            }
            if ((int)n->Type < 1000) continue;
            var drop = n->GetAsAtkComponentDropdownList();
            if (drop != null && (drop->IsOpen || drop->OpenStateChangePending)) return false;
            if (target.Title != "布局") continue;
            var check = n->GetAsAtkComponentCheckBox();
            if (check == null || check->ButtonTextNode == null || !check->IsEnabled) continue;
            if (check->ButtonTextNode->NodeText.ToString().Trim() != "肖像在另一端显示") continue;
            if (button != null || check->IsChecked != (current.Id != 0)) return false;
            button = n;
            checkedLayout = true;
        }
        if (button != null && checkedLayout && button->IsEventRegistered(AtkEventType.ButtonClick))
        {
            var click = RegisteredClick(window,button);
            if (click == null) return false;
            button->GetAsAtkComponentCheckBox()->SetChecked(target.Id!=0);
            window->ReceiveEvent(AtkEventType.ButtonClick,(int)click->Param,click);
            return true;
        }
        return false;
    }

    private static bool ShorterLeft(int from,int to,int length) =>
        length>1 && (uint)from<length && (uint)to<length &&
        (from-to+length)%length < (to-from+length)%length;

    // The menu is read-only here. Moving its cursor programmatically can leave the draft unchanged.
    private bool PlanDirection(List<nint> fields, Part current, Part target)
    {
        lastMenu="无法确认下拉顺序，使用右箭头";
        foreach (var ptr in fields)
        {
            var n=(AtkResNode*)ptr;
            var drop=n->GetAsAtkComponentDropdownList();
            if (drop==null || drop->List==null) continue;
            var list=drop->List;
            if (list->ListLength is < 2 or > 2048 || (list->ItemRendererList==null && list->ItemLabels==null)) continue;
            var labels=new string[list->ListLength];
            for (int k=0;k<labels.Length;k++)
            {
                var label=list->GetItemLabel(k);
                labels[k]=label.HasValue ? label.ToString().Trim().TrimStart('▶','▷','●').Trim() : "";
            }
            int selected=drop->GetSelectedItemIndex();
            int index=UniqueOption(labels,selected,OptionName(current),OptionName(target));
            lastMenu=$"{target.Title} 下拉 #{n->NodeId} 项数 {labels.Length} 当前索引 {selected} 目标索引 {index}";
            return ShorterLeft(selected,index,labels.Length);
        }
        return false;
    }
}
