using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DV.Utils;
using HarmonyLib;
using MPAPI;
using MPAPI.Interfaces;
using MPAPI.Interfaces.Packets;
using RealisticBrakes.Controls;
using RealisticBrakes.Core;

namespace RealisticBrakes.Sim
{
    /// <summary>
    /// The Multiplayer mod's session, through its API (MultiplayerAPI.dll,
    /// which that mod ships; this class is touched only when it's loaded, so
    /// the mod runs without it).
    /// <list type="bullet">
    /// <item>The host settles every state: a guest's action goes to the host,
    /// which does it, numbers it in its own order, and sends it to every
    /// guest, its sender too, so all end where the host does (a review,
    /// 2026-10-27, found two players' crossing moves leaving them apart). A
    /// bail, an event its sender has done, goes to the others only. The
    /// host's own actions go to every guest in the same order.</item>
    /// <item>The API sends reliable packets unordered, so each carries a
    /// sequence number, and a state older than one already seen for the same
    /// control is dropped: on the host, by each guest's own numbers; on a
    /// guest, by the host's. Both bleed handles and Angleichen (<c>Adjust</c>)
    /// holds are tracked per holder.</item>
    /// <item>A joining guest gets, in one <see cref="JoinPacket"/>, the host's
    /// version, build flavor (<c>public</c> or <c>test</c>, appended optionally
    /// for wire compatibility), model settings, and every car's settled states:
    /// lever settings, handles' added notches, and the whole set of each bleed
    /// and Angleichen holder so stale holds are cleared too. Until the snapshot
    /// arrives, the guest keeps what it hears, then applies what is newer than
    /// the snapshot in order (a review, 2026-10-27: a let-go heard before the
    /// car was there was lost, and the older hold heard after it stuck). If no
    /// snapshot arrives within 15 s after the guest finishes world streaming
    /// and multiplayer world sync (<see cref="WorldStreamingInit"/> present
    /// and loaded, and <see cref="LoadingScreenManager.IsLoading"/> false),
    /// the guest warns once, flushes queued early actions in sequence order,
    /// and still safely applies a late snapshot.</item>
    /// <item>Mid-session host model-setting changes propagate via
    /// <see cref="SettingsPacket"/> only to guests that acknowledged a newer
    /// host's <see cref="JoinPacket"/>, so older hosts and older guests never
    /// receive an unregistered packet type.</item>
    /// <item>A player leaving takes their hands off bleed handles, sprung
    /// filling strokes, and Angleichen keys, and the host tells its guests;
    /// their sequence numbers and capability tracking go with them, as the
    /// next player may take their ID.</item>
    /// </list>
    /// </summary>
    internal sealed class MultiplayerLink : INetLink
    {
        // The host's player ID when it has no client.
        private const byte Host = 0;

        // How long a guest waits for the host's join snapshot after world load before falling back to live updates.
        private const double JoinTimeoutSeconds = 15.0;

        // How often the host samples changed car brake states for mirror-capable guests, and full heartbeat interval, in s.
        private const double MirrorIntervalSeconds = 0.1;
        private const double MirrorHeartbeatSeconds = 1.0;

        internal const byte SyncCapMirror = 1 << 0;
        internal const byte SyncCapValveState = 1 << 2;
        internal const byte LocalSyncCaps = SyncCapMirror | SyncCapValveState;

        private uint sequence;
        private uint mirrorSequence;
        private double lastMirrorAt = double.NegativeInfinity;
        private double lastMirrorHeartbeatAt = double.NegativeInfinity;

        // Monotonic clock in seconds; overridden only by adapter checks to verify timeout expiry without sleeping.
        internal Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        // Reads SingletonBehaviour<WorldStreamingInit>._instance without calling Instance (which logs a warning when null in the main menu).
        private static readonly AccessTools.FieldRef<WorldStreamingInit> worldStreamingInstance =
            AccessTools.StaticFieldRefAccess<WorldStreamingInit>(AccessTools.Field(typeof(SingletonBehaviour<WorldStreamingInit>), "_instance"));

        // Whether the guest is in the loaded world AND DV Multiplayer's loading screen has been dismissed
        // (DV Multiplayer holds LoadingScreenManager.IsLoading true through SyncWorldState until the host sends
        // ClientboundRemoveLoadingScreenPacket alongside OnPlayerReady, even if the host lacks this mod).
        // WorldStreamingInit.IsLoaded returns true in the main menu when _instance is null, so _instance != null is required.
        internal Func<bool> IsClientReady { get; set; } = DefaultClientReady;

        private static bool DefaultClientReady() =>
            worldStreamingInstance() != null
            && WorldStreamingInit.IsLoaded
            && !LoadingScreenManager.IsLoading;

        // On the host: the newest sequence number from each guest for each car's control, in that guest's numbering.
        private readonly Dictionary<(byte Sender, ushort NetId, byte Kind, byte Sub), uint> fromGuests = new Dictionary<(byte, ushort, byte, byte), uint>();

        // On the host: per-holder graduated bail ordering so delayed heartbeats after let-go never reinstate remote hold.
        private readonly BailOrderTracker hostBailOrder = new BailOrderTracker();

        // On the host: guests that acknowledged a JoinPacket carrying a build flavor and therefore have SettingsPacket registered.
        private readonly HashSet<byte> settingsCapable = new HashSet<byte>();

        // On the host: guests that advertised BrakeMirrorPacket support in their SettingsPacket ack.
        private readonly Dictionary<byte, byte> mirrorCaps = new Dictionary<byte, byte>();
        private readonly Dictionary<ushort, CarBrakeMirror> lastMirrored = new Dictionary<ushort, CarBrakeMirror>();

        // On the host: sequence number when JoinPacket was sent to each guest, and when host model settings last changed.
        private readonly Dictionary<byte, uint> joinSentAt = new Dictionary<byte, uint>();
        private bool hasSettingsChanged;
        private uint settingsChangedAt;

        // On a guest: the newest of the host's sequence numbers for each car's control; a bleed or Angleichen hold's for each holder.
        private readonly Dictionary<(ushort NetId, byte Kind, byte Sub, byte Holder), uint> fromHost = new Dictionary<(ushort, byte, byte, byte), uint>();

        // On a guest: per-holder graduated bail ordering, out-of-order brake mirror guard, and unresolved late-car state store.
        private readonly BailOrderTracker guestBailOrder = new BailOrderTracker();
        private readonly BrakeMirrorOrder mirrorOrder = new BrakeMirrorOrder();
        // OnCarReady still delivers late cars after the initial polling window.
        private readonly Dictionary<ushort, double> pollUntil = new Dictionary<ushort, double>();
        private double nextPoll;
        private readonly PendingNetStateStore<ActionPacket> pendingStates = new PendingNetStateStore<ActionPacket>();

        // Remembered NetId<->TrainCar bindings so ForgetCar can still clear state even after Multiplayer removes its reverse lookup,
        // last known GUID per NetId so replacement cars clear stale watermarks, and per-NetId sequence floor on guests.
        private readonly Dictionary<TrainCar, ushort> knownNetIdByCar = new Dictionary<TrainCar, ushort>();
        private readonly Dictionary<ushort, TrainCar> knownCarByNetId = new Dictionary<ushort, TrainCar>();
        private readonly Dictionary<ushort, Guid> lastGuidByNetId = new Dictionary<ushort, Guid>();
        private readonly Dictionary<ushort, uint> carResetFloor = new Dictionary<ushort, uint>();
        private bool hasHighestHostSeq;
        private uint highestHostSeq;

