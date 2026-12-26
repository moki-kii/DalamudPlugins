using DeepReadDuo.Core;

public static class P0DutySessionTests
{
    private const DutyCapability Outer = DutyCapability.Movement | DutyCapability.Rotation | DutyCapability.Target;

    private static DutySessionBinding Bind(
        string instance = "duty-instance-A",
        string key = "synthetic-duty-key",
        ulong local = 101,
        ulong partner = 202,
        DuoSlot slot = DuoSlot.One,
        string loadout = "loadout-v1",
        string version = "0.30.0-test",
        IReadOnlyList<string>? route = null,
        DutyCapability allowed = Outer) =>
        new(instance, key, local, partner, slot, loadout, version, route ?? new[] { "Boss-A", "Boss-B" }, allowed);

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 DutySession: two-layer in-memory authorization, explicit capabilities, route and stop ==");

        // Explicit capability rules: unknown bits and multi-bit masks never fall through to Rotation.
        var unknown = (DutyCapability)(1 << 20);
        var allKnown = DutyCapabilityRules.KnownCapabilities;
        check(DutyCapabilityRules.IsSingleKnown(DutyCapability.Movement) &&
              DutyCapabilityRules.IsSingleKnown(DutyCapability.Rotation) &&
              DutyCapabilityRules.IsSingleKnown(DutyCapability.Target) &&
              DutyCapabilityRules.IsSingleKnown(DutyCapability.Facing) &&
              DutyCapabilityRules.IsSingleKnown(DutyCapability.Support) &&
              DutyCapabilityRules.IsSingleKnown(DutyCapability.Interaction),
            "each declared capability is recognized explicitly");
        check(DutyCapabilityRules.IsKnownSet(allKnown) &&
              !DutyCapabilityRules.IsKnownSet(DutyCapability.None) &&
              !DutyCapabilityRules.IsKnownSet(Outer | unknown) &&
              !DutyCapabilityRules.IsKnownSet(unknown),
            "outer masks require a non-empty subset of known bits");
        check(!DutyCapabilityRules.IsSingleKnown(DutyCapability.None) &&
              !DutyCapabilityRules.IsSingleKnown(Outer) &&
              !DutyCapabilityRules.IsSingleKnown(unknown) &&
              !DutyCapabilityRules.IsSingleKnown(DutyCapability.Rotation | unknown) &&
              DutyCapabilityRules.Name(unknown) == "Unknown" &&
              DutyCapabilityRules.Name(DutyCapability.None) == "Unknown" &&
              DutyCapabilityRules.Name(DutyCapability.Rotation | unknown) == "Unknown",
            "zero, combined and unknown capability bits are rejected, never mapped to Rotation");

        // Binding validation: every field is checked and rejected without producing a session.
        DutySessionCore? Rejected(DutySessionBinding? binding, DutySessionError expected, string label)
        {
            var session = DutySessionCore.TryOpen(binding, 10, out var error);
            check(session == null && error == expected, label + " -> " + expected);
            return session;
        }

