using System;
using LocoSim.Definitions;
using LocoSim.Implementations;
using RealisticBrakes.Sim;

namespace RealisticBrakes.AdapterCheck
{
    internal static partial class Program
    {
        // The power cut on an engine whose one wheel works the throttle and the dynamic brake, as the CATS HX895's does
        // (tracker #241): the cab's wheel turned while the cut holds must settle, with no power, and leave the dynamic
        // brake free. Built of the game's own ports; the Custom Car Loader's CombinedControl and the game's
        // InteractablePortFeeder and ControlImplBase are stood in for by what each does with a port.
        private static void CheckThrottleHold()
        {
            foreach (var above in new[] { true, false })
            {
                var side = above ? "above" : "below";
                float At(float throttle) => above ? 0.5f + 0.5f * throttle : 0.5f - 0.5f * throttle;
                foreach (var second in new[] { true, false })
                {
                    var cab = new CombinedCab(above, second);
                    cab.Wheel.Set(At(0.6f));
                    var open = Near(cab.Throttle.Value, 0.6f);
                    cab.Cut();
                    var closed = cab.Throttle.Value == 0f && Near(cab.Wheel.Value, 0.5f);
                    cab.Hold.Begin(0.6f);
                    Check(Near(cab.Hold.Asked, 0.6f) && cab.Throttle.Value == 0f, "a handover restores the request while the throttle remains cut");
                    var held = true;
                    foreach (var throttle in new[] { 0.1f, 0.2f, 0.6f, 1f, 0.3f })
                    {
                        cab.Wheel.Set(At(throttle));
                        held &= cab.Throttle.Value == 0f && Near(cab.Hold.Asked, throttle);
                    }
                    cab.Wheel.Set(At(-0.4f));
                    var braking = Near(cab.Brake.Value, 0.4f) && cab.Throttle.Value == 0f && cab.Hold.Asked == 0f;
                    cab.Wheel.Set(At(0.6f));
                    var offBrake = cab.Brake.Value == 0f && cab.Throttle.Value == 0f;
                    cab.Wheel.Set(0.5f);
                    var asksNone = cab.Hold.Asked == 0f;
                    cab.Feed(cab.Throttle, 0.7f);
                    held &= cab.Throttle.Value == 0f && Near(cab.Hold.Asked, 0.7f);
                    cab.Restore();
                    cab.Wheel.Set(At(0f));
                    cab.Wheel.Set(At(0.8f));
                    var restored = Near(cab.Throttle.Value, 0.8f);
                    Check(open && closed && held && braking && offBrake && asksNone && restored,
                        $"a power cut holds a combined wheel's throttle (throttle {side} neutral{(second ? ", a second throttle control following" : "")}), leaves its dynamic brake, and gives both back"
                        + $" (open {open}, closed {closed}, held {held}, braking {braking}, off the brake {offBrake}, asks none {asksNone}, restored {restored})");
                }
            }
            // The same cab with the handle not known to the cut: the wheel opens the throttle, as a mod's direct write does,
            // and the cut stands aside at its next update. It must still settle.
            var unknown = new CombinedCab(true, true, known: false);
            unknown.Cut();
            unknown.Wheel.Set(0.8f);
            Check(Near(unknown.Throttle.Value, 0.6f), "a combined wheel the power cut doesn't know settles, its throttle open, instead of going round without end");
            // A plain throttle is held as before.
            var port = new Port("throttle", new PortDefinition(PortType.EXTERNAL_IN, PortValueType.CONTROL, "EXT_IN"));
            var plain = new ThrottleHold(port);
            Check(plain.Take(port, 0.7f) == 0f && plain.Asked == 0.7f && plain.Take(port, 0f) == 0f && plain.Asked == 0f,
                "a power cut holds a plain throttle at idle and keeps what the driver asks");
        }

        private static bool Near(float a, float b) => Math.Abs(a - b) < 1e-4f;

        /// <summary>A control in the cab on a port: set, it feeds the port; the port changed, it follows, and so feeds it again.</summary>
        private sealed class CabControl
        {
            private readonly Action<float> feed;
            public float Value { get; private set; }

            public CabControl(Port port, Action<float> feed)
            {
                this.feed = feed;
                Value = port.Value;
                port.ValueUpdatedInternally += v => { if (Value != v) Set(v); };
            }

            public void Set(float value)
            {
                if (value == Value)
                    return;
                Value = value;
                feed(value);
            }
        }

        /// <summary>The Custom Car Loader's CombinedControl: each port's change written straight to the others.</summary>
        private sealed class CombinedStandIn : SimComponent
        {
            public readonly float NeutralValue = 0.5f;
            public readonly Port A, B, Combined;

            public CombinedStandIn() : base("combined")
            {
                Port Add(string id, float value) => AddPort(new PortDefinition(PortType.EXTERNAL_IN, PortValueType.CONTROL, id), value);
                A = Add("CONTROL_A_EXT_IN", 0f);
                B = Add("CONTROL_B_EXT_IN", 0f);
                Combined = Add("COMBINED_EXT_IN", NeutralValue);
                A.ValueUpdatedInternally += v => Combined.Value = v > 0f ? NeutralValue + (1f - NeutralValue) * v : NeutralValue;
                B.ValueUpdatedInternally += v => Combined.Value = v > 0f ? NeutralValue - NeutralValue * v : NeutralValue;
                Combined.ValueUpdatedInternally += v =>
                {
                    A.Value = v > NeutralValue ? (v - NeutralValue) / (1f - NeutralValue) : 0f;
                    B.Value = v < NeutralValue ? (NeutralValue - v) / NeutralValue : 0f;
                };
            }

            public override void Tick(float delta)
            {
            }
        }

        private sealed class CombinedCab
        {
            private int depth;
            private bool cut;
            public readonly ThrottleHold Hold;
            public readonly Port Throttle, Brake;
            public readonly CabControl Wheel;

            public CombinedCab(bool above, bool second, bool known = true)
            {
                var control = new CombinedStandIn();
                Throttle = above ? control.A : control.B;
                Brake = above ? control.B : control.A;
                Hold = known ? ThrottleHold.For(control, Throttle, above) : new ThrottleHold(Throttle);
                if (second)
                {
                    new CabControl(control.A, v => Feed(control.A, v));
                    new CabControl(control.B, v => Feed(control.B, v));
                }
                Wheel = new CabControl(control.Combined, v => Feed(control.Combined, v));
            }

            public void Cut()
            {
                cut = true;
                Hold.Begin();
                Throttle.ExternalValueUpdate(0f);
            }

            public void Restore() => cut = false;

            // Port.ExternalValueUpdate behind the mod's patch.
            public void Feed(Port port, float value)
            {
                if (++depth > 200)
                    throw new InvalidOperationException("the throttle's controls go round without end");
                port.ExternalValueUpdate(cut && (port == Hold.Throttle || port == Hold.Combined) ? Hold.Take(port, value) : value);
                depth--;
            }
        }
    }
}
