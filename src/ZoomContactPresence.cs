using System;
using System.Collections.Generic;
using System.Linq;

namespace ZoomHelper
{
    internal enum ContactPresence { Offline, Online, Pending, Renamed }

    internal sealed class ZoomContactPresence
    {
        private readonly Dictionary<Guid, ConfirmedName> confirmed = new Dictionary<Guid, ConfirmedName>();
        private Dictionary<Guid, ContactPresence> presence = new Dictionary<Guid, ContactPresence>();
        internal int Revision { get; private set; }

        internal void Reset()
        {
            confirmed.Clear();
            ClearObservations();
        }

        internal void ClearObservations()
        {
            if (presence.Count == 0)
                return;
            presence.Clear();
            Revision++;
        }

        internal void KeepConfirmedObservations()
        {
            presence = presence.Where(pair => pair.Value == ContactPresence.Renamed)
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            Revision++;
        }

        internal ConfirmedName[] CaptureConfirmedNames()
        {
            return confirmed.Values.ToArray();
        }

        internal void Confirm(Contact contact, ZoomParticipant participant, string displayId)
        {
            confirmed[contact.Id] = new ConfirmedName(contact, participant.Meeting, displayId);
            presence[contact.Id] = ContactPresence.Renamed;
            Revision++;
        }

        internal void ApplyManualScan(List<Contact> contacts, List<ZoomContactMatch> matches)
        {
            UpdatePresence(contacts, matches, IsCurrentlyRenamed);
        }

        internal List<ZoomContactMatch> ApplyAutomaticScan(List<Contact> contacts, List<ZoomContactMatch> matches,
            HashSet<ConfirmedName> visibleNames)
        {
            return UpdatePresence(contacts, matches, contact => visibleNames.Contains(FindConfirmation(contact)));
        }

        internal ContactPresence GetPresence(Contact contact)
        {
            ContactPresence current = ReadPresence(contact.Id);
            // A rejoining caller takes precedence over a previously confirmed rename.
            if (current == ContactPresence.Pending || current == ContactPresence.Online)
                return current;
            return FindConfirmation(contact) != null ? ContactPresence.Renamed : ContactPresence.Offline;
        }

        internal bool IsCurrentlyRenamed(Contact contact)
        {
            return ReadPresence(contact.Id) == ContactPresence.Renamed && FindConfirmation(contact) != null;
        }

        private ContactPresence ReadPresence(Guid id)
        {
            ContactPresence value;
            return presence.TryGetValue(id, out value) ? value : ContactPresence.Offline;
        }

        private ConfirmedName FindConfirmation(Contact contact)
        {
            ConfirmedName match;
            return confirmed.TryGetValue(contact.Id, out match) && match.Contact.Name == contact.Name &&
                match.Contact.Suffix == contact.Suffix ? match : null;
        }

        private List<ZoomContactMatch> UpdatePresence(List<Contact> contacts, List<ZoomContactMatch> matches,
            Func<Contact, bool> isRenamed)
        {
            var readyToRename = new List<ZoomContactMatch>();
            if (matches.Count == 0 && confirmed.Count == 0)
            {
                ClearObservations();
                return readyToRename;
            }

            var nextPresence = new Dictionary<Guid, ContactPresence>();
            var targets = new Dictionary<Guid, ZoomContactMatch>();
            foreach (ZoomContactMatch match in matches)
            {
                foreach (Contact candidate in match.Candidates)
                    nextPresence[candidate.Id] = ContactPresence.Online;
                if (match.Target != null)
                    targets.Add(match.Contact.Id, match);
            }

            // Preserve directory order for renames. Ambiguous matches are only marked online.
            if (targets.Count != 0 || confirmed.Count != 0)
            {
                foreach (Contact contact in contacts)
                {
                    ZoomContactMatch match;
                    if (confirmed.Count != 0 && isRenamed(contact))
                        nextPresence[contact.Id] = ContactPresence.Renamed;
                    else if (targets.TryGetValue(contact.Id, out match))
                    {
                        nextPresence[contact.Id] = ContactPresence.Pending;
                        readyToRename.Add(match);
                    }
                }
            }

            if (presence.Count != nextPresence.Count || nextPresence.Any(pair => ReadPresence(pair.Key) != pair.Value))
            {
                presence = nextPresence;
                Revision++;
            }
            return readyToRename;
        }
    }

    internal sealed class ConfirmedName
    {
        internal readonly Contact Contact;
        internal readonly IntPtr Meeting;
        internal readonly string DisplayId;

        internal ConfirmedName(Contact contact, IntPtr meeting, string displayId)
        {
            Contact = contact;
            Meeting = meeting;
            DisplayId = displayId;
        }
    }
}
