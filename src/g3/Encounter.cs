using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using Obj=UnityEngine.Object;
namespace ShelterVR.G1B
{
    // Offline only. Relocate the family to the two approaches, then let
    // stock movement, attacks, food handling and level scripts run.
    public static class Encounter
    {
        const BindingFlags Fields = BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        static Component mom, prey, end;
        static IList kids;
        static GameObject frog;
        static Animation anim;
        static int first, next, eat, log, arrival, tick, presses;
        static bool pressed, started, food, released, carried, resumed, complete, cub;
        static int dropped, jumps, queries;
        static float lateral, forward, travel, maxTime;
        static Vector3 previous;
        internal static bool Active;
        internal static bool Scripted;
        static object Read(Component c,string field){return c.GetType().GetField(field, Fields).GetValue(c);}
        static Vector3 Floor(Vector3 p) {
            Ray r=new Ray(p+Vector3.up*12, Vector3.down);
            foreach(RaycastHit h in Physics.RaycastAll(r, 40,1<<10))
                if (h.collider.name=="ground01")return h.point+Vector3.up*.25f;
            return p;
        }
        static void Place(Vector3 point, Vector3 dir) {
            dir.y=0;dir.Normalize();
            for(int i=-1;i<5;i++){
                Component c=i<0?mom:(Component)kids[i];
                c.transform.position=Floor(point-dir*(i+1)*1.4f);
                c.rigidbody.velocity=Vector3.zero;
            }
            Evidence.Write("encounter placement tick={0} mother={1} target={2} cubs={3}",tick,mom.transform.position,dir,kids.Count);
        }
        internal static void Begin(Assembly game,int count) {
            if(Environment.GetEnvironmentVariable("SHELTERVR_ENCOUNTER")!="1")return;
            Active=true;
            first=count;
            Time.captureFramerate=60;
            mom=(Component)Obj.FindObjectsOfType(game.GetType("PlayerPhysics"))[0];
            kids=(IList)mom.GetType().GetMethod("get_Children",Fields).Invoke(mom,null);
            frog=GameObject.Find("/10_Hunt/Frog_01/Frog");
            prey=frog.GetComponent("Frog");
            previous=frog.transform.position;
            end=(Component)Obj.FindObjectsOfType(game.GetType("LevelTrigger"))[0];
            anim=(Animation)Read(end,"_animation");
            Evidence.Write("encounter frog={0} tag={1} trigger={2} end={3} level={4} clip={5}",previous,frog.tag,frog.collider.isTrigger,end.collider.bounds,Read(end,"_loadLevel"),anim.clip.length);
        }
        public static bool Press(KeyCode k) {return Active && (int)k==330 && pressed;}
        internal static float Axis(string name) {
            if(name=="X Axis")return lateral;
            if(name=="Y Axis")return forward;
            if(name=="Move Axis" && log==0)return 1;
            return 0;
        }
        static void Aim(Vector3 d) {
            d.y=0;d.Normalize();
            Vector3 f=Camera.main.transform.forward; f.y=0;f.Normalize();
            forward=-Vector3.Dot(d,f);lateral=Vector3.Dot(d,Vector3.Cross(Vector3.up,f));
        }
        internal static bool Frame(int count) {
            tick=count-first;
            pressed=false;
            if(Application.loadedLevelName!="01_Forest"){
                if(arrival++==0)Evidence.Write("encounter loaded={0} tick={1} max={2} food={3}",Application.loadedLevelName,tick,maxTime,food);
                if(arrival==20)Evidence.Write("encounter advanced level={0} food={1} trigger={2} played={3} complete={4} actorsRetired={5}",Application.loadedLevelName,food,Scripted,resumed,complete,!mom&&!end&&!anim);
                return arrival>20;
            }
            if(!mom)return false;
            if(!started && tick>55 && (travel>1f || tick>400) && !(bool)Read(prey,"_jumping")){
                started=true;
                Vector3 p=frog.transform.position;
                Place(p+Vector3.forward*5.6f,Vector3.back);
            }
            if(log==0 && frog){
                Vector3 p=frog.transform.position,d=p-mom.transform.position;
                if(prey) {
                    travel+=Vector3.Distance(previous,p);
                    if((bool)Read(prey,"_jumping"))jumps++;
                    if(tick%10==0)foreach(Collider c in Physics.OverlapSphere(frog.collider.bounds.center,.7f))if(c==frog.collider)queries++;
                }
                previous=p;
                if(tick%60==0)Evidence.Write("hunt t={0} p={1} prey={2} state={3} distance={4} current={5}",tick,mom.transform.position,p,Read(mom,"_playerState"),d.magnitude,Read(mom,"_currentFood"));
                if(prey && started){
                    Aim(d);
                    if(d.magnitude<5.8f && tick>next){next=tick+7;pressed=true;presses++;}
                    if((tick==165 || tick==300 || tick==475) && d.magnitude>6f)Place(p-d.normalized*3.3f,d);
                }
                if(!prey && !food && frog.tag=="Food"){
                    food=true;eat=tick;forward=lateral=0;
                    Evidence.Write("encounter food tick={0} bodies={1} travel={2} presses={3} current={4}",tick,frog.GetComponents(typeof(Rigidbody)).Length,travel,presses,Read(mom,"_currentFood"));
                }
                if(food) {
                    if(Read(mom,"_currentFood") as Component)carried=true;
                    if(!released && tick>eat+110 && Read(mom,"_playerState").ToString()=="NORMAL"){
                        pressed=true;released=true;dropped=tick;
                    }
                    if(released && !(Read(mom,"_currentFood") as Component)){
                        foreach(Component child in kids)if(Read(child,"_currentFood") as Component)cub=true;
                    }
                }
            }
            if(log==0 && (tick>900 || (eat>0 && tick>eat+320))) {
                log=tick;
                Evidence.Write("encounter hunt jumps={0} queries={1} carried={2} drop={3} cub={4} gone={5} childCount={6}",jumps,queries,carried,dropped,cub,!frog,kids.Count);
                BoxCollider box=(BoxCollider)end.collider;
                Vector3 center=box.bounds.center;
                Vector3 d=box.transform.forward;
                float dist=box.size.z*box.transform.lossyScale.z*.5f;
                if(Mathf.Abs(box.size.x*box.transform.lossyScale.x*.5f)<Mathf.Abs(dist)){dist=box.size.x*box.transform.lossyScale.x*.5f; d=box.transform.right;}
                if(d.z<0)d=-d;
                Place(center-d*(Mathf.Abs(dist)+4f),d);
            }
            if(log!=0){
                if(end && (bool)Read(end,"_triggered")){
                    if(!Scripted)Evidence.Write("encounter triggered tick={0} pos={1} state={2} cubs={3}",tick,mom.transform.position,Read(mom,"_playerState"),kids.Count);
                    Scripted=true;
                }
                if(!Scripted)Aim(end.collider.bounds.center-mom.transform.position);
                if(anim){
                    AnimationState a=anim[anim.clip.name];maxTime=Mathf.Max(maxTime,a.time);
                    if(a.speed==1f && a.enabled)resumed=true;
                    if(resumed && !a.enabled && maxTime>anim.clip.length-.05f)complete=true;
                    if(tick%50==0)Evidence.Write("crash tick={0} mother={1} time={2} speed={3} enabled={4} trigger={5}",tick,mom.transform.position,a.time,a.speed,a.enabled,(bool)end);
                }
            }
            if (tick > 1850) throw new InvalidOperationException("Encounter stalled before level transition");
            return false;
        }
    }
}
