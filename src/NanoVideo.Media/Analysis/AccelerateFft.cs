using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NanoVideo.Media;

internal sealed class AccelerateFft : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string ACCELERATE = "/System/Library/Frameworks/Accelerate.framework/Accelerate";
    private const int FORWARD = 1;
    private readonly int length;

    private AccelerateFft(nint setup, int length) : base(true)
    {
        SetHandle(setup);
        this.length = length;
    }

    internal static AccelerateFft? TryCreate(int length)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }
        try
        {
            var setup = Create(0, (nuint)length, FORWARD);
            return setup == 0 ? null : new(setup, length);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    internal void Transform(double[] real, double[] imaginary)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(real.Length, length);
        ArgumentOutOfRangeException.ThrowIfLessThan(imaginary.Length, length);
        Execute(this, real, imaginary, real, imaginary);
    }

    /// <summary>Release the read-only double-precision complex transform plan.</summary>
    protected override bool ReleaseHandle()
    {
        Destroy(handle);
        return true;
    }

    [DllImport(ACCELERATE, EntryPoint = "vDSP_DFT_zop_CreateSetupD")]
    private static extern nint Create(nint previous, nuint length, int direction);

    [DllImport(ACCELERATE, EntryPoint = "vDSP_DFT_ExecuteD")]
    private static extern void Execute(AccelerateFft setup, double[] real, double[] imaginary,
        [Out] double[] outputReal, [Out] double[] outputImaginary);

    [DllImport(ACCELERATE, EntryPoint = "vDSP_DFT_DestroySetupD")]
    private static extern void Destroy(nint setup);
}
