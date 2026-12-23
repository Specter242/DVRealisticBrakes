using System;
using System.Collections.Generic;

namespace RealisticBrakes.Core
{
    /// <summary>The braking mode a car's G/P lever selects (UIC 543).</summary>
    public enum BrakingMode
    {
        /// <summary>Goods: the cylinders fill in 18–30 s and release in 45–60 s, to keep a long train's couplers whole.</summary>
        Goods,

        /// <summary>Passenger: fill in 3–5 s, release in 15–20 s.</summary>
        Passenger,
    }

    /// <summary>The empty/loaded changeover lever on a freight car.</summary>
    public enum LoadSetting
    {
        Loaded,
        Empty,

        /// <summary>The Russian No. 483's middle load stage; no other valve has one.</summary>
        Medium,
    }

    /// <summary>
    /// The sizes and settings of a UIC car's brake: its reservoirs, cylinder,
    /// and the distributor's chokes and thresholds. The defaults are a
    /// two-axle-bogie freight car's. Each value's source is on it; the
    /// orifice bores are set to meet UIC 543's times and are checked by the
    /// tests, not taken from a drawing.
    /// </summary>
    public sealed class UicDistributorSpec
    {
        /// <summary>The control (command) reservoir, m³: 15 L (Pugi et al. 2004, the Westinghouse U).</summary>
        public double ControlReservoirVolume { get; set; } = 0.015;

        /// <summary>The auxiliary reservoir, m³: 125 L on a GS freight car (Pugi et al. 2004).</summary>
        public double AuxiliaryReservoirVolume { get; set; } = 0.125;

        /// <summary>The brake cylinder at working stroke with its pipe, m³ (inferred: a 16-inch cylinder).</summary>
        public double CylinderVolume { get; set; } = 0.016;

        /// <summary>The quick-service chamber the first stage vents the pipe into, m³ (inferred; sized for the pipe's drop to run down the train).</summary>
        public double QuickServiceVolume { get; set; } = 0.001;

        /// <summary>
        /// How far under the control reservoir the pipe must fall to apply,
        /// Pa (inferred). Together with
        /// <see cref="ControlFollowSeconds"/> it meets UIC 540: apply within
        /// 1.2 s of a 0.6 bar drop over 6 s, but not for 0.3 bar a minute.
        /// </summary>
        public double ApplyThreshold { get; set; } = 0.1 * Air.Bar;

        /// <summary>
        /// The time constant, s, with which the control reservoir follows the
        /// pipe through its charging choke while released (inferred, set by
        /// UIC 540's sensitivity and insensitivity as above).
        /// </summary>
        public double ControlFollowSeconds { get; set; } = 15;

        /// <summary>The same for a pipe under the control reservoir, which empties back into it: longer, a slower fall applies the car; NaN for no other.</summary>
        public double ControlEmptySeconds { get; set; } = double.NaN;

 public double ControlReservoirLimit { get; set; } = 5.4 * Air.Bar;

        /// <summary>The control reservoir's limit at the working pressure alone, gauge Pa, for American equipment's distributors.</summary>
        public const double RunningLimit = 5.0 * Air.Bar;

        /// <summary>The pipe must come back within this of the control reservoir for the valve to release fully, Pa (inferred).</summary>
        public double ReleaseThreshold { get; set; } = 0.05 * Air.Bar;

        /// <summary>The pipe reduction that gives full service, Pa: 1.5 bar (UIC; Melzi and Grasso 2018).</summary>
        public double FullServiceReduction { get; set; } = 1.5 * Air.Bar;

        /// <summary>Full-service cylinder pressure, gauge Pa: 3.8 bar (UIC; Pugi et al. give 4.85 bar absolute).</summary>
        public double MaximumCylinder { get; set; } = 3.8 * Air.Bar;

        /// <summary>
        /// The cylinder pressure of an emergency, gauge Pa: a UIC distributor's
        /// is its full service (NaN). An American coach's graduated-release
        /// equipment gives more, as its triple valves did: an emergency
        /// "equalize[s] at about 60 lb … instead of at 50 lb" (ICS p. 184).
        /// </summary>
        public double EmergencyCylinder { get; set; } = double.NaN;

