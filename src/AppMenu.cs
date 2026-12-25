using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ZoomHelper
{
    internal sealed class AppMenu
    {
        private readonly ContextMenu menu;
        private readonly DialogHost dialogs;
        private readonly Func<ProfileSettings> getProfile;
        private readonly MenuItem help = new MenuItem { InputGestureText = "F1" };
        private readonly MenuItem about = new MenuItem();
        private readonly MenuItem updates = new MenuItem();
        private readonly MenuItem pulse = new MenuItem { IsCheckable = true };
        private readonly MenuItem interval = new MenuItem();
        private readonly MenuItem repository = new MenuItem { ToolTip = Program.UpdatePageUrl };

        internal AppMenu(Button button, DialogHost dialogs, Func<Task> checkForUpdates, Action showAbout,
            Func<ProfileSettings> getProfile, Action<bool> setScreenPulse, Action<int> setPollInterval)
        {
            this.dialogs = dialogs;
            this.getProfile = getProfile;
            menu = button.ContextMenu;
            menu.Items.Add(pulse);
            menu.Items.Add(interval);
            menu.Items.Add(updates);
            menu.Items.Add(help);
            menu.Items.Add(about);
            repository.Icon = new Path
            {
                Width = 13,
                Height = 15,
                Data = (Geometry)Application.Current.FindResource("GitBranchIcon"),
                Stroke = (Brush)Application.Current.FindResource("Accent"),
                StrokeThickness = 1.4,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            menu.Items.Add(repository);

            help.Click += delegate { ShowHelp(); };
            about.Click += delegate { showAbout(); };
            updates.Click += async delegate { await checkForUpdates(); };
            pulse.Click += delegate { if (getProfile() != null) setScreenPulse(pulse.IsChecked); };
            interval.Click += delegate
            {
                var profile = getProfile();
                if (profile != null)
                    PollIntervalEditor.Show(dialogs, profile.PollIntervalSeconds, setPollInterval);
            };
            repository.Click += delegate { OpenRepository(); };
            menu.Opened += delegate { RefreshOptions(); };
            button.Click += delegate
            {
                menu.PlacementTarget = button;
                menu.IsOpen = true;
            };
            RefreshLanguage();
        }

        internal bool IsOpen { get { return menu.IsOpen; } }

        private void RefreshOptions()
        {
            var profile = getProfile();
            pulse.IsEnabled = interval.IsEnabled = profile != null;
            pulse.IsChecked = profile != null && profile.ScreenPulse != false;
            interval.Header = Localize.Format("PollIntervalOption",
                profile == null ? ProfileSettings.DefaultPollIntervalSeconds : profile.PollIntervalSeconds);
        }

        internal void RefreshLanguage()
        {
            help.Header = Localize.Get("Help");
            about.Header = Localize.Get("About");
            updates.Header = Localize.Get("CheckUpdates");
            pulse.Header = Localize.Get("ScreenPulseOption");
            repository.Header = Localize.Get("Repository");
            RefreshOptions();
        }

        private void OpenRepository()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(Program.UpdatePageUrl) { UseShellExecute = true }))
                {
                }
            }
            catch (Win32Exception)
            {
                dialogs.Notify(Localize.Get("Repository"), Localize.Format("RepositoryOpenFailed", Program.UpdatePageUrl));
            }
        }

        internal void ShowHelp()
        {
            var view = Program.Load<Border>("Help.xaml");
            var close = (Button)view.FindName("CloseHelp");
            close.Click += delegate { dialogs.Close(); };
            dialogs.Show(view, close);
        }

    }
}
