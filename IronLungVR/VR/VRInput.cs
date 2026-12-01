using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace IronLungVR.VR
{
    public enum VRHandSide
    {
        Left,
        Right
    }

    public struct VRHandState
    {
        public bool IsValid;
        public bool IsTracked;
        public string DeviceName;
        public string Manufacturer;

        public Vector3 LocalPosition;
        public Quaternion LocalRotation;

        public bool HasAimPose;
        public Vector3 PointerLocalPosition;
        public Quaternion PointerLocalRotation;

        public bool HasPalmPose;
        public Vector3 PalmLocalPosition;
        public Quaternion PalmLocalRotation;

        public Vector3 Velocity;
        public Vector3 AngularVelocity;

        public Vector2 Thumbstick;
        public bool ThumbstickClick;
        public bool ThumbstickClickDown;

        public float Trigger;
        public bool TriggerHeld;
        public bool TriggerDown;
        public bool TriggerUp;

        public float Grip;
        public bool GripHeld;
        public bool GripDown;
        public bool GripUp;

        public bool PrimaryButton;
        public bool PrimaryButtonDown;

        public bool SecondaryButton;
        public bool SecondaryButtonDown;

        public bool MenuButton;
        public bool MenuButtonDown;
    }

    public static class VRInput
    {
        public static VRHandState Left;
        public static VRHandState Right;

        public static bool HeadValid { get; private set; }
        public static bool HeadTracked { get; private set; }
        public static Vector3 HeadLocalPosition { get; private set; }
        public static Quaternion HeadLocalRotation { get; private set; } = Quaternion.identity;

        private static InputDevice _headDevice;
        private static InputDevice _leftDevice;
        private static InputDevice _rightDevice;
        private static readonly List<InputDevice> _tempDevices = new List<InputDevice>();
        private static readonly List<XRNodeState> _nodeStates = new List<XRNodeState>();
        private static float _nextDeviceRefreshTime;

        private static InputFeatureUsage<Vector3> _aimPosUsage = new InputFeatureUsage<Vector3>("PointerPosition");
        private static InputFeatureUsage<Quaternion> _aimRotUsage = new InputFeatureUsage<Quaternion>("PointerRotation");
        private static InputFeatureUsage<Vector3> _palmPosUsage = new InputFeatureUsage<Vector3>("PalmPosition");
        private static InputFeatureUsage<Quaternion> _palmRotUsage = new InputFeatureUsage<Quaternion>("PalmRotation");
        private static bool _loggedLeftFeatures;
        private static bool _loggedRightFeatures;

        private const float TriggerPressThreshold = 0.65f;
        private const float TriggerReleaseThreshold = 0.45f;
        private const float GripPressThreshold = 0.65f;
        private const float GripReleaseThreshold = 0.45f;

        public static VRHandState GetHand(VRHandSide side) => side == VRHandSide.Left ? Left : Right;

        public static void Update()
        {
            if (!OpenXRBootstrap.IsRunning) return;

            if (Time.unscaledTime >= _nextDeviceRefreshTime || !_headDevice.isValid || !_leftDevice.isValid || !_rightDevice.isValid)
            {
                RefreshDevices();
                _nextDeviceRefreshTime = Time.unscaledTime + 1.0f;
            }

            PollHeadPose();
            PollHand(_leftDevice, ref Left, VRHandSide.Left);
            PollHand(_rightDevice, ref Right, VRHandSide.Right);
        }

        public static void UpdatePosesBeforeRender()
        {
            if (!OpenXRBootstrap.IsRunning) return;

            PollHeadPose();
            PollHandPoseOnly(_leftDevice, ref Left);
            PollHandPoseOnly(_rightDevice, ref Right);
        }

        private static void RefreshDevices()
        {
            _tempDevices.Clear();
            InputDevices.GetDevicesAtXRNode(XRNode.CenterEye, _tempDevices);
            if (_tempDevices.Count == 0)
                InputDevices.GetDevicesAtXRNode(XRNode.Head, _tempDevices);
            if (_tempDevices.Count > 0) _headDevice = _tempDevices[0];

            _tempDevices.Clear();
            InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, _tempDevices);
            if (_tempDevices.Count > 0)
            {
                _leftDevice = _tempDevices[0];
                if (!_loggedLeftFeatures && _leftDevice.isValid)
                {
                    InspectControllerFeatures(_leftDevice, VRHandSide.Left);
                    _loggedLeftFeatures = true;
                }
            }

            _tempDevices.Clear();
            InputDevices.GetDevicesAtXRNode(XRNode.RightHand, _tempDevices);
            if (_tempDevices.Count > 0)
            {
                _rightDevice = _tempDevices[0];
                if (!_loggedRightFeatures && _rightDevice.isValid)
                {
                    InspectControllerFeatures(_rightDevice, VRHandSide.Right);
                    _loggedRightFeatures = true;
                }
            }
        }

        private static void InspectControllerFeatures(InputDevice device, VRHandSide side)
        {
            string userPath = side == VRHandSide.Left ? "/user/hand/left" : "/user/hand/right";
            string profile = OpenXRBootstrap.GetCurrentInteractionProfile(userPath);
            var usages = new List<InputFeatureUsage>();

            if (device.TryGetFeatureUsages(usages))
            {
                foreach (var u in usages)
                {
                    if (u.type == typeof(Vector3) && u.name.EndsWith("Position", StringComparison.OrdinalIgnoreCase))
                    {
                        if (u.name.IndexOf("Pointer", StringComparison.OrdinalIgnoreCase) >= 0)
                            _aimPosUsage = new InputFeatureUsage<Vector3>(u.name);
                        else if (u.name.IndexOf("Palm", StringComparison.OrdinalIgnoreCase) >= 0)
                            _palmPosUsage = new InputFeatureUsage<Vector3>(u.name);
                    }
                    else if (u.type == typeof(Quaternion) && u.name.EndsWith("Rotation", StringComparison.OrdinalIgnoreCase))
                    {
                        if (u.name.IndexOf("Pointer", StringComparison.OrdinalIgnoreCase) >= 0)
                            _aimRotUsage = new InputFeatureUsage<Quaternion>(u.name);
                        else if (u.name.IndexOf("Palm", StringComparison.OrdinalIgnoreCase) >= 0)
                            _palmRotUsage = new InputFeatureUsage<Quaternion>(u.name);
                    }
                }
            }

            Plugin.Log.LogInfo($"{side} controller: {device.name} ({profile})");
            VRPoseCalibration.RefreshProfile(side, device.name, device.manufacturer, profile);
        }

        private static void PollHeadPose()
        {
            _nodeStates.Clear();
            InputTracking.GetNodeStates(_nodeStates);
            bool gotPos = false;
            bool gotRot = false;

            for (int i = 0; i < _nodeStates.Count; i++)
            {
                var ns = _nodeStates[i];
                if (ns.nodeType == XRNode.CenterEye)
                {
                    HeadTracked = ns.tracked;
                    if (ns.TryGetPosition(out Vector3 np)) { HeadLocalPosition = np; gotPos = true; }
                    if (ns.TryGetRotation(out Quaternion nr)) { HeadLocalRotation = nr; gotRot = true; }
                    break;
                }
            }

            if (!gotPos || !gotRot)
            {
                for (int i = 0; i < _nodeStates.Count; i++)
                {
                    var ns = _nodeStates[i];
                    if (ns.nodeType == XRNode.Head)
                    {
                        HeadTracked = ns.tracked;
                        if (!gotPos && ns.TryGetPosition(out Vector3 np)) { HeadLocalPosition = np; gotPos = true; }
                        if (!gotRot && ns.TryGetRotation(out Quaternion nr)) { HeadLocalRotation = nr; gotRot = true; }
                        break;
                    }
                }
            }

            if (gotPos || gotRot)
            {
                HeadValid = true;
                return;
            }

            HeadValid = _headDevice.isValid;
            if (!HeadValid)
            {
                HeadTracked = false;
                return;
            }

            _headDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked);
            HeadTracked = tracked;

            if (_headDevice.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 cPos))
                HeadLocalPosition = cPos;
            else if (_headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 dPos))
                HeadLocalPosition = dPos;

            if (_headDevice.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion cRot))
                HeadLocalRotation = cRot;
            else if (_headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion dRot))
                HeadLocalRotation = dRot;
        }

        private static void PollHandPoseOnly(InputDevice device, ref VRHandState state)
        {
            if (!device.isValid) return;

            if (device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 pos))
                state.LocalPosition = pos;
            if (device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rot))
                state.LocalRotation = rot;

            bool gotAimPos = device.TryGetFeatureValue(_aimPosUsage, out Vector3 aPos);
            bool gotAimRot = device.TryGetFeatureValue(_aimRotUsage, out Quaternion aRot);
            state.HasAimPose = gotAimPos && gotAimRot && (aPos.sqrMagnitude > 0.000001f || aRot != Quaternion.identity);
            state.PointerLocalPosition = state.HasAimPose ? aPos : state.LocalPosition;
            state.PointerLocalRotation = state.HasAimPose ? aRot : state.LocalRotation;

            if (OpenXRBootstrap.IsPalmPoseEnabled)
            {
                bool gotPalmPos = device.TryGetFeatureValue(_palmPosUsage, out Vector3 pPos);
                bool gotPalmRot = device.TryGetFeatureValue(_palmRotUsage, out Quaternion pRot);
                state.HasPalmPose = gotPalmPos && gotPalmRot && (pPos.sqrMagnitude > 0.000001f || pRot != Quaternion.identity);
                if (state.HasPalmPose)
                {
                    state.PalmLocalPosition = pPos;
                    state.PalmLocalRotation = pRot;
                }
            }
            else
            {
                state.HasPalmPose = false;
            }
        }

        private static void PollHand(InputDevice device, ref VRHandState state, VRHandSide side)
        {
            bool prevTrigger = state.TriggerHeld;
            bool prevGrip = state.GripHeld;
            bool prevPrimary = state.PrimaryButton;
            bool prevSecondary = state.SecondaryButton;
            bool prevMenu = state.MenuButton;
            bool prevThumbClick = state.ThumbstickClick;

            state.IsValid = device.isValid;
            if (!device.isValid)
            {
                state.IsTracked = false;
                state.HasAimPose = false;
                state.HasPalmPose = false;
                state.TriggerHeld = false;
                state.TriggerDown = false;
                state.TriggerUp = prevTrigger;
                state.GripHeld = false;
                state.GripDown = false;
                state.GripUp = prevGrip;
                state.PrimaryButton = false;
                state.PrimaryButtonDown = false;
                state.SecondaryButton = false;
                state.SecondaryButtonDown = false;
                state.MenuButton = false;
                state.MenuButtonDown = false;
                state.ThumbstickClick = false;
                state.ThumbstickClickDown = false;
                state.Thumbstick = Vector2.zero;
                return;
            }

            state.DeviceName = device.name ?? "";
            state.Manufacturer = device.manufacturer ?? "";
            device.TryGetFeatureValue(CommonUsages.isTracked, out state.IsTracked);

            PollHandPoseOnly(device, ref state);

            device.TryGetFeatureValue(CommonUsages.deviceVelocity, out state.Velocity);
            device.TryGetFeatureValue(CommonUsages.deviceAngularVelocity, out state.AngularVelocity);
            device.TryGetFeatureValue(CommonUsages.primary2DAxis, out state.Thumbstick);

            device.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool thumbClick);
            state.ThumbstickClick = thumbClick;
            state.ThumbstickClickDown = thumbClick && !prevThumbClick;

            float trigVal = 0f;
            bool hasTrigAxis = device.TryGetFeatureValue(CommonUsages.trigger, out trigVal);
            bool trigBtn = false;
            device.TryGetFeatureValue(CommonUsages.triggerButton, out trigBtn);

            state.Trigger = hasTrigAxis ? trigVal : (trigBtn ? 1f : 0f);
            bool trigHeld = hasTrigAxis
                ? (prevTrigger ? trigVal > TriggerReleaseThreshold : trigVal > TriggerPressThreshold) || trigBtn
                : trigBtn;
            state.TriggerHeld = trigHeld;
            state.TriggerDown = trigHeld && !prevTrigger;
            state.TriggerUp = !trigHeld && prevTrigger;

            float gripVal = 0f;
            bool hasGripAxis = device.TryGetFeatureValue(CommonUsages.grip, out gripVal);
            bool gripBtn = false;
            device.TryGetFeatureValue(CommonUsages.gripButton, out gripBtn);

            state.Grip = hasGripAxis ? gripVal : (gripBtn ? 1f : 0f);
            bool gripHeld = hasGripAxis
                ? (prevGrip ? gripVal > GripReleaseThreshold : gripVal > GripPressThreshold) || gripBtn
                : gripBtn;
            state.GripHeld = gripHeld;
            state.GripDown = gripHeld && !prevGrip;
            state.GripUp = !gripHeld && prevGrip;

            device.TryGetFeatureValue(CommonUsages.primaryButton, out bool prim);
            state.PrimaryButton = prim;
            state.PrimaryButtonDown = prim && !prevPrimary;

            device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool sec);
            state.SecondaryButton = sec;
            state.SecondaryButtonDown = sec && !prevSecondary;

            device.TryGetFeatureValue(CommonUsages.menuButton, out bool menu);
            state.MenuButton = menu;
            state.MenuButtonDown = menu && !prevMenu;
        }

        public static void SendHaptic(VRHandSide side, float amplitude, float duration = 0.06f)
        {
            if (!OpenXRBootstrap.IsRunning) return;
            float scaled = Mathf.Clamp01(amplitude * Plugin.HapticIntensity.Value);
            if (scaled <= 0.001f) return;

            InputDevice device = side == VRHandSide.Left ? _leftDevice : _rightDevice;
            if (!device.isValid) return;

            device.SendHapticImpulse(0, scaled, duration);
        }

        public static void SendHapticBoth(float amplitude, float duration = 0.08f)
        {
            SendHaptic(VRHandSide.Left, amplitude, duration);
            SendHaptic(VRHandSide.Right, amplitude, duration);
        }
    }
}
