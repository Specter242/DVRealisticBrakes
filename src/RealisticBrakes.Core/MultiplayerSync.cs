using System;
using System.Collections.Generic;

namespace RealisticBrakes.Core
{
    /// <summary>Bit flags carried by <see cref="CarBrakeMirror"/>.</summary>
    [Flags]
    public enum CarBrakeMirrorFlags : byte
    {
        None = 0,
        IsVacuum = 1 << 0,
        HasEqualizing = 1 << 1,
        HasMainRes = 1 << 2,
        EjectorPumpOn = 1 << 3,
        EjectorLargeOn = 1 << 4,
        HasSteamBrake = 1 << 5,
        VacuumCutIn = 1 << 6,
    }

    [Flags]
    public enum ValveMirrorFlags : byte
    {
        None = 0,
        American = 1,
        Applied = 2,
        Emergency = 4,
        CylinderRelease = 8,
        QuickDone = 16,
        WasCutOut = 32,
        Vacuum = 64,
        Pulling = 128,
    }

    /// <summary>State needed to resume a car's own valve after the host stops supplying samples.</summary>
    public readonly struct ValveMirror
    {
        public readonly ValveMirrorFlags Flags;
        public readonly float QuickActionPa, EmergencyReservoirPa, AppliedFromPa, BledPipeMinPa;
        public readonly float UndersidePa, StrokeFraction;

        public ValveMirror(ValveMirrorFlags flags, float quickActionPa = 0, float emergencyReservoirPa = 0,
            float appliedFromPa = 0, float bledPipeMinPa = 0, float undersidePa = 0, float strokeFraction = 0)
        {
            Flags = flags;
            QuickActionPa = quickActionPa;
            EmergencyReservoirPa = emergencyReservoirPa;
            AppliedFromPa = appliedFromPa;
            BledPipeMinPa = bledPipeMinPa;
            UndersidePa = undersidePa;
            StrokeFraction = strokeFraction;
        }

        public bool Has(ValveMirrorFlags flag) => (Flags & flag) != 0;

        // Zero means unknown for the two optional absolute air pressures. Neither can be zero in service.
        public static ValveMirror Capture(CarBrake brake)
        {
            var ab = brake.ControlValve;
            if (ab != null)
            {
                var flags = ValveMirrorFlags.American;
                if (ab.Applied) flags |= ValveMirrorFlags.Applied;
                if (ab.Emergency) flags |= ValveMirrorFlags.Emergency;
                if (ab.CylinderReleaseOpen) flags |= ValveMirrorFlags.CylinderRelease;
                if (ab.QuickServiceDone) flags |= ValveMirrorFlags.QuickDone;
                if (ab.WasCutOut) flags |= ValveMirrorFlags.WasCutOut;
                return new ValveMirror(flags, (float)ab.QuickActionChamber.Pressure, (float)ab.EmergencyReservoir.Pressure,
                    double.IsPositiveInfinity(ab.AppliedFrom) ? 0 : (float)ab.AppliedFrom,
                    double.IsPositiveInfinity(ab.BledPipeMin) ? 0 : (float)ab.BledPipeMin);
            }
            var vacuum = brake.VacuumCylinder;
            if (vacuum == null)
                return default;
            return new ValveMirror(ValveMirrorFlags.Vacuum | (vacuum.Pulling ? ValveMirrorFlags.Pulling : 0),
                undersidePa: (float)vacuum.Underside.Pressure, strokeFraction: (float)(vacuum.Travel / vacuum.Spec.Stroke));
        }

        public bool IsValid(bool vacuum)
        {
            if (Flags == ValveMirrorFlags.None)
                return true;
            if (vacuum)
                return (Flags & ~ValveMirrorFlags.Pulling) == ValveMirrorFlags.Vacuum
                    && CarBrakeMirror.ValidPressure(UndersidePa) && StrokeFraction >= 0 && StrokeFraction <= 1;
            return Has(ValveMirrorFlags.American) && !Has(ValveMirrorFlags.Vacuum | ValveMirrorFlags.Pulling)
                && (!Has(ValveMirrorFlags.Emergency | ValveMirrorFlags.CylinderRelease) || Has(ValveMirrorFlags.Applied))
                && CarBrakeMirror.ValidPressure(QuickActionPa) && CarBrakeMirror.ValidPressure(EmergencyReservoirPa)
                && CarBrakeMirror.ValidPressure(AppliedFromPa) && CarBrakeMirror.ValidPressure(BledPipeMinPa);
        }

        internal bool DiffersFrom(in ValveMirror other) =>
            Flags != other.Flags || Math.Abs(QuickActionPa - other.QuickActionPa) > 200f
            || Math.Abs(EmergencyReservoirPa - other.EmergencyReservoirPa) > 200f
            || Math.Abs(AppliedFromPa - other.AppliedFromPa) > 200f || Math.Abs(BledPipeMinPa - other.BledPipeMinPa) > 200f
            || Math.Abs(UndersidePa - other.UndersidePa) > 20f || Math.Abs(StrokeFraction - other.StrokeFraction) > 0.001f;
    }

