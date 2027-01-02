using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Windows.ComHost;
using WaveLab.Mcp.Windows.Tests.ComHost;

namespace WaveLab.Mcp.Windows.Tests.ComTestObject;

public sealed partial class ReadOrderTests
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static readonly Guid ScriptClass = new("1bf7e784-2fc1-4ef6-bbfa-b8ca9cac5c48");
    private static readonly Guid AudioClass = new("3c47a6a9-52b1-450f-8ca4-3fa8e4d48a6b");
    private static readonly Order Request = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1,
        "fixture", EffectClass.None, JsonSerializer.SerializeToElement(new { script = "client.js", source = "client.wav" }));
    private static readonly CarrierReadInput Input = new("locked-ü.js", "private-源.wav", "private-out.wav", "%factory%/WAV");
    private static readonly string[] Complete = ["script:locked-ü.js", "open:private-源.wav", "save:private-out.wav:%factory%/WAV"];
    private static readonly string[] ExpectedCallbacks = ["script", "audio", "script", "audio"];

    [Theory]
    [InlineData("ok", null, 2, 3)]
    [InlineData("high", null, 2, 3)]
    [InlineData("create-script", ErrorCode.NotDispatched, 1, 0)]
    [InlineData("create-audio", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("create-null-audio", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("foreign-script", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("foreign-audio", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("high-foreign-script", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("high-no-script-callback", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("high-no-audio-callback", ErrorCode.NotDispatched, 2, 0)]
    [InlineData("lost-script", ErrorCode.OutcomeUnknown, 2, 1)]
    [InlineData("lost-audio", ErrorCode.OutcomeUnknown, 2, 3)]
    [InlineData("script-throws", ErrorCode.OutcomeUnknown, 2, 1)]
    [InlineData("script-false", ErrorCode.OutcomeUnknown, 2, 1)]
    [InlineData("open-throws", ErrorCode.OutcomeUnknown, 2, 2)]
    [InlineData("save-throws", ErrorCode.OutcomeUnknown, 2, 3)]
    public async Task UsesOnlyTheBoundPathsAndStopsAtTheFirstFailedStep(string scenario, ErrorCode? expected, int attempts, int calls)
    {
        using var process = Process.GetCurrentProcess();
        var fixture = new ReadFixture(process, scenario);
        using StaComHost host = fixture.Host;
        await fixture.ReadyAsync();
        host.BindCarrierRead(Request, Input);
        Assert.Equal(expected, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        fixture.AssertCounts(attempts, calls);
        if (scenario == "ok")
            Assert.Equal(new[] { "ready:1", "ready:2", "create:script", "ready:3", "create:audio", "proof:script",
                "proof:audio", Complete[0], "proof:script", Complete[1], Complete[2], "proof:audio" }, fixture.Events);
        if (scenario == "high")
            Assert.Equal(ExpectedCallbacks, fixture.Callbacks);
        if (scenario == "high-foreign-script")
            Assert.Empty(fixture.Callbacks);
    }

    [Fact]
    public async Task BindingMatchesOnlyTheOriginalOrderAndCannotBeReplaced()
    {
        using var process = Process.GetCurrentProcess();
        var fixture = new ReadFixture(process, "ok");
        using StaComHost host = fixture.Host;
        Order early = Request with { };
        host.BindCarrierRead(early, Input);
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(early).WaitAsync(Watchdog)).Error);
        await fixture.ReadyAsync();
        host.BindCarrierRead(Request, Input);
        Assert.Throws<InvalidOperationException>(() => host.BindCarrierRead(Request, Input));
        Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request with { }).WaitAsync(Watchdog)).Error);
        Assert.Null((await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        fixture.AssertCounts(2, 3);
        host.Dispose();
        await host.Completion.WaitAsync(Watchdog);
        Assert.Throws<ObjectDisposedException>(() => host.BindCarrierRead(Request, Input));
    }

    [Theory]
    [InlineData("factory", ErrorCode.NotDispatched, 1, 0)]
    [InlineData("script", ErrorCode.OutcomeUnknown, 2, 1)]
    public async Task DeadlineFencesTheLateCallAndRejectsASecondOrder(string step, ErrorCode expected, int attempts, int calls)
    {
        using var process = Process.GetCurrentProcess();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var fixture = new ReadFixture(process, "ok");
        void Block()
        {
            entered.SetResult();
            if (!release.Wait(Watchdog))
                throw new TimeoutException();
        }
        if (step == "factory")
            fixture.BeforeCreate = _ => Block();
        else
            fixture.OnExecute = Block;
        using StaComHost host = fixture.Host;
        await fixture.ReadyAsync();
        host.BindCarrierRead(Request, Input);
        var pending = host.ExecuteAsync(Request);
        try
        {
            await entered.Task.WaitAsync(Watchdog);
            Order second = Request with { };
            host.BindCarrierRead(second, Input);
            Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(second).WaitAsync(Watchdog)).Error);
            fixture.Clock.Advance(Limit);
            Assert.Equal(expected, (await pending.WaitAsync(Watchdog)).Error);
            Assert.False(host.Completion.IsCompleted);
            Assert.Equal(ErrorCode.NotDispatched, (await host.ExecuteAsync(Request).WaitAsync(Watchdog)).Error);
        }
        finally
        {
            host.Dispose();
            release.Set();
            await host.Completion.WaitAsync(Watchdog);
        }
        fixture.AssertCounts(attempts, calls);
    }

    private sealed class ReadFixture
    {
        private readonly string scenario;
        private readonly ProcessStamp stamp;
        private readonly List<Guid> attempted = [];
        private readonly List<Guid> created = [];
        private readonly List<string> calls = [];
        private readonly Dictionary<nint, string> proxies = [];
        private readonly Dictionary<nint, int> proofs = [];
        private int sta;

        internal Action<Guid>? BeforeCreate { get; set; }
        internal Action? OnExecute { get; set; }
        internal Action<string>? OnCall { get; set; }
        internal int ReadinessCalls { get; private set; }
        internal List<string> Events { get; } = [];
        internal List<string> Callbacks { get; } = [];
        internal ManualTimeProvider Clock { get; } = new();
        internal StaComHost Host { get; }

        internal ReadFixture(Process process, string scenario, bool supplyFactory = true)
        {
            this.scenario = scenario;
            stamp = new(process.Id, process.StartTime.ToUniversalTime(), process.MainModule!.FileName);
            Host = supplyFactory ? new StaComHost(OpenSession, Clock, Limit, Create) : new StaComHost(OpenSession, Clock, Limit);
        }

        internal async Task ReadyAsync()
        {
            Assert.True((await Host.ActivateAsync().WaitAsync(Watchdog)).Value);
            Assert.True((await Host.CheckReadyAsync().WaitAsync(Watchdog)).Value);
        }

        private DispatchComSession OpenSession()
        {
            sta = Environment.CurrentManagedThreadId;
            var app = MakePointer(new ReadApplicationProbe(CheckReady));
            bool high = scenario.StartsWith("high", StringComparison.Ordinal);
            var evidence = new ProcessEvidence(stamp.Path, _ => stamp, Hint, high ? 0 : int.MaxValue,
                _ => new Version(1, 0));
            return new DispatchComSession(app, evidence, ProcessEvidence.LegacyCallback(Callback), new Version(1, 0));
        }

        private bool CheckReady()
        {
            Events.Add($"ready:{++ReadinessCalls}");
            return ReadinessCalls switch
            {
                2 => scenario != "not-ready-first",
                3 => scenario != "not-ready-second",
                _ => true,
            };
        }

        private int? Hint(nint proxy)
        {
            Assert.Equal(sta, Environment.CurrentManagedThreadId);
            if (!proxies.TryGetValue(proxy, out var kind))
            {
                if (scenario == "no-held-process")
                    return null;
                return scenario.StartsWith("high", StringComparison.Ordinal) ? ushort.MaxValue : stamp.Id;
            }
            int count = proofs.GetValueOrDefault(proxy) + 1;
            Events.Add($"proof:{kind}");
            proofs[proxy] = count;
            if (scenario == $"foreign-{kind}" || (scenario == $"lost-{kind}" && count == 2))
                return stamp.Id + 1;
            if (kind == "script" && scenario == "high-foreign-script")
                return ushort.MaxValue - 1;
            return scenario.StartsWith("high", StringComparison.Ordinal) ? ushort.MaxValue : stamp.Id;
        }

        private bool Callback(nint proxy, int expected)
        {
            Assert.Equal(stamp.Id, expected);
            if (!proxies.TryGetValue(proxy, out var kind))
                return true;
            Callbacks.Add(kind);
            return scenario != $"high-no-{kind}-callback";
        }

        private nint Create(Guid clsid)
        {
            Assert.Equal(sta, Environment.CurrentManagedThreadId);
            Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
            string kind = clsid == ScriptClass ? "script" : "audio";
            Events.Add($"create:{kind}");
            attempted.Add(clsid);
            BeforeCreate?.Invoke(clsid);
            if (scenario == "create-null-audio" && clsid == AudioClass)
                return 0;
            if (scenario == $"create-{kind}")
                throw new COMException("Disposable factory refused the object.", PlatformErrors.AccessDenied);
            object fixture = clsid == ScriptClass ? new ReadScriptProbe(Execute) : new ReadAudioProbe(Record);
            nint proxy = MakePointer(fixture);
            proxies.Add(proxy, kind);
            created.Add(clsid);
            return proxy;
        }

        private static nint MakePointer(object fixture) => ProbeFactory.DispatchPointer(fixture, new Guid(ComProbe.DispatchId));

        private bool Execute(string path)
        {
            Record($"script:{path}");
            OnExecute?.Invoke();
            return scenario != "script-false";
        }

        private void Record(string call)
        {
            Assert.Equal(sta, Environment.CurrentManagedThreadId);
            Events.Add(call);
            calls.Add(call);
            OnCall?.Invoke(call);
            if (scenario == $"{call.Split(':', 2)[0]}-throws")
                throw new COMException("Disposable dispatch refused the call.", PlatformErrors.CallRejected);
        }

        internal void AssertCounts(int attempts, int invoked)
        {
            Guid[] classes = [ScriptClass, AudioClass];
            int allocated = scenario.StartsWith("create-", StringComparison.Ordinal) ? attempts - 1 : attempts;
            Assert.Equal(classes.Take(attempts), attempted);
            Assert.Equal(classes.Take(allocated), created);
            Assert.Equal(Complete.Take(invoked), calls);
        }
    }
}
