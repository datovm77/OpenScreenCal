using System.Runtime.InteropServices;

namespace SoftCal.Windows.Patches;

// Opt in only the current private overlay worker. Nothing persists after the thread exits.
internal static class Eco21
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Version,ControlMask,StateMask; }
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadInformation(nint thread,int kind,in State state,uint size);
    internal static bool Request()
    {
        var state=new State{Version=1,ControlMask=1,StateMask=1};
        return SetThreadInformation(GetCurrentThread(),3,in state,12);
    }
}
