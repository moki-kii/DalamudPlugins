namespace DeepReadDuo.Core;

/// <summary>Concrete operation a host may ask an executor adapter to carry out for an open duty step.</summary>
public enum SubmissionKind
{
    MovePath,
    Action,
    Facing,
    Target,
    Vote,
    Interaction,
}

/// <summary>Value-only, immutable operation payload. No delegates, game objects or native handles.</summary>
public abstract record SubmissionIntent
{
    internal SubmissionIntent() { }
    public abstract SubmissionKind Kind { get; }
}

public sealed record MovePathIntent(Planar Destination, string PlanKey) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.MovePath;
}

public sealed record ActionIntent(uint ActionId, ulong TargetObjectId) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.Action;
}

public sealed record FacingIntent(double DirectionX, double DirectionZ) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.Facing;
}

public sealed record TargetIntent(ulong GameObjectId) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.Target;
}

public sealed record VoteIntent(string ChoiceKey) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.Vote;
}

public sealed record InteractionIntent(string InteractionKey, ulong GameObjectId) : SubmissionIntent
{
    public override SubmissionKind Kind => SubmissionKind.Interaction;
}

public enum SubmissionStatus
{
    Pending,
    Accepted,
    Ready,
    Consumed,
    Rejected,
    Cancelled,
    Superseded,
}

public enum SubmissionError
{
    None,
    MissingLease,
    UnknownTicket,
    InvalidIntent,
    InvalidDestination,
    InvalidIdentifier,
    InvalidText,
    CapabilityMismatch,
    ClockRegressed,
    Expired,
    StaleLease,
    InvalidState,
    AlreadyConsumed,
    Superseded,
    CancelledByHost,
    RejectedByExecutor,
    IntentMismatch,
    RenewalNotAllowed,
    RenewalMismatch,
    RenewalNotExtended,
}

/// <summary>Read-only evidence of one submission's effective state at a supplied clock value.</summary>
public sealed record SubmissionReceipt(
    long SubmissionId,
    long PlanId,
    long RenewalOfSubmissionId,
    SubmissionKind Kind,
    SubmissionIntent Intent,
    SubmissionStatus Status,
    SubmissionError Reason,
    long IssuedAtMs,
    long ValidUntilMs);

/// <summary>
/// Opaque process-issued submission ticket. The lease and every generation are snapshotted at issue.
/// Tickets are tied to this ledger instance by reference; cloning a receipt never creates authority.
/// </summary>
public sealed class SubmissionTicket
{
    internal SubmissionTicket(
        long submissionId, long planId, long renewalOfSubmissionId,
        SubmissionKind kind, SubmissionIntent intent, DutyStepLease stepLease,
        long issuedAtMs, long validUntilMs)
    {
        SubmissionId = submissionId;
        PlanId = planId;
        RenewalOfSubmissionId = renewalOfSubmissionId;
        Kind = kind;
        Intent = intent;
        StepLease = stepLease;
        Owner = stepLease.Owner;
        DutyInstanceId = stepLease.DutyInstanceId;
        LocalContentId = stepLease.LocalContentId;
        LocalSlot = stepLease.LocalSlot;
        DutyEpoch = stepLease.DutyEpoch;
        PullEpoch = stepLease.PullEpoch;
        AuthorizationEpoch = stepLease.AuthorizationEpoch;
        MechanicInstanceId = stepLease.MechanicInstanceId;
        MechanicKey = stepLease.MechanicKey;
        StepRevision = stepLease.StepRevision;
        Frame = stepLease.Frame;
        Capability = stepLease.Capability;
        Purpose = stepLease.Purpose;
        IssuedAtMs = issuedAtMs;
        ValidUntilMs = validUntilMs;
    }

    public long SubmissionId { get; }
    public long PlanId { get; }
    public long RenewalOfSubmissionId { get; }
    public SubmissionKind Kind { get; }
    public SubmissionIntent Intent { get; }
    public DutyStepLease StepLease { get; }
    public string Owner { get; }
    public string DutyInstanceId { get; }
    public ulong LocalContentId { get; }
    public DuoSlot LocalSlot { get; }
    public long DutyEpoch { get; }
    public long PullEpoch { get; }
    public long AuthorizationEpoch { get; }
    public long MechanicInstanceId { get; }
    public string MechanicKey { get; }
    public long StepRevision { get; }
    public long Frame { get; }
    public DutyCapability Capability { get; }
    public string Purpose { get; }
    public long IssuedAtMs { get; }
    public long ValidUntilMs { get; }
}

