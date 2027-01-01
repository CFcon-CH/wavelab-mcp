using System.Security;
using WaveLab.Mcp.Windows.Profile;

namespace WaveLab.Mcp.Windows.Tests.Profile;

public sealed class RegisteredContractSourceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("profile fixture ");
    private readonly Guid classId = Guid.NewGuid();
    private readonly Guid libraryId = Guid.NewGuid();
    private readonly Dictionary<(string Key, string? Name), object> values = [];
    private readonly Dictionary<string, string[]> subKeys = [];

    private string ServerKey => $@"CLSID\{classId:B}\LocalServer32";
    private string LibraryKey => $@"TypeLib\{libraryId:B}";
    private string LibraryFileKey => $@"{LibraryKey}\1.0\0\win64";
    private string Executable => Path.Combine(folder.FullName, "Fixture.exe");
    private string Library => Path.Combine(folder.FullName, "Fixture.tlb");

    public RegisteredContractSourceTests()
    {
        // A build output with an SDK-generated version resource, renamed but never executed.
        File.Copy(typeof(RegisteredContractSourceTests).Assembly.Location, Executable);
        File.WriteAllText(Library, "abc");
        values[(ServerKey, null)] = $"\"{Executable}\" -Embedding";
        values[($@"CLSID\{classId:B}\TypeLib", null)] = libraryId.ToString("B");
        values[(LibraryFileKey, null)] = Library;
        subKeys[LibraryKey] = ["1.0"];
        subKeys[$@"{LibraryKey}\1.0"] = ["FLAGS", "0"];
    }

    private ContractRead Read() => new RegisteredContractSource(
        (key, name) => values.GetValueOrDefault((key, name)), key => subKeys.GetValueOrDefault(key, [])).Read(classId);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollectsTheRegisteredVersionAndHashesTheFileWithoutLoadingIt(bool explicitExecutable)
    {
        if (explicitExecutable)
        {
            values[(ServerKey, null)] = $"\"{Executable}\"";
            values[(ServerKey, "ServerExecutable")] = Executable;
        }

        var read = Read();

        Assert.Equal(ProfileReason.None, read.Reason);
        var contract = Assert.IsType<RegisteredContract>(read.Contract);
        Assert.Equal(classId, contract.ClassId);
        Assert.Equal(Executable, contract.ExecutablePath);
        Assert.Equal(new Version(1, 0, 0, 0), contract.FileVersion);
        Assert.Equal(libraryId, contract.TypeLibraryId);
        Assert.Equal("1.0", contract.TypeLibraryVersion);
        Assert.Equal(Library, contract.TypeLibraryPath);
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", contract.TypeLibraryHash);
    }

    [Fact]
    public void ASecondRegisteredLibraryIsNotSelectedByOrder()
    {
        subKeys[$@"{LibraryKey}\1.0"] = ["0", "409"];
        values[($@"{LibraryKey}\1.0\409\win64", null)] = Library;
        AssertUnreadable(Read(), ProfileReason.TypeLibraryRegistrationAmbiguous);
    }

    [Theory]
    [InlineData("relative.exe")]
    [InlineData("\"unterminated")]
    [InlineData("\"executable\"concatenated")]
    [InlineData("unquoted path.exe")]
    public void MalformedServerCommandsAreNotGuessed(string command)
    {
        values[(ServerKey, null)] = command;
        AssertUnreadable(Read(), ProfileReason.ServerPathUnclear);
    }

    [Fact]
    public void RefusesAConflictingServerExecutable()
    {
        values[(ServerKey, "ServerExecutable")] = Executable + ".other";
        AssertUnreadable(Read(), ProfileReason.ServerPathUnclear);
    }

    [Fact]
    public void MissingServerIsNotAnUnknownBuild()
    {
        values.Remove((ServerKey, null));
        AssertUnreadable(Read(), ProfileReason.ServerRegistrationMissing);
    }

    [Fact]
    public void MissingTypeLibraryIdIsNotAnUnknownBuild()
    {
        values.Remove(($@"CLSID\{classId:B}\TypeLib", null));
        AssertUnreadable(Read(), ProfileReason.TypeLibraryRegistrationMissing);
    }

    [Fact]
    public void MissingWin64RegistrationDoesNotFallBackToWin32()
    {
        values.Remove((LibraryFileKey, null));
        values[($@"{LibraryKey}\1.0\0\win32", null)] = Library;
        AssertUnreadable(Read(), ProfileReason.TypeLibraryRegistrationMissing);
    }

    [Fact]
    public void ATypeLibraryRegistrationOfTheWrongTypeIsUnreadable()
    {
        values[(LibraryFileKey, null)] = 13;
        AssertUnreadable(Read(), ProfileReason.RegistryUnavailable);
    }

    [Fact]
    public void MissingExecutableIsUnreadable()
    {
        var missing = Path.Combine(Path.GetPathRoot(Executable)!, $"{Guid.NewGuid():N}.exe");
        values[(ServerKey, null)] = missing;
        AssertUnreadable(Read(), ProfileReason.ExecutableVersionUnavailable);
    }

    [Fact]
    public void AFileWithoutAVersionDoesNotClaimVersionZero()
    {
        File.WriteAllText(Executable, "not an executable");
        AssertUnreadable(Read(), ProfileReason.ExecutableVersionUnavailable);
    }

    [Fact]
    public void ADirectoryRegisteredAsALibraryIsUnreadable()
    {
        values[(LibraryFileKey, null)] = folder.FullName;
        AssertUnreadable(Read(), ProfileReason.TypeLibraryFileUnavailable);
    }

    [Fact]
    public void MissingTypeLibraryFileIsUnreadable()
    {
        File.Delete(Library);
        AssertUnreadable(Read(), ProfileReason.TypeLibraryFileUnavailable);
    }

    [Fact]
    public void RegistryAccessFailureDoesNotLeakTheExceptionMessage()
    {
        var source = new RegisteredContractSource((_, _) => throw new SecurityException("private registry path"), _ => []);
        AssertUnreadable(source.Read(classId), ProfileReason.RegistryUnavailable);
    }

    [Fact]
    public void ProgrammingErrorsAreNotReportedAsUnreadableRegistration()
    {
        var source = new RegisteredContractSource((_, _) => throw new InvalidOperationException(), _ => []);
        Assert.Throws<InvalidOperationException>(() => source.Read(classId));
    }

    [Fact]
    public void TheWindowsReadAdapterDoesNotRequireAnyRegistrationWrites()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.NotNull(RegisteredContractSource.ReadValue(".exe", null));
        Assert.NotNull(RegisteredContractSource.ReadSubKeys(".exe"));
        Assert.Empty(RegisteredContractSource.ReadSubKeys(LibraryKey));
        AssertUnreadable(RegisteredContractSource.FromWindowsRegistry().Read(classId), ProfileReason.ServerRegistrationMissing);
        values[(LibraryFileKey, null)] = @"\\example.invalid\never-opened\fixture.tlb";
        AssertUnreadable(Read(), ProfileReason.TypeLibraryFileUnavailable);
    }

    private static void AssertUnreadable(ContractRead read, ProfileReason reason)
    {
        Assert.Null(read.Contract);
        Assert.Equal(reason, read.Reason);
        var check = VersionProfile.CheckRegistration(read);
        Assert.Equal(ProfileStatus.Unreadable, check.Status);
        Assert.Equal(reason, check.Reason);
        Assert.Null(check.VerifiedVersion);
    }

    public void Dispose() => folder.Delete(recursive: true);
}
