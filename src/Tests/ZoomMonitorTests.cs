using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper.Tests
{
    internal static class ZoomMonitorTests
    {
        internal static void Run()
        {
            TestRunner.RunWindow("Autopilot applies the profile interval and normalizes changes", PollInterval);
            TestRunner.RunWindow("A hidden caller does not stop Autopilot or block other callers", DeferredCaller);
            TestRunner.RunWindow("Autopilot stops after three consecutive rename failures", RepeatedFailures);
            TestRunner.RunWindow("Autopilot waits for a visible Zoom window before pulsing", PulseRequiresZoom);
            TestRunner.RunWindow("Only changes in presence or conflicts refresh the directory during checks", DirectoryRefresh);
            TestRunner.RunWindow("Newer manual scan wins over a delayed window probe", DelayedProbe);
            TestRunner.RunWindow("Profile changes invalidate a delayed automatic scan", DelayedAutomaticScan);
        }

        private static void PollInterval(Window window)
        {
            var contacts = new List<Contact>();
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                probe: () => ZoomWindowPresence.NotRunning);
            monitor.ChangeProfile(new ProfileSettings { Autopilot = true, PollIntervalSeconds = 60 });
            Assert.Equal(60, monitor.PollIntervalSeconds, "The timer takes the profile interval.");
            monitor.PollIntervalSeconds = 17;
            Assert.Equal(20, monitor.PollIntervalSeconds, "The active timer only accepts ten-second steps.");
            Assert.True(monitor.IsEnabled, "Changing the interval leaves Autopilot enabled.");
            monitor.ChangeProfile(new ProfileSettings());
            Assert.Equal(10, monitor.PollIntervalSeconds, "A new profile restores the default timer interval.");
            monitor.ChangeProfile(null);
        }

        private static void DeferredCaller(Window window)
        {
            var contacts = new List<Contact> { new Contact("1001", "Ada"), new Contact("9025", "Lin") };
            var scan = ZoomTests.Scan(true, "49***1001", "49***9025");
            scan.Participants[0].IsOffscreen = true;
            var calls = new List<string>();
            bool defer = false;
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                read: () => scan, probe: () => ZoomWindowPresence.Visible,
                rename: (participant, contact) =>
                {
                    Assert.True(!participant.IsOffscreen, "Skip unreachable callers before opening a dialog.");
                    calls.Add(contact.Name);
                    return defer ? ZoomRenameResult.WaitForVisibility() : new ZoomRenameResult(null);
                });
            TestRunner.Wait(monitor.SetAutopilot(true));
            Assert.Sequence(new[] { "Lin" }, calls, "Rename the accessible participant first.");
            Assert.Equal(ContactPresence.Pending, monitor.GetPresence(contacts[0]), "The hidden caller stays matched.");
            scan.Participants.RemoveAt(1);
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(1, calls.Count, "A hidden row does not cause a rename attempt.");

            scan.Participants[0].IsOffscreen = false;
            defer = true;
            for (int i = 0; i < 3; i++) TestRunner.Wait(monitor.CheckAsync());
            Assert.True(monitor.IsEnabled && calls.Count == 4, "Three deferred attempts are not three failures.");
            Assert.Equal(1, ((ListBox)window.FindName("ZoomLog")).Items.Count, "A deferred caller emits no warning.");
            defer = false;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.True(monitor.IsCurrentlyRenamed(contacts[0]), "Resume when the caller becomes reachable.");
        }

        private static void RepeatedFailures(Window window)
        {
            var contacts = new List<Contact> { new Contact("1007", "Ada Zimmer") };
            int failures = 0;
            int stops = 0;
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                read: () => ZoomTests.Scan(true, "49***007"),
                rename: (participant, name) =>
                {
                    failures++;
                    return new ZoomRenameResult("Synthetic rename failure.");
                },
                probe: () => ZoomWindowPresence.Visible, autopilotStopped: () => stops++);
            TestRunner.Wait(monitor.SetAutopilot(true));
            TestRunner.Wait(monitor.CheckAsync());
            Assert.True(monitor.IsEnabled, "Two failures leave Autopilot active.");
            TestRunner.Wait(monitor.CheckAsync());
            Assert.True(!monitor.IsEnabled && !monitor.IsRenaming, "Third failure disables Autopilot.");
            Assert.Equal(3, failures, "Exactly three rename attempts were made.");
            Assert.Equal(1, stops, "The stop callback fires once.");
        }

        private static void PulseRequiresZoom(Window window)
        {
            var contacts = new List<Contact>();
            var indicator = (FrameworkElement)window.FindName("ZoomCheckIndicator");
            var status = (TextBlock)window.FindName("ZoomStatus");
            ZoomWindowPresence probed = ZoomWindowPresence.NotRunning;
            ZoomWindowPresence scanned = ZoomWindowPresence.Visible;
            ZoomMonitor monitor = null;
            int pulses = 0;
            int scans = 0;
            bool allowPulse = true;
            var target = new ZoomPulseTarget(IntPtr.Zero, new Rect(100, 100, 500, 300), new Rect[0]);
            ZoomPulseTarget scannedTarget = target;
            monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                probe: () => probed, read: () =>
                {
                    scans++;
                    return new ZoomParticipantScan(windowPresence: scanned) { Status = "Mock participant list", PulseTarget = scannedTarget };
                },
                pulse: region =>
                {
                    if (region != null)
                        Assert.Equal(target, region, "The monitor forwards the scan's pulse target.");
                    bool active = region != null && allowPulse;
                    if (active)
                        pulses++;
                    monitor.SetPulseActive(active);
                });

            Action<ZoomWindowPresence, string, int, int> check = (presence, tag, reads, flashes) =>
            {
                probed = presence;
                TestRunner.Wait(monitor.IsEnabled ? monitor.CheckAsync() : monitor.SetAutopilot(true));
                string step = "Probe " + presence + ", scan " + scanned + ", pulse enabled " + allowPulse;
                Assert.True(monitor.IsEnabled, step + " must keep Autopilot active.");
                Assert.Equal(tag, (string)indicator.Tag, step + " indicator");
                Assert.Equal(reads, scans, step + " scans");
                Assert.Equal(flashes, pulses, step + " pulses");
            };
            Assert.Equal<object>(null, indicator.Tag, "The indicator starts gray.");
            check(ZoomWindowPresence.NotRunning, "Searching", 0, 0);
            Assert.Equal(Localize.Get("AutopilotSearching"), status.Text, "The status explains the search.");
            check(ZoomWindowPresence.Hidden, "Ready", 0, 0);
            check(ZoomWindowPresence.Visible, "Pulsing", 1, 1);
            monitor.SetPulseActive(false);
            Assert.Equal("Ready", (string)indicator.Tag, "A completed pulse returns to ready.");

            allowPulse = false;
            check(ZoomWindowPresence.Visible, "Ready", 2, 1);
            allowPulse = true;
            scannedTarget = null;
            check(ZoomWindowPresence.Visible, "Ready", 3, 1);
            scannedTarget = target;
            scanned = ZoomWindowPresence.NotRunning;
            check(ZoomWindowPresence.Visible, "Searching", 4, 1);
            check(ZoomWindowPresence.NotRunning, "Searching", 4, 1);

            monitor.Stop();
            Assert.Equal<object>(null, indicator.Tag, "Turning Autopilot off makes the indicator gray again.");
            monitor.SetManualCheck(true);
            Assert.Equal<object>(null, indicator.Tag, "A manual check keeps the gray indicator.");
            Assert.Equal(Localize.Get("ZoomCheckActive"), (string)indicator.ToolTip, "Manual checking is still accessible.");
            monitor.SetManualCheck(false);
        }

        private static void DirectoryRefresh(Window window)
        {
            var contacts = new List<Contact> { new Contact("0007", "Ada"), new Contact("0008", "Lin") };
            int refreshes = 0;
            ZoomParticipantScan scan = ZoomTests.Scan(true);
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => refreshes++,
                read: () => scan, probe: () => ZoomWindowPresence.Visible,
                rename: (target, contact) => { throw new TestFailure("No reachable caller should be renamed."); });
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(0, refreshes, "An idle window probe leaves the contact list alone.");
            TestRunner.Wait(monitor.SetAutopilot(true));
            refreshes = 0;
            Action<int, string[]> check = (expected, labels) =>
            {
                scan = ZoomTests.Scan(true, labels);
                foreach (var caller in scan.Participants) caller.IsOffscreen = true;
                string step = "Refreshes for [" + string.Join(", ", labels) + "]";
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal(expected, refreshes, step);
                TestRunner.Wait(monitor.CheckAsync());
                Assert.Equal(expected, refreshes, step + " on repeat");
            };
            check(0, new string[0]);
            check(1, new[] { "49***0007" });
            check(2, new[] { "49***0008" });
            check(3, new string[0]);
            check(3, new[] { "49***0009" });
            Assert.Equal(0, monitor.ConflictCount, "Unknown callers do not increase the conflict count.");
            Assert.Equal(0, ((ListBox)window.FindName("ZoomLog")).Items.Count, "No warning for an unmatched caller.");
            check(4, new[] { "49***0007", "33***0007", "49***0009" });
            Assert.Equal(2, monitor.ConflictCount, "Only the two competing callers count.");
            Assert.Equal(2, ((ListBox)window.FindName("ZoomLog")).Items.Count, "Each genuine conflict is logged once.");
            scan = ZoomTests.Scan(true, "49***0009");
            monitor.ReportManualScan(scan, ZoomContactMatch.Build(scan, contacts));
            Assert.Equal(0, monitor.ConflictCount, "The manual scan also clears conflicts for unmatched callers.");
        }

        private static void DelayedProbe(Window window)
        {
            var contact = new Contact("1007", "Ada Zimmer");
            var contacts = new List<Contact> { contact };
            using (var allowProbe = new ManualResetEventSlim())
            {
                var started = new TaskCompletionSource<bool>();
                var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { }, probe: () =>
                {
                    started.SetResult(true);
                    allowProbe.Wait();
                    return ZoomWindowPresence.NotRunning;
                });
                Task older = monitor.CheckAsync();
                try
                {
                    TestRunner.Wait(started.Task);
                    var scan = ZoomTests.Scan(true, "49***007");
                    monitor.ReportManualScan(scan, ZoomContactMatch.Build(scan, contacts));
                }
                finally { allowProbe.Set(); }
                TestRunner.Wait(older);
                Assert.Equal(ContactPresence.Pending, monitor.GetPresence(contact), "Older probes cannot wipe newer matches.");
            }
        }

        private static void DelayedAutomaticScan(Window window)
        {
            var previous = new Contact("1007", "Ada Zimmer");
            var next = new Contact("1007", "Zoe Adler");
            var contacts = new List<Contact> { previous };
            using (var allowScan = new ManualResetEventSlim())
            {
                int renames = 0;
                var readStarted = new TaskCompletionSource<bool>();
                var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { }, read: () =>
                {
                    readStarted.SetResult(true);
                    allowScan.Wait();
                    return ZoomTests.Scan(true, "49***007");
                }, rename: (participant, name) =>
                {
                    renames++;
                    return new ZoomRenameResult(null);
                }, probe: () => ZoomWindowPresence.Visible);
                Task older = monitor.SetAutopilot(true);
                try
                {
                    TestRunner.Wait(readStarted.Task);
                    contacts = new List<Contact> { next };
                    monitor.ChangeProfile(new ProfileSettings());
                }
                finally { allowScan.Set(); }
                TestRunner.Wait(older);
                Assert.Equal(0, renames, "A deferred scan must not rename anyone after a profile switch.");
                Assert.Equal(ContactPresence.Offline, monitor.GetPresence(next), "New profile has no stale Zoom match.");
            }
        }
    }
}
