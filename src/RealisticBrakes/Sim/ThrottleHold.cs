using System;
using System.Reflection;
using LocoSim.Implementations;
using UnityEngine;

namespace RealisticBrakes.Sim
{
 internal sealed class ThrottleHold
    {
        private const string ThrottleAboveNeutral = ".CONTROL_A_EXT_IN";
        private const string ThrottleBelowNeutral = ".CONTROL_B_EXT_IN";
        private const string Handle = ".COMBINED_EXT_IN";

        /// <summary>The engine's throttle port.</summary>
        public Port Throttle { get; }

        /// <summary>The port of the one handle for the throttle and the dynamic brake, or null.</summary>
        public Port Combined { get; }

        private readonly float neutral;
        // The handle's full-throttle end, 0 or 1; the dynamic brake is the other way from neutral.
        private readonly float open;

        /// <summary>The throttle the driver asks for while it is held at idle, 0 to 1.</summary>
        public float Asked { get; private set; }

        public ThrottleHold(Port throttle, Port combined = null, float neutral = 0f, bool throttleAbove = true)
        {
            Throttle = throttle;
            Combined = combined;
            this.neutral = neutral;
            open = throttleAbove ? 1f : 0f;
        }

        /// <summary>The hold for <paramref name="throttle"/>, with the combined handle <paramref name="flow"/> drives it from, where it has one.</summary>
        public static ThrottleHold For(SimulationFlow flow, Port throttle)
        {
            var above = throttle.id.EndsWith(ThrottleAboveNeutral, StringComparison.Ordinal);
            if (!above && !throttle.id.EndsWith(ThrottleBelowNeutral, StringComparison.Ordinal))
                return new ThrottleHold(throttle);
            var owner = throttle.id.Substring(0, throttle.id.Length - ThrottleAboveNeutral.Length);
            foreach (var component in flow.OrderedSimComps)
                if (component.id == owner)
                    return For(component, throttle, above);
            return new ThrottleHold(throttle);
        }

        /// <summary>As <see cref="For(SimulationFlow, Port)"/>, from the component the throttle port is on. Its neutral is read by name: the mod doesn't need the Custom Car Loader.</summary>
        internal static ThrottleHold For(SimComponent component, Port throttle, bool above)
        {
            if (component.GetType().GetField("NeutralValue", BindingFlags.Instance | BindingFlags.Public)?.GetValue(component) is float neutral)
                foreach (var port in component.GetAllPorts())
                    if (port.id == component.id + Handle)
                        return new ThrottleHold(throttle, port, neutral, above);
            return new ThrottleHold(throttle);
        }

        /// <summary>Starts a hold, restoring the previous driver’s request when a train changes hands.</summary>
        public void Begin(float asked = 0f) => Asked = Mathf.Clamp01(asked);

        /// <summary>
        /// What <paramref name="port"/>, one of the held ones, takes in place
        /// of <paramref name="value"/> fed to it from outside. A combined
        /// handle is kept from its throttle side and free on its brake side.
        /// </summary>
        public float Take(Port port, float value)
        {
            if (port == Combined)
            {
                Asked = Mathf.Clamp01((value - neutral) / (open - neutral));
                return Asked > 0f ? neutral : value;
            }
            Asked = value;
            // A control following the port feeds back what it holds. Changing that would set the port from inside its own
            // update, which can go round without end; if the port is open, another mod wrote it and the cut stands aside.
            return value == port.Value ? value : 0f;
        }
    }
}
