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
        readonly Dictionary<Unit,int> contactIndex = new Dictionary<Unit,int>(32);
        TargetDetector sensor;
        int pass;
        float scanTime, lifetime;
        static readonly FieldInfo Interval = AccessTools.Field(typeof(TargetDetector),"checkInterval");

        void NewScan()
        {
            pass++;
            scanTime=Time.timeSinceLevelLoad;
            // Sensors still report with the pod under manual control. Prune
            // on every scan, preserving tie order and the previous-pass grace.
            contactIndex.Clear();
            int kept=0;
            for(int i=0;i<contacts.Count;i++){
                if(!Recent(i))continue;
                Seen hit=contacts[i];
                contactIndex[hit.unit]=kept;
                contacts[kept++]=hit;
            }
            if(kept<contacts.Count)contacts.RemoveRange(kept,contacts.Count-kept);
        }
        void SeenUnit(Unit unit)
        {
            if(!unit || unit.disabled || !sensor)return;
            var entry=new Seen{unit=unit,when=Time.timeSinceLevelLoad,pass=pass};
            int index;
            if(contactIndex.TryGetValue(unit,out index)){
                contacts[index]=entry;
                return;
            }
            contactIndex.Add(unit,contacts.Count);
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
            contactIndex.Clear();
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
            int index;
            return contactIndex.TryGetValue(u,out index) && Recent(index) &&
                sensor.InVisualRange(u) && u.LineOfSight(sensor.GetScanPoint().position,sensor.GetVisualMagnification());
        }
    }
}
