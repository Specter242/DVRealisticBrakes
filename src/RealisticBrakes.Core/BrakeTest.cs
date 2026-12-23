using System;
using System.Collections.Generic;

namespace RealisticBrakes.Core
{
 public sealed class BrakeTest
    {
        /// <summary>Where the test stands.</summary>
        public enum Stage
        {
            /// <summary>Waiting for every car to charge, with its brake off.</summary>
            Charge,

            /// <summary>Waiting for every car's brake to go on.</summary>
            Apply,

            /// <summary>Waiting for every car's brake to come off.</summary>
            Release,

            Passed,
            Failed,

            /// <summary>Given up: the train moved or changed, or the driver stopped it.</summary>
            Stopped,
        }

        /// <summary>
        /// A stage fails once no car still to answer has moved toward it for this long, s: neither its pipe nor its cylinder,
        /// nor the quick-action chamber that keeps an American car's pipe open after an emergency. The slowest sound car, one
        /// with its retainer in SD, still loses some 0.6 bar in it.
        /// </summary>
        public const double Patience = 45;

        private const double Moving = 0.02 * Air.Bar;
        private const double VacuumMoving = 0.005 * Air.Bar;

        // A car is charged with what it brakes with this near the running pressure, Pa.
        private const double ChargedWithin = 0.3 * Air.Bar;

        private const double VacuumWithin = 2 * Vacuum.Inch;

        // How far a car's pipe comes back before its brake counts as released by it, not by its bleed handle, Pa.
        private const double Recovered = 0.1 * Air.Bar;

        // The least of a train's cars that must brake for it to move (49 CFR 232.103(e)).
        private const double Operative = 0.85;

        private sealed class Tested
        {
            public CarBrake Brake;

            /// <summary>Cut out as the test began: left out.</summary>
            public bool CutOut;

            /// <summary>How far it had to go when it last moved, Pa; NaN not yet looked at.</summary>
            public double Left = double.NaN;

            /// <summary>The furthest its pipe went in the application, Pa absolute.</summary>
            public double Deepest = double.NaN;

            /// <summary>Its release valve's pulls as the stage began.</summary>
            public int Pulls;

            /// <summary>Whether its release valve has been pulled in this stage.</summary>
            public bool Bled => Brake.Valve.Pulls != Pulls;
        }

        private readonly Tested[] cars;
        private double stalled;

        // Whether the driver has moved the handle to apply; and whether they let go before every car had braked.
        private bool begun;
        private bool early;

        /// <summary>Starts a test of <paramref name="train"/>.</summary>
        public BrakeTest(IReadOnlyList<HeldTrainCar> train)
        {
            cars = new Tested[train.Count];
            for (var i = 0; i < cars.Length; i++)
                cars[i] = new Tested { Brake = train[i].Brake, CutOut = train[i].Brake?.Valve != null && train[i].Brake.Valve.Isolated };
            At = Stage.Charge;
            Text = "";
        }

        public Stage At { get; private set; }

        /// <summary>What the driver is shown now.</summary>
        public string Text { get; private set; }

        /// <summary>Whether the test is over.</summary>
        public bool Done => At >= Stage.Passed;

        /// <summary>Gives the test up, for <paramref name="why"/>.</summary>
        public void Stop(string why)
        {
            At = Stage.Stopped;
            Text = $"Brake test stopped: {why}";
        }