        /// <summary>A reduction past this, Pa, is an emergency (well past full service's 1.5 bar).</summary>
        public double EmergencyReduction { get; set; } = 2.5 * Air.Bar;

        /// <summary>
        /// An American passenger coach's graduated-release equipment at the
        /// game's 5 bar pipe (the 70 lb pipe of the PM and LN equipment; ICS
        /// pp. 223–239): graduated on and off, quick to apply and release
        /// (Passenger), full service at the freight car's 3.8 bar, and an
        /// emergency about a sixth higher, 4.4 bar: as high as its auxiliary
        /// reservoir, levelled with the cylinder, reaches.
        /// </summary>
        public static UicDistributorSpec AmericanCoach() => new UicDistributorSpec { EmergencyCylinder = 4.4 * Air.Bar, ControlReservoirLimit = RunningLimit };

        /// <summary>
        /// The first stage's cylinder pressure, gauge Pa: the brake comes on
        /// at least this far at once, quickly, to take up the rigging (Pugi
        /// et al.: faster filling under 1.6 bar absolute; the figure is
        /// inferred).
        /// </summary>
        public double FirstStageCylinder { get; set; } = 0.6 * Air.Bar;

        /// <summary>The share of loaded cylinder pressure the empty setting gives (inferred: about 1.6 of 3.8 bar).</summary>
        public double EmptyRatio { get; set; } = 0.42;

 public double EmptyTakeUp { get; set; } = BrakeRigging.StockTakeUp;

        /// <summary>
        /// The empty setting's cylinder pressure, gauge Pa, for <paramref name="loaded"/> on the loaded one:
        /// <see cref="EmptyRatio"/> of full service at full service, and under it in step with the loaded car's force.
        /// Scaled whole, a light application stayed under the take-up and an empty car didn't brake (tracker #473).
        /// </summary>
        public double EmptyTarget(double loaded) => Proportioned(loaded, EmptyRatio * MaximumCylinder);

        /// <summary>The middle load stage's cylinder pressure at full service, gauge Pa (the No. 483); NaN on a valve without one.</summary>
        public double MediumCylinder { get; set; } = double.NaN;

        /// <summary>Whether the valve has a middle load stage.</summary>
        public bool HasMedium => !double.IsNaN(MediumCylinder);

        /// <summary>The middle stage's cylinder pressure, gauge Pa, for <paramref name="loaded"/> on the loaded one, proportioned as the empty one's is.</summary>
        public double MediumTarget(double loaded) => HasMedium ? Proportioned(loaded, MediumCylinder) : loaded;

        private double Proportioned(double loaded, double full)
        {
            var takeUp = Math.Min(EmptyTakeUp, full);
            return loaded <= takeUp ? loaded : takeUp + (loaded - takeUp) * (full - takeUp) / (MaximumCylinder - takeUp);
        }

        /// <summary>
        /// How far the pipe must rise from its lowest for the valve to let the whole application go, Pa (direct release, the
        /// Russian valves'); NaN on a valve that releases in steps with the pipe, as a UIC distributor must.
        /// </summary>
        public double DirectReleaseRise { get; set; } = double.NaN;

        /// <summary>Whether a valve with direct release has it with the lever in Goods only: the No. 483's plain setting, its other the mountain one.</summary>
        public bool GraduatedInPassenger { get; set; }

        /// <summary>Whether the valve releases an application whole with the lever at <paramref name="mode"/>.</summary>
        public bool ReleasesWhole(BrakingMode mode) => !double.IsNaN(DirectReleaseRise) && !(GraduatedInPassenger && mode == BrakingMode.Passenger);

        /// <summary>How fast the pipe must fall for the valve's emergency accelerator to open it to the air, Pa/s (the No. 292); NaN without one.</summary>
        public double AcceleratorRate { get; set; } = double.NaN;

