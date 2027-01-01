using System.Net;
using System.Net.NetworkInformation;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.LoudnessAccess;
using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.LoudnessAccess;

/// <summary>
/// On the real file system of Windows. Content is only readable through the returned file, so an answer without a file is the proof
/// that no byte was read.
/// </summary>
public sealed class LoudnessFileAccessTests(ITestOutputHelper report) : IDisposable
{
    private const uint SymbolicLinkTag = 0xA000000C;
    private const int SharePort = 445;
    private static readonly MeasurementFailure Off = new(ErrorCode.MeasurementOff, null);
    private static readonly MeasurementFailure NotAllowed = new(ErrorCode.PathNotAllowed, null);
    private static readonly MeasurementFailure NotLocal = Unavailable(ErrorReason.NotLocal);
    private readonly TestFolders folders = new();

    public void Dispose() => folders.Dispose();

    [Fact]
    public void AFileInsideIsReadAndStaysAsItIs()
    {
        DateTime written = File.GetLastWriteTimeUtc(folders.AudioFile);
        byte[] content = new byte[5];

        AudioFileOpening opening = new LoudnessFileAccess(folders).Open(folders.AudioFile, CancellationToken.None);
        using (AudioFileStream file = opening.File!)
        {
            Assert.Null(opening.Failure);
            Assert.Equal((true, 5L), (file.CanSeek, file.Length));
            file.ReadExactly(content);
            Assert.Equal(TestFolders.Inside, content);
            file.Position = 3;
            Assert.Equal(4, file.ReadByte());
            // Nobody changes or replaces the file while it is measured.
            Assert.Throws<IOException>(() => File.WriteAllBytes(folders.AudioFile, [0]));
            Assert.Throws<IOException>(() => File.Delete(folders.AudioFile));
        }

        Assert.Equal(TestFolders.Inside, File.ReadAllBytes(folders.AudioFile));
        Assert.Equal(written, File.GetLastWriteTimeUtc(folders.AudioFile));
    }

    [Fact]
    public void EveryFolderFromTheVolumeDownIsOpenedOnItsOwn()
    {
        var files = new StagedFiles();

        var choice = LoudnessFileAccess.Choose(folders.Folder, files);
        Assert.NotNull(choice.Folder);
        Assert.Null(choice.Failure);

        string[] names = folders.Folder[3..].Split('\\');
        Assert.Equal(names.Select(name => name + " 00000000"), files.Statuses.Skip(1));
        Assert.Matches(@"^\\Device\\HarddiskVolume[0-9]+\\ 00000000$", files.Statuses[0]);
    }

    [Fact]
    public void AnotherSpellingOfAPathInsideIsTheSameFile()
    {
        using AudioFileStream? file = Open(folders.AudioFile.ToUpperInvariant().Replace('\\', '/')).File;

        Assert.Equal(1, file!.ReadByte());
    }

    [Fact]
    public void AFolderSwappedForAJunctionWhileOpeningIsRefused()
    {
        AssertSwapRefused(() => folders.Junction(folders.Folder, folders.Outside));
        AssertFullPathReadsTheOtherFile();
    }

    [Fact]
    public void AFolderSwappedForALinkToAShareWhileOpeningIsRefusedWithoutContactToTheShare()
    {
        // The administrative share of this machine.
        string share = $@"\\localhost\{folders.Outside[0]}$\{folders.Outside[3..]}";
        Assert.Empty(ConnectionsToShares());
        // Reading the totals may itself be counted, so two readings with nothing between them show what that adds.
        var first = TestFolders.ShareTotals();
        var before = TestFolders.ShareTotals();

        AssertSwapRefused(() => Directory.CreateSymbolicLink(folders.Folder, share), SymbolicLinkTag);
        var after = TestFolders.ShareTotals();
        Assert.Empty(ConnectionsToShares());

        // Control, only after the observation above has ended: following the same link is a contact, and both see it.
        AssertFullPathReadsTheOtherFile();
        var control = TestFolders.ShareTotals();
        Assert.NotEmpty(ConnectionsToShares());

        string reading = Growth("reading alone", first, before);
        string refusal = Growth("refusal", before, after);
        string contact = Growth("control", after, control);
        Assert.NotEmpty(first);
        Assert.Equal(reading, refusal);
        Assert.NotEqual(reading, contact);
    }

