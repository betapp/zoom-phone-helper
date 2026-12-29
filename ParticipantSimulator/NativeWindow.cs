using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ParticipantSimulator
{
    // The helper examines the native class and root owner of each top-level window.
    // Keep WPF's generated HwndSource class inside that frame.
    internal sealed class NativeWindow : IDisposable
    {
        private const uint Caption = 0x00C00000, SystemMenu = 0x00080000, Minimize = 0x00020000;
        private const uint Popup = 0x80000000, Border = 0x00800000, ClipChildren = 0x02000000;
        private const int Child = 0x40000000, Visible = 0x10000000;
        private const int ClassAlreadyExists = 1410;
        private static readonly IntPtr Module = GetModuleHandle(null);
        private static readonly WindowProc Procedure = Dispatch;
        private static readonly Dictionary<IntPtr, NativeWindow> Windows = new Dictionary<IntPtr, NativeWindow>();
        private HwndSource source;

        internal IntPtr Handle { get; private set; }
        internal event Action Closed;
        internal event Action<int> Wheel;

        internal NativeWindow(string className, string title, int width, int height,
            FrameworkElement content, IntPtr owner, bool popup, bool paired = false)
        {
            var type = new WindowClass
            {
                Size = Marshal.SizeOf(typeof(WindowClass)),
                Procedure = Procedure,
                Instance = Module,
                Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)),
                ClassName = className
            };
            if (RegisterClassEx(ref type) == 0 && Marshal.GetLastWin32Error() != ClassAlreadyExists)
                throw new Win32Exception();

            var monitor = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(owner, 1), ref monitor))
                throw new Win32Exception();
            Bounds anchor;
            if (owner == IntPtr.Zero || !GetWindowRect(owner, out anchor))
                anchor = monitor.Work;
            uint style = ClipChildren | (popup ? Border : Caption | SystemMenu);
            style |= owner == IntPtr.Zero ? Minimize : Popup;

            // Create on the destination monitor so its DPI includes the correct frame metrics.
            Handle = CreateWindowEx(0, className, title, style, monitor.Work.Left, monitor.Work.Top,
                width, height, owner, IntPtr.Zero, Module, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new Win32Exception();
            Windows.Add(Handle, this);
            try
            {
                uint dpi = GetDpiForWindow(Handle);
                var frame = new Bounds
                {
                    Right = (int)Math.Ceiling(width * dpi / 96.0),
                    Bottom = (int)Math.Ceiling(height * dpi / 96.0)
                };
                if (!AdjustWindowRectExForDpi(ref frame, style, false, 0, dpi))
                    throw new Win32Exception();
                int w = Math.Min(frame.Width, monitor.Work.Width);
                int h = Math.Min(frame.Height, monitor.Work.Height);
                int left = anchor.Left + (anchor.Width - w) / 2;
                if (paired) left += (int)(255 * dpi / 96);
                int x = Math.Max(monitor.Work.Left, Math.Min(monitor.Work.Right - w, left));
                int y = Math.Max(monitor.Work.Top, Math.Min(monitor.Work.Bottom - h, anchor.Top + (anchor.Height - h) / 2));
                Bounds client;
                if (!MoveWindow(Handle, x, y, w, h, false) || !GetClientRect(Handle, out client))
                    throw new Win32Exception();
                source = new HwndSource(new HwndSourceParameters(className + ".Content", client.Width, client.Height)
                {
                    ParentWindow = Handle,
                    WindowStyle = Child | Visible
                });
                source.RootVisual = content;
            }
            catch
            {
                Close();
                throw;
            }
        }

        internal void Show() { ShowWindow(Handle, 5); }

        internal void Close()
        {
            if (Handle != IntPtr.Zero && !DestroyWindow(Handle))
                throw new Win32Exception();
        }

        public void Dispose() { Close(); }

        private static IntPtr Dispatch(IntPtr window, int message, IntPtr wParam, IntPtr lParam)
        {
            const int size = 0x0005, setFocus = 0x0007, ncDestroy = 0x0082, dpiChanged = 0x02E0;
            NativeWindow host;
            if (Windows.TryGetValue(window, out host))
            {
                switch (message)
                {
                    case 0x020a:
                        if (host.Wheel == null) break;
                        host.Wheel((short)(wParam.ToInt64() >> 16));
                        return IntPtr.Zero;
                    case setFocus:
                        if (host.source != null) SetFocus(host.source.Handle);
                        return IntPtr.Zero;
                    case size:
                        Bounds client;
                        if (host.source != null && GetClientRect(window, out client))
                            MoveWindow(host.source.Handle, 0, 0, client.Width, client.Height, true);
                        return IntPtr.Zero;
                    case dpiChanged:
                        var frame = (Bounds)Marshal.PtrToStructure(lParam, typeof(Bounds));
                        MoveWindow(window, frame.Left, frame.Top, frame.Width, frame.Height, true);
                        return IntPtr.Zero;
                    case ncDestroy:
                        Windows.Remove(window);
                        host.Handle = IntPtr.Zero;
                        if (host.source != null) host.source.Dispose();
                        if (host.Closed != null) host.Closed();
                        break;
                }
            }
            return DefWindowProc(window, message, wParam, lParam);
        }

        private delegate IntPtr WindowProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            internal int Size, Style;
            internal WindowProc Procedure;
            internal int ClassExtra, WindowExtra;
            internal IntPtr Instance, Icon, Cursor, Background, MenuName;
            internal string ClassName;
            internal IntPtr SmallIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds
        {
            internal int Left, Top, Right, Bottom;
            internal int Width { get { return Right - Left; } }
            internal int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal Bounds Monitor, Work;
            internal int Flags;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WindowClass type);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint exStyle, string type, string title, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, int fallback);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AdjustWindowRectExForDpi(ref Bounds rect, uint style, bool menu, uint exStyle, uint dpi);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetClientRect(IntPtr window, out Bounds bounds);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr window);
    }
}
