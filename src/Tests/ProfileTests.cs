using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace ZoomHelper.Tests
{
    internal static class ProfileTests
    {
        internal static void Run()
        {
            TestRunner.Run("Profiles start empty and preserve contacts and options across reopen", RoundTrip);
            TestRunner.Run("Only current profiles load and reads leave files unchanged", ReadCurrentFormat);
            TestRunner.Run("Profile collisions and malformed files preserve prior data", FileErrors);
            TestRunner.Run("An interrupted atomic write keeps the original file", InterruptedWrite);
        }

        private static void RoundTrip()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                Assert.Equal(0, store.Profiles().Count, "First run starts with no profiles.");
                store.Create("Blue Team", new ProfileSettings { Language = "uk" });
                store.Create("Other", new ProfileSettings { Language = "de" });
                Assert.Equal(0, store.Load("Blue Team").Contacts.Count, "A new profile has no sample contacts.");
                Assert.True(File.Exists(folder.File("profile - blue team.json")), "The file name uses lowercase.");

                var contacts = new List<Contact>
                {
                    new Contact("1007", "Ada Zimmer"), new Contact("1007", "Zoe Adler"),
                    new Contact("0007", "Eva Bauer"), new Contact("007", "Mia Sommer")
                };
                store.Save("Blue Team", new ProfileSettings(contacts, 700, 900) {
                    Language = "es", Autopilot = true, ScreenPulse = false, PollIntervalSeconds = 30
                });
                store.Rename("Blue Team", "Night Team");
                store = new ContactStore(folder.Path);
                var reopened = store.Load("Night Team");
                Assert.Equal("es", reopened.Language, "Language belongs to the profile.");
                Assert.Equal((bool?)true, reopened.Autopilot, "Autopilot persists.");
                Assert.Equal((bool?)false, reopened.ScreenPulse, "Pulse persists independently.");
                Assert.Equal(30, reopened.PollIntervalSeconds, "The interval survives saving, renaming and reopening a profile.");
                Assert.Equal(700d, reopened.Width, "Window width persists.");
                Assert.Equal(900d, reopened.Height, "Window height persists.");
                Assert.Sequence(new[] { "1007", "1007", "0007", "007" }, reopened.Contacts.Select(contact => contact.Suffix),
                    "Duplicate and mixed-length suffixes retain their leading zeroes.");
                Assert.Equal(4, reopened.Contacts.Select(contact => contact.Id).Distinct().Count(), "Contacts receive distinct runtime IDs.");
                Assert.Equal("Ada Zimmer", reopened.Contacts[0].Name, "Contact name survives serialization.");
                Assert.Equal("de", store.Load("Other").Language, "Other profile keeps its language.");
                Assert.Equal((bool?)null, store.Load("Other").Autopilot, "Other profile keeps its default options.");
                store.Delete("Night Team");
                Assert.Sequence(new[] { "Other" }, store.Profiles(), "Deleting one profile keeps the other.");
            }
        }

        private static void ReadCurrentFormat()
        {
            using (var folder = new TestFolder())
            {
                string path = folder.File("profile - team.json");
                string data = "{\"contacts\":[{\"suffix\":\"0007\",\"name\":\"Ada Zimmer\"}],\"width\":649,\"height\":810,\"name\":\"Team\"}";
                File.WriteAllText(path, data);
                var store = new ContactStore(folder.Path);
                Assert.Sequence(new[] { "Team" }, store.Profiles(), "Preserve the display name.");
                Assert.Equal("Ada Zimmer", store.Load("Team").Contacts.Single().Name, "Read the current contact schema.");
                Assert.Equal(10, store.Load("Team").PollIntervalSeconds, "A profile without the setting retains the previous interval.");
                Assert.Equal(data, File.ReadAllText(path), "Listing and opening profiles are read-only.");

                foreach (var interval in new Dictionary<int, int> {
                    { int.MinValue, 10 }, { 0, 10 }, { 9, 10 }, { 14, 10 }, { 15, 20 },
                    { 34, 30 }, { 45, 50 }, { 59, 60 }, { 61, 60 }, { int.MaxValue, 60 }
                })
                {
                    File.WriteAllText(path, data.Insert(1, "\"pollIntervalSeconds\":" + interval.Key + ","));
                    Assert.Equal(interval.Value, store.Load("Team").PollIntervalSeconds,
                        "Stored intervals use the nearest ten-second step within the slider limits.");
                }
                File.WriteAllText(path, data);

                var invalid = new ProfileSettings();
                invalid.Contacts.Add(new Contact("07", "Ada Zimmer"));
                Assert.Throws<SerializationException>(() => store.Save("Team", invalid), "Reject an invalid contact before writing.");
                Assert.Equal(data, File.ReadAllText(path), "A failed save preserves the current profile.");

                string incomplete = data.Replace("0007", "07");
                File.WriteAllText(path, incomplete);
                Assert.Throws<SerializationException>(() => store.Load("Team"), "Two digits are insufficient.");
                Assert.Equal(incomplete, File.ReadAllText(path), "Invalid data must not be rewritten.");
            }
        }

        private static void FileErrors()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("First", new ProfileSettings { Language = "en" });
                store.Create("Second", new ProfileSettings { Language = "ru" });
                Assert.Throws<IOException>(() => store.Create("First", new ProfileSettings()), "Creating a duplicate must fail.");
                Assert.Throws<IOException>(() => store.Rename("First", "Second"), "Renaming into an existing profile must fail.");
                Assert.Equal("en", store.Load("First").Language, "A collision preserves the source.");
                Assert.Equal("ru", store.Load("Second").Language, "A collision preserves the destination.");
                File.WriteAllText(folder.File("profile - broken.json"), "{\"contacts\":[],\"width\":0}");
                Assert.Throws<SerializationException>(() => store.Load("broken"), "Reject incomplete settings.");
                Assert.Equal(0, Directory.GetFiles(folder.Path, "*.tmp").Length, "Failed writes clean up their temporary files.");
            }
        }

        private static void InterruptedWrite()
        {
            using (var folder = new TestFolder())
            {
                string path = folder.File("atomic.txt");
                File.WriteAllText(path, "old");
                Assert.Throws<IOException>(() => AtomicFile.Write(path, true, stream =>
                {
                    stream.WriteByte(42);
                    throw new IOException("Synthetic mid-write failure.");
                }), "Propagate the write failure.");
                Assert.Equal("old", File.ReadAllText(path), "Original contents survive a write failure.");
                Assert.Equal(0, Directory.GetFiles(folder.Path, "*.tmp").Length, "Partial temporary contents are removed.");
                AtomicFile.Write(path, true, stream => stream.WriteByte(65));
                Assert.Equal("A", File.ReadAllText(path), "A retry can replace the original.");
            }
        }
    }
}
