using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace ZoomHelper
{
    internal sealed class ZoomWindows
    {
        private readonly Dictionary<uint, bool> windowOwners = new Dictionary<uint, bool>();
        private readonly ZoomProcessFilter filter = new ZoomProcessFilter();

        private const ushort ControlKey = 0x11;
        private const ushort SelectAllKey = 0x41;
        private const uint KeyUp = 0x0002;
        private const uint UnicodeKey = 0x0004;

        internal bool IsRunning() { return filter.IsRunning(); }

        internal List<IntPtr> TopLevel()
        {
            var windows = new List<IntPtr>();
            EnumWindows(delegate(IntPtr window, IntPtr parameter)
            {
                if (IsVisibleZoomWindow(window) && !IsIconic(window))
                    windows.Add(window);
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        internal List<IntPtr> Children(IntPtr parent)
        {
            var windows = new List<IntPtr>();
            EnumChildWindows(parent, delegate(IntPtr window, IntPtr parameter)
            {
                if (IsVisibleZoomWindow(window))
                    windows.Add(window);
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        private bool IsVisibleZoomWindow(IntPtr window)
        {
            if (!IsWindowVisible(window))
                return false;
            uint owner = ProcessId(window);
            bool zoom;
            if (!windowOwners.TryGetValue(owner, out zoom))
            {
                zoom = filter.Matches(owner);
                windowOwners.Add(owner, zoom);
            }
            return zoom;
        }

        internal static IntPtr ForegroundWindow { get { return GetForegroundWindow(); } }

        internal static IntPtr WindowAbove(IntPtr window)
        {
            const uint previousWindow = 3;
            return GetWindow(window, previousWindow);
        }

        internal static Rect VisibleBounds(IntPtr window)
        {
            if (!IsWindowVisible(window) || IsIconic(window))
                return Rect.Empty;

            const int cloaked = 14;
            int hidden;
            if (DwmGetWindowAttribute(window, cloaked, out hidden, sizeof(int)) == 0 && hidden != 0)
                return Rect.Empty;

            const int extendedFrameBounds = 9;
            NativeRect bounds;
            if (DwmGetWindowAttribute(window, extendedFrameBounds, out bounds, Marshal.SizeOf(typeof(NativeRect))) != 0 &&
                !GetWindowRect(window, out bounds))
                return Rect.Empty;
            return bounds.Right > bounds.Left && bounds.Bottom > bounds.Top
                ? new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top)
                : Rect.Empty;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            internal int Left, Top, Right, Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        internal static uint ProcessId(IntPtr window)
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            return owner;
        }

        internal static string Caption(IntPtr window)
        {
            var title = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            return title.ToString();
        }

        // Zoom's selection-only list has no HWND or ScrollPattern. Send the wheel
        // directly to its meeting, without moving the pointer or activating a window.
        internal static bool ScrollParticipantList(IntPtr meeting, uint owner, Rect area, int direction)
        {
            if (owner == 0 || area.IsEmpty || area.Width < 40 || area.Height < 60 ||
                !HasClass(meeting, "ConfMultiTabContentWndClass") || !VisibleBounds(meeting).Contains(area))
                return false;

            // Stay inside the row, away from the scrollbar and centred dialogs.
            var point = new NativePoint { X = (int)(area.Left + area.Width / 5), Y = (int)(area.Top + area.Height / 2) };
            if (point.X < short.MinValue || point.X > short.MaxValue || point.Y < short.MinValue || point.Y > short.MaxValue)
                return false;
            var position = new IntPtr((point.Y << 16) | (point.X & 0xffff));
            var delta = new IntPtr((direction < 0 ? -120 : 120) << 16);
            const uint mouseWheel = 0x020A;
            const uint abortIfHungOrClosed = 0x22;
            IntPtr ignored;
            IntPtr hit = WindowFromPhysicalPoint(point);
            return ProcessId(meeting) == owner && ProcessId(hit) == owner && GetAncestor(hit, 2) == meeting &&
                SendMessageTimeout(meeting, mouseWheel, delta, position, abortIfHungOrClosed, 250, out ignored) != IntPtr.Zero;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPhysicalPoint(NativePoint point);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        internal static bool IsZoomPopup(IntPtr window, IntPtr meeting)
        {
            return window != meeting && IsRelated(window, meeting) && IsWindowVisible(window) &&
                HasClass(window, "WCN_ModelessWnd");
        }

        internal static bool IsZoomRenameWindow(IntPtr window)
        {
            return IsWindowVisible(window) && HasClass(window, "zChangeNameWndClass");
        }

        private static bool HasClass(IntPtr window, string expected)
        {
            var className = new StringBuilder(64);
            GetClassName(window, className, className.Capacity);
            return className.ToString() == expected;
        }

        private static bool IsRelated(IntPtr window, IntPtr meeting)
        {
            return window != IntPtr.Zero && meeting != IntPtr.Zero &&
                (window == meeting || (ProcessId(window) == ProcessId(meeting) && HasMeetingOwner(window, meeting)));
        }

        internal static bool HasMeetingOwner(IntPtr window, IntPtr meeting)
        {
            if (window == IntPtr.Zero || meeting == IntPtr.Zero)
                return false;

            IntPtr owner = GetAncestor(meeting, 3);
            return owner != IntPtr.Zero && GetAncestor(window, 3) == owner;
        }

        internal static bool BringToFront(IntPtr window)
        {
            if (!IsRelated(GetForegroundWindow(), window))
                SetForegroundWindow(window);
            return IsRelated(GetForegroundWindow(), window);
        }

        private static bool IsForegroundRelated(IntPtr meeting, IntPtr window)
        {
            IntPtr foreground = GetForegroundWindow();
            return IsRelated(foreground, meeting) || IsRelated(foreground, window);
        }

        internal static IntPtr TopWindowAt(Point point)
        {
            return GetAncestor(WindowFromPoint(new NativePoint { X = (int)point.X, Y = (int)point.Y }), 2);
        }

        internal static bool MovePointerToMenu(IntPtr meeting, IntPtr window, Point point)
        {
            if (!IsForegroundRelated(meeting, window))
                return false;

            var screenPoint = new NativePoint { X = (int)point.X, Y = (int)point.Y };
            return IsRelated(GetAncestor(WindowFromPoint(screenPoint), 2), window) &&
                SetCursorPos(screenPoint.X, screenPoint.Y);
        }

        internal static bool MovePointerTo(IntPtr window, Point point)
        {
            if (!BringToFront(window))
                return false;
            var screenPoint = new NativePoint { X = (int)point.X, Y = (int)point.Y };
            return IsRelated(GetAncestor(WindowFromPoint(screenPoint), 2), window) &&
                SetCursorPos(screenPoint.X, screenPoint.Y);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            internal int X;
            internal int Y;
        }

        internal static bool ClickPointer()
        {
            var input = new[]
            {
                new NativeInput { Data = new InputEvent { Mouse = new MouseEvent { Flags = 0x0002 } } },
                new NativeInput { Data = new InputEvent { Mouse = new MouseEvent { Flags = 0x0004 } } }
            };
            return SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(NativeInput))) == input.Length;
        }

        internal static bool ReplaceFocusedText(IntPtr window, string name)
        {
            var input = new List<NativeInput>
            {
                KeyboardInput(ControlKey, 0, 0),
                KeyboardInput(SelectAllKey, 0, 0),
                KeyboardInput(SelectAllKey, 0, KeyUp),
                KeyboardInput(ControlKey, 0, KeyUp)
            };
            foreach (char character in name)
            {
                if (char.IsControl(character))
                    return false;
                input.Add(KeyboardInput(0, character, UnicodeKey));
                input.Add(KeyboardInput(0, character, UnicodeKey | KeyUp));
            }

            if (GetForegroundWindow() != window || ModifierIsDown())
                return false;

            int inputSize = Marshal.SizeOf(typeof(NativeInput));
            uint sent = SendInput((uint)input.Count, input.ToArray(), inputSize);
            if (sent > 0 && sent < 4)
                SendInput(2, new[] { KeyboardInput(SelectAllKey, 0, KeyUp), KeyboardInput(ControlKey, 0, KeyUp) }, inputSize);
            return sent == input.Count;
        }

        private static bool ModifierIsDown()
        {
            foreach (int key in new[] { 0x10, ControlKey, 0x12, 0x5B, 0x5C })
            {
                if ((GetAsyncKeyState(key) & 0x8000) != 0)
                    return true;
            }
            return false;
        }

        private static NativeInput KeyboardInput(ushort key, ushort character, uint flags)
        {
            return new NativeInput
            {
                Type = 1,
                Data = new InputEvent { Keyboard = new KeyboardEvent { Key = key, Character = character, Flags = flags } }
            };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeInput
        {
            internal uint Type;
            internal InputEvent Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputEvent
        {
            [FieldOffset(0)]
            internal MouseEvent Mouse;
            [FieldOffset(0)]
            internal KeyboardEvent Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardEvent
        {
            internal ushort Key;
            internal ushort Character;
            internal uint Flags;
            internal uint Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseEvent
        {
            internal int X;
            internal int Y;
            internal uint Data;
            internal uint Flags;
            internal uint Time;
            internal UIntPtr ExtraInfo;
        }

        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool EnumWindowCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int length);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint point);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, [In] NativeInput[] input, int size);
    }
}
