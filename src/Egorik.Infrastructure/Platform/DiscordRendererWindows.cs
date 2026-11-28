using System.Runtime.InteropServices;
using System.Text;
using Accessibility;

namespace Egorik.Infrastructure.Platform;

internal static class DiscordRendererWindows
{
    private const uint ClientObjectId = unchecked((uint)-4); // OBJID_CLIENT
    private static readonly Guid AccessibleInterfaceId = new("618736e0-3c3d-11cf-810c-00aa00389b71");

    public static IReadOnlyList<nint> Find(nint discordWindow, int processId)
    {
        if (discordWindow == 0)
        {
            return [];
        }

        var renderers = new List<nint>();
        var className = new StringBuilder(128);
        EnumChildWindows(discordWindow, (window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == processId && GetClassName(window, className, className.Capacity) > 0 &&
                className.ToString().StartsWith("Chrome_RenderWidgetHostHWND", StringComparison.Ordinal))
            {
                renderers.Add(window);
            }

            return true;
        }, 0);
        return renderers;
    }

    public static void RequestAccessibility(nint renderer)
    {
        // Reading an extended MSAA property tells Chromium that a client needs the web contents tree.
        if (AccessibleObjectFromWindow(renderer, ClientObjectId, AccessibleInterfaceId, out var accessible) == 0 &&
            accessible != 0)
        {
            try
            {
                var client = (IAccessible)Marshal.GetObjectForIUnknown(accessible);
                try
                {
                    _ = client.get_accDefaultAction(0);
                }
                finally
                {
                    Marshal.ReleaseComObject(client);
                }
            }
            finally
            {
                Marshal.Release(accessible);
            }
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint parent, EnumWindowsCallback callback, nint parameter);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassName(nint window, StringBuilder className, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("oleacc.dll", ExactSpelling = true)]
    private static extern int AccessibleObjectFromWindow(nint window, uint objectId, in Guid interfaceId, out nint accessible);

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnumWindowsCallback(nint window, nint parameter);
}