/// <summary>
/// In-memory P0 submission lifecycle: issue against a current step lease, accept, record an asynchronous
/// executor result, and consume exactly once at final submission. A movement path may be renewed across
/// frames only through a successor lease for the same mechanic and revision, retaining its stable PlanId.
/// This class records and checks intent only; it never moves, casts, faces, targets, votes or interacts.
/// Instances are single-threaded; ticket identifiers are process-wide monotonic.
/// </summary>
public sealed class DutySubmissionLedger
{
    public const int MaxAtomicWindowMs = 500;
    private const int MaxTokenLength = 128;
    private static long _nextSubmissionId;
    private static long _nextPlanId;

    private sealed class Entry
    {
        internal Entry(SubmissionTicket ticket) { Ticket = ticket; Status = SubmissionStatus.Pending; Reason = SubmissionError.None; }
        internal SubmissionTicket Ticket { get; }
        internal SubmissionStatus Status { get; set; }
        internal SubmissionError Reason { get; set; }
    }

    private readonly Dictionary<long, Entry> _entries = new();

    public int ActiveCount
    {
        get
        {
            var count = 0;
            foreach (var entry in _entries.Values)
                if (IsActive(entry.Status)) count++;
            return count;
        }
    }

    private static bool IsActive(SubmissionStatus status) =>
        status == SubmissionStatus.Pending || status == SubmissionStatus.Accepted || status == SubmissionStatus.Ready;

    private static long NextSubmissionId() => Interlocked.Increment(ref _nextSubmissionId);
    private static long NextPlanId() => Interlocked.Increment(ref _nextPlanId);

