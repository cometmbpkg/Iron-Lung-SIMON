using System;
using IronLungVR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class VRStartupCalibration : MonoBehaviour
    {
        public static VRStartupCalibration Instance { get; private set; }
        public static bool IsActive => Instance != null && Instance._state != CalibrationState.Done;

        private enum CalibrationState
        {
            WaitingForPose,
            PromptTPose,
            VerifyBody,
            FadeOutVoid,
            FadeInMenu,
            Done
        }

        private const int CalibrationVoidLayer = 30;

        private static bool _completedThisSession;

        private Camera _cam;
        private CalibrationState _state = CalibrationState.Done;
        private float _stateTimer;
        private float _holdProgress;
        private float _fadeAlpha;
        private float _measuredHeight;
        private float _measuredArmScale;
        private bool _panelPositioned;
        private float _panelYaw;
        private float _panelTargetYaw;

        private CameraClearFlags _savedClearFlags;
        private Color _savedBgColor;
        private int _savedCullingMask;
        private bool _savedFog;
        private Color _savedAmbient;
        private bool _cameraCaptured;

        private GameObject _voidRoot;
        private Transform _panelPivot;
        private GameObject _canvasObj;
        private Canvas _canvas;
        private RectTransform _panelBackRect;
        private MenuControllerScript _menuCtrl;

        private TMP_Text _titleText;
        private TMP_Text _bodyText;
        private TMP_Text _statusText;
        private Slider _progressSlider;
        private GameObject _promptButtonsRoot;
        private GameObject _verifyButtonsRoot;

        public static void TryStartOnLaunch(Camera cam)
        {
            if (_completedThisSession || cam == null) return;
            StartSequence(cam);
        }

        public static void StartManual(Camera cam)
        {
            if (cam == null) return;
            StartSequence(cam);
        }

        private static void StartSequence(Camera cam)
        {
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }

            var go = new GameObject("IronLungVR_StartupCalibration");
            Instance = go.AddComponent<VRStartupCalibration>();
            Instance.Begin(cam);
        }

        private void Begin(Camera cam)
        {
            _cam = cam;
            _menuCtrl = FindObjectOfType<MenuControllerScript>();

            CaptureAndEnterVoid();
            BuildVoidLighting();
            BuildPanel();

            _state = CalibrationState.WaitingForPose;
            _stateTimer = 0f;
            _holdProgress = 0f;
            _panelPositioned = false;

            ApplyPromptUI();
            SyncVoidVisuals(false);
        }

        private void CaptureAndEnterVoid()
        {
            if (_cam == null || _cameraCaptured) return;

            _savedClearFlags = _cam.clearFlags;
            _savedBgColor = _cam.backgroundColor;
            _savedCullingMask = _cam.cullingMask;
            _savedFog = RenderSettings.fog;
            _savedAmbient = RenderSettings.ambientLight;
            _cameraCaptured = true;

            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Color.black;
            _cam.cullingMask = 1 << CalibrationVoidLayer;
            RenderSettings.fog = false;
            RenderSettings.ambientLight = new Color(0.24f, 0.24f, 0.26f, 1f);
        }

        private void RestoreCameraAndScene()
        {
            if (_cameraCaptured && _cam != null)
            {
                _cam.clearFlags = _savedClearFlags;
                _cam.backgroundColor = _savedBgColor;
                _cam.cullingMask = _savedCullingMask;
                RenderSettings.fog = _savedFog;
                RenderSettings.ambientLight = _savedAmbient;
                _cameraCaptured = false;
            }

            VRRig.Instance?.SetCalibrationVoidVisuals(false, 0, false);

            if (_canvas != null)
            {
                VRUIManager.UnregisterInteractiveCanvas(_canvas);
            }
            if (_voidRoot != null)
            {
                Destroy(_voidRoot);
                _voidRoot = null;
            }
        }

        private void BuildVoidLighting()
        {
            _voidRoot = new GameObject("VRCalibration_VoidRoot");
            _voidRoot.transform.SetParent(transform, false);

            var keyGo = new GameObject("CalibrationKeyLight");
            keyGo.transform.SetParent(_voidRoot.transform, false);
            keyGo.transform.rotation = Quaternion.Euler(42f, 25f, 0f);
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(0.95f, 0.93f, 0.90f, 1f);
            key.intensity = 1.05f;
            key.cullingMask = 1 << CalibrationVoidLayer;
            key.shadows = LightShadows.None;

            var rimGo = new GameObject("CalibrationRimLight");
            rimGo.transform.SetParent(_voidRoot.transform, false);
            rimGo.transform.rotation = Quaternion.Euler(22f, 200f, 0f);
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.color = new Color(0.75f, 0.24f, 0.20f, 1f);
            rim.intensity = 0.55f;
            rim.cullingMask = 1 << CalibrationVoidLayer;
            rim.shadows = LightShadows.None;

            VRUIManager.SetLayerRecursive(_voidRoot, CalibrationVoidLayer);
        }

        private void BuildPanel()
        {
            GameObject template = VRSettingsMenu.VanillaSettingsTemplate;
            if (template == null) return;

            var pivotGo = new GameObject("VRCalibration_PanelPivot");
            pivotGo.transform.SetParent(_voidRoot.transform, false);
            _panelPivot = pivotGo.transform;

            _canvasObj = Instantiate(template, _panelPivot, false);
            _canvasObj.name = "VRCalibration_PanelCanvas";
            _canvasObj.SetActive(true);

            _canvas = _canvasObj.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = 120;
            if (_cam != null) _canvas.worldCamera = _cam;

            var scaler = _canvasObj.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            var cg = _canvasObj.GetComponent<CanvasGroup>();
            if (cg == null) cg = _canvasObj.AddComponent<CanvasGroup>();
            cg.alpha = 1f;
            cg.interactable = true;
            cg.blocksRaycasts = true;

            Transform root = _canvasObj.transform;
            Transform vsyncLabelT = VRSettingsMenu.FindChild(root, "VsyncLabel");
            Transform sensSliderT = VRSettingsMenu.FindChild(root, "SensitivitySlider");
            Transform invLabelT = VRSettingsMenu.FindChild(root, "InvertLabel");
            Transform fovLabelT = VRSettingsMenu.FindChild(root, "FovLabel");
            Transform closeBtnT = VRSettingsMenu.FindChild(root, "CloseSettingsButton");

            Transform backT = VRSettingsMenu.FindChild(root, "SettingsBack") ?? VRSettingsMenu.FindChild(root, "SettingsBack2");
            if (backT != null) _panelBackRect = backT.GetComponent<RectTransform>();

            if (vsyncLabelT == null || closeBtnT == null) return;

            Transform controlsParent = vsyncLabelT.parent;
            Transform bottomParent = closeBtnT.parent ?? controlsParent;

            var vsyncLabelRt = vsyncLabelT.GetComponent<RectTransform>();
            var fovLabelRt = (fovLabelT ?? invLabelT ?? vsyncLabelT).GetComponent<RectTransform>();
            var closeBtnRt = closeBtnT.GetComponent<RectTransform>();

            float topY = vsyncLabelRt.anchoredPosition.y;
            float botY = fovLabelRt.anchoredPosition.y;
            float btnY = closeBtnRt.anchoredPosition.y;
            float midY = (topY + botY) * 0.5f;

            float backCenterX = (closeBtnRt.anchoredPosition.x + vsyncLabelRt.anchoredPosition.x) * 0.5f;
            float backW = 420f;
            if (VRSettingsMenu.TryGetBackBoundsX(_panelBackRect, controlsParent, vsyncLabelRt, out float leftAnchored, out float rightAnchored))
            {
                backCenterX = (leftAnchored + rightAnchored) * 0.5f;
                backW = Mathf.Max(rightAnchored - leftAnchored, 260f);
            }

            float btnCenterX = backCenterX;
            if (VRSettingsMenu.TryGetBackBoundsX(_panelBackRect, bottomParent, closeBtnRt, out float btnLeft, out float btnRight))
            {
                btnCenterX = (btnLeft + btnRight) * 0.5f;
            }

            var protoHolder = new GameObject("_VRCalProtoHolder");
            protoHolder.transform.SetParent(transform, false);
            protoHolder.SetActive(false);

            GameObject labelProto = Instantiate(vsyncLabelT.gameObject, protoHolder.transform, false);
            GameObject btnProto = Instantiate(closeBtnT.gameObject, protoHolder.transform, false);
            GameObject sliderProto = sensSliderT != null ? Instantiate(sensSliderT.gameObject, protoHolder.transform, false) : null;

            VRSettingsMenu.ClearVanillaWidgets(root);

            float textBoxW = backW * 0.84f;
            _titleText = CreateVanillaText(controlsParent, labelProto, "CalTitle", backCenterX, topY - 4f, textBoxW, 48f, 1.20f, true);
            _bodyText = CreateVanillaText(controlsParent, labelProto, "CalBody", backCenterX, midY + 26f, textBoxW, 130f, 0.90f, false);
            _statusText = CreateVanillaText(controlsParent, labelProto, "CalStatus", backCenterX, botY + 34f, textBoxW, 40f, 0.84f, true);

            if (sliderProto != null)
            {
                var sObj = Instantiate(sliderProto, controlsParent, false);
                sObj.name = "CalProgressSlider";
                var srt = sObj.GetComponent<RectTransform>();
                srt.pivot = new Vector2(0.5f, 0.5f);
                srt.anchoredPosition = new Vector2(backCenterX, botY - 8f);
                srt.sizeDelta = new Vector2(Mathf.Min(backW * 0.62f, 260f), srt.sizeDelta.y);
                _progressSlider = sObj.GetComponent<Slider>();
                if (_progressSlider != null)
                {
                    _progressSlider.onValueChanged = new Slider.SliderEvent();
                    _progressSlider.minValue = 0f;
                    _progressSlider.maxValue = 1f;
                    _progressSlider.value = 0f;
                    _progressSlider.interactable = false;
                    if (_progressSlider.handleRect != null)
                    {
                        _progressSlider.handleRect.gameObject.SetActive(false);
                    }
                    foreach (var g in sObj.GetComponentsInChildren<Graphic>(true))
                    {
                        g.raycastTarget = false;
                    }
                }
            }

            _promptButtonsRoot = CreateContainer("PromptButtons", bottomParent);
            CreateVanillaButton(_promptButtonsRoot.transform, btnProto, "Skip", btnCenterX, btnY, 1.0f, OnSkipClicked);

            _verifyButtonsRoot = CreateContainer("VerifyButtons", bottomParent);
            float btnOffset = Mathf.Min(backW * 0.23f, 108f);
            CreateVanillaButton(_verifyButtonsRoot.transform, btnProto, "Recalibrate", btnCenterX - btnOffset, btnY, 1.28f, OnRecalibrateClicked);
            CreateVanillaButton(_verifyButtonsRoot.transform, btnProto, "Continue", btnCenterX + btnOffset, btnY, 1.15f, OnContinueClicked);

            Destroy(protoHolder);

            Canvas.ForceUpdateCanvases();
            float boxPixelW = _panelBackRect != null && _panelBackRect.rect.width > 50f ? _panelBackRect.rect.width : 480f;
            float scale = 0.78f / boxPixelW;
            _canvasObj.transform.localScale = new Vector3(scale, scale, scale);
            _canvasObj.transform.localRotation = Quaternion.identity;
            _canvasObj.transform.localPosition = new Vector3(0f, -0.02f, 1.05f);
            if (_panelBackRect != null)
            {
                Vector3 targetLocal = new Vector3(0f, -0.02f, 1.05f);
                Vector3 backInPivot = _panelPivot.InverseTransformPoint(_panelBackRect.TransformPoint(_panelBackRect.rect.center));
                _canvasObj.transform.localPosition += (targetLocal - backInPivot);
            }

            VRUIManager.SetLayerRecursive(_canvasObj, CalibrationVoidLayer);
            VRUIManager.RegisterInteractiveCanvas(_canvas);
        }

        private static GameObject CreateContainer(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return go;
        }

        private static TMP_Text CreateVanillaText(Transform parent, GameObject labelProto, string name, float x, float y, float width, float height, float fontScale, bool singleLine)
        {
            var go = Instantiate(labelProto, parent, false);
            go.name = name;
            var rt = go.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(width, height);

            var txt = go.GetComponent<TMP_Text>() ?? go.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                float maxSize = txt.fontSize * fontScale;
                txt.alignment = TextAlignmentOptions.Center;
                txt.enableWordWrapping = !singleLine;
                txt.fontSize = maxSize;
                txt.enableAutoSizing = true;
                txt.fontSizeMin = Mathf.Max(maxSize * 0.45f, 10f);
                txt.fontSizeMax = maxSize;
                txt.raycastTarget = false;
            }
            return txt;
        }

        private static void CreateVanillaButton(Transform parent, GameObject btnProto, string label, float x, float y, float widthScale, Action onClick)
        {
            var btnObj = Instantiate(btnProto, parent, false);
            btnObj.name = label + "_CalBtn";
            var rt = btnObj.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(rt.sizeDelta.x * widthScale, rt.sizeDelta.y);

            var btn = btnObj.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                txt.text = label;
                txt.alignment = TextAlignmentOptions.Center;
                txt.enableWordWrapping = false;
                var trt = txt.rectTransform;
                if (trt != null)
                {
                    trt.anchorMin = Vector2.zero;
                    trt.anchorMax = Vector2.one;
                    trt.offsetMin = Vector2.zero;
                    trt.offsetMax = Vector2.zero;
                }
            }
        }

        private void ApplyPromptUI()
        {
            if (_titleText != null) _titleText.text = "Body Calibration";
            if (_bodyText != null) _bodyText.text = "Stand comfortably and extend both arms straight out to your sides in a T-pose.\n\nPress both controllers to confirm.";
            if (_statusText != null) _statusText.text = "[ L ]  press both  [ R ]";
            if (_progressSlider != null)
            {
                _progressSlider.gameObject.SetActive(true);
                _progressSlider.value = 0f;
            }
            if (_promptButtonsRoot != null) _promptButtonsRoot.SetActive(true);
            if (_verifyButtonsRoot != null) _verifyButtonsRoot.SetActive(false);
        }

        private void ApplyVerifyUI()
        {
            if (_titleText != null) _titleText.text = "Verify Body";
            if (_bodyText != null) _bodyText.text = $"Height: {_measuredHeight:0.00}m   Arms: {_measuredArmScale:0.00}x\n\nLook down and move your arms to make sure Simon's body feels right.";
            if (_statusText != null) _statusText.text = "Recalibrate if needed, or continue.";
            if (_progressSlider != null) _progressSlider.gameObject.SetActive(false);
            if (_promptButtonsRoot != null) _promptButtonsRoot.SetActive(false);
            if (_verifyButtonsRoot != null) _verifyButtonsRoot.SetActive(true);
        }

        private void PlacePanel(bool instant = true)
        {
            if (_panelPivot == null || _cam == null) return;
            Transform camT = _cam.transform;
            float headYaw = VRRig.GetFlatYaw(camT);

            if (instant || !_panelPositioned)
            {
                _panelYaw = headYaw;
                _panelTargetYaw = headYaw;
                _panelPivot.position = camT.position;
                _panelPivot.rotation = Quaternion.Euler(0f, headYaw, 0f);
                _panelPositioned = true;
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (Mathf.Abs(Mathf.DeltaAngle(_panelTargetYaw, headYaw)) > 32f)
            {
                _panelTargetYaw = headYaw;
            }
            _panelYaw = Mathf.LerpAngle(_panelYaw, _panelTargetYaw, 1f - Mathf.Exp(-5.5f * dt));
            _panelPivot.position = Vector3.Lerp(_panelPivot.position, camT.position, 1f - Mathf.Exp(-7.0f * dt));
            _panelPivot.rotation = Quaternion.Euler(0f, _panelYaw, 0f);
        }

        private void SyncVoidVisuals(bool showSimonBody)
        {
            VRRig.Instance?.SetCalibrationVoidVisuals(true, CalibrationVoidLayer, showSimonBody);
        }

        private void OnSkipClicked()
        {
            PlayClickSound();
            StartFadeToMenu();
        }

        private void OnRecalibrateClicked()
        {
            PlayClickSound();
            _holdProgress = 0f;
            _state = CalibrationState.PromptTPose;
            _stateTimer = 0f;
            ApplyPromptUI();
            SyncVoidVisuals(false);
            PlacePanel();
        }

        private void OnContinueClicked()
        {
            PlayOpenSound();
            StartFadeToMenu();
        }

        private void StartFadeToMenu()
        {
            if (_state == CalibrationState.FadeOutVoid || _state == CalibrationState.FadeInMenu || _state == CalibrationState.Done)
                return;
            _state = CalibrationState.FadeOutVoid;
            _fadeAlpha = 0f;
        }

        private void PerformCalibration()
        {
            var avatar = VRRig.Instance?.FullBodyAvatar;
            if (avatar != null)
            {
                avatar.CalibrateFromTPose(out _measuredHeight, out _measuredArmScale);
            }
            else if (VRRig.Instance != null && _cam != null && VRRig.Instance.VROrigin != null)
            {
                _measuredHeight = Mathf.Clamp(_cam.transform.position.y - VRRig.Instance.VROrigin.position.y, 0.95f, 2.20f);
                _measuredArmScale = Plugin.CalibratedArmScale.Value;
                Plugin.CalibratedHeight.Value = (float)Math.Round(_measuredHeight, 3);
                Plugin.Instance?.Config.Save();
                VRInput.SendHapticBoth(0.55f, 0.10f);
            }

            PlayOpenSound();
            _state = CalibrationState.VerifyBody;
            _stateTimer = 0f;
            ApplyVerifyUI();
            SyncVoidVisuals(true);
        }

        private void Update()
        {
            if (_state == CalibrationState.Done) return;

            float dt = Time.unscaledDeltaTime;
            _stateTimer += dt;

            if (_state == CalibrationState.WaitingForPose)
            {
                SyncVoidVisuals(false);
                if ((VRInput.HeadValid && _stateTimer >= 0.15f) || _stateTimer >= 0.6f)
                {
                    PlacePanel();
                    _state = CalibrationState.PromptTPose;
                    _stateTimer = 0f;
                }
                return;
            }

            if (_state == CalibrationState.PromptTPose)
            {
                PlacePanel(!_panelPositioned);
                SyncVoidVisuals(false);

                bool leftPressed = VRInput.Left.IsValid && (VRInput.Left.TriggerHeld || VRInput.Left.GripHeld || VRInput.Left.PrimaryButton);
                bool rightPressed = VRInput.Right.IsValid && (VRInput.Right.TriggerHeld || VRInput.Right.GripHeld || VRInput.Right.PrimaryButton);

                if (leftPressed && rightPressed && _stateTimer > 0.25f)
                {
                    _holdProgress = Mathf.MoveTowards(_holdProgress, 1f, dt / 0.35f);
                    VRInput.SendHapticBoth(0.12f + _holdProgress * 0.25f, 0.03f);
                    if (_statusText != null) _statusText.text = "[ L OK ]  holding...  [ R OK ]";
                    if (_progressSlider != null) _progressSlider.value = _holdProgress;

                    if (_holdProgress >= 1f)
                    {
                        PerformCalibration();
                    }
                }
                else
                {
                    _holdProgress = Mathf.MoveTowards(_holdProgress, 0f, dt * 3f);
                    if (_progressSlider != null) _progressSlider.value = _holdProgress;
                    if (_statusText != null)
                    {
                        string lTag = leftPressed ? "[ L OK ]" : "[ L ]";
                        string rTag = rightPressed ? "[ R OK ]" : "[ R ]";
                        _statusText.text = $"{lTag}  press both  {rTag}";
                    }
                }
            }
            else if (_state == CalibrationState.VerifyBody)
            {
                PlacePanel(false);
                SyncVoidVisuals(true);
            }
            else if (_state == CalibrationState.FadeOutVoid)
            {
                _fadeAlpha = Mathf.MoveTowards(_fadeAlpha, 1f, dt / 0.40f);
                VRFadeOverlay.Instance?.SetCalibrationFadeAlpha(_fadeAlpha);
                if (_fadeAlpha >= 0.999f)
                {
                    _completedThisSession = true;
                    RestoreCameraAndScene();
                    VRUIManager.SnapMenuAnchorToHead(_cam);
                    _state = CalibrationState.FadeInMenu;
                }
            }
            else if (_state == CalibrationState.FadeInMenu)
            {
                _fadeAlpha = Mathf.MoveTowards(_fadeAlpha, 0f, dt / 0.65f);
                VRFadeOverlay.Instance?.SetCalibrationFadeAlpha(_fadeAlpha);
                if (_fadeAlpha <= 0.001f)
                {
                    VRFadeOverlay.Instance?.SetCalibrationFadeAlpha(0f);
                    _state = CalibrationState.Done;
                    Destroy(gameObject);
                }
            }
        }

        private void PlayClickSound()
        {
            if (_menuCtrl != null && _menuCtrl.ClickSound != null) _menuCtrl.ClickSound.Play();
        }

        private void PlayOpenSound()
        {
            if (_menuCtrl != null && _menuCtrl.SettingsSound != null) _menuCtrl.SettingsSound.Play();
        }

        private void OnDestroy()
        {
            if (_state != CalibrationState.Done)
            {
                RestoreCameraAndScene();
            }
            VRFadeOverlay.Instance?.SetCalibrationFadeAlpha(0f);
            if (Instance == this) Instance = null;
        }
    }
}