        /// <summary>The emergency accelerator's port.</summary>
        public Orifice Accelerator { get; set; } = new Orifice(20.0);

        /// <summary>The Russian No. 483's middle and loaded stages, gauge Pa: the middle of KirVeliky's 2.7 to 3.2 and 3.9 to 4.4 bar.</summary>
        public const double Russian483Medium = 2.95 * Air.Bar, Russian483Loaded = 4.15 * Air.Bar;

 public static UicDistributorSpec Russian483(double charging) => new UicDistributorSpec
        {
            ControlReservoirVolume = 0.006,
            AuxiliaryReservoirVolume = 0.078,
            CylinderVolume = 0.020,
            ControlReservoirLimit = charging,
            // Applies once a service reduction has taken 0.3 to 0.4 bar out of the pipe.
            ApplyThreshold = 0.3 * Air.Bar,
            // Not for 0.3 bar in a minute, but in the No. 394's slow service (VA), 0.5 bar in 15 to 20 s, to a long train's end.
            ControlEmptySeconds = 45,
            MaximumCylinder = Russian483Loaded,
            MediumCylinder = Russian483Medium,
            EmptyRatio = 1.6 / 4.15,
            DirectReleaseRise = 0.17 * Air.Bar,
            GraduatedInPassenger = true,
            ApplyGoods = new Orifice(2.5),
            ApplyPassenger = new Orifice(2.5),
            ReleaseGoods = new Orifice(3.2),
            ReleasePassenger = new Orifice(2.35),
            AuxiliaryFastCharging = new Orifice(2.0),
        };

        /// <summary>
        /// The Russian No. 292 passenger distributor (tracker #57), to
        /// KirVeliky's bench figures: direct release, and an accelerator that
        /// opens the pipe to the air in an emergency. The lever's Passenger
        /// is its short-train setting (К), Goods its long-train one (Д).
        /// </summary>
        public static UicDistributorSpec Russian292(double charging) => new UicDistributorSpec
        {
            AuxiliaryReservoirVolume = 0.075,
            CylinderVolume = 0.020,
            ControlReservoirLimit = charging,
            // Applies once a service reduction has taken 0.2 to 0.3 bar out of the pipe.
            ApplyThreshold = 0.2 * Air.Bar,
            ControlEmptySeconds = 25,
            MaximumCylinder = 4.0 * Air.Bar,
            DirectReleaseRise = 0.17 * Air.Bar,
            AcceleratorRate = 0.8 * Air.Bar,
            FirstStage = new Orifice(5.0),
            ApplyGoods = new Orifice(2.6),
            ApplyPassenger = new Orifice(4.2),
            ReleaseGoods = new Orifice(3.1),
            ReleasePassenger = new Orifice(4.4),
            AuxiliaryFastCharging = new Orifice(2.0),
        };

        /// <summary>The first stage's port from the auxiliary reservoir to the cylinder.</summary>
        public Orifice FirstStage { get; set; } = new Orifice(4.0);

        /// <summary>The application choke in Goods (set to UIC 543's 18–30 s).</summary>
        public Orifice ApplyGoods { get; set; } = new Orifice(1.73);

        /// <summary>The application choke in Passenger (set to UIC 543's 3–5 s).</summary>
        public Orifice ApplyPassenger { get; set; } = new Orifice(4.4);

        /// <summary>The release choke in Goods (set to UIC 543's 45–60 s).</summary>
        public Orifice ReleaseGoods { get; set; } = new Orifice(1.75);

        /// <summary>The release choke in Passenger (set to UIC 543's 15–20 s).</summary>
        public Orifice ReleasePassenger { get; set; } = new Orifice(3.0);

        /// <summary>The quick-service port from the pipe into its chamber.</summary>
        public Orifice QuickService { get; set; } = new Orifice(4.0);

        /// <summary>The auxiliary reservoir's charging choke behind its check valve.</summary>
        public Orifice AuxiliaryCharging { get; set; } = new Orifice(1.6);

