using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.Profile;

public sealed class VersionProfileTests
{
    private static readonly RegisteredContract Contract = new(
        Guid.NewGuid(), @"C:\Fixture.exe", new Version(1, 2, 3, 4), Guid.NewGuid(), "1.0", @"C:\Fixture.tlb", "fixture-hash");

    private static readonly ApprovedBuild Approved = new(
        Contract.ClassId, Contract.FileVersion, Contract.TypeLibraryId, Contract.TypeLibraryVersion, Contract.TypeLibraryHash);

    [Fact]
    public void AnObservedBuildIsNotApprovedByDefault()
    {
        var contract = Contract;

        ProfileCheck check = VersionProfile.CheckRegistration(contract);

        Assert.Equal(ProfileStatus.UnknownBuild, check.Status);
        Assert.Equal(ProfileReason.NoApprovedBuild, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }

    [Fact]
    public void TheExactApprovedBuildVerifiesTheRegisteredVersion()
    {
        var check = VersionProfile.CheckRegistration(new ContractRead(Contract, ProfileReason.None), Approved);
        Assert.Equal(ProfileStatus.Match, check.Status);
        Assert.Equal(ProfileReason.None, check.Reason);
        Assert.Equal(Contract.FileVersion, check.VerifiedVersion);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("file-version")]
    [InlineData("library")]
    [InlineData("library-version")]
    [InlineData("library-hash")]
    public void ChangesToTheFingerprintDoNotVerifyAVersion(string field)
    {
        RegisteredContract observed = field switch
        {
            "class" => Contract with { ClassId = Guid.NewGuid() },
            "file-version" => Contract with { FileVersion = new Version(5, 6, 7, 8) },
            "library" => Contract with { TypeLibraryId = Guid.NewGuid() },
            "library-version" => Contract with { TypeLibraryVersion = "1.1" },
            _ => Contract with { TypeLibraryHash = "different-hash" },
        };

        var check = VersionProfile.CheckRegistration(observed, Approved);
        Assert.Equal(ProfileStatus.UnknownBuild, check.Status);
        Assert.Equal(ProfileReason.DifferentBuild, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }

    [Fact]
    public void MatchingProcessImageVerifiesTheVersion()
    {
        var check = VersionProfile.CheckProcess(Contract, new(@"c:\FIXTURE.exe", Contract.FileVersion), Approved);
        Assert.Equal(ProfileStatus.Match, check.Status);
        Assert.Equal(ProfileReason.None, check.Reason);
        Assert.Equal(Contract.FileVersion, check.VerifiedVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DifferentProcessImageDoesNotVerifyTheVersion(bool differentPath)
    {
        var process = differentPath ? new ProcessImage(@"C:\Other\Fixture.exe", Contract.FileVersion)
            : new ProcessImage(Contract.ExecutablePath, new Version(5, 6, 7, 8));
        var check = VersionProfile.CheckProcess(Contract, process, Approved);
        Assert.Equal(ProfileStatus.UnknownBuild, check.Status);
        Assert.Equal(ProfileReason.DifferentProcessImage, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }

    [Fact]
    public void UnknownProcessDoesNotVerifyAnApprovedRegistration()
    {
        var check = VersionProfile.CheckProcess(Contract, null, Approved);
        Assert.Equal(ProfileStatus.Unreadable, check.Status);
        Assert.Equal(ProfileReason.ProcessEvidenceUnavailable, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }

    [Fact]
    public void MatchingProcessDoesNotApproveAnUnknownBuild()
    {
        var check = VersionProfile.CheckProcess(Contract, new(Contract.ExecutablePath, Contract.FileVersion));
        Assert.Equal(ProfileStatus.UnknownBuild, check.Status);
        Assert.Equal(ProfileReason.NoApprovedBuild, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }
}
