using DV.Simulation.Brake;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;

namespace RealisticBrakes.Sim
{
    /// <summary>
    /// Another mod's weakening of the hand brake: Railway Brake Shoe's "Reduce
    /// handbrake effectiveness" (2.2.1, read 2026-12-09: a transpiler on
    /// BrakeSystem.SimulateBrakingForce passes the hand brake's position
    /// through HandbrakePatch.ScaleHandbrake, 0.4 by default, read live from
    /// its settings). Where it scales the position the game brakes with, this
    /// mod stands its own weaker hand brake aside (tracker item 223), and
    /// weighs a hand brake as the game will apply it.
    /// </summary>
    internal static class OtherHandBrake
    {
        private static System.Func<float, float> scale;
        private static UnityModManager.ModEntry brakeShoes;
        private static bool looked;

        /// <summary>
        /// The factor the game brakes with from a hand brake at
        /// <paramref name="position"/>: the position, or Railway Brake Shoe's
        /// scaling of it where that runs.
        /// </summary>
        public static float Scaled(float position)
        {
            Look();
            if (scale == null || brakeShoes == null || !brakeShoes.Active)
                return position;
            try
            {
                return Mathf.Clamp01(scale(position));
            }
            catch (System.Exception)
            {
                return position;
            }
        }

        /// <summary>What another mod leaves of a full hand brake: 1 where none weakens it.</summary>
        public static float FullScale => Scaled(1f);

        // Found once, when first asked (in game, after every mod has loaded and patched). Railway Brake Shoe's patches fail
        // closed, so its scaling counts only while its transpiler is on the game's method.
        private static void Look()
        {
            if (looked)
                return;
            looked = true;
            brakeShoes = UnityModManager.FindMod("RailwayBrakeShoe");
            if (brakeShoes == null)
                return;
            var method = AccessTools.Method("RailwayBrakeShoe.HandbrakePatch:ScaleHandbrake", new[] { typeof(float) });
            if (method == null || !method.IsStatic || method.ReturnType != typeof(float))
                return;
            var original = AccessTools.Method(typeof(BrakeSystem), "SimulateBrakingForce");
            var patches = original != null ? Harmony.GetPatchInfo(original) : null;
            var patched = false;
            if (patches != null)
                foreach (var transpiler in patches.Transpilers)
                    if (transpiler.PatchMethod != null && transpiler.PatchMethod.DeclaringType == method.DeclaringType)
                        patched = true;
            if (!patched)
            {
                Main.Mod?.Logger.Log("Railway Brake Shoe's hand brake patch isn't on the game's brakes; its reduction is not counted");
                return;
            }
            scale = (System.Func<float, float>)System.Delegate.CreateDelegate(typeof(System.Func<float, float>), method, false);
            if (scale != null)
                Main.Mod?.Logger.Log("Railway Brake Shoe is loaded: while it reduces the hand brake, this mod's weaker hand brake stands aside, so the two don't multiply");
        }
    }
}
