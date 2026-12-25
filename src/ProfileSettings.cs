using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace ZoomHelper
{
    [DataContract]
    internal sealed class ProfileSettings
    {
        internal const int MinimumPollIntervalSeconds = 10;
        internal const int MaximumPollIntervalSeconds = 60;
        internal const int PollIntervalStepSeconds = 10;
        internal const int DefaultPollIntervalSeconds = MinimumPollIntervalSeconds;
        private int pollIntervalSeconds;

        internal ProfileSettings() : this(new List<Contact>(), 649, 810) { }

        internal ProfileSettings(List<Contact> contacts, double width, double height)
        {
            Contacts = contacts;
            Width = width;
            Height = height;
        }

        [DataMember(Name = "contacts", Order = 0)]
        internal List<Contact> Contacts { get; private set; }

        [DataMember(Name = "width", Order = 1)]
        internal double Width { get; private set; }

        [DataMember(Name = "height", Order = 2)]
        internal double Height { get; private set; }

        [DataMember(Name = "name", Order = 3, EmitDefaultValue = false)]
        internal string Name { get; set; }

        [DataMember(Name = "language", Order = 4, EmitDefaultValue = false)]
        internal string Language { get; set; }

        [DataMember(Name = "autopilot", Order = 5, EmitDefaultValue = false)]
        internal bool? Autopilot { get; set; }

        [DataMember(Name = "screenPulse", Order = 6, EmitDefaultValue = false)]
        internal bool? ScreenPulse { get; set; }

        [DataMember(Name = "pollIntervalSeconds", Order = 7)]
        internal int PollIntervalSeconds
        {
            get { return NormalizePollInterval(pollIntervalSeconds); }
            set { pollIntervalSeconds = value; }
        }

        internal static int NormalizePollInterval(int seconds)
        {
            int bounded = Math.Max(MinimumPollIntervalSeconds, Math.Min(MaximumPollIntervalSeconds, seconds));
            return (bounded + PollIntervalStepSeconds / 2) / PollIntervalStepSeconds * PollIntervalStepSeconds;
        }
    }
}
