using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using KnockbackGuard;
using static FFXIVClientStructs.FFXIV.Client.Game.Character.ActionEffectHandler;
using static KnockbackGuard.MovementFilter;
using static KnockbackGuard.Protection;

int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}

const uint player = 0x10101234;
const uint boss = 0x40000001;
var local = new GameObjectId { Id = player };
var other = new GameObjectId { Id = player + 1 };
Check(Active(Both, true, true, false, 100, 100) == Both, "resume at deadline");
Check(Active(Both, true, true, false, 99, 100) == None, "paused");
Check(Active(DrawIn, true, true, false, 101, 100) == DrawIn, "restore selection");
Check(Active(Both, false, true, false, 100, 0) == None, "disabled");
Check(Active(Both, true, false, false, 100, 0) == None, "logged out");
Check(Active(Both, true, true, true, 100, 0) == None, "PvP");
Check(!Applies(0, boss, ObjectKind.BattleNpc, 1), "no local character");
Check(!Applies(0xE0000000, boss, ObjectKind.BattleNpc, 1), "invalid character");
Check(!Applies(player, player, ObjectKind.BattleNpc, 1), "self");
Check(!Applies(player, player + 1, ObjectKind.Pc, 1), "Rescue");
Check(!Applies(player, boss, ObjectKind.None, 1), "unknown caster");
Check(!Applies(player, boss, ObjectKind.BattleNpc, 0), "zero targets");
Check(!Applies(player, boss, ObjectKind.BattleNpc, 33), "oversize");
Check(Applies(player, boss, ObjectKind.BattleNpc, 32), "full raid");

static byte[] Bytes(TargetEffects[] effects) => MemoryMarshal.AsBytes(effects.AsSpan()).ToArray();
var row = new TargetEffects();
Check(row.Effects.Length == 8 && Bytes([row]).Length == 64, "client layout");
foreach (var mode in new[] { None, Knockback, DrawIn, Both })
foreach (byte flags in new byte[] { 0, 0x20, 0x80, 0xFF })
for (int type = 0; type < 256; type++)
{
    row.Effects[0] = new Effect { Type = (byte)type, Param4 = flags, Value = 987 };
    var output = new TargetEffects[1];
    var actual = CopyFiltered(player, mode, [local], [row], output);
    var expected = flags >= 128 ? None : type == 31 ? Knockback :
        type is >= 32 and <= 36 ? DrawIn : None;
    Check(actual == (expected & mode), $"type {type}, flags {flags}, mode {mode}");
    if (actual != None) Check(output[0].Effects[0].Value == 0, "clear removed effect");
}

// Fill all 8 slots. Nonmovement effects include damage, status, healing and an unknown type.
var types = new byte[] { 32, 3, 31, 14, 33, 4, 255, 36 };
for (int i = 0; i < types.Length; i++)
    row.Effects[i] = new Effect { Type = types[i], Param0 = (byte)i, Param2 = 111, Value = (ushort)(1234 + i) };
var input = Enumerable.Repeat(row, MaxTargets).ToArray();
var before = Bytes(input);
for (int target = 0; target < MaxTargets; target++)
{
    var ids = Enumerable.Repeat(other, MaxTargets).ToArray();
    ids[target] = local;
    var output = new TargetEffects[MaxTargets];
    Check(CopyFiltered(player, Both, ids, input, output) == Both, "both types");
    var expected = input.ToArray();
    expected[target] = default;
    int next = 0;
    foreach (int index in new[] { 1, 3, 5, 6 }) expected[target].Effects[next++] = row.Effects[index];
    Check(Bytes(output).SequenceEqual(Bytes(expected)), "other targets, order, payload, trailing zeroes");
    Check(Bytes(input).SequenceEqual(before), "preserve original buffer");
}
var dest = new TargetEffects[2];
Check(CopyFiltered(player, Both, [local, local], [row, row], dest) == Both &&
    dest[0].Effects[0].Type == 3 && dest[1].Effects[0].Type == 3, "multiple hits on self");
Check(CopyFiltered(player, Both, [other], [row], dest) == None, "other only");
Check(CopyFiltered(player, Both, [new GameObjectId { Id = (1UL << 32) | player }], [row], dest)
      == None, "same low bits, different ID type");
Check(CopyFiltered(player, Both, [], [row], dest) == None, "mismatched rows");
Check(CopyFiltered(player, Both, [local], [row], []) == None, "short destination");
checks += PolicyChecks.Run();
Console.WriteLine($"KnockbackGuard: {checks} checks passed.");
