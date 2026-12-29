using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace AutoErrand.Automation;

/// <summary>自动进行军队专家交付，军票满时兑换配置的材料并返回交付员。</summary>
internal sealed unsafe class GcAutomation
{
    private enum Phase
    {
        Idle,
        ClosingForExchange,
        GoToShop,
        AtShop,
        ClosingShop,
        GoToOfficer,
    }

    private sealed class ExchangeListing
    {
        public uint ItemId;
        public uint Seals;
        public uint MinPurchaseRank;
        public int RankTab;
        public int CategoryTab;
    }

    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct GcExpertEntry
    {
        [FieldOffset(112)] public int Unk112;
        [FieldOffset(116)] public uint Unk116;
        [FieldOffset(120)] public uint Seals;
        [FieldOffset(132)] public uint ItemId;
        [FieldOffset(136)] public uint Unk136;
        [FieldOffset(145)] public bool Unk145;
    }

    private const int ExpertEntryOffset = 648;

    private Phase phase = Phase.Idle;
    private ExchangeListing? listing;
    private readonly HashSet<uint> skippedItems = new();
    private readonly HashSet<string> warned = new();

    private bool sessionActive;
    private DeliveryPlan plan;
    private bool returning;
    private DeliveryRefresh refresh;

    public int OnSupplySetup(int defaultFilter)
    {
        if (phase == Phase.GoToOfficer) return plan.Filter;
        if (sessionActive && refresh.Waiting(uiTime))
        {
            returning = true;
            Wait(250);
            return plan.Filter;
        }
        if (IsBusy) Reset();
        return defaultFilter;
    }

    public static bool CanConfirm(AtkUnitBase* supply)
    {
        return GameUi.IsReady(supply) && ((AddonGrandCompanySupplyList*)supply)->SelectedTab == 2
            && supply->AtkValuesCount >= 7 && supply->AtkValues[0].UInt == 2
            && !GameUi.IsReady(GameUi.GrandCompanySupplyReward) && !GameUi.IsReady(GameUi.SelectYesno);
    }

    public bool Confirm(DeliveryPlan selection)
    {
        var supply = GameUi.GetAddon(GameUi.GrandCompanySupplyList);
        if (IsBusy || !Svc.Config.Enabled || !Svc.Config.AutoGcHandin || !CanConfirm(supply)
            || !selection.Valid || selection.Filter != ((AddonGrandCompanySupplyList*)supply)->SelectedFilter)
            return false;

        Reset();
        plan = selection;
        sessionActive = true;
        Status = "已确认，准备交付";
        return true;
    }
    private bool waitingForNpc;
    private long previousTick;
    private long uiTime;
    private long lastShopAt;
    private bool stopAfterShop;
    private long nextActionAt;
    private long tabAt;
    private long interactAt;
    private long nextNpcWarningAt;

    private bool submitPending;
    private int submitTries;
    private long submitAt;
    private uint submitSealsBefore;
    private uint lastSubmittedItemId;

    private bool purchasePending;
    private long purchaseAt;
    private uint purchaseSealsBefore;
    private int purchaseAmount;
    private int exchangeBought;

    public string Status { get; private set; } = "待机";

    public bool IsBusy => phase != Phase.Idle || sessionActive;
    public bool IsProcessing => IsBusy && !waitingForNpc;

    public void Reset()
    {
        phase = Phase.Idle;
        plan = default;
        refresh = default;
        listing = null;
        skippedItems.Clear();
        warned.Clear();
        sessionActive = false;
        returning = false;
        waitingForNpc = false;
        previousTick = uiTime = lastShopAt = 0;
        stopAfterShop = false;
        nextActionAt = 0;
        tabAt = 0;
        interactAt = 0;
        submitPending = false;
        submitTries = 0;
        purchasePending = false;
        exchangeBought = 0;
        Status = "待机";
    }

