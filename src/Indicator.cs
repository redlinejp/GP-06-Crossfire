using UnityEngine;

namespace GP06
{
    public sealed partial class Clearance
    {
        // Use the same transient action report as the game's turret. Aggregate
        // by weapon station so a six-pod loadout does not send six notices.
        sealed class Notice
        {
            internal WeaponStation group;
            internal double pressed=-1;
            double lastLock=-10, nextTrack, nextBlock;
            bool selected, empty, parked;
            int reported;
            // A handful of one-time, local BepInEx messages distinguish a
            // parked pod, a blocked track and a real shot after a flight.
            void Report(int flag,string status)
            {
                if((reported&flag)!=0)return;
                reported|=flag;
                Plugin.ChicaneStatus(group.WeaponInfo.shortName,status);
            }
            double lastShot=-10, sinceBlocked=-1, nextLimit;

            internal void Clear()
            {
                group=null;pressed=-1;lastLock=-10;nextBlock=nextTrack=0;
                selected=empty=parked=false;reported=0;
                lastShot=-10;sinceBlocked=-1;nextLimit=0;
            }
            void Show(string message)
            {
                AircraftActionsReport.i.ReportText(group.WeaponInfo.shortName+" "+message,2.5f);
            }
            internal void Refresh(Clearance guard,bool backwards,double now)
            {
                WeaponStation live=null;
                bool aligned=false,moving=false,limited=false,locked=false;
                bool chicane=false,gear=false,blocked=false,following=false,fired=false,manualShot=false;
                for(int i=0;i<guard.sounding.Count;i++){
                    var p=guard.sounding[i];
                    if(!p || !p.barrel || !p.isActiveAndEnabled || p.Group==null ||
                        Plugin.IsRear(p.barrel)!=backwards)continue;
                    live=p.Group;
                    if(p.HasAutoLock)locked=true;
                    if(p.LiningUp)moving=true;
                    if(p.OutsideArc)limited=true;
                    if(p.ManualReady)aligned=true;
                    if(p.Chicane){
                        chicane=true;
                        gear|=p.Parked;
                        manualShot|=p.ManualShot;
                        blocked|=p.AutoLimited;
                        following|=p.Following;
                        fired|=p.FiredAuto(now);
                    }
                }
                if(live!=group){Clear();group=live;}
                if(group==null || !group.WeaponInfo)return;
                bool pilot=group==guard.controls.currentWeaponStation;
                if(chicane){
                    if(gear)Report(1,"gear interlock");
                    else Report(2,"gear up");
                    if(pilot)Report(4,"selected for manual fire");
                    if(blocked && !following && !pilot && CombatHUD.i.turretAutoControl)Report(8,"no clear automatic firing arc");
                    if(manualShot)Report(16,"manual round fired");
                    if(fired)Report(32,"automatic round fired");
                }
                if(group.Ammo<=0){
                    if(!empty || (pilot && !selected))Show("out of ammunition");
                    empty=true;selected=pilot;return;
                }
                empty=false;
                if(gear && guard.host && !guard.host.IsLanded()){
                    if(!parked || pilot && !selected)Show("parked - retract gear");
                    parked=true;selected=pilot;sinceBlocked=-1;return;
                }
                if(pilot && (!selected || parked))Show("selected for manual fire");
                selected=pilot;
                parked=false;
                if(!pilot && CombatHUD.i.turretAutoControl && fired){
                    if(now-lastShot>3)Show("auto firing");
                    lastShot=now;nextTrack=now+8;
                }
                if(!pilot && CombatHUD.i.turretAutoControl && !following && blocked && now-lastShot>3){
                    if(sinceBlocked<0)sinceBlocked=now;
                    if(now-sinceBlocked>.8 && now>=nextLimit){
                        Show("no clear firing arc");
                        nextLimit=now+12;
                    }
                }else sinceBlocked=-1;
                if(!pilot && locked && CombatHUD.i.turretAutoControl){
                    if(now-lastLock>2 && now>=nextTrack){
                        Show("auto tracking");
                        nextTrack=now+8;
                    }
                    lastLock=now;
                }
                if(pressed<0 || now-pressed>.15 || aligned || now<nextBlock)return;
                if(!pilot && guard.triggerStation!=guard.controls.currentWeaponStation)return;
                if(group.SafetyIsOn(guard.host))return;
                if(moving)Show("aligning");
                else if(limited)Show(chicane?"outside arc - clear target to center":"target outside arc");
                else Show("fire inhibited");
                nextBlock=now+3;
            }
        }
        readonly Notice forward=new Notice(), rear=new Notice();
        void LateUpdate()
        {
            if(!controls || !host || host.disabled || !host.LocalSim || !CombatHUD.i ||
               CombatHUD.i.aircraft!=host || !AircraftActionsReport.i ||
               !GameManager.flightControlsEnabled || GameManager.gameState!=GameState.SinglePlayer)return;
            var now=Time.timeAsDouble;
            forward.Refresh(this,false,now);
            rear.Refresh(this,true,now);
        }
    }

    public sealed partial class PodRig
    {
        double blockedUntil, autoRound=-10;
        internal void NoClearTarget(){blockedUntil=Time.timeAsDouble+.3;}
        internal bool ManualShot {get; private set;}
        internal bool Parked {get{return mask=="gear parked";}}
        internal bool AutoLimited {get{return automatic && Time.timeAsDouble<blockedUntil;}}
        internal bool Following {get{return tracking && tracked;}}
        internal bool FiredAuto(double now){return now-autoRound<.25 && now>=autoRound;}
        internal WeaponStation Group {get{return station;}}
        internal bool HasAutoLock {get{return automatic && ready && contact && contact==tracked && dwell>LockTime+(Chicane?.25f:0f);}}
        internal bool LiningUp {get{return mask=="moving";}}
        internal bool OutsideArc {get{return mask=="travel limit" || mask=="wing control travel" || mask=="gear door travel" || mask=="wing clearance";}}
        internal bool ManualReady {get{return !automatic && ready && mask==null && !barrel.Safety && barrel.GetAmmoLoaded()>0;}}
    }
}
