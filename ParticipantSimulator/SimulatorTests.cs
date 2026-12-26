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
                PanelTrace trace = null;
                Pseudonyms();
                Run("", delegate
                {
                    DirectList();
                    DismissOnInvoke();
                    LongList(false);
                    CheckNonFocusableList();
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

        private static void Run(string arguments, Action tests)
        {
            try
            {
                var child = ZoomProcessFilter.Start(arguments);
                Require(child.ProcessName == "ParticipantSimulator", "Isolated tests must not start the release-compatible copy.");
                var scan = Wait("initial participant list", s => s.AllowsRename && s.Participants.Count == 1);
                meeting = scan.Participants.Single().Meeting;
                Require(ZoomWindows.ProcessId(meeting) == child.Id && new ZoomWindows().TopLevel().Count == 1,
                    "The helper must see only its own simulator process.");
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

        private static T Until<T>(string description, Func<T> read) where T : class
        {
            var time = Stopwatch.StartNew();
            do
            {
                var result = ZoomAccessibility.Attempt(read);
                if (result != null) return result;
                Thread.Sleep(50);
            } while (time.ElapsedMilliseconds < 8000);
            throw new TimeoutException(description);
        }

        private static ZoomParticipantScan Wait(string description, Func<ZoomParticipantScan, bool> ready)
        {
            return Until(description, () =>
            {
                var scan = ZoomParticipantScan.Read();
                return ready(scan) ? scan : null;
            });
        }

        private static AutomationElement Find(AutomationProperty property, object value)
        {
            return AutomationElement.FromHandle(meeting).FindFirst(TreeScope.Descendants, new PropertyCondition(property, value));
        }

        private static void Click(string id)
        {
            var control = Find(AutomationElement.AutomationIdProperty, id);
            Require(control != null, "Missing scenario control " + id);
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
            Wait("full recording list", s => s.DisplayIds(meeting, "Gast 100").Count == 1);
            var full = snapshot();
            Click("Add");
            Wait("late recording row", s => s.Participants.Count == 2);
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
            Wait("temporary heading mismatch", s => !s.AllowsRename);
            var partial = snapshot();
            Require(partial.Count == 102 && partial.Rows.Count == 101, "Record a divergent heading exactly.");
            Click("Leave");
            Wait("caller left", s => s.Participants.Count == 1);
            snapshot();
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
            try
            {
                var child = ZoomProcessFilter.Start(PanelTrace.Options(new[] { "--replay", path }));
                meeting = Until("replay window", () => new ZoomWindows().TopLevel()
                    .Select(h => new { Handle = h }).FirstOrDefault()).Handle;
                Require(ZoomWindows.ProcessId(meeting) == child.Id, "Read only our isolated replay.");
                for (int i = 0; i < trace.Frames.Count; i++)
                {
                    if (i > 0) Click("NextFrame");
                    var expected = trace.Frames[i];
                    PanelFrame observed = null;
                    try
                    {
                        Until("snapshot " + (i + 1), () =>
                        {
                            observed = recorder.Capture(new[] { meeting });
                            return expected.SameState(observed) ? observed : null;
                        });
                    }
                    catch (TimeoutException)
                    {
                        if (observed != null)
                        {
                            Console.Error.WriteLine("Expected {0} rows at {1}, got {2} at {3}, size {4}x{5}, count {6}.",
                                expected.Rows.Count, expected.Scroll, observed.Rows.Count, observed.Scroll,
                                observed.Width, observed.Height, observed.Count);
                            for (int j = 0; j < Math.Min(expected.Rows.Count, observed.Rows.Count); j++)
                                if (!expected.Rows[j].SameState(observed.Rows[j]))
                                {
                                    Console.Error.WriteLine("First different row: " + (j + 1));
                                    break;
                                }
                        }
                        throw;
                    }
                }
                Pass(trace.Frames.Count + " replayed UI Automation snapshots match the recording");
            }
            finally { ZoomProcessFilter.Stop(); }
        }

        private static void DirectList()
        {
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var caller = ZoomParticipantScan.Read().Participants.Single();
            var host = TreeWalker.RawViewWalker.GetFirstChild(list);
            var selection = ((SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern)).Current;
            Require(!list.Current.IsKeyboardFocusable && !host.Current.IsKeyboardFocusable &&
                !selection.CanSelectMultiple && selection.IsSelectionRequired && selection.GetSelection().Length == 0,
                "The measured Zoom host row is not focusable and the initial selection is empty.");
            var buttons = host.FindAll(TreeScope.Descendants, new PropertyCondition(
                AutomationElement.ControlTypeProperty, ControlType.SplitButton));
            Require(buttons.Count == 1 && buttons[0].Current.Name.StartsWith("Weitere Optionen") &&
                !buttons[0].Current.IsKeyboardFocusable, "Host options must be present in addition to the phone options.");
            var nodes = host.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
            var expected = new[] { ControlType.Pane, ControlType.Pane, ControlType.Button, ControlType.Pane,
                ControlType.Pane, ControlType.Text, ControlType.Text, ControlType.Button, ControlType.Button, ControlType.SplitButton };
            Require(nodes.Select(n => n.Current.ControlType).SequenceEqual(expected),
                "The host row must expose the ten Zoom controls in their measured order.");
            foreach (var node in nodes)
            {
                var type = node.Current.ControlType;
                var patterns = node.GetSupportedPatterns();
                Require(type == ControlType.Button || type == ControlType.SplitButton
                    ? patterns.SequenceEqual(new[] { InvokePattern.Pattern }) : patterns.Length == 0,
                    "Avoid extra WPF patterns in the row.");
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
            Pass("Live Zoom host control tree, action positions, focus and selection semantics");
            Require(list.GetSupportedPatterns().SequenceEqual(new[] { SelectionPattern.Pattern }) &&
                caller.Element.GetSupportedPatterns().SequenceEqual(new[] { SelectionItemPattern.Pattern }),
                "Direct mode must expose only Selection and SelectionItem.");
            var more = ZoomRenameWindows.FindMore(caller);
            Require(caller.Phone == "490000009025" && caller.Identity != null && more != null &&
                more.Element.Current.ControlType == ControlType.SplitButton &&
                ZoomRenameWindows.FindMore(caller, true) == null, "Expected an actionable SplitButton below the row pane.");
            Pass("Zoom 7.3 list, phone label, row identity and nested SplitButton");
        }

        private static void LongList(bool container)
        {
            var original = ZoomParticipantScan.Read().Participants.Single();
            Click(container ? "Long" : "Late");
            var scan = Wait("100 rows", s => s.AllowsRename && s.Participants.Count == 1 &&
                s.DisplayIds(meeting, container ? "Guest 100" : "Gast 100").Count == 1);
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var rows = ZoomParticipantRows.Read(list, 100);
            Require(rows.Complete && rows.UsesItemContainer == container && rows.Items.Count == 100,
                "Unexpected list provider or row count.");
            var first = scan.Participants.Single();
            Require(first.Identity == original.Identity && first.Suffix == "9025" && !first.Element.Current.IsOffscreen,
                "Filling the meeting must keep the original caller visible and preserve the row.");
            if (container) Click("Add");
            scan = Wait("late join", s => s.HasParticipantList && s.AllowsRename && s.Participants.Count == 2);
            var last = scan.Participants.Last();
            var updated = ZoomParticipantRows.Read(list, 101);
            Require(updated.Complete && updated.Items.Last().Identity == last.Identity && last.Suffix == "1001" &&
                OutsideViewport(last, container) && scan.Participants.First().Identity == first.Identity,
                "Late join or row identity lost.");
            var matches = ZoomContactMatch.Build(scan, new[] { Contact, new Contact("1001", "Sam Winter") });
            Require(matches.Count == 2 && matches.Single(m => m.Suffix == "1001").Target == last,
                "The caller at the end must be matched before the user scrolls.");
            var selection = (SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern);
            Require(selection.Current.GetSelection().Length == 0 && !rows.Items.First().Element.Current.IsOffscreen,
                "Reading changed the selection or viewport.");
            Pass((container ? "ItemContainer" : "Direct") + " finds 9025 and late caller 1001 at row 101 without scrolling");
            if (container) return;

            Click("Jump");
            Wait("scroll to last row", s => s.Participants.Any(p => p.Identity == last.Identity && p.IsOffscreen &&
                list.Current.BoundingRectangle.Contains(p.Element.Current.BoundingRectangle)) &&
                s.Participants.Any(p => p.Identity == first.Identity && p.IsOffscreen));
            Pass("The late row scrolls into view while UI Automation still reports it as offscreen");
            Click("Duplicate");
            scan = Wait("duplicate suffix", s => s.Participants.Count == 3 && s.AllowsRename);
            var conflict = ZoomContactMatch.Build(scan, new[] { new Contact("1001", "Sam") }).Single(m => m.Suffix == "1001");
            Require(conflict.Target == null && conflict.ConflictKey == "MultiplePhoneMatches", "Duplicate must block matching.");
            Pass("Scroll preserves the row identity and a late duplicate blocks assignment");
        }

        private static void CheckNonFocusableList()
        {
            Reset(true);
            Click("Long");
            Click("Jump");
            var list = Find(AutomationElement.ControlTypeProperty, ControlType.List);
            var first = TreeWalker.RawViewWalker.GetFirstChild(list);
            Until("non-focusable first row offscreen", () => first.Current.IsOffscreen ? first : null);
            var scan = ZoomParticipantScan.ReadAndScrollToTop();
            Require(scan.AllowsRename && !first.Current.IsKeyboardFocusable && first.Current.IsOffscreen,
                "A selection-only list with no focusable first item cannot use the focus fallback.");
            Pass("A non-focusable Zoom host row exposes the limitation of the scroll-to-top fallback");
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
            Wait("waiting room groups", s => s.Participants.Count == 2 && !s.AllowsRename);
            Click("Waiting");
            Wait("admission", s => s.AllowsRename && s.Participants.Count == 2);
            Pass("Wrong heading count and waiting room groups block renames until the list is complete");

            Click("Hide");
            Wait("hidden list", s => !s.HasParticipantList);
            Click("Hide");
            Wait("visible list", s => s.HasParticipantList && s.Participants.Count == 2);
            Click("Leave");
            Wait("departure", s => s.Participants.Count == 1);
            Click("Masked");
            var masked = Wait("masked suffix", s => s.AllowsRename && s.Participants.Any(p => p.Suffix == "007"));
            var match = ZoomContactMatch.Build(masked, new[] { new Contact("0007", "Mia") }).Single(m => m.Suffix == "007");
            Require(match.Target != null, "Three visible digits should match a unique contact.");
            Pass("Panel reopening, departure and three visible digits");

            Open(match.Target);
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

        private static ZoomRenameDialog Open(ZoomParticipant caller)
        {
            var scope = new ZoomRenameWindows(caller);
            InvokeMenu(caller, scope);
            return Until("owned rename dialog", scope.FindDialog);
        }

        private static void OpenDialog()
        {
            var caller = Reset();
            Click("Wrong");
            var dialog = Open(caller);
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
            Require(result.DisplayId == caller.Identity && after.Participants.Count == 0 &&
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
            Require(result.DisplayId == last.Identity && after.DisplayIds(meeting, contact.Name).SetEquals(new[] { last.Identity }) &&
                after.Participants.Single().Identity == first.Identity, "Only the last caller should change.");
            Pass((container ? "ItemContainer" : "Direct") +
                " renames row 101 without manual scrolling and leaves the unmatched first caller untouched");
        }
    }
}