    public void Tick()
    {
        if (!Svc.Config.Enabled || !Svc.Config.AutoGcHandin)
        {
            if (IsBusy) Reset();
            return;
        }

        if (!IsBusy) return;

        if (Svc.Objects.LocalPlayer == null)
        {
            if (IsBusy) Reset();
            return;
        }

        var gc = PlayerState.Instance()->GrandCompany;
        if (gc is < 1 or > 3)
        {
            if (IsBusy) Reset();
            return;
        }

        var supply = GameUi.GetAddon(GameUi.GrandCompanySupplyList);
        var reward = GameUi.GetAddon(GameUi.GrandCompanySupplyReward);
        var yesno = GameUi.GetAddon<AddonSelectYesno>(GameUi.SelectYesno);
        var exchange = GameUi.GetAddon(GameUi.GrandCompanyExchange);
        var dialog = GameUi.GetAddon(GameUi.ShopExchangeCurrencyDialog);
        var select = GameUi.GetAddon<AddonSelectString>(GameUi.SelectString);

        var supplyReady = GameUi.IsReady(supply);
        var rewardReady = GameUi.IsReady(reward);
        var yesnoReady = GameUi.IsReady((AtkUnitBase*)yesno);
        var exchangeReady = GameUi.IsReady(exchange);
        var dialogReady = GameUi.IsReady(dialog);
        var selectReady = GameUi.IsReady((AtkUnitBase*)select);

        var now = Environment.TickCount64;
        // 后台丢帧不应耗尽窗口和交易超时。点击节流及 NPC 提醒仍使用真实时间。
        if (previousTick != 0) uiTime += Math.Min(now - previousTick, 250);
        previousTick = now;

        if (phase != Phase.Idle)
        {
            if (phase == Phase.AtShop && (exchangeReady || dialogReady || yesnoReady))
                lastShopAt = uiTime;
            if (yesnoReady)
            {
                if (now < nextActionAt) return;
                HandleExchangeYesno(yesno, now);
                return;
            }

            TickExchange(supplyReady, supply, exchangeReady, exchange, dialogReady, dialog, selectReady, select, now);
            return;
        }

        // 只处理本轮由插件发起的交付。玩家自行打开的奖励和确认框不代点。
        if (!submitPending && (yesnoReady || rewardReady))
        {
            Reset();
            return;
        }

        // 确认框可能单独出现（奖励窗口关闭后）：必须先处理，不能在超时判断里被漏掉。
        if (yesnoReady)
        {
            if (now < nextActionAt) return;
            HandleHandinYesno(yesno);
            return;
        }

        if (rewardReady)
        {
            if (now < nextActionAt) return;
            var button = reward->GetComponentButtonById(38);
            if (button != null && button->IsEnabled)
            {
                if (GameUi.ClickButton(reward, button))
                {
                    refresh.Submitted(uiTime);
                    Log("点击交付按钮。");
                    Wait(250);
                }
            }

            return;
        }

        // 奖励窗口关闭后，列表可能先隐藏、重新创建，再恢复专家页和条目。
        // 过渡期间只等待，绝不在不匹配的筛选或页签下发起下一次交付。
        var addon = (AddonGrandCompanySupplyList*)supply;
        if (!supplyReady && selectReady)
        {
            Reset();
            return;
        }
        if (!supplyReady || addon->SelectedFilter != plan.Filter || (!returning && addon->SelectedTab != 2))
        {
            if (!refresh.Waiting(uiTime)) Reset();
            return;
        }

        // supplyReady
        if (now < nextActionAt) return;
        HandleSupply(supply, gc, now);
    }

