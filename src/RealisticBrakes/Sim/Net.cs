using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DV.Simulation.Brake;
using Newtonsoft.Json.Linq;
using RealisticBrakes.Controls;
using RealisticBrakes.Core;
using UnityEngine;

namespace RealisticBrakes.Sim
{
    /// <summary>What one player did to a car that the game's own multiplayer sync doesn't carry.</summary>
    internal enum NetActionKind : byte
    {
        /// <summary>A car lever moved: <see cref="NetAction.Sub"/> the <see cref="CarLeverKind"/>, the value its notch.</summary>
        Lever = 1,

        /// <summary>A bleed handle held past a short pull, or let go: the value 1 or 0. (A short pull is the game's own, synced already.)</summary>
        BleedHold = 2,

        /// <summary>An engine bailed off by its independent lever (with its multiple-unit consist).</summary>
        Bail = 3,

        /// <summary>A widened train brake handle's added notches: the value the <see cref="HandleZone"/>.</summary>
        HandleZone = 4,

        /// <summary>The Angleichen key held on an engine, or let go: the value 1 or 0. An older build ignores it.</summary>
        Adjust = 5,

        /// <summary>A caboose's valve moved (<see cref="Controls.CabooseValve"/>): the value its notch, 0 closed. An older build ignores it.</summary>
        CabooseValve = 6,
    }

    /// <summary>One player's action on a car, to be done the same everywhere.</summary>
    internal readonly struct NetAction
    {
        public NetAction(TrainCar car, NetActionKind kind, byte sub, byte value)
        {
            Car = car;
            Kind = kind;
            Sub = sub;
            Value = value;
        }

        public TrainCar Car { get; }

        public NetActionKind Kind { get; }

        public byte Sub { get; }

        public byte Value { get; }
    }

    /// <summary>A multiplayer session, as the mod sees it.</summary>
    internal interface INetLink
    {
        /// <summary>Whether this game is a guest in another's session: its model settings come from the host.</summary>
        bool IsGuest { get; }

 bool SimulatesHere(TrainCar car);

 bool MirrorsExpire { get; }

        /// <summary>Sends this game's player's <paramref name="action"/> on, already done here: a guest's to the host, the host's to its guests.</summary>
        void Report(NetAction action);

        /// <summary>Sends the host's updated model settings to connected guests; nothing when not hosting.</summary>
        void NotifyHostSettingsChanged();

        /// <summary>Per-frame maintenance for the session, such as expiring a missing join snapshot.</summary>
        void Tick();

        /// <summary>Notifies the link that a car has registered/initialized on this client so pending config can replay.</summary>
        void OnCarReady(TrainCar car);

        /// <summary>Notifies the link that a car was reset/despawned so stale per-car tracking is cleaned up.</summary>
        void ForgetCar(TrainCar car);
    }

 internal static class Net
    {
        /// <summary>The session's link, or null playing alone.</summary>
        public static INetLink Link { get; set; }

        /// <summary>Whether this game is a guest in another's session: its model settings come from the host's.</summary>
        public static bool IsGuest => Link != null && Link.IsGuest;

        /// <summary>Whether this game runs <paramref name="car"/>'s air (<see cref="INetLink.SimulatesHere"/>); always, playing alone.</summary>
        public static bool SimulatedHere(TrainCar car) => Link == null || Link.SimulatesHere(car);

        /// <summary>
        /// Whether this game runs the air of every car of a brake set, given its cars' airs: a set some of whose cars
        /// another game runs counts as followed. Always, playing alone.
        /// </summary>
        public static bool AllSimulatedHere(IReadOnlyList<CarAir> airs)
        {
            if (Link == null)
                return true;
            for (var i = 0; i < airs.Count; i++)
                if (airs[i] != null && !Link.SimulatesHere(airs[i].Car))
                    return false;
            return true;
        }

        /// <summary>Whether this game runs the air of every car of <paramref name="set"/>; always, playing alone.</summary>
        public static bool AllSimulatedHere(Brakeset set)
        {
            if (Link == null || set == null)
                return true;
            foreach (var system in set.cars)
            {
                var car = system == null ? null : BrakeSets.TryGet(system, out var air) ? air.Car : TrainCar.Resolve(system.gameObject);
                if (car != null && !Link.SimulatesHere(car))
                    return false;
            }
            return true;
        }

