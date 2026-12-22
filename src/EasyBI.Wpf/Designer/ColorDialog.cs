using System.Globalization;
using System.Runtime.InteropServices;

namespace EasyBI.Wpf.Designer;

/// <summary>The color picker of Windows, which WPF has no control for.</summary>
internal static class ColorDialog
{
    private const int RgbInit = 0x1, FullOpen = 0x2;

    // The custom colors of the dialog, kept while the application runs
    private static readonly int[] CustomColors = [.. Enumerable.Repeat(0xFFFFFF, 16)];

    /// <summary>The color the user picks, as #RRGGBB; null when they cancel.</summary>
    public static string? Pick(string? current)
    {
        // COLORREF is BGR
        var rgb = current is null ? 0x2E6BE6 : int.Parse(current.Substring(current.Length - 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var custom = GCHandle.Alloc(CustomColors, GCHandleType.Pinned);
        try
        {
            var choice = new ChooseColorOptions
            {
                Owner = GetActiveWindow(),
                Result = Swap(rgb),
                CustomColors = custom.AddrOfPinnedObject(),
                Flags = RgbInit | FullOpen,
            };
            choice.Size = Marshal.SizeOf(choice);
            return ChooseColor(ref choice) ? $"#{Swap(choice.Result):X6}" : null;
        }
        finally
        {
            custom.Free();
        }
    }

    private static int Swap(int color) => (color & 0xFF) << 16 | (color & 0xFF00) | (color >> 16 & 0xFF);

    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorOptions
    {
        public int Size;
        public IntPtr Owner;
        public IntPtr Instance;
        public int Result;
        public IntPtr CustomColors;
        public int Flags;
        public IntPtr Data;
        public IntPtr Hook;
        public IntPtr Template;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColor(ref ChooseColorOptions options);

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();
}
