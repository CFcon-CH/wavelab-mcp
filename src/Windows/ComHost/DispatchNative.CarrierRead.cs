using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WaveLab.Mcp.Windows.ComHost;

internal static partial class DispatchNative
{
    private const int VariantSize = 24;
    private const ushort VariantBstr = 8;
    private const int ExecuteMember = 1;
    private const int OpenMember = 1;
    private const int SaveAsMember = 5;

    internal static bool ExecuteInnerScript(nint proxy, string path, Action beginEffect) =>
        InvokeCarrier(proxy, ExecuteMember, path, null, true, beginEffect);

    internal static void OpenAudioFile(nint proxy, string path, Action beginEffect) =>
        InvokeCarrier(proxy, OpenMember, path, null, false, beginEffect);

    internal static void SaveAudioFileAs(nint proxy, string path, string format, Action beginEffect) =>
        InvokeCarrier(proxy, SaveAsMember, path, format, false, beginEffect);

    private static bool InvokeCarrier(nint proxy, int member, string first, string? second, bool returnsBool, Action beginEffect)
    {
        int count = second is null ? 1 : 2;
        nint buffer = Marshal.AllocCoTaskMem(count * VariantSize);
        nint firstBstr = 0;
        nint secondBstr = 0;
        var result = new NativeVariant();
        try
        {
            // IDispatch takes arguments in reverse order: the format precedes the target path in rgvarg.
            firstBstr = Marshal.StringToBSTR(first);
            WriteBstr(buffer + (count - 1) * VariantSize, firstBstr);
            if (second is not null)
            {
                secondBstr = Marshal.StringToBSTR(second);
                WriteBstr(buffer, secondBstr);
            }
            var args = new DISPPARAMS { rgvarg = buffer, cArgs = count };
            var invoke = Method<Invoke>(proxy, InvokeSlot);
            beginEffect();
            RequireSuccess(invoke(proxy, member, Guid.Empty, 0, DispatchMethod, ref args, ref result, 0, 0));
            return !returnsBool || DecodeBoolean(result.Type, result.Boolean);
        }
        finally
        {
            Marshal.FreeBSTR(secondBstr);
            Marshal.FreeBSTR(firstBstr);
            Marshal.FreeCoTaskMem(buffer);
            Export<ClearVariant>(Automation, "VariantClear")(ref result);
        }
    }

    private static void WriteBstr(nint destination, nint bstr) =>
        Marshal.StructureToPtr(new NativeVariant { Type = VariantBstr, Pointer = bstr }, destination, false);
}