        /// <summary>Whether this game runs every car of <paramref name="set"/>, a train; always, playing alone.</summary>
        public static bool AllSimulatedHere(Trainset set)
        {
            if (Link == null || set == null)
                return true;
            foreach (var car in set.cars)
                if (car != null && !Link.SimulatesHere(car))
                    return false;
            return true;
        }

        /// <summary>Whether a followed car's mirror goes stale (<see cref="INetLink.MirrorsExpire"/>).</summary>
        public static bool MirrorsExpire => Link == null || Link.MirrorsExpire;

 public static bool FollowsMirror(CarAir air) =>
            Link != null && !Link.MirrorsExpire && air != null && air.Car != null && air.HasHostMirror && !Link.SimulatesHere(air.Car);

        // Set while doing an action from the network, so it isn't sent back.
        private static bool applying;

        /// <summary>Sends this game's player's <paramref name="action"/> on; nothing playing alone, or while doing another's.</summary>
        public static void Report(NetAction action)
        {
            if (!applying && Link != null && action.Car != null)
                Link.Report(action);
        }

        /// <summary>Sends the host's updated model settings to connected guests; nothing playing alone or as a guest.</summary>
        public static void NotifyHostSettingsChanged()
        {
            if (!applying && Link != null && !Link.IsGuest)
                Link.NotifyHostSettingsChanged();
        }

        /// <summary>Per-frame maintenance for the active multiplayer link; nothing playing alone.</summary>
        public static void Tick() => Link?.Tick();

        /// <summary>Applies a bail decision already ordered per holder by <see cref="BailOrderTracker"/>.</summary>
        public static void ApplyBail(TrainCar car, BailDecision decision, byte value, byte player = 0)
        {
            if (car == null || car.brakeSystem == null || !Main.Active || decision == BailDecision.Drop)
                return;
            applying = true;
            try
            {
                switch (decision)
                {
                    case BailDecision.LetGo:
                        if (RemoveBailHolder(car, player))
                            IndependentBailClick.LetGoConsist(car);
                        break;
                    case BailDecision.ApplyWithHold:
                        AddBailHolder(car, player);
                        IndependentBailClick.BailConsist(car, false, value * IndependentBailClick.NetUnit, IndependentBailClick.RemoteHold);
                        break;
                    case BailDecision.ApplyAmountOnly:
                        IndependentBailClick.BailConsist(car, false, value * IndependentBailClick.NetUnit, 0.0);
                        break;
                    case BailDecision.ApplyFull:
                        IndependentBailClick.BailConsist(car, false);
                        break;
                }
            }
            finally
            {
                applying = false;
            }
        }

        /// <summary>
        /// Whether a guest's <paramref name="action"/> is one a player's hand could make: a kind and a value this build
        /// knows, on a car with that control. The host checks before it does the action and passes it on, as an unknown
        /// lever read as the cut-out cock, and a caboose valve opened on any car (tracker #476). A lever of the other
        /// equipment's valve is fine: it's kept for when the car is next rebuilt (<see cref="SetLever(TrainCar, CarLeverKind, int)"/>).
        /// </summary>
        public static bool Accepts(NetAction action)
        {
            var car = action.Car;
            if (car == null)
                return false;
            switch (action.Kind)
            {
                case NetActionKind.Lever:
                    return CarLever.Knows((CarLeverKind)action.Sub, action.Value);
                case NetActionKind.BleedHold:
                case NetActionKind.Adjust:
                    return action.Value <= 1;
                case NetActionKind.Bail:
                    // The amount without a hold is the host's own wording of a late one, never a guest's.
                    return action.Sub <= IndependentBailClick.BailLetGo;
                case NetActionKind.HandleZone:
                    return Enum.IsDefined(typeof(HandleZone), (int)action.Value) && (car.brakeSystem == null || car.brakeSystem.hasTrainBrake);
                case NetActionKind.CabooseValve:
                    return action.Value < Controls.CabooseValve.Notches
                        && (car.carLivery == null || Controls.CabooseValve.Spindles.ContainsKey(car.carLivery.id));
                default:
                    return false;
            }
        }