        Rejected(null, DutySessionError.MissingBinding, "missing binding");
        Rejected(Bind(instance: ""), DutySessionError.InvalidInstanceId, "empty duty instance");
        Rejected(Bind(instance: "bad\ninstance"), DutySessionError.InvalidInstanceId, "control character in duty instance");
        Rejected(Bind(instance: new string('i', 129)), DutySessionError.InvalidInstanceId, "overlong duty instance");
        Rejected(Bind(key: "  "), DutySessionError.InvalidDutyKey, "blank duty key");
        Rejected(Bind(key: new string('k', 129)), DutySessionError.InvalidDutyKey, "overlong duty key");
        Rejected(Bind(local: 0), DutySessionError.InvalidLocalIdentity, "zero local identity");
        Rejected(Bind(partner: 0), DutySessionError.InvalidPartnerIdentity, "zero partner identity");
        Rejected(Bind(local: 77, partner: 77), DutySessionError.SameIdentities, "identical local and partner identities");
        Rejected(Bind(slot: (DuoSlot)9), DutySessionError.InvalidLocalSlot, "unknown local slot");
        Rejected(Bind(loadout: ""), DutySessionError.InvalidLoadout, "empty loadout fingerprint");
        Rejected(Bind(loadout: new string('l', 257)), DutySessionError.InvalidLoadout, "overlong loadout fingerprint");
        Rejected(Bind(version: ""), DutySessionError.InvalidPluginVersion, "empty plugin version");
        Rejected(Bind(version: new string('v', 65)), DutySessionError.InvalidPluginVersion, "overlong plugin version");
        Rejected(Bind(allowed: DutyCapability.None), DutySessionError.InvalidCapabilities, "zero outer capabilities");
        Rejected(Bind(allowed: Outer | unknown), DutySessionError.InvalidCapabilities, "unknown outer capability bit");
        Rejected(Bind(route: Array.Empty<string>()), DutySessionError.InvalidRoute, "empty boss route");
        Rejected(Bind(route: Enumerable.Repeat("Boss", 65).ToArray()), DutySessionError.InvalidRoute, "overlong boss route");
        Rejected(Bind(route: new[] { "Boss-A", "" }), DutySessionError.InvalidRoute, "blank boss route entry");
        Rejected(Bind(route: new[] { "Boss-A", new string('b', 97) }), DutySessionError.InvalidRoute, "overlong boss route entry");
        Rejected(Bind(route: new[] { "Boss-A", "Boss\tB" }), DutySessionError.InvalidRoute, "control character in boss route");

        var mutableRoute = new List<string> { "Boss-A", "Boss-B" };
        var original = Bind(route: mutableRoute);
        var opened = DutySessionCore.TryOpen(original, 100, out var openError);
        check(opened != null && openError == DutySessionError.None && opened.IsActive &&
              opened.DutyEpoch > 0 && opened.ExpectedEncounterKey == "Boss-A" &&
              opened.Binding.DutyInstanceId == "duty-instance-A" && opened.Binding.LocalSlot == DuoSlot.One &&
              opened.PullsStarted == 0 && opened.DefeatedCount == 0 && opened.RetryCount == 0 && opened.CurrentPull == null,
            "valid binding opens an active in-memory duty with its first expected encounter");
        mutableRoute[0] = "Boss-Tampered";
        mutableRoute.Add("Boss-Extra");
        check(opened != null && opened.Binding.BossRoute.Count == 2 && opened.Binding.BossRoute[0] == "Boss-A",
            "duty copies the boss route; caller mutation does not change the binding");
        if (opened == null) return;
        var s = opened;
        var bogus = s.BeginPull("Boss-Tampered", 100, out var e);
        check(bogus == null && e == DutySessionError.UnexpectedEncounter && s.PullsStarted == 0 && s.ExpectedEncounterKey == "Boss-A",
            "mutated caller route cannot authorize or consume a pull");

        // Outer binding comparison covers both identities, slot, loadout, plugin, capability ceiling and route.
        check(s.IsStillBoundBy(Bind()) && !s.IsStillBoundBy(null) &&
              !s.IsStillBoundBy(Bind(instance: "other")) && !s.IsStillBoundBy(Bind(key: "other-duty")) &&
              !s.IsStillBoundBy(Bind(local: 102)) && !s.IsStillBoundBy(Bind(partner: 203)) &&
              !s.IsStillBoundBy(Bind(slot: DuoSlot.Two)) && !s.IsStillBoundBy(Bind(loadout: "loadout-v2")) &&
              !s.IsStillBoundBy(Bind(version: "0.30.1-test")) &&
              !s.IsStillBoundBy(Bind(allowed: Outer | DutyCapability.Interaction)) &&
              !s.IsStillBoundBy(Bind(route: new[] { "Boss-A", "Boss-C" })) &&
              !s.IsStillBoundBy(Bind(route: new[] { "Boss-A" })) && s.IsActive,
            "IsStillBoundBy detects every binding change and is a pure comparison");

