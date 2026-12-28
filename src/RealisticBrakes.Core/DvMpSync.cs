using System;
using System.Collections.Generic;
using System.IO;

namespace RealisticBrakes.Core
{
 public static class MirrorWire
    {
        /// <summary>The most bytes in one unreliable DvMp message: strictly under DvMp's 1000.</summary>
        public const int MessageLimit = 999;

        /// <summary>A batch's format byte and entry count.</summary>
        public const int HeaderBytes = 2;

        /// <summary>An entry's car and sample numbers, its eleven pressures and flows, two vent bytes and its flags.</summary>
        public const int BaseEntryBytes = 4 + 4 + 11 * 4 + 3;

        /// <summary>The smallest entry: no valve state, its flags byte alone.</summary>
        public const int MinEntryBytes = BaseEntryBytes + 1;

        /// <summary>The largest entry: an American valve's four pressures.</summary>
        public const int MaxEntryBytes = BaseEntryBytes + 1 + 4 * 4;

        /// <summary>The most entries a batch can hold, which a reader refuses to exceed.</summary>
        public const int MaxEntries = (MessageLimit - HeaderBytes) / MinEntryBytes;

        /// <summary>The bytes <paramref name="valve"/> takes on the wire.</summary>
        public static int ValveBytes(in ValveMirror valve) =>
            1 + (valve.Has(ValveMirrorFlags.American) ? 4 * 4 : valve.Has(ValveMirrorFlags.Vacuum) ? 2 * 4 : 0);

        /// <summary>The bytes one batch entry with <paramref name="state"/> takes, its car and sample numbers included.</summary>
        public static int EntryBytes(in CarBrakeMirror state) => BaseEntryBytes + ValveBytes(state.Valve);

        /// <summary>
        /// How many of <paramref name="entries"/> from <paramref name="start"/> fit one message under
        /// <see cref="MessageLimit"/>: at least one while any remain.
        /// </summary>
        public static int CountThatFits<T>(IReadOnlyList<T> entries, int start, Func<T, CarBrakeMirror> stateOf)
        {
            var bytes = HeaderBytes;
            var count = 0;
            for (var i = start; i < entries.Count && count < MaxEntries; i++)
            {
                var size = EntryBytes(stateOf(entries[i]));
                if (count > 0 && bytes + size > MessageLimit)
                    break;
                bytes += size;
                count++;
            }
            return count;
        }

        /// <summary>Writes <paramref name="s"/>, its valve state after its pressures.</summary>
        public static void Write(BinaryWriter w, in CarBrakeMirror s)
        {
            w.Write(s.PipePa);
            w.Write(s.CylinderPa);
            w.Write(s.AuxPa);
            w.Write(s.ControlPa);
            w.Write(s.EqualizingPa);
            w.Write(s.MainResPa);
            w.Write(s.SteamBrakePa);
            w.Write(s.PipeFlow);
            w.Write(s.ExhaustFlow);
            w.Write(s.EjectorSupply);
            w.Write(s.SteamFlow);
            w.Write(s.FrontVentFlow);
            w.Write(s.RearVentFlow);
            w.Write((byte)s.Flags);
            var v = s.Valve;
            w.Write((byte)v.Flags);
            if (v.Has(ValveMirrorFlags.American))
            {
                w.Write(v.QuickActionPa);
                w.Write(v.EmergencyReservoirPa);
                w.Write(v.AppliedFromPa);
                w.Write(v.BledPipeMinPa);
            }
            else if (v.Has(ValveMirrorFlags.Vacuum))
            {
                w.Write(v.UndersidePa);
                w.Write(v.StrokeFraction);
            }
        }