        /// <summary>
        /// The wider charging path once the pipe stands this far over the
        /// auxiliary reservoir, Pa: 0.4 bar (Pugi et al. 2004, the auxiliary
        /// reservoir filling device).
        /// </summary>
        public double FastChargingDifference { get; set; } = 0.4 * Air.Bar;

        /// <summary>The fast charging path's choke.</summary>
        public Orifice AuxiliaryFastCharging { get; set; } = new Orifice(2.5);

        /// <summary>The isolated car's cylinder vent.</summary>
        public Orifice IsolatedVent { get; set; } = new Orifice(2.0);

        /// <summary>
        /// The release valve's vent, which empties the control reservoir on a
        /// pull, and the auxiliary reservoir too while held (inferred). A car
        /// standing fully applied off air lets go about 6 s after a pull, then
        /// its cylinder exhausts at its G or P release time. Held, the
        /// auxiliary reservoir drains in about 50 s.
        /// </summary>
        public Orifice ReleaseValve { get; set; } = new Orifice(6.0);
    }

    /// <summary>
    /// A UIC car's three-pressure distributor with its reservoirs and brake
    /// cylinder. It compares the brake pipe with the control reservoir,
    /// which holds the pipe's charged pressure as its memory, and sets the
    /// cylinder by how far the pipe has fallen under it. So the brake
    /// applies and releases in steps (graduated release).
    ///
    /// The auxiliary reservoir charges from the pipe through a check valve,
    /// whenever the pipe stands above it: the pipe can fall while every
    /// reservoir stays full, the reservoirs never feed the pipe, and
    /// repeated applications can't use the brake up. Released, the control
    /// reservoir follows the pipe through a fine choke, so a slow leak
    /// doesn't apply the brake. A low-pressure overcharge (a filling stroke)
    /// overcharges it too, up to its limiter, and brakes then drag unless
    /// the overcharge is let down slowly. Applying, the first stage vents a little pipe air
    /// into the quick-service chamber, which carries the drop on to the next
    /// car.
    /// </summary>
    public sealed class UicDistributor : ICarValve
    {
        /// <summary>How far the pipe must rise from its lowest for the valve to count it a release, Pa (inferred).</summary>
        private const double ReleasingMargin = 0.03 * Air.Bar;

        private readonly UicDistributorSpec spec;
        private readonly Restriction controlCharging;
        private readonly Restriction controlEmptying;

        // The deepest reduction of this application, Pa.
        private double deepestReduction;

        public UicDistributor(UicDistributorSpec spec = null)
        {
            this.spec = spec ?? new UicDistributorSpec();
            ControlReservoir = new Chamber(this.spec.ControlReservoirVolume);
            AuxiliaryReservoir = new Chamber(this.spec.AuxiliaryReservoirVolume);
            Cylinder = new Chamber(this.spec.CylinderVolume);
            QuickServiceChamber = new Chamber(this.spec.QuickServiceVolume);
            controlCharging = Restriction.WithTimeConstant(this.spec.ControlReservoirVolume, this.spec.ControlFollowSeconds);
            controlEmptying = double.IsNaN(this.spec.ControlEmptySeconds) ? controlCharging
                : Restriction.WithTimeConstant(this.spec.ControlReservoirVolume, this.spec.ControlEmptySeconds);
        }

        public UicDistributorSpec Spec => spec;

        public Chamber ControlReservoir { get; }

 public double ControlReservoirCeiling { get; set; } = double.NaN;

        // The control reservoir's limit now: the distributor's own, or the line's ceiling where that is lower.
        private double ControlLimit =>
            double.IsNaN(ControlReservoirCeiling) ? spec.ControlReservoirLimit : Math.Min(spec.ControlReservoirLimit, ControlReservoirCeiling);

        public Chamber AuxiliaryReservoir { get; }

        public Chamber Cylinder { get; }

        public Chamber QuickServiceChamber { get; }

