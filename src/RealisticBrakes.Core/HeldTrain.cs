using System;
using System.Collections.Generic;

namespace RealisticBrakes.Core
{
    /// <summary>How the brake pipe is broken between two coupled cars.</summary>
    public enum PipeBreak
    {
        None,

        /// <summary>The hoses aren't joined.</summary>
        HoseOff,

        /// <summary>The hoses are joined, with a cock shut on one side or both.</summary>
        CockShut,
    }

    /// <summary>What can hold a train still, or keep its brakes from coming off, in the order the driver is told.</summary>
    public enum HoldCause
    {
        /// <summary>The brakes cut the engine's power (<see cref="TractionCut"/>).</summary>
        PowerCut,

        /// <summary>A cock is open with no hose on it: the pipe can't charge.</summary>
        OpenCock,

        /// <summary>A cock is open to a shut one, which lets the pipe's air out through its small hole faster than it charges.</summary>
        LeakingCock,

        /// <summary>A caboose's or brake van's valve stands open.</summary>
        CabooseValve,

        /// <summary>A brake valve working the train is applying it, or holding it applied.</summary>
        TrainBrake,

        /// <summary>The main reservoir is too low to charge the pipe.</summary>
        MainReservoir,

 NoVacuum,

        /// <summary>An engine's independent brake is on.</summary>
        Independent,

        /// <summary>A hand brake is on.</summary>
        HandBrake,

        /// <summary>Cars are braked behind a hose left off or a shut cock.</summary>
        BrokenPipe,

        /// <summary>Cars are braked, and no brake valve is cut in to release them.</summary>
        NoBrakeValve,

        /// <summary>A car cut out with its cylinder still full.</summary>
        CutOut,

        /// <summary>A tender or slug parted from the engine whose brake it copies, its cylinder still full.</summary>
        Parted,

        /// <summary>A car whose valve sticks applied (<see cref="CarFaults"/>).</summary>
        Sticking,

        /// <summary>A car charged higher than the pipe now stands: it stays braked with the brake valve in running.</summary>
        Overcharged,

        /// <summary>A retaining valve holds the cylinder through the release.</summary>
        Retainer,

        /// <summary>An engine's own cylinders hold the train brake's application until a handle is moved or it is bailed off.</summary>
        EngineHolding,

        /// <summary>The brakes are coming off: wait.</summary>
        Releasing,
    }

    /// <summary>One car of a coupled train, as <see cref="HeldTrain"/> looks at it.</summary>
    public struct HeldTrainCar
    {
        /// <summary>The car's number, as painted on it.</summary>
        public string Name;

        /// <summary>The car's brake, or null where the model doesn't run it.</summary>
        public CarBrake Brake;

        /// <summary>The line of cars whose pipes are joined to this one's, or null.</summary>
        public BrakeLine Line;

        /// <summary>The hand brake, 0 to 1.</summary>
        public double HandBrake;

 public bool OpenCock;

        /// <summary>Whether a cock at either end is open to the next car's shut one and the pipe leaks through that (European equipment).</summary>
        public bool LeakingCock;

        /// <summary>The caboose valve's opening, 0 to 1: from its handle, as a guest's model isn't told.</summary>
        public double CabooseValve;

        /// <summary>Whether this is a tender or slug that copies an engine's brake, parted from it with its cylinder full.</summary>
        public bool Parted;

        /// <summary>Whether the brakes hold this engine's power cut.</summary>
        public bool PowerCut;

        /// <summary>The pipe between this car and the next in the train.</summary>
        public PipeBreak ToNext;
    }

    /// <summary>One thing found holding the train, and the cars it is on.</summary>
    public sealed class HeldFinding
    {
        internal HeldFinding(HoldCause cause) => Cause = cause;

        public HoldCause Cause { get; }

        /// <summary>The cars it is on, as indexes into the train, nearest the player first.</summary>
        public List<int> Cars { get; } = new List<int>();

        /// <summary>What the driver is told: the cause, the cars, and what to do.</summary>
        public string Text { get; internal set; }
    }

 public static class HeldTrain
    {
        /// <summary>A car's or engine's cylinder presses its blocks from this, gauge Pa: where the game's braking factor leaves 0.</summary>
        public const double Braked = BrakeRigging.StockTakeUp;

