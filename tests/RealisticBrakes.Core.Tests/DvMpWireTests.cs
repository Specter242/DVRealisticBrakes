using System;
using System.Collections.Generic;
using System.IO;
using RealisticBrakes.Core;
using Xunit;

namespace RealisticBrakes.Core.Tests
{
    /// <summary>A car's mirror on the DvMp link's wire (<see cref="MirrorWire"/>): its valve's state, and batches under DvMp's 1000 bytes.</summary>
    public sealed class DvMpWireTests
    {
        private const double Dt = 0.002;

        private static CarBrakeMirror Mirror(ValveMirror valve, CarBrakeMirrorFlags flags = CarBrakeMirrorFlags.HasEqualizing) =>
            new CarBrakeMirror(4.9e5f, 2.1e5f, 5.8e5f, 6e5f, 4.6e5f, 9e5f, 0f, 1.5f, 0.25f, 0.5f, 0f, 255, 3, flags, valve);

        private static readonly ValveMirror American = new ValveMirror(
            ValveMirrorFlags.American | ValveMirrorFlags.Applied | ValveMirrorFlags.QuickDone, 5.4e5f, 6.0e5f, 5.9e5f, 4.4e5f);

        private static readonly ValveMirror Vacuum = new ValveMirror(ValveMirrorFlags.Vacuum | ValveMirrorFlags.Pulling,
            undersidePa: 3.1e4f, strokeFraction: 0.42f);

        private static byte[] Bytes(in CarBrakeMirror state)
        {
            using (var stream = new MemoryStream())
            {
                using (var w = new BinaryWriter(stream))
                    MirrorWire.Write(w, state);
                return stream.ToArray();
            }
        }

        private static bool Read(byte[] bytes, out CarBrakeMirror state)
        {
            using (var r = new BinaryReader(new MemoryStream(bytes)))
            {
                var ok = MirrorWire.TryRead(r, out state);
                return ok && r.BaseStream.Position == bytes.Length;
            }
        }

        private static void AssertSame(in CarBrakeMirror expected, in CarBrakeMirror actual)
        {
            Assert.False(actual.DiffersFrom(expected));
            Assert.Equal(expected.Flags, actual.Flags);
            Assert.Equal(expected.FrontVentFlow, actual.FrontVentFlow);
            Assert.Equal(expected.RearVentFlow, actual.RearVentFlow);
            var e = expected.Valve;
            var a = actual.Valve;
            Assert.Equal(e.Flags, a.Flags);
            Assert.Equal(e.QuickActionPa, a.QuickActionPa);
            Assert.Equal(e.EmergencyReservoirPa, a.EmergencyReservoirPa);
            Assert.Equal(e.AppliedFromPa, a.AppliedFromPa);
            Assert.Equal(e.BledPipeMinPa, a.BledPipeMinPa);
            Assert.Equal(e.UndersidePa, a.UndersidePa);
            Assert.Equal(e.StrokeFraction, a.StrokeFraction);
        }

        [Fact]
        public void A_European_car_round_trips_with_only_its_valve_flags_byte()
        {
            var state = Mirror(default);
            var bytes = Bytes(state);
            Assert.Equal(MirrorWire.MinEntryBytes - 8, bytes.Length);
            Assert.Equal(MirrorWire.MinEntryBytes, MirrorWire.EntryBytes(state));
            Assert.True(Read(bytes, out var back));
            AssertSame(state, back);
        }

        [Fact]
        public void An_American_valve_round_trips_with_its_latches_and_chambers()
        {
            var state = Mirror(American);
            Assert.True(state.IsValid());
            var bytes = Bytes(state);
            Assert.Equal(MirrorWire.MaxEntryBytes - 8, bytes.Length);
            Assert.True(Read(bytes, out var back));
            AssertSame(state, back);
            Assert.True(back.IsValid());
        }

