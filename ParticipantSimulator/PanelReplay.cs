using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ZoomHelper;

namespace ParticipantSimulator
{
    internal sealed class PanelReplay
    {
        private readonly PanelTrace trace;
        private readonly ObservableCollection<Participant> people = new ObservableCollection<Participant>();
        private readonly ParticipantPanel panel;
        private readonly TextBlock status = new TextBlock { Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 12) };
        private readonly Button next;
        private readonly Button play;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly Stopwatch playback = new Stopwatch();
        private int startedAt;
        private readonly RenameWindows rename;
        private ParticipantList list;
        private int index;
        internal readonly NativeWindow Window;

        internal PanelReplay(PanelTrace trace, bool paired, bool releasePanel)
        {
            this.trace = trace;
            var controls = new StackPanel { Width = 204, Margin = new Thickness(14) };
            controls.Children.Add(status);
            controls.Children.Add(next = Simulator.Command("NextFrame", () => Show(index + 1), true));
            controls.Children.Add(play = Simulator.Command("Play", TogglePlay));
            controls.Children.Add(Simulator.Command("Reset", () => { Pause(); Show(0); }));
            controls.Children.Add(new TextBlock
            {
                Text = Localize.Get("Note"), Foreground = (Brush)Application.Current.FindResource("Muted"),
                Margin = new Thickness(2, 8, 0, 0), FontSize = 12
            });
            panel = new ParticipantPanel(Invite, () => list.MuteAll(), () => { Pause(); panel.Visibility = Visibility.Collapsed; })
            {
                VerticalAlignment = VerticalAlignment.Top
            };
            var layout = new DockPanel { Background = (Brush)Application.Current.FindResource("Surface") };
            DockPanel.SetDock(controls, Dock.Right);
            layout.Children.Add(controls);
            layout.Children.Add(panel);
            string title = Localize.Get("Title") + " · " + Localize.Get("Replay") + (releasePanel ? " · Helper 2.12" : "");
            Window = new NativeWindow("ConfMultiTabContentWndClass", title, trace.Frames.Max(f => f.Width) + 232,
                Math.Max(240, trace.Frames.Max(f => f.Height) + ParticipantPanel.SurroundHeight),
                layout, IntPtr.Zero, false, paired);
            rename = new RenameWindows(Window);
            timer.Tick += delegate { Show(index + 1); };
            Window.Closed += timer.Stop;
            layout.Loaded += delegate { Show(0); };
        }

        private void Invite()
        {
            Pause();
            people.Add(new Participant(Localize.Format("Guest", people.Count + 1)));
            panel.SetCount(people.Count);
        }

        private void Pause()
        {
            timer.Stop();
            play.Content = Localize.Get("Play");
            next.IsEnabled = index + 1 < trace.Frames.Count;
        }

        private void TogglePlay()
        {
            if (timer.IsEnabled) { Pause(); return; }
            if (index + 1 == trace.Frames.Count) Show(0);
            play.Content = Localize.Get("Pause");
            next.IsEnabled = false;
            startedAt = trace.Frames[index].Milliseconds;
            playback.Restart();
            Schedule();
        }

