using System.Text;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.TestDoubles.Fakes;

namespace WaveLab.Mcp.Session.Tests.Journal;

public sealed class PublicationTests : IDisposable
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("content");
    private readonly TempFolders folders = new();
    private readonly ManualClock clock = new();
    private readonly FaultyPlatform platform = new();
    private readonly string temp;
    private readonly string target;
    private int attempts;

    public PublicationTests()
    {
        platform.CreateFolder(folders.Folders.Journal);
        temp = Path.Combine(folders.Folders.Journal, "temp");
        target = Path.Combine(folders.Folders.Journal, "target");
    }

    public void Dispose() => folders.Dispose();

    private PublicationOutcome Publish(Func<int, RenameOutcome> rename)
    {
        platform.Renaming = (_, _) => rename(++attempts);
        var publication = new Publication(platform, clock);
        Assert.True(publication.Prepare(temp, Content, FileMode.Create));
        return publication.Commit(temp, target, Content);
    }

    private RenameOutcome Rename() => FaultyPlatform.Real.Rename(temp, target);

    [Fact]
    public void AFileHeldForAMomentIsPublishedOnce()
    {
        Assert.Equal(PublicationOutcome.Published, Publish(attempt => attempt == 1 ? RenameOutcome.Busy : Rename()));

        Assert.Equal(2, attempts);
        Assert.Equal(Content, File.ReadAllBytes(target));
        Assert.True(platform.IsAbsent(temp));
    }

    [Fact]
    public void AFileHeldForLongIsTriedFiveTimes()
    {
        Assert.Equal(PublicationOutcome.NotPublished, Publish(_ => RenameOutcome.Busy));

        Assert.Equal(5, attempts);
        Assert.True(platform.IsAbsent(target));
    }

    [Fact]
    public void NoFurtherAttemptBeginsAfterTwoSeconds()
    {
        Assert.Equal(PublicationOutcome.NotPublished, Publish(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return RenameOutcome.Busy;
        }));

        Assert.Equal(2, attempts);
    }

    [Fact]
    public void OtherFailuresAreNotTriedAgain()
    {
        Assert.Equal(PublicationOutcome.NotPublished, Publish(_ => RenameOutcome.Failed));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public void AReportedFailureCanStillHavePublished()
    {
        Assert.Equal(PublicationOutcome.PublishedAfterFailure, Publish(_ =>
        {
            Rename();
            return RenameOutcome.Busy;
        }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public void AnExistingTargetIsNeitherReplacedNorTriedAgain()
    {
        File.WriteAllText(target, "other");

        Assert.Equal(PublicationOutcome.Unknown, Publish(_ => Rename()));

        Assert.Equal(1, attempts);
        Assert.Equal("other", File.ReadAllText(target));
    }

    [Fact]
    public void AChangedSourceIsNotTriedAgain()
    {
        Assert.Equal(PublicationOutcome.Unknown, Publish(_ =>
        {
            File.WriteAllText(temp, "changed");
            return RenameOutcome.Busy;
        }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public void ALostSourceLeavesTheStateUnknown()
    {
        Assert.Equal(PublicationOutcome.Unknown, Publish(_ =>
        {
            File.Delete(temp);
            return RenameOutcome.Failed;
        }));
    }

    [Fact]
    public void ADamagedTargetIsNotAccepted()
    {
        Assert.Equal(PublicationOutcome.Unknown, Publish(_ =>
        {
            Rename();
            File.WriteAllText(target, "damaged");
            return RenameOutcome.Failed;
        }));
    }

    [Fact]
    public void WithoutProofOfAbsenceTheStateIsUnknown()
    {
        platform.Absence = _ => false;

        Assert.Equal(PublicationOutcome.Unknown, Publish(_ => RenameOutcome.Busy));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public void WithoutASyncedSourceNothingIsRenamed()
    {
        platform.Step = _ => throw new IOException();
        var publication = new Publication(platform, clock);

        Assert.False(publication.Prepare(temp, Content, FileMode.Create));
    }
}