 public readonly struct CarBrakeMirror
    {
        public const float MaxPressurePa = 20f * (float)Air.Bar;
        public const float MaxFlow = 10000f;

        public CarBrakeMirror(
            float pipePa,
            float cylinderPa,
            float auxPa,
            float controlPa,
            float equalizingPa,
            float mainResPa,
            float steamBrakePa,
            float pipeFlow,
            float exhaustFlow,
            float ejectorSupply,
            float steamFlow,
            byte frontVentFlow,
            byte rearVentFlow,
            CarBrakeMirrorFlags flags,
            ValveMirror valve = default)
        {
            PipePa = pipePa;
            CylinderPa = cylinderPa;
            AuxPa = auxPa;
            ControlPa = controlPa;
            EqualizingPa = equalizingPa;
            MainResPa = mainResPa;
            SteamBrakePa = steamBrakePa;
            PipeFlow = pipeFlow;
            ExhaustFlow = exhaustFlow;
            EjectorSupply = ejectorSupply;
            SteamFlow = steamFlow;
            FrontVentFlow = frontVentFlow;
            RearVentFlow = rearVentFlow;
            Flags = flags;
            Valve = valve;
        }

        public ValveMirror Valve { get; }

        /// <summary>This reading with <paramref name="valve"/> as its valve's state.</summary>
        public CarBrakeMirror WithValve(in ValveMirror valve) => new CarBrakeMirror(PipePa, CylinderPa, AuxPa, ControlPa,
            EqualizingPa, MainResPa, SteamBrakePa, PipeFlow, ExhaustFlow, EjectorSupply, SteamFlow, FrontVentFlow, RearVentFlow,
            Flags, valve);

        public float PipePa { get; }
        public float CylinderPa { get; }
        public float AuxPa { get; }
        public float ControlPa { get; }
        public float EqualizingPa { get; }
        public float MainResPa { get; }
        public float SteamBrakePa { get; }
        public float PipeFlow { get; }
        public float ExhaustFlow { get; }
        public float EjectorSupply { get; }
        public float SteamFlow { get; }
        public byte FrontVentFlow { get; }
        public byte RearVentFlow { get; }
        public CarBrakeMirrorFlags Flags { get; }

        public bool IsVacuum => (Flags & CarBrakeMirrorFlags.IsVacuum) != 0;
        public bool HasEqualizing => (Flags & CarBrakeMirrorFlags.HasEqualizing) != 0;
        public bool HasMainRes => (Flags & CarBrakeMirrorFlags.HasMainRes) != 0;
        public bool EjectorPumpOn => (Flags & CarBrakeMirrorFlags.EjectorPumpOn) != 0;
        public bool EjectorLargeOn => (Flags & CarBrakeMirrorFlags.EjectorLargeOn) != 0;
        public bool HasSteamBrake => (Flags & CarBrakeMirrorFlags.HasSteamBrake) != 0;
        public bool VacuumCutIn => (Flags & CarBrakeMirrorFlags.VacuumCutIn) != 0;

        /// <summary>Whether every field is finite and within physical bounds.</summary>
        public bool IsValid() =>
            Valve.IsValid(IsVacuum)
            && ValidPressure(PipePa)
            && ValidPressure(CylinderPa)
            && ValidPressure(AuxPa)
            && ValidPressure(ControlPa)
            && ValidPressure(EqualizingPa)
            && ValidPressure(MainResPa)
            && ValidPressure(SteamBrakePa)
            && ValidFlow(PipeFlow)
            && ValidFlow(ExhaustFlow)
            && Finite(EjectorSupply) && EjectorSupply >= 0f && EjectorSupply <= 1f
            && ValidFlow(SteamFlow) && SteamFlow >= 0f;

        /// <summary>Whether this reading differs enough from <paramref name="other"/> to warrant an unreliable mirror update.</summary>
        public bool DiffersFrom(in CarBrakeMirror other) =>
            Flags != other.Flags
            || Valve.DiffersFrom(other.Valve)
            || FrontVentFlow != other.FrontVentFlow
            || RearVentFlow != other.RearVentFlow
            || Math.Abs(PipePa - other.PipePa) > 200f
            || Math.Abs(CylinderPa - other.CylinderPa) > 200f
            || Math.Abs(AuxPa - other.AuxPa) > 200f
            || Math.Abs(ControlPa - other.ControlPa) > 200f
            || Math.Abs(EqualizingPa - other.EqualizingPa) > 200f
            || Math.Abs(MainResPa - other.MainResPa) > 200f
            || Math.Abs(SteamBrakePa - other.SteamBrakePa) > 200f
            || Math.Abs(PipeFlow - other.PipeFlow) > 0.05f
            || Math.Abs(ExhaustFlow - other.ExhaustFlow) > 0.05f
            || Math.Abs(EjectorSupply - other.EjectorSupply) > 0.01f
            || Math.Abs(SteamFlow - other.SteamFlow) > 0.005f;

        public static byte QuantizeVent(float flow)
        {
            if (!Finite(flow) || flow <= 0f)
                return 0;
            if (flow >= 1f)
                return 255;
            return (byte)Math.Max(1, Math.Round(flow * 255f));
        }

        public static float UnquantizeVent(byte value) => value / 255f;

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        internal static bool ValidPressure(float v) => Finite(v) && v >= 0f && v <= MaxPressurePa;
        private static bool ValidFlow(float v) => Finite(v) && v >= -MaxFlow && v <= MaxFlow;
    }

