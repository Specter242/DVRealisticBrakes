using System;
using System.Collections.Generic;
using DV.CabControls;
using DV.CabControls.Spec;
using UnityEngine;

namespace RealisticBrakes.Controls
{
 internal sealed class AdjustButton : MonoBehaviour
    {
        /// <summary>What a control's object is named, in any case, to be this button.</summary>
        public const string Name = "Angleichen";

        private static readonly List<AdjustButton> loaded = new List<AdjustButton>();

        private TrainCar car;
        private ControlImplBase control;

        /// <summary>Whether an object named <paramref name="name"/> is an Angleichen button.</summary>
        internal static bool IsNamed(string name) => name != null && name.IndexOf(Name, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Takes the controls named for it under <paramref name="controls"/>, <paramref name="car"/>'s cab or outside controls.</summary>
        public static void Fit(TrainCar car, Transform controls)
        {
            if (car == null || controls == null)
                return;
            foreach (var spec in controls.GetComponentsInChildren<ControlSpec>(true))
            {
                if (!IsNamed(spec.name) || spec.GetComponent<AdjustButton>() != null)
                    continue;
                spec.gameObject.AddComponent<AdjustButton>().car = car;
                if (spec is Button button && !button.isToggle)
                    Main.Mod?.Logger.Warning($"{car.carLivery?.id}'s control \"{spec.name}\" can't be held: its button needs Is Toggle and Is Toggling Back on to work as Angleichen.");
            }
        }

        /// <summary>Whether a button of <paramref name="car"/>'s is on.</summary>
        public static bool On(TrainCar car)
        {
            foreach (var button in loaded)
                if (button.car == car && button.IsOn())
                    return true;
            return false;
        }

        // The control is made from its spec, perhaps after this is fitted.
        private bool IsOn()
        {
            if (control == null)
                control = GetComponent<ControlImplBase>();
            return control != null && control.Value >= 0.5f;
        }

        private void OnEnable() => loaded.Add(this);

        private void OnDisable() => loaded.Remove(this);
    }
}
