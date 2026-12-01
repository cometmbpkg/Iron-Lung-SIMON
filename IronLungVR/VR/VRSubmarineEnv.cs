using IronLungVR.Interactions;
using IronLungVR.UI;
using UnityEngine;

namespace IronLungVR.VR
{
    public class VRSubmarineEnv : MonoBehaviour
    {
        public static VRSubmarineEnv Instance { get; private set; }

        private VRRig _rig;
        private MainComputerController _mainComp;
        private Light _cameraScreenLight;
        private float _screenCurrentIntensity;
        private float _screenTargetIntensity;
        private float _screenFlashIntensity;
        private float _photoClearTime = -1f;

        private Light _chestFlashlight;

        private static readonly string[] ExcludedColliderKeywords =
        {
            "flare", "bulb", "trigger", "eye", "blood", "water",
            "particle", "canvas", "indicator", "blinker", "needle", "text",
            "fire", "smoke", "monster", "fakesub", "extinguisher", "note", "map",
            "button", "switch", "handle", "simon", "ironlungvr"
        };

        public static void Setup(VRRig rig)
        {
            if (rig == null || !rig.IsMainScene) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("VRSubmarineEnv");
            Instance = go.AddComponent<VRSubmarineEnv>();
            Instance._rig = rig;
            Instance.Initialize();
        }

        private void Initialize()
        {
            AddSubColliders();
            SetupCameraScreenLight();
            SetupChestFlashlight();
        }

        private void AddSubColliders()
        {
            Bounds subBounds = new Bounds(new Vector3(69.7f, -10.1f, -123.1f), new Vector3(7.6f, 4.4f, 5.2f));

            var filters = FindObjectsOfType<MeshFilter>();
            foreach (var mf in filters)
            {
                if (mf == null || mf.sharedMesh == null) continue;
                GameObject go = mf.gameObject;
                if (!go.activeInHierarchy) continue;

                var mr = go.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                if (!subBounds.Intersects(mr.bounds)) continue;
                if (SkipCollider(go, mr.bounds)) continue;

                var existingCols = go.GetComponents<Collider>();
                bool hasExactMeshCol = false;
                bool hasTrigger = false;
                for (int i = 0; i < existingCols.Length; i++)
                {
                    if (existingCols[i] == null) continue;
                    if (existingCols[i].isTrigger) { hasTrigger = true; break; }
                    if (existingCols[i] is MeshCollider emc && !emc.convex && emc.sharedMesh == mf.sharedMesh)
                    {
                        hasExactMeshCol = true;
                    }
                }
                if (hasTrigger || hasExactMeshCol) continue;

                try
                {
                    if (!mf.sharedMesh.isReadable && mf.sharedMesh.vertexCount == 0) continue;
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = false;

                    for (int i = 0; i < existingCols.Length; i++)
                    {
                        var old = existingCols[i];
                        if (old == null || old == mc || old.isTrigger) continue;
                        old.enabled = false;
                    }
                }
                catch
                {
                }
            }
        }

        private bool SkipCollider(GameObject go, Bounds bounds)
        {
            if (bounds.size.magnitude < 0.04f || bounds.size.magnitude > 22.0f) return true;

            Transform t = go.transform;
            if (_rig != null)
            {
                if (_rig.PlayerController != null && t.IsChildOf(_rig.PlayerController.transform)) return true;
                if (_rig.VROrigin != null && t.IsChildOf(_rig.VROrigin)) return true;
                if (_rig.FullBodyAvatar != null && t.IsChildOf(_rig.FullBodyAvatar.transform)) return true;
            }

            if (go.GetComponent<Light>() != null) return true;
            if (go.GetComponentInParent<ImportantObjectClass>() != null) return true;
            if (go.GetComponentInParent<VRGrabbableProp>() != null) return true;
            if (go.GetComponentInParent<VRKeyboardKey>() != null) return true;
            if (go.GetComponentInParent<Canvas>() != null) return true;
            if (go.GetComponentInParent<TMPro.TMP_Text>() != null) return true;

            string lower = go.name.ToLowerInvariant();
            string parentLower = t.parent != null ? t.parent.name.ToLowerInvariant() : "";
            for (int i = 0; i < ExcludedColliderKeywords.Length; i++)
            {
                string kw = ExcludedColliderKeywords[i];
                if (lower.Contains(kw) || parentLower.Contains(kw)) return true;
            }

            return false;
        }

        private void SetupCameraScreenLight()
        {
            Renderer screenRenderer = null;
            _mainComp = FindObjectOfType<MainComputerController>();
            if (_mainComp != null && _mainComp.TargetMat != null)
            {
                foreach (var r in FindObjectsOfType<Renderer>())
                {
                    if (r == null) continue;
                    var mats = r.sharedMaterials;
                    if (mats == null) continue;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == _mainComp.TargetMat)
                        {
                            screenRenderer = r;
                            break;
                        }
                    }
                    if (screenRenderer != null) break;
                }
            }