    /// <summary>
    /// On a multiplayer guest: drops out-of-order or wrong-car brake mirror
    /// snapshots. Sequence numbers come from one monotonic host counter across
    /// all cars and wrap safely.
    /// </summary>
    public sealed class BrakeMirrorOrder
    {
        private readonly Dictionary<ushort, uint> shown = new Dictionary<ushort, uint>();

        /// <summary>Whether <paramref name="a"/> comes strictly after <paramref name="b"/>, wrap-safe.</summary>
        public static bool Newer(uint a, uint b) => unchecked((int)(a - b)) > 0;

        /// <summary>
        /// Accepts a mirror sample only when its car GUID matches the resolved
        /// guest car and its host sequence is strictly newer than the last
        /// applied sample for <paramref name="netId"/>.
        /// </summary>
        public bool Accept(ushort netId, Guid expectedCarGuid, Guid packetCarGuid, uint sequence)
        {
            if (expectedCarGuid != packetCarGuid)
                return false;
            if (shown.TryGetValue(netId, out var last) && !Newer(sequence, last))
                return false;
            shown[netId] = sequence;
            return true;
        }

        public void Clear() => shown.Clear();
    }

    /// <summary>
    /// On a multiplayer guest: retains the newest unresolved brake configuration
    /// per car when live or join-snapshot actions arrive before that car spawns.
    /// Applied in sequence order once the car registers, and cleaned on despawn
    /// or session end.
    /// </summary>
    public sealed class PendingNetStateStore<TAction>
    {
        public const int MaxPendingCars = 2048;

        public readonly struct Entry
        {
            public Entry(uint sequence, TAction action)
            {
                Sequence = sequence;
                Action = action;
            }

            public uint Sequence { get; }
            public TAction Action { get; }
        }

        public readonly struct JoinClear
        {
            public JoinClear(uint sequence, HashSet<byte> bleedHolders, HashSet<byte> adjustHolders)
            {
                Sequence = sequence;
                BleedHolders = bleedHolders;
                AdjustHolders = adjustHolders;
            }

            public uint Sequence { get; }
            public HashSet<byte> BleedHolders { get; }
            public HashSet<byte> AdjustHolders { get; }
        }

        private readonly Dictionary<ushort, Dictionary<(byte Kind, byte Sub, byte Holder), Entry>> actions =
            new Dictionary<ushort, Dictionary<(byte, byte, byte), Entry>>();
        private readonly Dictionary<ushort, JoinClear> joinClears = new Dictionary<ushort, JoinClear>();

