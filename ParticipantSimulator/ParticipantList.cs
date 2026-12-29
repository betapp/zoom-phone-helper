using System;
using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Linq;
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
        internal bool FocusableRows { get; set; }
        internal bool Clipped { get; set; }

        internal IRawElementProviderFragment Provider()
        {
            return ((ListPeer)UIElementAutomationPeer.CreatePeerForElement(this)).Provider();
        }

        internal void ScrollWheel(int delta)
        {
            var viewer = PanelReplay.FindViewer(this);
            if (viewer == null || delta == 0) return;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - Math.Sign(delta) * 35);
            UpdateLayout();
        }
        internal bool ListFocusable { get; set; }
        internal bool SelectionRequired { get; set; }

        internal ParticipantList(bool itemContainer, Action<Participant> more)
        {
            this.itemContainer = itemContainer;
            this.more = more;
            Background = Brushes.White;
            Foreground = new SolidColorBrush(Color.FromRgb(35, 35, 51));
            BorderThickness = new Thickness(1);
            BorderBrush = Brushes.Transparent;
            SelectionRequired = !itemContainer;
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
            row.Height = person.Recorded != null ? person.Recorded.Height : person.IsGroup ? 40 : 46;
            row.Padding = row.BorderThickness = new Thickness(0);
            row.VerticalContentAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetIsOffscreenBehavior(row, IsOffscreenBehavior.FromClip);
            if (!Clipped && !itemContainer && person.IsPhone && person.Recorded == null)
                row.Loaded += CaptureCallerVisibility;
            row.Content = CreateContent(person);
        }

        internal void RefreshRow(Participant person)
        {
            var row = ItemContainerGenerator.ContainerFromItem(person) as ListBoxItem;
            if (row == null) return;
            if (person.Recorded != null) row.Height = person.Recorded.Height;
            row.Content = CreateContent(person);
        }

        internal void MuteAll()
        {
            foreach (var person in Items.Cast<Participant>().Where(p => !p.Muted && p.Role.Length == 0))
            {
                person.ToggleAudio();
                RefreshRow(person);
            }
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

        private static Button Icon(string glyph, string label, double x)
        {
            var button = new PanelButton
            {
                Content = glyph, FontFamily = Icons, FontSize = 16, Foreground = Muted, Background = Brushes.Transparent,
                BorderThickness = new Thickness(), Width = 32, Height = 32, ToolTip = label, Focusable = false,
                Margin = new Thickness(0, 0, x, 0), HorizontalAlignment = HorizontalAlignment.Right
            };
            AutomationProperties.SetName(button, label);
            return button;
        }

        private FrameworkElement CreateContent(Participant person)
        {
            var name = new PanelText { TextTrimming = TextTrimming.CharacterEllipsis, Padding = new Thickness(0, 8, 0, 0) };
            name.SetBinding(TextBlock.TextProperty, new Binding("Name") { Source = person, Mode = BindingMode.OneWay });
            if (person.Waiting)
            {
                var waiting = new RowContent();
                name.Margin = new Thickness(53, 0, 0, 0);
                waiting.Children.Add(name);
                return waiting;
            }
            if (person.IsGroup || person.Name.Length == 0)
            {
                name.FontWeight = FontWeights.SemiBold;
                return name;
            }

            // Zoom 7.3 exposes separate panes for the avatar and the name. The action
            // buttons are siblings of those panes, not children of the name field.
            var content = new RowContent();
            var avatar = new RowContent
            {
                Width = 32, Height = 32, Margin = new Thickness(12, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
            };
            var picture = Icon(person.IsPhone ? "\uE717" : StringInfo.GetNextTextElement(person.Name).ToUpperInvariant(),
                person.Name, 0);
            picture.FontFamily = person.IsPhone ? Icons : FontFamily;
            picture.FontWeight = FontWeights.SemiBold;
            picture.Foreground = person.IsPhone ? Blue : Brushes.White;
            picture.Background = person.IsPhone ? PaleBlue : Blue;
            picture.Click += delegate { more(person); };
            avatar.Children.Add(picture);
            content.Children.Add(avatar);

            var caption = new RowContent { Height = 36, Margin = new Thickness(53, 0, person.IsPhone ? 87 : 123, 0) };
            var text = new RowContent();
            text.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            text.ColumnDefinitions.Add(new ColumnDefinition());
            name.MaxWidth = 154;
            text.Children.Add(name);
            if (!string.IsNullOrEmpty(person.Role))
            {
                var role = new PanelText
                {
                    Width = 66, HorizontalAlignment = HorizontalAlignment.Left,
                    Text = person.Role, Foreground = Muted, Padding = new Thickness(4, 8, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(role, 1);
                text.Children.Add(role);
            }
            caption.Children.Add(text);
            content.Children.Add(caption);

            var audio = Icon(person.Muted ? "\uE74F" : "\uE720", Localize.Get(person.Muted ? "Unmute" : "Mute"),
                person.IsPhone ? 51 : 87);
            audio.Click += delegate { person.ToggleAudio(); RefreshRow(person); };
            content.Children.Add(audio);
            if (!person.IsPhone)
            {
                var video = Icon(person.Video ? "\uE714" : "\uE8B8", Localize.Get(person.Video ? "StopVideo" : "StartVideo"), 51);
                video.Click += delegate { person.ToggleVideo(); RefreshRow(person); };
                content.Children.Add(video);
            }
            if (person.Recorded == null || person.Recorded.Options != OptionsState.Missing)
            {
                var button = new PanelButton
                {
                    Split = true,
                    Content = "\uE712", FontFamily = Icons, FontSize = 16, ToolTip = Localize.Get("More"),
                    Foreground = Blue, Background = PaleBlue, BorderThickness = new Thickness(), Focusable = false,
                    Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 15, 0),
                    IsEnabled = person.Recorded == null || person.Recorded.Options == OptionsState.Available
                };
                button.SetBinding(AutomationProperties.NameProperty, new Binding("Name")
                {
                    Source = person, Mode = BindingMode.OneWay, StringFormat = Localize.Get("ParticipantOptions")
                });
                button.Click += delegate { more(person); };
                content.Children.Add(button);
            }
            return content;
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new ListPeer(this);
        }

        // The observed phone row exposes a Pane and an invokable SplitButton one level below it.
        internal sealed class RowContent : Grid
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new PanePeer(this); }

            private sealed class PanePeer : FrameworkElementAutomationPeer
            {
                internal PanePeer(FrameworkElement owner) : base(owner) { }
                public override object GetPattern(PatternInterface pattern) { return null; }
                protected override string GetClassNameCore() { return ""; }
                protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Pane; }
            }
        }

        internal sealed class PanelText : TextBlock
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new TextPeer(this); }

            private sealed class TextPeer : TextBlockAutomationPeer
            {
                internal TextPeer(TextBlock owner) : base(owner) { }
                protected override string GetClassNameCore() { return ""; }
                public override object GetPattern(PatternInterface pattern) { return null; }
            }
        }

        internal sealed class PanelButton : Button
        {
            internal bool Split { get; set; }
            protected override AutomationPeer OnCreateAutomationPeer() { return new ActionPeer(this); }

            private sealed class ActionPeer : ButtonAutomationPeer, IInvokeProvider
            {
                internal ActionPeer(Button owner) : base(owner) { }
                protected override string GetClassNameCore() { return ""; }
                protected override List<AutomationPeer> GetChildrenCore() { return null; }
                protected override AutomationControlType GetAutomationControlTypeCore()
                {
                    return ((PanelButton)Owner).Split ? AutomationControlType.SplitButton : AutomationControlType.Button;
                }
                public override object GetPattern(PatternInterface pattern)
                {
                    return pattern == PatternInterface.Invoke ? this : null;
                }

                // 2.12 enumerates the meeting's windows immediately after Invoke returns.
                // Publish the popup first so it is found through UIA on that first pass.
                void IInvokeProvider.Invoke()
                {
                    if (!IsEnabled()) throw new ElementNotEnabledException();
                    ((PanelButton)Owner).OnClick();
                }
            }
        }

        // Zoom 7.3 exposes selection only. Keep WPF's additional patterns for the virtualized test case.
        private sealed class ListPeer : ListBoxAutomationPeer, ISelectionProvider
        {
            internal ListPeer(ParticipantList list) : base(list) { }
            internal IRawElementProviderFragment Provider()
            {
                return (IRawElementProviderFragment)ProviderFromPeer(this);
            }

            private ParticipantList List { get { return (ParticipantList)Owner; } }
            protected override string GetClassNameCore() { return List.itemContainer ? base.GetClassNameCore() : ""; }
            protected override bool IsKeyboardFocusableCore() { return List.itemContainer ? base.IsKeyboardFocusableCore() : List.ListFocusable; }
            bool ISelectionProvider.CanSelectMultiple { get { return false; } }
            bool ISelectionProvider.IsSelectionRequired { get { return List.SelectionRequired; } }
            IRawElementProviderSimple[] ISelectionProvider.GetSelection()
            {
                if (List.SelectedItem == null) return new IRawElementProviderSimple[0];
                var peer = GetChildren().OfType<RowPeer>().FirstOrDefault(p => p.Item == List.SelectedItem);
                return peer == null ? new IRawElementProviderSimple[0] : new[] { ProviderFromPeer(peer) };
            }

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

            protected override string GetClassNameCore()
            {
                return ((ParticipantList)ItemsControlAutomationPeer.Owner).itemContainer ? base.GetClassNameCore() : "";
            }

            protected override bool IsKeyboardFocusableCore()
            {
                var list = (ParticipantList)ItemsControlAutomationPeer.Owner;
                var person = Item as Participant;
                if (person != null && person.Recorded != null) return person.Recorded.Focusable;
                return (list.itemContainer || list.FocusableRows) && base.IsKeyboardFocusableCore();
            }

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