    [Fact]
    public void AnOpenedFolderCannotBeSwappedAnyMore()
    {
        bool tried = false;
        var files = new StagedFiles
        {
            AfterOpen = name =>
            {
                if (name != TestFolders.FolderName)
                    return;
                tried = true;
                Assert.Throws<IOException>(() => Directory.Move(folders.Folder, folders.Folder + "2"));
            },
        };

        using AudioFileStream? file = Open(folders.AudioFile, files).File;

        Assert.True(tried);
        Assert.Equal(1, file!.ReadByte());
    }

    [Fact]
    public void LinksOfEveryKindAreRefused()
    {
        string secret = Path.Combine(folders.Outside, TestFolders.FileName);
        string link = Path.Combine(folders.Chosen, "link.wav");
        string hardLink = Path.Combine(folders.Chosen, "hard.wav");
        string junction = Path.Combine(folders.Chosen, "junction");
        string folderLink = Path.Combine(folders.Chosen, "folder");
        File.CreateSymbolicLink(link, secret);
        TestFolders.HardLink(hardLink, secret);
        folders.Junction(junction, folders.Outside);
        Directory.CreateSymbolicLink(folderLink, folders.Outside);
        string[] paths = [link, hardLink, Path.Combine(junction, TestFolders.FileName), Path.Combine(folderLink, TestFolders.FileName)];

        Assert.All(paths, path =>
        {
            // Control: over the plain path the content outside is reachable.
            Assert.Equal(TestFolders.Secret, File.ReadAllBytes(path));
            AssertRefused(NotAllowed, Open(path));
        });
    }