        /// <summary>The most cars named in one finding; the rest are counted.</summary>
        public const int Named = 3;

        // A pipe within this of the brake valve's running pressure is charged, Pa.
        private const double Charged = 0.1 * Air.Bar;

        // An equalizing reservoir this far under running holds the train applied, Pa: the distributors' release threshold.
        private const double Reduced = 0.05 * Air.Bar;

        // The least the main reservoir must stand over running to charge the pipe, Pa.
        private const double Excess = 0.3 * Air.Bar;

        // A hand brake wound less than this doesn't count, as in the overlay.
        private const double Wound = 0.01;

        /// <summary>What holds <paramref name="train"/>, as seen from the car at <paramref name="player"/>, most direct first; empty if the brakes don't.</summary>
        public static List<HeldFinding> Find(IReadOnlyList<HeldTrainCar> train, int player)
        {
            var found = new SortedDictionary<HoldCause, HeldFinding>();
            for (var i = 0; i < train.Count; i++)
            {
                var car = train[i];
                if (car.PowerCut)
                    Add(found, HoldCause.PowerCut, i);
                if (car.HandBrake > Wound)
                    Add(found, HoldCause.HandBrake, i);
                if (car.Parted)
                    Add(found, HoldCause.Parted, i);
                if (car.CabooseValve > 0)
                    Add(found, HoldCause.CabooseValve, i);
                if (car.Brake == null)
                    continue;
                if (car.OpenCock)
                    Add(found, HoldCause.OpenCock, i);
                if (car.LeakingCock && Short(car))
                    Add(found, HoldCause.LeakingCock, i);
                var engine = car.Brake.Locomotive;
                if (engine?.DriverValve != null && engine.DriverValve.CutIn)
                {
                    if (Holding(engine.DriverValve, car.Brake.PipeSection))
                        Add(found, HoldCause.TrainBrake, i);
                    if (engine.MainReservoir.Pressure - Air.Atmosphere < engine.DriverValve.Spec.Running + Excess
                        && car.Brake.PipeSection.Pressure - Air.Atmosphere < engine.DriverValve.Spec.Running - Charged)
                        Add(found, HoldCause.MainReservoir, i);
                }
                var vacuum = car.Brake.VacuumEngine;
                if (vacuum != null && vacuum.CutIn)
                {
                    if (Holding(vacuum, car.Brake.PipeSection))
                        Add(found, HoldCause.TrainBrake, i);
                    if (!Drawing(vacuum) && car.Brake.PipeSection.Pressure > vacuum.Spec.OwnBrakeOffAt + Vacuum.Inch)
                        Add(found, HoldCause.NoVacuum, i);
                }
                if (IndependentOn(car.Brake))
                    Add(found, HoldCause.Independent, i);
                else if (Pressing(car.Brake))
                    Add(found, WhyBraked(car), i);
            }
            // A broken pipe matters only with cars braked beyond it; the car it is on is the one before the break.
            if (found.ContainsKey(HoldCause.NoBrakeValve))
                BlameBreaks(train, found);
            if (found.TryGetValue(HoldCause.Releasing, out var releasing))
            {
                releasing.Cars.RemoveAll(i => Vented(train, i));
                if (releasing.Cars.Count == 0)
                    found.Remove(HoldCause.Releasing);
            }
            var list = new List<HeldFinding>(found.Values);
            foreach (var finding in list)
            {
                NearestFirst(finding.Cars, player);
                finding.Text = Describe(finding, train, player);
            }
            return list;
        }

        // Whether a car waits on a pipe that is open to the air somewhere: time won't release it, shutting the opening will, and
        // that is already named (a hose off in game, job 7909: "Brakes still coming off ... Give them time").
        private static bool Vented(IReadOnlyList<HeldTrainCar> train, int car)
        {
            var brake = train[car].Brake;
            var line = StateOf(train[car].Line);
            var vacuum = brake.VacuumCylinder != null || brake.VacuumEngine != null;
            if (brake.CutOut == true || !line.Working
                || !(vacuum ? brake.PipeSection.Pressure > line.Running + Vacuum.Inch : Short(train[car])))
                return false;
            foreach (var other in train)
                if (other.Line == train[car].Line && (other.OpenCock || other.LeakingCock || other.CabooseValve > 0))
                    return true;
            return false;
        }

