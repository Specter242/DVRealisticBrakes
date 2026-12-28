using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using DV.Simulation.Brake;
using HarmonyLib;
using LocoSim.Definitions;
using LocoSim.Implementations;

namespace RealisticBrakes.AdapterCheck
{
    /// <summary>
    /// Checks the adapter's patches against the installed game: every target
    /// resolves, every parameter Harmony injects by name exists on its
    /// target, and the internal field the adapter writes is there.
    /// </summary>
    internal static partial class Program
    {
        private static int failures;

        private static int Main()
        {
            // The mod manager loads every type of the mod; one needing another mod's assembly, absent here as for a player
            // without that mod, fails the whole mod (seen 2026-10-27).
            Type[] types;
            try
            {
                types = typeof(RealisticBrakes.Main).Assembly.GetTypes();
                Check(true, $"every one of the mod's {types.Length} types loads without the optional mods' assemblies");
            }
            catch (ReflectionTypeLoadException e)
            {
                Check(false, "every one of the mod's types loads without the optional mods' assemblies (not: "
                    + string.Join("; ", e.LoaderExceptions.Select(x => x.Message).Distinct()) + ")");
                types = e.Types.Where(t => t != null).ToArray();
            }
            var patches = types
                .Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0)
                .ToList();
            var bad = new List<string>();
            var resolved = 0;
            var originals = new HashSet<MethodBase>();
            foreach (var type in patches)
            {
                foreach (var (original, patch) in Targets(type, bad))
                {
                    resolved++;
                    originals.Add(original);
                    var names = new HashSet<string>(original.GetParameters().Select(p => p.Name));
                    // A transpiler takes the method's code, not its arguments.
                    if (patch.Name == "Transpiler")
                        continue;
                    foreach (var parameter in patch.GetParameters())
                    {
                        var name = parameter.Name;
                        if (name.StartsWith("__") || names.Contains(name))
                            continue;
                        bad.Add($"{type.Name}.{patch.Name}: {original.DeclaringType.Name}.{original.Name} has no parameter '{name}'");
                    }
                }
            }
            Check(bad.Count == 0, $"{patches.Count} patch classes, {resolved} targets resolve with their injected parameters" + (bad.Count > 0 ? $" (not: {string.Join("; ", bad)})" : ""));

            var field = AccessTools.Field(typeof(BrakeSystem), "mainReservoirPressureUnsmoothed");
            Check(field != null && field.FieldType == typeof(float), "BrakeSystem.mainReservoirPressureUnsmoothed is a float field");
            var easing = AccessTools.Field(typeof(BrakeSystem), "brakingFactorRef");
            Check(easing != null && easing.FieldType == typeof(float),
                "BrakeSystem.brakingFactorRef is a float field, which the hold sets as it freezes a standing cut's braking factor");
            var auxiliary = AccessTools.Field(typeof(BrakeSystem), "auxReservoirPressure");
            Check(auxiliary != null && auxiliary.FieldType == typeof(float),
                "BrakeSystem.auxReservoirPressure is a float field, which a reused car is given a new car's value in");

            // The public API other mods call by reflection keeps its shape (scripts/public/README.md, "For other mods").
            var api = typeof(RealisticBrakes.Api);
            const BindingFlags publicStatic = BindingFlags.Public | BindingFlags.Static;
            var apiVersion = api.GetProperty("ApiVersion", publicStatic);
            var apiActive = api.GetProperty("Active", publicStatic);
            var apiBail = api.GetMethod("BailOff", publicStatic, null, new[] { typeof(TrainCar) }, null);
            var apiPressure = api.GetMethod("Pressure", publicStatic, null, new[] { typeof(TrainCar), typeof(string) }, null);
            var apiEquipment = api.GetMethod("Equipment", publicStatic, null, new[] { typeof(TrainCar) }, null);
            var apiMode = api.GetMethod("BrakeMode", publicStatic, null, new[] { typeof(TrainCar) }, null);
            var apiCutOut = api.GetMethod("CutOut", publicStatic, null, new[] { typeof(TrainCar) }, null);
            var apiValveCutOut = api.GetMethod("BrakeValveCutOut", publicStatic, null, new[] { typeof(TrainCar) }, null);
            Check(api.IsPublic && apiVersion?.PropertyType == typeof(int) && (int)apiVersion.GetValue(null) == 2
                  && apiActive?.PropertyType == typeof(bool) && apiBail?.ReturnType == typeof(float)
                  && apiPressure?.ReturnType == typeof(float) && apiEquipment?.ReturnType == typeof(string)
                  && apiMode?.ReturnType == typeof(string) && apiCutOut?.ReturnType == typeof(bool?) && apiValveCutOut?.ReturnType == typeof(bool?)
                  && (float)apiBail.Invoke(null, new object[] { null }) == 0f
                  && float.IsNaN((float)apiPressure.Invoke(null, new object[] { null, "BrakePipe" })) && apiEquipment.Invoke(null, new object[] { null }) == null
                  && apiMode.Invoke(null, new object[] { null }) == null && apiCutOut.Invoke(null, new object[] { null }) == null
                  && apiValveCutOut.Invoke(null, new object[] { null }) == null,
                "the public API exposes ApiVersion 2 and keeps Active, BailOff, Pressure, Equipment, BrakeMode, CutOut, and BrakeValveCutOut, returning 0, NaN, and null for no car");
            var apiVacuum = api.GetMethod("VacuumInches", publicStatic, null, new[] { typeof(TrainCar), typeof(string) }, null);
            Check(apiVacuum?.ReturnType == typeof(float)
                  && float.IsNaN((float)apiVacuum.Invoke(null, new object[] { null, "BrakePipe" }))
                  && float.IsNaN((float)apiVacuum.Invoke(null, new object[] { null, "VacuumChamber" }))
                  && float.IsNaN((float)apiVacuum.Invoke(null, new object[] { null, "Underside" }))
                  && float.IsNaN((float)apiVacuum.Invoke(null, new object[] { null, "BrakeCylinder" })),
                "the private build's public API adds VacuumInches(TrainCar, string) and returns NaN for no car");
            CheckBailGuard();
            CheckThrottleHold();
            var chapters = AccessTools.Field(typeof(ChapterSelector), "allChapters");
            Check(chapters != null && chapters.FieldType == typeof(List<ChapterSelector.PageBookChapter>),
                "a booklet's chapter selector keeps its chapters in a list, which the brake booklet sets to its thumb tabs");
            var placed = AccessTools.Field(typeof(ItemPlacerOffset), "customRotationOffset");
            Check(placed != null && placed.FieldType == typeof(UnityEngine.Vector3),
                "an item's placer keeps its turn on the table in a Vector3, which the brake booklet sets to the vehicle catalog's");
            var prefabName = AccessTools.Field(typeof(InventoryItemSpec), "itemPrefabName");
            Check(prefabName != null && prefabName.FieldType == typeof(string),
                "an item's spec keeps the prefab name saves record in a string, which the brake booklet sets to its own");
            var madeCount = AccessTools.Field(typeof(StartingItemsController), "instantiatedItemCount");
            var safety = AccessTools.Field(typeof(StartingItemsController), "ITEM_INSTANTIATION_SAFETY_POSITION");
            var apart = AccessTools.Field(typeof(StartingItemsController), "ITEM_INSTANTIATION_SAFETY_OFFSET");
            Check(madeCount != null && madeCount.FieldType == typeof(int) && safety != null && safety.IsStatic && safety.FieldType == typeof(UnityEngine.Vector3)
                    && apart != null && apart.IsStatic && apart.FieldType == typeof(UnityEngine.Vector3),
                "the game makes saved items above the world, each apart from the last, as the brake booklet's loader copies");
            var notchAngle = AccessTools.Field(typeof(SteppedJoint), "cachedAngle");
            Check(notchAngle != null && notchAngle.FieldType == typeof(float),
                "a notched lever keeps the angle it last aimed its spring from in a float, which the S-6 handle clears to re-aim it");
            // An engine whose handles feed ports of their own (the WE-4U): its brake handles are the ones the game's brake keys move.
            var actionName = AccessTools.Field(typeof(DV.KeyboardInput.AKeyboardInput.ActionReference), "name");
            var gameActions = typeof(DV.Interaction.Inputs.InputManager).GetNestedType("RewiredActionConsts", BindingFlags.Public | BindingFlags.NonPublic)?
                .GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => f.Name).ToList() ?? new List<string>();
            var brakeActions = gameActions.Where(n => Core.BrakeKeyActions.Of(n) != Core.BrakeKeyControl.None).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var expectedActions = new[] { "BrakeAbsolute", "BrakeCutoutAbsolute", "BrakeCutoutIncremental", "BrakeCutoutToggle", "BrakeIncremental",
                "IndependentBrakeAbsolute", "IndependentBrakeIncremental" };
            Check(actionName != null && actionName.FieldType == typeof(string)
                  && Controls.CabHandles.ActionFields(typeof(DV.KeyboardInput.MouseScrollKeyboardInput)).Length > 0
                  && Controls.CabHandles.ActionFields(typeof(DV.KeyboardInput.AnalogSetValueJoystickInput)).Length > 0
                  && brakeActions.SequenceEqual(expectedActions),
                $"a handle's key inputs name their actions, and the game's brake actions are the seven the handles are found by ({string.Join(", ", brakeActions)})");

            foreach (var name in Patches.StockAirPatches.Methods)
            {
                var method = AccessTools.DeclaredMethod(typeof(BrakeSystem), name);
                Check(method != null && method.ReturnType == typeof(void) && method.GetParameters().Length == 1,
                    $"BrakeSystem.{name}(dt) is the void air method the model stands in for");
            }

            CheckSaveRoundTrip();
            CheckContinuity();
            CheckBailClick();
            Check(Controls.AdjustButton.IsNamed("C_Angleichen_Button") && Controls.AdjustButton.IsNamed("ANGLEICHEN (1)") && !Controls.AdjustButton.IsNamed("C_Horn") && !Controls.AdjustButton.IsNamed(null),
                "a cab control named for Angleichen is taken as its button, and no other");
            CheckSettingDefaults();
            CheckPumpSteam();
            CheckMultiplayer();

