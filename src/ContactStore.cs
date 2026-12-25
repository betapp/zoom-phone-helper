using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace ZoomHelper
{
    internal sealed class ContactStore
    {
        private const string Prefix = "profile - ";
        private const int MaxNameLength = 60;
        private const string Extension = ".json";
        private static readonly DataContractJsonSerializer ProfileJson = new DataContractJsonSerializer(typeof(ProfileSettings));
        private readonly string directory;

        internal ContactStore(string directory)
        {
            this.directory = directory;
        }

        internal List<string> Profiles()
        {
            return Directory.EnumerateFiles(directory, Prefix + "*" + Extension)
                .Select(ProfileName)
                .Where(IsProfileName)
                .OrderBy(name => name, StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), true))
                .ToList();
        }

        private static string ProfileName(string path)
        {
            string file = Path.GetFileName(path);
            if (!file.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
                !file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                return null;

            string stem = file.Substring(Prefix.Length, file.Length - Prefix.Length - Extension.Length);
            // Keep a damaged profile visible in the picker so opening it can report the error.
            var settings = TryReadProfileFile(path);
            string stored = settings == null ? null : settings.Name;
            return string.Equals(stored, stem, StringComparison.OrdinalIgnoreCase) ? stored : stem;
        }

        internal static bool IsProfileName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength &&
                name == name.Trim() && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        internal ProfileSettings Load(string profile)
        {
            return ReadProfileFile(ProfilePath(profile));
        }

        private static ProfileSettings TryReadProfileFile(string path)
        {
            try { return ReadProfileFile(path); }
            catch (SerializationException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static ProfileSettings ReadProfileFile(string path)
        {
            ProfileSettings settings;
            using (var stream = File.OpenRead(path))
                settings = (ProfileSettings)ProfileJson.ReadObject(stream);
            Validate(path, settings);
            return settings;
        }

        private static void Validate(string path, ProfileSettings settings)
        {
            if (settings == null || !ValidContacts(settings.Contacts) ||
                !ValidDimension(settings.Width) || !ValidDimension(settings.Height))
            {
                throw new SerializationException(Localize.Format("InvalidProfileData", Path.GetFileName(path)));
            }
        }

        internal void Create(string profile, ProfileSettings settings)
        {
            WriteProfile(profile, settings, false);
        }

        internal void Save(string profile, ProfileSettings settings)
        {
            WriteProfile(profile, settings, true);
        }

        private void WriteProfile(string name, ProfileSettings settings, bool replace)
        {
            string path = ProfilePath(name);
            Validate(path, settings);
            var stored = new ProfileSettings(settings.Contacts, settings.Width, settings.Height)
            {
                Name = StoredName(name),
                Language = settings.Language,
                Autopilot = settings.Autopilot,
                ScreenPulse = settings.ScreenPulse,
                PollIntervalSeconds = settings.PollIntervalSeconds
            };
            AtomicFile.Write(path, replace, stream => ProfileJson.WriteObject(stream, stored));
        }

        private static string StoredName(string name)
        {
            return name == name.ToLowerInvariant() ? null : name;
        }

        internal void Rename(string previous, string current)
        {
            if (previous == current)
                return;

            string before = ProfilePath(previous);
            string after = ProfilePath(current);
            ProfileSettings settings = ReadProfileFile(before);
            bool moved = before != after;
            if (moved)
                File.Move(before, after);

            if (settings.Name == StoredName(current))
                return;

            try { Save(current, settings); }
            catch
            {
                if (moved)
                    File.Move(after, before);
                throw;
            }
        }

        internal void Delete(string profile)
        {
            File.Delete(ProfilePath(profile));
        }

        private string ProfilePath(string profile)
        {
            if (!IsProfileName(profile))
                throw new FormatException(Localize.Get("InvalidProfileName"));
            return Path.Combine(directory, Prefix + profile.ToLowerInvariant() + Extension);
        }

        private static bool ValidDimension(double value)
        {
            return value > 0 && !double.IsInfinity(value);
        }

        private static bool ValidContacts(List<Contact> contacts)
        {
            return contacts != null && contacts.All(contact => contact != null &&
                PhoneSuffix.IsValid(contact.Suffix) && !string.IsNullOrWhiteSpace(contact.Name));
        }
    }
}
