using Xunit.Abstractions;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed class ActivationProbeTests(ITestOutputHelper output)
{
    [Fact]
    public void RestrictedStaCanActivateAClassRegisteredByAnotherProcessAndDetectItsDeath()
    {
        var directory = Directory.CreateTempSubdirectory("com-probe-");
        try
        {
            string report = Path.Combine(directory.FullName, "result.txt");
            int exitCode = RestrictedChild.Run(report);
            string evidence = File.Exists(report) ? File.ReadAllText(report) : $"No probe result; client-exit=0x{exitCode:X8}.";
            output.WriteLine(evidence);
            Assert.True(exitCode == 0, evidence);
            Assert.Contains("client-admin=False", evidence, StringComparison.Ordinal);
            Assert.Contains("server-admin=False", evidence, StringComparison.Ordinal);
            Assert.Contains("register=0x00000000", evidence, StringComparison.Ordinal);
            Assert.Contains("activate=0x00000000", evidence, StringComparison.Ordinal);
            Assert.Contains("call=0x00000000", evidence, StringComparison.Ordinal);
            Assert.Contains("disconnect=0x", evidence, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