        // Testable car lookup hooks (defaulting to MultiplayerAPI.Instance).
        internal Func<ushort, (bool Found, TrainCar Car)> ResolveCar { get; set; } = DefaultResolveCar;
        internal Func<TrainCar, (bool Found, ushort NetId)> ResolveNetId { get; set; } = DefaultResolveNetId;

        private static (bool, TrainCar) DefaultResolveCar(ushort netId) =>
            TryGetCar(netId, out var car) ? (true, car) : (false, null);

        private static (bool, ushort) DefaultResolveNetId(TrainCar car) =>
            TryGetNetId(car, out var netId) ? (true, netId) : (false, (ushort)0);

        // The server whose players' comings and goings are followed, so a restart doesn't follow them twice.
        private IServer followed;

        // On a guest: whether the host's snapshot has come (or wait timed out), its sequence number (what it covers), and the
        // newest state heard before it for each control, so nothing newer is lost however long the wait (a review, 2026-10-27:
        // a capped list dropped the newest). A bail heard before is past.
        private bool joined;
        private bool waitingForJoin;
        private bool snapshotReceived;
        private bool joinTimedOut;
        private double waitingSince = double.NaN;
        private bool hasSnapshot;
        private uint snapshot;
        private bool hasSettings;
        private uint settingsSequence;
        private readonly Dictionary<(ushort NetId, byte Kind, byte Sub, byte Holder), ActionPacket> early = new Dictionary<(ushort, byte, byte, byte), ActionPacket>();

        private static bool Newer(uint a, uint b) => BrakeMirrorOrder.Newer(a, b);
        private static int CompareSerial(uint a, uint b) => a == b ? 0 : Newer(a, b) ? 1 : -1;
        private static bool IsCarReady(TrainCar car) => car != null && car.brakeSystem != null;

        private void NoteHostSeq(uint seq)
        {
            if (!hasHighestHostSeq || Newer(seq, highestHostSeq))
            {
                hasHighestHostSeq = true;
                highestHostSeq = seq;
            }
        }

        private bool BelowResetFloor(ushort netId, uint seq) =>
            carResetFloor.TryGetValue(netId, out var floor) && !Newer(seq, floor);

        private static bool MatchesCarGuid(Guid packetGuid, TrainCar car)
        {
            if (packetGuid == Guid.Empty)
                return true;
            var expected = GuidOf(car);
            return expected.HasValue && expected.Value == packetGuid;
        }

        private void ClearFromHostAndEarly(ushort netId)
        {
            foreach (var key in fromHost.Keys.Where(k => k.NetId == netId).ToList())
                fromHost.Remove(key);
            foreach (var key in early.Keys.Where(k => k.NetId == netId).ToList())
                early.Remove(key);
        }

        private void ClearPerCarHostState(ushort netId)
        {
            pendingStates.ForgetCar(netId);
            pollUntil.Remove(netId);
            guestBailOrder.ForgetCar(netId);
            hostBailOrder.ForgetCar(netId);
            lastMirrored.Remove(netId);
            ClearFromHostAndEarly(netId);
        }

        private void TrackKnownCar(ushort netId, TrainCar car)
        {
            if (car == null)
                return;
            var guid = GuidOf(car);
            if (knownCarByNetId.TryGetValue(netId, out var previous) && !ReferenceEquals(previous, car))
            {
                knownNetIdByCar.Remove(previous);
                ClearPerCarHostState(netId);
            }
            else if (guid.HasValue && lastGuidByNetId.TryGetValue(netId, out var prevGuid) && prevGuid != guid.Value)
            {
                // A different car GUID took over this NetId after despawn: drop stale per-control watermarks
                // while letting ApplyPendingForCar filter queued entries by CarGuid.
                guestBailOrder.ForgetCar(netId);
                hostBailOrder.ForgetCar(netId);
                lastMirrored.Remove(netId);
                ClearFromHostAndEarly(netId);
            }
            if (knownNetIdByCar.TryGetValue(car, out var oldNetId) && oldNetId != netId)
                if (knownCarByNetId.TryGetValue(oldNetId, out var oldCar) && ReferenceEquals(oldCar, car))
                    knownCarByNetId.Remove(oldNetId);
            knownCarByNetId[netId] = car;
            knownNetIdByCar[car] = netId;
            if (guid.HasValue)
                lastGuidByNetId[netId] = guid.Value;
        }

        private bool TryFindNetId(TrainCar car, out ushort netId)
        {
            if (car != null && knownNetIdByCar.TryGetValue(car, out netId))
                return true;
            var resolved = ResolveNetId(car);
            if (resolved.Found)
            {
                netId = resolved.NetId;
                return true;
            }
            netId = 0;
            return false;
        }

        /// <summary>Links the mod to the Multiplayer mod's sessions, as they start and stop.</summary>
        public static void Start()
        {
            var link = new MultiplayerLink();
            Net.Link = link;
            MultiplayerAPI.ServerStarted += link.OnServerStarted;
            MultiplayerAPI.ClientStarted += link.OnClientStarted;
            MultiplayerAPI.ServerStopped += link.OnStopped;
            MultiplayerAPI.ClientStopped += link.OnStopped;
            if (MultiplayerAPI.Server != null)
                link.OnServerStarted(MultiplayerAPI.Server);
            if (MultiplayerAPI.Client != null)
                link.OnClientStarted(MultiplayerAPI.Client);
        }

        public bool IsGuest => MultiplayerAPI.Server == null && MultiplayerAPI.Client != null && MultiplayerAPI.Client.IsConnected;

        // The host runs every car's air; a guest follows it.
        public bool SimulatesHere(TrainCar car) => !IsGuest;

        // A guest whose host mirror lapses runs its own model until the next one comes.
        public bool MirrorsExpire => true;

        private static byte LocalPlayer => MultiplayerAPI.Client != null ? MultiplayerAPI.Client.PlayerId : Host;

        public void Report(NetAction action)
        {
            if (!TryGetNetId(action.Car, out var netId))
                return;
            var packet = new ActionPacket
            {
                NetId = netId,
                Kind = (byte)action.Kind,
                Sub = action.Sub,
                Value = action.Value,
                Player = LocalPlayer,
                Sequence = unchecked(++sequence),
                CarGuid = GuidOf(action.Car) ?? Guid.Empty,
            };
            var server = MultiplayerAPI.Server;
            var client = MultiplayerAPI.Client;
            if (server != null)
                server.SendSerializablePacketToAll(packet, true, true);
            else if (client != null && client.IsConnected)
            {
                if (!joined)
                    CheckJoinTimeout();
                client.SendSerializablePacketToServer(packet);
            }
        }

        public void NotifyHostSettingsChanged()
        {
            var server = MultiplayerAPI.Server;
            if (server == null || Main.Settings == null)
                return;
            var packet = SettingsPacket.Local(unchecked(++sequence));
            hasSettingsChanged = true;
            settingsChangedAt = packet.Sequence;
            if (settingsCapable.Count == 0)
                return;
            foreach (var player in server.Players)
                if (player != null && ShouldSendSettingsTo(player.PlayerId, player.IsHost))
                    server.SendSerializablePacketToPlayer(packet, player, true);
        }

        public void Tick()
        {
            CheckJoinTimeout();
            if (MultiplayerAPI.Server != null)
                BroadcastBrakeMirrors();
            else if (pollUntil.Count > 0)
            {
                var now = Clock();
                if (now >= nextPoll)
                {
                    nextPoll = now + 0.5;
                    FlushPendingStates();
                }
            }
        }

        public void OnCarReady(TrainCar car)
        {
            if (!IsCarReady(car) || MultiplayerAPI.Server != null)
                return;
            var resolved = ResolveNetId(car);
            if (!resolved.Found)
                return;
            TrackKnownCar(resolved.NetId, car);
            ApplyPendingForCar(resolved.NetId, car);
        }