        /// <summary>
        /// Does a player's (<paramref name="player"/>) <paramref name="action"/>
        /// here, as the host settled it; <paramref name="own"/> when it is this
        /// game's player's own, confirmed by the host (its hold is already its
        /// own, and its handle's zone stays its own).
        /// </summary>
        public static void Apply(NetAction action, byte player, bool own = false)
        {
            var car = action.Car;
            if (car == null || car.brakeSystem == null)
                return;
            applying = true;
            try
            {
                switch (action.Kind)
                {
                    case NetActionKind.Lever:
                        SetLever(car, (CarLeverKind)action.Sub, action.Value);
                        break;
                    case NetActionKind.BleedHold:
                        if (!own)
                            SetHold(car, player, action.Value != 0);
                        break;
                    case NetActionKind.Bail:
                        // An E-T engine's graduated bail (its value in units, 0 for still held, with a hold for the network's
                        // delays) and its let-go; anything else is a full bail. An older build bails in full on any of them.
                        if (!Main.Active)
                            break;
                        if (action.Sub == IndependentBailClick.BailLetGo)
                        {
                            if (RemoveBailHolder(car, player))
                                IndependentBailClick.LetGoConsist(car);
                        }
                        else if (action.Sub == IndependentBailClick.GraduatedBail)
                        {
                            AddBailHolder(car, player);
                            IndependentBailClick.BailConsist(car, false, action.Value * IndependentBailClick.NetUnit, IndependentBailClick.RemoteHold);
                        }
                        else if (action.Sub == IndependentBailClick.GraduatedBailNoHold)
                        {
                            IndependentBailClick.BailConsist(car, false, action.Value * IndependentBailClick.NetUnit, 0.0);
                        }
                        else
                        {
                            IndependentBailClick.BailConsist(car, false);
                        }
                        break;
                    case NetActionKind.HandleZone:
                        TrainBrakeHandle.SetRemoteZone(car, (HandleZone)action.Value, own ? TrainBrakeHandle.LocalHand : player);
                        break;
                    case NetActionKind.Adjust:
                        if (!own)
                            AdjustKey.SetHold(car, player, action.Value != 0);
                        break;
                    case NetActionKind.CabooseValve:
                        Controls.CabooseValve.Set(car, action.Value);
                        break;
                }
            }
            finally
            {
                applying = false;
            }
        }

        /// <summary>
        /// A lever setting, remembered for the session: the car's model takes it
        /// now if it can, and again whenever it is rebuilt (a joining guest's
        /// cars, another equipment taken from the host). A review, 2026-10-27,
        /// found settings lost to a rebuild, or rejected by a valve of the
        /// other family and never retried.
        /// </summary>
        private static void SetLever(TrainCar car, CarLeverKind kind, int notch)
        {
            levers.GetOrCreateValue(car)[kind] = (byte)notch;
            if (Main.Active && !BrakeSets.Stale && BrakeSets.TryGet(car.brakeSystem, out var air))
                CarLever.SetLever(air, kind, notch);
        }

        // Seed only missing positions. A host update may already be waiting for this car's first model.
        internal static void RememberSavedLevers(CarAir air)
        {
            var positions = levers.GetOrCreateValue(air.Car);
            void Remember(CarLeverKind kind)
            {
                var notch = CarLever.LeverNotch(air, kind);
                if (notch >= 0 && !positions.ContainsKey(kind))
                    positions.Add(kind, (byte)notch);
            }
            Remember(CarLeverKind.IsolatingCock);
            Remember(CarLeverKind.BrakingMode);
            Remember(CarLeverKind.Retainer);
            if (Main.Settings.ManualEmptyLoaded)
                Remember(CarLeverKind.EmptyLoaded);
        }

        /// <summary>
        /// This game's player moved <paramref name="car"/>'s
        /// <paramref name="kind"/> lever to <paramref name="notch"/>:
        /// remembered for the session as any setting is, with or without the
        /// Multiplayer mod. Without it a rebuilt car (the model turned off and
        /// on, the equipment changed and back, a train coupled to one left to
        /// the game's brake) lost its levers.
        /// </summary>
        public static void RememberLever(TrainCar car, CarLeverKind kind, int notch)
        {
            if (car != null)
                levers.GetOrCreateValue(car)[kind] = (byte)notch;
        }

        /// <summary>Who holds each car's bleed handle from elsewhere, for a joining guest.</summary>
        public static IEnumerable<(TrainCar Car, byte Player)> Holds()
        {
            foreach (var pair in holders)
                foreach (var player in pair.Value)
                    yield return (pair.Key, player);
        }

