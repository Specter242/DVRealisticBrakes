using System;
using System.Reflection;
using System.Runtime.Serialization;
using DV.Simulation.Brake;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using RealisticBrakes.Controls;
using RealisticBrakes.Core;
using RealisticBrakes.Sim;

namespace RealisticBrakes.AdapterCheck
{
    internal static partial class Program
    {
        // Exercise the handoff to a new model, including the first steps after it starts running.
        private static void CheckContinuity()
        {
            var property = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var previous = property.GetValue(null);
            var stale = AccessTools.Field(typeof(BrakeSets), "stale");
            var wasStale = BrakeSets.Stale;
            var warn = Notice.WarnObserver;
            var show = Notice.ShowObserver;
            Notice.WarnObserver = Notice.ShowObserver = _ => { };
            try
            {
                var settings = new Settings();
                settings.AcceptLoaded();
                property.SetValue(null, settings);
                CheckPilotSave();
                CheckApplicationSave();
                CheckSavedLevers();
                CheckMirrorContinuity(state => state);
                settings.Equipment = Equipment.Russian;
                settings.AcceptLoaded();
                stale.SetValue(null, false);
                var host = Net.ModelSettings.From(settings);
                host.ChargingPressure = 6;
                Net.AdoptHostSettings(host, "test");
                Check(BrakeSets.Stale && settings.ChargingPressure == 6, "a pressure-only host change rebuilds Russian valves");
                stale.SetValue(null, false);
                Net.AdoptHostSettings(host, "test");
                Check(!BrakeSets.Stale, "the same pressure leaves the valves alone");
                Net.EndSession();
                Net.RestoreOwnSettings();
                Check(BrakeSets.Stale && settings.ChargingPressure == 5, "disconnect rebuilds valves at the player's pressure");
            }
            finally
            {
                Net.EndSession();
                Net.RestoreOwnSettings();
                property.SetValue(null, previous);
                stale.SetValue(null, wasStale);
                Notice.WarnObserver = warn;
                Notice.ShowObserver = show;
            }
        }

        private static JObject SaveJson(CarBrake brake) => JObject.Parse(SavedAir.Write(brake).ToString());

        private static void CheckPilotSave()
        {
            CarBrake Engine() => new CarBrake(15, null, locomotive: new LocomotiveBrake(null, new DriverBrakeValve()));
            foreach (var independent in new[] { 0.0, 1.0 })
            foreach (var reduction in new[] { 0.0, 0.8 })
            {
                if (independent == 0 && reduction == 0)
                    continue;
                var live = Engine();
                live.ChargeTo(Air.FromGaugeBar(5));
                var engine = live.Locomotive;
                engine.MainReservoir.Pressure = Air.FromGaugeBar(8);
                engine.DriverValve.CutIn = false;
                engine.Independent = independent;
                live.PipeSection.Pressure = Air.FromGaugeBar(5 - reduction);
                for (var i = 0; i < 5000; i++)
                    live.Step(0.002);
                var json = SaveJson(live);
                var loaded = Engine();
                var copy = loaded.Locomotive;
                loaded.PipeSection.Pressure = live.PipeSection.Pressure;
                copy.DriverValve.CutIn = false;
                copy.MainReservoir.Pressure = engine.MainReservoir.Pressure;
                copy.Cylinder.Pressure = engine.Cylinder.Pressure;
                copy.Distributor.Restore(engine.Distributor.ControlReservoir.Pressure, engine.Distributor.AuxiliaryReservoir.Pressure,
                    copy.Cylinder.Pressure, loaded.PipeSection.Pressure);
                SavedAir.Read(json, loaded);
                var matches = Math.Abs(copy.Distributor.Cylinder.Pressure - engine.Distributor.Cylinder.Pressure) < 1;
                engine.Independent = 0;
                for (var i = 0; i < 5000; i++)
                {
                    live.Step(0.002);
                    loaded.Step(0.002);
                    matches &= Math.Abs(loaded.Cylinder.Pressure - live.Cylinder.Pressure) < 10;
                }
                Check(matches, $"pilot and cylinder follow uninterrupted release after load (independent {independent}, reduction {reduction})");
                json.Remove("pilot");
                copy.Distributor.Cylinder.Pressure = 2e5;
                SavedAir.Read(json, loaded);
                Check(Math.Abs(copy.Distributor.Cylinder.Pressure - 2e5) < 1, "legacy save retains the stock pilot estimate");
            }
        }