        /// <summary>Watches <paramref name="train"/>, <paramref name="dt"/> s after the last look, from the car at <paramref name="player"/>.</summary>
        public void Watch(IReadOnlyList<HeldTrainCar> train, int player, double dt)
        {
            if (Done)
                return;
            var changed = Changed(train);
            if (changed != null)
            {
                Stop(changed);
                return;
            }
            var line = Working(train, player);
            if (!line.Working)
            {
                Stop("no brake valve is cut in on this train");
                return;
            }
            begun |= At == Stage.Apply && line.Applied;
            // Time runs only once the driver has moved the handle.
            var waiting = At == Stage.Apply ? !begun : line.Applied;
            var tested = 0;
            var ready = 0;
            var moved = false;
            var missing = new List<int>();
            for (var i = 0; i < train.Count; i++)
            {
                var car = cars[i];
                if (car.Brake?.Valve == null || car.CutOut)
                    continue;
                tested++;
                var done = Ready(car, line.Running, out var left);
                if (done)
                    ready++;
                else
                    missing.Add(i);
                var step = car.Brake.VacuumCylinder != null ? VacuumMoving : Moving;
                if (double.IsNaN(car.Left) || waiting || Math.Abs(left - car.Left) > step)
                {
                    moved |= !done;
                    car.Left = left;
                }
            }
            if (tested == 0)
            {
                Stop("no car here has a brake to test");
                return;
            }
            // Each step is the driver's: a car braked by the caboose valve, or let go by its bleed handle, hasn't answered.
            if (ready == tested && !waiting)
            {
                Next(train, player, tested);
                return;
            }
            if (At == Stage.Apply && begun && !line.Applied)
            {
                // Let go before every car had braked: the train charges and applies again.
                To(Stage.Charge);
                early = true;
                Text = Again + "charging";
                return;
            }
            stalled = waiting || moved ? 0 : stalled + dt;
            if (stalled >= Patience)
            {
                Fail(train, player, tested, missing);
                return;
            }
            var of = $"{ready} of {tested} {(tested == 1 ? "car" : "cars")}";
            switch (At)
            {
                case Stage.Charge:
                    Text = waiting
                        ? "Brake test: put the train brake in running to charge the train"
                        : early ? $"{Again}charging, {of} ready" : $"Brake test, charging: {of} ready";
                    break;
                case Stage.Apply:
                    Text = waiting ? AskToApply : $"Brake test, applying: {of} braked";
                    break;
                default:
                    Text = waiting ? AskToRelease(tested) : $"Brake test, releasing: {of} off";
                    break;
            }
        }

        private const string Again = "Brake test, released before every car had braked: ";
        private const string AskToApply = "Brake test: make a full service application";
        private static string AskToRelease(int tested) => $"Brake test: {All(tested)} braked. Now release";
        private static string All(int tested) => tested == 1 ? "the car" : $"all {tested} cars";

        // The line whose brake valve works the test: the player's own, or, from behind a shut cock, the nearest with one.
        private static HeldTrain.LineState Working(IReadOnlyList<HeldTrainCar> train, int player)
        {
            var line = HeldTrain.StateOf(train[player].Line);
            for (var away = 1; !line.Working && away < train.Count; away++)
            {
                if (player - away >= 0)
                    line = HeldTrain.StateOf(train[player - away].Line);
                if (!line.Working && player + away < train.Count)
                    line = HeldTrain.StateOf(train[player + away].Line);
            }
            return line;
        }

        // Why the test can't go on with this train, or null.
        private string Changed(IReadOnlyList<HeldTrainCar> train)
        {
            if (train.Count != cars.Length)
                return "the train changed";
            for (var i = 0; i < cars.Length; i++)
            {
                if (!ReferenceEquals(cars[i].Brake, train[i].Brake))
                    return "the train changed";
                if (cars[i].Brake?.Valve != null && cars[i].Brake.Valve.Isolated != cars[i].CutOut)
                    return $"{train[i].Name} was cut {(cars[i].CutOut ? "in" : "out")}";
            }
            return null;
        }

        // Whether a car has done what this stage asks, and how far it has to go, Pa.
        private bool Ready(Tested tested, double running, out double left)
        {
            var car = tested.Brake;
            var on = HeldTrain.Pressing(car);
            var cylinder = car.CylinderGauge;
            var pipe = car.PipeSection.Pressure;
            var vacuum = car.VacuumCylinder != null;
            // The pipe's way still to come back; an American car's stays open until its quick-action chamber has blown down.
            var back = Math.Max(0, vacuum ? pipe - running : running - pipe);
            if (car.ControlValve != null && car.ControlValve.Emergency)
                back += Math.Max(0, car.ControlValve.QuickActionChamber.Pressure - Air.Atmosphere);
            switch (At)
            {
                case Stage.Charge:
                    var shortBy = vacuum
                        ? car.VacuumCylinder.Chamber.Pressure - running - VacuumWithin
                        : running - ChargedWithin - TrainCharge.Supply(car);
                    left = Math.Max(0, shortBy) + (on ? cylinder : 0) + back;
                    return shortBy <= 0 && !on;
                case Stage.Apply:
                    left = Math.Max(0, HeldTrain.Braked - cylinder) + Math.Max(0, vacuum ? Air.Atmosphere - pipe : pipe - Air.Atmosphere);
                    return on;
                default:
                    if (double.IsNaN(tested.Deepest))
                        tested.Deepest = pipe;
                    tested.Deepest = vacuum ? Math.Max(tested.Deepest, pipe) : Math.Min(tested.Deepest, pipe);
                    left = (on ? cylinder : 0) + back;
                    // Let go by its bleed handle, it hasn't shown that it lets go by itself.
                    return !on && !tested.Bled && Math.Abs(pipe - tested.Deepest) > (vacuum ? Vacuum.Inch : Recovered);
            }
        }

