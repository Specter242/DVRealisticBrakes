using System;
using System.Collections.Generic;
using RealisticBrakes.Core;
using Xunit;

namespace RealisticBrakes.Core.Tests
{
    public sealed class MultiplayerSyncTests
    {
        private static readonly Guid GuidA = new Guid("11111111-2222-4333-8444-555555555555");
        private static readonly Guid GuidB = new Guid("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

        [Fact]
        public void TheClosedCockBleedSurvivesTheMirror()
        {
            Assert.Equal(1, CarBrakeMirror.QuantizeVent(0.00178f));
            Assert.Equal(0, CarBrakeMirror.QuantizeVent(0));
            Assert.Equal(0, CarBrakeMirror.QuantizeVent(float.NaN));
            Assert.Equal(255, CarBrakeMirror.QuantizeVent(1));
        }

        [Fact]
        public void ValveChangesTriggerAnUpdateAndInvalidSamplesAreRejected()
        {
            CarBrakeMirror Sample(ValveMirror valve) => new CarBrakeMirror(5e5f, 1e5f, 5e5f, 5e5f, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                CarBrakeMirrorFlags.None, valve);
            const ValveMirrorFlags service = ValveMirrorFlags.American | ValveMirrorFlags.Applied;
            var steady = Sample(new ValveMirror(service, 5.2e5f, 6e5f, 6e5f));
            Assert.True(steady.IsValid());
            Assert.False(steady.DiffersFrom(steady));
            Assert.True(steady.DiffersFrom(Sample(new ValveMirror(service, 5.1e5f, 6e5f, 6e5f))));
            Assert.True(steady.DiffersFrom(Sample(new ValveMirror(service | ValveMirrorFlags.Emergency, 5.2e5f, 6e5f, 6e5f))));
            Assert.False(Sample(new ValveMirror(service, float.NaN, 6e5f)).IsValid());
            Assert.False(Sample(new ValveMirror(service, 5e5f, float.PositiveInfinity)).IsValid());
            Assert.False(Sample(new ValveMirror(ValveMirrorFlags.American | ValveMirrorFlags.Emergency)).IsValid());
            Assert.False(new ValveMirror(ValveMirrorFlags.Vacuum, strokeFraction: 1.1f).IsValid(true));
            Assert.False(new ValveMirror(ValveMirrorFlags.Vacuum, undersidePa: float.NaN).IsValid(true));
            Assert.False(new ValveMirror(ValveMirrorFlags.Vacuum | service).IsValid(true));
        }

        [Fact]
        public void VacuumGuestResumesWithThePistonBetweenStops()
        {
            var pipe = new Chamber(1, Air.Atmosphere);
            var car = new CarBrake(15, PipeGeometry.VacuumTrainPipe(), new VacuumCylinder());
            var host = car.VacuumCylinder!;
            host.ChargeTo(Vacuum.FromInches(21));
            for (var i = 0; i < 1000 && host.Travel < 0.25 * host.Spec.Stroke; i++)
                host.Step(pipe, 0.002);
            Assert.InRange(host.Travel / host.Spec.Stroke, 0.25, 0.99);
            var guest = new VacuumCylinder();
            var mirror = new CarBrakeMirror((float)pipe.Pressure, (float)host.Cylinder.Pressure, (float)host.Chamber.Pressure,
                (float)host.Chamber.Pressure, 0, 0, 0, 0, 0, 0, 0, 0, 0, CarBrakeMirrorFlags.IsVacuum, ValveMirror.Capture(car));
            Assert.True(mirror.IsValid());
            guest.MirrorState(mirror);
            Assert.Equal(host.Travel, guest.Travel, 6);
            var localPipe = new Chamber(1, pipe.Pressure);
            for (var i = 0; i < 500; i++)
            {
                guest.Step(localPipe, 0.002);
                host.Step(pipe, 0.002);
                Assert.InRange(Math.Abs(host.Underside.Pressure - guest.Underside.Pressure), 0, 1);
                Assert.InRange(Math.Abs(host.ForceShare - guest.ForceShare), 0, 0.001);
            }
        }

        [Fact]
        public void CarBrakeMirror_validates_bounds_and_finiteness()
        {
            var valid = new CarBrakeMirror(
                pipePa: (float)Air.FromAbsoluteBar(5.0),
                cylinderPa: (float)Air.FromAbsoluteBar(2.5),
                auxPa: (float)Air.FromAbsoluteBar(5.0),
                controlPa: (float)Air.FromAbsoluteBar(5.0),
                equalizingPa: (float)Air.FromAbsoluteBar(4.6),
                mainResPa: (float)Air.FromAbsoluteBar(8.5),
                steamBrakePa: 0f,
                pipeFlow: 12.5f,
                exhaustFlow: 4.2f,
                ejectorSupply: 0.75f,
                steamFlow: 0.14f,
                frontVentFlow: 128,
                rearVentFlow: 0,
                CarBrakeMirrorFlags.HasEqualizing | CarBrakeMirrorFlags.HasMainRes);
            Assert.True(valid.IsValid());

            var nanPipe = new CarBrakeMirror(float.NaN, 1e5f, 5e5f, 5e5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(nanPipe.IsValid());

            var infFlow = new CarBrakeMirror(5e5f, 1e5f, 5e5f, 5e5f, 0f, 0f, 0f, float.PositiveInfinity, 0f, 0f, 0f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(infFlow.IsValid());

            var overPressure = new CarBrakeMirror(CarBrakeMirror.MaxPressurePa + 1f, 1e5f, 5e5f, 5e5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(overPressure.IsValid());

            var badSupply = new CarBrakeMirror(5e5f, 1e5f, 5e5f, 5e5f, 0f, 0f, 0f, 0f, 0f, 1.1f, 0f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(badSupply.IsValid());

            var negSteam = new CarBrakeMirror(5e5f, 1e5f, 5e5f, 5e5f, 0f, 0f, 0f, 0f, 0f, 0.5f, -0.01f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(negSteam.IsValid());

            var steady = new CarBrakeMirror(500050f, 100000f, 500000f, 500000f, 0f, 0f, 0f, 0f, 0f, 0f, 0.100f, 0, 0, CarBrakeMirrorFlags.None);
            var baseState = new CarBrakeMirror(500000f, 100000f, 500000f, 500000f, 0f, 0f, 0f, 0f, 0f, 0f, 0.100f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.False(steady.DiffersFrom(baseState));
            var moved = new CarBrakeMirror(490000f, 100000f, 500000f, 500000f, 0f, 0f, 0f, 0f, 0f, 0f, 0.100f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.True(moved.DiffersFrom(baseState));
            var steamChanged = new CarBrakeMirror(500000f, 100000f, 500000f, 500000f, 0f, 0f, 0f, 0f, 0f, 0f, 0.120f, 0, 0, CarBrakeMirrorFlags.None);
            Assert.True(steamChanged.DiffersFrom(baseState));
        }

        [Fact]
        public void BrakeMirrorOrder_drops_out_of_order_wrong_guid_and_wraps_safely()
        {
            var order = new BrakeMirrorOrder();
            Assert.True(order.Accept(10, GuidA, GuidA, 100));
            Assert.False(order.Accept(10, GuidA, GuidA, 100));
            Assert.False(order.Accept(10, GuidA, GuidA, 99));
            Assert.True(order.Accept(10, GuidA, GuidA, 102));
            Assert.False(order.Accept(10, GuidA, GuidA, 101));

            // Reused NetId with a different car GUID: delayed packet from car A is rejected against car B.
            Assert.False(order.Accept(10, GuidB, GuidA, 105));
            Assert.True(order.Accept(10, GuidB, GuidB, 103));

            // Sequence wraparound across uint.MaxValue -> 0 -> 1.
            Assert.True(order.Accept(20, GuidA, GuidA, uint.MaxValue));
            Assert.True(order.Accept(20, GuidA, GuidA, 0));
            Assert.False(order.Accept(20, GuidA, GuidA, uint.MaxValue));
            Assert.True(order.Accept(20, GuidA, GuidA, 1));

            order.Clear();
            Assert.True(order.Accept(10, GuidA, GuidA, 1));
        }

        [Fact]
        public void PendingNetStateStore_retains_newest_per_control_replays_in_sequence_order_and_cleans_up()
        {
            var store = new PendingNetStateStore<string>();
            Assert.True(store.Record(42, kind: 1, sub: 2, holder: 0, sequence: 10, "cutout=1"));
            Assert.False(store.Record(42, kind: 1, sub: 2, holder: 0, sequence: 9, "cutout=0-stale"));
            Assert.True(store.Record(42, kind: 4, sub: 0, holder: 0, sequence: 7, "zone=Fill"));
            Assert.True(store.Record(42, kind: 1, sub: 2, holder: 0, sequence: 12, "cutout=0-newest"));
            Assert.True(store.RecordJoinClear(42, sequence: 8, new HashSet<byte> { 2 }, new HashSet<byte> { 3 }));
            Assert.Equal(1, store.PendingCarCount);

            Assert.True(store.TryTake(42, out var entries, out var joinClear));
            Assert.Equal(2, entries.Count);
            Assert.Equal(7u, entries[0].Sequence);
            Assert.Equal("zone=Fill", entries[0].Action);
            Assert.Equal(12u, entries[1].Sequence);
            Assert.Equal("cutout=0-newest", entries[1].Action);
            Assert.NotNull(joinClear);
            Assert.Equal(8u, joinClear.Value.Sequence);
            Assert.Contains((byte)2, joinClear.Value.BleedHolders);
            Assert.Contains((byte)3, joinClear.Value.AdjustHolders);
            Assert.Equal(0, store.PendingCarCount);

            // Despawn and session-end cleanup.
            store.Record(99, 1, 0, 0, 1, "lever");
            store.ForgetCar(99);
            Assert.False(store.TryTake(99, out _, out _));

            // DropOlder removes queued controls <= applied sequence and keeps strictly newer ones.
            store.Record(77, 1, 0, 0, 10, "old");
            store.Record(77, 1, 1, 0, 12, "newer");
            Assert.True(store.DropOlder(77, 1, 0, 0, 11));
            Assert.False(store.DropOlder(77, 1, 1, 0, 11));
            Assert.True(store.TryTake(77, out var afterDrop, out _));
            Assert.Single(afterDrop);
            Assert.Equal("newer", afterDrop[0].Action);

            store.Record(100, 1, 0, 0, 1, "lever");
            store.Clear();
            Assert.Equal(0, store.PendingCarCount);
        }

        [Fact]
        public void BailOrderTracker_drops_delayed_heartbeat_after_letgo_while_preserving_accumulated_amount()
        {
            const byte Full = 0, Graduated = 1, LetGo = 2, GraduatedNoHold = 3;
            var tracker = new BailOrderTracker();

            // Active hold: heartbeats and amounts both keep remote hold.
            Assert.Equal(BailDecision.ApplyWithHold, tracker.Classify(7, holder: 2, Graduated, value: 10, sequence: 100, Full, Graduated, LetGo, GraduatedNoHold));
            Assert.Equal(BailDecision.ApplyWithHold, tracker.Classify(7, holder: 2, Graduated, value: 0, sequence: 101, Full, Graduated, LetGo, GraduatedNoHold));

            // Player lets go at sequence 103.
            Assert.Equal(BailDecision.LetGo, tracker.Classify(7, holder: 2, LetGo, value: 0, sequence: 103, Full, Graduated, LetGo, GraduatedNoHold));

            // Delayed 0-unit heartbeat from sequence 102 lands AFTER let-go: MUST be dropped (no hold reinstated!).
            Assert.Equal(BailDecision.Drop, tracker.Classify(7, holder: 2, Graduated, value: 0, sequence: 102, Full, Graduated, LetGo, GraduatedNoHold));

            // Delayed non-zero bail packet from sequence 102 lands AFTER let-go: preserve amount WITHOUT reinstating hold!
            Assert.Equal(BailDecision.ApplyAmountOnly, tracker.Classify(7, holder: 2, Graduated, value: 5, sequence: 102, Full, Graduated, LetGo, GraduatedNoHold));

            // Host-relayed amount-only graduated bail preserves amount without reinstating hold even under a newer host sequence.
            Assert.Equal(BailDecision.ApplyAmountOnly, tracker.Classify(7, holder: 2, GraduatedNoHold, value: 5, sequence: 200, Full, Graduated, LetGo, GraduatedNoHold));
            Assert.Equal(BailDecision.Drop, tracker.Classify(7, holder: 2, GraduatedNoHold, value: 0, sequence: 201, Full, Graduated, LetGo, GraduatedNoHold));

            // Stale duplicate let-go is dropped.
            Assert.Equal(BailDecision.Drop, tracker.Classify(7, holder: 2, LetGo, value: 0, sequence: 103, Full, Graduated, LetGo, GraduatedNoHold));

            // Another holder on the same car is unaffected.
            Assert.Equal(BailDecision.ApplyWithHold, tracker.Classify(7, holder: 3, Graduated, value: 0, sequence: 50, Full, Graduated, LetGo, GraduatedNoHold));

            // A new hold from holder 2 at sequence 105 starts cleanly with hold again, and an older release (104) arriving late cannot cancel it!
            Assert.Equal(BailDecision.ApplyWithHold, tracker.Classify(7, holder: 2, Graduated, value: 8, sequence: 105, Full, Graduated, LetGo, GraduatedNoHold));
            Assert.Equal(BailDecision.Drop, tracker.Classify(7, holder: 2, LetGo, value: 0, sequence: 104, Full, Graduated, LetGo, GraduatedNoHold));
            Assert.Equal(BailDecision.LetGo, tracker.Classify(7, holder: 2, LetGo, value: 0, sequence: 106, Full, Graduated, LetGo, GraduatedNoHold));

            // ForgetHolder cleans up disconnected player state (both lastLetGo and lastHold) so a reused player ID starts fresh.
            tracker.ForgetHolder(2);
            Assert.Equal(BailDecision.ApplyWithHold, tracker.Classify(7, holder: 2, Graduated, value: 0, sequence: 1, Full, Graduated, LetGo, GraduatedNoHold));
            Assert.Equal(BailDecision.LetGo, tracker.Classify(7, holder: 2, LetGo, value: 0, sequence: 2, Full, Graduated, LetGo, GraduatedNoHold));
        }

        [Fact]
        public void VacuumEngine_MirrorState_updates_steam_brake_diesel_share_cutin_and_ejector_steam_flow()
        {
            var hostSteam = new VacuumEngine(VacuumEngineSpec.Steam());
            var pipe = new Chamber(0.015, Vacuum.FromInches(10));
            hostSteam.Position = VacuumValvePosition.Apply;
            hostSteam.Step(pipe, 0.05);
            Assert.True(hostSteam.SteamFlow > hostSteam.Spec.SmallEjectorSteam);

            var steam = new VacuumEngine(VacuumEngineSpec.Steam());
            steam.MirrorState(
                cylinderPa: hostSteam.Cylinder.Pressure,
                mainResPa: Air.FromAbsoluteBar(8.0),
                steamBrakePa: hostSteam.SteamBrakePressure,
                supply: hostSteam.Supply,
                pumpOn: hostSteam.PumpOn,
                largeOn: false,
                cutIn: true,
                steamFlow: hostSteam.SteamFlow);
            Assert.Equal(hostSteam.SteamBrakePressure, steam.SteamBrakePressure, 1);
            Assert.Equal(hostSteam.SteamFlow, steam.SteamFlow, 6);
            Assert.True(steam.PumpOn);
            Assert.True(steam.CutIn);

            steam.MirrorState(
                cylinderPa: Air.Atmosphere,
                mainResPa: Air.FromAbsoluteBar(8.0),
                steamBrakePa: 0,
                supply: 0.5,
                pumpOn: false,
                largeOn: false,
                cutIn: false,
                steamFlow: 0);
            Assert.Equal(0, steam.SteamBrakePressure, 1);
            Assert.False(steam.PumpOn);
            Assert.False(steam.CutIn);
            Assert.Equal(VacuumValvePosition.Running, steam.Position);
            Assert.Equal(0, steam.SteamFlow, 6);

            // Diesel engine derives BrakeShare from cylinder pressure, clears CutIn when cut out, and reports 0 SteamFlow.
            var diesel = new VacuumEngine(VacuumEngineSpec.Diesel());
            diesel.MirrorState(
                cylinderPa: Air.Atmosphere + 1.9 * Air.Bar,
                mainResPa: Air.FromAbsoluteBar(8.2),
                steamBrakePa: 0,
                supply: 1.0,
                pumpOn: true,
                largeOn: false,
                cutIn: false,
                steamFlow: 0.25);
            Assert.False(diesel.CutIn);
            Assert.Equal(0.5, diesel.BrakeShare, 3);
            Assert.Equal(0, diesel.SteamFlow, 6);
        }
    }
}