        /// <summary>The valve's chambers.</summary>
        public IReadOnlyList<Chamber> Chambers => new[] { ControlReservoir, AuxiliaryReservoir, Cylinder, QuickServiceChamber };

        public double FullServiceCylinder => spec.MaximumCylinder;

        /// <summary>Sets the empty setting's full-service cylinder pressure, gauge Pa.</summary>
        public void SetEmptyCylinder(double cylinder) => spec.EmptyRatio = Math.Max(0, Math.Min(1, cylinder / spec.MaximumCylinder));

        public double ChargeFlow { get; private set; }

        /// <summary>Whether the valve stands out of release: the control reservoir sealed and the cylinder set from it.</summary>
        public bool Applied { get; private set; }

        /// <summary>The G/P lever.</summary>
        public BrakingMode Mode { get; set; } = BrakingMode.Goods;

        /// <summary>The empty/loaded lever.</summary>
        public LoadSetting Load { get; set; } = LoadSetting.Loaded;

 public bool Isolated
        {
            get => isolated;
            set
            {
                if (isolated == value)
                    return;
                isolated = value;
                isolatedReleased = false;
                releaseValveOpen = false;
            }
        }

        private bool isolated;

        // Cut out and its release pulled: the cylinder and the control chamber stay vented until it's cut in.
        private bool isolatedReleased;

        /// <summary>Cut out and still braked by the control chamber's air: the release wants pulling.</summary>
        public bool IsolatedHolding => isolated && !isolatedReleased && Cylinder.Pressure - Air.Atmosphere > 0.05 * Air.Bar;

        /// <summary>The air taken from the pipe in the last step, kg/s.</summary>
        public double PipeDraw { get; private set; }

        /// <summary>The air put into the cylinder in the last step, kg/s, for the airflow's sound.</summary>
        public double FillFlow { get; private set; }

        /// <summary>The air let out of the cylinder in the last step, kg/s, for the exhaust's sound.</summary>
        public double ExhaustFlow { get; private set; }

        /// <summary>The cylinder pressure the valve is holding toward, gauge Pa.</summary>
        public double TargetCylinder { get; private set; }

        /// <summary>The deepest reduction of the application in hand, Pa: the first stage holds until the pipe rises from it.</summary>
        public double DeepestReduction => deepestReduction;

        /// <summary>
        /// Sets whether the valve stands applied and its application's deepest
        /// reduction, as saved: a car in the middle of a graduated release
        /// comes back exactly where it was.
        /// </summary>
        public void RestoreLatch(bool applied, double deepest)
        {
            Applied = applied;
            deepestReduction = applied ? Math.Max(0, deepest) : 0;
        }

        /// <summary>
        /// Charges every chamber to <paramref name="pressure"/> Pa, released:
        /// a car found standing charged, or a test's starting point.
        /// </summary>
        public void ChargeTo(double pressure)
        {
            ControlReservoir.Pressure = pressure;
            AuxiliaryReservoir.Pressure = pressure;
            Cylinder.Pressure = Air.Atmosphere;
            QuickServiceChamber.Pressure = Air.Atmosphere;
            followed = settled = double.NaN;
            Accelerating = false;
            Applied = false;
            TargetCylinder = 0;
        }

        /// <summary>
        /// Sets the chambers to pressures read from the game (a save, or the
        /// stock brake's state when this car first came under the model), Pa
        /// absolute. The valve stands applied if the pipe at
        /// <paramref name="pipe"/> Pa is under the control reservoir by its
        /// threshold.
        /// </summary>
        public void Restore(double control, double auxiliary, double cylinder, double pipe)
        {
            followed = settled = double.NaN;
            Accelerating = false;
            ControlReservoir.Pressure = control;
            AuxiliaryReservoir.Pressure = auxiliary;
            Cylinder.Pressure = Math.Max(Air.Atmosphere, cylinder);
            QuickServiceChamber.Pressure = Air.Atmosphere;
            Applied = control - pipe > spec.ApplyThreshold;
            deepestReduction = Applied ? control - pipe : 0;
            TargetCylinder = 0;
        }

