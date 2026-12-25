using System.ComponentModel;
using ZoomHelper;

namespace ParticipantSimulator
{
    internal sealed class Participant : INotifyPropertyChanged
    {
        public string Name { get; private set; }
        public string Role { get; private set; }
        public bool IsGroup { get; private set; }
        public bool IsPhone { get { return Number != null; } }
        internal string Number { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        public string Label
        {
            get
            {
                if (IsGroup) return Name;
                string detail = IsPhone ? Localize.Get("Phone") : Role;
                return Name + (string.IsNullOrEmpty(detail) ? "" : ", " + detail) + ", " + Localize.Get("State");
            }
        }

        internal Participant(string name, string role = "", bool group = false)
        {
            Name = name;
            Role = role;
            IsGroup = group;
        }

        internal static Participant Caller(string number, bool masked = false)
        {
            string display = masked ? number.Substring(0, 2) + "*******" + number.Substring(number.Length - 3) : number;
            return new Participant(display) { Number = number };
        }

        internal void Rename(string text)
        {
            Name = text;
            var changed = PropertyChanged;
            if (changed == null) return;
            changed(this, new PropertyChangedEventArgs("Name"));
            changed(this, new PropertyChangedEventArgs("Label"));
        }
    }
}
