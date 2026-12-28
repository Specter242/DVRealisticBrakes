using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;
using Object = UnityEngine.Object;

namespace RealisticBrakes
{
    public static class Main
    {
        public static UnityModManager.ModEntry Mod { get; private set; }

        public static Settings Settings { get; private set; }

        /// <summary>The mod's patch classes that failed to apply this session, by name.</summary>
        internal static IReadOnlyList<string> FailedPatches { get; private set; } = new string[0];

        /// <summary>The optional patch classes that failed to apply this session, which the brake runs without.</summary>
        internal static ICollection<Type> FailedOptionalPatches { get; } = new HashSet<Type>();

        /// <summary>Whether the model runs the brake: the setting, and every patch in place.</summary>
        public static bool Active => Settings != null && Settings.Enabled && FailedPatches.Count == 0;

        // Entry method named in Info.json. Patches stay applied until the game
        // restarts; the setting switches the model on and off, the stock brake
        // taking over from the pressures it left.
        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Mod = modEntry;
            modEntry.Logger.Log($"Realistic Brakes {modEntry.Info.Version}, {Build}");
            Settings = UnityModManager.ModSettings.Load<Settings>(modEntry);
            Settings.AcceptLoaded();
            modEntry.Logger.Log($"Local brake equipment: {Settings.Equipment}, Every engine uses this equipment: {Settings.EveryEngineUsesSetting}");
            modEntry.OnGUI = _ =>
            {
                if (FailedPatches.Count > 0)
                    GUILayout.Label(StandAsideWarning.Message + " The log names what failed.");
                var isGuest = Sim.Net.IsGuest;
                var hostModel = isGuest ? (Sim.Net.HostSettings ?? Sim.Net.ModelSettings.From(Settings)) : default;
                if (isGuest)
                    GUILayout.Label("In multiplayer: brake model settings come from the host.");
                Settings.Draw(modEntry);
                if (isGuest && !hostModel.SameAs(Sim.Net.ModelSettings.From(Settings)))
                {
                    hostModel.To(Settings);
                    Settings.AcceptLoaded();
                }
                DrawBooklet();
            };
            modEntry.OnSaveGUI = _ => Settings.Save(modEntry);

