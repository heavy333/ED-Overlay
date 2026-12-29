using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]

namespace EDOverlay.Vision;

// A single native TessBaseAPI per worker, one page at a time. No shell process or temporary bitmaps.
internal sealed class Ocr : SafeHandleZeroOrMinusOneIsInvalid
{
    private const string Lib = "edoverlay-ocr.dll";
    private const CallingConvention C = CallingConvention.Cdecl;
    private string? lastAlphabet;
    public const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-. '";
    [DllImport(Lib, CallingConvention = C)] private static extern nint TessBaseAPICreate();
    [DllImport(Lib, CallingConvention = C)] private static extern void TessBaseAPIDelete(nint h);
    [DllImport(Lib, CallingConvention = C)]
    private static extern int TessBaseAPIInit5(nint h,
        byte[] data, int size, [MarshalAs(UnmanagedType.LPUTF8Str)] string lang, int mode,
        nint configs, int configCount, nint vars, nint values, nuint varCount, int nonDebugOnly);
    [DllImport(Lib, CallingConvention = C)] private static extern nint TessVersion();
    [DllImport(Lib, CallingConvention = C)] private static extern int TessBaseAPISetVariable(nint h, string name, string value);
    [DllImport(Lib, CallingConvention = C)] private static extern void TessBaseAPISetPageSegMode(nint h, int mode);
    [DllImport(Lib, CallingConvention = C)] private static extern void TessBaseAPISetImage(nint h, byte[] bytes, int width, int height, int depth, int stride);
    [DllImport(Lib, CallingConvention = C)] private static extern void TessBaseAPISetSourceResolution(nint h, int dpi);
    [DllImport(Lib, CallingConvention = C)] private static extern nint TessBaseAPIGetUTF8Text(nint h);
    [DllImport(Lib, CallingConvention = C)] private static extern void TessBaseAPIClear(nint h);
    [DllImport(Lib, CallingConvention = C)] private static extern void TessDeleteText(nint ptr);
    internal static string Version => Marshal.PtrToStringUTF8(TessVersion()) ?? "";

    private static byte[] English()
    {
        // Feed the native API directly. No TESSDATA_PREFIX or assumption about the
        // encoding of a player's Windows username, working directory or install path.
        using var source = typeof(Ocr).Assembly.GetManifestResourceStream("eng.traineddata")
            ?? throw new InvalidDataException("Missing English recognition data.");
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)source.Length));
        source.ReadExactly(bytes);
        return bytes;
    }

    internal Ocr() : base(true)
    {
        var english = English();
        SetHandle(TessBaseAPICreate());
        if (IsInvalid || TessBaseAPIInit5(handle, english, english.Length, "eng", 1, 0, 0, 0, 0, 0, 0) != 0)
            throw new InvalidOperationException("The bundled English OCR data could not be opened.");
        TessBaseAPISetVariable(handle, "debug_file", "NUL");
        TessBaseAPISetVariable(handle, "classify_enable_learning", "0");
    }
    public string Read(Gray page, int mode = 7, string alphabet = "")
    {
        ObjectDisposedException.ThrowIf(IsClosed, this);
        if (alphabet != lastAlphabet)
        {
            TessBaseAPISetVariable(handle, "tessedit_char_whitelist", alphabet);
            lastAlphabet = alphabet;
        }
        TessBaseAPISetPageSegMode(handle, mode);
        TessBaseAPISetImage(handle, page.Bytes, page.Width, page.Height, 1, page.Width);
        TessBaseAPISetSourceResolution(handle, 300);
        nint ptr = TessBaseAPIGetUTF8Text(handle);
        try { return Marshal.PtrToStringUTF8(ptr)?.Trim() ?? ""; }
        finally
        {
            if (ptr != 0) TessDeleteText(ptr);
            TessBaseAPIClear(handle);
            GC.KeepAlive(this);
        }
    }
    protected override bool ReleaseHandle() { TessBaseAPIDelete(handle); return true; }
}
