using System.Collections.Generic;
using RealisticBrakes.Controls;
using RealisticBrakes.Core;
using UnityEngine;

namespace RealisticBrakes.Sim
{
 internal sealed class HoseBursts : MonoBehaviour
    {
        private const float Look = 1f;

        // Slower than this no hose bursts, m/s: a stop or a shunt.
        private const float Moving = 2f;

        private readonly List<Coupler> joints = new List<Coupler>();
        private float lookedAt;

        private void Update()
        {
            var since = Time.time - lookedAt;
            if (since < Look)
                return;
            lookedAt = Time.time;
            if (!Main.Active || !Main.Settings.HoseBursts || Net.IsGuest)
                return;
            var car = PlayerManager.Car;
            var train = car != null ? car.trainset : null;
            var speed = train != null ? Mathf.Abs(car.GetForwardSpeed()) : 0f;
            if (speed < Moving || car.derailed || BrakeSets.AiDriven(train))
                return;
            joints.Clear();
            line = null;
            for (var i = 0; i + 1 < train.cars.Count; i++)
            {
                // On a pipe the model runs and a brake valve works: an emergency, and one the driver can mend.
                if (!OnAWorkingPipe(train.cars[i]))
                    continue;
                var coupler = HeldNotice.CouplerTo(train.cars[i], train.cars[i + 1]);
                // An engine's joint to its own tender has no hose to see, nor any to join again.
                if (coupler != null && coupler.visualCoupler != null && coupler.coupledTo.visualCoupler != null
                    && coupler.hoseAndCock != null && coupler.hoseAndCock.IsFullyConnected
                    && ReferenceEquals(coupler.hoseAndCock.connectedTo, coupler.coupledTo.hoseAndCock))
                    joints.Add(coupler);
            }
            // A stutter's long frame counts as one look.
            if (joints.Count == 0 || Random.value >= HoseBurst.Chance(joints.Count, speed * Mathf.Min(since, 2 * Look)))
                return;
            var burst = joints[Random.Range(0, joints.Count)];
            Main.Mod?.Logger.Log($"An air hose burst between {burst.train.ID} and {burst.coupledTo.train.ID}");
            burst.DisconnectAirHose(playAudio: true);
        }

        // The last line looked at, and whether a brake valve works it: a train's cars are mostly on one.
        private BrakeLine line;
        private bool working;

        private bool OnAWorkingPipe(TrainCar car)
        {
            if (car.brakeSystem == null || !BrakeSets.TryGet(car.brakeSystem, out var air) || !air.Handled || air.Line == null)
                return false;
            if (!ReferenceEquals(air.Line, line))
            {
                line = air.Line;
                working = HeldTrain.Worked(line);
            }
            return working;
        }
    }
}
