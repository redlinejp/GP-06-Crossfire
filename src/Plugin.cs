using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: System.Reflection.AssemblyVersion("0.4.8.0")]
namespace GP06
{
    [BepInPlugin(Id, "GP-06 Crossfire", "0.4.8")]
    [BepInProcess("NuclearOption.exe")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        internal const string Id = "local.nuclearoption.gp06";
        // Order the catalog patches only when the optional aircraft is present.
        // Stock mounts need no other plugin, regardless of loader order.
        const string Cricket = "local.nuclearoption.ci22b";
        internal const string Key = "GP06_Crossfire";
        internal const string RearKey = "GP06_Crossfire_Rear";
        const string Donor = "gunpod_25mm_trainer";
        const int Capacity = 220;
        internal const int BarrelCount = 4;
        const float Rpm = 3200f;
        internal const float RoundSeconds = 60f/Rpm;
        internal const float DegreesPerSecond = 360f/(BarrelCount*RoundSeconds);
        // Use a separate 220-round load with the native ammunition's mass and cost.
        const float EmptyMass = 100f;
        static float LoadedMass { get { return EmptyMass + Capacity*source.info.massPerRound; } }
        static ManualLogSource log;
        static Encyclopedia catalog;
        static WeaponMount pod, aft, source;
        static WeaponInfo info, aftInfo;
        static GameObject library;
        static PodArt art;
        static readonly Dictionary<HardpointSet,List<WeaponMount>> changes = new Dictionary<HardpointSet,List<WeaponMount>>();
        static bool active;
        static NetworkManagerNuclearOption session;
        static readonly HashSet<BulletSim> liveShots=new HashSet<BulletSim>();
        static readonly HashSet<Gun> firingGuns=new HashSet<Gun>();
        // The game's BulletSim lives on its own object, outside the mounted
        // gun. Retire only our sims when leaving the offline host. A pending
        // impact must not report a hit after the host has shut down.
        internal static void Observe(BulletSim sim,Gun gun)
        {
            if(liveShots.Add(sim))liveShots.RemoveWhere(s=>!s);
            if(firingGuns.Add(gun))firingGuns.RemoveWhere(g=>!g);
        }
        static void EndFlight()
        {
            currentSight=null;
            foreach(var sim in liveShots)if(sim)sim.enabled=false;
            foreach(var gun in firingGuns)if(gun)gun.enabled=false;
            liveShots.Clear();
            firingGuns.Clear();
        }
        Harmony hooks;

        void Awake()
        {
            log = Logger;
            hooks = new Harmony(Id);
            try {
                hooks.PatchAll(typeof(Plugin).Assembly);
                log.LogInfo("GP-06 ready for offline play.");
            } catch (Exception e) {
                hooks.UnpatchSelf();
                log.LogError(e);
            }
        }
        void OnDestroy()
        {
            Remove();
            if(hooks != null) hooks.UnpatchSelf();
        }
        static bool Local()
        {
            var net = NetworkManagerNuclearOption.i;
            return net && net.Server != null && net.Server.Active && !net.Server.Listening &&
                (GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Encyclopedia);
        }

        [HarmonyPatch(typeof(GameManager), "SetGameState")]
        static class State
        {
            // Remove the appended lookup entry before the optional host mod removes its own.
            [HarmonyBefore(Cricket)]
            static void Prefix(GameState __0)
            {
                if (__0 != GameState.SinglePlayer && __0 != GameState.Encyclopedia) Remove();
            }

            [HarmonyAfter(Cricket)]
            static void Postfix()
            {
                try {
                    if (!Local()) { Remove(); return; }
                    if (active && catalog == Encyclopedia.i) return;
                    Register();
                } catch (Exception ex) {
                    Remove();
                    log.LogError("The GP-06 could not be added. " + ex);
                }
            }
        }

        static bool Host(UnitDefinition def)
        {
            if(!def)return false;
            switch(def.jsonKey){
                case "CI-22B":return def.code=="CI-22B";
                case "COIN":return def.code=="CI-22";
                case "trainer":return def.code=="T/A-30";
                case "VTOLTrainer1":return def.code=="VT-7";
                case "CAS1":return def.code=="A-19";
                case "UtilityHelo1":return def.code=="UH-90";
                case "AttackHelo1":return def.code=="SAH-46";
                case "QuadVTOL1":return def.code=="VL-49";
            }
            return false;
        }

        // Explicit station allow-list from the local fit pass. Never infer that a
        // bay or a matching pylon name on another airframe has the same volume.
        static bool Station(string key,string name)
        {
            switch(key){
                case "CI-22B": case "COIN":
                    return name=="pylon1_L" || name=="pylon1_R" || name=="pylon2_L" || name=="pylon2_R" ||
                        name=="pylon_fuselage_L" || name=="pylon_fuselage_R";
                case "trainer":
                    return name=="hardpoint1L" || name=="hardpoint1R" || name=="hardpoint2L" || name=="hardpoint2R";
                case "VTOLTrainer1":
                    return name=="pylon1L_mountPoint" || name=="pylon1R_mountPoint" ||
                        name=="pylon2L_mountPoint" || name=="pylon2R_mountPoint" ||
                        name=="pylonMount_fuselage_L" || name=="pylonMount_fuselage_R";
                case "CAS1":return name=="pylon1L" || name=="pylon1R" || name=="pylon2L" || name=="pylon2R";
                case "UtilityHelo1":return name=="hardpoint_pylon_L" || name=="hardpoint_pylon_R";
                case "AttackHelo1":return name=="pylon_L" || name=="pylon_R";
                case "QuadVTOL1":return name=="pylonMount_L" || name=="pylonMount_R";
            }
            return false;
        }

        static bool Fits(UnitDefinition def, HardpointSet set)
        {
            if (!Host(def) || set == null || !source || set.weaponOptions==null || set.hardpoints==null ||
                !(set.massLimit == 0f || set.massLimit >= LoadedMass) || set.hardpoints.Count == 0 ||
                set.dimensions.sqrMagnitude>0) return false;
            string compatible=(def.jsonKey=="CI-22B" || def.jsonKey=="COIN") ? "Gunpod12.7mm" :
                (def.jsonKey=="UtilityHelo1" || def.jsonKey=="AttackHelo1" || def.jsonKey=="QuadVTOL1") ? "Gunpod_25mm_flex" : "gunpod_20mm";
            if(!set.weaponOptions.Any(w=>w && w.jsonKey==compatible && w.IsAllowed(true)))return false;
            foreach (var h in set.hardpoints) {
                if (h == null || !h.transform || !Station(def.jsonKey,h.transform.name)) return false;
                Vector3 s=h.transform.lossyScale;
                float expected=def.jsonKey=="trainer" && h.transform.name.StartsWith("hardpoint2")?.90f:1f;
                if((s-new Vector3(1,1,expected)).sqrMagnitude>.0001f) return false;
            }
            return true;
        }
        static void Register()
        {
            Remove();
            catalog = Encyclopedia.i;
            if (!catalog || catalog.IndexLookup == null || catalog.weaponMounts == null ||
                !Encyclopedia.WeaponLookup.TryGetValue(Donor, out source) || !source ||
                !source.IsAllowed(true) || !source.info || !source.info.gun || source.turret ||
                !source.prefab || source.ammo != 960 || source.info.name!="Gun25mm_Rotary" ||
                !Mathf.Approximately(LoadedMass,188f))
                throw new InvalidOperationException("Incompatible game catalog.");
            if (Encyclopedia.WeaponLookup.ContainsKey(Key) || Encyclopedia.WeaponLookup.ContainsKey(RearKey) ||
                catalog.weaponMounts.Any(w => w && (w.jsonKey==Key || w.jsonKey==RearKey)))
                throw new InvalidOperationException("The weapon key is already registered.");
            foreach (var def in catalog.aircraft) {
                if (!Host(def) || !Canonical(def) || !def.IsAllowed(true) || registered.Contains(def)) continue;
                var ac = def.unitPrefab.GetComponent<Aircraft>();
                if (!ac || ac.definition!=def || !ac.weaponManager || ac.weaponManager.hardpointSets==null) continue;
                registered.Add(def);
                foreach (var set in ac.weaponManager.hardpointSets)
                    if (Fits(def,set) && !changes.ContainsKey(set)) changes.Add(set,set.weaponOptions);
            }
            if (changes.Count == 0) {
                log.LogInfo("No validated offline stations available. GP-06 inactive.");
                return;
            }
            library = new GameObject("GP-06 templates");
            library.SetActive(false);
            Object.DontDestroyOnLoad(library);
            pod = Object.Instantiate(source);
            info = Object.Instantiate(source.info);
            pod.jsonKey = pod.name = Key;
            pod.info = info;
            pod.mountName = "GP-06 Crossfire (Forward, 25 mm, " + Capacity + " rounds)";
            pod.colorable = false;
            pod.dontAutomaticallyAddToEncyclopedia = true;
            info.name = Key+"_gun";
            info.shortName = "GP-06";
            info.weaponName = "GP-06 Crossfire";
            info.description = pod.description = "Four-barrel 25 mm rotary cannon with " + Capacity + " dual-purpose explosive rounds. Select GP-06 for manual fire at your first designation or straight ahead. For automatic fire, select another weapon and set Turret Auto to Engage at Will. Each pod needs a clear shot within 1,800 m.";
            pod.ammo = Capacity;
            pod.emptyMass = EmptyMass;
            pod.mass = LoadedMass;
            pod.RCS = pod.emptyRCS = .01f;
            var body = Object.Instantiate(source.prefab,library.transform,false);
            body.name = Key;
            pod.prefab = body;
            var gun = body.GetComponentsInChildren<Gun>(true).Single();
            if(!PodRig.ReadProfile())log.LogWarning("Cricket turret settings unavailable. Using default game solver.");
            var stockRotor = (Transform)PodRig.Spin.GetValue(gun);
            if (!stockRotor || stockRotor.parent!=gun.transform ||
                (float)AccessTools.Field(typeof(Gun),"fireRate").GetValue(gun)!=Rpm ||
                (float)AccessTools.Field(typeof(Gun),"spinRate").GetValue(gun)<=0 ||
                gun.GetComponents<AudioSource>().Length!=2 ||
                !new[]{"fireStart","fireSustained","fireEnd"}.All(k=>(AudioClip)AccessTools.Field(typeof(Gun),k).GetValue(gun)))
                throw new InvalidOperationException("Incompatible rotary cannon profile.");
            // Unity rotates Gun.spinTransform in degrees/second. Match one
            // quarter-turn per event while retaining the game's spin-down.
            AccessTools.Field(typeof(Gun),"spinRate").SetValue(gun, DegreesPerSecond);
            // Strip only the private copy of the trainer's internal mount.
            // Keep the game's Gun, both audio sources and native effects.
            stockRotor.gameObject.SetActive(false);
            stockRotor.GetComponent<MeshFilter>().sharedMesh=null;
            stockRotor.GetComponent<MeshRenderer>().enabled=false;
            gun.GetComponent<CapsuleCollider>().enabled=false;
            // Self-contained pod. Leave both native casing hooks empty on this clone only.
            AccessTools.Field(typeof(Gun),"ejectionPrefab").SetValue(gun,null);
            AccessTools.Field(typeof(Gun),"ejectionTransform").SetValue(gun,null);
            gun.info = info;
            AccessTools.Field(typeof(Gun),"magazineCapacity").SetValue(gun,pod.ammo);
            var tip = ((Transform[])AccessTools.Field(typeof(Gun),"muzzles").GetValue(gun)).Single();
            gun.GetComponent<MeshRenderer>().enabled = false;
            gun.GetComponent<MeshFilter>().sharedMesh = null;
            art = new PodArt();
            art.Build(body.AddComponent<PodRig>(),gun,tip);
            var flashes=(ParticleSystem[])AccessTools.Field(typeof(Gun),"muzzleParticles").GetValue(gun);
            var plume=flashes.Single(p=>p && p.transform.parent==tip &&
                p.main.simulationSpace==ParticleSystemSimulationSpace.Local);
            art.FocusFlash(plume);
            // Clone once after the rig and effects are complete. Unity rebinds the
            // serialized components to the matching child of the private copy.
            aft=Object.Instantiate(pod);
            aftInfo=Object.Instantiate(info);
            aft.name=aft.jsonKey=RearKey;
            aftInfo.name=RearKey+"_gun";
            aftInfo.weaponName="GP-06 Crossfire (Rear)";
            aftInfo.shortName="GP-06 R";
            aft.mountName="GP-06 Crossfire (Rear, 25 mm, 220 rounds)";
            aft.info=aftInfo;
            aftInfo.description=aft.description="Rear-facing four-barrel 25 mm rotary pod with 220 rounds. Select GP-06 R for manual fire at your first designation or straight aft. For automatic fire, select another weapon and set Turret Auto to Engage at Will. Each pod needs a clear shot behind you within 1,800 m.";
            aft.prefab=Object.Instantiate(body,library.transform,false);
            aft.prefab.name=RearKey;
            var reversed=aft.prefab.GetComponent<PodRig>();
            if (!reversed || reversed.barrel==gun || !reversed.mount || reversed.mount.parent!=aft.prefab.transform ||
                !reversed.exit || !reversed.exit.IsChildOf(reversed.head))
                throw new InvalidOperationException("Rear GP-06 template binding failed.");
            reversed.barrel.info=aftInfo;
            reversed.mount.localPosition=PodArt.Seat(true);
            reversed.mount.localRotation=PodArt.Orientation(true);
            foreach(var entry in changes) {
                var options=new List<WeaponMount>(entry.Value){pod};
                if(ReverseStation(entry.Key))options.Add(aft);
                entry.Key.weaponOptions=options;
            }
            AddDefinition(pod);
            AddDefinition(aft);
            active=true;
            session=NetworkManagerNuclearOption.i;
            session.Server.Stopped.AddListener(EndFlight);
            log.LogInfo("Registered GP-06 on "+changes.Count+" offline hardpoint sets, "+changes.Keys.Count(ReverseStation)+" reversible.");
        }

        static bool ReverseStation(HardpointSet set)
        {
            // The VL-49 rear sponson line falls inside the game clearance
            // margin at the aft walls. Omit the unsafe choice at registration
            // and when resolving a previously saved loadout.
            return set.hardpoints.Count>0 && set.hardpoints.All(h=>h!=null && h.transform &&
                h.transform.name!="pylonMount_L" && h.transform.name!="pylonMount_R");
        }
        static void AddDefinition(WeaponMount m)
        {
            Encyclopedia.WeaponLookup.Add(m.jsonKey,m);
            catalog.weaponMounts.Add(m);
            ((INetworkDefinition)m).LookupIndex=catalog.IndexLookup.Count;
            catalog.IndexLookup.Add(m);
        }
        static void DropDefinition(WeaponMount m)
        {
            if(!m)return;
            WeaponMount found;
            if(Encyclopedia.WeaponLookup!=null && Encyclopedia.WeaponLookup.TryGetValue(m.jsonKey,out found) && found==m)
                Encyclopedia.WeaponLookup.Remove(m.jsonKey);
            if(catalog) {
                catalog.weaponMounts.Remove(m);
                int index=catalog.IndexLookup.LastIndexOf(m);
                if(index==catalog.IndexLookup.Count-1 && index>=0)catalog.IndexLookup.RemoveAt(index);
                else if(index>=0)catalog.IndexLookup[index]=null;
            }
            ((INetworkDefinition)m).LookupIndex=null;
            Object.Destroy(m);
        }
        static void Remove()
        {
            active=false;
            if(session && session.Server!=null)session.Server.Stopped.RemoveListener(EndFlight);
            session=null;
            EndFlight();
            foreach(var entry in changes) {
                var list=entry.Key.weaponOptions;
                if(list==null || ReferenceEquals(list,entry.Value))continue;
                if(aft)list.Remove(aft);
                if(pod)list.Remove(pod);
                if(list.SequenceEqual(entry.Value)) entry.Key.weaponOptions=entry.Value;
            }
            changes.Clear();
            registered.Clear();
            DropDefinition(aft);
            DropDefinition(pod);
            if(library)Object.Destroy(library);
            if(info)Object.Destroy(info);
            if(aftInfo)Object.Destroy(aftInfo);
            if(art!=null)art.Dispose();
            art=null; source=pod=aft=null; info=aftInfo=null; library=null; catalog=null;
        }
        static bool Ours(WeaponMount m) { return m && ((pod && m==pod) || (aft && m==aft)); }
        static bool Ours(WeaponInfo i) { return i && ((info && i==info) || (aftInfo && i==aftInfo)); }

        // Saved loadouts bypass menu filtering. Check the spawned aircraft too.
        static bool Compatible(Aircraft aircraft, HardpointSet set, Loadout.Mount mount)
        {
            if (mount.MountType==MountType.Empty || !Ours(mount.WeaponMount)) return true;
            return active && Local() && Approved(aircraft,set,mount.WeaponMount) &&
                // Free Flight disables conflicting selectors, but a saved mission can
                // still request both. Apply the aircraft's own exclusions to GP-06
                // only. For example, an A-19 center gun precludes the inner pair.
                (set.precludingHardpointSets==null || set.precludingHardpointSets.Count==0 ||
                    (aircraft.loadout!=null && !set.BlockedByOtherHardpoint(aircraft.loadout)));
        }
        [HarmonyPatch(typeof(WeaponManager),"LoadHardpointSet")]
        static class ValidateLoadout
        {
            static void Prefix(Aircraft ___aircraft, HardpointSet hardpointSet, ref Loadout.Mount mount)
            {
                if (Compatible(___aircraft,hardpointSet,mount))return;
                mount=Loadout.Mount.Empty;
                if(___aircraft && ___aircraft.weaponManager && ___aircraft.loadout!=null) {
                    int i=Array.IndexOf(___aircraft.weaponManager.hardpointSets,hardpointSet);
                    if(i>=0 && i<___aircraft.loadout.mounts.Count && Ours(___aircraft.loadout.mounts[i].WeaponMount))
                        ___aircraft.loadout.mounts[i]=mount;
                }
                log.LogWarning("Ignored an incompatible GP-06 loadout entry.");
            }
        }
        [HarmonyPatch(typeof(HardpointSet),"SpawnMounts")]
        static class Recheck
        {
            static bool Prefix(HardpointSet __instance, Aircraft aircraft,Loadout.Mount mount)
            {
                return Compatible(aircraft,__instance,mount);
            }
        }
        [HarmonyPatch(typeof(Hardpoint),"SpawnMount")]
        static class Socket
        {
            static bool Prefix(Hardpoint __instance,Aircraft aircraft,Loadout.Mount mount,HardpointSet hardpointSet)
            {
                if(mount.MountType==MountType.Empty || !Ours(mount.WeaponMount))return true;
                return Compatible(aircraft,hardpointSet,mount) && hardpointSet.hardpoints.Contains(__instance);
            }
            static void Postfix(GameObject __result,Loadout.Mount mount,Aircraft aircraft)
            {
                if(!__result || mount.MountType==MountType.Empty || !Ours(mount.WeaponMount))return;
                // T/A-30 outer stations shorten children. Compensate on our root
                // only so neither the socket frame nor the rigid shell gets skewed.
                var t=__result.transform;
                // Seat this mod's adapter against each recessed pylon face.
                if(aircraft.definition.jsonKey=="AttackHelo1") t.localPosition+=Vector3.up*.012f;
                if(aircraft.definition.jsonKey=="QuadVTOL1") t.localPosition+=Vector3.up*.017f;
                var scale=t.parent.lossyScale;
                if(Mathf.Abs(scale.z-.9f)<.002f)t.localScale=new Vector3(1,1,1/scale.z);
            }
        }

        // The game uses this count to offer the Turret Control action in the
        // radial menu and to accept the same keyboard/controller input. Keep
        // the pod in its real gun group so Link Guns still works normally.
        [HarmonyPatch(typeof(WeaponManager),"StationsWithTurrets")]
        static class TurretControl
        {
            static void Postfix(Aircraft ___aircraft,ref int __result)
            {
                if(!active || !info || !___aircraft || !Local() || !___aircraft.EOTS)return;
                foreach(var station in ___aircraft.weaponStations){
                    if(!Ours(station.WeaponInfo) || station.HasTurret())continue;
                    foreach(var weapon in station.Weapons){
                        if(weapon && weapon.IsAttached() && weapon.attachedUnit==___aircraft){
                            __result++;
                            break;
                        }
                    }
                }
            }
        }
        internal static void ChicaneStatus(string group,string status)
        {
            if(log!=null)log.LogInfo("SAH-46 "+group+" "+status);
        }
        internal static bool IsPod(Gun g)
        {
            return g && Ours(g.info);
        }
        internal static bool IsRear(Gun g)
        {
            return g && aftInfo && g.info==aftInfo;
        }
        internal static bool Available(Gun g)
        {
            return active && IsPod(g) && Local();
        }
    }
}
