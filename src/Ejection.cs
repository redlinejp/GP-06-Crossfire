using UnityEngine;
using UnityEngine.Rendering;

namespace GP06
{
    public sealed partial class PodRig
    {
        // Only visual effects. No physics objects, weapon state changes or extra audio.
        public Mesh casing;
        public Material brass;
        int ejected, drawn;
        CaseBatch cases;
        // Centered on the rolling opening between the two fixed collars.
        // The release camera test checks this against the exported port.
        const float Bay=-.0675f, Drop=.183f, Life=.44f;
        const int Slots=32;  // More than one visual lifetime of continuous fire.
        struct Empty
        {
            public double time;
            public Quaternion facing;
            public Vector3 normal,exitSpeed,drift,tumble;
            public float rate, outwardSpeed;
            public bool stub;
        }
        sealed class CaseBatch
        {
            public readonly Empty[] live=new Empty[Slots];
            public readonly Matrix4x4[] poses=new Matrix4x4[Slots];
            public int tail, count;
            public void Reset(){count=0;tail=0;}
        }

        // Rings go from the base, over the rim, down the drawn wall and
        // back into the open neck. Palette slots belong to this mod only.
        const float MouthInside=.025f*.5f;
        const float MouthOutside=.0136f;
        internal static Mesh CaseMesh(int first)
        {
            const int n=18;
            float[] z={-.058f,-.058f,-.054f,-.053f,-.051f,-.050f,.043f,.051f,.058f,.058f,.032f,.032f};
            float[] r={0,.0156f,.0156f,.0137f,.0137f,.0155f,.0149f,MouthOutside,MouthOutside,MouthInside,.0128f,0};
            int[] band={1,0,1,2,1,0,1,0,1,2,2};
            var v=new Vector3[n*2*band.Length];
            var normals=new Vector3[v.Length];
            var uv=new Vector2[v.Length];
            // Single fan triangles close the internal floor and base without slivers.
            var t=new int[n*6*(band.Length-1)];
            int j=0;
            for(int b=0;b<band.Length;b++)for(int i=0;i<n;i++){
                float a=(2*Mathf.PI/n)*i,c=Mathf.Cos(a),s=Mathf.Sin(a);
                int here=b*2*n+i, next=b*2*n+(i+1)%n;
                float dz=z[b+1]-z[b], dr=r[b+1]-r[b];
                normals[here]=normals[here+n]=new Vector3(dz*c,dz*s,-dr).normalized;
                uv[here]=uv[here+n]=new Vector2((first+band[b]+.5f)/(first+3),.5f);
                v[here]=new Vector3(c*r[b],s*r[b],z[b]);
                v[here+n]=new Vector3(c*r[b+1],s*r[b+1],z[b+1]);
                if(r[b]>0){t[j++]=here;t[j++]=next;t[j++]=next+n;}
                if(r[b+1]>0){t[j++]=here;t[j++]=next+n;t[j++]=here+n;}
            }
            var m=new Mesh {name="GP-06 empty",vertices=v,normals=normals,uv=uv,triangles=t};
            m.RecalculateBounds();m.UploadMeshData(true);
            return m;
        }

        // This event occurs once per accepted round, after the trigger gate.
        // Link Guns, short taps, empty and masked pods all use the same event.
        void ReleaseCase()
        {
            if(cases==null)cases=new CaseBatch();
            var batch=cases;
            batch.live[batch.tail]=NextCase(roll.localRotation);
            ejected++;
            batch.tail=(batch.tail+1)%Slots;
            if(batch.count<Slots)batch.count++;
        }

        // Predict the same next visual used by ReleaseCase, including its tumble.
        Empty NextCase(Quaternion tilt)
        {
            // Keep high-side drops close to the pylon instead of throwing
            // them up through a wing. Keep the original low-angle animation.
            bool stub=Chicane || (tilt*Vector3.down).y>-.5f;
            var q=stub?tilt:mount.rotation*tilt;
            var outward=q*Vector3.down;
            var body=owner.transform;
            var down=-body.up;
            var velocity=owner.rb?owner.rb.linearVelocity:Vector3.zero;
            float slip=Mathf.Min(150,velocity.magnitude);
            // Reverse mounts still trail with the parent aircraft, even in a hover.
            var aft=slip>2?-velocity.normalized:-body.forward;
            // Start along the slot normal, then trail below the aircraft.
            // Store the departure axes so a later roll cannot move old cases.
            float a=(ejected+1)*2.399963f+Mathf.Abs(GetInstanceID()%67);
            float x=Mathf.Sin(a),y=Mathf.Cos(a),w=Mathf.Sin(3.17f*a);
            if(stub){
                down=mount.InverseTransformDirection(down);
                aft=mount.InverseTransformDirection(-body.forward);
            }
            return new Empty{
                time=Time.fixedTimeAsDouble, facing=q, normal=outward,
                stub=stub, outwardSpeed=4.6f+.22f*y,
                exitSpeed=outward*(4.6f+.32f*y)+q*new Vector3(.56f*w,0,-.64f+.26f*x),
                drift=down*((stub?3.2f:2.4f)+.37f*x)+aft*(.9f+slip*.139f+.55f*w),
                tumble=q*new Vector3(x,.57f*y,w*.45f).normalized, rate=920+395*y+225*w
            };
        }

