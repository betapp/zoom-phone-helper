using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using ZoomHelper;

namespace ParticipantSimulator
{
    // One recorder per session. IDs and phone equivalence groups are local to that session.
    internal sealed class PanelRecorder
    {
        private readonly Dictionary<string, int> identities = new Dictionary<string, int>();
        private readonly Dictionary<string, int> phones = new Dictionary<string, int>();
        private static readonly Regex ListName = new Regex(
            @"^(Teilnehmer(?:liste)?|Teilnehmende|Participants?(?: List| Panel)?|Manage Participants)(?:\s|,|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Heading = new Regex(
            @"^(?:Teilnehmer|Teilnehmende|Participants?)\s*\(?(\d+)\)?$", RegexOptions.IgnoreCase);
        private readonly PanelTrace trace = new PanelTrace();
        private readonly Stopwatch clock = Stopwatch.StartNew();

        internal PanelTrace Trace { get { return trace; } }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        private int Id(AutomationElement element)
        {
            string key = ZoomAccessibility.Identity(element);
            if (string.IsNullOrEmpty(key)) throw new InvalidDataException("A UIA element has no runtime identity.");
            int id;
            if (!identities.TryGetValue(key, out id)) identities.Add(key, id = identities.Count + 1);
            return id;
        }

        // Keep both exact matches and collisions between three- and four-digit
        // suffixes without persisting any of the original digits.
        internal int Phone(string suffix)
        {
            int value;
            if (phones.TryGetValue(suffix, out value)) return value;
            string triple = suffix.Substring(suffix.Length - 3);
            int group;
            if (!phones.TryGetValue(triple, out group))
            {
                group = suffix.Length == 3 && !phones.ContainsValue(7) ? 7 :
                    !phones.ContainsValue(25) ? 25 : 1;
                while (phones.ContainsValue(group)) group++;
                if (group == 1000) group = 0;
                phones.Add(triple, group);
            }
            if (suffix.Length == 3) return group;
            int prefix = group == 25 ? 9 : 1;
            for (int i = 0; i < 10; i++)
            {
                value = ((prefix + i) % 10) * 1000 + group;
                if (phones.Any(pair => pair.Key.Length == 4 && pair.Value == value)) continue;
                phones.Add(suffix, value);
                return value;
            }
            throw new InvalidDataException("Too many suffixes in one group.");
        }

        private static OptionsState Options(AutomationElement row)
        {
            var button = ZoomAccessibility.Elements(row).FirstOrDefault(n => n.Cached.ControlType == ControlType.SplitButton);
            if (button == null) return OptionsState.Missing;
            return button.Cached.IsEnabled ? OptionsState.Available : OptionsState.Disabled;
        }

        private PanelRow ReadRow(AutomationElement element, int height, int width)
        {
            string label = element.Cached.Name ?? "";
            var phone = ZoomPhoneNumber.Read(label);
            string status = label.Substring(label.IndexOf(',') + 1);
            var row = new PanelRow
            {
                Id = Id(element), Height = height, Width = width, Offscreen = element.Cached.IsOffscreen,
                Focusable = element.Cached.IsKeyboardFocusable, Options = Options(element),
                Unmuted = Regex.IsMatch(status, @"Stummschaltung (aufgehoben|deaktiviert)|nicht stummgeschaltet|\bunmuted\b", RegexOptions.IgnoreCase),
                Video = Regex.IsMatch(status, @"Video (ein|aktiviert|on)\b", RegexOptions.IgnoreCase),
                Selected = Equals(element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true), true)
            };
            if (phone != null)
            {
                row.Kind = phone.Suffix.Length == 3 ? RowKind.Masked : RowKind.Phone;
                row.Phone = Phone(phone.Suffix);
                row.Masked = row.Kind == RowKind.Phone && phone.Value.Contains("*");
            }
            else if (string.IsNullOrWhiteSpace(label)) row.Kind = RowKind.Blank;
            else if (Regex.IsMatch(label, @"^(Warteraum|Waiting room)\b", RegexOptions.IgnoreCase)) row.Kind = RowKind.Waiting;
            else if (Regex.IsMatch(label, @"^(Beigetreten|Joined|Im Meeting|In (?:the )?meeting)\b", RegexOptions.IgnoreCase)) row.Kind = RowKind.Meeting;
            else if (Regex.IsMatch(label, @"\b(Host|Gastgeber)\b", RegexOptions.IgnoreCase)) row.Kind = RowKind.Host;
            return row;
        }

        private static int Pixels(double size, double scale)
        {
            return (int)Math.Round(size / scale);
        }

