using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal sealed class ZoomParticipantRows
    {
        private const int EnumerationLimitMilliseconds = 8000;
        private static readonly ControlType[] RowTypes = { ControlType.ListItem, ControlType.DataItem, ControlType.TreeItem };
        private static readonly Condition RowCondition = new OrCondition(RowTypes.Select(type =>
            new PropertyCondition(AutomationElement.ControlTypeProperty, type)).ToArray());

        // Zoom 7.3 exposes section headings and waiting callers as ordinary ListItems.
        private static readonly Regex Section = new Regex(
            @"^(?:(?<waiting>Warteraum|Waiting room)|Beigetreten|Joined|Im Meeting|In (?:the )?meeting)" +
            @"(?:\s*\((?<count>\d+)\))?(?:\s*,\s*(?<state>Erweitert|Reduziert|Eingeklappt|Expanded|Collapsed)\b.*)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Admission = new Regex(@",\s*(?:Zulassen|Admit)(?:,|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private bool waiting, joined;
        private int? waitingCount, joinedCount;
        private int waitingRows;
        internal ZoomListViewport Viewport { get; set; }
        internal Row Last { get; private set; }
        internal Row First { get; private set; }
        private readonly HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<Row> Items = new List<Row>();
        internal bool Complete { get; private set; }
        internal bool UsesItemContainer { get; private set; }

        internal sealed class Row
        {
            internal readonly AutomationElement Element;
            internal readonly string Identity;
            internal readonly string Label;

            internal Row(AutomationElement element, string identity, string label)
            {
                Element = element;
                Identity = identity;
                Label = label;
            }
        }

        internal ZoomParticipantRows()
        {
            Complete = true;
        }

        internal static ZoomParticipantRows Read(AutomationElement list, int? expected, IntPtr meeting = default(IntPtr))
        {
            var result = new ZoomParticipantRows();
            try
            {
                object pattern;
                if (list.TryGetCurrentPattern(ItemContainerPattern.Pattern, out pattern))
                {
                    var container = (ItemContainerPattern)pattern;
                    result.UsesItemContainer = true;
                    result.ReadItems(container);
                }
                else
                {
                    result.ReadChildren(list, expected);
                    if (meeting != IntPtr.Zero && expected.HasValue && result.Complete)
                        result = ZoomListViewport.CompleteList(list, meeting, expected.Value, result);
                }

                // A missing scroll pattern does not prove that the entire list is exposed.
                bool mayBePartial = !expected.HasValue && !result.UsesItemContainer &&
                    !Equals(list.GetCurrentPropertyValue(ScrollPattern.VerticallyScrollableProperty, true), false);
                result.CheckCount(expected, mayBePartial);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error) && !(error is NotSupportedException))
                    throw;
                result.Complete = false;
            }
            return result;
        }

        // Do not realize virtualized rows here. Realize can move the user's viewport.
        private void ReadItems(ItemContainerPattern container)
        {
            var timer = Stopwatch.StartNew();
            AutomationElement item = null;
            while ((item = container.FindItemByProperty(item, null, null)) != null)
            {
                if (timer.ElapsedMilliseconds >= EnumerationLimitMilliseconds)
                {
                    Complete = false;
                    break;
                }
                if (!Add(item, ZoomAccessibility.Identity(item.GetRuntimeId()), item.Current.Name))
                    break;
            }
        }

        // Zoom's native list can expose all rows through UI Automation without ItemContainer.
        internal static CacheRequest RowRequest()
        {
            var request = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
            request.Add(AutomationElement.NameProperty);
            request.Add(AutomationElement.RuntimeIdProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.BoundingRectangleProperty);
            return request;
        }

        internal void ReadChildren(AutomationElement list, int? expected)
        {
            // Fetch the list and its direct children in one request. Some providers nest rows in groups.
            var request = RowRequest();
            request.TreeScope |= TreeScope.Children;
            var children = list.GetUpdatedCache(request).CachedChildren;
            var rows = children == null ? new List<AutomationElement>() :
                children.Cast<AutomationElement>().Where(row => RowTypes.Contains(row.Cached.ControlType)).ToList();
            if (rows.Count == 0 || (expected.HasValue && rows.Count < expected.Value))
            {
                request.TreeScope = TreeScope.Element;
                using (request.Activate())
                    rows = list.FindAll(TreeScope.Descendants, RowCondition).Cast<AutomationElement>().ToList();
            }
            foreach (AutomationElement row in rows)
            {
                if (!expected.HasValue && row.Cached.IsOffscreen)
                    Complete = false;
                Add(row, ZoomAccessibility.Identity(row), row.Cached.Name);
            }
        }

        internal bool IsOffscreen(Row row)
        {
            try
            {
                return UsesItemContainer ? row.Element.Current.IsOffscreen : row.Element.Cached.IsOffscreen;
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error)) throw;
                return true;
            }
        }

        internal static void ScrollToTop(AutomationElement list, IntPtr meeting)
        {
            uint owner = ZoomWindows.ProcessId(meeting);
            if (owner == 0 || list.Cached.ProcessId != owner)
                return;

            // The list can close or be replaced while a check or rename is in progress.
            ZoomAccessibility.Attempt(() =>
            {
                if (list.Current.IsOffscreen || ZoomAccessibility.Identity(list.GetRuntimeId()) != ZoomAccessibility.Identity(list))
                    return false;

                object pattern;
                if (list.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern))
                {
                    var scroll = (ScrollPattern)pattern;
                    if (scroll.Current.VerticallyScrollable && scroll.Current.VerticalScrollPercent != 0)
                        scroll.SetScrollPercent(ScrollPattern.NoScroll, 0);
                    return true;
                }

                var first = list.TryGetCurrentPattern(ItemContainerPattern.Pattern, out pattern)
                    ? ((ItemContainerPattern)pattern).FindItemByProperty(null, null, null)
                    : list.FindFirst(TreeScope.Descendants, RowCondition);
                if (first == null)
                    return false;
                if (first.TryGetCurrentPattern(ScrollItemPattern.Pattern, out pattern))
                {
                    ((ScrollItemPattern)pattern).ScrollIntoView();
                    return true;
                }

                // Zoom's selection-only list can reveal a row on focus without selecting it.
                if (first.Current.ProcessId != owner || !first.Current.IsKeyboardFocusable)
                    return false;
                if (!first.Current.IsOffscreen && first.Current.BoundingRectangle.Top >= list.Current.BoundingRectangle.Top)
                    return true;

                IntPtr foreground = ZoomWindows.ForegroundWindow;
                if (foreground == IntPtr.Zero || foreground != meeting && ZoomWindows.HasMeetingOwner(foreground, meeting))
                    return false;
                var previous = foreground == meeting ? null : AutomationElement.FocusedElement;
                if (foreground != meeting && (previous == null || previous.Current.ProcessId != ZoomWindows.ProcessId(foreground)))
                    return false;
                if (ZoomWindows.ForegroundWindow != foreground)
                    return false;
                try { first.SetFocus(); }
                finally
                {
                    if (previous != null && ZoomWindows.ForegroundWindow == meeting)
                        previous.SetFocus();
                }
                return true;
            });
        }

        internal bool Add(AutomationElement element, string identity, string label)
        {
            if (string.IsNullOrEmpty(identity) || !identities.Add(identity) || string.IsNullOrWhiteSpace(label))
                return Invalidate();

            Last = new Row(element, identity, label.Trim());
            if (First == null) First = Last;
            Match section = Section.Match(Last.Label);
            if (section.Success)
            {
                int count;
                bool counted = int.TryParse(section.Groups["count"].Value, out count);
                string state = section.Groups["state"].Value;
                if (joined || waiting && section.Groups["waiting"].Success || Items.Count != 0 ||
                    section.Groups["count"].Success && !counted ||
                    state.Length != 0 && !state.Equals("Erweitert", StringComparison.OrdinalIgnoreCase) &&
                    !state.Equals("Expanded", StringComparison.OrdinalIgnoreCase))
                    return Invalidate();
                if (section.Groups["waiting"].Success)
                {
                    waiting = true;
                    if (counted) waitingCount = count;
                }
                else
                {
                    waiting = false;
                    joined = true;
                    if (counted) joinedCount = count;
                }
            }
            else if (waiting)
                waitingRows++;
            else if (Admission.IsMatch(Last.Label))
                return Invalidate();
            else
                Items.Add(Last);
            return true;
        }

        internal bool Invalidate()
        {
            Complete = false;
            return false;
        }

        internal bool NeedsRows(int expected)
        {
            return Complete && Items.Count < expected && (!joinedCount.HasValue || joinedCount == expected);
        }

        internal void CheckCount(int? expected, bool mayBePartial)
        {
            if (waiting || joined && !expected.HasValue || joinedCount.HasValue && joinedCount != expected ||
                waitingCount.HasValue && waitingCount != waitingRows ||
                (expected.HasValue ? Items.Count != expected.Value : mayBePartial))
                Complete = false;
        }
    }
}