    private void HandleSupply(AtkUnitBase* supply, byte gc, long now)
    {
        var addon = (AddonGrandCompanySupplyList*)supply;
        if (now < nextActionAt) return;

        if (addon->SelectedTab != 2)
        {
            Status = "切换到专家交付页";
            if (GameUi.ClickRadioNode(supply, 13))
            {
                Wait(250);
            }
            else
            {
                Wait(150);
            }

            return;
        }

        returning = false;
        if (submitPending)
        {
            var sealsNow = GetSeals(gc);
            if (sealsNow > submitSealsBefore)
            {
                plan.Delivered(lastSubmittedItemId);
                if (plan.Remaining == 0)
                {
                    Reset();
                    return;
                }
                refresh.Settling(uiTime);
                Status = $"继续交付，剩余 {plan.Remaining} 件";
                submitPending = false;
                submitTries = 0;
                Wait(250);
                return;
            }

            if (uiTime - submitAt < 3000) return;
            submitPending = false;
            submitTries++;
            if (submitTries >= 3)
            {
                WarnOnce("submit-failed", "提交装备后军票没有增加，已停止自动交付。");
                Reset();
                return;
            }

            Wait(200);
            return;
        }

        if (supply->AtkValuesCount < 7 || supply->AtkValues[0].UInt != 2)
        {
            // 列表仍在加载。
            Wait(200);
            return;
        }

        var items = ReadExpertItems(supply);
        var seals = GetSeals(gc);
        var maxSeals = GetMaxSeals(gc);
        if (maxSeals == 0)
        {
            WarnOnce("no-gc", "没有读取到军票上限（角色可能没有加入军队）。");
            Reset();
            return;
        }

        var remaining = maxSeals > seals ? maxSeals - seals : 0;

        (int Index, uint ItemId, uint Seals)? best = null;
        var candidateCount = 0;
        var capBlocked = false;
        foreach (var (index, itemId, itemSeals) in items)
        {
            if (itemId == 0 || itemSeals == 0) continue;
            if (skippedItems.Contains(itemId) || !plan.Includes(itemId)) continue;
            if (!CheckQuality(itemId, plan.AllowHq)) continue;
            candidateCount++;
            // 只提交不会溢出军票上限的物品（与 AutoRetainer 的判断一致）；
            // 若有装备因会溢出而上限受阻，说明军票已接近上限，可触发兑换。
            if (remaining <= itemSeals)
            {
                capBlocked = true;
                continue;
            }

            if (best == null || itemSeals > best.Value.Seals)
            {
                best = (index, itemId, itemSeals);
            }
        }

        if (best == null)
        {
            if (refresh.Waiting(uiTime))
            {
                Wait(150);
                return;
            }
            if (plan.CanExchange(capBlocked))
            {
                TryStartExchange(supply, gc);
            }
            else if (capBlocked && seals >= maxSeals)
            {
                WarnOnce("seals-full", $"军票已满（{seals}/{maxSeals}），且未配置军票兑换物品，已停止交付。");
                Reset();
            }
            else if (capBlocked)
            {
                WarnOnce("near-cap", $"军票已接近上限（{seals}/{maxSeals}），且未配置军票兑换物品，已停止交付。");
                Reset();
            }
            else
            {
                WarnOnce("no-item", $"没有找到可交付的装备（军票 {seals}/{maxSeals}，候选 {candidateCount} 件）。");
                Reset();
            }

            return;
        }

        var chosen = best.Value;
        lastSubmittedItemId = chosen.ItemId;
        submitPending = true;
        submitAt = uiTime;
        refresh.Submitted(uiTime);
        submitSealsBefore = seals;
        Status = $"提交 {GameUi.ItemName(chosen.ItemId)}（+{chosen.Seals} 军票）";
        Log(Status);
        GameUi.Fire(supply, GameUi.Int(1), GameUi.Int(chosen.Index), GameUi.Zero);
        Wait(250);
    }

