using UnityEngine;

namespace IronLungVR.VR
{
    public static class VRPoseCalibration
    {
        public enum ControllerFamily
        {
            Unknown,
            OculusTouch,
            ValveIndex,
            HTCViveWand,
            WindowsMR,
            HPReverbG2
        }

        private struct HandOffsetProfile
        {
            public Vector3 RightPosOffset;
            public Vector3 RightEulerOffset;
            public bool TrustPalmExt;
        }

        private static ControllerFamily _leftFamily = ControllerFamily.Unknown;
        private static ControllerFamily _rightFamily = ControllerFamily.Unknown;

        public static ControllerFamily GetFamily(VRHandSide side) => side == VRHandSide.Left ? _leftFamily : _rightFamily;

        public static void RefreshProfile(VRHandSide side, string deviceName, string manufacturer, string openxrProfile)
        {
            ControllerFamily fam = DetectFamily(deviceName, manufacturer, openxrProfile);
            if (side == VRHandSide.Left) _leftFamily = fam;
            else _rightFamily = fam;
        }

        private static ControllerFamily DetectFamily(string deviceName, string manufacturer, string profile)
        {
            string combined = $"{profile} {deviceName} {manufacturer}".ToLowerInvariant();

            if (combined.Contains("index") || combined.Contains("knuckles") || combined.Contains("valve"))
                return ControllerFamily.ValveIndex;
            if (combined.Contains("vive"))
                return ControllerFamily.HTCViveWand;
            if (combined.Contains("reverb") || combined.Contains("/hp/"))
                return ControllerFamily.HPReverbG2;
            if (combined.Contains("microsoft") || combined.Contains("wmr") || combined.Contains("mixed_reality"))
                return ControllerFamily.WindowsMR;
            if (combined.Contains("oculus") || combined.Contains("meta") || combined.Contains("quest") || combined.Contains("touch") || combined.Contains("pico"))
                return ControllerFamily.OculusTouch;

            return ControllerFamily.Unknown;
        }

        private static HandOffsetProfile GetFallbackProfileOffset(ControllerFamily family, string runtimeName)
        {
            string rt = (runtimeName ?? "").ToLowerInvariant();
            bool isSteamVR = rt.Contains("steamvr");
            bool isOculus = rt.Contains("oculus") || rt.Contains("meta");
            bool isVDXR = rt.Contains("virtualdesktop") || rt.Contains("vdxr");

            switch (family)
            {
                case ControllerFamily.OculusTouch:
                    return new HandOffsetProfile
                    {
                        RightPosOffset = new Vector3(0.0f, -0.01f, -0.02f),
                        RightEulerOffset = isSteamVR
                            ? new Vector3(22f, 0f, 0f)
                            : (isOculus || isVDXR ? new Vector3(15f, 0f, 0f) : new Vector3(18f, 0f, 0f)),
                        TrustPalmExt = true
                    };

                case ControllerFamily.ValveIndex:
                    return new HandOffsetProfile
                    {
                        RightPosOffset = new Vector3(0.0f, -0.01f, -0.03f),
                        RightEulerOffset = new Vector3(22f, 0f, 0f),
                        TrustPalmExt = true
                    };

                case ControllerFamily.HTCViveWand:
                    return new HandOffsetProfile
                    {
                        RightPosOffset = new Vector3(0.0f, -0.02f, -0.055f),
                        RightEulerOffset = new Vector3(38f, 0f, 0f),
                        TrustPalmExt = !isSteamVR
                    };

                case ControllerFamily.HPReverbG2:
                case ControllerFamily.WindowsMR:
                    return new HandOffsetProfile
                    {
                        RightPosOffset = new Vector3(0.0f, -0.01f, -0.025f),
                        RightEulerOffset = new Vector3(25f, 0f, 0f),
                        TrustPalmExt = true
                    };

                default:
                    return new HandOffsetProfile
                    {
                        RightPosOffset = Vector3.zero,
                        RightEulerOffset = Vector3.zero,
                        TrustPalmExt = true
                    };
            }
        }

        public static void GetCalibratedHandPose(VRHandSide side, out Vector3 localPos, out Quaternion localRot)
        {
            var hand = VRInput.GetHand(side);
            var family = GetFamily(side);
            var profile = GetFallbackProfileOffset(family, OpenXRBootstrap.RuntimeName);

            bool usePalm = Plugin.PreferPalmPose.Value && hand.HasPalmPose && profile.TrustPalmExt;

            if (usePalm)
            {
                localPos = hand.PalmLocalPosition;
                localRot = hand.PalmLocalRotation;
            }
            else
            {
                Vector3 posOff = MirrorPosition(side, profile.RightPosOffset);
                Quaternion rotOff = Quaternion.Euler(MirrorEuler(side, profile.RightEulerOffset));

                localPos = hand.LocalPosition + hand.LocalRotation * posOff;
                localRot = hand.LocalRotation * rotOff;
            }

            Vector3 userPos = new Vector3(Plugin.HandPosOffsetX.Value, Plugin.HandPosOffsetY.Value, Plugin.HandPosOffsetZ.Value);
            Vector3 userRot = new Vector3(Plugin.HandRotOffsetX.Value, Plugin.HandRotOffsetY.Value, Plugin.HandRotOffsetZ.Value);

            if (userPos.sqrMagnitude > 0.0000001f)
            {
                localPos += localRot * MirrorPosition(side, userPos);
            }
            if (userRot.sqrMagnitude > 0.0001f)
            {
                localRot *= Quaternion.Euler(MirrorEuler(side, userRot));
            }
        }

        public static void GetCalibratedAimPose(VRHandSide side, out Vector3 localPos, out Quaternion localRot)
        {
            var hand = VRInput.GetHand(side);
            if (hand.HasAimPose)
            {
                localPos = hand.PointerLocalPosition;
                localRot = hand.PointerLocalRotation;
            }
            else
            {
                GetCalibratedHandPose(side, out localPos, out localRot);
            }
        }

        private static Vector3 MirrorPosition(VRHandSide side, Vector3 rightPos)
        {
            return side == VRHandSide.Left
                ? new Vector3(-rightPos.x, rightPos.y, rightPos.z)
                : rightPos;
        }

        private static Vector3 MirrorEuler(VRHandSide side, Vector3 rightEuler)
        {
            return side == VRHandSide.Left
                ? new Vector3(rightEuler.x, -rightEuler.y, -rightEuler.z)
                : rightEuler;
        }
    }
}
