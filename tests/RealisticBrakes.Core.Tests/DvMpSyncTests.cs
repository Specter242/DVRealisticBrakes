using RealisticBrakes.Core;
using Xunit;

namespace RealisticBrakes.Core.Tests
{
    /// <summary>The DvMp link's mirror numbering and the pacing of a car's kept air (<see cref="MirrorSamples"/>).</summary>
    public sealed class DvMpSyncTests
    {
        private static CarBrakeMirror Pipe(double gaugeBar, CarBrakeMirrorFlags flags = CarBrakeMirrorFlags.None) =>
            new CarBrakeMirror((float)Air.FromGaugeBar(gaugeBar), (float)Air.Atmosphere, (float)Air.FromGaugeBar(5.0), (float)Air.FromGaugeBar(5.0),
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, flags);

        [Fact]
        public void A_new_owner_numbers_on_from_the_newest_sample_heard()
        {
            Assert.Equal(1u, MirrorSamples.Next(0, false, 0, false));
            Assert.Equal(11u, MirrorSamples.Next(10, true, 7, true));
            Assert.Equal(11u, MirrorSamples.Next(7, true, 10, true));
            Assert.Equal(8u, MirrorSamples.Next(0, false, 7, true));
            // Across the wrap.
            Assert.Equal(3u, MirrorSamples.Next(2, true, uint.MaxValue, true));
        }

        [Fact]
        public void A_taking_over_game_continues_from_the_newer_of_the_stream_and_the_kept_air()
        {
            Assert.True(MirrorSamples.StreamIsNewer(12, true, 10, true));
            Assert.False(MirrorSamples.StreamIsNewer(10, true, 12, true));
            Assert.True(MirrorSamples.StreamIsNewer(10, true, 10, true));
            Assert.True(MirrorSamples.StreamIsNewer(10, true, 0, false));
            Assert.False(MirrorSamples.StreamIsNewer(0, false, 10, true));
        }

        [Fact]
        public void A_follower_drops_late_samples_but_starts_afresh_with_a_new_owner()
        {
            var order = new MirrorStreamOrder();
            Assert.True(order.Accept(70000, 1, 5));
            Assert.False(order.Accept(70000, 1, 5));
            Assert.False(order.Accept(70000, 1, 4));
            Assert.True(order.Accept(70000, 1, 6));
            // Another car's numbers are its own.
            Assert.True(order.Accept(70001, 1, 1));
            Assert.True(order.Accept(70000, 2, 3));
            Assert.True(order.TryGetLast(70000, out var last) && last == 3);
            order.Forget(70000);
            Assert.False(order.TryGetLast(70000, out _));
        }

        [Fact]
        public void The_kept_air_follows_drifting_pressures_at_most_every_two_seconds()
        {
            var pacer = new AirStatePacer();
            Assert.True(pacer.Due(Pipe(5.0), 0.0));
            // Charging steadily: kept again only after the drift interval, however much it moved.
            var kept = 0;
            for (var i = 1; i <= 50; i++)
            {
                var t = i * 0.1;
                if (pacer.Due(Pipe(5.0 - t * 0.5), t))
                    kept++;
            }
            Assert.Equal(2, kept);
        }

        [Fact]
        public void The_kept_air_is_taken_on_a_discrete_change_and_once_at_rest()
        {
            var pacer = new AirStatePacer();
            Assert.True(pacer.Due(Pipe(5.0), 0.0));
            Assert.False(pacer.Due(Pipe(5.0), 0.1));
            // A discrete change (an engine's main reservoir appearing in the flags) is kept at once.
            Assert.True(pacer.Due(Pipe(5.0, CarBrakeMirrorFlags.HasMainRes), 0.2));
            // A step to a new pressure that then stands: kept once it has stood a second, not before, and not again.
            Assert.False(pacer.Due(Pipe(4.0, CarBrakeMirrorFlags.HasMainRes), 0.3));
            Assert.False(pacer.Due(Pipe(4.0, CarBrakeMirrorFlags.HasMainRes), 0.9));
            Assert.True(pacer.Due(Pipe(4.0, CarBrakeMirrorFlags.HasMainRes), 1.3));
            Assert.False(pacer.Due(Pipe(4.0, CarBrakeMirrorFlags.HasMainRes), 5.0));
        }
    }
}
