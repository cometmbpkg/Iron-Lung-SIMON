using System;
using IronLungVR.Interactions;
using IronLungVR.UI;
using UnityEngine;

namespace IronLungVR.VR
{
    [DefaultExecutionOrder(-30000)]
    public class VRRig : MonoBehaviour
    {
        public static VRRig Instance { get; private set; }

        public Transform VROrigin { get; private set; }
        public Camera MainCamera { get; private set; }
        public Transform LeftHandTransform { get; private set; }
        public Transform RightHandTransform { get; private set; }
        public Transform LeftGripTransform { get; private set; }
        public Transform RightGripTransform { get; private set; }
        public Transform LeftAimTransform { get; private set; }
        public Transform RightAimTransform { get; private set; }
        public VRHandInteractor LeftInteractor { get; private set; }
        public VRHandInteractor RightInteractor { get; private set; }
        public VRFullBodyAvatar FullBodyAvatar { get; private set; }

        private GameObject _leftControllerVisual;
        private GameObject _rightControllerVisual;
        private bool _leftVisualLoaded;
        private bool _rightVisualLoaded;

        public bool IsMainScene { get; private set; }
        public MyCharacterControllerScript PlayerController { get; private set; }
        public MyMouseLook MouseLook { get; private set; }
        public InteractScript Interact { get; private set; }
        public PlayerEventScript PlayerEvent { get; private set; }

        private Vector3 _originBaseLocalPos;
        private CharacterController _playerCC;
        private float _footLocalY = -1.0f;
        private bool _hasInitialHeadSample;
        private bool _snapTurnReady = true;
        private float _calibratedHeightOffset;
        private bool _hasCalibratedHeight;
        private bool _isVirtualCrouched;
        private float _virtualCrouchOffset;

        public float FloorWorldY
        {
            get
            {
                if (IsMainScene && PlayerController != null)
                    return PlayerController.transform.TransformPoint(new Vector3(0f, _footLocalY, 0f)).y;
                return VROrigin != null ? VROrigin.position.y + _virtualCrouchOffset : 0f;
            }
        }

        private float _currentRumble;
        private float _rumbleDecay = 12f;
        private float _nextRumbleHapticTime;
        private Vector3 _currentShakeOffset;

        private TerminalScript _terminal;
        private NoteScript _note;

        public static float GetFlatYaw(Transform t)
        {
            Vector3 fwd = Vector3.Cross(t.right, Vector3.up);
            if (fwd.sqrMagnitude < 0.01f)
            {
                fwd = new Vector3(t.forward.x, 0f, t.forward.z);
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            }
            fwd.y = 0f;
            fwd.Normalize();
            return Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        }

        public static void SetupForScene(string sceneName)
        {
            if (!OpenXRBootstrap.IsRunning) return;

            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }

            var rigObj = new GameObject("IronLungVR_RigController");
            var rig = rigObj.AddComponent<VRRig>();
            rig.InitializeForScene(sceneName);
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRenderPoses;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRenderPoses;
        }

