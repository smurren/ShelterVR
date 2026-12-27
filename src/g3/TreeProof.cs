using System;
using UnityEngine;

namespace ShelterVR.G1B
{
    public static class TreeProof
    {
        // Moving static shapes dirty Unity's query tree. Admit only the pinned forest actors.
        private static Animation owner;
        private static bool active;
        private static Rigidbody triggerBody, streamBody;
        private static AnimationState pausedClip;

        internal static void TryStart()
        {
            try { Begin(); }
            catch (Exception ex)
            {
                Restore();
                Evidence.Write("forest physics kept stock settings: {0}", ex.Message);
            }
        }

        internal static void Begin()
        {
            GameObject frog = GameObject.Find("/10_Hunt/Frog_01/Frog");
            GameObject pivot = GameObject.Find("/LogFalling/logPivot");
            BoxCollider trigger = frog ? frog.GetComponent<BoxCollider>() : null;
            Animation anim = pivot ? pivot.GetComponent<Animation>() : null;
            AnimationState state = anim ? anim["logFalling"] : null;
            if (active || Application.loadedLevelName != "01_Forest" || !trigger || !trigger.enabled ||
                !trigger.isTrigger || trigger.attachedRigidbody ||
                frog.tag != "Animal" || frog.layer != 2 || !frog.GetComponent("Frog") ||
                !anim || !anim.enabled || !anim.clip || anim.clip.name != "logFalling" || state == null || !state.enabled ||
                state.time != 0f || state.speed != 0f || state.weight != 1f)
                throw new InvalidOperationException("Unexpected forest tree proof actors");
            active = true;
            owner = anim;
            triggerBody = frog.AddComponent<Rigidbody>();
            triggerBody.isKinematic = true;
            triggerBody.useGravity = false;
            pausedClip = state;
            pausedClip.enabled = false;
            if (trigger.attachedRigidbody != triggerBody || !triggerBody.isKinematic || pausedClip.enabled)
                throw new InvalidOperationException("Forest tree proof did not engage");
            Evidence.Write("forest physics kinematic trigger and paused state");
            if (Environment.GetEnvironmentVariable("SHELTERVR_HILLSIDE") != "0")
            {
                // The stream encounter wakes a second, independently catchable frog.
                GameObject second = GameObject.Find("/10_Hunt/Frog_02/Frog");
                BoxCollider box = second ? second.GetComponent<BoxCollider>() : null;
                if (box && box.enabled && box.isTrigger && !box.attachedRigidbody &&
                    second.layer == 2 && second.tag == "Animal" && second.GetComponent("Frog"))
                {
                    streamBody = second.AddComponent<Rigidbody>();
                    streamBody.isKinematic = true;
                    streamBody.useGravity = false;
                    if (box.attachedRigidbody != streamBody || !streamBody.isKinematic || streamBody.useGravity)
                        throw new InvalidOperationException("Stream trigger did not engage");
                    Evidence.Write("forest physics stream frog kinematic trigger");
                }
            }
        }

        // The stock Grab precedes Kill by the attack animation. Destroy the
        // owned body before Kill adds the normal dynamic Food body.
        public static void ReleaseTrigger(Component actor)
        {
            if (triggerBody && triggerBody.gameObject == actor.gameObject) Release(ref triggerBody);
            if (streamBody && streamBody.gameObject == actor.gameObject) Release(ref streamBody);
        }

        private static void Release(ref Rigidbody body)
        {
            if (body) UnityEngine.Object.Destroy(body);
            body = null;
        }

        public static void ResumeLog()
        {
            if (owner && pausedClip != null) pausedClip.enabled = true;
            owner = null;
            pausedClip = null;
        }

        internal static void Restore()
        {
            if (!active) return;
            try
            {
                Release(ref triggerBody);
                Release(ref streamBody);
                ResumeLog();
            }
            finally { active = false; }
        }

        internal static void Finish()
        {
            if (!triggerBody || !triggerBody.isKinematic || pausedClip == null ||
                pausedClip.enabled || pausedClip.time != 0f || pausedClip.speed != 0f)
                throw new InvalidOperationException("Forest tree proof lost coverage");
            Restore();
            Evidence.Write("tree proof released at route end");
        }
    }
}
