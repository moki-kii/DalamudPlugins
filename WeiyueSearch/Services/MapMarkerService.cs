using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using System.Globalization;
using WeiyueSearch.Core;

namespace WeiyueSearch.Services;

/// <summary>An expected, user-readable reason why a map coordinate could not be opened.</summary>
public sealed class MapMarkerException : Exception
{
    public MapMarkerException(string message) : base(message)
    {
    }
}

/// <summary>
/// Opens the game's own map at an NPC or gathering point from the offline encyclopedia.
/// The encyclopedia stores raw world X/Y/Z from Lumina's Level sheet: X and Z are the
/// horizontal map axes and Y is height. Several unrelated places intentionally share
/// the same names, so every click is scoped to its own territory and map id.
/// </summary>
public sealed class MapMarkerService
{
    private readonly IFramework framework;
    private readonly IGameGui gameGui;
    private readonly IClientState clientState;
    private readonly IObjectTable objects;
    private readonly IDataManager data;
    private readonly IPluginLog log;

    public MapMarkerService(
        IFramework framework,
        IGameGui gameGui,
        IClientState clientState,
        IObjectTable objects,
        IDataManager data,
        IPluginLog log)
    {
        this.framework = framework;
        this.gameGui = gameGui;
        this.clientState = clientState;
        this.objects = objects;
        this.data = data;
        this.log = log;
    }

    /// <summary>
    /// Returns human-readable map coordinates (the numbers shown on the in-game map)
    /// for a source, or false when it has no valid position or map row.
    /// </summary>
    public bool TryGetDisplayCoordinates(WikiSource source, out float mapX, out float mapY)
    {
        mapX = 0;
        mapY = 0;
        if (!HasPosition(source))
            return false;
        try
        {
            var map = this.data.GetExcelSheet<Map>().GetRow(source.MapId);
            var scale = map.SizeFactor / 100f;
            if (!float.IsFinite(scale) || scale <= 0)
                return false;

            // This is the inverse used by Dalamud's MapLinkPayload. Level stores world
            // units (the raw map position is thousandths), while the UI shows nice
            // coordinates in map pixels (X uses OffsetX and the horizontal Z uses OffsetY).
            var trueX = (source.MapX + map.OffsetX) * scale;
            var trueZ = (source.MapZ + map.OffsetY) * scale;
            mapX = (41f / scale * ((trueX + 1024f) / 2048f)) + 1f;
            mapY = (41f / scale * ((trueZ + 1024f) / 2048f)) + 1f;
            return float.IsFinite(mapX) && float.IsFinite(mapY);
        }
        catch (Exception ex)
        {
            this.log.Debug(ex, $"Map marker coordinates unavailable for map {source.MapId}");
            return false;
        }
    }

    public string FormatDisplayCoordinates(WikiSource source)
    {
        return this.TryGetDisplayCoordinates(source, out var x, out var y)
            ? string.Create(CultureInfo.InvariantCulture, $"X {x:F1} · Y {y:F1}")
            : "";
    }

    public static bool HasPosition(WikiSource source)
    {
        return source.MapId != 0 && source.TerritoryId != 0
            && float.IsFinite(source.MapX) && float.IsFinite(source.MapY) && float.IsFinite(source.MapZ)
            && !(source.MapX == 0 && source.MapY == 0 && source.MapZ == 0);
    }

    public void Mark(WikiSource source)
    {
        if (!HasPosition(source))
            throw new MapMarkerException("这条获取途径没有可用的地图坐标，可能是商店未绑定具体 NPC 或地点。");
        if (!this.clientState.IsLoggedIn || this.objects.LocalPlayer == null)
            throw new MapMarkerException("请先登录角色，再点击地图坐标。");

        void OpenOnFrameworkThread()
        {
            // Raw coordinates avoid locale/rounding issues and match the m: link format.
            // MapLinkPayload raw X is world X, raw Y is world Z (Y is vertical height).
            var rawX = (int)MathF.Round(source.MapX * 1000f);
            var rawY = (int)MathF.Round(source.MapZ * 1000f);
            var payload = new MapLinkPayload(source.TerritoryId, source.MapId, rawX, rawY);
            if (!this.gameGui.OpenMapWithMapLink(payload))
                throw new MapMarkerException("游戏暂时无法打开地图，请稍后再试。");
        }

        try
        {
            if (this.framework.IsInFrameworkUpdateThread)
                OpenOnFrameworkThread();
            else
                this.framework.RunOnFrameworkThread(OpenOnFrameworkThread).GetAwaiter().GetResult();
        }
        catch (MapMarkerException)
        {
            throw;
        }
        catch (Exception ex)
        {
            this.log.Warning(ex, "Failed to open map marker");
            throw new MapMarkerException("打开地图失败，请稍后再试。");
        }
    }
}