        public void ForgetCar(TrainCar car)
        {
            if (car == null)
                return;
            var foundNetId = TryFindNetId(car, out var netId);
            knownNetIdByCar.Remove(car);
            if (foundNetId)
            {
                if (knownCarByNetId.TryGetValue(netId, out var current) && ReferenceEquals(current, car))
                    knownCarByNetId.Remove(netId);
                ClearPerCarHostState(netId);
                if (hasHighestHostSeq)
                    carResetFloor[netId] = highestHostSeq;
            }
        }

        internal bool ShouldSendSettingsTo(byte playerId, bool isHost) =>
            !isHost && settingsCapable.Contains(playerId);

        internal bool ShouldSendMirrorTo(byte playerId, bool isHost) =>
            !isHost && mirrorCaps.ContainsKey(playerId);

        internal bool SendValveStateTo(byte playerId) =>
            mirrorCaps.TryGetValue(playerId, out var caps) && (caps & SyncCapValveState) != 0;

        internal static bool ShouldAckJoin(JoinPacket packet) =>
            packet != null && !string.IsNullOrEmpty(packet.Flavor);

        internal bool TryRecordSettingsAck(byte playerId, out uint catchUpSequence) =>
            TryRecordSettingsAckWithCaps(playerId, 0, out catchUpSequence);

        internal bool TryRecordSettingsAckWithCaps(byte playerId, byte syncCaps, out uint catchUpSequence)
        {
            settingsCapable.Add(playerId);
            if ((syncCaps & SyncCapMirror) != 0)
                mirrorCaps[playerId] = syncCaps;
            else
                mirrorCaps.Remove(playerId);
            var changed = hasSettingsChanged || settingsChangedAt != 0;
            if (changed && (!joinSentAt.TryGetValue(playerId, out var sentAt) || Newer(settingsChangedAt, sentAt)))
            {
                catchUpSequence = settingsChangedAt;
                return true;
            }
            catchUpSequence = 0;
            return false;
        }

        internal void ForgetGuest(byte player)
        {
            settingsCapable.Remove(player);
            mirrorCaps.Remove(player);
            hostBailOrder.ForgetHolder(player);
            joinSentAt.Remove(player);
            foreach (var key in fromGuests.Keys.Where(k => k.Sender == player).ToList())
                fromGuests.Remove(key);
        }

        private void OnServerStarted(IServer server)
        {
            fromGuests.Clear();
            hostBailOrder.Clear();
            settingsCapable.Clear();
            mirrorCaps.Clear();
            lastMirrored.Clear();
            knownNetIdByCar.Clear();
            knownCarByNetId.Clear();
            lastGuidByNetId.Clear();
            carResetFloor.Clear();
            hasHighestHostSeq = false;
            highestHostSeq = 0;
            lastMirrorAt = double.NegativeInfinity;
            lastMirrorHeartbeatAt = double.NegativeInfinity;
            joinSentAt.Clear();
            hasSettingsChanged = false;
            settingsChangedAt = 0;
            if (ReferenceEquals(server, followed))
                return;
            followed = server;
            server.RegisterSerializablePacket<ActionPacket>(OnServerAction);
            server.RegisterSerializablePacket<SettingsPacket>(OnServerSettingsAck);
            server.OnPlayerReady += player =>
            {
                var joinSeq = sequence;
                joinSentAt[player.PlayerId] = joinSeq;
                server.SendSerializablePacketToPlayer(JoinPacket.Local(joinSeq, LocalPlayer), player);
            };
            server.OnPlayerDisconnected += player => OnPlayerLeft(server, player.PlayerId);
        }

        // A newer guest's reply after receiving JoinPacket with a build flavor: it has SettingsPacket registered.
        private void OnServerSettingsAck(SettingsPacket packet, IPlayer sender)
        {
            if (packet == null || packet.Malformed)
                return;
            if (sender == null)
                return;
            if (TryRecordSettingsAckWithCaps(sender.PlayerId, packet?.SyncCaps ?? 0, out var catchUp))
                MultiplayerAPI.Server?.SendSerializablePacketToPlayer(SettingsPacket.Local(catchUp), sender, true);
        }

        private void OnPlayerLeft(IServer server, byte player)
        {
            ForgetGuest(player);
            // The guests hear the hands come off too.
            foreach (var action in Net.ReleaseHands(player))
                if (TryFindNetId(action.Car, out var netId))
                    server.SendSerializablePacketToAll(new ActionPacket
                    {
                        NetId = netId,
                        Kind = (byte)action.Kind,
                        Sub = action.Sub,
                        Value = action.Value,
                        Player = player,
                        Sequence = unchecked(++sequence),
                        CarGuid = GuidOf(action.Car) ?? Guid.Empty,
                    }, true, true);
        }

        private void OnClientStarted(IClient client)
        {
            BeginClientWait();
            client.RegisterSerializablePacket<ActionPacket>(OnClientAction);
            client.RegisterSerializablePacket<JoinPacket>(OnJoin);
            client.RegisterSerializablePacket<SettingsPacket>(OnSettings);
            client.RegisterSerializablePacket<BrakeMirrorPacket>(OnBrakeMirror);
        }

        internal void BeginClientWait()
        {
            fromHost.Clear();
            guestBailOrder.Clear();
            mirrorOrder.Clear();
            pendingStates.Clear();
            pollUntil.Clear();
            nextPoll = 0;
            knownNetIdByCar.Clear();
            knownCarByNetId.Clear();
            lastGuidByNetId.Clear();
            carResetFloor.Clear();
            hasHighestHostSeq = false;
            highestHostSeq = 0;
            BrakeSets.ClearHostMirrors();
            joined = false;
            waitingForJoin = true;
            snapshotReceived = false;
            joinTimedOut = false;
            waitingSince = double.NaN;
            hasSnapshot = false;
            snapshot = 0;
            hasSettings = false;
            settingsSequence = 0;
            early.Clear();
        }

        private void OnStopped()
        {
            fromGuests.Clear();
            fromHost.Clear();
            hostBailOrder.Clear();
            guestBailOrder.Clear();
            mirrorOrder.Clear();
            pendingStates.Clear();
            pollUntil.Clear();
            nextPoll = 0;
            knownNetIdByCar.Clear();
            knownCarByNetId.Clear();
            lastGuidByNetId.Clear();
            carResetFloor.Clear();
            hasHighestHostSeq = false;
            highestHostSeq = 0;
            settingsCapable.Clear();
            mirrorCaps.Clear();
            lastMirrored.Clear();
            lastMirrorAt = double.NegativeInfinity;
            lastMirrorHeartbeatAt = double.NegativeInfinity;
            joinSentAt.Clear();
            hasSettingsChanged = false;
            settingsChangedAt = 0;
            joined = false;
            waitingForJoin = false;
            snapshotReceived = false;
            joinTimedOut = false;
            waitingSince = double.NaN;
            hasSnapshot = false;
            snapshot = 0;
            hasSettings = false;
            settingsSequence = 0;
            early.Clear();
            Net.EndSession();
            Net.RestoreOwnSettings();
        }

        // A guest's action: done here, the physics' side, and sent to every guest in the host's order.
        internal void OnServerAction(ActionPacket packet, IPlayer sender)
        {
            if (packet == null || packet.Malformed)
                return;
            var server = MultiplayerAPI.Server;
            if (server == null || sender == null)
                return;
            if (packet.Kind == (byte)NetActionKind.Bail)
            {
                if (TryHandleGuestBail(packet, sender.PlayerId, out var relayedBail))
                    server.SendSerializablePacketToAll(relayedBail, true, true, sender);
                return;
            }
            if (TryHandleGuestAction(packet, sender.PlayerId, out var relayed))
                server.SendSerializablePacketToAll(relayed, true, true);
        }

