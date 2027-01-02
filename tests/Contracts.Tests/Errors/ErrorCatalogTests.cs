using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Contracts.Tests.Errors;

public sealed class ErrorCatalogTests
{
    // Independent of the product table: a change to either side has to be made twice.
    public static TheoryData<string, ErrorCode, ErrorPhase, OrderEffect, BlockScope, NextStep> Expected => new()
    {
        { "outcome_unknown", ErrorCode.OutcomeUnknown, ErrorPhase.Execution, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat },
        { "not_dispatched", ErrorCode.NotDispatched, ErrorPhase.Queue, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
        { "not_ready", ErrorCode.NotReady, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
        { "queue_full", ErrorCode.QueueFull, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
        { "expired_before_dispatch", ErrorCode.ExpiredBeforeDispatch, ErrorPhase.Queue, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
        { "session_in_use", ErrorCode.SessionInUse, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "port_in_use", ErrorCode.PortInUse, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "bridge_not_running", ErrorCode.BridgeNotRunning, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.NewConnectionAttempt },
        { "client_not_authorized", ErrorCode.ClientNotAuthorized, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "protocol_mismatch", ErrorCode.ProtocolMismatch, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "disconnected", ErrorCode.Disconnected, ErrorPhase.Connection, OrderEffect.None, BlockScope.None, NextStep.NewConnectionAttempt },
        { "conflict", ErrorCode.Conflict, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "verification_failed", ErrorCode.VerificationFailed, ErrorPhase.Verification, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat },
        { "payload_too_large", ErrorCode.PayloadTooLarge, ErrorPhase.Verification, OrderEffect.Settled, BlockScope.None, NextStep.CorrectedRequest },
        { "snapshot_stale", ErrorCode.SnapshotStale, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "result_not_available", ErrorCode.ResultNotAvailable, ErrorPhase.Retrieval, OrderEffect.NotStated, BlockScope.None, NextStep.NoRepeat },
        { "start_forbidden", ErrorCode.StartForbidden, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "wave_lab_already_running", ErrorCode.WaveLabAlreadyRunning, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "process_list_incomplete", ErrorCode.ProcessListIncomplete, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "predecessor_unresolved", ErrorCode.PredecessorUnresolved, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease },
        { "journal_missing", ErrorCode.JournalMissing, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease },
        { "journal_unreadable", ErrorCode.JournalUnreadable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease },
        { "journal_unwritable", ErrorCode.JournalUnwritable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease },
        { "installation_unproven", ErrorCode.InstallationUnproven, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Session, NextStep.AfterRelease },
        { "access_denied", ErrorCode.AccessDenied, ErrorPhase.Activation, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat },
        { "class_not_registered", ErrorCode.ClassNotRegistered, ErrorPhase.Activation, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "start_failed", ErrorCode.StartFailed, ErrorPhase.Activation, OrderEffect.Settled, BlockScope.None, NextStep.AfterUserAction },
        { "profile_mismatch", ErrorCode.ProfileMismatch, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Capability, NextStep.AfterRelease },
        { "preset_mismatch", ErrorCode.PresetMismatch, ErrorPhase.Preflight, OrderEffect.None, BlockScope.Capability, NextStep.AfterRelease },
        { "response_invalid", ErrorCode.ResponseInvalid, ErrorPhase.Verification, OrderEffect.Possible, BlockScope.Session, NextStep.NoRepeat },
        { "invalid_arguments", ErrorCode.InvalidArguments, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "measurement_off", ErrorCode.MeasurementOff, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "path_not_allowed", ErrorCode.PathNotAllowed, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "file_unavailable", ErrorCode.FileUnavailable, ErrorPhase.Preflight, OrderEffect.None, BlockScope.None, NextStep.AfterUserAction },
        { "file_unsupported", ErrorCode.FileUnsupported, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "file_invalid", ErrorCode.FileInvalid, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.CorrectedRequest },
        { "measurement_busy", ErrorCode.MeasurementBusy, ErrorPhase.Acceptance, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
        { "measurement_timeout", ErrorCode.MeasurementTimeout, ErrorPhase.Execution, OrderEffect.None, BlockScope.None, NextStep.NewRequest },
    };

    [Theory]
    [MemberData(nameof(Expected))]
    public void EveryCodeHasItsAgreedRow(string name, ErrorCode code, ErrorPhase phase, OrderEffect effect, BlockScope block, NextStep next)
    {
        ErrorEntry entry = ErrorCatalog.Get(code);

        Assert.Equal(code, entry.Code);
        Assert.Equal(name, entry.WireName);
        Assert.Equal(phase, entry.Phase);
        Assert.Equal(effect, entry.Effect);
        Assert.Equal(block, entry.Block);
        Assert.Equal(next, entry.Next);
    }

    [Fact]
    public void NoCodeIsMissingFromTheCatalogOrFromTheExpectedTable()
    {
        ErrorCode[] codes = Enum.GetValues<ErrorCode>();

        Assert.Equal(38, codes.Length);
        Assert.Empty(Gaps(ErrorCatalog.All));
        Assert.Equal(codes.Order(), Expected.Select(row => (ErrorCode)row[1]).Order());
    }

    [Fact]
    public void AMissingOrIncompleteRowIsNoticed()
    {
        var others = ErrorCatalog.All.Where(entry => entry.Code != ErrorCode.Conflict).ToArray();
        ErrorEntry conflict = ErrorCatalog.Get(ErrorCode.Conflict);

        Assert.Equal([ErrorCode.Conflict], Gaps(others));
        Assert.Equal([ErrorCode.Conflict], Gaps([.. others, conflict with { Answer = " " }]));
        Assert.Equal([ErrorCode.Conflict], Gaps([.. others, conflict with { Phase = (ErrorPhase)99 }]));
    }

    [Fact]
    public void AnUnsetCodeFailsClosed() => Assert.Equal(ErrorCode.OutcomeUnknown, default(ErrorCode));

    [Fact]
    public void AnUnclearEffectBlocksTheSessionAndIsNeverRepeated() => Assert.All(
        ErrorCatalog.All.Where(entry => entry.Effect == OrderEffect.Possible),
        entry => Assert.Equal((BlockScope.Session, NextStep.NoRepeat), (entry.Block, entry.Next)));

    [Fact]
    public void WithoutARepeatTheAnswerPointsToTheBridgeApp() => Assert.All(
        ErrorCatalog.All.Where(entry => entry.Next == NextStep.NoRepeat),
        entry => Assert.Contains("Bridge-App", entry.Answer, StringComparison.Ordinal));

    [Fact]
    public void OnlyTwoCodesHaveReasonsAndEachReasonBelongsToOneOfThem()
    {
        Assert.Equal([ErrorReason.NotFound, ErrorReason.InUse, ErrorReason.NotLocal, ErrorReason.ReadFailed],
            ErrorCatalog.Get(ErrorCode.FileUnavailable).Reasons);
        Assert.Equal([ErrorReason.Container, ErrorReason.Encoding, ErrorReason.SampleRate, ErrorReason.Channels, ErrorReason.Level],
            ErrorCatalog.Get(ErrorCode.FileUnsupported).Reasons);
        Assert.Equal(Enum.GetValues<ErrorReason>(), ErrorCatalog.All.SelectMany(entry => entry.Reasons).Order());
    }

    private static ErrorCode[] Gaps(IEnumerable<ErrorEntry> entries)
    {
        var complete = entries.Where(entry => Enum.IsDefined(entry.Phase) && Enum.IsDefined(entry.Effect)
            && Enum.IsDefined(entry.Block) && Enum.IsDefined(entry.Next) && !string.IsNullOrWhiteSpace(entry.Answer))
            .Select(entry => entry.Code);
        return Enum.GetValues<ErrorCode>().Except(complete).ToArray();
    }
}