        private static void CheckApplicationSave()
        {
            var live = new CarBrake(15, null, new AarControlValve());
            live.ChargeTo(Air.FromGaugeBar(5));
            void Hold(CarBrake car, double bar, int steps)
            {
                for (var i = 0; i < steps; i++)
                {
                    car.PipeSection.Pressure = Air.FromGaugeBar(bar);
                    car.Step(0.002);
                }
            }
            Hold(live, 4.85, 300);
            var loaded = new CarBrake(15, null, new AarControlValve());
            var valve = live.ControlValve;
            loaded.ControlValve.Restore(valve.AuxiliaryReservoir.Pressure, valve.EmergencyReservoir.Pressure,
                live.Cylinder.Pressure, live.PipeSection.Pressure);
            SavedAir.Read(SaveJson(live), loaded);
            Hold(live, 5, 30000);
            Hold(loaded, 5, 30000);
            Check(!valve.Applied && !loaded.ControlValve.Applied && loaded.Cylinder.GaugeBar < 0.01,
                "an American car saved early in service releases on recharge");
        }

        private static T FakeComponent<T>() where T : UnityEngine.Object
        {
            var instance = (T)FormatterServices.GetUninitializedObject(typeof(T));
            AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(instance, new IntPtr(1));
            return instance;
        }

        private static CarAir TestAir(CarBrake brake, TrainCar car = null)
        {
            if (car == null)
            {
                car = FakeComponent<TrainCar>();
                car.brakeSystem = FakeComponent<BrakeSystem>();
            }
            var air = (CarAir)Activator.CreateInstance(typeof(CarAir), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { car.brakeSystem, car, brake, 0, null }, null);
            if (brake.VacuumCylinder != null)
                AccessTools.PropertySetter(typeof(CarAir), nameof(CarAir.IsVacuum)).Invoke(air, new object[] { true });
            return air;
        }

        private static void CheckSavedLevers()
        {
            CarAir Build(TrainCar car, ICarValve valve)
            {
                var air = TestAir(new CarBrake(15, null, valve), car);
                SavedAir.Apply(air);
                Net.ApplyPending(air);
                return air;
            }
            var initial = TestAir(new CarBrake(15, null, new UicDistributor { Isolated = true, Mode = BrakingMode.Passenger }));
            var car = initial.Car;
            SavedAir.Hold(initial.System, SaveJson(initial.Brake));
            Build(car, new UicDistributor());
            var rebuilt = Build(car, new UicDistributor()).Brake.Distributor;
            Check(rebuilt.Isolated && rebuilt.Mode == BrakingMode.Passenger, "a rebuild keeps the saved cut-out and G/P settings");
            Net.RememberLever(car, CarLeverKind.IsolatingCock, 0);
            Check(!Build(car, new UicDistributor()).Brake.Distributor.Isolated, "later lever changes supersede saved settings");
            var american = TestAir(new CarBrake(15, null, new AarControlValve { Retainer = Retainer.HighPressure, Isolated = true }));
            SavedAir.Hold(american.System, SaveJson(american.Brake));
            Net.RememberLever(american.Car, CarLeverKind.IsolatingCock, 0);
            Build(american.Car, new AarControlValve());
            var ab = Build(american.Car, new AarControlValve()).Brake.ControlValve;
            Check(!ab.Isolated && ab.Retainer == Retainer.HighPressure, "a pending lever wins over a save and the saved retainer survives");
        }

