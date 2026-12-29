using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ZoomHelper;
using Pane = ParticipantSimulator.ParticipantList.RowContent;
using ActionButton = ParticipantSimulator.ParticipantList.PanelButton;

namespace ParticipantSimulator
{
    // Geometry in device-independent units measured on Zoom Workplace 7.3 at 100%.
    internal sealed class ParticipantPanel : Grid
    {
        internal const int SurroundHeight = 48 + 16 + 52;
        private readonly Pane body = new Pane();
        private readonly Pane host = new Pane();
        private FrameworkElement currentList;
        private readonly ParticipantList.PanelText heading = new ParticipantList.PanelText
        {
            FontSize = 16, FontWeight = FontWeights.SemiBold, Height = 24, Margin = new Thickness(13, 0, 75, 0)
        };

        internal ParticipantPanel(Action invite, Action muteAll, Action hide)
        {
            Background = Brushes.White;
            var panel = new Pane();
            Children.Add(panel);
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            panel.RowDefinitions.Add(new RowDefinition());

            var header = new Pane();
            var bar = new Pane();
            header.Children.Add(bar);
            bar.Children.Add(heading);
            bar.Children.Add(Button("Collapse", 24, 24, () => body.Visibility =
                body.IsVisible ? Visibility.Hidden : Visibility.Visible, "\uE921", 41));
            bar.Children.Add(Button("Close", 24, 24, hide, "\uE8BB", 13));
            panel.Children.Add(header);

            // The accessibility provider places six panes between the list and the
            // common parent of the list and the participant count.
            SetRow(body, 1);
            panel.Children.Add(body);
            var parent = body;
            for (int i = 0; i < 4; i++)
            {
                var inner = new Pane();
                parent.Children.Add(inner);
                parent = inner;
            }
            parent.Children.Add(host);
            host.RowDefinitions.Add(new RowDefinition());
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            var spacer = new Pane();
            SetRow(spacer, 1);
            host.Children.Add(spacer);

            var footer = new Pane();
            SetRow(footer, 2);
            host.Children.Add(footer);
            var actions = new Pane();
            footer.Children.Add(actions);
            AddAction(actions, Button("Invite", 98, 40, invite), 98);
            AddAction(actions, Button("MuteAll", 0, 40, muteAll), 0);
            var menu = new ContextMenu();
            foreach (var command in new[] { "Invite", "MuteAll", "Close" })
            {
                var item = new MenuItem { Header = Localize.Get(command) };
                item.Click += delegate { (command == "Invite" ? invite : command == "MuteAll" ? muteAll : hide)(); };
                menu.Items.Add(item);
            }
            var options = Button("More", 98, 40, () => menu.IsOpen = true);
            options.Split = true;
            menu.PlacementTarget = options;
            AddAction(actions, options, 98);
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7) });
            var gap = new Pane();
            SetColumn(gap, 6);
            actions.Children.Add(gap);
        }

        internal void SetList(ParticipantList list)
        {
            if (currentList != null) host.Children.Remove(currentList);
            currentList = list.Clipped ? (FrameworkElement)new ClippedListHost(list) : list;
            host.Children.Insert(0, currentList);
            body.Visibility = Visibility.Visible;
            Visibility = Visibility.Visible;
        }

        internal void SetCount(int count)
        {
            heading.Text = count < 0 ? "" : Localize.Format("Heading", count);
        }

        private static void AddAction(Pane actions, ActionButton button, int width)
        {
            int column = actions.ColumnDefinitions.Count;
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
            var space = new Pane();
            SetColumn(space, column);
            actions.Children.Add(space);
            SetColumn(button, column + 1);
            actions.Children.Add(button);
        }

        private static ActionButton Button(string key, int width, int height, Action action, string glyph = null, int right = 0)
        {
            var button = new ActionButton
            {
                Content = glyph ?? Localize.Get(key), FontSize = 13, Width = width == 0 ? double.NaN : width, Height = height,
                Background = glyph == null ? new SolidColorBrush(Color.FromRgb(242, 244, 247)) : Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(35, 35, 51)), BorderThickness = new Thickness(),
                FontFamily = new FontFamily(glyph == null ? "Segoe UI" : "Segoe MDL2 Assets"),
                HorizontalAlignment = glyph == null ? HorizontalAlignment.Stretch : HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, right, 0), Focusable = false, ToolTip = Localize.Get(key)
            };
            AutomationProperties.SetName(button, Localize.Get(key));
            button.Click += delegate { action(); };
            return button;
        }
    }
}