        // Who holds each car's bleed handle from elsewhere: it drains while anyone does (a review, 2026-10-27: one shared flag
        // let either of two holders' let-go end the other's hold, and a holder leaving the session left it draining).
        private static readonly Dictionary<TrainCar, HashSet<byte>> holders = new Dictionary<TrainCar, HashSet<byte>>();

        // Who holds each engine's remote graduated bail-off from elsewhere, so disconnect releases it cleanly.
        private static readonly Dictionary<TrainCar, HashSet<byte>> bailHolders = new Dictionary<TrainCar, HashSet<byte>>();

        private static void AddBailHolder(TrainCar car, byte player)
        {
            if (car == null)
                return;
            if (!bailHolders.TryGetValue(car, out var set))
                bailHolders[car] = set = new HashSet<byte>();
            set.Add(player);
        }

        private static bool RemoveBailHolder(TrainCar car, byte player)
        {
            if (car == null || !bailHolders.TryGetValue(car, out var set))
                return true;
            set.Remove(player);
            if (set.Count > 0)
                return false;
            bailHolders.Remove(car);
            return true;
        }

        private static void SetHold(TrainCar car, byte player, bool held)
        {
            if (!holders.TryGetValue(car, out var set))
                holders[car] = set = new HashSet<byte>();
            if (held)
                set.Add(player);
            else
                set.Remove(player);
            if (set.Count == 0)
                holders.Remove(car);
            if (car != null && car.brakeSystem != null && BrakeSets.TryGet(car.brakeSystem, out var air))
            {
                air.RemoteReleaseHeld = set.Count > 0;
                air.Touch();
            }
        }

        /// <summary>
        /// A player leaves the session (<paramref name="player"/>; everyone,
        /// when null): their hands come off the bleed handles, sprung filling
        /// strokes, and Angleichen keys. Returns what ended, for the host to
        /// tell its guests. Only on cars <paramref name="where"/> allows, when given.
        /// </summary>
        public static List<NetAction> ReleaseHands(byte? player, Func<TrainCar, bool> where = null)
        {
            var ended = new List<NetAction>();
            foreach (var pair in new List<KeyValuePair<TrainCar, HashSet<byte>>>(holders))
                foreach (var holder in new List<byte>(pair.Value))
                    if ((player == null || holder == player) && (where == null || where(pair.Key)))
                    {
                        SetHold(pair.Key, holder, false);
                        ended.Add(new NetAction(pair.Key, NetActionKind.BleedHold, 0, 0));
                    }
            foreach (var car in TrainBrakeHandle.ReleaseHands(player, where))
                ended.Add(new NetAction(car, NetActionKind.HandleZone, 0, (byte)HandleZone.Travel));
            foreach (var car in AdjustKey.ReleaseHands(player, where))
                ended.Add(new NetAction(car, NetActionKind.Adjust, 0, 0));
            foreach (var pair in new List<KeyValuePair<TrainCar, HashSet<byte>>>(bailHolders))
                foreach (var holder in new List<byte>(pair.Value))
                    if ((player == null || holder == player) && (where == null || where(pair.Key)))
                    {
                        if (RemoveBailHolder(pair.Key, holder))
                            IndependentBailClick.LetGoConsist(pair.Key);
                        ended.Add(new NetAction(pair.Key, NetActionKind.Bail, IndependentBailClick.BailLetGo, 0));
                    }
            return ended;
        }

        /// <summary>
        /// The game resets <paramref name="system"/>'s car for reuse: what the
        /// session held for it goes, so the next car it becomes starts afresh
        /// (a review, 2026-10-27: a reused car took a cut-out setting from the
        /// car it had been, over its own saved one).
        /// </summary>
        public static void Forget(DV.Simulation.Brake.BrakeSystem system)
        {
            var car = system != null ? system.GetComponent<TrainCar>() : null;
            if (car != null)
            {
                levers.Remove(car);
                holders.Remove(car);
                bailHolders.Remove(car);
                hostMirrors.Remove(car);
                AdjustKey.Forget(car);
                TractionCuts.Forget(car);
                CabooseValve.Forget(car);
                Link?.ForgetCar(car);
            }
            TrainBrakeHandle.Forget(system);
        }

        /// <summary>Who holds <paramref name="car"/>'s bleed handle from elsewhere.</summary>
        public static IEnumerable<byte> HoldersOf(TrainCar car) =>
            car != null && holders.TryGetValue(car, out var set) ? new List<byte>(set) : new List<byte>();

