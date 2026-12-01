using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace IronLungVR.VR
{
    public class VRFullBodyAvatar : MonoBehaviour
    {
        private class BoneData
        {
            public string Name;
            public int ParentIndex;
            public Vector3 RestPos;
            public Vector3 RestTail;
        }

        private class CachedAvatarAsset
        {
            public BoneData[] Bones;
            public Mesh Mesh;
            public Texture2D[] Textures;
            public Material[] MenuMaterials;
            public Material[] MainSceneMaterials;
            public int[] SubmeshMatIndices;
        }

        private static CachedAvatarAsset _cached;
        private static bool _loadAttempted;

        private VRRig _rig;
        private Transform _avatarRoot;
        private Transform[] _boneTransforms;
        private Dictionary<string, int> _boneIndex;
        private SkinnedMeshRenderer _smr;

        private int _iHips = -1, _iSpine = -1, _iChest = -1, _iNeck = -1;
        private int _iLShoulder = -1, _iLArm = -1, _iLElbow = -1, _iLWrist = -1, _iLMid = -1, _iLThumb0 = -1, _iLThumb1 = -1;
        private int _iRShoulder = -1, _iRArm = -1, _iRElbow = -1, _iRWrist = -1, _iRMid = -1, _iRThumb0 = -1, _iRThumb1 = -1;
        private int _iLLeg = -1, _iLKnee = -1, _iLAnkle = -1;
        private int _iRLeg = -1, _iRKnee = -1, _iRAnkle = -1;

        private float _standingEyeHeight = 1.65f;
        private float _bodyYaw;
        private bool _hasBodyYaw;
        private Vector3 _prevHipsXZ;
        private bool _hasPrevHips;
        private float _walkPhase;
        private float _smoothSpeed;
        private float _smoothCrouchT;
        private Vector3 _smoothMoveDir = Vector3.forward;

        private float _leftFingerCurl;
        private float _rightFingerCurl;
        private float _leftThumbCurl;
        private float _rightThumbCurl;

        private Vector3 _leftElbowPoleLocal = new Vector3(-0.6f, -0.55f, -0.58f);
        private Vector3 _rightElbowPoleLocal = new Vector3(0.6f, -0.55f, -0.58f);

        private const float RestEyeHeight = 1.745f;
        private const float RestHipsY = 1.017f;
        private const float WristToPalmOffset = 0.075f;
        private static readonly Quaternion SimonHandToVR = Quaternion.Euler(-90f, 0f, 0f);

        public static VRFullBodyAvatar Create(VRRig rig)
        {
            if (rig == null) return null;
            var asset = LoadAsset();
            if (asset == null) return null;

            var go = new GameObject("IronLungVR_SimonAvatar");
            var comp = go.AddComponent<VRFullBodyAvatar>();
            comp.Initialize(rig, asset);
            return comp;
        }

        public void SetVisible(bool visible)
        {
            if (_avatarRoot != null && _avatarRoot.gameObject.activeSelf != visible)
            {
                _avatarRoot.gameObject.SetActive(visible);
            }
        }

        public bool TryGetRightUpperChestPose(out Vector3 worldPos, out Quaternion worldRot)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;
            if (_avatarRoot == null || !_avatarRoot.gameObject.activeSelf || _iChest < 0 || _boneTransforms == null)
                return false;

            Transform chestT = _boneTransforms[_iChest];
            if (chestT == null) return false;

            float s = _avatarRoot.localScale.x;
            worldPos = chestT.position + chestT.rotation * (new Vector3(0.115f, 0.145f, 0.135f) * s);
            worldRot = chestT.rotation;
            return true;
        }

        public bool TryGetFingertipWorldPos(VRHandSide side, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (_avatarRoot == null || !_avatarRoot.gameObject.activeSelf || _cached == null || _boneTransforms == null)
                return false;

            int iMid = side == VRHandSide.Left ? _iLMid : _iRMid;
            if (iMid < 0 || iMid >= _boneTransforms.Length) return false;

            Transform midT = _boneTransforms[iMid];
            if (midT == null) return false;

            Vector3 localTip = _cached.Bones[iMid].RestTail - _cached.Bones[iMid].RestPos;
            worldPos = midT.TransformPoint(localTip);
            return true;
        }

        public void ResetCalibration()
        {
            if (Plugin.CalibratedHeight.Value > 0.8f)
            {
                _standingEyeHeight = Plugin.CalibratedHeight.Value;
            }
            else if (_rig != null && _rig.MainCamera != null && _rig.VROrigin != null)
            {
                float h = _rig.MainCamera.transform.position.y - _rig.FloorWorldY;
                if (h > 0.9f && h < 2.2f) _standingEyeHeight = h;
            }
            _hasBodyYaw = false;
        }

        public bool CalibrateFromTPose(out float measuredHeight, out float measuredArmScale)
        {
            measuredHeight = _standingEyeHeight;
            measuredArmScale = Plugin.CalibratedArmScale.Value;
            if (_rig == null || _rig.MainCamera == null || _rig.VROrigin == null || _cached == null) return false;

            float eyeH = Mathf.Clamp(_rig.MainCamera.transform.position.y - _rig.FloorWorldY, 0.95f, 2.20f);
            _standingEyeHeight = eyeH;
            measuredHeight = eyeH;

            float heightScale = Mathf.Clamp(eyeH / RestEyeHeight, 0.72f, 1.28f);

            if (VRInput.Left.IsValid && VRInput.Right.IsValid && _rig.LeftHandTransform != null && _rig.RightHandTransform != null)
            {
                float handSpan = Vector3.Distance(_rig.LeftHandTransform.position, _rig.RightHandTransform.position);
                if (handSpan > 0.65f)
                {
                    float shoulderHalf = _iLArm >= 0 ? Mathf.Abs(_cached.Bones[_iLArm].RestPos.x) : 0.177f;
                    float l1Rest = (_iLArm >= 0 && _iLElbow >= 0)
                        ? Vector3.Distance(_cached.Bones[_iLArm].RestPos, _cached.Bones[_iLElbow].RestPos)
                        : 0.283f;
                    float l2Rest = (_iLElbow >= 0 && _iLWrist >= 0)
                        ? Vector3.Distance(_cached.Bones[_iLElbow].RestPos, _cached.Bones[_iLWrist].RestPos)
                        : 0.305f;
                    float oneArmRest = l1Rest + l2Rest + WristToPalmOffset;
                    float shoulderSpan = 2f * shoulderHalf * heightScale;
                    float armSpanDesired = Mathf.Max(handSpan - shoulderSpan, 0.35f);
                    measuredArmScale = Mathf.Clamp((armSpanDesired / (2f * oneArmRest * heightScale)) * 1.05f, 0.70f, 1.55f);
                }
            }

            Plugin.CalibratedHeight.Value = (float)Math.Round(measuredHeight, 3);
            Plugin.CalibratedArmScale.Value = (float)Math.Round(measuredArmScale, 3);
            Plugin.Instance?.Config.Save();

            _hasBodyYaw = false;
            VRInput.SendHapticBoth(0.55f, 0.10f);
            return true;
        }

        private void Initialize(VRRig rig, CachedAvatarAsset asset)
        {
            _rig = rig;
            _avatarRoot = new GameObject("SimonRoot").transform;
            _avatarRoot.SetParent(transform, false);

            int boneCount = asset.Bones.Length;
            _boneTransforms = new Transform[boneCount];
            _boneIndex = new Dictionary<string, int>(boneCount, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < boneCount; i++)
            {
                var bd = asset.Bones[i];
                var bgo = new GameObject(bd.Name);
                _boneTransforms[i] = bgo.transform;
                _boneIndex[bd.Name] = i;
            }

            for (int i = 0; i < boneCount; i++)
            {
                var bd = asset.Bones[i];
                if (bd.ParentIndex >= 0 && bd.ParentIndex < boneCount)
                {
                    _boneTransforms[i].SetParent(_boneTransforms[bd.ParentIndex], false);
                    _boneTransforms[i].localPosition = bd.RestPos - asset.Bones[bd.ParentIndex].RestPos;
                }
                else
                {
                    _boneTransforms[i].SetParent(_avatarRoot, false);
                    _boneTransforms[i].localPosition = bd.RestPos;
                }
                _boneTransforms[i].localRotation = Quaternion.identity;
                _boneTransforms[i].localScale = Vector3.one;
            }

            CacheBoneIndices();

            var meshGo = new GameObject("SimonSkinnedMesh");
            meshGo.transform.SetParent(_avatarRoot, false);
            meshGo.layer = 0;

            _smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            _smr.sharedMesh = asset.Mesh;
            _smr.bones = _boneTransforms;
            _smr.rootBone = _iHips >= 0 ? _boneTransforms[_iHips] : _boneTransforms[0];
            _smr.updateWhenOffscreen = true;
            _smr.shadowCastingMode = ShadowCastingMode.On;
            _smr.receiveShadows = true;

            Material[] matPool = rig.IsMainScene ? asset.MainSceneMaterials : asset.MenuMaterials;
            var subMats = new Material[asset.SubmeshMatIndices.Length];
            for (int i = 0; i < subMats.Length; i++)
            {
                int mi = asset.SubmeshMatIndices[i];
                subMats[i] = (mi >= 0 && mi < matPool.Length) ? matPool[mi] : matPool[0];
            }
            _smr.sharedMaterials = subMats;
        }

        private void CacheBoneIndices()
        {
            int Idx(string name) => _boneIndex.TryGetValue(name, out int idx) ? idx : -1;

            _iHips = Idx("Hips");
            _iSpine = Idx("Spine");
            _iChest = Idx("Chest");
            _iNeck = Idx("Neck");

            _iLShoulder = Idx("Left shoulder");
            _iLArm = Idx("Left arm");
            _iLElbow = Idx("Left elbow");
            _iLWrist = Idx("Left wrist");
            _iLMid = Idx("MiddleFinger1_L");
            _iLThumb0 = Idx("Thumb0_L");
            _iLThumb1 = Idx("Thumb1_L");

            _iRShoulder = Idx("Right shoulder");
            _iRArm = Idx("Right arm");
            _iRElbow = Idx("Right elbow");
            _iRWrist = Idx("Right wrist");
            _iRMid = Idx("MiddleFinger1_R");
            _iRThumb0 = Idx("Thumb0_R");
            _iRThumb1 = Idx("Thumb1_R");

            _iLLeg = Idx("Left leg");
            _iLKnee = Idx("Left leg.001");
            _iLAnkle = Idx("Left ankle");

            _iRLeg = Idx("Right leg");
            _iRKnee = Idx("Right leg.001");
            _iRAnkle = Idx("Right ankle");
        }

        public void UpdatePose(bool advanceSmoothing = true)
        {
            if (_avatarRoot == null || !_avatarRoot.gameObject.activeSelf || _rig == null || _rig.MainCamera == null || _rig.VROrigin == null)
                return;

            var asset = _cached;
            if (asset == null || _iHips < 0) return;

            Vector3 eyePos = _rig.MainCamera.transform.position;
            Vector3 eyeFwd = _rig.MainCamera.transform.forward;
            float floorY = _rig.FloorWorldY;

            float currentEyeH = Mathf.Clamp(eyePos.y - floorY, 0.45f, 2.20f);
            bool hasManualHeight = Plugin.CalibratedHeight.Value > 0.8f;
            if (hasManualHeight)
            {
                _standingEyeHeight = Plugin.CalibratedHeight.Value;
            }
            else if (advanceSmoothing && currentEyeH > _standingEyeHeight && currentEyeH < 2.15f)
            {
                _standingEyeHeight = Mathf.Lerp(_standingEyeHeight, currentEyeH, Time.unscaledDeltaTime * 3f);
            }
            float scale = Mathf.Clamp(_standingEyeHeight / RestEyeHeight, 0.72f, 1.28f);
            _avatarRoot.localScale = Vector3.one * scale;

            float lookDownFactor = Mathf.Clamp01(-eyeFwd.y);
            float headYaw = VRRig.GetFlatYaw(_rig.MainCamera.transform);
            if (!_hasBodyYaw)
            {
                _bodyYaw = headYaw;
                _hasBodyYaw = true;
            }
            else if (advanceSmoothing)
            {
                float yawDelta = Mathf.DeltaAngle(_bodyYaw, headYaw);
                if (Mathf.Abs(yawDelta) > 135f && lookDownFactor < 0.7f)
                {
                    _bodyYaw = headYaw;
                }
                else
                {
                    float followRate = Mathf.Abs(yawDelta) > 28f ? 10f : 3.5f;
                    if (lookDownFactor > 0.7f) followRate *= 0.35f;
                    _bodyYaw = Mathf.LerpAngle(_bodyYaw, headYaw, 1f - Mathf.Exp(-followRate * Time.unscaledDeltaTime));
                }
            }

            Quaternion bodyRot = Quaternion.Euler(0f, _bodyYaw, 0f);
            Vector3 bodyFwd = bodyRot * Vector3.forward;
            Vector3 bodyRight = bodyRot * Vector3.right;

            float rawDrop = Mathf.Max(0f, _standingEyeHeight - currentEyeH - 0.045f * scale);
            float maxDrop = Mathf.Max(_standingEyeHeight * 0.56f, 0.68f * scale);
            float targetCrouchT = Mathf.Clamp01(rawDrop / maxDrop);
            if (advanceSmoothing)
            {
                float cRate = 1f - Mathf.Exp(-14f * Mathf.Max(Time.unscaledDeltaTime, 0.0001f));
                _smoothCrouchT = Mathf.Lerp(_smoothCrouchT, targetCrouchT, cRate);
            }
            float crouchT = _smoothCrouchT;
            float crouchEase = crouchT * crouchT * (3f - 2f * crouchT);

            ResetLocalPose(asset);

            float hipPitch = crouchEase * 16f;
            float spinePitch = crouchEase * 14f;
            float chestPitch = crouchEase * 12f;

            float neckBackOffset = (0.145f + lookDownFactor * 0.035f + crouchEase * 0.045f) * scale;
            float neckDownOffset = (0.156f - crouchEase * 0.010f) * scale;
            Vector3 desiredNeckPos = new Vector3(
                eyePos.x - bodyFwd.x * neckBackOffset,
                eyePos.y - neckDownOffset,
                eyePos.z - bodyFwd.z * neckBackOffset);

            float approxHipsY = Mathf.Max(floorY + RestHipsY * scale - rawDrop * 0.85f, floorY + 0.30f * scale);
            Vector3 approxHipsPos = new Vector3(desiredNeckPos.x, approxHipsY, desiredNeckPos.z);

            _avatarRoot.position = new Vector3(approxHipsPos.x, floorY, approxHipsPos.z);
            _avatarRoot.rotation = bodyRot;

            Transform hipsT = _boneTransforms[_iHips];
            hipsT.position = approxHipsPos;
            hipsT.rotation = bodyRot * Quaternion.Euler(hipPitch, 0f, 0f);

            if (_iSpine >= 0) _boneTransforms[_iSpine].localRotation = Quaternion.Euler(spinePitch, 0f, 0f);
            if (_iChest >= 0) _boneTransforms[_iChest].localRotation = Quaternion.Euler(chestPitch, 0f, 0f);
            if (_iNeck >= 0) _boneTransforms[_iNeck].localRotation = Quaternion.Euler(-(hipPitch + spinePitch + chestPitch) * 0.75f, 0f, 0f);

            if (_iNeck >= 0)
            {
                Vector3 neckDelta = desiredNeckPos - _boneTransforms[_iNeck].position;
                Vector3 solvedHips = hipsT.position + neckDelta;
                float minHipsY = floorY + 0.30f * scale;
                float maxHipsY = floorY + RestHipsY * scale;
                solvedHips.y = Mathf.Clamp(solvedHips.y, minHipsY, maxHipsY);
                hipsT.position = solvedHips;
                _avatarRoot.position = new Vector3(solvedHips.x, floorY, solvedHips.z);
            }

            if (advanceSmoothing)
            {
                Vector3 hipsXZ = new Vector3(hipsT.position.x, 0f, hipsT.position.z);
                if (!_hasPrevHips)
                {
                    _prevHipsXZ = hipsXZ;
                    _hasPrevHips = true;
                }
                float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
                Vector3 moveDelta = hipsXZ - _prevHipsXZ;
                _prevHipsXZ = hipsXZ;

                float rawSpeed = moveDelta.magnitude / dt;
                if (rawSpeed > 4.5f) rawSpeed = 0f;
                _smoothSpeed = Mathf.Lerp(_smoothSpeed, rawSpeed, 1f - Mathf.Exp(-10f * dt));
                if (rawSpeed > 0.08f && moveDelta.sqrMagnitude > 0.000001f)
                {
                    _smoothMoveDir = Vector3.Slerp(_smoothMoveDir, moveDelta.normalized, 1f - Mathf.Exp(-10f * dt));
                }
                if (_smoothSpeed > 0.06f)
                {
                    _walkPhase += _smoothSpeed * dt * 4.4f;
                }
            }

            Vector3 footBaseXZ = Vector3.Lerp(
                new Vector3(hipsT.position.x, 0f, hipsT.position.z),
                new Vector3(eyePos.x - bodyFwd.x * (0.08f * scale), 0f, eyePos.z - bodyFwd.z * (0.08f * scale)),
                crouchEase * 0.85f);

            SolveLegIK(asset, true, scale, floorY, bodyFwd, bodyRight, footBaseXZ, crouchEase);
            SolveLegIK(asset, false, scale, floorY, bodyFwd, bodyRight, footBaseXZ, crouchEase);

            SolveArmIK(asset, VRHandSide.Left, scale, bodyFwd, bodyRight, advanceSmoothing);
            SolveArmIK(asset, VRHandSide.Right, scale, bodyFwd, bodyRight, advanceSmoothing);
        }

        private void ResetLocalPose(CachedAvatarAsset asset)
        {
            for (int i = 0; i < _boneTransforms.Length; i++)
            {
                var bd = asset.Bones[i];
                if (bd.ParentIndex >= 0)
                {
                    _boneTransforms[i].localPosition = bd.RestPos - asset.Bones[bd.ParentIndex].RestPos;
                }
                _boneTransforms[i].localRotation = Quaternion.identity;
            }
        }

        private void SolveArmIK(CachedAvatarAsset asset, VRHandSide side, float scale, Vector3 bodyFwd, Vector3 bodyRight, bool advanceSmoothing)
        {
            bool isLeft = side == VRHandSide.Left;
            Transform handT = isLeft ? _rig.LeftHandTransform : _rig.RightHandTransform;
            var handState = VRInput.GetHand(side);
            var interactor = isLeft ? _rig.LeftInteractor : _rig.RightInteractor;

            int iShoulder = isLeft ? _iLShoulder : _iRShoulder;
            int iArm = isLeft ? _iLArm : _iRArm;
            int iElbow = isLeft ? _iLElbow : _iRElbow;
            int iWrist = isLeft ? _iLWrist : _iRWrist;
            int iMid = isLeft ? _iLMid : _iRMid;
            int iThumb0 = isLeft ? _iLThumb0 : _iRThumb0;
            int iThumb1 = isLeft ? _iLThumb1 : _iRThumb1;

            if (iArm < 0 || iElbow < 0 || iWrist < 0 || handT == null || !handState.IsValid) return;

            Quaternion targetHandRot = handT.rotation;
            Vector3 targetWristPos = handT.position - targetHandRot * Vector3.forward * (WristToPalmOffset * scale);
            float sideSign = isLeft ? -1f : 1f;
            Quaternion invBodyRot = Quaternion.Inverse(_avatarRoot.rotation);

            if (iShoulder >= 0)
            {
                Transform shT = _boneTransforms[iShoulder];
                Vector3 localTarget = invBodyRot * (targetWristPos - shT.position);
                float armSpan = (Vector3.Distance(asset.Bones[iArm].RestPos, asset.Bones[iElbow].RestPos) +
                                 Vector3.Distance(asset.Bones[iElbow].RestPos, asset.Bones[iWrist].RestPos)) * scale;
                float normY = Mathf.Clamp(localTarget.y / Mathf.Max(armSpan, 0.1f), -0.6f, 1f);
                float normZ = Mathf.Clamp(localTarget.z / Mathf.Max(armSpan, 0.1f), -0.4f, 1f);
                float elevDeg = Mathf.Clamp(normY * 22f, -8f, 20f);
                float protractDeg = Mathf.Clamp(normZ * 20f, -8f, 20f);
                shT.localRotation = Quaternion.Euler(0f, -sideSign * protractDeg, sideSign * elevDeg);
            }

            Transform armT = _boneTransforms[iArm];
            Transform elbowT = _boneTransforms[iElbow];
            Transform wristT = _boneTransforms[iWrist];

            float armScale = Mathf.Clamp(Plugin.CalibratedArmScale.Value, 0.70f, 1.55f);
            float baseL1 = Vector3.Distance(asset.Bones[iArm].RestPos, asset.Bones[iElbow].RestPos) * scale * armScale;
            float baseL2 = Vector3.Distance(asset.Bones[iElbow].RestPos, asset.Bones[iWrist].RestPos) * scale * armScale;
            float baseTotalLen = baseL1 + baseL2;

            Vector3 preToW = targetWristPos - armT.position;
            float preDist = preToW.magnitude;
            if (preDist > baseTotalLen * 0.72f && preDist > 0.001f)
            {
                float pullT = Mathf.Clamp01((preDist / Mathf.Max(baseTotalLen, 0.1f) - 0.72f) / 0.38f);
                float pullAmt = pullT * 0.075f * scale;
                armT.position += (preToW / preDist) * pullAmt;
            }

            Vector3 S = armT.position;
            Vector3 toW = targetWristPos - S;
            float dist = toW.magnitude;
            if (dist < 0.001f) return;

            float reachStretch = 1f;
            float baseMaxDist = baseTotalLen * 0.994f;
            if (dist > baseMaxDist && baseMaxDist > 0.05f)
            {
                reachStretch = Mathf.Clamp(dist / baseMaxDist, 1f, 1.32f);
            }

            float effectiveArmScale = armScale * reachStretch;
            elbowT.localPosition = (asset.Bones[iElbow].RestPos - asset.Bones[iArm].RestPos) * effectiveArmScale;
            wristT.localPosition = (asset.Bones[iWrist].RestPos - asset.Bones[iElbow].RestPos) * effectiveArmScale;

            float L1 = baseL1 * reachStretch;
            float L2 = baseL2 * reachStretch;
            float totalLen = L1 + L2;

            float minDist = Mathf.Abs(L1 - L2) + 0.015f;
            float maxDist = totalLen * 0.996f;
            float clampedDist = Mathf.Clamp(dist, minDist, maxDist);
            Vector3 dirSW = toW / dist;

            Vector3 bendDir = GetElbowBend(
                isLeft, sideSign, scale, S, targetWristPos, dirSW, clampedDist, totalLen,
                targetHandRot, bodyFwd, bodyRight, invBodyRot, advanceSmoothing);

            float cosA = Mathf.Clamp((L1 * L1 + clampedDist * clampedDist - L2 * L2) / (2f * L1 * clampedDist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 E = S + dirSW * (L1 * cosA) + bendDir * (L1 * sinA);

            E = PushElbowOut(E, S, dirSW, L1, cosA, sinA, sideSign, scale, bodyRight);

            Vector3 finalBendDir = E - (S + dirSW * (L1 * cosA));
            finalBendDir = finalBendDir.sqrMagnitude > 0.00001f ? finalBendDir.normalized : bendDir;

            Vector3 restUpperDir = (asset.Bones[iElbow].RestPos - asset.Bones[iArm].RestPos).normalized;
            Vector3 restForeDir = (asset.Bones[iWrist].RestPos - asset.Bones[iElbow].RestPos).normalized;
            Vector3 restElbowBend = Vector3.back;

            armT.rotation = AlignBoneWithPole(restUpperDir, restElbowBend, (E - S).normalized, finalBendDir, _avatarRoot.rotation);

            Vector3 foreDir = (targetWristPos - E).normalized;
            if (foreDir.sqrMagnitude < 0.0001f) foreDir = dirSW;
            Quaternion targetWristWorldRot = targetHandRot * SimonHandToVR;
            Vector3 wristBackHint = targetWristWorldRot * Vector3.back;
            Vector3 forePole = Vector3.Slerp(finalBendDir, wristBackHint, 0.45f);
            elbowT.rotation = AlignBoneWithPole(restForeDir, restElbowBend, foreDir, forePole, _avatarRoot.rotation);

            wristT.rotation = targetWristWorldRot;

            if (advanceSmoothing)
            {
                bool holdingExt = interactor != null && interactor.IsHoldingExtinguisher;
                bool holdingProp = interactor != null && interactor.HeldProp != null;
                float targetFinger = Mathf.Max(handState.Grip, handState.Trigger * 0.72f);
                if (holdingExt) targetFinger = Mathf.Max(targetFinger, 0.85f);
                else if (holdingProp) targetFinger = Mathf.Max(targetFinger, 0.55f);
                else targetFinger = Mathf.Max(targetFinger, 0.10f);

                float targetThumb = Mathf.Max(handState.Grip * 0.85f, handState.Trigger * 0.65f);
                if (holdingExt) targetThumb = Mathf.Max(targetThumb, 0.80f);

                float lerpT = 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime);
                if (isLeft)
                {
                    _leftFingerCurl = Mathf.Lerp(_leftFingerCurl, targetFinger, lerpT);
                    _leftThumbCurl = Mathf.Lerp(_leftThumbCurl, targetThumb, lerpT);
                }
                else
                {
                    _rightFingerCurl = Mathf.Lerp(_rightFingerCurl, targetFinger, lerpT);
                    _rightThumbCurl = Mathf.Lerp(_rightThumbCurl, targetThumb, lerpT);
                }
            }

            ApplyFingerCurl(isLeft, iMid, iThumb0, iThumb1, isLeft ? _leftFingerCurl : _rightFingerCurl, isLeft ? _leftThumbCurl : _rightThumbCurl);
        }

        private Vector3 GetElbowBend(
            bool isLeft, float sideSign, float scale, Vector3 shoulderPos, Vector3 wristPos, Vector3 dirSW,
            float clampedDist, float totalLen, Quaternion handRot, Vector3 bodyFwd, Vector3 bodyRight,
            Quaternion invBodyRot, bool advanceSmoothing)
        {
            Vector3 localW = invBodyRot * (wristPos - shoulderPos);
            float normX = localW.x / Mathf.Max(totalLen, 0.1f);
            float normY = localW.y / Mathf.Max(totalLen, 0.1f);
            float normZ = localW.z / Mathf.Max(totalLen, 0.1f);
            float reachRatio = Mathf.Clamp01(clampedDist / Mathf.Max(totalLen, 0.1f));

            Vector3 palmInward = handRot * (isLeft ? Vector3.right : Vector3.left);
            Vector3 handDown = -(handRot * Vector3.up);
            Vector3 handFwd = handRot * Vector3.forward;

            float palmDown = Vector3.Dot(palmInward, Vector3.down);
            float pronation = Mathf.Clamp01(palmDown);
            float supination = Mathf.Clamp01(-palmDown);

            float outWeight = 0.50f + pronation * 0.65f - supination * 0.25f;
            float downWeight = 0.62f + supination * 0.35f + Mathf.Clamp01(normY) * 0.45f - pronation * 0.18f;
            float backWeight = 0.55f - Mathf.Clamp01(normY) * 0.35f + Mathf.Clamp01(-normZ) * 0.55f;

            float crossBody = Mathf.Clamp01(-normX * sideSign + 0.10f);
            outWeight -= crossBody * 0.22f;
            backWeight -= crossBody * 0.40f;
            downWeight += crossBody * 0.35f;

            Vector3 basePoleLocal = new Vector3(sideSign * outWeight, -downWeight, -backWeight);
            Vector3 basePoleWorld = _avatarRoot.rotation * basePoleLocal;

            Vector3 ulnaCue = Vector3.ProjectOnPlane(handDown, dirSW);
            float foreAlign = Mathf.Clamp01(Vector3.Dot(handFwd, dirSW) * 0.5f + 0.5f);
            float ulnaWeight = Mathf.Lerp(0.55f, 0.22f, reachRatio) * (0.4f + 0.6f * foreAlign);

            Vector3 combinedWorld = basePoleWorld;
            if (ulnaCue.sqrMagnitude > 0.001f)
            {
                combinedWorld += ulnaCue.normalized * (ulnaWeight * basePoleWorld.magnitude);
            }

            Vector3 desiredDir = Vector3.ProjectOnPlane(combinedWorld, dirSW);
            if (desiredDir.sqrMagnitude < 0.0001f)
            {
                Vector3 fallbackOut = isLeft ? -bodyRight : bodyRight;
                desiredDir = Vector3.ProjectOnPlane(fallbackOut - bodyFwd * 0.5f + Vector3.down * 0.5f, dirSW);
            }
            desiredDir.Normalize();

            Vector3 desiredLocal = invBodyRot * desiredDir;
            ref Vector3 prevLocal = ref (isLeft ? ref _leftElbowPoleLocal : ref _rightElbowPoleLocal);

            if (advanceSmoothing)
            {
                float t = 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime);
                prevLocal = Vector3.Slerp(prevLocal, desiredLocal, t).normalized;
            }

            Vector3 smoothedWorld = Vector3.ProjectOnPlane(_avatarRoot.rotation * prevLocal, dirSW);
            if (smoothedWorld.sqrMagnitude < 0.0001f) return desiredDir;
            return smoothedWorld.normalized;
        }

        private Vector3 PushElbowOut(Vector3 E, Vector3 S, Vector3 dirSW, float L1, float cosA, float sinA, float sideSign, float scale, Vector3 bodyRight)
        {
            if (_iHips < 0 || _iChest < 0) return E;

            Vector3 hipsP = _boneTransforms[_iHips].position;
            Vector3 chestP = _boneTransforms[_iChest].position;
            Vector3 spineSeg = chestP - hipsP;
            float spineLenSq = spineSeg.sqrMagnitude;
            if (spineLenSq < 0.0001f) return E;

            float t = Mathf.Clamp01(Vector3.Dot(E - hipsP, spineSeg) / spineLenSq);
            Vector3 spineClosest = hipsP + spineSeg * t;
            Vector3 fromSpine = E - spineClosest;
            fromSpine.y *= 0.5f;

            float minTorsoRadius = 0.165f * scale;
            float d = fromSpine.magnitude;
            if (d < minTorsoRadius)
            {
                Vector3 pushOut = Vector3.ProjectOnPlane(bodyRight * sideSign * 0.85f + Vector3.down * 0.25f, dirSW);
                if (pushOut.sqrMagnitude > 0.0001f)
                {
                    pushOut.Normalize();
                    Vector3 curRadial = (E - (S + dirSW * (L1 * cosA))).normalized;
                    float blend = Mathf.Clamp01((minTorsoRadius - d) / minTorsoRadius);
                    Vector3 newBend = Vector3.Slerp(curRadial, pushOut, blend * 0.85f).normalized;
                    return S + dirSW * (L1 * cosA) + newBend * (L1 * sinA);
                }
            }
            return E;
        }

        private void ApplyFingerCurl(bool isLeft, int iMid, int iThumb0, int iThumb1, float fingerCurl, float thumbCurl)
        {
            float sign = isLeft ? 1f : -1f;
            if (iMid >= 0)
            {
                _boneTransforms[iMid].localRotation = Quaternion.Euler(0f, 0f, sign * fingerCurl * 68f);
            }
            if (iThumb0 >= 0)
            {
                _boneTransforms[iThumb0].localRotation = Quaternion.Euler(thumbCurl * 10f, sign * thumbCurl * 26f, sign * thumbCurl * 18f);
            }
            if (iThumb1 >= 0)
            {
                _boneTransforms[iThumb1].localRotation = Quaternion.Euler(0f, sign * thumbCurl * 18f, sign * thumbCurl * 24f);
            }
        }

        private void SolveLegIK(CachedAvatarAsset asset, bool isLeft, float scale, float floorY, Vector3 bodyFwd, Vector3 bodyRight, Vector3 footBaseXZ, float crouchT)
        {
            int iLeg = isLeft ? _iLLeg : _iRLeg;
            int iKnee = isLeft ? _iLKnee : _iRKnee;
            int iAnkle = isLeft ? _iLAnkle : _iRAnkle;
            if (iLeg < 0 || iKnee < 0 || iAnkle < 0) return;

            Transform legT = _boneTransforms[iLeg];
            Transform kneeT = _boneTransforms[iKnee];
            Transform ankleT = _boneTransforms[iAnkle];

            float sideSign = isLeft ? -1f : 1f;
            float L1 = Vector3.Distance(asset.Bones[iLeg].RestPos, asset.Bones[iKnee].RestPos) * scale;
            float L2 = Vector3.Distance(asset.Bones[iKnee].RestPos, asset.Bones[iAnkle].RestPos) * scale;
            float ankleRestY = asset.Bones[iAnkle].RestPos.y * scale;
            float sideOffset = asset.Bones[iAnkle].RestPos.x * scale;

            float widen = sideSign * (isLeft ? 0.085f : 0.055f) * crouchT * scale;
            float crouchFwdOffset = (isLeft ? 0.115f : -0.155f) * crouchT * scale;
            float backHeelLift = (!isLeft && crouchT > 0.25f)
                ? Mathf.InverseLerp(0.25f, 1f, crouchT) * 0.055f * scale
                : 0f;

            float strideScale = 1f - crouchT * 0.55f;
            float strideAmp = Mathf.Clamp01(_smoothSpeed / 1.4f) * strideScale;
            float phase = _walkPhase + (isLeft ? 0f : Mathf.PI);
            float strideForward = Mathf.Sin(phase) * 0.22f * strideAmp * scale;
            float strideLift = Mathf.Max(0f, Mathf.Cos(phase)) * 0.08f * strideAmp * scale;

            Vector3 targetAnkle = new Vector3(footBaseXZ.x, floorY + ankleRestY + strideLift + backHeelLift, footBaseXZ.z)
                + bodyRight * (sideOffset + widen)
                + bodyFwd * crouchFwdOffset
                + _smoothMoveDir * strideForward;

            Vector3 S = legT.position;
            Vector3 toA = targetAnkle - S;
            float dist = toA.magnitude;
            if (dist < 0.001f) return;

            float minDist = Mathf.Abs(L1 - L2) + 0.025f * scale;
            float maxDist = (L1 + L2) * 0.996f;
            float clampedDist = Mathf.Clamp(dist, minDist, maxDist);
            Vector3 dirSA = toA / dist;

            float splayAmt = (isLeft ? 0.42f : 0.26f) * crouchT;
            Vector3 desiredKneePole = (bodyFwd + bodyRight * (sideSign * splayAmt)).normalized;
            Vector3 bendDir = Vector3.ProjectOnPlane(desiredKneePole, dirSA);
            if (bendDir.sqrMagnitude < 0.0001f) bendDir = Vector3.ProjectOnPlane(bodyFwd, dirSA);
            if (bendDir.sqrMagnitude < 0.0001f) bendDir = bodyFwd;
            bendDir.Normalize();

            float cosA = Mathf.Clamp((L1 * L1 + clampedDist * clampedDist - L2 * L2) / (2f * L1 * clampedDist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 K = S + dirSA * (L1 * cosA) + bendDir * (L1 * sinA);

            float minKneeY = floorY + 0.075f * scale;
            if (K.y < minKneeY && sinA > 0.01f)
            {
                Vector3 upProj = Vector3.ProjectOnPlane(Vector3.up, dirSA);
                if (upProj.sqrMagnitude > 0.0001f)
                {
                    upProj.Normalize();
                    float liftT = Mathf.Clamp01((minKneeY - K.y) / (L1 * sinA + 0.001f));
                    bendDir = Vector3.Slerp(bendDir, upProj, liftT).normalized;
                    K = S + dirSA * (L1 * cosA) + bendDir * (L1 * sinA);
                }
            }

            Vector3 restThighDir = (asset.Bones[iKnee].RestPos - asset.Bones[iLeg].RestPos).normalized;
            Vector3 restShinDir = (asset.Bones[iAnkle].RestPos - asset.Bones[iKnee].RestPos).normalized;

            legT.rotation = AlignBoneWithPole(restThighDir, Vector3.forward, (K - S).normalized, bendDir, _avatarRoot.rotation);
            kneeT.rotation = AlignBoneWithPole(restShinDir, Vector3.forward, (targetAnkle - K).normalized, bendDir, _avatarRoot.rotation);

            float footYawOut = sideSign * (isLeft ? 14f : 8f) * crouchT;
            float footHeelPitch = (!isLeft && crouchT > 0.25f)
                ? Mathf.InverseLerp(0.25f, 1f, crouchT) * 28f
                : 0f;
            ankleT.rotation = _avatarRoot.rotation * Quaternion.Euler(footHeelPitch, footYawOut, 0f);
        }

        private static Quaternion AlignBoneWithPole(Vector3 restBoneDirLocal, Vector3 restPoleLocal, Vector3 targetDirWorld, Vector3 targetPoleWorld, Quaternion rootRot)
        {
            Vector3 restDirWorld = rootRot * restBoneDirLocal;
            Quaternion swing = Quaternion.FromToRotation(restDirWorld, targetDirWorld) * rootRot;

            Vector3 currentPole = Vector3.ProjectOnPlane(swing * restPoleLocal, targetDirWorld);
            Vector3 desiredPole = Vector3.ProjectOnPlane(targetPoleWorld, targetDirWorld);
            if (currentPole.sqrMagnitude > 0.0001f && desiredPole.sqrMagnitude > 0.0001f)
            {
                float twistAngle = Vector3.SignedAngle(currentPole.normalized, desiredPole.normalized, targetDirWorld);
                return Quaternion.AngleAxis(twistAngle, targetDirWorld) * swing;
            }
            return swing;
        }

        private static CachedAvatarAsset LoadAsset()
        {
            if (_cached != null) return _cached;
            if (_loadAttempted) return null;
            _loadAttempted = true;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string resName = null;
                foreach (var n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("simon_avatar.bin", StringComparison.OrdinalIgnoreCase))
                    {
                        resName = n;
                        break;
                    }
                }
                if (resName == null)
                {
                    Plugin.Log.LogWarning("Embedded simon_avatar.bin resource not found.");
                    return null;
                }

                using (var stream = asm.GetManifestResourceStream(resName))
                using (var br = new BinaryReader(stream, Encoding.UTF8))
                {
                    byte[] magic = br.ReadBytes(4);
                    if (magic.Length != 4 || magic[0] != 'S' || magic[1] != 'M' || magic[2] != 'V' || magic[3] != 'R')
                        return null;
                    uint version = br.ReadUInt32();
                    if (version != 1) return null;

                    int boneCount = (int)br.ReadUInt32();
                    var bones = new BoneData[boneCount];
                    var bindposes = new Matrix4x4[boneCount];
                    for (int i = 0; i < boneCount; i++)
                    {
                        string name = ReadStr(br);
                        int parentIdx = br.ReadInt32();
                        var head = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        var tail = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        bones[i] = new BoneData { Name = name, ParentIndex = parentIdx, RestPos = head, RestTail = tail };
                        bindposes[i] = Matrix4x4.TRS(-head, Quaternion.identity, Vector3.one);
                    }

                    int matCount = (int)br.ReadUInt32();
                    var textures = new Texture2D[matCount];
                    var menuMats = new Material[matCount];
                    var mainMats = new Material[matCount];
                    for (int i = 0; i < matCount; i++)
                    {
                        string matName = ReadStr(br);
                        int pngLen = (int)br.ReadUInt32();
                        byte[] pngBytes = pngLen > 0 ? br.ReadBytes(pngLen) : null;
                        Texture2D tex = null;
                        if (pngBytes != null && pngBytes.Length > 0)
                        {
                            tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                            if (tex.LoadImage(pngBytes))
                            {
                                tex.name = matName;
                                tex.anisoLevel = 4;
                            }
                            else
                            {
                                Destroy(tex);
                                tex = null;
                            }
                        }
                        textures[i] = tex;
                        menuMats[i] = CreateAvatarMaterial(tex, false);
                        mainMats[i] = CreateAvatarMaterial(tex, true);
                    }

                    int vertCount = (int)br.ReadUInt32();
                    var verts = new Vector3[vertCount];
                    var norms = new Vector3[vertCount];
                    var uvs = new Vector2[vertCount];
                    var bws = new BoneWeight[vertCount];

                    for (int i = 0; i < vertCount; i++)
                    {
                        verts[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        norms[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                        bws[i] = new BoneWeight
                        {
                            boneIndex0 = br.ReadInt32(),
                            boneIndex1 = br.ReadInt32(),
                            boneIndex2 = br.ReadInt32(),
                            boneIndex3 = br.ReadInt32(),
                            weight0 = br.ReadSingle(),
                            weight1 = br.ReadSingle(),
                            weight2 = br.ReadSingle(),
                            weight3 = br.ReadSingle()
                        };
                    }

                    int subCount = (int)br.ReadUInt32();
                    var mesh = new Mesh { name = "SimonAvatarMesh" };
                    mesh.vertices = verts;
                    mesh.normals = norms;
                    mesh.uv = uvs;
                    mesh.boneWeights = bws;
                    mesh.bindposes = bindposes;
                    mesh.subMeshCount = subCount;

                    var subMatIndices = new int[subCount];
                    for (int s = 0; s < subCount; s++)
                    {
                        subMatIndices[s] = (int)br.ReadUInt32();
                        int idxCount = (int)br.ReadUInt32();
                        var tris = new int[idxCount];
                        for (int k = 0; k < idxCount; k++)
                            tris[k] = (int)br.ReadUInt32();
                        mesh.SetTriangles(tris, s);
                    }
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(false);

                    _cached = new CachedAvatarAsset
                    {
                        Bones = bones,
                        Mesh = mesh,
                        Textures = textures,
                        MenuMaterials = menuMats,
                        MainSceneMaterials = mainMats,
                        SubmeshMatIndices = subMatIndices
                    };
                    return _cached;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Failed to load Simon avatar: {ex.Message}");
                return null;
            }
        }

        private static string ReadStr(BinaryReader br)
        {
            int len = (int)br.ReadUInt32();
            return len > 0 ? Encoding.UTF8.GetString(br.ReadBytes(len)) : "";
        }

        private static Material CreateAvatarMaterial(Texture2D tex, bool isMainScene)
        {
            var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader) { color = Color.white };
            if (tex != null) mat.mainTexture = tex;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.10f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                if (tex != null && mat.HasProperty("_EmissionMap"))
                    mat.SetTexture("_EmissionMap", tex);
                float emit = isMainScene ? 0.04f : 0.24f;
                mat.SetColor("_EmissionColor", new Color(emit, emit, emit, 1f));
            }
            return mat;
        }
    }
}
