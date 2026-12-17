using AutoLogos.Core;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AutoLogos;

// CN 2026.11.25.0000.0000. All private UI layout knowledge stays here.
// Never cache native pointers between frames or write to agent memory.
internal sealed unsafe class Mixer(IGameGui gui)
{
    private const string Name = "EurekaMagiciteItemSynthesis";
    private const string Version = "2026.11.25.0000.0000";
    private const int AgentIndex = 295;
    private const int DataOffset = 0x28, WindowId = 0x378, Inventory = 0x2E8;
    private const int Mode = 0x370, Flags = 0x375, Output = 0x381, Inputs = 0x385;
    private readonly Lazy<bool> supported = new(CheckVersion);

    private static bool CheckVersion()
    {
        if (Environment.ProcessPath is not { } path) return false;
        var versionPath = Path.Combine(Path.GetDirectoryName(path)!, "ffxivgame.ver");
        return new FileInfo(path).Length == 51916032 && File.Exists(versionPath) &&
               File.ReadAllText(versionPath).Trim() == Version;
    }

    public AtkUnitBase* Find()
    {
        var addon = gui.GetAddonByName<AtkUnitBase>(Name, 1);
        return addon != null && addon->IsVisible && addon->IsReady ? addon : null;
    }

    public Frame? Read(AtkUnitBase* addon, out string error)
    {
        if (!supported.Value)
        {
            error = $"客户端版本不匹配，自动操作已禁用。适配版本 {Version}";
            return null;
        }

        error = "等待融合器数据…";
        var module = AgentModule.Instance();
        if (module == null) return null;
        var agent = (byte*)module->GetAgentByInternalId((AgentId)AgentIndex);
        if (agent == null) return null;
        var data = *(byte**)(agent + DataOffset);
        if (data == null || addon->Id == 0 || *(uint*)(data + WindowId) != addon->Id) return null;

        error = "融合器数据异常，已暂停操作。";
        if (data[Mode] is 0 or > 14 || data[Output] > 56 || data[Output + 1] > 56) return null;
        // The raw list contains 50 (quantity, shard row id) pairs, including
        // shards reserved in the slots. The filtered UI list deducts them.
        var stock = new int[Recipes.ShardCount + 1];
        for (var index = 0; index < 50; index++)
        {
            var offset = Inventory + index * 2;
            int count = data[offset], id = data[offset + 1];
            if (count == 0) continue;
            if (id is 0 or > Recipes.ShardCount || stock[id] != 0) return null;
            stock[id] = count;
        }
        var slots = new ReadOnlySpan<byte>(data + Inputs, 6).ToArray();
        if (slots.Any(x => x > Recipes.ShardCount)) return null;
        var flags = data[Flags];
        error = "";
        return new Frame((Phase)data[Mode], (flags & 4) != 0, (flags & 3) != 0,
            stock, slots, data[Output], data[Output + 1],
            addon->NumBlockingAddons != 0 || *(uint*)data != 0);
    }

    // These are the mixer's own drop / extract / result events. Do not press
    // global Yes/No buttons or select a stored skill for replacement.
    public static void Send(AtkUnitBase* addon, Input input)
    {
        if (input.Operation != Operation.Place)
        {
            addon->FireCallbackInt(input.Operation switch
            {
                Operation.Extract => 24,
                Operation.Confirm => 28,
                _ => throw new ArgumentOutOfRangeException(nameof(input))
            });
            return;
        }

        if (input.Side is < 0 or > 1 || input.Shard is 0 or > Recipes.ShardCount)
            throw new ArgumentOutOfRangeException(nameof(input));
        var args = stackalloc AtkValue[2];
        args[0] = new AtkValue { Type = AtkValueType.Int, Int = 22 };
        args[1] = new AtkValue
        {
            Type = AtkValueType.UInt,
            UInt = ((uint)input.Side << 16) | input.Shard
        };
        addon->FireCallback(2, args, true);
    }
}
