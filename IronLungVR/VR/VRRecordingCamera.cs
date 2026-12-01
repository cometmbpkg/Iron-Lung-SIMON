using System.Reflection;
using IronLungVR.UI;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;
using UnityEngine.XR;

namespace IronLungVR.VR
{
    public class VRRecordingCamera : MonoBehaviour
    {
        public static VRRecordingCamera Instance { get; private set; }

        private VRRig _rig;
        private Camera _recCam;
        private PostProcessLayer _recPostLayer;
        private VRFadeOverlay _registeredFade;
        private bool _isActive;
        private bool _hasPose;

        public static void Setup(VRRig rig)
        {
            if (rig == null) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("VRRecordingCameraHost");
            Instance = go.AddComponent<VRRecordingCamera>();
            Instance._rig = rig;
            Instance.ApplyState(Plugin.RecordingCamera.Value);
        }

        public static void SetEnabled(bool enabled)
        {
            if (Instance != null)
            {
                Instance.ApplyState(enabled);
            }
            else
            {
                SetMirrorMode(enabled ? XRMirrorViewBlitMode.None : XRMirrorViewBlitMode.LeftEye);
            }
        }

        private void ApplyState(bool enable)
        {
            _isActive = enable;

            if (enable)
            {
                EnsureCameraCreated();
                SetMirrorMode(XRMirrorViewBlitMode.None);
                if (_recCam != null)
                {
                    _recCam.gameObject.SetActive(true);
                    _recCam.enabled = true;
                    _hasPose = false;
                    SnapToMainCamera();
                    VRFadeOverlay.Instance?.RegisterExtraCamera(_recCam);
                    _registeredFade = VRFadeOverlay.Instance;
                }
            }
            else
            {
                if (_recCam != null)
                {
                    VRFadeOverlay.Instance?.UnregisterExtraCamera(_recCam);
                    _registeredFade = null;
                    _recCam.enabled = false;
                    _recCam.gameObject.SetActive(false);
                }
                SetMirrorMode(XRMirrorViewBlitMode.LeftEye);
            }
        }

        private void EnsureCameraCreated()
        {
            if (_recCam != null) return;

            var camGo = new GameObject("VRRecordingCamera");
            camGo.transform.SetParent(transform, false);
            _recCam = camGo.AddComponent<Camera>();
            _recCam.stereoTargetEye = StereoTargetEyeMask.None;
            _recCam.targetTexture = null;
            _recCam.fieldOfView = 88f;
            _recCam.depth = 50f;
            _recCam.rect = new Rect(0f, 0f, 1f, 1f);

            CopyPostProcess();
        }

        private void CopyPostProcess()
        {
            if (_recCam == null || _rig == null || _rig.MainCamera == null || _recPostLayer != null) return;

            var srcLayer = _rig.MainCamera.GetComponent<PostProcessLayer>();
            if (srcLayer == null) return;

            try
            {
                var resField = typeof(PostProcessLayer).GetField("m_Resources", BindingFlags.Instance | BindingFlags.NonPublic);
                var resources = resField?.GetValue(srcLayer) as PostProcessResources;

                _recPostLayer = _recCam.gameObject.AddComponent<PostProcessLayer>();
                if (resources != null) _recPostLayer.Init(resources);
                _recPostLayer.volumeLayer = srcLayer.volumeLayer;
                _recPostLayer.volumeTrigger = _recCam.transform;
                _recPostLayer.antialiasingMode = srcLayer.antialiasingMode;
                _recPostLayer.stopNaNPropagation = srcLayer.stopNaNPropagation;
                _recPostLayer.fog = srcLayer.fog;
                _recPostLayer.enabled = srcLayer.enabled;
            }
            catch
            {
            }
        }

        private void SnapToMainCamera()
        {
            if (_recCam == null || _rig == null || _rig.MainCamera == null) return;
            Transform src = _rig.MainCamera.transform;
            _recCam.transform.position = src.position;
            _recCam.transform.rotation = src.rotation;
            SyncCameraSettings(_rig.MainCamera);
            _hasPose = true;
        }

        private void SyncCameraSettings(Camera src)
        {
            _recCam.clearFlags = src.clearFlags;
            _recCam.backgroundColor = src.backgroundColor;
            _recCam.cullingMask = src.cullingMask;
            _recCam.nearClipPlane = src.nearClipPlane;
            _recCam.farClipPlane = src.farClipPlane;
            _recCam.renderingPath = src.renderingPath;
            _recCam.allowHDR = src.allowHDR;
            _recCam.allowMSAA = src.allowMSAA;
            _recCam.depth = src.depth + 50f;

            if (_recPostLayer == null) CopyPostProcess();
            if (_recPostLayer != null)
            {
                var srcLayer = src.GetComponent<PostProcessLayer>();
                if (srcLayer != null)
                {
                    _recPostLayer.enabled = srcLayer.enabled;
                    _recPostLayer.volumeLayer = srcLayer.volumeLayer;
                }
            }
        }

        private void LateUpdate()
        {
            if (!_isActive || _recCam == null || _rig == null || _rig.MainCamera == null) return;

            Camera src = _rig.MainCamera;
            SyncCameraSettings(src);

            var currentFade = VRFadeOverlay.Instance;
            if (currentFade != null && currentFade != _registeredFade)
            {
                currentFade.RegisterExtraCamera(_recCam);
                _registeredFade = currentFade;
            }

            Vector3 targetPos = src.transform.position;
            Quaternion targetRot = src.transform.rotation;

            _recCam.transform.position = targetPos;
            if (!_hasPose)
            {
                _recCam.transform.rotation = targetRot;
                _hasPose = true;
            }
            else
            {
                float rotT = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
                _recCam.transform.rotation = Quaternion.Slerp(_recCam.transform.rotation, targetRot, rotT);
            }
        }

        private static void SetMirrorMode(int mode)
        {
            try
            {
                var disp = OpenXRBootstrap.DisplaySubsystem;
                if (disp != null && disp.running)
                {
                    disp.SetPreferredMirrorBlitMode(mode);
                }
            }
            catch { }
        }

        private void OnDestroy()
        {
            if (_recCam != null)
            {
                VRFadeOverlay.Instance?.UnregisterExtraCamera(_recCam);
            }
            if (Instance == this) Instance = null;
        }
    }
}
