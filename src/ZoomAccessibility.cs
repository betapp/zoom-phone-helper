using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace ZoomHelper
{
    internal static class ZoomAccessibility
    {
        internal static AutomationElement Snapshot(IntPtr handle)
        {
            return Snapshot(AutomationElement.FromHandle(handle));
        }

        internal static AutomationElement Snapshot(AutomationElement root)
        {
            return Snapshot(root, TreeScope.Subtree);
        }

        internal static AutomationElement WithChildren(AutomationElement root)
        {
            return Snapshot(root, TreeScope.Element | TreeScope.Children);
        }

        private static AutomationElement Snapshot(AutomationElement root, TreeScope scope)
        {
            var cache = new CacheRequest { TreeScope = scope, TreeFilter = Automation.RawViewCondition };
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.IsEnabledProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.RuntimeIdProperty);
            cache.Add(AutomationElement.IsValuePatternAvailableProperty);
            return root.GetUpdatedCache(cache);
        }

        internal static IEnumerable<AutomationElement> Children(AutomationElement node)
        {
            return node.CachedChildren.Cast<AutomationElement>();
        }

        internal static IEnumerable<AutomationElement> Elements(AutomationElement node)
        {
            yield return node;
            foreach (AutomationElement child in Children(node))
            {
                foreach (AutomationElement descendant in Elements(child))
                    yield return descendant;
            }
        }

        internal static string Name(AutomationElement node)
        {
            return (node.Cached.Name ?? "").Trim();
        }

        internal static string Identity(AutomationElement node)
        {
            return Identity(node.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) as int[]);
        }

        internal static string Identity(int[] id)
        {
            return id == null || id.Length == 0 ? null : string.Join("-", id);
        }

        internal static T Attempt<T>(Func<T> read)
        {
            try { return read(); }
            catch (Exception error)
            {
                if (!IsUnavailable(error))
                    throw;
                return default(T);
            }
        }

        internal static T Unique<T>(IEnumerable<T> values) where T : class
        {
            using (var items = values.GetEnumerator())
            {
                if (!items.MoveNext())
                    return null;
                T first = items.Current;
                return items.MoveNext() ? null : first;
            }
        }

        internal static bool Activate(AutomationElement node)
        {
            object pattern;
            if (!node.Current.IsEnabled || node.Current.IsOffscreen)
                return false;
            if (node.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                ((InvokePattern)pattern).Invoke();
            else if (node.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern) &&
                ((ExpandCollapsePattern)pattern).Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                ((ExpandCollapsePattern)pattern).Expand();
            else
                return false;
            return true;
        }

        internal static bool IsUnavailable(Exception error)
        {
            return error is ElementNotAvailableException || error is ElementNotEnabledException ||
                error is InvalidOperationException || error is COMException || error is TimeoutException || error is UnauthorizedAccessException ||
                error is ArgumentException;
        }
    }
}
