using System;
using System.IO;
using System.Text;
using SmartSystemMenu.Native.Structs;
using SmartSystemMenu.Settings;
using SmartSystemMenu.Utils;
using static SmartSystemMenu.Native.Constants;
using static SmartSystemMenu.Native.Kernel32;
using static SmartSystemMenu.Native.User32;

namespace SmartSystemMenu
{
    static class WindowContentArea
    {
        private const string EdgeWindowClass = "Chrome_WidgetWin_1";
        private const string EdgeContentClass = "Chrome_RenderWidgetHostHWND";

        public static string GetExecutable(IntPtr handle)
        {
            if (GetWindowThreadProcessId(handle, out var processId) == 0)
            {
                return null;
            }
            if (Environment.OSVersion.Version.Major < 6)
            {
                using var process = SystemUtils.GetProcessByIdSafely(processId);
                return process?.MainModule?.FileName;
            }

            var processHandle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (processHandle == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                var executable = new StringBuilder(32768);
                var length = (uint)executable.Capacity;
                return QueryFullProcessImageName(processHandle, 0, executable, ref length) ? executable.ToString() : null;
            }
            finally
            {
                CloseHandle(processHandle);
            }
        }

        public static bool HasEdgePreset(IntPtr handle, string executable) =>
            string.Equals(Path.GetFileName(executable), "msedge.exe", StringComparison.OrdinalIgnoreCase) &&
            WindowUtils.GetClassName(handle) == EdgeWindowClass;

        public static int GetDpi(IntPtr handle)
        {
            if (Environment.OSVersion.Version >= new Version(10, 0, 14393))
            {
                var dpi = GetDpiForWindow(handle);
                if (dpi != 0)
                {
                    return (int)dpi;
                }
            }
            return ContentAreaProfile.DefaultDpi;
        }

        public static bool TryGetMonitorBounds(IntPtr handle, out Rect bounds)
        {
            var monitor = new MonitorInfo();
            monitor.Init();
            var activeMonitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
            bool found = activeMonitor != IntPtr.Zero && GetMonitorInfo(activeMonitor, ref monitor);
            bounds = monitor.rcMonitor;
            return found && IsValid(bounds);
        }

        public static bool IsFullscreen(IntPtr handle, Rect frame, Rect screen) =>
            !IsZoomed(handle) && Contains(frame, screen) &&
            (GetWindowLong(handle, GWL_STYLE) & WS_THICKFRAME) == 0;

        public static Rect Inset(Rect bounds, Rect offsets) => new Rect
        {
            Left = bounds.Left + offsets.Left,
            Top = bounds.Top + offsets.Top,
            Right = bounds.Right - offsets.Right,
            Bottom = bounds.Bottom - offsets.Bottom
        };

        public static bool IsValid(Rect bounds) => bounds.Width > 0 && bounds.Height > 0;

        public static bool Contains(Rect outer, Rect inner) =>
            outer.Left <= inner.Left && outer.Top <= inner.Top && outer.Right >= inner.Right && outer.Bottom >= inner.Bottom;

        public static bool TryGetEdgeOffsets(IntPtr handle, Rect frame, out Rect offsets)
        {
            // Chromium sizes this native child to the page viewport, after applying
            // browser chrome, split views, and the current monitor DPI.
            Rect page = default;
            long largestArea = 0;
            bool ambiguous = false;
            EnumChildWindows(handle, (child, _) =>
            {
                if (IsWindowVisible(child) && WindowUtils.GetClassName(child) == EdgeContentClass &&
                    GetWindowRect(child, out var rect))
                {
                    rect = new Rect
                    {
                        Left = Math.Max(rect.Left, frame.Left),
                        Top = Math.Max(rect.Top, frame.Top),
                        Right = Math.Min(rect.Right, frame.Right),
                        Bottom = Math.Min(rect.Bottom, frame.Bottom)
                    };
                    if (IsValid(rect))
                    {
                        long area = (long)rect.Width * rect.Height;
                        if (area > largestArea)
                        {
                            page = rect;
                            largestArea = area;
                            ambiguous = false;
                        }
                        else if (area == largestArea && !page.Equals(rect))
                        {
                            ambiguous = true;
                        }
                    }
                }
                return true;
            }, 0);

            offsets = new Rect
            {
                Left = page.Left - frame.Left,
                Top = page.Top - frame.Top,
                Right = frame.Right - page.Right,
                Bottom = frame.Bottom - page.Bottom
            };
            return largestArea > 0 && !ambiguous;
        }
    }
}