        private void InitializeForScene(string sceneName)
        {
            Instance = this;
            IsMainScene = sceneName.Equals("MainScene", StringComparison.OrdinalIgnoreCase);

            GameObject camObj = GameObject.Find("PlayerCamera");
            if (camObj != null)
            {
                MainCamera = camObj.GetComponent<Camera>();
            }
            if (MainCamera == null)
            {
                MainCamera = Camera.main;
            }
            if (MainCamera == null)
            {
                var cams = FindObjectsOfType<Camera>();
                foreach (var c in cams)
                {
                    if (c.enabled && c.targetTexture == null)
                    {
                        MainCamera = c;
                        break;
                    }
                }
            }

            if (MainCamera == null)
            {
                Plugin.Log.LogWarning($"Main camera not found in '{sceneName}', creating fallback.");
                var fallback = new GameObject("VR_FallbackCamera");
                MainCamera = fallback.AddComponent<Camera>();
                MainCamera.clearFlags = CameraClearFlags.SolidColor;
                MainCamera.backgroundColor = Color.black;
                MainCamera.tag = "MainCamera";
            }

            ConfigureCameraForVR(MainCamera, sceneName);

            var originGo = new GameObject("IronLungVR_Origin");
            VROrigin = originGo.transform;

            if (IsMainScene)
            {
                var playerObj = GameObject.Find("Player");
                if (playerObj != null)
                {
                    PlayerController = playerObj.GetComponent<MyCharacterControllerScript>();
                    MouseLook = MainCamera.GetComponent<MyMouseLook>();
                    Interact = MainCamera.GetComponent<InteractScript>();

                    if (Interact != null && Interact.Extinguisher != null && !Interact.HasExtinguisher)
                    {
                        Interact.Extinguisher.SetActive(false);
                    }

                    var termObj = GameObject.Find("TerminalCanvas");
                    if (termObj != null) _terminal = termObj.GetComponent<TerminalScript>();
                    var evObj = GameObject.Find("PlayerEventManager");
                    if (evObj != null)
                    {
                        PlayerEvent = evObj.GetComponent<PlayerEventScript>();

                        if (PlayerEvent != null && PlayerEvent.Tutorial != null)
                        {
                            PlayerEvent.Tutorial.alpha = 0f;
                            PlayerEvent.Tutorial.gameObject.SetActive(false);
                        }
                    }
                    var noteObj = GameObject.Find("Note");
                    if (noteObj != null) _note = noteObj.GetComponent<NoteScript>();

                    VROrigin.SetParent(playerObj.transform, false);
                    float footLocalY = -1.0f;
                    var cc = playerObj.GetComponent<CharacterController>();
                    _playerCC = cc;
                    if (cc != null)
                    {
                        // teeny tiny body collider so that you can walk up to shit.
                        cc.radius = Mathf.Clamp(Plugin.PlayerColliderRadius.Value, 0.04f, 0.5f);
                        cc.skinWidth = Mathf.Min(cc.skinWidth, 0.01f);
                        cc.minMoveDistance = 0f;
                        footLocalY = cc.center.y - cc.height * 0.5f;
                        _footLocalY = footLocalY;
                        cc.height = Mathf.Min(cc.height, 1.48f);
                        cc.center = new Vector3(0f, _footLocalY + cc.height * 0.5f, 0f);
                    }
                    else
                    {
                        footLocalY = MainCamera.transform.localPosition.y - 1.6f;
                        _footLocalY = footLocalY;
                    }

                    _originBaseLocalPos = new Vector3(0f, footLocalY, 0f);
                    VROrigin.localPosition = _originBaseLocalPos;
                    VROrigin.localRotation = Quaternion.identity;

                    MainCamera.transform.SetParent(VROrigin, false);
                    MainCamera.transform.localPosition = Vector3.zero;
                    MainCamera.transform.localRotation = Quaternion.identity;
                    MainCamera.transform.localScale = Vector3.one;
                }
                else
                {
                    AttachOriginAtCamera(MainCamera);
                }
            }
            else
            {
                AttachOriginAtCamera(MainCamera);
            }

            CreateHandRigs();
            ApplyTrackingTransforms();
            VRRecordingCamera.Setup(this);
            if (IsMainScene)
            {
                VRHeadClipGuard.Setup(this);
                VRSubmarineHaptics.Setup(this);
                VRSubmarineEnv.Setup(this);
            }
            else if (sceneName.Equals("Menu", StringComparison.OrdinalIgnoreCase))
            {
                WrapMenuEnvironment360();
            }
        }