        private void Schedule()
        {
            if (index + 1 >= trace.Frames.Count) { Pause(); return; }
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1,
                trace.Frames[index + 1].Milliseconds - startedAt - playback.ElapsedMilliseconds));
            timer.Start();
        }

        private void Show(int position)
        {
            if (position >= trace.Frames.Count) return;
            bool playing = timer.IsEnabled;
            timer.Stop();
            var frame = trace.Frames[position];
            if (position == 0 || frame.ListId != trace.Frames[index].ListId)
            {
                rename.Close();
                people.Clear();
                list = new ParticipantList(false, p => rename.Open(p, false, true, () => people.Contains(p)));
                AutomationProperties.SetName(list, Localize.Get("List"));
                ScrollViewer.SetCanContentScroll(list, false);
                list.ItemsSource = people;
                panel.SetList(list);
            }
            index = position;
            status.Text = Localize.Format("Frame", index + 1, trace.Frames.Count, frame.Milliseconds);
            play.IsEnabled = trace.Frames.Count > 1;
            next.IsEnabled = !playing && index + 1 < trace.Frames.Count;
            panel.Visibility = frame.Hidden ? Visibility.Collapsed : Visibility.Visible;
            if (frame.Hidden)
            {
                rename.Close();
                if (playing) Schedule();
                return;
            }
            list.SelectionRequired = frame.SelectionRequired;
            list.ListFocusable = frame.Focusable;
            panel.Width = frame.Width;
            panel.Height = frame.Height + ParticipantPanel.SurroundHeight;
            panel.SetCount(frame.Count);
            UpdatePeople(frame);
            list.UpdateLayout();
            if (frame.Rows.Count > 0) PositionRows(frame.Scroll);
            // The same participant can be physically visible while Zoom reports it as offscreen.
            // Override only inconsistent flags. All other rows continue to respond to scrolling.
            for (int i = 0; i < frame.Rows.Count; i++)
            {
                var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(i);
                double top = row.TranslatePoint(new Point(), list).Y;
                bool outside = top >= list.ActualHeight || top + row.ActualHeight <= 0;
                var behavior = outside == frame.Rows[i].Offscreen ? IsOffscreenBehavior.FromClip :
                    frame.Rows[i].Offscreen ? IsOffscreenBehavior.Offscreen : IsOffscreenBehavior.Onscreen;
                AutomationProperties.SetIsOffscreenBehavior(row, behavior);
            }
            if (playing) Schedule();
        }

        private void PositionRows(int offset)
        {
            var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var stack = (FrameworkElement)VisualTreeHelper.GetParent(first);
            var viewer = FindViewer(list);
            // A row-scrolling provider can leave space below its last full row. Preserve
            // this gap when replaying with pixel scrolling, without adding a fake row.
            double inset = first.TranslatePoint(new Point(), list).Y + viewer.VerticalOffset;
            double target = offset > 0 ? offset + inset : 0;
            double extra = Math.Max(0, target - (viewer.ScrollableHeight - stack.Margin.Bottom));
            stack.Margin = new Thickness(0, 0, 0, extra);
            list.UpdateLayout();
            viewer.ScrollToVerticalOffset(target);
            list.UpdateLayout();
        }

        internal static ScrollViewer FindViewer(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var viewer = child as ScrollViewer ?? FindViewer(child);
                if (viewer != null) return viewer;
            }
            return null;
        }

        private void UpdatePeople(PanelFrame frame)
        {
            // Moving an existing entry must preserve its UIA identity. A caller who leaves
            // and rejoins with the same digits must get a different identity.
            while (people.Count > 0 && people.Last().Recorded == null) people.RemoveAt(people.Count - 1);
            var existing = people.ToDictionary(p => p.Recorded.Id);
            var retained = new System.Collections.Generic.HashSet<int>(frame.Rows.Select(r => r.Id));
            for (int i = people.Count - 1; i >= 0; i--)
                if (!retained.Contains(people[i].Recorded.Id)) people.RemoveAt(i);

            for (int i = 0; i < frame.Rows.Count; i++)
            {
                var row = frame.Rows[i];
                Participant person;
                if (!existing.TryGetValue(row.Id, out person))
                {
                    person = new Participant("");
                    person.Apply(row);
                    people.Insert(i, person);
                }
                else
                {
                    if (people[i] != person) people.Move(people.IndexOf(person), i);
                    if (person.Modified || !person.Recorded.SameState(row))
                    {
                        person.Apply(row);
                        list.RefreshRow(person);
                    }
                }
            }
            list.SelectedIndex = frame.Rows.FindIndex(r => r.Selected);
        }
    }
}
