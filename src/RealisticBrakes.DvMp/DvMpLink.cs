using System;
using System.Collections.Generic;
using System.Diagnostics;
using DvMp.Api;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RealisticBrakes.Core;

namespace RealisticBrakes.Sim
{
 internal sealed class DvMpLink : INetLink
    {
        internal const string RequestChannel = "RealisticBrakes.request";
        internal const string DoneChannel = "RealisticBrakes.done";
        internal const string MirrorChannel = "RealisticBrakes.mirror";
        internal const string ControlsKey = "RealisticBrakes.controls";
        internal const string AirKey = "RealisticBrakes.air";
        internal const string SettingsKey = "RealisticBrakes.settings";

        private const double MirrorInterval = 0.1;
        private const double MirrorHeartbeat = 2.0;
        private const double ControlsSweep = 1.0;

        // The most air states set in one sample: a session's start sets every car's, spread over a second or so.
        private const int AirStatesPerSample = 40;

        private sealed class CarLink
        {
            // Owning: the controls last set, the kept air's pacing, the mirror last sent, and the sample's number.
            public byte[] PublishedControls;
            public AirStatePacer Air = new AirStatePacer();
            public bool HasSent;
            public CarBrakeMirror Sent;
            public uint Sample;

            public CarControls Followed;
            public bool HasStreamed;
            public uint Streamed;
            public CarBrakeMirror StreamedState;
        }

        private readonly Dictionary<TrainCar, CarLink> cars = new Dictionary<TrainCar, CarLink>();
        private readonly MirrorStreamOrder order = new MirrorStreamOrder();
        private readonly List<WireMirror> batch = new List<WireMirror>();
        private readonly List<WireMirror> received = new List<WireMirror>();
        private double lastSampleAt = double.NegativeInfinity;
        private double lastHeartbeatAt = double.NegativeInfinity;
        private double lastSweepAt = double.NegativeInfinity;

        /// <summary>Monotonic clock in seconds.</summary>
        internal Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>Links the mod to DvMp's sessions, as they start and stop.</summary>
        public static void Start()
        {
            var link = new DvMpLink();
            Net.Link = link;
            DvMpApi.RegisterHandler(RequestChannel, link.OnRequest);
            DvMpApi.RegisterHandler(DoneChannel, link.OnDone);
            DvMpApi.RegisterHandler(MirrorChannel, link.OnMirror);
            DvMpApi.SessionStarted += link.OnSessionStarted;
            DvMpApi.SessionEnded += link.OnSessionEnded;
            DvMpApi.PlayerLeft += link.OnPlayerLeft;
            DvMpApi.SimulationChanged += link.OnSimulationChanged;
            DvMpApi.SimulationEnding += link.OnSimulationEnding;
            DvMpApi.CarStateChanged += link.OnCarStateChanged;
            DvMpApi.WorldStateChanged += link.OnWorldStateChanged;
            if (DvMpApi.InSession)
                link.OnSessionStarted();
        }

        /// <summary>A guest's model settings are the host's.</summary>
        public bool IsGuest => DvMpApi.IsGuest;

        public bool SimulatesHere(TrainCar car) => DvMpApi.IsSimulatedHere(car);

        public bool MirrorsExpire => false;

        private static byte Me => DvMpApi.LocalPlayerId;

        private CarLink Of(TrainCar car)
        {
            if (!cars.TryGetValue(car, out var link))
                cars[car] = link = new CarLink();
            return link;
        }

        public void Report(NetAction action)
        {
            var car = action.Car;
            if (!DvMpApi.InSession || car == null || !DvMpApi.TryGetNetId(car, out var id))
                return;
            var wire = new WireAction { Car = id, Kind = action.Kind, Sub = action.Sub, Value = action.Value, Player = Me };
            if (SimulatesHere(car))
            {
                DvMpApi.SendToOthers(DoneChannel, DvMpWire.Action(wire, request: false));
                PublishControls(car, Of(car), force: false);
            }
            else
                DvMpApi.SendToOwner(car, RequestChannel, DvMpWire.Action(wire, request: true));
        }

