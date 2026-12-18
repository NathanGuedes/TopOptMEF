using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TopOptUI.Themes;

// Ativa/desativa o modo escuro da barra de título nativa do Windows via DWM
// (atributo 20 no Windows 10 20H1+/11; fallback para atributo 19 em builds anteriores do Windows 10).
internal static class WindowTitleBarTheme
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;

    public static void Apply(Window window, bool useDarkMode)
    {
        ArgumentNullException.ThrowIfNull(window);

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        try
        {
            var valor = useDarkMode ? 1 : 0;
            var hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref valor, sizeof(int));
            if (hr != 0)
                hr = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref valor, sizeof(int));

            if (hr != 0)
                Trace.TraceWarning($"DwmSetWindowAttribute retornou 0x{hr:X8} ao aplicar barra de título.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Trace.TraceWarning($"DWM indisponível para aplicar barra de título escura. ({ex.Message})");
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
}
