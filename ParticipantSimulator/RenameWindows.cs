using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ZoomHelper;

namespace ParticipantSimulator
{
    internal sealed class RenameWindows
    {
        private readonly NativeWindow meeting;
        private NativeWindow active;

        internal RenameWindows(NativeWindow meeting) { this.meeting = meeting; }

        internal void Close()
        {
            if (active != null) active.Close();
        }

        private void Show(string nativeClass, string title, int width, int height, FrameworkElement content, bool popup)
        {
            Close();
            active = new NativeWindow(nativeClass, title, width, height, content, meeting.Handle, popup);
            active.Closed += delegate { active = null; };
            content.PreviewKeyDown += (sender, e) => { if (e.Key == Key.Escape) Close(); };
            active.Show();
        }

        internal void Open(Participant caller, bool wrong, bool labelOnly, Func<bool> present)
        {
            var menu = new StackPanel { Background = Brushes.White };
            MenuItem rename = labelOnly ? new ClickOnlyItem(Close) : new MenuItem();
            rename.Header = Localize.Get("Rename");
            rename.Height = 36;
            var cancel = new MenuItem { Header = Localize.Get("Cancel"), Height = 36 };
            menu.Children.Add(rename);
            menu.Children.Add(cancel);
            rename.Click += delegate
            {
                var popup = active;
                menu.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (popup != active) return;
                    if (present()) Edit(caller, wrong, labelOnly, present);
                    else Close();
                }));
            };
            cancel.Click += delegate { Close(); };
            Show("WCN_ModelessWnd", Localize.Get("More"), 214, 72, menu, true);
            rename.Focus();
        }

        private void Edit(Participant caller, bool wrong, bool labelOnly, Func<bool> present)
        {
            var form = new StackPanel { Background = Brushes.White };
            var label = new TextBlock { Text = Localize.Get("Edit"), Margin = new Thickness(18, 14, 18, 6), FontSize = 14 };
            form.Children.Add(label);
            var edit = labelOnly ? new LabelField() : new TextBox();
            // A wrong participant can have the same suffix. The helper must check the whole number.
            edit.Text = wrong && caller.IsPhone ? "33" + caller.Number.Substring(2) :
                caller.IsPhone && caller.Name.Contains("*") ? caller.Number : caller.Name;
            edit.Margin = new Thickness(18, 0, 18, 15);
            edit.Padding = new Thickness(6);
            edit.FontSize = 15;
            AutomationProperties.SetName(edit, label.Text);
            form.Children.Add(edit);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 18, 0)
            };
            var cancel = new Button { Content = Localize.Get("Cancel"), Padding = new Thickness(12, 0, 12, 0) };
            var save = new Button
            {
                Content = Localize.Get("Save"), Style = (Style)Application.Current.FindResource("PrimaryButton"),
                Margin = new Thickness(8, 0, 0, 0), IsDefault = true
            };
            cancel.Click += delegate { Close(); };
            save.Click += delegate
            {
                if (!string.IsNullOrWhiteSpace(edit.Text) && present()) caller.Rename(edit.Text.Trim());
                Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            form.Children.Add(buttons);
            Show("zChangeNameWndClass", Localize.Get("Rename"), 366, 146, form, false);
            edit.Focus();
            edit.SelectAll();
        }

        // In the observed Zoom popup Invoke dismissed the menu. A real click opened the dialog.
        private sealed class ClickOnlyItem : MenuItem
        {
            private readonly Action dismiss;

            internal ClickOnlyItem(Action dismiss) { this.dismiss = dismiss; }
            protected override AutomationPeer OnCreateAutomationPeer() { return new ItemPeer(this); }

            private sealed class ItemPeer : MenuItemAutomationPeer, IInvokeProvider
            {
                internal ItemPeer(ClickOnlyItem owner) : base(owner) { }
                void IInvokeProvider.Invoke() { Dispatcher.BeginInvoke(((ClickOnlyItem)Owner).dismiss); }
            }
        }

        // Reproduce Zoom's Edit variant that acknowledges SetValue but only reports text in Name.
        private sealed class LabelField : TextBox
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new LabelPeer(this); }

            private sealed class LabelPeer : TextBoxAutomationPeer, IValueProvider
            {
                internal LabelPeer(TextBox owner) : base(owner) { }

                protected override string GetNameCore()
                {
                    return Localize.Get("Edit") + " " + ((TextBox)Owner).Text;
                }

                public override object GetPattern(PatternInterface pattern)
                {
                    return pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
                }

                bool IValueProvider.IsReadOnly { get { return false; } }
                string IValueProvider.Value { get { return ""; } }
                void IValueProvider.SetValue(string value) { }
            }
        }
    }
}
