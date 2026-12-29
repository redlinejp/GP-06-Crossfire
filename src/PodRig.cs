using System;
using UnityEngine;
using HarmonyLib;

namespace GP06
{
    public sealed partial class PodRig : MonoBehaviour
    {
        public Mesh[] levels;
        int detail;
        MeshFilter a,b,c,d;
        void LateUpdate()
        {
            SampleRotor();
            var cameras=CameraStateManager.i;
            if(!cameras || !cameras.mainCamera || !mount || !roll || !head || !rotor || levels==null || levels.Length!=12) return;
            var view=cameras.mainCamera;
            float halfHeight=view.orthographic?view.orthographicSize:
                (mount.position-view.transform.position).magnitude*Mathf.Tan(view.fieldOfView*(Mathf.Deg2Rad*.5f));
            int level=halfHeight<(detail==0?5.6f:4.9f)?0:halfHeight<(detail<2?24f:21f)?1:2;
            DrawCases(view,halfHeight);
            if(detail==level)return;
            if(!a) {
                a=mount.GetComponent<MeshFilter>(); b=roll.GetComponent<MeshFilter>(); c=head.GetComponent<MeshFilter>(); d=rotor.GetComponent<MeshFilter>();
            }
            a.sharedMesh=levels[4*level]; b.sharedMesh=levels[4*level+1]; c.sharedMesh=levels[4*level+2]; d.sharedMesh=levels[4*level+3];
            detail=level;
        }
        public Gun barrel;
        public Transform mount, roll, head, rotor, exit;
        const float MaxSwing=54;
        internal bool Chicane { get { return owner && owner.definition && owner.definition.jsonKey=="AttackHelo1"; } }
        // Angles wrap at the back of the saddle. Only the cradle has end stops.
        static float Wrapped(float degrees)
        {
            return degrees>180f || degrees< -180f ? Mathf.DeltaAngle(0f,degrees) : degrees;
        }
        bool folding;
        // Copy only the game-serialized solver settings from the optional
        // Cricket turret. The game keeps a distinct track, history and last
        // observed projectile per gun. Never share mutable solver objects.
        static string solverProfile;
        internal static bool ReadProfile()
        {
            solverProfile=null;
            WeaponMount mount;
            if(!Encyclopedia.WeaponLookup.TryGetValue("turret_20mm_rotary",out mount) ||
                !mount || !mount.prefab)return false;
            var source=mount.prefab.GetComponentInChildren<Turret>(true);
            if(!source)return false;
            var field=AccessTools.Field(typeof(Turret),"aimSolver");
            var profile=field==null?null:field.GetValue(source) as AimSolver;
            if(profile==null)return false;
            solverProfile=JsonUtility.ToJson(profile);
            return !String.IsNullOrEmpty(solverProfile);
        }
        static AimSolver Solver()
        {
            var local=new AimSolver();
            if(!String.IsNullOrEmpty(solverProfile))JsonUtility.FromJsonOverwrite(solverProfile,local);
            return local;
        }
        void ObserveRound(BulletSim.Bullet round)
        {
            // Same observation policy as the game's Turret.SetObservedBullet.
            // The station remains a normal linkable gun, so the game does not
            // dispatch its turret callback for this mount.
            if(tracking && tracked && !tracked.disabled && tracked.speed<=100f && solver!=null)
                solver.SetObservedBullet(round);
        }
        AimSolver solver;
        Aircraft owner;
        Clearance guard;
        Unit tracked;
        float bank, swing;
        bool ready, tracking;
        string mask;
        static readonly System.Reflection.FieldInfo Spread = AccessTools.Field(typeof(Gun),"bulletSpread");
        static readonly System.Reflection.FieldInfo Speed = AccessTools.Field(typeof(Gun),"muzzleVelocity");
        static readonly System.Reflection.FieldInfo Muzzles = AccessTools.Field(typeof(Gun),"muzzles");

        internal static readonly System.Reflection.FieldInfo Spin = AccessTools.Field(typeof(Gun),"spinTransform");

