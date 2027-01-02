using WaveLab.Mcp.Windows.ComHost;

namespace WaveLab.Mcp.Windows.Profile;

internal enum ProfileStatus { Match, UnknownBuild, Unreadable }

internal enum ProfileReason
{
    None,
    NoApprovedBuild,
    DifferentBuild,
    RegistryUnavailable,
    ServerRegistrationMissing,
    ServerPathUnclear,
    ExecutableVersionUnavailable,
    TypeLibraryRegistrationMissing,
    TypeLibraryRegistrationAmbiguous,
    TypeLibraryFileUnavailable,
    ProcessEvidenceUnavailable,
    DifferentProcessImage,
}

internal sealed record RegisteredContract(
    Guid ClassId, string ExecutablePath, Version FileVersion, Guid TypeLibraryId, string TypeLibraryVersion,
    string TypeLibraryPath, string TypeLibraryHash);

internal sealed record ApprovedBuild(
    Guid ClassId, Version FileVersion, Guid TypeLibraryId, string TypeLibraryVersion, string TypeLibraryHash);

// Must describe the process reached by COM, not a process selected by name or a version inferred from registration.
internal sealed record ProcessImage(string ExecutablePath, Version FileVersion)
{
    internal WindowsWaveLabProcess? Process { get; init; }
}

internal sealed record ContractRead(RegisteredContract? Contract, ProfileReason Reason);

internal sealed record ProfileCheck(ProfileStatus Status, ProfileReason Reason, Version? VerifiedVersion = null);

internal static class VersionProfile
{
    // There are no approved WaveLab builds yet. Only pass a profile grounded by the live qualification.
    public static ProfileCheck CheckRegistration(RegisteredContract contract, ApprovedBuild? approved = null)
    {
        if (approved is null)
            return new(ProfileStatus.UnknownBuild, ProfileReason.NoApprovedBuild);

        var observed = new ApprovedBuild(contract.ClassId, contract.FileVersion, contract.TypeLibraryId,
            contract.TypeLibraryVersion, contract.TypeLibraryHash);
        return observed == approved
            ? new(ProfileStatus.Match, ProfileReason.None, contract.FileVersion)
            : new(ProfileStatus.UnknownBuild, ProfileReason.DifferentBuild);
    }

    public static ProfileCheck CheckRegistration(ContractRead read, ApprovedBuild? approved = null) =>
        read.Contract is { } contract
            ? CheckRegistration(contract, approved)
            : new(ProfileStatus.Unreadable, read.Reason);

    // Only this result can verify the version of a reached instance. Registration alone describes the installed files.
    public static ProfileCheck CheckProcess(
        RegisteredContract contract, ProcessImage? process, ApprovedBuild? approved = null)
    {
        var registration = CheckRegistration(contract, approved);
        if (registration.Status != ProfileStatus.Match)
            return registration;

        if (process is null)
            return new(ProfileStatus.Unreadable, ProfileReason.ProcessEvidenceUnavailable);

        if (!string.Equals(contract.ExecutablePath, process.ExecutablePath, StringComparison.OrdinalIgnoreCase)
            || contract.FileVersion != process.FileVersion)
            return new(ProfileStatus.UnknownBuild, ProfileReason.DifferentProcessImage);

        return registration;
    }
}