            // Apply every patch as the mod does, then take them off again.
            var harmony = new Harmony("RealisticBrakes.AdapterCheck");
            var failed = new List<string>();
            foreach (var type in patches)
            {
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception e)
                {
                    failed.Add($"{type.Name}: {e.GetBaseException().Message}");
                }
            }
            var patched = Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m).Owners.Contains(harmony.Id));
            harmony.UnpatchAll(harmony.Id);
            // Mono can't resolve Unity's internal calls as it compiles the patched stock methods, and says so; that is harmless here.
            Check(failed.Count == 0 && patched == originals.Count,
                $"Harmony applies every patch class ({patched} methods patched)" + (failed.Count > 0 ? $" (not: {string.Join("; ", failed)})" : ""));

            CheckIndependentScrollStep();
            CheckDetentSteps();
            CheckManualRelease();
            CheckPowerNotices();
            CheckHudStaleHandlerGuard();

            Console.WriteLine(failures == 0 ? "adapter checks: all passed" : $"adapter checks: {failures} failed");
            return failures == 0 ? 0 : 1;
        }

        // The game's HUD keeps a handler from a cab it no longer shows (#384): with its controls cleared, an update
        // reaching it is skipped, not thrown, so a cab control's value event reaches the sim after it.
        private static void CheckHudStaleHandlerGuard()
        {
            var harmony = new Harmony("RealisticBrakes.AdapterCheck.HudHandlers");
            try
            {
                harmony.CreateClassProcessor(typeof(Patches.HudStaleHandlerGuard)).Patch();
                var trainBrake = AccessTools.Method(typeof(DV.HUD.LocoHUDProvider), "TrainBrakeVisualUpdated");
                var mainRes = AccessTools.Method(typeof(DV.HUD.LocoHUDProvider), "MainResMeterUpdated");
                var patched = Harmony.GetAllPatchedMethods().Count(m => m.DeclaringType == typeof(DV.HUD.LocoHUDProvider)
                                                                        && Harmony.GetPatchInfo(m).Owners.Contains(harmony.Id));
                Check(patched >= 100 && trainBrake != null && mainRes != null,
                    $"the stale HUD handler guard covers the HUD's gauge and control handlers ({patched} patched)");
                var hud = FormatterServices.GetUninitializedObject(typeof(DV.HUD.LocoHUDProvider));
                var quiet = true;
                try { trainBrake.Invoke(hud, new object[] { new DV.CabControls.ValueChangedEventArgs(0f, 0.5f) }); }
                catch (Exception) { quiet = false; }
                try { mainRes.Invoke(hud, new object[] { 1f }); }
                catch (Exception) { quiet = false; }
                Check(quiet, "a brake handle's or gauge's update reaching the HUD with no controls is skipped, not thrown (#384)");
            }
            catch (Exception e)
            {
                Check(false, $"the stale HUD handler guard installs ({e.GetType().Name}: {e.Message})");
            }
            finally
            {
                harmony.UnpatchAll(harmony.Id);
            }
        }

        /// <summary>Each (target, patch method) of a patch class, as Harmony's class processor resolves them.</summary>
        private static IEnumerable<(MethodBase original, MethodInfo patch)> Targets(Type type, List<string> bad)
        {
            var patchMethods = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == "Prefix" || m.Name == "Postfix" || m.Name == "Transpiler" || m.Name == "Finalizer"
                            || m.GetCustomAttributes(typeof(HarmonyPrefix), false).Length > 0
                            || m.GetCustomAttributes(typeof(HarmonyPostfix), false).Length > 0)
                .ToList();
            var targetMethods = AccessTools.DeclaredMethod(type, "TargetMethods");
            if (targetMethods != null)
            {
                var originals = ((IEnumerable<MethodBase>)targetMethods.Invoke(null, null)).ToList();
                if (originals.Count == 0 || originals.Any(m => m == null))
                    bad.Add($"{type.Name}: missing target methods");
                foreach (var original in originals.Where(m => m != null))
                    foreach (var patch in patchMethods)
                        yield return (original, patch);
                yield break;
            }
            var classInfo = HarmonyMethodExtensions.GetFromType(type);
            foreach (var patch in patchMethods)
            {
                var info = HarmonyMethod.Merge(classInfo.Concat(HarmonyMethodExtensions.GetFromMethod(patch)).ToList());
                var original = AccessTools.DeclaredMethod(info.declaringType, info.methodName, info.argumentTypes);
                if (original == null)
                    bad.Add($"{type.Name}.{patch.Name}: no target {info.declaringType?.Name}.{info.methodName}");
                else
                    yield return (original, patch);
            }
        }

        // A car's own air through its save entry and the game's JSON, as a save and a load do.
        private static void CheckSaveRoundTrip()
        {
            var geometry = RealisticBrakes.Core.PipeGeometry.Uic();
            var car = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor
            {
                Mode = RealisticBrakes.Core.BrakingMode.Passenger,
                Load = RealisticBrakes.Core.LoadSetting.Empty,
            });
            car.Distributor.RestoreLatch(true, 0.4e5);
            car.Distributor.QuickServiceChamber.Pressure = 4.2e5;
            car.Distributor.PullRelease();
            var engine = new RealisticBrakes.Core.LocomotiveBrake(null, new RealisticBrakes.Core.DriverBrakeValve());
            var loco = new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: engine);
            engine.DriverValve.EqualizingReservoir.Pressure = 5.6e5;
            engine.DriverValve.RestoreOvercharge(0.25e5);
            engine.DriverValve.RestoreLetDown(12.5, true, true);
            engine.BailedOff = 1.2e5;
            engine.InterlockBailed = 0.7e5;

            var carJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(car).ToString());
            var locoJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(loco).ToString());
            var car2 = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor());
            var engine2 = new RealisticBrakes.Core.LocomotiveBrake(null, new RealisticBrakes.Core.DriverBrakeValve());
            var loco2 = new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: engine2);
            Sim.SavedAir.Read(carJson, car2);
            Sim.SavedAir.Read(locoJson, loco2);
            var d = car2.Distributor;
            Check(d.Mode == RealisticBrakes.Core.BrakingMode.Passenger && d.Load == RealisticBrakes.Core.LoadSetting.Empty && d.Applied && d.ReleaseValveOpen
                  && Math.Abs(d.DeepestReduction - 0.4e5) < 1 && Math.Abs(d.QuickServiceChamber.Pressure - 4.2e5) < 1
                  && Math.Abs(engine2.DriverValve.EqualizingReservoir.Pressure - 5.6e5) < 1 && Math.Abs(engine2.DriverValve.OverchargeLeft - 0.25e5) < 1
                  && Math.Abs(engine2.DriverValve.ReleaseHeldFor - 12.5) < 1e-3 && engine2.DriverValve.Surging
                  && engine2.DriverValve.WasApplying
                  && Math.Abs(engine2.BailedOff - 1.2e5) < 1 && Math.Abs(engine2.InterlockBailed - 0.7e5) < 1,
                "a car's levers, latch, quick-service chamber, and an engine's equalizing reservoir, overcharge with its let-down, and bail-off survive a save and load");

            // The No. 483's middle load stage, which no other valve has: a car changed to European equipment reads it as loaded.
            RealisticBrakes.Core.UicDistributor Russian() => new RealisticBrakes.Core.UicDistributor(RealisticBrakes.Core.UicDistributorSpec.Russian483(5e5));
            var russian = new RealisticBrakes.Core.CarBrake(15, geometry, Russian());
            russian.Distributor.Load = RealisticBrakes.Core.LoadSetting.Medium;
            russian.Distributor.Mode = RealisticBrakes.Core.BrakingMode.Passenger;
            var russianJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(russian).ToString());
            var russian2 = new RealisticBrakes.Core.CarBrake(15, geometry, Russian());
            var changed = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor());
            Sim.SavedAir.Read(russianJson, russian2);
            Sim.SavedAir.Read(russianJson, changed);
            // carJson's car was saved in P on European equipment.
            var plain = new RealisticBrakes.Core.CarBrake(15, geometry, Russian());
            plain.Distributor.Mode = RealisticBrakes.Core.BrakingMode.Goods;
            changed.Distributor.Mode = RealisticBrakes.Core.BrakingMode.Goods;
            Sim.SavedAir.Read(carJson, plain);
            Sim.SavedAir.Read(russianJson, changed);
            Check(russian2.Distributor.Mode == RealisticBrakes.Core.BrakingMode.Passenger && plain.Distributor.Mode == RealisticBrakes.Core.BrakingMode.Goods
                  && changed.Distributor.Mode == RealisticBrakes.Core.BrakingMode.Goods,
                "a No. 483's mountain setting survives a save and load, and a European P doesn't become it, nor it a P");
            Check(russian2.Distributor.Load == RealisticBrakes.Core.LoadSetting.Medium && changed.Distributor.Load == RealisticBrakes.Core.LoadSetting.Loaded,
                "a No. 483's middle load stage survives a save and load, and reads as loaded on a European car");

            var american = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.AarControlValve
            {
                Retainer = RealisticBrakes.Core.Retainer.HighPressure,
                Load = RealisticBrakes.Core.LoadSetting.Empty,
            });
            american.ControlValve.RestoreLatch(true, true);
            american.ControlValve.RestoreCylinderRelease(true, 4.3e5);
            american.ControlValve.EmergencyReservoir.Pressure = 4.3e5;
            var americanJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(american).ToString());
            var american2 = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.AarControlValve());
            Sim.SavedAir.Read(americanJson, american2);
            var a = american2.ControlValve;
            var european = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor());
            Sim.SavedAir.Read(americanJson, european);
            Check(a.Retainer == RealisticBrakes.Core.Retainer.HighPressure && a.Load == RealisticBrakes.Core.LoadSetting.Empty && a.Applied && a.Emergency
                  && a.CylinderReleaseOpen && Math.Abs(a.BledPipeMin - 4.3e5) < 10
                  && Math.Abs(a.EmergencyReservoir.Pressure - 4.3e5) < 1 && european.Distributor.Load == RealisticBrakes.Core.LoadSetting.Loaded,
                "an American valve's retainer, load, latch, bled cylinder, and emergency reservoir survive a save and load; a European car ignores them");

            var et = new RealisticBrakes.Core.LocomotiveBrake(RealisticBrakes.Core.LocomotiveBrakeSpec.EtSteam(),
                new RealisticBrakes.Core.DriverBrakeValve(RealisticBrakes.Core.DriverBrakeValveSpec.H6()));
            et.HeldAutomatic = 1.5e5;
            et.IndependentChamber.Pressure = 3.0e5;
            var etJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: et)).ToString());
            var et2 = new RealisticBrakes.Core.LocomotiveBrake(RealisticBrakes.Core.LocomotiveBrakeSpec.EtSteam(),
                new RealisticBrakes.Core.DriverBrakeValve(RealisticBrakes.Core.DriverBrakeValveSpec.H6()));
            Sim.SavedAir.Read(etJson, new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: et2));
            Check(Math.Abs(et2.HeldAutomatic - 1.5e5) < 1 && Math.Abs(et2.IndependentChamber.Pressure - 3.0e5) < 10,
                "an E-T engine's held train brake and the S-6 independent's held air survive a save and load");
            var pipe = RealisticBrakes.Core.PipeGeometry.VacuumTrainPipe();
            var vacuum = new RealisticBrakes.Core.CarBrake(15, pipe, new RealisticBrakes.Core.VacuumCylinder(RealisticBrakes.Core.VacuumCylinderSpec.Bogie())
            {
                Load = RealisticBrakes.Core.LoadSetting.Empty,
            });
            vacuum.VacuumCylinder.Restore(RealisticBrakes.Core.Vacuum.FromInches(20), RealisticBrakes.Core.Vacuum.FromInches(4));
            var steam = new RealisticBrakes.Core.VacuumEngine(RealisticBrakes.Core.VacuumEngineSpec.Steam());
            steam.RestoreOwnBrake(0.6);
            var vacuumJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(vacuum).ToString());
            var steamJson = Newtonsoft.Json.Linq.JObject.Parse(Sim.SavedAir.Write(new RealisticBrakes.Core.CarBrake(20, pipe, vacuumEngine: steam)).ToString());
            var vacuum2 = new RealisticBrakes.Core.CarBrake(15, pipe, new RealisticBrakes.Core.VacuumCylinder(RealisticBrakes.Core.VacuumCylinderSpec.Bogie()));
            Sim.SavedAir.Read(vacuumJson, vacuum2);
            var steam2 = new RealisticBrakes.Core.VacuumEngine(RealisticBrakes.Core.VacuumEngineSpec.Steam());
            Sim.SavedAir.Read(steamJson, new RealisticBrakes.Core.CarBrake(20, pipe, vacuumEngine: steam2));
            var europeanToo = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor());
            Sim.SavedAir.Read(vacuumJson, europeanToo);
            var v = vacuum2.VacuumCylinder;
            Check(v.Load == RealisticBrakes.Core.LoadSetting.Empty && v.Applied && Math.Abs(v.ForceShare - vacuum.VacuumCylinder.ForceShare) < 1e-3
                  && Math.Abs(v.Chamber.Pressure - vacuum.VacuumCylinder.Chamber.Pressure) < 10 && Math.Abs(steam2.BrakeShare - 0.6) < 1e-3
                  && europeanToo.Distributor.Load == RealisticBrakes.Core.LoadSetting.Loaded,
                "a vacuum car's chamber, piston, and load, and a steam engine's steam brake, survive a save and load; a European car ignores them");
        }

        // The click on the independent lever (IndependentBailClick) rests on the
        // game's lever events and, in VR, its own use of a held object.
        private static void CheckBailClick()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var control = typeof(DV.CabControls.ControlImplBase);
            Check(control.GetEvent("Grabbed") != null && control.GetEvent("Ungrabbed") != null && control.GetProperty("Value") != null,
                "the cab's levers say when they're grabbed and let go, and where they stand");
            var interactable = typeof(VRTK.VRTK_InteractableObject);
            var gameUse = typeof(DV.VRTK_Extensions.VRTK_InteractUse_DV);
            Check(interactable.GetField("isUsable") != null && interactable.GetField("useOnlyIfGrabbed") != null
                  && interactable.GetEvent("InteractableObjectUsed") != null
                  && gameUse.GetMethods(any).Any(m => m.Name == "OnUseButtonReleased")
                  && typeof(DV.VRTK_Extensions.VRTK_InteractableObject_DV).GetMethods(any).Any(m => m.Name == "OnInteractableObjectGrabbed")
                  && typeof(DV.CabControls.VRTK.LeverVRTK).IsSubclassOf(control)
                  && typeof(DV.CabControls.VRTK.VRTK_ControlImplBaseInteractableObject).IsSubclassOf(interactable),
                "the VR independent lever can take the trigger while held: VRTK's use flags and event, the game's use on release and its grabbing hand");
            Check(Controls.TrainBrakeHandle.Supported,
                "a widened train brake handle finds the game's lever value update, its lever setter, and notched-joint setup");
            Check(typeof(Patches.CabControlsPatch).IsDefined(typeof(OptionalPatchAttribute), false)
                  && typeof(Patches.WidenedHandleNotchPatch).IsDefined(typeof(OptionalPatchAttribute), false)
                  && typeof(Patches.WidenedHandleSetPatch).IsDefined(typeof(OptionalPatchAttribute), false)
                  && typeof(Patches.CarControlsPatch).IsDefined(typeof(OptionalPatchAttribute), false)
                  && typeof(Patches.AirPumpSteamPatch).IsDefined(typeof(OptionalPatchAttribute), false)
                  && !typeof(Patches.BrakesetTickPatch).IsDefined(typeof(OptionalPatchAttribute), false),
                "only the cab controls' and the air pumps' steam patches are optional; the brake's own patches stand or fall together");
        }

        private static void CheckSettingDefaults()
        {
            var settings = new Settings();
            var manual = typeof(Settings).GetField(nameof(Settings.ManualEmptyLoaded));
            Check(!settings.ShowOverlay && !settings.ManualEmptyLoaded && settings.ShowValveText
                  && !manual.GetCustomAttributes(true).Any(a => a.GetType().Name == "DrawAttribute"),
                "a new install starts with the pressure overlay off, the brake controls' text on, and the empty/loaded lever automatic, its by-hand switch not in the menu");
            Check(!settings.H6ReleaseSpring && typeof(Settings).GetField(nameof(Settings.H6ReleaseSpring))
                    .IsDefined(typeof(UnityModManagerNet.DrawAttribute), false),
                "H-6 release latches by default and offers spring return in the cab settings");
            var every = typeof(Settings).GetField(nameof(Settings.EveryEngineUsesSetting)).GetCustomAttributes(true).OfType<UnityModManagerNet.DrawAttribute>().SingleOrDefault();
            Check(!settings.EveryEngineUsesSetting && every != null,
                "each engine starts on its own prototype's brake equipment, the override in the menu and off");
            var draw = typeof(Settings).GetField(nameof(Settings.LoadBraking)).GetCustomAttributes(true).OfType<UnityModManagerNet.DrawAttribute>().SingleOrDefault();
            Check(settings.LoadBraking == LoadBraking.Period && draw != null && draw.InvisibleOn == "Equipment|European",
                "American and vacuum cars' load braking starts at Period, in the menu with either");
            var direct = typeof(Settings).GetField(nameof(Settings.DirectAdmission)).GetCustomAttributes(true).OfType<UnityModManagerNet.DrawAttribute>().SingleOrDefault();
            Check(settings.DirectAdmission && direct != null && direct.VisibleOn == "Equipment|Vacuum",
                "vacuum cars' DA valves start on, in the menu only with vacuum equipment");
        }

        private static void CheckPumpSteam()
        {
            var harmony = new Harmony("RealisticBrakes.AdapterCheck.PumpSteam");
            var firing = new Harmony("RealisticBrakes.AdapterCheck.FiringStandIn");
            var settings = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var before = settings.GetValue(null);
            try
            {
                harmony.CreateClassProcessor(typeof(Patches.AirPumpSteamPatch)).Patch();
                firing.Patch(AccessTools.Method(typeof(SteamCompressor), nameof(SteamCompressor.Tick)),
                    postfix: new HarmonyMethod(typeof(Program), nameof(FiringStandIn)));
                settings.SetValue(null, new Settings());
                var stock = NewS060Pump(20f, out var stockSteam);
                firingPump = NewS060Pump(18.4f, out var firingSteam);
                Run(stock, firingPump);
                var limited = stockSteam.Value;
                var kept = firingSteam.Value;
                RealisticBrakes.Main.Settings.Enabled = false;
                var off = NewS060Pump(20f, out var offSteam);
                Run(off);
                var most = 20f * Patches.AirPumpSteamPatch.SteamPerAir;
                Check(Math.Abs(limited - most) < 0.002f && Math.Abs(kept - 0.18f) < 0.001f && Math.Abs(offSteam.Value - 1f) < 0.01f,
                    $"the S060's air pump flat out takes {limited:F3} kg/s of steam ({most:F3} for its 20 L/s; the game's {offSteam.Value:F2} with the " +
                    $"model off); one another mod sets after keeps its {kept:F3}");
            }
            finally
            {
                harmony.UnpatchAll(harmony.Id);
                firing.UnpatchAll(firing.Id);
                settings.SetValue(null, before);
                firingPump = null;
            }
        }

        private static SteamCompressor firingPump;

        // Realistic Firing's AirPumpPatch on the pump it fitted: its share of its full rate times its 0.18 kg/s.
        private static void FiringStandIn(SteamCompressor __instance)
        {
            if (__instance == firingPump)
                __instance.steamConsumptionReadOut.Value = UnityEngine.Mathf.Clamp01(__instance.productionRateNormalizedReadOut.Value) * 0.18f;
        }

        // The S060's pump (the game's: 20 bar·L/s, 1 kg/s of steam flat out at 3 bar), at 14 bar of steam, governor on, the
        // main reservoir half full; its air as given.
        private static SteamCompressor NewS060Pump(float air, out Port steam)
        {
            var def = new SteamCompressorDefinition { ID = "compressor", maxProductionRate = air, maxSteamConsumption = 1f, pressureForMaxProduction = 3f };
            var pump = (SteamCompressor)def.InstantiateImplementation();
            pump.SetGameParams(new SimGameParams(false, false, false, 1f, 1f));
            void Wire(PortReferenceDefinition reference, PortValueType type, float value) =>
                pump.GetAllPortReferences().Single(r => r.id == $"{def.ID}.{reference.ID}")
                    .SetPortReference(new Port(reference.ID.ToLowerInvariant(), new PortDefinition(PortType.READONLY_OUT, type, "OUT"), value));
            Wire(def.compressorControl, PortValueType.CONTROL, 1f);
            Wire(def.steamPressure, PortValueType.PRESSURE, 14f);
            pump.GetAllPorts().Single(p => p.id == $"{def.ID}.{def.activationSignalExtIn.ID}").ExternalValueUpdate(1f);
            pump.GetAllPorts().Single(p => p.id == $"{def.ID}.{def.mainResPressureNormalizedExtIn.ID}").ExternalValueUpdate(0.5f);
            steam = pump.GetAllPorts().Single(p => p.id == $"{def.ID}.{def.steamConsumptionReadOut.ID}");
            return pump;
        }

        // 30 s of the game's ticks, past the pump's smoothing.
        private static void Run(params SteamCompressor[] pumps)
        {
            for (var i = 0; i < 1500; i++)
                foreach (var pump in pumps)
                    pump.Tick(0.02f);
        }

        // Multiplayer reliability checks: AdjustKey disconnect/forget cleanup, ModelSettings and host notification,
        // guest UI model lock, build flavor, and (when MultiplayerAPI.dll is installed) packet wire round-trips.
        private static void CheckMultiplayer()
        {
            CheckAdjustKeyCleanup();
            CheckPipeBreaks();
            CheckMultiplayerSettings();
            CheckMultiplayerPackets();
            CheckMixedOwnership();
            CheckDvMpWire();
        }

        // DvMp's per-car ownership through a fake link: a car or train is simulated here only where the link says so of
        // every car, Multiplayer's guest/host answers still come from IsGuest, and a car's controls move between games
        // with their holders by player ID, a holder who left let go on takeover.
        private static void CheckMixedOwnership()
        {
            var prevLink = Sim.Net.Link;
            var here = MakeFakeCar(141);
            var there = MakeFakeCar(142);
            var other = MakeFakeCar(143);
            Trainset MakeSet(params TrainCar[] members)
            {
                var set = (Trainset)FormatterServices.GetUninitializedObject(typeof(Trainset));
                AccessTools.Field(typeof(Trainset), "cars").SetValue(set, new List<TrainCar>(members));
                return set;
            }
            try
            {
                Sim.Net.Link = null;
                var alone = Sim.Net.SimulatedHere(there) && Sim.Net.AllSimulatedHere(MakeSet(here, there)) && Sim.Net.MirrorsExpire
                    && !Sim.Net.FollowsMirror(null);

                var multiplayerGuest = new FakeNetLink { IsGuest = true };
                Sim.Net.Link = multiplayerGuest;
                var guest = !Sim.Net.SimulatedHere(here) && !Sim.Net.AllSimulatedHere(MakeSet(here)) && Sim.Net.MirrorsExpire;
                multiplayerGuest.IsGuest = false;
                var host = Sim.Net.SimulatedHere(there) && Sim.Net.AllSimulatedHere(MakeSet(here, there));

                var dvmp = new FakeNetLink { IsGuest = true, MirrorsExpire = false, Here = car => car == here };
                Sim.Net.Link = dvmp;
                var perCar = Sim.Net.SimulatedHere(here) && !Sim.Net.SimulatedHere(there)
                    && Sim.Net.AllSimulatedHere(MakeSet(here)) && !Sim.Net.AllSimulatedHere(MakeSet(here, there))
                    && !Sim.Net.AllSimulatedHere(MakeSet(there)) && !Sim.Net.MirrorsExpire && Sim.Net.IsGuest;
                var bail = Controls.IndependentBailClick.AmountToSend(!Sim.Net.SimulatedHere(there), true, 3000, 1000) == 3000
                    && Controls.IndependentBailClick.AmountToSend(!Sim.Net.SimulatedHere(here), true, 3000, 1000) == 1000;
                Check(alone && guest && host && perCar && bail,
                    "a car or train is simulated here only if the link says so of every car (alone: all; Multiplayer: by IsGuest; DvMp: per car, a mixed train followed), and a follower sends the bail it asked for");

                const byte me = 5;
                var settled = new Sim.CarControls { CabooseValve = 2 };
                settled.Levers[0] = 1;
                settled.Bleed.AddRange(new byte[] { me, 3 });
                settled.Adjust.AddRange(new byte[] { 3, me });
                settled.Bail.Add(3);
                settled.Normalize();
                Sim.Net.FollowControls(other, null, settled, me);
                var followed = Sim.Net.ControlsOf(other, me);
                var followedOk = followed.Levers[0] == 1 && followed.CabooseValve == 2
                    && followed.Bleed.SequenceEqual(new byte[] { 3 }) && followed.Adjust.SequenceEqual(new byte[] { 3 })
                    && followed.Bail.SequenceEqual(new byte[] { 3 });
                var next = new Sim.CarControls { CabooseValve = 2 };
                next.Levers[0] = 1;
                next.Bleed.Add(3);
                next.Bail.Add(3);
                Sim.Net.FollowControls(other, settled, next, me);
                var afterLetGo = Sim.Net.ControlsOf(other, me);
                var letGoOk = afterLetGo.Adjust.Count == 0 && afterLetGo.Bleed.SequenceEqual(new byte[] { 3 });
                // Taken over after player 3 left: their bleed and bail let go.
                Sim.Net.TakeOver(other, next, null, null, me, new HashSet<byte> { 0, me });
                var taken = Sim.Net.ControlsOf(other, me);
                var takenOk = taken.Bleed.Count == 0 && taken.Bail.Count == 0 && taken.Levers[0] == 1 && taken.CabooseValve == 2;
                Check(followedOk && letGoOk && takenOk,
                    "a follower takes the owner's controls with other players' holds (its own player's stay its hands'), drops a hold let go there, and a takeover lets go of holders who left");
            }
            finally
            {
                Sim.Net.Link = prevLink;
                Sim.Net.EndSession();
                Controls.AdjustKey.Forget(other);
                Controls.CabooseValve.Forget(other);
            }
        }

        // The DvMp link's messages and states round-trip, and a full mirror batch fits DvMp's unreliable 1000 bytes.
        private static void CheckDvMpWire()
        {
            var dll = Environment.GetEnvironmentVariable("DVMP_DLL");
            if (string.IsNullOrEmpty(dll) || !File.Exists(dll))
            {
                Check(true, "RealisticBrakes.DvMp.dll not built (no DvMp.Api here); skipping the DvMp wire checks");
                return;
            }
            var apiDir = Environment.GetEnvironmentVariable("DVMP_API_DIR") ?? "";
            ResolveEventHandler resolver = (_, args) =>
            {
                var name = new AssemblyName(args.Name).Name;
                if (name == "DvMp.Api" && File.Exists(Path.Combine(apiDir, "DvMp.Api.dll")))
                    return Assembly.LoadFrom(Path.Combine(apiDir, "DvMp.Api.dll"));
                if (name == "RealisticBrakes")
                    return typeof(RealisticBrakes.Main).Assembly;
                if (name == "RealisticBrakes.Core")
                    return typeof(Core.CarBrake).Assembly;
                return null;
            };
            AppDomain.CurrentDomain.AssemblyResolve += resolver;
            try
            {
                var asm = Assembly.Load(File.ReadAllBytes(dll));
                var linkType = asm.GetType("RealisticBrakes.Sim.DvMpLink", true);
                var wire = asm.GetType("RealisticBrakes.Sim.DvMpWire", true);
                var link = (Sim.INetLink)Activator.CreateInstance(linkType, true);
                Check(!link.MirrorsExpire && !link.IsGuest && link.SimulatesHere(MakeFakeCar(151)),
                    "RealisticBrakes.DvMp.dll loads; outside a session its link runs every car, and its mirrors don't expire");
                object Call(string method, params object[] args) => wire.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, args);

                var controls = new Sim.CarControls { CabooseValve = 4, HasZone = true, Zone = Core.HandleZone.Emergency, ZoneHand = 7, Cut = true, Asked = 0.6f };
                controls.Levers[1] = 0;
                controls.Levers[3] = 2;
                controls.Bleed.AddRange(new byte[] { 9, 2 });
                controls.Adjust.Add(7);
                controls.Bail.Add(250);
                controls.Normalize();
                var controlBytes = (byte[])Call("Controls", controls);
                var readArgs = new object[] { controlBytes, null };
                var controlsRead = (bool)Call("TryReadControls", readArgs);
                var back = (Sim.CarControls)readArgs[1];
                var truncated = new object[] { controlBytes.Take(controlBytes.Length - 1).ToArray(), null };
                Check(controlsRead && back.Levers.SequenceEqual(controls.Levers) && back.CabooseValve == 4 && back.HasZone && back.Zone == Core.HandleZone.Emergency
                      && back.ZoneHand == 7 && back.Cut && back.Asked == 0.6f && back.Bleed.SequenceEqual(new byte[] { 2, 9 })
                      && back.Adjust.SequenceEqual(new byte[] { 7 }) && back.Bail.SequenceEqual(new byte[] { 250 })
                      && !(bool)Call("TryReadControls", truncated),
                    "DvMp controls round-trip (levers, caboose valve, zone and hand, holders, power cut) and a short one is refused");

                var actionType = asm.GetType("RealisticBrakes.Sim.WireAction", true);
                var action = Activator.CreateInstance(actionType);
                actionType.GetField("Car").SetValue(action, 70001u);
                actionType.GetField("Kind").SetValue(action, Sim.NetActionKind.Bail);
                actionType.GetField("Sub").SetValue(action, (byte)1);
                actionType.GetField("Value").SetValue(action, (byte)12);
                actionType.GetField("Player").SetValue(action, (byte)3);
                actionType.GetField("Resent").SetValue(action, true);
                var request = (byte[])Call("Action", action, true);
                var done = (byte[])Call("Action", action, false);
                var reqArgs = new object[] { request, true, null };
                var doneArgs = new object[] { done, false, null };
                var reqOk = (bool)Call("TryReadAction", reqArgs);
                var doneOk = (bool)Call("TryReadAction", doneArgs);
                bool Same(object a, bool resent) => (uint)actionType.GetField("Car").GetValue(a) == 70001u
                    && (Sim.NetActionKind)actionType.GetField("Kind").GetValue(a) == Sim.NetActionKind.Bail
                    && (byte)actionType.GetField("Value").GetValue(a) == 12 && (byte)actionType.GetField("Player").GetValue(a) == 3
                    && (bool)actionType.GetField("Resent").GetValue(a) == resent;
                Check(reqOk && doneOk && Same(reqArgs[2], true) && Same(doneArgs[2], false)
                      && !(bool)Call("TryReadAction", new object[] { done, true, null }),
                    "DvMp requests (with their passed-on flag) and done messages round-trip, and one isn't read as the other");

                var mirrorType = asm.GetType("RealisticBrakes.Sim.WireMirror", true);
                var listType = typeof(List<>).MakeGenericType(mirrorType);
                var mirrors = (System.Collections.IList)Activator.CreateInstance(listType);
                var state = new Core.CarBrakeMirror(5e5f, 2e5f, 5e5f, 5e5f, 4.6e5f, 9e5f, 0f, 1.5f, 0.25f, 0.5f, 0f, 255, 3,
                    Core.CarBrakeMirrorFlags.HasEqualizing | Core.CarBrakeMirrorFlags.HasMainRes);
                var american = state.WithValve(new Core.ValveMirror(
                    Core.ValveMirrorFlags.American | Core.ValveMirrorFlags.Applied | Core.ValveMirrorFlags.QuickDone, 5.4e5f, 6e5f, 5.9e5f, 4.4e5f));
                var vacuum = new Core.CarBrakeMirror(8e4f, 6e4f, 3e4f, 3e4f, 0f, 0f, 0f, 0f, 0f, 0.4f, 0f, 0, 0,
                    Core.CarBrakeMirrorFlags.IsVacuum, new Core.ValveMirror(Core.ValveMirrorFlags.Vacuum | Core.ValveMirrorFlags.Pulling,
                        undersidePa: 3.1e4f, strokeFraction: 0.42f));
                var states = new[] { state, american, vacuum };
                for (var i = 0; i < 60; i++)
                {
                    var entry = Activator.CreateInstance(mirrorType);
                    mirrorType.GetField("Car").SetValue(entry, (uint)(100000 + i));
                    mirrorType.GetField("Sample").SetValue(entry, (uint)(7 + i));
                    mirrorType.GetField("State").SetValue(entry, states[i % 3]);
                    mirrors.Add(entry);
                }
                bool SameValve(Core.ValveMirror x, Core.ValveMirror y) => x.Flags == y.Flags && x.QuickActionPa == y.QuickActionPa
                    && x.EmergencyReservoirPa == y.EmergencyReservoirPa && x.AppliedFromPa == y.AppliedFromPa && x.BledPipeMinPa == y.BledPipeMinPa
                    && x.UndersidePa == y.UndersidePa && x.StrokeFraction == y.StrokeFraction;
                var batches = 0;
                var biggest = 0;
                var mirrorsAllOk = true;
                var at = 0;
                while (at < mirrors.Count)
                {
                    var mirrorArgs = new object[] { mirrors, at, 0 };
                    var mirrorBytes = (byte[])Call("Mirrors", mirrorArgs);
                    var taken = (int)mirrorArgs[2];
                    var mirrorsBack = (System.Collections.IList)Activator.CreateInstance(listType);
                    var ok = taken > 0 && mirrorBytes.Length < 1000 && (bool)Call("TryReadMirrors", mirrorBytes, mirrorsBack) && mirrorsBack.Count == taken;
                    for (var i = 0; ok && i < taken; i++)
                    {
                        var sentState = states[(at + i) % 3];
                        var got = (Core.CarBrakeMirror)mirrorType.GetField("State").GetValue(mirrorsBack[i]);
                        ok = (uint)mirrorType.GetField("Car").GetValue(mirrorsBack[i]) == (uint)(100000 + at + i)
                             && (uint)mirrorType.GetField("Sample").GetValue(mirrorsBack[i]) == (uint)(7 + at + i)
                             && !got.DiffersFrom(sentState) && got.Flags == sentState.Flags && got.FrontVentFlow == sentState.FrontVentFlow
                             && SameValve(got.Valve, sentState.Valve) && got.IsValid();
                    }
                    mirrorsAllOk &= ok;
                    biggest = Math.Max(biggest, mirrorBytes.Length);
                    batches++;
                    at += Math.Max(1, taken);
                }
                var cut = (byte[])Call("Mirrors", new object[] { mirrors, 0, 0 });
                var cutShort = !(bool)Call("TryReadMirrors", cut.Take(cut.Length - 2).ToArray(), Activator.CreateInstance(listType));
                var oldFormat = (byte[])cut.Clone();
                oldFormat[0] = 1;
                var oldRefused = !(bool)Call("TryReadMirrors", oldFormat, Activator.CreateInstance(listType));
                Check(mirrorsAllOk && cutShort && oldRefused && (byte)wire.GetField("Format").GetValue(null) == 2 && biggest < 1000,
                    $"DvMp mirrors carry each car's valve (European, American, vacuum) in {batches} messages of at most {biggest} bytes (DvMp sends up to 1000 unreliably), round-trip, and a short or format-1 one is refused");

                var airType = asm.GetType("RealisticBrakes.Sim.WireAir", true);
                var air = Activator.CreateInstance(airType);
                airType.GetField("Sample").SetValue(air, 4000000000u);
                airType.GetField("State").SetValue(air, american);
                airType.GetField("Saved").SetValue(air, "{\"v\":1,\"er\":4.6}");
                var airArgs = new object[] { (byte[])Call("Air", air), null };
                var airOk = (bool)Call("TryReadAir", airArgs);
                Check(airOk && (uint)airType.GetField("Sample").GetValue(airArgs[1]) == 4000000000u
                      && (string)airType.GetField("Saved").GetValue(airArgs[1]) == "{\"v\":1,\"er\":4.6}"
                      && !((Core.CarBrakeMirror)airType.GetField("State").GetValue(airArgs[1])).DiffersFrom(american)
                      && SameValve(((Core.CarBrakeMirror)airType.GetField("State").GetValue(airArgs[1])).Valve, american.Valve),
                    "a DvMp car's kept air (sample, pressures with its valve, saved entry) round-trips");

                var settingsType = asm.GetType("RealisticBrakes.Sim.WireSettings", true);
                var settings = Activator.CreateInstance(settingsType);
                var model = new Sim.Net.ModelSettings
                {
                    Enabled = true, Equipment = Equipment.Russian, BrakeForceFromCar = true, FreightMode = Core.BrakingMode.Passenger,
                    ManualEmptyLoaded = true, WidenTrainBrakeHandles = false, LoadBraking = LoadBraking.EmptyLoad, DirectAdmission = false,
                    EveryEngineUsesSetting = false, ChargingPressure = 5.2f, H6ReleaseSpring = true,
                    DynamicInterlock = true, ShoeFriction = true, CarFaults = true,
                };
                settingsType.GetField("Version").SetValue(settings, "1.6.3");
                settingsType.GetField("Flavor").SetValue(settings, "test");
                settingsType.GetField("Settings").SetValue(settings, model);
                var settingsArgs = new object[] { (byte[])Call("Settings", settings), null };
                var settingsOk = (bool)Call("TryReadSettings", settingsArgs);
                Check(settingsOk && (string)settingsType.GetField("Version").GetValue(settingsArgs[1]) == "1.6.3"
                      && (string)settingsType.GetField("Flavor").GetValue(settingsArgs[1]) == "test"
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(settingsArgs[1])).SameAs(model),
                    "the DvMp host's model settings, version and build flavor round-trip");
                var payload = (byte[])settingsArgs[0];
                Array.Resize(ref payload, payload.Length - 1);
                Check(!(bool)Call("TryReadSettings", new object[] { payload, null }), "a partial DvMp settings extension is refused");
                Array.Resize(ref payload, payload.Length - 3);
                model.DynamicInterlock = model.ShoeFriction = model.CarFaults = false;
                var legacyArgs = new object[] { payload, null };
                model.H6ReleaseSpring = false;
                Check((bool)Call("TryReadSettings", legacyArgs)
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(legacyArgs[1])).SameAs(model),
                    "older DvMp settings keep the H-6 release latched");
            }
            catch (Exception e)
            {
                Check(false, $"the DvMp wire checks ran ({e.GetBaseException().GetType().Name}: {e.GetBaseException().Message})");
            }
            finally
            {
                AppDomain.CurrentDomain.AssemblyResolve -= resolver;
            }
        }

        private static TrainCar MakeFakeCar(int id)
        {
            var car = (TrainCar)FormatterServices.GetUninitializedObject(typeof(TrainCar));
            AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr")?.SetValue(car, new IntPtr(id));
            AccessTools.Field(typeof(UnityEngine.Object), "m_InstanceID")?.SetValue(car, id);
            return car;
        }

        private static void CheckAdjustKeyCleanup()
        {
            var car1 = MakeFakeCar(101);
            var car2 = MakeFakeCar(102);
            try
            {
                Controls.AdjustKey.SetHold(car1, 3, true);
                Controls.AdjustKey.SetHold(car1, 4, true);
                Controls.AdjustKey.SetHold(car1, Controls.TrainBrakeHandle.LocalHand, true);
                Controls.AdjustKey.SetHold(car2, 3, true);

                var holdsBefore = Controls.AdjustKey.Holds().ToList();
                var holders1Before = Controls.AdjustKey.HoldersOf(car1).OrderBy(p => p).ToList();
                var disconnect = Sim.Net.ReleaseHands(3);
                var holders1AfterDisconnect = Controls.AdjustKey.HoldersOf(car1).ToList();
                var car2AfterDisconnect = Controls.AdjustKey.Held(car2);
                var car1AfterDisconnect = Controls.AdjustKey.Held(car1);

                var endSession = Sim.Net.ReleaseHands(null);
                var holders1AfterEnd = Controls.AdjustKey.HoldersOf(car1).ToList();
                var car1LocalKept = Controls.AdjustKey.Held(car1);

                Controls.AdjustKey.Forget(car1);
                var car1AfterForget = Controls.AdjustKey.Held(car1);
                var holdsAfterForget = Controls.AdjustKey.Holds().ToList();

                Check(holdsBefore.Count == 4
                      && holders1Before.SequenceEqual(new byte[] { 3, 4 })
                      && disconnect.Count == 2 && disconnect.All(a => a.Kind == Sim.NetActionKind.Adjust && a.Value == 0)
                      && !car2AfterDisconnect && car1AfterDisconnect
                      && holders1AfterDisconnect.SequenceEqual(new byte[] { 4 })
                      && endSession.Count == 1 && endSession[0].Kind == Sim.NetActionKind.Adjust && endSession[0].Value == 0
                      && holders1AfterEnd.Count == 0 && car1LocalKept
                      && !car1AfterForget && holdsAfterForget.Count == 0,
                    "AdjustKey tracks holds per player, releases remote holds on disconnect and session end while keeping local hand, and clears on Forget");
            }
            finally
            {
                Controls.AdjustKey.Forget(car1);
                Controls.AdjustKey.Forget(car2);
            }
        }

        // "Why won't it move?" (#478): how the pipe stands between two coupled ends, from the game's hoses and cocks.
        private static void CheckPipeBreaks()
        {
            var near = new HoseAndCock(null, true) { cockOpen = true };
            var far = new HoseAndCock(null, true) { cockOpen = true };
            var apart = Controls.HeldNotice.Between(near, far);
            near.connectedTo = far;
            far.connectedTo = near;
            var joined = Controls.HeldNotice.Between(near, far);
            far.cockOpen = false;
            var shut = Controls.HeldNotice.Between(near, far);
            Check(apart == Core.PipeBreak.HoseOff && joined == Core.PipeBreak.None && shut == Core.PipeBreak.CockShut,
                "The held-train check reads a hose left off and a shut cock between coupled cars");
        }

        private sealed class FakeNetLink : Sim.INetLink
        {
            public bool IsGuest { get; set; }
            // Which cars this game runs: by default as Multiplayer (the host every car), or per car as DvMp.
            public Func<TrainCar, bool> Here { get; set; }
            public bool SimulatesHere(TrainCar car) => Here != null ? Here(car) : !IsGuest;
            public bool MirrorsExpire { get; set; } = true;
            public int SettingsNotifications { get; private set; }
            public int Ticks { get; private set; }
            public void Report(Sim.NetAction action) { }
            public void NotifyHostSettingsChanged() => SettingsNotifications++;
            public void Tick() => Ticks++;
            public void OnCarReady(TrainCar car) { }
            public void ForgetCar(TrainCar car) { }
        }

        private static void CheckMultiplayerSettings()
        {
            var prevLink = Sim.Net.Link;
            var settingsProp = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var prevSettings = settingsProp.GetValue(null);
            var staleField = AccessTools.Field(typeof(Sim.BrakeSets), "stale");
            var prevWarn = Notice.WarnObserver;
            var prevShow = Notice.ShowObserver;
            var warnings = new List<string>();
            var notices = new List<string>();
            Notice.WarnObserver = warnings.Add;
            Notice.ShowObserver = notices.Add;
            try
            {
                var source = new Settings
                {
                    Enabled = false,
                    Equipment = Equipment.American,
                    BrakeForceFromCar = false,
                    FreightMode = Core.BrakingMode.Passenger,
                    ManualEmptyLoaded = true,
                    WidenTrainBrakeHandles = false,
                    H6ReleaseSpring = true,
                    ShoeFriction = true,
                    DynamicInterlock = false,
                    CarFaults = true,
                    LoadBraking = LoadBraking.EmptyLoad,
                    DirectAdmission = false,
                    EveryEngineUsesSetting = true,
                };
                var model = Sim.Net.ModelSettings.From(source);
                var target = new Settings();
                var differedBefore = !model.SameAs(Sim.Net.ModelSettings.From(target));
                model.To(target);
                var matchedAfter = model.SameAs(Sim.Net.ModelSettings.From(target));
                var mutated = model;
                mutated.EveryEngineUsesSetting = !mutated.EveryEngineUsesSetting;
                var detectsDiff = !model.SameAs(mutated);
                var springOff = model;
                springOff.H6ReleaseSpring = false;
                var shoesOff = model;
                shoesOff.ShoeFriction = false;
                var interlockOn = model;
                interlockOn.DynamicInterlock = true;
                var faultsOff = model;
                faultsOff.CarFaults = false;
                Check(differedBefore && matchedAfter && detectsDiff && target.H6ReleaseSpring && !model.SameAs(springOff)
                      && target.ShoeFriction && !model.SameAs(shoesOff) && !target.DynamicInterlock && !model.SameAs(interlockOn)
                      && target.CarFaults && !model.SameAs(faultsOff),
                    "Net.ModelSettings round-trips all host-owned model fields and detects differences");

                Check(RealisticBrakes.Main.BuildFlavor == "public", "public release reports build flavor 'public'");

                var link = new FakeNetLink { IsGuest = false };
                Sim.Net.Link = link;
                Sim.Net.Tick();
                var settings = new Settings();
                settings.AcceptLoaded();
                settingsProp.SetValue(null, settings);

                // Client-only setting change does not notify guests.
                settings.ShowOverlay = true;
                settings.OnChange();
                var afterDisplayOnly = link.SettingsNotifications;

                // Host model setting change notifies guests once.
                settings.FreightMode = Core.BrakingMode.Passenger;
                settings.OnChange();
                var afterHostChange = link.SettingsNotifications;

                // Session-wide guest lock: adopt host model settings, then mutate a host-owned field externally
                // (outside UMM Draw) and call OnChange(); host model reverts with no spurious rebuild while client-only persists.
                link.IsGuest = true;
                var ownBeforeJoin = Sim.Net.ModelSettings.From(settings);
                var hostModel = ownBeforeJoin;
                hostModel.Equipment = Equipment.American;
                hostModel.BrakeForceFromCar = false;
                var otherFlavor = RealisticBrakes.Main.BuildFlavor == "public" ? "test" : "public";
                Sim.Net.AdoptHostSettings(hostModel, "1.4.4", otherFlavor);
                var warnsAfterFirstMismatch = warnings.Count;

                // Repeated AdoptHostSettings with the same mismatch does not spam Notice.Warn again.
                var hostModel2 = hostModel;
                hostModel2.LoadBraking = LoadBraking.EmptyLoad;
                Sim.Net.AdoptHostSettings(hostModel2, "1.4.4", otherFlavor);
                var warnsAfterRepeatMismatch = warnings.Count;

                // Clear BrakeSets.stale so we can assert external guest mutation triggers no spurious rebuild.
                staleField.SetValue(null, false);
                settings.Equipment = Equipment.European;
                settings.BrakeForceFromCar = true;
                settings.ShowOverlay = false;
                settings.OnChange();
                var guestRevertedModel = hostModel2.SameAs(Sim.Net.ModelSettings.From(settings))
                    && settings.Equipment == Equipment.American && !settings.BrakeForceFromCar;
                var noSpuriousRebuild = !Sim.BrakeSets.Stale;
                var guestKeptDisplay = !settings.ShowOverlay;
                var guestDidNotNotify = link.SettingsNotifications == afterHostChange;

                // Disconnect restores guest's pre-session singleplayer model settings while keeping client-only changes,
                // and resets mismatch warning deduplication for the next session.
                Sim.Net.EndSession();
                Sim.Net.RestoreOwnSettings();
                var restoredOwn = ownBeforeJoin.SameAs(Sim.Net.ModelSettings.From(settings))
                    && settings.Equipment == Equipment.European && !settings.ShowOverlay
                    && Sim.Net.HostSettings == null && Sim.Net.OwnSettings == null;
                Sim.Net.AdoptHostSettings(hostModel, "1.4.4", otherFlavor);
                var warnsInNewSession = warnings.Count;
                Sim.Net.EndSession();
                Sim.Net.RestoreOwnSettings();

                Check(link.Ticks == 1 && afterDisplayOnly == 0 && afterHostChange == 1
                      && guestRevertedModel && noSpuriousRebuild && guestKeptDisplay && guestDidNotNotify && restoredOwn,
                    "Net.Tick reaches link, Settings.OnChange notifies guests only on host model changes, and session-wide guest lock reverts external mutations with no rebuild while disconnect restores own settings");
                Check(warnsAfterFirstMismatch == 1 && warnsAfterRepeatMismatch == 1 && warnsInNewSession == 2,
                    "Net.AdoptHostSettings deduplicates version/flavor mismatch warnings per session and resets on disconnect");
            }
            finally
            {
                Sim.Net.EndSession();
                Sim.Net.RestoreOwnSettings();
                Sim.Net.Link = prevLink;
                settingsProp.SetValue(null, prevSettings);
                staleField.SetValue(null, false);
                Notice.WarnObserver = prevWarn;
                Notice.ShowObserver = prevShow;
            }
        }

        private static void CheckMultiplayerPackets()
        {
            var dv = Environment.GetEnvironmentVariable("DV_INSTALL_DIR");
            if (string.IsNullOrEmpty(dv))
                dv = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "Steam", "steamapps", "common", "Derail Valley");
            var mpApiPath = Path.Combine(dv, "Mods", "Multiplayer", "MultiplayerAPI.dll");
            var mpModPath = Environment.GetEnvironmentVariable("MP_DLL");
            if (string.IsNullOrEmpty(mpModPath))
                mpModPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "RealisticBrakes.Multiplayer", "bin", "Release", "net48", "RealisticBrakes.Multiplayer.dll"));
            if (!File.Exists(mpApiPath) || !File.Exists(mpModPath))
            {
                Check(true, "MultiplayerAPI.dll or RealisticBrakes.Multiplayer.dll not present; skipping multiplayer packet round-trip checks");
                return;
            }

            ResolveEventHandler resolver = (_, args) =>
            {
                var name = new AssemblyName(args.Name).Name;
                if (name == "MultiplayerAPI")
                    return Assembly.LoadFrom(mpApiPath);
                if (name == "RealisticBrakes")
                    return typeof(RealisticBrakes.Main).Assembly;
                if (name == "RealisticBrakes.Core")
                    return typeof(Core.CarBrake).Assembly;
                return null;
            };
            AppDomain.CurrentDomain.AssemblyResolve += resolver;
            try
            {
                var mpAsm = Assembly.Load(File.ReadAllBytes(mpModPath));
                var linkType = mpAsm.GetType("RealisticBrakes.Sim.MultiplayerLink", true);
                var actionType = mpAsm.GetType("RealisticBrakes.Sim.ActionPacket", true);
                var joinType = mpAsm.GetType("RealisticBrakes.Sim.JoinPacket", true);
                var settingsType = mpAsm.GetType("RealisticBrakes.Sim.SettingsPacket", true);
                Check(typeof(Sim.INetLink).IsAssignableFrom(linkType), "RealisticBrakes.Multiplayer.dll loads and MultiplayerLink implements INetLink");
                var mpLink = (Sim.INetLink)Activator.CreateInstance(linkType);
                var anyCar = MakeFakeCar(131);
                Check(!mpLink.IsGuest && mpLink.SimulatesHere(anyCar) && mpLink.SimulatesHere(null) && mpLink.MirrorsExpire,
                    "MultiplayerLink, hosting or alone, runs every car (SimulatesHere is !IsGuest) and its mirrors expire: every per-car condition is the old IsGuest one");

                // Per-holder key check: BleedHold and Adjust key per holder; Lever does not.
                var keyMethod = linkType.GetMethod("Key", BindingFlags.Static | BindingFlags.NonPublic);
                object MakeAction(ushort netId, Sim.NetActionKind kind, byte sub, byte val, byte player, uint seq)
                {
                    var p = Activator.CreateInstance(actionType);
                    actionType.GetField("NetId").SetValue(p, netId);
                    actionType.GetField("Kind").SetValue(p, (byte)kind);
                    actionType.GetField("Sub").SetValue(p, sub);
                    actionType.GetField("Value").SetValue(p, val);
                    actionType.GetField("Player").SetValue(p, player);
                    actionType.GetField("Sequence").SetValue(p, seq);
                    return p;
                }
                var kAdj1 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.Adjust, 0, 1, 2, 1) });
                var kAdj2 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.Adjust, 0, 1, 3, 2) });
                var kBleed1 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.BleedHold, 0, 1, 2, 1) });
                var kBleed2 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.BleedHold, 0, 1, 3, 2) });
                var kLev1 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.Lever, 1, 0, 2, 1) });
                var kLev2 = keyMethod.Invoke(null, new[] { MakeAction(5, Sim.NetActionKind.Lever, 1, 1, 3, 2) });
                Check(!Equals(kAdj1, kAdj2) && !Equals(kBleed1, kBleed2) && Equals(kLev1, kLev2),
                    "MultiplayerLink.Key keys BleedHold and Adjust per holder and Lever per control");

                foreach (var type in new[] { actionType, joinType, settingsType })
                {
                    var truncated = Activator.CreateInstance(type);
                    using (var reader = new BinaryReader(new MemoryStream(new byte[] { 0, 1 })))
                        type.GetMethod("Deserialize").Invoke(truncated, new object[] { reader });
                    Check((bool)type.GetProperty("Malformed").GetValue(truncated), type.Name + " rejects a truncated header");
                }

                // ActionPacket round-trip.
                var actionIn = MakeAction(42, Sim.NetActionKind.Adjust, 1, 1, 7, 12345);
                var actionOut = RoundTripPacket(actionType, actionIn, out var actionAtEnd);
                Check(actionAtEnd
                      && (ushort)actionType.GetField("NetId").GetValue(actionOut) == 42
                      && (byte)actionType.GetField("Kind").GetValue(actionOut) == (byte)Sim.NetActionKind.Adjust
                      && (byte)actionType.GetField("Sub").GetValue(actionOut) == 1
                      && (byte)actionType.GetField("Value").GetValue(actionOut) == 1
                      && (byte)actionType.GetField("Player").GetValue(actionOut) == 7
                      && (uint)actionType.GetField("Sequence").GetValue(actionOut) == 12345,
                    "ActionPacket round-trips cleanly through BinaryWriter/BinaryReader");

                // JoinPacket full round-trip (with Adjust state and build flavor).
                var model = new Sim.Net.ModelSettings
                {
                    Enabled = false,
                    Equipment = Equipment.American,
                    BrakeForceFromCar = false,
                    FreightMode = Core.BrakingMode.Passenger,
                    ManualEmptyLoaded = true,
                    WidenTrainBrakeHandles = false,
                    LoadBraking = LoadBraking.EmptyLoad,
                    DirectAdmission = false,
                    EveryEngineUsesSetting = true,
                    // What an older host's streams, which don't carry it, read as.
                    ChargingPressure = 5.0f,
                };
                var joinIn = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(joinIn, "1.4.5");
                joinType.GetField("Flavor").SetValue(joinIn, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(joinIn, model);
                joinType.GetField("Sequence").SetValue(joinIn, (uint)99);
                var statesIn = (System.Collections.IList)joinType.GetField("States").GetValue(joinIn);
                statesIn.Add(MakeAction(10, Sim.NetActionKind.BleedHold, 0, 1, 2, 0));
                statesIn.Add(MakeAction(20, Sim.NetActionKind.Adjust, 0, 1, 3, 0));
                var carsIn = (List<ushort>)joinType.GetField("Cars").GetValue(joinIn);
                carsIn.Add(10);
                carsIn.Add(20);

                var joinOut = RoundTripPacket(joinType, joinIn, out var joinAtEnd);
                var joinSettingsOut = (Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(joinOut);
                var joinStatesOut = (System.Collections.IList)joinType.GetField("States").GetValue(joinOut);
                var joinCarsOut = (List<ushort>)joinType.GetField("Cars").GetValue(joinOut);
                Check(joinAtEnd
                      && (string)joinType.GetField("Version").GetValue(joinOut) == "1.4.5"
                      && (string)joinType.GetField("Flavor").GetValue(joinOut) == RealisticBrakes.Main.BuildFlavor
                      && (uint)joinType.GetField("Sequence").GetValue(joinOut) == 99
                      && joinSettingsOut.SameAs(model)
                      && joinStatesOut.Count == 2
                      && (byte)actionType.GetField("Kind").GetValue(joinStatesOut[1]) == (byte)Sim.NetActionKind.Adjust
                      && joinCarsOut.SequenceEqual(new ushort[] { 10, 20 }),
                    "JoinPacket round-trips version, flavor, model settings, Adjust/BleedHold states, and car list");

                // Backward-compatible deserialization of older truncated JoinPacket streams:
                // 1) Pre-Cars stream (ends right after States).
                byte[] legacyPreCars;
                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms))
                {
                    w.Write("1.0.0");
                    w.Write(true);
                    w.Write((byte)Equipment.European);
                    w.Write(true);
                    w.Write((byte)Core.BrakingMode.Goods);
                    w.Write(false);
                    w.Write(true);
                    w.Write((uint)12);
                    w.Write(1);
                    w.Write((ushort)7);
                    w.Write((byte)Sim.NetActionKind.BleedHold);
                    w.Write((byte)0);
                    w.Write((byte)1);
                    w.Write((byte)4);
                    legacyPreCars = ms.ToArray();
                }
                var legacy1 = DeserializePacket(joinType, legacyPreCars);
                var legacy1Settings = (Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(legacy1);
                var legacy1Cars = (List<ushort>)joinType.GetField("Cars").GetValue(legacy1);
                var legacy1States = (System.Collections.IList)joinType.GetField("States").GetValue(legacy1);

                // 2) Pre-Flavor stream (ends right after EveryEngineUsesSetting).
                byte[] legacyPreFlavor;
                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms))
                {
                    w.Write("1.4.5");
                    w.Write(model.Enabled);
                    w.Write((byte)model.Equipment);
                    w.Write(model.BrakeForceFromCar);
                    w.Write((byte)model.FreightMode);
                    w.Write(model.ManualEmptyLoaded);
                    w.Write(model.WidenTrainBrakeHandles);
                    w.Write((uint)55);
                    w.Write(0);
                    w.Write(1);
                    w.Write((ushort)11);
                    w.Write((byte)model.LoadBraking);
                    w.Write(model.DirectAdmission);
                    w.Write(model.EveryEngineUsesSetting);
                    legacyPreFlavor = ms.ToArray();
                }
                var legacy2 = DeserializePacket(joinType, legacyPreFlavor);
                var legacy2Settings = (Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(legacy2);
                var legacy2Cars = (List<ushort>)joinType.GetField("Cars").GetValue(legacy2);
                Check((string)joinType.GetField("Version").GetValue(legacy1) == "1.0.0"
                      && (string)joinType.GetField("Flavor").GetValue(legacy1) == ""
                      && legacy1States.Count == 1 && legacy1Cars.Count == 0
                      && legacy1Settings.LoadBraking == LoadBraking.EmptyLoad
                      && legacy1Settings.DirectAdmission && legacy1Settings.EveryEngineUsesSetting
                      && (string)joinType.GetField("Version").GetValue(legacy2) == "1.4.5"
                      && (string)joinType.GetField("Flavor").GetValue(legacy2) == ""
                      && legacy2Cars.SequenceEqual(new ushort[] { 11 })
                      && legacy2Settings.SameAs(model),
                    "JoinPacket deserializes older truncated streams (pre-Cars and pre-Flavor) with backward-compatible defaults");

                // SettingsPacket round-trip (full and truncated without trailing Flavor).
                var settingsIn = Activator.CreateInstance(settingsType);
                settingsType.GetField("Version").SetValue(settingsIn, "1.4.5");
                settingsType.GetField("Flavor").SetValue(settingsIn, RealisticBrakes.Main.BuildFlavor);
                settingsType.GetField("Settings").SetValue(settingsIn, model);
                settingsType.GetField("Sequence").SetValue(settingsIn, (uint)77);
                var settingsOut = RoundTripPacket(settingsType, settingsIn, out var settingsAtEnd);
                var settingsModelOut = (Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(settingsOut);

                byte[] settingsNoFlavor;
                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms))
                {
                    w.Write("1.4.5");
                    w.Write(model.Enabled);
                    w.Write((byte)model.Equipment);
                    w.Write(model.BrakeForceFromCar);
                    w.Write((byte)model.FreightMode);
                    w.Write(model.ManualEmptyLoaded);
                    w.Write(model.WidenTrainBrakeHandles);
                    w.Write((byte)model.LoadBraking);
                    w.Write(model.DirectAdmission);
                    w.Write(model.EveryEngineUsesSetting);
                    w.Write((uint)88);
                    settingsNoFlavor = ms.ToArray();
                }
                var settingsTrunc = DeserializePacket(settingsType, settingsNoFlavor);
                var settingsTruncModel = (Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(settingsTrunc);
                Check(settingsAtEnd
                      && (string)settingsType.GetField("Version").GetValue(settingsOut) == "1.4.5"
                      && (string)settingsType.GetField("Flavor").GetValue(settingsOut) == RealisticBrakes.Main.BuildFlavor
                      && (uint)settingsType.GetField("Sequence").GetValue(settingsOut) == 77
                      && settingsModelOut.SameAs(model)
                      && (string)settingsType.GetField("Flavor").GetValue(settingsTrunc) == ""
                      && (uint)settingsType.GetField("Sequence").GetValue(settingsTrunc) == 88
                      && settingsTruncModel.SameAs(model),
                    "SettingsPacket round-trips full and flavor-omitted streams cleanly");

                // Older streams above have no H-6 option. New hosts append it after all existing fields.
                var sprung = model;
                sprung.H6ReleaseSpring = true;
                sprung.ShoeFriction = true;
                sprung.DynamicInterlock = true;
                sprung.CarFaults = true;
                joinType.GetField("Settings").SetValue(joinIn, sprung);
                settingsType.GetField("Settings").SetValue(settingsIn, sprung);
                var sprungJoin = RoundTripPacket(joinType, joinIn, out var joinEnd);
                var sprungUpdate = RoundTripPacket(settingsType, settingsIn, out var updateEnd);
                Check(joinEnd && updateEnd && !legacy2Settings.H6ReleaseSpring && !settingsTruncModel.H6ReleaseSpring
                      && ((Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(sprungJoin)).H6ReleaseSpring
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(sprungUpdate)).H6ReleaseSpring
                      && !legacy2Settings.ShoeFriction && !settingsTruncModel.ShoeFriction
                      && ((Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(sprungJoin)).ShoeFriction
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(sprungUpdate)).ShoeFriction
                      && !legacy2Settings.DynamicInterlock && !settingsTruncModel.DynamicInterlock
                      && ((Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(sprungJoin)).DynamicInterlock
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(sprungUpdate)).DynamicInterlock
                      && !legacy2Settings.CarFaults && !settingsTruncModel.CarFaults
                      && ((Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(sprungJoin)).CarFaults
                      && ((Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(sprungUpdate)).CarFaults,
                    "H-6 release spring, shoe friction, the dynamic interlock, and car faults follow the host on join and update and default off for older hosts");

                // A stream that ends before the last options, as a host without them sends it: the ones it has are read as sent.
                sprung.ShoeFriction = false;
                sprung.CarFaults = false;
                settingsType.GetField("Settings").SetValue(settingsIn, sprung);
                byte[] whole;
                using (var ms = new MemoryStream())
                using (var writer = new BinaryWriter(ms))
                {
                    settingsType.GetMethod("Serialize").Invoke(settingsIn, new object[] { writer });
                    writer.Flush();
                    whole = ms.ToArray();
                }
                var shorter = (Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(DeserializePacket(settingsType, whole.Take(whole.Length - 2).ToArray()));
                var defaults = new Settings();
                Check(shorter.H6ReleaseSpring && shorter.DynamicInterlock && !shorter.ShoeFriction && !shorter.CarFaults
                      && !defaults.ShoeFriction && !defaults.CarFaults && !defaults.HoseBursts && defaults.DynamicInterlock,
                    "a host without the newest options leaves them off and the older ones as it sent them; shoe friction, car faults, and hose bursts are off by default");

                // Russian equipment's charging pressure, after the flavor in both packets.
                var russianModel = model;
                russianModel.Equipment = Equipment.Russian;
                russianModel.ChargingPressure = 6.2f;
                var joinRussianIn = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(joinRussianIn, "1.5.1");
                joinType.GetField("Flavor").SetValue(joinRussianIn, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(joinRussianIn, russianModel);
                var joinRussianOut = RoundTripPacket(joinType, joinRussianIn, out var joinRussianAtEnd);
                var settingsRussianIn = Activator.CreateInstance(settingsType);
                settingsType.GetField("Version").SetValue(settingsRussianIn, "1.5.1");
                settingsType.GetField("Flavor").SetValue(settingsRussianIn, RealisticBrakes.Main.BuildFlavor);
                settingsType.GetField("Settings").SetValue(settingsRussianIn, russianModel);
                var settingsRussianOut = RoundTripPacket(settingsType, settingsRussianIn, out var settingsRussianAtEnd);
                var joinRussianModel = (Sim.Net.ModelSettings)joinType.GetField("Settings").GetValue(joinRussianOut);
                var settingsRussianModel = (Sim.Net.ModelSettings)settingsType.GetField("Settings").GetValue(settingsRussianOut);
                Check(joinRussianAtEnd && settingsRussianAtEnd
                      && joinRussianModel.SameAs(russianModel) && settingsRussianModel.SameAs(russianModel)
                      && Math.Abs(joinRussianModel.ChargingPressure - 6.2f) < 0.001f && !joinRussianModel.SameAs(model),
                    "Russian equipment's charging pressure round-trips in the join and settings packets");

                // Join-snapshot timeout via Tick() without a second packet, late JoinPacket safety, same-sequence dedup,
                // and SettingsPacket peer capability gating.
                CheckMultiplayerLinkBehavior(linkType, joinType, settingsType, MakeAction, model, legacy2, joinOut);
                CheckMultiplayerSyncFixes(mpAsm, linkType, joinType, MakeAction, model);
            }
            finally
            {
                AppDomain.CurrentDomain.AssemblyResolve -= resolver;
            }
        }

        private static void CheckMultiplayerLinkBehavior(
            Type linkType,
            Type joinType,
            Type settingsType,
            Func<ushort, Sim.NetActionKind, byte, byte, byte, uint, object> makeAction,
            Sim.Net.ModelSettings model,
            object legacyJoin,
            object currentJoin)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var settingsProp = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var prevSettings = settingsProp.GetValue(null);
            var prevWarn = Notice.WarnObserver;
            var prevShow = Notice.ShowObserver;
            var warnings = new List<string>();
            var notices = new List<string>();
            Notice.WarnObserver = warnings.Add;
            Notice.ShowObserver = notices.Add;
            try
            {
                var guestSettings = new Settings();
                guestSettings.AcceptLoaded();
                settingsProp.SetValue(null, guestSettings);

                var link = (Sim.INetLink)Activator.CreateInstance(linkType);
                var isReadyProp = linkType.GetProperty("IsClientReady", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var defaultIsReady = (Func<bool>)isReadyProp.GetValue(link);
                // Verify the real DefaultClientReady() across all four states:
                // 1) Main menu (no WorldStreamingInit instance): false, even though WorldStreamingInit.IsLoaded is true.
                // 2) World streaming (_instance present, isLoaded=false): false.
                // 3) DV Multiplayer SyncWorldState (_instance present, isLoaded=true, LoadingScreenManager.IsLoading=true): false.
                // 4) Ready (_instance present, isLoaded=true, LoadingScreenManager.IsLoading=false): true.
                var falseInMainMenu = !defaultIsReady();
                var wsiInstanceField = AccessTools.Field(typeof(DV.Utils.SingletonBehaviour<WorldStreamingInit>), "_instance");
                var wsiLoadedField = AccessTools.Field(typeof(WorldStreamingInit), "isLoaded");
                var lsmLoadingSetter = AccessTools.PropertySetter(typeof(LoadingScreenManager), nameof(LoadingScreenManager.IsLoading));
                var prevWsi = wsiInstanceField.GetValue(null);
                var prevWsiLoaded = (bool)wsiLoadedField.GetValue(null);
                var prevLsmLoading = LoadingScreenManager.IsLoading;
                bool defaultFalseWhileStreaming, defaultFalseWhileMpLoading, defaultTrueWhenReady;
                try
                {
                    var fakeWsi = (WorldStreamingInit)FormatterServices.GetUninitializedObject(typeof(WorldStreamingInit));
                    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr")?.SetValue(fakeWsi, new IntPtr(201));
                    AccessTools.Field(typeof(UnityEngine.Object), "m_InstanceID")?.SetValue(fakeWsi, 201);
                    wsiInstanceField.SetValue(null, fakeWsi);
                    wsiLoadedField.SetValue(null, false);
                    lsmLoadingSetter.Invoke(null, new object[] { true });
                    defaultFalseWhileStreaming = !defaultIsReady();

                    wsiLoadedField.SetValue(null, true);
                    lsmLoadingSetter.Invoke(null, new object[] { true });
                    defaultFalseWhileMpLoading = !defaultIsReady();

                    lsmLoadingSetter.Invoke(null, new object[] { false });
                    defaultTrueWhenReady = defaultIsReady();
                }
                finally
                {
                    wsiInstanceField.SetValue(null, prevWsi);
                    wsiLoadedField.SetValue(null, prevWsiLoaded);
                    lsmLoadingSetter.Invoke(null, new object[] { prevLsmLoading });
                }
                Check(falseInMainMenu && defaultFalseWhileStreaming && defaultFalseWhileMpLoading && defaultTrueWhenReady,
                    "MultiplayerLink.DefaultClientReady is false in main menu, during world streaming, and while LoadingScreenManager.IsLoading is true, and true once loaded and dismissed");

                double now = 100.0;
                bool worldLoaded = false;
                bool mpSyncComplete = false;
                linkType.GetProperty("Clock", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .SetValue(link, new Func<double>(() => now));
                isReadyProp.SetValue(link, new Func<bool>(() => worldLoaded && mpSyncComplete));

                // 1) Join-snapshot timer stays unset in main menu, during world streaming, and while DV Multiplayer
                // SyncWorldState holds the loading screen open; resets if readiness drops back to false; then expires
                // 15 s after multiplayer load completes via Tick() with no second packet.
                linkType.GetMethod("BeginClientWait", priv).Invoke(link, null);
                var onClientAction = linkType.GetMethod("OnClientAction", priv);
                now = 101.0;
                onClientAction.Invoke(link, new[] { makeAction(10, Sim.NetActionKind.Adjust, 0, 1, 2, 5) });
                onClientAction.Invoke(link, new[] { makeAction(11, Sim.NetActionKind.Adjust, 0, 1, 3, 2) });

                var joinedField = linkType.GetField("joined", priv);
                var waitingSinceField = linkType.GetField("waitingSince", priv);
                var snapshotReceivedField = linkType.GetField("snapshotReceived", priv);
                var snapshotField = linkType.GetField("snapshot", priv);
                var earlyDict = (System.Collections.IDictionary)linkType.GetField("early", priv).GetValue(link);
                var fromHostDict = (System.Collections.IDictionary)linkType.GetField("fromHost", priv).GetValue(link);

                // Spend > 15 s in main menu / world streaming: NO timeout and NO warning.
                now = 120.0;
                link.Tick();
                var noTimeoutWhileStreaming = !(bool)joinedField.GetValue(link)
                    && double.IsNaN((double)waitingSinceField.GetValue(link))
                    && earlyDict.Count == 2 && fromHostDict.Count == 0 && warnings.Count == 0;

                // WorldStreamingInit finishes, but DV Multiplayer SyncWorldState is still running for > 15 s: NO timeout!
                worldLoaded = true;
                now = 140.0;
                link.Tick();
                var noTimeoutDuringMpSync = !(bool)joinedField.GetValue(link)
                    && double.IsNaN((double)waitingSinceField.GetValue(link))
                    && earlyDict.Count == 2 && fromHostDict.Count == 0 && warnings.Count == 0;

                // Readiness flickers true briefly at t=140, then drops back to false at t=142: waitingSince must reset to NaN!
                mpSyncComplete = true;
                link.Tick();
                var startedAtFlicker = !double.IsNaN((double)waitingSinceField.GetValue(link)) && warnings.Count == 0;
                mpSyncComplete = false;
                now = 142.0;
                link.Tick();
                var resetOnNotReady = double.IsNaN((double)waitingSinceField.GetValue(link)) && !(bool)joinedField.GetValue(link) && warnings.Count == 0;

                // Stay not-ready past original t=140+15 s (now=160), then become ready: first Tick() starts fresh 15 s clock without timing out.
                now = 160.0;
                mpSyncComplete = true;
                link.Tick();
                var clockStartedOnReady = !(bool)joinedField.GetValue(link) && (double)waitingSinceField.GetValue(link) == 160.0
                    && earlyDict.Count == 2 && warnings.Count == 0;

                now = 174.9;
                link.Tick();
                var stillWaiting = !(bool)joinedField.GetValue(link) && earlyDict.Count == 2 && fromHostDict.Count == 0 && warnings.Count == 0;

                // Advance past 15 s in silence and call Tick() with NO second packet delivered.
                now = 175.0;
                link.Tick();
                var flushedOnTick = (bool)joinedField.GetValue(link) && earlyDict.Count == 0 && fromHostDict.Count == 2 && warnings.Count == 1;
                var key10 = ((ushort)10, (byte)Sim.NetActionKind.Adjust, (byte)0, (byte)2);
                var key11 = ((ushort)11, (byte)Sim.NetActionKind.Adjust, (byte)0, (byte)3);
                var settledSeqs = (uint)fromHostDict[key10] == 5 && (uint)fromHostDict[key11] == 2;

                // Subsequent ticks do not warn again.
                now = 180.0;
                link.Tick();
                var warnedOnce = warnings.Count == 1;

                // Late JoinPacket at seq 4 applies host settings safely without downgrading seq 5 in fromHost.
                var lateJoin = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(lateJoin, "");
                joinType.GetField("Flavor").SetValue(lateJoin, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(lateJoin, model);
                joinType.GetField("Sequence").SetValue(lateJoin, (uint)4);
                ((System.Collections.IList)joinType.GetField("States").GetValue(lateJoin))
                    .Add(makeAction(10, Sim.NetActionKind.Adjust, 0, 0, 2, 0));
                linkType.GetMethod("OnJoin", priv).Invoke(link, new[] { lateJoin });
                var lateJoinApplied = (bool)snapshotReceivedField.GetValue(link)
                    && (uint)snapshotField.GetValue(link) == 4
                    && model.SameAs(Sim.Net.ModelSettings.From(guestSettings))
                    && (uint)fromHostDict[key10] == 5;

                // Same-sequence SettingsPacket (seq 4) is ignored as already up to date; newer (seq 5) applies.
                var onSettings = linkType.GetMethod("OnSettings", priv);
                var sameSeqPacket = Activator.CreateInstance(settingsType);
                var altModel = model;
                altModel.FreightMode = Core.BrakingMode.Goods;
                settingsType.GetField("Version").SetValue(sameSeqPacket, "");
                settingsType.GetField("Flavor").SetValue(sameSeqPacket, RealisticBrakes.Main.BuildFlavor);
                settingsType.GetField("Settings").SetValue(sameSeqPacket, altModel);
                settingsType.GetField("Sequence").SetValue(sameSeqPacket, (uint)4);
                onSettings.Invoke(link, new[] { sameSeqPacket });
                var ignoredSameSeq = model.SameAs(Sim.Net.ModelSettings.From(guestSettings));

                settingsType.GetField("Sequence").SetValue(sameSeqPacket, (uint)5);
                onSettings.Invoke(link, new[] { sameSeqPacket });
                var appliedNewerSeq = altModel.SameAs(Sim.Net.ModelSettings.From(guestSettings));

                Check(falseInMainMenu && noTimeoutWhileStreaming && noTimeoutDuringMpSync && startedAtFlicker
                      && resetOnNotReady && clockStartedOnReady && stillWaiting && flushedOnTick && settledSeqs
                      && warnedOnce && lateJoinApplied && ignoredSameSeq && appliedNewerSeq,
                    "MultiplayerLink DefaultClientReady is false in main menu, waits through world streaming and MP sync, resets waitingSince if readiness drops, expires 15 s after readiness via Tick() without a second packet, applies late JoinPacket safely, and skips same-sequence settings updates");

                // 2) SettingsPacket capability gating: older hosts aren't acked, older guests aren't sent SettingsPacket,
                // capable guests receive updates and RTT catch-up, and disconnecting guests are forgotten.
                var shouldAckJoin = linkType.GetMethod("ShouldAckJoin", anyStatic);
                var shouldSend = linkType.GetMethod("ShouldSendSettingsTo", priv);
                var tryRecordAck = linkType.GetMethod("TryRecordSettingsAck", priv);
                var forgetGuest = linkType.GetMethod("ForgetGuest", priv);
                var joinSentAt = (Dictionary<byte, uint>)linkType.GetField("joinSentAt", priv).GetValue(link);
                var settingsChangedAt = linkType.GetField("settingsChangedAt", priv);

                var skipOlderHostAck = !(bool)shouldAckJoin.Invoke(null, new[] { legacyJoin });
                var ackNewerHost = (bool)shouldAckJoin.Invoke(null, new[] { currentJoin });
                var skipOlderGuest = !(bool)shouldSend.Invoke(link, new object[] { (byte)2, false });
                var ackArgs = new object[] { (byte)3, (uint)0 };
                var noCatchUpBeforeChange = !(bool)tryRecordAck.Invoke(link, ackArgs);
                var sendToCapableGuest = (bool)shouldSend.Invoke(link, new object[] { (byte)3, false });
                var skipHostSelf = !(bool)shouldSend.Invoke(link, new object[] { (byte)3, true });

                // Mid-session settings change while player 4's join ack is in flight triggers catch-up on ack.
                joinSentAt[4] = 5;
                settingsChangedAt.SetValue(link, (uint)6);
                var catchUpArgs = new object[] { (byte)4, (uint)0 };
                var needsCatchUp = (bool)tryRecordAck.Invoke(link, catchUpArgs) && (uint)catchUpArgs[1] == 6;

                forgetGuest.Invoke(link, new object[] { (byte)3 });
                var clearedOnDisconnect = !(bool)shouldSend.Invoke(link, new object[] { (byte)3, false });

                Check(skipOlderHostAck && ackNewerHost && skipOlderGuest && noCatchUpBeforeChange
                      && sendToCapableGuest && skipHostSelf && needsCatchUp && clearedOnDisconnect,
                    "SettingsPacket is gated on join-flavor capability ack (sparing older hosts and guests), catches up mid-join changes, and clears on disconnect");
            }
            finally
            {
                Sim.Net.EndSession();
                Sim.Net.RestoreOwnSettings();
                settingsProp.SetValue(null, prevSettings);
                Notice.WarnObserver = prevWarn;
                Notice.ShowObserver = prevShow;
            }
        }

        private static void CheckPowerNotices()
        {
            var settingsProp = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var prevSettings = settingsProp.GetValue(null);
            var prevShow = Notice.ShowObserver;
            var shown = new List<string>();
            Notice.ShowObserver = shown.Add;
            try
            {
                Check(new Settings().ShowPowerNotices, "the power cut notices are on by default");
                var settings = new Settings { ShowValveText = false, ShowPowerNotices = true };
                settingsProp.SetValue(null, settings);
                Notice.ShowPower("power");
                Notice.Show("handle");
                var handleOffPowerOn = shown.SequenceEqual(new[] { "power" });
                shown.Clear();
                settings.ShowValveText = true;
                settings.ShowPowerNotices = false;
                Notice.ShowPower("power");
                Notice.Show("handle");
                var handleOnPowerOff = shown.SequenceEqual(new[] { "handle" });
                Check(handleOffPowerOn && handleOnPowerOff,
                    "the power cut notices show by their own setting, and the handle text setting no longer hides them");
                var calls = AccessTools.GetDeclaredMethods(typeof(Sim.TractionCuts))
                    .SelectMany(m => { try { return PatchProcessor.GetOriginalInstructions(m); } catch (Exception) { return new List<CodeInstruction>(); } })
                    .Where(i => i.operand is MethodInfo mi && mi.DeclaringType == typeof(Notice))
                    .Select(i => ((MethodInfo)i.operand).Name).ToList();
                Check(calls.Count >= 2 && calls.All(n => n == nameof(Notice.ShowPower)),
                    $"the traction cut's notices go through Notice.ShowPower ({string.Join(", ", calls)})");
            }
            finally
            {
                settingsProp.SetValue(null, prevSettings);
                Notice.ShowObserver = prevShow;
            }
        }

        private static void CheckMultiplayerSyncFixes(
            Assembly mpAsm,
            Type linkType,
            Type joinType,
            Func<ushort, Sim.NetActionKind, byte, byte, byte, uint, object> makeAction,
            Sim.Net.ModelSettings model)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var mirrorPacketType = mpAsm.GetType("RealisticBrakes.Sim.BrakeMirrorPacket", true);
            var mirrorEntryType = mpAsm.GetType("RealisticBrakes.Sim.BrakeMirrorEntry", true);
            var guidA = new Guid("10203040-5060-4708-890a-0b0c0d0e0f10");
            var guidB = new Guid("a0b0c0d0-e0f0-4123-8456-789abcdef012");

            // 1) BrakeMirrorPacket round-trip, truncation rejection, capability gating, and out-of-order / wrong-GUID guard.
            var state = new Core.CarBrakeMirror(
                pipePa: (float)Core.Air.FromAbsoluteBar(4.4),
                cylinderPa: (float)Core.Air.FromAbsoluteBar(2.6),
                auxPa: (float)Core.Air.FromAbsoluteBar(4.9),
                controlPa: (float)Core.Air.FromAbsoluteBar(5.0),
                equalizingPa: (float)Core.Air.FromAbsoluteBar(4.3),
                mainResPa: (float)Core.Air.FromAbsoluteBar(8.4),
                steamBrakePa: 0f,
                pipeFlow: 14.5f,
                exhaustFlow: 7.2f,
                ejectorSupply: 0.8f,
                steamFlow: 0.21f,
                frontVentFlow: 96,
                rearVentFlow: 0,
                Core.CarBrakeMirrorFlags.HasEqualizing | Core.CarBrakeMirrorFlags.HasMainRes);
            var pktIn = Activator.CreateInstance(mirrorPacketType);
            mirrorPacketType.GetField("Sequence").SetValue(pktIn, (uint)42);
            var entryBox = Activator.CreateInstance(mirrorEntryType);
            mirrorEntryType.GetField("NetId").SetValue(entryBox, (ushort)77);
            mirrorEntryType.GetField("CarGuid").SetValue(entryBox, guidA);
            mirrorEntryType.GetField("State").SetValue(entryBox, state);
            ((System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(pktIn)).Add(entryBox);
            var pktOut = RoundTripPacket(mirrorPacketType, pktIn, out var mirrorAtEnd);
            var outEntries = (System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(pktOut);
            var outState = (Core.CarBrakeMirror)mirrorEntryType.GetField("State").GetValue(outEntries[0]);

            // Truncated mirror packet must set Valid = false.
            byte[] mirrorBytes;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                mirrorPacketType.GetMethod("Serialize").Invoke(pktIn, new object[] { bw });
                bw.Flush();
                mirrorBytes = ms.ToArray();
            }
            var truncPkt = Activator.CreateInstance(mirrorPacketType);
            using (var ms = new MemoryStream(mirrorBytes, 0, mirrorBytes.Length - 1))
            using (var br = new BinaryReader(ms))
                mirrorPacketType.GetMethod("Deserialize").Invoke(truncPkt, new object[] { br });
            var truncInvalid = !(bool)mirrorPacketType.GetField("Valid").GetValue(truncPkt);

            Check(mirrorAtEnd && (bool)mirrorPacketType.GetField("Valid").GetValue(pktOut)
                  && (uint)mirrorPacketType.GetField("Sequence").GetValue(pktOut) == 42
                  && outEntries.Count == 1
                  && (Guid)mirrorEntryType.GetField("CarGuid").GetValue(outEntries[0]) == guidA
                  && Math.Abs(outState.PipePa - state.PipePa) < 1f
                  && Math.Abs(outState.ExhaustFlow - state.ExhaustFlow) < 0.01f
                  && truncInvalid,
                "BrakeMirrorPacket round-trips full per-car brake/flow/ejector state and rejects truncated frames");

            // 1b) Full MaxEntries heartbeat fits safely below LiteNetLib's 1,024-byte initial MTU including Multiplayer's transport wrapper.
            var maxMirrorEntries = (int)mirrorPacketType.GetField("MaxEntries").GetValue(null);
            var maxWireBytes = (int)mirrorPacketType.GetField("MaxUncompressedWireBytes").GetValue(null);
            var fullHeartbeat = Activator.CreateInstance(mirrorPacketType);
            mirrorPacketType.GetField("Sequence").SetValue(fullHeartbeat, (uint)9001);
            var withValves = mirrorPacketType.GetField("WithValves");
            withValves.SetValue(fullHeartbeat, true);
            var hbEntries = (System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(fullHeartbeat);
            for (var i = 0; i < maxMirrorEntries; i++)
            {
                var eb = Activator.CreateInstance(mirrorEntryType);
                mirrorEntryType.GetField("NetId").SetValue(eb, (ushort)(100 + i));
                mirrorEntryType.GetField("CarGuid").SetValue(eb, Guid.NewGuid());
                mirrorEntryType.GetField("State").SetValue(eb, new Core.CarBrakeMirror(
                    (float)Core.Air.FromAbsoluteBar(4.0 + i * 0.05),
                    (float)Core.Air.FromAbsoluteBar(2.0 + i * 0.03),
                    (float)Core.Air.FromAbsoluteBar(4.8),
                    (float)Core.Air.FromAbsoluteBar(4.9),
                    (float)Core.Air.FromAbsoluteBar(4.1),
                    (float)Core.Air.FromAbsoluteBar(8.3),
                    0f, 12.1f + i, 5.3f + i, 0.7f, 0.18f, (byte)(i * 10), (byte)(i * 5),
                    Core.CarBrakeMirrorFlags.None,
                    new Core.ValveMirror(Core.ValveMirrorFlags.American | Core.ValveMirrorFlags.Applied,
                        5e5f, 6e5f, 6e5f)));
                hbEntries.Add(eb);
            }
            byte[] hbRaw;
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                mirrorPacketType.GetMethod("Serialize").Invoke(fullHeartbeat, new object[] { bw });
                bw.Flush();
                hbRaw = ms.ToArray();
            }
            var dvDir = Environment.GetEnvironmentVariable("DV_INSTALL_DIR");
            if (string.IsNullOrEmpty(dvDir))
                dvDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "Steam", "steamapps", "common", "Derail Valley");
            var mpDir = Path.Combine(dvDir, "Mods", "Multiplayer");
            var mpCoreDll = Path.Combine(mpDir, "Multiplayer.dll");
            var liteNetDll = Path.Combine(mpDir, "LiteNetLib.dll");
            var truncated = DeserializePacket(mirrorPacketType, hbRaw.Take(hbRaw.Length - 1).ToArray());
            Check(!(bool)mirrorPacketType.GetField("Valid").GetValue(truncated), "reject a truncated American valve entry");
            var wrappedOk = hbRaw.Length == maxWireBytes && hbRaw.Length < 900;
            if (File.Exists(mpCoreDll) && File.Exists(liteNetDll))
            {
                var liteAsm = Assembly.LoadFrom(liteNetDll);
                var mpCoreAsm = Assembly.LoadFrom(mpCoreDll);
                var wrapperGen = mpCoreAsm.GetType("Multiplayer.API.ExternalSerializablePacketWrapper`1", true);
                var wrapperType = wrapperGen.MakeGenericType(mirrorPacketType);
                var wrapperIn = Activator.CreateInstance(wrapperType);
                wrapperType.GetProperty("Packet").SetValue(wrapperIn, fullHeartbeat);
                var writerType = liteAsm.GetType("LiteNetLib.Utils.NetDataWriter", true);
                var readerType = liteAsm.GetType("LiteNetLib.Utils.NetDataReader", true);
                var netWriter = Activator.CreateInstance(writerType);
                wrapperType.GetMethod("Serialize").Invoke(wrapperIn, new[] { netWriter });
                var wrappedLen = (int)writerType.GetProperty("Length").GetValue(netWriter);
                var wrappedData = (byte[])writerType.GetMethod("CopyData").Invoke(netWriter, null);
                var netReader = Activator.CreateInstance(readerType, new object[] { wrappedData });
                var wrapperOut = Activator.CreateInstance(wrapperType);
                wrapperType.GetMethod("Deserialize").Invoke(wrapperOut, new[] { netReader });
                var unpacked = wrapperType.GetProperty("Packet").GetValue(wrapperOut);
                var unpackedEntries = (System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(unpacked);
                // Allow 64+ bytes of LiteNetLib + NetPacketProcessor framing headroom below the 1,024-byte initial MTU.
                wrappedOk = wrappedOk
                    && wrappedLen < 960
                    && (bool)mirrorPacketType.GetField("Valid").GetValue(unpacked)
                    && unpackedEntries.Count == maxMirrorEntries;
            }
            Check(wrappedOk,
                $"full {maxMirrorEntries}-car BrakeMirrorPacket heartbeat ({hbRaw.Length} B raw) fits safely under 1,024-byte UDP initial MTU through Multiplayer wrapper");

            var link = (Sim.INetLink)Activator.CreateInstance(linkType);
            var settingsProp = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var prevSettings = settingsProp.GetValue(null);
            var prevLink = Sim.Net.Link;
            var prevWarn = Notice.WarnObserver;
            var prevShow = Notice.ShowObserver;
            var prevMirrorClock = Sim.BrakeSets.MirrorClock;
            Notice.WarnObserver = _ => { };
            Notice.ShowObserver = _ => { };
            try
            {
                settingsProp.SetValue(null, new Settings { Enabled = true, Equipment = Equipment.European });
                Core.CarBrakeMirror SendSample(Core.CarBrakeMirror sample, bool extended)
                {
                    var packet = Activator.CreateInstance(mirrorPacketType);
                    withValves.SetValue(packet, extended);
                    var entry = Activator.CreateInstance(mirrorEntryType);
                    mirrorEntryType.GetField("CarGuid").SetValue(entry, guidA);
                    mirrorEntryType.GetField("State").SetValue(entry, sample);
                    var entries = (System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(packet);
                    for (var i = 0; i < (extended ? 1 : 12); i++)
                        entries.Add(entry);
                    var received = RoundTripPacket(mirrorPacketType, packet, out var end);
                    var result = (System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(received);
                    if (!end || !(bool)mirrorPacketType.GetField("Valid").GetValue(received) || result.Count != entries.Count)
                        throw new InvalidDataException("mirror sample did not survive serialization");
                    return (Core.CarBrakeMirror)mirrorEntryType.GetField("State").GetValue(result[0]);
                }
                CheckMirrorContinuity(sample => SendSample(sample, true));
                var older = TestAir(new Core.CarBrake(15, null, new Core.AarControlValve()));
                older.Brake.ChargeTo(Core.Air.FromGaugeBar(5));
                var olderSample = SendSample(older.CaptureHostMirror(), false);
                older.Brake.ControlValve.QuickActionChamber.Pressure = Core.Air.FromGaugeBar(6);
                older.ApplyHostMirror(olderSample);
                older.Brake.Step(0.002);
                Check(olderSample.Valve.Flags == Core.ValveMirrorFlags.None && !older.Brake.ControlValve.Emergency
                    && mirrorBytes.Length == 6 + 65, "old 12-car batches read and legacy hosts restart the detector at pipe pressure");

                var vacuumHost = TestAir(new Core.CarBrake(15, Core.PipeGeometry.VacuumTrainPipe(), new Core.VacuumCylinder()));
                vacuumHost.Brake.ChargeTo(Core.Vacuum.FromInches(21));
                var vacuumGuest = TestAir(new Core.CarBrake(15, Core.PipeGeometry.VacuumTrainPipe(), new Core.VacuumCylinder()));
                vacuumGuest.ApplyHostMirror(SendSample(vacuumHost.CaptureHostMirror(), false));
                Check(Core.Vacuum.ReadInches(vacuumGuest.Brake, "BrakeCylinder") < 0.001,
                    "a legacy vacuum mirror estimates the underside from the pipe on a released car");

                var ackWithCaps = linkType.GetMethod("TryRecordSettingsAckWithCaps", priv);
                var shouldMirror = linkType.GetMethod("ShouldSendMirrorTo", priv);
                var forgetGuest = linkType.GetMethod("ForgetGuest", priv);
                var capMirror = (byte)linkType.GetField("SyncCapMirror", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null);
                var shouldExtend = linkType.GetMethod("SendValveStateTo", priv);
                var localCaps = (byte)linkType.GetField("LocalSyncCaps", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                var legacyAck = new object[] { (byte)2, (byte)0, (uint)0 };
                ackWithCaps.Invoke(link, legacyAck);
                var modernAck = new object[] { (byte)3, capMirror, (uint)0 };
                ackWithCaps.Invoke(link, modernAck);
                ackWithCaps.Invoke(link, new object[] { (byte)4, localCaps, (uint)0 });
                var extendedOnly = !(bool)shouldExtend.Invoke(link, new object[] { (byte)3 })
                    && (bool)shouldExtend.Invoke(link, new object[] { (byte)4 });
                forgetGuest.Invoke(link, new object[] { (byte)4 });
                Check(extendedOnly && !(bool)shouldExtend.Invoke(link, new object[] { (byte)4 }),
                    "only guests that acknowledge valve state get the extended mirror, until disconnect");
                var mirrorGated = !(bool)shouldMirror.Invoke(link, new object[] { (byte)2, false })
                    && (bool)shouldMirror.Invoke(link, new object[] { (byte)3, false })
                    && !(bool)shouldMirror.Invoke(link, new object[] { (byte)3, true });
                forgetGuest.Invoke(link, new object[] { (byte)3 });
                mirrorGated &= !(bool)shouldMirror.Invoke(link, new object[] { (byte)3, false });
                Check(mirrorGated, "BrakeMirrorPacket delivery is gated on SyncCapMirror capability ack and clears on guest disconnect");

                // 2) Late-spawning car retains newest live & join-snapshot brake configuration, waits until brakeSystem != null,
                // never lets a queued older setting overwrite a newer live setting, and isolates despawned/reused NetIds even
                // after Multiplayer removes its reverse lookup.
                TrainCar MakeFakeCar(string carGuid, bool withBrakeSystem = true)
                {
                    var car = (TrainCar)FormatterServices.GetUninitializedObject(typeof(TrainCar));
                    AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(car, new IntPtr(1));
                    if (withBrakeSystem)
                    {
                        var bs = (DV.Simulation.Brake.BrakeSystem)FormatterServices.GetUninitializedObject(typeof(DV.Simulation.Brake.BrakeSystem));
                        AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(bs, new IntPtr(1));
                        car.brakeSystem = bs;
                    }
                    var logicType = AccessTools.Field(typeof(TrainCar), "logicCar").FieldType;
                    var logic = FormatterServices.GetUninitializedObject(logicType);
                    AccessTools.Field(logicType, "carGuid").SetValue(logic, carGuid);
                    AccessTools.Field(typeof(TrainCar), "logicCar").SetValue(car, logic);
                    return car;
                }

                // Strict GuidOf rejects empty, malformed, and Guid.Empty strings.
                var guidOf = linkType.GetMethod("GuidOf", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var guidValid = (Guid?)guidOf.Invoke(null, new object[] { MakeFakeCar(guidA.ToString()) }) == guidA;
                var guidRejectsBad = (Guid?)guidOf.Invoke(null, new object[] { MakeFakeCar("not-a-guid") }) == null
                    && (Guid?)guidOf.Invoke(null, new object[] { MakeFakeCar(Guid.Empty.ToString()) }) == null
                    && (Guid?)guidOf.Invoke(null, new object[] { MakeFakeCar("") }) == null;
                Check(guidValid && guidRejectsBad, "MultiplayerLink.GuidOf rejects malformed and Guid.Empty car identities");

                var carsById = new Dictionary<ushort, TrainCar>();
                var idsByCar = new Dictionary<TrainCar, ushort>();
                linkType.GetProperty("ResolveCar", priv).SetValue(link, new Func<ushort, (bool, TrainCar)>(id =>
                    carsById.TryGetValue(id, out var found) ? (true, found) : (false, null)));
                linkType.GetProperty("ResolveNetId", priv).SetValue(link, new Func<TrainCar, (bool, ushort)>(c =>
                    c != null && idsByCar.TryGetValue(c, out var id) ? (true, id) : (false, (ushort)0)));

                linkType.GetMethod("BeginClientWait", priv).Invoke(link, null);
                var joinPkt = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(joinPkt, "");
                joinType.GetField("Flavor").SetValue(joinPkt, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(joinPkt, model);
                joinType.GetField("Sequence").SetValue(joinPkt, (uint)10);
                ((System.Collections.IList)joinType.GetField("States").GetValue(joinPkt))
                    .Add(makeAction(55, Sim.NetActionKind.CabooseValve, 0, 1, 0, 0));
                ((System.Collections.IList)joinType.GetField("Cars").GetValue(joinPkt)).Add((ushort)55);
                linkType.GetMethod("OnJoin", priv).Invoke(link, new[] { joinPkt });

                // Car 55 resolves initially WITHOUT brakeSystem: FlushPendingStates / OnCarReady MUST retain queued state!
                var onClientAction = linkType.GetMethod("OnClientAction", priv);
                var flushPending = linkType.GetMethod("FlushPendingStates", priv);
                var pollClock = 0.0;
                var attempts = 0;
                linkType.GetProperty("Clock", priv).SetValue(link, new Func<double>(() => pollClock));
                linkType.GetProperty("ResolveCar", priv).SetValue(link, new Func<ushort, (bool, TrainCar)>(id =>
                {
                    if (id == 55)
                        attempts++;
                    return carsById.TryGetValue(id, out var found) ? (true, found) : (false, null);
                }));
                onClientAction.Invoke(link, new[] { makeAction(55, Sim.NetActionKind.CabooseValve, 0, 1, 0, 11) });
                attempts = 0;
                link.Tick();
                link.Tick();
                pollClock = 31;
                link.Tick();
                Check(attempts == 1, "Late car polling is throttled and stops after thirty seconds");

                var lateCarNoBs = MakeFakeCar(guidA.ToString(), withBrakeSystem: false);
                carsById[55] = lateCarNoBs;
                idsByCar[lateCarNoBs] = 55;
                link.OnCarReady(lateCarNoBs);
                flushPending.Invoke(link, null);
                var retainedWithoutBrakeSystem = Controls.CabooseValve.NotchOf(lateCarNoBs) == 0;

                // Attach brakeSystem, then live seq 12 (notch 2) applies BEFORE pending flush: flush MUST NOT overwrite 2 back to 1!
                var lateBs = (DV.Simulation.Brake.BrakeSystem)FormatterServices.GetUninitializedObject(typeof(DV.Simulation.Brake.BrakeSystem));
                AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(lateBs, new IntPtr(1));
                lateCarNoBs.brakeSystem = lateBs;
                onClientAction.Invoke(link, new[] { makeAction(55, Sim.NetActionKind.CabooseValve, 0, 2, 0, 12) });
                var liveAppliedBeforeFlush = Controls.CabooseValve.NotchOf(lateCarNoBs) == 2;
                flushPending.Invoke(link, null);
                link.OnCarReady(lateCarNoBs);
                var queuedDidNotOverwriteLive = Controls.CabooseValve.NotchOf(lateCarNoBs) == 2;

                // Despawn car 56 AFTER Multiplayer has already removed its reverse lookup, then receive BOTH an older (seq 13)
                // AND an unseen newer in-flight (seq 15) action for the OLD car's CarGuid: replacement car 56 (GuidA) MUST NOT
                // inherit either, while a new action carrying GuidA applies cleanly, and a late GuidB packet while live is rejected.
                var actionType = mpAsm.GetType("RealisticBrakes.Sim.ActionPacket", true);
                var actionGuidField = actionType.GetField("CarGuid");
                object MakeActionWithGuid(ushort netId, Sim.NetActionKind kind, byte sub, byte val, byte player, uint seq, Guid carGuid)
                {
                    var p = makeAction(netId, kind, sub, val, player, seq);
                    actionGuidField.SetValue(p, carGuid);
                    return p;
                }
                var actionWithGuidOut = RoundTripPacket(actionType, MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 2, 0, 15, guidB), out var actionGuidAtEnd);
                var actionGuidRoundTripped = actionGuidAtEnd && (Guid)actionGuidField.GetValue(actionWithGuidOut) == guidB;

                var car56Old = MakeFakeCar(guidB.ToString());
                carsById[56] = car56Old;
                idsByCar[car56Old] = 56;
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 3, 0, 14, guidB) });
                var oldApplied = Controls.CabooseValve.NotchOf(car56Old) == 3;
                // Simulate Multiplayer removing reverse lookup BEFORE ForgetCar runs.
                carsById.Remove(56);
                idsByCar.Remove(car56Old);
                link.ForgetCar(car56Old);
                // Older action (seq 13 <= floor 14) AND unseen in-flight old-car action (seq 15 > floor 14, CarGuid=guidB) arrive after despawn!
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 2, 0, 13, guidB) });
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 2, 0, 15, guidB) });
                var car56Replacement = MakeFakeCar(guidA.ToString());
                carsById[56] = car56Replacement;
                idsByCar[car56Replacement] = 56;
                link.OnCarReady(car56Replacement);
                var replacementIsolated = Controls.CabooseValve.NotchOf(car56Replacement) == 0;
                // Brand-new action for replacement car (seq 16, CarGuid=guidA) applies cleanly.
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 1, 0, 16, guidA) });
                var replacementAcceptsNew = Controls.CabooseValve.NotchOf(car56Replacement) == 1;
                // Late in-flight old-car action (seq 17, CarGuid=guidB) while replacement car is live MUST be rejected!
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(56, Sim.NetActionKind.CabooseValve, 0, 3, 0, 17, guidB) });
                var liveReplacementRejectsOldGuid = Controls.CabooseValve.NotchOf(car56Replacement) == 1;

                // Replaying a replacement car's queued action restores its fromHost watermark so an older delayed action
                // for the same replacement GUID (seq 19 after replayed seq 20) cannot overwrite it!
                var car59Old = MakeFakeCar(guidB.ToString());
                carsById[59] = car59Old;
                idsByCar[car59Old] = 59;
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(59, Sim.NetActionKind.CabooseValve, 0, 1, 0, 18, guidB) });
                carsById.Remove(59);
                idsByCar.Remove(car59Old);
                link.ForgetCar(car59Old);
                // Queue seq 20 for replacement car (guidA) while unresolved, register car, then deliver delayed seq 19 (guidA).
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(59, Sim.NetActionKind.CabooseValve, 0, 3, 0, 20, guidA) });
                var car59Replacement = MakeFakeCar(guidA.ToString());
                carsById[59] = car59Replacement;
                idsByCar[car59Replacement] = 59;
                link.OnCarReady(car59Replacement);
                var replacementReplayed20 = Controls.CabooseValve.NotchOf(car59Replacement) == 3;
                onClientAction.Invoke(link, new[] { MakeActionWithGuid(59, Sim.NetActionKind.CabooseValve, 0, 1, 0, 19, guidA) });
                var replayWatermarkBlocked19 = Controls.CabooseValve.NotchOf(car59Replacement) == 3;
                Controls.CabooseValve.Forget(car59Old);
                Controls.CabooseValve.Forget(car59Replacement);

                // Host-side guest action & bail relay reject mismatched nonempty CarGuid without modifying replacement car or advancing sender ordering.
                var tryHandleAction = linkType.GetMethod("TryHandleGuestAction", priv);
                var hostWrongGuidCar = MakeFakeCar(guidA.ToString());
                carsById[61] = hostWrongGuidCar;
                idsByCar[hostWrongGuidCar] = 61;
                var badHostActionArgs = new object[] { MakeActionWithGuid(61, Sim.NetActionKind.CabooseValve, 0, 2, 2, 10, guidB), (byte)2, null };
                var hostRejectedBadActionGuid = !(bool)tryHandleAction.Invoke(link, badHostActionArgs)
                    && Controls.CabooseValve.NotchOf(hostWrongGuidCar) == 0;
                // Same sequence (10) with matching guidA still succeeds because the rejected packet didn't advance fromGuests.
                var goodHostActionArgs = new object[] { MakeActionWithGuid(61, Sim.NetActionKind.CabooseValve, 0, 2, 2, 10, guidA), (byte)2, null };
                var hostAcceptedGoodActionGuid = (bool)tryHandleAction.Invoke(link, goodHostActionArgs)
                    && Controls.CabooseValve.NotchOf(hostWrongGuidCar) == 2;
                Controls.CabooseValve.Forget(hostWrongGuidCar);

                // A guest's action no hand could make is neither done nor passed on (tracker #476).
                var oddCar = MakeFakeCar(guidA.ToString());
                carsById[62] = oddCar;
                idsByCar[oddCar] = 62;
                bool HostTakes(Sim.NetActionKind kind, byte sub, byte value, uint seq) =>
                    (bool)tryHandleAction.Invoke(link, new object[] { MakeActionWithGuid(62, kind, sub, value, 2, seq, guidA), (byte)2, null });
                Check(!HostTakes(Sim.NetActionKind.Lever, 99, 1, 30) && !HostTakes(Sim.NetActionKind.Lever, (byte)Controls.CarLeverKind.IsolatingCock, 2, 31)
                      && !HostTakes(Sim.NetActionKind.CabooseValve, 0, Controls.CabooseValve.Notches, 32) && !HostTakes(Sim.NetActionKind.HandleZone, 0, 9, 33)
                      && !HostTakes(Sim.NetActionKind.BleedHold, 0, 2, 34) && !HostTakes((Sim.NetActionKind)77, 0, 0, 35)
                      && Controls.CabooseValve.NotchOf(oddCar) == 0
                      && HostTakes(Sim.NetActionKind.Lever, (byte)Controls.CarLeverKind.Retainer, 3, 30)
                      && HostTakes(Sim.NetActionKind.CabooseValve, 0, Controls.CabooseValve.Notches - 1, 32),
                    "the host refuses a guest's unknown lever, notch, valve or action, and still takes the ones a hand can make");
                Controls.CabooseValve.Forget(oddCar);

                // H5: Late join snapshot after timeout clears a queued unresolved BleedHold so flushing afterward cannot resurrect it!
                var lateClearLink = (Sim.INetLink)Activator.CreateInstance(linkType);
                var lateClearCars = new Dictionary<ushort, TrainCar>();
                var lateClearIds = new Dictionary<TrainCar, ushort>();
                linkType.GetProperty("ResolveCar", priv).SetValue(lateClearLink, new Func<ushort, (bool, TrainCar)>(id =>
                    lateClearCars.TryGetValue(id, out var found) ? (true, found) : (false, null)));
                linkType.GetProperty("ResolveNetId", priv).SetValue(lateClearLink, new Func<TrainCar, (bool, ushort)>(c =>
                    c != null && lateClearIds.TryGetValue(c, out var id) ? (true, id) : (false, (ushort)0)));
                linkType.GetMethod("BeginClientWait", priv).Invoke(lateClearLink, null);
                // Simulate join timeout (joined = true, snapshotReceived = false).
                linkType.GetField("joined", priv).SetValue(lateClearLink, true);
                onClientAction.Invoke(lateClearLink, new[] { makeAction(58, Sim.NetActionKind.BleedHold, 0, 1, 2, 9) });
                // Make car 58 available, then deliver a late seq 10 snapshot listing car 58 with NO holders.
                var car58 = MakeFakeCar(guidA.ToString());
                lateClearCars[58] = car58;
                lateClearIds[car58] = 58;
                var lateClearJoin = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(lateClearJoin, "");
                joinType.GetField("Flavor").SetValue(lateClearJoin, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(lateClearJoin, model);
                joinType.GetField("Sequence").SetValue(lateClearJoin, (uint)10);
                ((System.Collections.IList)joinType.GetField("Cars").GetValue(lateClearJoin)).Add((ushort)58);
                linkType.GetMethod("OnJoin", priv).Invoke(lateClearLink, new[] { lateClearJoin });
                // Flushing pending queue afterward MUST NOT resurrect the seq 9 bleed hold!
                flushPending.Invoke(lateClearLink, null);
                lateClearLink.OnCarReady(car58);
                var lateJoinDidNotResurrectHold = !Sim.Net.HoldersOf(car58).Any();

                // Wraparound-safe serial comparison across uint.MaxValue -> 0 -> 1 in Join/Settle.
                linkType.GetMethod("BeginClientWait", priv).Invoke(link, null);
                var wrapJoin = Activator.CreateInstance(joinType);
                joinType.GetField("Version").SetValue(wrapJoin, "");
                joinType.GetField("Flavor").SetValue(wrapJoin, RealisticBrakes.Main.BuildFlavor);
                joinType.GetField("Settings").SetValue(wrapJoin, model);
                joinType.GetField("Sequence").SetValue(wrapJoin, uint.MaxValue);
                linkType.GetMethod("OnJoin", priv).Invoke(link, new[] { wrapJoin });
                var wrapCar = MakeFakeCar(guidA.ToString());
                carsById[57] = wrapCar;
                idsByCar[wrapCar] = 57;
                onClientAction.Invoke(link, new[] { makeAction(57, Sim.NetActionKind.CabooseValve, 0, 2, 0, 0) });
                var wrapAcceptedZero = Controls.CabooseValve.NotchOf(wrapCar) == 2;
                onClientAction.Invoke(link, new[] { makeAction(57, Sim.NetActionKind.CabooseValve, 0, 1, 0, uint.MaxValue) });
                var wrapRejectedPreWrap = Controls.CabooseValve.NotchOf(wrapCar) == 2;

                Controls.CabooseValve.Forget(lateCarNoBs);
                Controls.CabooseValve.Forget(car56Old);
                Controls.CabooseValve.Forget(car56Replacement);
                Controls.CabooseValve.Forget(wrapCar);
                Check(actionGuidRoundTripped && retainedWithoutBrakeSystem && liveAppliedBeforeFlush && queuedDidNotOverwriteLive
                      && oldApplied && replacementIsolated && replacementAcceptsNew && liveReplacementRejectsOldGuid
                      && replacementReplayed20 && replayWatermarkBlocked19 && hostRejectedBadActionGuid && hostAcceptedGoodActionGuid
                      && lateJoinDidNotResurrectHold && wrapAcceptedZero && wrapRejectedPreWrap,
                    "pending car state waits for brakeSystem, never overwrites newer live settings, clears queued holds on late JoinPacket, isolates despawned/reused NetIds on host and guest by CarGuid with replay watermarks, and handles uint sequence wraparound");

                // 3) Guest OnBrakeMirror rejects out-of-order sequences and mismatched GUIDs on reused NetId.
                var onBrakeMirror = linkType.GetMethod("OnBrakeMirror", priv);
                var lateCar = MakeFakeCar(guidA.ToString());
                carsById[55] = lateCar;
                idsByCar[lateCar] = 55;
                var car55Other = MakeFakeCar(guidB.ToString());
                var validMirrorPkt = Activator.CreateInstance(mirrorPacketType);
                mirrorPacketType.GetField("Sequence").SetValue(validMirrorPkt, (uint)20);
                var e1 = Activator.CreateInstance(mirrorEntryType);
                mirrorEntryType.GetField("NetId").SetValue(e1, (ushort)55);
                mirrorEntryType.GetField("CarGuid").SetValue(e1, guidA);
                mirrorEntryType.GetField("State").SetValue(e1, state);
                ((System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(validMirrorPkt)).Add(e1);
                onBrakeMirror.Invoke(link, new[] { validMirrorPkt });

                // Reassign NetId 55 to car55Other (guidB): delayed packet with guidA must be rejected!
                carsById[55] = car55Other;
                idsByCar[car55Other] = 55;
                var delayedWrongGuid = Activator.CreateInstance(mirrorPacketType);
                mirrorPacketType.GetField("Sequence").SetValue(delayedWrongGuid, (uint)21);
                ((System.Collections.IList)mirrorPacketType.GetField("Entries").GetValue(delayedWrongGuid)).Add(e1);
                onBrakeMirror.Invoke(link, new[] { delayedWrongGuid });

                var mirrorsField = AccessTools.Field(typeof(Sim.Net), "hostMirrors");
                var mirrorsTable = mirrorsField.GetValue(null);
                var tryGetValue = mirrorsTable.GetType().GetMethod("TryGetValue");
                var argsA = new object[] { lateCar, null };
                var argsB = new object[] { car55Other, null };
                var appliedA = (bool)tryGetValue.Invoke(mirrorsTable, argsA);
                var rejectedB = !(bool)tryGetValue.Invoke(mirrorsTable, argsB);
                Check(appliedA && rejectedB,
                    "guest OnBrakeMirror applies valid host snapshots and rejects delayed snapshots for a different GUID reusing the same NetId");

                double mirrorNow = 500.0;
                Sim.BrakeSets.MirrorClock = () => mirrorNow;
                var allFreshMethod = AccessTools.Method(typeof(Sim.BrakeSets), "AllFreshHostMirrored");
                var carAirType = typeof(Sim.CarAir);
                var carAirCtor = carAirType.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new[] { typeof(DV.Simulation.Brake.BrakeSystem), typeof(TrainCar), typeof(Core.CarBrake), typeof(int), typeof(Core.BrakeRigging) }, null);
                var isVacuumSetter = AccessTools.PropertySetter(carAirType, nameof(Sim.CarAir.IsVacuum));
                var vPipe = Core.PipeGeometry.VacuumTrainPipe();
                var vSteamBrake = new Core.CarBrake(20, vPipe, vacuumEngine: new Core.VacuumEngine(Core.VacuumEngineSpec.Steam()));
                var vDieselBrake = new Core.CarBrake(20, vPipe, vacuumEngine: new Core.VacuumEngine(Core.VacuumEngineSpec.Diesel()));
                var carSteam = MakeFakeCar(guidA.ToString());
                var carDiesel = MakeFakeCar(guidB.ToString());
                var airSteam = (Sim.CarAir)carAirCtor.Invoke(new object[] { carSteam.brakeSystem, carSteam, vSteamBrake, 0, null });
                var airDiesel = (Sim.CarAir)carAirCtor.Invoke(new object[] { carDiesel.brakeSystem, carDiesel, vDieselBrake, 0, null });
                isVacuumSetter.Invoke(airSteam, new object[] { true });
                isVacuumSetter.Invoke(airDiesel, new object[] { true });
                var steamMirror = new Core.CarBrakeMirror(
                    (float)Core.Vacuum.FromInches(21), (float)Core.Air.FromAbsoluteBar(3.0), (float)Core.Vacuum.FromInches(21),
                    (float)Core.Vacuum.FromInches(21), 0f, (float)Core.Air.FromAbsoluteBar(8.0), (float)(9.0 * Core.Air.Bar),
                    0f, 0f, 0.8f, 0.275f, 0, 0,
                    Core.CarBrakeMirrorFlags.IsVacuum | Core.CarBrakeMirrorFlags.HasMainRes | Core.CarBrakeMirrorFlags.HasSteamBrake
                    | Core.CarBrakeMirrorFlags.EjectorPumpOn | Core.CarBrakeMirrorFlags.EjectorLargeOn | Core.CarBrakeMirrorFlags.VacuumCutIn);
                var touchedField = AccessTools.Field(carAirType, "touched");
                touchedField.SetValue(airSteam, false);
                airSteam.ApplyHostMirror(steamMirror, mirrorNow);
                // H6: Mirror writes mark CarAir touched so the first fallback tick wakes a previously settled local BrakeLine!
                var mirrorWakesFallback = (bool)touchedField.GetValue(airSteam);
                var capturedSteam = airSteam.CaptureHostMirror();
                var capturedCutIn = capturedSteam.VacuumCutIn && Math.Abs(capturedSteam.SteamFlow - 0.275f) < 0.001f;
                // Partial coverage (only 1 of 2 cars mirrored): AllFreshHostMirrored MUST be false!
                var partialRejected = !(bool)allFreshMethod.Invoke(null, new object[] { new[] { airSteam, airDiesel }, mirrorNow });
                var dieselMirror = new Core.CarBrakeMirror(
                    (float)Core.Vacuum.FromInches(15), (float)(Core.Air.Atmosphere + 1.9 * Core.Air.Bar), (float)Core.Vacuum.FromInches(15),
                    (float)Core.Vacuum.FromInches(15), 0f, (float)Core.Air.FromAbsoluteBar(8.0), 0f,
                    0f, 0f, 1.0f, 0f, 0, 0,
                    Core.CarBrakeMirrorFlags.IsVacuum | Core.CarBrakeMirrorFlags.HasMainRes | Core.CarBrakeMirrorFlags.EjectorPumpOn);
                airDiesel.ApplyHostMirror(dieselMirror, mirrorNow);
                // Complete fresh coverage: true!
                var completeAccepted = (bool)allFreshMethod.Invoke(null, new object[] { new[] { airSteam, airDiesel }, mirrorNow });
                var steamFlowGood = vSteamBrake.VacuumEngine.CutIn && Math.Abs(vSteamBrake.VacuumEngine.SteamFlow - 0.275) < 0.001 && !carSteam.brakeSystem.compressorActivationSignal;
                var dieselDerivedGood = !vDieselBrake.VacuumEngine.CutIn && Math.Abs(vDieselBrake.VacuumEngine.BrakeShare - 0.5) < 0.01 && vDieselBrake.VacuumEngine.SteamFlow == 0 && carDiesel.brakeSystem.compressorActivationSignal;
                // Cut out the steam engine in a subsequent mirror: CutIn MUST clear to false!
                var steamCutOut = new Core.CarBrakeMirror(
                    (float)Core.Vacuum.FromInches(21), (float)Core.Air.Atmosphere, (float)Core.Vacuum.FromInches(21),
                    (float)Core.Vacuum.FromInches(21), 0f, (float)Core.Air.FromAbsoluteBar(8.0), 0f,
                    0f, 0f, 0.8f, 0f, 0, 0,
                    Core.CarBrakeMirrorFlags.IsVacuum | Core.CarBrakeMirrorFlags.HasMainRes | Core.CarBrakeMirrorFlags.HasSteamBrake);
                airSteam.ApplyHostMirror(steamCutOut, mirrorNow);
                var cutInCleared = !vSteamBrake.VacuumEngine.CutIn && vSteamBrake.VacuumEngine.SteamFlow == 0 && !airSteam.CaptureHostMirror().VacuumCutIn;
                // Advance clock past MirrorStaleSeconds: AllFreshHostMirrored MUST fall back to false!
                var staleFallsBack = !(bool)allFreshMethod.Invoke(null, new object[] { new[] { airSteam, airDiesel }, mirrorNow + Sim.BrakeSets.MirrorStaleSeconds + 0.1 });
                Check(mirrorWakesFallback && capturedCutIn && partialRejected && completeAccepted && staleFallsBack && steamFlowGood && dieselDerivedGood && cutInCleared,
                    "host mirror requires complete fresh set coverage, wakes local BrakeLine on fallback, and mirrors VacuumEngine CutIn, full SteamFlow, diesel BrakeShare, and compressor signal");

                // 3c) A cut-out European car (tracker item 74) under the host's mirror: the lever text's hold follows the host's
                // cylinder, and once the host's release pull has emptied the car, the guest's own model doesn't brake it again.
                var cutOutValve = new Core.UicDistributor();
                var cutOutBrake = new Core.CarBrake(20, Core.PipeGeometry.Uic(), cutOutValve);
                var cutOutCar = MakeFakeCar(guidA.ToString());
                var cutOutAir = (Sim.CarAir)carAirCtor.Invoke(new object[] { cutOutCar.brakeSystem, cutOutCar, cutOutBrake, 0, null });
                cutOutValve.ChargeTo(Core.Air.FromGaugeBar(5));
                cutOutValve.Isolated = true;
                Core.CarBrakeMirror CutOutMirror(double cylinder, double aux, double control) => new Core.CarBrakeMirror(
                    (float)Core.Air.FromGaugeBar(5), (float)Core.Air.FromGaugeBar(cylinder), (float)Core.Air.FromGaugeBar(aux), (float)Core.Air.FromGaugeBar(control),
                    0f, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, Core.CarBrakeMirrorFlags.None);
                cutOutAir.ApplyHostMirror(CutOutMirror(2.4, 0, 2.4), mirrorNow);
                var holdingShown = cutOutValve.IsolatedHolding && Math.Abs(cutOutValve.ControlReservoir.GaugeBar - 2.4) < 0.01 && cutOutValve.AuxiliaryReservoir.GaugeBar < 0.01;
                cutOutAir.ApplyHostMirror(CutOutMirror(0, 0, 0), mirrorNow);
                var releasedShown = !cutOutValve.IsolatedHolding;
                for (var i = 0; i < 600; i++)
                    cutOutValve.Step(cutOutBrake.PipeSection, 0.02);
                Check(holdingShown && releasedShown && cutOutValve.Cylinder.GaugeBar < 0.01 && !cutOutValve.IsolatedHolding,
                    "a guest's cut-out European car follows the host's cylinder and control chamber, and stays released on fallback after the host's release");

                // 3d) The Hudson and its tender as one set under the host's mirror (tracker items 150 and 151): the guest's engine
                // follows its handles and the host's pressures, its text names them, and a bail sends what was asked.
                var hudson = MakeFakeCar(guidA.ToString());
                var tender = MakeFakeCar(guidB.ToString());
                var hudsonSpec = Core.LocomotiveBrakeSpec.EtSteam();
                hudsonSpec.MainReservoirVolume = 1;
                var hudsonEngine = new Core.LocomotiveBrake(hudsonSpec, new Core.DriverBrakeValve(Core.DriverBrakeValveSpec.H6()));
                var hudsonAir = (Sim.CarAir)carAirCtor.Invoke(new object[] { hudson.brakeSystem, hudson, new Core.CarBrake(20, Core.PipeGeometry.Uic(), locomotive: hudsonEngine), 0, null });
                var tenderAir = (Sim.CarAir)carAirCtor.Invoke(new object[] { tender.brakeSystem, tender, new Core.CarBrake(12, Core.PipeGeometry.Uic(), new Core.AarControlValve()), 0, null });
                hudson.brakeSystem.hasTrainBrake = hudson.brakeSystem.hasIndependentBrake = hudson.brakeSystem.trainBrakeCutout = true;
                var hudsonAirs = new[] { hudsonAir, tenderAir };
                Core.CarBrakeMirror HudsonMirror(double pipe, double cylinder) => new Core.CarBrakeMirror(
                    (float)Core.Air.FromGaugeBar(pipe), (float)Core.Air.FromGaugeBar(cylinder), (float)Core.Air.FromGaugeBar(5), (float)Core.Air.FromGaugeBar(5),
                    (float)Core.Air.FromGaugeBar(pipe), (float)Core.Air.FromAbsoluteBar(8.5), 0f, 0f, 0f, 0f, 0f, 0, 0,
                    Core.CarBrakeMirrorFlags.HasMainRes | Core.CarBrakeMirrorFlags.HasEqualizing);
                var hudsonNotes = new List<string>();
                void RunHudson(double pipe, double cylinder, float train, float independent, int frames = 240)
                {
                    hudson.brakeSystem.trainBrakePosition = train;
                    hudson.brakeSystem.independentBrakePosition = independent;
                    foreach (var a in hudsonAirs)
                        a.ApplyHostMirror(HudsonMirror(pipe, cylinder), mirrorNow);
                    for (var i = 0; i < frames; i++)
                        Sim.BrakeSets.StepMirrored(hudsonAirs, 1f / 60f);
                    hudsonNotes.Add(Core.CabValveText.TrainBrake(hudsonEngine, false) + " | " + Core.CabValveText.Independent(hudsonEngine, true, true));
                }
                RunHudson(5, 0, 0f, 0.25f);
                var hudsonAtRest = hudsonEngine.DriverValve.Position == Core.DriverValvePosition.Running && !hudsonEngine.AutomaticApplied;
                RunHudson(5, 2.5, 0f, 0.5f);
                var hudsonLap = hudsonEngine.IndependentAt == Core.IndependentPosition.Lap && hudsonNotes[1].Contains("lap");
                RunHudson(4, 2.5, 0.75f, 0.25f);
                var hudsonApplied = hudsonEngine.AutomaticApplied && hudsonNotes[2].StartsWith("Train brake: ") && !hudsonNotes[2].StartsWith("Train brake: running")
                    && hudsonNotes[2].Contains("hold the handle in release");
                var hudsonBailed = hudsonEngine.BailOffBy(0.5 * Core.Air.Bar) > 0.4 * Core.Air.Bar;
                RunHudson(4, 2.0, 0.75f, 0.25f, 60);
                var hudsonLetGo = !hudsonEngine.HeldInRelease && Math.Abs(hudsonEngine.Cylinder.GaugeBar - 2.0) < 0.01;
                var sendsAsked = Controls.IndependentBailClick.AmountToSend(true, true, 1000, 0) == 1000
                    && Controls.IndependentBailClick.AmountToSend(true, false, 1000, 0) == 0
                    && Controls.IndependentBailClick.AmountToSend(false, true, 1000, 400) == 400;
                if (!(hudsonAtRest && hudsonLap && hudsonApplied && hudsonBailed && hudsonLetGo && sendsAsked))
                    Console.WriteLine($"  hudson: {hudsonAtRest} {hudsonLap} {hudsonApplied} {hudsonBailed} {hudsonLetGo} {sendsAsked}\n  " + string.Join("\n  ", hudsonNotes));
                Check(hudsonAtRest && hudsonLap && hudsonApplied && hudsonBailed && hudsonLetGo && sendsAsked,
                    "a guest's mirrored Hudson and tender follow the handles and the host's pressures: the handles' text, what's held, and a bail, which sends what was asked");

                // 3e) A tender copying its engine (tracker item 156): the API's cylinder is the stock field it brakes by, and a guest's
                // mirrored frame, whose host capture has no cylinder for it, leaves that field to the game's copy.
                var copy = MakeFakeCar(guidB.ToString());
                var copyAir = (Sim.CarAir)carAirCtor.Invoke(new object[] { copy.brakeSystem, copy, new Core.CarBrake(12, Core.PipeGeometry.Uic()), 0, null });
                copy.brakeSystem.brakeCylinderPressureUnsmoothed = 3.4f;
                copyAir.ApplyHostMirror(HudsonMirror(4, 0), mirrorNow);
                Sim.BrakeSets.StepMirrored(new[] { copyAir }, 1f / 60f);
                var copyReads = Math.Abs(copyAir.GaugeBar(Core.BrakePart.BrakeCylinder) - 2.4f) < 0.001f && copy.brakeSystem.brakeCylinderPressureUnsmoothed == 3.4f;
                copy.brakeSystem.brakeCylinderPressureUnsmoothed = 0.9f;
                Check(copyReads && copyAir.GaugeBar(Core.BrakePart.BrakeCylinder) == 0f
                      && float.IsNaN(copyAir.GaugeBar(Core.BrakePart.AuxiliaryReservoir))
                      && Math.Abs(copyAir.GaugeBar(Core.BrakePart.BrakePipe) - 4f) < 0.01f
                      && Math.Abs(hudsonAir.GaugeBar(Core.BrakePart.BrakeCylinder) - hudsonEngine.Cylinder.GaugeBar) < 0.001,
                    "a tender copying its engine reads its copied cylinder in the API, and a guest's mirror leaves it to the game's copy");

                // 4) Ordered graduated bail: real sender -> host (TryHandleGuestBail) -> observing guest (OnClientAction)
                // relay preserves ApplyAmountOnly without reinstating hold, drops older release after newer press, and releases bail holds on disconnect.
                RealisticBrakes.Main.Settings.Enabled = true;
                const byte gradSub = Controls.IndependentBailClick.GraduatedBail;
                const byte letGoSub = Controls.IndependentBailClick.BailLetGo;
                const byte noHoldSub = Controls.IndependentBailClick.GraduatedBailNoHold;

                var hostRelayLink = (Sim.INetLink)Activator.CreateInstance(linkType);
                var guestObsLink = (Sim.INetLink)Activator.CreateInstance(linkType);
                var bailCar = MakeFakeCar(guidA.ToString());
                var bailMap = new Dictionary<ushort, TrainCar> { [60] = bailCar };
                var bailIdMap = new Dictionary<TrainCar, ushort> { [bailCar] = 60 };
                foreach (var l in new[] { hostRelayLink, guestObsLink })
                {
                    linkType.GetProperty("ResolveCar", priv).SetValue(l, new Func<ushort, (bool, TrainCar)>(id =>
                        bailMap.TryGetValue(id, out var found) ? (true, found) : (false, null)));
                    linkType.GetProperty("ResolveNetId", priv).SetValue(l, new Func<TrainCar, (bool, ushort)>(c =>
                        c != null && bailIdMap.TryGetValue(c, out var id) ? (true, id) : (false, (ushort)0)));
                }
                linkType.GetMethod("BeginClientWait", priv).Invoke(guestObsLink, null);
                linkType.GetField("joined", priv).SetValue(guestObsLink, true);
                var tryHandleBail = linkType.GetMethod("TryHandleGuestBail", priv);
                var actionSubField = mpAsm.GetType("RealisticBrakes.Sim.ActionPacket", true).GetField("Sub");
                var actionSeqField = mpAsm.GetType("RealisticBrakes.Sim.ActionPacket", true).GetField("Sequence");

                // Host bail relay also rejects mismatched nonempty CarGuid without affecting replacement car or advancing hostBailOrder.
                var badBailArgs = new object[] { MakeActionWithGuid(60, Sim.NetActionKind.Bail, gradSub, 5, 2, 99, guidB), (byte)2, null };
                var hostRejectedBadBailGuid = !(bool)tryHandleBail.Invoke(hostRelayLink, badBailArgs)
                    && Sim.Net.ReleaseHands(2).Count == 0;

                // Sender (player 2) sends LetGo(12) arriving before delayed nonzero GraduatedBail(11, val=5).
                var argsLetGo = new object[] { makeAction(60, Sim.NetActionKind.Bail, letGoSub, 0, 2, 12), (byte)2, null };
                var hostRelayedLetGo = (bool)tryHandleBail.Invoke(hostRelayLink, argsLetGo);
                var relayedLetGoPkt = argsLetGo[2];
                var argsDelayed = new object[] { makeAction(60, Sim.NetActionKind.Bail, gradSub, 5, 2, 11), (byte)2, null };
                var hostRelayedDelayed = (bool)tryHandleBail.Invoke(hostRelayLink, argsDelayed);
                var relayedDelayedPkt = argsDelayed[2];
                var hostRewroteToNoHold = hostRelayedLetGo && hostRelayedDelayed
                    && (byte)actionSubField.GetValue(relayedDelayedPkt) == noHoldSub
                    && Core.BrakeMirrorOrder.Newer((uint)actionSeqField.GetValue(relayedDelayedPkt), (uint)actionSeqField.GetValue(relayedLetGoPkt));

                // Observing guest receives relayed LetGo then relayed GraduatedBailNoHold (under NEWER host seq):
                // bailHolders MUST stay empty (no hold reinstated)!
                onClientAction.Invoke(guestObsLink, new[] { relayedLetGoPkt });
                onClientAction.Invoke(guestObsLink, new[] { relayedDelayedPkt });
                var noHoldAfterRelayedAmt = Sim.Net.ReleaseHands(2).Count == 0;

                // New press (seq 15) followed by older LetGo (seq 14) on host: older LetGo MUST be dropped!
                var argsPress = new object[] { makeAction(60, Sim.NetActionKind.Bail, gradSub, 0, 2, 15), (byte)2, null };
                var hostRelayedPress = (bool)tryHandleBail.Invoke(hostRelayLink, argsPress);
                var argsStaleLetGo = new object[] { makeAction(60, Sim.NetActionKind.Bail, letGoSub, 0, 2, 14), (byte)2, null };
                var hostDroppedStaleLetGo = !(bool)tryHandleBail.Invoke(hostRelayLink, argsStaleLetGo);

                // Disconnect cleanup: player 2 still holds bail from seq 15 -> ReleaseHands(2) releases it and emits BailLetGo!
                var releasedOnDisconnect = Sim.Net.ReleaseHands(2);
                var disconnectReleasedBail = releasedOnDisconnect.Any(a =>
                    ReferenceEquals(a.Car, bailCar) && a.Kind == Sim.NetActionKind.Bail && a.Sub == letGoSub);

                var loco = new Core.LocomotiveBrake(Core.LocomotiveBrakeSpec.EtSteam());
                loco.Distributor.AuxiliaryReservoir.Pressure = Core.Air.FromAbsoluteBar(5.0);
                loco.Distributor.ControlReservoir.Pressure = Core.Air.FromAbsoluteBar(5.0);
                var testPipe = new Core.Chamber(0.015, Core.Air.FromAbsoluteBar(3.5));
                loco.Step(testPipe, 5.0);
                loco.BailOffBy(0, Controls.IndependentBailClick.RemoteHold);
                var heldBefore = loco.HeldInRelease;
                loco.EndBail();
                var releasedAfter = !loco.HeldInRelease;
                loco.BailOffBy(5 * Controls.IndependentBailClick.NetUnit, 0.0);
                var amountWithoutHold = !loco.HeldInRelease && loco.BailedOff > 0;

                Check(hostRejectedBadBailGuid && hostRewroteToNoHold && noHoldAfterRelayedAmt && hostRelayedPress && hostDroppedStaleLetGo
                      && disconnectReleasedBail && heldBefore && releasedAfter && amountWithoutHold,
                    "graduated bail relay rejects mismatched CarGuid on host, preserves amount-only across sender->host->guest, drops older release after newer press, and releases bail holds on disconnect");
            }
            finally
            {
                Sim.BrakeSets.MirrorClock = prevMirrorClock;
                Sim.Net.Link = prevLink;
                Sim.Net.EndSession();
                Sim.Net.RestoreOwnSettings();
                settingsProp.SetValue(null, prevSettings);
                Notice.WarnObserver = prevWarn;
                Notice.ShowObserver = prevShow;
            }
        }

        // A stepped independent fitted as the S-6 scrolls one of its notches a step, whatever the lever was made with. The game
        // turns a notched lever by its notch angle times scrollWheelHoverScroll a step (LeverBase.ScrollWheelRotate), the notch
        // angle being its travel over notches - 1 (SteppedJoint). Torun, 2026-11-22: the 8F's independent, 15 notches over 90°
        // at 2 a step, moved the S-6 two notches, "running goes straight to slow apply, skipping lapping".
        private static void CheckIndependentScrollStep()
        {
            foreach (var matrosov in new[] { false, true })
            foreach (var (notches, travel, perStep) in new[] { (15, 90f, 2f), (11, 60f, 0.8f), (4, 60f, 1f), (2, 20f, -15f) })
            {
                var spec = (DV.CabControls.Spec.Lever)FormatterServices.GetUninitializedObject(typeof(DV.CabControls.Spec.Lever));
                spec.notches = notches;
                spec.jointLimitMin = 0f;
                spec.jointLimitMax = travel;
                spec.useLimits = true;
                spec.useSteppedJoint = true;
                spec.steppedValueUpdate = true;
                spec.scrollWheelHoverScroll = perStep;
                Controls.IndependentHandle.Renotch(spec, matrosov);
                var fitted = matrosov ? Core.LocomotiveBrakeSpec.Matrosov254Notches : Controls.IndependentHandle.Notches;
                var notchAngle = (spec.jointLimitMax - spec.jointLimitMin) / (spec.notches - 1);
                var step = notchAngle * spec.scrollWheelHoverScroll;
                Check(spec.notches == fitted && Math.Abs(Math.Abs(step) - notchAngle) < 1e-4f
                        && Math.Sign(spec.scrollWheelHoverScroll) == Math.Sign(perStep)
                        && spec.useInnerLimitSpring && spec.innerLimitMinNotch == 1 && spec.innerLimitMaxNotch == (matrosov ? fitted - 1 : fitted - 2),
                    $"an independent made with {notches} notches at {perStep} a scroll step, fitted as the {(matrosov ? "No. 254" : "S-6")}, scrolls one of its {spec.notches} notches a step ({step:F1}° of {notchAngle:F1}°)");
            }
        }

        // A fitted handle's scroll step is one of its notches, whatever the lever was made with (tracker item 155), both ways,
        // stopping at the ends. The lever's own motion is the in-game check's (tools/ingame-check/checks/detents-20261203).
        private static void CheckDetentSteps()
        {
            foreach (var perStep in new[] { 2f, 0.8f, 1f, -15f })
            {
                var sign = Math.Sign(perStep);
                var ok = Controls.TrainBrakeHandle.OneNotch(perStep) == sign;
                foreach (var layout in new[] { Core.WidenedHandle.ManualLap(4, holding: true), Core.WidenedHandle.ManualLap(4), Core.WidenedHandle.SelfLapping(11, fillingStroke: true), Core.WidenedHandle.SelfLapping(11, fillingStroke: false) })
                    for (var notch = 0; notch < layout.Notches; notch++)
                        foreach (var direction in new[] { 1f, -1f })
                        {
                            var to = Controls.DetentScroll.Target(notch, layout.Notches, perStep, direction);
                            ok &= to == Math.Max(0, Math.Min(layout.Notches - 1, notch + sign * Math.Sign(direction)));
                        }
                Check(ok, $"a train brake handle made at {perStep} a scroll step moves one notch a step, its sign kept");
            }
        }

        // A saved release and a departing remote driver's release follow the same spring as the local cab.
        private static void CheckManualRelease()
        {
            var settings = AccessTools.Property(typeof(RealisticBrakes.Main), nameof(RealisticBrakes.Main.Settings));
            var previous = settings.GetValue(null);
            var car = MakeFakeCar(103);
            var system = (BrakeSystem)FormatterServices.GetUninitializedObject(typeof(BrakeSystem));
            AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(system, new IntPtr(103));
            car.brakeSystem = system;
            try
            {
                foreach (var spring in new[] { false, true })
                foreach (var equipment in new[] { Equipment.American, Equipment.European, Equipment.Russian, Equipment.Vacuum })
                {
                    settings.SetValue(null, new Settings { Equipment = equipment, EveryEngineUsesSetting = true, H6ReleaseSpring = spring });
                    var sprung = spring && equipment == Equipment.American;
                    Controls.TrainBrakeHandle.SetRemoteZone(car, Core.HandleZone.Fill, 3);
                    var released = Controls.TrainBrakeHandle.ReleaseHands(3);
                    Check(Controls.TrainBrakeHandle.Stays(Core.HandleZone.Fill, car) == !sprung
                          && Controls.TrainBrakeHandle.Stays(Core.HandleZone.Holding, car)
                          && Controls.TrainBrakeHandle.Stays(Core.HandleZone.Emergency, car)
                          && released.Contains(car) == sprung
                          && Controls.TrainBrakeHandle.ZoneOf(system) == (sprung ? Core.HandleZone.Travel : Core.HandleZone.Fill),
                        $"{equipment} manual release is {(sprung ? "sprung" : "latched")} on save and disconnect");
                }
            }
            finally
            {
                Controls.TrainBrakeHandle.Forget(system);
                settings.SetValue(null, previous);
            }
        }

        private static object RoundTripPacket(Type packetType, object input, out bool atEnd)
        {
            byte[] bytes;
            using (var ms = new MemoryStream())
            using (var writer = new BinaryWriter(ms))
            {
                packetType.GetMethod("Serialize").Invoke(input, new object[] { writer });
                writer.Flush();
                bytes = ms.ToArray();
            }
            using (var ms = new MemoryStream(bytes))
            using (var reader = new BinaryReader(ms))
            {
                var output = Activator.CreateInstance(packetType);
                packetType.GetMethod("Deserialize").Invoke(output, new object[] { reader });
                atEnd = ms.Position == ms.Length;
                return output;
            }
        }

        private static object DeserializePacket(Type packetType, byte[] bytes)
        {
            using (var ms = new MemoryStream(bytes))
            using (var reader = new BinaryReader(ms))
            {
                var output = Activator.CreateInstance(packetType);
                packetType.GetMethod("Deserialize").Invoke(output, new object[] { reader });
                return output;
            }
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
            if (!ok)
                failures++;
        }

        // Non-engines (e.g. a slug or tender on an MU cable) cannot initiate a consist bail or multiplayer report;
        // a valid, already-released lead engine still bails MU-coupled engines and reports once.
        private static void CheckBailGuard()
        {
            var geometry = RealisticBrakes.Core.PipeGeometry.Uic();

            RealisticBrakes.Core.CarBrake MakeAppliedLoco()
            {
                var brake = new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: new RealisticBrakes.Core.LocomotiveBrake(null, new RealisticBrakes.Core.DriverBrakeValve()));
                brake.ChargeTo(RealisticBrakes.Core.Air.FromGaugeBar(5.0));
                brake.Locomotive.MainReservoir.Pressure = RealisticBrakes.Core.Air.FromGaugeBar(8.0);
                brake.Locomotive.DriverValve.CutIn = false;
                brake.PipeSection.Pressure = RealisticBrakes.Core.Air.FromGaugeBar(4.0);
                for (var i = 0; i < 200; i++)
                    brake.Step(0.05);
                return brake;
            }

            var releasedLead = new RealisticBrakes.Core.CarBrake(20, geometry, locomotive: new RealisticBrakes.Core.LocomotiveBrake(null, new RealisticBrakes.Core.DriverBrakeValve()));
            releasedLead.ChargeTo(RealisticBrakes.Core.Air.FromGaugeBar(5.0));
            var trailingApplied = MakeAppliedLoco();
            var slug = new RealisticBrakes.Core.CarBrake(12, geometry);
            var wagon = new RealisticBrakes.Core.CarBrake(15, geometry, new RealisticBrakes.Core.UicDistributor());

            var slugNode = new BailTestCar(slug);
            var leadNode = new BailTestCar(releasedLead);
            var trailingNode = new BailTestCar(trailingApplied);
            bool TryGet(BailTestCar node, out RealisticBrakes.Core.CarBrake brake, out Action touch)
            {
                brake = node?.Brake;
                touch = node != null ? (Action)(() => node.Touches++) : null;
                return brake != null;
            }

            // 1) Slug MU-coupled to an applied engine: returns 0, never walks MU, preserves trailing application, 0 reports.
            var consistWalks = 0;
            var reports = new List<BailTestCar>();
            var beforeCylinder = trailingApplied.CylinderGauge;
            var slugBailed = Controls.IndependentBailClick.BailFull(
                slugNode,
                notice: false,
                TryGet,
                c => { consistWalks++; return new[] { slugNode, trailingNode }; },
                c => reports.Add(c));
            Check(beforeCylinder > 1.0 * RealisticBrakes.Core.Air.Bar
                  && slugBailed == 0
                  && consistWalks == 0
                  && trailingApplied.Locomotive.BailedOff == 0
                  && trailingApplied.CylinderGauge == beforeCylinder
                  && trailingNode.Touches == 0
                  && reports.Count == 0,
                "BailFull on a slug MU-coupled to an applied engine returns 0, skips MU traversal, preserves the engine's brake, and emits zero reports");

            // 2) Valid, already-released lead engine MU-coupled to an applied trailing engine: returns 0 for lead, bails trailing, emits one report.
            var leadBailed = Controls.IndependentBailClick.BailFull(
                leadNode,
                notice: false,
                TryGet,
                c => { consistWalks++; return new[] { leadNode, trailingNode }; },
                c => reports.Add(c));
            Check(leadBailed == 0
                  && consistWalks == 1
                  && trailingApplied.Locomotive.BailedOff > 1.0 * RealisticBrakes.Core.Air.Bar
                  && trailingNode.Touches == 1
                  && reports.Count == 1
                  && ReferenceEquals(reports[0], leadNode),
                "BailFull on a released lead engine MU-coupled to an applied trailing engine returns 0, bails the trailing engine, and emits one report");

            var spy = new SpyNetLink();
            var previousLink = Sim.Net.Link;
            try
            {
                Sim.Net.Link = spy;
                var bailed = RealisticBrakes.Api.BailOff(null);
                Check(releasedLead.CanBail && !wagon.CanBail && !slug.CanBail
                      && !Controls.IndependentBailClick.CanBailCar(null)
                      && bailed == 0f && spy.Reports == 0,
                    "Api.BailOff(null) returns 0 with zero reports and CarBrake.CanBail excludes wagons and slugs");
                var vPipe = RealisticBrakes.Core.PipeGeometry.VacuumTrainPipe();
                var vDiesel = new RealisticBrakes.Core.CarBrake(20, vPipe, vacuumEngine: new RealisticBrakes.Core.VacuumEngine(RealisticBrakes.Core.VacuumEngineSpec.Diesel()));
                vDiesel.ChargeTo(RealisticBrakes.Core.Vacuum.FromInches(21));
                vDiesel.VacuumEngine.CutIn = false;
                vDiesel.PipeSection.Pressure = RealisticBrakes.Core.Vacuum.FromInches(10);
                for (var i = 0; i < 100; i++)
                    vDiesel.Step(0.05);
                var vSteam = new RealisticBrakes.Core.CarBrake(20, vPipe, vacuumEngine: new RealisticBrakes.Core.VacuumEngine(RealisticBrakes.Core.VacuumEngineSpec.Steam()));
                var vWagon = new RealisticBrakes.Core.CarBrake(15, vPipe, new RealisticBrakes.Core.VacuumCylinder(RealisticBrakes.Core.VacuumCylinderSpec.Bogie()));

                var vSteamNode = new BailTestCar(vSteam);
                var vDieselNode = new BailTestCar(vDiesel);
                var vReports = new List<BailTestCar>();
                var vSteamBailed = Controls.IndependentBailClick.BailFull(
                    vSteamNode, notice: false, TryGet, _ => new[] { vSteamNode, vDieselNode }, c => vReports.Add(c));
                Check(vDiesel.CanBail && !vSteam.CanBail && !vWagon.CanBail
                      && vSteamBailed == 0 && vDiesel.VacuumEngine.BailedOff == 0 && vReports.Count == 0,
                    "vacuum BailFull rejects steam brakes without bailing coupled diesels or reporting");

                var vDieselBailed = Controls.IndependentBailClick.BailFull(
                    vDieselNode, notice: false, TryGet, _ => new[] { vDieselNode }, c => vReports.Add(c));
                Check(vDieselBailed > 0 && vDiesel.VacuumEngine.BailedOff > 0 && vReports.Count == 1,
                    "vacuum BailFull bails a vacuum diesel and reports once");
            }
            finally
            {
                Sim.Net.Link = previousLink;
            }
        }

        private sealed class BailTestCar
        {
            public BailTestCar(RealisticBrakes.Core.CarBrake brake) => Brake = brake;
            public RealisticBrakes.Core.CarBrake Brake { get; }
            public int Touches { get; set; }
        }

        private sealed class SpyNetLink : Sim.INetLink
        {
            public bool IsGuest => false;
            public bool SimulatesHere(TrainCar car) => true;
            public bool MirrorsExpire => true;
            public int Reports { get; private set; }
            public void Report(Sim.NetAction action) => Reports++;
            public void NotifyHostSettingsChanged() { }
            public void Tick() { }
            public void OnCarReady(TrainCar car) { }
            public void ForgetCar(TrainCar car) { }
        }
    }
}
