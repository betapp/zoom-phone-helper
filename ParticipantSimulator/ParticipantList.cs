using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using ZoomHelper;

namespace ParticipantSimulator
{
    internal sealed class ParticipantList : ListBox
    {
        private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(11, 92, 255));
        private static readonly Brush PaleBlue = new SolidColorBrush(Color.FromRgb(232, 241, 255));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(101, 109, 125));
        private static readonly FontFamily Icons = new FontFamily("Segoe MDL2 Assets");
        private readonly bool itemContainer;
        private readonly Action<Participant> more;

        internal ParticipantList(bool itemContainer, Action<Participant> more)
        {
            this.itemContainer = itemContainer;
            this.more = more;
            Background = Brushes.White;
            Foreground = new SolidColorBrush(Color.FromRgb(35, 35, 51));
            BorderThickness = new Thickness(0);
            FontSize = 14;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetIsVirtualizing(this, itemContainer);
        }

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            base.PrepareContainerForItemOverride(element, item);
            var row = (ListBoxItem)element;
            var person = (Participant)item;
            row.Height = person.IsGroup ? 40 : 46;
            row.Padding = new Thickness(10, 0, 6, 0);
            row.VerticalContentAlignment = VerticalAlignment.Center;
            AutomationProperties.SetIsOffscreenBehavior(row, IsOffscreenBehavior.FromClip);
            if (!itemContainer && person.IsPhone)
                row.Loaded += CaptureCallerVisibility;
            row.Content = CreateContent(person);
        }

        // Model a stale UIA flag for callers who join below the viewport. The visual row
        // still scrolls normally. The actual cause in Zoom's long lists is unknown.
        private void CaptureCallerVisibility(object sender, RoutedEventArgs args)
        {
            var row = (ListBoxItem)sender;
            row.Loaded -= CaptureCallerVisibility;
            if (ActualHeight > 0 && row.TranslatePoint(new Point(), this).Y >= ActualHeight)
                AutomationProperties.SetIsOffscreenBehavior(row, IsOffscreenBehavior.Offscreen);
        }

        private FrameworkElement CreateContent(Participant person)
        {
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var display = new Run();
            display.SetBinding(Run.TextProperty, new Binding("Name") { Source = person, Mode = BindingMode.OneWay });
            name.Inlines.Add(display);
            if (person.IsGroup)
            {
                name.FontWeight = FontWeights.SemiBold;
                return name;
            }

            var content = new RowContent();
            var avatar = new TextBlock
            {
                Text = person.IsPhone ? "\uE717" : StringInfo.GetNextTextElement(person.Name).ToUpperInvariant(),
                FontFamily = person.IsPhone ? Icons : FontFamily,
                FontWeight = FontWeights.SemiBold, Foreground = person.IsPhone ? Blue : Brushes.White,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
            content.Children.Add(new Border
            {
                Background = person.IsPhone ? PaleBlue : Blue, Child = avatar, CornerRadius = new CornerRadius(8),
                Width = 32, Height = 32, Margin = new Thickness(0, 0, 10, 0)
            });
            if (person.IsPhone)
            {
                var button = new OptionsButton
                {
                    Content = "\uE712", FontFamily = Icons, FontSize = 16, ToolTip = Localize.Get("More"),
                    Foreground = Blue, Background = PaleBlue, BorderThickness = new Thickness(0),
                    Width = 32, Height = 32
                };
                AutomationProperties.SetName(button, Localize.Get("Options"));
                button.Click += delegate { more(person); };
                DockPanel.SetDock(button, Dock.Right);
                content.Children.Add(button);
            }
            else
            {
                var status = new TextBlock
                {
                    Text = "\uE74F   \uE714", FontFamily = Icons, Foreground = Muted, FontSize = 16,
                    Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(status, Dock.Right);
                content.Children.Add(status);
            }
            var role = new Run { Foreground = Muted };
            role.SetBinding(Run.TextProperty, new Binding("Role") { Source = person, Mode = BindingMode.OneWay, StringFormat = " {0}" });
            name.Inlines.Add(role);
            name.Margin = new Thickness(0, 0, 6, 0);
            content.Children.Add(name);
            return content;
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new ListPeer(this);
        }

        // The observed phone row exposes a Pane and an invokable SplitButton one level below it.
        private sealed class RowContent : DockPanel
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new PanePeer(this); }

            private sealed class PanePeer : FrameworkElementAutomationPeer
            {
                internal PanePeer(FrameworkElement owner) : base(owner) { }
                protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Pane; }
            }
        }

        private sealed class OptionsButton : Button
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new OptionsPeer(this); }

            private sealed class OptionsPeer : ButtonAutomationPeer, IInvokeProvider
            {
                internal OptionsPeer(Button owner) : base(owner) { }
                protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.SplitButton; }

                // 2.12 enumerates the meeting's windows immediately after Invoke returns.
                // Publish the popup first so it is found through UIA on that first pass.
                void IInvokeProvider.Invoke() { ((OptionsButton)Owner).OnClick(); }
            }
        }

        // Zoom 7.3 exposes selection only. Keep WPF's additional patterns for the virtualized test case.
        private sealed class ListPeer : ListBoxAutomationPeer
        {
            internal ListPeer(ParticipantList list) : base(list) { }

            public override object GetPattern(PatternInterface pattern)
            {
                return ((ParticipantList)Owner).itemContainer || pattern == PatternInterface.Selection
                    ? base.GetPattern(pattern) : null;
            }

            protected override ItemAutomationPeer CreateItemAutomationPeer(object item)
            {
                return new RowPeer(item, this);
            }
        }

        private sealed class RowPeer : ListBoxItemAutomationPeer
        {
            internal RowPeer(object item, ListPeer parent) : base(item, parent) { }

            public override object GetPattern(PatternInterface pattern)
            {
                return ((ParticipantList)ItemsControlAutomationPeer.Owner).itemContainer || pattern == PatternInterface.SelectionItem
                    ? base.GetPattern(pattern) : null;
            }

            protected override string GetNameCore()
            {
                var person = Item as Participant;
                return person == null ? "" : person.Label;
            }
        }
    }
}
