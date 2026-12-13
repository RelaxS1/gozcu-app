using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Gozcu.App;

static class SplitCamDevice
{
    static readonly Guid VideoInputs = new("860BB310-5D01-11D0-BD3B-00A0C911CE86");
    static readonly Guid SystemDeviceEnumerator = new("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");

    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator
    {
        [PreserveSig]
        int CreateClassEnumerator(in Guid category, out IEnumMoniker? enumerator, int flags);
    }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyBag
    {
        [PreserveSig]
        int Read([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Struct)] out object value, IntPtr errorLog);
    }

    public static async Task<bool> HasFrameAsync(string name, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var result = await VideoProcess.RunAsync(VideoTools.Ffmpeg,
                ["-nostdin", "-loglevel", "error", "-f", "dshow", "-video_size", "720x1280",
                 "-framerate", "30", "-i", "video=" + name, "-frames:v", "1",
                 "-c:v", "pgm", "-f", "image2pipe", "-"], timeout.Token);
            ReadOnlySpan<byte> header = "P5\n720 1280\n255\n"u8;
            return result.ExitCode == 0 && result.Output.AsSpan().StartsWith(header) &&
                result.Output.Length == header.Length + 720 * 1280;
        }
        catch (Exception e) when (e is OperationCanceledException or System.ComponentModel.Win32Exception or IOException)
        {
            return false;
        }
    }

    public static string? FindPortrait()
    {
        object? instance = null;
        IEnumMoniker? devices = null;
        try
        {
            var type = Type.GetTypeFromCLSID(SystemDeviceEnumerator, throwOnError: true)!;
            instance = Activator.CreateInstance(type);
            if (instance is not IDeviceEnumerator enumerator ||
                enumerator.CreateClassEnumerator(VideoInputs, out devices, 0) != 0 || devices is null) return null;
            var buffer = new IMoniker[1];
            while (devices.Next(1, buffer, IntPtr.Zero) == 0)
            {
                object? storage = null;
                var moniker = buffer[0];
                try
                {
                    var bagId = typeof(IPropertyBag).GUID;
                    moniker.BindToStorage(null!, null!, ref bagId, out storage);
                    if (storage is IPropertyBag bag && bag.Read("FriendlyName", out object value, IntPtr.Zero) == 0
                        && value is string name && name.Contains("SplitCam", StringComparison.OrdinalIgnoreCase)
                        && (name.Contains("Portrait", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Vertical", StringComparison.OrdinalIgnoreCase)))
                        return name;
                }
                catch (COMException) { }
                finally
                {
                    if (storage is not null) Marshal.ReleaseComObject(storage);
                    Marshal.ReleaseComObject(moniker);
                }
            }
            return null;
        }
        catch (COMException) { return null; }
        finally
        {
            if (devices is not null) Marshal.ReleaseComObject(devices);
            if (instance is not null) Marshal.ReleaseComObject(instance);
        }
    }
}
