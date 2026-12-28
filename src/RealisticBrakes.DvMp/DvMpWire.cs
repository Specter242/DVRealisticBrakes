using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RealisticBrakes.Core;

namespace RealisticBrakes.Sim
{
 internal struct WireAction
    {
        public uint Car;
        public NetActionKind Kind;
        public byte Sub;
        public byte Value;

        /// <summary>The player whose action it is.</summary>
        public byte Player;

 public bool Resent;
    }

    /// <summary>One car's live mirror, numbered per car (<see cref="MirrorSamples"/>).</summary>
    internal struct WireMirror
    {
        public uint Car;
        public uint Sample;
        public CarBrakeMirror State;
    }

 internal sealed class WireAir
    {
        public uint Sample;
        public CarBrakeMirror State;

        /// <summary><see cref="SavedAir"/>'s entry for the car, as JSON; empty when the model hadn't the car.</summary>
        public string Saved = "";
    }

    /// <summary>The host's model settings, with its version and build flavor.</summary>
    internal sealed class WireSettings
    {
        public string Version = "";
        public string Flavor = "";
        public Net.ModelSettings Settings;
    }

    /// <summary>
    /// The DvMp link's messages and states, each led by its format's number so a later build can tell an older one's.
    /// Readers return false on anything short, long, or out of range.
    /// </summary>
    internal static class DvMpWire
    {
        /// <summary>
        /// 2 carries each mirror's valve state (<see cref="MirrorWire"/>); 1, before it, didn't. A game reads only its own
        /// format, so every player needs the same build.
        /// </summary>
        public const byte Format = 2;

        /// <summary>The most mirror entries in one unreliable message, at their smallest (<see cref="MirrorWire.MaxEntries"/>).</summary>
        public const int MaxMirrors = MirrorWire.MaxEntries;

        private const byte Resent = 1 << 0;
        private const byte HasZone = 1 << 0;
        private const byte Cut = 1 << 1;

        public static byte[] Action(WireAction action, bool request)
        {
            return Write(w =>
            {
                w.Write(Format);
                if (request)
                    w.Write(action.Resent ? Resent : (byte)0);
                w.Write(action.Car);
                w.Write((byte)action.Kind);
                w.Write(action.Sub);
                w.Write(action.Value);
                w.Write(action.Player);
            });
        }

        public static bool TryReadAction(byte[] payload, bool request, out WireAction action)
        {
            var read = new WireAction();
            var ok = Read(payload, r =>
            {
                if (r.ReadByte() != Format)
                    return false;
                if (request)
                    read.Resent = (r.ReadByte() & Resent) != 0;
                read.Car = r.ReadUInt32();
                read.Kind = (NetActionKind)r.ReadByte();
                read.Sub = r.ReadByte();
                read.Value = r.ReadByte();
                read.Player = r.ReadByte();
                return Enum.IsDefined(typeof(NetActionKind), read.Kind);
            });
            action = read;
            return ok;
        }

        public static byte[] Controls(CarControls controls)
        {
            return Write(w =>
            {
                w.Write(Format);
                foreach (var notch in controls.Levers)
                    w.Write(notch);
                w.Write(controls.CabooseValve);
                w.Write((byte)((controls.HasZone ? HasZone : 0) | (controls.Cut ? Cut : 0)));
                w.Write((byte)controls.Zone);
                w.Write(controls.ZoneHand);
                w.Write(controls.Asked);
                WriteIds(w, controls.Bleed);
                WriteIds(w, controls.Adjust);
                WriteIds(w, controls.Bail);
            });
        }

        public static bool TryReadControls(byte[] payload, out CarControls controls)
        {
            var read = new CarControls();
            var ok = Read(payload, r =>
            {
                if (r.ReadByte() != Format)
                    return false;
                for (var i = 0; i < read.Levers.Length; i++)
                    read.Levers[i] = r.ReadSByte();
                read.CabooseValve = r.ReadByte();
                var flags = r.ReadByte();
                read.HasZone = (flags & HasZone) != 0;
                read.Cut = (flags & Cut) != 0;
                read.Zone = (HandleZone)r.ReadByte();
                read.ZoneHand = r.ReadByte();
                read.Asked = r.ReadSingle();
                ReadIds(r, read.Bleed);
                ReadIds(r, read.Adjust);
                ReadIds(r, read.Bail);
                return Enum.IsDefined(typeof(HandleZone), read.Zone) && !float.IsNaN(read.Asked) && !float.IsInfinity(read.Asked);
            });
            if (ok)
                read.Normalize();
            controls = ok ? read : null;
            return ok;
        }

        public static byte[] Air(WireAir air)
        {
            return Write(w =>
            {
                w.Write(Format);
                w.Write(air.Sample);
                MirrorWire.Write(w, air.State);
                w.Write(air.Saved ?? "");
            });
        }

        public static bool TryReadAir(byte[] payload, out WireAir air)
        {
            var read = new WireAir();
            var ok = Read(payload, r =>
            {
                if (r.ReadByte() != Format)
                    return false;
                read.Sample = r.ReadUInt32();
                if (!MirrorWire.TryRead(r, out var state))
                    return false;
                read.State = state;
                read.Saved = r.ReadString();
                return read.State.IsValid();
            });
            air = ok ? read : null;
            return ok;
        }

