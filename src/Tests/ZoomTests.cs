using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;

namespace ZoomHelper.Tests
{
    internal static class ZoomTests
    {
        internal static void Run()
        {
            TestRunner.Run("Zoom phone labels normalize numbers and masks", PhoneLabels);
            TestRunner.Run("Rename field rejects a different number with the same suffix", RenameField);
            TestRunner.Run("Unique, duplicate, partial and missing Zoom matches stay distinct", Matching);
            TestRunner.RunWindow("Manual assignment requires a complete list and a distinct visible number", ManualAssignment);
            TestRunner.Run("Four visible digits disambiguate callers with the same last three", MixedSuffixes);
            TestRunner.Run("A saved three-digit suffix requires a unique contact and caller", ThreeDigitContact);
            TestRunner.Run("A shorter caller can invalidate a previously unique rename target", RecheckMixedSuffixes);
            TestRunner.Run("A revealed number must belong uniquely to the selected Zoom participant", UniqueDialogNumber);
            TestRunner.Run("Conflict rows display the full Zoom text and notify when more digits are revealed", ConflictNumbers);
            TestRunner.Run("Confirmed presence is tied to the same contact details", ConfirmedPresence);
            TestRunner.Run("The pulse uses an unambiguous participant area within the Zoom frame", PulseBounds);
        }

        private static void PhoneLabels()
        {
            var masked = ZoomPhoneNumber.Read("Telefonteilnehmer +49 \u2022x 007, stummgeschaltet");
            Assert.Equal("49**007", masked.Value, "Zoom masks and label decorations are normalized for matching.");
            Assert.Equal("+49 \u2022x 007", masked.Display, "Keep Zoom's number spelling for display.");
            Assert.Equal("007", masked.Suffix, "Read three digits if the fourth digit is masked.");
            Assert.Equal("0007", ZoomPhoneNumber.Read("Phone user *0007").Suffix, "Prefer four readable trailing digits.");
            Assert.Equal("123", ZoomPhoneNumber.Read("Phone user 123").Suffix, "An explicit phone label can contain only the suffix.");
            Assert.Equal("123", ZoomPhoneNumber.Read("123, dial-in").Suffix, "Dial-in metadata also identifies a short suffix.");
            Assert.True(ZoomPhoneNumber.Read("123, muted") == null, "An unlabelled short display name is not a phone number.");
            Assert.True(ZoomPhoneNumber.Read("Phone user 4937**") == null, "The last three digits must be readable.");
            Assert.True(ZoomPhoneNumber.Read("Ada Zimmer") == null, "Normal display names are ignored.");
        }

