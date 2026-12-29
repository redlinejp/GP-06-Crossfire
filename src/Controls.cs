using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GP06
{
    // A single listener for all Crossfires on one aircraft. The Cricket's
    // optical detector clears its public list at the start of a scan, then
    // reports contacts asynchronously. Keep the last scan during that gap.
    public sealed partial class Clearance
    {
        struct Seen { public Unit unit; public float when; public int pass; }
        readonly List<Seen> contacts = new List<Seen>(32);
        TargetDetector sensor;
        int pass;
        float scanTime, lifetime;
        static readonly FieldInfo Interval = AccessTools.Field(typeof(TargetDetector),"checkInterval");

        void NewScan() { pass++; scanTime=Time.timeSinceLevelLoad; }
        void SeenUnit(Unit unit)
        {
            if(!unit || unit.disabled || !sensor)return;
            var entry=new Seen{unit=unit,when=Time.timeSinceLevelLoad,pass=pass};
            for(int i=0;i<contacts.Count;i++){
                if(contacts[i].unit==unit){contacts[i]=entry;return;}
            }
            contacts.Add(entry);
        }
        void SensorLost(TargetDetector lost) { if(lost==sensor)Disconnect(); }
        void Disconnect()
        {
            if(sensor){
                sensor.onScan-=NewScan;
                sensor.onDetectTarget-=SeenUnit;
                sensor.onDisabled-=SensorLost;
            }
            sensor=null;
            contacts.Clear();
        }
        void OnDisable(){ Disconnect(); Unwatch(); }

        internal static bool Online(Aircraft ac)
        {
            if(!ac || !ac.NetworkHQ || ac.disabled)return false;
            var d=ac.EOTS;
            return d && d.activated && d.IsOperational() && d.GetAttachedUnit()==ac && d.GetScanPoint() &&
                d.gameObject.activeInHierarchy && ac.NetworkHQ && !ac.disabled;
        }
        internal void Listen(Aircraft ac)
        {
            var d=Online(ac)?ac.EOTS:null;
            if(ReferenceEquals(d,sensor))return;
            Disconnect();
            if(!d)return;
            sensor=d;
            lifetime=Mathf.Clamp(Interval!=null?(float)Interval.GetValue(sensor):2f,.25f,4f)+.25f;
            sensor.onScan+=NewScan;
            sensor.onDetectTarget+=SeenUnit;
            sensor.onDisabled+=SensorLost;
            NewScan();
            foreach(var u in sensor.detectedTargets)SeenUnit(u);
        }
        bool Recent(int i)
        {
            Seen c=contacts[i];
            float now=Time.timeSinceLevelLoad;
            return c.unit && !c.unit.disabled && now-c.when<lifetime &&
                (c.pass==pass || (c.pass==pass-1 && now-scanTime<.15f));
        }
        internal bool Sees(Aircraft ac,Unit u)
        {
            if(!Online(ac) || ac.EOTS!=sensor || !u || u==ac || u.disabled || !u.NetworkHQ ||
                ac.NetworkHQ==u.NetworkHQ || !ac.NetworkHQ.IsTargetBeingTracked(u))return false;
            for(int i=0;i<contacts.Count;i++)
                if(contacts[i].unit==u)
                    return Recent(i) && sensor.InVisualRange(u) && u.LineOfSight(sensor.GetScanPoint().position,sensor.GetVisualMagnification());
            return false;
        }
        static float Opportunity(Aircraft ac,WeaponStation station,Unit u,float range)
        {
            var track=ac.NetworkHQ.GetTrackingData(u.persistentID);
            Unit actual;
            if(track==null || !track.TryGetUnit(out actual) || actual!=u)return 0;
            bool wait;
            var rating=CombatAI.AnalyzeTarget(station,ac,track,out wait,0f,range,PodRig.SearchFactor);
            float score=rating.opportunity*(1f+rating.threat);
            // Keep the native turret's
            // preference for a target already inside the weapon's range.
            if(range>=station.WeaponInfo.targetRequirements.maxRange)score*=.01f;
            if(u.definition && u.definition.armorTier>station.WeaponInfo.armorTierEffectiveness)score*=.2f;
            return wait?0f:score;
        }
        internal Unit Choose(Aircraft ac,WeaponStation station,PodRig rig)
        {
            Unit best=null;
            float value=0;
            bool beyond=false,inside=false;
            if(!sensor)return null;
            for(int i=contacts.Count-1;i>=0;i--){
                if(!Recent(i)){contacts.RemoveAt(i);continue;}
                Unit u=contacts[i].unit;
                float range;
                if(!rig.InSearchRange(u,out range) || !Sees(ac,u) || rig.Deferred(u))continue;
                float score=Opportunity(ac,station,u,range);
                bool near=range<station.WeaponInfo.targetRequirements.maxRange;
                if(!(score>0f) || (inside && !near) || (near==inside && score<=value))continue;
                if(!rig.CanReach(u)){
                    if(range<station.WeaponInfo.targetRequirements.maxRange)beyond=true;
                    continue;
                }
                inside=near;value=score;
                best=u;
            }
            if(!best && beyond && rig.Chicane)rig.NoClearTarget();
            return best;
        }
    }

    public sealed partial class PodRig
    {
        AimSolver preview;
        WeaponStation station;
        bool automatic, issuing, lastWasAuto;
        Unit contact, lastRequest;
        float nextSearch,dwell;
        // Observed on the CI-22's optional ventral rotary turret. Its scan
        // uses the airframe's detector. Range belongs to this weapon's info.
        const float Assessment=2f, LockTime=.25f;
        void Forget()
        {
            contact=null; nextSearch=0; dwell=0;
        }
        bool Mounted()
        {
            return station!=null && station.WeaponInfo==barrel.info && station.OwnerUnit==owner &&
                station.Number<owner.weaponStations.Count && owner.weaponStations[station.Number]==station &&
                station.Weapons.Contains(barrel);
        }
        bool Bind()
        {
            if(Mounted())return true;
            station=null;
            Forget();
            foreach(var s in owner.weaponStations){
                if(s.WeaponInfo==barrel.info && s.Weapons.Contains(barrel)){
                    station=s;
                    return Mounted();
                }
            }
            return false;
        }
        bool PlayerAircraft()
        {
            return owner.LocalSim && owner.Player!=null && CombatHUD.i && CombatHUD.i.aircraft==owner &&
                GameManager.gameState==GameState.SinglePlayer;
        }
        bool CanOperate()
        {
            return PlayerAircraft() && owner.weaponManager.currentWeaponStation!=null &&
                owner.cockpit && !owner.cockpit.IsDetached() && GameManager.flightControlsEnabled &&
                owner.rb && !owner.IsLanded() && !station.SafetyIsOn(owner) && station.Ammo>0 &&
                barrel.GetAmmoLoaded()>0 && !station.Reloading && Clearance.Online(owner);
        }
        // AnalyzeTarget tapers opportunity to zero at this multiplier for
        // this pod. It does not extend the gun's fire limit.
        internal const float SearchFactor=1.5f;
        internal bool InSearchRange(Unit u,out float distance)
        {
            distance=(u.transform.position-exit.position).magnitude;
            var req=barrel.info.targetRequirements;
            return distance>req.minRange && distance<req.maxRange*SearchFactor && u.speed<=req.maxSpeed &&
                (u.speed<1f || u.rb);
        }
        internal bool InRange(Unit u,out float distance)
        {
            return InSearchRange(u,out distance) && distance<barrel.info.targetRequirements.maxRange;
        }
        internal bool CanReach(Unit u)
        {
            if(preview==null)preview=Solver();
            preview.SetTarget(owner,u,exit,barrel.info);
            float range,r,p;
            var goal=mount.InverseTransformDirection(preview.GetAimVector(out range)).normalized;
            return range>0f && goal.sqrMagnitude>.99f && Angles(goal,out r,out p) && Clear(r,p);
        }
        bool Current()
        {
            float range;
            return contact && !contact.disabled && guard.Sees(owner,contact) && InSearchRange(contact,out range) &&
                contact.LineOfSight(exit.position,owner.EOTS.GetVisualMagnification());
        }
        Unit Acquire()
        {
            if(!CanOperate()){Forget();return null;}
            if((contact && !Current()) || (!contact && tracking))Forget();
            float now=Time.timeSinceLevelLoad;
            if(now>=nextSearch){
                // Only the current aircraft's detector can supply a contact.
                Unit found=guard.Choose(owner,station,this);
                if(found!=contact || !found)dwell=0;
                contact=found;
                float range;
                nextSearch=now+(found && InRange(found,out range)?Assessment:.20f);
            }
            return contact;
        }
        bool ClearAhead()
        {
            RaycastHit hit;
            float range=Vector3.Distance(exit.position,contact.transform.position);
            return !Physics.Raycast(exit.position,exit.forward,out hit,Mathf.Min(range,200f),
                ~((int)PhysicsLayers.ExclusionZonesMask),QueryTriggerInteraction.Ignore) ||
                hit.transform==contact.transform || hit.transform.IsChildOf(contact.transform);
        }
        // A masked exit must not monopolize the pod on every scan while
        // another eligible enemy is already visible to the aircraft.
        Unit obscured;
        float retryAt;
        internal bool Deferred(Unit u){ return u==obscured && Time.timeSinceLevelLoad<retryAt; }
        void Rescan()
        {
            obscured=contact; retryAt=Time.timeSinceLevelLoad+.30f; Forget();
        }
        bool MayEngage()
        {
            float range;
            return tracking && tracked && tracked==contact && dwell>LockTime && !PilotControl() &&
                InRange(contact,out range) &&
                CanOperate() && CombatHUD.i.turretAutoControl && Current() && ClearAhead();
        }
        void Assist()
        {
            if(!ready || !tracking || !contact || tracked!=contact){
                dwell=0;
                if(contact && !ready && mask!="moving")Rescan();
                return;
            }
            if(!ClearAhead()){Rescan();return;}
            dwell+=Time.fixedDeltaTime;
            if(!MayEngage() || barrel.Safety)return;
            // A sibling may already have updated the shared station this
            // physics tick. Continuous guns have no station-wide cooldown.
            if(!station.Ready() && !(station.WeaponInfo.fireInterval==0f &&
               station.LastFiredTime==Time.timeSinceLevelLoad))return;
            // Keep the native station's ammo, firing state and rearm events.
            // Its Gun.Fire loop can only authorize this issuing pod. A sibling
            // with a different track still needs its own current lock.
            issuing=true;
            try {
                station.Fire(owner,tracked);
            } finally { issuing=false; }
        }
        bool CommandValid()
        {
            if(!Mounted() || station.SafetyIsOn(owner))return false;
            if(automatic)return MayEngage();
            if(PlayerAircraft() && !PilotControl())return false;
            return First()==tracked && (tracking || owner.weaponManager.GetTargetList().Count==0) &&
                (!tracking || (tracked && !tracked.disabled && tracked!=owner));
        }
    }
}
