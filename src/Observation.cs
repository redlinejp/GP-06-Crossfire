using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;

namespace GP06
{
    public sealed partial class PodRig
    {
        // Only accepted shots produce feedback. Use the native bullet just appended
        // by this gun so linked pods never observe one another's trajectories.
        [HarmonyPatch(typeof(BulletSim),"AddBullet")]
        static class Launched
        {
            static void Postfix(BulletSim __instance,Gun ___gun,Transform muzzle,List<BulletSim.Bullet> ___bullets)
            {
                if(!___gun || !Plugin.IsPod(___gun))return;
                Plugin.Observe(__instance,___gun);
                var k=___gun.GetComponentInParent<PodRig>();
                if(k && k.barrel==___gun && k.exit==muzzle && k.owner && k.roll && ___bullets.Count!=0)
                {
                    k.ObserveRound(___bullets[___bullets.Count-1]);
                    if(k.Chicane){
                        if(k.automatic)k.autoRound=Time.timeAsDouble;
                        else k.ManualShot=true;
                    }
                    k.ReleaseCase();
                }
            }
        }
    }
}
