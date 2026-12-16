using System.Runtime.InteropServices;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;

namespace BilgeScan.Infrastructure.Export;

/// <summary>Decode through the operating system's WIC codec; no HEVC decoder is redistributed.</summary>
internal static class WindowsHeicDecoder
{
    private static readonly Guid _factoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid _factoryInterface = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid _rgb24 = new("6fddc324-4e03-4bfe-b185-3d77768dc90d");

    public static void ConvertToPng(string source, string target, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new ImportFailedException(ImportErrorKind.HeicDecodeFailed);

        nint factory = 0, decoder = 0, frame = 0, converted = 0;
        var initialized = CoInitializeEx(0, 0);
        try
        {
            // Already initialized in another apartment is valid for this synchronous call.
            if (initialized != unchecked((int)0x80010106)) Check(initialized);
            token.ThrowIfCancellationRequested();
            Check(CoCreateInstance(in _factoryClass, 0, 1, in _factoryInterface, out factory));
            Check(Method<CreateDecoder>(factory, 3)(factory, source, 0, 0x80000000, 0, out decoder));
            Check(Method<GetFrameCount>(decoder, 12)(decoder, out var count));
            if (count != 1) throw new ImportFailedException(ImportErrorKind.Unsupported);
            Check(Method<GetFrame>(decoder, 13)(decoder, 0, out frame));
            Check(Method<GetSize>(frame, 3)(frame, out var width, out var height));
            if (width == 0 || height == 0) throw new ImportFailedException(ImportErrorKind.Corrupt);
            if ((ulong)width * height > (ulong)Naps2DocumentImporter.MaxPixels)
                throw new ImportFailedException(ImportErrorKind.TooLarge);
            token.ThrowIfCancellationRequested();
            Check(WICConvertBitmapSource(in _rgb24, frame, out converted));
            var stride = checked(width * 3);
            var rgb = new byte[checked((int)(stride * height))];
            var pinned = GCHandle.Alloc(rgb, GCHandleType.Pinned);
            try
            {
                Check(Method<CopyPixels>(converted, 7)(converted, 0, stride, (uint)rgb.Length, pinned.AddrOfPinnedObject()));
            }
            finally { pinned.Free(); }

            var dpi = Method<GetResolution>(frame, 5)(frame, out var dx, out _) >= 0
                ? ImageHeader.SanitizeDpi(dx, (int)width, (int)height) : 300;
            token.ThrowIfCancellationRequested();
            PngWriter.WriteRgb(target, rgb, (int)width, (int)height, dpi, token);
        }
        catch (COMException ex)
        {
            throw new ImportFailedException(ImportErrorKind.HeicDecodeFailed, ex);
        }
        finally
        {
            if (converted != 0) Marshal.Release(converted);
            if (frame != 0) Marshal.Release(frame);
            if (decoder != 0) Marshal.Release(decoder);
            if (factory != 0) Marshal.Release(factory);
            if (initialized >= 0) CoUninitialize();
        }
    }

    private static void Check(int result)
    {
        if (result < 0) throw new ImportFailedException(ImportErrorKind.HeicDecodeFailed, Marshal.GetExceptionForHR(result));
    }

    // Slots follow the published wincodec.h interfaces, including IUnknown's three entries.
    private static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int CreateDecoder(nint self, [MarshalAs(UnmanagedType.LPWStr)] string filename, nint vendor,
        uint access, uint cache, out nint decoder);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFrameCount(nint self, out uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFrame(nint self, uint index, out nint frame);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetSize(nint self, out uint width, out uint height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetResolution(nint self, out double x, out double y);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CopyPixels(nint self, nint rectangle, uint stride, uint size, nint buffer);

#pragma warning disable SYSLIB1054 // No unsafe code required for these fixed Windows ABI signatures.
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
    [DllImport("windowscodecs.dll", ExactSpelling = true)]
    private static extern int WICConvertBitmapSource(in Guid format, nint source, out nint result);
#pragma warning restore SYSLIB1054
}
