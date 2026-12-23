using System;
using DV.Simulation.Brake;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using RealisticBrakes.Sim;

namespace RealisticBrakes.Patches
{
    /// <summary>Adds the model's own air to each car's save entry (<see cref="SavedAir"/>).</summary>
    [HarmonyPatch(typeof(CarsSaveManager), nameof(CarsSaveManager.GetCarSaveData))]
    internal static class CarSavePatch
    {
        private static void Postfix(TrainCar car, JObject __result)
        {
            try
            {
                var entry = SavedAir.Write(car != null ? car.brakeSystem : null);
                if (entry != null && __result != null)
                    __result[SavedAir.Key] = entry;
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.Warning($"Failed to save Realistic Brakes state for {(car != null ? car.ID : "a car")}: {e}");
            }
        }
    }

    // BaseSpawn consumes a deleted unique car's entry without going through InstantiateCarFromSavegame.
    [HarmonyPatch(typeof(CarSpawner), "BaseSpawn")]
    [OptionalPatch]
    internal static class UniqueCarLoadPatch
    {
        private static void Prefix(CarSpawner __instance, UnityEngine.GameObject carToSpawn, bool uniqueCar, out JObject __state)
        {
            __state = null;
            if (!uniqueCar || !Main.Active || carToSpawn == null)
                return;
            var prefab = carToSpawn.GetComponentInChildren<TrainCar>(true);
            if (prefab != null && prefab.carLivery != null)
                __state = __instance.GetDeletedUniqueCarData()[prefab.carLivery.id] as JObject;
        }

        private static void Postfix(TrainCar __result, JObject __state)
        {
            if (__state != null && __result != null && __result.logicCar != null
                && !string.IsNullOrEmpty(__result.logicCar.carGuid) && __result.logicCar.carGuid == (string)__state["carGuid"]
                && __state[SavedAir.Key] is JObject entry)
                SavedAir.Hold(__result.brakeSystem, entry);
        }
    }

    /// <summary>Holds a saved car's own air until the model builds the car's (<see cref="SavedAir"/>).</summary>
    [HarmonyPatch(typeof(CarsSaveManager), "InstantiateCarFromSavegame")]
    internal static class CarLoadPatch
    {
        private static void Postfix(JObject carData, TrainCar __result)
        {
            try
            {
                if (__result != null && carData != null && carData[SavedAir.Key] is JObject entry)
                    SavedAir.Hold(__result.brakeSystem, entry);
            }
            catch (Exception e)
            {
                Main.Mod?.Logger.Warning($"Failed to load Realistic Brakes state for {(__result != null ? __result.ID : "a car")}: {e}");
            }
        }
    }
}
