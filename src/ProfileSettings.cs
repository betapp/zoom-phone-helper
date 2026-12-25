using System.Collections.Generic;
using System.Runtime.Serialization;

namespace ZoomHelper
{
    [DataContract]
    internal sealed class ProfileSettings
    {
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
    }
}