        internal bool TryHandleGuestAction(ActionPacket packet, byte senderId, out ActionPacket relayed)
        {
            relayed = null;
            if (packet == null || packet.Kind == (byte)NetActionKind.Bail)
                return false;
            var resolved = ResolveCar(packet.NetId);
            if (!resolved.Found)
                return false;
            var car = resolved.Car;
            if (!MatchesCarGuid(packet.CarGuid, car))
                return false;
            TrackKnownCar(packet.NetId, car);
            var action = new NetAction(car, (NetActionKind)packet.Kind, packet.Sub, packet.Value);
            if (!Net.Accepts(action) || !FreshFromGuest(senderId, packet))
                return false;
            Net.Apply(action, senderId);
            relayed = new ActionPacket
            {
                NetId = packet.NetId,
                Kind = packet.Kind,
                Sub = packet.Sub,
                Value = packet.Value,
                Player = senderId,
                Sequence = unchecked(++sequence),
                CarGuid = GuidOf(car) ?? Guid.Empty,
            };
            return true;
        }

        internal bool TryHandleGuestBail(ActionPacket packet, byte senderId, out ActionPacket relayed)
        {
            relayed = null;
            if (packet == null || packet.Kind != (byte)NetActionKind.Bail)
                return false;
            var resolved = ResolveCar(packet.NetId);
            if (!resolved.Found)
                return false;
            var car = resolved.Car;
            if (!MatchesCarGuid(packet.CarGuid, car))
                return false;
            TrackKnownCar(packet.NetId, car);
            if (!Net.Accepts(new NetAction(car, NetActionKind.Bail, packet.Sub, packet.Value)))
                return false;
            var decision = hostBailOrder.Classify(packet.NetId, senderId, packet.Sub, packet.Value, packet.Sequence,
                IndependentBailClick.FullBail, IndependentBailClick.GraduatedBail, IndependentBailClick.BailLetGo, IndependentBailClick.GraduatedBailNoHold);
            if (decision == BailDecision.Drop)
                return false;
            Net.ApplyBail(car, decision, packet.Value, senderId);
            var sub = decision == BailDecision.ApplyAmountOnly ? IndependentBailClick.GraduatedBailNoHold
                : decision == BailDecision.LetGo ? IndependentBailClick.BailLetGo
                : packet.Sub;
            var value = decision == BailDecision.LetGo ? (byte)0 : packet.Value;
            relayed = new ActionPacket
            {
                NetId = packet.NetId,
                Kind = packet.Kind,
                Sub = sub,
                Value = value,
                Player = senderId,
                Sequence = unchecked(++sequence),
                CarGuid = GuidOf(car) ?? Guid.Empty,
            };
            return true;
        }

        // A state the host settled (the host's own client has done it already), kept until the host's snapshot has come.
        private void OnClientAction(ActionPacket packet)
        {
            if (packet == null || packet.Malformed)
                return;
            if (MultiplayerAPI.Server != null)
                return;
            NoteHostSeq(packet.Sequence);
            if (!joined)
                CheckJoinTimeout();
            if (joined)
                Settle(packet);
            else if (packet.Kind != (byte)NetActionKind.Bail)
            {
                if (BelowResetFloor(packet.NetId, packet.Sequence))
                    return;
                var key = Key(packet);
                if (!early.TryGetValue(key, out var heard) || Newer(packet.Sequence, heard.Sequence))
                    early[key] = packet;
            }
        }

        // Mid-session host model settings update, for a guest only.
        private void OnSettings(SettingsPacket packet)
        {
            if (packet == null || packet.Malformed)
                return;
            if (MultiplayerAPI.Server != null)
                return;
            ApplyHostSettings(packet.Settings, packet.Version, packet.Flavor, packet.Sequence);
            if (!joined)
                CheckJoinTimeout();
        }

        private void ApplyHostSettings(Net.ModelSettings settings, string version, string flavor, uint seq)
        {
            if (hasSettings && !Newer(seq, settingsSequence))
                return;
            hasSettings = true;
            settingsSequence = seq;
            Net.AdoptHostSettings(settings, version, flavor);
        }

        private static bool ClientConnected => MultiplayerAPI.Client == null || MultiplayerAPI.Client.IsConnected;

        internal void CheckJoinTimeout()
        {
            if (MultiplayerAPI.Server != null || joined || !waitingForJoin || !ClientConnected)
            {
                waitingSince = double.NaN;
                return;
            }
            if (!IsClientReady())
            {
                waitingSince = double.NaN;
                return;
            }
            var now = Clock();
            if (double.IsNaN(waitingSince))
            {
                waitingSince = now;
                return;
            }
            if (now - waitingSince >= JoinTimeoutSeconds)
                ExpireJoinWait();
        }

        private void ExpireJoinWait()
        {
            if (joined)
                return;
            joined = true;
            waitingForJoin = false;
            if (!joinTimedOut)
            {
                joinTimedOut = true;
                Notice.Warn("Realistic Brakes: no initial brake state from the host after 15 s; applying live updates without it", 8f);
            }
            FlushEarly();
        }

        private void FlushEarly()
        {
            if (early.Count == 0)
                return;
            var heard = new List<ActionPacket>(early.Values);
            early.Clear();
            heard.Sort((a, b) => CompareSerial(a.Sequence, b.Sequence));
            foreach (var state in heard)
                Settle(state);
        }

        // Does a state the host settled, if it's the newest for its control and newer than the snapshot, which covers
        // everything before it (a review, 2026-10-27: a hold sent before the snapshot, heard after, outlived its let-go);
        // this game's player's own, confirmed. Unresolved cars retain their newest settled state until they register.
        private void Settle(ActionPacket packet)
        {
            if (packet == null)
                return;
            NoteHostSeq(packet.Sequence);
            if (BelowResetFloor(packet.NetId, packet.Sequence))
                return;
            if (packet.Kind == (byte)NetActionKind.Bail)
            {
                var bailCar = ResolveCar(packet.NetId);
                if (!bailCar.Found || !IsCarReady(bailCar.Car) || !MatchesCarGuid(packet.CarGuid, bailCar.Car))
                    return;
                var decision = guestBailOrder.Classify(packet.NetId, packet.Player, packet.Sub, packet.Value, packet.Sequence,
                    IndependentBailClick.FullBail, IndependentBailClick.GraduatedBail, IndependentBailClick.BailLetGo, IndependentBailClick.GraduatedBailNoHold);
                if (decision == BailDecision.Drop)
                    return;
                TrackKnownCar(packet.NetId, bailCar.Car);
                Net.ApplyBail(bailCar.Car, decision, packet.Value, packet.Player);
                return;
            }
            if (hasSnapshot && !Newer(packet.Sequence, snapshot))
                return;
            SettleControl(packet, packet.Sequence);
        }

        // Single ordered application path for live and join-snapshot control settings, keeping pending queue and
        // per-control watermarks coherent so a queued entry can never overwrite a newer live setting and a stale
        // packet carrying an older car's GUID can never operate a replacement car.
        private void SettleControl(ActionPacket state, uint seq)
        {
            if (state == null || state.Kind == (byte)NetActionKind.Bail)
                return;
            if (BelowResetFloor(state.NetId, seq))
                return;
            var key = Key(state);
            var resolved = ResolveCar(state.NetId);
            if (resolved.Found && IsCarReady(resolved.Car))
            {
                if (!MatchesCarGuid(state.CarGuid, resolved.Car))
                    return;
                TrackKnownCar(state.NetId, resolved.Car);
                if (!FreshFromHost(state, seq))
                    return;
                pendingStates.DropOlder(state.NetId, state.Kind, state.Sub, key.Item4, seq);
                Net.Apply(new NetAction(resolved.Car, (NetActionKind)state.Kind, state.Sub, state.Value), state.Player, state.Player == LocalPlayer);
            }
            else
            {
                if (!FreshFromHost(state, seq))
                    return;
                if (pendingStates.Record(state.NetId, state.Kind, state.Sub, key.Item4, seq, CloneAction(state, seq)))
                    pollUntil[state.NetId] = Clock() + 30;
            }
        }

