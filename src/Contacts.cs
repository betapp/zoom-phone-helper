using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace ZoomHelper
{
    [DataContract]
    internal sealed class Contact
    {
        private string foldedName;
        private string germanName;
        internal Guid Id { get; private set; }

        [DataMember(Name = "suffix", Order = 0)]
        public string Suffix { get; private set; }

        [DataMember(Name = "name", Order = 1)]
        public string Name { get; private set; }

        internal Contact(string suffix, string name, Guid? id = null)
        {
            Suffix = suffix;
            Name = name;
            Id = id ?? Guid.NewGuid();
        }

        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            Id = Guid.NewGuid();
            Name = (Name ?? "").Trim();
        }

        internal bool MatchesName(string term)
        {
            if (foldedName == null)
            {
                string lower = Name.ToLowerInvariant();
                foldedName = ContactSearch.Fold(lower);
                string german = lower.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue");
                if (german != lower)
                    germanName = ContactSearch.Fold(german);
            }
            return term.Length > 0 && (foldedName.Contains(term) || germanName != null && germanName.Contains(term));
        }
    }

    internal static class PhoneSuffix
    {
        internal const int MinimumLength = 3;
        private const int MaximumLength = 4;

        internal static bool IsDigit(char value)
        {
            return value >= '0' && value <= '9';
        }

        internal static bool IsValid(string value)
        {
            if (value == null || value.Length < MinimumLength || value.Length > MaximumLength)
                return false;
            foreach (char digit in value)
                if (!IsDigit(digit))
                    return false;
            return true;
        }

        internal static string ReadVisible(string value)
        {
            int start = value.Length;
            while (start > 0 && value.Length - start < MaximumLength && IsDigit(value[start - 1]))
                start--;
            return value.Length - start >= MinimumLength ? value.Substring(start) : null;
        }

        internal static bool AreCompatible(string first, string second)
        {
            return first.Length > second.Length ? first.EndsWith(second, StringComparison.Ordinal)
                : second.EndsWith(first, StringComparison.Ordinal);
        }
    }

    internal sealed class ContactSearch
    {
        private static readonly StringComparer NameOrder =
            StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), true);
        private readonly List<string> suffixTerms = new List<string>();
        private readonly List<string> nameTerms = new List<string>();

        internal ContactSearch(string query)
        {
            foreach (string term in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (term.All(PhoneSuffix.IsDigit))
                    suffixTerms.Add(term);
                else
                    nameTerms.Add(Fold(term.ToLowerInvariant()));
            }
        }

        internal bool Matches(Contact contact)
        {
            foreach (string term in suffixTerms)
                if (!contact.Suffix.Contains(term))
                    return false;
            foreach (string term in nameTerms)
                if (!contact.MatchesName(term))
                    return false;
            return true;
        }

        internal static IOrderedEnumerable<Contact> OrderByName(IEnumerable<Contact> contacts)
        {
            return contacts.OrderBy(contact => LastWord(contact.Name), NameOrder)
                .ThenBy(contact => contact.Name, NameOrder)
                .ThenBy(contact => contact.Suffix, StringComparer.Ordinal);
        }

        private static string LastWord(string name)
        {
            int start = name.Length;
            while (start > 0 && !char.IsWhiteSpace(name[start - 1]))
                start--;
            return name.Substring(start);
        }

        internal static string Fold(string lower)
        {
            int i = 0;
            while (i < lower.Length && lower[i] <= 127)
                i++;
            if (i == lower.Length)
                return lower;

            string normalized = lower.Replace("ß", "ss").Normalize(NormalizationForm.FormD);
            var result = new StringBuilder(normalized.Length);
            foreach (char character in normalized)
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                    result.Append(character);
            return result.ToString();
        }
    }
}