        private void WrapMenuEnvironment360()
        {
            var wrapRoot = new GameObject("IronLungVR_Menu360Wrap");
            Vector3 center = VROrigin != null ? VROrigin.position : Vector3.zero;
            if (MainCamera != null)
            {
                MainCamera.farClipPlane = Mathf.Max(MainCamera.farClipPlane, 1200f);
            }

            var ocean = GameObject.Find("Plane (1)");
            if (ocean != null)
            {
                var r = ocean.GetComponent<Renderer>();
                Vector3 sz = r != null ? r.bounds.size : new Vector3(100f, 1f, 100f);
                float minSpan = Mathf.Max(Mathf.Min(sz.x, sz.z), 10f);
                float mul = Mathf.Max(1400f / minSpan, 7f);

                Vector3 s = ocean.transform.localScale;
                if (Mathf.Abs(Vector3.Dot(ocean.transform.up, Vector3.up)) > 0.7f)
                {
                    ocean.transform.localScale = new Vector3(s.x * mul, s.y, s.z * mul);
                }
                else
                {
                    ocean.transform.localScale = new Vector3(s.x * mul, s.y * mul, s.z);
                }

                if (r != null)
                {
                    Vector3 bCenter = r.bounds.center;
                    ocean.transform.position += new Vector3(center.x - bCenter.x, 0f, center.z - bCenter.z);
                }
                else
                {
                    ocean.transform.position = new Vector3(center.x, ocean.transform.position.y, center.z);
                }

                if (r != null && r.material != null)
                {
                    Material mat = r.material;
                    string[] texProps = { "_MainTex", "_BumpMap", "_DetailAlbedoMap", "_DetailNormalMap" };
                    for (int i = 0; i < texProps.Length; i++)
                    {
                        if (mat.HasProperty(texProps[i]))
                        {
                            mat.SetTextureScale(texProps[i], mat.GetTextureScale(texProps[i]) * mul);
                        }
                    }
                }
            }

            var stars = GameObject.Find("stars");
            if (stars != null)
            {
                for (int a = 90; a <= 270; a += 90)
                {
                    var clone = Instantiate(stars, wrapRoot.transform, true);
                    clone.name = $"StarsWrap_{a}";
                    clone.transform.RotateAround(center, Vector3.up, a);
                }
            }

            var terrain = Terrain.activeTerrain;
            if (terrain != null && terrain.terrainData != null)
            {
                var td = terrain.terrainData;
                Vector3 tPos = terrain.transform.position;
                Vector3 tSize = td.size;
                Vector3 tCenter = tPos + new Vector3(tSize.x * 0.5f, 0f, tSize.z * 0.5f);
                float oceanY = ocean != null ? ocean.transform.position.y : (center.y - 3f);

                Vector3 toTerrain = new Vector3(tCenter.x - center.x, 0f, tCenter.z - center.z);
                if (toTerrain.sqrMagnitude < 0.01f) toTerrain = VROrigin != null ? VROrigin.forward : Vector3.forward;
                toTerrain.y = 0f;
                toTerrain.Normalize();

                BuildHorizonMountainRing(wrapRoot.transform, new Vector3(center.x, oceanY - 1.5f, center.z),
                    Mathf.Clamp(Vector3.Distance(new Vector3(center.x, 0f, center.z), new Vector3(tCenter.x, 0f, tCenter.z)) + 40f, 140f, 380f),
                    toTerrain,
                    terrain);

                var fillLightGo = new GameObject("MenuBackFillLight");
                fillLightGo.transform.SetParent(wrapRoot.transform, false);
                Vector3 fillDir = (-toTerrain + Vector3.left * 0.45f + Vector3.down * 0.65f).normalized;
                fillLightGo.transform.rotation = Quaternion.LookRotation(fillDir, Vector3.up);
                var fillLight = fillLightGo.AddComponent<Light>();
                fillLight.type = LightType.Directional;
                fillLight.color = new Color(0.55f, 0.36f, 0.34f, 1f);
                fillLight.intensity = 0.45f;
                fillLight.shadows = LightShadows.None;
            }
        }

