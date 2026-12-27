using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ShelterVR.G1B
{
    // Stock AudioManager still selects clips, creates sources and owns playback.
    // These records are retained in memory and written only on desktop return.
    public static class AudioTrace
    {
        private struct Event
        {
            internal long begin, end, cycles;
            internal int frame, clip, occurrence, context, site, sourceId, state;
        }
        private struct Clip
        {
            internal int id, count, samples, channels, frequency, ready, playing;
            internal string name;
        }
        private static readonly Event[] events = new Event[Timeline.Recording ? 16384 : 0];
        private static readonly Clip[] clips = new Clip[512];
        private static int count, used, lost;
        // A delayed mixer update can occur outside any Play call. Keep the
        // last observed operation per recent source. Never enumerate the scene.
        private struct Voice { internal int frame, operation, playing, trigger, clip; }
        private static readonly AudioSource[] recent = new AudioSource[64];
        private static readonly int[] last = new int[recent.Length];
        private static readonly Voice[] voices = new Voice[8*recent.Length];
        private static int next, written, snapshots;
        private static long snapshotTicks;
        private static bool enabled, offline, native, late;
        [DllImport("ShelterVRG3", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
        private static extern int G3AudioTrace(int enabled);
        [DllImport("sv.dll", CallingConvention=CallingConvention.Cdecl, ExactSpelling=true)]
        private static extern int OfflineAudioTrace(int enabled);

        internal static bool Enabled { get { return enabled; } }

        internal static void Start(bool isolated)
        {
            // Only the synthetic guard multiplexes its geometry hooks with
            // the wait probe. The player plug-in starts geometry on event 8.
            if(!Timeline.Recording && isolated){
                offline=true;
                native=OfflineAudioTrace(1)==1;
                if(!native)throw new InvalidOperationException("Offline geometry setup");
                return;
            }
            if(!Timeline.Recording || Environment.GetEnvironmentVariable("SHELTERVR_AUDIO_TRACE")!="1")return;
            offline=isolated;
            int length, buffers;
            AudioSettings.GetDSPBufferSize(out length,out buffers);
            Evidence.Write("audio profile rate={0} bufferSamples={1} buffers={2}",AudioSettings.outputSampleRate,length,buffers);
            native=(offline?OfflineAudioTrace(1):G3AudioTrace(1))==1;
            if(!native) Evidence.Write("audio wait probe unavailable");
            enabled=true;
        }

        public static void Play(AudioSource source, AudioClip clip)
        {
            PlayAt(source,clip,22);
        }

        public static void PlaySource(AudioSource source,int site)
        {
            PlayAt(source,null,site);
        }

        public static void EnableSource(AudioSource source,bool value,bool previous)
        {
            if(!enabled || value==previous) { source.enabled=value; return; }
            if(native)Scope(2);
            long cycles=Timeline.Cycles(), begin=Timeline.Now();
            long end,spent;
            bool directPoll=false;
            try { source.enabled=value; }
            finally
            {
                end=Timeline.Now();
                spent=Timeline.Cycles()-cycles;
                if(native)directPoll=Scope(3);
            }
            Record(source,source.clip,27,LoopTrace.Active,begin,end,spent,false,directPoll);
        }

        private static void PlayAt(AudioSource source,AudioClip clip,int site)
        {
            if(!enabled) { source.Play(); return; }
            int context=LoopTrace.Active;
            if(native)Scope(2);
            long cycles=Timeline.Cycles(), begin=Timeline.Now();
            long end,spent;
            bool directPoll=false;
            try { source.Play(); }
            finally
            {
                end=Timeline.Now();
                spent=Timeline.Cycles()-cycles;
                if(native)directPoll=Scope(3);
            }
            // No readiness lookup precedes Play. Query metadata once per clip
            // after the measured call. The offline probe also checks whether
            // the fallback backend reports actual playing voices.
            Record(source,clip?clip:source.clip,site,context,begin,end,spent,true,directPoll);
        }

        private static void Record(AudioSource source,AudioClip clip,int site,int context,long begin,long end,long spent,bool play,bool directPoll)
        {
            int id=clip?clip.GetInstanceID():0;
            int k=0;
            for(;k<used;++k)if(clips[k].id==id)break;
            if(k==used && used<clips.Length)
            {
                ++used;
                clips[k].id=id;
                if(clip)
                {
                    clips[k].name=clip.name;
                    clips[k].samples=clip.samples;
                    clips[k].channels=clip.channels;
                    clips[k].frequency=clip.frequency;
                    clips[k].ready=clip.isReadyToPlay?1:0;
                }
                clips[k].playing=offline?0:-1;
            }
            if(offline && play && k<used && clips[k].playing==0 && source.isPlaying)
                clips[k].playing=1;
            if(count<events.Length)
                events[count++]=new Event {begin=begin,end=end,cycles=spent,frame=Time.frameCount,clip=id,
                    // Correlate scene-source enable/disable and replay without
                    // polling the mixer during the frame.
                    sourceId=source?source.GetInstanceID():0,
                    state=source?((source.enabled?1:0)|(source.loop?2:0)):0,
                    occurrence=k<used?++clips[k].count:0,context=context,site=site};
            else { lost++; return; }
            int slot=0;
            while(slot<recent.Length && !System.Object.ReferenceEquals(recent[slot],source))++slot;
            if(slot==recent.Length)slot=next++%recent.Length;
            recent[slot]=source;
            last[slot]=count;
            // Positive control on the silent untreated fixture only.
            if(offline && directPoll) Snapshot(site);
        }

        private static void Snapshot(int trigger)
        {
            if(snapshots>=8)return;
            ++snapshots;
            long begin=Timeline.Now();
            int frame=Time.frameCount;
            for(int i=0;i<recent.Length;++i)
            {
                AudioSource source=recent[i];
                if(!source)continue;
                AudioClip clip=source.clip;
                voices[written++]=new Voice { frame=frame, trigger=trigger,
                    operation=last[i], clip=clip?clip.GetInstanceID():0, playing=source.isPlaying?1:0 };
            }
            snapshotTicks+=Timeline.Now()-begin;
        }

        private static bool Scope(int operation)
        {
            int result=offline?OfflineAudioTrace(operation):G3AudioTrace(operation);
            if(result!=1 && result!=2)Evidence.Write("audio scope unavailable operation={0}",operation);
            return result==2;
        }

        // Also cover the rare interruption between observer LateUpdate and
        // desktop pre-cull. Independent of any nested audio operation.
        internal static void BeginLate()
        {
            if(enabled && native && !late) { Scope(4); late=true; }
        }

        internal static void EndLate()
        {
            if(!late)return;
            bool poll=Scope(5);
            late=false;
            if(poll)Snapshot(0);
        }

        internal static void Stop(string dir)
        {
            if(!Timeline.Recording && offline && native){
                native=false;
                if(OfflineAudioTrace(0)!=1)throw new InvalidOperationException("Offline geometry shutdown");
            }
            if(!enabled)return;
            EndLate();
            enabled=false;
            int retired=native?(offline?OfflineAudioTrace(0):G3AudioTrace(0)):0;
            Array.Clear(recent,0,recent.Length);
            Evidence.Write("audio snapshots={0} qpcTicks={1}",snapshots,snapshotTicks);
            using(StreamWriter file=new StreamWriter(Path.Combine(dir,"audio-voices.csv")))
            {
                file.WriteLine("frame,trigger,lastOperation,playing,currentClip");
                for(int i=0;i<written;++i)
                {
                    Voice v=voices[i];
                    file.WriteLine("{0},{1},{2},{3},{4}",v.frame,v.trigger,v.operation,v.playing,v.clip);
                }
            }
            using(StreamWriter file=new StreamWriter(Path.Combine(dir,"audio-events.csv")))
            {
                file.WriteLine("frame,begin,end,cycles,clip,occurrence,context,site,source,state");
                for(int i=0;i<count;++i)
                {
                    Event e=events[i];
                    file.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}",e.frame,e.begin,e.end,e.cycles,e.clip,e.occurrence,e.context,e.site,e.sourceId,e.state);
                }
            }
            using(StreamWriter file=new StreamWriter(Path.Combine(dir,"audio-clips.csv")))
            {
                file.WriteLine("id,calls,name,samples,channels,frequency,ready,offlinePlaying");
                for(int i=0;i<used;++i)
                {
                    Clip c=clips[i];
                    string name=(c.name??"").Replace(","," ").Replace("\r"," ").Replace("\n"," ");
                    file.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7}",c.id,c.count,name,c.samples,c.channels,c.frequency,c.ready,c.playing);
                }
            }
            Evidence.Write("audio trace events={0} clips={1} lost={2} native={3} retired={4}",count,used,lost,native,retired);
        }
    }
}