        private PanelFrame ReadList(IntPtr window, AutomationElement list, int count)
        {
            object ignored, selection;
            if (!list.TryGetCurrentPattern(SelectionPattern.Pattern, out selection) ||
                list.TryGetCurrentPattern(ItemContainerPattern.Pattern, out ignored) ||
                list.TryGetCurrentPattern(ScrollPattern.Pattern, out ignored))
                throw new InvalidDataException("This recording requires a Zoom selection-only list.");

            var cache = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition };
            foreach (var property in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty,
                AutomationElement.RuntimeIdProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty,
                AutomationElement.BoundingRectangleProperty, AutomationElement.IsKeyboardFocusableProperty,
                SelectionItemPattern.IsSelectedProperty })
                cache.Add(property);
            var snapshot = list.GetUpdatedCache(cache);
            var area = snapshot.Cached.BoundingRectangle;
            double scale = GetDpiForWindow(window) / 96.0;
            if (scale <= 0 || area.IsEmpty) throw new ElementNotAvailableException();
            var frame = new PanelFrame
            {
                ListId = Id(snapshot), Width = Pixels(area.Width, scale), Height = Pixels(area.Height, scale),
                Focusable = snapshot.Cached.IsKeyboardFocusable,
                SelectionRequired = ((SelectionPattern)selection).Current.IsSelectionRequired,
                Count = count, Milliseconds = (int)clock.ElapsedMilliseconds
            };
            trace.English = Regex.IsMatch(snapshot.Cached.Name ?? "", "Participants", RegexOptions.IgnoreCase);
            int totalHeight = 0;
            int? scroll = null;
            foreach (var child in ZoomAccessibility.Children(snapshot))
            {
                if (child.Cached.ControlType != ControlType.ListItem) continue;
                var bounds = child.Cached.BoundingRectangle;
                int height = bounds.IsEmpty ? 0 : Pixels(bounds.Height, scale);
                // Derive the viewport from geometry independently of the provider's visibility flag.
                if (!scroll.HasValue && height > 0 && bounds.Bottom > area.Top && bounds.Top < area.Bottom)
                    scroll = Math.Max(0, totalHeight - Pixels(bounds.Top - area.Top, scale));
                var row = ReadRow(child, height < 10 ? 46 : height, bounds.IsEmpty ? 0 : Pixels(bounds.Width, scale));
                frame.Rows.Add(row);
                totalHeight += row.Height;
            }
            frame.Scroll = scroll ?? 0;
            if (!frame.Valid() || (frame.Rows.Count == 0 && count > 0))
                throw new InvalidDataException("Unsupported list layout, selection or row count.");
            return frame;
        }

        internal PanelFrame Capture(IEnumerable<IntPtr> windows)
        {
            PanelFrame result = null;
            var controls = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Header));
            var cache = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.NameProperty);
            foreach (var window in windows)
            {
                var root = AutomationElement.FromHandle(window);
                List<AutomationElement> visible;
                using (cache.Activate())
                    visible = root.FindAll(TreeScope.Descendants, controls).Cast<AutomationElement>()
                        .Where(e => !e.Cached.IsOffscreen).ToList();
                foreach (var list in visible.Where(e => e.Cached.ControlType == ControlType.List))
                {
                    if (!ListName.IsMatch(list.Cached.Name ?? "")) continue;
                    if (result != null) throw new InvalidDataException("More than one participant list is visible.");
                    var counts = visible.Where(e => e.Cached.ControlType != ControlType.List)
                        .Select(e => Heading.Match(e.Cached.Name ?? ""))
                        .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToArray();
                    if (counts.Length > 1) throw new InvalidDataException("Ambiguous participant count.");
                    result = ReadList(window, list, counts.Length == 0 ? -1 : counts[0]);
                }
            }
            var previous = trace.Frames.LastOrDefault();
            if (result == null)
            {
                if (previous == null) return null;
                result = new PanelFrame
                {
                    Hidden = true, ListId = previous.ListId, Count = -1, Width = previous.Width,
                    Height = previous.Height, Milliseconds = (int)clock.ElapsedMilliseconds
                };
            }
            if (!result.SameState(previous)) trace.Frames.Add(result);
            return result;
        }

        [MTAThread]
        private static int Main(string[] args)
        {
            int seconds = 0;
            if (args.Length < 1 || args.Length > 2 || (args.Length == 2 &&
                (!int.TryParse(args[1], out seconds) || seconds < 1 || seconds > 300)))
            {
                Console.Error.WriteLine("RecordParticipants.exe OUTPUT.json [seconds 1-300]");
                return 2;
            }
            try
            {
                if (File.Exists(args[0])) throw new IOException("Choose a new recording file.");
                var recorder = new PanelRecorder();
                var frames = recorder.Trace.Frames;
                do
                {
                    int before = frames.Count;
                    var frame = ZoomAccessibility.Attempt(() => recorder.Capture(new ZoomWindows().TopLevel()));
                    if (frame != null && frames.Count != before)
                        Console.WriteLine("{0} ms: {1} rows, heading {2}, {3}x{4}, offset {5}, {6} phone rows",
                            frame.Milliseconds, frame.Rows.Count, frame.Count, frame.Width, frame.Height, frame.Scroll,
                            frame.Rows.Count(r => r.Kind == RowKind.Phone || r.Kind == RowKind.Masked));
                    if (seconds == 0 || frames.Count >= PanelTrace.MaxFrames) break;
                    Thread.Sleep(500);
                } while (recorder.clock.Elapsed.TotalSeconds < seconds);
                if (frames.Count == 0) throw new InvalidDataException("No visible participant list found.");
                recorder.Trace.Save(args[0]);
                Console.WriteLine("Saved {0} distinct snapshots.", frames.Count);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
