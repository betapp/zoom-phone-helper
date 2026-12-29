using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal enum ZoomWindowPresence { NotRunning, Hidden, Visible }

    internal sealed class ZoomParticipantScan
    {
        private static readonly Regex PanelName = new Regex(
            @"^(?:Teilnehmer(?:liste)?|Teilnehmende|Participants?(?: List| Panel)?|Manage Participants)(?:\s*[:–-]?\s*(?:\((?<count>\d+)\)|(?<count>\d+)))?(?:,.*)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly OrCondition PanelControls = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tree),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataGrid),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Header),
            new PropertyCondition(AutomationElement.IsItemContainerPatternAvailableProperty, true));

        private readonly Dictionary<IntPtr, List<AutomationElement>> panels = new Dictionary<IntPtr, List<AutomationElement>>();
        private readonly Dictionary<IntPtr, List<DisplayRow>> displayRows = new Dictionary<IntPtr, List<DisplayRow>>();
        private readonly HashSet<string> panelIds = new HashSet<string>(StringComparer.Ordinal);
        private static volatile PanelLocation lastPanel;
        private PanelLocation singlePanel;
        internal readonly List<ZoomParticipant> Participants = new List<ZoomParticipant>();
        internal string Status { get; set; }
        internal ZoomWindowPresence WindowPresence { get; private set; }
        internal bool HasParticipantList { get { return panels.Count != 0; } }
        internal bool AllowsRename { get; private set; }
        internal ZoomPulseTarget PulseTarget { get; set; }

        internal ZoomParticipantScan(bool allowsRename = true, ZoomWindowPresence windowPresence = ZoomWindowPresence.Visible)
        {
            AllowsRename = allowsRename;
            WindowPresence = windowPresence;
        }

        internal static ZoomWindowPresence Probe()
        {
            var zoom = new ZoomWindows();
            if (zoom.TopLevel().Count > 0)
                return ZoomWindowPresence.Visible;
            return zoom.IsRunning() ? ZoomWindowPresence.Hidden : ZoomWindowPresence.NotRunning;
        }

        // Only completed checks reset the viewport. The intermediate reads that verify a
        // rename must leave the participant row and its open menu in place.
        internal static ZoomParticipantScan ReadAndScrollToTop()
        {
            var scan = Read();
            scan.ScrollToTop();
            return scan;
        }

        internal void ScrollToTop()
        {
            foreach (var panel in panels)
                foreach (var list in panel.Value)
                    ZoomParticipantRows.ScrollToTop(list, panel.Key);
        }

        internal static ZoomParticipantScan Read()
        {
            var scan = new ZoomParticipantScan();
            var zoom = new ZoomWindows();
            List<IntPtr> windows = zoom.TopLevel();
            if (windows.Count == 0)
            {
                lastPanel = null;
                bool running = zoom.IsRunning();
                scan.WindowPresence = running ? ZoomWindowPresence.Hidden : ZoomWindowPresence.NotRunning;
                scan.Status = Localize.Get(running ? "ZoomRunningWithoutWindow" : "ZoomNotRunning");
                return scan;
            }

            bool contentAvailable = false;
            PanelLocation previous = lastPanel;
            if (previous == null || !scan.TryReadKnownPanel(previous, windows))
            {
                foreach (IntPtr window in windows)
                {
                    scan.ReadWindow(window, window, ref contentAvailable);
                    if (!scan.panels.ContainsKey(window))
                    {
                        foreach (IntPtr child in zoom.Children(window))
                            scan.ReadWindow(child, window, ref contentAvailable);
                    }
                }
            }

            // Reuse only the location. Never reuse names, counts or participants across checks.
            if (scan.singlePanel != null)
                scan.singlePanel.Windows = windows;
            lastPanel = scan.AllowsRename ? scan.singlePanel : null;

            int count = scan.Participants.Count;
            if (!scan.AllowsRename)
                scan.Status = Localize.Get("FoundPartialList");
            else if (count > 0)
                scan.Status = Localize.Format("FoundPhoneParticipants", count);
            else if (scan.HasParticipantList)
                scan.Status = Localize.Get("NoReadablePhoneSuffix");
            else
                scan.Status = Localize.Get(contentAvailable ? "OpenParticipantList" : "UnreadableWindowContent");
            scan.PulseTarget = scan.FindPulseTarget(windows);
            return scan;
        }

        private ZoomPulseTarget FindPulseTarget(List<IntPtr> windows)
        {
            var visiblePanels = panels.Where(pair => pair.Value.Any(panel => !panel.Cached.IsOffscreen))
                .Select(pair => pair.Key).ToList();
            List<IntPtr> candidates = visiblePanels.Count > 0 ? visiblePanels : windows;
            IntPtr target = candidates.Count == 1 ? candidates[0] : ZoomWindows.ForegroundWindow;
            if (!candidates.Contains(target))
                return null;

            Rect frame = ZoomWindows.VisibleBounds(target);
            if (frame.IsEmpty)
                return null;
            List<AutomationElement> found;
            var regions = panels.TryGetValue(target, out found)
                ? found.Where(panel => !panel.Cached.IsOffscreen).Select(panel => panel.Cached.BoundingRectangle)
                : Enumerable.Empty<Rect>();
            return new ZoomPulseTarget(target, frame, regions);
        }

        private sealed class PanelLocation
        {
            internal IntPtr Meeting;
            internal uint Owner;
            internal AutomationElement List;
            internal AutomationElement Heading;
            internal List<IntPtr> Windows;
        }

        // Name verification only needs text and identity. Release UI Automation objects for ordinary rows.
        private struct DisplayRow
        {
            internal string Label;
            internal string Identity;
        }

        private static CacheRequest PanelRequest()
        {
            var cache = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.RuntimeIdProperty);
            cache.Add(AutomationElement.ProcessIdProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            return cache;
        }

        private bool TryReadKnownPanel(PanelLocation location, List<IntPtr> windows)
        {
            if (windows.Count != location.Windows.Count || !windows.All(location.Windows.Contains) ||
                ZoomWindows.ProcessId(location.Meeting) != location.Owner)
                return false;
            try
            {
                AutomationElement list = location.List.GetUpdatedCache(PanelRequest());
                if (list.Cached.IsOffscreen || !IsPanel(list) ||
                    ZoomAccessibility.Identity(list) != ZoomAccessibility.Identity(location.List))
                    return false;
                AutomationElement heading = location.Heading == null ? null : location.Heading.GetUpdatedCache(PanelRequest());
                if (heading != null && (heading.Cached.IsOffscreen || !PanelName.IsMatch(ZoomAccessibility.Name(heading))))
                    return false;
                ReadPanel(list, heading, location.Meeting);
                return true;
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error)) throw;
                return false;
            }
        }

        internal void ReadWindow(IntPtr handle, IntPtr meeting, ref bool contentAvailable)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(handle);
                List<AutomationElement> controls;
                using (PanelRequest().Activate())
                    controls = root.FindAll(TreeScope.Subtree, PanelControls).Cast<AutomationElement>()
                        .Where(control => !control.Cached.IsOffscreen).ToList();
                contentAvailable |= controls.Count > 0;
                var headings = controls.Where(control => IsHeading(control) &&
                    PanelName.IsMatch(ZoomAccessibility.Name(control))).ToList();
                var lists = controls.Where(control => !IsHeading(control)).ToList();
                var identified = lists.Where(IsPanel).ToList();
                if (identified.Count == 0 && headings.Count == 1 && lists.Count == 1 &&
                    (lists[0].Cached.ControlType == ControlType.List || lists[0].Cached.ControlType == ControlType.Tree ||
                     lists[0].Cached.ControlType == ControlType.DataGrid))
                    identified.Add(lists[0]);

                var counted = headings.Where(h => ParticipantCount(ZoomAccessibility.Name(h)).HasValue).ToList();
                AutomationElement heading = identified.Count == 1 && counted.Count == 1 ? counted[0] : null;
                if (identified.Count > 0 && counted.Count > 1)
                    AllowsRename = false;
                foreach (AutomationElement list in identified)
                    ReadPanel(list, heading, meeting);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
            }
        }

        private static bool IsHeading(AutomationElement control)
        {
            return control.Cached.ControlType == ControlType.Text || control.Cached.ControlType == ControlType.Header;
        }

        private static bool IsPanel(AutomationElement control)
        {
            return PanelName.IsMatch(ZoomAccessibility.Name(control)) ||
                IsPanelMarker(control.Cached.AutomationId) || IsPanelMarker(control.Cached.ClassName);
        }

        private static bool IsPanelMarker(string value)
        {
            string marker = Regex.Replace(value ?? "", @"[^a-zA-Z]", "");
            return Regex.IsMatch(marker, @"participants?(?:list|panel|pane|view)", RegexOptions.IgnoreCase);
        }

        internal static int? ParticipantCount(string name)
        {
            int value;
            return int.TryParse(PanelName.Match(name ?? "").Groups["count"].Value, out value) ? value : (int?)null;
        }

        private void ReadPanel(AutomationElement list, AutomationElement heading, IntPtr meeting)
        {
            string identity = ZoomAccessibility.Identity(list);
            if (identity != null && !panelIds.Add(identity))
                return;

            int? listCount = ParticipantCount(ZoomAccessibility.Name(list));
            int? headingCount = heading == null ? null : ParticipantCount(ZoomAccessibility.Name(heading));
            bool conflict = listCount.HasValue && headingCount.HasValue && listCount != headingCount;
            var rows = ZoomParticipantRows.Read(list, listCount ?? headingCount,
                AllowsRename && !conflict && IsPanel(list) ? meeting : IntPtr.Zero);
            if (!rows.Complete || conflict ||
                !CountUnchanged(list, listCount) || !CountUnchanged(heading, headingCount))
                AllowsRename = false;

            singlePanel = !HasParticipantList && AllowsRename && identity != null && IsPanel(list)
                ? new PanelLocation { Meeting = meeting, Owner = ZoomWindows.ProcessId(meeting), List = list, Heading = heading }
                : null;
            List<AutomationElement> meetingPanels;
            if (!panels.TryGetValue(meeting, out meetingPanels))
            {
                panels.Add(meeting, meetingPanels = new List<AutomationElement>());
                displayRows.Add(meeting, new List<DisplayRow>(rows.Items.Count));
            }
            meetingPanels.Add(list);
            List<DisplayRow> displayed = displayRows[meeting];
            foreach (var row in rows.Items)
            {
                displayed.Add(new DisplayRow { Label = row.Label, Identity = row.Identity });
                ZoomPhoneNumber phone = ZoomPhoneNumber.Read(row.Label);
                if (phone != null)
                    Participants.Add(new ZoomParticipant(row.Element, meeting, phone, row.Identity)
                    {
                        Viewport = rows.Viewport,
                        IsOffscreen = rows.IsOffscreen(row) || rows.Viewport != null && rows.Viewport.NeedsScroll(row.Identity)
                    });
            }
        }

        private static bool CountUnchanged(AutomationElement element, int? count)
        {
            if (!count.HasValue)
                return true;
            try { return ParticipantCount(element.Current.Name) == count; }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error)) throw;
                return false;
            }
        }

        internal HashSet<string> DisplayIds(IntPtr meeting, string name)
        {
            return DisplayIds(meeting, new[] { name })[name];
        }

        internal Dictionary<string, HashSet<string>> DisplayIds(IntPtr meeting, IEnumerable<string> names)
        {
            var matches = names.Distinct(StringComparer.Ordinal).ToDictionary(name => name,
                name => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            List<DisplayRow> rows;
            if (!displayRows.TryGetValue(meeting, out rows))
                return matches;

            foreach (var row in rows)
            {
                string label = row.Label;
                int separator = label.IndexOf(',');
                while (true)
                {
                    string name = separator < 0 ? label : label.Substring(0, separator);
                    HashSet<string> ids;
                    if (matches.TryGetValue(name, out ids))
                        ids.Add(row.Identity);
                    if (separator < 0)
                        break;
                    separator = label.IndexOf(',', separator + 1);
                }
            }
            return matches;
        }
    }

    internal sealed class ZoomParticipant
    {
        internal readonly AutomationElement Element;
        internal readonly IntPtr Meeting;
        internal readonly string Identity;
        internal readonly ZoomPhoneNumber Number;
        internal readonly uint Owner;
        internal ZoomListViewport Viewport;
        internal bool IsOffscreen;
        internal string Phone { get { return Number.Value; } }
        internal string Suffix { get { return Number.Suffix; } }

        internal ZoomParticipant(AutomationElement element, IntPtr meeting, ZoomPhoneNumber number, string identity = null)
        {
            Element = element;
            Identity = identity;
            Meeting = meeting;
            Number = number;
            Owner = ZoomWindows.ProcessId(meeting);
        }

        internal bool IsSame(ZoomParticipant other)
        {
            return Owner != 0 && Owner == other.Owner && Meeting == other.Meeting && Phone == other.Phone;
        }
    }
}