        // Beginning a pull requires the expected next encounter; invalid keys and regressing clocks do not consume it.
        check(s.BeginPull(null, 100, out e) == null && e == DutySessionError.InvalidEncounterKey &&
              s.BeginPull("", 100, out e) == null && e == DutySessionError.InvalidEncounterKey &&
              s.BeginPull("Boss-A\n", 100, out e) == null && e == DutySessionError.InvalidEncounterKey &&
              s.PullsStarted == 0,
            "null, empty or control-character encounter keys are rejected");
        check(s.BeginPull("Boss-B", 100, out e) == null && e == DutySessionError.UnexpectedEncounter &&
              s.BeginPull("boss-a", 100, out e) == null && e == DutySessionError.UnexpectedEncounter &&
              s.PullsStarted == 0 && s.CurrentPull == null && s.ExpectedEncounterKey == "Boss-A",
            "out-of-order and case-different encounter keys are denied without changing route state");
        check(s.BeginPull("Boss-A", 99, out e) == null && e == DutySessionError.ClockRegressed && s.PullsStarted == 0,
            "pull time earlier than the duty clock is rejected");
        var p1 = s.BeginPull("Boss-A", 100, out e);
        check(p1 != null && e == DutySessionError.None && s.CurrentPull == p1 && s.PullsStarted == 1 &&
              p1.DutyEpoch == opened.DutyEpoch && p1.PullEpoch == 1 && p1.EncounterKey == "Boss-A" && p1.StartedAtMs == 100 &&
              p1.AuthorizedCapabilities == DutyCapability.None && p1.AuthorizationEpoch == 0 && !p1.IsTerminal &&
              p1.DutyInstanceId == "duty-instance-A" && p1.LocalContentId == 101 && p1.LocalSlot == DuoSlot.One,
            "expected encounter creates pull epoch 1 with no inner capability yet");
        if (p1 == null) return;
        check(s.BeginPull("Boss-A", 100, out e) == null && e == DutySessionError.PullAlreadyActive && s.PullsStarted == 1,
            "a second BeginPull during an active fight is rejected without incrementing epochs");

        // Inner authorization is a subset of the outer ceiling and only accepts one known capability at a time.
        check(!p1.Authorize(DutyCapability.None, "p", 101, out e) && e == DutySessionError.InvalidCapability &&
              !p1.Authorize(DutyCapability.Movement | DutyCapability.Rotation, "p", 101, out e) && e == DutySessionError.InvalidCapability &&
              !p1.Authorize(unknown, "p", 101, out e) && e == DutySessionError.InvalidCapability &&
              !p1.Authorize(DutyCapability.Support, "p", 101, out e) && e == DutySessionError.CapabilityNotAllowed &&
              !p1.Authorize(DutyCapability.Facing, "p", 101, out e) && e == DutySessionError.CapabilityNotAllowed &&
              p1.AuthorizedCapabilities == DutyCapability.None && p1.AuthorizationEpoch == 0,
            "unknown, combined and out-of-ceiling capabilities are rejected without granting anything");
        check(!p1.Authorize(DutyCapability.Movement, null, 101, out e) && e == DutySessionError.InvalidPurpose &&
              !p1.Authorize(DutyCapability.Movement, "", 101, out e) && e == DutySessionError.InvalidPurpose &&
              !p1.Authorize(DutyCapability.Movement, new string('p', 97), 101, out e) && e == DutySessionError.InvalidPurpose &&
              !p1.Authorize(DutyCapability.Movement, "bad\nreason", 101, out e) && e == DutySessionError.InvalidPurpose &&
              p1.AuthorizedCapabilities == DutyCapability.None && p1.AuthorizationEpoch == 0,
            "authorization purpose must be bounded printable text and rejected calls do not mutate state");
        check(p1.Authorize(DutyCapability.Movement, "step-1-move", 101, out e) && e == DutySessionError.None &&
              p1.AuthorizedCapabilities == DutyCapability.Movement && p1.AuthorizationEpoch == 1,
            "Movement can be authorized only after a valid single-capability request");
        check(!p1.Authorize(DutyCapability.Movement, "again", 101, out e) && e == DutySessionError.AlreadyAuthorized &&
              p1.AuthorizationEpoch == 1,
            "re-authorizing an already active capability does not silently issue a new epoch");