    private void HandleHandinYesno(AddonSelectYesno* yesno)
    {
        var prompt = GameUi.GetYesnoText(yesno);
        var hq = GameUi.SameText(prompt, GameUi.AddonText(102434)) ||
                 GameUi.SameText(prompt, GameUi.AddonText(4605));
        var cannotEquip = GameUi.SameText(prompt, GameUi.AddonText(2436)) ||
                          GameUi.SameText(prompt, GameUi.AddonText(11502));

        if (hq)
        {
            if (plan.AllowHq)
            {
                if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->YesButton))
                {
                    refresh.Submitted(uiTime);
                    Log("确认提交 HQ 装备。");
                    Wait(250);
                }
                else
                {
                    Wait(200);
                }
            }
            else
            {
                if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->NoButton))
                {
                    WarnOnce("hq-disallowed", "配置为不提交 HQ 装备，已取消该物品。");
                    if (lastSubmittedItemId != 0) skippedItems.Add(lastSubmittedItemId);
                    submitPending = false;
                    submitTries = 0;
                    Wait(250);
                }
                else
                {
                    Wait(200);
                }
            }

            return;
        }

        if (cannotEquip)
        {
            if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->YesButton))
            {
                refresh.Submitted(uiTime);
                Log("确认“无法装备”提示。");
                Wait(250);
            }
            else
            {
                Wait(200);
            }

            return;
        }

        // 未知确认框：选“否”并停止本轮，避免误交。
        if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->NoButton))
        {
            WarnOnce("unknown-yesno", $"交付过程中出现未知确认框，已选择“否”并停止。提示：{prompt}");
            Reset();
        }
        else
        {
            Wait(200);
        }
    }

    private void HandleExchangeYesno(AddonSelectYesno* yesno, long now)
    {
        if ((phase == Phase.AtShop && purchasePending) ||
            phase is Phase.ClosingForExchange or Phase.ClosingShop)
        {
            // 购买确认，或关闭交付/兑换窗口时的确认：选“是”。
            if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->YesButton))
            {
                Log(phase == Phase.AtShop ? "确认军票兑换。" : "确认关闭窗口。");
                Wait(250);
            }
            else
            {
                Wait(200);
            }

            return;
        }

        if (GameUi.ClickButton((AtkUnitBase*)yesno, yesno->NoButton))
        {
            Wait(200);
        }
        else
        {
            Wait(200);
        }
    }

    private void TryStartExchange(AtkUnitBase* supply, byte gc)
    {
        var itemId = plan.ExchangeItemId;
        var meta = FindListing(gc, itemId);
        if (meta == null)
        {
            WarnOnce("listing-missing", $"未在当前军队的军票兑换列表中找到物品 {GameUi.ItemName(itemId)}（#{itemId}）。");
            Reset();
            return;
        }

        if (PlayerState.Instance()->GetGrandCompanyRank() < meta.MinPurchaseRank)
        {
            WarnOnce("rank-low", $"军衔不足，无法兑换 {GameUi.ItemName(itemId)}（需要军衔 {meta.MinPurchaseRank}）。");
            Reset();
            return;
        }

        if (plan.ExchangeQuantity <= 0)
        {
            Reset();
            return;
        }

        var sealsNow = GetSeals(gc);
        if (sealsNow < meta.Seals)
        {
            WarnOnce("seals-low", $"当前军票 {sealsNow} 不足以兑换 {GameUi.ItemName(itemId)}（需要 {meta.Seals}），已停止交付。");
            Reset();
            return;
        }

        listing = meta;
        exchangeBought = 0;
        stopAfterShop = false;
        purchasePending = false;
        submitTries = 0;
        tabAt = 0;
        interactAt = 0;
        nextNpcWarningAt = 0;
        sessionActive = false;
        submitPending = false;
        phase = Phase.ClosingForExchange;
        Wait(150);
        Status = $"军票已满，准备兑换 {GameUi.ItemName(itemId)} x{plan.ExchangeQuantity}";
        Log(Status);
    }

    private void TickExchange(
        bool supplyReady,
        AtkUnitBase* supply,
        bool exchangeReady,
        AtkUnitBase* exchange,
        bool dialogReady,
        AtkUnitBase* dialog,
        bool selectReady,
        AddonSelectString* select,
        long now)
    {
        if (listing == null)
        {
            phase = Phase.Idle;
            return;
        }

        if (now < nextActionAt) return;

        switch (phase)
        {
            case Phase.ClosingForExchange:
                if (dialogReady && GameUi.ClickButton(dialog, dialog->GetComponentButtonById(17)))
                {
                    Wait(250);
                    return;
                }

                if (supplyReady)
                {
                    if (GameUi.IsReady(supply))
                    {
                        GameUi.Fire(supply, GameUi.Int(-1));
                        Wait(250);
                    }

                    return;
                }

                if (selectReady)
                {
                    GameUi.Fire((AtkUnitBase*)select, GameUi.Int(-1));
                    Wait(200);
                    return;
                }

                if (exchangeReady)
                {
                    BeginAtShop();
                    return;
                }

                phase = Phase.GoToShop;
                interactAt = 0;
                Wait(250);
                return;

            case Phase.GoToShop:
                if (exchangeReady)
                {
                    BeginAtShop();
                    return;
                }

                TickInteract(GcInfo.SealShopId, "军票兑换员", now);
                return;

            case Phase.AtShop:
                TickAtShop(exchangeReady, exchange, dialogReady, dialog, now);
                return;

            case Phase.ClosingShop:
                if (dialogReady)
                {
                    GameUi.Fire(dialog, GameUi.Int(-1));
                    Wait(250);
                    return;
                }

                if (exchangeReady)
                {
                    GameUi.Fire(exchange, GameUi.Int(-1));
                    Wait(250);
                    return;
                }

                if (stopAfterShop)
                {
                    // 一件都没买成（军票不足/失败）：结束本轮，避免在兑换员与交付员之间来回跑。
                    phase = Phase.Idle;
                    listing = null;
                    sessionActive = false;
                    returning = false;
                    stopAfterShop = false;
                    Status = "待机";
                    Wait(150);
                    return;
                }

                phase = Phase.GoToOfficer;
                interactAt = 0;
                Wait(250);
                Status = "返回军票交付员";
                return;

            case Phase.GoToOfficer:
                if (supplyReady)
                {
                    sessionActive = true;
                    returning = true;
                    waitingForNpc = false;
                    submitPending = false;
                    phase = Phase.Idle;
                    listing = null;
                    Status = "继续交付军票";
                    Wait(150);
                    return;
                }

                if (selectReady)
                {
                    waitingForNpc = false;
                    if (GameUi.TrySelectString((AtkUnitBase*)select, GameUi.GcDeliveryOptions()))
                    {
                        Log("选择“筹备军需品”选项。");
                        Wait(250);
                    }
                    else
                    {
                        Wait(200);
                    }

                    return;
                }

                TickInteract(GcInfo.DeliveryId, "军票交付员", now);
                return;
        }
    }

    private void BeginAtShop()
    {
        phase = Phase.AtShop;
        stopAfterShop = false;
        purchasePending = false;
        waitingForNpc = false;
        lastShopAt = uiTime;
        tabAt = 0;
        Wait(200);
        Status = $"兑换 {GameUi.ItemName(listing!.ItemId)}";
    }

    private void TickAtShop(bool exchangeReady, AtkUnitBase* exchange, bool dialogReady, AtkUnitBase* dialog, long now)
    {
        if (!exchangeReady)
        {
            if (uiTime - lastShopAt < 3500) return;
            AbortExchange("军票兑换窗口已关闭。");
            return;
        }

        if (dialogReady)
        {
            var button = dialog->GetComponentButtonById(17);
            if (button != null && GameUi.ClickButton(dialog, button))
            {
                Wait(250);
                return;
            }

            Wait(150);
            return;
        }

        var meta = listing!;
        if (exchange->AtkValuesCount < 3)
        {
            Wait(150);
            return;
        }

        var rankTab = exchange->AtkValues[2].UInt;
        if (rankTab != (uint)meta.RankTab)
        {
            if (now >= tabAt)
            {
                if (GameUi.ClickRadioNode(exchange, (uint)(37 + meta.RankTab))) tabAt = now + 400;
                else tabAt = now + 200;
            }

            Wait(100);
            return;
        }

        if (purchasePending)
        {
            var sealsNow = GetSeals(PlayerState.Instance()->GrandCompany);
            if (sealsNow < purchaseSealsBefore)
            {
                exchangeBought += purchaseAmount;
                purchasePending = false;
                Log($"购买成功：{GameUi.ItemName(meta.ItemId)} x{purchaseAmount}，已购 {exchangeBought}/{plan.ExchangeQuantity}。");
                if (exchangeBought >= plan.ExchangeQuantity)
                {
                    phase = Phase.ClosingShop;
                    Wait(200);
                }
                else
                {
                    Wait(200);
                }

                return;
            }

            // 军票同步延迟时无法确认上一笔是否成交，不能重复发送购买请求。
            if (uiTime - purchaseAt < 9000) return;
            purchasePending = false;
            WarnOnce("purchase-failed", $"未能确认 {GameUi.ItemName(meta.ItemId)} 的兑换结果，已停止本轮，请核对背包和军票。");
            stopAfterShop = true;
            phase = Phase.ClosingShop;

            Wait(150);
            return;
        }

        var itemCount = exchange->AtkValues[1].UInt;
        var found = -1;
        uint rowSeals = 0;
        uint rankReq = 0;
        var stackable = false;
        var openCurrencyExchange = false;
        for (var i = 0; i < itemCount && i < 100; i++)
        {
            var start = 17 + i;
            if (start + 450 >= exchange->AtkValuesCount) break;
            if (exchange->AtkValues[start + 300].UInt != meta.ItemId) continue;
            rowSeals = exchange->AtkValues[start + 50].UInt;
            stackable = exchange->AtkValues[start + 250].Bool;
            rankReq = exchange->AtkValues[start + 400].UInt;
            openCurrencyExchange = exchange->AtkValues[start + 450].Bool;
            found = i;
            break;
        }

        if (found < 0)
        {
            if (now >= tabAt)
            {
                if (GameUi.ClickRadioNode(exchange, (uint)(44 + meta.CategoryTab))) tabAt = now + 500;
                else tabAt = now + 200;
            }

            return;
        }

        if (openCurrencyExchange)
        {
            WarnOnce("open-currency-exchange", $"兑换 {GameUi.ItemName(meta.ItemId)} 需要额外输入数量，暂不支持自动购买，已停止兑换。");
            stopAfterShop = exchangeBought == 0;
            phase = Phase.ClosingShop;
            Wait(200);
            return;
        }

        var gc = PlayerState.Instance()->GrandCompany;
        var seals = GetSeals(gc);
        var cost = rowSeals > 0 ? rowSeals : meta.Seals;
        if (cost == 0)
        {
            WarnOnce("cost-zero", "无法读取兑换所需军票数量。");
            phase = Phase.ClosingShop;
            return;
        }

        var remainingToBuy = plan.ExchangeQuantity - exchangeBought;
        var affordable = (int)Math.Min((uint)int.MaxValue, seals / cost);
        var amount = Math.Min(remainingToBuy, affordable);
        amount = Math.Min(amount, 99);

        var itemData = Svc.Data.GetExcelSheet<Item>()?.GetRowOrDefault(meta.ItemId);
        var blockReason = "";
        if (itemData != null)
        {
            var item = itemData.Value;
            if (item.IsUnique)
            {
                // 唯一物品同时只能拥有一个；已拥有或本轮已买过时不再购买。
                var owned = InventoryManager.Instance()->GetInventoryItemCount(meta.ItemId) +
                            InventoryManager.Instance()->GetInventoryItemCount(meta.ItemId, true);
                if (owned > 0 || exchangeBought > 0)
                {
                    amount = 0;
                    blockReason = $"已拥有唯一的 {GameUi.ItemName(meta.ItemId)}，无法继续兑换";
                }
                else
                {
                    amount = Math.Min(amount, 1);
                }
            }

            if (stackable && amount > 0)
            {
                var stackSize = (int)item.StackSize;
                if (stackSize > 0) amount = Math.Min(amount, stackSize);
            }
        }

        if (amount <= 0)
        {
            if (exchangeBought >= plan.ExchangeQuantity)
            {
                phase = Phase.ClosingShop;
            }
            else
            {
                WarnOnce("cant-afford", (blockReason.Length > 0
                    ? blockReason
                    : $"军票不足或无法再购买 {GameUi.ItemName(meta.ItemId)}") +
                    $"，已停止兑换（已购 {exchangeBought}）。");
                stopAfterShop = exchangeBought == 0;
                phase = Phase.ClosingShop;
            }

            Wait(200);
            return;
        }

        var canPurchase = PlayerState.Instance()->GetGrandCompanyRank() >= rankReq;
        var adjusted = stackable ? amount : 1;
        purchaseSealsBefore = seals;
        purchaseAmount = adjusted;
        purchaseAt = uiTime;
        purchasePending = true;
        Status = $"购买 {GameUi.ItemName(meta.ItemId)} x{adjusted}";
        Log(Status);
        GameUi.Fire(exchange,
            GameUi.Int(0),
            GameUi.Int(found),
            GameUi.Int(adjusted),
            GameUi.Zero,
            GameUi.Bool(canPurchase),
            GameUi.Bool(openCurrencyExchange),
            GameUi.Zero,
            GameUi.Zero,
            GameUi.Zero);
        Wait(200);
    }

    private void TickInteract(uint dataId, string description, long now)
    {
        if (now < interactAt) return;
        // 过场、动画锁、剧情事件中不主动交互，等玩家回到可操作状态。
        if (IsInteractionBlocked()) return;
        waitingForNpc = !TryInteract(dataId, now);
        if (!waitingForNpc) return;

        if (now >= nextNpcWarningAt)
        {
            nextNpcWarningAt = now + 10000;
            WarnPeriodic($"没有找到可交互的{description}。请走到{description}附近（7 米内），自动流程会继续。");
        }
    }

    private static bool IsInteractionBlocked()
    {
        try
        {
            if (ActionManager.Instance()->AnimationLock > 0) return true;
        }
        catch
        {
            // ignore
        }

        var c = Svc.Condition;
        return c[ConditionFlag.Occupied]
               || c[ConditionFlag.Occupied30]
               || c[ConditionFlag.Occupied33]
               || c[ConditionFlag.OccupiedInEvent]
               || c[ConditionFlag.OccupiedInQuestEvent]
               || c[ConditionFlag.BetweenAreas]
               || c[ConditionFlag.BetweenAreas51]
               || c[ConditionFlag.WatchingCutscene]
               || c[ConditionFlag.WatchingCutscene78]
               || c[ConditionFlag.Crafting]
               || c[ConditionFlag.Gathering]
               || c[ConditionFlag.Fishing]
               || c[ConditionFlag.Mounting];
    }

    private bool TryInteract(uint dataId, long now)
    {
        var local = Svc.Objects.LocalPlayer;
        if (local == null) return false;

        var target = Svc.Targets.Target;
        if (target != null && IsUsableNpc(target, dataId, local))
        {
            TargetSystem.Instance()->InteractWithObject((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)target.Address, false);
            interactAt = now + 700;
            Log($"与{DescribeNpc(dataId)}交互。");
            return true;
        }

        IGameObject? nearest = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in Svc.Objects)
        {
            if (obj == null || !IsUsableNpc(obj, dataId, local)) continue;
            var distance = Vector3.Distance(local.Position, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                nearest = obj;
            }
        }

        if (nearest != null)
        {
            Svc.Targets.Target = nearest;
            interactAt = now + 200;
            return true;
        }

        return false;
    }

    private static bool IsUsableNpc(IGameObject obj, uint dataId, IGameObject local)
    {
        if (obj.BaseId != dataId || !obj.IsTargetable) return false;
        try
        {
            return Vector3.Distance(local.Position, obj.Position) <= 7f;
        }
        catch
        {
            return false;
        }
    }

    private static string DescribeNpc(uint dataId) => dataId == GcInfo.SealShopId ? "军票兑换员" : "军票交付员";

    private void AbortExchange(string message)
    {
        if (listing != null)
        {
            WarnOnce("exchange-abort", message);
        }

        phase = Phase.Idle;
        plan = default;
        refresh = default;
        listing = null;
        purchasePending = false;
        exchangeBought = 0;
        sessionActive = false;
        Status = "待机";
    }

    internal static List<(int Index, uint ItemId, uint Seals)> ReadExpertItems(AtkUnitBase* supply)
    {
        var result = new List<(int, uint, uint)>();
        try
        {
            var ptr = (GcExpertEntry*)*(nint*)((nint)supply + ExpertEntryOffset);
            if (ptr == null) return result;
            var count = (int)supply->AtkValues[6].UInt;
            for (var i = 0; i < count && i < 100; i++)
            {
                var entry = ptr[i];
                result.Add((i, entry.ItemId, entry.Seals));
            }
        }
        catch
        {
            // 列表正在刷新。
        }

        return result;
    }

    // 列表没有可靠的单件品质标记，同款混放时保守跳过。
    internal static bool CheckQuality(uint id, bool allowHq)
    {
        if (allowHq) return true;
        var inventory = InventoryManager.Instance();
        return inventory != null && DeliveryPlan.QualityAllowed(allowHq,
            inventory->GetInventoryItemCount(id, isHq: true, checkEquipped: true, checkArmory: true));
    }

    private static uint GetSeals(byte gc)
    {
        if (gc is < 1 or > 3) return 0;
        return InventoryManager.Instance()->GetCompanySeals(gc);
    }

    private static uint GetMaxSeals(byte gc)
    {
        if (gc is < 1 or > 3) return 0;
        return InventoryManager.Instance()->GetMaxCompanySeals(gc);
    }

    private static ExchangeListing? FindListing(byte gc, uint itemId)
    {
        try
        {
            var items = Svc.Data.GetSubrowExcelSheet<GCScripShopItem>();
            foreach (var category in Svc.Data.GetExcelSheet<GCScripShopCategory>())
            {
                if (category.GrandCompany.RowId != gc) continue;
                if (category.RowId >= items.Count) continue;
                var sub = items[category.RowId];
                foreach (var entry in sub)
                {
                    if (entry.Item.RowId != itemId) continue;
                    if (entry.CostGCSeals == 0) continue;
                    if (entry.Item.RowId is 6017 or 6018 or 6019) continue;
                    // GCScripShopCategory.SubCategory 与界面横向页签的对应关系：
                    // 1(杂货)→2、2(武器)→0、3(防具)→1、4(素材)→3（与 AutoRetainer 的 GetTab 映射一致）。
                    var subCategory = (int)category.SubCategory;
                    var tab = subCategory switch
                    {
                        1 => 2,
                        2 => 0,
                        3 => 1,
                        4 => 3,
                        _ => Math.Clamp(subCategory - 1, 0, 3),
                    };

                    var minRank = entry.RequiredGrandCompanyRank.RowId;
                    return new ExchangeListing
                    {
                        ItemId = itemId,
                        Seals = entry.CostGCSeals,
                        MinPurchaseRank = minRank,
                        RankTab = minRank <= 4 ? 0 : minRank <= 8 ? 1 : 2,
                        CategoryTab = tab,
                    };
                }
            }
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "读取军票兑换列表失败");
        }

        return null;
    }

    private void Wait(int milliseconds)
    {
        nextActionAt = Environment.TickCount64 + milliseconds;
    }

    private void WarnOnce(string key, string message)
    {
        if (!warned.Add(key)) return;
        PrintWarning(message);
    }

    private void WarnPeriodic(string message)
    {
        PrintWarning(message);
    }

    private void PrintWarning(string message)
    {
        Svc.ChatGui.Print(new XivChatEntry
        {
            Type = XivChatType.Echo,
            Message = $"[AutoErrand] {message}",
        });
        Svc.Log.Warning(message);
    }

    private void Log(string message)
    {
        if (Svc.Config.DebugLog)
        {
            Svc.Log.Info($"[军票] {message}");
        }
    }
}

internal static unsafe class GcInfo
{
    /// <summary>军票兑换员（补给负责人）的 BaseId。</summary>
    public static uint SealShopId => PlayerState.Instance()->GrandCompany switch
    {
        1 => 1002387,
        2 => 1002393,
        3 => 1002390,
        _ => 0,
    };

    /// <summary>专家交付员（人事负责人）的 BaseId。</summary>
    public static uint DeliveryId => PlayerState.Instance()->GrandCompany switch
    {
        1 => 1002388,
        2 => 1002394,
        3 => 1002391,
        _ => 0,
    };
}