 public static bool TryRead(BinaryReader r, out CarBrakeMirror state)
        {
            float pipe = r.ReadSingle(), cylinder = r.ReadSingle(), aux = r.ReadSingle(), control = r.ReadSingle(),
                equalizing = r.ReadSingle(), mainRes = r.ReadSingle(), steamBrake = r.ReadSingle(), pipeFlow = r.ReadSingle(),
                exhaustFlow = r.ReadSingle(), ejector = r.ReadSingle(), steamFlow = r.ReadSingle();
            byte front = r.ReadByte(), rear = r.ReadByte();
            var flags = (CarBrakeMirrorFlags)r.ReadByte();
            var valveFlags = (ValveMirrorFlags)r.ReadByte();
            var american = (valveFlags & ValveMirrorFlags.American) != 0;
            var vacuum = (valveFlags & ValveMirrorFlags.Vacuum) != 0;
            ValveMirror valve;
            if (american && vacuum)
            {
                state = default;
                return false;
            }
            if (american)
                valve = new ValveMirror(valveFlags, r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            else if (vacuum)
                valve = new ValveMirror(valveFlags, undersidePa: r.ReadSingle(), strokeFraction: r.ReadSingle());
            else if (valveFlags != ValveMirrorFlags.None)
            {
                state = default;
                return false;
            }
            else
                valve = default;
            state = new CarBrakeMirror(pipe, cylinder, aux, control, equalizing, mainRes, steamBrake, pipeFlow, exhaustFlow,
                ejector, steamFlow, front, rear, flags, valve);
            return true;
        }
    }

 public static class MirrorSamples
    {
        /// <summary>Whether sample <paramref name="a"/> comes after <paramref name="b"/>, wrap-safe.</summary>
        public static bool Newer(uint a, uint b) => BrakeMirrorOrder.Newer(a, b);

 public static uint Next(uint streamed, bool hasStreamed, uint kept, bool hasKept)
        {
            if (!hasStreamed && !hasKept)
                return 1;
            var newest = !hasKept ? streamed : !hasStreamed ? kept : Newer(streamed, kept) ? streamed : kept;
            return unchecked(newest + 1);
        }

        /// <summary>
        /// Whether a taking-over game continues from the streamed sample rather than the one kept in the car's state:
        /// the newer of the two (the stream when they are the same sample).
        /// </summary>
        public static bool StreamIsNewer(uint streamed, bool hasStreamed, uint kept, bool hasKept) =>
            hasStreamed && (!hasKept || !Newer(kept, streamed));
    }

 public sealed class MirrorStreamOrder
    {
        private readonly Dictionary<uint, (byte Sender, uint Sample)> shown = new Dictionary<uint, (byte, uint)>();

        /// <summary>Whether <paramref name="sample"/> of <paramref name="car"/>, from <paramref name="sender"/>, is the newest yet.</summary>
        public bool Accept(uint car, byte sender, uint sample)
        {
            if (shown.TryGetValue(car, out var last) && last.Sender == sender && !MirrorSamples.Newer(sample, last.Sample))
                return false;
            shown[car] = (sender, sample);
            return true;
        }

        /// <summary>The newest sample accepted for <paramref name="car"/>.</summary>
        public bool TryGetLast(uint car, out uint sample)
        {
            var found = shown.TryGetValue(car, out var last);
            sample = last.Sample;
            return found;
        }

        public void Forget(uint car) => shown.Remove(car);

        public void Clear() => shown.Clear();
    }

 public sealed class AirStatePacer
    {
        /// <summary>The longest, s, the kept air lags pressures that keep moving.</summary>
        public const double DriftInterval = 2.0;

        /// <summary>How long, s, pressures must stay within <see cref="CarBrakeMirror.DiffersFrom"/> of one another to be at rest.</summary>
        public const double RestAfter = 1.0;

        private bool hasKept;
        private CarBrakeMirror kept;
        private double keptAt;
        private CarBrakeMirror anchor;
        private double anchorAt = double.NegativeInfinity;

        /// <summary>Whether to keep <paramref name="state"/>, sampled at <paramref name="now"/>; if so, it is taken as kept.</summary>
        public bool Due(in CarBrakeMirror state, double now)
        {
            if (double.IsNegativeInfinity(anchorAt) || state.DiffersFrom(anchor))
            {
                anchor = state;
                anchorAt = now;
            }
            bool due;
            if (!hasKept)
                due = true;
            else if (state.Flags != kept.Flags || state.Valve.Flags != kept.Valve.Flags)
                due = true;
            else if (!state.DiffersFrom(kept))
                due = false;
            else
                due = now - keptAt >= DriftInterval || now - anchorAt >= RestAfter;
            if (due)
                Kept(state, now);
            return due;
        }

        /// <summary>Notes <paramref name="state"/> as kept at <paramref name="now"/> (a handoff's, kept outside <see cref="Due"/>).</summary>
        public void Kept(in CarBrakeMirror state, double now)
        {
            hasKept = true;
            kept = state;
            keptAt = now;
        }
    }
}