        bool Valid()
        {
            return isActiveAndEnabled && owner && !owner.disabled && owner.weaponManager && barrel &&
                Plugin.Available(barrel) && barrel.attachedUnit==owner && barrel.IsAttached() && guard &&
                mount && roll && head && exit && transform.parent && mount.parent==transform && roll.parent==mount &&
                head.parent==roll && rotor && rotor.parent==head && rotor.gameObject.activeInHierarchy &&
                barrel.transform.parent==head && exit.parent==barrel.transform;
        }
        Unit First()
        {
            var targets=owner.weaponManager.GetTargetList();
            return targets.Count>0 ? targets[0] : null;
        }
        AudioSource[] speakers;
        float volume;
        bool joined;
        internal void SetMix(int count)
        {
            if(speakers==null || speakers.Length!=2 || !speakers[0] || !speakers[1])return;
            // Leave headroom for the leading transient in a close fly-by.
            // Zero restores the source before reuse. Never compound the trim.
            float single=count==1?volume*.765f:volume;
            speakers[0].volume=count>1?volume*.64f/count:single;
            speakers[1].volume=count>1?volume*Mathf.Min(.56f/Mathf.Sqrt(count),.89f/count):single;
        }
        void OnDisable()
        {
            ready=false;
            ignition=double.NegativeInfinity;
            blockedUntil=0;autoRound=-10;ManualShot=false;
            if(cases!=null)cases.Reset();
            folding=false;drawn=ejected=0;
            Forget(); obscured=null; retryAt=0; station=null; automatic=false; lastRequest=null; tracked=null; tracking=false; solver=null;
            if(joined && guard)guard.Mix(this,false);
            joined=false;
        }
        void FixedUpdate()
        {
            ready=false;
            if(!owner && barrel && barrel.attachedUnit) {
                owner=barrel.attachedUnit as Aircraft;
                if(owner) {
                    guard=owner.GetComponent<Clearance>();
                    if(!guard) guard=owner.gameObject.AddComponent<Clearance>();
                }
            }
            if(!Valid() || !Bind()) {Forget();mask="detached";return;}
            if(!joined){
                speakers=barrel.GetComponents<AudioSource>();
                if(speakers.Length!=2){mask="speaker layout";return;}
                volume=(float)AccessTools.Field(typeof(Gun),"volume").GetValue(barrel);
                guard.Mix(this,true);
                joined=true;
            }
            bool player=PlayerAircraft();
            if(player && Chicane)guard.Watch(owner);
            if(GearInUse()){
                Forget(); automatic=false; tracking=false; tracked=null; solver=null;
                lastRequest=null; mask="gear parked";
                // Independent of the weapon safety. Unwind the animation at the
                // start of extension, before the doors or wheels reach the pod.
                float step=Mathf.Min(.03f,Mathf.Max(0,Time.fixedDeltaTime));
                folding=false;
                float parkedP=Mathf.MoveTowards(swing,0f,138f*step);
                float parkedR=Mathf.MoveTowards(bank,0f,150f*step);
                if(SweepClear(parkedR,parkedP)){swing=parkedP;bank=parkedR;}
                else if(SweepClear(bank,parkedP))swing=parkedP;
                else if(SweepClear(parkedR,swing))bank=parkedR;
                roll.localRotation=Roll(bank);
                head.localRotation=Swing(swing);
                return;
            }
            if(player){
                if(!Chicane)guard.Watch(owner);
                guard.Listen(owner);
            }
            bool free=player && !PilotControl();
            if(free!=automatic){Forget();automatic=free;}
            var target=automatic?Acquire():First();
            if(!automatic && !target && owner.weaponManager.GetTargetList().Count!=0){mask="lost designation";return;}
            if(target!=tracked || tracking!=(bool)target || (target && solver==null)) {
                dwell=0; tracked=target; tracking=target;
                solver=null;
                if(tracked && tracked!=owner){
                    solver=Solver();
                    solver.SetTarget(owner,tracked,exit,barrel.info);
                }
            }
            var goal=Vector3.forward;
            if(tracking) {
                if(!tracked || tracked==owner || tracked.disabled) {mask="invalid designation";return;}
                float range;
                goal=mount.InverseTransformDirection(solver.GetAimVector(out range)).normalized;
                if(!(range>0 && goal.sqrMagnitude>.99f)) {Forget();mask="no solution";return;}
            }
            Slew(goal,Time.fixedDeltaTime);
            if(automatic)Assist();
        }