        /// <summary>
        /// The chambers as a multiplayer host has them, Pa absolute. The
        /// latch follows them, and the accelerator starts afresh: stale, they
        /// opened it, or let the car go, once a guest's own game ran the brake
        /// again (a review, 2026-12-22).
        /// </summary>
        public void Mirror(double control, double auxiliary, double cylinder, double pipe)
        {
            followed = settled = double.NaN;
            Accelerating = false;
            ControlReservoir.Pressure = control;
            AuxiliaryReservoir.Pressure = auxiliary;
            Cylinder.Pressure = cylinder;
            var reduction = control - pipe;
            if (reduction > spec.ApplyThreshold)
                Applied = true;
            else if (reduction < ReleaseThreshold)
                Applied = false;
            deepestReduction = Applied ? Math.Max(deepestReduction, reduction) : 0;
        }

        // The release valve, opened by a pull: it vents the control reservoir until the distributor lets go, then closes by itself.
        private bool releaseValveOpen;

        /// <summary>
        /// A short pull on the release valve, as on a UIC distributor's
        /// release device: it vents the control reservoir until the
        /// distributor lets go of the cylinder, then closes by itself. A car
        /// standing off air releases and stays released; its auxiliary
        /// reservoir keeps its air.
        /// </summary>
        public void PullRelease()
        {
            releaseValveOpen = true;
            Pulls++;
        }

        /// <inheritdoc/>
        public int Pulls { get; private set; }

        /// <summary>Whether the release valve stands open from a pull, until the distributor lets go; on a cut-out car, once pulled, until it's cut in.</summary>
        public bool ReleaseValveOpen => releaseValveOpen || (isolated && isolatedReleased);

        /// <summary>Restores the release valve, as saved (a review, 2026-10-27: a car saved mid-release stayed applied).</summary>
        public void RestoreReleaseValve(bool open)
        {
            releaseValveOpen = open;
            if (isolated && open)
                isolatedReleased = true;
        }

        /// <summary>The release valve held open (a long pull): the auxiliary reservoir drains too, taking the car off air.</summary>
        public bool ReleaseHeld { get; set; }

        /// <summary>Whether the distributor sticks applied (<see cref="CarFaults"/>): the pipe at its running pressure doesn't free it, a filling stroke or its release valve does.</summary>
        public bool Sticks { get; set; }

        /// <summary>How far under the control reservoir the pipe may stand, and the distributor let go, Pa; negative on one that sticks, until its release valve is open.</summary>
        public double ReleaseThreshold => Sticks && !releaseValveOpen && !ReleaseHeld ? -StickingRise : spec.ReleaseThreshold;

        // How far over its control reservoir the pipe frees a distributor that sticks, Pa.
        private const double StickingRise = 0.1 * Air.Bar;

        /// <inheritdoc/>
        public double IndependentCylinder { get; set; }

