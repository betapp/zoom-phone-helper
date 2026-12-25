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
            TestRunner.RunWindow("Changing the poll interval reschedules an active Autopilot", PollInterval);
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
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { });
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
            var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { },
                read: () => scan, probe: () => ZoomWindowPresence.Visible,
                rename: (participant, contact) =>
                {
                    if (participant.IsOffscreen)
                        return ZoomRenameResult.WaitForVisibility();
                    calls.Add(contact.Name);
                    return new ZoomRenameResult(null);
                });
            TestRunner.Wait(monitor.SetAutopilot(true));
            Assert.Sequence(new[] { "Lin" }, calls, "Rename the accessible participant first.");
            Assert.Equal(ContactPresence.Pending, monitor.GetPresence(contacts[0]), "The hidden caller stays matched.");
            scan.Participants.RemoveAt(1);
            for (int i = 0; i < 3; i++)
                TestRunner.Wait(monitor.CheckAsync());
            Assert.True(monitor.IsEnabled && calls.Count == 1, "An invisible row is not a failed rename.");
            Assert.Equal(1, ((ListBox)window.FindName("ZoomLog")).Items.Count, "A deferred caller emits no warning.");
            scan.Participants[0].IsOffscreen = false;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Sequence(new[] { "Lin", "Ada" }, calls, "Resume when the participant becomes visible.");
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

            Assert.Equal<object>(null, indicator.Tag, "The indicator starts gray.");
            Assert.Equal(14d, status.FontSize, "The status text is larger.");
            TestRunner.Wait(monitor.SetAutopilot(true));
            Assert.Equal("Searching", (string)indicator.Tag, "Autopilot searches with the yellow-green indicator.");
            Assert.Equal(Localize.Get("AutopilotSearching"), status.Text, "The status explains the search.");
            Assert.Equal(0, pulses, "An absent Zoom process must not trigger the screen pulse.");
            Assert.Equal(0, scans, "A process search does not scan the participant list.");

            probed = ZoomWindowPresence.Hidden;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal("Ready", (string)indicator.Tag, "A detected process shows a blue indicator.");
            Assert.Equal(0, pulses, "A hidden window does not trigger a screen pulse.");
            Assert.Equal(0, scans, "A hidden window has no participant list to read.");

            probed = ZoomWindowPresence.Visible;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal("Pulsing", (string)indicator.Tag, "A live screen pulse gets a corona.");
            Assert.Equal(1, pulses, "A visible window triggers a single pulse.");
            Assert.Equal(1, scans, "A visible window triggers a scan.");
            monitor.SetPulseActive(false);
            Assert.Equal("Ready", (string)indicator.Tag, "The blue indicator stays after the pulse expires.");

            allowPulse = false;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal("Ready", (string)indicator.Tag, "A disabled pulse leaves the blue dot without corona.");
            Assert.Equal(1, pulses, "Disabling the pulse does not start another edge animation.");
            Assert.Equal(2, scans, "Disabling the effect leaves the Zoom check active.");

            allowPulse = true;
            scannedTarget = null;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal("Ready", (string)indicator.Tag, "A visible window without an outline stays blue.");
            Assert.Equal(1, pulses, "An ambiguous visible target does not trigger a pulse.");

            scannedTarget = target;
            scanned = ZoomWindowPresence.NotRunning;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal("Searching", (string)indicator.Tag, "A process lost mid-check returns to search.");
            Assert.Equal(1, pulses, "A window lost before the scan completes cannot pulse.");
            probed = ZoomWindowPresence.NotRunning;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(1, pulses, "The next search for the vanished process stays quiet.");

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
                rename: (target, contact) => { throw new InvalidOperationException("No caller is visible."); });
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(0, refreshes, "An idle window probe leaves the contact list alone.");
            TestRunner.Wait(monitor.SetAutopilot(true));
            refreshes = 0;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(0, refreshes, "An unchanged empty scan needs no refresh.");
            scan = ZoomTests.Scan(true, "49***0007");
            scan.Participants[0].IsOffscreen = true;
            TestRunner.Wait(monitor.CheckAsync());
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(1, refreshes, "Refresh once for a new caller.");
            scan = ZoomTests.Scan(true, "49***0008");
            scan.Participants[0].IsOffscreen = true;
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(2, refreshes, "The same count can refer to a different caller.");
            scan = ZoomTests.Scan(true);
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(3, refreshes, "The last caller leaving clears the presence indicator.");
            scan = ZoomTests.Scan(true, "49***0009");
            TestRunner.Wait(monitor.CheckAsync());
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(3, refreshes, "Unknown callers leave the directory unchanged.");
            Assert.Equal(0, monitor.ConflictCount, "Unknown callers do not increase the conflict count.");
            Assert.Equal(0, ((ListBox)window.FindName("ZoomLog")).Items.Count, "No warning for an unmatched caller.");
            scan = ZoomTests.Scan(true, "49***0007", "33***0007", "49***0009");
            TestRunner.Wait(monitor.CheckAsync());
            TestRunner.Wait(monitor.CheckAsync());
            Assert.Equal(4, refreshes, "A new conflict updates the controls only once.");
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
                var monitor = new ZoomMonitor(window, () => contacts, () => true, () => { }, probe: () =>
                {
                    allowProbe.Wait();
                    return ZoomWindowPresence.NotRunning;
                });
                Task older = monitor.CheckAsync();
                try
                {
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
