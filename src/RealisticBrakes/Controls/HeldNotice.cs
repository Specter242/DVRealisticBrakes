using System.Collections.Generic;
using System.Text;
using DV.Simulation.Brake;
using DV.Simulation.Controllers;
using RealisticBrakes.Core;
using RealisticBrakes.Sim;
using UnityEngine;

namespace RealisticBrakes.Controls
{
 internal sealed class HeldNotice : MonoBehaviour
    {
        // As many findings as fit under the crosshair at once.
        private const int MostLines = 5;
        private const float Shown = 12f;

        // Told unasked: the throttle this far open at a stand for this long, and not again for a while.
        private const float ThrottleOpen = 0.2f;
        private const float Neutral = 0.05f;
        private const float Standing = 0.05f;
        private const float Patience = 10f;
        private const float RepeatAfter = 120f;

        private readonly List<HeldTrainCar> cars = new List<HeldTrainCar>();
        private float pulling;
        private float toldAt = float.NegativeInfinity;

        private void Update()
        {
            var car = Main.Active ? PlayerManager.Car : null;
            var key = Main.Settings?.HeldKey;
            if (key != null && key.keyCode != KeyCode.None && key.Down())
            {
                pulling = 0f;
                if (car == null)
                    Notice.Answer(Main.Active ? "Stand on the train to check its brakes" : "Realistic Brakes isn't running", 4f);
                else
                    Notice.Answer(Report(car), Shown);
                return;
            }
            if (car == null || !Pulling(car))
            {
                pulling = 0f;
                return;
            }
            pulling += Time.deltaTime;
            if (pulling < Patience || Time.time - toldAt < RepeatAfter)
                return;
            pulling = 0f;
            foreach (var finding in Find(car))
            {
                if (Expected(finding, car))
                    continue;
                toldAt = Time.time;
                Notice.Show(finding.Text, Shown);
                return;
            }
        }

        // What a driver starting a train knows of, and isn't told unasked: a power cut, which has a notice of its own as it
        // happens; a release still under way; and the independent on the engine they're on, which holds a train on a grade
        // while the power comes up.
        private bool Expected(HeldFinding finding, TrainCar car)
        {
            switch (finding.Cause)
            {
                case HoldCause.PowerCut:
                case HoldCause.Releasing:
                    return true;
                case HoldCause.Independent:
                    return finding.Cars.Count == 1 && cars[finding.Cars[0]].Name == car.ID;
                default:
                    return false;
            }
        }

        // Whether the driver has the throttle open and the reverser off neutral at a stand.
        private static bool Pulling(TrainCar car)
        {
            var controls = car.SimController != null ? car.SimController.controlsOverrider : null;
            var throttle = controls != null ? controls.Throttle : null;
            var reverser = controls != null ? controls.Reverser : null;
            if (reverser != null && Mathf.Abs(reverser.Value - ReverserControl.NEUTRAL_VALUE) < Neutral)
                return false;
            return throttle != null && throttle.Value > ThrottleOpen && Mathf.Abs(car.GetForwardSpeed()) < Standing;
        }

        private string Report(TrainCar car)
        {
            var findings = Find(car);
            if (findings.Count == 0)
                return HeldTrain.Free(cars.Count);
            var text = new StringBuilder();
            for (var i = 0; i < findings.Count && i < MostLines; i++)
                text.Append(i > 0 ? "\n" : "").Append(findings[i].Text);
            return text.ToString();
        }

        private List<HeldFinding> Find(TrainCar car)
        {
            Read(car, cars, out var player);
            return HeldTrain.Find(cars, player);
        }

        /// <summary>Reads the whole coupled train <paramref name="car"/> is in, past any shut cock, in its order.</summary>
        internal static void Read(TrainCar car, List<HeldTrainCar> into, out int player)
        {
            into.Clear();
            player = 0;
            var train = car.trainset != null ? car.trainset.cars : null;
            var count = train != null ? train.Count : 1;
            for (var i = 0; i < count; i++)
            {
                var at = train != null ? train[i] : car;
                if (at == car)
                    player = i;
                into.Add(Read(at, i + 1 < count ? train[i + 1] : null));
            }
        }

        private static HeldTrainCar Read(TrainCar car, TrainCar next)
        {
            var read = new HeldTrainCar { Name = car.ID };
            var system = car.brakeSystem;
            if (system == null)
                return read;
            read.HandBrake = system.hasHandbrake ? system.handbrakePosition : 0;
            if (BrakeSets.TryGet(system, out var air))
            {
                read.Brake = air.Brake;
                if (system.brakeset != null && BrakeSets.TryGetLine(system.brakeset, out var line))
                    read.Line = line;
                read.Parted = air.CopiesItsEngine && !Follows(system) && air.GaugeBar(BrakePart.BrakeCylinder) * Air.Bar > HeldTrain.Braked;
            }
            read.PowerCut = TractionCuts.IsCut(car);
            read.CabooseValve = CabooseValve.TravelOf(car);
            read.OpenCock = Open(system.Front) || Open(system.Rear);
            read.LeakingCock = BrakeSets.VentsThroughClosedCock(system.Front) || BrakeSets.VentsThroughClosedCock(system.Rear);
            read.ToNext = Between(car, next);
            return read;
        }

        // Whether a tender or slug is joined to the engine whose cylinders the game copies into its own (BrakeSystem.Simulate).
        private static bool Follows(BrakeSystem system)
        {
            switch (system.brakeCylinderPressureCalculation)
            {
                case BrakeSystem.BrakeCylinderPressureCalculation.CopyFront:
                    return system.Front.IsFullyConnected;
                case BrakeSystem.BrakeCylinderPressureCalculation.CopyRear:
                    return system.Rear.IsFullyConnected;
                case BrakeSystem.BrakeCylinderPressureCalculation.CopyMax:
                    return system.Front.IsFullyConnected || system.Rear.IsFullyConnected;
                default:
                    return true;
            }
        }

        private static bool Open(HoseAndCock hose)
        {
            return BrakeSets.Vents(hose);
        }

        /// <summary>The coupler by which <paramref name="car"/> is coupled to <paramref name="next"/>, or null.</summary>
        internal static Coupler CouplerTo(TrainCar car, TrainCar next) =>
            next == null ? null
                : Joins(car.frontCoupler, next) ? car.frontCoupler
                : Joins(car.rearCoupler, next) ? car.rearCoupler : null;

        private static PipeBreak Between(TrainCar car, TrainCar next)
        {
            var coupler = CouplerTo(car, next);
            return coupler == null ? PipeBreak.None : Between(coupler.hoseAndCock, coupler.coupledTo.hoseAndCock);
        }

        private static bool Joins(Coupler coupler, TrainCar next) =>
            coupler != null && coupler.coupledTo != null && coupler.coupledTo.train == next;

        /// <summary>How the pipe stands between two coupled ends.</summary>
        internal static PipeBreak Between(HoseAndCock near, HoseAndCock far)
        {
            if (near == null || far == null)
                return PipeBreak.None;
            if (!ReferenceEquals(near.connectedTo, far))
                return PipeBreak.HoseOff;
            return near.cockOpen && far.cockOpen ? PipeBreak.None : PipeBreak.CockShut;
        }
    }
}
