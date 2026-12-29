using System;
using System.Collections.Generic;
using System.Linq;

namespace ZoomHelper.Tests
{
    internal static class ContactTests
    {
        internal static void Run()
        {
            TestRunner.Run("Contacts accept three or four ASCII digits", PhoneSuffixes);
            TestRunner.Run("Contact search combines names and suffixes", Search);
            TestRunner.Run("Contacts are sorted by surname, full name, then suffix", Sort);
        }

        private static void PhoneSuffixes()
        {
            Assert.True(PhoneSuffix.IsValid("007") && PhoneSuffix.IsValid("0007"), "Both lengths accept leading zeroes.");
            foreach (var value in new[] { null, "", "07", "00007", "12X", " 07", "１２３" })
                Assert.True(!PhoneSuffix.IsValid(value), "Reject suffix <" + (value ?? "null") + ">.");
        }

        private static void Search()
        {
            var maria = new Contact("1007", "Maria Müller");
            var erik = new Contact("1007", "Erik Müller");
            var lisa = new Contact("1070", "Lísa Groß");
            var contacts = new[] { erik, maria, lisa };
            Func<string, IEnumerable<Contact>> find = query => contacts.Where(new ContactSearch(query).Matches);

            Assert.Sequence(contacts, find("  "), "Whitespace leaves the list unfiltered.");
            Assert.Sequence(new[] { maria }, find("07  MARIA\tmueller"), "Mixed name and digit terms.");
            Assert.Sequence(new[] { erik, maria }, find("muller 00"), "Accents and a shared suffix.");
            Assert.Sequence(new[] { lisa }, find("lisa gross 70"), "Accents and sharp s.");
            Assert.Sequence(new[] { erik, maria }, find("müll muell"),
                "A later query can mix both forms of the same umlaut.");
            Assert.True(!find("\u0301").Any(), "A combining mark alone cannot match every contact.");
            Assert.True(!find("007 070").Any(), "Each search term must match.");
        }

        private static void Sort()
        {
            var zimmer = new Contact("1003", "Ada Zimmer");
            var adler = new Contact("1019", "Zoe Adler");
            var first = new Contact("1002", "Eva Müller");
            var second = new Contact("1010", "Eva Müller");
            var third = new Contact("1001", "Lena Müller");
            Assert.Sequence(new[] { adler, first, second, third, zimmer },
                ContactSearch.OrderByName(new[] { second, zimmer, third, first, adler }),
                "Sort by surname and use the suffix to break duplicate-name ties.");
        }
    }
}
