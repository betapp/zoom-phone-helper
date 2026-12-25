using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZoomHelper
{
    internal sealed class ContactListView
    {
        private readonly TextBox search;
        private readonly ListBox results;
        private readonly Button clear;
        private readonly TextBlock placeholder;
        private readonly TextBlock count;
        private readonly TextBlock empty;
        private List<Contact> source;
        private string language;
        private List<ContactRow> allRows = new List<ContactRow>();
        private List<ContactRow> filteredRows;

        internal ContactListView(Window window)
        {
            search = (TextBox)window.FindName("Search");
            results = (ListBox)window.FindName("Results");
            clear = (Button)window.FindName("Clear");
            placeholder = (TextBlock)window.FindName("SearchPlaceholder");
            count = (TextBlock)window.FindName("ResultCount");
            empty = (TextBlock)window.FindName("Empty");
        }

        internal Contact Selected
        {
            get
            {
                var row = results.SelectedItem as ContactRow;
                return row == null ? null : row.Contact;
            }
        }

        internal void Refresh(List<Contact> contacts, Func<Contact, ContactPresence> presence, bool hasProfile)
        {
            // Profile changes and edits replace the contact list. Keystrokes only change the filter.
            if (!ReferenceEquals(source, contacts) || language != Localize.Language)
            {
                allRows = ContactSearch.OrderByName(contacts)
                    .Select(contact => new ContactRow(contact, presence(contact))).ToList();
                source = contacts;
                language = Localize.Language;
            }

            bool filtering = !string.IsNullOrWhiteSpace(search.Text);
            filteredRows = allRows;
            if (filtering)
            {
                var query = new ContactSearch(search.Text);
                filteredRows = allRows.FindAll(row => query.Matches(row.Contact));
            }
            ShowRows();
            clear.IsEnabled = search.Text.Length != 0;
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            count.Text = filtering ? Localize.Format("FilteredContactCount", filteredRows.Count, contacts.Count)
                : Localize.Format("ContactCount", contacts.Count);
            empty.Text = !hasProfile ? Localize.Get("CreateProfileHint")
                : filtering ? Localize.Get("NoMatchingContacts") : Localize.Get("NoContacts");
            empty.Visibility = filteredRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void UpdatePresence(Func<Contact, ContactPresence> presence)
        {
            bool orderChanged = false;
            foreach (ContactRow row in allRows)
            {
                bool wasRecognized = row.IsRecognized;
                row.SetPresence(presence(row.Contact));
                orderChanged |= wasRecognized != row.IsRecognized;
            }

            if (orderChanged)
                ShowRows();
        }

        private void ShowRows()
        {
            Contact selected = Selected;
            var visible = filteredRows;
            if (filteredRows.Exists(row => row.IsRecognized))
            {
                visible = new List<ContactRow>(filteredRows.Count);
                foreach (ContactRow row in filteredRows)
                    if (row.IsRecognized)
                        visible.Add(row);
                foreach (ContactRow row in filteredRows)
                    if (!row.IsRecognized)
                        visible.Add(row);
            }
            results.ItemsSource = visible;
            if (selected != null)
                results.SelectedItem = visible.Find(row => row.Contact.Id == selected.Id);
        }

        internal void SelectSavedContact(Contact contact)
        {
            ContactRow row = filteredRows.Find(item => item.Contact == contact);
            if (row == null)
            {
                search.Clear();
                row = filteredRows.Find(item => item.Contact == contact);
            }

            results.SelectedItem = row;
            if (row != null)
                results.ScrollIntoView(row);
        }
    }

    internal sealed class ContactRow : INotifyPropertyChanged
    {
        private Task copyDelay;
        internal readonly Contact Contact;
        public string Number { get { return Contact.Suffix; } }
        public string Name { get { return Contact.Name; } }
        public bool IsCopied { get { return copyDelay != null; } }
        public ContactPresence Presence { get; private set; }
        internal bool IsRecognized { get { return Presence == ContactPresence.Pending || Presence == ContactPresence.Renamed; } }
        public string PresenceText
        {
            get
            {
                if (Presence == ContactPresence.Renamed)
                    return Localize.Get("RenamedPresence");
                if (Presence == ContactPresence.Pending)
                    return Localize.Get("PendingPresence");
                return Presence == ContactPresence.Online ? Localize.Get("OnlinePresence") : Localize.Get("OfflinePresence");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal ContactRow(Contact contact, ContactPresence presence)
        {
            Contact = contact;
            Presence = presence;
        }

        internal async Task ShowCopied()
        {
            if (IsCopied)
                return;

            Task delay = Task.Delay(1200);
            copyDelay = delay;
            Notify("IsCopied");
            await delay;
            if (copyDelay == delay)
                ClearCopied();
        }

        internal void ClearCopied()
        {
            if (!IsCopied)
                return;
            copyDelay = null;
            Notify("IsCopied");
        }

        internal void SetPresence(ContactPresence presence)
        {
            if (presence == Presence)
                return;
            Presence = presence;
            Notify("Presence");
            Notify("PresenceText");
        }

        private void Notify(string property)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(property));
        }
    }
}
