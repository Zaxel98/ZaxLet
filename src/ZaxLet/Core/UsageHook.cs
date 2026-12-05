using System.Windows.Forms;

namespace ZaxLet;

/// <summary>Optional build hooks. Without an implementation compiled in, the compiler removes the calls.</summary>
public static partial class UsageHook
{
    public static void Hit(string feature) => OnHit(feature);
    public static void Start(ContextMenuStrip trayMenu) => OnStart(trayMenu);
    public static string UpdateBlock { get { string reason = null; OnUpdateBlock(ref reason); return reason; } }

    static partial void OnHit(string feature);
    static partial void OnStart(ContextMenuStrip trayMenu);
    static partial void OnUpdateBlock(ref string reason);
}
