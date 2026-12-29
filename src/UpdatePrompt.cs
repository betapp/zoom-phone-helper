using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class UpdatePrompt
    {
        private readonly DialogHost dialogs;
        private readonly Button hint;
        private readonly Func<bool> zoomIsRenaming;
        private readonly Action saveWindow;
        private readonly Action restart;
        private readonly Func<GitHubRelease> findRelease;
        private readonly UpdateInstaller installer;
        private Version urgentVersion;
        private GitHubRelease latest;
        private GitHubUpdate Available { get { return latest == null ? null : latest.Update; } }
        private bool checking;
        private bool interactiveCheck;
        private bool showUpdatePending;
        private bool installing;
        private bool closed;

        internal UpdatePrompt(Window window, DialogHost dialogs, Func<bool> zoomIsRenaming,
            Action saveWindow, Action restart, Func<GitHubRelease> findRelease = null, UpdateInstaller installer = null)
        {
            this.dialogs = dialogs;
            this.zoomIsRenaming = zoomIsRenaming;
            this.saveWindow = saveWindow;
            this.restart = restart;
            this.findRelease = findRelease ?? FindRelease;
            this.installer = installer ?? new UpdateInstaller(UpdateInstaller.RunningExecutable);
            hint = (Button)window.FindName("PatchUpdateNotice");
            hint.Click += async delegate
            {
                if (Available == null)
                {
                    await Check(true);
                    return;
                }
                showUpdatePending = true;
                ShowUpdateWhenReady();
            };
            dialogs.Changed += delegate { window.Dispatcher.BeginInvoke(new Action(ShowUpdateWhenReady)); };
            window.Closed += delegate { closed = true; };
        }

        internal async Task Check(bool interactive)
        {
            if (closed || installing)
                return;
            interactiveCheck |= interactive;
            if (checking)
                return;

            checking = true;
            try
            {
                if (latest == null && urgentVersion == null)
                {
                    urgentVersion = installer.ReadUrgentReminder();
                    if (urgentVersion != null) RefreshText();
                }
                var release = await Task.Run(findRelease);
                if (closed || installing)
                    return;

                latest = release;
                var update = Available;
                var urgent = update != null && update.IsUrgent ? update.Version : null;
                if (urgent != urgentVersion)
                {
                    urgentVersion = urgent;
                    installer.SaveUrgentReminder(urgent);
                }
                showUpdatePending = update != null && (update.IsImportant || interactiveCheck || showUpdatePending);
                RefreshText();
                ShowUpdateWhenReady();
                if (update == null && interactiveCheck && !dialogs.IsOpen)
                    Notify("UpdateCurrent", Program.AppVersion);
            }
            catch (Exception error)
            {
                if (!UpdateInstaller.IsUpdateError(error))
                    throw;

                string detail = DescribeFailure(error);
                if (!closed && !installing && interactiveCheck && !dialogs.IsOpen)
                    Notify("UpdateUnavailable", Localize.Get("UpdateCheckFailure"), detail, Program.UpdatePageUrl);
            }
            finally
            {
                interactiveCheck = false;
                checking = false;
            }
        }

        internal void RefreshText()
        {
            var available = Available;
            bool urgent = urgentVersion != null;
            if (!urgent && (available == null || available.IsImportant))
            {
                hint.Visibility = Visibility.Collapsed;
                return;
            }
            hint.Content = Localize.Format(urgent ? "UrgentUpdateHint" : "PatchUpdateHint", urgentVersion ?? available.Version);
            hint.SetResourceReference(Button.ForegroundProperty, urgent ? "Warning" : "Accent");
            hint.SetResourceReference(Button.BorderBrushProperty, urgent ? "Warning" : "Stroke");
            hint.HorizontalAlignment = urgent ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            hint.Visibility = Visibility.Visible;
        }

        internal void ShowUpdateWhenReady()
        {
            var update = Available;
            if (closed || !showUpdatePending || update == null || installing || !dialogs.CanOfferUpdate || zoomIsRenaming())
                return;

            showUpdatePending = false;
            string title = update.IsUrgent ? "UrgentUpdateTitle" :
                update.IsImportant ? "ImportantUpdateTitle" : "UpdateAvailableTitle";
            string message = update.IsUrgent ? "UrgentUpdateMessage" : "ImportantUpdateMessage";
            ReleaseInfoDialog.Show(dialogs, Localize.Get(title), Localize.Format(message, update.Version),
                update.Version, latest.Notes, status => InstallAvailable(update, status), update.IsUrgent);
        }

        private async Task InstallAvailable(GitHubUpdate update, Action<string> showStatus)
        {
            if (closed || installing)
                return;

            installing = true;
            dialogs.IsBusy = true;

            Exception failure = null;
            try
            {
                showStatus(Localize.Format("UpdateDownloading", update.Version));
                await Task.Run(() => installer.Stage(update));
                showStatus(Localize.Get("UpdateRestarting"));
                await WaitForZoomRename(zoomIsRenaming, TimeSpan.FromSeconds(30));

                saveWindow();
                installer.Start(update);
                dialogs.IsBusy = false;
                restart();
            }
            catch (Exception error)
            {
                if (!UpdateInstaller.IsUpdateError(error))
                    throw;

                failure = error;
            }
            finally
            {
                installing = false;
                dialogs.IsBusy = false;
            }

            if (failure != null)
            {
                dialogs.Close();
                Notify("UpdateUnavailable", Localize.Get("UpdatePreparationFailure"), DescribeFailure(failure), Program.UpdatePageUrl);
            }
        }

        internal static async Task WaitForZoomRename(Func<bool> zoomIsRenaming, TimeSpan timeout)
        {
            var elapsed = Stopwatch.StartNew();
            while (zoomIsRenaming())
            {
                if (elapsed.Elapsed >= timeout)
                    throw new TimeoutException("Timed out waiting for the active Zoom rename.");
                await Task.Delay(150);
            }
        }

        internal void ShowAbout()
        {
            bool hasReleaseNotes = latest != null && latest.Version >= Program.AppVersion && !string.IsNullOrWhiteSpace(latest.Notes);
            string summary = Localize.Format("VersionLabel", Program.AppVersion) + "\n\n" + Localize.Get("AboutDetails");
            ReleaseInfoDialog.Show(dialogs, Localize.Get("About"), summary,
                hasReleaseNotes ? latest.Version : Program.AppVersion,
                hasReleaseNotes ? latest.Notes : Localize.Get("EmbeddedReleaseNotes"));
        }

        private void Notify(string key, params object[] values)
        {
            dialogs.Notify(Localize.Get("UpdateDialogTitle"), Localize.Format(key, values));
        }

        internal static string DescribeFailure(Exception error)
        {
            var network = error as WebException;
            if (network != null)
            {
                using (var response = network.Response as HttpWebResponse)
                {
                    if (response != null)
                        return response.StatusCode == HttpStatusCode.NotFound
                            ? Localize.Get("UpdateReleaseNotReachable")
                            : Localize.Format("UpdateHttpFailure", (int)response.StatusCode);
                }
                if (network.Status == WebExceptionStatus.SecureChannelFailure || network.Status == WebExceptionStatus.TrustFailure)
                    return Localize.Get("UpdateTlsFailure");
                if (network.Status == WebExceptionStatus.Timeout)
                    return Localize.Get("UpdateNetworkTimeout");
                return Localize.Get("UpdateNetworkFailure");
            }
            if (error is InvalidDataException || error is SerializationException)
                return Localize.Get("UpdateVerificationFailure");
            if (error is TimeoutException)
                return Localize.Get("UpdateRenameTimeout");
            if (Program.IsFileError(error))
                return Program.DescribeFileError(error);
            var windowsError = error as Win32Exception;
            return windowsError != null
                ? Localize.Format("UpdateProcessFailure", windowsError.NativeErrorCode)
                : Localize.Get("UpdateInstallFailed");
        }

        private static GitHubRelease FindRelease()
        {
            return GitHubUpdate.Check(Program.UpdatePageUrl, Program.AppVersion);
        }
    }
}