        /// <summary>
        /// One unreliable message of as many of <paramref name="entries"/>, from <paramref name="start"/>, as fit under
        /// <see cref="MirrorWire.MessageLimit"/> bytes (their valves make them differ in size); <paramref name="count"/>
        /// says how many it took, at least one while any remain.
        /// </summary>
        public static byte[] Mirrors(IReadOnlyList<WireMirror> entries, int start, out int count)
        {
            var taken = MirrorWire.CountThatFits(entries, start, e => e.State);
            count = taken;
            return Write(w =>
            {
                w.Write(Format);
                w.Write((byte)taken);
                for (var i = start; i < start + taken; i++)
                {
                    w.Write(entries[i].Car);
                    w.Write(entries[i].Sample);
                    MirrorWire.Write(w, entries[i].State);
                }
            });
        }

        public static bool TryReadMirrors(byte[] payload, List<WireMirror> entries)
        {
            entries.Clear();
            var ok = Read(payload, r =>
            {
                if (r.ReadByte() != Format)
                    return false;
                var count = r.ReadByte();
                if (count > MaxMirrors)
                    return false;
                for (var i = 0; i < count; i++)
                {
                    var car = r.ReadUInt32();
                    var sample = r.ReadUInt32();
                    if (!MirrorWire.TryRead(r, out var state))
                        return false;
                    entries.Add(new WireMirror { Car = car, Sample = sample, State = state });
                }
                return payload.Length <= MirrorWire.MessageLimit;
            });
            if (!ok)
                entries.Clear();
            return ok;
        }

        public static byte[] Settings(WireSettings settings)
        {
            return Write(w =>
            {
                var s = settings.Settings;
                w.Write(Format);
                w.Write(settings.Version ?? "");
                w.Write(settings.Flavor ?? "");
                w.Write(s.Enabled);
                w.Write((byte)s.Equipment);
                w.Write(s.BrakeForceFromCar);
                w.Write((byte)s.FreightMode);
                w.Write(s.ManualEmptyLoaded);
                w.Write(s.WidenTrainBrakeHandles);
                w.Write((byte)s.LoadBraking);
                w.Write(s.DirectAdmission);
                w.Write(s.EveryEngineUsesSetting);
                w.Write(s.ChargingPressure);
                w.Write(s.H6ReleaseSpring);
                w.Write(s.DynamicInterlock);
                w.Write(s.ShoeFriction);
                w.Write(s.CarFaults);
            });
        }

        public static bool TryReadSettings(byte[] payload, out WireSettings settings)
        {
            var read = new WireSettings();
            var ok = Read(payload, r =>
            {
                if (r.ReadByte() != Format)
                    return false;
                read.Version = r.ReadString();
                read.Flavor = r.ReadString();
                read.Settings = new Net.ModelSettings
                {
                    Enabled = r.ReadBoolean(),
                    Equipment = (Equipment)r.ReadByte(),
                    BrakeForceFromCar = r.ReadBoolean(),
                    FreightMode = (BrakingMode)r.ReadByte(),
                    ManualEmptyLoaded = r.ReadBoolean(),
                    WidenTrainBrakeHandles = r.ReadBoolean(),
                    LoadBraking = (LoadBraking)r.ReadByte(),
                    DirectAdmission = r.ReadBoolean(),
                    EveryEngineUsesSetting = r.ReadBoolean(),
                    ChargingPressure = r.ReadSingle(),
                    H6ReleaseSpring = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean(),
                };
                // The three options arrived together. Reject a partial settings update.
                if (r.BaseStream.Position < r.BaseStream.Length)
                {
                    read.Settings.DynamicInterlock = r.ReadBoolean();
                    read.Settings.ShoeFriction = r.ReadBoolean();
                    read.Settings.CarFaults = r.ReadBoolean();
                }
                var s = read.Settings;
                return Enum.IsDefined(typeof(Equipment), s.Equipment) && Enum.IsDefined(typeof(BrakingMode), s.FreightMode)
                    && Enum.IsDefined(typeof(LoadBraking), s.LoadBraking) && !float.IsNaN(s.ChargingPressure) && !float.IsInfinity(s.ChargingPressure);
            });
            settings = ok ? read : null;
            return ok;
        }

        private static void WriteIds(BinaryWriter w, List<byte> ids)
        {
            w.Write((byte)Math.Min(ids.Count, byte.MaxValue));
            for (var i = 0; i < ids.Count && i < byte.MaxValue; i++)
                w.Write(ids[i]);
        }

        private static void ReadIds(BinaryReader r, List<byte> ids)
        {
            var count = r.ReadByte();
            for (var i = 0; i < count; i++)
                ids.Add(r.ReadByte());
        }

        private static byte[] Write(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                    write(writer);
                return stream.ToArray();
            }
        }

        // The payload read whole by read, which says whether what it read is sound.
        private static bool Read(byte[] payload, Func<BinaryReader, bool> read)
        {
            if (payload == null || payload.Length == 0)
                return false;
            try
            {
                using (var stream = new MemoryStream(payload, false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8))
                    return read(reader) && stream.Position == stream.Length;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
