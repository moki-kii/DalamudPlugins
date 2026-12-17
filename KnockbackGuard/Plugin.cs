using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;

namespace KnockbackGuard;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public bool Knockback { get; set; } = true;
    public bool DrawIn { get; set; } = true;
}

public sealed unsafe class Plugin : IDalamudPlugin
{
    private const string Command = "/kbguard";
    private const string GameVersion = "2026.11.25.0000.0000";
    private readonly IDalamudPluginInterface plugin;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly Configuration config;
    private readonly bool registered;
    private Hook<Delegates.Receive>? hook;
    private volatile string? error;
    private bool visible;
    private long resumeAt;
    private int pushes, pulls;
    // Publish the player ID and settings as a single snapshot for the native callback.
    private long snapshot;

    public Plugin(IDalamudPluginInterface plugin, ICommandManager commands, IChatGui chat,
        IClientState client, IObjectTable objects, IFramework framework, IPluginLog log,
        IGameInteropProvider interop)
    {
        this.plugin = plugin;
        this.commands = commands;
        this.chat = chat;
        this.client = client;
        this.objects = objects;
        this.framework = framework;
        this.log = log;
        config = plugin.GetPluginConfig() as Configuration ?? new();
        registered = commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "稳如磐石设置。on / off 开关，pause 10 暂停十秒，status 查看状态。"
        });
        if (!registered) log.Warning("命令 /kbguard 已被占用，请从插件设置打开面板。");
        plugin.UiBuilder.OpenConfigUi += Open;
        plugin.UiBuilder.Draw += Draw;
        framework.Update += Update;
        try
        {
            if (Environment.ProcessPath is not { } path || new FileInfo(path).Length != 51916032 ||
                File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "ffxivgame.ver")).Trim() != GameVersion)
            {
                error = $"版本不匹配，已停用。仅支持国服 {GameVersion}";
                log.Warning(error);
                return;
            }
            var address = (nint)MemberFunctionPointers.Receive;
            if (address == 0) throw new InvalidOperationException("未找到动作效果处理函数。");
            hook = interop.HookFromAddress<Delegates.Receive>(address, ReceiveEffects);
            hook.Enable();
        }
        catch (Exception ex)
        {
            error = "初始化失败，已停用。请查看卫月日志。";
            log.Error(ex, error);
        }
    }

    private void Update(IFramework _)
    {
        var selected = (config.Knockback ? Protection.Knockback : 0) |
                       (config.DrawIn ? Protection.DrawIn : 0);
        var mode = MovementFilter.Active(selected, config.Enabled && error == null,
            client.IsLoggedIn, client.IsPvP, Environment.TickCount64, resumeAt);
        uint id = mode == Protection.None ? 0 : objects.LocalPlayer?.EntityId ?? 0;
        Volatile.Write(ref snapshot, id == 0 ? 0 : ((long)mode << 32) | id);
    }

    private void ReceiveEffects(uint casterId, Character* caster, Vector3* position, Header* header,
        TargetEffects* effects, GameObjectId* ids)
    {
        var original = hook!.OriginalDisposeSafe;
        var state = Volatile.Read(ref snapshot);
        var player = (uint)state;
        var forwarded = effects;
        try
        {
            if (state != 0 && caster != null && header != null && effects != null && ids != null &&
                MovementFilter.Applies(player, casterId, caster->ObjectKind, header->NumTargets))
            {
                int count = header->NumTargets;
                var copy = stackalloc TargetEffects[count];
                var removed = MovementFilter.CopyFiltered(player, (Protection)(state >> 32),
                    new(ids, count), new(effects, count), new(copy, count));
                if (removed != Protection.None)
                {
                    if ((removed & Protection.Knockback) != 0) Interlocked.Increment(ref pushes);
                    if ((removed & Protection.DrawIn) != 0) Interlocked.Increment(ref pulls);
                    forwarded = copy;
                }
            }
        }
        catch (Exception ex)
        {
            error = "过滤异常，已停用。请查看卫月日志。";
            Volatile.Write(ref snapshot, 0);
            log.Error(ex, error);
        }
        original(casterId, caster, position, header, forwarded, ids);
    }

    private void Open() => visible = true;
    private long Remaining => Math.Max(0, (resumeAt - Environment.TickCount64 + 999) / 1000);
    private string Status()
    {
        if (error is { } message) return message;
        if (!config.Enabled) return "已关闭";
        if (!config.Knockback && !config.DrawIn) return "未选择过滤类型";
        if (client.IsPvP) return "PvP 区域自动停用";
        if (Remaining > 0) return $"已暂停，{Remaining} 秒后恢复";
        if (Volatile.Read(ref snapshot) == 0) return "等待角色就绪";
        return config.Knockback && config.DrawIn ? "防击退和吸引已开启" :
            config.Knockback ? "仅防击退" : "仅防吸引";
    }

    private void Save()
    {
        Update(framework);
        try { plugin.SavePluginConfig(config); }
        catch (Exception ex)
        {
            log.Error(ex, "无法保存稳如磐石设置");
            chat.PrintError("设置仅本次生效，无法保存。", "稳如磐石");
        }
    }

    private void Pause(int seconds)
    {
        resumeAt = seconds == 0 ? 0 : Environment.TickCount64 + seconds * 1000L;
        Update(framework);
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (parts)
        {
            case []: Open(); return;
            case ["on"]:
            case ["off"]:
                config.Enabled = parts[0] == "on";
                if (config.Enabled && !config.Knockback && !config.DrawIn)
                    config.Knockback = config.DrawIn = true;
                resumeAt = 0;
                Save();
                break;
            case ["pause"]: Pause(10); break;
            case ["pause", var time] when int.TryParse(time, out int seconds) && seconds is >= 1 and <= 300:
                Pause(seconds);
                break;
            case ["status"]: break;
            default:
                chat.Print("/kbguard [on | off | status | pause 1-300]，不加参数打开设置。", "稳如磐石");
                return;
        }
        chat.Print($"{Status()}。本次加载已过滤击退 {pushes} 次、吸引 {pulls} 次。", "稳如磐石");
    }

    private void Draw()
    {
        if (!visible) return;
        ImGui.SetNextWindowSize(new Vector2(23 * ImGui.GetFontSize(), 0), ImGuiCond.Always);
        var expanded = ImGui.Begin("稳如磐石###KnockbackGuard", ref visible,
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!expanded) return;
            ImGui.TextWrapped(Status());
            ImGui.Separator();
            bool enabled = config.Enabled, push = config.Knockback, pull = config.DrawIn;
            if (ImGui.Checkbox("常驻开启", ref enabled))
            {
                config.Enabled = enabled;
                resumeAt = 0;
                Save();
            }
            ImGui.SameLine();
            if (ImGui.Checkbox("防击退", ref push)) { config.Knockback = push; Save(); }
            ImGui.SameLine();
            if (ImGui.Checkbox("防吸引", ref pull)) { config.DrawIn = pull; Save(); }
            ImGui.BeginDisabled(!enabled || error != null || (!push && !pull));
            var paused = Remaining > 0;
            if (ImGui.Button(paused ? "立即恢复" : "暂停 10 秒")) Pause(paused ? 0 : 10);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled($"本次过滤  击退 {pushes}  吸引 {pulls}");
            ImGui.Separator();
            ImGui.TextWrapped("保留营救。必须靠位移过机制时请先暂停。仅在本机过滤，使用有封号风险。");
        }
        finally { ImGui.End(); }
    }

    public void Dispose()
    {
        framework.Update -= Update;
        Volatile.Write(ref snapshot, 0);
        hook?.Dispose();
        plugin.UiBuilder.Draw -= Draw;
        plugin.UiBuilder.OpenConfigUi -= Open;
        if (registered) commands.RemoveHandler(Command);
    }
}