        /// <summary>Advances the valve <paramref name="dt"/> s against its car's section of <paramref name="pipe"/>.</summary>
        public void Step(Chamber pipe, double dt)
        {
            var pipeBefore = pipe.Mass;
            var exhausted = 0.0;
            FillFlow = 0;
            ChargeFlow = 0;
            if (isolated)
            {
                // Cut in again, the accelerator starts from the pipe as it then stands.
                followed = settled = double.NaN;
                Accelerating = false;
                Applied = false;
                TargetCylinder = 0;
                // A pull, short or held, vents the cylinder and the control chamber for as long as the car stays cut out.
                if (releaseValveOpen || ReleaseHeld)
                    isolatedReleased = true;
                releaseValveOpen = false;
                // The isolating cock opens the auxiliary reservoir to the air through the release valve's port.
                exhausted += spec.ReleaseValve.Vent(AuxiliaryReservoir, dt);
                exhausted += spec.IsolatedVent.Vent(QuickServiceChamber, dt);
                if (isolatedReleased)
                {
                    exhausted += spec.ReleaseValve.Vent(ControlReservoir, dt);
                    exhausted += spec.IsolatedVent.Vent(Cylinder, dt);
                }
                else if (ControlReservoir.Pressure > Cylinder.Pressure)
                {
                    var moved = spec.IsolatedVent.PassOneWay(ControlReservoir, Cylinder, dt);
                    FillFlow = moved / dt;
                }
                PipeDraw = 0;
                ExhaustFlow = exhausted / dt;
                return;
            }

            ChargeAuxiliary(pipe, dt);

            if (releaseValveOpen || ReleaseHeld)
            {
                exhausted += spec.ReleaseValve.Vent(ControlReservoir, dt);
                if (ReleaseHeld)
                    exhausted += spec.ReleaseValve.Vent(AuxiliaryReservoir, dt);
            }

            exhausted += Accelerate(pipe, dt);
            var reduction = ControlReservoir.Pressure - pipe.Pressure;
            // What direct release goes by: the pipe over a couple of seconds. Its quick service's gulp makes a dip that fills
            // again from the next cars, which isn't the driver's release.
            var felt = reduction;
            if (!double.IsNaN(spec.DirectReleaseRise))
            {
                settled = double.IsNaN(settled) ? pipe.Pressure : settled + (pipe.Pressure - settled) * (1 - Math.Exp(-dt / SettledSeconds));
                felt = ControlReservoir.Pressure - settled;
            }
            if (!Applied && reduction > spec.ApplyThreshold)
            {
                Applied = true;
                deepestReduction = 0;
            }
            else if (Applied && reduction < ReleaseThreshold)
                Applied = false;
            // Direct release: a rise lets the application go whole. The working chamber's air goes with it, so the next one is
            // measured from the pipe as it stands then, and one made before the train has recharged is weaker.
            else if (Applied && !Sticks && !releaseValveOpen && !ReleaseHeld && spec.ReleasesWhole(Mode) && deepestReduction - felt > spec.DirectReleaseRise)
            {
                // At once, so it isn't in the exhaust's flow: heard, it would be a bang.
                ControlReservoir.Pressure = Math.Min(ControlReservoir.Pressure, pipe.Pressure);
                Applied = false;
            }
            // Released, the release valve closes by itself.
            if (!Applied)
                releaseValveOpen = false;

            if (Applied)
            {
                // Its own quick service takes a gulp of the pipe, which isn't the fall the accelerator opens on.
                var beforeGulp = pipe.Pressure;
                spec.QuickService.PassOneWay(pipe, QuickServiceChamber, dt);
                followed -= beforeGulp - pipe.Pressure;
                deepestReduction = Math.Max(deepestReduction, felt);
                // One that sticks, or that releases whole, holds the most it was applied to: a rise that doesn't free it doesn't
                // ease it either (a review, 2026-12-22: a light application was off after half the rise).
                var holding = Sticks || spec.ReleasesWhole(Mode) ? Math.Max(deepestReduction, reduction) : reduction;
                var target = spec.MaximumCylinder * holding / spec.FullServiceReduction;
                var emergency = !double.IsNaN(spec.EmergencyCylinder) && holding > spec.EmergencyReduction;
                // The first stage holds its minimum application until the driver starts to release.
                if (holding > deepestReduction - ReleasingMargin)
                    target = Math.Max(target, spec.FirstStageCylinder);
                target = emergency ? spec.EmergencyCylinder : Math.Min(target, spec.MaximumCylinder);
                if (Load != LoadSetting.Loaded)
                    target = Load == LoadSetting.Empty ? spec.EmptyTarget(target) : spec.MediumTarget(target);
                // Another mod's independent on the car holds it at no less (ICarValve.IndependentCylinder).
                target = Math.Max(target, Math.Max(0, IndependentCylinder));
                TargetCylinder = target;
                exhausted += SetCylinder(Air.Atmosphere + target, dt);
            }
            else
            {
                var ceiling = Air.Atmosphere + ControlLimit;
                ChargeFlow += Math.Max(0, (pipe.Pressure < ControlReservoir.Pressure ? controlEmptying : controlCharging).Pass(pipe, ControlReservoir, dt, ceiling)) / dt;
                // Held over the ceiling (charged behind a valve that holds the pipe higher), it comes down to it through the
                // same choke while released, so a lower running pressure later doesn't apply the car.
                if (ControlReservoir.Pressure > ceiling)
                {
                    var relieved = Math.Min(controlCharging.Conductance * (ControlReservoir.Pressure - ceiling) * dt, -ControlReservoir.MassToReach(ceiling));
                    ControlReservoir.Mass -= relieved;
                    exhausted += relieved;
                }
                // Released, the cylinder lets go, down to another mod's independent on the car, filled from the auxiliary.
                TargetCylinder = Math.Max(0, IndependentCylinder);
                exhausted += SetCylinder(Air.Atmosphere + TargetCylinder, dt);
                exhausted += spec.QuickService.Vent(QuickServiceChamber, dt);
            }

            PipeDraw = (pipeBefore - pipe.Mass) / dt;
            ExhaustFlow = exhausted / dt;
        }

