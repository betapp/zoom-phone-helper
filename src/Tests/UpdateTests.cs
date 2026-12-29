using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ZoomHelper.Tests
{
    internal static class UpdateTests
    {
        private const string Project = Program.UpdatePageUrl;
        private const string Tag = "v2.10.10";

        internal static void Run()
        {
            TestRunner.Run("Updates compare numeric versions and select the official EXE", LatestRelease);
            TestRunner.Run("Only explicit urgent flags escalate an update", UrgentFlag);
            TestRunner.RunWindow("Urgent updates wait for renames and keep a localized reminder after deferral", window =>
            {
                using (var folder = new TestFolder())
                    UrgentDialog(window, new UpdateInstaller(folder.File("Helper.exe")));
            });
            TestRunner.RunWindow("An offline restart keeps the urgent reminder until a fresh check resolves it", OfflineReminder);
            TestRunner.Run("Release tags and Windows file metadata agree on three version components", ReleaseVersions);
            TestRunner.Run("Updates require exactly one Zoom Phone Helper executable", ReleaseAssetNames);
            TestRunner.RunWindow("The update notice and manual check open the release notes before installing", UpdateDialogEntryPoints);
            TestRunner.RunWindow("The update dialog keeps its release notes visible during download", DownloadProgress);
            TestRunner.Run("Installing an update waits only a limited time for a Zoom rename", RenameTimeout);
            TestRunner.Run("Update failures distinguish TLS, verification, and local Windows errors", UpdateFailureDetails);
            TestRunner.Run("Updates reject malformed metadata and unexpected download hosts", RejectUnexpectedRelease);
            TestRunner.Run("A verified update preserves a recoverable executable and its profile", ReplaceAndRestore);
            TestRunner.Run("A bad digest or locked EXE prevents an update replacement", RejectUnsafeReplacement);
        }

        private static void LatestRelease()
        {
            string release = ReleaseDocument(Project, new string('a', 64));
            var candidate = Read(release, new Version(2, 10, 9)).Update;
            Assert.Equal(new Version(2, 10, 10), candidate.Version, "Compare 10 numerically with 9.");
            Assert.Equal(new string('a', 64), candidate.Digest, "Read the expected digest.");
            Assert.True(!candidate.IsImportant, "A routine patch appears inline.");
            Assert.True(Read(release, new Version(2, 9, 0)).Update.IsImportant, "A newer minor version is important.");
            const string important = "<!-- zoom-helper:important -->";
            Assert.True(WithNotes(important, new Version(2, 10, 9)).Update.IsImportant, "The important marker promotes a patch.");
            var latest = WithNotes(important, candidate.Version);
            Assert.True(latest.Update == null, "Do not reinstall the same version.");
            Assert.True(latest.Notes.Contains("zoom-helper:important"), "Keep release notes even when the version is current.");
            Assert.True(Read(release, new Version(2, 11, 0)).Update == null, "Do not downgrade.");
        }

        private static GitHubRelease WithNotes(string notes, Version installed, Version version = null)
        {
            string release = ReleaseDocument(Project, new string('a', 64));
            if (version != null) release = release.Replace(Tag, "v" + version);
            return Read(release.Insert(1, "\"body\":\"" + notes + "\","), installed);
        }

        private static void UrgentFlag()
        {
            const string urgent = "<!-- zoom-helper:urgent -->";
            var patch = new Version(2, 10, 9);
            var update = WithNotes(urgent, patch).Update;
            Assert.True(update.IsUrgent && update.IsImportant, "An urgent patch must prompt at startup.");
            Assert.True(WithNotes("<!-- zoom-helper:important -->\\n<!-- zoom-helper:URGENT -->", new Version(2, 9, 0)).Update.IsUrgent,
                "The urgent flag takes precedence over both the important marker and a minor upgrade.");
            Assert.True(!WithNotes("<!-- zoom-helper:important -->", patch).Update.IsUrgent, "Important remains a separate level.");
            Assert.True(!WithNotes("Urgent updates are supported.", patch).Update.IsImportant, "Prose cannot flag an update.");
            Assert.True(WithNotes(urgent, update.Version).Update == null, "Urgency cannot force a reinstall.");
        }

        private static void UrgentDialog(Window window, UpdateInstaller installer)
        {
            var dialogs = new DialogHost(window);
            var hint = (Button)window.FindName("PatchUpdateNotice");
            var host = (ContentControl)window.FindName("DialogContent");
            var installed = Program.AppVersion;
            var next = new Version(installed.Major, installed.Minor, installed.Build + 1);
            var release = WithNotes("<!-- zoom-helper:urgent -->\\nFix for callers.", installed, next);
            bool renaming = true;
            var prompt = new UpdatePrompt(window, dialogs, () => renaming, () => { }, () => { }, () => release, installer);
            TestRunner.Wait(prompt.Check(false));
            Assert.True(!dialogs.IsOpen, "An urgent update waits for a rename to finish.");
            renaming = false;
            prompt.ShowUpdateWhenReady();
            var view = (FrameworkElement)host.Content;
            Assert.Equal("Urgent update", ((TextBlock)view.FindName("ReleaseTitle")).Text, "Flag urgent patches explicitly.");
            Assert.Equal(Localize.Format("UrgentUpdateMessage", release.Version), ((TextBlock)view.FindName("ReleaseSummary")).Text,
                "Recommend the specific version.");
            Assert.Equal("Update now", ((Button)view.FindName("AcceptRelease")).Content, "Offer immediate installation.");
            var notes = ((FlowDocumentScrollViewer)view.FindName("NotesBody")).Document;
            Assert.Equal("Fix for callers.", new System.Windows.Documents.TextRange(notes.ContentStart, notes.ContentEnd).Text.Trim(),
                "Show the release notes without the flag.");
            var later = (Button)view.FindName("CancelRelease");
            Assert.Equal("Later", later.Content, "Deferring remains possible.");
            later.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            prompt.ShowUpdateWhenReady();
            Assert.True(!dialogs.IsOpen && hint.Visibility == Visibility.Visible, "Keep a reminder without reopening the dialog.");
            Assert.Equal(Application.Current.FindResource("Warning"), hint.Foreground, "Highlight the reminder.");
            Assert.Equal(HorizontalAlignment.Stretch, hint.HorizontalAlignment, "Use the full width for an urgent update.");
            Assert.Equal(next, installer.ReadUrgentReminder(), "Keep the version for an offline restart.");
            try
            {
                Localize.SetLanguage("de", Application.Current.Resources);
                prompt.RefreshText();
                Assert.Equal("Dringend · Update auf " + next, hint.Content, "The reminder follows the profile language.");
                hint.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view = (FrameworkElement)host.Content;
                Assert.Equal("Dringendes Update", ((TextBlock)view.FindName("ReleaseTitle")).Text, "Reopen the urgent dialog.");
                Assert.Equal("Jetzt aktualisieren", ((Button)view.FindName("AcceptRelease")).Content, "Localize the action.");
                dialogs.Close();
            }
            finally { Localize.SetLanguage("en", Application.Current.Resources); }
            release = WithNotes("Routine patch.", installed, next);
            TestRunner.Wait(prompt.Check(false));
            Assert.Equal(Application.Current.FindResource("Accent"), hint.Foreground, "An ordinary update clears the warning.");
            Assert.True(!dialogs.IsOpen && hint.Visibility == Visibility.Visible, "A routine patch stays inline.");
        }

        private static void OfflineReminder(Window window)
        {
            using (var folder = new TestFolder())
            {
                string path = folder.File("Helper.exe");
                var installed = Program.AppVersion;
                var next = new Version(installed.Major, installed.Minor, installed.Build + 1);
                var installer = new UpdateInstaller(path);
                installer.SaveUrgentReminder(installed);
                Assert.True(installer.ReadUrgentReminder() == null, "Installed updates leave no reminder.");
                installer.SaveUrgentReminder(next);

                var dialogs = new DialogHost(window);
                var hint = (Button)window.FindName("PatchUpdateNotice");
                int attempts = 0;
                var prompt = new UpdatePrompt(window, dialogs, () => false, () => { }, () => { }, () =>
                {
                    if (++attempts == 1) throw new WebException("Offline");
                    return new GitHubRelease(installed, "", null);
                }, new UpdateInstaller(path));
                TestRunner.Wait(prompt.Check(false));
                Assert.True(!dialogs.IsOpen && hint.Visibility == Visibility.Visible, "Show only the reminder while offline.");
                Assert.Equal(Localize.Format("UrgentUpdateHint", next), hint.Content, "Restore the pending version.");
                var checkedAgain = new TaskCompletionSource<bool>();
                dialogs.Changed += () => checkedAgain.TrySetResult(true);
                hint.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TestRunner.Wait(checkedAgain.Task);
                Assert.Equal(2, attempts, "Clicking the cached reminder must check GitHub again.");
                Assert.True(hint.Visibility == Visibility.Collapsed && installer.ReadUrgentReminder() == null,
                    "Remove a withdrawn update from the window and disk.");
            }
        }

        private static void ReleaseVersions()
        {
            var installed = Program.AppVersion;
            Assert.True(installed.Build >= 0 && installed.Revision == -1, "The app displays major.minor.patch.");
            string path = Assembly.GetExecutingAssembly().Location;
            Assert.Equal(installed, GitHubUpdate.FileVersion(path), "A zero Windows revision does not change the release version.");
            string release = ReleaseDocument(Project, Digest(path));
            string tag = "v" + installed;
            var current = Read(release.Replace(Tag, tag), installed);
            Assert.True(current.Update == null, "A three-part tag cannot reinstall the current file.");
            Assert.True(Read(release.Replace(Tag, tag + ".0"), installed).Update == null,
                "A zero-padded transition tag cannot reinstall the current file.");
            var next = Read(release.Replace(Tag, tag), new Version(2, 13, 0)).Update;
            Assert.True(next.IsImportant, "The new minor release opens the update dialog.");
            GitHubUpdate.VerifyFile(path, next.Version, next.Digest);
            var mismatch = new Version(installed.Major, installed.Minor, installed.Build + 1);
            Assert.Throws<InvalidDataException>(() => GitHubUpdate.VerifyFile(path, mismatch, next.Digest),
                "A valid digest cannot override a mismatched patch version.");
            foreach (string invalid in new[] { "v2.14", "v2.14.0.1", "v2.014.0", "2.14.0", "v2.14.0-beta" })
                Assert.Throws<InvalidDataException>(() => Read(release.Replace(Tag, invalid), installed),
                    "Reject malformed version tags.");
        }

        private static void ReleaseAssetNames()
        {
            var installed = new Version(2, 10, 9);
            string digest = new string('a', 64);
            string release = ReleaseDocument(Project, digest);
            string unexpected = release.Replace("Zoom-Phone-Helper.exe", "Zoom-Helper.exe");
            Assert.Throws<InvalidDataException>(() => Read(unexpected, installed), "Reject a differently named executable.");

            string duplicate = release.Replace("]}", "," + ReleaseAsset(Project, digest) + "]}");
            Assert.Throws<InvalidDataException>(() => Read(duplicate, installed), "Require a unique official asset.");
        }

        private static void UpdateDialogEntryPoints(Window window)
        {
            var dialogs = new DialogHost(window);
            var notice = (Button)window.FindName("PatchUpdateNotice");
            var dialogContent = (ContentControl)window.FindName("DialogContent");
            string release = ReleaseDocument(Project, new string('a', 64));
            release = release.Replace("{\"tag_name\"", "{\"body\":\"### Changes\\n\\n- **Fixed** a bug.\",\"tag_name\"");
            var candidate = Read(release, new Version(2, 10, 9));
            var prompt = new UpdatePrompt(window, dialogs, () => false, () => { },
                () => { throw new InvalidOperationException("Startup must not install an update."); }, () => candidate);

            TestRunner.Wait(prompt.Check(false));
            Assert.Equal(Visibility.Visible, notice.Visibility, "A patch shows the inline action.");
            Assert.True(!dialogs.IsOpen, "A normal patch does not open a dialog.");

            notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var patchDialog = (FrameworkElement)dialogContent.Content;
            Assert.True(patchDialog != null, "The patch notice opens a confirmation dialog.");
            Assert.Equal(Localize.Get("UpdateAvailableTitle"), ((TextBlock)patchDialog.FindName("ReleaseTitle")).Text,
                "The patch dialog names the available update.");
            Assert.Equal("Update", ((Button)patchDialog.FindName("AcceptRelease")).Content,
                "The primary action is labeled Update.");
            Assert.Equal(2, ((FlowDocumentScrollViewer)patchDialog.FindName("NotesBody")).Document.Blocks.Count,
                "The dialog shows the patch notes before the download.");
            dialogs.Close();

            TestRunner.Wait(prompt.Check(true));
            Assert.True(dialogs.IsOpen, "Manually checking opens the patch dialog immediately.");
            dialogs.Close();

            candidate = Read(release, candidate.Version);
            TestRunner.Wait(prompt.Check(true));
            var currentDialog = (FrameworkElement)dialogContent.Content;
            Assert.Equal("Update", ((TextBlock)currentDialog.FindName("NoticeTitle")).Text,
                "The update check result uses the short dialog title.");
            dialogs.Close();

            prompt.ShowAbout();
            var about = (FrameworkElement)dialogContent.Content;
            Assert.Equal(Localize.Format("ReleaseNotesHeading", Program.AppVersion),
                ((TextBlock)about.FindName("NotesHeading")).Text,
                "A newer local build uses its embedded notes instead of the previous release's instructions.");
            dialogs.Close();

            candidate = Read(release, new Version(2, 9, 0));
            dialogs.Notify("Active dialog", "Complete the current action first.");
            object activeDialog = dialogContent.Content;
            TestRunner.Wait(prompt.Check(false));
            Assert.Equal(activeDialog, dialogContent.Content, "An active dialog stays in place.");
            dialogs.Close();
            TestRunner.Wait(window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
            var updateDialog = (FrameworkElement)dialogContent.Content;
            Assert.True(updateDialog != null, "The important update opens after the active dialog closes.");
            Assert.Equal(Localize.Get("ImportantUpdateTitle"), ((TextBlock)updateDialog.FindName("ReleaseTitle")).Text,
                "Important updates have a dedicated dialog.");
            Assert.Equal(2, ((FlowDocumentScrollViewer)updateDialog.FindName("NotesBody")).Document.Blocks.Count,
                "The update dialogue formats the heading and list from GitHub.");
            Assert.Equal(Visibility.Collapsed, notice.Visibility, "The important update uses the dialog.");

            dialogs.Close();
            var picker = new Border();
            dialogs.Show(picker, null, allowsUpdate: true);
            TestRunner.Wait(prompt.Check(false));
            Assert.True(!ReferenceEquals(picker, dialogContent.Content), "The startup picker can show an important update.");
            dialogs.Close();
            Assert.Equal(picker, dialogContent.Content, "Dismissing the update restores the startup picker.");
        }

        private static void DownloadProgress(Window window)
        {
            var dialogs = new DialogHost(window);
            var dialogContent = (ContentControl)window.FindName("DialogContent");
            var installation = new TaskCompletionSource<bool>();
            Action<string> showStatus = null;
            int installRequests = 0;
            var version = new Version(2, 11, 0);
            string downloading = Localize.Format("UpdateDownloading", version);
            ReleaseInfoDialog.Show(dialogs, Localize.Get("UpdateAvailableTitle"), "", version, "- New release",
                status =>
                {
                    installRequests++;
                    showStatus = status;
                    status(downloading);
                    return installation.Task;
                });

            var view = (FrameworkElement)dialogContent.Content;
            var accept = (Button)view.FindName("AcceptRelease");
            var cancel = (Button)view.FindName("CancelRelease");
            var progress = (FrameworkElement)view.FindName("UpdateProgress");
            var bar = (ProgressBar)view.FindName("DownloadProgressBar");
            var statusText = (TextBlock)view.FindName("UpdateProgressText");
            Assert.Equal(Visibility.Collapsed, progress.Visibility, "Progress is hidden before confirmation.");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Visibility.Visible, progress.Visibility, "Progress appears when the download starts.");
            Assert.True(bar.IsIndeterminate && !accept.IsEnabled && !cancel.IsEnabled,
                "The download animates the bar and prevents duplicate actions.");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, installRequests, "A repeated click cannot start a second download.");
            Assert.Equal(downloading, statusText.Text, "The dialog explains what the progress bar represents.");
            Assert.Equal(view, dialogContent.Content, "The release notes remain in the same dialog.");

            string restarting = Localize.Get("UpdateRestarting");
            showStatus(restarting);
            Assert.Equal(restarting, statusText.Text, "The progress status changes when preparing to restart.");
            installation.SetResult(true);
        }

        private static void RenameTimeout()
        {
            int checks = 0;
            TestRunner.Wait(UpdatePrompt.WaitForZoomRename(() => checks++ == 0, TimeSpan.FromSeconds(2)));
            Assert.Equal(2, checks, "Proceed when the active rename finishes.");
            Assert.Throws<TimeoutException>(() =>
                TestRunner.Wait(UpdatePrompt.WaitForZoomRename(() => true, TimeSpan.Zero)),
                "Abort before replacing the app if Zoom keeps renaming past the deadline.");
        }

        private static void UpdateFailureDetails()
        {
            Assert.Equal(Localize.Get("UpdateTlsFailure"),
                UpdatePrompt.DescribeFailure(new WebException("TLS", WebExceptionStatus.SecureChannelFailure)),
                "Explain a TLS failure instead of reporting a bad download.");
            Assert.Equal(Localize.Get("UpdateVerificationFailure"),
                UpdatePrompt.DescribeFailure(new InvalidDataException()),
                "Report the failed verification.");
            Assert.Equal(Localize.Get("UpdateNetworkTimeout"),
                UpdatePrompt.DescribeFailure(new WebException("Timeout", WebExceptionStatus.Timeout)),
                "A stalled connection is reported as a download timeout.");
            Assert.Equal(Localize.Get("UpdateRenameTimeout"),
                UpdatePrompt.DescribeFailure(new TimeoutException()), "Explain that Zoom is still renaming.");
            Assert.Equal(Localize.Get("FileAccessDenied"),
                UpdatePrompt.DescribeFailure(new UnauthorizedAccessException()),
                "Explain a local permission error.");
        }

        private static void RejectUnexpectedRelease()
        {
            var installed = new Version(2, 10, 9);
            string release = ReleaseDocument(Project, new string('a', 64));
            Assert.Throws<InvalidDataException>(() => Read(release.Replace("sha256:", ""), installed), "Require a SHA-256 digest.");
            Assert.Throws<InvalidDataException>(() => Read(ReleaseDocument("https://example.org", new string('a', 64)), installed),
                "Require a download belonging to the configured project.");
            Assert.Throws<InvalidDataException>(() => Read(release.Replace("false", "true"), installed), "Reject a prerelease.");
            Assert.True(!GitHubUpdate.IsDownloadHost(new Uri("http://release-assets.githubusercontent.com/asset")), "Do not allow HTTP.");
            Assert.True(!GitHubUpdate.IsDownloadHost(new Uri("https://github.com.example.org/asset")), "Do not allow lookalike hosts.");
        }

        private static void ReplaceAndRestore()
        {
            using (var folder = new TestFolder())
            {
                string executable = folder.File("Zoom-Phone-Helper.exe");
                string profile = folder.File("profile - sample.json");
                const string oldExe = "old executable fixture";
                const string profileData = "{ \"contacts\": [] }";
                File.WriteAllText(executable, oldExe);
                File.WriteAllText(profile, profileData);
                string candidate = CandidateFixture(folder);
                string digest = Digest(candidate);
                var installer = new UpdateInstaller(executable);

                installer.Replace(GitHubUpdate.FileVersion(candidate), digest);
                Assert.Equal(digest, Digest(executable), "Install only the verified executable.");
                Assert.Equal(profileData, File.ReadAllText(profile), "Keep profile data beside the executable.");

                installer.Restore();
                Assert.Equal(oldExe, File.ReadAllText(executable), "Restore the prior executable.");
                Assert.Equal(profileData, File.ReadAllText(profile), "Keep profile data when restoring the executable.");
            }
        }

        private static void RejectUnsafeReplacement()
        {
            using (var folder = new TestFolder())
            {
                string executable = folder.File("Zoom-Phone-Helper.exe");
                File.WriteAllText(executable, "unchanged");
                string candidate = CandidateFixture(folder);
                var installer = new UpdateInstaller(executable);
                var version = GitHubUpdate.FileVersion(candidate);
                Assert.Throws<InvalidDataException>(() => installer.Replace(version, new string('0', 64)), "Reject corrupt data.");
                using (File.Open(executable, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.Throws<IOException>(() => installer.Replace(version, Digest(candidate)), "Respect an open file lock.");
                Assert.Equal("unchanged", File.ReadAllText(executable), "Leave the original executable in place.");
            }
        }

        private static string CandidateFixture(TestFolder folder)
        {
            string candidate = folder.File(Path.Combine(".zoom-helper-update", "Pending.exe"));
            Directory.CreateDirectory(Path.GetDirectoryName(candidate));
            File.Copy(Assembly.GetExecutingAssembly().Location, candidate);
            return candidate;
        }

        private static GitHubRelease Read(string document, Version installed)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(document)))
                return GitHubUpdate.ReadRelease(stream, new Uri(Project), installed);
        }

        private static string ReleaseDocument(string downloadProject, string digest)
        {
            string assets = ReleaseAsset(downloadProject, digest);
            return "{\"tag_name\":\"" + Tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":[" + assets + "]}";
        }

        private static string ReleaseAsset(string downloadProject, string digest)
        {
            const string name = "Zoom-Phone-Helper.exe";
            return "{\"name\":\"" + name + "\",\"size\":111104,\"digest\":\"sha256:" + digest + "\"," +
                "\"browser_download_url\":\"" + downloadProject + "/releases/download/" + Tag + "/" + name + "\"}";
        }

        private static string Digest(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var sha256 = SHA256.Create())
                return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
        }
    }
}
