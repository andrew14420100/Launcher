using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;

namespace GimzzyLauncher
{
    // Parts of a page that the window updates from outside (the game's state, the pointer): held only through the element
    // they belong to, so a page that has been left goes when nothing else needs it. WPF does not always raise Unloaded for
    // a page that is replaced, and a list that relies on it keeps every page ever shown (the soak found exactly that).
    sealed class WeakViews
    {
        readonly List<WeakReference<FrameworkElement>> owners = new List<WeakReference<FrameworkElement>>();
        readonly ConditionalWeakTable<FrameworkElement, List<Action>> actions = new ConditionalWeakTable<FrameworkElement, List<Action>>();

        public void Add(FrameworkElement owner, Action update)
        {
            var list = actions.GetOrCreateValue(owner);
            if (list.Count == 0) owners.Add(new WeakReference<FrameworkElement>(owner));
            list.Add(update);
        }

        // every live owner that is on screen; the gone ones are dropped from the list
        public void Run(Action<Exception> failed = null)
        {
            for (int i = owners.Count - 1; i >= 0; i--)
            {
                if (!owners[i].TryGetTarget(out var o)) { owners.RemoveAt(i); continue; }
                if (!o.IsLoaded || !actions.TryGetValue(o, out var list)) continue;
                foreach (var a in list.ToArray())
                    try { a(); } catch (Exception e) { failed?.Invoke(e); }
            }
        }

        public int Count { get { owners.RemoveAll(w => !w.TryGetTarget(out _)); return owners.Count; } }
    }
}
