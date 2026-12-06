using System;
using System.Collections.Generic;

namespace CETools.Civil3D
{
    internal static class PipeInvertProfileScope
    {
        // Display membership is authoritative. Reference alignment is only a
        // fallback for legacy parts with no available profile-view membership.
        internal static bool MatchesView<T>(ICollection<T> displayedViews, T view,
            bool referenceMatches)
        {
            return displayedViews != null && displayedViews.Count > 0
                ? displayedViews.Contains(view) : referenceMatches;
        }

        // Expand only explicitly selected structures, never the next structure
        // reached through a connected pipe (which would select a whole network).
        internal static HashSet<T> ResolvePipes<T>(IEnumerable<T> selected,
            Func<T, bool> isPipe, Func<T, IEnumerable<T>> connectedPipes)
        {
            var result = new HashSet<T>();
            foreach (T id in selected)
            {
                if (isPipe(id)) result.Add(id);
                else foreach (T pipeId in connectedPipes(id))
                    if (isPipe(pipeId)) result.Add(pipeId);
            }
            return result;
        }
    }
}
