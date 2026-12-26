using DeepReadDuo.Core;

public static class P0DutyStepTests
{
    private const DutyCapability Outer = DutyCapability.Movement | DutyCapability.Rotation |
                                         DutyCapability.Target | DutyCapability.Facing;

    private static DutySessionBinding Bind() =>
        new("duty-step-instance", "synthetic-duty", 101, 202, DuoSlot.One, "loadout-v1", "0.32.0-test",
            new[] { "Boss-A", "Boss-B" }, Outer);

    private static (DutySessionCore Session, PullContext Pull) Fresh(long now)
    {
        var session = DutySessionCore.TryOpen(Bind(), now, out _)!;
        var pull = session.BeginPull("Boss-A", now + 1, out _)!;
        return (session, pull);
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 DutySteps: mechanic instances, step revisions, frame binding and renew-only continuation ==");

        // Frame advance is explicit, non-regressing and never negative.
        {
            var (session, pull) = Fresh(100);
            check(pull.CurrentFrame == -1 && pull.OpenMechanicCount == 0, "new pull has no established frame and no mechanics");
            check(pull.BeginMechanic("owner-A", "mech-0", 110, out var noFrame) == null && noFrame == DutyStepError.FrameNotEstablished,
                "mechanic cannot open before the host establishes a decision frame");
            check(!pull.AdvanceFrame(-1, 111, out var negative) && negative == DutyStepError.FrameInvalid && pull.CurrentFrame == -1,
                "negative frame is rejected without changing state");
            check(pull.AdvanceFrame(10, 120, out var f1) && f1 == DutyStepError.None && pull.CurrentFrame == 10,
                "first nonnegative frame is accepted");
            check(pull.AdvanceFrame(10, 120, out var same) && same == DutyStepError.None && pull.CurrentFrame == 10,
                "same frame may be repeated within one decision tick");
            check(!pull.AdvanceFrame(9, 121, out var regressed) && regressed == DutyStepError.FrameRegressed && pull.CurrentFrame == 10,
                "frame regression is rejected without changing the current frame");
            check(!pull.AdvanceFrame(11, 119, out var clock) && clock == DutyStepError.ClockRegressed && pull.CurrentFrame == 10,
                "frame advance with regressed clock is rejected without changing the frame");
            check(pull.AdvanceFrame(11, 121, out var f2) && f2 == DutyStepError.None && pull.CurrentFrame == 11,
                "later frame with non-regressing clock is accepted");
        }

        // Mechanic creation validates owner, key, pull state and issues process-unique instance numbers.
        {
            var (session, pull) = Fresh(100);
            pull.AdvanceFrame(5, 110, out _);
            check(pull.BeginMechanic(null, "key", 120, out var e1) == null && e1 == DutyStepError.InvalidOwnerToken, "null owner token is rejected");
            check(pull.BeginMechanic("", "key", 120, out var e2) == null && e2 == DutyStepError.InvalidOwnerToken, "empty owner token is rejected");
            check(pull.BeginMechanic("owner\tA", "key", 120, out var e3) == null && e3 == DutyStepError.InvalidOwnerToken, "control character in owner token is rejected");
            check(pull.BeginMechanic(new string('o', 129), "key", 120, out var e4) == null && e4 == DutyStepError.InvalidOwnerToken, "overlong owner token is rejected");
            check(pull.BeginMechanic("owner-A", null, 120, out var e5) == null && e5 == DutyStepError.InvalidMechanicKey, "null mechanic key is rejected");
            check(pull.BeginMechanic("owner-A", "   ", 120, out var e6) == null && e6 == DutyStepError.InvalidMechanicKey, "whitespace-only mechanic key is rejected");
            check(pull.BeginMechanic("owner-A", new string('k', 97), 120, out var e7) == null && e7 == DutyStepError.InvalidMechanicKey, "overlong mechanic key is rejected");
            check(pull.OpenMechanicCount == 0, "failed mechanic creations leave no registered instance");

            var m1 = pull.BeginMechanic("owner-A", "mech-alpha", 120, out var ok1)!;
            check(pull.BeginMechanic("owner-A", "late", 119, out var e8) == null && e8 == DutyStepError.ClockRegressed, "mechanic creation with regressed clock is rejected");
            check(pull.OpenMechanicCount == 1, "regressed-clock creation leaves the existing mechanic count unchanged");
            var m2 = pull.BeginMechanic("owner-B", "mech-beta", 120, out var ok2)!;
            check(m1 != null && ok1 == DutyStepError.None && m2 != null && ok2 == DutyStepError.None, "valid mechanics open on the current pull");
            check(m1.MechanicInstanceId > 0 && m2.MechanicInstanceId > m1.MechanicInstanceId && m1.MechanicInstanceId != m2.MechanicInstanceId,
                "mechanic instance identifiers are positive, monotonic and distinct");
            check(m1.Owner == "owner-A" && m1.MechanicKey == "mech-alpha" && m1.CreatedAtMs == 120 && !m1.IsClosed, "mechanic binds owner, key and creation time");
            check(m1.DutyEpoch == session.DutyEpoch && m1.PullEpoch == pull.PullEpoch && m1.StepRevision == 0 &&
                  m1.ActiveStepCapability == DutyCapability.None && m1.ActiveStepFrame == null,
                "new mechanic binds duty/pull generations and has no step yet");
            check(pull.OpenMechanicCount == 2, "both open mechanics are counted on the pull");
            check(session.End("synthetic stop", 130, out _) && pull.BeginMechanic("owner-A", "late", 130, out var closedPull) == null && closedPull == DutyStepError.PullClosed,
                "mechanic cannot open on an ended pull");
            check(m1.IsClosed && m2.IsClosed && m1.CloseReason == "synthetic stop" && pull.OpenMechanicCount == 0,
                "ending the duty uniformly closes all mechanics and clears the open count");
        }

        // OpenStep validation is side-effect free on every rejection.
        {
            var (session, pull) = Fresh(100);
            pull.AdvanceFrame(10, 120, out _);
            pull.Authorize(DutyCapability.Movement, "move", 130, out _);
            pull.Authorize(DutyCapability.Rotation, "act", 131, out _);
            var m = pull.BeginMechanic("owner-A", "mech-alpha", 140, out _)!;
            var unknown = (DutyCapability)(1 << 20);
            void Bad(DutyCapability cap, string? purpose, long now, long until, DutyStepError expected, string label)
            {
                var lease = m.OpenStep(cap, purpose, now, until, out var error);
                check(lease == null && error == expected && m.StepRevision == 0 && m.ActiveStepCapability == DutyCapability.None,
                    label + " -> " + expected + " without consuming a revision");
            }
            Bad(DutyCapability.None, "p", 150, 300, DutyStepError.InvalidCapability, "None capability");
            Bad(unknown, "p", 150, 300, DutyStepError.InvalidCapability, "unknown capability bit");
            Bad(DutyCapability.Movement | DutyCapability.Rotation, "p", 150, 300, DutyStepError.InvalidCapability, "combined capability mask");
            Bad(DutyCapability.Rotation | unknown, "p", 150, 300, DutyStepError.InvalidCapability, "known plus unknown mask");
            Bad(DutyCapability.Movement, null, 150, 300, DutyStepError.InvalidPurpose, "missing purpose");
            Bad(DutyCapability.Movement, "   ", 150, 300, DutyStepError.InvalidPurpose, "whitespace-only purpose");
            Bad(DutyCapability.Movement, new string('p', 97), 150, 300, DutyStepError.InvalidPurpose, "overlong purpose");
            Bad(DutyCapability.Movement, "safe path", 150, 150, DutyStepError.InvalidValidity, "zero-length validity");
            Bad(DutyCapability.Movement, "safe path", 150, 149, DutyStepError.InvalidValidity, "backwards validity");
            Bad(DutyCapability.Movement, "safe path", 150, 5151, DutyStepError.InvalidValidity, "window above 5000ms");
            Bad(DutyCapability.Target, "safe target", 150, 300, DutyStepError.NotAuthorized, "capability allowed at duty outer but not authorized at current pull");
            var lease = m.OpenStep(DutyCapability.Movement, "safe path", 150, 300, out var ok);
            check(lease != null && ok == DutyStepError.None && m.StepRevision == 1 && m.ActiveStepCapability == DutyCapability.Movement,
                "authorized single capability opens first step revision");
            check(lease!.Owner == "owner-A" && lease.MechanicKey == "mech-alpha" && lease.MechanicInstanceId == m.MechanicInstanceId,
                "step lease binds owner, mechanic key and mechanic instance");
            check(lease.DutyInstanceId == pull.DutyInstanceId && lease.LocalContentId == pull.LocalContentId && lease.LocalSlot == DuoSlot.One &&
                  lease.DutyEpoch == session.DutyEpoch && lease.PullEpoch == pull.PullEpoch,
                "step lease carries duty identity, slot and outer/inner generations");
            check(lease.AuthorizationEpoch == pull.AuthorizationEpoch && lease.Capability == DutyCapability.Movement &&
                  lease.Purpose == "safe path" && lease.Frame == 10 && lease.IssuedAtMs == 150 && lease.ValidUntilMs == 300,
                "step lease binds current authorization generation, capability, purpose, decision frame and half-open window");
            check(m.Validate(lease, 150) && m.Validate(lease, 299), "step lease validates at issue time and just before expiry");
            check(!m.Validate(lease, 300), "step lease is invalid at exact expiry boundary");
            check(!m.Validate(lease, 149), "step lease is invalid before issue time");
            check(!m.Validate(null, 150), "null step lease is rejected");
            check(m.Validate(lease, 150), "pure validation does not consume or mutate the lease");
        }

        // New revisions revoke old ones; failures never move the revision.
        {
            var (_, pull) = Fresh(100);
            pull.AdvanceFrame(7, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            pull.Authorize(DutyCapability.Rotation, "act", 112, out _);
            var m = pull.BeginMechanic("owner-A", "mech-alpha", 113, out _)!;
            var move = m.OpenStep(DutyCapability.Movement, "path", 120, 400, out _)!;
            check(m.Validate(move, 120) && m.StepRevision == 1, "movement revision one valid before replacement");
            var act = m.OpenStep(DutyCapability.Rotation, "cast", 130, 300, out var ok2)!;
            check(ok2 == DutyStepError.None && m.StepRevision == 2 && m.ActiveStepCapability == DutyCapability.Rotation && act.StepRevision == 2,
                "opening a new capability starts a new step revision");
            check(!m.Validate(move, 130) && m.Validate(act, 130), "old revision lease is rejected once a new revision opens");
            check(m.OpenStep(DutyCapability.Target, "not authorized", 140, 200, out var notAuth) == null && notAuth == DutyStepError.NotAuthorized &&
                  m.StepRevision == 2 && m.Validate(act, 140),
                "rejected new revision does not revoke the current valid revision");
            check(m.OpenStep(DutyCapability.Facing, "not at pull", 140, 200, out var notPull) == null && notPull == DutyStepError.NotAuthorized,
                "outer-allowed but pull-unauthorized capability cannot open a step");
            var move2 = m.OpenStep(DutyCapability.Movement, "path-again", 145, 500, out var ok3)!;
            check(ok3 == DutyStepError.None && move2.StepRevision == 3 && !m.Validate(act, 145) && m.Validate(move2, 145),
                "switching back to movement is revision three and revokes the rotation revision");
            check(!m.Validate(move, 145) && !m.Validate(act, 145), "all older leases remain revoked after later revisions");
        }

        // Non-movement permits stay on one decision frame; movement paths survive frame advance without changing codes.
        {
            var (_, pull) = Fresh(100);
            pull.AdvanceFrame(10, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            pull.Authorize(DutyCapability.Rotation, "act", 112, out _);
            var pathMech = pull.BeginMechanic("owner-A", "path-mech", 113, out _)!;
            var actionMech = pull.BeginMechanic("owner-A", "action-mech", 114, out _)!;
            var path = pathMech.OpenStep(DutyCapability.Movement, "walk", 120, 500, out _)!;
            var action = actionMech.OpenStep(DutyCapability.Rotation, "cast", 120, 500, out _)!;
            check(pathMech.Validate(path, 130) && actionMech.Validate(action, 130), "movement and action leases valid on their decision frame");
            check(pull.AdvanceFrame(11, 150, out _) && pathMech.Validate(path, 150) && pathMech.Validate(path, 499),
                "movement path remains valid across later frames until its window expires");
            check(!actionMech.Validate(action, 150), "non-movement permit invalid after decision frame advances");
            check(actionMech.Renew(action, 150, 600, out var expiredFrame) == null && expiredFrame == DutyStepError.DecisionFrameExpired,
                "non-movement permit cannot be renewed on a later decision frame");
            check(actionMech.Validate(action, 150) == false && actionMech.ActiveStepFrame == 10 && actionMech.StepRevision == 1,
                "failed action renewal neither revives nor mutates the step");
            check(pull.AdvanceFrame(12, 500, out _) && !pathMech.Validate(path, 500), "movement path expires at its exact expiry even after later frame");

            var (_, pull2) = Fresh(100);
            pull2.AdvanceFrame(20, 110, out _);
            pull2.Authorize(DutyCapability.Rotation, "act", 111, out _);
            var m2 = pull2.BeginMechanic("owner-A", "action-mech", 112, out _)!;
            var first = m2.OpenStep(DutyCapability.Rotation, "cast", 120, 300, out _)!;
            check(pull2.AdvanceFrame(20, 140, out _), "same-frame tick remains allowed");
            var sameFrame = m2.Renew(first, 140, 450, out var rf)!;
            check(rf == DutyStepError.None && sameFrame.StepRevision == 1 && sameFrame.MechanicInstanceId == first.MechanicInstanceId &&
                  sameFrame.Frame == 20 && sameFrame.IssuedAtMs == 140 && sameFrame.ValidUntilMs == 450,
                "non-movement permit may renew on the same decision frame keeping step identity and frame");
            check(!m2.Validate(first, 140) && m2.Validate(sameFrame, 140) && m2.Validate(sameFrame, 449),
                "renewed same-frame permit supersedes the prior issuance and remains valid until new expiry");
        }

        // Movement renewal keeps mechanic instance and step revision, advances frame, and supersedes older issuance.
        {
            var (_, pull) = Fresh(100);
            pull.AdvanceFrame(10, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            var m = pull.BeginMechanic("owner-A", "path-mech", 112, out _)!;
            var first = m.OpenStep(DutyCapability.Movement, "walk", 150, 300, out _)!;
            check(pull.AdvanceFrame(11, 200, out _), "next frame advances before path renewal");
            check(m.Renew(first, 200, 299, out var shrink) == null && shrink == DutyStepError.InvalidValidity, "renewal cannot shorten remaining validity");
            check(m.Renew(first, 200, 300, out var sameEnd) == null && sameEnd == DutyStepError.InvalidValidity, "renewal must extend beyond prior expiry");
            check(m.Renew(first, 200, 5201, out var wide) == null && wide == DutyStepError.InvalidValidity, "renewal window cannot exceed 5000ms from now");
            var maxOk = m.Renew(first, 200, 5200, out var maxErr);
            check(maxOk != null && maxErr == DutyStepError.None, "renewal window of exactly 5000ms is accepted");
            check(m.Renew(maxOk, 199, 600, out var back) == null && back == DutyStepError.ClockRegressed, "renewal with a clock earlier than current issuance is rejected");
            check(m.Renew(null, 200, 500, out var nil) == null && nil == DutyStepError.StaleLease, "null permit cannot be renewed");
            check(pull.AdvanceFrame(11, 210, out _), "same frame tick advances clock for next renewal");
            check(m.Renew(first, 210, 400, out var replayOld) == null && replayOld == DutyStepError.StaleLease, "already superseded issuance cannot be renewed again");
            check(m.StepRevision == 1 && m.ActiveStepCapability == DutyCapability.Movement, "failed renewals do not change step revision or capability");

            var (_, pullA) = Fresh(100);
            pullA.AdvanceFrame(10, 110, out _);
            pullA.Authorize(DutyCapability.Movement, "move", 111, out _);
            var ma = pullA.BeginMechanic("owner-A", "path-mech", 112, out _)!;
            var l1 = ma.OpenStep(DutyCapability.Movement, "walk", 150, 400, out _)!;
            pullA.AdvanceFrame(11, 200, out _);
            var l2 = ma.Renew(l1, 200, 600, out var r2)!;
            check(r2 == DutyStepError.None && l2.Owner == l1.Owner && l2.DutyEpoch == l1.DutyEpoch && l2.PullEpoch == l1.PullEpoch &&
                  l2.MechanicInstanceId == l1.MechanicInstanceId && l2.StepRevision == l1.StepRevision && l2.Capability == l1.Capability && l2.Purpose == l1.Purpose,
                "movement renewal retains owner, duty/pull generations, mechanic instance, step revision, capability and purpose");
            check(l2.Frame == 11 && l2.IssuedAtMs == 200 && l2.ValidUntilMs == 600 && l2.AuthorizationEpoch == l1.AuthorizationEpoch,
                "movement renewal advances frame and window while retaining authorization generation");
            check(!ma.Validate(l1, 200) && ma.Validate(l2, 200) && ma.Validate(l2, 599) && !ma.Validate(l2, 600),
                "renewal replaces old issuance and enforces new half-open window");
            pullA.AdvanceFrame(12, 300, out _);
            var l3 = ma.Renew(l2, 300, 800, out var r3)!;
            check(r3 == DutyStepError.None && l3.MechanicInstanceId == l1.MechanicInstanceId && l3.StepRevision == 1 && l3.AuthorizationEpoch == l1.AuthorizationEpoch &&
                  !ma.Validate(l2, 300) && ma.Validate(l3, 300),
                "second cross-frame renewal keeps same step identity and revokes only prior issuance");
            check(ma.Renew(l1, 300, 900, out var oldChain) == null && oldChain == DutyStepError.StaleLease,
                "older issuance from same revision cannot fork a second live window");
            check(pullA.AdvanceFrame(13, 800, out _) && ma.Renew(l3, 800, 1200, out var expired) == null && expired == DutyStepError.InvalidValidity && !ma.Validate(l3, 800),
                "expired path permit cannot be renewed or revived on a later frame");
        }

        // Changing pull authorization invalidates the underlying lease immediately; renewal only works for still-authorized capabilities.
        {
            var (_, pull) = Fresh(100);
            pull.AdvanceFrame(10, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            var m = pull.BeginMechanic("owner-A", "path-mech", 112, out _)!;
            var lease = m.OpenStep(DutyCapability.Movement, "walk", 150, 500, out _)!;
            check(m.Validate(lease, 160), "movement step valid before authorization set changes");
            check(pull.Authorize(DutyCapability.Rotation, "add rotation", 170, out _) && pull.AuthorizationEpoch == lease.AuthorizationEpoch + 1,
                "adding another capability increments authorization generation");
            check(!m.Validate(lease, 170), "old step lease invalid immediately after authorization generation changes");
            var renewed = m.Renew(lease, 180, 600, out var reacquired);
            check(reacquired == DutyStepError.None && renewed != null && renewed.StepRevision == lease.StepRevision && renewed.MechanicInstanceId == lease.MechanicInstanceId &&
                  renewed.AuthorizationEpoch == pull.AuthorizationEpoch && m.Validate(renewed, 180),
                "still-authorized movement step may reacquire under new authorization generation without changing step identity");
            check(pull.Revoke(DutyCapability.Movement, "stop movement", 200, out _) && !m.Validate(renewed, 200),
                "revoking movement invalidates the current step permit");
            check(m.Renew(renewed, 210, 700, out var denied) == null && denied == DutyStepError.NotAuthorized && !m.Validate(renewed, 210),
                "revoked capability cannot be renewed");
        }

        // Closing one mechanic is narrow and terminal; sibling mechanics and the pull remain alive.
        {
            var (_, pull) = Fresh(100);
            pull.AdvanceFrame(10, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            var m = pull.BeginMechanic("owner-A", "mech-alpha", 112, out _)!;
            var sibling = pull.BeginMechanic("owner-B", "mech-beta", 113, out _)!;
            var lease = m.OpenStep(DutyCapability.Movement, "walk", 120, 500, out _)!;
            var siblingLease = sibling.OpenStep(DutyCapability.Movement, "other walk", 120, 500, out _)!;
            check(m.Close(" ", 130, out var badReason) == false && badReason == DutyStepError.InvalidPurpose && !m.IsClosed && m.Validate(lease, 130),
                "closing with blank reason is rejected without closing");
            check(m.Close("phase ended", 119, out var back) == false && back == DutyStepError.ClockRegressed && !m.IsClosed,
                "closing with regressed clock is rejected");
            check(m.Close("phase ended", 140, out var closed) && closed == DutyStepError.None && m.IsClosed && m.CloseReason == "phase ended" && m.ClosedAtMs == 140,
                "closing an open mechanic records reason and time");
            check(m.StepRevision == 2 && m.ActiveStepCapability == DutyCapability.None && m.ActiveStepPurpose == null && m.ActiveStepFrame == null,
                "closing advances revision and clears active step descriptors");
            check(!m.Validate(lease, 140) && m.OpenStep(DutyCapability.Movement, "late", 150, 400, out var closedOpen) == null && closedOpen == DutyStepError.MechanicClosed,
                "closed mechanic rejects old permits and new steps");
            check(m.Renew(lease, 150, 400, out var closedRenew) == null && closedRenew == DutyStepError.MechanicClosed, "closed mechanic rejects renewal");
            check(!m.Close("again", 150, out var again) && again == DutyStepError.AlreadyClosed, "closing closed mechanic reports AlreadyClosed");
            check(!sibling.IsClosed && sibling.Validate(siblingLease, 150) && pull.OpenMechanicCount == 1, "closing one mechanic leaves sibling and pull intact");
        }

        // Finish, retry, defeat and final End recursively revoke step permits; retries get fresh mechanic instances.
        {
            var (session, pull) = Fresh(100);
            pull.AdvanceFrame(10, 110, out _);
            pull.Authorize(DutyCapability.Movement, "move", 111, out _);
            var m = pull.BeginMechanic("owner-A", "mech-alpha", 112, out _)!;
            var lease = m.OpenStep(DutyCapability.Movement, "walk", 150, 500, out _)!;
            check(session.FinishPull(false, "wipe", 200, out var fin) && fin == DutySessionError.None,
                "finishing an undefeated pull is accepted as retry");
            check(m.IsClosed && m.CloseReason == "wipe" && m.ClosedAtMs == 200 && pull.IsTerminal && !m.Validate(lease, 200) && !session.Validate(lease.Underlying, 200),
                "pulling the plug on one pull closes all mechanics and invalidates their steps");
            check(session.RetryCount == 1 && session.DefeatedCount == 0 && session.RouteIndex == 0 && session.ExpectedEncounterKey == "Boss-A",
                "failed pull counts a retry without advancing the route");
            check(m.Close("late", 210, out var lateClose) == false && lateClose == DutyStepError.AlreadyClosed && m.Renew(lease, 210, 600, out var lateRenew) == null && lateRenew == DutyStepError.MechanicClosed,
                "mechanic closed by pull end cannot be closed or renewed later");
            check(pull.BeginMechanic("owner-A", "mech-late", 210, out var late) == null && late == DutyStepError.PullClosed && !pull.AdvanceFrame(11, 210, out var lateFrame) && lateFrame == DutyStepError.PullClosed,
                "finished pull rejects new mechanics and frame advance");
            var retry = session.BeginPull("Boss-A", 300, out var retryErr)!;
            check(retryErr == DutySessionError.None && retry.PullEpoch == pull.PullEpoch + 1 && retry.CurrentFrame == -1, "retry of same boss opens a fresh pull with a new epoch");
            check(retry.Authorize(DutyCapability.Movement, "retry move", 301, out _), "retry pull must be authorized again");
            retry.AdvanceFrame(1, 302, out _);
            var m2 = retry.BeginMechanic("owner-A", "mech-alpha", 303, out _)!;
            check(m2.MechanicInstanceId > m.MechanicInstanceId && m2.PullEpoch == retry.PullEpoch && m2.StepRevision == 0,
                "retry mechanic gets a fresh instance id and starts at revision zero");
            var lease2 = m2.OpenStep(DutyCapability.Movement, "retry walk", 310, 600, out _)!;
            check(m2.Validate(lease2, 310) && !m2.Validate(lease, 310) && !m.Validate(lease2, 310), "new pull permit is not interchangeable with old pull permit");
            check(session.FinishPull(true, "defeated", 400, out _) && session.DefeatedCount == 1 && session.RouteIndex == 1 && session.ExpectedEncounterKey == "Boss-B",
                "explicit defeated report advances to the next expected boss");
            check(m2.IsClosed && !m2.Validate(lease2, 400), "defeat closes the second mechanic and revokes its lease");
            check(session.BeginPull("Boss-A", 410, out var wrong) == null && wrong == DutySessionError.UnexpectedEncounter && session.PullsStarted == 2,
                "rejected unexpected boss does not open a pull or consume route");
            var finalPull = session.BeginPull("Boss-B", 420, out var lastErr)!;
            check(lastErr == DutySessionError.None && session.PullsStarted == 3, "second expected boss opens third pull");
            finalPull.AdvanceFrame(1, 430, out _);
            finalPull.Authorize(DutyCapability.Rotation, "last act", 431, out _);
            var lastMech = finalPull.BeginMechanic("owner-A", "last-mech", 432, out _)!;
            var lastLease = lastMech.OpenStep(DutyCapability.Rotation, "cast", 440, 600, out _)!;
            check(lastMech.Validate(lastLease, 440), "last boss step is valid before unified stop");
            check(session.End("manual unified stop", 450, out var endErr) && endErr == DutySessionError.None && !session.IsActive,
                "unified stop permanently ends the duty");
            check(lastMech.IsClosed && lastLease.Source.IsClosed, "unified stop closes the mechanic and its lease source");
            check(finalPull.AuthorizationEpoch == lastLease.AuthorizationEpoch + 1, "unified stop advances the authorization generation beyond the captured lease generation");
            check(!lastMech.Validate(lastLease, 450) && !lastMech.Validate(lastLease, 451) && finalPull.IsTerminal, "unified stop invalidates leases and marks the pull terminal");
            check(lastMech.OpenStep(DutyCapability.Rotation, "late", 460, 500, out var endOpen) == null && endOpen == DutyStepError.MechanicClosed,
                "mechanic from stopped session rejects new steps");
            check(!finalPull.AdvanceFrame(2, 460, out var endFrame) && endFrame == DutyStepError.PullClosed, "stopped pull rejects frame advance");
            check(session.End("second stop", 460, out _) && session.PullsStarted == 3, "repeated unified stop is idempotent");
            check(lastMech.Renew(lastLease, 460, 900, out var endRenew) == null && endRenew == DutyStepError.MechanicClosed, "stopped mechanic rejects renewal");
        }
    }
}