        private static void RenameField()
        {
            Assert.Equal("49123007", ZoomPhoneNumber.FromRenameField("+49 123 007", "Name: +49 999 007").Value,
                "The editable value takes precedence over the accessibility label.");
            Assert.Equal("+49 123 007", ZoomPhoneNumber.FromRenameField("", "Name: +49 123 007").Display,
                "An empty value can use the number in the native dialog label.");
            Assert.Equal("Name: Ada Zimmer", ZoomPhoneNumber.EnteredNameLabel(" Name: +49 123 007 ", "Ada Zimmer"),
                "Build the expected label after a successful entry.");
            var masked = ZoomPhoneNumber.Read("49***007");
            var full = ZoomPhoneNumber.Read("+49 123 007");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(masked, full), "Accept a compatible unmasked number.");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(masked, masked), "Accept the identical mask.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(masked, ZoomPhoneNumber.Read("44123007")), "Reject a different prefix.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(full, ZoomPhoneNumber.Read("49999007")), "A matching suffix alone is insufficient.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(ZoomPhoneNumber.Read("49*2*007"), full), "Reject non-contiguous mask fallback.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(masked, null), "Reject a missing dialog number.");
            var shortLabel = ZoomPhoneNumber.Read("Phone user 007");
            Assert.True(ZoomPhoneNumber.MatchesRenameField(shortLabel, full, "3007"), "A verified short label can reveal a compatible full number.");
            Assert.True(!ZoomPhoneNumber.MatchesRenameField(shortLabel, full, "9007"),
                "A full dialog number can disprove a three-digit fallback before writing the name.");
        }

        private static void Matching()
        {
            var unique = new Contact("1007", "Ada Zimmer");
            var contacts = new List<Contact> {
                unique, new Contact("1123", "Mia Lehmann"), new Contact("1123", "Zoe Adler"), new Contact("1456", "Eva Bauer")
            };
            var scan = Scan(true, "49***007", "49***123", "49***456", "33***456", "49***999");
            var matches = ZoomContactMatch.Build(scan, contacts).ToDictionary(match => match.Suffix);
            Assert.Equal(unique, matches["007"].Contact, "A unique caller can match a unique contact.");
            Assert.Equal(scan.Participants[0], matches["007"].Target, "Only the matching caller is the rename target.");
            Assert.Equal("MultipleContactMatches", matches["123"].ConflictKey, "Duplicate contacts produce a conflict.");
            Assert.Equal("MultiplePhoneMatches", matches["456"].ConflictKey, "Duplicate callers produce a conflict.");
            Assert.Equal(Localize.Get("NoContactMatch"), matches["999"].Description, "The manual scan explains a missing contact.");
            Assert.True(matches["999"].ConflictKey == null && matches["999"].Contact == null,
                "A caller without a contact is informational.");
            Assert.True(new[] { "123", "456", "999" }.All(suffix => matches[suffix].Target == null),
                "Unmatched and ambiguous callers never become automatic rename targets.");
            var unknown = ZoomContactMatch.Build(Scan(true, "49***999", "33***999"), contacts);
            Assert.Equal(0, ZoomConflictRow.Build(unknown, true, _ => false).Count,
                "Two unknown callers do not compete for a contact.");
        }

        private static void ManualAssignment(Window window)
        {
            var owner = new WindowInteropHelper(window).EnsureHandle();
            var contacts = new[] { new Contact("1007", "Ada"), new Contact("2007", "Lin") };
            var scan = new ZoomParticipantScan();
            // The same owned row must be assignable until a specific safety check blocks it.
            var caller = new ZoomParticipant(null, owner, ZoomPhoneNumber.Read("49***007"));
            scan.Participants.Add(caller);
            var matches = ZoomContactMatch.Build(scan, contacts);
            Assert.True(ZoomConflictRow.Build(matches, true, _ => false).Single().CanAssign,
                "A single owned caller can be resolved manually even with two matching contacts.");
            Assert.True(!ZoomConflictRow.Build(matches, false, _ => false).Single().CanAssign,
                "An incomplete list blocks the same assignment.");

            var partial = ZoomContactMatch.Build(Scan(false, caller.Phone), contacts.Take(1)).Single();
            Assert.Equal("PartialParticipantList", partial.ConflictKey, "Partial lists veto a unique match.");
            Assert.True(partial.Target == null, "A partial scan never supplies an automatic target.");

            scan.Participants.Add(new ZoomParticipant(null, owner, caller.Number));
            var duplicate = ZoomConflictRow.Build(ZoomContactMatch.Build(scan, contacts), true, _ => false).Single();
            Assert.Equal(Localize.Get("DuplicateVisibleNumber"), duplicate.Description, "Group identical numbers into one conflict.");
            Assert.True(!duplicate.CanAssign, "Two identical displayed numbers cannot be resolved manually.");
        }

        private static void MixedSuffixes()
        {
            var first = new Contact("1007", "Ada Zimmer");
            var second = new Contact("2007", "Zoe Adler");
            var mia = new Contact("8009", "Mia Lehmann");
            var contacts = new List<Contact> { first, second, mia };

            var scan = Scan(true, "+49 111 1007", "+49 222 2007", "+49 333 8009");
            var matches = ZoomContactMatch.Build(scan, contacts).ToDictionary(match => match.Suffix);
            Assert.Equal(first, matches["1007"].Contact, "Use four known digits to distinguish the first caller.");
            Assert.Equal(second, matches["2007"].Contact, "Use four known digits to distinguish the other caller.");
            Assert.Equal(mia, matches["8009"].Contact, "An exact suffix matches the third caller.");

            var masked = Scan(true, "49***007");
            var ambiguous = ZoomContactMatch.Build(masked, contacts).Single();
            Assert.Equal("MultipleContactMatches", ambiguous.ConflictKey, "Three visible digits can match multiple contacts.");
            Assert.True(ambiguous.Target == null, "Automatic renaming stops for an ambiguous masked number.");
            var shortLabel = Scan(true, "Phone user 009");
            var shortMatches = ZoomContactMatch.Build(shortLabel, contacts);
            Assert.Equal(mia, shortMatches.Single().Contact, "A unique short-label match is supported.");

            var noMatch = Scan(true, "+49 111 9007");
            Assert.Equal(Localize.Get("NoContactMatch"), ZoomContactMatch.Build(noMatch, contacts).Single().Description,
                "Two known four-digit suffixes must match on all four digits.");

            var overlap = ZoomContactMatch.Build(Scan(true, "+49 111 1007", "49***007"), contacts);
            Assert.True(overlap.Count == 2 && overlap.All(match => match.Target == null && match.ConflictKey == "MultiplePhoneMatches"),
                "A short caller competes with the full caller for the same contact.");
            var state = new ZoomContactPresence();
            state.ApplyManualScan(contacts, shortMatches);
            Assert.Equal(ContactPresence.Pending, state.GetPresence(mia), "Presence uses the actual match even when suffix lengths differ.");
        }

        private static void ThreeDigitContact()
        {
            var contact = new Contact("007", "Ada Zimmer");
            var scan = Scan(true, "+49 111 1007");
            var unique = ZoomContactMatch.Build(scan, new[] { contact }).Single();
            Assert.Equal(scan.Participants[0], unique.Target, "Three stored digits can identify a longer number.");
            Assert.Equal(contact, ZoomContactMatch.Build(Scan(true, "49***007"), new[] { contact }).Single().Contact,
                "A three-digit contact matches a masked number.");

            var overlap = ZoomContactMatch.Build(scan, new[] { contact, new Contact("1007", "Mia Sommer") }).Single();
            Assert.True(overlap.Target == null && overlap.ConflictKey == "MultipleContactMatches",
                "Both compatible contacts must be considered before renaming.");

            var later = Scan(true, "+49 111 1007", "+49 222 2007");
            var matches = ZoomContactMatch.Build(later, new[] { contact });
            Assert.True(matches.Count == 2 && matches.All(m => m.Target == null && m.ConflictKey == "MultiplePhoneMatches"),
                "Two different numbers can compete for a three-digit contact.");
            Assert.Equal(2, ZoomParticipantRename.FindCandidates(later, unique.Target, contact.Suffix).Count(),
                "Rechecking before a rename must include new callers sharing the saved three digits.");
        }

        private static void RecheckMixedSuffixes()
        {
            var original = Scan(true, "+49 111 1007").Participants.Single();
            var settled = Scan(true, "+49 111 1007", "+49 222 2007");
            Assert.Equal(1, ZoomParticipantRename.FindCandidates(settled, original, "1007").Count(),
                "The other four-digit number cannot disqualify an exact four-digit match.");
            var masked = Scan(true, "49***007").Participants.Single();
            Assert.Equal(2, ZoomParticipantRename.FindCandidates(settled, masked, "007").Count(),
                "Only three visible digits require rechecking both callers.");
            var current = Scan(true, "+49 111 1007", "Phone user 007");
            Assert.Equal(2, ZoomParticipantRename.FindCandidates(current, original, "1007").Count(),
                "A newly arrived three-digit candidate blocks the earlier match.");
            Assert.Equal(1, ZoomParticipantRename.FindCandidates(current, original, null).Count(),
                "Explicit conflict resolution rechecks the selected visible number.");
        }

        private static void UniqueDialogNumber()
        {
            var scan = Scan(true, "Phone user 007", "+49 111 1007");
            var shortened = scan.Participants[0];
            var longer = scan.Participants[1];
            Assert.True(!ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, longer.Number),
                "A dialog showing the other caller's complete number must not be used for the short caller.");
            Assert.True(!ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, shortened.Number),
                "A short dialog number that can describe both callers must not be used.");
            Assert.True(ZoomParticipantRename.MatchesUniqueDialogNumber(scan, shortened, ZoomPhoneNumber.Read("+49 111 2007")),
                "A full dialog number can identify the selected short caller when the other caller's number differs.");
        }

        private static void ConflictNumbers()
        {
            var contacts = new List<Contact> { new Contact("1007", "Ada Zimmer"), new Contact("1007", "Zoe Adler") };
            var scan = Scan(true, "+49 (111) 1007");
            var full = ZoomConflictRow.Build(ZoomContactMatch.Build(scan, contacts), true, _ => false).Single();
            Assert.Equal("+49 (111) 1007", full.Number, "Show the complete number with Zoom's formatting in the conflict list.");

            var shortened = Scan(true, "49***007");
            var row = ZoomConflictRow.Build(ZoomContactMatch.Build(shortened, contacts), true, _ => false).Single();
            Assert.Equal("49***007", row.Number, "Keep Zoom's mask when no complete number has been read.");
            int updates = 0;
            row.PropertyChanged += (sender, args) => { if (args.PropertyName == "Number") updates++; };
            row.ShowVerifiedNumber(ZoomPhoneNumber.Read("+49 (111) 1007"));
            Assert.Equal("+49 (111) 1007", row.Number, "Show the verified full number when the open dialog provides it.");
            Assert.Equal(1, updates, "WPF updates the number without losing its selected row.");
        }

        private static void ConfirmedPresence()
        {
            var contact = new Contact("1007", "Ada Zimmer");
            var contacts = new List<Contact> { contact };
            var scan = Scan(true, "49***007");
            var state = new ZoomContactPresence();
            state.ApplyManualScan(contacts, ZoomContactMatch.Build(scan, contacts));
            Assert.Equal(ContactPresence.Pending, state.GetPresence(contact), "A unique match appears immediately.");
            state.Confirm(contact, scan.Participants[0], "confirmed-id");
            Assert.True(state.IsCurrentlyRenamed(contact), "Freshly confirmed rename is observed.");
            state.ClearObservations();
            Assert.Equal(ContactPresence.Renamed, state.GetPresence(contact), "Confirmed badge stays visible after Zoom disappears.");
            Assert.True(!state.IsCurrentlyRenamed(contact), "A remembered rename differs from current presence.");
            state.ApplyAutomaticScan(contacts, ZoomContactMatch.Build(scan, contacts), new HashSet<ConfirmedName>());
            Assert.Equal(ContactPresence.Pending, state.GetPresence(contact), "A caller who rejoins has a new pending match.");
            state.ClearObservations();

            var newName = new Contact("1007", "Ada Adler", contact.Id);
            var newNumber = new Contact("1123", contact.Name, contact.Id);
            Assert.Equal(ContactPresence.Offline, state.GetPresence(newName), "Changing the name invalidates the remembered match.");
            Assert.Equal(ContactPresence.Offline, state.GetPresence(newNumber), "Changing the suffix invalidates the remembered match.");
            state.Reset();
            Assert.Equal(ContactPresence.Offline, state.GetPresence(contact), "Profile switch clears remembered matches.");
        }

        private static void PulseBounds()
        {
            var frame = new Rect(-1200, 40, 1000, 720);
            var expected = new Rect(-520, 80, 320, 620);
            var panel = new Rect(-520, 80, 350, 620);
            var list = new Rect(-510, 118, 280, 540);
            var detached = new Rect(160, 80, 330, 520);
            Assert.Equal(expected, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { panel, list }).Outline,
                "The docked participant pane stays within the Zoom frame on a secondary display.");
            Assert.Equal(detached, new ZoomPulseTarget(IntPtr.Zero, detached, new Rect[0]).Outline,
                "An undocked list can use its own window frame.");
            Assert.Equal(frame, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { list, new Rect(-1180, 80, 200, 320) }).Outline,
                "Conflicting regions fall back to the Zoom frame.");
            Assert.Equal(frame, new ZoomPulseTarget(IntPtr.Zero, frame, new[] { Rect.Empty, detached }).Outline,
                "An empty or stale region does not place the pulse outside Zoom.");
        }

        internal static ZoomParticipantScan Scan(bool allowsRename, params string[] labels)
        {
            var scan = new ZoomParticipantScan(allowsRename) { Status = "Mock participant list" };
            foreach (string label in labels)
                scan.Participants.Add(new ZoomParticipant(null, IntPtr.Zero, ZoomPhoneNumber.Read(label)));
            return scan;
        }
    }
}