        // The emergency accelerator: a slow copy of the pipe lags behind it by how fast it falls. Past the accelerator's rate the
        // valve opens the pipe to the air, which carries the emergency to the next car. It closes with the pipe well down, or
        // no longer falling: an engine that feeds the pipe against it could otherwise keep it open for good (a review,
        // 2026-12-22).
        private double followed = double.NaN;
        // The pipe as direct release feels it (Step).
        private double settled = double.NaN;
        private const double SettledSeconds = 2;
        private const double FollowedSeconds = 0.4;
        // The share of the rate's lag it opens at: a fall at the rate reaches it in half a second.
        private const double OpensAt = 0.75;
        private const double ClosesUnder = Air.Atmosphere + 1.75 * Air.Bar;
        private const double StillFalling = 0.02 * Air.Bar;

        /// <summary>Whether the emergency accelerator stands open.</summary>
        public bool Accelerating { get; private set; }

        private double Accelerate(Chamber pipe, double dt)
        {
            if (double.IsNaN(spec.AcceleratorRate))
                return 0;
            if (double.IsNaN(followed) || followed < pipe.Pressure)
                followed = pipe.Pressure;
            followed += (pipe.Pressure - followed) * (1 - Math.Exp(-dt / FollowedSeconds));
            if (followed - pipe.Pressure > OpensAt * spec.AcceleratorRate * FollowedSeconds)
                Accelerating = true;
            if (pipe.Pressure < ClosesUnder || followed - pipe.Pressure < StillFalling)
                Accelerating = false;
            return Accelerating ? spec.Accelerator.Vent(pipe, dt) : 0;
        }

        private void ChargeAuxiliary(Chamber pipe, double dt)
        {
            var choke = pipe.Pressure - AuxiliaryReservoir.Pressure > spec.FastChargingDifference
                ? spec.AuxiliaryFastCharging
                : spec.AuxiliaryCharging;
            ChargeFlow = choke.PassOneWay(pipe, AuxiliaryReservoir, dt) / dt;
        }

        /// <summary>Fills or vents the cylinder toward <paramref name="target"/> Pa. Returns the air vented, kg.</summary>
        private double SetCylinder(double target, double dt)
        {
            var cylinder = Cylinder.Pressure;
            if (cylinder < target)
            {
                var firstStage = cylinder < Air.Atmosphere + spec.FirstStageCylinder;
                var choke = firstStage ? spec.FirstStage : Mode == BrakingMode.Goods ? spec.ApplyGoods : spec.ApplyPassenger;
                FillFlow += choke.PassOneWay(AuxiliaryReservoir, Cylinder, dt, target) / dt;
                return 0;
            }
            if (cylinder > target)
            {
                var choke = Mode == BrakingMode.Goods ? spec.ReleaseGoods : spec.ReleasePassenger;
                return choke.Vent(Cylinder, dt, target);
            }
            return 0;
        }
    }
}
