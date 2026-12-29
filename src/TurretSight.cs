using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GP06
{
    public sealed partial class PodRig
    {
        // Read the completed physics tick. Rendering must never call the
        // solver or perform a firing check that mutates the pod's state.
        internal bool SightAligned {
            get {
                return ManualReady && Valid() && !GearInUse() && CommandValid();
            }
        }
    }

    public sealed partial class Plugin
    {
        // Both stock HUDs read Turret.GetDirection, GetWeapon and either
        // IsOnTarget or GetAimError. These inactive, display-only objects never
        // run Turret.Awake, register with the aircraft or receive gun commands.
        sealed class Sight
        {
            static readonly FieldInfo axis=AccessTools.Field(typeof(Turret),"elevationTransform");
            static readonly FieldInfo gun=AccessTools.Field(typeof(Turret),"aimSafetyWeapon");
            static readonly FieldInfo aligned=AccessTools.Field(typeof(Turret),"onTarget");
            static readonly FieldInfo aim=AccessTools.Field(typeof(Turret),"aimVector");
            internal readonly List<Turret> views=new List<Turret>();
            readonly List<PodRig> rigs=new List<PodRig>();
            internal readonly GameObject root;
            internal readonly WeaponStation station;
            internal readonly List<Turret> original;
            internal HUDWeaponState display;
            TMP_Text hint;
            bool anyAligned;
            internal void Bind(HUDWeaponState state)
            {
                display=state;
                root.transform.SetParent(state.transform,false);
                var label=AccessTools.Field(state.GetType(),state is HUDTurretState?"hint":"hintText");
                if(label!=null)hint=label.GetValue(state) as TMP_Text;
                // The canvas prefab can start with a serialized SHOOT string
                // even when its backing hint state is still Neutral.
                if(hint){hint.text=String.Empty;hint.enabled=false;}
            }
            internal void RefreshHint(Aircraft aircraft,List<Unit> targets)
            {
                if(!hint)return;
                bool show=false;
                var target=targets!=null && targets.Count>0?targets[0]:null;
                if(target && !target.disabled && !String.IsNullOrEmpty(hint.text)){
                    bool far=hint.text=="OUT OF RANGE";
                    show=far || anyAligned;
                    // Legacy Canvas retains its previous message in the middle
                    // half of the range band. Apply the 3D HUD's neutral band
                    // to that label, using only the aircraft's known position.
                    if(show && display is HUDTurretState){
                        GlobalPosition known;
                        show=false;
                        if(aircraft && aircraft.NetworkHQ && aircraft.NetworkHQ.TryGetKnownPosition(target,out known)){
                            float d=FastMath.Distance(known,aircraft.GlobalPosition());
                            float limit=station.WeaponInfo.targetRequirements.maxRange;
                            show=far?d>limit:d<limit*.5f;
                        }
                    }
                }
                if(hint.enabled!=show)hint.enabled=show;
            }
            internal static bool Supported {get{return axis!=null && gun!=null && aligned!=null && aim!=null;}}
            internal Sight(WeaponStation selected)
            {
                station=selected;
                original=station.Turrets;
                root=new GameObject("GP-06 sight");
                root.SetActive(false);
            }
            internal void Add(PodRig rig)
            {
                var view=root.AddComponent<Turret>();
                view.enabled=false;
                gun.SetValue(view,rig.barrel);
                axis.SetValue(view,rig.head);
                rigs.Add(rig);
                views.Add(view);
            }
            internal void Sync()
            {
                anyAligned=false;
                for(int i=0;i<views.Count;i++){
                    var v=views[i];
                    var r=rigs[i];
                    bool mounted=r && r.isActiveAndEnabled && r.head && r.barrel && r.barrel.IsAttached();
                    bool on=mounted && r.SightAligned;
                    anyAligned|=on;
                    // The 3D sight checks the angle instead of reading the
                    // lock bit. Only the ring uses this vector. The crosshair
                    // always projects the real, moving barrel transform.
                    if(mounted){
                        axis.SetValue(v,r.head);
                        aim.SetValue(v,on?r.head.forward:-r.head.forward);
                    }else{
                        // The station can outlive a detached weapon. Give its
                        // crosshair a point behind the view until the HUD resets.
                        var cam=CameraStateManager.i.mainCamera.transform;
                        root.transform.SetPositionAndRotation(cam.position,Quaternion.LookRotation(-cam.forward,cam.up));
                        axis.SetValue(v,root.transform);
                        aim.SetValue(v,cam.forward);
                    }
                    aligned.SetValue(v,on);
                }
            }
        }
        static Sight currentSight;

        // The UI builds and binds the sight synchronously. Restore even on
        // failed HUD construction, preserving the exact original station list.
        [HarmonyPatch(typeof(CombatHUD),"ShowWeaponStation")]
        static class SelectSight
        {
            [HarmonyPriority(Priority.Last)]
            static void Prefix(CombatHUD __instance,WeaponStation __0,out Sight __state)
            {
                __state=null;
                if(!active || __0==null || !Ours(__0.WeaponInfo) || __0.HasTurret() ||
                    !__instance.aircraft || !Local() || !Sight.Supported || __0.Weapons==null)return;
                var sight=new Sight(__0);
                try{
                    foreach(var weapon in __0.Weapons){
                        var g=weapon as Gun;
                        if(!IsPod(g) || g.attachedUnit!=__instance.aircraft || !g.IsAttached())continue;
                        var rig=g.GetComponentInParent<PodRig>();
                        if(rig && rig.head && rig.barrel==g)sight.Add(rig);
                    }
                    if(sight.views.Count==0){Object.Destroy(sight.root);return;}
                    __state=sight;
                    __0.Turrets=sight.views;
                }catch(Exception e){
                    Object.Destroy(sight.root);
                    log.LogWarning("Retaining the default GP-06 sight. "+e.Message);
                }
            }
            static void Finalizer(Sight __state,Exception __exception,HUDWeaponState ___weaponState)
            {
                currentSight=null;
                if(__state==null)return;
                __state.station.Turrets=__state.original;
                if(__exception!=null || !___weaponState ||
                    !(___weaponState is HUDTurretState || ___weaponState is PhysicalHUDTurretState)){
                    Object.Destroy(__state.root);
                    return;
                }
                __state.Bind(___weaponState);
                currentSight=__state;
            }
        }

        [HarmonyPatch]
        static class RefreshSight
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(HUDTurretState),"UpdateWeaponDisplay");
                yield return AccessTools.Method(typeof(PhysicalHUDTurretState),"UpdateWeaponDisplay");
            }
            static void Prefix(HUDWeaponState __instance)
            {
                var s=currentSight;
                if(s!=null && s.display==__instance && s.root)s.Sync();
            }
            static void Postfix(HUDWeaponState __instance,Aircraft __0,List<Unit> __1)
            {
                var s=currentSight;
                if(s!=null && s.display==__instance && s.root)s.RefreshHint(__0,__1);
            }
        }
    }
}