        // The host's settings and its cars' states, for a guest only (the host's own client hears them too: a review, 2026-10-27);
        // then what was heard before it, in the host's order. A late snapshot arriving after timeout still applies host settings safely.
        internal void OnJoin(JoinPacket packet)
        {
            if (packet == null || packet.Malformed)
                return;
            if (MultiplayerAPI.Server != null || snapshotReceived)
                return;
            snapshotReceived = true;
            try
            {
                Join(packet);
            }
            finally
            {
                // Whatever went wrong, the guest goes on hearing the host.
                joined = true;
                waitingForJoin = false;
                FlushEarly();
                var client = MultiplayerAPI.Client;
                if (ShouldAckJoin(packet) && client != null && client.IsConnected)
                    client.SendSerializablePacketToServer(SettingsPacket.Ack());
            }
        }

        private void Join(JoinPacket packet)
        {
            NoteHostSeq(packet.Sequence);
            if (!hasSnapshot || Newer(packet.Sequence, snapshot))
            {
                hasSnapshot = true;
                snapshot = packet.Sequence;
            }
            ApplyHostSettings(packet.Settings, packet.Version, packet.Flavor, packet.Sequence);
            var held = new HashSet<(ushort, byte)>();
            var adjustHeld = new HashSet<(ushort, byte)>();
            foreach (var state in packet.States)
            {
                if (state.Kind == (byte)NetActionKind.BleedHold)
                    held.Add((state.NetId, state.Player));
                else if (state.Kind == (byte)NetActionKind.Adjust)
                    adjustHeld.Add((state.NetId, state.Player));
                // A state set since the snapshot was taken keeps its newer setting.
                SettleControl(state, packet.Sequence);
            }
            // The snapshot names every holder of each car's bleed and Angleichen key: any other hold heard is over, unless heard since.
            foreach (var netId in packet.Cars)
            {
                if (BelowResetFloor(netId, packet.Sequence))
                    continue;
                var resolved = ResolveCar(netId);
                if (!resolved.Found || !IsCarReady(resolved.Car))
                {
                    var carBleed = new HashSet<byte>();
                    var carAdjust = new HashSet<byte>();
                    foreach (var pair in held)
                        if (pair.Item1 == netId)
                            carBleed.Add(pair.Item2);
                    foreach (var pair in adjustHeld)
                        if (pair.Item1 == netId)
                            carAdjust.Add(pair.Item2);
                    ClearPendingHolders(netId, packet.Sequence, held, adjustHeld);
                    if (pendingStates.RecordJoinClear(netId, packet.Sequence, carBleed, carAdjust))
                        pollUntil[netId] = Clock() + 30;
                    continue;
                }
                TrackKnownCar(netId, resolved.Car);
                ApplyJoinClearForCar(netId, resolved.Car, packet.Sequence, held, adjustHeld);
            }
        }

        private HashSet<byte> CollectCandidateHolders(ushort netId, TrainCar car, NetActionKind kind)
        {
            var kindByte = (byte)kind;
            var result = new HashSet<byte>();
            if (car != null)
                foreach (var h in kind == NetActionKind.BleedHold ? Net.HoldersOf(car) : AdjustKey.HoldersOf(car))
                    result.Add(h);
            foreach (var h in pendingStates.PendingHolders(netId, kindByte))
                result.Add(h);
            foreach (var key in fromHost.Keys)
                if (key.NetId == netId && key.Kind == kindByte && key.Sub == 0)
                    result.Add(key.Holder);
            return result;
        }

        private void ClearPendingHolders(ushort netId, uint clearSeq, HashSet<(ushort, byte)> held, HashSet<(ushort, byte)> adjustHeld)
        {
            foreach (var holder in CollectCandidateHolders(netId, null, NetActionKind.BleedHold))
            {
                var release = new ActionPacket { NetId = netId, Kind = (byte)NetActionKind.BleedHold, Value = 0, Player = holder };
                if (!held.Contains((netId, holder)) && FreshFromHost(release, clearSeq))
                    pendingStates.DropOlder(netId, (byte)NetActionKind.BleedHold, 0, holder, clearSeq);
            }
            foreach (var holder in CollectCandidateHolders(netId, null, NetActionKind.Adjust))
            {
                var release = new ActionPacket { NetId = netId, Kind = (byte)NetActionKind.Adjust, Value = 0, Player = holder };
                if (!adjustHeld.Contains((netId, holder)) && FreshFromHost(release, clearSeq))
                    pendingStates.DropOlder(netId, (byte)NetActionKind.Adjust, 0, holder, clearSeq);
            }
        }

        private void ApplyJoinClearForCar(ushort netId, TrainCar car, uint clearSeq, HashSet<(ushort, byte)> held, HashSet<(ushort, byte)> adjustHeld)
        {
            if (BelowResetFloor(netId, clearSeq))
                return;
            foreach (var holder in CollectCandidateHolders(netId, car, NetActionKind.BleedHold))
            {
                var release = new ActionPacket { NetId = netId, Kind = (byte)NetActionKind.BleedHold, Value = 0, Player = holder };
                if (!held.Contains((netId, holder)) && FreshFromHost(release, clearSeq))
                {
                    pendingStates.DropOlder(netId, (byte)NetActionKind.BleedHold, 0, holder, clearSeq);
                    Net.Apply(new NetAction(car, NetActionKind.BleedHold, 0, 0), holder);
                }
            }
            foreach (var holder in CollectCandidateHolders(netId, car, NetActionKind.Adjust))
            {
                var release = new ActionPacket { NetId = netId, Kind = (byte)NetActionKind.Adjust, Value = 0, Player = holder };
                if (!adjustHeld.Contains((netId, holder)) && FreshFromHost(release, clearSeq))
                {
                    pendingStates.DropOlder(netId, (byte)NetActionKind.Adjust, 0, holder, clearSeq);
                    Net.Apply(new NetAction(car, NetActionKind.Adjust, 0, 0), holder);
                }
            }
        }

        internal void FlushPendingStates()
        {
            var now = Clock();
            foreach (var pair in pollUntil.ToList())
            {
                var netId = pair.Key;
                if (now > pair.Value)
                {
                    pollUntil.Remove(netId);
                    continue;
                }
                var resolved = ResolveCar(netId);
                if (resolved.Found && IsCarReady(resolved.Car))
                {
                    TrackKnownCar(netId, resolved.Car);
                    ApplyPendingForCar(netId, resolved.Car);
                }
            }
        }