        // Short-lived immutable leases: boundary, declared window and pure validation.
        var moveLease = p1.TryAcquire(DutyCapability.Movement, "move-1", 101, 601, out e);
        check(moveLease != null && e == DutySessionError.None &&
              p1.AuthorizedCapabilities == DutyCapability.Movement && p1.AuthorizationEpoch == 1,
            "authorized Movement issues a lease without re-authorizing or advancing the authorization epoch");
        if (moveLease == null) return;
        check(moveLease.DutyInstanceId == "duty-instance-A" && moveLease.LocalContentId == 101 && moveLease.LocalSlot == DuoSlot.One &&
              moveLease.DutyEpoch == opened.DutyEpoch && moveLease.PullEpoch == 1 && moveLease.AuthorizationEpoch == 1 &&
              moveLease.Capability == DutyCapability.Movement && moveLease.IssuedAtMs == 101 &&
              moveLease.ValidUntilMs == 601 && moveLease.Purpose == "move-1",
            "lease records local identity, duty/pull/authorization epochs, one capability, window and purpose");
        check(p1.Validate(moveLease, 101) && p1.Validate(moveLease, 350) && p1.Validate(moveLease, 600) &&
              !p1.Validate(moveLease, 601) && !p1.Validate(moveLease, 602) && !p1.Validate(moveLease, 100) &&
              !p1.Validate(null, 101) && s.Validate(moveLease, 101),
            "lease is valid from issue time inclusive to expiry exclusive; null and pre-issue times fail");
        var deniedRotation = p1.TryAcquire(DutyCapability.Rotation, "unauthorized", 102, 602, out e);
        check(deniedRotation == null &&
              deniedRotation is null && e == DutySessionError.NotAuthorized,
            "TryAcquire cannot acquire a capability that was never authorized");
        var zeroWindow = p1.TryAcquire(DutyCapability.Movement, "zero-window", 102, 102, out e);
        check(zeroWindow == null &&
              zeroWindow is null && e == DutySessionError.InvalidValidity &&
              p1.TryAcquire(DutyCapability.Movement, "backwards-window", 102, 101, out e) == null &&
              e == DutySessionError.InvalidValidity &&
              p1.TryAcquire(DutyCapability.Movement, "overlong-window", 102, 5103, out e) == null &&
              e == DutySessionError.InvalidValidity,
            "lease windows must be strictly positive and no longer than 5000ms");
        var atCeiling = p1.TryAcquire(DutyCapability.Movement, "max-window", 102, 5102, out e);
        check(atCeiling != null && e == DutySessionError.None && p1.Validate(atCeiling, 5101) && !p1.Validate(atCeiling, 5102),
            "a 5000ms window is allowed and still expires at its exclusive deadline");
        check(p1.TryAcquire(DutyCapability.Movement, "", 103, 603, out e) == null && e == DutySessionError.InvalidPurpose &&
              p1.TryAcquire(DutyCapability.Movement, "bad\npurpose", 103, 603, out e) == null && e == DutySessionError.InvalidPurpose &&
              p1.TryAcquire(DutyCapability.Movement, new string('p', 97), 103, 603, out e) == null && e == DutySessionError.InvalidPurpose,
            "lease purpose is bounded printable text too");
        check(p1.TryAcquire(DutyCapability.Movement, "clock-back", 101, 601, out e) == null && e == DutySessionError.ClockRegressed &&
              !p1.Authorize(DutyCapability.Target, "clock-back", 101, out e) && e == DutySessionError.ClockRegressed,
            "inner authorization and acquisition reject a clock earlier than the last accepted observation");

