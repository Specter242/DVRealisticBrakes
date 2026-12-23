using System.Collections.Generic;
using RealisticBrakes.Core;
using UnityEngine;

namespace RealisticBrakes.Controls
{
 internal sealed class BrakeTestKey : MonoBehaviour
    {
        private const float Look = 0.5f;
        private const float ResultShown = 15f;
        private const float Standing = 0.3f;

        private readonly List<HeldTrainCar> cars = new List<HeldTrainCar>();
        private BrakeTest test;
        private TrainCar from;
        private float lookedAt;

        private void Update()
        {
            var key = Main.Settings?.TestKey;
            if (key != null && key.keyCode != KeyCode.None && key.Down())
                Press();
            if (test == null || Time.time - lookedAt < Look)
                return;
            var since = Time.time - lookedAt;
            lookedAt = Time.time;
            if (!Main.Active || from == null)
            {
                test = null;
                return;
            }
            if (Mathf.Abs(from.GetForwardSpeed()) > Standing)
                test.Stop("the train moved");
            else
            {
                HeldNotice.Read(from, cars, out var player);
                test.Watch(cars, player, since);
            }
            if (test.Done)
            {
                Notice.Answer(test.Text, ResultShown);
                test = null;
            }
            else
                Notice.Progress(test.Text, 3 * Look);
        }

        private void Press()
        {
            if (test != null)
            {
                test.Stop("by the driver");
                Notice.Answer(test.Text, 4f);
                test = null;
                return;
            }
            var car = Main.Active ? PlayerManager.Car : null;
            if (car == null)
            {
                Notice.Answer(Main.Active ? "Stand on the train to test its brakes" : "Realistic Brakes isn't running", 4f);
                return;
            }
            from = car;
            HeldNotice.Read(car, cars, out _);
            test = new BrakeTest(cars);
            // Looked at once this frame.
            lookedAt = Time.time - Look;
        }
    }
}