        static Quaternion Roll(float r) { return Quaternion.AngleAxis(r,Vector3.forward); }
        static Quaternion Swing(float p) { return Quaternion.AngleAxis(p,Vector3.right); }
        bool Allowed(float r,float p)
        {
            return !float.IsNaN(r) && !float.IsInfinity(r) && p>=0 && p<=MaxSwing;
        }
        bool GearInUse()
        {
            if(!owner || !owner.definition)return true;
            string key=owner.definition.jsonKey;
            if(key=="COIN" || key=="CI-22B" || key=="AttackHelo1")
                return owner.gearDeployed || owner.gearState!=LandingGear.GearState.LockedRetracted;
            return owner.gearState!=LandingGear.GearState.LockedRetracted && station!=null && station.SafetyIsOn(owner);
        }
        string MechanicalBlocker(float r,float p,bool live)
        {
            if(!owner || !owner.definition || !transform.parent)return "missing station";
            // At the folded stop the cradle and rotor sweep radii are
            // 172 and 153 mm, inside the installed 183 mm shell envelope.
            // SightBlocker still checks the full line even when folded.
            if(p==0f)return null;
            var tilt=Roll(r);
            return guard.Blocker(this,mount.TransformPoint(tilt*PodArt.Pivot),
                mount.TransformDirection(tilt*(Swing(p)*Vector3.forward)),.087f,0f,live,PodArt.Tip.z+.02f);
        }
        bool Clear(float r, float p)
        {
            if(!Allowed(r,p)) {mask="travel limit"; return false;}
            mask=PoseBlocker(r,p,false);
            return mask==null;
        }
        string PoseBlocker(float r,float p,bool live)
        {
            return MechanicalBlocker(r,p,live) ?? SightBlocker(r,p,live) ?? CaseBlocker(Roll(r));
        }
        string SightBlocker(float r,float p,bool live)
        {
            var tilt=Roll(r);
            var origin=mount.TransformPoint(tilt*PodArt.Pivot);
            var axis=mount.TransformDirection(tilt*(Swing(p)*Vector3.forward));
            return guard.Blocker(this,origin,axis,.087f,.006f,live);
        }
        // Swing around the socket in the moving shell. The inverse is undefined
        // looking straight along the shell, where the roll should ease back to zero.
        bool Angles(Vector3 goal,out float r,out float p)
        {
            float radial=Mathf.Sqrt(goal.x*goal.x+goal.y*goal.y);
            p=Mathf.Atan2(radial,goal.z)*Mathf.Rad2Deg;
            r=radial<.0001f?0:Mathf.Atan2(goal.x,-goal.y)*Mathf.Rad2Deg;
            return p<=MaxSwing+.0001f;
        }
        void Slew(Vector3 goal,float dt)
        {
            ready=false;
            if(!(goal.sqrMagnitude>.999f && goal.sqrMagnitude<1.001f)) {mask="bad vector";return;}
            float r,p;
            bool withinPivot=Angles(goal,out r,out p);
            bool legal=withinPivot;
            p=Mathf.Min(MaxSwing,p);
            string reason="travel limit";
            if(legal && ((mask=MechanicalBlocker(r,p,false) ?? SightBlocker(r,p,false))!=null)){
                legal=false;reason=mask;
            }
            // The sleeve can move through a covered slot, but never discharge
            // there. A blocked line of sight instead calls for stowing the gun.
            if(!legal){p=0;if(!withinPivot)r=0;}
            float d=Mathf.Min(.03f,Mathf.Max(0,dt));
            float delta=Mathf.DeltaAngle(bank,r);
            float nextR=bank+Mathf.Clamp(delta,-95*d,95*d);
            float nextP=Mathf.MoveTowards(swing,p,72*d);
            if(folding && Mathf.Abs(delta)<=95*d)folding=false;
            if(folding || !SweepClear(nextR,nextP)){
                // Retract first, rotate past the obstruction, then extend.
                // Do not let a change of casing trajectory trap the joint.
                folding=true;
                nextP=Mathf.MoveTowards(swing,0,72*d);
                if(swing>0)nextR=bank;
                if(!SweepClear(nextR,nextP)){
                    // The tail may cover the straight line at this roll angle.
                    // Unwind at the current depression, then fold when clear.
                    nextR=Mathf.MoveTowards(bank,0,95*d);
                    nextP=swing;
                    if(nextR==bank || !SweepClear(nextR,nextP)){mask="blocked sweep";return;}
                }
            }
            bank=Wrapped(nextR); swing=nextP;
            roll.localRotation=Roll(bank);
            head.localRotation=Swing(swing);
            // On-axis, the shell can still be rolling home after the muzzle
            // itself is exactly aligned. Measure the firing direction rather
            // than waiting for the shell roll angle to read zero.
            const float tolerance=.05f*Mathf.Deg2Rad;
            var axis=Roll(bank)*(Swing(swing)*Vector3.forward);
            ready=legal && (axis-goal).sqrMagnitude<tolerance*tolerance;
            mask=ready?CaseBlocker(Roll(bank)):legal?"moving":reason;
            if(mask!=null)ready=false;
        }
        bool SweepClear(float nextR,float nextP)
        {
            int steps=Mathf.Max(1,Mathf.CeilToInt((Mathf.Abs(nextP-swing)+Mathf.Abs(nextR-bank))/.75f));
            for(int i=1;i<=steps;i++){
                float t=(float)i/steps;
                float r=Wrapped(Mathf.Lerp(bank,nextR,t)),p=Mathf.Lerp(swing,nextP,t);
                if(!Allowed(r,p) || MechanicalBlocker(r,p,false)!=null)return false;
            }
            return true;
        }
        // Unity can return a slightly short forward vector on a nested rig.
        // Compare directions at the same angular limit (squared chord = 2-2*cos).
        // Reject malformed axes before normalization, including NaN and infinity.
        static bool Aligned(Vector3 a,Vector3 b)
        {
            return Mathf.Abs(a.sqrMagnitude-1f)<.0001f && Mathf.Abs(b.sqrMagnitude-1f)<.0001f &&
                (a.normalized-b.normalized).sqrMagnitude<=.000002f;
        }
        bool CanShoot(bool live)
        {
            if(!ready || !Valid() || GearInUse() || barrel.Safety || !CommandValid() || !Allowed(bank,swing)) return false;
            bool rear=Plugin.IsRear(barrel);
            var sockets=(Transform[])Muzzles.GetValue(barrel);
            if(sockets==null || sockets.Length!=1 || sockets[0]!=exit || !exit.gameObject.activeInHierarchy ||
                !( (mount.localPosition-PodArt.Seat(rear)).sqrMagnitude<1e-7f &&
                  Mathf.Abs(Quaternion.Dot(mount.localRotation,PodArt.Orientation(rear)))>.999999f ) ||
                (mount.localScale-Vector3.one).sqrMagnitude>1e-7f ||
                roll.localPosition.sqrMagnitude>1e-7f || (head.localPosition-PodArt.Pivot).sqrMagnitude>1e-7f ||
                !(barrel.transform.localPosition.sqrMagnitude<1e-10f && (exit.localPosition-PodArt.Tip).sqrMagnitude<1e-10f) ||
                !(barrel.transform.localRotation==Quaternion.identity && exit.localRotation==Quaternion.identity) ||
                (barrel.transform.localScale-Vector3.one).sqrMagnitude>1e-10f ||
                (Transform)Spin.GetValue(barrel)!=rotor || !(rotor.localPosition.sqrMagnitude<1e-10f) ||
                (rotor.localScale-Vector3.one).sqrMagnitude>1e-7f ||
                (rotor.localRotation*Vector3.forward-Vector3.forward).sqrMagnitude>1e-7f ||
                (exit.lossyScale-Vector3.one).sqrMagnitude>.0001f ||
                Mathf.Abs(Quaternion.Dot(Roll(bank),roll.localRotation))<.999999f ||
                Mathf.Abs(Quaternion.Dot(Swing(swing),head.localRotation))<.999999f ||
                !Aligned(head.forward,exit.forward)) return false;
            float speed=(float)Speed.GetValue(barrel), spread=(float)Spread.GetValue(barrel);
            if(!(speed>0 && spread>=0) || !barrel.velocityInherit || barrel.velocityInherit!=owner.rb) return false;
            var v=exit.forward*speed+barrel.velocityInherit.linearVelocity;
            float slow=Mathf.Min(speed,v.magnitude);
            if(!(slow>0 && slow<float.PositiveInfinity)) return false;
            float margin=.006f+1.2f*spread/slow;
            if(!(margin<.05f)) return false;
            // Native shots inherit velocity. Check both the moving airframe
            // line and the instantaneous game-space launch path at the real socket.
            // Recheck the exact pose used by Slew too. The hierarchy's world
            // transform can round to the other side of a close clearance edge.
            // All four checks see the same freshly collected airframe.
            mask=PoseBlocker(bank,swing,live) ??
                guard.Blocker(this,head.position,head.forward,.087f,margin,false) ??
                guard.Blocker(this,exit.position,exit.forward,.087f,margin,false) ??
                guard.Blocker(this,exit.position,v.normalized,.087f,margin,false);
            return mask==null;
        }
        // One native muzzle, four real lip centers. SpinBarrels runs on the
        // render clock and can skip frames at distance. At each permitted
        // emission, index the mesh to the muzzle before any FX or physics.
        // Time offsets are the game's sub-tick ages for queued rounds.
        int index, firstIndex;
        bool firstFrame;
        double burstStart, ignition=double.NegativeInfinity;
        const float Quarter=360f/Plugin.BarrelCount;
        void IndexShot(float age)
        {
            double now=Time.fixedTimeAsDouble-age;
            double elapsed=now-ignition;
            // Reacquire the closest station after coasting. During a burst
            // each event brings the next tube to the fixed firing station.
            // On the last round Gun clamps the fractional queue to zero.
            // Treat that final tick as continuous through the same grace
            // period used by the display interpolator.
            if(elapsed>=0 && elapsed<2*Plugin.RoundSeconds){
                index=(index+1)%Plugin.BarrelCount;
            }else{
                index=Mathf.RoundToInt(rotor.localEulerAngles.z/Quarter)%Plugin.BarrelCount;
                firstFrame=true;
            }
            ignition=now;
            rotor.localRotation=Roll(index*Quarter);
        }
        void SampleRotor()
        {
            // The native queue occasionally resets a fractional tick. Anchor
            // display interpolation once per burst so that this never jolts
            // the image. Let the native motor coast once the burst ends.
            double now=Time.timeAsDouble;
            // A burst may start between draws. Present its first visible
            // ignition at twelve o'clock. If a frame contains multiple rounds
            // show the last indexed tube. Never quantize continuous rotation.
            if(firstFrame){
                firstIndex=index;
                burstStart=now;
                firstFrame=false;
            }
            if(now>=ignition && now-ignition<2*Plugin.RoundSeconds && rotor &&
               (rotor.localRotation*Vector3.forward-Vector3.forward).sqrMagnitude<1e-9f)
                rotor.localRotation=Roll(firstIndex*Quarter+(float)((now-burstStart)*Plugin.DegreesPerSecond%360));
        }
        enum CheckPoint { Trigger, Queue, Muzzle }
        static bool Permit(Gun g,bool live,CheckPoint at,float age=0)
        {
            if(!Plugin.IsPod(g))return true;
            var k=g.GetComponentInParent<PodRig>();
            if(!k || k.barrel!=g)return false;
            if(at==CheckPoint.Trigger){
                if(k.automatic!=k.issuing || !k.CanShoot(live))return false;
                k.lastWasAuto=k.automatic;
                k.lastRequest=k.tracked;
                return true;
            }
            // A queued automatic tick must never be converted into a
            // forward shot by a selection change or lost contact.
            if(k.lastWasAuto!=k.automatic || !ReferenceEquals(k.lastRequest,k.tracked) || !k.CanShoot(live))return false;
            if(at==CheckPoint.Muzzle)k.IndexShot(age);
            return true;
        }