        private static void BuildHorizonMountainRing(Transform parent, Vector3 ringCenter, float radius, Vector3 frontDir, Terrain srcTerrain)
        {
            const int segs = 72;
            var verts = new Vector3[(segs + 1) * 2];
            var uvs = new Vector2[(segs + 1) * 2];
            var tris = new int[segs * 6];

            var rng = new System.Random(4207);
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                float ang = t * Mathf.PI * 2f;
                float x = Mathf.Sin(ang) * radius;
                float z = Mathf.Cos(ang) * radius;

                Vector3 radialDir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                float frontDot = Vector3.Dot(radialDir, frontDir);
                float backMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, -0.15f, frontDot));
                float ridge = (float)(rng.NextDouble() * 0.65 + 0.35);
                float peakH = (12f + ridge * 26f) * backMask;

                verts[i * 2] = new Vector3(x, -4f, z);
                verts[i * 2 + 1] = new Vector3(x, peakH, z);
                uvs[i * 2] = new Vector2(t * 16f, 0f);
                uvs[i * 2 + 1] = new Vector2(t * 16f, 1f);
            }

            for (int i = 0; i < segs; i++)
            {
                int b = i * 2;
                int ti = i * 6;
                tris[ti] = b;
                tris[ti + 1] = b + 1;
                tris[ti + 2] = b + 2;
                tris[ti + 3] = b + 1;
                tris[ti + 4] = b + 3;
                tris[ti + 5] = b + 2;
            }

            var mesh = new Mesh { name = "MenuHorizonRing" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();

            var go = new GameObject("MenuHorizonMountains");
            go.transform.SetParent(parent, false);
            go.transform.position = ringCenter;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader) { color = new Color(0.32f, 0.32f, 0.34f, 1f) };
            if (srcTerrain.terrainData.terrainLayers != null && srcTerrain.terrainData.terrainLayers.Length > 0 &&
                srcTerrain.terrainData.terrainLayers[0].diffuseTexture != null)
            {
                mat.mainTexture = srcTerrain.terrainData.terrainLayers[0].diffuseTexture;
                mat.color = new Color(0.65f, 0.65f, 0.68f, 1f);
            }
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.05f);
            mr.sharedMaterial = mat;
        }

        private void AttachOriginAtCamera(Camera cam)
        {
            VROrigin.position = cam.transform.position - new Vector3(0f, 1.5f, 0f);
            VROrigin.rotation = Quaternion.Euler(0f, cam.transform.eulerAngles.y, 0f);
            _originBaseLocalPos = VROrigin.position;

            cam.transform.SetParent(VROrigin, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.localRotation = Quaternion.identity;
            cam.transform.localScale = Vector3.one;
        }

        private void ConfigureCameraForVR(Camera cam, string sceneName)
        {
            cam.stereoTargetEye = StereoTargetEyeMask.Both;
            cam.nearClipPlane = Mathf.Min(cam.nearClipPlane, 0.03f);

            if (!IsMainScene)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                RenderSettings.skybox = null;
            }

            var aspectOverride = cam.GetComponent<OverrideAspectRatio>();
            if (aspectOverride != null)
            {
                aspectOverride.enabled = false;
            }

            var blit = cam.GetComponent<BlitRenderTexture>();
            if (blit != null)
            {
                blit.enabled = false;
            }

            foreach (var mb in cam.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                string typeName = mb.GetType().Name;
                if (typeName.Contains("Twirl") || typeName.Contains("VHS") || typeName.Contains("CRT") || typeName.Contains("Fisheye"))
                {
                    mb.enabled = false;
                }
            }

            var listener = cam.GetComponent<AudioListener>();
            if (listener != null) listener.enabled = true;
        }

        private void CreateHandRigs()
        {
            var leftHandGo = new GameObject("IronLungVR_LeftHand");
            leftHandGo.transform.SetParent(VROrigin, false);
            LeftHandTransform = leftHandGo.transform;

            var rightHandGo = new GameObject("IronLungVR_RightHand");
            rightHandGo.transform.SetParent(VROrigin, false);
            RightHandTransform = rightHandGo.transform;

            var leftGripGo = new GameObject("IronLungVR_LeftGrip");
            leftGripGo.transform.SetParent(VROrigin, false);
            LeftGripTransform = leftGripGo.transform;

            var rightGripGo = new GameObject("IronLungVR_RightGrip");
            rightGripGo.transform.SetParent(VROrigin, false);
            RightGripTransform = rightGripGo.transform;

            var leftAimGo = new GameObject("IronLungVR_LeftAim");
            leftAimGo.transform.SetParent(VROrigin, false);
            LeftAimTransform = leftAimGo.transform;

            var rightAimGo = new GameObject("IronLungVR_RightAim");
            rightAimGo.transform.SetParent(VROrigin, false);
            RightAimTransform = rightAimGo.transform;

            LeftInteractor = LeftHandTransform.gameObject.AddComponent<VRHandInteractor>();
            LeftInteractor.Initialize(VRHandSide.Left, this, LeftAimTransform);

            RightInteractor = RightHandTransform.gameObject.AddComponent<VRHandInteractor>();
            RightInteractor.Initialize(VRHandSide.Right, this, RightAimTransform);

            FullBodyAvatar = VRFullBodyAvatar.Create(this);
            TryAttachControllerModels();
            RefreshAvatarMode();
        }

        public void RefreshAvatarMode()
        {
            bool useSimon = Plugin.UseSimonAvatar.Value && FullBodyAvatar != null;
            if (FullBodyAvatar != null) FullBodyAvatar.SetVisible(useSimon);
            if (_leftControllerVisual != null) _leftControllerVisual.SetActive(!useSimon);
            if (_rightControllerVisual != null) _rightControllerVisual.SetActive(!useSimon);
        }

        public void SetCalibrationVoidVisuals(bool active, int layer, bool showSimonBody)
        {
            if (active)
            {
                if (FullBodyAvatar != null)
                {
                    FullBodyAvatar.SetVisible(showSimonBody);
                    VRUIManager.SetLayerRecursive(FullBodyAvatar.gameObject, layer);
                }
                if (_leftControllerVisual != null)
                {
                    _leftControllerVisual.SetActive(!showSimonBody);
                    VRUIManager.SetLayerRecursive(_leftControllerVisual, layer);
                }
                if (_rightControllerVisual != null)
                {
                    _rightControllerVisual.SetActive(!showSimonBody);
                    VRUIManager.SetLayerRecursive(_rightControllerVisual, layer);
                }
                LeftInteractor?.SetVisualLayer(layer);
                RightInteractor?.SetVisualLayer(layer);
            }
            else
            {
                if (FullBodyAvatar != null) VRUIManager.SetLayerRecursive(FullBodyAvatar.gameObject, layer);
                if (_leftControllerVisual != null) VRUIManager.SetLayerRecursive(_leftControllerVisual, layer);
                if (_rightControllerVisual != null) VRUIManager.SetLayerRecursive(_rightControllerVisual, layer);
                LeftInteractor?.SetVisualLayer(layer);
                RightInteractor?.SetVisualLayer(layer);
                RefreshAvatarMode();
            }
        }

        private void TryAttachControllerModels()
        {
            bool showControllers = !(Plugin.UseSimonAvatar.Value && FullBodyAvatar != null);

            if (!_leftVisualLoaded && VRInput.Left.IsValid)
            {
                _leftVisualLoaded = true;
                _leftControllerVisual = VRControllerModelLoader.CreateControllerVisual(VRHandSide.Left, IsMainScene, out bool isNative);
                if (_leftControllerVisual != null)
                {
                    Transform parent = isNative ? LeftGripTransform : LeftHandTransform;
                    _leftControllerVisual.transform.SetParent(parent, false);
                    _leftControllerVisual.transform.localPosition = Vector3.zero;
                    _leftControllerVisual.transform.localRotation = Quaternion.identity;
                    _leftControllerVisual.SetActive(showControllers);
                }
            }

            if (!_rightVisualLoaded && VRInput.Right.IsValid)
            {
                _rightVisualLoaded = true;
                _rightControllerVisual = VRControllerModelLoader.CreateControllerVisual(VRHandSide.Right, IsMainScene, out bool isNative);
                if (_rightControllerVisual != null)
                {
                    Transform parent = isNative ? RightGripTransform : RightHandTransform;
                    _rightControllerVisual.transform.SetParent(parent, false);
                    _rightControllerVisual.transform.localPosition = Vector3.zero;
                    _rightControllerVisual.transform.localRotation = Quaternion.identity;
                    _rightControllerVisual.SetActive(showControllers);
                }
            }
        }

        public void AddRumble(float amount)
        {
            if (amount > _currentRumble)
            {
                _currentRumble = amount;
            }
        }

        public void Recenter()
        {
            if (!VRInput.HeadValid) return;

            if (Plugin.SeatedMode.Value)
            {
                float targetEyeHeight = 1.55f;
                _calibratedHeightOffset = targetEyeHeight - VRInput.HeadLocalPosition.y;
            }
            else
            {
                _calibratedHeightOffset = 0f;
            }
            _hasCalibratedHeight = true;
            _isVirtualCrouched = false;
            _virtualCrouchOffset = 0f;

            if (IsMainScene && PlayerController != null)
            {
                _originBaseLocalPos.x = -VRInput.HeadLocalPosition.x;
                _originBaseLocalPos.z = -VRInput.HeadLocalPosition.z;
                _hasInitialHeadSample = true;
                ApplyVROriginPosition();
            }

            FullBodyAvatar?.ResetCalibration();
            VRInput.SendHapticBoth(0.25f, 0.05f);
        }

        [BeforeRenderOrder(-30000)]
        private void OnBeforeRenderPoses()
        {
            if (!OpenXRBootstrap.IsRunning || VROrigin == null) return;
            VRInput.UpdatePosesBeforeRender();
            ApplyTrackingTransforms();
            FullBodyAvatar?.UpdatePose(false);
        }

        private void Update()
        {
            if (!OpenXRBootstrap.IsRunning || VROrigin == null) return;

            TryAttachControllerModels();
            ApplyTrackingTransforms();

            if (IsMainScene && PlayerController != null)
            {
                UpdateMainSceneLocomotion();
                UpdateMainSceneTurning();
                UpdateComfortRumble();
            }
            else
            {
                _currentShakeOffset = Vector3.zero;
            }

            ApplyVROriginPosition();
        }

        private void LateUpdate()
        {
            if (!OpenXRBootstrap.IsRunning || VROrigin == null) return;
            ApplyVROriginPosition();
            ApplyTrackingTransforms();
            FullBodyAvatar?.UpdatePose(true);
        }

        private void OnDestroy()
        {
            if (FullBodyAvatar != null) Destroy(FullBodyAvatar.gameObject);
            if (Instance == this) Instance = null;
        }

        private void ApplyTrackingTransforms()
        {
            if (VRInput.HeadValid && MainCamera != null)
            {
                MainCamera.transform.localPosition = VRInput.HeadLocalPosition;
                MainCamera.transform.localRotation = VRInput.HeadLocalRotation;

                if (!_hasCalibratedHeight && VRInput.HeadLocalPosition.y > 0.25f)
                {
                    if (Plugin.SeatedMode.Value)
                        _calibratedHeightOffset = 1.55f - VRInput.HeadLocalPosition.y;
                    _hasCalibratedHeight = true;
                }
            }

            if (LeftHandTransform != null)
            {
                bool active = VRInput.Left.IsValid;
                if (LeftHandTransform.gameObject.activeSelf != active)
                    LeftHandTransform.gameObject.SetActive(active);
                if (LeftGripTransform != null && LeftGripTransform.gameObject.activeSelf != active)
                    LeftGripTransform.gameObject.SetActive(active);
                if (active)
                {
                    VRPoseCalibration.GetCalibratedHandPose(VRHandSide.Left, out Vector3 hPos, out Quaternion hRot);
                    LeftHandTransform.localPosition = hPos;
                    LeftHandTransform.localRotation = hRot;

                    if (LeftGripTransform != null)
                    {
                        LeftGripTransform.localPosition = VRInput.Left.LocalPosition;
                        LeftGripTransform.localRotation = VRInput.Left.LocalRotation;
                    }

                    if (LeftAimTransform != null)
                    {
                        VRPoseCalibration.GetCalibratedAimPose(VRHandSide.Left, out Vector3 aPos, out Quaternion aRot);
                        LeftAimTransform.localPosition = aPos;
                        LeftAimTransform.localRotation = aRot;
                    }
                }
            }

            if (RightHandTransform != null)
            {
                bool active = VRInput.Right.IsValid;
                if (RightHandTransform.gameObject.activeSelf != active)
                    RightHandTransform.gameObject.SetActive(active);
                if (RightGripTransform != null && RightGripTransform.gameObject.activeSelf != active)
                    RightGripTransform.gameObject.SetActive(active);
                if (active)
                {
                    VRPoseCalibration.GetCalibratedHandPose(VRHandSide.Right, out Vector3 hPos, out Quaternion hRot);
                    RightHandTransform.localPosition = hPos;
                    RightHandTransform.localRotation = hRot;

                    if (RightGripTransform != null)
                    {
                        RightGripTransform.localPosition = VRInput.Right.LocalPosition;
                        RightGripTransform.localRotation = VRInput.Right.LocalRotation;
                    }

                    if (RightAimTransform != null)
                    {
                        VRPoseCalibration.GetCalibratedAimPose(VRHandSide.Right, out Vector3 aPos, out Quaternion aRot);
                        RightAimTransform.localPosition = aPos;
                        RightAimTransform.localRotation = aRot;
                    }
                }
            }
        }

        private void ApplyVROriginPosition()
        {
            if (VROrigin == null) return;
            float yOffset = _calibratedHeightOffset + Plugin.HeightOffset.Value - _virtualCrouchOffset;
            if (IsMainScene && PlayerController != null)
            {
                VROrigin.localPosition = new Vector3(
                    _originBaseLocalPos.x + _currentShakeOffset.x,
                    _originBaseLocalPos.y + yOffset + _currentShakeOffset.y,
                    _originBaseLocalPos.z + _currentShakeOffset.z);
            }
            else
            {
                VROrigin.position = new Vector3(_originBaseLocalPos.x, _originBaseLocalPos.y + yOffset, _originBaseLocalPos.z);
            }
        }

        private void UpdateMainSceneLocomotion()
        {
            CharacterController cc = _playerCC != null ? _playerCC : PlayerController.cont;
            if (cc == null)
            {
                cc = PlayerController.GetComponent<CharacterController>();
                _playerCC = cc;
            }
            if (cc == null) return;
            cc.minMoveDistance = 0f;

            if (PlayerEvent != null && PlayerEvent.MyData.DoingFirstPause) return;
            if (PlayerController.MovementDelay > 0f) return;

            bool blockStick = (_terminal != null && _terminal.CanType) ||
                              VRSettingsMenu.IsOpen ||
                              (Interact != null && Interact.ExitPrompt != null && Interact.ExitPrompt.alpha >= 0.99f);

            if (!blockStick && VRInput.Right.IsValid && VRInput.Right.ThumbstickClickDown)
            {
                _isVirtualCrouched = !_isVirtualCrouched;
                VRInput.SendHaptic(VRHandSide.Right, 0.18f, 0.03f);
            }

            float standingEyeH = MainCamera != null ? Mathf.Max(MainCamera.transform.position.y - VROrigin.position.y, 0.85f) : 1.55f;
            float targetCrouchDrop = _isVirtualCrouched ? Mathf.Clamp(standingEyeH - 0.85f, 0.25f, 0.65f) : 0f;
            _virtualCrouchOffset = Mathf.Lerp(_virtualCrouchOffset, targetCrouchDrop, 1f - Mathf.Exp(-12f * Time.deltaTime));
            if (!_isVirtualCrouched && _virtualCrouchOffset < 0.001f) _virtualCrouchOffset = 0f;

            if (VRInput.HeadValid && MainCamera != null)
            {
                float eyeAboveFeet = MainCamera.transform.position.y - FloorWorldY;
                float targetH = Mathf.Clamp(eyeAboveFeet - 0.04f, 0.80f, 1.48f);
                if (Mathf.Abs(cc.height - targetH) > 0.01f)
                {
                    cc.height = targetH;
                    cc.center = new Vector3(0f, _footLocalY + targetH * 0.5f, 0f);
                }

                if (!_hasInitialHeadSample && VRInput.HeadLocalPosition.sqrMagnitude > 0.0001f)
                {
                    _originBaseLocalPos.x = -VRInput.HeadLocalPosition.x;
                    _originBaseLocalPos.z = -VRInput.HeadLocalPosition.z;
                    _hasInitialHeadSample = true;
                    ApplyVROriginPosition();
                }
                else if (_hasInitialHeadSample)
                {
                    ApplyVROriginPosition();
                    Vector3 ccWorldCenter = PlayerController.transform.TransformPoint(cc.center);
                    Vector3 desiredMove = MainCamera.transform.position - ccWorldCenter;
                    desiredMove.y = 0f;

                    float magSq = desiredMove.sqrMagnitude;
                    if (magSq > 0.00000025f)
                    {
                        Vector3 step = magSq > 2.25f ? desiredMove.normalized * 1.5f : desiredMove;
                        Vector3 beforePos = PlayerController.transform.position;
                        cc.Move(step);
                        Vector3 actualWorldMoved = PlayerController.transform.position - beforePos;
                        actualWorldMoved.y = 0f;

                        if (actualWorldMoved.sqrMagnitude > 0.00000001f)
                        {
                            Vector3 actualLocalMoved = PlayerController.transform.InverseTransformVector(actualWorldMoved);
                            _originBaseLocalPos.x -= actualLocalMoved.x;
                            _originBaseLocalPos.z -= actualLocalMoved.z;
                            ApplyVROriginPosition();
                        }
                    }
                }
            }

            if (!blockStick && VRInput.Left.IsValid)
            {
                Vector2 stick = VRInput.Left.Thumbstick;
                if (stick.magnitude > 0.15f)
                {
                    Transform refTransform = (Plugin.HandOrientedMovement.Value && LeftHandTransform != null)
                        ? LeftHandTransform
                        : MainCamera.transform;

                    Vector3 forward = refTransform.forward;
                    forward.y = 0f;
                    if (forward.sqrMagnitude < 0.001f) forward = PlayerController.transform.forward;
                    forward.Normalize();

                    Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
                    Vector3 moveDir = forward * stick.y + right * stick.x;
                    if (moveDir.magnitude > 1f) moveDir.Normalize();

                    float speed = Mathf.Max(PlayerController.maxwalkspeed, 1.4f);
                    float vrWalkSpeed = Mathf.Clamp(speed, 1.2f, 2.2f);
                    cc.Move(moveDir * vrWalkSpeed * Time.deltaTime);

                    if (_note != null && _note.NoteState() && stick.magnitude > 0.5f)
                    {
                        _note.ToggleNote(false);
                    }
                }
            }

            if (!cc.isGrounded)
            {
                cc.Move(new Vector3(0f, -4.5f * Time.deltaTime, 0f));
            }
        }

        private void UpdateMainSceneTurning()
        {
            if (!VRInput.Right.IsValid) return;
            if (PlayerEvent != null && PlayerEvent.MyData.DoingFirstPause) return;
            if (_terminal != null && _terminal.CanType) return;
            if (VRSettingsMenu.IsOpen) return;

            float turnX = VRInput.Right.Thumbstick.x;
            float deltaYaw = 0f;

            if (Plugin.SnapTurn.Value)
            {
                if (Mathf.Abs(turnX) > 0.65f)
                {
                    if (_snapTurnReady)
                    {
                        deltaYaw = Mathf.Sign(turnX) * Plugin.SnapTurnAngle.Value;
                        _snapTurnReady = false;
                        VRInput.SendHaptic(VRHandSide.Right, 0.15f, 0.025f);
                    }
                }
                else if (Mathf.Abs(turnX) < 0.3f)
                {
                    _snapTurnReady = true;
                }
            }
            else
            {
                if (Mathf.Abs(turnX) > 0.15f)
                {
                    deltaYaw = turnX * Plugin.SmoothTurnSpeed.Value * Time.deltaTime;
                }
            }

            if (Mathf.Abs(deltaYaw) > 0.001f)
            {
                ApplyVROriginPosition();
                Vector3 headWorldBefore = MainCamera.transform.position;
                PlayerController.transform.Rotate(0f, deltaYaw, 0f, Space.World);
                Vector3 headWorldAfter = MainCamera.transform.position;
                Vector3 drift = headWorldBefore - headWorldAfter;
                drift.y = 0f;
                if (drift.sqrMagnitude > 0.000001f)
                {
                    Vector3 localDrift = VROrigin.InverseTransformDirection(drift);
                    _originBaseLocalPos.x += localDrift.x;
                    _originBaseLocalPos.z += localDrift.z;
                }
            }
        }

        private void UpdateComfortRumble()
        {
            if (MouseLook != null && MouseLook.RumbleAmount > 0.01f)
            {
                _currentRumble = Mathf.Max(_currentRumble, MouseLook.RumbleAmount);
                MouseLook.RumbleAmount = Mathf.Max(0f, MouseLook.RumbleAmount - Time.deltaTime * Mathf.Max(MouseLook.RumbleDecrease, 5f));
            }

            if (_currentRumble > 0.01f)
            {
                if (Time.unscaledTime >= _nextRumbleHapticTime)
                {
                    float hapticAmp = Mathf.Clamp01(_currentRumble / 10f);
                    VRInput.SendHapticBoth(hapticAmp, 0.08f);
                    _nextRumbleHapticTime = Time.unscaledTime + 0.06f;
                }

                float shakeScale = Plugin.ShakeIntensity.Value * 0.004f * Mathf.Min(_currentRumble, 12f);
                if (shakeScale > 0.0001f)
                {
                    _currentShakeOffset = new Vector3(
                        UnityEngine.Random.Range(-shakeScale, shakeScale),
                        UnityEngine.Random.Range(-shakeScale, shakeScale),
                        UnityEngine.Random.Range(-shakeScale, shakeScale));
                }
                else
                {
                    _currentShakeOffset = Vector3.zero;
                }

                _currentRumble = Mathf.Max(0f, _currentRumble - Time.deltaTime * _rumbleDecay);
            }
            else
            {
                _currentShakeOffset = Vector3.zero;
            }
        }
    }
}