    private static bool ValidToken(string? value, int maxLength = MaxTokenLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength) return false;
        foreach (var ch in value) if (char.IsControl(ch)) return false;
        return true;
    }

    private static bool ValidateIntent(SubmissionIntent? intent, out SubmissionError error)
    {
        error = SubmissionError.None;
        switch (intent)
        {
            case MovePathIntent move:
                if (string.IsNullOrWhiteSpace(move.PlanKey) || move.PlanKey.Length > 96 || move.PlanKey.Any(char.IsControl) ||
                    !float.IsFinite(move.Destination.X) || !float.IsFinite(move.Destination.Z))
                {
                    error = string.IsNullOrWhiteSpace(move.PlanKey) || move.PlanKey.Length > 96 || move.PlanKey.Any(char.IsControl)
                        ? SubmissionError.InvalidText : SubmissionError.InvalidDestination;
                    return false;
                }
                return true;
            case ActionIntent action:
                if (action.ActionId == 0) { error = SubmissionError.InvalidIdentifier; return false; }
                if (action.TargetObjectId == 0) { error = SubmissionError.InvalidDestination; return false; }
                return true;
            case FacingIntent facing:
                if (!double.IsFinite(facing.DirectionX) || !double.IsFinite(facing.DirectionZ) ||
                    !double.IsFinite(facing.DirectionX * facing.DirectionX + facing.DirectionZ * facing.DirectionZ) ||
                    facing.DirectionX * facing.DirectionX + facing.DirectionZ * facing.DirectionZ <= 0)
                {
                    error = SubmissionError.InvalidDestination;
                    return false;
                }
                return true;
            case TargetIntent target:
                if (target.GameObjectId == 0) { error = SubmissionError.InvalidIdentifier; return false; }
                return true;
            case VoteIntent vote:
                if (!ValidToken(vote.ChoiceKey, 96)) { error = SubmissionError.InvalidText; return false; }
                return true;
            case InteractionIntent interaction:
                if (!ValidToken(interaction.InteractionKey, 96)) { error = SubmissionError.InvalidText; return false; }
                if (interaction.GameObjectId == 0) { error = SubmissionError.InvalidIdentifier; return false; }
                return true;
            default:
                error = SubmissionError.InvalidIntent;
                return false;
        }
    }

    private static bool CapabilityAllows(DutyCapability capability, SubmissionKind kind) => kind switch
    {
        SubmissionKind.MovePath => capability == DutyCapability.Movement,
        SubmissionKind.Action => capability == DutyCapability.Rotation || capability == DutyCapability.Support,
        SubmissionKind.Facing => capability == DutyCapability.Facing,
        SubmissionKind.Target => capability == DutyCapability.Target,
        SubmissionKind.Vote => capability == DutyCapability.Interaction,
        SubmissionKind.Interaction => capability == DutyCapability.Interaction,
        _ => false,
    };

    private static SubmissionError ValidateLeaseAtIssue(DutyStepLease? lease, long nowMs)
    {
        if (lease == null) return SubmissionError.MissingLease;
        if (nowMs < lease.IssuedAtMs) return SubmissionError.ClockRegressed;
        if (nowMs >= lease.ValidUntilMs) return SubmissionError.Expired;
        return lease.Source.Validate(lease, nowMs) ? SubmissionError.None : SubmissionError.StaleLease;
    }

    private static SubmissionError ValidateActive(SubmissionTicket ticket, long nowMs)
    {
        if (nowMs < ticket.IssuedAtMs) return SubmissionError.ClockRegressed;
        if (nowMs >= ticket.ValidUntilMs) return SubmissionError.Expired;
        return ticket.StepLease.Source.Validate(ticket.StepLease, nowMs) ? SubmissionError.None : SubmissionError.StaleLease;
    }

    private static SubmissionError StateError(Entry entry) => entry.Status switch
    {
        SubmissionStatus.Consumed => SubmissionError.AlreadyConsumed,
        SubmissionStatus.Superseded => SubmissionError.Superseded,
        SubmissionStatus.Rejected => SubmissionError.RejectedByExecutor,
        SubmissionStatus.Cancelled => entry.Reason == SubmissionError.None ? SubmissionError.CancelledByHost : entry.Reason,
        _ => SubmissionError.InvalidState,
    };

    private static void Cancel(Entry entry, SubmissionError reason)
    {
        if (!IsActive(entry.Status)) return;
        entry.Status = SubmissionStatus.Cancelled;
        entry.Reason = reason == SubmissionError.None ? SubmissionError.CancelledByHost : reason;
    }

    private bool TryOwn(SubmissionTicket? ticket, out Entry entry)
    {
        entry = null!;
        if (ticket == null || !_entries.TryGetValue(ticket.SubmissionId, out var found) || !ReferenceEquals(found.Ticket, ticket)) return false;
        entry = found;
        return true;
    }

    private static long AtomicDeadline(long nowMs) =>
        nowMs > long.MaxValue - MaxAtomicWindowMs ? long.MaxValue : nowMs + MaxAtomicWindowMs;

    /// <summary>Issue a pending ticket bound to the current step lease. Atomic operations expire within 500ms; movement paths use the lease deadline.</summary>
    public SubmissionTicket? TryIssue(DutyStepLease? lease, SubmissionIntent? intent, long nowMs, out SubmissionError error)
    {
        if (!ValidateIntent(intent, out error)) return null;
        var issueError = ValidateLeaseAtIssue(lease, nowMs);
        if (issueError != SubmissionError.None) { error = issueError; return null; }
        var leaf = lease!;
        if (!CapabilityAllows(leaf.Capability, intent!.Kind)) { error = SubmissionError.CapabilityMismatch; return null; }

        var submissionId = NextSubmissionId();
        var planId = intent.Kind == SubmissionKind.MovePath ? NextPlanId() : submissionId;
        var validUntilMs = intent.Kind == SubmissionKind.MovePath ? leaf.ValidUntilMs : Math.Min(leaf.ValidUntilMs, AtomicDeadline(nowMs));
        if (validUntilMs <= nowMs) { error = SubmissionError.Expired; return null; }
        var ticket = new SubmissionTicket(submissionId, planId, 0, intent.Kind, intent, leaf, nowMs, validUntilMs);
        _entries.Add(submissionId, new Entry(ticket));
        error = SubmissionError.None;
        return ticket;
    }

    /// <summary>Accept an issued ticket at the executor boundary; revalidates the original lease and clock.</summary>
    public bool TryAccept(SubmissionTicket? ticket, long nowMs, out SubmissionError error)
    {
        if (!TryOwn(ticket, out var entry)) { error = SubmissionError.UnknownTicket; return false; }
        if (entry.Status != SubmissionStatus.Pending) { error = StateError(entry); return false; }
        var invalid = ValidateActive(entry.Ticket, nowMs);
        if (invalid != SubmissionError.None)
        {
            if (invalid != SubmissionError.ClockRegressed) Cancel(entry, invalid);
            error = invalid;
            return false;
        }
        entry.Status = SubmissionStatus.Accepted;
        error = SubmissionError.None;
        return true;
    }

    /// <summary>Record an asynchronous executor result. Only an accepted, still-bound ticket can become Ready or Rejected.</summary>
    public bool TryRecordResult(SubmissionTicket? ticket, bool succeeded, long nowMs, out SubmissionError error)
    {
        if (!TryOwn(ticket, out var entry)) { error = SubmissionError.UnknownTicket; return false; }
        if (entry.Status != SubmissionStatus.Accepted) { error = StateError(entry); return false; }
        var invalid = ValidateActive(entry.Ticket, nowMs);
        if (invalid != SubmissionError.None)
        {
            if (invalid != SubmissionError.ClockRegressed) Cancel(entry, invalid);
            error = invalid;
            return false;
        }
        if (!succeeded)
        {
            entry.Status = SubmissionStatus.Rejected;
            entry.Reason = SubmissionError.RejectedByExecutor;
            error = SubmissionError.RejectedByExecutor;
            return false;
        }
        entry.Status = SubmissionStatus.Ready;
        error = SubmissionError.None;
        return true;
    }

    /// <summary>Final authorization check; consumes the ticket exactly once and only for the identical payload issued.</summary>
    public bool TryConsume(SubmissionTicket? ticket, SubmissionIntent? intent, long nowMs, out SubmissionError error)
    {
        if (!TryOwn(ticket, out var entry)) { error = SubmissionError.UnknownTicket; return false; }
        if (entry.Status != SubmissionStatus.Accepted && entry.Status != SubmissionStatus.Ready)
        {
            error = StateError(entry);
            return false;
        }
        if (intent == null || !Equals(entry.Ticket.Intent, intent)) { error = SubmissionError.IntentMismatch; return false; }
        var invalid = ValidateActive(entry.Ticket, nowMs);
        if (invalid != SubmissionError.None)
        {
            if (invalid != SubmissionError.ClockRegressed) Cancel(entry, invalid);
            error = invalid;
            return false;
        }
        entry.Status = SubmissionStatus.Consumed;
        entry.Reason = SubmissionError.None;
        error = SubmissionError.None;
        return true;
    }

    /// <summary>
    /// Renew only a still-live movement path ticket using a successor lease from MechanicContext.Renew for the same
    /// mechanic instance and step revision. The prior ticket becomes Superseded; PlanId is retained.
    /// </summary>
    public SubmissionTicket? TryRenewPath(SubmissionTicket? prior, DutyStepLease? renewed, long nowMs, out SubmissionError error)
    {
        error = SubmissionError.None;
        if (!TryOwn(prior, out var entry)) { error = SubmissionError.UnknownTicket; return null; }
        if (!IsActive(entry.Status)) { error = StateError(entry); return null; }
        if (prior!.Kind != SubmissionKind.MovePath) { error = SubmissionError.RenewalNotAllowed; return null; }
        if (renewed == null) { error = SubmissionError.MissingLease; return null; }
        if (renewed.Capability != DutyCapability.Movement) { error = SubmissionError.RenewalNotAllowed; return null; }
        if (nowMs < prior.IssuedAtMs) { error = SubmissionError.ClockRegressed; return null; }
        if (nowMs >= prior.ValidUntilMs)
        {
            Cancel(entry, SubmissionError.Expired);
            error = SubmissionError.Expired;
            return null;
        }

        var old = prior.StepLease;
        if (!ReferenceEquals(old.Source, renewed.Source) ||
            !string.Equals(old.Owner, renewed.Owner, StringComparison.Ordinal) ||
            !string.Equals(old.DutyInstanceId, renewed.DutyInstanceId, StringComparison.Ordinal) ||
            old.LocalContentId != renewed.LocalContentId || old.LocalSlot != renewed.LocalSlot ||
            old.DutyEpoch != renewed.DutyEpoch || old.PullEpoch != renewed.PullEpoch ||
            old.MechanicInstanceId != renewed.MechanicInstanceId ||
            !string.Equals(old.MechanicKey, renewed.MechanicKey, StringComparison.Ordinal) ||
            old.StepRevision != renewed.StepRevision ||
            !string.Equals(old.Purpose, renewed.Purpose, StringComparison.Ordinal) ||
            renewed.IssuedAtMs < old.IssuedAtMs)
        {
            error = SubmissionError.RenewalMismatch;
            return null;
        }
        if (renewed.ValidUntilMs <= old.ValidUntilMs) { error = SubmissionError.RenewalNotExtended; return null; }
        if (nowMs < renewed.IssuedAtMs) { error = SubmissionError.ClockRegressed; return null; }
        if (nowMs >= renewed.ValidUntilMs)
        {
            Cancel(entry, SubmissionError.Expired);
            error = SubmissionError.Expired;
            return null;
        }
        if (!renewed.Source.Validate(renewed, nowMs))
        {
            if (renewed.Source.IsClosed) Cancel(entry, SubmissionError.StaleLease);
            error = SubmissionError.StaleLease;
            return null;
        }

        var next = new SubmissionTicket(NextSubmissionId(), prior.PlanId, prior.SubmissionId, SubmissionKind.MovePath,
            prior.Intent, renewed, nowMs, renewed.ValidUntilMs);
        _entries.Add(next.SubmissionId, new Entry(next));
        entry.Status = SubmissionStatus.Superseded;
        entry.Reason = SubmissionError.Superseded;
        error = SubmissionError.None;
        return next;
    }

    /// <summary>Explicit host stop: every pending, accepted or ready ticket becomes permanently unusable.</summary>
    public int CancelAll(string reason = "host cancelled")
    {
        var count = 0;
        foreach (var entry in _entries.Values)
        {
            if (!IsActive(entry.Status)) continue;
            entry.Status = SubmissionStatus.Cancelled;
            entry.Reason = SubmissionError.CancelledByHost;
            count++;
        }
        return count;
    }

    /// <summary>
    /// Explicit time-driven cleanup: cancel active tickets whose source lease, authorization generation, step revision,
    /// decision frame, signature window or deadline is no longer valid at nowMs. Clock regression never mutates state.
    /// </summary>
    public int Sweep(long nowMs)
    {
        var count = 0;
        foreach (var entry in _entries.Values)
        {
            if (!IsActive(entry.Status)) continue;
            var invalid = ValidateActive(entry.Ticket, nowMs);
            if (invalid == SubmissionError.None || invalid == SubmissionError.ClockRegressed) continue;
            Cancel(entry, invalid);
            count++;
        }
        return count;
    }

    /// <summary>Inspect effective state without mutation. A ticket whose lease or clock is no longer valid reads as cancelled.</summary>
    public bool TryInspect(SubmissionTicket? ticket, long nowMs, out SubmissionReceipt? receipt)
    {
        receipt = null;
        if (!TryOwn(ticket, out var entry)) return false;
        var t = entry.Ticket;
        var status = entry.Status;
        var reason = entry.Reason;
        if (IsActive(status))
        {
            var invalid = ValidateActive(t, nowMs);
            if (invalid != SubmissionError.None) { status = SubmissionStatus.Cancelled; reason = invalid; }
        }
        receipt = new SubmissionReceipt(t.SubmissionId, t.PlanId, t.RenewalOfSubmissionId, t.Kind, t.Intent, status, reason, t.IssuedAtMs, t.ValidUntilMs);
        return true;
    }
}