        private void ApplyPendingForCar(ushort netId, TrainCar car)
        {
            if (!IsCarReady(car))
                return;
            pollUntil.Remove(netId);
            if (!pendingStates.TryTake(netId, out var entries, out var joinClear))
                return;
            foreach (var entry in entries)
            {
                var action = entry.Action;
                if (BelowResetFloor(netId, entry.Sequence))
                    continue;
                if (!MatchesCarGuid(action.CarGuid, car))
                    continue;
                var key = Key(action);
                if (fromHost.TryGetValue(key, out var newest) && Newer(newest, entry.Sequence))
                    continue;
                fromHost[key] = entry.Sequence;
                Net.Apply(new NetAction(car, (NetActionKind)action.Kind, action.Sub, action.Value), action.Player, action.Player == LocalPlayer);
            }
            if (joinClear is PendingNetStateStore<ActionPacket>.JoinClear clear)
            {
                var held = new HashSet<(ushort, byte)>();
                var adjustHeld = new HashSet<(ushort, byte)>();
                foreach (var h in clear.BleedHolders)
                    held.Add((netId, h));
                foreach (var h in clear.AdjustHolders)
                    adjustHeld.Add((netId, h));
                ApplyJoinClearForCar(netId, car, clear.Sequence, held, adjustHeld);
            }
        }

        private static ActionPacket CloneAction(ActionPacket src, uint seq) => new ActionPacket
        {
            NetId = src.NetId,
            Kind = src.Kind,
            Sub = src.Sub,
            Value = src.Value,
            Player = src.Player,
            Sequence = seq,
            CarGuid = src.CarGuid,
        };

        private void BroadcastBrakeMirrors()
        {
            var server = MultiplayerAPI.Server;
            if (server == null || mirrorCaps.Count == 0 || !Main.Active)
                return;
            var now = Clock();
            if (now - lastMirrorAt < MirrorIntervalSeconds)
                return;
            lastMirrorAt = now;
            var heartbeat = now - lastMirrorHeartbeatAt >= MirrorHeartbeatSeconds;
            if (heartbeat)
                lastMirrorHeartbeatAt = now;

            var batch = new List<BrakeMirrorEntry>();
            foreach (var set in Trainset.allSets)
                foreach (var car in set.cars)
                {
                    if (car == null || car.brakeSystem == null || !BrakeSets.TryGet(car.brakeSystem, out var air))
                        continue;
                    var resolved = ResolveNetId(car);
                    if (!resolved.Found)
                        continue;
                    TrackKnownCar(resolved.NetId, car);
                    var guid = GuidOf(car);
                    if (guid == null)
                        continue;
                    var state = air.CaptureHostMirror();
                    if (!state.IsValid())
                        continue;
                    if (!heartbeat && lastMirrored.TryGetValue(resolved.NetId, out var prev) && !state.DiffersFrom(prev))
                        continue;
                    lastMirrored[resolved.NetId] = state;
                    batch.Add(new BrakeMirrorEntry { NetId = resolved.NetId, CarGuid = guid.Value, State = state });
                    if (batch.Count >= BrakeMirrorPacket.MaxEntries)
                    {
                        SendMirrorBatch(server, batch);
                        batch.Clear();
                    }
                }
            if (batch.Count > 0)
                SendMirrorBatch(server, batch);
        }

        private void SendMirrorBatch(IServer server, List<BrakeMirrorEntry> entries)
        {
            var seq = unchecked(++mirrorSequence);
            BrakeMirrorPacket MakePacket(bool withValves)
            {
                var packet = new BrakeMirrorPacket { Sequence = seq, WithValves = withValves };
                packet.Entries.AddRange(entries);
                return packet;
            }

            // Keep the two packets separate in mixed sessions. The transport can serialize after Send returns.
            BrakeMirrorPacket legacy = null, current = null;
            foreach (var player in server.Players)
            {
                if (player == null || !ShouldSendMirrorTo(player.PlayerId, player.IsHost))
                    continue;
                var packet = SendValveStateTo(player.PlayerId)
                    ? (current ??= MakePacket(true))
                    : (legacy ??= MakePacket(false));
                server.SendSerializablePacketToPlayer(packet, player, reliable: false);
            }
        }

        internal void OnBrakeMirror(BrakeMirrorPacket packet)
        {
            if (MultiplayerAPI.Server != null || packet == null || !packet.Valid)
                return;
            foreach (var entry in packet.Entries)
            {
                if (!entry.State.IsValid())
                    continue;
                var resolved = ResolveCar(entry.NetId);
                if (!resolved.Found)
                    continue;
                TrackKnownCar(entry.NetId, resolved.Car);
                var guid = GuidOf(resolved.Car);
                if (guid == null)
                    continue;
                if (!mirrorOrder.Accept(entry.NetId, guid.Value, entry.CarGuid, packet.Sequence))
                    continue;
                Net.ApplyHostMirror(resolved.Car, entry.State);
            }
        }

        internal static Guid? GuidOf(TrainCar car)
        {
            var raw = car != null && car.logicCar != null ? car.logicCar.carGuid : null;
            if (string.IsNullOrEmpty(raw))
                return null;
            return Guid.TryParse(raw, out var parsed) && parsed != Guid.Empty ? parsed : (Guid?)null;
        }

        // Whether a guest's state is newer than any seen from it for its car's control; a bail is an event, always new.
        private bool FreshFromGuest(byte sender, ActionPacket packet)
        {
            if (packet.Kind == (byte)NetActionKind.Bail)
                return true;
            var key = (sender, packet.NetId, packet.Kind, packet.Sub);
            if (fromGuests.TryGetValue(key, out var last) && !Newer(packet.Sequence, last))
                return false;
            fromGuests[key] = packet.Sequence;
            return true;
        }

        // Whether a state, as of the host's <paramref name="sequence"/>, is newer than any seen for its car's control
        // (a bleed handle's, for its holder); a bail is an event, always new. A state already seen at the same number is
        // the same state, done again harmlessly.
        private bool FreshFromHost(ActionPacket state, uint sequence)
        {
            if (state.Kind == (byte)NetActionKind.Bail)
                return true;
            var key = Key(state);
            if (fromHost.TryGetValue(key, out var last) && Newer(last, sequence))
                return false;
            fromHost[key] = sequence;
            return true;
        }

        // A control's key: a bleed's or Angleichen's hold is one per holder.
        private static (ushort, byte, byte, byte) Key(ActionPacket state) =>
            (state.NetId, state.Kind, state.Sub,
                state.Kind == (byte)NetActionKind.BleedHold || state.Kind == (byte)NetActionKind.Adjust ? state.Player : (byte)0);

        private static bool TryGetNetId(TrainCar car, out ushort netId)
        {
            netId = 0;
            return car != null && MultiplayerAPI.Instance != null && MultiplayerAPI.Instance.TryGetNetId(car, out netId);
        }

        internal static bool TryGetCar(ushort netId, out TrainCar car)
        {
            car = null;
            return MultiplayerAPI.Instance != null && MultiplayerAPI.Instance.TryGetObjectFromNetId(netId, out car) && car != null;
        }
    }

    /// <summary>One player's action on a car, numbered by its sender (a guest's own numbers to the host, the host's to its guests).</summary>
    internal sealed class ActionPacket : ISerializablePacket
    {
        public ushort NetId;
        public byte Kind;
        public byte Sub;
        public byte Value;
        public byte Player;
        public uint Sequence;
        // Optional trailing car identity (16 bytes when non-empty): older guests stop reading after Sequence,
        // while newer guests use it to prevent in-flight old-car actions from operating a replacement car on NetId reuse.
        public Guid CarGuid;

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(NetId);
            writer.Write(Kind);
            writer.Write(Sub);
            writer.Write(Value);
            writer.Write(Player);
            writer.Write(Sequence);
            if (CarGuid != Guid.Empty)
                writer.Write(CarGuid.ToByteArray());
        }

        public bool Malformed { get; private set; }

        public void Deserialize(BinaryReader reader)
        {
            Malformed = true;
            try
            {
                ReadPayload(reader);
                Malformed = false;
            }
            catch (IOException) { }
            catch (FormatException) { }
        }