        public void NotifyHostSettingsChanged() => PublishSettings();

        public void Tick()
        {
            if (!DvMpApi.InSession)
                return;
            var now = Clock();
            if (now - lastSampleAt < MirrorInterval)
                return;
            lastSampleAt = now;
            var heartbeat = now - lastHeartbeatAt >= MirrorHeartbeat;
            if (heartbeat)
                lastHeartbeatAt = now;
            var sweep = now - lastSweepAt >= ControlsSweep;
            if (sweep)
            {
                lastSweepAt = now;
                Prune();
            }
            var others = DvMpApi.Players.Count > 1;
            var airBudget = AirStatesPerSample;
            batch.Clear();
            foreach (var set in Trainset.allSets)
                foreach (var car in set.cars)
                {
                    if (car == null || car.brakeSystem == null || !SimulatesHere(car) || !DvMpApi.TryGetNetId(car, out var id))
                        continue;
                    var link = Of(car);
                    if (sweep)
                        PublishControls(car, link, force: false);
                    if (!Main.Active || !BrakeSets.TryGet(car.brakeSystem, out var air))
                        continue;
                    var state = air.CaptureHostMirror();
                    if (!state.IsValid())
                        continue;
                    link.Sample = unchecked(link.Sample + 1);
                    if (others && (heartbeat || !link.HasSent || state.DiffersFrom(link.Sent)))
                    {
                        link.HasSent = true;
                        link.Sent = state;
                        batch.Add(new WireMirror { Car = id, Sample = link.Sample, State = state });
                    }
                    if (airBudget > 0 && link.Air.Due(state, now))
                    {
                        airBudget--;
                        SetAir(car, link, air, state);
                    }
                }
            for (var start = 0; start < batch.Count;)
            {
                var message = DvMpWire.Mirrors(batch, start, out var taken);
                DvMpApi.SendToOthers(MirrorChannel, message, reliable: false);
                start += taken;
            }
        }

        public void OnCarReady(TrainCar car)
        {
        }

        public void ForgetCar(TrainCar car)
        {
            if (car == null)
                return;
            cars.Remove(car);
            if (DvMpApi.TryGetNetId(car, out var id))
                order.Forget(id);
        }

        private void OnSessionStarted()
        {
            cars.Clear();
            order.Clear();
            lastSampleAt = lastHeartbeatAt = lastSweepAt = double.NegativeInfinity;
            if (DvMpApi.IsHost)
                PublishSettings();
            else
                AdoptSettings();
            foreach (var set in Trainset.allSets)
                foreach (var car in set.cars)
                    if (car != null && !SimulatesHere(car))
                    {
                        FollowControls(car, Of(car));
                        FollowAir(car, Of(car), withSaved: true);
                    }
        }

        private void OnSessionEnded()
        {
            cars.Clear();
            order.Clear();
            Net.EndSession();
            Net.RestoreOwnSettings();
        }

        // A player left: their hands come off the cars this game settles; another game settles its own.
        private void OnPlayerLeft(byte player)
        {
            var touched = new HashSet<TrainCar>();
            foreach (var ended in Net.ReleaseHands(player, SimulatesHere))
                if (ended.Car != null)
                    touched.Add(ended.Car);
            foreach (var car in touched)
                PublishControls(car, Of(car), force: false);
        }

        private void OnSimulationChanged(TrainCar car, bool here)
        {
            if (car == null)
                return;
            if (here)
                TakeOver(car);
            else
                HandOver(car);
        }

        private void OnSimulationEnding(TrainCar car)
        {
            if (car == null)
                return;
            var link = Of(car);
            if (car.brakeSystem != null && Main.Active && BrakeSets.TryGet(car.brakeSystem, out var air))
            {
                var state = air.CaptureHostMirror();
                if (state.IsValid())
                {
                    link.Sample = unchecked(link.Sample + 1);
                    SetAir(car, link, air, state);
                }
            }
            PublishControls(car, link, force: true);
        }

