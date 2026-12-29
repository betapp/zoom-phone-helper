using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace ParticipantSimulator
{
    // Only numeric state and fixed categories cross the recording boundary. Never store
    // accessible names, telephone digits, window titles, or native runtime IDs.
    [DataContract]
    internal sealed class PanelTrace
    {
        internal const int MaxRows = 2000;
        internal const int MaxFrames = 600;
        [DataMember] internal int Format = 1;
        [DataMember] internal bool English { get; set; }
        [DataMember] internal List<PanelFrame> Frames = new List<PanelFrame>();

        internal static string InputFile(string[] args)
        {
            int index = Array.IndexOf(args, "--replay");
            if (index < 0) return null;
            if (index + 1 == args.Length) return "";
            return Path.GetFullPath(args[index + 1]);
        }

        internal static string Options(string[] args)
        {
            string path = InputFile(args);
            return path == null ? string.Join(" ", args.Where(a => a == "--english" || a == "--item-container" || a == "--clipped"))
                : "--replay \"" + path + "\"";
        }

        internal static PanelTrace Load(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > 32 * 1024 * 1024) throw new InvalidDataException();
                var trace = (PanelTrace)new DataContractJsonSerializer(typeof(PanelTrace)).ReadObject(stream);
                if (trace == null || trace.Format != 1 || trace.Frames == null || trace.Frames.Count == 0 ||
                    trace.Frames.Count > MaxFrames || trace.Frames.Any(f => f == null || !f.Valid()) ||
                    trace.Frames[0].Hidden)
                    throw new InvalidDataException();
                for (int i = 1; i < trace.Frames.Count; i++)
                    if (trace.Frames[i].Milliseconds < trace.Frames[i - 1].Milliseconds)
                        throw new InvalidDataException();
                return trace;
            }
        }

        internal void Save(string path)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                new DataContractJsonSerializer(typeof(PanelTrace)).WriteObject(stream, this);
        }
    }

    [DataContract]
    internal sealed class PanelFrame
    {
        [DataMember] internal int Milliseconds { get; set; }
        [DataMember] internal int ListId { get; set; }
        [DataMember] internal int Count { get; set; }
        [DataMember(EmitDefaultValue = false)] internal bool Hidden { get; set; }
        [DataMember] internal int Width { get; set; }
        [DataMember] internal int Height { get; set; }
        [DataMember] internal int Scroll { get; set; }
        [DataMember] internal bool Focusable { get; set; }
        [DataMember] internal bool SelectionRequired { get; set; }
        [DataMember] internal List<PanelRow> Rows = new List<PanelRow>();

        internal bool Valid()
        {
            return Milliseconds >= 0 && Milliseconds <= 3600000 && ListId > 0 && Count >= -1 &&
                Width >= 100 && Width <= 4096 && Height >= 20 && Height <= 8192 &&
                Scroll >= 0 && Rows != null && Rows.Count <= PanelTrace.MaxRows &&
                Rows.All(r => r != null && r.Id > 0 && r.Width >= 0 && r.Width <= 4096 && r.Height >= 10 && r.Height <= 512 &&
                    (r.Kind != RowKind.Masked || r.Phone <= 999) &&
                    r.Phone >= 0 && r.Phone <= 9999 && Enum.IsDefined(typeof(RowKind), r.Kind) &&
                    Enum.IsDefined(typeof(OptionsState), r.Options)) &&
                Rows.Select(r => r.Id).Distinct().Count() == Rows.Count &&
                Rows.Count(r => r.Selected) <= 1 && Scroll <= Rows.Sum(r => r.Height);
        }

        internal bool SameState(PanelFrame other)
        {
            return other != null && ListId == other.ListId && Hidden == other.Hidden && Count == other.Count && Width == other.Width &&
                Focusable == other.Focusable && SelectionRequired == other.SelectionRequired &&
                Height == other.Height && Scroll == other.Scroll && Rows.Count == other.Rows.Count &&
                Rows.Zip(other.Rows, (a, b) => a.SameState(b)).All(same => same);
        }
    }

    internal enum RowKind { Guest, Host, Phone, Masked, Blank, Waiting, Meeting }
    internal enum OptionsState { Missing, Available, Disabled }

    [DataContract]
    internal sealed class PanelRow
    {
        [DataMember] internal int Id { get; set; }
        [DataMember] internal RowKind Kind { get; set; }
        [DataMember] internal int Height { get; set; }
        [DataMember] internal bool Offscreen { get; set; }
        [DataMember] internal bool Focusable { get; set; }
        [DataMember] internal int Width { get; set; }
        [DataMember(EmitDefaultValue = false)] internal bool Selected { get; set; }
        [DataMember(EmitDefaultValue = false)] internal bool Video { get; set; }
        [DataMember(EmitDefaultValue = false)] internal bool Unmuted { get; set; }
        [DataMember(EmitDefaultValue = false)] internal int Phone { get; set; }
        [DataMember(EmitDefaultValue = false)] internal bool Masked { get; set; }
        [DataMember(EmitDefaultValue = false)] internal OptionsState Options { get; set; }

        internal bool SameState(PanelRow other)
        {
            return Id == other.Id && Kind == other.Kind && Height == other.Height && Width == other.Width &&
                Focusable == other.Focusable && Offscreen == other.Offscreen &&
                Selected == other.Selected && Video == other.Video && Unmuted == other.Unmuted &&
                Masked == other.Masked && Phone == other.Phone && Options == other.Options;
        }
    }
}
