using KnockbackGuard;

internal static class PolicyChecks
{
    internal static int Run()
    {
        var failed = 0;
        var passed = 0;

        void Check(bool condition, string name)
        {
            if (condition)
            {
                passed++;
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL: {name}");
            }
        }

        // 四项独立选择与掩码。
        Check(GuardPolicy.Selected(false, false, false, false) == GuardFeature.None, "nothing selected");
        Check(GuardPolicy.Selected(true, false, false, false) == GuardFeature.Knockback, "knockback alone");
        Check(GuardPolicy.Selected(false, true, false, false) == GuardFeature.DrawIn, "draw-in alone");
        Check(GuardPolicy.Selected(true, true, false, false) == GuardFeature.ActionEffects, "action effects group");
        Check(GuardPolicy.Selected(false, false, true, false) == GuardFeature.ForcedMovement, "forced movement alone");
        Check(GuardPolicy.Selected(false, false, false, true) == GuardFeature.Misdirection, "misdirection alone");
        Check(GuardPolicy.Selected(true, true, true, true) == GuardFeature.All, "all four");
        Check((GuardFeature.All & GuardFeature.ActionEffects) == GuardFeature.ActionEffects, "action effect mask");
        Check((GuardFeature.All & GuardFeature.ForcedMovement) == GuardFeature.ForcedMovement, "forced movement mask");
        Check((GuardFeature.ForcedMovement & GuardFeature.Misdirection) == GuardFeature.None, "independent masks");
        // 只认四个小手指状态 ID；不能误伤魅惑、睡眠、眩晕等。
        foreach (var id in new ushort[] { 1422, 2936, 3694, 3909 })
        {
            Check(GuardPolicy.IsMisdirectionStatus(id), $"misdirection id {id}");
        }
        foreach (var id in new ushort[] { 0, 1, 2, 3, 991, 1257, 1421, 1423, 2935, 2937, 3629, 3693, 3695, 3908, 3910, ushort.MaxValue })
        {
            Check(!GuardPolicy.IsMisdirectionStatus(id), $"non-misdirection id {id}");
        }

        // 总门控：四项共同服从总开关、登录、PvP 与暂停。
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, false, false, 1000, 0) == GuardFeature.All, "active when all gates open");
        Check(GuardPolicy.Resolve(false, GuardFeature.All, true, false, false, 1000, 0) == GuardFeature.None, "master off disables all");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, false, false, false, 1000, 0) == GuardFeature.None, "logged out disables all");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, true, false, 1000, 0) == GuardFeature.None, "pvp disables all");
        Check(GuardPolicy.Resolve(true, GuardFeature.None, true, false, false, 1000, 0) == GuardFeature.None, "no selection");
        Check(GuardPolicy.Resolve(true, GuardFeature.Misdirection | GuardFeature.ForcedMovement, true, false, false, 1000, 0) == (GuardFeature.Misdirection | GuardFeature.ForcedMovement), "partial selection");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, false, true, 1000, 0) == GuardFeature.None, "manual suspend disables all");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, false, false, 1000, 1500) == GuardFeature.None, "timed pause before deadline");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, false, false, 1500, 1500) == GuardFeature.All, "timed pause resumes exactly at deadline");
        Check(GuardPolicy.Resolve(true, GuardFeature.All, true, false, false, 1501, 1500) == GuardFeature.All, "timed pause stays resumed");
        Check(GuardPolicy.Resolve(true, GuardFeature.ForcedMovement, true, true, false, 1000, 0) == GuardFeature.None, "pvp gates partial too");

        // 暂停、剩余时间与恢复边界。
        Check(GuardPolicy.Deadline(1000, 0) == 0, "zero seconds means resume");
        Check(GuardPolicy.Deadline(1000, -5) == 0, "negative seconds means resume");
        Check(GuardPolicy.Deadline(1000, 10) == 11000, "ten second deadline");
        Check(!GuardPolicy.IsSuspended(false, 1000, 0), "no suspension");
        Check(!GuardPolicy.IsSuspended(false, 1000, 1000), "deadline equality not suspended");
        Check(GuardPolicy.IsSuspended(false, 999, 1000), "before deadline suspended");
        Check(GuardPolicy.IsSuspended(true, 1000, 0), "manual suspend is indefinite");
        Check(GuardPolicy.IsSuspended(true, long.MaxValue - 1, 0), "manual suspend never expires");
        Check(GuardPolicy.RemainingSeconds(1000, 0) == 0, "no remaining without deadline");
        Check(GuardPolicy.RemainingSeconds(1000, 1000) == 0, "no remaining at deadline");
        Check(GuardPolicy.RemainingSeconds(1000, 1001) == 1, "one second remaining");
        Check(GuardPolicy.RemainingSeconds(1000, 11000) == 10, "ten seconds remaining");
        Check(GuardPolicy.RemainingSeconds(12000, 11000) == 0, "expired has no remaining");

        // 共享状态：发布与读取整掩码；单线程确定性测试。
        var state = new GuardState();
        Check(state.Active == GuardFeature.None && !state.IsActive(GuardFeature.Knockback), "state starts empty");
        state.Publish(GuardFeature.All);
        Check(state.Active == GuardFeature.All, "publish all");
        Check(state.IsActive(GuardFeature.Knockback) && state.IsActive(GuardFeature.DrawIn) && state.IsActive(GuardFeature.ForcedMovement) && state.IsActive(GuardFeature.Misdirection), "all feature bits active");
        state.Publish(GuardFeature.ForcedMovement | GuardFeature.Misdirection);
        Check(!state.IsActive(GuardFeature.Knockback) && !state.IsActive(GuardFeature.DrawIn), "knockback and draw-in cleared");
        Check(state.IsActive(GuardFeature.ForcedMovement) && state.IsActive(GuardFeature.Misdirection), "forced movement and misdirection remain");
        Check(!state.IsActive(GuardFeature.ActionEffects) && !state.IsActive(GuardFeature.None), "group and none tests");
        state.Publish(GuardFeature.None);
        Check(state.Active == GuardFeature.None, "publish none");

        // Validate the published mask and the wording shown by both the UI and /status.
        var all = GuardFeature.All;
        for (int requested = 0; requested <= (int)all; requested++)
        for (int available = 0; available <= (int)all; available++)
        {
            var selected = (GuardFeature)requested;
            var installed = (GuardFeature)available;
            var effective = GuardPolicy.Ready(selected, installed, true, true, false);
            Check(effective == (selected & installed), "only ready features active");
            var summary = GuardPolicy.Describe(selected, installed, effective, false);
            Check(summary.Contains("不可用") == ((selected & ~installed) != 0), "failed selections listed");
            Check(summary.Contains("四项防护正在生效") == (effective == all), "no false full status");
        }
        Check(GuardPolicy.Ready(all, all, false, true, false) == GuardFeature.None, "no player");
        var partial = GuardPolicy.Ready(all, all, true, false, true);
        Check(partial == GuardFeature.ActionEffects, "cutscene and missing status manager");
        var detail = GuardPolicy.Describe(all, all, partial, true);
        Check(detail.Contains("过场自动放行") && detail.Contains("等待就绪：防小手指"), "partial reasons");
        var blocked = new GuardState("unsupported");
        blocked.Publish(all);
        Check(blocked.Active == GuardFeature.None, "incompatible client stays inactive");
        Check(ClientCompatibility.Check(null) != null, "no process");
        var fixture = Directory.CreateTempSubdirectory("GuardVersion-");
        var exe = Path.Combine(fixture.FullName, "fixture.exe");
        var ver = Path.Combine(fixture.FullName, "ffxivgame.ver");
        try
        {
            Check(ClientCompatibility.Check(exe) != null, "missing executable");
            using (var stream = File.Create(exe)) stream.SetLength(ClientCompatibility.Size);
            Check(ClientCompatibility.Check(exe) != null, "missing version");
            File.WriteAllText(ver, "unknown");
            Check(ClientCompatibility.Check(exe) != null, "wrong version");
            File.WriteAllText(ver, ClientCompatibility.Version + Environment.NewLine);
            Check(ClientCompatibility.Check(exe) == null, "matching version and size");
            File.WriteAllText(exe, "different");
            Check(ClientCompatibility.Check(exe) != null, "wrong executable size");
        }
        finally
        {
            File.Delete(ver);
            File.Delete(exe);
            fixture.Delete();
        }

        if (failed > 0) throw new Exception($"{failed} policy checks failed.");
        return passed;
    }
}