        // Whether the pipe at a car stands short of what its brake valve would run it at.
        private static bool Short(HeldTrainCar car)
        {
            var line = StateOf(car.Line);
            return line.Working && car.Brake.PipeSection.Pressure < line.Running - Charged;
        }

        /// <summary>What the driver is told when <see cref="Find"/> finds nothing.</summary>
        public static string Free(int cars) =>
            cars == 1 ? "The brakes are off" : $"The brakes are off on all {cars} cars";

        /// <summary>Orders <paramref name="cars"/> by how far they are from the car at <paramref name="player"/>.</summary>
        internal static void NearestFirst(List<int> cars, int player) => cars.Sort((a, b) =>
        {
            var nearer = Math.Abs(a - player).CompareTo(Math.Abs(b - player));
            return nearer != 0 ? nearer : a.CompareTo(b);
        });

        private static void Add(SortedDictionary<HoldCause, HeldFinding> found, HoldCause cause, int car)
        {
            if (!found.TryGetValue(cause, out var finding))
                found[cause] = finding = new HeldFinding(cause);
            // An engine whose valve holds the train is braked by it too: named once. The cars come in the train's order.
            if (finding.Cars.Count == 0 || finding.Cars[finding.Cars.Count - 1] != car)
                finding.Cars.Add(car);
        }

        // Whether an air brake valve holds its train applied: moving that way; lapped with a reduction made; or, where its lap
        // doesn't feed the pipe (the H-6's, the No. 394's III), lapped with the pipe low for whatever reason.
        private static bool Holding(DriverBrakeValve valve, Chamber pipe)
        {
            if (TrainCharge.Applying(valve))
                return true;
            if (valve.Position != DriverValvePosition.Lap && valve.Position != DriverValvePosition.LapWithoutFeed)
                return false;
            var feeds = valve.Position == DriverValvePosition.Lap && valve.Spec.MaintainsInLap;
            return valve.EqualizingReservoir.Pressure - Air.Atmosphere < valve.Spec.Running - Reduced
                || (!feeds && pipe.Pressure - Air.Atmosphere < valve.Spec.Running - Charged);
        }

        private static bool Holding(VacuumEngine engine, Chamber pipe)
        {
            switch (engine.Position)
            {
                case VacuumValvePosition.Release:
                case VacuumValvePosition.Running:
                    return false;
                case VacuumValvePosition.Service:
                    return engine.Target > engine.Spec.OwnBrakeOffAt + Vacuum.Inch;
                case VacuumValvePosition.Lap:
                    return pipe.Pressure > engine.Spec.OwnBrakeOffAt + Vacuum.Inch;
                default:
                    return true;
            }
        }

        private static bool Drawing(VacuumEngine engine) =>
            engine.Spec.SteamBrake
                ? engine.Supply > 0.05 && (engine.PumpOn || engine.Position == VacuumValvePosition.Release)
                : engine.PumpOn;

        private static bool IndependentOn(CarBrake car)
        {
            var engine = car.Locomotive;
            // An S-6 with its air on the way out through both handles in running is coming off, not on.
            if (engine != null)
                return engine.IndependentCylinder > Braked
                    && !(engine.Spec.ManualLapIndependent && engine.IndependentAt == IndependentPosition.Running && engine.ReleasePipeOpen);
            // Or another mod's independent on an ordinary car.
            return car.VacuumEngine != null ? car.VacuumEngine.Independent > 0.05 : car.Valve != null && car.Valve.IndependentCylinder > Braked;
        }

        /// <summary>Whether the car's brake presses its blocks.</summary>
        internal static bool Pressing(CarBrake car)
        {
            if (car.VacuumEngine != null)
                return car.VacuumEngine.BrakeShare > 0.05;
            if (car.VacuumCylinder != null)
                return car.VacuumCylinder.ForceShare > 0;
            return car.CylinderGauge > Braked;
        }