        [Fact]
        public void A_vacuum_piston_round_trips_with_its_underside_and_stroke()
        {
            var state = Mirror(Vacuum, CarBrakeMirrorFlags.IsVacuum);
            Assert.True(state.IsValid());
            var bytes = Bytes(state);
            Assert.Equal(MirrorWire.BaseEntryBytes - 8 + 1 + 8, bytes.Length);
            Assert.True(Read(bytes, out var back));
            AssertSame(state, back);
            Assert.True(back.IsValid());
        }

        [Fact]
        public void Malformed_valve_flags_and_short_entries_are_refused()
        {
            var bytes = Bytes(Mirror(American));
            var flagsAt = MirrorWire.BaseEntryBytes - 8;

            var both = (byte[])bytes.Clone();
            both[flagsAt] = (byte)(ValveMirrorFlags.American | ValveMirrorFlags.Vacuum);
            Assert.False(Read(both, out _));

            // A latch without the valve it belongs to.
            var orphan = Bytes(Mirror(default));
            orphan[flagsAt] = (byte)ValveMirrorFlags.Applied;
            Assert.False(Read(orphan, out _));

            // Cut short inside the valve's pressures.
            Assert.Throws<EndOfStreamException>(() => Read(bytes.AsSpan(0, bytes.Length - 3).ToArray(), out _));

            // Read whole but out of bounds: the receiver's check refuses it.
            var nan = Mirror(new ValveMirror(American.Flags, float.NaN, 6e5f, 5.9e5f, 4.4e5f));
            Assert.True(Read(Bytes(nan), out var back));
            Assert.False(back.IsValid());
        }

        [Fact]
        public void A_batch_stays_under_DvMps_1000_bytes_whatever_its_valves()
        {
            var plain = new List<CarBrakeMirror>();
            var american = new List<CarBrakeMirror>();
            var mixed = new List<CarBrakeMirror>();
            for (var i = 0; i < 60; i++)
            {
                plain.Add(Mirror(default));
                american.Add(Mirror(American));
                mixed.Add(i % 3 == 0 ? Mirror(American) : i % 3 == 1 ? Mirror(Vacuum, CarBrakeMirrorFlags.IsVacuum) : Mirror(default));
            }
            foreach (var list in new[] { plain, american, mixed })
            {
                var sent = 0;
                for (var start = 0; start < list.Count;)
                {
                    var count = MirrorWire.CountThatFits(list, start, s => s);
                    Assert.InRange(count, 1, MirrorWire.MaxEntries);
                    var bytes = MirrorWire.HeaderBytes;
                    for (var i = start; i < start + count; i++)
                        bytes += MirrorWire.EntryBytes(list[i]);
                    Assert.InRange(bytes, 0, MirrorWire.MessageLimit);
                    Assert.True(bytes < 1000);
                    // Full: the next entry, if any, would not have fit.
                    if (start + count < list.Count && count < MirrorWire.MaxEntries)
                        Assert.True(bytes + MirrorWire.EntryBytes(list[start + count]) > MirrorWire.MessageLimit);
                    sent += count;
                    start += count;
                }
                Assert.Equal(list.Count, sent);
            }
            Assert.Equal(17, MirrorWire.MaxEntries);
            Assert.Equal(17, MirrorWire.CountThatFits(plain, 0, s => s));
            Assert.Equal(13, MirrorWire.CountThatFits(american, 0, s => s));
            Assert.Equal(0, MirrorWire.CountThatFits(plain, plain.Count, s => s));
        }

        [Fact]
        public void A_valve_that_latches_without_its_pressures_moving_is_sent_and_kept_at_once()
        {
            var released = Mirror(new ValveMirror(ValveMirrorFlags.American, 5.4e5f, 6.0e5f));
            var latched = Mirror(new ValveMirror(ValveMirrorFlags.American | ValveMirrorFlags.Applied, 5.4e5f, 6.0e5f, 5.9e5f));
            Assert.True(latched.DiffersFrom(released));

            var pacer = new AirStatePacer();
            Assert.True(pacer.Due(released, 0.0));
            Assert.False(pacer.Due(released, 0.1));
            // The same pressures, a moment later, but the valve has applied: kept now, not after the drift interval.
            Assert.True(pacer.Due(latched, 0.2));

            var piston = Mirror(new ValveMirror(ValveMirrorFlags.Vacuum, undersidePa: 3.1e4f, strokeFraction: 0.4f), CarBrakeMirrorFlags.IsVacuum);
            var pulled = Mirror(Vacuum, CarBrakeMirrorFlags.IsVacuum);
            var vacuumPacer = new AirStatePacer();
            Assert.True(vacuumPacer.Due(piston, 0.0));
            Assert.True(vacuumPacer.Due(pulled, 0.1));
        }

