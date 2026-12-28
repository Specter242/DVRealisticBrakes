using System.Collections.Generic;
using System.Runtime.CompilerServices;
using LocoSim.Implementations;
using RealisticBrakes.Core;
using UnityEngine;

namespace RealisticBrakes.Sim
{
 internal static class TractionCuts
    {
        private sealed class Engine
        {
            public TractionCut Cut;
            // The throttle port, and what else is held with it; null without a throttle.
            public ThrottleHold Hold;
            // Another mod writes the throttle port directly: left alone.
            public bool Foreign;
            // The equipment setting it was made under.
            public int Generation;
            // When the model last updated it, unscaled s.
            public float UpdatedAt;
        }

        // Bumped as the equipment setting changes, so each engine's style is read again.
        private static int generation;

        private static readonly ConditionalWeakTable<TrainCar, Engine> engines = new ConditionalWeakTable<TrainCar, Engine>();

        // The ports held at idle now, for the port's patch: each cut engine's throttle, and its combined handle's.
        private static readonly Dictionary<Port, Engine> heldPorts = new Dictionary<Port, Engine>();

        // Set while this writes a held port itself, so the patch lets it through.
        private static bool writing;

        /// <summary>Updates the cut of each engine in <paramref name="airs"/> after its set's tick.</summary>
        public static void Update(IReadOnlyList<CarAir> airs)
        {
            for (var i = 0; i < airs.Count; i++)
            {
                var air = airs[i];
                // Only where the engine is simulated: another game's driver works its throttle, and that game cuts it.
                if (air.Brake.Locomotive != null && Net.SimulatedHere(air.Car))
                    Update(air);
            }
        }

        private static void Update(CarAir air)
        {
            var car = air.Car;
            if (car == null)
                return;
            var engine = engines.GetValue(car, Make);
            if (engine.Generation != generation)
            {
                engines.Remove(car);
                engine = engines.GetValue(car, Make);
            }
            if (engine.Cut.Style == TractionCutStyle.None || engine.Hold == null || engine.Foreign)
                return;
            engine.UpdatedAt = Time.time;
            if (Main.Settings == null || !Main.Settings.TractionCut || !Main.Active)
            {
                if (engine.Cut.Cut)
                    Release(car, engine, notice: false);
                return;
            }
            // Something wrote the held port behind the patch: another mod drives this throttle, so the cut stands aside.
            if (engine.Cut.Cut && engine.Hold.Throttle.Value > TractionCut.ThrottleClosed)
            {
                engine.Foreign = true;
                Release(car, engine, notice: false);
                Main.Mod?.Logger.Log($"{car.ID}'s throttle is written by another mod, so its power isn't cut by the brakes");
                return;
            }
            var valve = air.Brake.Locomotive.DriverValve;
            var emergency = valve != null && valve.CutIn && valve.Position == DriverValvePosition.Emergency;
            var asked = engine.Cut.Cut ? engine.Hold.Asked : engine.Hold.Throttle.Value;
            if (!engine.Cut.Update(air.Brake.PipeSection.Pressure - Air.Atmosphere, emergency, asked))
                return;
            if (engine.Cut.Cut)
            {
                HoldAtIdle(car, engine, 0f);
                if (PlayerManager.Car == car)
                    Notice.ShowPower(engine.Cut.Style == TractionCutStyle.PcSwitch
                        ? "Power cut: the PC switch opened on an emergency. Close the throttle once the brake pipe has recharged"
                        : $"Power cut: the brake pipe is under {PressureText.Of(3.5 * Air.Bar)}. Close the throttle once it has recharged");
            }
            else
                Release(car, engine, notice: true);
        }

        private static void HoldAtIdle(TrainCar car, Engine engine, float asked)
        {
            car.OnDestroyCar -= Forget;
            car.OnDestroyCar += Forget;
            engine.Hold.Begin(asked);
            heldPorts[engine.Hold.Throttle] = engine;
            if (engine.Hold.Combined != null)
                heldPorts[engine.Hold.Combined] = engine;
            writing = true;
            try
            {
                engine.Hold.Throttle.ExternalValueUpdate(0f);
            }
            finally
            {
                writing = false;
            }
        }

        private static void Release(TrainCar car, Engine engine, bool notice)
        {
            LetGo(engine);
            if (notice && PlayerManager.Car == car)
                Notice.ShowPower("Power restored");
        }

        private static void LetGo(Engine engine)
        {
            engine.Cut.Clear();
            heldPorts.Remove(engine.Hold.Throttle);
            if (engine.Hold.Combined != null)
                heldPorts.Remove(engine.Hold.Combined);
        }

        internal static void Forget(TrainCar car)
        {
            if (engines.TryGetValue(car, out var engine) && engine.Hold != null && engine.Cut.Cut)
                LetGo(engine);
            engines.Remove(car);
        }

