using System.Collections.Generic;
using UnityEngine;

namespace IronLungVR.VR
{
    public class VRSubmarineHaptics : MonoBehaviour
    {
        public static VRSubmarineHaptics Instance { get; private set; }

        private struct ScheduledPulse
        {
            public float FireTime;
            public float Amplitude;
            public float Duration;
        }

        private SubController _sub;
        private readonly List<ScheduledPulse> _scheduled = new List<ScheduledPulse>(8);
        private float _nextProxPulseAllowedTime;

        public static void Setup(VRRig rig)
        {
            if (rig == null || !rig.IsMainScene) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("IronLungVR_SubmarineHaptics");
            Instance = go.AddComponent<VRSubmarineHaptics>();
            Instance._sub = FindObjectOfType<SubController>();
        }

        private void Update()
        {
            if (_sub == null) _sub = FindObjectOfType<SubController>();

            float now = Time.unscaledTime;
            for (int i = _scheduled.Count - 1; i >= 0; i--)
            {
                if (now >= _scheduled[i].FireTime)
                {
                    VRInput.SendHapticBoth(_scheduled[i].Amplitude, _scheduled[i].Duration);
                    _scheduled.RemoveAt(i);
                }
            }
        }

        public void OnCameraShutterStarted()
        {
            VRInput.SendHapticBoth(0.55f, 0.08f);
            ScheduleBoth(0.12f, 0.22f, 0.04f);
        }

        public void OnCameraPictureDeveloped()
        {
            VRInput.SendHapticBoth(0.30f, 0.045f);
            ScheduleBoth(0.095f, 0.18f, 0.035f);
        }

        public void OnProximityBlink(BlinkerScript blinker)
        {
            if (blinker == null || !blinker.DoingBlink) return;
            if (_sub != null && _sub.Dead) return;
            if (Time.unscaledTime < _nextProxPulseAllowedTime) return;

            float ratio = Mathf.Clamp01(blinker.MyDelay / 0.5f);
            float urgency = 1f - ratio;
            float amp = Mathf.Lerp(0.06f, 0.34f, urgency * urgency);
            float dur = Mathf.Lerp(0.025f, 0.045f, urgency);
            VRInput.SendHapticBoth(amp, dur);
            _nextProxPulseAllowedTime = Time.unscaledTime + 0.025f;
        }

        public float GetConsoleButtonVibration(SubMovementButtonScript btn)
        {
            float motorLoad = 0.25f;
            if (_sub != null)
            {
                float fwd = _sub.MotorForwardSound != null ? Mathf.Clamp01(_sub.MotorForwardSound.CurrentIndex) : 0f;
                float left = _sub.MotorLeftSound != null ? Mathf.Clamp01(_sub.MotorLeftSound.CurrentIndex) : 0f;
                float right = _sub.MotorRightSound != null ? Mathf.Clamp01(_sub.MotorRightSound.CurrentIndex) : 0f;

                if (btn != null && Mathf.Abs(btn.Direction) > 0.01f)
                {
                    motorLoad = Mathf.Max(fwd, 0.25f);
                }
                else
                {
                    motorLoad = Mathf.Max(Mathf.Max(left, right), 0.25f);
                }
            }

            float wave = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 38f);
            return Mathf.Lerp(0.11f, 0.29f, motorLoad) * wave;
        }

        public void OnMonsterAttackWarning()
        {
            VRInput.SendHapticBoth(0.38f, 0.18f);
            ScheduleBoth(0.24f, 0.26f, 0.14f);
        }

        public void OnMonsterImpact()
        {
            VRRig.Instance?.AddRumble(20f);
            VRInput.SendHapticBoth(1.0f, 0.34f);
        }

        public void OnSubDeath()
        {
            VRInput.SendHapticBoth(1.0f, 0.45f);
        }

        private void ScheduleBoth(float delaySec, float amplitude, float duration)
        {
            _scheduled.Add(new ScheduledPulse
            {
                FireTime = Time.unscaledTime + delaySec,
                Amplitude = amplitude,
                Duration = duration
            });
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
