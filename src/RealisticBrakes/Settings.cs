using RealisticBrakes.Core;
using UnityEngine;
using UnityModManagerNet;

namespace RealisticBrakes
{
    /// <summary>Which family of car brake the model fits.</summary>
    public enum Equipment
    {
        European,
        American,

 Vacuum,

 Russian,
    }

    /// <summary>How American freight cars' brakes are sized for their load.</summary>
    public enum LoadBraking
    {
        /// <summary>
        /// As in the steam era: no empty/load equipment, so every car brakes
        /// with the force sized to its empty weight, loaded or not (ICS, The
        /// Westinghouse Air-Brake Handbook, 1918).
        /// </summary>
        Period,

        /// <summary>Automatic empty/load equipment, as on modern heavy cars: a loaded car brakes with its loaded force.</summary>
        EmptyLoad,
    }

    /// <summary>The unit the mod's text gives pressures in.</summary>
    public enum PressureUnit
    {
        Bar,
        Psi,
    }

    // The settings, in the order the mod's window and the Comms Tablet show them: the brake model, the cab, the display,
    // and the keys last. Labels stay short; the rest is each one's tooltip. Moving a field doesn't break a saved
    // Settings.xml, which is read by name; renaming one does.
    public class Settings : UnityModManager.ModSettings, IDrawable
    {
        // The model settings a multiplayer host gives its guests (Sim.Net.ModelSettings) say so in their tooltips.
        private const string HostApplies = "\nIn multiplayer, the host's setting is used.";

        [Header("Brake model")]
        [Draw("Run the realistic brake", Tooltip = "Off: the game's own brake runs, from the pressures this one left." + HostApplies)]
        public bool Enabled = true;

        [Draw("Brake equipment", DrawType.ToggleGroup, Tooltip = "For the cars, and for the engines whose own isn't known (or every engine, with\nthe setting below). European: UIC distributors, graduated release, G/P; the\nengines keep a self-lapping independent. American: AB valves, direct release,\nretainers, emergency reservoirs; manual-lap engines (steamers, DM3) get the\nE-T (H-6 valve, S-6 independent), self-lapping engines the 26-L. Vacuum, every\nengine and car: British practice at 21 in, graduated both ways, slow on long\ntrains; steam engines have ejectors and a steam brake, their air pump shut and\nits handwheel blocked, the small ejector running while there's steam; diesels\nhave exhausters. Russian, every engine: the No. 394 brake valve (I to VI with\nVA) and the No. 254 independent, on European cars. Changing it re-reads every\ncar." + HostApplies)]
        public Equipment Equipment = Equipment.European;

        [Draw("Charging pressure, bar", DrawType.Slider, Min = 4.8, Max = 6.5, Precision = 1, VisibleOn = "Equipment|Russian", Tooltip = "What the No. 394 holds the brake pipe at in II, 4.8 to 6.5 bar; the cars charge\nto it. Changing it re-reads every car." + HostApplies)]
        public float ChargingPressure = 5.0f;

        [Draw("Every engine uses this equipment", InvisibleOn = "Equipment|Vacuum", Tooltip = "Off: each engine has its own prototype's: the S282, S060, and the American\ncustom engines American, the stock diesels and the BR95 European, the rest the\nsetting. The cars always use the setting." + HostApplies)]
        public bool EveryEngineUsesSetting;

        [Draw("Vacuum cars have direct admission valves", VisibleOn = "Equipment|Vacuum", Tooltip = "They let air straight into each cylinder, so a long train brakes in about half a\nminute (BR from the 1950s). Off, as before them, the rear of a long train is\nunbraked for some 20 s and takes about two minutes." + HostApplies)]
        // Synced in multiplayer whatever the build, so the session's packets read alike.
        public bool DirectAdmission = true;

        [Draw("Freight cars' braking for their load", DrawType.ToggleGroup, InvisibleOn = "Equipment|European", Tooltip = "American and vacuum freight cars only. Period (steam era): no empty/load valve;\nevery car brakes with its empty force, so loaded trains stop slower (use\nretainers on American grades). EmptyLoad (modern automatic): loaded cars brake\nwith their loaded force." + HostApplies)]
        public LoadBraking LoadBraking = LoadBraking.Period;

        [Draw("Freight cars brake with their own force", Tooltip = "Not their load's: a loaded car stops slower than an empty one, and each car's\nempty/loaded valve, set from its load, matters." + HostApplies)]
        public bool BrakeForceFromCar = true;