        // Why a car or engine is braked, its independent aside.
        private static HoldCause WhyBraked(HeldTrainCar car)
        {
            var brake = car.Brake;
            // An American car's cylinder empties by itself once the car is cut out.
            if (brake.CutOut == true)
                return brake.ControlValve != null ? HoldCause.Releasing : HoldCause.CutOut;
            var line = StateOf(car.Line);
            if (!line.Working)
                return HoldCause.NoBrakeValve;
            if (line.Applied)
                return HoldCause.TrainBrake;
            var engine = brake.Locomotive;
            if (engine != null && engine.Spec.HoldsAutomaticBrake && LetGoBy(engine) != null)
                return HoldCause.EngineHolding;
            // A distributor lets go as the pipe comes up to its control reservoir. One charged over where the pipe is going
            // never does. Read off the reservoirs, not Applied, which a multiplayer guest isn't told.
            var distributor = engine?.Distributor ?? brake.Distributor;
            if (distributor != null)
            {
                var over = distributor.ControlReservoir.Pressure - line.Target;
                return over <= distributor.ReleaseThreshold ? HoldCause.Releasing
                    : engine != null ? HoldCause.EngineHolding
                    : over > distributor.Spec.ReleaseThreshold ? HoldCause.Overcharged
                    // Bled, it is on its way out.
                    : distributor.Applied ? HoldCause.Sticking : HoldCause.Releasing;
            }
            var pipe = brake.PipeSection.Pressure;
            if (brake.VacuumEngine != null)
                return HoldCause.Releasing;
            if (brake.VacuumCylinder != null)
                return pipe <= line.Running + Vacuum.Inch
                    && pipe - brake.VacuumCylinder.Chamber.Pressure > brake.VacuumCylinder.Spec.PistonWeight
                    ? HoldCause.Overcharged : HoldCause.Releasing;
            var american = brake.ControlValve;
            // Bled: the cylinder is on its way out, past any retainer.
            if (american.CylinderReleaseOpen)
                return HoldCause.Releasing;
            if (american.Applied)
                return pipe < line.Running - Charged ? HoldCause.Releasing : american.Sticks ? HoldCause.Sticking : HoldCause.Overcharged;
            return american.Retainer == Retainer.HighPressure || american.Retainer == Retainer.LowPressure ? HoldCause.Retainer : HoldCause.Releasing;
        }

        // The handles that keep an E-T engine's own brake from going, to be put in running (Wood p. 137; ICS p. 146); null
        // with both there, when it's going.
        private static string LetGoBy(LocomotiveBrake engine)
        {
            var train = engine.DriverValve != null && engine.DriverValve.CutIn && engine.DriverValve.Position != DriverValvePosition.Running;
            var independent = engine.Spec.ManualLapIndependent && engine.IndependentAt != IndependentPosition.Running;
            return train && independent ? "the train brake and the independent" : train ? "the train brake" : independent ? "the independent" : null;
        }

        /// <summary>Whether a brake valve works <paramref name="line"/>.</summary>
        public static bool Worked(BrakeLine line) => StateOf(line).Working;

        /// <summary>What the brake valves cut in on one line of joined pipes do.</summary>
        internal struct LineState
        {
            /// <summary>Whether a brake valve works the line; the rest means nothing without one.</summary>
            public bool Working;

            /// <summary>Whether one of them holds it applied.</summary>
            public bool Applied;

            /// <summary>Whether one of them has a release position, which charges the pipe over running.</summary>
            public bool HasRelease;

            /// <summary>The pressure the pipe runs at, Pa absolute.</summary>
            public double Running;

            /// <summary>What the pipe is on its way to with the valve in running now, Pa absolute: over <see cref="Running"/> while an overcharge is let down.</summary>
            public double Target;
        }