        /// <summary>The session ends: what it held is let go.</summary>
        public static void EndSession()
        {
            ReleaseHands(null);
            bailHolders.Clear();
            levers = new ConditionalWeakTable<TrainCar, Dictionary<CarLeverKind, byte>>();
            hostMirrors = new ConditionalWeakTable<TrainCar, BoxedMirror>();
            BrakeSets.ClearHostMirrors();
            HostSettings = null;
            warnedMismatch = null;
        }

        private sealed class BoxedMirror
        {
            public CarBrakeMirror State;
            public double ReceivedAt;
        }

        // Latest validated host brake mirror per car so even a car whose CarAir is created after the first packet gets it immediately.
        private static ConditionalWeakTable<TrainCar, BoxedMirror> hostMirrors = new ConditionalWeakTable<TrainCar, BoxedMirror>();

        /// <summary>Stores and applies a validated host brake mirror for <paramref name="car"/> on a guest.</summary>
        public static bool ApplyHostMirror(TrainCar car, in CarBrakeMirror state)
        {
            if (car == null || !state.IsValid())
                return false;
            var now = BrakeSets.MirrorClock();
            var boxed = hostMirrors.GetOrCreateValue(car);
            boxed.State = state;
            boxed.ReceivedAt = now;
            if (car.brakeSystem != null && BrakeSets.TryGet(car.brakeSystem, out var air))
                return air.ApplyHostMirror(state, now);
            return true;
        }

        // Each car's lever settings in the session, as last set by anyone.
        private static ConditionalWeakTable<TrainCar, Dictionary<CarLeverKind, byte>> levers = new ConditionalWeakTable<TrainCar, Dictionary<CarLeverKind, byte>>();

        /// <summary>Gives <paramref name="air"/>'s car, as its air is built, the session's lever settings and any hold on its bleed.</summary>
        public static void ApplyPending(CarAir air)
        {
            if (air?.Car == null)
                return;
            Link?.OnCarReady(air.Car);
            if (!SimulatedHere(air.Car) && hostMirrors.TryGetValue(air.Car, out var mirror)
                && (!MirrorsExpire || (BrakeSets.MirrorClock() - mirror.ReceivedAt) <= BrakeSets.MirrorStaleSeconds))
                air.ApplyHostMirror(mirror.State, mirror.ReceivedAt);
            if (holders.TryGetValue(air.Car, out var held))
                air.RemoteReleaseHeld = held.Count > 0;
            if (!levers.TryGetValue(air.Car, out var settings))
                return;
            foreach (var pair in settings)
                CarLever.SetLever(air, pair.Key, pair.Value);
        }

        /// <summary>
        /// What players set on <paramref name="car"/> that its game's own sync doesn't carry, as this game has it, its own
        /// hands named as <paramref name="me"/> (a session's ID for this player): the levers, the caboose valve, the handle's
        /// added notch and whose hand set it, who holds the bleed, the Angleichen key or a bail, and the power cut's latch.
        /// What a game that hands the car over leaves the next (DvMp), generalised from Multiplayer's join snapshot.
        /// </summary>
        public static CarControls ControlsOf(TrainCar car, byte me)
        {
            var controls = new CarControls();
            if (car == null)
                return controls;
            var system = car.brakeSystem;
            CarAir air = null;
            var hasAir = system != null && BrakeSets.TryGet(system, out air);
            levers.TryGetValue(car, out var remembered);
            for (var i = 0; i < CarControls.LeverKinds.Length; i++)
            {
                var kind = CarControls.LeverKinds[i];
                var notch = hasAir ? CarLever.LeverNotch(air, kind)
                    : remembered != null && remembered.TryGetValue(kind, out var set) ? set : -1;
                controls.Levers[i] = (sbyte)notch;
            }
            controls.CabooseValve = (byte)Controls.CabooseValve.NotchOf(car);
            if (system != null && (TrainBrakeHandle.TryGetZone(system, out var zone, out var hand) || car.IsLoco))
            {
                controls.HasZone = true;
                controls.Zone = zone;
                controls.ZoneHand = hand == TrainBrakeHandle.LocalHand ? me : hand;
            }
            if (holders.TryGetValue(car, out var bleeding))
                controls.Bleed.AddRange(bleeding);
            if (hasAir && air.LocalReleaseHeld)
                controls.Bleed.Add(me);
            foreach (var (held, player) in AdjustKey.Holds())
                if (held == car)
                    controls.Adjust.Add(player == TrainBrakeHandle.LocalHand ? me : player);
            if (bailHolders.TryGetValue(car, out var bailing))
                controls.Bail.AddRange(bailing);
            if (TractionCuts.TryGetLatch(car, out var cut, out var asked))
            {
                controls.Cut = cut;
                controls.Asked = asked;
            }
            controls.Normalize();
            return controls;
        }