        private void TakeOver(TrainCar car)
        {
            var link = Of(car);
            CarControls controls = null;
            if (DvMpApi.TryGetCarState(car, ControlsKey, out var controlBytes))
                DvMpWire.TryReadControls(controlBytes, out controls);
            WireAir kept = null;
            if (DvMpApi.TryGetCarState(car, AirKey, out var airBytes))
                DvMpWire.TryReadAir(airBytes, out kept);
            var hasKept = kept != null;
            var keptSample = hasKept ? kept.Sample : 0u;
            CarBrakeMirror? pressures = null;
            if (MirrorSamples.StreamIsNewer(link.Streamed, link.HasStreamed, keptSample, hasKept))
                pressures = link.StreamedState;
            else if (hasKept)
                pressures = kept.State;
            var players = new HashSet<byte>();
            foreach (var player in DvMpApi.Players)
                players.Add(player.Id);
            Net.TakeOver(car, controls, pressures, hasKept ? Parse(kept.Saved) : null, Me, players);
            link.Sample = MirrorSamples.Next(link.Streamed, link.HasStreamed, keptSample, hasKept);
            link.HasStreamed = false;
            link.Followed = null;
            link.HasSent = false;
            link.PublishedControls = null;
            link.Air = new AirStatePacer();
            if (DvMpApi.TryGetNetId(car, out var id))
                order.Forget(id);
            PublishControls(car, link, force: true);
            if (car.brakeSystem != null && Main.Active && BrakeSets.TryGet(car.brakeSystem, out var air))
            {
                var state = air.CaptureHostMirror();
                if (state.IsValid())
                    SetAir(car, link, air, state);
            }
        }

        private void HandOver(TrainCar car)
        {
            var link = Of(car);
            Net.HandOver(car);
            link.Followed = Net.ControlsOf(car, Me);
            link.HasStreamed = false;
            link.HasSent = false;
            link.PublishedControls = null;
        }

        private void OnCarStateChanged(TrainCar car, string key, byte by)
        {
            if (car == null || SimulatesHere(car))
                return;
            if (key == ControlsKey)
                FollowControls(car, Of(car));
            else if (key == AirKey)
                FollowAir(car, Of(car), withSaved: false);
        }

        private void FollowControls(TrainCar car, CarLink link)
        {
            if (!DvMpApi.TryGetCarState(car, ControlsKey, out var bytes) || !DvMpWire.TryReadControls(bytes, out var controls))
                return;
            Net.FollowControls(car, link.Followed, controls, Me);
            link.Followed = controls;
        }

        private void FollowAir(TrainCar car, CarLink link, bool withSaved)
        {
            if (!DvMpApi.TryGetCarState(car, AirKey, out var bytes) || !DvMpWire.TryReadAir(bytes, out var kept))
                return;
            if (withSaved && car.brakeSystem != null && Main.Active && BrakeSets.TryGet(car.brakeSystem, out var air))
            {
                var saved = Parse(kept.Saved);
                if (saved != null)
                    air.RestoreFrom(null, saved);
            }
            if (!link.HasStreamed)
                Net.ApplyHostMirror(car, kept.State);
        }

        private void OnWorldStateChanged(string key)
        {
            if (key == SettingsKey && DvMpApi.IsGuest)
                AdoptSettings();
        }

