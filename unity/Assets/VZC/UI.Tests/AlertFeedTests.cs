// Port of the §8.6 alert accumulation contract from App.tsx mergeAlerts —
// dedupe by `tick:text` across rAF frames, cap the queue, keep order.

using System.Collections.Generic;
using NUnit.Framework;
using VZC.Sim;
using VZC.UI;

namespace VZC.UI.Tests
{
    public class AlertFeedTests
    {
        private static Alert A(int tick, string text)
        {
            return new Alert { Tick = tick, Text = text };
        }

        private static List<Alert> L(params Alert[] items)
        {
            return new List<Alert>(items);
        }

        [Test]
        public void Replays_of_the_same_step_are_deduped_by_tick_and_text()
        {
            var prev = L(A(10, "Fighter jet down"));
            var next = L(A(10, "Fighter jet down"));
            var merged = AlertFeed.Merge(prev, next);
            Assert.That(merged.Count, Is.EqualTo(1));
            Assert.That(merged[0].Tick, Is.EqualTo(10));
        }

        [Test]
        public void Same_text_at_a_different_tick_is_kept()
        {
            var prev = L(A(10, "Fighter jet down"));
            var next = L(A(20, "Fighter jet down"));
            var merged = AlertFeed.Merge(prev, next);
            Assert.That(merged.Count, Is.EqualTo(2));
        }

        [Test]
        public void New_alerts_keep_their_tick_order_after_the_previous_ones()
        {
            var prev = L(A(10, "Zone W captured"));
            var next = L(A(15, "Zone N captured"), A(12, "Drone squadron down"));
            var merged = AlertFeed.Merge(prev, next);
            Assert.That(merged.Count, Is.EqualTo(3));
            Assert.That(merged[1].Tick, Is.EqualTo(15));
            Assert.That(merged[2].Tick, Is.EqualTo(12));
        }

        [Test]
        public void The_queue_is_capped_at_five_most_recent()
        {
            var prev = new List<Alert>();
            for (var i = 0; i < 8; i++) prev = AlertFeed.Merge(prev, L(A(i, "t" + i)));
            Assert.That(prev.Count, Is.EqualTo(5));
            Assert.That(prev[0].Tick, Is.EqualTo(3)); // oldest surviving
            Assert.That(prev[4].Tick, Is.EqualTo(7));
        }

        [Test]
        public void Nothing_new_keeps_the_previous_feed_untouched()
        {
            var prev = L(A(10, "a"));
            var merged = AlertFeed.Merge(prev, new List<Alert>());
            Assert.That(merged.Count, Is.EqualTo(1));
        }
    }
}
