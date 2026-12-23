using System;

namespace RealisticBrakes.Core
{
 public readonly struct CarFaults
    {
        /// <summary>One car in this many has a blown packing leather: its cylinder doesn't hold air.</summary>
        public const int BlownOneIn = 100;

        /// <summary>One car in this many has a valve that sticks applied.</summary>
        public const int StickingOneIn = 100;

        // The hole past a blown packing leather, mm: past every valve's feed, the AB's two emergency ports the most.
        private static readonly Orifice Packing = new Orifice(20);

        private static readonly Orifice Unit = new Orifice(1);

        public CarFaults(double leakRate, bool blown, bool sticks)
        {
            LeakRate = leakRate;
            Blown = blown;
            Sticks = sticks;
        }

        /// <summary>What the car's own length of pipe would lose from 5 bar if it stood alone, Pa/s; a train's leak is its cars' average.</summary>
        public double LeakRate { get; }

        /// <summary>Whether the cylinder's packing has blown: the car doesn't brake.</summary>
        public bool Blown { get; }

        /// <summary>Whether the valve sticks applied until it's bled.</summary>
        public bool Sticks { get; }

        /// <summary>The faults of the car whose GUID is <paramref name="id"/>; none without one.</summary>
        public static CarFaults Of(string id)
        {
            if (string.IsNullOrEmpty(id))
                return default;
            return new CarFaults(LeakAt(Draw(id, 1)) * Air.Bar / 60, Draw(id, 2) < 1.0 / BlownOneIn, Draw(id, 3) < 1.0 / StickingOneIn);
        }

        // The leak of a car a share of the way through the fleet, tightest first, bar a minute: seven in ten under 0.1, one in
        // twenty over 0.4, 0.14 on average.
        private static double LeakAt(double share) =>
            share < 0.7 ? 0.1 * share / 0.7
                : share < 0.95 ? 0.1 + 0.3 * (share - 0.7) / 0.25
                : 0.4 + 0.8 * (share - 0.95) / 0.05;

        // A number from 0 up to 1 from the car's identity, another for each salt. FNV-1a, as string hashes differ between
        // runtimes, its bits then mixed (MurmurHash3's finalizer), as GUIDs that differ in one character fall close together.
        private static double Draw(string id, uint salt)
        {
            var hash = 2166136261u;
            foreach (var c in id)
                hash = (hash ^ c) * 16777619u;
            hash = (hash ^ salt) * 16777619u;
            hash = (hash ^ (hash >> 16)) * 0x85ebca6bu;
            hash = (hash ^ (hash >> 13)) * 0xc2b2ae35u;
            return (hash ^ (hash >> 16)) / 4294967296.0;
        }

        /// <summary>
        /// Puts these faults on <paramref name="car"/>, or with
        /// <paramref name="on"/> false takes them off. Its pipe leaks only
        /// where it <paramref name="leaks"/>. Engines and tenders have none.
        /// </summary>
        public void Fit(CarBrake car, bool on, bool leaks)
        {
            if (car.Valve == null)
                return;
            car.PipeLeak = on && leaks ? Leak(car.PipeSection.Volume) : default;
            car.CylinderLeak = on && Blown && car.VacuumCylinder == null ? Packing : default;
            if (car.Distributor != null)
                car.Distributor.Sticks = on && Sticks;
            if (car.ControlValve != null)
                car.ControlValve.Sticks = on && Sticks;
        }

        private Orifice Leak(double volume) =>
            Unit.Scaled(LeakRate * volume / Air.RT / Unit.MassFlow(Air.Atmosphere + 5 * Air.Bar, Air.Atmosphere));
    }

 public static class HoseBurst
    {
        /// <summary>How far one pair of joined hoses runs between bursts on average, m.</summary>
        public const double MeanDistance = 3e6;

        /// <summary>The chance that one of <paramref name="joints"/> pairs of joined hoses bursts within <paramref name="meters"/> m.</summary>
        public static double Chance(int joints, double meters) => 1 - Math.Exp(-Math.Max(0, joints) * Math.Max(0, meters) / MeanDistance);
    }
}
