// §8.6 alert accumulation — the port of App.tsx mergeAlerts: engine-loop frames
// may replay the same sim step's events, so dedupe on `tick:text` and cap the
// feed. The UI displays the last three.

using System.Collections.Generic;
using VZC.Sim;

namespace VZC.UI
{
    public static class AlertFeed
    {
        public static List<Alert> Merge(List<Alert> prev, List<Alert> next)
        {
            if (next.Count == 0) return prev;
            var seen = new HashSet<string>();
            foreach (var a in prev) seen.Add(Key(a));
            var added = false;
            var merged = new List<Alert>(prev);
            foreach (var a in next)
            {
                if (!seen.Add(Key(a))) continue;
                merged.Add(a);
                added = true;
            }
            return added ? Cap(merged) : prev;
        }

        private static List<Alert> Cap(List<Alert> feed)
        {
            return feed.Count <= 5
                ? feed
                : feed.GetRange(feed.Count - 5, 5);
        }

        private static string Key(Alert a)
        {
            return a.Tick + ":" + a.Text;
        }
    }
}