        // An action of a player (the sender, or the one named in a request passed on) on a car this game settles.
        private void OnRequest(byte sender, byte[] payload)
        {
            if (!DvMpWire.TryReadAction(payload, request: true, out var wire) || !DvMpApi.TryGetCar(wire.Car, out var car) || car == null)
                return;
            if (!wire.Resent)
                wire.Player = sender;
            if (!SimulatesHere(car))
            {
                if (!wire.Resent)
                {
                    wire.Resent = true;
                    DvMpApi.SendToOwner(car, RequestChannel, DvMpWire.Action(wire, request: true));
                }
                return;
            }
            // This game's own, passed back to it as it took the car over: done here already.
            if (wire.Player != Me)
                Net.Apply(new NetAction(car, wire.Kind, wire.Sub, wire.Value), wire.Player);
            wire.Resent = false;
            DvMpApi.SendToOthers(DoneChannel, DvMpWire.Action(wire, request: false));
            PublishControls(car, Of(car), force: false);
        }

        private void OnDone(byte sender, byte[] payload)
        {
            if (!DvMpWire.TryReadAction(payload, request: false, out var wire) || !DvMpApi.TryGetCar(wire.Car, out var car) || car == null)
                return;
            // This game settles the car now: what it does stands.
            if (SimulatesHere(car))
                return;
            var own = wire.Player == Me;
            // A bail is an event, already done here by its own player.
            if (own && wire.Kind == NetActionKind.Bail)
                return;
            Net.Apply(new NetAction(car, wire.Kind, wire.Sub, wire.Value), wire.Player, own);
        }

        private void OnMirror(byte sender, byte[] payload)
        {
            if (!DvMpWire.TryReadMirrors(payload, received))
                return;
            foreach (var entry in received)
            {
                if (!entry.State.IsValid() || !DvMpApi.TryGetCar(entry.Car, out var car) || car == null)
                    continue;
                if (!DvMpApi.TryGetOwner(car, out var owner) || owner != sender || SimulatesHere(car))
                    continue;
                if (!order.Accept(entry.Car, sender, entry.Sample))
                    continue;
                var link = Of(car);
                link.HasStreamed = true;
                link.Streamed = entry.Sample;
                link.StreamedState = entry.State;
                Net.ApplyHostMirror(car, entry.State);
            }
        }

        private void PublishControls(TrainCar car, CarLink link, bool force)
        {
            var bytes = DvMpWire.Controls(Net.ControlsOf(car, Me));
            if (!force && link.PublishedControls != null && Same(bytes, link.PublishedControls))
                return;
            if (DvMpApi.SetCarState(car, ControlsKey, bytes))
                link.PublishedControls = bytes;
        }

        private void SetAir(TrainCar car, CarLink link, CarAir air, in CarBrakeMirror state)
        {
            var saved = SavedAir.Write(air.Brake);
            var kept = new WireAir { Sample = link.Sample, State = state, Saved = saved != null ? saved.ToString(Formatting.None) : "" };
            if (DvMpApi.SetCarState(car, AirKey, DvMpWire.Air(kept)))
                link.Air.Kept(state, Clock());
        }

        private void PublishSettings()
        {
            if (!DvMpApi.IsHost || Main.Settings == null)
                return;
            DvMpApi.SetWorldState(SettingsKey, DvMpWire.Settings(new WireSettings
            {
                Version = Main.Mod?.Info.Version ?? "",
                Flavor = Main.BuildFlavor,
                Settings = Net.ModelSettings.From(Main.Settings),
            }));
        }

        private static void AdoptSettings()
        {
            if (DvMpApi.TryGetWorldState(SettingsKey, out var bytes) && DvMpWire.TryReadSettings(bytes, out var host))
                Net.AdoptHostSettings(host.Settings, host.Version, host.Flavor);
        }

        // Cars the game has destroyed come off the list.
        private void Prune()
        {
            List<TrainCar> gone = null;
            foreach (var car in cars.Keys)
                if (car == null)
                    (gone ?? (gone = new List<TrainCar>())).Add(car);
            if (gone != null)
                foreach (var car in gone)
                    cars.Remove(car);
        }

        private static JObject Parse(string saved)
        {
            if (string.IsNullOrEmpty(saved))
                return null;
            try
            {
                return JObject.Parse(saved);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (var i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }
    }
}