        // Any authorization-set change advances the epoch and invalidates every earlier lease, even for retained capabilities.
        check(p1.Authorize(DutyCapability.Rotation, "step-2-turn", 110, out e) && e == DutySessionError.None &&
              p1.AuthorizedCapabilities == (DutyCapability.Movement | DutyCapability.Rotation) && p1.AuthorizationEpoch == 2 &&
              !p1.Validate(moveLease, 110) && !s.Validate(moveLease, 110),
            "authorizing Rotation advances the authorization epoch and invalidates the old Movement lease");
        var rotated = p1.TryAcquire(DutyCapability.Rotation, "turn-1", 111, 611, out e);
        var move2 = p1.TryAcquire(DutyCapability.Movement, "move-2", 111, 611, out e);
        check(rotated != null && move2 != null && rotated.AuthorizationEpoch == 2 && move2.AuthorizationEpoch == 2 &&
              rotated.Capability == DutyCapability.Rotation && move2.Capability == DutyCapability.Movement &&
              p1.Validate(rotated, 500) && p1.Validate(move2, 500),
            "new leases for retained and newly authorized capabilities share the new epoch");
        if (rotated == null || move2 == null) return;
        check(!p1.Revoke(DutyCapability.Target, "not granted", 112, out e) && e == DutySessionError.NotAuthorized &&
              p1.AuthorizationEpoch == 2 &&
              !p1.Revoke(unknown, "bad", 112, out e) && e == DutySessionError.InvalidCapability &&
              !p1.Revoke(DutyCapability.Movement, "", 112, out e) && e == DutySessionError.InvalidReason &&
              p1.AuthorizationEpoch == 2 && p1.Validate(move2, 112),
            "revoking an unheld, unknown or malformed request changes nothing");
        check(p1.Revoke(DutyCapability.Movement, "step-ended", 112, out e) && e == DutySessionError.None &&
              p1.AuthorizedCapabilities == DutyCapability.Rotation && p1.AuthorizationEpoch == 3 &&
              !p1.Validate(move2, 112) && !p1.Validate(rotated, 112),
            "revoking Movement advances the epoch and invalidates all old leases including Rotation");
        var rotated2 = p1.TryAcquire(DutyCapability.Rotation, "turn-2", 113, 613, out e);
        check(rotated2 != null && rotated2.AuthorizationEpoch == 3 && p1.Validate(rotated2, 113) &&
              p1.TryAcquire(DutyCapability.Movement, "move-3", 113, 613, out e) == null && e == DutySessionError.NotAuthorized,
            "only a fresh lease for still-authorized Rotation works after revocation");

        // Tampered, cross-session and malformed lease values all fail pure validation.
        check(!p1.Validate(moveLease with { DutyInstanceId = "other-duty" }, 113) &&
              !p1.Validate(moveLease with { LocalContentId = 999 }, 113) &&
              !p1.Validate(moveLease with { LocalSlot = DuoSlot.Two }, 113) &&
              !p1.Validate(moveLease with { DutyEpoch = opened.DutyEpoch + 1 }, 113) &&
              !p1.Validate(moveLease with { PullEpoch = 2 }, 113) &&
              !p1.Validate(moveLease with { AuthorizationEpoch = 99 }, 113) &&
              !p1.Validate(moveLease with { Capability = DutyCapability.Target }, 113) &&
              !p1.Validate(moveLease with { Capability = unknown }, 113) &&
              !p1.Validate(moveLease with { IssuedAtMs = 114 }, 113) &&
              !p1.Validate(moveLease with { ValidUntilMs = 113 }, 113) &&
              !p1.Validate(moveLease with { ValidUntilMs = 114 }, 113),
            "lease validation binds duty instance, identity, slot and every epoch, capability and time boundary");
        var fresh = DutySessionCore.TryOpen(Bind(), 100, out openError);
        var freshPull = fresh?.BeginPull("Boss-A", 100, out _);
        if (freshPull != null) freshPull.Authorize(DutyCapability.Movement, "same numbers", 101, out _);
        var freshLease = freshPull?.TryAcquire(DutyCapability.Movement, "same numbers", 101, 601, out _);
        check(fresh != null && freshPull != null && freshLease != null && fresh.DutyEpoch != s.DutyEpoch &&
              fresh.Validate(freshLease, 101) &&
              !s.Validate(freshLease, 101) && !fresh.Validate(moveLease, 101),
            "each opened duty gets a distinct epoch and leases never validate across DutySession instances");

