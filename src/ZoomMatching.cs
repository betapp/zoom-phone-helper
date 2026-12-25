using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace ZoomHelper
{
    internal sealed class ZoomContactMatch
    {
        public string Suffix { get; private set; }
        public string Description { get; set; }
        internal readonly string ConflictKey;
        internal readonly IReadOnlyList<Contact> Candidates;
        internal readonly IReadOnlyList<ZoomParticipant> Participants;
        internal readonly Contact Contact;
        internal ZoomParticipant Target;

        private ZoomContactMatch(string suffix, List<Contact> candidates, List<ZoomParticipant> participants, bool allowsRename,
            bool hasCompetingCaller)
        {
            Suffix = suffix;
            Candidates = candidates;
            Participants = participants;

            if (candidates.Count == 0)
            {
                Description = Localize.Get("NoContactMatch");
                return;
            }

            if (participants.Count > 1 || hasCompetingCaller)
                ConflictKey = "MultiplePhoneMatches";
            else if (candidates.Count > 1)
                ConflictKey = "MultipleContactMatches";
            else if (!allowsRename)
                ConflictKey = "PartialParticipantList";
            else
            {
                Contact = candidates[0];
                Target = participants[0];
            }

            string names = candidates.Count == 1 ? candidates[0].Name :
                string.Join(" · ", candidates.Select(contact => contact.Name));
            Description = ConflictKey == null ? names : Localize.Get(ConflictKey);
            if (ConflictKey != null)
                Description += "\n" + names;
        }

        internal static List<ZoomContactMatch> Build(ZoomParticipantScan scan, IEnumerable<Contact> contacts)
        {
            if (scan.Participants.Count == 0)
                return new List<ZoomContactMatch>();

            // Only index suffixes that occur in the current call, even for large directories.
            var byLastThree = new Dictionary<int, List<Contact>>();
            foreach (ZoomParticipant caller in scan.Participants)
            {
                int key = LastThree(caller.Suffix);
                if (!byLastThree.ContainsKey(key))
                    byLastThree.Add(key, new List<Contact>());
            }
            foreach (Contact contact in contacts)
            {
                List<Contact> candidates;
                if (byLastThree.TryGetValue(LastThree(contact.Suffix), out candidates))
                    candidates.Add(contact);
            }
            var groups = scan.Participants.GroupBy(row => row.Suffix).OrderBy(group => group.Key)
                .Select(group => new
                {
                    Suffix = group.Key,
                    Participants = group.ToList(),
                    Candidates = byLastThree[LastThree(group.Key)]
                        .Where(contact => PhoneSuffix.AreCompatible(contact.Suffix, group.Key)).ToList()
                }).ToList();

            // A shorter visible suffix can make otherwise separate rows compete for one contact.
            var competingContacts = new HashSet<Guid>(groups.SelectMany(group => group.Candidates)
                .GroupBy(contact => contact.Id).Where(group => group.Skip(1).Any()).Select(group => group.Key));
            return groups.Select(group => new ZoomContactMatch(group.Suffix, group.Candidates, group.Participants,
                scan.AllowsRename, group.Candidates.Any(contact => competingContacts.Contains(contact.Id)))).ToList();
        }

        private static int LastThree(string digits)
        {
            int value = 0;
            for (int i = digits.Length - PhoneSuffix.MinimumVisibleLength; i < digits.Length; i++)
                value = value * 10 + (digits[i] - '0');
            return value;
        }
    }

    internal sealed class ZoomConflictRow : INotifyPropertyChanged
    {
        public string Number { get { return (RevealedNumber ?? Participant.Number).Display; } }
        public event PropertyChangedEventHandler PropertyChanged;
        internal ZoomPhoneNumber RevealedNumber { get; private set; }
        internal bool CanReadNumber { get { return CanAssign && !Participant.Number.IsComplete; } }
        public string Description { get; private set; }
        internal readonly ZoomParticipant Participant;
        internal readonly IReadOnlyList<Contact> Candidates;
        internal readonly bool CanAssign;

        private ZoomConflictRow(ZoomParticipant participant, IReadOnlyList<Contact> candidates, string description, bool canAssign)
        {
            Participant = participant;
            Candidates = candidates;
            Description = description;
            CanAssign = canAssign;
        }

        internal void ShowVerifiedNumber(ZoomPhoneNumber number)
        {
            RevealedNumber = number;
            var changed = PropertyChanged;
            if (changed != null)
                changed(this, new PropertyChangedEventArgs("Number"));
        }

        internal static List<ZoomConflictRow> Build(IEnumerable<ZoomContactMatch> matches, bool allowsRename,
            Func<Contact, bool> alreadyRenamed)
        {
            var rows = new List<ZoomConflictRow>();
            foreach (ZoomContactMatch match in matches)
            {
                string conflictKey = match.ConflictKey;
                if (match.Contact != null && alreadyRenamed(match.Contact))
                    conflictKey = "ContactAlreadyConfirmed";
                if (conflictKey == null)
                    continue;

                foreach (var group in match.Participants.GroupBy(participant => participant.Phone))
                {
                    ZoomParticipant participant = group.First();
                    bool distinctNumber = group.Count() == 1;
                    string descriptionKey = !distinctNumber ? "DuplicateVisibleNumber" :
                        !allowsRename ? "PartialParticipantList" : conflictKey;
                    bool canAssign = allowsRename && distinctNumber && participant.Owner != 0;
                    rows.Add(new ZoomConflictRow(participant, match.Candidates, Localize.Get(descriptionKey), canAssign));
                }
            }
            return rows;
        }
    }
}
