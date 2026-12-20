using Dalamud.Configuration;

namespace PyrosBunny;

public enum PlayMode { Manual=1, BuiltIn=2, BossMod=3, External=4 }

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public PlayMode Mode { get; set; }=PlayMode.BuiltIn;
    public Core.LootStats Totals { get; set; }=new();
    public bool AutoMagia { get; set; }=true;
    public int FightDelaySeconds { get; set; }
    public bool SpreadInCombat { get; set; }=true;
    public bool RenewIsland { get; set; }=true;
    public int RenewMinutes { get; set; }=Core.IslandCycle.DefaultMinutes;
    public uint LogosAction { get; set; }=Core.LogosRecipe.DefaultAction;
    public uint LogosSecondAction { get; set; }
    public int LogosAstral { get; set; }=-1;
    public int LogosUmbral { get; set; }
    public bool LogosLocked { get; set; }
    public int LogosAttempts { get; set; }=1;
    internal Core.LogosSetup ReadLogos()=>Core.LogosSetup.From(LogosAction,LogosSecondAction,LogosAstral,
        LogosUmbral,LogosLocked,LogosAttempts);
    internal void ApplyLogos(Core.Mixing.Selection choice)
    {
        LogosAction=Core.LogosRecipe.BySkill(choice.First)?.Action ?? 0;
        LogosSecondAction=Core.LogosRecipe.BySkill(choice.Second)?.Action ?? 0;
        LogosAstral=choice.Astral;
        LogosUmbral=choice.Umbral;
        LogosLocked=choice.Locked;
    }
    public bool Scatter { get; set; }=true;
    public bool PauseAtChest { get; set; }=true;
    public int ReturnLeadMin { get; set; }=Core.ReturnLeadRange.DefaultMin;
    public int ReturnLeadMax { get; set; }=Core.ReturnLeadRange.DefaultMax;
    internal Core.ReturnLeadRange ReadReturnRange()=>new(ReturnLeadMin,ReturnLeadMax);
    internal void SetReturnRange(Core.ReturnLeadRange range)
    {
        ReturnLeadMin=range.Min;
        ReturnLeadMax=range.Max;
    }
    public bool RepairAfterChest { get; set; }=true;
    public bool WestTransit { get; set; } = true;
    public bool ClearNorthGuard { get; set; } = false;
    public bool NorthYOffset { get; set; } = false;
    public float NorthYOffsetMeters { get; set; } = Core.YAxisOffset.DefaultMeters;
    public float YAxisNearbyRadius { get; set; } = Core.YAxisNearbyRules.DefaultRadiusMeters;
    public System.Collections.Generic.List<Core.NearbyWhitelistEntry> YAxisNearbyWhitelist { get; set; } = new();
    public bool North { get; set; }
    public bool DualRegion { get; set; }
    public Core.LootStats NorthTotals { get; set; }=new();
    public bool StartOnNorthBunny { get; set; }
    public bool StartOnSouthBunny { get; set; }
}