        private void ReadPayload(BinaryReader reader)
        {
            NetId = reader.ReadUInt16();
            Kind = reader.ReadByte();
            Sub = reader.ReadByte();
            Value = reader.ReadByte();
            Player = reader.ReadByte();
            Sequence = reader.ReadUInt32();
            CarGuid = Guid.Empty;
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
            {
                var bytes = reader.ReadBytes(16);
                if (bytes.Length != 16)
                    throw new EndOfStreamException();
                CarGuid = new Guid(bytes);
            }
        }
    }

    /// <summary>
    /// What a joining guest needs, in one packet so its order can't split it:
    /// the host's mod version and model settings, and every car's settled
    /// states (its cars come from the host's world, not a save), as of the
    /// host's sequence number when sent.
    /// </summary>
    internal sealed class JoinPacket : ISerializablePacket
    {
        private static readonly CarLeverKind[] Kinds = { CarLeverKind.BrakingMode, CarLeverKind.EmptyLoaded, CarLeverKind.IsolatingCock, CarLeverKind.Retainer };

        public string Version = "";
        public string Flavor = "";
        public Net.ModelSettings Settings;
        public uint Sequence;

        /// <summary>
        /// Each car's states (their sequence numbers unused): its levers'
        /// notches, an engine's handle's added notch (none too), and every
        /// holder of its bleed or Angleichen key.
        /// </summary>
        public readonly List<ActionPacket> States = new List<ActionPacket>();

        /// <summary>The cars whose states are all here: a bleed or Angleichen holder of theirs not named has let go.</summary>
        public readonly List<ushort> Cars = new List<ushort>();

        /// <summary>The host's states, as of its <paramref name="sequence"/>; its own hands as <paramref name="host"/>'s.</summary>
        public static JoinPacket Local(uint sequence, byte host)
        {
            var packet = new JoinPacket
            {
                Version = Main.Mod?.Info.Version ?? "",
                Flavor = Main.BuildFlavor,
                Settings = Net.ModelSettings.From(Main.Settings),
                Sequence = sequence,
            };
            foreach (var set in Trainset.allSets)
                foreach (var car in set.cars)
                {
                    if (car == null || car.brakeSystem == null || !MultiplayerAPI.Instance.TryGetNetId(car, out ushort netId))
                        continue;
                    packet.Cars.Add(netId);
                    if (BrakeSets.TryGet(car.brakeSystem, out var air))
                    {
                        foreach (var kind in Kinds)
                        {
                            var notch = CarLever.LeverNotch(air, kind);
                            if (notch >= 0)
                                packet.Add(netId, NetActionKind.Lever, (byte)kind, (byte)notch, host);
                        }
                        if (air.LocalReleaseHeld)
                            packet.Add(netId, NetActionKind.BleedHold, 0, 1, host);
                    }
                    var caboose = CabooseValve.NotchOf(car);
                    if (caboose != 0)
                        packet.Add(netId, NetActionKind.CabooseValve, 0, (byte)caboose, host);
                    if (TrainBrakeHandle.TryGetZone(car.brakeSystem, out var zone, out var hand) || car.IsLoco)
                        packet.Add(netId, NetActionKind.HandleZone, 0, (byte)zone, hand == TrainBrakeHandle.LocalHand ? host : hand);
                }
            foreach (var (car, player) in Net.Holds())
                if (MultiplayerAPI.Instance.TryGetNetId(car, out ushort netId))
                    packet.Add(netId, NetActionKind.BleedHold, 0, 1, player);
            foreach (var (car, player) in AdjustKey.Holds())
                if (MultiplayerAPI.Instance.TryGetNetId(car, out ushort netId))
                    packet.Add(netId, NetActionKind.Adjust, 0, 1, player == TrainBrakeHandle.LocalHand ? host : player);
            return packet;
        }

        private void Add(ushort netId, NetActionKind kind, byte sub, byte value, byte player) =>
            States.Add(new ActionPacket { NetId = netId, Kind = (byte)kind, Sub = sub, Value = value, Player = player });

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(Version ?? "");
            writer.Write(Settings.Enabled);
            writer.Write((byte)Settings.Equipment);
            writer.Write(Settings.BrakeForceFromCar);
            writer.Write((byte)Settings.FreightMode);
            writer.Write(Settings.ManualEmptyLoaded);
            writer.Write(Settings.WidenTrainBrakeHandles);
            writer.Write(Sequence);
            writer.Write(States.Count);
            foreach (var state in States)
            {
                writer.Write(state.NetId);
                writer.Write(state.Kind);
                writer.Write(state.Sub);
                writer.Write(state.Value);
                writer.Write(state.Player);
            }
            writer.Write(Cars.Count);
            foreach (var netId in Cars)
                writer.Write(netId);
            // After the cars, so an older guest reads what it knows and stops.
            writer.Write((byte)Settings.LoadBraking);
            writer.Write(Settings.DirectAdmission);
            writer.Write(Settings.EveryEngineUsesSetting);
            writer.Write(Flavor ?? "");
            // After the flavor, so an older guest stops before it.
            writer.Write(Settings.ChargingPressure);
            writer.Write(Settings.H6ReleaseSpring);
            writer.Write(Settings.DynamicInterlock);
            writer.Write(Settings.ShoeFriction);
            writer.Write(Settings.CarFaults);
        }

        public bool Malformed { get; private set; }

        public void Deserialize(BinaryReader reader)
        {
            Malformed = true;
            try
            {
                ReadPayload(reader);
                Malformed = false;
            }
            catch (IOException) { }
            catch (FormatException) { }
        }

        private void ReadPayload(BinaryReader reader)
        {
            Version = reader.ReadString();
            Flavor = "";
            Settings = new Net.ModelSettings
            {
                Enabled = reader.ReadBoolean(),
                Equipment = (Equipment)reader.ReadByte(),
                BrakeForceFromCar = reader.ReadBoolean(),
                FreightMode = (BrakingMode)reader.ReadByte(),
                ManualEmptyLoaded = reader.ReadBoolean(),
                WidenTrainBrakeHandles = reader.ReadBoolean(),
                // An older host has no load braking setting: its American cars have automatic empty/load.
                LoadBraking = LoadBraking.EmptyLoad,
                DirectAdmission = true,
                // Nor engines' own standards: every engine used the setting.
                EveryEngineUsesSetting = true,
                // Nor Russian equipment's charging pressure.
                ChargingPressure = 5.0f,
            };
            Sequence = reader.ReadUInt32();
            States.Clear();
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                States.Add(new ActionPacket
                {
                    NetId = reader.ReadUInt16(), Kind = reader.ReadByte(), Sub = reader.ReadByte(), Value = reader.ReadByte(), Player = reader.ReadByte(),
                });
            Cars.Clear();
            // An older build's snapshot ends here (a review, 2026-10-27: reading on past its end left the guest waiting).
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position >= reader.BaseStream.Length)
                return;
            count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
                Cars.Add(reader.ReadUInt16());
            if (!reader.BaseStream.CanSeek || reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.LoadBraking = (LoadBraking)reader.ReadByte();
            if (!reader.BaseStream.CanSeek || reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.DirectAdmission = reader.ReadBoolean();
            if (!reader.BaseStream.CanSeek || reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.EveryEngineUsesSetting = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Flavor = reader.ReadString();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.ChargingPressure = reader.ReadSingle();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.H6ReleaseSpring = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.DynamicInterlock = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.ShoeFriction = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.CarFaults = reader.ReadBoolean();
        }
    }

    /// <summary>The host's updated model settings, broadcast to connected guests when the host changes them mid-session.</summary>
    internal sealed class SettingsPacket : ISerializablePacket
    {
        public string Version = "";
        public string Flavor = "";
        public Net.ModelSettings Settings;
        public uint Sequence;
        public byte SyncCaps;

        public static SettingsPacket Local(uint sequence) => new SettingsPacket
        {
            Version = Main.Mod?.Info.Version ?? "",
            Flavor = Main.BuildFlavor,
            Settings = Net.ModelSettings.From(Main.Settings),
            Sequence = sequence,
            SyncCaps = MultiplayerLink.LocalSyncCaps,
        };

        public static SettingsPacket Ack() => new SettingsPacket
        {
            Version = Main.Mod?.Info.Version ?? "",
            Flavor = Main.BuildFlavor,
            SyncCaps = MultiplayerLink.LocalSyncCaps,
        };

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(Version ?? "");
            writer.Write(Settings.Enabled);
            writer.Write((byte)Settings.Equipment);
            writer.Write(Settings.BrakeForceFromCar);
            writer.Write((byte)Settings.FreightMode);
            writer.Write(Settings.ManualEmptyLoaded);
            writer.Write(Settings.WidenTrainBrakeHandles);
            writer.Write((byte)Settings.LoadBraking);
            writer.Write(Settings.DirectAdmission);
            writer.Write(Settings.EveryEngineUsesSetting);
            writer.Write(Sequence);
            writer.Write(Flavor ?? "");
            writer.Write(Settings.ChargingPressure);
            writer.Write(SyncCaps);
            writer.Write(Settings.H6ReleaseSpring);
            writer.Write(Settings.DynamicInterlock);
            writer.Write(Settings.ShoeFriction);
            writer.Write(Settings.CarFaults);
        }

        public bool Malformed { get; private set; }

        public void Deserialize(BinaryReader reader)
        {
            Malformed = true;
            try
            {
                ReadPayload(reader);
                Malformed = false;
            }
            catch (IOException) { }
            catch (FormatException) { }
        }

        private void ReadPayload(BinaryReader reader)
        {
            Version = reader.ReadString();
            Flavor = "";
            SyncCaps = 0;
            Settings = new Net.ModelSettings
            {
                Enabled = reader.ReadBoolean(),
                Equipment = (Equipment)reader.ReadByte(),
                BrakeForceFromCar = reader.ReadBoolean(),
                FreightMode = (BrakingMode)reader.ReadByte(),
                ManualEmptyLoaded = reader.ReadBoolean(),
                WidenTrainBrakeHandles = reader.ReadBoolean(),
                LoadBraking = (LoadBraking)reader.ReadByte(),
                DirectAdmission = reader.ReadBoolean(),
                EveryEngineUsesSetting = reader.ReadBoolean(),
                ChargingPressure = 5.0f,
            };
            Sequence = reader.ReadUInt32();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Flavor = reader.ReadString();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.ChargingPressure = reader.ReadSingle();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                SyncCaps = reader.ReadByte();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.H6ReleaseSpring = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.DynamicInterlock = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.ShoeFriction = reader.ReadBoolean();
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position < reader.BaseStream.Length)
                Settings.CarFaults = reader.ReadBoolean();
        }
    }

    internal struct BrakeMirrorEntry
    {
        public ushort NetId;
        public Guid CarGuid;
        public CarBrakeMirror State;
    }

 internal sealed class BrakeMirrorPacket : ISerializablePacket
    {
        // A high count bit distinguishes negotiated valve samples from the original 12-car packets.
        // At most 6 + 10 * (65 + 17) = 826 bytes before the wrapper and LiteNetLib framing.
        private const int ValveFormat = 0x8000;
        private const int LegacyMaxEntries = 12;
        public const int MaxEntries = 10;
        private const int EntryWireBytes = 2 + 16 + 11 * 4 + 3;
        public const int MaxUncompressedWireBytes = 6 + MaxEntries * (EntryWireBytes + 1 + 4 * 4);

        public bool WithValves;
        public uint Sequence;
        public bool Valid = true;
        public readonly List<BrakeMirrorEntry> Entries = new List<BrakeMirrorEntry>();

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(Sequence);
            var count = Math.Min(Entries.Count, WithValves ? MaxEntries : LegacyMaxEntries);
            writer.Write((ushort)(WithValves ? count | ValveFormat : count));
            for (var i = 0; i < count; i++)
            {
                var entry = Entries[i];
                var s = entry.State;
                writer.Write(entry.NetId);
                writer.Write(entry.CarGuid.ToByteArray());
                writer.Write(s.PipePa);
                writer.Write(s.CylinderPa);
                writer.Write(s.AuxPa);
                writer.Write(s.ControlPa);
                writer.Write(s.EqualizingPa);
                writer.Write(s.MainResPa);
                writer.Write(s.SteamBrakePa);
                writer.Write(s.PipeFlow);
                writer.Write(s.ExhaustFlow);
                writer.Write(s.EjectorSupply);
                writer.Write(s.SteamFlow);
                writer.Write(s.FrontVentFlow);
                writer.Write(s.RearVentFlow);
                writer.Write((byte)s.Flags);
                if (WithValves)
                    WriteValve(writer, s.Valve);
            }
        }

        private static void WriteValve(BinaryWriter writer, in ValveMirror valve)
        {
            writer.Write((byte)valve.Flags);
            if (valve.Has(ValveMirrorFlags.American))
            {
                writer.Write(valve.QuickActionPa);
                writer.Write(valve.EmergencyReservoirPa);
                writer.Write(valve.AppliedFromPa);
                writer.Write(valve.BledPipeMinPa);
            }
            else if (valve.Has(ValveMirrorFlags.Vacuum))
            {
                writer.Write(valve.UndersidePa);
                writer.Write(valve.StrokeFraction);
            }
        }

        private static ValveMirror ReadValve(BinaryReader reader)
        {
            var flags = (ValveMirrorFlags)reader.ReadByte();
            if ((flags & ValveMirrorFlags.American) != 0)
                return new ValveMirror(flags, reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if ((flags & ValveMirrorFlags.Vacuum) != 0)
                return new ValveMirror(flags, undersidePa: reader.ReadSingle(), strokeFraction: reader.ReadSingle());
            return new ValveMirror(flags);
        }

        public void Deserialize(BinaryReader reader)
        {
            Entries.Clear();
            Valid = false;
            try
            {
                ReadBatch(reader);
            }
            catch (EndOfStreamException)
            {
                // A truncated variable-length entry invalidates the entire batch.
                Entries.Clear();
            }
        }

        private void ReadBatch(BinaryReader reader)
        {
            Sequence = reader.ReadUInt32();
            var header = reader.ReadUInt16();
            WithValves = (header & ValveFormat) != 0;
            var count = header & ~ValveFormat;
            if (count > (WithValves ? MaxEntries : LegacyMaxEntries))
                return;
            if (reader.BaseStream.CanSeek && reader.BaseStream.Length - reader.BaseStream.Position < count * EntryWireBytes)
                return;
            for (var i = 0; i < count; i++)
            {
                var netId = reader.ReadUInt16();
                var guidBytes = reader.ReadBytes(16);
                if (guidBytes.Length < 16)
                    return;
                var state = new CarBrakeMirror(
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadByte(),
                    reader.ReadByte(),
                    (CarBrakeMirrorFlags)reader.ReadByte(),
                    WithValves ? ReadValve(reader) : default);
                if (!state.IsValid())
                    return;
                Entries.Add(new BrakeMirrorEntry { NetId = netId, CarGuid = new Guid(guidBytes), State = state });
            }
            if (reader.BaseStream.CanSeek && reader.BaseStream.Position != reader.BaseStream.Length)
                return;
            Valid = true;
        }
    }
}
