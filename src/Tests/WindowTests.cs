using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace ZoomHelper.Tests
{
    internal static class WindowTests
    {
        internal static void Run()
        {
            TestRunner.Run("Workspace actions share a size and the active tab joins its panel", WorkspaceLayout);
            TestRunner.RunWindow("Contact list puts recognized contacts first and preserves selection", RecognizedContacts);
            TestRunner.Run("Copy uses the clicked or selected contact's full name and handles a busy clipboard", CopyContactName);
            TestRunner.Run("First launch shows profile creation and writes nothing before save", FirstLaunch);
            TestRunner.Run("Profile picker opens in English and applies each profile's options", ProfileSwitch);
            TestRunner.Run("The interval slider previews ten-second steps and saves only the current profile", PollInterval);
            TestRunner.Run("Each embedded catalog supplies labels and format placeholders", Languages);
            TestRunner.Run("Help opens from the menu and F1, and About shows the developer handle", HelpMenu);
            TestRunner.RunWindow("Contact editor accepts three or four digits when creating and editing", ContactSuffixEditor);
            TestRunner.RunWindow("A mocked Zoom dialog reveals a complete number in the selected conflict", ReadConflictNumber);
        }

        private static void WorkspaceLayout()
        {
            var main = new DirectoryWindow(new ContactStore(Path.GetTempPath()));
            Window window = main.Window;
            try
            {
                var body = (Grid)window.FindName("DirectoryBody");
                body.Visibility = Visibility.Visible;
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                TestRunner.ShowHidden(window);
                var tabs = (TabControl)window.FindName("WorkspaceTabs");
                var contacts = (TabItem)window.FindName("ContactsTab");
                var log = (TabItem)window.FindName("ZoomLogTab");
                var results = (ListBox)window.FindName("Results");
                var search = (TextBox)window.FindName("Search");
                var add = (Button)window.FindName("Add");
                tabs.SelectedItem = contacts;
                foreach (string language in new[] { "en", "de", "ru", "uk", "es" })
                {
                    Localize.SetLanguage(language, Application.Current.Resources);
                    window.UpdateLayout();
                    var edit = (Button)window.FindName("Edit");
                    Assert.True(edit.ActualWidth >= 96, "The contact actions have room for text.");
                    Assert.True(add.ActualWidth > edit.ActualWidth,
                        "The compact layout keeps the new contact action readable in " + language);
                    Assert.True(results.TranslatePoint(new Point(0, results.ActualHeight), search).Y <= 0 &&
                        search.TranslatePoint(new Point(0, search.ActualHeight), add).Y <= 0,
                        "Search is between the list and the contact actions in " + language);
                    var profileButton = (Button)window.FindName("ProfileButton");
                    Assert.True(profileButton.ActualWidth > edit.ActualWidth, "The profile name has extra room in " + language);
                    Assert.Equal(edit.ActualHeight, profileButton.ActualHeight, "The profile button matches the action height.");
                    foreach (string action in new[] { "CheckZoom", "ToggleZoom", "Remove" })
                    {
                        var button = (ButtonBase)window.FindName(action);
                        Assert.Equal(edit.ActualWidth, button.ActualWidth, action + " matches the edit width in " + language);
                        Assert.Equal(edit.ActualHeight, button.ActualHeight, action + " matches the edit height in " + language);
                    }
                }

                var contactsFrame = (Border)contacts.Template.FindName("TabFrame", contacts);
                Assert.Equal(0d, contactsFrame.BorderThickness.Bottom, "The selected Contacts tab joins its panel.");
                tabs.SelectedItem = log;
                window.UpdateLayout();
                Assert.True(search.IsVisible && !add.IsVisible, "The log keeps search available and hides contact actions.");
                var logFrame = (Border)log.Template.FindName("TabFrame", log);
                Assert.Equal(0d, logFrame.BorderThickness.Bottom, "The selected Log tab joins its panel.");
                Assert.Equal(1d, contactsFrame.BorderThickness.Bottom, "The inactive tab has a closed border.");
                var alert = (TextBlock)window.FindName("ZoomLogAlert");
                alert.Visibility = Visibility.Visible;
                window.UpdateLayout();
                Assert.True(alert.IsVisible, "The log indicator remains visible in the tab.");
            }
            finally
            {
                window.Close();
                Localize.SetLanguage("en", Application.Current.Resources);
            }
        }

        private static void RecognizedContacts(Window window)
        {
            var adler = new Contact("1031", "Zoe Adler");
            var bauer = new Contact("1222", "Emil Bauer");
            var clasen = new Contact("1222", "Daria Clasen");
            var lehmann = new Contact("1005", "Mia Lehmann");
            var zimmer = new Contact("1009", "Ada Zimmer");
            var contacts = new List<Contact> { zimmer, clasen, adler, lehmann, bauer };
            var list = new ContactListView(window);
            var state = new ZoomContactPresence();
            var results = (ListBox)window.FindName("Results");
            var search = (TextBox)window.FindName("Search");
            search.TextChanged += delegate { list.Refresh(contacts, state.GetPresence, true); };
            list.Refresh(contacts, state.GetPresence, true);
            AssertOrder(results, adler, bauer, clasen, lehmann, zimmer);
            results.SelectedItem = results.Items[2];

            var scan = ZoomTests.Scan(true, "49***009", "49***222", "49***005");
            state.ApplyManualScan(contacts, ZoomContactMatch.Build(scan, contacts));
            list.UpdatePresence(state.GetPresence);
            AssertOrder(results, lehmann, zimmer, adler, bauer, clasen);
            Assert.Equal(clasen, list.Selected, "A reordered list keeps the selected contact.");
            Assert.Equal(ContactPresence.Online, state.GetPresence(bauer), "Ambiguous suffix is online only.");

            object source = results.ItemsSource;
            ContactRow topRow = results.Items.Cast<ContactRow>().First();
            state.Confirm(zimmer, scan.Participants[0], null);
            list.UpdatePresence(state.GetPresence);
            Assert.True(ReferenceEquals(source, results.ItemsSource), "A rename within the recognized group does not replace the list.");

            state.ClearObservations();
            list.UpdatePresence(state.GetPresence);
            AssertOrder(results, zimmer, adler, bauer, clasen, lehmann);
            Assert.True(results.Items.Contains(topRow), "Status changes reuse the existing filtered contact rows.");

            search.Text = "ad";
            AssertOrder(results, zimmer, adler);
            var hidden = ZoomTests.Scan(true, "49***005");
            state.ApplyManualScan(contacts, ZoomContactMatch.Build(hidden, contacts));
            list.UpdatePresence(state.GetPresence);
            search.Text = "00";
            AssertOrder(results, lehmann, zimmer);
            Assert.True(ReferenceEquals(topRow, results.Items[0]), "Filters reuse rows and reveal updated presence.");
            state.ClearObservations();
            list.UpdatePresence(state.GetPresence);
            AssertOrder(results, zimmer, lehmann);

            results.SelectedIndex = 0;
            var edited = new Contact("1009", "Lin Adler", zimmer.Id);
            contacts = new List<Contact> { lehmann, edited };
            list.Refresh(contacts, state.GetPresence, true);
            Assert.Equal(edited, list.Selected, "A replacement contact retains selection by ID.");
            search.Text = "zimmer";
            Assert.Equal(0, results.Items.Count, "Replacing the directory drops cached names.");
            search.Text = "lin";
            AssertOrder(results, edited);
        }

        private static void CopyContactName()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                var contacts = new List<Contact>
                {
                    new Contact("0001", "Ada Adler"),
                    new Contact("0002", "María José Müller-Schönberg")
                };
                store.Create("Copy test", new ProfileSettings(contacts, 352, 650) { Language = "en" });
                string copied = null;
                bool busy = false;
                var main = new DirectoryWindow(store, name =>
                {
                    if (busy) throw new System.Runtime.InteropServices.COMException();
                    copied = name;
                });
                Window window = main.Window;
                try
                {
                    TestRunner.ShowHidden(window);
                    main.Start(folder.Path);
                    Click((Button)Dialog(window).FindName("OpenProfile"));
                    window.UpdateLayout();

                    var results = (ListBox)window.FindName("Results");
                    Assert.True(!ApplicationCommands.Copy.CanExecute(null, results), "Keyboard copy requires a selection.");
                    var item = (ListBoxItem)results.ItemContainerGenerator.ContainerFromIndex(1);
                    var presenter = (ContentPresenter)((Border)item.Template.FindName("Row", item)).Child;
                    var button = (Button)results.ItemTemplate.FindName("CopyName", presenter);
                    Assert.True(button.IsEnabled && button.IsVisible, "Each name can be copied without selecting a row first.");
                    results.SelectedIndex = 0;
                    ((RoutedCommand)button.Command).Execute(button.CommandParameter, button);
                    Assert.Equal(contacts[1].Name, copied, "The button copies the full name from its row without the digits.");
                    Assert.True(((ContactRow)item.Content).IsCopied, "The copied row confirms success.");

                    ApplicationCommands.Copy.Execute(null, results);
                    Assert.Equal(contacts[0].Name, copied, "Keyboard copy uses the selected contact.");
                    ((TextBox)window.FindName("Search")).Text = "0002";
                    Assert.True(!ApplicationCommands.Copy.CanExecute(null, results), "A filtered-out selection cannot be copied.");
                    results.SelectedIndex = 0;
                    busy = true;
                    ApplicationCommands.Copy.Execute(null, results);
                    Assert.Equal(Localize.Get("CopyNameError"), ((TextBlock)Dialog(window).FindName("NoticeText")).Text,
                        "A busy clipboard shows a localized error.");
                    Assert.True(!((ContactRow)results.SelectedItem).IsCopied, "A failed copy does not show success.");
                }
                finally { window.Close(); }
            }
        }

        private static void FirstLaunch()
        {
            using (var folder = new TestFolder())
            {
                var main = new DirectoryWindow(new ContactStore(folder.Path));
                try
                {
                    main.Start(folder.Path);
                    Assert.Equal("New profile", ((TextBlock)Dialog(main.Window).FindName("Heading")).Text,
                        "Empty first run opens profile creation.");
                    Assert.Equal(0, Directory.GetFiles(folder.Path).Length, "Opening the app does not create an example profile.");
                }
                finally { main.Window.Close(); }
            }
        }

        private static void ProfileSwitch()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("Alpha", new ProfileSettings { Language = "de" });
                store.Create("Zulu", new ProfileSettings { Language = "uk", Autopilot = true, ScreenPulse = false });
                Localize.SetLanguage("es", Application.Current.Resources);
                var main = new DirectoryWindow(store);
                try
                {
                    main.Start(folder.Path);
                    var picker = Dialog(main.Window);
                    var profiles = (ListBox)picker.FindName("Profiles");
                    Assert.Equal("Profiles", AutomationProperties.GetName(profiles), "Startup profile list always uses English.");
                    Click((Button)picker.FindName("OpenProfile"));
                    Assert.Equal("de", Localize.Language, "Opening a profile applies its language.");
                    Assert.True(((Button)main.Window.FindName("CheckZoom")).IsEnabled, "Manual checking is enabled when Autopilot is off.");

                    var button = (Button)main.Window.FindName("ProfileButton");
                    Click(button);
                    var zulu = button.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Zulu"));
                    zulu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    button.ContextMenu.IsOpen = false;
                    Assert.Equal("uk", Localize.Language, "Switching changes the interface language.");
                    Assert.True(!((Button)main.Window.FindName("CheckZoom")).IsEnabled, "Autopilot disables the manual button.");
                    Assert.True(((ToggleButton)main.Window.FindName("ToggleZoom")).IsChecked == true,
                        "Autopilot is restored from the selected profile.");

                    var appMenu = ((Button)main.Window.FindName("AppMenuButton")).ContextMenu;
                    appMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                    var pulse = appMenu.Items.OfType<MenuItem>().Single(item =>
                        Equals(item.Header, Localize.Get("ScreenPulseOption")));
                    Assert.True(!pulse.IsChecked, "The app menu reads the active profile's pulse setting.");
                    pulse.IsChecked = true;
                    pulse.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal((bool?)true, store.Load("Zulu").ScreenPulse, "The menu saves the pulse choice in that profile.");
                    Assert.Equal((bool?)null, store.Load("Alpha").ScreenPulse, "The other profile is unaffected.");
                }
                finally
                {
                    main.Window.Close();
                    Localize.SetLanguage("en", Application.Current.Resources);
                }
            }
        }

        private static void PollInterval()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("Alpha", new ProfileSettings { Language = "en" });
                store.Create("Zulu", new ProfileSettings { Language = "de", PollIntervalSeconds = 17 });
                var main = new DirectoryWindow(store);
                Window window = main.Window;
                try
                {
                    TestRunner.ShowHidden(window);
                    main.Start(folder.Path);
                    var menu = ((Button)window.FindName("AppMenuButton")).ContextMenu;
                    var option = menu.Items.OfType<MenuItem>().Single(item =>
                        Equals(item.Header, Localize.Format("PollIntervalOption", 10)));
                    Assert.True(!option.IsEnabled, "An interval requires an active profile.");
                    Click((Button)Dialog(window).FindName("OpenProfile"));
                    menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                    Assert.True(option.IsEnabled, "The interval is editable with an active profile.");
                    option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var editor = Dialog(window);
                    window.UpdateLayout();
                    var seconds = (Slider)editor.FindName("Seconds");
                    var current = (TextBlock)editor.FindName("CurrentInterval");
                    var track = (Track)seconds.Template.FindName("PART_Track", seconds);
                    Assert.True(track.Thumb.ActualWidth > 0 && track.ActualWidth > track.Thumb.ActualWidth,
                        "The slider has a draggable thumb and usable track.");
                    Assert.Equal(10d, seconds.Minimum, "Minimum interval.");
                    Assert.Equal(60d, seconds.Maximum, "Maximum interval.");
                    Assert.True(seconds.IsSnapToTickEnabled && seconds.TickFrequency == 10, "Snap to ten-second steps.");
                    Assert.Equal("10 s", current.Text, "Preview the default on opening.");
                    foreach (int value in new[] { 20, 30, 40, 50, 60 })
                    {
                        Slider.IncreaseSmall.Execute(null, seconds);
                        Assert.Equal(value + " s", current.Text, "An arrow step adds ten seconds.");
                    }
                    Slider.DecreaseLarge.Execute(null, seconds);
                    Assert.Equal(50d, seconds.Value, "A page step also moves by ten seconds.");
                    seconds.Value = 20;
                    double travel = track.ActualWidth - track.Thumb.ActualWidth;
                    track.Thumb.RaiseEvent(new DragDeltaEventArgs(travel / 3, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                    Assert.Equal(40d, seconds.Value, "Dragging a third of the range from 20 snaps to 40.");
                    Assert.Equal("40 s", current.Text, "The preview follows the thumb.");
                    track.Thumb.RaiseEvent(new DragDeltaEventArgs(travel, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                    window.UpdateLayout();
                    Assert.Equal(60d, track.Value, "The thumb follows the selected interval.");
                    Assert.Equal("60 s", current.Text, "Preview the upper bound.");
                    Assert.Equal(10, store.Load("Alpha").PollIntervalSeconds, "Previewing leaves the saved value unchanged.");
                    Click((Button)editor.FindName("Save"));
                    Assert.Equal(60, store.Load("Alpha").PollIntervalSeconds, "Save the upper bound.");
                    menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                    Assert.Equal(Localize.Format("PollIntervalOption", 60), option.Header, "The menu displays the saved value.");
                    option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    editor = Dialog(window);
                    seconds = (Slider)editor.FindName("Seconds");
                    Assert.Equal(60d, seconds.Value, "Reopen at the saved value.");
                    seconds.Value = 21;
                    Assert.Equal(20d, seconds.Value, "Programmatic changes cannot leave the slider between ticks.");
                    Click((Button)editor.FindName("Cancel"));
                    Assert.Equal(60, store.Load("Alpha").PollIntervalSeconds, "Cancel leaves the saved value unchanged.");

                    var profileButton = (Button)window.FindName("ProfileButton");
                    Click(profileButton);
                    var other = profileButton.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Zulu"));
                    other.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    profileButton.ContextMenu.IsOpen = false;
                    menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                    Assert.Equal("Prüfintervall · 20 s", option.Header, "Switching profiles restores the normalized interval and language.");
                    option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    editor = Dialog(window);
                    seconds = (Slider)editor.FindName("Seconds");
                    Assert.Equal(20d, seconds.Value, "The slider shows the current profile's interval.");
                    seconds.Value = 10;
                    Click((Button)editor.FindName("Save"));
                    var pulse = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Localize.Get("ScreenPulseOption")));
                    pulse.IsChecked = false;
                    pulse.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal(10, store.Load("Zulu").PollIntervalSeconds, "Changing another setting preserves the interval.");
                    Assert.Equal(60, store.Load("Alpha").PollIntervalSeconds, "Other profiles keep their own interval.");
                }
                finally
                {
                    window.Close();
                    Localize.SetLanguage("en", Application.Current.Resources);
                }
            }
        }

        private static void Languages()
        {
            var resources = Application.Current.Resources;
            var expectedLabels = new Dictionary<string, string>
            {
                { "en", "Check Zoom" },
                { "de", "Zoom prüfen" },
                { "ru", "Проверить Zoom" },
                { "uk", "Перевірити Zoom" },
                { "es", "Comprobar Zoom" }
            };
            try
            {
                foreach (var language in expectedLabels)
                {
                    Localize.SetLanguage(language.Key, resources);
                    Assert.Equal("Zoom Phone Helper " + (char)183 + " " + Program.AppVersion, Localize.Format("AppTitle", Program.AppVersion), "The title labels the installed version.");
                    Assert.True(Localize.Get("About").Contains("Zoom Phone Helper"), "The About label uses the new name.");
                    Assert.Equal(language.Value, Localize.Get("CheckZoom"), "Load the translated label for " + language.Key);
                    Assert.Equal(language.Value, (string)resources["Loc.CheckZoom"], "WPF resources use the selected catalog.");
                    Assert.True(!string.IsNullOrWhiteSpace(Localize.Get("Help")) &&
                        Localize.Get("HelpAutopilotText").Contains("10") &&
                        !string.IsNullOrWhiteSpace(Localize.Get("HelpConflictsText")),
                        "Help explains the ten-second default in the selected language.");
                    Assert.True(Localize.Format("PollIntervalDefault", 10).Contains("10") &&
                        Localize.Format("PollIntervalValue", 60).Contains("60") &&
                        Localize.Format("PollIntervalOption", 30).Contains("30"),
                        "The menu and editor show the active interval and limits in every language.");
                    Assert.True(Localize.Get("AboutDetails").Contains("@mullewapp"), "The developer handle is present.");
                    string count = Localize.Format("FilteredContactCount", 41, 52);
                    Assert.True(count.Contains("41") && count.Contains("52"), "Both count arguments are preserved.");
                }
            }
            finally { Localize.SetLanguage("en", resources); }
        }

        private static void HelpMenu()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("Help test", new ProfileSettings { Language = "en" });
                var main = new DirectoryWindow(store);
                Window window = main.Window;
                try
                {
                    main.Start(folder.Path);
                    Click((Button)Dialog(window).FindName("OpenProfile"));
                    var menu = ((Button)window.FindName("AppMenuButton")).ContextMenu;
                    var expectedHeaders = new[] { "Pulse the participant list", "Check interval · 10 s", "Check for updates", "Help", "About Zoom Phone Helper", "GitHub" };
                    Assert.True(menu.Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(expectedHeaders),
                        "The menu lists the app actions in order, followed by GitHub.");
                    var repository = (MenuItem)menu.Items[menu.Items.Count - 1];
                    var gitIcon = repository.Icon as System.Windows.Shapes.Path;
                    Assert.True(gitIcon != null && gitIcon.Data != null, "The repository link has a Git branch icon.");
                    Assert.Equal(Program.UpdatePageUrl, repository.ToolTip, "The repository link displays the configured GitHub address.");
                    var help = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Help"));
                    Assert.Equal("F1", help.InputGestureText, "The help menu item shows the keyboard shortcut.");
                    help.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var view = Dialog(window);
                    Assert.Equal("Help", ((TextBlock)view.FindName("HelpTitle")).Text, "The menu opens the help dialog.");
                    foreach (string section in new[] { "Contacts", "Zoom", "Autopilot", "Conflicts", "Log" })
                    {
                        var heading = (TextBlock)view.FindName(section + "Heading");
                        var icon = (System.Windows.Shapes.Path)view.FindName(section + "Icon");
                        var body = (TextBlock)view.FindName(section + "Text");
                        Assert.Equal(FontWeights.Bold, heading.FontWeight, section + " has a bold heading.");
                        Assert.True(icon.Data != null && icon.Width == 14, section + " has a small icon.");
                        Assert.True(!string.IsNullOrWhiteSpace(body.Text), section + " has a short explanation.");
                    }

                    string guide = ((TextBlock)view.FindName("ZoomText")).Text;
                    Assert.True(guide.Contains("host or co-host") && guide.Contains("three or four"), "Help explains permissions and visible digits.");
                    Assert.True(((TextBlock)view.FindName("AutopilotText")).Text.Contains("10 seconds"), "Help states the default interval.");
                    Assert.Equal("Assign ambiguous numbers to a contact manually.", ((TextBlock)view.FindName("ConflictsText")).Text,
                        "The conflict instructions use a single short sentence.");
                    Click((Button)view.FindName("CloseHelp"));

                    var source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
                    var f1 = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F1)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    window.RaiseEvent(f1);
                    view = Dialog(window);
                    Assert.True(f1.Handled && view != null, "F1 opens help through the window keyboard handler.");
                    Assert.Equal(guide, ((TextBlock)view.FindName("ZoomText")).Text, "F1 and the menu open the same help.");
                    Click((Button)view.FindName("CloseHelp"));

                    var about = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Localize.Get("About")));
                    about.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var aboutView = Dialog(window);
                    string aboutText = ((TextBlock)aboutView.FindName("ReleaseSummary")).Text;
                    Assert.True(aboutText.Contains("@mullewapp") && aboutText.Contains(Program.AppVersion.ToString()),
                        "About displays the developer handle and the installed version.");
                    Assert.True(window.Title.Contains(Program.AppVersion.ToString()), "The window title shows the installed version.");
                    var document = ((FlowDocumentScrollViewer)aboutView.FindName("NotesBody")).Document;
                    Assert.True(document.Blocks.Count > 1, "About includes the embedded release notes when offline.");
                    using (var license = new System.IO.StreamReader(typeof(Program).Assembly.GetManifestResourceStream("LICENSE")))
                    {
                        var paragraph = (System.Windows.Documents.Paragraph)document.Blocks.LastBlock;
                        Assert.Equal(license.ReadToEnd(), ((System.Windows.Documents.Run)paragraph.Inlines.FirstInline).Text,
                            "About shows the complete license included in the executable.");
                    }
                    Click((Button)aboutView.FindName("AcceptRelease"));
                }
                finally { window.Close(); }
            }
        }

        private static void ContactSuffixEditor(Window window)
        {
            var dialogs = new DialogHost(window);
            Contact saved = null;
            ContactEditor.Show(dialogs, null, contact => saved = contact);
            var view = Dialog(window);
            var digits = (TextBox)view.FindName("Suffix");
            ((TextBox)view.FindName("ContactName")).Text = "Ada Zimmer";
            digits.Text = "07";
            Click((Button)view.FindName("Save"));
            Assert.True(saved == null && ((TextBlock)view.FindName("Validation")).Visibility == Visibility.Visible,
                "Two digits must not create a contact.");

            digits.Text = "007";
            Click((Button)view.FindName("Save"));
            Assert.Equal("007", saved.Suffix, "A new three-digit suffix retains its leading zeroes.");

            Contact existing = saved;
            ContactEditor.Show(dialogs, existing, contact => saved = contact);
            var edit = Dialog(window);
            var editDigits = (TextBox)edit.FindName("Suffix");
            Assert.Equal("007", editDigits.Text, "Editing preserves a three-digit suffix.");
            editDigits.Text = "12345";
            Click((Button)edit.FindName("Save"));
            Assert.True(ReferenceEquals(existing, saved), "Five digits must not update a contact.");
            editDigits.Text = "0007";
            Click((Button)edit.FindName("Save"));
            Assert.Equal("0007", saved.Suffix, "A suffix can be extended to four digits.");
            ContactEditor.Show(dialogs, saved, contact => saved = contact);
            edit = Dialog(window);
            ((TextBox)edit.FindName("Suffix")).Text = "123";
            Click((Button)edit.FindName("Save"));
            Assert.Equal("123", saved.Suffix, "A suffix can be shortened to three digits.");
            Assert.Equal(existing.Id, saved.Id, "An edit preserves the contact ID.");
        }

        private static void ReadConflictNumber(Window window)
        {
            var windowHandle = new WindowInteropHelper(window).EnsureHandle();
            var scan = new ZoomParticipantScan { Status = "Mock participant list" };
            scan.Participants.Add(new ZoomParticipant(null, windowHandle, ZoomPhoneNumber.Read("49***007")));
            var contacts = new List<Contact> { new Contact("1007", "Ada Zimmer"), new Contact("2007", "Zoe Adler") };
            ZoomPhoneNumber result = ZoomPhoneNumber.Read("+49 (111) 1007");
            var panel = new ZoomConflictPanel(new DialogHost(window), contacts, _ => false,
                (contact, participant, renameResult) => { }, _ => { }, _ => { },
                read: () => scan, readOpenDialogNumber: _ => result);
            TestRunner.Wait(panel.Show());

            var view = Dialog(window);
            var numbers = (ListBox)view.FindName("ConflictNumbers");
            var button = (Button)view.FindName("ReadConflictNumber");
            var row = (ZoomConflictRow)numbers.SelectedItem;
            Assert.Equal("49***007", row.Number, "The selected conflict initially shows the mask.");
            Assert.True(button.IsEnabled && button.Visibility == Visibility.Visible, "The number can be read from an open dialog.");
            TestRunner.Wait(panel.ReadNumber());
            Assert.Equal("+49 (111) 1007", row.Number, "Show the complete number with its formatting.");
            Assert.Equal(row, (ZoomConflictRow)numbers.SelectedItem, "Reading the number keeps the selected conflict.");

            result = null;
            TestRunner.Wait(panel.ReadNumber());
            Assert.Equal("49***007", row.Number, "A missing Zoom number clears the prior revealed value.");
        }

        private static FrameworkElement Dialog(Window window)
        {
            return (FrameworkElement)((ContentControl)window.FindName("DialogContent")).Content;
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        private static void AssertOrder(ListBox list, params Contact[] contacts)
        {
            Assert.Sequence(contacts, list.Items.Cast<ContactRow>().Select(row => row.Contact), "Unexpected contact order.");
        }
    }
}
