using UnityEngine;

namespace ShelterVR.G1B
{
    // Present a point between the last two completed fixed samples. Never
    // feed this back to the game or interpolate the physical tracking pose.
    internal sealed class RenderAnchor
    {
        private int lastFrame = -1, generation, tick;
        private Vector3 previous, current;
        private Vector3 previousPlayer, currentPlayer;
        private float previousYaw, yaw;
        private bool bracket, positionBracket;
        private int pendingTick;
        private Vector3 beforeCamera, beforePlayer;
        private float beforeYaw;

        // This observer runs before the stock camera's FixedUpdate. Check
        // that ordering against the last completed state on the first tick.
        // A later callback in the same frame sees the intervening state.
        // Physics can settle the player root between these callbacks.
        // Validate camera order independently of player displacement.
        internal void BeforeTick(int id, Vector3 camera, Vector3 player, float angle)
        {
            bool valid = id == tick + 1
                ? camera == current && angle == yaw
                : pendingTick == id - 1;
            pendingTick = valid ? id : -1;
            beforeCamera = camera;
            beforePlayer = player;
            beforeYaw = angle;
        }

        internal void Sample(ref Timeline.Sample r, float step, bool interpolate)
        {
            bool caughtUp = r.fixedCount > tick + 1 && r.fixedCount == pendingTick;
            bool continuous = interpolate && step > 0 && r.frame == lastFrame + 1 &&
                r.generation == generation && r.fixedCount >= tick && (r.fixedCount <= tick + 1 || caughtUp);
            pendingTick = -1;
            if (!continuous || r.fixedCount != tick)
            {
                previous = caughtUp ? beforeCamera : current;
                previousPlayer = caughtUp ? beforePlayer : currentPlayer;
                currentPlayer = r.player;
                previousYaw = caughtUp ? beforeYaw : yaw;
                current = r.camera;
                yaw = r.yaw;
                bracket = continuous && Mathf.Abs(Mathf.DeltaAngle(previousYaw, yaw)) < 30f;
                // A stock obstruction cut must snap position immediately. Its
                // distance alone says nothing about yaw or the player's step.
                positionBracket = Vector3.Distance(previous, current) < 2f;
            }
            else if (r.camera != current || r.yaw != yaw)
            {
                // An out-of-band camera edit has no fixed-step bracket.
                bracket = false;
                current = r.camera;
                yaw = r.yaw;
            }
            // A root edit outside FixedUpdate has no matching previous sample.
            if (r.player != currentPlayer) previousPlayer = currentPlayer = r.player;
            lastFrame = r.frame;
            generation = r.generation;
            tick = r.fixedCount;
            r.fraction = bracket ? Mathf.Clamp((r.game - r.fixedTime) / step, 0f, 1f) : 1f;
            r.origin = bracket && positionBracket ? Vector3.Lerp(previous, current, r.fraction) : current;
            r.visualPlayer = bracket && Vector3.Distance(previousPlayer, currentPlayer) < .5f
                ? Vector3.Lerp(previousPlayer, currentPlayer, r.fraction) : r.player;
            r.heading = bracket ? previousYaw + Mathf.DeltaAngle(previousYaw, yaw) * r.fraction : yaw;
        }
    }

    public sealed partial class Observer
    {
        private RenderAnchor anchor = new RenderAnchor();
        private Renderer tint;
        private bool showTint, interpolate = true;
        private bool f4, f5, f6;

        internal static bool IsCameraTint(string material, string shader)
        {
            return shader == "Particles/Alpha Blended" &&
                (material == "CameraTintLevel3" || material == "CameraTintLevel3 (Instance)" ||
                 material == "CameraTintLevel5" || material == "CameraTintLevel5 (Instance)");
        }

        private void FindTint()
        {
            Transform child = main.transform.Find("ColorOverlay");
            if (child && child.parent == main.transform && child.renderer && child.renderer.sharedMaterial)
            {
                Material material = child.renderer.sharedMaterial;
                Evidence.Write("ColorOverlay id={0} enabled={1} material={2} shader={3} localZ={4:R} scale={5}",
                    Identity(child.renderer), child.renderer.enabled, material.name, material.shader.name,
                    child.localPosition.z, child.localScale);
                // River uses a different authored tint on the same camera-relative quad.
                if (IsCameraTint(material.name, material.shader.name))
                    tint = child.renderer;
            }
            if (!tint) Evidence.Write("Expected ColorOverlay unavailable, leaving scene unchanged");
        }

        private void RenderView(Vector3 position, Quaternion rotation)
        {
            if (!showTint || !tint || !tint.enabled) { eye.Render(); return; }
            // The stock plane is only 0.0005 units beyond near. Preserve its
            // offset and material in eye space and restore its exact local TRS.
            Transform plane = tint.transform;
            Vector3 local = plane.localPosition;
            Quaternion facing = plane.localRotation;
            try
            {
                plane.position = position + rotation * local;
                plane.rotation = rotation * facing;
                eye.Render();
            }
            finally
            {
                plane.localPosition = local;
                plane.localRotation = facing;
            }
        }

        // One-shot non-spatial cues at diagnostic boundaries only. Unity owns
        // the temporary source. Do not touch the listener or game volume.
        private void Cue(int hz, int count)
        {
            AudioClip clip = null;
            try
            {
                const int rate = 24000, stride = 3840, length = 2640;
                float[] samples = new float[stride * count];
                for (int i = 0; i < length; ++i)
                {
                    float wave = (float)System.Math.Sin(2 * System.Math.PI * i * hz / rate);
                    float ramp = System.Math.Min(1f, System.Math.Min(i, length - i) / 240f);
                    for (int n = 0; n < count; ++n) samples[n * stride + i] = wave * ramp;
                }
                clip = AudioClip.Create("G3 cue", samples.Length, 1, rate, false, false);
                clip.SetData(samples, 0);
                AudioSource.PlayClipAtPoint(clip, listener.transform.position, .10f);
            }
            catch (System.Exception error) { Evidence.Write("cue unavailable {0}", error.Message); }
            finally { if (clip) UnityEngine.Object.Destroy(clip, 1f); }
        }

        private void ShowModes()
        {
            string profile = motionControl ? " Motion control " + phase : phase == Phase.Idle ?
                ((f5 ? " F5 size" : "") + (f7 ? " F7 occlusion" : "")) :
                (occlusionTest ? " F7 occlusion " : " F5 size ") +
                (occlusionTest && phase == Phase.Reduced ? "Alternate" : phase.ToString());
            status = "G3   Stereo active. " + (f3 ? "F3 recenter  " : "") +
                (tint && f4 ? "F4 tint " + (showTint ? "on" : "off") : "tint unavailable") +
                (resolution == 100 ? profile : "") +
                (f6 ? "  F6 interpolate " + (interpolate ? "on" : "off") : "") +
                (f8 ? "  F8 desktop" : "  Use stock quit");
            Evidence.Write("modes frame={0} tint={1} profile={2} interpolate={3} diagnostic={4}",
                Time.frameCount, showTint, phase, interpolate, profile);
        }
    }
}
