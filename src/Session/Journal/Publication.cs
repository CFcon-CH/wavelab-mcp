using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Journal;

/// <summary>Makes a complete, synced file visible with one rename and finds out what is valid before anyone is told.</summary>
internal sealed class Publication(IHostPlatform platform, TimeProvider clock)
{
    private const int MaxAttempts = 5;

    /// <summary>Limits only when a further attempt may begin, not how long a system call takes.</summary>
    private static readonly TimeSpan RetryWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryPause = TimeSpan.FromMilliseconds(50);

    /// <summary>Writes and syncs the content under a name that is never read as an entry. False if anything failed.</summary>
    public bool Prepare(string temp, byte[] content, FileMode mode)
    {
        try
        {
            using var file = platform.Open(temp, mode);
            file.Write(content);
            platform.Flush(file);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Only the rename itself is repeated, never the order, and only while another program holds the file and the files
    /// prove that nothing has been published.
    /// </summary>
    public PublicationOutcome Commit(string temp, string target, byte[] content)
    {
        long start = clock.GetTimestamp();
        int attempt = 0;
        while (true)
        {
            attempt++;
            var renamed = platform.Rename(temp, target);
            if (renamed == RenameOutcome.Done)
                return PublicationOutcome.Published;
            var standing = ReadBack(temp, target, content);
            bool mayRetry = renamed == RenameOutcome.Busy && standing == PublicationOutcome.NotPublished
                && attempt < MaxAttempts && clock.GetElapsedTime(start) < RetryWindow;
            if (!mayRetry)
                return standing;
            Thread.Sleep(RetryPause);
        }
    }

    private PublicationOutcome ReadBack(string temp, string target, byte[] content)
    {
        if (platform.IsAbsent(temp) && Holds(target, content))
            return PublicationOutcome.PublishedAfterFailure;
        return platform.IsAbsent(target) && Holds(temp, content) ? PublicationOutcome.NotPublished : PublicationOutcome.Unknown;
    }

    private static bool Holds(string path, byte[] content)
    {
        try
        {
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(content);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
