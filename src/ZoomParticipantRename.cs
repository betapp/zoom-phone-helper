using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal sealed class ZoomRenameResult
    {
        internal readonly string Error;
        internal readonly string DisplayId;
        internal readonly bool Deferred;

        internal ZoomRenameResult(string error, string displayId = null, bool deferred = false)
        {
            Error = error;
            DisplayId = displayId;
            Deferred = deferred;
        }

        internal static ZoomRenameResult WaitForVisibility()
        {
            return new ZoomRenameResult(Localize.Get("ShowPhoneParticipant"), deferred: true);
        }
    }

    internal static class ZoomParticipantRename
    {
        private const int DialogWaitMilliseconds = 3500;
        private const int NativeFieldWaitMilliseconds = 150;

        internal static ZoomRenameResult Apply(ZoomParticipant selected, Contact contact)
        {
            return Apply(selected, contact.Name, false, contact.Suffix);
        }

        internal static ZoomRenameResult ApplyOpenDialog(ZoomParticipant selected, Contact contact)
        {
            return Apply(selected, contact.Name, true, contact.Suffix);
        }

        internal static ZoomRenameResult ApplyResolved(ZoomParticipant selected, string name, ZoomPhoneNumber revealedNumber)
        {
            return Apply(selected, name, revealedNumber != null, revealedNumber: revealedNumber);
        }

        private static ScrollItemPattern ScrollItem(ZoomParticipant target)
        {
            object pattern;
            return target.Element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out pattern)
                ? (ScrollItemPattern)pattern : null;
        }

        internal static bool CanReachOffscreen(ZoomParticipant target)
        {
            return target.Element != null && (target.Viewport != null || ZoomAccessibility.Attempt(() => ScrollItem(target)) != null ||
                ZoomAccessibility.Attempt(() => ZoomRenameWindows.OffscreenOptions(target)) != null);
        }

        internal static ZoomPhoneNumber ReadOpenDialogNumber(ZoomParticipant selected)
        {
            return ZoomAccessibility.Attempt(() =>
            {
                ZoomParticipantScan scan = ZoomParticipantScan.Read();
                ZoomParticipant target = FindTarget(scan, selected, null);
                if (target == null)
                    return null;

                ZoomRenameDialog dialog = new ZoomRenameWindows(target).FindDialog();
                ValuePattern field = dialog == null ? null : GetField(dialog);
                ZoomPhoneNumber number = field == null ? null : ZoomPhoneNumber.FromRenameField(field.Current.Value, dialog.Edit.Current.Name);
                return number != null && number.IsComplete && MatchesUniqueDialogNumber(scan, target, number)
                    ? number : null;
            });
        }

        private static ZoomRenameResult Apply(ZoomParticipant selected, string name, bool useOpenDialog,
            string contactSuffix = null, ZoomPhoneNumber revealedNumber = null)
        {
            string step = Localize.Get("FindParticipantStep");
            ZoomListViewport viewport = null;
            try
            {
                return ApplyCore(selected, name, useOpenDialog, contactSuffix, revealedNumber, ref step, ref viewport);
            }
            catch (Exception error)
            {
                if (!ZoomAccessibility.IsUnavailable(error))
                    throw;
                return new ZoomRenameResult(Localize.Format("RenameControlUnavailable", step));
            }
            finally
            {
                if (viewport != null) ZoomAccessibility.Attempt(viewport.Restore);
            }
        }

        private static ZoomRenameResult ApplyCore(ZoomParticipant selected, string name, bool useOpenDialog,
            string contactSuffix, ZoomPhoneNumber revealedNumber, ref string step, ref ZoomListViewport viewport)
        {
            ZoomParticipantScan before = ZoomParticipantScan.Read();
            if (!before.AllowsRename)
                return new ZoomRenameResult(Localize.Get("RenamePartialList"));
            if (contactSuffix != null && !PhoneSuffix.AreCompatible(contactSuffix, selected.Suffix))
                return new ZoomRenameResult(Localize.Get("RenameTargetChanged"));
            ZoomParticipant target = FindTarget(before, selected, contactSuffix);
            if (target == null)
                return new ZoomRenameResult(Localize.Get("RenameTargetChanged"));

            if (!useOpenDialog && target.Viewport != null)
            {
                viewport = target.Viewport;
                if (!viewport.Reveal(target))
                    return ZoomRenameResult.WaitForVisibility();
                target.IsOffscreen = false;
            }
            else if (!useOpenDialog && target.IsOffscreen)
            {
                var scroll = ZoomAccessibility.Attempt(() => ScrollItem(target));
                if (scroll != null)
                {
                    scroll.ScrollIntoView();
                    before = ZoomParticipantScan.Read();
                    target = FindTarget(before, selected, contactSuffix);
                    if (target == null)
                        return new ZoomRenameResult(Localize.Get("RenameTargetChanged"));
                }
            }

            var scope = new ZoomRenameWindows(target);
            ZoomRenameDialog dialog;
            var openError = OpenRenameDialog(scope, useOpenDialog, contactSuffix, ref step, out dialog);
            if (openError != null)
                return openError;

            step = Localize.Get("CheckPrefilledNameStep");
            ValuePattern field = GetField(dialog);
            if (field == null || field.Current.IsReadOnly)
                return new ZoomRenameResult(Localize.Get("RenameFieldUnavailable"));
            Func<ZoomPhoneNumber, bool> matchesPhone = number =>
                MatchesUniqueDialogNumber(before, target, number, contactSuffix) &&
                (revealedNumber == null || number.Value == revealedNumber.Value);
            string label = dialog.Edit.Current.Name;
            if (!matchesPhone(ZoomPhoneNumber.FromRenameField(field.Current.Value, label)))
                return new ZoomRenameResult(Localize.Get("RenameDialogMismatch"));

            step = Localize.Get("EnterContactNameStep");
            var previousNames = before.DisplayIds(target.Meeting, name);
            string expectedLabel = ZoomPhoneNumber.EnteredNameLabel(label, name);
            Func<ZoomRenameDialog> check = () => ReadEnteredName(dialog.Refresh(), name, expectedLabel);
            ZoomRenameDialog filled = EnterName(dialog, field, name, expectedLabel, matchesPhone, check);
            if (filled == null)
                return new ZoomRenameResult(Localize.Get("NameNotEntered"));

            step = Localize.Get("ConfirmNameStep");
            if (!ZoomAccessibility.Attempt(() => ZoomAccessibility.Activate(filled.Save)))
            {
                ZoomRenameDialog retry = ZoomAccessibility.Attempt(check);
                if (retry != null && !ZoomAccessibility.Attempt(() => Click(retry.Save, retry.Window)))
                    return new ZoomRenameResult(Localize.Get("ConfirmButtonUnavailable"));
            }

            step = Localize.Get("VerifyNewNameStep");
            var confirmed = WaitFor(() =>
            {
                // A closing dialog temporarily changes the top-level window list and invalidates the panel cache.
                if (ZoomWindows.IsZoomRenameWindow(filled.Window))
                    return null;
                if (target.Viewport != null && !target.Viewport.Restore()) return null;
                ZoomParticipantScan after = ZoomParticipantScan.Read();
                var currentNames = after.DisplayIds(target.Meeting, name);
                return after.AllowsRename && !after.Participants.Any(target.IsSame) &&
                    currentNames.Count > previousNames.Count ? currentNames : null;
            });
            if (confirmed != null)
            {
                string targetId = target.Identity;
                var added = confirmed.Except(previousNames).ToList();
                string displayId = targetId != null && added.Contains(targetId) ? targetId : ZoomAccessibility.Unique(added);
                return new ZoomRenameResult(null, displayId);
            }
            return new ZoomRenameResult(Localize.Get("RenameNotConfirmed"));
        }

        private static ZoomRenameDialog EnterName(ZoomRenameDialog dialog, ValuePattern field, string name, string expectedLabel,
            Func<ZoomPhoneNumber, bool> matchesPhone, Func<ZoomRenameDialog> check)
        {
            bool valuePatternAccepted = ZoomAccessibility.Attempt(() =>
            {
                field.SetValue(name);
                return true;
            });

            // Some Zoom fields acknowledge SetValue but leave the original number in the Edit label.
            // Verify that number and focus again before typing. A slow SetValue may still finish.
            bool checkLabel = valuePatternAccepted && expectedLabel != null;
            ZoomRenameDialog filled;
            if (checkLabel)
            {
                var entered = WaitFor(() => ReadEnteredName(dialog, name, expectedLabel), NativeFieldWaitMilliseconds);
                filled = entered == null ? null : ZoomAccessibility.Attempt(check);
            }
            else
                filled = valuePatternAccepted ? WaitFor(check, DialogWaitMilliseconds) : ZoomAccessibility.Attempt(check);

            if (filled != null)
                return filled;

            bool typed = ZoomAccessibility.Attempt(() => TypeInRenameField(dialog, name, matchesPhone));
            return typed || checkLabel ? WaitFor(check, DialogWaitMilliseconds) : null;
        }

        private static ZoomRenameResult OpenRenameDialog(ZoomRenameWindows scope, bool useOpenDialog, string contactSuffix,
            ref string step, out ZoomRenameDialog dialog)
        {
            if (useOpenDialog)
            {
                step = Localize.Get("CheckOpenRenameDialogStep");
                dialog = scope.FindDialog();
                return dialog == null ? new ZoomRenameResult(Localize.Get("OpenRenameDialogHint")) : null;
            }

            dialog = null;
            step = Localize.Get("CheckExistingDialogsStep");
            if (scope.HasOpenRename())
                return new ZoomRenameResult(Localize.Get("CloseExistingZoomDialog"));

            step = Localize.Get("OpenParticipantOptionsStep");
            ZoomParticipant target = scope.Target;
            Func<ZoomActionControl> findMore = () =>
            {
                // A second full traversal during hover would move the button out from under the pointer.
                if (target.Viewport != null)
                    return target.Viewport.Reveal(target) ? ZoomRenameWindows.FindMore(target) : null;
                ZoomParticipant fresh = FindTarget(ZoomParticipantScan.Read(), target, contactSuffix);
                return fresh == null ? null : ZoomRenameWindows.FindMore(fresh);
            };
            ZoomActionControl more = null;
            InvokePattern offscreen = null;
            if (target.IsOffscreen)
            {
                offscreen = ZoomAccessibility.Attempt(() => ZoomRenameWindows.OffscreenOptions(target));
                if (offscreen == null)
                    return ZoomRenameResult.WaitForVisibility();
            }
            ZoomWindows.BringToFront(target.Meeting);
            if (offscreen == null)
            {
                more = ZoomAccessibility.Attempt(() => ZoomRenameWindows.FindMore(target, true));
                if (more == null)
                    more = ZoomAccessibility.Attempt(() => HoverRow(target)) ? WaitFor(findMore) : ZoomAccessibility.Attempt(findMore);
                if (more == null)
                    return new ZoomRenameResult(Localize.Get("ParticipantOptionsMissing"));
            }

            var beforeMenu = new HashSet<IntPtr>(scope.Handles());
            Func<IEnumerable<IntPtr>> opened = () => scope.Handles().Where(window => !beforeMenu.Contains(window));
            Func<IEnumerable<ZoomActionControl>> readMenu = () => scope.ReadParticipantMenu(opened());
            Func<ZoomActionControl> findRename = () => ZoomAccessibility.Unique(readMenu());
            ZoomActionControl rename;
            if (offscreen != null)
            {
                bool invoked = ZoomAccessibility.Attempt(() =>
                {
                    offscreen.Invoke();
                    return true;
                });
                rename = WaitFor(findRename, invoked ? 1200 : 300);
                if (rename == null && !opened().Any())
                    return ZoomRenameResult.WaitForVisibility();
            }
            else
                rename = OpenAndFind(more, findMore, findRename, () => opened().Any() || readMenu().Skip(1).Any());
            if (rename == null)
            {
                if (readMenu().Skip(1).Any())
                    return new ZoomRenameResult(Localize.Get("MultipleRenameCommands"));
                return new ZoomRenameResult(Localize.Get("RenameCommandNotAccessible"));
            }

            step = Localize.Get("OpenRenameDialogStep");
            IntPtr popup = FindZoomPopup(rename, target.Meeting);
            if (popup != IntPtr.Zero)
            {
                if (!ZoomAccessibility.Attempt(() => ClickZoomPopupRename(popup, target.Meeting)))
                    return new ZoomRenameResult(Localize.Get("UnsafeRenameClick"));
                dialog = WaitFor(scope.FindDialog, DialogWaitMilliseconds);
            }
            else
                dialog = OpenAndFind(rename, findRename, scope.FindDialog);

            if (dialog != null)
                return null;
            return new ZoomRenameResult(Localize.Get(scope.NativeDialogVisible ? "AmbiguousRenameDialog" : "MissingRenameDialog"));
        }

        private static ZoomRenameDialog ReadEnteredName(ZoomRenameDialog dialog, string name, string expectedLabel)
        {
            if (dialog == null)
                return null;

            ValuePattern field = GetField(dialog);
            if (field == null)
                return null;

            string value = field.Current.Value;
            bool entered = value == name || expectedLabel != null && string.IsNullOrWhiteSpace(value) &&
                string.Equals((dialog.Edit.Current.Name ?? "").Trim(), expectedLabel, StringComparison.Ordinal);
            return entered ? dialog : null;
        }

        private static ZoomParticipant FindTarget(ZoomParticipantScan scan, ZoomParticipant selected, string contactSuffix)
        {
            if (!scan.AllowsRename)
                return null;
            var match = ZoomAccessibility.Unique(FindCandidates(scan, selected, contactSuffix));
            return match != null && selected.IsSame(match) &&
                (selected.Identity == null || selected.Identity == match.Identity) ? match : null;
        }

        internal static IEnumerable<ZoomParticipant> FindCandidates(ZoomParticipantScan scan, ZoomParticipant selected, string contactSuffix)
        {
            if (contactSuffix == null)
                return scan.Participants.Where(row => row.Phone == selected.Phone);

            // Recheck the digits shared by the contact and the selected row in case another caller joined.
            string shared = contactSuffix.Length < selected.Suffix.Length ? contactSuffix : selected.Suffix;
            return scan.Participants.Where(row => PhoneSuffix.AreCompatible(shared, row.Suffix));
        }

        internal static bool MatchesUniqueDialogNumber(ZoomParticipantScan scan, ZoomParticipant target, ZoomPhoneNumber number,
            string contactSuffix = null)
        {
            if (!ZoomPhoneNumber.MatchesRenameField(target.Number, number, contactSuffix))
                return false;

            return !scan.Participants.Any(other => !ReferenceEquals(other, target) &&
                (ZoomPhoneNumber.MatchesRenameField(other.Number, number) ||
                 !number.IsComplete && ZoomPhoneNumber.MatchesRenameField(number, other.Number)));
        }

        private static ValuePattern GetField(ZoomRenameDialog dialog)
        {
            object pattern;
            return dialog.Edit.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ? (ValuePattern)pattern : null;
        }

        private static bool TypeInRenameField(ZoomRenameDialog original, string name, Func<ZoomPhoneNumber, bool> matchesPhone)
        {
            if (!ZoomWindows.IsZoomRenameWindow(original.Window) || !ZoomWindows.BringToFront(original.Window))
                return false;

            ZoomRenameDialog current = original.Refresh();
            if (current == null)
                return false;

            if (!IsFocused(current.Edit))
            {
                ZoomAccessibility.Attempt(() =>
                {
                    current.Edit.SetFocus();
                    return true;
                });
                if (!IsFocused(current.Edit) && !ClickWithinWindow(current.Edit, current.Window, current.Window))
                    return false;
                current = WaitFor(() =>
                {
                    ZoomRenameDialog fresh = original.Refresh();
                    return fresh != null && IsFocused(fresh.Edit) ? fresh : null;
                }, 550);
                if (current == null)
                    return false;
            }

            ValuePattern field = GetField(current);
            return field != null && !field.Current.IsReadOnly &&
                matchesPhone(ZoomPhoneNumber.FromRenameField(field.Current.Value, current.Edit.Current.Name)) &&
                IsFocused(current.Edit) &&
                ZoomWindows.ReplaceFocusedText(current.Window, name);
        }

        private static bool IsFocused(AutomationElement field)
        {
            return ZoomAccessibility.Attempt(() =>
            {
                if (field.Current.HasKeyboardFocus)
                    return true;
                AutomationElement focused = AutomationElement.FocusedElement;
                return focused != null && focused.Equals(field);
            });
        }

        private static bool HoverRow(ZoomParticipant target)
        {
            if (target.Element.Current.IsOffscreen)
                return false;
            Rect bounds = target.Element.Current.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                return false;
            return ZoomWindows.MovePointerTo(target.Meeting, new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
        }

        private static T OpenAndFind<T>(ZoomActionControl button, Func<ZoomActionControl> findButton, Func<T> findNext,
            Func<bool> alreadyOpen = null) where T : class
        {
            bool invoked = ZoomAccessibility.Attempt(() => ZoomAccessibility.Activate(button.Element));
            T next = WaitFor(findNext, invoked ? 1200 : 300);
            if (next != null || alreadyOpen != null && ZoomAccessibility.Attempt(alreadyOpen))
                return next;

            ZoomActionControl fresh = ZoomAccessibility.Attempt(findButton);
            if (fresh != null && ZoomAccessibility.Attempt(() => Click(fresh.Element, fresh.Window)))
                return WaitFor(findNext);
            return null;
        }

        private static IntPtr FindZoomPopup(ZoomActionControl command, IntPtr meeting)
        {
            if (command.Element.Cached.ControlType != ControlType.MenuItem)
                return IntPtr.Zero;
            if (ZoomWindows.IsZoomPopup(command.Window, meeting))
                return command.Window;

            Rect bounds = command.Element.Cached.BoundingRectangle;
            if (bounds.IsEmpty)
                return IntPtr.Zero;
            IntPtr hit = ZoomWindows.TopWindowAt(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
            return ZoomWindows.IsZoomPopup(hit, meeting) ? hit : IntPtr.Zero;
        }

        private static bool ClickZoomPopupRename(IntPtr popup, IntPtr meeting)
        {
            if (!ZoomWindows.IsZoomPopup(popup, meeting))
                return false;

            // Zoom exposes this item for reading, but Invoke disconnects its menu provider and dismisses the popup.
            var current = ZoomRenameWindows.FindPopupRename(popup);
            return current != null && current.Cached.ControlType == ControlType.MenuItem &&
                ClickWithinWindow(current, popup, meeting);
        }

        private static bool ClickWithinWindow(AutomationElement control, IntPtr window, IntPtr meeting)
        {
            Rect bounds = control.Cached.BoundingRectangle;
            if (!control.Cached.IsEnabled || bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                return false;

            var point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            return ZoomWindows.TopWindowAt(point) == window &&
                ZoomWindows.MovePointerToMenu(meeting, window, point) &&
                ZoomWindows.TopWindowAt(point) == window && ZoomWindows.ClickPointer();
        }

        private static bool Click(AutomationElement control, IntPtr window)
        {
            if (!ZoomWindows.BringToFront(window) || !control.Current.IsEnabled || control.Current.IsOffscreen)
                return false;
            Point point;
            if (!control.TryGetClickablePoint(out point))
            {
                Rect bounds = control.Cached.BoundingRectangle;
                if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
                    return false;
                point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            }
            if (!ZoomWindows.MovePointerTo(window, point))
                return false;

            for (AutomationElement hit = AutomationElement.FromPoint(point); hit != null; hit = TreeWalker.RawViewWalker.GetParent(hit))
            {
                if (hit.Equals(control))
                    return ZoomWindows.ClickPointer();
            }
            return false;
        }

        private static T WaitFor<T>(Func<T> read, int milliseconds = 1800) where T : class
        {
            var timer = Stopwatch.StartNew();
            int delay = 25;
            do
            {
                T value = ZoomAccessibility.Attempt(read);
                if (value != null)
                    return value;
                int remaining = milliseconds - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0)
                    break;
                Thread.Sleep(Math.Min(delay, remaining));
                delay = Math.Min(100, delay * 2);
            } while (timer.ElapsedMilliseconds < milliseconds);
            return null;
        }
    }
}