 public static void FollowControls(TrainCar car, CarControls previous, CarControls next, byte me) =>
            Adopt(car, previous, next, me, null);

        /// <summary>
        /// This game takes <paramref name="car"/> over from another (DvMp): its air continues from
        /// <paramref name="saved"/> (<see cref="SavedAir"/>'s entry) and <paramref name="pressures"/>, and its controls
        /// from <paramref name="controls"/>, holders who left the session (not in <paramref name="players"/>) let go.
        /// The car's held power cut holds here from now on.
        /// </summary>
        public static void TakeOver(TrainCar car, CarControls controls, CarBrakeMirror? pressures, JObject saved, byte me, ICollection<byte> players)
        {
            if (car == null)
                return;
            hostMirrors.Remove(car);
            var system = car.brakeSystem;
            if (system != null && BrakeSets.TryGet(system, out var air))
            {
                air.ClearHostMirror();
                air.RestoreFrom(pressures, saved);
            }
            else if (system != null && saved != null)
                SavedAir.Hold(system, saved);
            if (controls != null)
                Adopt(car, ControlsOf(car, me), controls, me, players);
            if (system != null && BrakeSets.TryGet(system, out var built))
                built.Touch();
        }

 public static void HandOver(TrainCar car) => TractionCuts.HandOver(car);

        // Takes the controls next where they differ from previous; holders exactly as next has them but for me, and
        // without anyone not in players when given (a takeover, which also takes the power cut's latch).
        private static void Adopt(TrainCar car, CarControls previous, CarControls next, byte me, ICollection<byte> players)
        {
            if (car == null || next == null)
                return;
            applying = true;
            try
            {
                for (var i = 0; i < CarControls.LeverKinds.Length; i++)
                    if (next.Levers[i] >= 0 && (previous == null || previous.Levers[i] != next.Levers[i]))
                        SetLever(car, CarControls.LeverKinds[i], next.Levers[i]);
                if (previous == null || previous.CabooseValve != next.CabooseValve)
                    Controls.CabooseValve.Set(car, next.CabooseValve);
                if (next.HasZone && (previous == null || !previous.HasZone || previous.Zone != next.Zone || previous.ZoneHand != next.ZoneHand))
                {
                    var hand = next.ZoneHand == me ? TrainBrakeHandle.LocalHand : next.ZoneHand;
                    // A hand that left the session no longer holds a sprung filling stroke.
                    var zone = players != null && hand != TrainBrakeHandle.LocalHand && !players.Contains(hand) && next.Zone == HandleZone.Fill
                        && car.brakeSystem != null && car.brakeSystem.selfLappingController ? HandleZone.Travel : next.Zone;
                    TrainBrakeHandle.SetRemoteZone(car, zone, hand);
                }
                bool Keeps(byte player) => player != me && (players == null || players.Contains(player));

                var bleed = new HashSet<byte>(HoldersOf(car));
                foreach (var player in next.Bleed)
                    if (Keeps(player) && !bleed.Contains(player))
                        SetHold(car, player, true);
                foreach (var player in bleed)
                    if (player != me && (!next.Bleed.Contains(player) || !Keeps(player)))
                        SetHold(car, player, false);

                var adjust = new HashSet<byte>(AdjustKey.HoldersOf(car));
                foreach (var player in next.Adjust)
                    if (Keeps(player) && !adjust.Contains(player))
                        AdjustKey.SetHold(car, player, true);
                foreach (var player in adjust)
                    if (player != me && (!next.Adjust.Contains(player) || !Keeps(player)))
                        AdjustKey.SetHold(car, player, false);

                var bail = bailHolders.TryGetValue(car, out var bailing) ? new HashSet<byte>(bailing) : new HashSet<byte>();
                foreach (var player in next.Bail)
                    if (Keeps(player) && !bail.Contains(player))
                        AddBailHolder(car, player);
                foreach (var player in bail)
                    if (!next.Bail.Contains(player) || !Keeps(player))
                        if (RemoveBailHolder(car, player))
                            IndependentBailClick.LetGoConsist(car);

                if (players != null)
                    TractionCuts.TakeOver(car, next.Cut, next.Asked);
            }
            finally
            {
                applying = false;
            }
        }

