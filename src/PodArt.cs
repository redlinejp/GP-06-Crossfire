using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GP06
{
    // Baked from the local Blender scene. The pod meshes and paint maps
    // are shared by all instances. Their transforms are separate per pod.
    internal sealed class PodArt : IDisposable
    {
        internal static readonly Vector3 Saddle = new Vector3(0,-.2912f,.065f);
        // Reverse the complete model around the station in the pylon's frame.
        // Both variants share the same textures, atlas, geometry and animation.
        internal static Quaternion Orientation(bool rear)
        {
            return rear ? new Quaternion(0,1,0,0) : Quaternion.identity;
        }
        internal static Vector3 Seat(bool rear) { return Orientation(rear)*Saddle; }
        internal static readonly Vector3 Pivot = new Vector3(0,-.093f,.4864f);
        // Measured upper bore at the forward lip, common to every LOD.
        // PodRig indexes the four tubes to this station at shot time.
        internal static readonly Vector3 Tip = new Vector3(0,.038f,1.3341f);
        readonly Mesh[] meshes = new Mesh[12];
        Material material, flare;
        Texture2D color, gloss, caseColor, caseFinish;
        Mesh casing;
        Material brass;

        static Texture2D Stripe(string label,bool linear,params Color32[] samples)
        {
            var map=new Texture2D(samples.Length,1,TextureFormat.RGBA32,false,linear){
                name=label,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };
            map.SetPixels32(samples);
            map.Apply(false,true);
            return map;
        }

        // Both maps are original, authored in the rolling pod's own UV space.
        // One shared material covers all four groups at all three distances.
        static Texture2D Map(BinaryReader input, bool linear)
        {
            int w=input.ReadInt32(),h=input.ReadInt32();
            if(w!=(linear?1024:2048)||h!=w/2)throw new InvalidDataException("GP06 atlas size");
            int size=checked(w*h*4);
            var texels=input.ReadBytes(size);
            if(texels.Length!=size)throw new EndOfStreamException("GP06 finish");
            var map = new Texture2D(w,h,TextureFormat.RGBA32,true,linear) {
                name = linear ? "Crossfire finish" : "Crossfire paint",
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp,
                anisoLevel=4
            };
            try {
                map.SetPixelData<byte>(texels,0);
                map.Apply(true,true);
                return map;
            }catch{Object.Destroy(map);throw;}
        }
        void Read()
        {
            using(var data = typeof(PodArt).Assembly.GetManifestResourceStream("GP06.Pod"))
            using(var zip = new GZipStream(data,CompressionMode.Decompress))
            using(var r = new BinaryReader(new BufferedStream(zip,65536)))
            using(var surface=typeof(PodArt).Assembly.GetManifestResourceStream("GP06.Paint"))
            using(var compressed=new GZipStream(surface,CompressionMode.Decompress))
            using(var skin=new BinaryReader(new BufferedStream(compressed,65536))) {
                if(r.ReadUInt32()!=0x52365047 || skin.ReadUInt32()!=0x31463647)throw new InvalidDataException("GP06 signature");
                int count=r.ReadInt32();
                if(count!=16 || r.ReadBytes(count*5).Length!=count*5)throw new InvalidDataException("GP06 palette");
                color=Map(skin,false); gloss=Map(skin,true);
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if(!shader || !shader.isSupported) throw new InvalidOperationException("No lit material");
                material = new Material(shader){name="GP-06 enamel and steel"};
                material.SetTexture("_BaseMap",color);
                material.SetTexture("_MetallicGlossMap",gloss);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
                material.SetFloat("_Smoothness",1);
                casing=PodRig.CaseMesh(0);
                caseColor=Stripe("GP-06 brass",false,new Color32(204,139,60,255),new Color32(240,191,102,255),new Color32(58,33,15,255));
                caseFinish=Stripe("GP-06 brass finish",true,new Color32(177,0,0,163),new Color32(195,0,0,184),new Color32(108,0,0,98));
                brass=new Material(material){name="GP-06 spent cases",enableInstancing=SystemInfo.supportsInstancing};
                brass.SetTexture("_BaseMap",caseColor);
                brass.SetTexture("_MetallicGlossMap",caseFinish);
                ReadLevel(r,skin,0);
                using(var lod=typeof(PodArt).Assembly.GetManifestResourceStream("GP06.LOD"))
                using(var archive=new GZipStream(lod,CompressionMode.Decompress))
                using(var reduced=new BinaryReader(new BufferedStream(archive,65536))) {
                    if(reduced.ReadUInt32()!=0x52365047)throw new InvalidDataException("Distance mesh signature");
                    ReadLevel(reduced,skin,1);
                    ReadLevel(reduced,skin,2);
                    if(skin.BaseStream.ReadByte()!=-1)throw new InvalidDataException("Unexpected GP06 finish data");
                }
            }
        }
        void ReadLevel(BinaryReader r,BinaryReader skin,int level)
        {
            for(int i=0;i<4;i++) {
                int nv=r.ReadInt32(), ni=r.ReadInt32();
                if(skin.ReadInt32()!=nv || nv<3 || nv>65534 || ni<3 || ni%3!=0 || ni>1000000) throw new InvalidDataException("GP06 geometry");
                var v=new Vector3[nv]; var normal=new Vector3[nv];
                var uv=new Vector2[nv]; var index=new int[ni];
                for(int k=0;k<nv;k++) {
                    v[k]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    normal[k]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    if(r.ReadByte()>=16)throw new InvalidDataException("GP06 paint index");
                    uv[k]=new Vector2(skin.ReadUInt16()/65535f,skin.ReadUInt16()/65535f);
                }
                for(int k=0;k<ni;k++) index[k]=r.ReadInt32();
                var m=meshes[4*level+i]=new Mesh();
                m.name="GP-06 "+new[]{"adapter","slotted shell","cradle","rotor"}[i];
                m.vertices=v; m.normals=normal; m.uv=uv; m.triangles=index;
                if(i==0)PodRig.RegisterBridge(v,index,level);
                m.RecalculateBounds();
                if(level>0) m.bounds=meshes[i].bounds;
                m.UploadMeshData(true);
            }
        }
        Transform Part(int i, Transform parent, Vector3 offset)
        {
            var ob=new GameObject(meshes[i].name);
            ob.layer=parent.gameObject.layer;
            ob.transform.SetParent(parent,false);
            ob.transform.localPosition=offset;
            ob.AddComponent<MeshFilter>().sharedMesh=meshes[i];
            ob.AddComponent<MeshRenderer>().sharedMaterial=material;
            return ob.transform;
        }
        internal void Build(PodRig rig, Gun g, Transform muzzle)
        {
            Read();
            rig.levels=meshes;
            rig.brass=brass;
            rig.casing=casing;
            rig.barrel=g;
            rig.exit=muzzle;
            rig.mount=Part(0,rig.transform,Saddle);
            rig.roll=Part(1,rig.mount,Vector3.zero);
            rig.head=Part(2,rig.roll,Pivot);
            // Only the barrel cluster rotates about local Z.
            // A sibling gun and muzzle stay aligned with the swing pivot.
            rig.rotor=Part(3,rig.head,Vector3.zero);
            PodRig.Spin.SetValue(g,rig.rotor);
            g.transform.SetParent(rig.head,false);
            g.transform.localPosition=Vector3.zero;
            g.transform.localRotation=Quaternion.identity;
            muzzle.localPosition=Tip;
            muzzle.localRotation=Quaternion.identity;
        }
        // Configure only the cloned local flash. Keep the native trigger,
        // texture animation, pulse timing and separate smoke emitter.
        internal void FocusFlash(ParticleSystem flash)
        {
            var main=flash.main;
            main.startSpeed=new ParticleSystem.MinMaxCurve(1.25f,2.15f);
            main.startSize=new ParticleSystem.MinMaxCurve(.235f,.32f);
            var shape=flash.shape;
            shape.angle=1.5f;
            // Retain the T/A-30's source clearance in front of the visible
            // end. The GP-06's actual shot socket is flush with the tube.
            shape.position=new Vector3(0,0,.03165f);
            var view=flash.GetComponent<ParticleSystemRenderer>();
            view.lengthScale=1.6f;
            view.maxParticleSize=1.45f;
            // A shorter depth fade keeps the intersection legible. All pods
            // in this catalog share the private copy, including at rearm.
            if(view.sharedMaterial && view.sharedMaterial.HasProperty("_SoftParticleFadeParams")){
                flare=new Material(view.sharedMaterial){name="GP-06 muzzle flash"};
                const float fade=.20f;
                flare.SetFloat("_SoftParticlesFarFadeDistance",fade);
                flare.SetVector("_SoftParticleFadeParams",new Vector4(0,1/fade,0,0));
                view.sharedMaterial=flare;
            }
        }
        public void Dispose()
        {
            if(flare) Object.Destroy(flare);
            if(brass) Object.Destroy(brass);
            if(casing) Object.Destroy(casing);
            if(caseColor) Object.Destroy(caseColor);
            if(caseFinish) Object.Destroy(caseFinish);
            if(material) Object.Destroy(material);
            if(color) Object.Destroy(color);
            if(gloss) Object.Destroy(gloss);
            foreach(var mesh in meshes) if(mesh) Object.Destroy(mesh);
        }
    }
}