            Vector3 lightPos;
            if (screenRenderer != null)
            {
                Bounds b = screenRenderer.bounds;
                Vector3 toCenter = new Vector3(69.5f, b.center.y, -123.5f) - b.center;
                toCenter.y = 0f;
                if (toCenter.sqrMagnitude < 0.001f) toCenter = Vector3.right;
                toCenter.Normalize();
                lightPos = b.center + toCenter * 0.28f;
            }
            else
            {
                GameObject screenObj = GameObject.Find("CameraScreen") ?? GameObject.Find("VisualScreen") ?? GameObject.Find("CameraScreen (1)");
                if (screenObj != null)
                {
                    var r = screenObj.GetComponent<Renderer>();
                    Bounds b = r != null ? r.bounds : new Bounds(screenObj.transform.position, Vector3.one * 0.4f);
                    Vector3 toCenter = new Vector3(69.5f, b.center.y, -123.5f) - b.center;
                    toCenter.y = 0f;
                    if (toCenter.sqrMagnitude < 0.001f) toCenter = Vector3.right;
                    toCenter.Normalize();
                    lightPos = b.center + toCenter * 0.28f;
                }
                else
                {
                    lightPos = new Vector3(67.75f, -9.85f, -123.5f);
                }
            }

            var lightGo = new GameObject("CameraScreenLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.position = lightPos;

            _cameraScreenLight = lightGo.AddComponent<Light>();
            _cameraScreenLight.type = LightType.Point;
            _cameraScreenLight.renderMode = LightRenderMode.ForcePixel;
            _cameraScreenLight.color = new Color(0.82f, 0.92f, 0.88f, 1f);
            _cameraScreenLight.range = 4.2f;
            _cameraScreenLight.intensity = 0f;
            _cameraScreenLight.enabled = false;
            _cameraScreenLight.shadows = LightShadows.None;
        }

        private void SetupChestFlashlight()
        {
            var flObj = GameObject.Find("Flashlight");
            if (flObj == null) return;
            _chestFlashlight = flObj.GetComponent<Light>();
            if (_chestFlashlight != null)
            {
                _chestFlashlight.transform.SetParent(null, true);
            }
        }

        public void OnCameraShutterStarted()
        {
            _photoClearTime = -1f;
            _screenFlashIntensity = 0f;
            _screenTargetIntensity = 0f;
        }

        public void OnCameraPictureDeveloped()
        {
            _screenFlashIntensity = 1.2f;
            _screenTargetIntensity = 2.25f;
            _photoClearTime = Time.unscaledTime + 8.0f;
        }

        public void OnCameraScreenReset()
        {
            _photoClearTime = -1f;
            _screenFlashIntensity = 0f;
            _screenTargetIntensity = 0f;
        }

        private void LateUpdate()
        {
            if (_photoClearTime > 0f && Time.unscaledTime >= _photoClearTime)
            {
                _photoClearTime = -1f;
                if (_mainComp == null) _mainComp = FindObjectOfType<MainComputerController>();
                _mainComp?.ResetScreen();
                OnCameraScreenReset();
            }

            if (_cameraScreenLight != null)
            {
                float dt = Time.unscaledDeltaTime;
                _screenCurrentIntensity = Mathf.MoveTowards(_screenCurrentIntensity, _screenTargetIntensity, dt * 8f);
                _screenFlashIntensity = Mathf.MoveTowards(_screenFlashIntensity, 0f, dt * 2.4f);
                float total = _screenCurrentIntensity + _screenFlashIntensity;
                if (total > 0.01f)
                {
                    float flicker = 0.96f + 0.04f * Mathf.Sin(Time.unscaledTime * 23f);
                    _cameraScreenLight.intensity = total * flicker;
                    if (!_cameraScreenLight.enabled) _cameraScreenLight.enabled = true;
                }
                else if (_cameraScreenLight.enabled)
                {
                    _cameraScreenLight.intensity = 0f;
                    _cameraScreenLight.enabled = false;
                }
            }

            if (_chestFlashlight != null && _rig != null && _rig.MainCamera != null)
            {
                if (_rig.FullBodyAvatar != null && _rig.FullBodyAvatar.TryGetRightUpperChestPose(out Vector3 chestPos, out Quaternion chestRot))
                {
                    _chestFlashlight.transform.position = chestPos;
                    _chestFlashlight.transform.rotation = chestRot;
                }
                else
                {
                    Transform camT = _rig.MainCamera.transform;
                    Vector3 flatFwd = camT.forward;
                    flatFwd.y = 0f;
                    if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
                    flatFwd.Normalize();
                    Vector3 right = Vector3.Cross(Vector3.up, flatFwd).normalized;
                    _chestFlashlight.transform.position = camT.position + right * 0.13f - Vector3.up * 0.24f + flatFwd * 0.03f;
                    _chestFlashlight.transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