        private static Engine Make(TrainCar car)
        {
            var hold = FindThrottle(car);
            var style = hold == null || CarAir.IsSteam(car) ? TractionCutStyle.None
                : CarAir.IsAmericanEngine(car) ? TractionCutStyle.PcSwitch : TractionCutStyle.BrakePipe;
            return new Engine { Cut = new TractionCut(style), Hold = hold, Generation = generation };
        }

        // The engine's throttle port, the one its throttle control feeds, and the combined handle that drives it, if any.
        private static ThrottleHold FindThrottle(TrainCar car)
        {
            var sim = car.SimController;
            var control = sim != null && sim.controlsOverrider != null ? sim.controlsOverrider.Throttle : null;
            var flow = sim != null ? sim.SimulationFlow : null;
            if (control == null || flow == null || string.IsNullOrEmpty(control.portId))
                return null;
            return flow.TryGetPort(control.portId, out var port, true) ? ThrottleHold.For(flow, port) : null;
        }

        /// <summary>
        /// A value fed to <paramref name="port"/> from outside (the cab's lever,
        /// the keys, a multiple-unit cable, the remote): on a throttle the cut
        /// holds, it is kept as what the driver asks and the port stays at idle
        /// (<see cref="ThrottleHold.Take"/>).
        /// With the model or the setting off, every cut is let go.
        /// </summary>
        public static void Feed(Port port, ref float value)
        {
            if (writing || heldPorts.Count == 0 || !heldPorts.TryGetValue(port, out var engine))
                return;
            if (!Main.Active || Main.Settings == null || !Main.Settings.TractionCut)
            {
                ReleaseAll();
                return;
            }
            // The PC switch stays latched through pauses and hitches. ReleaseSet handles a handoff to stock.
            if (engine.Cut.Style != TractionCutStyle.PcSwitch && !engine.Cut.Holds(Time.time - engine.UpdatedAt))
            {
                LetGo(engine);
                return;
            }
            value = engine.Hold.Take(port, value);
        }

        /// <summary>
        /// Lets the cuts of <paramref name="set"/>'s engines go, as the set is
        /// left to the game's own brake (another mod's driver, the M62, a
        /// failure): the model no longer watches its pipe.
        /// </summary>
        public static void ReleaseSet(DV.Simulation.Brake.Brakeset set)
        {
            if (heldPorts.Count == 0 || set == null)
                return;
            foreach (var system in set.cars)
            {
                var car = system != null ? TrainCar.Resolve(system.gameObject) : null;
                if (car != null && engines.TryGetValue(car, out var engine) && engine.Cut.Cut)
                    Release(car, engine, notice: false);
            }
        }

        /// <summary>Lets every cut go and reads each engine's style again, as the equipment setting changes.</summary>
        public static void Reset()
        {
            ReleaseAll();
            generation++;
        }

        /// <summary>Lets every cut go, as the model or the setting is turned off.</summary>
        public static void ReleaseAll()
        {
            foreach (var engine in heldPorts.Values)
                engine.Cut.Clear();
            heldPorts.Clear();
        }

        /// <summary>Whether <paramref name="car"/>'s engine has a cut that can hold (<paramref name="cut"/>), and the throttle its driver asks for meanwhile.</summary>
        public static bool TryGetLatch(TrainCar car, out bool cut, out float asked)
        {
            cut = false;
            asked = 0f;
            if (car == null || !engines.TryGetValue(car, out var engine) || engine.Generation != generation)
                return false;
            cut = engine.Cut.Cut;
            asked = engine.Hold?.Asked ?? 0f;
            return true;
        }

        /// <summary>
        /// This game takes <paramref name="car"/>'s engine over from another (DvMp): its cut, latched there, holds the
        /// throttle at idle here, the driver having asked for <paramref name="asked"/>; one not latched there is let go.
        /// </summary>
        public static void TakeOver(TrainCar car, bool cut, float asked)
        {
            if (car == null || car.brakeSystem == null || !BrakeSets.TryGet(car.brakeSystem, out var air) || air.Brake.Locomotive == null)
                return;
            var engine = engines.GetValue(car, Make);
            if (engine.Generation != generation)
            {
                engines.Remove(car);
                engine = engines.GetValue(car, Make);
            }
            if (engine.Cut.Style == TractionCutStyle.None || engine.Hold == null || engine.Foreign)
                return;
            if (!cut || Main.Settings == null || !Main.Settings.TractionCut || !Main.Active)
            {
                if (engine.Cut.Cut)
                    Release(car, engine, notice: false);
                return;
            }
            engine.Cut.Restore(true);
            engine.UpdatedAt = Time.time;
            HoldAtIdle(car, engine, asked);
        }

 public static void HandOver(TrainCar car)
        {
            if (car != null && engines.TryGetValue(car, out var engine) && engine.Cut.Cut)
                Release(car, engine, notice: false);
        }

        /// <summary>Whether <paramref name="car"/>'s power is cut by its brakes now.</summary>
        public static bool IsCut(TrainCar car) => car != null && engines.TryGetValue(car, out var engine) && engine.Cut.Cut;
    }
}
