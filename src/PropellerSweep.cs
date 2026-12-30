using UnityEngine;

namespace GP06
{
    public sealed partial class Clearance
    {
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
                // Mechanical movement tests a finite segment. Only a line
                // of fire extends indefinitely beyond the muzzle.
                front=Mathf.Max(0,Mathf.Min(a,b));
                back=Mathf.Min(distanceLimit,Mathf.Max(a,b));
                if(back<front)return false;
            }
            float lateral=delta.x*delta.x+delta.y*delta.y;
            float t=lateral<1e-12f?front:Mathf.Clamp(-(p.x*delta.x+p.y*delta.y)/lateral,front,back);
            float x=p.x+t*delta.x,y=p.y+t*delta.y,radius=halfSize.x+buffer;
            return x*x+y*y<=radius*radius;
        }
    }
}
