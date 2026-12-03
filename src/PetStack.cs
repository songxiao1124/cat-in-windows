using System;
using System.Runtime.InteropServices;

namespace CatInWindows
{
    internal static class PetStack
    {
        // A second topmost window can move above a topmost pet later. Only
        // reorder when a visible foreign window actually overlaps its bounds.
        internal static void EnsureTopmost(IntPtr pet)
        {
            const int exStyle = -20, wsExTopmost = 0x8;
            const uint previous = 3, keepSizePositionAndFocus = 0x13;
            if ((Native.GetWindowLong(pet, exStyle) & wsExTopmost) != 0)
            {
                Native.Rect bounds;
                if (!Native.GetWindowRect(pet, out bounds)) return;
                uint owner;
                GetWindowThreadProcessId(pet, out owner);
                IntPtr other = GetWindow(pet, previous);
                for (int count = 0; other != IntPtr.Zero && count < 256; ++count)
                {
                    uint process;
                    Native.Rect r;
                    if (IsWindowVisible(other) && !IsIconic(other) &&
                        GetWindowThreadProcessId(other, out process) != 0 && process != owner &&
                        Native.GetWindowRect(other, out r) && r.Left < bounds.Right && r.Right > bounds.Left &&
                        r.Top < bounds.Bottom && r.Bottom > bounds.Top)
                    {
                        Native.SetWindowPos(pet, new IntPtr(-1), 0, 0, 0, 0, keepSizePositionAndFocus);
                        return;
                    }
                    other = GetWindow(other, previous);
                }
                return;
            }
            Native.SetWindowPos(pet, new IntPtr(-1), 0, 0, 0, 0, keepSizePositionAndFocus);
        }

        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    }
}