        /// <summary>Reads the brake valves cut in on <paramref name="line"/>.</summary>
        internal static LineState StateOf(BrakeLine line)
        {
            var state = new LineState { Running = double.NaN, Target = double.NaN };
            for (var i = 0; line != null && i < line.Cars.Count; i++)
            {
                var valve = line.Cars[i].Locomotive?.DriverValve;
                if (valve != null && valve.CutIn)
                {
                    state.Applied |= Holding(valve, line.Cars[i].PipeSection);
                    // The H-6 has one; the 26-L doesn't.
                    state.HasRelease |= valve.Spec.FillingStroke || valve.Spec.EqualizingFollowsPipe;
                    state.Running = Air.Atmosphere + valve.Spec.Running;
                    // The equalizing reservoir too: a guest is sent it, not the overcharge.
                    state.Target = Math.Max(state.Running + valve.OverchargeLeft, valve.EqualizingReservoir.Pressure);
                    state.Working = true;
                }
                var vacuum = line.Cars[i].VacuumEngine;
                if (vacuum != null && vacuum.CutIn)
                {
                    state.Applied |= Holding(vacuum, line.Cars[i].PipeSection);
                    state.Running = state.Target = vacuum.Spec.ReliefSetting;
                    state.Working = true;
                }
            }
            return state;
        }

        // Cars braked with no brake valve of their own: where breaks part them from one, the breaks are what to mend.
        private static void BlameBreaks(IReadOnlyList<HeldTrainCar> train, SortedDictionary<HoldCause, HeldFinding> found)
        {
            var stranded = found[HoldCause.NoBrakeValve].Cars;
            var breaks = BreaksBehind(train, stranded, out var reached);
            foreach (var gap in breaks)
                Add(found, HoldCause.BrokenPipe, gap);
            stranded.RemoveAll(reached.Contains);
            if (stranded.Count == 0)
                found.Remove(HoldCause.NoBrakeValve);
        }

        /// <summary>
        /// The breaks in the pipe between <paramref name="cars"/> and the nearest working brake valve, each as the car before
        /// it, in the train's order; <paramref name="reached"/> are the cars parted from a valve by them. A car whose own
        /// pipe has a valve needs none, and one in a train without any is left out.
        /// </summary>
        internal static List<int> BreaksBehind(IReadOnlyList<HeldTrainCar> train, IEnumerable<int> cars, out HashSet<int> reached)
        {
            var breaks = new SortedSet<int>();
            reached = new HashSet<int>();
            foreach (var car in cars)
            {
                if (StateOf(train[car].Line).Working)
                    continue;
                List<int> nearest = null;
                foreach (var step in new[] { -1, 1 })
                {
                    var passed = new List<int>();
                    for (var at = car; at + step >= 0 && at + step < train.Count; at += step)
                    {
                        var gap = step > 0 ? at : at - 1;
                        if (train[gap].ToNext == PipeBreak.None)
                            continue;
                        passed.Add(gap);
                        if (!StateOf(train[at + step].Line).Working)
                            continue;
                        if (nearest == null || passed.Count < nearest.Count)
                            nearest = passed;
                        break;
                    }
                }
                if (nearest == null)
                    continue;
                reached.Add(car);
                breaks.UnionWith(nearest);
            }
            return new List<int>(breaks);
        }

