using System;
using System.Collections.Generic;
using System.IO;
using IronLungVR.Interactions;
using IronLungVR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class VRSettingsMenu : MonoBehaviour
    {
        public static VRSettingsMenu Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance._isOpen;
        public static bool IsControlsOpen => Instance != null && Instance._controlsOpen;
        public static GameObject VanillaSettingsTemplate => _cachedSettingsCanvasPrefab;

        private static readonly float[] SnapAngles = { 15f, 22.5f, 30f, 45f, 60f };
        private static readonly RaycastHit[] _wallRayBuf = new RaycastHit[16];
        private static readonly string[] VanillaWidgetNames =
        {
            "VsyncLabel", "VsyncButton", "FullscreenLabel", "FullscreenButton",
            "ResolutionLabel", "ResolutionButtonDown", "ResolutionButtonUp", "ResolutionNumbers",
            "SensitivityLabel", "SensitivitySlider", "SensitivityNumber",
            "VolumeLabel", "VolumeSlider", "VolumeNumber",
            "InvertLabel", "InvertButton",
            "FovLabel", "FovSlider", "FovNumber",
            "CloseSettingsButton", "ApplySettingsButton"
        };

        internal static Transform FindChild(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }

        internal static void ClearVanillaWidgets(Transform root)
        {
            for (int i = 0; i < VanillaWidgetNames.Length; i++)
            {
                var tr = FindChild(root, VanillaWidgetNames[i]);
                if (tr != null) Destroy(tr.gameObject);
            }
        }

        internal static bool TryGetBackBoundsX(RectTransform backRect, Transform parent, RectTransform refChild, out float leftX, out float rightX)
        {
            leftX = 0f;
            rightX = 0f;
            if (backRect == null || refChild == null || !(parent is RectTransform pRt)) return false;

            Vector3[] corners = new Vector3[4];
            backRect.GetWorldCorners(corners);
            Vector3 localBL = pRt.InverseTransformPoint(corners[0]);
            Vector3 localBR = pRt.InverseTransformPoint(corners[3]);
            float anchorDeltaX = refChild.localPosition.x - refChild.anchoredPosition.x;
            leftX = localBL.x - anchorDeltaX;
            rightX = localBR.x - anchorDeltaX;
            return true;
        }

        private static GameObject _cachedTemplateRoot;
        private static GameObject _cachedSettingsCanvasPrefab;
        private static AudioClip _cachedClickClip;
        private static AudioClip _cachedOpenClip;

        private bool _isMenuScene;
        private bool _isOpen;
        private bool _controlsOpen;
        private int _activePage;
        private Camera _cam;
        private MenuControllerScript _menuController;
        private PersistScript _persist;
        private List<Resolution> _resolutions = new List<Resolution>();
        private int _resIndex;

        private GameObject _panelCanvasObj;
        private Canvas _panelCanvas;
        private CanvasGroup _panelGroup;
        private RectTransform _panelBackRect;
        private GameObject _page0Root;
        private GameObject _page1Root;

        private GameObject _controlsCanvasObj;
        private Canvas _controlsCanvas;
        private CanvasGroup _controlsGroup;

        private TMP_Text _turnModeBtnText;
        private TMP_Text _turnParamLabel;
        private TMP_Text _turnParamValue;
        private TMP_Text _moveDirBtnText;
        private TMP_Text _gripModeBtnText;
        private TMP_Text _avatarBtnText;
        private TMP_Text _wallFadeBtnText;
        private TMP_Text _recCamBtnText;
        private Slider _hapticSlider;
        private TMP_Text _hapticValueText;

        private TMP_Text _seatedBtnText;
        private TMP_Text _heightValueText;
        private Slider _shakeSlider;
        private TMP_Text _shakeValueText;
        private TMP_Text _calibrateBtnText;
        private Slider _volumeSlider;
        private TMP_Text _volumeValueText;
        private TMP_Text _fullscreenBtnText;
        private TMP_Text _resolutionValueText;
        private TMP_Text _pageSwitchBtnText;

        private bool _isCalibrating;
        private float _calibrateTimer;
        private float _calibrateDoneDisplayUntil;

        private bool _suppressCallbacks;
        private float _lastHapticPreviewTime;
        private AudioSource _audioSource;

        public static void Setup(Camera cam, string sceneName, Canvas vanillaMainCanvas, Canvas vanillaSettingsCanvas)
        {
            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }

            var go = new GameObject("IronLungVR_SettingsMenu");
            Instance = go.AddComponent<VRSettingsMenu>();
            Instance.Initialize(cam, sceneName, vanillaMainCanvas, vanillaSettingsCanvas);
        }

        private void Initialize(Camera cam, string sceneName, Canvas vanillaMainCanvas, Canvas vanillaSettingsCanvas)
        {
            _cam = cam;
            _isMenuScene = sceneName.Equals("Menu", StringComparison.OrdinalIgnoreCase);
            _persist = GameObject.Find("PERSIST")?.GetComponent<PersistScript>() ?? FindObjectOfType<PersistScript>();
            LoadResolutions();

            if (_isMenuScene)
            {
                _menuController = FindObjectOfType<MenuControllerScript>();
                CacheVanillaTemplate(vanillaSettingsCanvas, _menuController);
                if (vanillaMainCanvas != null)
                {
                    AddMenuButtons(vanillaMainCanvas);
                }
            }

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 0f;
            _audioSource.playOnAwake = false;
            _audioSource.volume = 0.7f;

            if (_cachedSettingsCanvasPrefab != null)
            {
                BuildSettingsPanel(vanillaSettingsCanvas);
                if (_isMenuScene)
                {
                    BuildControlsPanel(vanillaSettingsCanvas);
                }
            }
            else
            {
                Plugin.Log.LogWarning("SettingsCanvas template not cached.");
            }

            SetPage(0, false);
            RefreshAllDisplays();
            SetOpen(false, false);
            SetControlsOpen(false, false);
        }

        private void LoadResolutions()
        {
            _resolutions.Clear();
            int lastW = 0, lastH = 0;
            foreach (var r in Screen.resolutions)
            {
                if (r.width > lastW || r.height > lastH)
                {
                    lastW = r.width;
                    lastH = r.height;
                    _resolutions.Add(r);
                }
            }
            if (_resolutions.Count == 0)
            {
                _resolutions.Add(new Resolution { width = Screen.width, height = Screen.height });
            }
            _resIndex = _resolutions.Count - 1;
            if (_persist != null)
            {
                for (int i = 0; i < _resolutions.Count; i++)
                {
                    if (_resolutions[i].width == _persist.resx && _resolutions[i].height == _persist.resy)
                    {
                        _resIndex = i;
                        break;
                    }
                }
            }
        }

        private static void CacheVanillaTemplate(Canvas vanillaSettingsCanvas, MenuControllerScript menuCtrl)
        {
            if (menuCtrl != null)
            {
                if (menuCtrl.ClickSound != null && menuCtrl.ClickSound.clip != null)
                    _cachedClickClip = menuCtrl.ClickSound.clip;
                if (menuCtrl.SettingsSound != null && menuCtrl.SettingsSound.clip != null)
                    _cachedOpenClip = menuCtrl.SettingsSound.clip;
            }

            if (_cachedSettingsCanvasPrefab != null || vanillaSettingsCanvas == null) return;

            _cachedTemplateRoot = new GameObject("IronLungVR_VanillaSettingsTemplate");
            DontDestroyOnLoad(_cachedTemplateRoot);
            _cachedTemplateRoot.SetActive(false);

            _cachedSettingsCanvasPrefab = Instantiate(vanillaSettingsCanvas.gameObject, _cachedTemplateRoot.transform, false);
            _cachedSettingsCanvasPrefab.name = "VanillaSettingsTemplateCanvas";
            _cachedSettingsCanvasPrefab.SetActive(false);

            if (_cachedClickClip != null)
            {
                var a = _cachedTemplateRoot.AddComponent<AudioSource>();
                a.clip = _cachedClickClip;
                a.playOnAwake = false;
            }
            if (_cachedOpenClip != null)
            {
                var a = _cachedTemplateRoot.AddComponent<AudioSource>();
                a.clip = _cachedOpenClip;
                a.playOnAwake = false;
            }
        }

        private void AddMenuButtons(Canvas baseCanvas)
        {
            if (baseCanvas == null) return;

            Button settingsBtn = null;
            Button quitBtn = null;
            Button loadBtn = null;
            Button startBtn = null;

            foreach (var b in baseCanvas.GetComponentsInChildren<Button>(true))
            {
                if (b == null) continue;
                string n = b.name.Trim();
                if (n.Equals("VRSettings", StringComparison.OrdinalIgnoreCase)) return;
                if (n.Equals("Settings", StringComparison.OrdinalIgnoreCase)) settingsBtn = b;
                else if (n.Equals("Quit", StringComparison.OrdinalIgnoreCase)) quitBtn = b;
                else if (n.Equals("Load", StringComparison.OrdinalIgnoreCase)) loadBtn = b;
                else if (n.Equals("Start", StringComparison.OrdinalIgnoreCase)) startBtn = b;
            }

            if (settingsBtn == null)
            {
                foreach (var b in baseCanvas.GetComponentsInChildren<Button>(true))
                {
                    var t = b.GetComponentInChildren<TMP_Text>(true);
                    if (t == null) continue;
                    string txt = t.text.Trim();
                    if (txt.Equals("Settings", StringComparison.OrdinalIgnoreCase)) settingsBtn = b;
                    else if (txt.Equals("Quit", StringComparison.OrdinalIgnoreCase)) quitBtn = b;
                }
            }

            if (settingsBtn == null)
            {
                Plugin.Log.LogWarning("Settings button not found in main menu.");
                return;
            }

            Transform parent = settingsBtn.transform.parent;
            var vrBtnObj = Instantiate(settingsBtn.gameObject, parent, false);
            vrBtnObj.name = "VRSettings";

            var vrBtn = vrBtnObj.GetComponent<Button>();
            vrBtn.onClick = new Button.ButtonClickedEvent();
            vrBtn.onClick.AddListener(() =>
            {
                if (_menuController != null && _menuController.SettingsCanvas != null && _menuController.SettingsCanvas.alpha > 0.1f)
                {
                    _menuController.CancelSettings();
                }
                SetControlsOpen(false, false);
                SetOpen(true);
            });

            var ctrlBtnObj = Instantiate(settingsBtn.gameObject, parent, false);
            ctrlBtnObj.name = "VRControls";

            var ctrlBtn = ctrlBtnObj.GetComponent<Button>();
            ctrlBtn.onClick = new Button.ButtonClickedEvent();
            ctrlBtn.onClick.AddListener(() =>
            {
                if (_menuController != null && _menuController.SettingsCanvas != null && _menuController.SettingsCanvas.alpha > 0.1f)
                {
                    _menuController.CancelSettings();
                }
                SetOpen(false, false);
                SetControlsOpen(true);
            });

            var settingsRt = settingsBtn.GetComponent<RectTransform>();
            var vrRt = vrBtnObj.GetComponent<RectTransform>();
            var ctrlRt = ctrlBtnObj.GetComponent<RectTransform>();
            var quitRt = quitBtn != null ? quitBtn.GetComponent<RectTransform>() : null;
            var loadRt = loadBtn != null ? loadBtn.GetComponent<RectTransform>() : null;
            var startRt = startBtn != null ? startBtn.GetComponent<RectTransform>() : null;

            float xEdgeComp = 0f;
            if (vrRt != null && settingsRt != null)
            {
                float origW = settingsRt.sizeDelta.x;
                float newW = Mathf.Max(origW, 260f);
                float extraW = newW - origW;
                vrRt.sizeDelta = new Vector2(newW, settingsRt.sizeDelta.y);
                if (ctrlRt != null) ctrlRt.sizeDelta = new Vector2(newW, settingsRt.sizeDelta.y);
                xEdgeComp = extraW * vrRt.pivot.x;
            }

            void StyleInjectedLabel(GameObject btnObj, string text)
            {
                var t = btnObj.GetComponentInChildren<TMP_Text>(true);
                if (t == null) return;
                t.text = text;
                t.enableWordWrapping = false;
                var txtRt = t.rectTransform;
                if (txtRt != null && Mathf.Approximately(txtRt.anchorMin.x, txtRt.anchorMax.x))
                {
                    float origTxtW = txtRt.sizeDelta.x;
                    float newTxtW = Mathf.Max(origTxtW, 260f);
                    float extraTxtW = newTxtW - origTxtW;
                    txtRt.sizeDelta = new Vector2(newTxtW, txtRt.sizeDelta.y);
                    txtRt.anchoredPosition += new Vector2(extraTxtW * txtRt.pivot.x, 0f);
                }
            }

            StyleInjectedLabel(vrBtnObj, "VR Settings");
            StyleInjectedLabel(ctrlBtnObj, "VR Controls");

            var layoutGroup = parent.GetComponent<LayoutGroup>();
            if (layoutGroup != null && layoutGroup.enabled)
            {
                vrBtnObj.transform.SetSiblingIndex(settingsBtn.transform.GetSiblingIndex() + 1);
                ctrlBtnObj.transform.SetSiblingIndex(settingsBtn.transform.GetSiblingIndex() + 2);
                LayoutRebuilder.ForceRebuildLayoutImmediate(parent as RectTransform);
            }
            else if (settingsRt != null && vrRt != null)
            {
                float stepY = -48f;
                if (quitRt != null && Mathf.Abs(quitRt.anchoredPosition.y - settingsRt.anchoredPosition.y) > 5f)
                {
                    stepY = quitRt.anchoredPosition.y - settingsRt.anchoredPosition.y;
                }
                else if (loadRt != null && Mathf.Abs(settingsRt.anchoredPosition.y - loadRt.anchoredPosition.y) > 5f)
                {
                    stepY = settingsRt.anchoredPosition.y - loadRt.anchoredPosition.y;
                }
                else if (startRt != null && loadRt != null && Mathf.Abs(loadRt.anchoredPosition.y - startRt.anchoredPosition.y) > 5f)
                {
                    stepY = loadRt.anchoredPosition.y - startRt.anchoredPosition.y;
                }

                vrRt.anchoredPosition = settingsRt.anchoredPosition + new Vector2(xEdgeComp, stepY);
                if (ctrlRt != null)
                {
                    ctrlRt.anchoredPosition = settingsRt.anchoredPosition + new Vector2(xEdgeComp, stepY * 2f);
                }
                if (quitRt != null)
                {
                    quitRt.anchoredPosition = settingsRt.anchoredPosition + new Vector2(0f, stepY * 3f);
                }
            }

            VRUIManager.InvalidateSelectableCache(baseCanvas);
        }

        private void BuildSettingsPanel(Canvas vanillaSettingsCanvasInScene)
        {
            Transform panelParent = (_isMenuScene && VRUIManager.Instance != null && VRUIManager.Instance.MenuAnchor != null)
                ? VRUIManager.Instance.MenuAnchor
                : transform;
            _panelCanvasObj = Instantiate(_cachedSettingsCanvasPrefab, panelParent, false);
            _panelCanvasObj.name = "VRSettings_PanelCanvas";
            _panelCanvasObj.SetActive(true);

            _panelCanvas = _panelCanvasObj.GetComponent<Canvas>();
            _panelCanvas.renderMode = RenderMode.WorldSpace;
            _panelCanvas.overrideSorting = true;
            _panelCanvas.sortingOrder = 100;
            if (_cam != null) _panelCanvas.worldCamera = _cam;

            var scaler = _panelCanvasObj.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            _panelGroup = _panelCanvasObj.GetComponent<CanvasGroup>();
            if (_panelGroup == null) _panelGroup = _panelCanvasObj.AddComponent<CanvasGroup>();

            if (_isMenuScene && vanillaSettingsCanvasInScene != null)
            {
                Vector3 fwd = vanillaSettingsCanvasInScene.transform.forward;
                _panelCanvasObj.transform.position = vanillaSettingsCanvasInScene.transform.position - fwd * 0.005f;
                _panelCanvasObj.transform.rotation = vanillaSettingsCanvasInScene.transform.rotation;
                _panelCanvasObj.transform.localScale = vanillaSettingsCanvasInScene.transform.localScale;
            }

            Transform root = _panelCanvasObj.transform;
            Transform vsyncLabelT = FindChild(root, "VsyncLabel");
            Transform vsyncBtnT = FindChild(root, "VsyncButton");
            Transform resDownT = FindChild(root, "ResolutionButtonDown");
            Transform resUpT = FindChild(root, "ResolutionButtonUp");
            Transform resNumT = FindChild(root, "ResolutionNumbers");
            Transform sensSliderT = FindChild(root, "SensitivitySlider");
            Transform sensNumT = FindChild(root, "SensitivityNumber");
            Transform volNumT = FindChild(root, "VolumeNumber");
            Transform invLabelT = FindChild(root, "InvertLabel");
            Transform fovLabelT = FindChild(root, "FovLabel");
            Transform fovNumT = FindChild(root, "FovNumber");
            Transform closeBtnT = FindChild(root, "CloseSettingsButton");
            Transform applyBtnT = FindChild(root, "ApplySettingsButton");

            Transform backT = FindChild(root, "SettingsBack") ?? FindChild(root, "SettingsBack2");
            if (backT != null) _panelBackRect = backT.GetComponent<RectTransform>();

            if (vsyncLabelT == null || vsyncBtnT == null || sensSliderT == null || closeBtnT == null)
            {
                Plugin.Log.LogWarning("Missing SettingsCanvas child objects.");
                return;
            }

            Transform controlsParent = vsyncLabelT.parent;
            var vsyncLabelRt = vsyncLabelT.GetComponent<RectTransform>();
            var vsyncBtnRt = vsyncBtnT.GetComponent<RectTransform>();
            var fovLabelRt = (fovLabelT ?? invLabelT ?? vsyncLabelT).GetComponent<RectTransform>();
            var resDownRt = resDownT != null ? resDownT.GetComponent<RectTransform>() : null;
            var resUpRt = resUpT != null ? resUpT.GetComponent<RectTransform>() : null;
            var resNumRt = resNumT != null ? resNumT.GetComponent<RectTransform>() : null;
            var sensSliderRt = sensSliderT.GetComponent<RectTransform>();
            var sensNumRt = (sensNumT ?? volNumT ?? fovNumT)?.GetComponent<RectTransform>();
            var closeBtnRt = closeBtnT.GetComponent<RectTransform>();
            var applyBtnRt = (applyBtnT ?? closeBtnT).GetComponent<RectTransform>();

            float labelX = vsyncLabelRt.anchoredPosition.x;
            float toggleX = vsyncBtnRt.anchoredPosition.x;
            float arrowDownX = resDownRt != null ? resDownRt.anchoredPosition.x : toggleX - 35f;
            float arrowUpX = resUpRt != null ? resUpRt.anchoredPosition.x : toggleX + 35f;
            float stepperValX = resNumRt != null ? resNumRt.anchoredPosition.x : (sensNumRt != null ? sensNumRt.anchoredPosition.x : toggleX + 120f);
            float sliderX = sensSliderRt.anchoredPosition.x;
            float sliderValX = sensNumRt != null ? sensNumRt.anchoredPosition.x : sliderX + 130f;

            float vanillaTopY = vsyncLabelRt.anchoredPosition.y;
            float vanillaBotY = fovLabelRt.anchoredPosition.y;
            float vanillaStep = (vanillaTopY - vanillaBotY) / 6f;
            float bottomBtnY = closeBtnRt.anchoredPosition.y;
            float leftBtnX = closeBtnRt.anchoredPosition.x;
            float rightBtnX = applyBtnRt.anchoredPosition.x;

            float startY = vanillaTopY + vanillaStep * 0.14f;
            float endY = vanillaBotY - vanillaStep * 0.24f;
            float rowPitch = (startY - endY) / 7f;
            Transform bottomParent = closeBtnT.parent ?? controlsParent;

            var protoHolder = new GameObject("_VRProtoHolder");
            protoHolder.transform.SetParent(transform, false);
            protoHolder.SetActive(false);

            GameObject labelProto = Instantiate(vsyncLabelT.gameObject, protoHolder.transform, false);
            GameObject toggleProto = Instantiate(vsyncBtnT.gameObject, protoHolder.transform, false);
            GameObject arrowDownProto = resDownT != null ? Instantiate(resDownT.gameObject, protoHolder.transform, false) : null;
            GameObject arrowUpProto = resUpT != null ? Instantiate(resUpT.gameObject, protoHolder.transform, false) : null;
            GameObject stepperNumProto = resNumT != null ? Instantiate(resNumT.gameObject, protoHolder.transform, false) : Instantiate((sensNumT ?? vsyncLabelT).gameObject, protoHolder.transform, false);
            GameObject sliderProto = Instantiate(sensSliderT.gameObject, protoHolder.transform, false);
            GameObject sliderNumProto = Instantiate((sensNumT ?? vsyncLabelT).gameObject, protoHolder.transform, false);
            GameObject bottomBtnProto = Instantiate(closeBtnT.gameObject, protoHolder.transform, false);

            ClearVanillaWidgets(root);

            _page0Root = CreatePageContainer("VRPage", controlsParent);
            _page1Root = CreatePageContainer("GameBodyPage", controlsParent);

            int row = 0;

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Turn Mode", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.SnapTurn.Value = !Plugin.SnapTurn.Value;
                SaveAndRefresh();
            }, out _, out _turnModeBtnText);

            CreateVanillaStepperRow(_page0Root.transform, labelProto, arrowDownProto, arrowUpProto, toggleProto, stepperNumProto,
                "Snap Angle", labelX, arrowDownX, arrowUpX, stepperValX, startY - rowPitch * row++,
                () => StepTurnParam(-1),
                () => StepTurnParam(+1),
                out _turnParamLabel, out _turnParamValue);

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Move Dir", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.HandOrientedMovement.Value = !Plugin.HandOrientedMovement.Value;
                SaveAndRefresh();
            }, out _, out _moveDirBtnText);

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Grip", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.ToggleGrip.Value = !Plugin.ToggleGrip.Value;
                SaveAndRefresh();
            }, out _, out _gripModeBtnText);

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Avatar", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.UseSimonAvatar.Value = !Plugin.UseSimonAvatar.Value;
                VRRig.Instance?.RefreshAvatarMode();
                SaveAndRefresh();
            }, out _, out _avatarBtnText);

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Wall Fade", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.HeadClipProtection.Value = !Plugin.HeadClipProtection.Value;
                if (!Plugin.HeadClipProtection.Value) VRFadeOverlay.Instance?.SetHeadClipAlpha(0f);
                SaveAndRefresh();
            }, out _, out _wallFadeBtnText);

            CreateVanillaToggleRow(_page0Root.transform, labelProto, toggleProto, "Rec Cam", labelX, toggleX, startY - rowPitch * row++, () =>
            {
                Plugin.RecordingCamera.Value = !Plugin.RecordingCamera.Value;
                VRRecordingCamera.SetEnabled(Plugin.RecordingCamera.Value);
                SaveAndRefresh();
            }, out _, out _recCamBtnText);

            CreateVanillaSliderRow(_page0Root.transform, labelProto, sliderProto, sliderNumProto,
                "Haptics", labelX, sliderX, sliderValX, startY - rowPitch * row++, 0f, 2f, v =>
                {
                    if (_suppressCallbacks) return;
                    Plugin.HapticIntensity.Value = (float)Math.Round(v, 2);
                    Plugin.Instance?.Config.Save();
                    if (_hapticValueText != null) _hapticValueText.text = Plugin.HapticIntensity.Value.ToString("0.00");
                    if (Time.unscaledTime - _lastHapticPreviewTime > 0.14f)
                    {
                        VRInput.SendHapticBoth(0.35f, 0.04f);
                        _lastHapticPreviewTime = Time.unscaledTime;
                    }
                }, out _hapticSlider, out _hapticValueText);

            int p2 = 0;

            CreateVanillaToggleRow(_page1Root.transform, labelProto, toggleProto, "Seated", labelX, toggleX, startY - rowPitch * p2++, () =>
            {
                Plugin.SeatedMode.Value = !Plugin.SeatedMode.Value;
                VRRig.Instance?.Recenter();
                SaveAndRefresh();
            }, out _, out _seatedBtnText);

            CreateVanillaStepperRow(_page1Root.transform, labelProto, arrowDownProto, arrowUpProto, toggleProto, stepperNumProto,
                "Height", labelX, arrowDownX, arrowUpX, stepperValX, startY - rowPitch * p2++,
                () =>
                {
                    Plugin.HeightOffset.Value = Mathf.Clamp((float)Math.Round(Plugin.HeightOffset.Value - 0.05f, 2), -0.60f, 0.60f);
                    SaveAndRefresh();
                },
                () =>
                {
                    Plugin.HeightOffset.Value = Mathf.Clamp((float)Math.Round(Plugin.HeightOffset.Value + 0.05f, 2), -0.60f, 0.60f);
                    SaveAndRefresh();
                },
                out _, out _heightValueText);

            CreateVanillaSliderRow(_page1Root.transform, labelProto, sliderProto, sliderNumProto,
                "Shake", labelX, sliderX, sliderValX, startY - rowPitch * p2++, 0f, 1f, v =>
                {
                    if (_suppressCallbacks) return;
                    Plugin.ShakeIntensity.Value = (float)Math.Round(v, 2);
                    Plugin.Instance?.Config.Save();
                    if (_shakeValueText != null) _shakeValueText.text = Plugin.ShakeIntensity.Value.ToString("0.00");
                }, out _shakeSlider, out _shakeValueText);

            CreateVanillaToggleRow(_page1Root.transform, labelProto, toggleProto, "Body Cal", labelX, toggleX, startY - rowPitch * p2++, () =>
            {
                StartBodyCalibration();
            }, out _, out _calibrateBtnText);

            CreateVanillaSliderRow(_page1Root.transform, labelProto, sliderProto, sliderNumProto,
                "Volume", labelX, sliderX, sliderValX, startY - rowPitch * p2++, 0f, 1f, v =>
                {
                    if (_suppressCallbacks) return;
                    if (_persist != null)
                    {
                        _persist.vol = v;
                        if (_persist.Mixer != null)
                            _persist.Mixer.SetFloat("MasterVolume", _persist.TranslateVolume(v));
                        SaveVanillaGameSettings();
                    }
                    if (_volumeValueText != null) _volumeValueText.text = v.ToString("0.00");
                }, out _volumeSlider, out _volumeValueText);

            CreateVanillaToggleRow(_page1Root.transform, labelProto, toggleProto, "Fullscreen", labelX, toggleX, startY - rowPitch * p2++, () =>
            {
                if (_persist != null)
                {
                    _persist.fullscreen = _persist.fullscreen == 0 ? 2 : 0;
                    _persist.ApplySettings();
                    SaveVanillaGameSettings();
                }
                RefreshAllDisplays();
                PlayClickSound();
            }, out _, out _fullscreenBtnText);

            CreateVanillaStepperRow(_page1Root.transform, labelProto, arrowDownProto, arrowUpProto, toggleProto, stepperNumProto,
                "Resolution", labelX, arrowDownX, arrowUpX, stepperValX, startY - rowPitch * p2++,
                () => StepResolution(-1),
                () => StepResolution(+1),
                out _, out _resolutionValueText);

            if (_isMenuScene)
            {
                CreateVanillaToggleRow(_page1Root.transform, labelProto, toggleProto, "Defaults", labelX, toggleX, startY - rowPitch * p2++, ResetDefaults, out _, out var defTxt);
                if (defTxt != null) defTxt.text = "reset";
            }
            else
            {
                CreateVanillaToggleRow(_page1Root.transform, labelProto, toggleProto, "Sub Props", labelX, toggleX, startY - rowPitch * p2++, ResetAllSubmarineProps, out _, out var propTxt);
                if (propTxt != null) propTxt.text = "reset";
            }

            float centerX = (leftBtnX + rightBtnX) * 0.5f;
            float btnGap = Mathf.Max(Mathf.Abs(rightBtnX - leftBtnX), 90f);
            float bY = bottomBtnY - vanillaStep * 0.10f;

            if (_isMenuScene)
            {
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Game/Body", centerX - btnGap * 0.95f, bY, 1.15f, () => SetPage(_activePage == 0 ? 1 : 0), out _pageSwitchBtnText);
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Recenter", centerX, bY, 1.00f, () =>
                {
                    VRRig.Instance?.Recenter();
                    PlayClickSound();
                }, out _);
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Close", centerX + btnGap * 0.95f, bY, 0.92f, () => SetOpen(false), out _);
            }
            else
            {
                float backLeftX = labelX - 24f;
                float backRightX = Mathf.Max(sliderValX + 40f, rightBtnX + 40f);
                if (TryGetBackBoundsX(_panelBackRect, bottomParent, closeBtnRt, out float blx, out float brx))
                {
                    backLeftX = blx;
                    backRightX = brx;
                }

                float boxW = Mathf.Max(backRightX - backLeftX, 260f);
                float margin = boxW * 0.05f;
                float innerLeft = backLeftX + margin;
                float innerRight = backRightX - margin;
                float innerW = Mathf.Max(innerRight - innerLeft, 200f);

                float baseBtnW = Mathf.Max(closeBtnRt.rect.width, closeBtnRt.sizeDelta.x, 70f);
                float[] wScales = { 0.84f, 1.04f, 0.90f, 0.76f };
                float sumW = 0f;
                for (int i = 0; i < wScales.Length; i++) sumW += baseBtnW * wScales[i];
                float fit = Mathf.Min(1f, (innerW - 36f) / Mathf.Max(sumW, 1f));
                for (int i = 0; i < wScales.Length; i++) wScales[i] *= fit;

                float totalButtonsW = 0f;
                for (int i = 0; i < wScales.Length; i++) totalButtonsW += baseBtnW * wScales[i];
                float gap = Mathf.Max((innerW - totalButtonsW) / 3f, 6f);
                float px = closeBtnRt.pivot.x;

                float cursor = innerLeft;
                float[] btnX = new float[4];
                for (int i = 0; i < 4; i++)
                {
                    float bw = baseBtnW * wScales[i];
                    btnX[i] = cursor + bw * px;
                    cursor += bw + gap;
                }

                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Resume", btnX[0], bY, wScales[0], () => SetOpen(false), out _);
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Game/Body", btnX[1], bY, wScales[1], () => SetPage(_activePage == 0 ? 1 : 0), out _pageSwitchBtnText);
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Recenter", btnX[2], bY, wScales[2], () =>
                {
                    VRRig.Instance?.Recenter();
                    PositionInFrontOfPlayer();
                    PlayClickSound();
                }, out _);
                CreateVanillaBottomButton(bottomParent, bottomBtnProto, "Menu", btnX[3], bY, wScales[3], () =>
                {
                    PlayOpenSound();
                    SetOpen(false, false);
                    SceneManager.LoadScene("Menu");
                }, out _);
            }

            Destroy(protoHolder);

            VRUIManager.RegisterInteractiveCanvas(_panelCanvas);
        }

        private void BuildControlsPanel(Canvas vanillaSettingsCanvasInScene)
        {
            Transform panelParent = (VRUIManager.Instance != null && VRUIManager.Instance.MenuAnchor != null)
                ? VRUIManager.Instance.MenuAnchor
                : transform;
            _controlsCanvasObj = Instantiate(_cachedSettingsCanvasPrefab, panelParent, false);
            _controlsCanvasObj.name = "VRControls_PanelCanvas";
            _controlsCanvasObj.SetActive(true);

            _controlsCanvas = _controlsCanvasObj.GetComponent<Canvas>();
            _controlsCanvas.renderMode = RenderMode.WorldSpace;
            _controlsCanvas.overrideSorting = true;
            _controlsCanvas.sortingOrder = 100;
            if (_cam != null) _controlsCanvas.worldCamera = _cam;

            var scaler = _controlsCanvasObj.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            _controlsGroup = _controlsCanvasObj.GetComponent<CanvasGroup>();
            if (_controlsGroup == null) _controlsGroup = _controlsCanvasObj.AddComponent<CanvasGroup>();

            if (vanillaSettingsCanvasInScene != null)
            {
                Vector3 fwd = vanillaSettingsCanvasInScene.transform.forward;
                _controlsCanvasObj.transform.position = vanillaSettingsCanvasInScene.transform.position - fwd * 0.005f;
                _controlsCanvasObj.transform.rotation = vanillaSettingsCanvasInScene.transform.rotation;
                _controlsCanvasObj.transform.localScale = vanillaSettingsCanvasInScene.transform.localScale;
            }

            Transform root = _controlsCanvasObj.transform;
            Transform vsyncLabelT = FindChild(root, "VsyncLabel");
            Transform invLabelT = FindChild(root, "InvertLabel");
            Transform fovLabelT = FindChild(root, "FovLabel");
            Transform closeBtnT = FindChild(root, "CloseSettingsButton");
            Transform backT = FindChild(root, "SettingsBack") ?? FindChild(root, "SettingsBack2");

            if (vsyncLabelT == null || closeBtnT == null) return;

            Transform controlsParent = vsyncLabelT.parent;
            Transform bottomParent = closeBtnT.parent ?? controlsParent;

            var vsyncLabelRt = vsyncLabelT.GetComponent<RectTransform>();
            var fovLabelRt = (fovLabelT ?? invLabelT ?? vsyncLabelT).GetComponent<RectTransform>();
            var closeBtnRt = closeBtnT.GetComponent<RectTransform>();
            var backRect = backT != null ? backT.GetComponent<RectTransform>() : null;

            float labelX = vsyncLabelRt.anchoredPosition.x;
            float vanillaTopY = vsyncLabelRt.anchoredPosition.y;
            float vanillaBotY = fovLabelRt.anchoredPosition.y;
            float vanillaStep = (vanillaTopY - vanillaBotY) / 6f;
            float bottomBtnY = closeBtnRt.anchoredPosition.y - vanillaStep * 0.10f;

            float rightEdgeX = labelX + 360f;
            float backCenterBtnX = closeBtnRt.anchoredPosition.x;
            if (TryGetBackBoundsX(backRect, controlsParent, vsyncLabelRt, out float backLeft, out float backRight))
            {
                float pad = Mathf.Max((backRight - backLeft) * 0.06f, 20f);
                rightEdgeX = backRight - pad;
            }
            if (TryGetBackBoundsX(backRect, bottomParent, closeBtnRt, out float btnLeft, out float btnRight))
            {
                backCenterBtnX = (btnLeft + btnRight) * 0.5f;
            }

            var protoHolder = new GameObject("_VRCtrlProtoHolder");
            protoHolder.transform.SetParent(transform, false);
            protoHolder.SetActive(false);

            GameObject labelProto = Instantiate(vsyncLabelT.gameObject, protoHolder.transform, false);
            GameObject bottomBtnProto = Instantiate(closeBtnT.gameObject, protoHolder.transform, false);

            ClearVanillaWidgets(root);

            (string action, string binding)[] rows =
            {
                ("Move", "L Stick"),
                ("Turn", "R Stick"),
                ("Crouch", "R Stick Click"),
                ("Grab", "L / R Grip"),
                ("Use / Spray", "L / R Trigger"),
                ("Buttons / Keys", "Touch or Trigger"),
                ("Map Nodes", "Point + Trigger"),
                ("VR Menu", "L X / Menu"),
                ("Close Menu", "R B")
            };

            float startY = vanillaTopY + vanillaStep * 0.18f;
            float endY = vanillaBotY - vanillaStep * 0.28f;
            float rowPitch = (startY - endY) / (rows.Length - 1);

            for (int i = 0; i < rows.Length; i++)
            {
                float y = startY - rowPitch * i;

                var leftObj = Instantiate(labelProto, controlsParent, false);
                leftObj.name = $"CtrlAction_{i}";
                var lrt = leftObj.GetComponent<RectTransform>();
                lrt.anchoredPosition = new Vector2(labelX, y);
                var ltxt = leftObj.GetComponent<TMP_Text>() ?? leftObj.GetComponentInChildren<TMP_Text>(true);
                if (ltxt != null)
                {
                    ltxt.text = rows[i].action;
                    ltxt.enableWordWrapping = false;
                    ltxt.fontSize *= 0.90f;
                    ltxt.raycastTarget = false;
                }

                var rightObj = Instantiate(labelProto, controlsParent, false);
                rightObj.name = $"CtrlBind_{i}";
                var rrt = rightObj.GetComponent<RectTransform>();
                rrt.pivot = new Vector2(1f, 0.5f);
                rrt.sizeDelta = new Vector2(240f, rrt.sizeDelta.y);
                rrt.anchoredPosition = new Vector2(rightEdgeX, y);
                var rtxt = rightObj.GetComponent<TMP_Text>() ?? rightObj.GetComponentInChildren<TMP_Text>(true);
                if (rtxt != null)
                {
                    rtxt.text = rows[i].binding;
                    rtxt.alignment = TextAlignmentOptions.Right;
                    rtxt.enableWordWrapping = false;
                    rtxt.fontSize *= 0.90f;
                    rtxt.raycastTarget = false;
                }
            }

            var closeObj = Instantiate(bottomBtnProto, bottomParent, false);
            closeObj.name = "Close_ControlsBtn";
            var crt = closeObj.GetComponent<RectTransform>();
            crt.pivot = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = new Vector2(backCenterBtnX, bottomBtnY);
            var closeBtn = closeObj.GetComponent<Button>();
            closeBtn.onClick = new Button.ButtonClickedEvent();
            closeBtn.onClick.AddListener(() => SetControlsOpen(false));
            var closeTxt = closeObj.GetComponentInChildren<TMP_Text>(true);
            if (closeTxt != null)
            {
                closeTxt.text = "Close";
                closeTxt.alignment = TextAlignmentOptions.Center;
                closeTxt.enableWordWrapping = false;
                var trt = closeTxt.rectTransform;
                if (trt != null)
                {
                    trt.anchorMin = Vector2.zero;
                    trt.anchorMax = Vector2.one;
                    trt.offsetMin = Vector2.zero;
                    trt.offsetMax = Vector2.zero;
                }
            }

            Destroy(protoHolder);

            VRUIManager.RegisterInteractiveCanvas(_controlsCanvas);
        }

        private static GameObject CreatePageContainer(string name, Transform parent)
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

        private void SetPage(int page, bool playSound = true)
        {
            _activePage = page == 1 ? 1 : 0;
            if (_page0Root != null) _page0Root.SetActive(_activePage == 0);
            if (_page1Root != null) _page1Root.SetActive(_activePage == 1);
            if (_pageSwitchBtnText != null) _pageSwitchBtnText.text = _activePage == 0 ? "Game/Body" : "VR";
            if (playSound) PlayClickSound();
            RefreshAllDisplays();
        }

        private void StartBodyCalibration()
        {
            if (_isMenuScene)
            {
                Camera cam = VRRig.Instance != null ? VRRig.Instance.MainCamera : _cam;
                if (cam != null)
                {
                    SetOpen(false, false);
                    VRStartupCalibration.StartManual(cam);
                    return;
                }
            }

            _isCalibrating = true;
            _calibrateTimer = 4.0f;
            PlayClickSound();
            VRInput.SendHapticBoth(0.25f, 0.05f);
            UpdateCalibrationLabel();
        }

        private void FinishBodyCalibration()
        {
            _isCalibrating = false;
            var avatar = VRRig.Instance?.FullBodyAvatar;
            if (avatar != null)
            {
                avatar.CalibrateFromTPose(out _, out _);
            }
            else if (VRRig.Instance != null && VRRig.Instance.MainCamera != null && VRRig.Instance.VROrigin != null)
            {
                float h = Mathf.Clamp(VRRig.Instance.MainCamera.transform.position.y - VRRig.Instance.VROrigin.position.y, 0.95f, 2.20f);
                Plugin.CalibratedHeight.Value = (float)Math.Round(h, 3);
                Plugin.Instance?.Config.Save();
                VRInput.SendHapticBoth(0.55f, 0.10f);
            }
            _calibrateDoneDisplayUntil = Time.unscaledTime + 2.5f;
            PlayOpenSound();
            RefreshAllDisplays();
        }

        private void UpdateCalibrationLabel()
        {
            if (_calibrateBtnText == null) return;
            if (_isCalibrating)
            {
                int sec = Mathf.CeilToInt(_calibrateTimer);
                _calibrateBtnText.text = $"t-pose {sec}";
            }
            else if (Time.unscaledTime < _calibrateDoneDisplayUntil)
            {
                _calibrateBtnText.text = $"{Plugin.CalibratedHeight.Value:0.00}m/{Plugin.CalibratedArmScale.Value:0.00}x";
            }
            else
            {
                _calibrateBtnText.text = Plugin.CalibratedHeight.Value > 0.8f ? "recal" : "start";
            }
        }

        private void StepResolution(int dir)
        {
            if (_resolutions.Count == 0) return;
            _resIndex = (_resIndex + dir + _resolutions.Count) % _resolutions.Count;
            if (_persist != null)
            {
                _persist.resx = _resolutions[_resIndex].width;
                _persist.resy = _resolutions[_resIndex].height;
                _persist.ApplySettings();
                SaveVanillaGameSettings();
            }
            RefreshAllDisplays();
            PlayClickSound();
        }

        private void SaveVanillaGameSettings()
        {
            if (_persist == null) return;
            try
            {
                string settingsPath = Path.Combine(Application.dataPath, "..", "settings.ini");
                var ini = new INIParser();
                ini.Open(settingsPath);
                ini.WriteValue("Game", "volume", _persist.vol);
                ini.WriteValue("Game", "fullscreen", _persist.fullscreen);
                ini.WriteValue("Game", "resolution_x", _persist.resx);
                ini.WriteValue("Game", "resolution_y", _persist.resy);
                ini.Close();
            }
            catch
            {
            }
        }

        private void CreateVanillaToggleRow(
            Transform parent, GameObject labelProto, GameObject btnProto,
            string label, float labelX, float btnX, float y, Action onClick,
            out TMP_Text labelComp, out TMP_Text btnTextComp)
        {
            var lblObj = Instantiate(labelProto, parent, false);
            lblObj.name = label + "_Label";
            var lblRt = lblObj.GetComponent<RectTransform>();
            lblRt.anchoredPosition = new Vector2(labelX, y);
            labelComp = lblObj.GetComponent<TMP_Text>() ?? lblObj.GetComponentInChildren<TMP_Text>(true);
            if (labelComp != null)
            {
                labelComp.text = label;
                labelComp.enableWordWrapping = false;
            }

            var btnObj = Instantiate(btnProto, parent, false);
            btnObj.name = label + "_Button";
            var btnRt = btnObj.GetComponent<RectTransform>();
            btnRt.anchoredPosition = new Vector2(btnX, y);

            var btn = btnObj.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(() => onClick?.Invoke());

            btnTextComp = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (btnTextComp != null) btnTextComp.enableWordWrapping = false;
        }

        private void CreateVanillaStepperRow(
            Transform parent, GameObject labelProto, GameObject downProto, GameObject upProto,
            GameObject fallbackBtnProto, GameObject numProto,
            string label, float labelX, float downX, float upX, float numX, float y,
            Action onMinus, Action onPlus,
            out TMP_Text labelComp, out TMP_Text valueComp)
        {
            var lblObj = Instantiate(labelProto, parent, false);
            lblObj.name = label + "_Label";
            lblObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(labelX, y);
            labelComp = lblObj.GetComponent<TMP_Text>() ?? lblObj.GetComponentInChildren<TMP_Text>(true);
            if (labelComp != null)
            {
                labelComp.text = label;
                labelComp.enableWordWrapping = false;
            }

            var downObj = Instantiate(downProto ?? fallbackBtnProto, parent, false);
            downObj.name = label + "_Down";
            downObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(downX, y);
            var downBtn = downObj.GetComponent<Button>();
            downBtn.onClick = new Button.ButtonClickedEvent();
            downBtn.onClick.AddListener(() => onMinus?.Invoke());
            if (downProto == null)
            {
                var dt = downObj.GetComponentInChildren<TMP_Text>(true);
                if (dt != null) dt.text = "<";
            }

            var upObj = Instantiate(upProto ?? fallbackBtnProto, parent, false);
            upObj.name = label + "_Up";
            upObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(upX, y);
            var upBtn = upObj.GetComponent<Button>();
            upBtn.onClick = new Button.ButtonClickedEvent();
            upBtn.onClick.AddListener(() => onPlus?.Invoke());
            if (upProto == null)
            {
                var ut = upObj.GetComponentInChildren<TMP_Text>(true);
                if (ut != null) ut.text = ">";
            }

            var numObj = Instantiate(numProto, parent, false);
            numObj.name = label + "_Value";
            numObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(numX, y);
            valueComp = numObj.GetComponent<TMP_Text>() ?? numObj.GetComponentInChildren<TMP_Text>(true);
            if (valueComp != null) valueComp.enableWordWrapping = false;
        }

        private void CreateVanillaSliderRow(
            Transform parent, GameObject labelProto, GameObject sliderProto, GameObject numProto,
            string label, float labelX, float sliderX, float numX, float y,
            float minVal, float maxVal, Action<float> onChanged,
            out Slider sliderComp, out TMP_Text valueComp)
        {
            var lblObj = Instantiate(labelProto, parent, false);
            lblObj.name = label + "_Label";
            lblObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(labelX, y);
            var lbl = lblObj.GetComponent<TMP_Text>() ?? lblObj.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null)
            {
                lbl.text = label;
                lbl.enableWordWrapping = false;
            }

            var sliderObj = Instantiate(sliderProto, parent, false);
            sliderObj.name = label + "_Slider";
            sliderObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(sliderX, y);
            sliderComp = sliderObj.GetComponent<Slider>();
            sliderComp.onValueChanged = new Slider.SliderEvent();
            sliderComp.minValue = minVal;
            sliderComp.maxValue = maxVal;
            sliderComp.wholeNumbers = false;
            sliderComp.onValueChanged.AddListener(v => onChanged?.Invoke(v));

            var numObj = Instantiate(numProto, parent, false);
            numObj.name = label + "_Value";
            numObj.GetComponent<RectTransform>().anchoredPosition = new Vector2(numX, y);
            valueComp = numObj.GetComponent<TMP_Text>() ?? numObj.GetComponentInChildren<TMP_Text>(true);
            if (valueComp != null) valueComp.enableWordWrapping = false;
        }

        private void CreateVanillaBottomButton(
            Transform parent, GameObject btnProto, string label, float x, float y, float widthScale, Action onClick, out TMP_Text textComp)
        {
            var btnObj = Instantiate(btnProto, parent, false);
            btnObj.name = label + "_BottomBtn";
            var rt = btnObj.GetComponent<RectTransform>();
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(rt.sizeDelta.x * widthScale, rt.sizeDelta.y);

            var btn = btnObj.GetComponent<Button>();
            btn.onClick = new Button.ButtonClickedEvent();
            btn.onClick.AddListener(() => onClick?.Invoke());

            textComp = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (textComp != null)
            {
                textComp.text = label;
                textComp.enableWordWrapping = false;
                var trt = textComp.rectTransform;
                if (trt != null && Mathf.Approximately(trt.anchorMin.x, trt.anchorMax.x))
                {
                    trt.sizeDelta = new Vector2(trt.sizeDelta.x * Mathf.Max(widthScale, 1f), trt.sizeDelta.y);
                }
            }
        }

        private void StepTurnParam(int dir)
        {
            if (Plugin.SnapTurn.Value)
            {
                float current = Plugin.SnapTurnAngle.Value;
                int idx = 0;
                float bestDiff = float.MaxValue;
                for (int i = 0; i < SnapAngles.Length; i++)
                {
                    float d = Mathf.Abs(SnapAngles[i] - current);
                    if (d < bestDiff) { bestDiff = d; idx = i; }
                }
                idx = Mathf.Clamp(idx + dir, 0, SnapAngles.Length - 1);
                Plugin.SnapTurnAngle.Value = SnapAngles[idx];
            }
            else
            {
                Plugin.SmoothTurnSpeed.Value = Mathf.Clamp(
                    Mathf.Round((Plugin.SmoothTurnSpeed.Value + dir * 15f) / 15f) * 15f,
                    45f, 180f);
            }
            SaveAndRefresh();
        }

        private void ResetDefaults()
        {
            Plugin.SnapTurn.Value = true;
            Plugin.SnapTurnAngle.Value = 30f;
            Plugin.SmoothTurnSpeed.Value = 90f;
            Plugin.HandOrientedMovement.Value = false;
            Plugin.ToggleGrip.Value = false;
            Plugin.SeatedMode.Value = false;
            Plugin.HeightOffset.Value = 0f;
            Plugin.CalibratedHeight.Value = 0f;
            Plugin.CalibratedArmScale.Value = 1.0f;
            Plugin.HeadClipProtection.Value = true;
            Plugin.RecordingCamera.Value = false;
            VRRecordingCamera.SetEnabled(false);
            Plugin.UseSimonAvatar.Value = true;
            VRRig.Instance?.RefreshAvatarMode();
            Plugin.HapticIntensity.Value = 1.0f;
            Plugin.ShakeIntensity.Value = 0.35f;
            VRRig.Instance?.Recenter();
            SaveAndRefresh();
        }

        private void ResetAllSubmarineProps()
        {
            DiegeticMapClipboard.Instance?.Grabbable?.ReturnHome();
            VRUIManager.NoteProp?.ReturnHome();
            VRFireExtinguisher.Instance?.ReturnToMount();
            PlayClickSound();
            VRInput.SendHapticBoth(0.28f, 0.05f);
        }

        private void SaveAndRefresh()
        {
            Plugin.Instance?.Config.Save();
            RefreshAllDisplays();
            PlayClickSound();
        }

        private void RefreshAllDisplays()
        {
            _suppressCallbacks = true;
            try
            {
                if (_turnModeBtnText != null) _turnModeBtnText.text = Plugin.SnapTurn.Value ? "snap" : "smooth";
                if (_turnParamLabel != null) _turnParamLabel.text = Plugin.SnapTurn.Value ? "Snap Angle" : "Turn Speed";
                if (_turnParamValue != null)
                {
                    _turnParamValue.text = Plugin.SnapTurn.Value
                        ? $"{Plugin.SnapTurnAngle.Value:0.#} deg"
                        : $"{Plugin.SmoothTurnSpeed.Value:0}/s";
                }
                if (_moveDirBtnText != null) _moveDirBtnText.text = Plugin.HandOrientedMovement.Value ? "hand" : "head";
                if (_gripModeBtnText != null) _gripModeBtnText.text = Plugin.ToggleGrip.Value ? "toggle" : "hold";
                if (_avatarBtnText != null) _avatarBtnText.text = Plugin.UseSimonAvatar.Value ? "simon" : "ctrls";
                if (_wallFadeBtnText != null) _wallFadeBtnText.text = Plugin.HeadClipProtection.Value ? "on" : "off";
                if (_recCamBtnText != null) _recCamBtnText.text = Plugin.RecordingCamera.Value ? "on" : "off";
                if (_hapticSlider != null) _hapticSlider.value = Mathf.Clamp(Plugin.HapticIntensity.Value, 0f, 2f);
                if (_hapticValueText != null) _hapticValueText.text = Plugin.HapticIntensity.Value.ToString("0.00");

                if (_seatedBtnText != null) _seatedBtnText.text = Plugin.SeatedMode.Value ? "on" : "off";
                if (_heightValueText != null)
                {
                    float h = Plugin.HeightOffset.Value;
                    _heightValueText.text = h >= 0f ? $"+{h:0.00}m" : $"{h:0.00}m";
                }
                if (_shakeSlider != null) _shakeSlider.value = Mathf.Clamp(Plugin.ShakeIntensity.Value, 0f, 1f);
                if (_shakeValueText != null) _shakeValueText.text = Plugin.ShakeIntensity.Value.ToString("0.00");
                UpdateCalibrationLabel();

                if (_persist == null) _persist = GameObject.Find("PERSIST")?.GetComponent<PersistScript>() ?? FindObjectOfType<PersistScript>();
                float vol = _persist != null ? Mathf.Clamp01(_persist.vol) : 1f;
                if (_volumeSlider != null) _volumeSlider.value = vol;
                if (_volumeValueText != null) _volumeValueText.text = vol.ToString("0.00");
                if (_fullscreenBtnText != null) _fullscreenBtnText.text = (_persist != null && _persist.fullscreen == 0) ? "off" : "on";
                if (_resolutionValueText != null && _resIndex >= 0 && _resIndex < _resolutions.Count)
                {
                    var r = _resolutions[_resIndex];
                    _resolutionValueText.text = $"{r.width}x{r.height}";
                }
            }
            finally
            {
                _suppressCallbacks = false;
            }
        }

        private void PlayClickSound()
        {
            if (_menuController != null && _menuController.ClickSound != null)
            {
                _menuController.ClickSound.Play();
                return;
            }
            if (_audioSource != null && _cachedClickClip != null)
            {
                _audioSource.PlayOneShot(_cachedClickClip);
            }
        }

        private void PlayOpenSound()
        {
            if (_menuController != null && _menuController.SettingsSound != null)
            {
                _menuController.SettingsSound.Play();
                return;
            }
            if (_audioSource != null && _cachedOpenClip != null)
            {
                _audioSource.PlayOneShot(_cachedOpenClip);
            }
        }

        public void SetControlsOpen(bool open, bool playSound = true)
        {
            if (_controlsCanvasObj == null)
            {
                _controlsOpen = false;
                return;
            }

            _controlsOpen = open;
            _controlsCanvasObj.SetActive(_controlsOpen);
            if (_controlsGroup != null)
            {
                _controlsGroup.alpha = _controlsOpen ? 1f : 0f;
                _controlsGroup.interactable = _controlsOpen;
                _controlsGroup.blocksRaycasts = _controlsOpen;
            }

            if (playSound) PlayOpenSound();
        }

        public void Toggle()
        {
            if (VRStartupCalibration.IsActive) return;
            if (_controlsOpen) SetControlsOpen(false, false);
            SetOpen(!_isOpen);
        }

        public void SetOpen(bool open, bool playSound = true)
        {
            if (_panelCanvasObj == null)
            {
                _isOpen = false;
                return;
            }

            _isOpen = open;
            if (!_isOpen) _isCalibrating = false;

            if (_isOpen)
            {
                RefreshAllDisplays();
                if (!_isMenuScene)
                {
                    PositionInFrontOfPlayer();
                }
            }

            _panelCanvasObj.SetActive(_isOpen);
            if (_panelGroup != null)
            {
                _panelGroup.alpha = _isOpen ? 1f : 0f;
                _panelGroup.interactable = _isOpen;
                _panelGroup.blocksRaycasts = _isOpen;
            }

            if (playSound) PlayOpenSound();
        }

        private void PositionInFrontOfPlayer()
        {
            if (_panelCanvasObj == null) return;
            Camera cam = VRRig.Instance != null ? VRRig.Instance.MainCamera : _cam;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 flatFwd = cam.transform.forward;
            flatFwd.y = 0f;
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            int hitCount = Physics.RaycastNonAlloc(camPos, flatFwd, _wallRayBuf, 0.90f, ~0, QueryTriggerInteraction.Ignore);
            float nearestWall = 0.90f;
            for (int i = 0; i < hitCount; i++)
            {
                var h = _wallRayBuf[i];
                if (h.collider == null) continue;
                Transform ht = h.collider.transform;
                if (VRRig.Instance != null)
                {
                    if (VRRig.Instance.PlayerController != null && ht.IsChildOf(VRRig.Instance.PlayerController.transform)) continue;
                    if (VRRig.Instance.VROrigin != null && ht.IsChildOf(VRRig.Instance.VROrigin)) continue;
                    if (VRRig.Instance.FullBodyAvatar != null && ht.IsChildOf(VRRig.Instance.FullBodyAvatar.transform)) continue;
                }
                if (ht.GetComponentInParent<VRGrabbableProp>() != null) continue;
                if (ht.GetComponentInParent<VRKeyboardKey>() != null) continue;
                if (VRFireExtinguisher.Instance != null && VRFireExtinguisher.Instance.IsExtinguisherCollider(h.collider)) continue;
                if (h.distance < nearestWall) nearestWall = h.distance;
            }

            float dist = Mathf.Clamp(nearestWall - 0.14f, 0.44f, 0.76f);
            float desiredBoxWidth = Mathf.Lerp(0.46f, 0.64f, Mathf.InverseLerp(0.44f, 0.76f, dist));

            float boxPixelW = _panelBackRect != null && _panelBackRect.rect.width > 50f
                ? _panelBackRect.rect.width
                : 480f;
            float scale = desiredBoxWidth / boxPixelW;

            _panelCanvasObj.transform.localScale = new Vector3(scale, scale, scale);
            Quaternion rot = Quaternion.LookRotation(flatFwd, Vector3.up);
            _panelCanvasObj.transform.rotation = rot;

            Vector3 targetCenter = camPos + flatFwd * dist + Vector3.up * -0.04f;
            _panelCanvasObj.transform.position = targetCenter;

            if (_panelBackRect != null)
            {
                Vector3 backWorldCenter = _panelBackRect.TransformPoint(_panelBackRect.rect.center);
                _panelCanvasObj.transform.position += (targetCenter - backWorldCenter);
            }
        }

        private void Update()
        {
            if (_isOpen && _isCalibrating)
            {
                _calibrateTimer -= Time.unscaledDeltaTime;
                UpdateCalibrationLabel();

                bool bothTriggers = VRInput.Left.TriggerHeld && VRInput.Right.TriggerHeld && _calibrateTimer < 3.4f;
                if (_calibrateTimer <= 0f || bothTriggers)
                {
                    FinishBodyCalibration();
                }
            }
            else if (_isOpen && _calibrateDoneDisplayUntil > 0f && Time.unscaledTime >= _calibrateDoneDisplayUntil)
            {
                _calibrateDoneDisplayUntil = 0f;
                UpdateCalibrationLabel();
            }

            if (_isOpen && VRInput.Right.SecondaryButtonDown)
            {
                SetOpen(false);
            }
            else if (_controlsOpen && (VRInput.Right.SecondaryButtonDown || Input.GetKeyDown(KeyCode.Escape)))
            {
                SetControlsOpen(false);
            }
        }

        private void OnDestroy()
        {
            if (_panelCanvas != null) VRUIManager.UnregisterInteractiveCanvas(_panelCanvas);
            if (_controlsCanvas != null) VRUIManager.UnregisterInteractiveCanvas(_controlsCanvas);
            if (Instance == this) Instance = null;
        }
    }
}