        [Draw("Iron brake shoes grip harder as you slow", Tooltip = "Cast iron shoes: at 60 km/h and over they brake with three quarters of the usual\nforce, near a stop with over twice. Stops from about 50 km/h stay about as\nlong, faster ones take longer. Ease the brakes off as you slow, or the wheels can slide,\nengines' first and sooner in the wet. Hand brakes don't change." + HostApplies)]
        public bool ShoeFriction;

        [Draw("Freight cars' G/P lever as they come into service", DrawType.ToggleGroup, Tooltip = "Passenger coaches and engines run in P." + HostApplies)]
        public BrakingMode FreightMode = BrakingMode.Goods;

        public bool ManualEmptyLoaded;

        [Draw("Power cut by the brakes on diesels and electrics", Tooltip = "European engines lose power while the brake pipe is under 3.5 bar, American ones\nwhen their PC switch opens on an emergency. Power comes back once the pipe has\nrecharged and the throttle is closed.")]
        public bool TractionCut = true;

        [Draw("Dynamic brake keeps the train brake off the engine", Tooltip = "While an engine's dynamic brake is on, the train brake doesn't apply that engine's\nown brakes, so the two don't slide its wheels. The independent still works, and\nan emergency applies everything. What was let off stays off until a release." + HostApplies)]
        public bool DynamicInterlock = true;

        [Draw("Cars have leaks and brake faults", Tooltip = "Every car's pipe leaks a little, some more. One car in a hundred has a cylinder\nthat doesn't hold air and doesn't brake, and one in a hundred can stick on\nuntil it's bled. A car keeps its faults. The brake test and \"Why won't it move?\"\nname such a car; cut it out by its lever and bleed it. Vacuum cars only leak." + HostApplies)]
        public bool CarFaults;

        [Draw("Air hoses can burst", Tooltip = "On the train you ride, about once in 100 km with 30 cars. The train goes into\nemergency: find the hose that's off, join it, and recharge.\nIn multiplayer, only on the host's train.")]
        public bool HoseBursts;

        [Header("Cab")]
        [Draw("Train brake handles gain notches", Tooltip = "Self-lapping handles gain a filling stroke past release (held 0.4 s; springs\nback when let go) and emergency past full service. Manual-lap handles (steam\nengines, DM3) gain release before running. The H-6 adds holding and a second service detent.\nTakes effect as a cab loads." + HostApplies)]
        public bool WidenTrainBrakeHandles = true;

        [Draw("Spring return on H-6 release", Tooltip = "By default, release starts immediately and stays where you leave it.\nWith the spring on, hold for 0.4 seconds to start release. Let go to return\nto running. Applies when the cab loads with added train brake notches." + HostApplies)]
        public bool H6ReleaseSpring;

        [Draw("Click the independent brake to bail off", Tooltip = "In VR, hold the lever and press the trigger. The engine's own brakes release\nfrom a train brake application; the train's stay on.")]
        public bool ClickToBailOff = true;

        [Draw("Equalizing reservoir hand on the main reservoir gauge", Tooltip = "On engines with a manual-lap brake valve: the steam engines, the DM3, and\ncustom engines such as the FPD-4. The gauge gains the equalizing reservoir's\nhand, blue; the main reservoir's turns red. A gauge with an equalizing hand of\nits own keeps it, and it reads the equalizing reservoir. Takes effect as a cab\nloads.")]
        public bool EqualizingHand = true;

        [Draw("Vacuum ejectors' volume, %", DrawType.Slider, Min = 0, Max = 200, VisibleOn = "Equipment|Vacuum", Tooltip = "The steam engines' vacuum ejectors, in the cab and outside. 100 is the mod's own\nlevel; 0 silences them. Takes effect at once.")]
        public int EjectorVolume = 100;

        [Header("Display")]
        [Draw("Brake handle positions by the crosshair", Tooltip = "Looking at an engine's train brake, independent brake, or brake valve cut-out,\nor a car's brake levers and bleed handle, shows where it stands (not in VR).\nBailing off, reservoir draining, and the booklet button show a notice. Off, the\nnotices go to the log only.")]
        public bool ShowValveText = true;