        /// <summary>The model settings a host gives its guests: those that change how the air runs, not one player's view of it.</summary>
        internal struct ModelSettings
        {
            public bool Enabled;
            public Equipment Equipment;
            public bool BrakeForceFromCar;
            public BrakingMode FreightMode;
            public bool ManualEmptyLoaded;
            public bool WidenTrainBrakeHandles;
            public bool H6ReleaseSpring;
            public LoadBraking LoadBraking;
            public bool DirectAdmission;
            public bool EveryEngineUsesSetting;
            public float ChargingPressure;
            public bool ShoeFriction;
            public bool DynamicInterlock;
            public bool CarFaults;

            public static ModelSettings From(Settings s) => new ModelSettings
            {
                Enabled = s.Enabled,
                Equipment = s.Equipment,
                BrakeForceFromCar = s.BrakeForceFromCar,
                FreightMode = s.FreightMode,
                ManualEmptyLoaded = s.ManualEmptyLoaded,
                WidenTrainBrakeHandles = s.WidenTrainBrakeHandles,
                H6ReleaseSpring = s.H6ReleaseSpring,
                LoadBraking = s.LoadBraking,
                DirectAdmission = s.DirectAdmission,
                EveryEngineUsesSetting = s.EveryEngineUsesSetting,
                ChargingPressure = s.ChargingPressure,
                ShoeFriction = s.ShoeFriction,
                DynamicInterlock = s.DynamicInterlock,
                CarFaults = s.CarFaults,
            };

            public void To(Settings s)
            {
                s.Enabled = Enabled;
                s.Equipment = Equipment;
                s.BrakeForceFromCar = BrakeForceFromCar;
                s.FreightMode = FreightMode;
                s.ManualEmptyLoaded = ManualEmptyLoaded;
                s.WidenTrainBrakeHandles = WidenTrainBrakeHandles;
                s.H6ReleaseSpring = H6ReleaseSpring;
                s.LoadBraking = LoadBraking;
                s.DirectAdmission = DirectAdmission;
                s.EveryEngineUsesSetting = EveryEngineUsesSetting;
                s.ChargingPressure = ChargingPressure;
                s.ShoeFriction = ShoeFriction;
                s.DynamicInterlock = DynamicInterlock;
                s.CarFaults = CarFaults;
            }

            // These settings are baked into each car's valves when the model is built.
            public bool RequiresRebuild(ModelSettings previous) =>
                Equipment != previous.Equipment || EveryEngineUsesSetting != previous.EveryEngineUsesSetting
                || (Equipment == Equipment.Russian && Mathf.Abs(ChargingPressure - previous.ChargingPressure) >= 0.001f);

            public bool SameAs(ModelSettings o) =>
                Enabled == o.Enabled && Equipment == o.Equipment && BrakeForceFromCar == o.BrakeForceFromCar && FreightMode == o.FreightMode
                && ManualEmptyLoaded == o.ManualEmptyLoaded && WidenTrainBrakeHandles == o.WidenTrainBrakeHandles
                && H6ReleaseSpring == o.H6ReleaseSpring && LoadBraking == o.LoadBraking
                && DirectAdmission == o.DirectAdmission && EveryEngineUsesSetting == o.EveryEngineUsesSetting
                && ShoeFriction == o.ShoeFriction && DynamicInterlock == o.DynamicInterlock && CarFaults == o.CarFaults
                && Mathf.Abs(ChargingPressure - o.ChargingPressure) < 0.001f;
        }

        /// <summary>This player's own model settings while a host's are in use; null otherwise.</summary>
        internal static ModelSettings? OwnSettings { get; private set; }

        /// <summary>The host's authoritative model settings while this player is a guest; null otherwise.</summary>
        internal static ModelSettings? HostSettings { get; private set; }

        // Version and build flavor already warned about in this session, so repeated updates don't spam the warning.
        private static (string Version, string Flavor)? warnedMismatch;

