using System.Collections.Generic;
using UnityEngine;

namespace GP06
{
    // Shared by pods on this aircraft only. Test local boxes, including the
    // start of a ray. A world AABB would sweep over the gun in a bank.
    public sealed partial class Clearance : MonoBehaviour
    {
        struct Item
        {
            public Transform frame;
            public Matrix4x4 inverse;
            public Bounds local;
            public PodRig pod;
            public bool disc;
            public float scale;
            public Vector3 center;
            public float radius;
        }
        readonly List<Item> items=new List<Item>(192);
        readonly List<Renderer> visible=new List<Renderer>(192);
        readonly List<Collider> physical=new List<Collider>(128);
        Aircraft host;
        // Start and stop cues are phase-aligned across a linked set. Keep their
        // sum bounded. The game varies the loop position on each emitter,
        // so let pairs blend by power but cap the sum for coincident loops.
        readonly List<PodRig> sounding=new List<PodRig>(6);
        internal void Mix(PodRig rig,bool joined)
        {
            if(joined){
                if(sounding.Contains(rig))return;
                sounding.Add(rig);
            }else{
                if(!sounding.Remove(rig))return;
                rig.SetMix(0);
                if(sounding.Count==0){ Disconnect(); Unwatch(); }
            }
            for(int i=0;i<sounding.Count;i++)
                if(sounding[i])sounding[i].SetMix(sounding.Count);
        }
        double time = -1;
        int frame;
        Matrix4x4 reference;
        bool airframe;
        void Add(Transform t, Bounds b,bool disc=false)
        {
            Vector3 s=t.lossyScale;
            float min=Mathf.Min(Mathf.Abs(s.x),Mathf.Min(Mathf.Abs(s.y),Mathf.Abs(s.z)));
            if(!(min>.0001f) || b.size.sqrMagnitude<.00001f) return;
            var rig=t.GetComponentInParent<PodRig>();
            float radius=Vector3.Scale(b.extents,s).magnitude;
            var center=t.TransformPoint(b.center);
            if((center-transform.position).sqrMagnitude>1600) return;
            items.Add(new Item{disc=disc,frame=t,inverse=t.worldToLocalMatrix,local=b,pod=rig,center=center,radius=radius,scale=min});
            if(!rig && radius>1) airframe=true;
        }
        void Collect(Transform root)
        {
            root.GetComponentsInChildren<Renderer>(false,visible);
            foreach(var r in visible) {
                if(!r || !(r is MeshRenderer || r is SkinnedMeshRenderer) || !r.enabled) continue;
                // The two Crickets switch between visible blades and a round
                // disc. The enclosing square would cover clear fuselage
                // stations at both bottom corners. Keep every other renderer.
                if(cricket && r.name=="propDisc"){
                    var mf=r.GetComponent<MeshFilter>();
                    var relative=transform.worldToLocalMatrix*r.localToWorldMatrix;
                    var v=relative.MultiplyVector(Vector3.forward);
                    // Only substitute the known visual disc when its complete
                    // sweep is inside the always-present prop guard.
                    var c=relative.MultiplyPoint3x4(r.localBounds.center);
                    var x=relative.MultiplyVector(Vector3.right);
                    var y=relative.MultiplyVector(Vector3.up);
                    var e=r.localBounds.extents;
                    // The renderer stretches its depth while the propeller spins.
                    // Enclose that stretch separately from the radius. Retain
                    // the complete finite disc, including relative motion.
                    var offset=c-DiscCenter;
                    if(mf && mf.sharedMesh && mf.sharedMesh.name=="COIN_propdisc2" &&
                       (c-DiscCenter).sqrMagnitude<.0004f &&
                       Mathf.Abs(Vector3.Dot(v.normalized,Vector3.forward))>.9999f &&
                       Mathf.Abs(Vector3.Dot(x.normalized,y.normalized))<.0001f &&
                       e.x<1.285f && e.y<1.285f && e.z<.098f) {
                        float radius=Mathf.Max(x.magnitude*e.x,y.magnitude*e.y)*1.001f+
                            new Vector2(v.x,v.y).magnitude*e.z+new Vector2(offset.x,offset.y).magnitude;
                        float half=Mathf.Abs(x.z)*e.x+Mathf.Abs(y.z)*e.y+Mathf.Abs(v.z)*e.z+Mathf.Abs(offset.z);
                        if(radius<=1.31f && half<=.145f)continue;
                        if(radius>0 && half>0){
                            Add(transform,new Bounds(DiscCenter,2f*new Vector3(radius,radius,half)),true);
                            continue;
                        }
                    }
                }
                Add(r.transform,r.localBounds);
            }
            root.GetComponentsInChildren<Collider>(false,physical);
            foreach(var c in physical) {
                if(!c || c.isTrigger || !c.enabled)continue;
                var box=c as BoxCollider;
                if(box) { Add(c.transform,new Bounds(box.center,box.size));continue; }
                var mesh=c as MeshCollider;
                if(mesh && mesh.sharedMesh) { Add(c.transform,mesh.sharedMesh.bounds);continue; }
                var ball=c as SphereCollider;
                if(ball) { Add(c.transform,new Bounds(ball.center,Vector3.one*2*ball.radius));continue; }
                var cap=c as CapsuleCollider;
                if(cap) {
                    var size=Vector3.one*2*cap.radius;
                    size[cap.direction]=Mathf.Max(size[cap.direction],cap.height);
                    Add(c.transform,new Bounds(cap.center,size));
                }
            }
        }
        bool cricket;
        static readonly Vector3 DiscCenter=new Vector3(0,.04f,-1.89f);
        // Conservative swept volume in the in-game Cricket's coordinates.
        // Expand the radial and axial limits separately. Include tangency,
        // an origin already inside, and paths parallel to the disc plane.
        static bool PropCrossing(Vector3 point,Vector3 delta,float buffer,Vector3 halfSize,float distanceLimit)
        {
            var p=point-DiscCenter;
            float front=0,back=distanceLimit;
            float extent=halfSize.z+buffer;
            if(Mathf.Abs(delta.z)<.0000001f){
                if(Mathf.Abs(p.z)>extent+.00001f)return false;
            }else{
                float a=(-extent-p.z)/delta.z,b=(extent-p.z)/delta.z;
                front=Mathf.Max(0,Mathf.Min(a,b));back=Mathf.Max(a,b);
                if(back<front)return false;
            }
            float lateral=delta.x*delta.x+delta.y*delta.y;
            float t=lateral<1e-12f?front:Mathf.Clamp(-(p.x*delta.x+p.y*delta.y)/lateral,front,back);
            float x=p.x+t*delta.x,y=p.y+t*delta.y,radius=halfSize.x+buffer;
            return x*x+y*y<=radius*radius;
        }
        void Refresh(bool live)
        {
            double stamp=Time.fixedTimeAsDouble;
            var now=transform.localToWorldMatrix;
            if(!live && time==stamp && reference==now && frame==Time.frameCount) return;
            frame=Time.frameCount;
            reference=now;
            time=stamp;
            airframe=false;
            items.Clear();
            if(!host) host=GetComponent<Aircraft>();
            if(!host)return;
            cricket=host.definition && (host.definition.jsonKey=="COIN" || host.definition.jsonKey=="CI-22B");
            Collect(transform);
            foreach(var part in host.GetAllParts()) {
                if(part && part.gameObject.activeInHierarchy && !part.transform.IsChildOf(transform)) Collect(part.transform);
            }
            // Include the full spinning disc when its visible LOD swaps for individual blades.
            if(airframe && cricket)
                Add(transform,new Bounds(DiscCenter,new Vector3(2.62f,2.62f,.29f)),true);
            // Cover the Chicane's complete main rotor sweep throughout the
            // blur/blade LOD change. Retain every native box, including its tail.
            if(airframe && host.definition && host.definition.jsonKey=="AttackHelo1")
                Add(transform,new Bounds(new Vector3(0,2.8f,0),new Vector3(21f,3.6f,21f)));
        }