            var harmony = new Harmony(modEntry.Info.Id);
            var failed = new List<string>();
            // The game's internal fields the model reaches through handles of its own, made as these types are first
            // used: one gone after a game update fails like a patch, here, and not later in the middle of a frame.
            foreach (var type in new[] { typeof(Sim.CarAir), typeof(Sim.HandBrakeHold) })
            {
                try
                {
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle);
                }
                catch (Exception e)
                {
                    failed.Add(type.FullName);
                    modEntry.Logger.Error($"{type.FullName} can't reach the game's brake: {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}");
                }
            }
            foreach (var type in LoadableTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0))
            {
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception e)
                {
                    var message = $"Patch {type.FullName} failed: {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
                    if (type.IsDefined(typeof(OptionalPatchAttribute), false))
                    {
                        // A convenience beside the brake (the bail click, the widened handles): the brake runs without it.
                        FailedOptionalPatches.Add(type);
                        modEntry.Logger.Warning(message);
                        continue;
                    }
                    failed.Add(type.FullName);
                    modEntry.Logger.Error(message);
                }
            }
            FailedPatches = failed;
            if (failed.Count > 0)
            {
                // Half a brake is worse than the stock one: undo ours and leave the game's.
                harmony.UnpatchAll(modEntry.Info.Id);
                modEntry.Logger.Error("Realistic Brakes stands aside: the stock brake runs.");
                // And says so in the game: the mod manager lists the mod as loaded either way.
                var aside = new GameObject("[RealisticBrakes]");
                Object.DontDestroyOnLoad(aside);
                aside.AddComponent<Notice>();
                aside.AddComponent<StandAsideWarning>();
                return true;
            }
            // DvMp first: where it runs, the player driving a train simulates it, and this mod's sync follows that. The
            // Multiplayer mod's link starts only without it.
            var dvmp = UnityModManager.FindMod("DvMp");
            var multiplayer = UnityModManager.FindMod("Multiplayer");
            if (dvmp != null && dvmp.Enabled)
            {
                try
                {
                    StartDvMp();
                    modEntry.Logger.Log("DvMp is loaded: each train's brakes run where it is driven, and the car levers, held bleeds, bail-offs, the handles' added notches, and the host's brake settings sync with it.");
                }
                catch (Exception e)
                {
                    modEntry.Logger.Warning($"DvMp is loaded, but its API couldn't be reached ({e.GetBaseException().Message}): Realistic Brakes won't sync its own controls.");
                }
                if (multiplayer != null && multiplayer.Enabled)
                    modEntry.Logger.Warning("Both DvMp and Multiplayer are loaded: Realistic Brakes syncs through DvMp only.");
            }
            else if (multiplayer != null && multiplayer.Enabled)
            {
                try
                {
                    StartMultiplayer();
                    modEntry.Logger.Log("Multiplayer is loaded: the car levers, held bleeds, bail-offs, the handles' added notches, and the host's brake settings sync through the host.");
                }
                catch (Exception e)
                {
                    modEntry.Logger.Warning($"Multiplayer is loaded, but its API couldn't be reached ({e.GetBaseException().Message}): Realistic Brakes won't sync its own controls.");
                }
            }
            var firing = UnityModManager.FindMod("RealisticFiring");
            if (firing != null && firing.Enabled)
                modEntry.Logger.Log("Realistic Firing is loaded: its air pump fits reach the model, and a click on the independent lever bails off through this mod while it runs the brake.");

            var host = new GameObject("[RealisticBrakes]");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<AirOverlay>();
            host.AddComponent<Notice>();
            host.AddComponent<Sim.HandBrakeHold>();
            host.AddComponent<Controls.ChargeNotice>();
            host.AddComponent<Controls.HeldNotice>();
            host.AddComponent<Controls.BrakeTestKey>();
            host.AddComponent<Sim.HoseBursts>();
            host.AddComponent<Controls.AdjustKey>();
            modEntry.Logger.Log("Realistic Brakes: the model runs every brake set.");
            return true;
        }

        internal const string BuildFlavor = "public";

        /// <summary>
        /// Which build this is, for the log: the public release or a test
        /// build, and the commit it was built from. Both carry the same
        /// version, and a log couldn't be matched to a build.
        /// </summary>
        internal static string Build
        {
            get
            {
                const string flavor = "public release";
                var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                var plus = version == null ? -1 : version.IndexOf('+');
                if (plus < 0 || plus + 1 >= version.Length)
                    return flavor;
                var commit = version.Substring(plus + 1);
                return $"{flavor}, commit {(commit.Length > 10 ? commit.Substring(0, 10) : commit)}";
            }
        }

        // The integrations with optional mods are assemblies of their own beside this one, loaded only when those mods are: the mod
        // manager loads every type of this assembly, and one needing a mod that isn't there failed the whole mod (seen on the
        // laptop, 2026-10-27, with the Multiplayer mod disabled).
        private static void StartMultiplayer() => StartIntegration("RealisticBrakes.Multiplayer", "RealisticBrakes.Sim.MultiplayerLink");

        private static void StartDvMp() => StartIntegration("RealisticBrakes.DvMp", "RealisticBrakes.Sim.DvMpLink");

        // Loaded from its bytes: with no folder of its own, its reference to this assembly binds to the one the mod manager
        // loaded (from a cached copy), never a second copy of the file beside it, whose state would be its own.
        private static void StartIntegration(string assembly, string type, params object[] arguments)
        {
            var loaded = Assembly.Load(System.IO.File.ReadAllBytes(System.IO.Path.Combine(Mod.Path, assembly + ".dll")));
            var start = loaded.GetType(type, true).GetMethod("Start", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (start == null)
                throw new MissingMethodException(type, "Start");
            start.Invoke(null, arguments);
            var copies = AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name == Assembly.GetExecutingAssembly().GetName().Name);
            if (copies > 1)
                Mod.Logger.Warning($"{assembly} loaded a second copy of Realistic Brakes: its link may not reach the running mod");
        }

        // The brake booklet's spawn button, in a loaded game.
        private static void DrawBooklet()
        {
            GUILayout.Space(8f);
            GUILayout.Label(Controls.BrakeBooklet.Title);
            if (!Controls.BrakeBooklet.CanSpawn)
            {
                GUILayout.Label("The brake booklet is in your inventory with the game's other booklets. Load a game to spawn another here.");
                return;
            }
            if (GUILayout.Button("Spawn the brake booklet", GUILayout.ExpandWidth(false)))
                Controls.BrakeBooklet.Spawn();
        }


        // The mod's types (all of them load: none needs another mod's assembly).
        private static IEnumerable<Type> LoadableTypes()
        {
            try
            {
                return Assembly.GetExecutingAssembly().GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t != null);
            }
        }

        private static bool reported;

        // The M62's mod: its prefix stands the game's train brake aside on the M62 alone, and the trains it's in are left to it
        // (BrakeSets.RunByM62), so it doesn't fight the model.
        private const string M62Id = "M62-130";

        /// <summary>
        /// Names, once, at the first brake tick (every mod loaded by then),
        /// other mods that replace the same stock brake methods (Valve 394,
        /// Self-Lapping Brakes, and the like). Postfixes alone, such as Leak
        /// Down's, are fine; another prefix on an air method fights the
        /// model, or is skipped along with the stock method.
        /// </summary>
        internal static void ReportOtherBrakeModsOnce()
        {
            if (reported)
                return;
            reported = true;
            var modEntry = Mod;
            var brake = typeof(DV.Simulation.Brake.BrakeSystem);
            var others = new HashSet<string>();
            foreach (var name in new[] { "SimulateTrainBrake", "SimulateCarControlValve", "SimulateLocoControlValve", "SimulateCompressor", "TargetCylinderPressure" })
            {
                var method = AccessTools.Method(brake, name);
                var info = method == null ? null : Harmony.GetPatchInfo(method);
                if (info == null)
                    continue;
                foreach (var patch in info.Prefixes.Concat(info.Transpilers))
                    if (patch.owner != modEntry.Info.Id && patch.owner != M62Id)
                        others.Add(patch.owner);
            }
            if (others.Count > 0)
                modEntry.Logger.Warning($"Other mods also replace the stock brake ({string.Join(", ", others)}); the two will fight. Use one brake mod at a time.");
        }
    }

    /// <summary>
    /// Marks a patch class that isn't part of the brake itself: if it fails
    /// to apply, the mod warns and runs on without it, instead of standing
    /// aside for the stock brake.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class OptionalPatchAttribute : Attribute
    {
    }
}
