using System.Runtime.CompilerServices;
using DV.Simulation.Brake;
using DV.ThingTypes;
using HarmonyLib;

namespace RealisticBrakes.Patches
{
 [HarmonyPatch(typeof(TrainCar), "Awake")]
    [OptionalPatch]
    internal static class TenderFollowsEnginePatch
    {
        private static void Postfix(TrainCar __instance)
        {
            if (!Main.Active)
                return;
            var system = __instance.brakeSystem;
            if (system == null || system.hasCompressor || __instance.carLivery == null || !CarTypes.IsTender(__instance.carLivery)
                || system.brakeCylinderPressureCalculation != BrakeSystem.BrakeCylinderPressureCalculation.Regular
                || Core.TenderRole.AlwaysBrakesAsCar(__instance.carLivery.parentType.id))
                return;
            system.brakeCylinderPressureCalculation = BrakeSystem.BrakeCylinderPressureCalculation.CopyFront;
            TenderRoles.Mark(system);
        }
    }

    /// <summary>
    /// The tenders <see cref="TenderFollowsEnginePatch"/> set to follow their engines, each kept or turned back into a car
    /// by what is coupled at its front (<see cref="Core.TenderRole"/>). A tender set up by its maker to copy its engine
    /// (the Jk3's) is left as its maker set it.
    /// </summary>
    internal static class TenderRoles
    {
        private static readonly ConditionalWeakTable<BrakeSystem, object> marked = new ConditionalWeakTable<BrakeSystem, object>();

        internal static void Mark(BrakeSystem system)
        {
            marked.Remove(system);
            marked.Add(system, null);
        }

        /// <summary>
        /// Sets <paramref name="system"/>'s brake to follow its engine or to be a car's, as its front coupling says; true
        /// when that changed, and its air must be read again. Its levers are fitted or taken off to match.
        /// </summary>
        internal static bool Settle(BrakeSystem system)
        {
            if (system == null || !marked.TryGetValue(system, out _))
                return false;
            var car = TrainCar.Resolve(system.gameObject);
            var front = car != null && car.frontCoupler != null && car.frontCoupler.coupledTo != null ? car.frontCoupler.coupledTo.train : null;
            var follows = Core.TenderRole.FollowsEngine(front != null, front != null && front.brakeSystem != null && front.brakeSystem.hasCompressor);
            var want = follows ? BrakeSystem.BrakeCylinderPressureCalculation.CopyFront : BrakeSystem.BrakeCylinderPressureCalculation.Regular;
            if (system.brakeCylinderPressureCalculation == want)
                return false;
            system.brakeCylinderPressureCalculation = want;
            Main.Mod?.Logger.Log(follows
                ? $"{car.ID}, a tender, is coupled behind its engine again: it brakes with the engine"
                : $"{car.ID}, a tender, is coupled behind {front.ID}, not an engine: it brakes as a car, with its own valve");
            try
            {
                Controls.CarLevers.Refit(car);
            }
            catch (System.Exception e)
            {
                Main.Mod?.Logger.Warning($"{car.ID}'s brake levers weren't refitted: {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}");
            }
            return true;
        }
    }
}