        // A wipe is an explicit retry: old pull and leases close, route position stays, a new pull epoch is issued.
        check(!s.FinishPull(false, "", 120, out e) && e == DutySessionError.InvalidReason &&
              s.CurrentPull == p1 && !p1.IsTerminal && p1.Validate(rotated2 ?? moveLease, 120) == (rotated2 != null),
            "finishing with an invalid reason does not terminate the fight");
        check(s.FinishPull(false, "synthetic wipe", 120, out e) && e == DutySessionError.None &&
              s.IsActive && s.CurrentPull == null && s.PullsStarted == 1 && s.RetryCount == 1 &&
              s.DefeatedCount == 0 && s.RouteIndex == 0 && s.ExpectedEncounterKey == "Boss-A" &&
              p1.IsTerminal && p1.EndReason == "synthetic wipe" && p1.EndedAtMs == 120 &&
              p1.AuthorizedCapabilities == DutyCapability.None &&
              !s.Validate(rotated2, 120) && !p1.Validate(rotated2, 120),
            "non-defeat ends the pull, revokes inner capability and counts a retry on the same expected encounter");
        check(!s.FinishPull(false, "twice", 120, out e) && e == DutySessionError.NoActivePull,
            "finishing an already finished pull is rejected and cannot double-count retries");
        check(!p1.Authorize(DutyCapability.Target, "late", 120, out e) && e == DutySessionError.PullClosed &&
              !p1.Revoke(DutyCapability.Rotation, "late", 120, out e) && e == DutySessionError.PullClosed &&
              p1.TryAcquire(DutyCapability.Rotation, "late", 120, 620, out e) == null &&
              (e == DutySessionError.PullClosed || e == DutySessionError.InvalidCapability),
            "closed pull refuses further authorization, revocation and acquisition");
        var p2 = s.BeginPull("Boss-A", 121, out e);
        check(p2 != null && e == DutySessionError.None && p2 != p1 && p2.PullEpoch == 2 && p2.DutyEpoch == opened.DutyEpoch &&
              s.PullsStarted == 2 && p2.AuthorizedCapabilities == DutyCapability.None && p2.AuthorizationEpoch == 0 &&
              !p2.Validate(rotated2, 121),
            "retry creates a fresh pull epoch with zero inner capabilities; old lease stays invalid");
        if (p2 == null) return;
        p2.Authorize(DutyCapability.Movement, "retry move", 122, out e);
        var retryLease = p2.TryAcquire(DutyCapability.Movement, "retry move", 122, 622, out e);
        check(retryLease != null && retryLease.PullEpoch == 2 && retryLease.AuthorizationEpoch == 1 && s.Validate(retryLease, 300),
            "new pull can be authorized independently and its lease validates under the same outer duty");

        // A victory advances the expected route only after explicit FinishPull(true).
        check(s.FinishPull(true, "synthetic defeat signal", 130, out e) && e == DutySessionError.None &&
              s.DefeatedCount == 1 && s.RetryCount == 1 && s.RouteIndex == 1 && s.ExpectedEncounterKey == "Boss-B" &&
              s.IsActive && s.CurrentPull == null && p2.IsTerminal && !s.Validate(retryLease, 130) && !p2.Validate(retryLease, 130),
            "explicit defeated signal advances the route and invalidates the winning pull's leases");
        check(s.BeginPull("Boss-A", 131, out e) == null && e == DutySessionError.UnexpectedEncounter && s.PullsStarted == 2 &&
              s.ExpectedEncounterKey == "Boss-B" && s.CurrentPull == null,
            "previous encounter cannot be restarted after route advances");
        var p3 = s.BeginPull("Boss-B", 131, out e);
        check(p3 != null && e == DutySessionError.None && p3.PullEpoch == 3 && p3.EncounterKey == "Boss-B" && s.PullsStarted == 3,
            "the second expected encounter opens pull epoch 3 inside the same active duty");
        if (p3 == null) return;
        check(s.FinishPull(true, "second synthetic defeat", 140, out e) && s.DefeatedCount == 2 && s.RouteIndex == 2 &&
              s.ExpectedEncounterKey == null && s.IsActive,
            "defeating the final planned encounter exhausts the route while the outer session stays bound");
        check(s.BeginPull("Boss-B", 141, out e) == null && e == DutySessionError.RouteExhausted && s.PullsStarted == 3 && s.CurrentPull == null,
            "an exhausted route cannot begin another pull without rebinding a new duty");

