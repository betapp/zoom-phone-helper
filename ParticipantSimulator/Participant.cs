using System.ComponentModel;
using ZoomHelper;

namespace ParticipantSimulator
{
    internal sealed class Participant : INotifyPropertyChanged
    {
        public string Name { get; private set; }
        public string Role { get; private set; }
        public bool IsGroup { get; private set; }
        internal bool Waiting { get; set; }
        public bool IsPhone { get { return Number != null; } }
        internal string Number { get; private set; }
        internal PanelRow Recorded { get; private set; }
        internal bool Muted { get; private set; }
        internal bool Video { get; private set; }
        internal bool Modified { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        public string Label
        {
            get
            {
                if (IsGroup || string.IsNullOrEmpty(Name)) return Name;
                if (Waiting) return Localize.Format("WaitingCaller", Name);
                string detail = IsPhone ? Localize.Get("Phone") : Role;
                string state = Localize.Format("State", Localize.Get(Muted ? "Muted" : "Unmuted"),
                    Localize.Get(Video ? "VideoOn" : "VideoOff"));
                return Name + (string.IsNullOrEmpty(detail) ? "" : ", " + detail) + ", " + state;
            }
        }

        internal Participant(string name, string role = "", bool group = false)
        {
            Name = name;
            Role = role;
            IsGroup = group;
            Muted = true;
        }

        internal void SetSection(string name)
        {
            if (!IsGroup || Name == name) return;
            Name = name;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Name"));
        }

        internal void ToggleAudio() { Muted = !Muted; Modified = true; }
        internal void ToggleVideo() { Video = !Video; Modified = true; }

        internal static Participant Caller(string number, bool masked = false)
        {
            string display = masked ? number.Substring(0, 2) + "*******" + number.Substring(number.Length - 3) : number;
            return new Participant(display) { Number = number };
        }

        internal void Apply(PanelRow row)
        {
            Recorded = row;
            Modified = false;
            Muted = !row.Unmuted;
            Video = row.Video;
            IsGroup = row.Kind == RowKind.Waiting || row.Kind == RowKind.Meeting;
            Role = row.Kind == RowKind.Host ? Localize.Get("Host") : "";
            Number = null;
            switch (row.Kind)
            {
                case RowKind.Blank: Name = ""; break;
                case RowKind.Host: Name = "Alex"; break;
                case RowKind.Waiting: Name = Localize.Get("Waiting"); break;
                case RowKind.Meeting: Name = Localize.Get("Meeting"); break;
                case RowKind.Phone:
                case RowKind.Masked:
                    Number = "49" + row.Id.ToString("D6") + row.Phone.ToString("D4");
                    Name = row.Kind == RowKind.Masked ? "49*******" + row.Phone.ToString("D3") :
                        row.Masked ? "49******" + row.Phone.ToString("D4") : Number;
                    break;
                default: Name = Localize.Format("Guest", row.Id); break;
            }
        }

        internal void Rename(string text)
        {
            Name = text;
            Modified = true;
            var changed = PropertyChanged;
            if (changed == null) return;
            changed(this, new PropertyChangedEventArgs("Name"));
            changed(this, new PropertyChangedEventArgs("Label"));
        }
    }
}