        public int PendingCarCount => actions.Count + CountExtraJoinClears();

        private int CountExtraJoinClears()
        {
            var extra = 0;
            foreach (var netId in joinClears.Keys)
                if (!actions.ContainsKey(netId))
                    extra++;
            return extra;
        }

        /// <summary>Retains the newest unresolved action for <paramref name="netId"/> and control key.</summary>
        public bool Record(ushort netId, byte kind, byte sub, byte holder, uint sequence, TAction action)
        {
            if (!actions.TryGetValue(netId, out var perCar))
            {
                if (actions.Count >= MaxPendingCars)
                    return false;
                actions[netId] = perCar = new Dictionary<(byte, byte, byte), Entry>();
            }
            var key = (kind, sub, holder);
            if (perCar.TryGetValue(key, out var existing) && BrakeMirrorOrder.Newer(existing.Sequence, sequence))
                return false;
            perCar[key] = new Entry(sequence, action);
            return true;
        }

        /// <summary>Records an unresolved join-snapshot car whose missing bleed/adjust holders must be cleared when it spawns.</summary>
        public bool RecordJoinClear(ushort netId, uint sequence, HashSet<byte> bleedHolders, HashSet<byte> adjustHolders)
        {
            if (!joinClears.ContainsKey(netId) && joinClears.Count >= MaxPendingCars)
                return false;
            if (joinClears.TryGetValue(netId, out var existing) && BrakeMirrorOrder.Newer(existing.Sequence, sequence))
                return false;
            joinClears[netId] = new JoinClear(sequence,
                bleedHolders != null ? new HashSet<byte>(bleedHolders) : new HashSet<byte>(),
                adjustHolders != null ? new HashSet<byte>(adjustHolders) : new HashSet<byte>());
            return true;
        }

        /// <summary>Returns all pending net IDs currently awaiting car registration.</summary>
        public List<ushort> PendingNetIds()
        {
            var ids = new List<ushort>(actions.Count + joinClears.Count);
            foreach (var id in actions.Keys)
                ids.Add(id);
            foreach (var id in joinClears.Keys)
                if (!actions.ContainsKey(id))
                    ids.Add(id);
            return ids;
        }

        /// <summary>Removes and returns all pending actions (ascending sequence order) and any join-clear for <paramref name="netId"/>.</summary>
        public bool TryTake(ushort netId, out List<Entry> entries, out JoinClear? joinClear)
        {
            var hasActions = actions.TryGetValue(netId, out var perCar);
            var hasClear = joinClears.TryGetValue(netId, out var clear);
            if (!hasActions && !hasClear)
            {
                entries = null;
                joinClear = null;
                return false;
            }
            if (hasActions)
            {
                actions.Remove(netId);
                entries = new List<Entry>(perCar.Values);
                entries.Sort((a, b) => CompareSeq(a.Sequence, b.Sequence));
            }
            else
            {
                entries = new List<Entry>();
            }
            if (hasClear)
            {
                joinClears.Remove(netId);
                joinClear = clear;
            }
            else
            {
                joinClear = null;
            }
            return true;
        }

        private static int CompareSeq(uint a, uint b)
        {
            if (a == b)
                return 0;
            return BrakeMirrorOrder.Newer(a, b) ? 1 : -1;
        }

        /// <summary>Returns all holder IDs currently queued for <paramref name="netId"/> and action <paramref name="kind"/>.</summary>
        public List<byte> PendingHolders(ushort netId, byte kind)
        {
            var result = new List<byte>();
            if (!actions.TryGetValue(netId, out var perCar))
                return result;
            foreach (var key in perCar.Keys)
                if (key.Kind == kind)
                    result.Add(key.Holder);
            return result;
        }

        /// <summary>Removes a queued action for the given control when an equal or newer sequence was already applied live.</summary>
        public bool DropOlder(ushort netId, byte kind, byte sub, byte holder, uint appliedSequence)
        {
            if (!actions.TryGetValue(netId, out var perCar))
                return false;
            var key = (kind, sub, holder);
            if (!perCar.TryGetValue(key, out var existing) || BrakeMirrorOrder.Newer(existing.Sequence, appliedSequence))
                return false;
            perCar.Remove(key);
            if (perCar.Count == 0)
                actions.Remove(netId);
            return true;
        }

