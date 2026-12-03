using System;
using DV.CabControls;
using UnityEngine;
using Lever = DV.CabControls.Spec.Lever;

namespace RealisticBrakes.Controls
{
 internal sealed class DetentScroll : MonoBehaviour
    {
        // A step's turn, in s: under the keys' 0.125 s repeat.
        private const float StepTime = 0.1f;

        private ControlImplBase control;
        private Lever spec;
        private Action<float> turn;
        private SteppedJoint stepped;
        private HingeJoint hinge;
        private HingeJointAngleFix angle;
        private Rigidbody body;
        private int goal = -1;
        private float at, aimed;
        private bool turning, refused;
        private Func<float> value;

        /// <summary>Gives <paramref name="control"/> detent steps; <paramref name="turn"/> turns the lever to a share of its whole travel, from release; <paramref name="value"/> is the value of the notch it stands at, or null where its notches' values are even from release.</summary>
        public static void Fit(ControlImplBase control, Lever spec, Action<float> turn, Func<float> value = null)
        {
            var scroll = control.GetComponent<DetentScroll>();
            if (scroll == null)
                scroll = control.gameObject.AddComponent<DetentScroll>();
            scroll.control = control;
            scroll.spec = spec;
            scroll.turn = turn;
            scroll.value = value;
        }

        /// <summary>The notch, from release, one scroll step from <paramref name="notch"/>; an inverted lever's two inversions cancel.</summary>
        internal static int Target(int notch, int notches, float scrollStep, float direction) =>
            Mathf.Clamp(notch + (scrollStep < 0f ? -1 : 1) * (direction < 0f ? -1 : 1), 0, notches - 1);

        /// <summary>
        /// Whether a value set on the handle from outside (not by an axis) is refused: it's being stepped here, and the game
        /// refuses one on a lever in the hand. A value coming back late, from another game, moved the lever off the detent
        /// it had been stepped to (the keys' check of item 155). The handle's own value stands instead.
        /// </summary>
        public bool Refuses()
        {
            if (turning || goal < 0 || stepped == null || stepped.isSpringActive || control.IsGrabbed()
                || control.LastSetValueSource == ControlImplBase.SetValueSource.Analog)
                return false;
            refused = true;
            return true;
        }

        /// <summary>One scroll step; false leaves it to the game.</summary>
        public bool Step(float direction)
        {
            if (turn == null || !TrainBrakeHandle.Supported || control.IsGrabbed() || !Find())
                return false;
            // As the game's own step does: the notches don't take the lever while it's scrolled.
            stepped.isSpringActive = false;
            var last = spec.notches - 1;
            if (goal < 0 || hinge.spring.targetPosition != aimed)
            {
                at = Mathf.InverseLerp(hinge.limits.min, hinge.limits.max, angle.Angle);
                if (spec.invertDirection)
                    at = 1f - at;
                goal = Mathf.RoundToInt(at * last);
            }
            goal = Target(goal, spec.notches, spec.scrollWheelHoverScroll, direction);
            Turn();
            return true;
        }

        private bool Find()
        {
            if (stepped == null)
                stepped = GetComponent<SteppedJoint>();
            if (hinge == null)
                hinge = GetComponent<HingeJoint>();
            if (angle == null)
                angle = GetComponent<HingeJointAngleFix>();
            if (body == null)
                body = GetComponent<Rigidbody>();
            // The joint's notch angle is set as it starts, a frame after it's built.
            return stepped != null && hinge != null && angle != null && body != null && stepped.SingleNotchAngle > 0f && spec.useLimits && spec.notches >= 2;
        }

        private void Update()
        {
            if (refused)
            {
                refused = false;
                TrainBrakeHandle.Report(control, value != null ? value() : NotchValue());
            }
            if (goal < 0)
                return;
            // A hand took the lever, a value set from outside moved it, or it's let go: the step is over.
            if (control.IsGrabbed() || stepped == null || hinge == null || hinge.spring.targetPosition != aimed || stepped.isSpringActive)
            {
                goal = -1;
                return;
            }
            Turn();
        }

        private void Turn()
        {
            var to = goal / (float)(spec.notches - 1);
            var rate = Mathf.Max(1f / (spec.notches - 1), Mathf.Abs(to - at)) / StepTime;
            at = Mathf.MoveTowards(at, to, rate * Time.deltaTime);
            turning = true;
            try
            {
                turn(at);
            }
            finally
            {
                turning = false;
            }
            body.angularVelocity = Vector3.zero;
            aimed = hinge.spring.targetPosition;
        }

        private float NotchValue()
        {
            var last = spec.notches - 1;
            var share = Mathf.InverseLerp(hinge.limits.min, hinge.limits.max, angle.Angle);
            return Mathf.Round((spec.invertDirection ? 1f - share : share) * last) / last;
        }

        private void OnDisable()
        {
            goal = -1;
            refused = false;
        }
    }
}