        internal string Blocker(PodRig rig,Vector3 point,Vector3 direction,float padding,float widening,bool live,float length=float.PositiveInfinity)
        {
            Refresh(live);
            if(!airframe || !host || !(direction.sqrMagnitude>.99f && direction.sqrMagnitude<1.01f))
                return "missing airframe or direction";
            for(int i=0;i<items.Count;i++){
                Item b=items[i];
                // Exclude this rig’s own meshes. Any neighboring
                // pod still counts as an obstruction.
                if(b.pod==rig && (b.frame==rig.roll || b.frame==rig.mount || b.frame==rig.head || b.frame==rig.rotor))continue;
                if(!b.frame) return "airframe changed";
                Vector3 d=b.center-point;
                float along=Vector3.Dot(d,direction);
                float margin=padding+Mathf.Max(0,along+b.radius)*widening;
                float reach=b.radius+margin;
                if(along > length+reach || along < -reach || d.sqrMagnitude-along*along>reach*reach) continue;
                var o=b.inverse.MultiplyPoint3x4(point);
                if(b.disc){
                    if(PropCrossing(o,b.inverse.MultiplyVector(direction),margin/b.scale,b.local.extents,length))return "propeller sweep";
                    continue;
                }
                var box=b.local;
                box.Expand(2*margin/b.scale);
                var localDir=b.inverse.MultiplyVector(direction);
                float distance;
                if(box.Contains(o) || (box.IntersectRay(new Ray(o,localDir),out distance) &&
                    distance<=length*localDir.magnitude)) return b.frame.name;
            }
            return null;
        }
    }
}
