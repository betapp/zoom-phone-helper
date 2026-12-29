using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using ParticipantSimulator;

namespace ZoomHelper
{
    internal static class SimulatorTests
    {
        private static readonly Contact Contact = new Contact("9025", "Testkontakt");
        private static IntPtr meeting;
        private static int passed;

        [MTAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--verify")
                {
                    VerifyRecording(args[1]);
                    return 0;
                }
                Run("--clipped", ClippedList);
                if (args.Contains("--clipped")) return 0;
                PanelTrace trace = null;
                Pseudonyms();
                Run("", delegate
                {
                    DirectList();
                    DismissOnInvoke();
                    LongList(false);
                    Changes();
                    OpenDialog();
                    if (args.Contains("--input"))
                    {
                        Input();
                        LateInput(false);
                    }
                    trace = RecordList();
                });
                RoundTrip(trace);
                VerifyRecording(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Zoom73-Host.json"));
                Run("--focusable", () => ScrollAfterCheck(false));
                Run("--english --item-container", delegate
                {
                    LongList(true);
                    ScrollAfterCheck(true);
                    if (args.Contains("--input")) LateInput(true);
                });
                Console.WriteLine("{0} simulator checks passed.", passed);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr order, int x, int y, int width, int height, uint flags);

        private static bool ScrollPointVisible(AutomationElement list)
        {
            var area = list.Current.BoundingRectangle;
            var point = new System.Windows.Point(area.Left + area.Width / 5, area.Top + area.Height / 2);
            return ZoomWindows.VisibleBounds(meeting).Contains(area) && ZoomWindows.TopWindowAt(point) == meeting;
        }

        private static void ClippedList()
        {
            var list = Until("clipped participant list", () => Find(AutomationElement.ControlTypeProperty, ControlType.List));
            var rows = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem);
            Func<int> count = () => list.FindAll(TreeScope.Children, rows).Count;
            Until("initial five rows", () => count() == 5 ? list : null);
            if (!ScrollPointVisible(list))
            {
                // Move only our test window. The production wheel guard requires an unobstructed point.
                const uint keepSizeAndFocus = 0x0001 | 0x0010;
                Require(SetWindowPos(meeting, IntPtr.Zero, 40, 70, 0, 0, keepSizeAndFocus), "Could not move the test window.");
                Until("Simulator scroll point is covered", () => ScrollPointVisible(list) ? list : null);
            }
            var area = list.Current.BoundingRectangle;
            var owner = ZoomWindows.ProcessId(meeting);
            var first = list.FindFirst(TreeScope.Children, rows);
            var initial = new PanelRecorder().Capture(new[] { meeting });
            Require(initial.Width == 372 && initial.Height == 194 && initial.Count == 4 &&
                initial.Rows.Select(r => r.Height).SequenceEqual(new[] { 40, 46, 40, 46, 46 }) &&
                initial.Rows.Select(r => r.Kind).SequenceEqual(new[] { RowKind.Waiting, RowKind.Phone,
                    RowKind.Meeting, RowKind.Host, RowKind.Phone }) &&
                initial.Rows[1].Options == OptionsState.Missing && initial.Rows.All(r => !r.Focusable) &&
                first.Current.Name.StartsWith("Warteraum (1)"), "Unexpected waiting room layout or row semantics.");
            double start = first.Current.BoundingRectangle.Top;
            Require(ZoomWindows.ScrollParticipantList(meeting, owner, area, -1), "Scroll one step.");
            Until("six rows after 35 pixels", () => count() == 6 ? list : null);
            var anchor = list.FindAll(TreeScope.Children, rows)[5];
            Require(Math.Abs(start - first.Current.BoundingRectangle.Top - 35 * area.Height / 194) <= 1,
                "One wheel step should move the list by 35 logical pixels.");
            Require(ZoomWindows.ScrollParticipantList(meeting, owner, area, -1), "Scroll past the first row.");
            Until("no direct children", () => count() == 0 ? list : null);
            Require(list.FindAll(TreeScope.Descendants, rows).Count == 0 &&
                TreeWalker.RawViewWalker.GetFirstChild(list) == null, "A new search must not bypass clipping.");
            Require(ZoomWindows.ScrollParticipantList(meeting, owner, area, -1), "Expose the last caller.");
            var last = Until("seventh row", () => TreeWalker.RawViewWalker.GetNextSibling(anchor));
            Require(ZoomPhoneNumber.Read(last.Current.Name).Suffix == Contact.Suffix,
                "The retained sixth row must expose the seventh.");
            Pass("Zoom 7.3 exposes five, then six, then zero direct rows while sibling navigation reaches row seven");

            var scan = ZoomParticipantScan.Read();
            Require(scan.AllowsRename && scan.Participants.Select(p => p.Suffix).SequenceEqual(new[] { "1001", "1002", "9025" }),
                "Read all three joined callers from a scrolled list and exclude the waiting caller. " + scan.Status);
            Require(count() == 5, "Restore the viewport after reading.");
            var caller = scan.Participants.Last();
            Require(caller.Viewport != null && caller.Viewport.Reveal(caller), "Reveal the selected caller.");
            Require(area.Contains(caller.Element.Current.BoundingRectangle), "The recovered caller must be completely visible.");
            Require(caller.Viewport.Restore() && count() == 5, "Restore after revealing the caller.");
            Pass("Recovered callers are reachable, the waiting caller is excluded and the list returns to the top");

            Click("Duplicate");
            var duplicate = Wait("duplicate in the clipped list", s => s.AllowsRename && s.Participants.Count == 4);
            var conflict = ZoomContactMatch.Build(duplicate, new[] { Contact }).Single(m => m.Suffix == Contact.Suffix);
            Require(conflict.Target == null && conflict.ConflictKey == "MultiplePhoneMatches" &&
                ZoomParticipantRename.ApplyOpenDialog(caller, Contact).Error == Localize.Get("RenameTargetChanged"),
                "A duplicate below the visible rows must invalidate the previous match.");
            Click("Leave");
            Click("Partial");
            var partial = Wait("wrong count in the clipped list", s => s.HasParticipantList && !s.AllowsRename);
            var blocked = ZoomContactMatch.Build(partial, new[] { Contact }).Single(m => m.Suffix == Contact.Suffix);
            Require(blocked.Target == null && blocked.ConflictKey == "PartialParticipantList" && count() == 5,
                "The incomplete list must block an otherwise valid match and return to the top.");
            Pass("A duplicate below the viewport or a wrong count blocks assignment");

            Click("Partial");
            Click("LabelOnly");
            scan = Wait("complete list again", s => s.AllowsRename && s.Participants.Count == 3);
            var match = ZoomContactMatch.Build(scan, new[] { Contact }).Single(m => m.Contact == Contact);
            Require(match.Target.Identity == caller.Identity && match.Target.IsOffscreen &&
                ZoomParticipantRename.CanReachOffscreen(match.Target) && match.Target.Viewport.Reveal(match.Target),
                "The matched caller must keep its identity and become reachable.");
            Open(match.Target);
            var renamed = ZoomParticipantRename.ApplyOpenDialog(match.Target, Contact);
            Require(renamed.Error == null, "Last caller rename failed: " + renamed.Error);
            Require(renamed.DisplayId == caller.Identity, "The confirmed display ID must match the last caller.");
            var after = ZoomParticipantScan.ReadAndScrollToTop();
            Require(after.AllowsRename && after.Participants.Select(p => p.Suffix).SequenceEqual(new[] { "1001", "1002" }) &&
                after.DisplayIds(meeting, Contact.Name).SetEquals(new[] { caller.Identity }) && count() == 5,
                "Only the last joined caller should change.");
            Pass("The seventh row can be renamed through its own menu and dialog");

            Click("Waiting");
            var admitted = Wait("admission after clipped traversal", s => s.AllowsRename && s.Participants.Count == 3 &&
                s.Participants.Last().Suffix == "1003").Participants.Last();
            Require(count() == 5 && !area.Contains(admitted.Element.Current.BoundingRectangle) &&
                admitted.Viewport != null && admitted.Viewport.Reveal(admitted) &&
                area.Contains(admitted.Element.Current.BoundingRectangle) && admitted.Viewport.Restore(),
                "A complete count can still leave the final caller's menu clipped.");
            Require(((SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().Length == 0,
                "Scrolling must not select a participant.");
            Pass("The waiting caller is matched only after admission and scrolling leaves selection unchanged");
        }

        private static void Run(string arguments, Action tests)
        {
            try
            {
                var child = ZoomProcessFilter.Start(arguments);
                Require(child.ProcessName == "ParticipantSimulator", "Isolated tests must not start the release-compatible copy.");
                // An early UIA query can bind to a fallback provider with different IDs and actions.
                Require(child.WaitForInputIdle(8000), "Simulator did not finish starting.");
                var windows = Until("one isolated simulator window", () =>
                {
                    var found = new ZoomWindows().TopLevel();
                    return found.Count == 1 ? found : null;
                });
                meeting = windows.Single();
                Require(ZoomWindows.ProcessId(meeting) == child.Id, "Read only our simulator process.");
                tests();
            }
            finally { ZoomProcessFilter.Stop(); }
            Require(ZoomParticipantScan.Probe() == ZoomWindowPresence.NotRunning, "Real Zoom must stay excluded.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Pass(string message)
        {
            Console.WriteLine("PASS  " + message);
            passed++;
        }

        private static T Until<T>(string description, Func<T> read, Func<string> details = null) where T : class
        {
            var time = Stopwatch.StartNew();
            do
            {
                var result = ZoomAccessibility.Attempt(read);
                if (result != null) return result;
                Thread.Sleep(50);
            } while (time.ElapsedMilliseconds < 8000);
            throw new TimeoutException(description + (details == null ? "" : ". " + details()));
        }

        private static ZoomParticipantScan Wait(string description, Func<ZoomParticipantScan, bool> ready)
        {
            ZoomParticipantScan scan = null;
            return Until(description, () =>
            {
                scan = ZoomParticipantScan.Read();
                return ready(scan) ? scan : null;
            }, () => scan == null ? "No scan available." : string.Format(
                "List={0}, allows rename={1}, callers={2}.", scan.HasParticipantList, scan.AllowsRename, scan.Participants.Count));
        }

        private static AutomationElement Find(AutomationProperty property, object value)
        {
            return AutomationElement.FromHandle(meeting).FindFirst(TreeScope.Descendants, new PropertyCondition(property, value));
        }

        private static void Click(string id)
        {
            var control = Until("scenario control " + id, () => Find(AutomationElement.AutomationIdProperty, id));
            object toggle;
            if (control.TryGetCurrentPattern(TogglePattern.Pattern, out toggle))
                ((TogglePattern)toggle).Toggle();
            else Require(ZoomAccessibility.Activate(control), "Cannot invoke " + id);
        }

        private static ZoomParticipant Reset(bool nativeInput = false)
        {
            var old = ZoomParticipantScan.Read().Participants.Select(p => p.Identity).ToList();
            Click("Reset");
            var scan = Wait("reset", s => s.AllowsRename && s.Participants.Count == 1 &&
                !old.Contains(s.Participants[0].Identity) && s.Participants[0].Suffix == "9025" &&
                !s.Participants[0].IsOffscreen);
            if (!nativeInput) Click("LabelOnly");
            return scan.Participants.Single();
        }

        private static void Pseudonyms()
        {
            var recorder = new PanelRecorder();
            int a = recorder.Phone("2713");
            int b = recorder.Phone("1713");
            int c = recorder.Phone("713");
            Require(a == 9025 && a != b && a % 1000 == c && b % 1000 == c &&
                recorder.Phone("2713") == a && recorder.Phone("0065") == 1001,
                "Synthetic callers must retain collisions and repeated matches.");
            Pass("Synthetic phone numbers preserve both short and full suffix conflicts");
        }

        private static AutomationElement WaitForCount(int count)
        {
            string heading = "Teilnehmer (" + count + ")";
            return Until(heading, () => Find(AutomationElement.NameProperty, heading));
        }

        private static PanelTrace RecordList()
        {
            Reset(true);
            var recorder = new PanelRecorder();
            Func<PanelFrame> snapshot = () => recorder.Capture(new[] { meeting });
            var start = snapshot();
            Require(start != null && start.Count == 2 && start.Rows.Count == 2 && start.Width == 372 &&
                start.Rows[1].Options == OptionsState.Available && start.Rows[0].Height == 46,
                "Capture the observed Zoom list dimensions and nested options.");
            snapshot();
            Require(recorder.Trace.Frames.Count == 1, "Do not duplicate unchanged snapshots.");
            Click("Long");
            WaitForCount(100);
            var full = snapshot();
            Click("Add");
            WaitForCount(101);
            var late = snapshot();
            Click("Jump");
            Wait("late row in view", s => s.Participants.Count == 2 &&
                Find(AutomationElement.ControlTypeProperty, ControlType.List).Current.BoundingRectangle.Contains(
                    s.Participants.Last().Element.Current.BoundingRectangle));
            var bottom = snapshot();
            Require(full.Rows.Count == 100 && late.Rows.Count == 101 && late.Scroll == 0 &&
                bottom.Scroll > 0 && bottom.Rows.Last().Offscreen && bottom.Rows.Last().Id == late.Rows.Last().Id,
                "Physical scroll and a stale offscreen flag are separate recorded facts.");
            Click("Partial");
            WaitForCount(102);
            var partial = snapshot();
            Require(partial.Count == 102 && partial.Rows.Count == 101, "Record a divergent heading exactly.");
            Click("Leave");
            WaitForCount(101);
            var left = snapshot();
            Require(left.Rows.Count == 100 && left.Rows.All(r => r.Id != late.Rows.Last().Id),
                "Departure must remove the late caller's row.");
            Click("Hide");
            Wait("record hidden panel", s => !s.HasParticipantList);
            Require(snapshot().Hidden, "A closed list must not be replayed as an empty meeting.");
            Click("Hide");
            Wait("record reopened panel", s => s.HasParticipantList);
            Require(!snapshot().Hidden, "Reopen the panel without replacing the meeting.");
            Pass("Record a late caller, a scroll with inconsistent visibility, a wrong count and departure");
            return recorder.Trace;
        }

        private static void RoundTrip(PanelTrace trace)
        {
            var path = Path.Combine(Path.GetTempPath(), "Participant trace " + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                trace.Save(path);
                string json = File.ReadAllText(path);
                Require(!json.Contains("49000000") && !json.Contains("Alex") && !json.Contains("Gast ") &&
                    !json.Contains("Teilnehmerliste"), "Do not persist UIA labels or phone numbers.");
                VerifyRecording(path);
            }
            finally { File.Delete(path); }
        }

        private static void VerifyRecording(string path)
        {
            var trace = PanelTrace.Load(path);
            var recorder = new PanelRecorder();
            Run(PanelTrace.Options(new[] { "--replay", path }), delegate
            {
                for (int i = 0; i < trace.Frames.Count; i++)
                {
                    if (i > 0) Click("NextFrame");
                    var expected = trace.Frames[i];
                    PanelFrame observed = null;
                    Until("snapshot " + (i + 1), () =>
                    {
                        observed = recorder.Capture(new[] { meeting });
                        return expected.SameState(observed) ? observed : null;
                    }, () => Difference(expected, observed));
                }
                Pass(trace.Frames.Count + " replayed UI Automation snapshots match the recording");
            });
        }

        private static string Difference(PanelFrame expected, PanelFrame actual)
        {
            if (actual == null) return "No frame available.";
            for (int i = 0; i < Math.Min(expected.Rows.Count, actual.Rows.Count); i++)
                if (!expected.Rows[i].SameState(actual.Rows[i]))
                    return string.Format("Row {0} expected {1}, got {2}.", i + 1, Describe(expected.Rows[i]), Describe(actual.Rows[i]));
            Func<PanelFrame, string> frame = f => string.Format(
                "list {0}, {1} rows, heading {2}, {3}x{4}, scroll {5}, hidden={6}, focusable={7}, selection required={8}",
                f.ListId, f.Rows.Count, f.Count, f.Width, f.Height, f.Scroll, f.Hidden, f.Focusable, f.SelectionRequired);
            return "Expected " + frame(expected) + ", got " + frame(actual) + ".";
        }

        private static string Describe(PanelRow row)
        {
            return string.Format("ID {0} {1} {2}x{3} options={4} offscreen={5} selected={6} focusable={7} " +
                "phone={8} masked={9} video={10} unmuted={11}", row.Id, row.Kind, row.Width, row.Height, row.Options,
                row.Offscreen, row.Selected, row.Focusable, row.Phone, row.Masked, row.Video, row.Unmuted);
        }

        private static void RequirePatterns(AutomationElement element, string label, params AutomationPattern[] expected)
        {
            var actual = element.GetSupportedPatterns();
            if (actual.SequenceEqual(expected)) return;
            Func<AutomationPattern[], string> names = patterns => string.Join(", ", patterns.Select(p => p.ProgrammaticName));
            throw new InvalidOperationException(label + " (framework '" + element.Current.FrameworkId +
                "') expected [" + names(expected) + "], got [" + names(actual) + "].");
        }

        private static void DirectList()
        {
            var caller = InitialCaller();
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var host = TreeWalker.RawViewWalker.GetFirstChild(list);
            var selection = ((SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern)).Current;
            Require(!list.Current.IsKeyboardFocusable && !host.Current.IsKeyboardFocusable &&
                !selection.CanSelectMultiple && selection.IsSelectionRequired && selection.GetSelection().Length == 0,
                "The measured Zoom host row is not focusable and the initial selection is empty.");
            var nodes = host.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
            var expected = new[] { ControlType.Pane, ControlType.Pane, ControlType.Button, ControlType.Pane,
                ControlType.Pane, ControlType.Text, ControlType.Text, ControlType.Button, ControlType.Button, ControlType.SplitButton };
            Require(nodes.Select(n => n.Current.ControlType).SequenceEqual(expected),
                "The host row must expose the ten Zoom controls in their measured order.");
            var options = nodes.Last().Current;
            Require(options.Name.StartsWith("Weitere Optionen") && !options.IsKeyboardFocusable,
                "The host options must have the Zoom label and reject keyboard focus.");
            for (int i = 0; i < nodes.Length; i++)
            {
                string label = "Host control " + (i + 1);
                if (expected[i] == ControlType.Button || expected[i] == ControlType.SplitButton)
                    RequirePatterns(nodes[i], label, InvokePattern.Pattern);
                else RequirePatterns(nodes[i], label);
            }
            var bounds = list.Current.BoundingRectangle;
            double scale = bounds.Width / 372;
            var positions = new[] { 14, 251, 287, 323 };
            var controls = nodes.Where(n => n.Current.ControlType == ControlType.Button ||
                n.Current.ControlType == ControlType.SplitButton).ToArray();
            for (int i = 0; i < controls.Length; i++)
            {
                var rect = controls[i].Current.BoundingRectangle;
                Require(Math.Abs(rect.Left - bounds.Left - positions[i] * scale) < 2 &&
                    Math.Abs(rect.Top - bounds.Top - 9 * scale) < 2 && Math.Abs(rect.Width - 32 * scale) < 2,
                    "The avatar, microphone, video and menu must align with Zoom.");
            }
            Pass("Simulated Zoom 7.3 host layout, action positions, focus and selection");
            RequirePatterns(list, "Participant list", SelectionPattern.Pattern);
            RequirePatterns(host, "Host row", SelectionItemPattern.Pattern);
            RequirePatterns(caller.Element, "Phone row", SelectionItemPattern.Pattern);
            var more = ZoomRenameWindows.FindMore(caller);
            Require(caller.Phone == "490000009025" && caller.Identity != null && more != null &&
                more.Element.Current.ControlType == ControlType.SplitButton &&
                ZoomRenameWindows.FindMore(caller, true) == null, "Expected an actionable SplitButton below the row pane.");
            Pass("Zoom 7.3 list, phone label, row identity and nested SplitButton");
        }

        private static ZoomParticipant InitialCaller()
        {
            return Wait("visible initial caller", s => s.AllowsRename && s.Participants.Count == 1 &&
                s.Participants[0].Suffix == Contact.Suffix && !s.Participants[0].IsOffscreen).Participants.Single();
        }

        private static void LongList(bool container)
        {
            var original = InitialCaller();
            Click(container ? "Long" : "Late");
            var scan = Wait("100 rows", s => s.AllowsRename && s.Participants.Count == 1 &&
                s.DisplayIds(meeting, container ? "Guest 100" : "Gast 100").Count == 1);
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var first = scan.Participants.Single();
            Require(first.Suffix == Contact.Suffix, "Unexpected caller after filling the list.");
            Require(first.Identity == original.Identity, "Filling the list replaced the first caller's row identity.");
            Require(!first.Element.Current.IsOffscreen, "Filling the list moved the first caller out of view.");
            if (container) Click("Add");
            else
            {
                // During the five-second countdown only re-read the heading, not all 100 rows.
                var heading = WaitForCount(100);
                Until("scheduled caller", () => heading.Current.Name == "Teilnehmer (101)" ? heading : null);
            }
            scan = Wait("late join", s => s.HasParticipantList && s.AllowsRename && s.Participants.Count == 2);
            var last = scan.Participants.Last();
            Require(scan.Participants.First().Identity == first.Identity, "Joining replaced the first caller.");
            var rows = ZoomParticipantRows.Read(list, 101);
            Require(rows.UsesItemContainer == container, "Unexpected list provider.");
            Require(rows.Complete && rows.Items.Count == 101 && rows.Last.Identity == last.Identity,
                "The late caller must occupy row 101.");
            Require(last.Suffix == "1001" && OutsideViewport(last, container), "The new caller must start below the viewport.");
            var matches = ZoomContactMatch.Build(scan, new[] { Contact, new Contact("1001", "Sam Winter") });
            Require(matches.Count == 2 && matches.Single(m => m.Suffix == "1001").Target == last,
                "The caller at the end must be matched before the user scrolls.");
            var selection = (SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern);
            Require(selection.Current.GetSelection().Length == 0 && !first.Element.Current.IsOffscreen,
                "Reading changed the selection or viewport.");
            Pass((container ? "ItemContainer" : "Direct") + " finds 9025 and late caller 1001 at row 101 without scrolling");
            if (container) return;

            Click("Jump");
            Wait("scroll to last row", s => s.Participants.Any(p => p.Identity == last.Identity && p.IsOffscreen &&
                list.Current.BoundingRectangle.Contains(p.Element.Current.BoundingRectangle)) &&
                s.Participants.Any(p => p.Identity == first.Identity && p.IsOffscreen));
            Pass("The late row scrolls into view while UI Automation still reports it as offscreen");
            var host = TreeWalker.RawViewWalker.GetFirstChild(list);
            var checkedList = ZoomParticipantScan.ReadAndScrollToTop();
            Require(checkedList.AllowsRename && !host.Current.IsKeyboardFocusable && host.Current.IsOffscreen,
                "The focus fallback must skip a non-focusable host.");
            Pass("The selection-only provider stays scrolled when its first row cannot receive focus");
            Click("Duplicate");
            scan = Wait("duplicate suffix", s => s.Participants.Count == 3 && s.AllowsRename);
            var conflict = ZoomContactMatch.Build(scan, new[] { new Contact("1001", "Sam") }).Single(m => m.Suffix == "1001");
            Require(conflict.Target == null && conflict.ConflictKey == "MultiplePhoneMatches", "Duplicate must block matching.");
            Pass("Scroll preserves the row identity and a late duplicate blocks assignment");
        }

        private static void ScrollAfterCheck(bool container)
        {
            Reset(true);
            Click("Leave");
            Click("Long");
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var selection = (SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern);
            Func<bool> atTop = () => container
                ? ((ScrollPattern)list.GetCurrentPattern(ScrollPattern.Pattern)).Current.VerticalScrollPercent == 0
                : !TreeWalker.RawViewWalker.GetFirstChild(list).Current.IsOffscreen;
            for (int i = 0; i < 2; i++)
            {
                if (i == 1) Click("Partial");
                Click("Jump");
                Until("list scrolled away from the top", () => atTop() ? null : list);
                var scan = ZoomParticipantScan.ReadAndScrollToTop();
                Require(scan.HasParticipantList && scan.Participants.Count == 0 && scan.AllowsRename == (i == 0),
                    "Expected no phone participants, first with a complete list, then an incomplete one.");
                Until("first row visible after the check", () => atTop() ? list : null);
                Require(selection.Current.GetSelection().Length == 0, "Resetting the viewport must not select a participant.");
            }
            Pass((container ? "ItemContainer" : "Focusable test variant") +
                " returns to the first row after every check, including incomplete lists with no callers");
        }

        private static bool OutsideViewport(ZoomParticipant caller, bool container)
        {
            // WPF can withhold IsOffscreen until a virtual item is realized. Do not realize it to test visibility.
            object pattern;
            if (container && caller.Element.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out pattern))
                return true;
            return caller.Element.Current.IsOffscreen && caller.IsOffscreen;
        }

        private static void Changes()
        {
            var caller = Reset();
            Click("Partial");
            var partial = Wait("incorrect count", s => s.HasParticipantList && !s.AllowsRename);
            Require(ZoomContactMatch.Build(partial, new[] { Contact }).Single().Target == null &&
                ZoomParticipantRename.ApplyOpenDialog(caller, Contact).Error == Localize.Get("RenamePartialList"),
                "A count mismatch must block assignment and rename.");
            Click("Partial");
            Wait("recovered list", s => s.HasParticipantList && s.AllowsRename);
            Click("Waiting");
            Wait("waiting room groups", s => s.Participants.Count == 1 && s.AllowsRename &&
                s.Participants.Single().Suffix == "9025" && s.DisplayIds(meeting, "Warteraum (1)").Count == 0);
            Click("Waiting");
            Wait("admission", s => s.AllowsRename &&
                s.Participants.Select(p => p.Suffix).SequenceEqual(new[] { "9025", "1001" }));
            Pass("Wrong counts block renames and waiting callers appear only after admission");

            Click("Hide");
            Wait("hidden list", s => !s.HasParticipantList);
            Click("Hide");
            Wait("visible list", s => s.HasParticipantList && s.Participants.Count == 2);
            Click("Leave");
            Wait("departure", s => s.AllowsRename && s.Participants.Count == 1 && s.Participants[0].Identity == caller.Identity);
            Click("Masked");
            var masked = Wait("masked suffix", s => s.AllowsRename && s.Participants.Any(p => p.Suffix == "007"));
            var match = ZoomContactMatch.Build(masked, new[] { new Contact("0007", "Mia") }).Single(m => m.Suffix == "007");
            Require(match.Target != null, "Three visible digits should match a unique contact.");
            Pass("Panel reopening, departure and three visible digits");

            Open(match.Target, "490000000007");
            var full = ZoomParticipantRename.ReadOpenDialogNumber(match.Target);
            Require(full != null && full.Value == "490000000007", "Expected a verified full phone number.");
            Reset();
            Require(ZoomParticipantRename.ApplyOpenDialog(caller, Contact).Error == Localize.Get("RenameTargetChanged"),
                "A new row with the same number must not reuse a stale target.");
            Pass("A masked number is verified in the dialog and replacing a row invalidates stale targets");
        }

        private static void DismissOnInvoke()
        {
            var caller = ZoomParticipantScan.Read().Participants.Single();
            var scope = new ZoomRenameWindows(caller);
            InvokeMenu(caller, scope);
            Until("dismissed native menu", () => scope.HasOpenRename() ? null : scope);
            Require(scope.FindDialog() == null, "Invoke should dismiss the native menu.");
            Pass("Native popup ignores Invoke and requires a click");
        }

        private static void InvokeMenu(ZoomParticipant caller, ZoomRenameWindows scope)
        {
            var more = ZoomRenameWindows.FindMore(caller);
            Require(more != null && ZoomAccessibility.Activate(more.Element), "Unable to open the participant menu.");
            var item = Until("owned native menu", () =>
            {
                var popup = scope.Handles().FirstOrDefault(h => ZoomWindows.IsZoomPopup(h, meeting));
                return popup == IntPtr.Zero ? null : ZoomRenameWindows.FindPopupRename(popup);
            });
            Require(ZoomAccessibility.Activate(item), "Unable to invoke the menu item.");
        }

        private static ZoomRenameDialog Open(ZoomParticipant caller, string prefill = null)
        {
            var scope = new ZoomRenameWindows(caller);
            InvokeMenu(caller, scope);
            return Until("owned rename dialog with its expected prefilled number", () =>
            {
                var dialog = scope.FindDialog();
                if (dialog == null) return null;
                var field = (ValuePattern)dialog.Edit.GetCurrentPattern(ValuePattern.Pattern);
                return field.Current.Value == (prefill ?? caller.Phone) ? dialog : null;
            });
        }

        private static void OpenDialog()
        {
            var caller = Reset();
            Click("Wrong");
            var dialog = Open(caller, "330000009025");
            Require(ZoomWindows.HasMeetingOwner(dialog.Window, meeting), "Dialog must be owned by the meeting.");
            var result = ZoomParticipantRename.ApplyOpenDialog(caller, Contact);
            Require(result.Error == Localize.Get("RenameDialogMismatch"), "Expected a mismatch, got " + (result.Error ?? "success"));
            string value = ((ValuePattern)dialog.Edit.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
            Require(value == "330000009025", "A mismatching field must remain unchanged. Actual " + value);
            Pass("Different number with the same suffix is rejected before editing");

            caller = Reset();
            Open(caller);
            VerifyRename(caller, ZoomParticipantRename.ApplyOpenDialog(caller, Contact));
            Pass("Verified rename through an open dialog and ValuePattern");

            caller = Reset();
            var shortContact = new Contact("025", Contact.Name);
            var match = ZoomContactMatch.Build(ZoomParticipantScan.Read(), new[] { shortContact }).Single();
            Require(match.Target != null && match.Target.Identity == caller.Identity && match.Contact == shortContact,
                "A stored 025 must match the unique caller ending in 9025.");
            Open(match.Target);
            VerifyRename(caller, ZoomParticipantRename.ApplyOpenDialog(match.Target, match.Contact));
            Pass("A stored three-digit suffix matches and renames a caller with a full number");
        }

        private static void VerifyRename(ZoomParticipant caller, ZoomRenameResult result)
        {
            Require(result.Error == null, "Rename failed: " + result.Error);
            var after = ZoomParticipantScan.Read();
            Require(after.HasParticipantList && after.AllowsRename && result.DisplayId == caller.Identity && after.Participants.Count == 0 &&
                after.DisplayIds(meeting, Contact.Name).SetEquals(new[] { caller.Identity }), "Wrong renamed row.");
        }

        // Explicit opt-in only. This exercises the real cursor and focused keyboard fallback.
        private static void Input()
        {
            var caller = Reset(true);
            var elapsed = Stopwatch.StartNew();
            VerifyRename(caller, ZoomParticipantRename.Apply(caller, Contact));
            Pass("More, native menu click, label-only field, focused keyboard input and save (" +
                elapsed.ElapsedMilliseconds + " ms)");
        }

        private static void LateInput(bool container)
        {
            var first = Reset(true);
            Click("Long");
            Click("Add");
            var scan = Wait("late caller at the bottom", s => s.AllowsRename && s.Participants.Count == 2);
            var contact = new Contact("1001", "Sam Winter");
            var matches = ZoomContactMatch.Build(scan, new[] { contact });
            Require(ZoomConflictRow.Build(matches, true, _ => false).Count == 0,
                "The unmatched first caller must not create a conflict.");
            var last = matches.Single(m => m.Contact == contact).Target;
            Require(last.IsOffscreen && ZoomParticipantRename.CanReachOffscreen(last) && OutsideViewport(last, container) &&
                !scan.Participants.First().Element.Current.IsOffscreen,
                "Checking access to the last row must leave the first caller in view.");
            var result = ZoomParticipantRename.Apply(last, contact);
            Require(result.Error == null, "Offscreen rename failed: " + result.Error);
            var after = ZoomParticipantScan.Read();
            Require(after.AllowsRename && result.DisplayId == last.Identity && after.DisplayIds(meeting, contact.Name).SetEquals(new[] { last.Identity }) &&
                after.Participants.Single().Identity == first.Identity, "Only the last caller should change.");
            Pass((container ? "ItemContainer" : "Direct") +
                " renames row 101 without manual scrolling and leaves the unmatched first caller untouched");
        }
    }
}
