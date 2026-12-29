using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    // Zoom 7.3 can stop enumerating children entirely once the first row
    // leaves the viewport. An overlapping row still exposes its next sibling.
    internal sealed class ZoomListViewport
    {
        private readonly AutomationElement list;
        private readonly string listId;
        private readonly IntPtr meeting;
        private readonly uint owner;
        private readonly Rect area;
        private readonly CacheRequest request = ZoomParticipantRows.RowRequest();
        private readonly Dictionary<string, int> offsets = new Dictionary<string, int>();
        private readonly Stopwatch timer = Stopwatch.StartNew();
        private const int MaxTicks = 240;
        private int down;

        private ZoomListViewport(AutomationElement list, IntPtr meeting)
        {
            this.list = list;
            this.meeting = meeting;
            listId = ZoomAccessibility.Identity(list);
            owner = ZoomWindows.ProcessId(meeting);
            area = list.Cached.BoundingRectangle;
        }

        internal static ZoomParticipantRows CompleteList(AutomationElement list, IntPtr meeting,
            int expected, ZoomParticipantRows rows)
        {
            bool missing = rows.NeedsRows(expected);
            // A complete count can still leave the last caller's menu cut off.
            if (!missing && (rows.Items.Count != expected || rows.Last == null ||
                rows.Last.Element.Cached.BoundingRectangle.Bottom <= list.Cached.BoundingRectangle.Bottom))
                return rows;

            object pattern;
            if (list.Cached.ControlType != ControlType.List || list.Cached.IsOffscreen ||
                !list.TryGetCurrentPattern(SelectionPattern.Pattern, out pattern) ||
                list.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern))
                return rows;

            var viewport = new ZoomListViewport(list, meeting);
            if (viewport.listId == null || viewport.area.IsEmpty || viewport.area.Height < 90)
                return rows;
            // Some providers expose every row, including those well outside the
            // viewport. A count mismatch there is not evidence of clipping.
            if (rows.First != null && (!viewport.Visible(rows.First) || !viewport.Visible(rows.Last) ||
                rows.Last.Element.Cached.BoundingRectangle.Bottom < viewport.area.Bottom - 6))
                return rows;
            if (missing) return viewport.Read(rows, expected);
            rows.Viewport = viewport;
            return rows;
        }

        private bool Visible(ZoomParticipantRows.Row row)
        {
            Rect bounds = row.Element.Cached.BoundingRectangle;
            return row.Element.Cached.ControlType == ControlType.ListItem && !bounds.IsEmpty &&
                Rect.Intersect(area, bounds).Height > 0;
        }

        private bool Current()
        {
            return owner != 0 && list.Current.ProcessId == owner && !list.Current.IsOffscreen &&
                list.Current.BoundingRectangle == area && ZoomAccessibility.Identity(list.GetRuntimeId()) == listId;
        }

        private bool Scroll(int ticks)
        {
            if (!Current()) return false;
            int direction = Math.Sign(ticks);
            for (int i = 0; i < Math.Abs(ticks); i++)
            {
                if (!ZoomWindows.ScrollParticipantList(meeting, owner, area, direction))
                    return false;
                down = Math.Max(0, down - direction);
            }
            Thread.Sleep(45);
            return true;
        }

        private int Step
        {
            // One wheel notch moves about 35 logical pixels. Keep the last
            // observed row in view, including on a small meeting window.
            get { return Math.Max(1, Math.Min(8, (int)area.Height / 96)); }
        }

        private ZoomParticipantRows Read(ZoomParticipantRows rows, int expected)
        {
            // A user may already be at the bottom, where even FindAll returns zero.
            int up = 0, limit = Math.Min(MaxTicks, Math.Min(expected, MaxTicks) * 2 + 8);
            while (rows.First == null || rows.First.Element.Cached.BoundingRectangle.Top < area.Top)
            {
                int ticks = rows.First == null ? Math.Min(limit - up, Math.Min(8, 1 + up)) : 1;
                if (up >= limit || timer.ElapsedMilliseconds > 3000 || !Scroll(ticks))
                    return rows;
                up += ticks;
                rows = new ZoomParticipantRows();
                rows.ReadChildren(list, expected);
                if (!rows.Complete || rows.First != null && !Visible(rows.First)) return rows;
            }

            try
            {
                var anchor = rows.Last.Element;
                while (rows.NeedsRows(expected))
                {
                    Rect before = anchor.Cached.BoundingRectangle;
                    if (down >= limit || timer.ElapsedMilliseconds > 8000 ||
                        before.IsEmpty || !area.IntersectsWith(before) || !Scroll(-Step))
                        return rows;
                    anchor = anchor.GetUpdatedCache(request);
                    Rect after = anchor.Cached.BoundingRectangle;
                    if (!SameRow(rows.Last, anchor) || after.IsEmpty || !area.IntersectsWith(after) ||
                        after.Top >= before.Top)
                        return rows;

                    // Walk from the known row, never from a sibling in another snapshot.
                    AutomationElement next;
                    while ((next = TreeWalker.RawViewWalker.GetNextSibling(anchor, request)) != null)
                    {
                        Rect bounds = next.Cached.BoundingRectangle;
                        if (next.Cached.ControlType != ControlType.ListItem || bounds.IsEmpty ||
                            !area.IntersectsWith(bounds) || bounds.Top <= anchor.Cached.BoundingRectangle.Top ||
                            timer.ElapsedMilliseconds > 8000 ||
                            !rows.Add(next, ZoomAccessibility.Identity(next), next.Cached.Name))
                        {
                            rows.Invalidate();
                            return rows;
                        }
                        offsets[rows.Last.Identity] = down;
                        anchor = next;
                    }
                }
                if (down != 0 || anchor.Cached.BoundingRectangle.Bottom > area.Bottom)
                    rows.Viewport = this;
                return rows;
            }
            finally
            {
                if (down > 0 && (!Restore() || !SameRow(rows.First, TreeWalker.RawViewWalker.GetFirstChild(list, request))))
                    rows.Invalidate();
            }
        }

        private static bool SameRow(ZoomParticipantRows.Row row, AutomationElement current)
        {
            return current != null && ZoomAccessibility.Identity(current) == row.Identity &&
                ZoomAccessibility.Name(current) == row.Label;
        }

        internal bool NeedsScroll(string id) { return offsets.ContainsKey(id); }

        internal bool Restore()
        {
            return down == 0 || Scroll(down);
        }

        // Only used after a fresh, complete scan has uniquely matched the caller.
        internal bool Reveal(ZoomParticipant target)
        {
            int offset;
            offsets.TryGetValue(target.Identity, out offset);
            if (offset > 0 && down == 0 && !Scroll(-offset)) return false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var row = target.Element.GetUpdatedCache(request);
                var phone = ZoomPhoneNumber.Read(ZoomAccessibility.Name(row));
                Rect bounds = row.Cached.BoundingRectangle;
                if (!Current() || target.Identity != ZoomAccessibility.Identity(row) || phone == null ||
                    phone.Value != target.Phone || bounds.IsEmpty || !area.IntersectsWith(bounds))
                    return false;
                if (area.Contains(bounds)) return !row.Cached.IsOffscreen;
                if (bounds.Top < area.Top || attempt == 3 || !Scroll(-1)) return false;
            }
            return false;
        }
    }
}
