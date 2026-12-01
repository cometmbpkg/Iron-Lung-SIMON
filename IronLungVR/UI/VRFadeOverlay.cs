using IronLungVR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class VRFadeOverlay : MonoBehaviour
    {
        public static VRFadeOverlay Instance { get; private set; }

        public Color CurrentFadeColor { get; private set; } = Color.clear;
        public bool IsFadeActive => CurrentFadeColor.a > 0.005f;

        private Mesh _sphereMesh;
        private Material _fadeMaterial;
        private CommandBuffer _cmd;

        private CanvasGroup _menuFadeGroup;
        private CanvasGroup _damageGroup;
        private CanvasGroup _deadGroup;
        private CanvasGroup _endGroup;
        private float _headClipAlpha;
        private float _calibrationFadeAlpha;

        public void SetHeadClipAlpha(float alpha)
        {
            _headClipAlpha = Mathf.Clamp01(alpha);
        }

        public void SetCalibrationFadeAlpha(float alpha)
        {
            _calibrationFadeAlpha = Mathf.Clamp01(alpha);
        }

        private Camera _mainCam;
        private readonly System.Collections.Generic.HashSet<Camera> _extraCams = new System.Collections.Generic.HashSet<Camera>();
        private CameraClearFlags _savedClearFlags;
        private Color _savedBgColor;
        private int _savedCullingMask;
        private bool _inBlackoutVoid;
        private bool _savedCamState;

        private const int UILayer = 5;

        public static void Setup(Camera cam, string sceneName)
        {
            if (cam == null) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("IronLungVR_FadeOverlay");
            Instance = go.AddComponent<VRFadeOverlay>();
            Instance.Initialize(cam, sceneName);
        }

        private void Initialize(Camera cam, string sceneName)
        {
            _mainCam = cam;
            _savedClearFlags = cam.clearFlags;
            _savedBgColor = cam.backgroundColor;
            _savedCullingMask = cam.cullingMask;
            _savedCamState = true;

            BuildFadeResources();
            HookSceneFades(sceneName);
        }

        // fun fact, whoever decided to read this: Iron Lung's default fade is just a good ol' quad.
        // this sucked.
        private void BuildFadeResources()
        {
            var temp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphereMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);

            Shader shader = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Sprites/Default");
            _fadeMaterial = new Material(shader);
            _fadeMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            _fadeMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            _fadeMaterial.SetInt("_Cull", (int)CullMode.Off);
            _fadeMaterial.SetInt("_ZWrite", 0);
            _fadeMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
            _fadeMaterial.color = Color.clear;

            _cmd = new CommandBuffer { name = "IronLungVR_FullscreenFade" };
            if (_mainCam != null)
            {
                _mainCam.AddCommandBuffer(CameraEvent.AfterEverything, _cmd);
            }
        }

        public void RegisterExtraCamera(Camera extraCam)
        {
            if (extraCam == null || _cmd == null || extraCam == _mainCam) return;
            if (_extraCams.Add(extraCam))
            {
                extraCam.AddCommandBuffer(CameraEvent.AfterEverything, _cmd);
            }
        }

        public void UnregisterExtraCamera(Camera extraCam)
        {
            if (extraCam == null) return;
            if (_extraCams.Remove(extraCam) && _cmd != null)
            {
                extraCam.RemoveCommandBuffer(CameraEvent.AfterEverything, _cmd);
            }
        }

        private void HookSceneFades(string sceneName)
        {
            var menuCtrl = FindObjectOfType<MenuControllerScript>();
            if (menuCtrl != null && menuCtrl.Fade != null)
            {
                _menuFadeGroup = menuCtrl.Fade.GetComponent<CanvasGroup>();
                HideFullscreenBackgroundImages(menuCtrl.Fade.gameObject);
            }

            var health = FindObjectOfType<PlayerHealthScript>();
            if (health != null && health.DamageGroup != null)
            {
                _damageGroup = health.DamageGroup.GetComponent<CanvasGroup>();
                HideFullscreenBackgroundImages(health.DamageGroup.gameObject);
            }

            var deadObj = GameObject.Find("DeadScreen");
            if (deadObj != null)
            {
                _deadGroup = deadObj.GetComponent<CanvasGroup>();
                HideFullscreenBackgroundImages(deadObj);
                VRUIManager.SetLayerRecursive(deadObj, UILayer);
            }

            var finalScript = FindObjectOfType<FinalCanvasScript>();
            if (finalScript != null && finalScript.EndCanvas != null)
            {
                _endGroup = finalScript.EndCanvas;
                HideFullscreenBackgroundImages(finalScript.EndCanvas.gameObject);
                VRUIManager.SetLayerRecursive(finalScript.gameObject, UILayer);
            }

            foreach (var fade in FindObjectsOfType<FadeInCanvasGroup>(true))
            {
                if (fade == null) continue;
                string n = fade.name;
                if (n.IndexOf("Checkpoint", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (health != null && fade == health.DamageGroup) continue;
                if (menuCtrl != null && fade == menuCtrl.Fade) continue;

                if (fade.GetComponentInChildren<TMPro.TMP_Text>(true) == null && fade.GetComponentInChildren<Text>(true) == null)
                {
                    if (_menuFadeGroup == null)
                    {
                        _menuFadeGroup = fade.GetComponent<CanvasGroup>();
                        HideFullscreenBackgroundImages(fade.gameObject);
                    }
                }
            }
        }

        private void HideFullscreenBackgroundImages(GameObject root)
        {
            if (root == null) return;
            foreach (var img in root.GetComponentsInChildren<Image>(true))
            {
                if (img.GetComponent<Button>() != null || img.GetComponent<Slider>() != null) continue;
                img.enabled = false;
            }
        }

        private void LateUpdate()
        {
            if (_cmd == null || _fadeMaterial == null || _sphereMesh == null || _mainCam == null) return;

            bool wantVoid = (_deadGroup != null && _deadGroup.alpha >= 0.5f) ||
                            (_endGroup != null && _endGroup.alpha >= 0.5f);

            if (wantVoid && !_inBlackoutVoid)
            {
                _savedClearFlags = _mainCam.clearFlags;
                _savedBgColor = _mainCam.backgroundColor;
                _savedCullingMask = _mainCam.cullingMask;
                _mainCam.clearFlags = CameraClearFlags.SolidColor;
                _mainCam.backgroundColor = Color.black;
                _mainCam.cullingMask = 1 << UILayer;
                _inBlackoutVoid = true;
            }
            else if (!wantVoid && _inBlackoutVoid && _savedCamState)
            {
                _mainCam.clearFlags = _savedClearFlags;
                _mainCam.backgroundColor = _savedBgColor;
                _mainCam.cullingMask = _savedCullingMask;
                _inBlackoutVoid = false;
            }

            float blackAlpha = Mathf.Max(_headClipAlpha, _calibrationFadeAlpha);
            if (_menuFadeGroup != null)
            {
                blackAlpha = Mathf.Max(blackAlpha, Mathf.Clamp01(_menuFadeGroup.alpha));
            }
            if (!wantVoid)
            {
                if (_deadGroup != null && _deadGroup.alpha > 0.01f)
                    blackAlpha = Mathf.Max(blackAlpha, Mathf.Clamp01(_deadGroup.alpha * 2f));
                if (_endGroup != null && _endGroup.alpha > 0.01f)
                    blackAlpha = Mathf.Max(blackAlpha, Mathf.Clamp01(_endGroup.alpha * 2f));
            }

            float redAlpha = 0f;
            if (_damageGroup != null && _damageGroup.alpha > 0.01f)
            {
                redAlpha = Mathf.Clamp01(_damageGroup.alpha * 0.55f);
            }

            _cmd.Clear();

            if (blackAlpha > 0.005f)
            {
                CurrentFadeColor = new Color(0f, 0f, 0f, blackAlpha);
                _fadeMaterial.color = CurrentFadeColor;

                Matrix4x4 mtx = Matrix4x4.TRS(_mainCam.transform.position, Quaternion.identity, Vector3.one * 0.35f);
                _cmd.DrawMesh(_sphereMesh, mtx, _fadeMaterial);
            }
            else if (redAlpha > 0.005f)
            {
                CurrentFadeColor = new Color(0.65f, 0.02f, 0.02f, redAlpha);
                _fadeMaterial.color = CurrentFadeColor;
                Matrix4x4 mtx = Matrix4x4.TRS(_mainCam.transform.position, Quaternion.identity, Vector3.one * 0.35f);
                _cmd.DrawMesh(_sphereMesh, mtx, _fadeMaterial);
            }
            else
            {
                CurrentFadeColor = Color.clear;
            }
        }

        private void OnDestroy()
        {
            if (_cmd != null)
            {
                if (_mainCam != null)
                    _mainCam.RemoveCommandBuffer(CameraEvent.AfterEverything, _cmd);
                foreach (var c in _extraCams)
                {
                    if (c != null) c.RemoveCommandBuffer(CameraEvent.AfterEverything, _cmd);
                }
                _extraCams.Clear();
                _cmd.Dispose();
            }
            if (_fadeMaterial != null) Destroy(_fadeMaterial);
            if (Instance == this) Instance = null;
        }
    }
}