        [HarmonyPatch(typeof(Gun),"Fire")]
        static class Trigger
        {
            static bool Prefix(Gun __instance) { return Permit(__instance,false,CheckPoint.Trigger); }
        }
        [HarmonyPatch(typeof(Gun),"FixedUpdate")]
        static class Burst
        {
            static void Prefix(Gun __instance,ref int ___ticksSinceTriggerPull,float ___queuedBullets,
                float ___fireRate,float ___lastFired,float ___fireInterval)
            {
                if(___ticksSinceTriggerPull>=2 || !Plugin.IsPod(__instance))return;
                // Refresh before the game's ammo debit as well as at the muzzle.
                // Never consume a round just because an obstacle arrived mid-burst.
                bool imminent=Time.timeSinceLevelLoad-___lastFired>___fireInterval ||
                    ___queuedBullets+Time.fixedDeltaTime*___fireRate*.01667f>=1f;
                if(!Permit(__instance,imminent,CheckPoint.Queue)) ___ticksSinceTriggerPull=2;
            }
        }
        [HarmonyPatch(typeof(Gun),"SpawnBullet")]
        static class Round
        {
            static bool Prefix(Gun __instance,float timeOffset) { return Permit(__instance,true,CheckPoint.Muzzle,timeOffset); }
        }
    }
}
