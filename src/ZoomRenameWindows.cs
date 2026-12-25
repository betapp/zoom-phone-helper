using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    // Discover controls only within the selected meeting and windows opened for this rename.
    internal sealed class ZoomRenameWindows
    {
        private static readonly Regex MoreName = new Regex(
            @"^(?:…|\.\.\.|(?:Mehr|More(?: options| actions)?|Weitere Optionen|Weitere Aktionen)(?:[\s:.…].*)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> RenameNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Umbenennen", "Rename", "Teilnehmer umbenennen", "Rename participant", "Anzeigenamen ändern", "Change display name"
        };

        private static readonly HashSet<string> SaveNames = new HashSet<string>(RenameNames, StringComparer.OrdinalIgnoreCase)
        {
            "OK", "Save", "Speichern", "Ändern", "Change"
        };

        private readonly ZoomWindows windows = new ZoomWindows();
        private readonly HashSet<IntPtr> previouslyOpen;
        internal readonly ZoomParticipant Target;
        internal bool NativeDialogVisible { get; private set; }

        internal ZoomRenameWindows(ZoomParticipant target)
        {
            Target = target;
            previouslyOpen = new HashSet<IntPtr>(windows.TopLevel());
        }

        internal IEnumerable<IntPtr> Handles()
        {
            return windows.TopLevel().Where(window => window == Target.Meeting ||
                ZoomWindows.HasMeetingOwner(window, Target.Meeting) ||
                !previouslyOpen.Contains(window) && ZoomWindows.ProcessId(window) == Target.Owner)
                .SelectMany(window => new[] { window }.Concat(windows.Children(window)));
        }

        internal bool HasOpenRename()
        {
            return Handles().Any(window => ZoomWindows.IsZoomRenameWindow(window) ||
                ZoomWindows.IsZoomPopup(window, Target.Meeting) ||
                RenameNames.Contains(ZoomWindows.Caption(window).Split(',')[0].Trim()));
        }

        internal static ZoomActionControl FindMore(ZoomParticipant target, bool directOnly = false)
        {
            AutomationElement direct = FindDirectMore(target.Element, target.Phone);
            if (direct != null || directOnly)
                return direct == null ? null : new ZoomActionControl(target.Meeting, direct);

            // Hover actions can be nested or attached next to the list item.
            AutomationElement row = ZoomAccessibility.Snapshot(target.Element);
            if (!MatchesPhone(row, target.Phone))
                return null;
            var actions = ZoomAccessibility.Elements(row).Where(IsMore).Take(2).ToList();
            if (actions.Count > 0)
                return actions.Count == 1 ? new ZoomActionControl(target.Meeting, actions[0]) : null;

            AutomationElement parent = TreeWalker.RawViewWalker.GetParent(target.Element);
            if (parent == null)
                return null;
            Rect bounds = row.Cached.BoundingRectangle;
            if (bounds.IsEmpty)
                return null;
            AutomationElement nearby = ZoomAccessibility.Unique(ZoomAccessibility.Elements(ZoomAccessibility.Snapshot(parent)).Where(node =>
                IsMore(node) && WithinRow(node.Cached.BoundingRectangle, bounds)));
            return nearby == null ? null : new ZoomActionControl(target.Meeting, nearby);
        }

        internal static AutomationElement FindDirectMore(AutomationElement element, string expectedPhone)
        {
            AutomationElement row = ZoomAccessibility.WithChildren(element);
            if (!MatchesPhone(row, expectedPhone))
                return null;
            return ZoomAccessibility.Unique(ZoomAccessibility.Children(row).Where(IsMore));
        }

        // A clipped row may still expose its own invokable button. Never use a nearby
        // button, a sibling row or screen coordinates to open an offscreen caller's menu.
        internal static InvokePattern OffscreenOptions(ZoomParticipant target)
        {
            if (target.Identity == null || target.Owner == 0 || ZoomWindows.ProcessId(target.Meeting) != target.Owner)
                return null;
            var row = ZoomAccessibility.Snapshot(target.Element);
            if (ZoomAccessibility.Identity(row) != target.Identity || !row.Cached.IsEnabled ||
                !HasPhone(row, target.Phone))
                return null;

            var button = ZoomAccessibility.Unique(ZoomAccessibility.Elements(row).Where(node =>
                (node.Cached.ControlType == ControlType.Button || node.Cached.ControlType == ControlType.SplitButton) &&
                MoreName.IsMatch(ZoomAccessibility.Name(node))));
            object pattern;
            return button != null && button.Cached.IsEnabled && button.Current.ProcessId == target.Owner &&
                button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern) ? (InvokePattern)pattern : null;
        }

        private static bool MatchesPhone(AutomationElement row, string expectedPhone)
        {
            return !row.Cached.IsOffscreen && HasPhone(row, expectedPhone);
        }

        private static bool HasPhone(AutomationElement row, string expectedPhone)
        {
            var phone = ZoomPhoneNumber.Read(ZoomAccessibility.Name(row));
            return phone != null && phone.Value == expectedPhone;
        }

        private static bool WithinRow(Rect button, Rect row)
        {
            return !button.IsEmpty && row.Contains(new Point(button.Left + button.Width / 2, button.Top + button.Height / 2));
        }

        private static bool IsMore(AutomationElement node)
        {
            return !node.Cached.IsOffscreen && IsAction(node.Cached.ControlType) && MoreName.IsMatch(ZoomAccessibility.Name(node));
        }

        internal IEnumerable<ZoomActionControl> ReadParticipantMenu(IEnumerable<IntPtr> newHandles)
        {
            var opened = newHandles.Distinct().ToList();
            if (opened.Count == 1 && ZoomWindows.IsZoomPopup(opened[0], Target.Meeting))
            {
                // The click path rechecks the full popup before sending input.
                var item = ZoomAccessibility.Attempt(() => FindDirectRename(AutomationElement.FromHandle(opened[0])));
                if (item != null)
                {
                    yield return new ZoomActionControl(opened[0], item);
                    yield break;
                }
            }

            var seen = new HashSet<string>();
            foreach (IntPtr window in opened)
            {
                var root = ZoomAccessibility.Attempt(() => ZoomAccessibility.Snapshot(window));
                if (root == null)
                    continue;
                foreach (var item in ZoomAccessibility.Elements(root).Where(IsRenameAction))
                {
                    string id = ZoomAccessibility.Identity(item);
                    if (id == null || seen.Add(id))
                        yield return new ZoomActionControl(window, item);
                }
            }
        }

        internal static AutomationElement FindDirectRename(AutomationElement popup)
        {
            var menu = ZoomAccessibility.WithChildren(popup);
            return ZoomAccessibility.Unique(ZoomAccessibility.Children(menu).Where(item =>
                item.Cached.ControlType == ControlType.MenuItem && IsRenameAction(item)));
        }

        internal static AutomationElement FindPopupRename(IntPtr popup)
        {
            var root = ZoomAccessibility.Snapshot(popup);
            return ZoomAccessibility.Unique(ZoomAccessibility.Elements(root).Where(IsRenameAction));
        }

        private static bool IsRenameAction(AutomationElement item)
        {
            return !item.Cached.IsOffscreen && item.Cached.IsEnabled && IsAction(item.Cached.ControlType) &&
                RenameNames.Contains(CommandName(item));
        }

        internal ZoomRenameDialog FindDialog()
        {
            var dialogs = Handles().Where(ZoomWindows.IsZoomRenameWindow).Distinct().Take(2).ToList();
            NativeDialogVisible = dialogs.Count != 0;
            return dialogs.Count == 1 ? ReadDialog(dialogs[0]) : null;
        }

        internal static ZoomRenameDialog ReadDialog(IntPtr window)
        {
            var root = ZoomAccessibility.Attempt(() => ZoomAccessibility.Snapshot(window));
            if (root == null)
                return null;

            var contents = ZoomAccessibility.Elements(root).Where(node => !node.Cached.IsOffscreen).ToList();
            var edit = ZoomAccessibility.Unique(contents.Where(IsNameField));
            var save = ZoomAccessibility.Unique(contents.Where(node => IsAction(node.Cached.ControlType) &&
                SaveNames.Contains(CommandName(node))));
            return edit == null || save == null ? null : new ZoomRenameDialog(window, root, edit, save);
        }

        private static bool IsNameField(AutomationElement node)
        {
            ControlType type = node.Cached.ControlType;
            return (type == ControlType.Edit || type == ControlType.Custom) &&
                Equals(node.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty, true), true);
        }

        private static string CommandName(AutomationElement node)
        {
            return ZoomAccessibility.Name(node).Split(new[] { '\t', '\r', '\n' }, 2)[0]
                .Trim().TrimStart('&').TrimEnd('.', '…').Trim();
        }

        private static bool IsAction(ControlType type)
        {
            return type == ControlType.Button || type == ControlType.MenuItem || type == ControlType.SplitButton;
        }
    }

    internal sealed class ZoomActionControl
    {
        internal readonly IntPtr Window;
        internal readonly AutomationElement Element;

        internal ZoomActionControl(IntPtr window, AutomationElement element) { Window = window; Element = element; }
    }

    internal sealed class ZoomRenameDialog
    {
        internal readonly IntPtr Window;
        internal readonly AutomationElement Edit;
        internal readonly AutomationElement Save;
        private readonly string rootIdentity;

        internal ZoomRenameDialog(IntPtr window, AutomationElement root, AutomationElement edit, AutomationElement save)
        {
            Window = window;
            rootIdentity = ZoomAccessibility.Identity(root);
            Edit = edit;
            Save = save;
        }

        internal ZoomRenameDialog Refresh()
        {
            if (rootIdentity == null || !ZoomWindows.IsZoomRenameWindow(Window))
                return null;
            var current = ZoomRenameWindows.ReadDialog(Window);
            return current != null && current.rootIdentity == rootIdentity ? current : null;
        }
    }
}