        [Draw("Power cut and restored notices", Tooltip = "A notice when the brakes cut a diesel's or electric's power (the brake pipe\nunder 3.5 bar, or the PC switch on an emergency) and when it comes back.\nOff, they go to the log only.")]
        public bool ShowPowerNotices = true;

        [Draw("Pressures in", DrawType.ToggleGroup, Tooltip = "The unit in this mod's text: the brake handles' positions, the notices, and the\npressure overlay. The gauges in the cab keep their own faces.")]
        public PressureUnit PressureUnit = PressureUnit.Bar;

        [Draw("Brake pressure overlay", Tooltip = "A box on the screen with each car's brake pressures, for the train you're on.")]
        public bool ShowOverlay;

        [Header("Keys")]
        [Draw("Bail-off key", Tooltip = "Bails off the engine you're on, as the click does. Unbound until you set it.")]
        public KeyBinding BailOffKey = new KeyBinding();

        [Draw("Angleichen key (European brake valves)", Tooltip = "While held on the engine you're on, slowly raises the brake pipe to at most\n5.5 bar, to free brakes that stick at 5.0; let go, it comes down at 0.1 bar a\nminute. Unbound until you set it.")]
        public KeyBinding AdjustKey = new KeyBinding();

        [Draw("\"Why won't it move?\" key", Tooltip = "Names what in the brakes holds the train you're on, the cars it's on, and what\nfrees them: hand brakes, a shut cock, a car still braked. Unbound until you set\nit. The key's answer shows even with the text by the crosshair off (not in VR).")]
        public KeyBinding HeldKey = new KeyBinding();

        [Draw("Brake test key", Tooltip = "On a standing train, starts a brake test: charge, apply, and release as the notice\nsays, and it tells you whether every car braked and let go, or which didn't.\nPress again to stop. Unbound until you set it (not in VR).")]
        public KeyBinding TestKey = new KeyBinding();


        public override void Save(UnityModManager.ModEntry modEntry)
        {
            // A guest in a session saves its own model settings, not the host's it is using (Sim.Net).
            var own = Sim.Net.OwnSettings;
            if (own == null)
            {
                Save(this, modEntry);
                return;
            }
            var host = Sim.Net.HostSettings ?? Sim.Net.ModelSettings.From(this);
            own.Value.To(this);
            Save(this, modEntry);
            host.To(this);
        }

        private Sim.Net.ModelSettings drawnModel;

        /// <summary>Notes the equipment as loaded, so only a change of it re-reads the cars.</summary>
        public void AcceptLoaded()
        {
            PressureText.Psi = PressureUnit == PressureUnit.Psi;
            drawnLevers = (Enabled, Equipment, ManualEmptyLoaded, BrakeForceFromCar);
            drawnModel = Sim.Net.ModelSettings.From(this);
        }

        // The settings that choose the cars' lever rows, as last fitted: none while the model is off.
        private (bool, Equipment, bool, bool) drawnLevers;

        public void OnChange()
        {
            PressureText.Psi = PressureUnit == PressureUnit.Psi;
            if (Sim.Net.IsGuest)
            {
                // Enforce host-owned model settings for the entire guest session (including edits from UMM or external UIs),
                // reverting them before any local rebuild while letting client-only settings apply and save freely.
                var host = Sim.Net.HostSettings ?? drawnModel;
                if (!host.SameAs(Sim.Net.ModelSettings.From(this)))
                    host.To(this);
            }
            var model = Sim.Net.ModelSettings.From(this);
            if (model.RequiresRebuild(drawnModel))
            {
                Sim.BrakeSets.Invalidate();
                Sim.TractionCuts.Reset();
            }
            // Turned off on Russian equipment too: the game's own brake reads II, the No. 254's released, as an application.
            if (drawnModel.Enabled && drawnModel.Equipment == Equipment.Russian && !(Enabled && Equipment == Equipment.Russian) && !Sim.Net.IsGuest)
                Controls.IndependentHandle.LeaveRussian();
            if (!Enabled || !TractionCut)
                Sim.TractionCuts.ReleaseAll();
            var levers = (Enabled, Equipment, ManualEmptyLoaded, BrakeForceFromCar);
            if (levers != drawnLevers)
            {
                drawnLevers = levers;
                Controls.CarLevers.RefitAll();
            }
            if (!model.SameAs(drawnModel))
            {
                drawnModel = model;
                if (!Sim.Net.IsGuest)
                    Sim.Net.NotifyHostSettingsChanged();
            }
        }
    }
}
