using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ParticipantSimulator
{
    // A native fragment can distinguish "first child" from "next sibling".
    // A normal WPF ItemsControlAutomationPeer always derives both from one list.
    internal sealed class ClippedListHost : HwndHost
    {
        private readonly ParticipantList list;
        private HwndSource source;
        private Root root;

        internal ClippedListHost(ParticipantList list)
        {
            this.list = list;
            ScrollViewer.SetCanContentScroll(list, false);
        }

        // The child HWND already supplies its own provider. A second WPF
        // bridge here makes UI Automation visit the surrounding panel again.
        protected override AutomationPeer OnCreateAutomationPeer() { return null; }

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            source = new HwndSource(new HwndSourceParameters("ParticipantList", 372, 194)
            {
                ParentWindow = parent.Handle,
                WindowStyle = 0x50000000
            });
            source.RootVisual = list;
            return new HandleRef(this, source.Handle);
        }

        protected override void DestroyWindowCore(HandleRef window)
        {
            root = null;
            source.Dispose();
            source = null;
        }

        protected override IntPtr WndProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x003d && (int)lParam.ToInt64() == AutomationInteropProvider.RootObjectId && source != null)
            {
                if (root == null) root = new Root(list.Provider(), window);
                handled = true;
                return AutomationInteropProvider.ReturnRawElementProvider(window, wParam, lParam, root);
            }
            if (message == 0x020a && source != null)
            {
                list.ScrollWheel((short)(wParam.ToInt64() >> 16));
                handled = true;
            }
            return base.WndProc(window, message, wParam, lParam, ref handled);
        }

        private sealed class Root : Fragment, IRawElementProviderFragmentRoot
        {
            private readonly IntPtr handle;
            internal Root(IRawElementProviderFragment peer, IntPtr handle) : base(peer, null)
            {
                this.handle = handle;
            }

            public override IRawElementProviderSimple HostRawElementProvider
            {
                get { return AutomationInteropProvider.HostProviderFromHandle(handle); }
            }

            public IRawElementProviderFragment GetFocus() { return null; }
            public IRawElementProviderFragment ElementProviderFromPoint(double x, double y) { return this; }
        }

        private class Fragment : IRawElementProviderFragment
        {
            private readonly IRawElementProviderFragment peer;
            private readonly Root list;

            internal Fragment(IRawElementProviderFragment peer, Root root)
            {
                this.peer = peer;
                list = root ?? (Root)this;
            }

            public IRawElementProviderFragment Navigate(NavigateDirection direction)
            {
                if (this == list && direction != NavigateDirection.FirstChild) return null;
                if (this != list && direction == NavigateDirection.Parent) return list;
                var next = peer.Navigate(direction);
                if (next == null) return null;
                if (this != list && (direction == NavigateDirection.FirstChild || direction == NavigateDirection.LastChild))
                    return next;

                // In Zoom the first row is never skipped. Once it scrolls out of
                // view, a new enumeration is empty but a retained row still works.
                var visible = Rect.Intersect(next.BoundingRectangle, list.BoundingRectangle);
                return visible.IsEmpty || visible.Height <= 0 ? null : new Fragment(next, list);
            }

            public int[] GetRuntimeId() { return this == list ? null : peer.GetRuntimeId(); }
            public IRawElementProviderFragmentRoot FragmentRoot { get { return list; } }
            public Rect BoundingRectangle { get { return peer.BoundingRectangle; } }
            public ProviderOptions ProviderOptions { get { return ProviderOptions.ServerSideProvider | ProviderOptions.UseComThreading; } }
            public virtual IRawElementProviderSimple HostRawElementProvider { get { return null; } }
            public IRawElementProviderSimple[] GetEmbeddedFragmentRoots() { return null; }
            public void SetFocus() { peer.SetFocus(); }
            public object GetPatternProvider(int patternId) { return peer.GetPatternProvider(patternId); }
            public object GetPropertyValue(int propertyId) { return peer.GetPropertyValue(propertyId); }
        }
    }
}