        /// <summary>Drops any unresolved entries for a despawned or reset car.</summary>
        public void ForgetCar(ushort netId)
        {
            actions.Remove(netId);
            joinClears.Remove(netId);
        }

        public void Clear()
        {
            actions.Clear();
            joinClears.Clear();
        }
    }

    /// <summary>How an incoming bail packet should be applied after per-holder ordering.</summary>
    public enum BailDecision
    {
        /// <summary>Stale heartbeat or stale let-go from before the latest let-go: ignore.</summary>
        Drop = 0,
        /// <summary>Full bail-off.</summary>
        ApplyFull = 1,
        /// <summary>Graduated bail that is part of an active hold: apply amount and refresh remote hold.</summary>
        ApplyWithHold = 2,
        /// <summary>Delayed graduated bail with non-zero amount from before let-go: apply amount without reinstating hold.</summary>
        ApplyAmountOnly = 3,
        /// <summary>Let-go transition: end remote hold.</summary>
        LetGo = 4,
    }

    /// <summary>
    /// Orders graduated bail hold/release transitions per holder and car on
    /// unordered reliable delivery so a delayed 0.25 s heartbeat arriving after
    /// let-go can never reinstate the 1 s remote hold, while preserving delayed
    /// non-zero accumulated bail amounts.
    /// </summary>
    public sealed class BailOrderTracker
    {
        private readonly Dictionary<(ushort NetId, byte Holder), uint> lastLetGo = new Dictionary<(ushort, byte), uint>();
        private readonly Dictionary<(ushort NetId, byte Holder), uint> lastHold = new Dictionary<(ushort, byte), uint>();

        public BailDecision Classify(ushort netId, byte holder, byte sub, byte value, uint sequence, byte fullSub, byte graduatedSub, byte letGoSub, byte graduatedNoHoldSub = 3)
        {
            var key = (netId, holder);
            if (sub == graduatedNoHoldSub)
                return value == 0 ? BailDecision.Drop : BailDecision.ApplyAmountOnly;
            if (sub == letGoSub)
            {
                if (lastLetGo.TryGetValue(key, out var prevLetGo) && !BrakeMirrorOrder.Newer(sequence, prevLetGo))
                    return BailDecision.Drop;
                if (lastHold.TryGetValue(key, out var prevHold) && BrakeMirrorOrder.Newer(prevHold, sequence))
                    return BailDecision.Drop;
                lastLetGo[key] = sequence;
                return BailDecision.LetGo;
            }
            if (sub == graduatedSub)
            {
                var beforeLetGo = lastLetGo.TryGetValue(key, out var prevLetGo) && !BrakeMirrorOrder.Newer(sequence, prevLetGo);
                if (beforeLetGo)
                    return value == 0 ? BailDecision.Drop : BailDecision.ApplyAmountOnly;
                if (!lastHold.TryGetValue(key, out var prevHold) || BrakeMirrorOrder.Newer(sequence, prevHold))
                    lastHold[key] = sequence;
                return BailDecision.ApplyWithHold;
            }
            if (sub == fullSub)
                return BailDecision.ApplyFull;
            return BailDecision.ApplyFull;
        }

        public void ForgetHolder(byte holder)
        {
            RemoveByHolder(lastLetGo, holder);
            RemoveByHolder(lastHold, holder);
        }

        public void ForgetCar(ushort netId)
        {
            RemoveByCar(lastLetGo, netId);
            RemoveByCar(lastHold, netId);
        }

        public void Clear()
        {
            lastLetGo.Clear();
            lastHold.Clear();
        }

        private static void RemoveByHolder(Dictionary<(ushort NetId, byte Holder), uint> dict, byte holder)
        {
            var remove = new List<(ushort, byte)>();
            foreach (var key in dict.Keys)
                if (key.Holder == holder)
                    remove.Add(key);
            foreach (var key in remove)
                dict.Remove(key);
        }

        private static void RemoveByCar(Dictionary<(ushort NetId, byte Holder), uint> dict, ushort netId)
        {
            var remove = new List<(ushort, byte)>();
            foreach (var key in dict.Keys)
                if (key.NetId == netId)
                    remove.Add(key);
            foreach (var key in remove)
                dict.Remove(key);
        }
    }
}
