using DeepReadDuo.Core;

public static class P0SubmissionTests
{
    private const DutyCapability All = DutyCapability.Movement | DutyCapability.Rotation | DutyCapability.Target |
                                       DutyCapability.Facing | DutyCapability.Support | DutyCapability.Interaction;

    private static DutySessionBinding Bind() =>
        new("submission-instance", "synthetic-duty", 101, 202, DuoSlot.One, "loadout-v1", "0.32.0-test",
            new[] { "Boss-A", "Boss-B" }, All);

    private static (DutySessionCore Session, PullContext Pull, MechanicContext Mechanic) Fresh(long now = 100)
    {
        var session = DutySessionCore.TryOpen(Bind(), now, out _)!;
        var pull = session.BeginPull("Boss-A", now + 1, out _)!;
        pull.AdvanceFrame(1, now + 2, out _);
        foreach (var capability in new[] { DutyCapability.Movement, DutyCapability.Rotation, DutyCapability.Target,
                     DutyCapability.Facing, DutyCapability.Support, DutyCapability.Interaction })
            pull.Authorize(capability, "p0 submission tests", now + 3, out _);
        var mechanic = pull.BeginMechanic("owner-A", "submission-mech", now + 4, out _)!;
        return (session, pull, mechanic);
    }

    public static void Run(Action<bool, string> check)
    {
        Console.WriteLine("\n== P0 DutySubmissions: concrete ticket lifecycle, async revalidation and renew-only movement paths ==");

        // Every concrete intent kind maps to its authorized capability and can complete synchronously.
        {
            var cases = new (SubmissionIntent Intent, DutyCapability Capability)[]
            {
                (new MovePathIntent(new Planar(1.5f, -2.5f), "path-A"), DutyCapability.Movement),
                (new ActionIntent(1234, 98765), DutyCapability.Rotation),
                (new ActionIntent(4321, 101), DutyCapability.Support),
                (new FacingIntent(-0.25, 0.5), DutyCapability.Facing),
                (new TargetIntent(5555), DutyCapability.Target),
                (new VoteIntent("option-A"), DutyCapability.Interaction),
                (new InteractionIntent("lever-A", 7777), DutyCapability.Interaction),
            };
            foreach (var (intent, capability) in cases)
            {
                var (_, _, m) = Fresh();
                var ledger = new DutySubmissionLedger();
                var lease = m.OpenStep(capability, "concrete " + intent.Kind, 120, 1000, out var open)!;
                var ticket = ledger.TryIssue(lease, intent, 130, out var issue);
                check(open == DutyStepError.None && issue == SubmissionError.None && ticket != null && ticket.Kind == intent.Kind &&
                      ticket.Capability == capability && ticket.Intent == intent && ticket.StepLease == lease,
                    intent.Kind + " issues only against its mapped capability with the exact payload and lease snapshot");
                check(ticket != null && ticket.SubmissionId > 0 && ticket.PlanId > 0 && ticket.RenewalOfSubmissionId == 0 &&
                      ticket.Owner == "owner-A" && ticket.MechanicInstanceId == m.MechanicInstanceId &&
                      ticket.StepRevision == lease.StepRevision && ticket.Frame == lease.Frame && ticket.IssuedAtMs == 130 &&
                      ticket.ValidUntilMs == (intent.Kind == SubmissionKind.MovePath ? 1000 : 630),
                    intent.Kind + " ticket binds identity/generations and its bounded validity window");
                check(ledger.TryInspect(ticket, 130, out var pending) && pending != null && pending.Status == SubmissionStatus.Pending &&
                      pending.Reason == SubmissionError.None && pending.Intent == intent && ledger.ActiveCount == 1,
                    intent.Kind + " begins pending, inspectable and counted once");
                check(ledger.TryAccept(ticket, 131, out var accept) && accept == SubmissionError.None &&
                      ledger.TryInspect(ticket, 131, out var accepted) && accepted!.Status == SubmissionStatus.Accepted,
                    intent.Kind + " accepts an issued ticket at the executor boundary");
                check(ledger.TryConsume(ticket, intent, 132, out var consume) && consume == SubmissionError.None,
                    intent.Kind + " consumes exactly the identical payload once");
                check(ledger.TryInspect(ticket, 132, out var consumed) && consumed!.Status == SubmissionStatus.Consumed &&
                      consumed.Reason == SubmissionError.None && ledger.ActiveCount == 0,
                    intent.Kind + " finishes consumed with no active count");
                check(!ledger.TryConsume(ticket, intent, 133, out var twice) && twice == SubmissionError.AlreadyConsumed,
                    intent.Kind + " rejects a second final submission");
            }
        }

        // Malformed payloads, impossible identifiers and non-finite geometry are rejected before issuing.
        {
            var (_, pull, _) = Fresh();
            var ledger = new DutySubmissionLedger();
            var moveMech = pull.BeginMechanic("owner-A", "geometry-move", 105, out _)!;
            var rotMech = pull.BeginMechanic("owner-A", "geometry-rotation", 106, out _)!;
            var faceMech = pull.BeginMechanic("owner-A", "geometry-facing", 107, out _)!;
            var targetMech = pull.BeginMechanic("owner-A", "geometry-target", 108, out _)!;
            var interactionMech = pull.BeginMechanic("owner-A", "geometry-interaction", 109, out _)!;
            var movement = moveMech.OpenStep(DutyCapability.Movement, "geometry", 120, 1000, out _)!;
            var rotation = rotMech.OpenStep(DutyCapability.Rotation, "action", 121, 1000, out _)!;
            var facing = faceMech.OpenStep(DutyCapability.Facing, "facing", 122, 1000, out _)!;
            var target = targetMech.OpenStep(DutyCapability.Target, "target", 123, 1000, out _)!;
            var interaction = interactionMech.OpenStep(DutyCapability.Interaction, "interaction", 124, 1000, out _)!;
            var path = new Planar(1, 2);
            void Reject(DutyStepLease lease, SubmissionIntent? intent, SubmissionError expected, string label)
            {
                var ticket = ledger.TryIssue(lease, intent, 140, out var error);
                check(ticket == null && error == expected && ledger.ActiveCount == 0, label + " -> " + expected + " with no ticket");
            }
            Reject(rotation, null, SubmissionError.InvalidIntent, "null payload");
            Reject(movement, new MovePathIntent(path, ""), SubmissionError.InvalidText, "empty plan key");
            Reject(movement, new MovePathIntent(path, " \t "), SubmissionError.InvalidText, "whitespace plan key");
            Reject(movement, new MovePathIntent(path, new string('k', 97)), SubmissionError.InvalidText, "overlong plan key");
            Reject(movement, new MovePathIntent(path, "path\nA"), SubmissionError.InvalidText, "control character in plan key");
            Reject(movement, new MovePathIntent(new Planar(float.NaN, 1), "path"), SubmissionError.InvalidDestination, "NaN path destination");
            Reject(movement, new MovePathIntent(new Planar(1, float.PositiveInfinity), "path"), SubmissionError.InvalidDestination, "infinite path destination");
            Reject(movement, new MovePathIntent(new Planar(float.NegativeInfinity, 1), "path"), SubmissionError.InvalidDestination, "negative infinite path destination");
            Reject(rotation, new ActionIntent(0, 99), SubmissionError.InvalidIdentifier, "zero action id");
            Reject(rotation, new ActionIntent(100, 0), SubmissionError.InvalidDestination, "zero action target");
            Reject(facing, new FacingIntent(0, 0), SubmissionError.InvalidDestination, "zero facing direction");
            Reject(facing, new FacingIntent(double.NaN, 1), SubmissionError.InvalidDestination, "NaN facing x");
            Reject(facing, new FacingIntent(1, double.PositiveInfinity), SubmissionError.InvalidDestination, "infinite facing z");
            Reject(facing, new FacingIntent(double.MaxValue, double.MaxValue), SubmissionError.InvalidDestination, "overflowing facing magnitude");
            Reject(target, new TargetIntent(0), SubmissionError.InvalidIdentifier, "zero target object id");
            Reject(interaction, new VoteIntent(""), SubmissionError.InvalidText, "empty vote choice");
            Reject(interaction, new VoteIntent("   "), SubmissionError.InvalidText, "whitespace vote choice");
            Reject(interaction, new VoteIntent(new string('v', 97)), SubmissionError.InvalidText, "overlong vote choice");
            Reject(interaction, new VoteIntent("choice\u0001A"), SubmissionError.InvalidText, "control character in vote choice");
            Reject(interaction, new InteractionIntent("", 42), SubmissionError.InvalidText, "empty interaction key");
            Reject(interaction, new InteractionIntent("lever-A", 0), SubmissionError.InvalidIdentifier, "zero interaction object id");
            var valid = ledger.TryIssue(movement, new MovePathIntent(new Planar(0, 0), "origin-path"), 140, out var validError);
            check(valid != null && validError == SubmissionError.None, "zero planar destination is still a valid move path");
        }

        // A ticket never revives a stale, expired, unissued or closed lease, and never crosses capability boundaries.
        {
            var (session, pull, moveMech) = Fresh();
            var targetMech = pull.BeginMechanic("owner-A", "cap-target", 105, out _)!;
            var rotationMech = pull.BeginMechanic("owner-A", "cap-rotation", 106, out _)!;
            var staleRotation = rotationMech.OpenStep(DutyCapability.Rotation, "cast-old", 107, 1000, out _)!;
            var ledger = new DutySubmissionLedger();
            var movement = moveMech.OpenStep(DutyCapability.Movement, "move", 120, 1000, out _)!;
            var rotation = rotationMech.OpenStep(DutyCapability.Rotation, "cast", 121, 1000, out _)!;
            var target = targetMech.OpenStep(DutyCapability.Target, "target", 122, 1000, out _)!;
            var action = new ActionIntent(100, 55);
            var pathIntent = new MovePathIntent(new Planar(3, 4), "path-cap");
            var missing = ledger.TryIssue(null, action, 130, out var missingErr);
            check(missing == null && missingErr == SubmissionError.MissingLease, "null lease is rejected as MissingLease");
            var early = ledger.TryIssue(target, new TargetIntent(9), 121, out var earlyErr);
            check(early == null && earlyErr == SubmissionError.ClockRegressed, "issue before the lease was granted is rejected");
            var late = ledger.TryIssue(target, new TargetIntent(9), 1000, out var lateErr);
            check(late == null && lateErr == SubmissionError.Expired, "issue at the exact lease expiry is rejected");
            var stale = ledger.TryIssue(staleRotation, action, 140, out var staleErr);
            check(stale == null && staleErr == SubmissionError.StaleLease, "superseded rotation lease cannot issue after a newer revision");
            var wrongMove = ledger.TryIssue(rotation, pathIntent, 140, out var wrongMoveErr);
            check(wrongMove == null && wrongMoveErr == SubmissionError.CapabilityMismatch, "rotation lease cannot authorize a move path");
            var wrongAct = ledger.TryIssue(target, action, 140, out var wrongActErr);
            check(wrongAct == null && wrongActErr == SubmissionError.CapabilityMismatch, "target lease cannot authorize an action");
            var wrongTarget = ledger.TryIssue(movement, new TargetIntent(55), 140, out var wrongTargetErr);
            check(wrongTarget == null && wrongTargetErr == SubmissionError.CapabilityMismatch, "movement lease cannot authorize a target change");
            var wrongFace = ledger.TryIssue(movement, new FacingIntent(1, 0), 140, out var wrongFaceErr);
            check(wrongFace == null && wrongFaceErr == SubmissionError.CapabilityMismatch, "movement lease cannot authorize facing");
            var wrongVote = ledger.TryIssue(movement, new VoteIntent("yes"), 140, out var wrongVoteErr);
            check(wrongVote == null && wrongVoteErr == SubmissionError.CapabilityMismatch, "movement lease cannot authorize a vote");
            var goodPath = ledger.TryIssue(movement, pathIntent, 140, out var goodErr);
            check(goodPath != null && goodErr == SubmissionError.None, "current movement lease still issues its own path");
            check(session.End("synthetic stop", 150, out _) && moveMech.Renew(movement, 150, 1200, out _) == null,
                "ending the duty closes the mechanic and prevents any real successor lease");
            check(!ledger.TryAccept(goodPath, 150, out var stopped) && stopped == SubmissionError.StaleLease &&
                  ledger.TryInspect(goodPath, 150, out var stoppedReceipt) && stoppedReceipt!.Status == SubmissionStatus.Cancelled &&
                  stoppedReceipt.Reason == SubmissionError.StaleLease,
                "unified stop turns a pending ticket into a terminal stale-lease rejection");
        }

        // Clock regression is non-mutating; exact expiry and second consumption are terminal.
        {
            var (_, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var lease = m.OpenStep(DutyCapability.Rotation, "cast", 120, 1000, out _)!;
            var intent = new ActionIntent(200, 300);
            var ticket = ledger.TryIssue(lease, intent, 130, out _)!;
            check(!ledger.TryAccept(ticket, 129, out var regressed) && regressed == SubmissionError.ClockRegressed &&
                  ledger.TryInspect(ticket, 130, out var stillPending) && stillPending!.Status == SubmissionStatus.Pending,
                "accept with a regressed clock is rejected without cancelling the pending ticket");
            check(ledger.TryAccept(ticket, 130, out _), "same ticket accepts once the host clock reaches issue time again");
            check(!ledger.TryConsume(ticket, intent, 630, out var expired) && expired == SubmissionError.Expired,
                  "atomic ticket rejects final submission at its exact 500ms expiry");
            check(ledger.TryInspect(ticket, 630, out var expiredReceipt) && expiredReceipt!.Status == SubmissionStatus.Cancelled &&
                  expiredReceipt.Reason == SubmissionError.Expired && ledger.ActiveCount == 0,
                "expiry is persisted as cancelled/Expired and removes the ticket from active count");
            check(!ledger.TryConsume(ticket, intent, 631, out var afterExpiry) && afterExpiry == SubmissionError.Expired,
                  "a previously expired ticket still reports Expired on later submission attempts");
            var shorter = m.OpenStep(DutyCapability.Rotation, "short", 700, 900, out _)!;
            var second = ledger.TryIssue(shorter, new ActionIntent(201, 301), 700, out var secondErr);
            check(second != null && secondErr == SubmissionError.None && second!.ValidUntilMs == 900,
                "atomic ticket cannot outlive a lease that expires sooner than 500ms");
        }

        // Acceptance is mandatory; payload mismatch never consumes; executor failure is terminal.
        {
            var (_, _, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var lease = m.OpenStep(DutyCapability.Rotation, "cast", 120, 1000, out _)!;
            var intent = new ActionIntent(400, 500);
            var ticket = ledger.TryIssue(lease, intent, 130, out _)!;
            check(!ledger.TryConsume(ticket, intent, 131, out var unaccepted) && unaccepted == SubmissionError.InvalidState,
                "pending ticket cannot skip executor acceptance");
            check(ledger.TryAccept(ticket, 131, out _), "ticket accepts after a premature consume attempt was rejected");
            check(!ledger.TryConsume(ticket, new ActionIntent(400, 501), 132, out var mismatch) && mismatch == SubmissionError.IntentMismatch,
                "same action id against another target object is rejected as IntentMismatch");
            check(ledger.TryInspect(ticket, 132, out var stillAccepted) && stillAccepted!.Status == SubmissionStatus.Accepted,
                "payload mismatch leaves the accepted ticket unconsumed for a corrected exact retry");
            check(ledger.TryConsume(ticket, new ActionIntent(400, 500), 132, out var exact) && exact == SubmissionError.None,
                "value-equal reconstructed payload consumes the accepted ticket");

            var failing = ledger.TryIssue(lease, intent, 140, out _)!;
            check(!ledger.TryRecordResult(failing, true, 141, out var tooEarly) && tooEarly == SubmissionError.InvalidState,
                "executor result before acceptance is rejected");
            check(ledger.TryAccept(failing, 141, out _) &&
                  !ledger.TryRecordResult(failing, false, 142, out var rejected) && rejected == SubmissionError.RejectedByExecutor,
                "executor-reported failure is recorded as a rejection");
            check(ledger.TryInspect(failing, 142, out var failedReceipt) && failedReceipt!.Status == SubmissionStatus.Rejected &&
                  failedReceipt.Reason == SubmissionError.RejectedByExecutor,
                "failed async operation leaves a rejected receipt");
            check(!ledger.TryConsume(failing, intent, 143, out var afterReject) && afterReject == SubmissionError.RejectedByExecutor &&
                  !ledger.TryRecordResult(failing, true, 143, out var resurrect) && resurrect == SubmissionError.RejectedByExecutor,
                "a rejected ticket cannot later submit or turn into success");
        }

        // Async path: accepted -> result recorded -> Ready -> final revalidation consumes once.
        {
            var (_, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var lease = m.OpenStep(DutyCapability.Rotation, "cast", 120, 1000, out _)!;
            var intent = new ActionIntent(700, 800);
            var ticket = ledger.TryIssue(lease, intent, 130, out _)!;
            check(ledger.TryAccept(ticket, 131, out _) && ledger.TryRecordResult(ticket, true, 200, out var recorded) && recorded == SubmissionError.None &&
                  ledger.TryInspect(ticket, 200, out var ready) && ready!.Status == SubmissionStatus.Ready,
                "successful async result moves an accepted ticket to Ready");
            check(!ledger.TryRecordResult(ticket, true, 201, out var twice) && twice == SubmissionError.InvalidState,
                "a second async result is rejected without changing Ready");
            check(pull.AdvanceFrame(2, 210, out _) && ledger.TryInspect(ticket, 210, out var staleRead) &&
                  staleRead!.Status == SubmissionStatus.Cancelled && staleRead.Reason == SubmissionError.StaleLease,
                "Ready is only point-in-time: frame advance makes a non-movement receipt read cancelled/stale before submission");
            check(!ledger.TryConsume(ticket, intent, 210, out var staleConsume) && staleConsume == SubmissionError.StaleLease &&
                  ledger.TryInspect(ticket, 210, out var persisted) && persisted!.Status == SubmissionStatus.Cancelled,
                "final submission after frame advance is rejected and persisted as stale");
        }

        // Revocation or unified stop while async work is outstanding makes its late result unusable.
        {
            var (session, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var lease = m.OpenStep(DutyCapability.Rotation, "cast", 120, 1000, out _)!;
            var intent = new ActionIntent(900, 901);
            var ticket = ledger.TryIssue(lease, intent, 130, out _)!;
            check(ledger.TryAccept(ticket, 131, out _) && pull.Revoke(DutyCapability.Rotation, "player paused rotation", 140, out _),
                "rotation capability can be revoked while executor work is outstanding");
            check(!ledger.TryRecordResult(ticket, true, 150, out var lateResult) && lateResult == SubmissionError.StaleLease &&
                  ledger.TryInspect(ticket, 150, out var revoked) && revoked!.Status == SubmissionStatus.Cancelled && revoked.Reason == SubmissionError.StaleLease,
                "late successful result after revocation is rejected and cannot become Ready");
            check(!ledger.TryConsume(ticket, intent, 151, out var afterResult) && afterResult == SubmissionError.StaleLease,
                "cancelled ticket still cannot submit after the late result was refused");

            var (session2, _, m2) = Fresh(500);
            var ledger2 = new DutySubmissionLedger();
            var actionLease = m2.OpenStep(DutyCapability.Rotation, "cast", 520, 1500, out _)!;
            var actionTicket = ledger2.TryIssue(actionLease, intent, 530, out _)!;
            var acceptOk = ledger2.TryAccept(actionTicket, 531, out _);
            var readyOk = ledger2.TryRecordResult(actionTicket, true, 532, out _);
            check(acceptOk && readyOk && session2.End("duty stopped", 540, out _), "ticket reaches Ready before unified stop");
            check(!ledger2.TryConsume(actionTicket, intent, 541, out var stoppedConsume) && stoppedConsume == SubmissionError.StaleLease &&
                  ledger2.ActiveCount == 0,
                "old Ready action cannot submit after unified stop");
        }

        // Explicit host cancellation is permanent for every live state and leaves terminal records untouched.
        {
            var (_, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var ma = pull.BeginMechanic("owner-A", "cancel-a", 105, out _)!;
            var mb = pull.BeginMechanic("owner-A", "cancel-b", 106, out _)!;
            var mc = pull.BeginMechanic("owner-A", "cancel-c", 107, out _)!;
            var md = pull.BeginMechanic("owner-A", "cancel-d", 108, out _)!;
            var me = pull.BeginMechanic("owner-A", "cancel-e", 109, out _)!;
            var a = ledger.TryIssue(ma.OpenStep(DutyCapability.Rotation, "a", 120, 1000, out _)!, new ActionIntent(10, 20), 130, out _)!;
            var b = ledger.TryIssue(mb.OpenStep(DutyCapability.Facing, "b", 121, 1000, out _)!, new FacingIntent(1, 0), 131, out _)!;
            var c = ledger.TryIssue(mc.OpenStep(DutyCapability.Target, "c", 122, 1000, out _)!, new TargetIntent(30), 132, out _)!;
            var d = ledger.TryIssue(md.OpenStep(DutyCapability.Interaction, "d", 123, 1000, out _)!, new VoteIntent("choice"), 133, out _)!;
            var e = ledger.TryIssue(me.OpenStep(DutyCapability.Rotation, "e", 124, 1000, out _)!, new ActionIntent(40, 50), 134, out _)!;
            check(ledger.TryAccept(a, 134, out _) && ledger.TryAccept(b, 134, out _) && ledger.TryRecordResult(b, true, 135, out _) &&
                  ledger.TryAccept(c, 135, out _) && ledger.TryConsume(c, new TargetIntent(30), 135, out _) && ledger.TryAccept(d, 136, out _) &&
                  !ledger.TryRecordResult(d, false, 136, out var rejectedD) && rejectedD == SubmissionError.RejectedByExecutor &&
                  ledger.TryAccept(e, 136, out _),
                "fixture has pending, accepted, ready, consumed and rejected tickets together");
            check(ledger.ActiveCount == 3 && ledger.CancelAll("explicit host pause") == 3 && ledger.CancelAll() == 0,
                "CancelAll cancels exactly pending/accepted/ready tickets and is idempotent");
            check(!ledger.TryAccept(a, 137, out var cancelA) && cancelA == SubmissionError.CancelledByHost &&
                  !ledger.TryConsume(a, new ActionIntent(10, 20), 137, out var cancelA2) && cancelA2 == SubmissionError.CancelledByHost,
                "cancelled pending ticket can neither accept nor submit");
            check(!ledger.TryRecordResult(b, true, 138, out var cancelB) && cancelB == SubmissionError.CancelledByHost &&
                  !ledger.TryConsume(b, new FacingIntent(1, 0), 138, out var cancelB2) && cancelB2 == SubmissionError.CancelledByHost,
                "cancelled Ready ticket rejects both new results and submission");
            check(!ledger.TryRecordResult(e, true, 138, out var cancelE) && cancelE == SubmissionError.CancelledByHost &&
                  !ledger.TryConsume(e, new ActionIntent(40, 50), 138, out var cancelE2) && cancelE2 == SubmissionError.CancelledByHost,
                "cancelled Accepted ticket rejects both late results and submission");
            check(ledger.TryInspect(c, 140, out var consumedReceipt) && consumedReceipt!.Status == SubmissionStatus.Consumed &&
                  ledger.TryInspect(d, 140, out var rejectedReceipt) && rejectedReceipt!.Status == SubmissionStatus.Rejected,
                "CancelAll does not rewrite already consumed or rejected records");
            check(!ledger.TryAccept(a, 140, out var again) && again == SubmissionError.CancelledByHost && ledger.ActiveCount == 0,
                "cancelled tickets never return to the active set");
        }

        // Movement may cross frames and renew only through a real successor lease for the same mechanic revision.
        {
            var (_, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var intent = new MovePathIntent(new Planar(10.25f, -4.5f), "walk-to-safe-spot");
            var lease = m.OpenStep(DutyCapability.Movement, "walk-to-safe-spot", 120, 1000, out _)!;
            var first = ledger.TryIssue(lease, intent, 130, out var firstErr)!;
            check(first != null && firstErr == SubmissionError.None && first.ValidUntilMs == 1000, "movement ticket uses the step lease deadline, not the 500ms atomic window");
            check(ledger.TryAccept(first, 135, out _), "movement ticket accepted before crossing frames");
            check(pull.AdvanceFrame(2, 200, out _) && m.Validate(lease, 200), "movement lease survives a frame advance");
            var renewedLease = m.Renew(lease, 200, 1500, out var renewErr);
            check(renewedLease != null && renewErr == DutyStepError.None && !m.Validate(lease, 200) && m.Validate(renewedLease!, 200),
                "host renews the movement lease and the original lease is superseded at source");
            var second = ledger.TryRenewPath(first, renewedLease, 200, out var renewPathErr);
            check(second != null && renewPathErr == SubmissionError.None && second.SubmissionId > first.SubmissionId &&
                  second.PlanId == first.PlanId && second.RenewalOfSubmissionId == first.SubmissionId && second.Intent == intent &&
                  second.StepLease == renewedLease && second.Frame == 2 && second.IssuedAtMs == 200 && second.ValidUntilMs == 1500,
                "renewed path ticket keeps stable PlanId and payload while binding new ticket id and successor lease");
            check(ledger.TryInspect(first, 200, out var priorReceipt) && priorReceipt!.Status == SubmissionStatus.Superseded &&
                  priorReceipt.Reason == SubmissionError.Superseded && ledger.ActiveCount == 1,
                "prior path ticket is superseded and only the successor counts as active");
            check(!ledger.TryRecordResult(first, true, 201, out var oldResult) && oldResult == SubmissionError.Superseded &&
                  !ledger.TryConsume(first, intent, 201, out var oldConsume) && oldConsume == SubmissionError.Superseded &&
                  ledger.TryRenewPath(first, renewedLease, 201, out var oldRenew) == null && oldRenew == SubmissionError.Superseded,
                "superseded path ticket cannot record, consume or renew again");
            check(ledger.TryAccept(second, 210, out _) && ledger.TryRecordResult(second, true, 220, out _), "successor path ticket completes async acceptance on its new binding");
            check(pull.AdvanceFrame(3, 400, out _) && m.Validate(renewedLease!, 400), "renewed path remains valid across yet another frame");
            var thirdLease = m.Renew(renewedLease, 400, 2000, out var thirdLeaseErr);
            var third = ledger.TryRenewPath(second, thirdLease, 400, out var thirdErr);
            check(thirdLease != null && thirdLeaseErr == DutyStepError.None && third != null && thirdErr == SubmissionError.None &&
                  third!.PlanId == first.PlanId && third.RenewalOfSubmissionId == second.SubmissionId && third.Frame == 3 && third.ValidUntilMs == 2000,
                "a second renewal chains ticket ids while retaining the single stable PlanId");
            check(!ledger.TryConsume(second, intent, 410, out var mid) && mid == SubmissionError.Superseded,
                "intermediate superseded ticket cannot submit the plan");
            check(ledger.TryAccept(third, 410, out _) && ledger.TryConsume(third, intent, 1999, out var moved) && moved == SubmissionError.None &&
                  ledger.ActiveCount == 0, "only the latest path ticket can consume once before its renewed deadline");

            var pendingLease = m.OpenStep(DutyCapability.Movement, "pending-walk", 2100, 3000, out _)!;
            var pending = ledger.TryIssue(pendingLease, intent, 2110, out _)!;
            check(pending != null && pending.PlanId != first.PlanId, "independent movement plan receives a distinct PlanId");
            check(pull.AdvanceFrame(4, 2200, out _), "frame advances before renewing an as-yet unaccepted pending path");
            var pendingRenewed = m.Renew(pendingLease, 2200, 3500, out _)!;
            var pendingNext = ledger.TryRenewPath(pending, pendingRenewed, 2200, out var pendingErr);
            check(pendingNext != null && pendingErr == SubmissionError.None && pendingNext.PlanId == pending.PlanId &&
                  ledger.TryAccept(pendingNext, 2210, out _), "pending movement ticket may be renewed and then accepted on its successor");
        }

        // Renewal rejects wrong kind, wrong mechanic/generation, non-extension and all terminal states.
        {
            var (session, pull, m) = Fresh();
            var ledger = new DutySubmissionLedger();
            var pathIntent = new MovePathIntent(new Planar(2, 3), "path-check");
            var pathLease = m.OpenStep(DutyCapability.Movement, "path-check", 120, 1000, out _)!;
            var pathTicket = ledger.TryIssue(pathLease, pathIntent, 130, out _)!;
            check(ledger.TryRenewPath(pathTicket, null, 140, out var missingRenew) == null && missingRenew == SubmissionError.MissingLease,
                "path renewal without a successor lease is rejected");
            check(ledger.TryRenewPath(pathTicket, pathLease, 140, out var sameLease) == null && sameLease == SubmissionError.RenewalNotExtended,
                "resubmitting the same lease is not an extension and does not supersede the ticket");
            var otherMechanic = pull.BeginMechanic("owner-A", "other-mech", 141, out _)!;
            var otherLease = otherMechanic.OpenStep(DutyCapability.Movement, "path-check", 142, 1800, out _)!;
            check(ledger.TryRenewPath(pathTicket, otherLease, 143, out var otherErr) == null && otherErr == SubmissionError.RenewalMismatch &&
                  ledger.TryInspect(pathTicket, 143, out var intact) && intact!.Status == SubmissionStatus.Pending,
                "movement lease from another mechanic instance cannot renew the plan");
            var otherSession = DutySessionCore.TryOpen(Bind(), 100, out _)!;
            var otherPull = otherSession.BeginPull("Boss-A", 101, out _)!;
            otherPull.AdvanceFrame(1, 102, out _);
            otherPull.Authorize(DutyCapability.Movement, "other", 103, out _);
            var foreignMechanic = otherPull.BeginMechanic("owner-A", "submission-mech", 104, out _)!;
            var foreignLease = foreignMechanic.OpenStep(DutyCapability.Movement, "path-check", 145, 1800, out _)!;
            check(ledger.TryRenewPath(pathTicket, foreignLease, 146, out var foreignErr) == null && foreignErr == SubmissionError.RenewalMismatch,
                "same-named mechanic on another pull/session cannot renew the plan");

            var turn = m.OpenStep(DutyCapability.Rotation, "turn", 147, 1800, out _)!;
            var actionTicket = ledger.TryIssue(turn, new ActionIntent(11, 22), 148, out _)!;
            check(ledger.TryRenewPath(actionTicket, pathLease, 149, out var wrongKind) == null && wrongKind == SubmissionError.RenewalNotAllowed,
                "non-movement ticket cannot use path renewal");
            check(ledger.TryAccept(actionTicket, 149, out _) && ledger.TryConsume(actionTicket, new ActionIntent(11, 22), 149, out _) &&
                  ledger.TryRenewPath(actionTicket, pathLease, 150, out var consumedRenew) == null && consumedRenew == SubmissionError.AlreadyConsumed,
                "consumed non-movement ticket reports AlreadyConsumed before any renewal check");
            // Opening the newer turn revision already invalidated the earlier path ticket at source.
            check(ledger.TryInspect(pathTicket, 150, out var stalePath) && stalePath!.Status == SubmissionStatus.Cancelled && stalePath.Reason == SubmissionError.StaleLease,
                "a newer step revision makes the still-pending path ticket read cancelled/stale");
            var freshMove = m.OpenStep(DutyCapability.Movement, "fresh-path", 160, 2000, out _)!;
            var freshTicket = ledger.TryIssue(freshMove, pathIntent, 161, out _)!;
            check(pull.AdvanceFrame(2, 170, out _), "pull advances while retaining the fresh movement ticket source lease");
            var freshTurn = m.Renew(freshMove, 170, 2200, out _);
            check(freshTurn != null && freshTicket != null, "movement renewal can extend the same revised step at source");
            var freshTurnWrongPurpose = m.OpenStep(DutyCapability.Movement, "different-purpose", 180, 2300, out _)!;
            check(ledger.TryRenewPath(freshTicket, freshTurnWrongPurpose, 181, out var revisionErr) == null && revisionErr == SubmissionError.RenewalMismatch,
                "new step revision with another purpose cannot renew the earlier ticket");
            check(ledger.TryRenewPath(null, freshTurn, 181, out var nullTicket) == null && nullTicket == SubmissionError.UnknownTicket &&
                  !ledger.TryAccept(new DutySubmissionLedger().TryIssue(freshTurnWrongPurpose, pathIntent, 181, out _), 181, out var foreignTicketErr) &&
                  foreignTicketErr == SubmissionError.UnknownTicket,
                "null or other-ledger tickets are unknown, not transferable authority");
            check(session.End("stop before renewal", 190, out _) &&
                  !ledger.TryAccept(freshTicket, 190, out var closed) && closed == SubmissionError.StaleLease,
                "ticket issued before unified stop rejects acceptance after the duty closes");
            var closedLedger = new DutySubmissionLedger();
            var (s2, pull3, m2) = Fresh(500);
            var l2 = m2.OpenStep(DutyCapability.Movement, "closed-path", 520, 1500, out _)!;
            var t2 = closedLedger.TryIssue(l2, pathIntent, 530, out _)!;
            check(pull3.AdvanceFrame(2, 540, out _), "pull advances before preparing a successor movement lease for the stop test");
            var renewedBeforeStop = m2.Renew(l2, 540, 1600, out _)!;
            check(s2.End("stop with prepared renewal", 550, out _) &&
                  closedLedger.TryRenewPath(t2, renewedBeforeStop, 551, out var stoppedRenew) == null && stoppedRenew == SubmissionError.StaleLease &&
                  closedLedger.TryInspect(t2, 551, out var stoppedReceipt) && stoppedReceipt!.Status == SubmissionStatus.Cancelled,
                "prepared successor lease cannot renew a path after unified stop and the ticket is cancelled");
        }
    }
}
