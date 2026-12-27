using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace ShelterVR.G1B
{
    // PlayerChild inherits a fixed rigidbody step. Only its visual child is
    // borrowed for the bounded eye draws, on the same clock as the mother.
    internal sealed class CubViews
    {
        private sealed class Target
        {
            internal Behaviour actor;
            internal Transform root, parent, graphics;
            internal Rigidbody body;
            internal Vector3 previous, current, before, local;
            internal Quaternion previousRotation, currentRotation, saved;
            internal int last=-1, generation, tick, pending=-1;
            internal bool rotate, move, borrowed;

            internal void Apply(ref Timeline.Sample sample)
            {
                if(!actor || !actor.enabled || !actor.gameObject.active || !graphics || !body ||
                    body.isKinematic || (int)body.interpolation!=0 || graphics.parent!=root || root.parent!=parent)
                {
                    last=-1;
                    return;
                }
                Vector3 now=root.position;
                Quaternion angle=graphics.localRotation;
                int advance=sample.fixedCount-tick;
                bool sameRun=sample.frame==last+1 && sample.generation==generation && advance>=0;
                if(!sameRun || advance>0)
                {
                    // Multi-tick catch-up has a last completed translation.
                    // GrytMovement publishes its facing only in Update.
                    previous=advance==1 ? current : before;
                    previousRotation=currentRotation;
                    move=sameRun && (advance==1 || pending==sample.fixedCount) &&
                        Vector3.Distance(previous,now)<.3f;
                    rotate=move && advance==1 && Quaternion.Angle(previousRotation,angle)<30f;
                }
                else
                {
                    // Preserve scripted edits and frame-driven facing.
                    if(current!=now)move=rotate=false;
                    if(!currentRotation.Equals(angle))rotate=false;
                }
                tick=sample.fixedCount;
                current=now;
                currentRotation=angle;
                last=sample.frame;
                generation=sample.generation;
                if(sample.fraction>=1f)return;
                bool translate=move && previous!=now;
                bool turn=rotate && !previousRotation.Equals(angle);
                if(!translate && !turn)return;
                local=graphics.localPosition;
                saved=angle;
                borrowed=true;
                if(translate) graphics.position+=Vector3.Lerp(previous,now,sample.fraction)-now;
                if(turn) graphics.localRotation=Quaternion.Slerp(previousRotation,angle,sample.fraction);
            }
        }

        private readonly Target[] targets;
        private int edits;

        internal CubViews(Assembly game)
        {
            UnityEngine.Object[] actors=UnityEngine.Object.FindObjectsOfType(game.GetType("PlayerChild",true));
            targets=new Target[actors.Length];
            int count=0;
            foreach(Behaviour actor in actors)
            {
                Transform t=actor.transform, g=t.Find("_graphics");
                if(!g || !t.rigidbody || !g.Find("_animation") || g.GetComponentsInChildren(typeof(Collider)).Length!=0)continue;
                targets[count++]=new Target{actor=actor,root=t,parent=t.parent,body=t.rigidbody,graphics=g};
            }
            Evidence.Write("cub presentation eligible={0} found={1}",count,actors.Length);
        }

        internal void BeforeTick(int tick)
        {
            foreach(Target t in targets)if(t!=null && t.root && tick>t.tick+1)
            {
                t.pending=tick;
                t.before=t.root.position;
            }
        }
        internal void Apply(ref Timeline.Sample sample)
        {
            foreach(Target t in targets)if(t!=null)
            {
                t.Apply(ref sample);
                if(t.borrowed)++edits;
            }
        }
        internal void Restore()
        {
            foreach(Target t in targets)if(t!=null && t.borrowed)
            {
                t.borrowed=false;
                if(t.graphics && t.graphics.parent==t.root)
                {
                    t.graphics.localPosition=t.local;
                    t.graphics.localRotation=t.saved;
                }
            }
        }
        internal void Finish(){ Evidence.Write("cub presentation model adjustments={0}",edits); }
    }

    // Synthetic routes only. Sample at the same boundary as the visible pair.
    internal sealed class CubTrace
    {
        private struct Record
        {
            public int frame, tick, id;
            public Vector3 root, model, shown, bone;
            public Quaternion rotation, displayed, joint;
            public float distance;
            public bool visible;
        }
        private readonly Record[] samples = new Record[90000];
        private int used, differences;
        private readonly Transform[] roots, models, joints;
        private readonly SkinnedMeshRenderer[] skins;
        internal CubTrace(Assembly game)
        {
            UnityEngine.Object[] actors=UnityEngine.Object.FindObjectsOfType(game.GetType("PlayerChild",true));
            if(actors.Length!=5)throw new InvalidOperationException("Expected five cubs");
            roots=new Transform[5]; models=new Transform[5]; joints=new Transform[5]; skins=new SkinnedMeshRenderer[5];
            for(int i=0;i<5;i++)
            {
                Transform t=roots[i]=((Component)actors[i]).transform;
                Transform g=models[i]=t.Find("_graphics");
                Animation anim=g.Find("_animation").animation;
                SkinnedMeshRenderer skin=skins[i]=(SkinnedMeshRenderer)g.GetComponentInChildren(typeof(SkinnedMeshRenderer));
                Transform[] bones=skin.bones;
                joints[i]=bones[bones.Length/2];
                Evidence.Write("cub slot={0} id={1} joint={2} bones={3} rb={4} animation={5} physics={6} culling={7} collisions={8}",
                    i,t.GetInstanceID(),joints[i].name,bones.Length,t.rigidbody.interpolation,anim.name,anim.animatePhysics,anim.cullingType,g.GetComponentsInChildren(typeof(Collider)).Length);
            }
        }
        internal void Before(ref Timeline.Sample r)
        {
            for(int i=0;i<5;i++) {
                if(used>=samples.Length)throw new InvalidOperationException("Cub coverage exhausted");
                samples[used++]=new Record{frame=r.frame,tick=r.fixedCount,id=i,root=roots[i].position,model=models[i].position,
                    rotation=models[i].rotation, joint=joints[i].localRotation,bone=joints[i].localPosition,visible=skins[i].isVisible,
                    distance=Vector3.Distance(r.origin,models[i].position)};
            }
        }
        internal void Check(int stage)
        {
            for(int i=0;i<5;i++) {
                int k=used-5+i;
                Record a=samples[k];
                if(stage==0) {
                    samples[k].shown=models[i].position; samples[k].displayed=models[i].rotation;
                } else if(!roots[i].position.Equals(a.root) || !joints[i].localRotation.Equals(a.joint) ||
                    !joints[i].localPosition.Equals(a.bone) ||
                    !(stage==3?a.model:a.shown).Equals(models[i].position) ||
                    !(stage==3?a.rotation:a.displayed).Equals(models[i].rotation)) ++differences;
            }
        }
        private static string Vec(Vector3 a){return string.Format(System.Globalization.CultureInfo.InvariantCulture,"{0:R},{1:R},{2:R}",a.x,a.y,a.z);}
        private static string Rot(Quaternion q){return Vec(new Vector3(q.x,q.y,q.z))+","+q.w.ToString("R",System.Globalization.CultureInfo.InvariantCulture);}
        internal void Finish(string dir)
        {
            Evidence.Write("cub samples={0} changed={1}",used,differences);
            using(var f=new StreamWriter(Path.Combine(dir,"cubs.csv"))) {
                f.WriteLine("frame,tick,id,visible,d,rx,ry,rz,mx,my,mz,sx,sy,sz,qx,qy,qz,qw,dx,dy,dz,dw,jx,jy,jz,jw,bx,by,bz");
                for(int i=0;i<used;i++) {
                    Record a=samples[i];
                    f.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11}",a.frame,a.tick,a.id,a.visible?1:0,
                        a.distance.ToString("R",System.Globalization.CultureInfo.InvariantCulture),Vec(a.root),Vec(a.model),Vec(a.shown),Rot(a.rotation),Rot(a.displayed),Rot(a.joint),Vec(a.bone));
                }
            }
        }
    }
}