        private static string Describe(HeldFinding finding, IReadOnlyList<HeldTrainCar> train, int player)
        {
            var cars = finding.Cars;
            var first = train[cars[0]];
            var names = Names(cars, train, player);
            var many = cars.Count > 1;
            switch (finding.Cause)
            {
                case HoldCause.PowerCut:
                    return $"Power cut by the brakes on {names}: close the throttle once the brake pipe has recharged";
                case HoldCause.OpenCock:
                    return $"Brake pipe open to the air at {names}: shut the cock";
                case HoldCause.CabooseValve:
                    return $"Brake valve open in {names}: close it";
                case HoldCause.TrainBrake:
                    return TrainBrake(finding, train, player);
                case HoldCause.MainReservoir:
                    return $"Main reservoir low on {names}, {PressureText.Of(first.Brake.Locomotive.MainReservoir.Pressure - Air.Atmosphere)}: give the compressor time";
                case HoldCause.NoVacuum:
                    return first.Brake.VacuumEngine.Spec.SteamBrake
                        ? $"No ejector working on {names}: it needs steam, and the small ejector on"
                        : $"Exhausters stopped on {names}: start the engine";
                case HoldCause.LeakingCock:
                    return $"Brake pipe leaking at {names}: a cock is open to a shut one. Open or shut both";
                case HoldCause.Independent:
                    return $"Independent brake on: {names}. {IndependentRemedy(first.Brake.Locomotive)}";
                case HoldCause.HandBrake:
                    return $"Hand brake{(many ? "s" : "")} on: {names}";
                case HoldCause.BrokenPipe:
                    return BreakText(train, cars[0], player)
                        + (many ? $", and {cars.Count - 1} more like it" : "") + ": the cars beyond can't release";
                case HoldCause.NoBrakeValve:
                    return $"Braked with no brake valve cut in to release {(many ? "them" : "it")}: {names}";
                case HoldCause.CutOut:
                    return $"Cut out with the brake still on: {names}. Pull the bleed handle";
                case HoldCause.Parted:
                    return $"Parted from {(many ? "their engines" : "its engine")} with the brake still on: {names}. Pull the bleed handle";
                case HoldCause.Sticking:
                    return $"Brake{(many ? "s" : "")} sticking on: {names}. Pull the bleed handle. To leave the car out, close its isolating cock and bleed it";
                case HoldCause.Overcharged:
                    return $"Charged higher than the brake pipe, and still braked: {names}. "
                        + (first.Brake.ControlValve != null && StateOf(first.Line).HasRelease ? "Release again briefly, or pull the bleed handle" : "Pull the bleed handle");
                case HoldCause.Retainer:
                    return $"Retainer{(many ? "s" : "")} set: {names}. Turn to EX to release";
                case HoldCause.EngineHolding:
                    return $"Engine brake held on from the train brake: {names}. Bail it off"
                        + (first.Brake.Locomotive.Spec.HoldsAutomaticBrake && LetGoBy(first.Brake.Locomotive) is string handles ? $", or put {handles} in running" : "");
                default:
                    return $"Brakes still coming off: {names}. Give {(many ? "them" : "it")} time";
            }
        }

        // What lets an independent go. The S-6's air leaves through the H-6 too, so both must be in running (Wood p. 137).
        private static string IndependentRemedy(LocomotiveBrake engine) =>
            engine == null || !engine.Spec.ManualLapIndependent ? "Release it"
                : LetGoBy(engine) is string handle ? $"Put {handle} in running" : "It goes once the train brake has released";

        // The train brake's finding lists the engines whose valves hold it and the cars they brake; the driver is told of the engines.
        private static string TrainBrake(HeldFinding finding, IReadOnlyList<HeldTrainCar> train, int player)
        {
            var engines = finding.Cars.FindAll(c =>
            {
                var valve = train[c].Brake.Locomotive?.DriverValve;
                var vacuum = train[c].Brake.VacuumEngine;
                return (valve != null && valve.CutIn && Holding(valve, train[c].Brake.PipeSection)) || (vacuum != null && vacuum.CutIn && Holding(vacuum, train[c].Brake.PipeSection));
            });
            return $"Train brake on, from {Names(engines.Count > 0 ? engines : finding.Cars, train, player)}: put it in release or running";
        }

        /// <summary>The first <see cref="Named"/> of <paramref name="cars"/> by number, and how many more.</summary>
        internal static string Names(List<int> cars, IReadOnlyList<HeldTrainCar> train, int player)
        {
            var text = train[cars[0]].Name + Away(cars[0], player);
            var shown = Math.Min(Named, cars.Count);
            for (var i = 1; i < shown; i++)
                text += (i == cars.Count - 1 ? " and " : ", ") + train[cars[i]].Name;
            return cars.Count > shown ? $"{text} and {cars.Count - shown} more" : text;
        }

        /// <summary>The broken pipe between the car at <paramref name="car"/> and the next, in words.</summary>
        internal static string BreakText(IReadOnlyList<HeldTrainCar> train, int car, int player) =>
            (train[car].ToNext == PipeBreak.HoseOff ? "Brake hose off" : "Brake pipe cock shut")
            + $" between {train[car].Name} and {train[car + 1].Name}{Away(player > car ? car + 1 : car, player)}";

        // How far to walk to the first car named.
        private static string Away(int car, int player)
        {
            var away = Math.Abs(car - player);
            return away == 0 ? "" : away == 1 ? " (next car)" : $" ({away} cars away)";
        }
    }
}