        [Fact]
        public void An_American_car_taken_over_after_a_gap_continues_from_the_streamed_valve()
        {
            var owner = new AarControlValve();
            var pipe = new Chamber(1000, Air.FromGaugeBar(5));
            owner.ChargeTo(pipe.Pressure);
            for (var t = 0.0; t < 6; t += Dt)
            {
                pipe.Pressure = Air.FromGaugeBar(Math.Max(4.4, 5 - 0.3 * t));
                owner.Step(pipe, Dt);
            }
            Assert.True(owner.Applied);
            var car = new CarBrake(14, PipeGeometry.Uic(), owner);

            var sent = new CarBrakeMirror((float)pipe.Pressure, (float)owner.Cylinder.Pressure, (float)owner.AuxiliaryReservoir.Pressure,
                (float)owner.AuxiliaryReservoir.Pressure, 0, 0, 0, 0, 0, 0, 0, 0, 0, CarBrakeMirrorFlags.None, ValveMirror.Capture(car));
            Assert.True(sent.IsValid());
            Assert.True(Read(Bytes(sent), out var streamed));

            Assert.True(MirrorSamples.StreamIsNewer(41, true, 37, true));
            var next = new AarControlValve();
            next.ChargeTo(Air.FromGaugeBar(5));
            next.MirrorState(streamed);
            Assert.True(next.Applied);
            Assert.Equal(owner.Emergency, next.Emergency);
            Assert.Equal(owner.QuickServiceDone, next.QuickServiceDone);
            Assert.Equal(owner.Cylinder.Pressure, next.Cylinder.Pressure, 0);
            Assert.Equal(owner.QuickActionChamber.Pressure, next.QuickActionChamber.Pressure, 0);
            Assert.Equal(owner.EmergencyReservoir.Pressure, next.EmergencyReservoir.Pressure, 0);

            // Both hold the application as the pipe stays lapped, and both release when it recharges.
            var ownerPipe = new Chamber(1000, pipe.Pressure);
            var nextPipe = new Chamber(1000, pipe.Pressure);
            for (var t = 0.0; t < 2; t += Dt)
            {
                owner.Step(ownerPipe, Dt);
                next.Step(nextPipe, Dt);
            }
            Assert.True(next.Applied);
            Assert.InRange(Math.Abs(owner.Cylinder.GaugeBar - next.Cylinder.GaugeBar), 0, 0.02);
            for (var t = 0.0; t < 30; t += Dt)
            {
                ownerPipe.Pressure = nextPipe.Pressure = Air.FromGaugeBar(5);
                owner.Step(ownerPipe, Dt);
                next.Step(nextPipe, Dt);
            }
            Assert.False(next.Applied);
            Assert.Equal(owner.Applied, next.Applied);
        }

        [Fact]
        public void Pressures_without_a_valve_take_it_from_the_saved_state()
        {
            var state = Mirror(default);
            var withValve = state.WithValve(American);
            Assert.Equal(American.Flags, withValve.Valve.Flags);
            Assert.Equal(American.QuickActionPa, withValve.Valve.QuickActionPa);
            Assert.Equal(state.PipePa, withValve.PipePa);
            Assert.Equal(state.CylinderPa, withValve.CylinderPa);
            Assert.Equal(state.Flags, withValve.Flags);
            Assert.False(withValve.DiffersFrom(state.WithValve(American)));
        }
    }
}
