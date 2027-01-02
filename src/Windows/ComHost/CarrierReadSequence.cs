using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WaveLab.Mcp.Windows.ComHost;

[SupportedOSPlatform("windows")]
internal sealed class CarrierReadSequence(DispatchComSession session, WindowsWaveLabProcess held,
    Func<Guid, nint> create, Action<bool> fence)
{
    private static readonly Guid InnerScript = new("1bf7e784-2fc1-4ef6-bbfa-b8ca9cac5c48");
    private static readonly Guid AudioFile = new("3c47a6a9-52b1-450f-8ca4-3fa8e4d48a6b");

    internal bool Run(CarrierReadInput input)
    {
        nint script = Create(InnerScript);
        try
        {
            nint audio = Create(AudioFile);
            try
            {
                // Both references must have their own evidence before the first possible effect.
                Prove(script);
                Prove(audio);
                if (!Execute(script, input.ScriptPath))
                    return false;

                SaveCarrier(audio, input);
                return true;
            }
            finally { Marshal.Release(audio); }
        }
        finally { Marshal.Release(script); }
    }

    private nint Create(Guid clsid)
    {
        fence(false);
        RequireRunning();
        if (!session.IsReadyForCarrier())
            throw new InvalidOperationException("The retained COM session is not ready.");
        RequireRunning();
        fence(false);
        nint reference = create(clsid);
        if (reference == 0)
            throw new InvalidOperationException("The factory did not return an IDispatch reference.");
        return reference;
    }

    private void Prove(nint reference)
    {
        fence(false);
        RequireRunning();
        if (!session.ProveCarrierReference(reference, held))
            throw new InvalidOperationException("The COM reference did not prove the retained process.");
        RequireRunning();
    }

    private bool Execute(nint script, string path)
    {
        try { return DispatchNative.ExecuteInnerScript(script, path, BeginEffect); }
        finally { Prove(script); }
    }

    private void SaveCarrier(nint audio, CarrierReadInput input)
    {
        try
        {
            DispatchNative.OpenAudioFile(audio, input.CarrierPath, BeginEffect);
            DispatchNative.SaveAudioFileAs(audio, input.TargetPath, input.FormatPreset, BeginEffect);
        }
        finally { Prove(audio); }
        // The document represented after SaveAs (including a failing SaveAs) is not proven. Do not call Close.
    }

    private void BeginEffect()
    {
        RequireRunning();
        fence(true);
    }

    private void RequireRunning()
    {
        if (!held.IsRunning)
            throw new InvalidOperationException("The retained process is no longer proven running.");
    }
}