        /// <summary>A guest takes its host's model settings for the session, keeping its own to give back.</summary>
        public static void AdoptHostSettings(ModelSettings host, string hostVersion, string hostFlavor = "")
        {
            var settings = Main.Settings;
            if (settings == null)
                return;
            var mine = ModelSettings.From(settings);
            if (OwnSettings == null)
                OwnSettings = mine;
            HostSettings = host;
            Main.Mod?.Logger.Log($"Host brake equipment: {host.Equipment}, Every engine uses this equipment: {host.EveryEngineUsesSetting}");
            ApplySessionSettings(settings, host);
            var version = Main.Mod?.Info.Version;
            var flavorMismatch = !string.IsNullOrEmpty(hostFlavor) && hostFlavor != Main.BuildFlavor;
            if (hostVersion != version || flavorMismatch)
            {
                var mismatch = (hostVersion ?? "", hostFlavor ?? "");
                if (warnedMismatch != mismatch)
                {
                    warnedMismatch = mismatch;
                    var hostLabel = string.IsNullOrEmpty(hostFlavor) ? hostVersion : $"{hostVersion} ({hostFlavor})";
                    var localLabel = string.IsNullOrEmpty(hostFlavor) ? version : $"{version} ({Main.BuildFlavor})";
                    Notice.Warn($"The host runs Realistic Brakes {hostLabel}, you {localLabel}: brakes may differ");
                }
                else if (!mine.SameAs(host))
                    Notice.Show("Realistic Brakes: using the host's brake settings for this session");
            }
            else if (!mine.SameAs(host))
                Notice.Show("Realistic Brakes: using the host's brake settings for this session");
        }

        /// <summary>Gives back this player's own model settings as the session ends.</summary>
        public static void RestoreOwnSettings()
        {
            HostSettings = null;
            warnedMismatch = null;
            var settings = Main.Settings;
            if (settings == null || OwnSettings == null)
                return;
            var own = OwnSettings.Value;
            OwnSettings = null;
            ApplySessionSettings(settings, own);
        }

        private static void ApplySessionSettings(Settings settings, ModelSettings next)
        {
            var rebuild = next.RequiresRebuild(ModelSettings.From(settings));
            next.To(settings);
            settings.AcceptLoaded();
            if (rebuild)
            {
                // The host's last pressures belong to the valves being replaced (tracker #476).
                hostMirrors = new ConditionalWeakTable<TrainCar, BoxedMirror>();
                BrakeSets.ClearHostMirrors();
                BrakeSets.Invalidate();
                TractionCuts.Reset();
            }
            if (!settings.Enabled)
                TractionCuts.ReleaseAll();
            CarLevers.RefitAll();
        }
    }

    /// <summary>
    /// What players set on one car that its game's own sync doesn't carry (<see cref="Net.ControlsOf"/>), holders by
    /// their session's player IDs.
    /// </summary>
    internal sealed class CarControls
    {
        /// <summary>The car levers, in the order of <see cref="Levers"/>.</summary>
        public static readonly CarLeverKind[] LeverKinds = { CarLeverKind.BrakingMode, CarLeverKind.EmptyLoaded, CarLeverKind.IsolatingCock, CarLeverKind.Retainer };

        /// <summary>Each lever's notch; -1 for a lever the car hasn't.</summary>
        public readonly sbyte[] Levers = { -1, -1, -1, -1 };

        /// <summary>A caboose's valve's notch, 0 closed.</summary>
        public byte CabooseValve;

        /// <summary>Whether the engine's handle has an added-notch state, <see cref="Zone"/>, set by <see cref="ZoneHand"/>.</summary>
        public bool HasZone;

        public HandleZone Zone;

        public byte ZoneHand;

        /// <summary>Who holds the bleed handle, the Angleichen key, or a bail, ascending.</summary>
        public readonly List<byte> Bleed = new List<byte>();

        public readonly List<byte> Adjust = new List<byte>();

        public readonly List<byte> Bail = new List<byte>();

        /// <summary>Whether the engine's power is cut by its brakes, and the throttle its driver asks for meanwhile.</summary>
        public bool Cut;

        public float Asked;

        /// <summary>Holders ascending, each once, so two equal settings encode the same.</summary>
        public void Normalize()
        {
            Sort(Bleed);
            Sort(Adjust);
            Sort(Bail);
        }

        private static void Sort(List<byte> list)
        {
            list.Sort();
            for (var i = list.Count - 1; i > 0; i--)
                if (list[i] == list[i - 1])
                    list.RemoveAt(i);
        }
    }
}
