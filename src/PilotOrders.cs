using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GP06
{
    public sealed partial class Clearance
    {
        // Listen only to the local pilot. A station firing by itself does
        // not run WeaponManager.Fire or invoke this event.
        static readonly FieldInfo Linked=AccessTools.Field(typeof(WeaponManager),"gunsLinked");
        WeaponManager controls;
        WeaponStation triggerStation;
        double release;
        internal void Watch(Aircraft ac)
        {
            var wm=ac.weaponManager;
            if(controls==wm)return;
            host=ac;
            Unwatch();
            controls=wm;
            controls.OnStationFiring+=PilotFiring;
        }
        internal void Unwatch()
        {
            if(controls)controls.OnStationFiring-=PilotFiring;
            controls=null;triggerStation=null;release=0;
            forward.Clear(); rear.Clear();
        }
        bool LinkedGun(WeaponStation current)
        {
            return current!=null && current.WeaponInfo && current.WeaponInfo.gun &&
                Linked!=null && (bool)Linked.GetValue(controls);
        }
        internal bool LinkedTrigger(WeaponStation current)
        {
            if(!controls || !LinkedGun(current))return false;
            // On Hold Fire keep a linked manual group lined up for a tap.
            // Under Engage at Will an idle linked gun has no pilot order.
            return (CombatHUD.i && !CombatHUD.i.turretAutoControl) ||
                (triggerStation==current && Time.timeAsDouble<release);
        }
        void PilotFiring()
        {
            if(!controls || !CombatHUD.i || !host || CombatHUD.i.aircraft!=host ||
                GameManager.gameState!=GameState.SinglePlayer)return;
            var current=controls.currentWeaponStation;
            if(current==null || !current.WeaponInfo || !current.WeaponInfo.gun)return;
            bool linked=LinkedGun(current);
            if(current==forward.group || linked)forward.pressed=Time.timeAsDouble;
            if(current==rear.group || linked)rear.pressed=Time.timeAsDouble;
            if(!linked)return;
            triggerStation=current;
            // Bridge render-to-physics input sampling, including low frame
            // rates. This grants no shot by itself and never queues a trigger.
            release=Time.timeAsDouble+.12;
            for(int i=0;i<sounding.Count;i++){
                var pod=sounding[i];
                if(pod)pod.PilotHandoff();
            }
        }
    }

    public sealed partial class PodRig
    {
        bool PilotControl()
        {
            var current=owner.weaponManager.currentWeaponStation;
            return current==station || guard.LinkedTrigger(current);
        }
        internal void PilotHandoff()
        {
            if(!automatic || !ready || tracking || tracked || bank!=0f || swing!=0f ||
               !PlayerAircraft() || owner.weaponManager.GetTargetList().Count!=0)return;
            // Already centered. Accept the first linked tap this frame.
            // A tracking gun instead has to slew under the normal checks.
            Forget();automatic=false;
        }
    }
}