        private void To(Stage stage)
        {
            At = stage;
            stalled = 0;
            begun = early = false;
            foreach (var car in cars)
            {
                car.Left = car.Deepest = double.NaN;
                car.Pulls = car.Brake?.Valve?.Pulls ?? 0;
            }
        }

        private void Next(IReadOnlyList<HeldTrainCar> train, int player, int tested)
        {
            To(At + 1);
            if (At == Stage.Apply)
                Text = AskToApply;
            else if (At == Stage.Release)
            {
                // From the pipe as it stands applied: a driver quick to release has it back up before the next look.
                foreach (var car in cars)
                    if (car.Brake != null)
                        car.Deepest = car.Brake.PipeSection.Pressure;
                Text = AskToRelease(tested);
            }
            else
            {
                Text = $"Brake test passed: {All(tested)} braked and released";
                var cutOut = Array.FindAll(cars, c => c.CutOut).Length;
                if (cutOut > 0)
                    Text += $". {cutOut} {(cutOut == 1 ? "car is cut out and wasn't" : "cars are cut out and weren't")} tested";
                foreach (var finding in HeldTrain.Find(train, player))
                    if (finding.Cause == HoldCause.HandBrake || finding.Cause == HoldCause.CutOut || finding.Cause == HoldCause.Parted)
                        Text += "\n" + finding.Text;
                if (tested < Operative * (tested + cutOut))
                    Text += "\nUnder 85 % of the cars brake: too few to leave with";
            }
        }

        private void Fail(IReadOnlyList<HeldTrainCar> train, int player, int tested, List<int> missing)
        {
            var stage = At;
            At = Stage.Failed;
            HeldTrain.NearestFirst(missing, player);
            var what = stage == Stage.Charge ? "didn't charge" : stage == Stage.Apply ? "didn't brake" : "didn't release";
            Text = $"Brake test failed: {missing.Count} of {tested} {(tested == 1 ? "car" : "cars")} {what}: {HeldTrain.Names(missing, train, player)}";
            // The pipe broken on the way to them is the likeliest reason; else what holds those cars, or keeps the pipe down.
            var breaks = HeldTrain.BreaksBehind(train, missing, out _);
            if (breaks.Count > 0)
            {
                HeldTrain.NearestFirst(breaks, player);
                Text += "\n" + HeldTrain.BreakText(train, breaks[0], player);
                return;
            }
            if (stage == Stage.Apply)
                return;
            if (stage == Stage.Release && missing.TrueForAll(i => cars[i].Bled))
            {
                Text += "\nLet go by the bleed handle, not the brake valve: test again";
                return;
            }
            foreach (var finding in HeldTrain.Find(train, player))
                if ((OfThePipe(finding.Cause) && OnTheirPipe(finding)) || (finding.Cause != HoldCause.HandBrake && finding.Cars.Exists(missing.Contains)))
                {
                    Text += "\n" + finding.Text;
                    return;
                }

            // Whether a finding is on the same pipe as a car that failed: another, behind a shut cock, has its own troubles.
            bool OnTheirPipe(HeldFinding finding) => finding.Cars.Count == 0
                || finding.Cars.Exists(c => missing.Exists(m => ReferenceEquals(train[c].Line, train[m].Line)));
        }

        // A cause that keeps the whole pipe from coming back, whichever car it is on.
        private static bool OfThePipe(HoldCause cause) =>
            cause == HoldCause.OpenCock || cause == HoldCause.LeakingCock || cause == HoldCause.CabooseValve
            || cause == HoldCause.TrainBrake || cause == HoldCause.MainReservoir || cause == HoldCause.NoVacuum;
    }
}
