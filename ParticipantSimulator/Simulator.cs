using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ZoomHelper;

[assembly: AssemblyTitle("Zoom Phone Helper – Participant Simulator")]
[assembly: AssemblyProduct("Zoom Phone Helper – Participant Simulator")]
[assembly: AssemblyDescription("Local test fixture with simulated participants")]

namespace ParticipantSimulator
{
    internal sealed class Simulator
    {
        private readonly ObservableCollection<Participant> people = new ObservableCollection<Participant>();
        private readonly ParticipantPanel panel;
        private readonly ParticipantList list;
        private readonly NativeWindow meeting;
        private readonly RenameWindows rename;
        private readonly Button waiting;
        private readonly Button visibility;
        private readonly Button late;
        private readonly DispatcherTimer arrival = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly TextBlock arrivalStatus = new TextBlock
        {
            Margin = new Thickness(2, 0, 0, 6), FontSize = 13, MinHeight = 18
        };
        private int secondsLeft;
        private readonly CheckBox partial = Option("Partial");
        private readonly CheckBox wrong = Option("Wrong");
        private readonly CheckBox labelOnly = Option("LabelOnly");
        private Participant pending;
        private int sequence;

        [STAThread]
        private static void Main(string[] args)
        {
            bool releasePanel = string.Equals(Path.GetFileName(typeof(Simulator).Assembly.Location), "Zoom.exe",
                StringComparison.OrdinalIgnoreCase);
            if (!releasePanel && !args.Contains("--isolated"))
            {
                // Standalone users launch ParticipantSimulator.exe. Helper 2.12 requires a known process name.
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Helper-2.12", "Zoom.exe");
                string options = PanelTrace.Options(args);
                Process.Start(new ProcessStartInfo(path, options) { UseShellExecute = false }).Dispose();
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Localize.SetLanguage(args.Contains("--english") ? "en" : "de", app.Resources);
            using (var stream = typeof(Simulator).Assembly.GetManifestResourceStream("Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
            bool paired = args.Contains("--paired");
            string recording = PanelTrace.InputFile(args);
            NativeWindow window;
            if (recording == null)
                window = new Simulator(args.Contains("--item-container"), paired, releasePanel, args.Contains("--focusable"), args.Contains("--clipped")).meeting;
            else
            {
                PanelTrace trace;
                try { trace = PanelTrace.Load(recording); }
                catch (Exception error)
                {
                    if (!(error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is ArgumentException ||
                        error is System.Runtime.Serialization.SerializationException)) throw;
                    MessageBox.Show(Localize.Get("InvalidRecording"), Localize.Get("Title"));
                    return;
                }
                Localize.SetLanguage(trace.English ? "en" : "de", app.Resources);
                window = new PanelReplay(trace, paired, releasePanel).Window;
            }
            using (window)
            {
                window.Closed += delegate { app.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); };
                window.Show();
                Dispatcher.Run();
            }
        }

        private Simulator(bool itemContainer, bool paired, bool releasePanel, bool focusable, bool clipped)
        {
            if (clipped) itemContainer = false;
            list = new ParticipantList(itemContainer, ShowMore) { Width = 372, FocusableRows = focusable, Clipped = clipped };
            AutomationProperties.SetName(list, Localize.Get("List"));
            panel = new ParticipantPanel(AddCaller, list.MuteAll, ToggleList) { Width = 372 };
            panel.SetList(list);

            var controls = new StackPanel { Margin = new Thickness(14) };
            controls.Children.Add(new TextBlock
            {
                Text = Localize.Get("Controls"), FontSize = 16, FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White, Margin = new Thickness(2, 0, 0, 10)
            });
            controls.Children.Add(late = Command("Late", ScheduleCaller, true));
            arrivalStatus.Foreground = (Brush)Application.Current.FindResource("Accent");
            controls.Children.Add(arrivalStatus);
            controls.Children.Add(Command("Add", AddCaller));
            controls.Children.Add(Command("Leave", RemoveCaller));
            controls.Children.Add(Command("Long", FillList));
            controls.Children.Add(Command("Jump", () => list.ScrollIntoView(people.Last())));
            controls.Children.Add(Command("Duplicate", Duplicate));
            controls.Children.Add(Command("Masked", () => people.Add(Participant.Caller("490000000007", true))));
            controls.Children.Add(waiting = Command("Waiting", ToggleWaiting));
            controls.Children.Add(visibility = Command("Hide", ToggleList));
            controls.Children.Add(partial);
            controls.Children.Add(wrong);
            controls.Children.Add(labelOnly);
            controls.Children.Add(Command("Reset", Reset));
            controls.Children.Add(new TextBlock
            {
                Text = Localize.Get("Note"), Foreground = (Brush)Application.Current.FindResource("Muted"),
                Margin = new Thickness(2, 8, 0, 0), FontSize = 12
            });
            var layout = new DockPanel { Background = (Brush)Application.Current.FindResource("Surface") };
            DockPanel.SetDock(panel, Dock.Left);
            layout.Children.Add(panel);
            layout.Children.Add(new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            string title = Localize.Get("Title") + (itemContainer ? " · ItemContainer" : " · Zoom 7.3");
            if (releasePanel) title += " · Helper 2.12";
            meeting = new NativeWindow("ConfMultiTabContentWndClass", title, 604, (clipped ? 194 : 703) + ParticipantPanel.SurroundHeight,
                layout, IntPtr.Zero, false, paired);
            if (clipped) meeting.Wheel += list.ScrollWheel;
            meeting.Closed += arrival.Stop;
            arrival.Tick += delegate
            {
                if (--secondsLeft > 0)
                    late.Content = Localize.Format("Countdown", secondsLeft);
                else
                {
                    CancelArrival();
                    AddCaller();
                }
            };
            rename = new RenameWindows(meeting);
            list.ItemsSource = people;
            people.CollectionChanged += delegate { UpdateHeading(); };
            partial.Checked += delegate { UpdateHeading(); };
            partial.Unchecked += delegate { UpdateHeading(); };
            Reset();
        }

        internal static Button Command(string key, Action action, bool primary = false)
        {
            var button = new Button
            {
                Content = Localize.Get(key), Style = (Style)Application.Current.FindResource(primary ? "PrimaryButton" : "AppButton"),
                Height = 34, Margin = new Thickness(0, 0, 0, 6)
            };
            AutomationProperties.SetAutomationId(button, key);
            button.Click += delegate { action(); };
            return button;
        }

        private static CheckBox Option(string key)
        {
            var check = new CheckBox
            {
                Content = Localize.Get(key), Foreground = Brushes.White, Margin = new Thickness(2, 5, 0, 9),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(check, key);
            return check;
        }

        private void UpdateHeading()
        {
            int count = people.Count(p => !p.IsGroup && p != pending) + (partial.IsChecked == true ? 1 : 0);
            panel.SetCount(count);
            if (pending != null && people.Count >= 3 && people[2].IsGroup)
                people[2].SetSection(Localize.Format("JoinedSection", count));
        }

        private void Reset()
        {
            CancelArrival();
            arrivalStatus.Text = "";
            rename.Close();
            if (list.Visibility != Visibility.Visible) ToggleList();
            pending = null;
            waiting.Content = Localize.Get("Waiting");
            partial.IsChecked = wrong.IsChecked = false;
            labelOnly.IsChecked = true;
            sequence = 0;
            people.Clear();
            people.Add(new Participant("Alex", Localize.Get("Host")));
            if (list.Clipped)
            {
                people.Add(NextCaller());
                people.Add(NextCaller());
            }
            // Keep the test profile's known contact at the very end.
            people.Add(Participant.Caller("490000009025"));
            if (list.Clipped) ToggleWaiting();
            list.ScrollIntoView(people[0]);
        }

        private void FillList()
        {
            // Preserve existing rows, selection and viewport as a meeting grows.
            int count = people.Count(p => !p.IsGroup && p != pending);
            for (int i = count + 1; i <= 100; i++)
                people.Add(new Participant(Localize.Format("Guest", i)));
        }

        private void ScheduleCaller()
        {
            FillList();
            secondsLeft = 5;
            late.Content = Localize.Format("Countdown", secondsLeft);
            late.IsEnabled = false;
            arrival.Start();
        }

        private void CancelArrival()
        {
            arrival.Stop();
            late.Content = Localize.Get("Late");
            late.IsEnabled = true;
        }

        private void AddCaller()
        {
            var caller = NextCaller();
            people.Add(caller);
            arrivalStatus.Text = Localize.Format("Joined", people.Count, caller.Number.Substring(8));
        }

        private Participant NextCaller()
        {
            return Participant.Caller("49000000" + (1001 + sequence++ % 8000));
        }

        private void RemoveCaller()
        {
            var caller = people.LastOrDefault(p => p.IsPhone && p != pending);
            if (caller != null)
            {
                people.Remove(caller);
                arrivalStatus.Text = "";
            }
        }

        private void Duplicate()
        {
            var caller = people.LastOrDefault(p => p.IsPhone && p != pending);
            if (caller == null) return;
            people.Add(Participant.Caller("49000001" + caller.Number.Substring(8)));
        }

        private void ToggleWaiting()
        {
            // Zoom temporarily exposes two group headers as ListItems while someone waits.
            if (pending != null)
            {
                var admitted = pending;
                admitted.Waiting = false;
                pending = null;
                for (int i = 0; i < 3; i++) people.RemoveAt(0);
                waiting.Content = Localize.Get("Waiting");
                people.Add(admitted);
            }
            else
            {
                pending = NextCaller();
                pending.Waiting = true;
                people.Insert(0, new Participant(Localize.Format("JoinedSection", people.Count), group: true));
                people.Insert(0, pending);
                people.Insert(0, new Participant(Localize.Format("WaitingSection", 1), group: true));
                waiting.Content = Localize.Get("Admit");
            }
        }

        private void ToggleList()
        {
            bool hide = list.Visibility == Visibility.Visible;
            list.Visibility = panel.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
            visibility.Content = Localize.Get(hide ? "Show" : "Hide");
        }

        private void ShowMore(Participant person)
        {
            rename.Open(person, wrong.IsChecked == true, labelOnly.IsChecked == true, () => people.Contains(person));
        }
    }
}