        // Unified stop is idempotent, closes both layers and rejects all future starts and old leases.
        var stoppedPull = p3; // already terminal; use a new duty for mid-pull stop
        var s2 = DutySessionCore.TryOpen(Bind(), 100, out openError);
        var sp = s2?.BeginPull("Boss-A", 100, out e);
        if (sp != null) sp.Authorize(DutyCapability.Movement, "about to stop", 101, out _);
        var sl = sp?.TryAcquire(DutyCapability.Movement, "about to stop", 101, 601, out _);
        check(s2 != null && sp != null && sl != null && s2.Validate(sl, 101), "separate duty starts valid before stop test");
        if (s2 == null || sp == null || sl == null) return;
        check(!s2.End("", 102, out e) && e == DutySessionError.InvalidReason && s2.IsActive && s2.Validate(sl, 102) &&
              !s2.End("bad\nreason", 102, out e) && e == DutySessionError.InvalidReason && s2.IsActive,
            "unified stop rejects malformed reasons without changing state");
        check(s2.End("synthetic manual stop", 102, out e) && e == DutySessionError.None && !s2.IsActive &&
              s2.EndReason == "synthetic manual stop" && s2.EndedAtMs == 102 && s2.CurrentPull == null &&
              sp.IsTerminal && sp.EndReason == "synthetic manual stop" && sp.EndedAtMs == 102 &&
              !s2.Validate(sl, 101) && !s2.Validate(sl, 102) && !sp.Validate(sl, 101),
            "unified stop terminates the inner fight, invalidates its still-unexpired lease and closes the outer duty");
        check(s2.End("different later reason", 50, out e) && e == DutySessionError.None && !s2.IsActive &&
              s2.EndReason == "synthetic manual stop" && s2.EndedAtMs == 102 && !s2.Validate(sl, 50),
            "repeated stop is idempotent and preserves the original terminal reason and timestamp");
        check(s2.BeginPull("Boss-A", 200, out e) == null && e == DutySessionError.SessionEnded &&
              s2.FinishPull(false, "late wipe", 200, out e) == false && e == DutySessionError.SessionEnded && s2.PullsStarted == 1 && s2.RetryCount == 0,
            "ended duty can never begin or finish another pull");
        check(!sp.Authorize(DutyCapability.Target, "late", 200, out e) && e == DutySessionError.PullClosed &&
              sp.TryAcquire(DutyCapability.Movement, "late", 200, 700, out e) == null && e == DutySessionError.PullClosed &&
              !sp.Revoke(DutyCapability.Movement, "late", 200, out e) && e == DutySessionError.PullClosed,
            "a stopped inner pull permanently refuses authorization, acquisition and revocation");

        // Exhaustive simple binding checks for fixed local slot Two and minimal outer ceiling.
        var slotTwo = DutySessionCore.TryOpen(Bind(slot: DuoSlot.Two, allowed: DutyCapability.Target), 0, out e);
        var pSlotTwo = slotTwo?.BeginPull("Boss-A", 0, out e);
        var targetAuthorized = pSlotTwo != null && pSlotTwo.Authorize(DutyCapability.Target, "target only", 1, out e);
        var movementError = DutySessionError.None;
        var movementAuthorized = pSlotTwo == null || pSlotTwo.Authorize(DutyCapability.Movement, "not allowed", 2, out movementError);
        var targetLease = pSlotTwo?.TryAcquire(DutyCapability.Target, "target only", 2, 502, out e);
        check(slotTwo != null && pSlotTwo != null && pSlotTwo.LocalSlot == DuoSlot.Two && targetAuthorized &&
              !movementAuthorized && movementError == DutySessionError.CapabilityNotAllowed &&
              targetLease != null && slotTwo.Validate(targetLease, 2),
            "slot Two is bound into leases and an outer Target-only ceiling cannot authorize Movement");
        check(stoppedPull.IsTerminal && stoppedPull.EndReason == "second synthetic defeat",
            "earlier completed pulls remain terminal with their own records");
    }
}