    [Fact]
    public void AFileOpenForWritingIsInUse()
    {
        using (new FileStream(folders.AudioFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            AssertRefused(Unavailable(ErrorReason.InUse), Open(folders.AudioFile));

        using AudioFileStream? file = Open(folders.AudioFile).File;
        Assert.NotNull(file);
    }

    [Fact]
    public void WhatIsNoFileInsideIsNotFound()
    {
        string[] paths = [Path.Combine(folders.Chosen, "nichts.wav"), Path.Combine(folders.Chosen, "nichts", "nichts.wav"),
            folders.Folder, Path.Combine(folders.AudioFile, "nichts.wav"), Path.Combine(folders.Chosen, "NUL")];

        Assert.All(paths, path => AssertRefused(Unavailable(ErrorReason.NotFound), Open(path)));
    }

    [Fact]
    public void OutsideTheAnswerIsTheSameWithAndWithoutAFileAndNothingIsTouched()
    {
        string similar = folders.Chosen + "2";
        Directory.CreateDirectory(similar);
        File.WriteAllBytes(Path.Combine(similar, TestFolders.FileName), TestFolders.Secret);
        string[] paths = [Path.Combine(folders.Outside, TestFolders.FileName), Path.Combine(folders.Outside, "nichts.wav"),
            Path.Combine(similar, TestFolders.FileName), folders.Chosen, Path.Combine(folders.Chosen, "..", "Privat", TestFolders.FileName),
            Path.Combine(folders.Substitute(), "Musik", TestFolders.FolderName, TestFolders.FileName), folders.AudioFile + "::$DATA"];
        var files = new StagedFiles();

        Assert.All(paths, path => AssertRefused(NotAllowed, Open(path, files)));

        Assert.Empty(files.Opened);
    }

    [Fact]
    public void WithoutAValidChoiceMeasuringIsOff()
    {
        ChosenFolder chosen = folders.Current!;
        string drive = folders.Substitute();
        string path = folders.AudioFile;
        AssertOff(null, path);
        AssertOff(chosen with { Path = "Musik" }, path);
        AssertOff(chosen with { Path = drive + "Musik" }, Path.Combine(drive, "Musik", TestFolders.FolderName, TestFolders.FileName));
        AssertOff(chosen, path, target: @"\Device\LanmanRedirector\;C:0000000000012345\server\share");
        AssertOff(chosen, path, target: @"\Device\HarddiskVolumeShadowCopy1");
        AssertOff(chosen, path, target: "");

        Directory.Move(folders.Chosen, folders.Chosen + "2");
        AssertOff(chosen, path);
        Directory.CreateDirectory(folders.Folder);
        File.WriteAllBytes(path, TestFolders.Secret);
        AssertOff(chosen, path);
        folders.Current = LoudnessFileAccess.Choose(folders.Chosen).Folder;
        using AudioFileStream? file = Open(path).File;
        Assert.Equal(9, file!.ReadByte());
    }

    [Fact]
    public void OnlyARealFolderOnALocalDriveCanBeChosen()
    {
        string junction = Path.Combine(folders.Root, "junction");
        folders.Junction(junction, folders.Chosen);
        string[] refused = [Path.Combine(folders.Root, "nichts"), folders.AudioFile, junction,
            Path.Combine(junction, TestFolders.FolderName), Path.Combine(folders.Substitute(), "Musik")];

        Assert.All(refused, path => Assert.Equal((null, FolderChoiceFailure.Unusable), LoudnessFileAccess.Choose(path)));
        Assert.Equal((folders.Current, null), LoudnessFileAccess.Choose(folders.Chosen + '\\'));
        Assert.NotEqual(folders.Current!.Identity, LoudnessFileAccess.Choose(folders.Folder).Folder!.Identity);
    }

    [Theory]
    [InlineData(@"\\server\share\Music", FolderChoiceFailure.Network)]
    [InlineData("//server/share", FolderChoiceFailure.Network)]
    [InlineData(@"\\?\unc\server\share", FolderChoiceFailure.Network)]
    [InlineData(@"\\?\C:\Music", FolderChoiceFailure.Unusable)]
    [InlineData(@"\\.\C:\Music", FolderChoiceFailure.Unusable)]
    [InlineData(@"1:\", FolderChoiceFailure.Unusable)]
    [InlineData(@"Cx\", FolderChoiceFailure.Unusable)]
    [InlineData("abc", FolderChoiceFailure.Unusable)]
    [InlineData("C:", FolderChoiceFailure.Unusable)]
    public void NonLocalPathSyntaxIsRefusedWithoutConsultingWindows(string path, FolderChoiceFailure expected)
    {
        var files = new StagedFiles { DriveTarget = _ => throw new InvalidOperationException("Unexpected drive query") };
        Assert.Equal((null, expected), LoudnessFileAccess.Choose(path, files));
        Assert.Empty(files.Opened);
    }

    [Theory]
    [InlineData(@"Z:\Music", @"\Device\Mup\server\share")]
    [InlineData("z:/", @"\Device\LanmanRedirector\;Z:0000000000012345\server\share")]
    [InlineData(@"Z:\Music", @"\Device\WebDavRedirector\server\share")]
    [InlineData(@"Z:\Music", @"\??\UNC\server\share")]
    public void ADriveMappedToAShareIsRefusedBeforeOpeningAnything(string path, string target)
    {
        var files = new StagedFiles { DriveTarget = drive => { Assert.Equal("Z:", drive); return target; } };
        Assert.Equal((null, FolderChoiceFailure.Network), LoudnessFileAccess.Choose(path, files));
        Assert.Empty(files.Opened);
    }

    [Fact]
    public void AWholeLocalDriveIsNotAChoiceAndIsNotOpened()
    {
        string root = Path.GetPathRoot(folders.Root)!;
        var files = new StagedFiles();
        Assert.Equal((null, FolderChoiceFailure.WholeDrive), LoudnessFileAccess.Choose(root, files));
        Assert.Empty(files.Opened);
    }

    [Fact]
    public void AFileMarkedAsOfflineIsNotLocal()
    {
        File.SetAttributes(folders.AudioFile, FileAttributes.Offline);

        AssertRefused(NotLocal, Open(folders.AudioFile));
    }

    [Theory]
    [InlineData(0x40000u, 0u)]
    [InlineData(0x400000u, 0u)]
    [InlineData(0x400u, 0x9000001Au)]
    [InlineData(0x400u, 0x9000601Au)]
    public void APlaceholderOfACloudFolderIsNotLocal(uint attributes, uint tag)
    {
        string identity = new WindowsFilesProbe().Identify(folders.AudioFile);
        var files = new StagedFiles
        {
            Facts = facts => facts.Identity == identity ? facts with { Attributes = attributes, ReparseTag = tag } : facts,
        };

        AssertRefused(NotLocal, Open(folders.AudioFile, files));
    }

    [Fact]
    public void AFileWindowsDoesNotDescribeIsNotRead()
    {
        string identity = new WindowsFilesProbe().Identify(folders.AudioFile);
        var files = new StagedFiles { Facts = facts => facts.Identity == identity ? throw new IOException() : facts };

        AssertRefused(Unavailable(ErrorReason.ReadFailed), Open(folders.AudioFile, files));
        using var handle = File.OpenHandle(folders.AudioFile);
        Assert.Throws<IOException>(() => WindowsFiles.Query(handle, 18, 1));
    }

    [Fact]
    public void CancellingEndsBetweenTwoAccessesAndLeavesNothingOpen()
    {
        using var cancelled = new CancellationTokenSource();
        var files = new StagedFiles
        {
            AfterOpen = name =>
            {
                if (name == TestFolders.FolderName)
                    cancelled.Cancel();
            },
        };
        var access = new LoudnessFileAccess(folders, files);

        Assert.Throws<OperationCanceledException>(() => access.Open(folders.AudioFile, cancelled.Token));
        Assert.Equal(TestFolders.FolderName, files.Opened[^1]);
        int opened = files.Opened.Count;
        Assert.Throws<OperationCanceledException>(() => access.Open(folders.AudioFile, cancelled.Token));

        Assert.Equal(opened, files.Opened.Count);
        Directory.Move(folders.Folder, folders.Folder + "2");
        Directory.Move(folders.Chosen, folders.Chosen + "2");
    }

    [Theory]
    [InlineData(0xC000000F, ErrorReason.NotFound)]
    [InlineData(0xC0000033, ErrorReason.NotFound)]
    [InlineData(0xC0000034, ErrorReason.NotFound)]
    [InlineData(0xC000003A, ErrorReason.NotFound)]
    [InlineData(0xC0000056, ErrorReason.NotFound)]
    [InlineData(0xC00000BA, ErrorReason.NotFound)]
    [InlineData(0xC0000103, ErrorReason.NotFound)]
    [InlineData(0xC0000043, ErrorReason.InUse)]
    [InlineData(0xC0000022, ErrorReason.ReadFailed)]
    public void EveryStatusHasOneReason(uint status, ErrorReason reason) =>
        Assert.Equal(reason, LoudnessFileAccess.ReasonFor(unchecked((int)status)));

    private static MeasurementFailure Unavailable(ErrorReason reason) => new(ErrorCode.FileUnavailable, reason);

    private static void AssertRefused(MeasurementFailure expected, AudioFileOpening opening)
    {
        Assert.Null(opening.File);
        Assert.Equal(expected, opening.Failure);
    }

    private AudioFileOpening Open(string path, WindowsFiles? files = null) =>
        new LoudnessFileAccess(folders, files ?? new WindowsFiles()).Open(path, CancellationToken.None);

    /// <summary>Swaps the folder between the opening of its parent and its own.</summary>
    private void AssertSwapRefused(Action createLink, uint? tag = null)
    {
        uint seen = 0;
        var files = new StagedFiles
        {
            BeforeOpen = name =>
            {
                if (name != TestFolders.FolderName)
                    return;
                Directory.Move(folders.Folder, folders.Folder + "2");
                createLink();
            },
            Facts = facts =>
            {
                seen = facts.ReparseTag;
                return facts;
            },
        };

        AssertRefused(NotAllowed, Open(folders.AudioFile, files));

        // The link itself was opened and described, never its target, and the file behind it was not asked for.
        Assert.Equal(TestFolders.FolderName, files.Opened[^1]);
        Assert.Equal(tag ?? 0xA0000003, seen);
    }

    /// <summary>Control: a second way over the full path would have read the other file.</summary>
    private void AssertFullPathReadsTheOtherFile() =>
        Assert.Equal(TestFolders.Secret, File.ReadAllBytes(folders.AudioFile));

    /// <summary>Every total that grew between two readings, also written to the test report.</summary>
    private string Growth(string step, List<(string Name, long Total)> from, List<(string Name, long Total)> to)
    {
        string growth = string.Join(", ", from.Zip(to).Where(pair => pair.First != pair.Second)
            .Select(pair => $"{pair.First.Name} +{pair.Second.Total - pair.First.Total}"));
        report.WriteLine($"{step}: {growth}");
        return growth;
    }

    private static IEnumerable<IPEndPoint> ConnectionsToShares() =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections().Select(connection => connection.RemoteEndPoint)
            .Where(server => server.Port == SharePort);

    private void AssertOff(ChosenFolder? chosen, string path, string? target = null)
    {
        folders.Current = chosen;
        var files = new StagedFiles { DriveTarget = target is null ? null : _ => target };

        AssertRefused(Off, Open(path, files));

        Assert.DoesNotContain(TestFolders.FileName, files.Opened);
    }

    private sealed class WindowsFilesProbe
    {
        private readonly WindowsFiles files = new();

        public string Identify(string path)
        {
            using var handle = File.OpenHandle(path);
            return files.Inspect(handle).Identity;
        }
    }
}
