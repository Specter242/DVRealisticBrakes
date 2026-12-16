using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV.HUD;
using HarmonyLib;

namespace RealisticBrakes.Patches
{
    /// <summary>
    /// Stops the game's loco HUD from throwing on handlers it left behind (tracker #384; Ace's log, 2026-12-14). A cab
    /// subscribes its gauges and controls to the HUD in Start whenever the HUD is open, even when the HUD already
    /// subscribed that cab or shows another engine, and the HUD unsubscribes only once. Once the HUD closes or moves on,
    /// it clears its controls, and every update reaching a leftover handler throws. On a cab control, the throw ends the
    /// control's value event before the sim's own subscriber gets the value: the train brake handle shows a notch the
    /// brake never got, and the throttle and independent brake the same. This skips the HUD's *Updated handlers while
    /// it has no controls. Each handler reads those controls first, so the skip changes nothing the HUD shows; it
    /// refreshes every gauge when it opens again. Realistic Firing carries the same guard: both may run, each skipping.
    /// </summary>
    [HarmonyPatch]
    [OptionalPatch]
    internal static class HudStaleHandlerGuard
    {
        private static bool reported;

        private static IEnumerable<MethodBase> TargetMethods() =>
            AccessTools.GetDeclaredMethods(typeof(LocoHUDProvider))
                .Where(m => !m.IsStatic && m.ReturnType == typeof(void) && m.Name.EndsWith("Updated") && m.GetParameters().Length == 1);

        private static bool Prefix(object ___locoControls)
        {
            if (___locoControls is UnityEngine.Object controls && controls)
                return true;
            if (!reported)
            {
                reported = true;
                Main.Mod?.Logger.Log("The game's loco HUD kept a handler from a cab it no longer shows; its updates are skipped " +
                                     "until the HUD shows an engine again (a stock HUD fault, harmless).");
            }
            return false;
        }
    }
}