        Vector3 Offset(Empty e,float t)
        {
            float delay=Mathf.Max(0,t-.009f);
            float trail=delay-.08f*(1-Mathf.Exp(-12.5f*delay));
            if(!e.stub)return e.normal*Drop+e.exitSpeed*(t/(1+1.85f*t))+e.drift*trail+Physics.gravity*(.5f*t*t);
            const float lane=.150f;
            float reach=Drop+lane*(1-Mathf.Exp(-e.outwardSpeed*t/lane));
            return mount.rotation*(e.normal*reach+e.drift*trail+Vector3.down*(4.905f*t*t));
        }

        // Cache the union of the three fixed adapter meshes at the port.
        // Expand for the rim, half-degree quantization and edge tolerances.
        static readonly bool[] covered=new bool[360];
        static int adapterLevels;
        internal static void RegisterBridge(Vector3[] v,int[] index,int level)
        {
            if((adapterLevels & (1<<level))!=0)return;
            var mouth=new Vector3[360];
            for(int k=0;k<360;k++)mouth[k]=Roll(k)*Vector3.down*Drop;
            for(int j=0;j<index.Length;j+=3){
                var u=v[index[j]];var w=v[index[j+1]];var q=v[index[j+2]];
                var lo=Vector3.Min(u,Vector3.Min(w,q));
                var hi=Vector3.Max(u,Vector3.Max(w,q));
                if(lo.z>Bay+.064f || hi.z<Bay-.064f)continue;
                for(int k=0;k<360;k++){
                    var pt=mouth[k];
                    float x=pt.x-Mathf.Clamp(pt.x,lo.x,hi.x);
                    float y=pt.y-Mathf.Clamp(pt.y,lo.y,hi.y);
                    if(x*x+y*y<.0275f*.0275f)covered[k]=true;
                }
            }
            adapterLevels|=1<<level;
        }
        string CaseBlocker(Quaternion tilt)
        {
            // The fixed saddle is part of our own mesh and excluded from
            // aircraft bounds. Reserve its bridge above the slot, including
            // the case rim and the least-detailed adapter's edge tolerance.
            var down=tilt*Vector3.down;
            int slot=Mathf.RoundToInt(Mathf.Atan2(down.x,-down.y)*Mathf.Rad2Deg);
            if(adapterLevels!=7 || covered[(slot+360)%360])return "saddle over port";
            var e=NextCase(tilt);
            var anchor=mount.TransformPoint(new Vector3(0,0,Bay));
            var prev=Offset(e,0);
            // Enclose the tumbling case and the curvature between samples.
            // Tight steps at the mouth where the lateral velocity changes fastest.
            for(int i=1;i<=12;i++){
                float t=i<=4 ? .01f*i : .04f+.05f*(i-4);
                var next=Offset(e,t);
                var step=next-prev;
                float length=step.magnitude;
                if(!(length>0f) || guard.Blocker(this,anchor+prev,step/length,
                    i<=4?.066f:.085f,0f,false,length)!=null)return "case path";
                prev=next;
            }
            return null;
        }

        void DrawCases(Camera view,float halfHeight)
        {
            drawn=0;
            if(cases==null || cases.count==0 || !brass || !casing || !owner)return;
            var batch=cases;
            double stamp=Time.timeAsDouble;
            var anchor=roll.TransformPoint(new Vector3(0,0,Bay));
            // The moving anchor follows the player's floating origin. The
            // individual cases separate immediately and fall under gravity.
            int n=0;
            for(int k=0;k<batch.count;k++){
                Empty e=batch.live[(batch.tail-1-k+Slots)%Slots];
                float t=Mathf.Max(0,(float)(stamp-e.time));
                if(t>=Life){batch.count=k;break;}
                if(halfHeight>28)continue;
                float delay=Mathf.Max(0,t-.009f);
                var tilt=Quaternion.AngleAxis(delay*e.rate,e.tumble)*e.facing;
                if(e.stub)tilt=mount.rotation*tilt;
                var center=anchor+Offset(e,t);
                var size=Vector3.one*Mathf.Clamp01((Life-t)/.065f);
                batch.poses[n++]=Matrix4x4.TRS(center,tilt,size);
            }
            if(n==0)return;
            int layer=roll.gameObject.layer;
            if(brass.enableInstancing){
                #pragma warning disable 0618
                Graphics.DrawMeshInstanced(casing,0,brass,batch.poses,n,null,ShadowCastingMode.Off,false,layer,view,LightProbeUsage.Off,null);
                #pragma warning restore 0618
            }else{
                for(int i=0;i<n;i++)Graphics.DrawMesh(casing,batch.poses[i],brass,layer,view,0,null,ShadowCastingMode.Off,false,null,LightProbeUsage.Off,null);
            }
            drawn=n;
        }
    }
}
