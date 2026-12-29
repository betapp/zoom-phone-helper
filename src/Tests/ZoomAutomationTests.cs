using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ZoomHelper.Tests
{
    internal static class ZoomAutomationTests
    {
        internal static void Run()
        {
            TestRunner.Run("Direct rename options require the same phone and a single visible action", DirectRenameOptions);
            TestRunner.Run("Offscreen options require the same row, phone and exactly one enabled button", OffscreenOptions);
            TestRunner.Run("Direct Zoom menu discovery rejects ambiguous or disabled commands", DirectRenameMenu);
            TestRunner.Run("Rename dialogs require one edit field and one confirmation button", RenameDialogControls);
            TestRunner.Run("ItemContainer reads late callers in a virtualized list without moving the viewport", () => LongList(true));
            TestRunner.Run("Direct UI Automation reads offscreen rows and checks the participant count", () => LongList(false));
            TestRunner.RunWindow("Autopilot scrolls to the top with no match and after the last rename", AutopilotScroll);
            TestRunner.Run("Incomplete or repeated participant objects cannot authorize a rename", IncompleteRows);
            TestRunner.Run("Only joined callers count when the waiting room is open", ParticipantSections);
        }

        private static void WithControls(UIElement content, string title, Action<Window, IntPtr> test)
        {
            var window = new Window { Width = 330, Height = 240, Title = title, Content = content };
            try
            {
                TestRunner.ShowHidden(window);
                test(window, new WindowInteropHelper(window).Handle);
            }
            finally { window.Close(); }
        }

        // UI Automation must run off the thread that owns the test controls.
        private static void CheckAutomation(Action check)
        {
            TestRunner.Wait(Task.Run(check));
        }

        private static void DirectRenameOptions()
        {
            var buttons = new StackPanel();
            var second = new Button { Content = "Mehr", Visibility = Visibility.Collapsed };
            buttons.Children.Add(new Button { Content = "More" });
            buttons.Children.Add(second);
            WithControls(buttons, "49***0007, muted", (window, handle) =>
            {
                Func<string, bool> find = phone => ZoomRenameWindows.FindDirectMore(
                    AutomationElement.FromHandle(handle), phone) != null;
                CheckAutomation(() =>
                {
                    Assert.True(find("49***0007"), "The matching participant exposes a direct action.");
                    Assert.True(!find("33***0007"), "The same suffix cannot authorize a different number.");
                });
                second.Visibility = Visibility.Visible;
                window.UpdateLayout();
                CheckAutomation(() =>
                    Assert.True(!find("49***0007"), "Duplicate visible actions are ambiguous."));
            });
        }

        private static void OffscreenOptions()
        {
            var list = new DirectList();
            VirtualizingPanel.SetIsVirtualizing(list, false);
            AutomationProperties.SetName(list, "Participants (21)");
            for (int i = 0; i < 20; i++) list.Items.Add("Guest " + i);
            var actions = new StackPanel();
            var button = new Button { Content = "More" };
            actions.Children.Add(button);
            var row = new ListBoxItem { Content = actions };
            AutomationProperties.SetName(row, "49***0007, muted");
            AutomationProperties.SetIsOffscreenBehavior(row, IsOffscreenBehavior.FromClip);
            list.Items.Add(row);

            WithControls(list, "Meeting", (window, handle) =>
            {
                var target = ReadWindow(handle).Participants.Single();
                Assert.True(target.IsOffscreen, "The caller must start below the visible list.");
                Action<bool, string> verify = (expected, state) => CheckAutomation(() =>
                    Assert.Equal(expected, ZoomRenameWindows.OffscreenOptions(target) != null, "Caller options " + state));
                verify(true, "enabled");
                CheckAutomation(() =>
                {
                    var changed = new ZoomParticipant(target.Element, handle, target.Number, "different-row");
                    Assert.True(ZoomRenameWindows.OffscreenOptions(changed) == null, "A new row must be rejected.");
                    var other = new ZoomParticipant(target.Element, handle, ZoomPhoneNumber.Read("33***0007"), target.Identity);
                    Assert.True(ZoomRenameWindows.OffscreenOptions(other) == null, "A shared suffix does not identify a caller.");
                });
                button.IsEnabled = false;
                verify(false, "disabled");
                button.IsEnabled = true;
                actions.Children.Add(new Button { Content = "Weitere Optionen" });
                window.UpdateLayout();
                verify(false, "duplicated");
                Assert.Equal(-1, list.SelectedIndex, "Probing options never selects a participant.");
            });
        }

        private static void DirectRenameMenu()
        {
            var menu = new StackPanel();
            var rename = new MenuItem { Header = "Umbenennen…" };
            menu.Children.Add(rename);
            menu.Children.Add(new MenuItem { Header = "Remove" });
            WithControls(menu, "Participant options", (window, handle) =>
            {
                Action<bool, string> verify = (expected, state) => CheckAutomation(() =>
                {
                    var item = ZoomRenameWindows.FindDirectRename(AutomationElement.FromHandle(handle));
                    Assert.Equal(expected, item != null, "Rename menu discovery " + state);
                    Assert.Equal(expected, ZoomRenameWindows.FindPopupRename(handle) != null,
                        "Rename menu before clicking " + state);
                });
                verify(true, "enabled");
                rename.IsEnabled = false;
                window.UpdateLayout();
                verify(false, "disabled");
                rename.IsEnabled = true;
                menu.Children.Add(new MenuItem { Header = "Rename" });
                window.UpdateLayout();
                verify(false, "duplicated");
            });
        }

        private static void RenameDialogControls()
        {
            var controls = new StackPanel();
            var edit = new TextBox { Text = "49***0007" };
            controls.Children.Add(edit);
            controls.Children.Add(new Button { Content = "OK" });
            WithControls(controls, "Umbenennen", (window, handle) =>
            {
                Func<bool> detected = () => ZoomRenameWindows.ReadDialog(handle) != null;
                CheckAutomation(() => Assert.True(detected(), "Read the name field and confirmation button."));
                var extra = new TextBox();
                controls.Children.Add(extra);
                window.UpdateLayout();
                CheckAutomation(() => Assert.True(!detected(), "Two editable fields block a rename."));
                controls.Children.Remove(extra);
                controls.Children.Add(new Button { Content = "Save" });
                window.UpdateLayout();
                CheckAutomation(() => Assert.True(!detected(), "Two confirmation buttons block a rename."));
                Assert.Equal("49***0007", edit.Text, "Dialog discovery never writes into the field.");
            });
        }

        // Simulates Zoom's native list, which exposes row objects but no ItemContainer pattern.
        private sealed class DirectList : ListBox
        {
            protected override AutomationPeer OnCreateAutomationPeer()
            {
                return new DirectListPeer(this);
            }

            private sealed class DirectListPeer : ListBoxAutomationPeer
            {
                internal DirectListPeer(ListBox owner) : base(owner) { }

                public override object GetPattern(PatternInterface pattern)
                {
                    return pattern == PatternInterface.ItemContainer ? null : base.GetPattern(pattern);
                }
            }
        }

        private static void LongList(bool virtualized)
        {
            var list = virtualized ? new ListBox() : new DirectList();
            VirtualizingPanel.SetIsVirtualizing(list, virtualized);
            AutomationProperties.SetName(list, "Participants");
            var heading = new TextBlock { Text = "Teilnehmer (100)" };
            var layout = new DockPanel();
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            layout.Children.Add(list);
            list.Items.Add("49***1001, muted");
            for (int i = 2; i < 99; i++)
                list.Items.Add("Person " + i);
            list.Items.Add("Ada Zimmer, muted");
            WithControls(layout, "Participants", (window, handle) =>
            {
                list.Items.Add("49***9025, muted");
                window.UpdateLayout();
                int moves = 0;
                list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((sender, args) =>
                {
                    if (args.VerticalChange != 0) moves++;
                }));
                CheckAutomation(() =>
                {
                    var panel = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List));
                    object pattern;
                    Assert.Equal(virtualized, panel.TryGetCurrentPattern(ItemContainerPattern.Pattern, out pattern),
                        "The fixture must expose the expected UI Automation provider.");
                });
                ZoomParticipantScan scan = ReadWindow(handle);
                Assert.True(scan.HasParticipantList && scan.AllowsRename, "All 100 rows must be available.");
                Assert.Sequence(new[] { "1001", "9025" }, scan.Participants.Select(row => row.Suffix), "Include the last caller.");
                Assert.Equal(1, scan.DisplayIds(handle, "Ada Zimmer").Count, "Look up a renamed caller outside the viewport.");
                Assert.True(list.SelectedIndex == -1 && moves == 0, "Reading leaves selection and scroll position unchanged.");

                list.Items[99] = "33***1001, muted";
                window.UpdateLayout();
                scan = ReadWindow(handle);
                var match = ZoomContactMatch.Build(scan, new[] { new Contact("1001", "Ada") }).Single();
                Assert.Equal("MultiplePhoneMatches", match.ConflictKey, "An offscreen duplicate prevents a false match.");

                heading.Text = "Teilnehmer (101)";
                window.UpdateLayout();
                scan = ReadWindow(handle);
                Assert.True(scan.HasParticipantList && !scan.AllowsRename, "A missing participant blocks renaming.");
            });
        }

        private static void AutopilotScroll(Window directory)
        {
            var list = new ListBox();
            AutomationProperties.SetName(list, "Participants (32)");
            for (int i = 0; i < 30; i++) list.Items.Add("Guest " + i);
            list.Items.Add("49***1001, muted");
            list.Items.Add("49***9025, muted");
            WithControls(list, "Meeting", (window, handle) =>
            {
                var contacts = new List<Contact>();
                int renames = 0;
                var monitor = new ZoomMonitor(directory, () => contacts, () => true, () => { },
                    read: () => ScanWindow(handle),
                    probe: () => ZoomWindowPresence.Visible,
                    rename: (caller, contact) =>
                    {
                        Assert.True(!caller.Element.Current.IsOffscreen, "Do not scroll between renames.");
                        renames++;
                        return new ZoomRenameResult(null);
                    });
                Action check = () =>
                {
                    list.ScrollIntoView(list.Items[31]);
                    window.UpdateLayout();
                    Assert.Equal(2, ReadWindow(handle).Participants.Count(p => !p.IsOffscreen), "Both callers start in view.");
                    TestRunner.Wait(monitor.IsEnabled ? monitor.CheckAsync() : monitor.SetAutopilot(true));
                    window.UpdateLayout();
                    Assert.True(list.ItemContainerGenerator.ContainerFromIndex(0) != null && list.SelectedIndex == -1,
                        "The first row returns to view without selecting it.");
                    Assert.Equal(2, ReadWindow(handle).Participants.Count(p => p.IsOffscreen), "Both callers leave the viewport.");
                };
                check();
                Assert.Equal(0, renames, "The first scan has no matching contacts.");
                contacts.Add(new Contact("1001", "Ada"));
                contacts.Add(new Contact("9025", "Lin"));
                check();
                Assert.Equal(2, renames, "The second scan renames both callers.");
            });
        }

        private static ZoomParticipantScan ReadWindow(IntPtr handle)
        {
            var scan = Task.Run(() => ScanWindow(handle));
            TestRunner.Wait(scan);
            return scan.Result;
        }

        private static ZoomParticipantScan ScanWindow(IntPtr handle)
        {
            var scan = new ZoomParticipantScan();
            bool available = false;
            scan.ReadWindow(handle, handle, ref available);
            return scan;
        }

        private static ZoomParticipantRows Sections(int? count, params string[] labels)
        {
            var rows = new ZoomParticipantRows();
            for (int i = 0; i < labels.Length; i++)
                rows.Add(null, i.ToString(), labels[i]);
            rows.CheckCount(count, false);
            return rows;
        }

        private static void ParticipantSections()
        {
            const string waiting = "Warteraum (1), Erweitert, Optionen";
            const string pending = "490000001003, Zulassen";
            const string joined = "Beigetreten (2), Erweitert";
            const string phone = "490000009025, Telefon";
            var rows = Sections(2, waiting, pending, joined, "Alex", phone);
            Assert.True(rows.Complete, "The joined group agrees with the participant count.");
            Assert.Sequence(new[] { "Alex", phone }, rows.Items.Select(r => r.Label),
                "Exclude both headers and the waiting caller without losing the host.");
            Assert.True(Sections(1, "Waiting room (1), Expanded", "490000001003, Admit",
                "Joined (1), Expanded", phone).Complete, "English group labels work too.");
            Assert.True(!Sections(1, waiting, pending).Complete, "A waiting section alone cannot authorize a rename.");
            Assert.True(!Sections(1, pending).Complete, "Do not treat an isolated admission action as a joined caller.");
            Assert.True(!Sections(2, waiting, joined, "Alex", phone).Complete, "The announced waiting caller is missing.");
            Assert.True(!Sections(1, waiting, pending, joined, phone).Complete, "The joined count disagrees with the heading.");
            Assert.True(!Sections(1, "Joined (1), Collapsed", phone).Complete, "Collapsed groups are not reliable.");
            Assert.True(!Sections(1, "Alex", waiting, pending, "Beigetreten (1), Erweitert").Complete,
                "Reject unexpected group order even if both counts agree.");
            Assert.True(!Sections(null, joined, "Alex", phone).Complete, "Require an independent participant count.");
        }

        private static void IncompleteRows()
        {
            Assert.Equal((int?)42, ZoomParticipantScan.ParticipantCount("Participants (42)"), "Read the announced count.");
            Assert.Equal((int?)null, ZoomParticipantScan.ParticipantCount("Person 42"), "Ignore unrelated digits.");
            var rows = new ZoomParticipantRows();
            rows.Add(null, "a", "Ada");
            Assert.True(!rows.Add(null, "a", "Ada") && !rows.Complete, "Stop at a repeated runtime ID.");
            rows = new ZoomParticipantRows();
            rows.Add(null, "b", " ");
            Assert.True(!rows.Complete, "Missing labels can hide a competing number.");
            rows = new ZoomParticipantRows();
            rows.Add(null, "c", "Ada");
            rows.CheckCount(null, true);
            Assert.True(!rows.Complete, "An uncounted scrollable fallback may be only a viewport.");
        }
    }
}