        private static void CheckMirrorContinuity(Func<CarBrakeMirror, CarBrakeMirror> transmit)
        {
            var clock = BrakeSets.MirrorClock;
            double now = 0;
            BrakeSets.MirrorClock = () => now;
            try
            {
                var host = TestAir(new CarBrake(15, null, new AarControlValve()));
                var guest = TestAir(new CarBrake(15, null, new AarControlValve()));
                host.Brake.ChargeTo(Air.FromGaugeBar(5));
                guest.Brake.ChargeTo(Air.FromGaugeBar(5));
                var line = new BrakeLine(new[] { guest.Brake }, PipeGeometry.Uic());
                void Mirror()
                {
                    now += 0.1;
                    if (!guest.ApplyHostMirror(transmit(host.CaptureHostMirror())))
                        throw new InvalidOperationException("valid host mirror rejected");
                    BrakeSets.StepMirrored(new[] { guest }, 0.1f);
                }
                for (var i = 1; i <= 2500; i++)
                {
                    host.Brake.PipeSection.Pressure = Air.FromGaugeBar(5 - i * 0.002 * 0.3);
                    host.Brake.Step(0.002);
                    if (i % 50 == 0)
                        Mirror();
                }
                var ab = guest.Brake.ControlValve;
                var source = host.Brake.ControlValve;
                var tracked = ab.Applied && !source.Emergency && Math.Abs(ab.QuickActionChamber.Pressure - source.QuickActionChamber.Pressure) < 1;
                now += BrakeSets.MirrorStaleSeconds + 0.1;
                for (var i = 0; i < 50; i++)
                {
                    guest.BeforeStep(1);
                    line.Advance(0.02);
                    guest.AfterStep();
                }
                Check(tracked && !guest.HasHostMirror && !ab.Emergency && guest.Brake.PipeSection.GaugeBar > 3.4,
                    "losing a mirror during an American service application does not cause an emergency");
                host.Brake.PipeSection.Pressure = Air.Atmosphere;
                host.Brake.Step(0.002);
                Mirror();
                Check(source.Emergency && ab.Emergency && Math.Abs(ab.EmergencyReservoir.Pressure - source.EmergencyReservoir.Pressure) < 1,
                    "a real host emergency reaches the guest with the reservoir pressure");
                source.PullRelease();
                host.Brake.Step(0.002);
                Mirror();
                Check(ab.CylinderReleaseOpen && Math.Abs(ab.BledPipeMin - source.BledPipeMin) < 1,
                    "a bled American car keeps its release latch and minimum pipe pressure");
                host.Brake.ChargeTo(Air.FromGaugeBar(5));
                Mirror();
                Check(!ab.Applied && !ab.Emergency && !ab.CylinderReleaseOpen, "a host release clears the guest's latches");

                host = TestAir(new CarBrake(15, PipeGeometry.VacuumTrainPipe(), new VacuumCylinder()));
                guest = TestAir(new CarBrake(15, PipeGeometry.VacuumTrainPipe(), new VacuumCylinder()));
                guest.Brake.ChargeTo(Air.Atmosphere);
                host.Brake.ChargeTo(Vacuum.FromInches(21));
                foreach (var apply in new[] { false, true, false })
                {
                    if (apply)
                        host.Brake.VacuumCylinder.Restore(Vacuum.FromInches(18), Vacuum.FromInches(4));
                    else
                        host.Brake.ChargeTo(Vacuum.FromInches(21));
                    Mirror();
                    var v = guest.Brake.VacuumCylinder;
                    var original = host.Brake.VacuumCylinder;
                    Check(Math.Abs(Vacuum.ReadInches(guest.Brake, "BrakeCylinder") - Vacuum.ReadInches(host.Brake, "BrakeCylinder")) < 0.001
                        && Math.Abs(v.Underside.Pressure - original.Underside.Pressure) < 1
                        && Math.Abs(v.ForceShare - original.ForceShare) < 0.001 && v.Applied == apply,
                        $"vacuum mirror follows both sides of the piston and its force (applied {apply})");
                }
            }
            finally
            {
                BrakeSets.MirrorClock = clock;
            }
        }
    }
}
