using System.Collections.Generic;
using IronLungVR.Interactions;
using IronLungVR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class DiegeticMapClipboard : MonoBehaviour
    {
        public static DiegeticMapClipboard Instance { get; private set; }

        public VRGrabbableProp Grabbable { get; private set; }

        private Canvas _mapCanvas;
        private CanvasGroup _mapGroup;
        private GameObject _mapPropRoot;
        private RectTransform _mapBGRect;
        private Material _paperMat;
        private readonly List<MapMarkerScript> _markers = new List<MapMarkerScript>();

        private MapMarkerScript _leftHover;
        private MapMarkerScript _rightHover;
        private MapMarkerScript _pinnedMarker;

        private RectTransform _hoverRing;
        private RectTransform _infoCardRect;
        private TextMeshProUGUI _infoCardText;
        private AudioSource _clickAudio;
        private AudioClip _clickClip;

        public static void Setup(Canvas mapCanvas)
        {
            if (mapCanvas == null) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("IronLungVR_DiegeticMapClipboard");
            Instance = go.AddComponent<DiegeticMapClipboard>();
            Instance.Initialize(mapCanvas);
        }

        private void Initialize(Canvas mapCanvas)
        {
            _mapCanvas = mapCanvas;
            _mapGroup = mapCanvas.GetComponent<CanvasGroup>();
            var canvasRect = mapCanvas.GetComponent<RectTransform>();

            _mapPropRoot = new GameObject("MapChartProp");

            _mapCanvas.renderMode = RenderMode.WorldSpace;
            if (VRRig.Instance != null && VRRig.Instance.MainCamera != null)
                _mapCanvas.worldCamera = VRRig.Instance.MainCamera;

            var scaler = _mapCanvas.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            var mapBgObj = GameObject.Find("MapBG");
            _mapBGRect = mapBgObj != null ? mapBgObj.GetComponent<RectTransform>() : canvasRect;

            foreach (var img in _mapCanvas.GetComponentsInChildren<Image>(true))
            {
                if (img == null) continue;
                if (mapBgObj != null && (img.gameObject == mapBgObj || img.transform.IsChildOf(mapBgObj.transform)))
                    continue;
                if (img.GetComponent<MapMarkerScript>() != null || img.GetComponentInParent<MapMarkerScript>() != null)
                    continue;
                var rt = img.GetComponent<RectTransform>();
                if (rt != null && (rt.rect.width > _mapBGRect.rect.width * 1.15f || rt.rect.height > _mapBGRect.rect.height * 1.15f || img.color.a < 0.95f && img.sprite == null))
                {
                    img.enabled = false;
                }
            }

            Canvas.ForceUpdateCanvases();

            float bgW = Mathf.Max(_mapBGRect.rect.width, 100f);
            float bgH = Mathf.Max(_mapBGRect.rect.height, 100f);

            const float targetMapMeters = 0.54f;
            float scale = targetMapMeters / Mathf.Max(bgW, bgH);

            float worldW = bgW * scale;
            float worldH = bgH * scale;

            TMP_FontAsset mapFont = null;
            var coorsObj = GameObject.Find("MapCoorsText");
            if (coorsObj != null)
            {
                var origTmp = coorsObj.GetComponent<TextMeshProUGUI>();
                if (origTmp != null)
                {
                    mapFont = origTmp.font;
                    origTmp.text = "";
                    origTmp.enabled = false;
                }
            }
            BuildNodeInfoCard(mapFont, bgW, bgH);

            var sheet = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sheet.name = "MapChartPaper";
            sheet.transform.SetParent(_mapPropRoot.transform, false);
            sheet.transform.localScale = new Vector3(worldW + 0.010f, worldH + 0.010f, 0.002f);
            sheet.transform.localPosition = new Vector3(0f, 0f, 0.0015f);
            Destroy(sheet.GetComponent<Collider>());
            ApplyColor(sheet, new Color(0.76f, 0.72f, 0.63f, 1f));

            _mapCanvas.transform.SetParent(_mapPropRoot.transform, false);
            _mapCanvas.transform.localRotation = Quaternion.identity;
            _mapCanvas.transform.localScale = new Vector3(scale, scale, scale);

            Vector3 bgCenterInCanvas = _mapCanvas.transform.InverseTransformPoint(_mapBGRect.TransformPoint(_mapBGRect.rect.center));
            _mapCanvas.transform.localPosition = new Vector3(-bgCenterInCanvas.x * scale, -bgCenterInCanvas.y * scale, -0.001f);

            if (_mapGroup != null)
            {
                _mapGroup.alpha = 1f;
                _mapGroup.interactable = true;
                _mapGroup.blocksRaycasts = true;
            }

            _markers.Clear();
            _markers.AddRange(_mapCanvas.GetComponentsInChildren<MapMarkerScript>(true));

            var joyCursor = _mapCanvas.GetComponentInChildren<JoystickCursorScript>(true);
            if (joyCursor != null)
            {
                joyCursor.enabled = false;
                var cg = joyCursor.GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 0f;
            }

            _hoverRing = CreateNodeHighlightRing("NodeHoverRing", new Color(1f, 0.85f, 0.30f, 0.90f), 46f, 5f);
            SetupClickSound();

            Vector3 homePos = new Vector3(71.5f, -10.5f, -122.4f);
            Quaternion homeRot = Quaternion.Euler(10f, 0f, 0f);

            Grabbable = _mapPropRoot.AddComponent<VRGrabbableProp>();
            Grabbable.Initialize("MapChart", homePos, homeRot, new Vector3(worldW + 0.010f, worldH + 0.010f, 0.004f));
            Grabbable.OnGrabbed += () =>
            {
                if (VRRig.Instance?.PlayerEvent != null)
                    VRRig.Instance.PlayerEvent.MyData.PressedMap = true;
            };

            VRUIManager.SetLayerRecursive(_mapPropRoot, 0);
        }

        private void BuildNodeInfoCard(TMP_FontAsset font, float bgW, float bgH)
        {
            if (_mapBGRect == null) return;

            float boxW = Mathf.Clamp(bgW * 0.30f, 140f, 260f);
            float boxH = Mathf.Clamp(bgH * 0.22f, 95f, 175f);

            var textGo = new GameObject("NodeInfoText");
            textGo.transform.SetParent(_mapBGRect, false);
            _infoCardRect = textGo.AddComponent<RectTransform>();
            _infoCardRect.anchorMin = new Vector2(0f, 1f);
            _infoCardRect.anchorMax = new Vector2(0f, 1f);
            _infoCardRect.pivot = new Vector2(0f, 1f);
            _infoCardRect.anchoredPosition = new Vector2(14f, -12f);
            _infoCardRect.sizeDelta = new Vector2(boxW, boxH);
            _infoCardRect.localScale = Vector3.one;
            _infoCardRect.localPosition = new Vector3(_infoCardRect.localPosition.x, _infoCardRect.localPosition.y, -2.5f);

            _infoCardText = textGo.AddComponent<TextMeshProUGUI>();
            if (font != null) _infoCardText.font = font;
            _infoCardText.color = new Color(0.96f, 0.92f, 0.85f, 1f);
            _infoCardText.alignment = TextAlignmentOptions.TopLeft;
            _infoCardText.enableAutoSizing = true;
            _infoCardText.fontSizeMin = 16f;
            _infoCardText.fontSizeMax = 40f;
            _infoCardText.enableWordWrapping = false;
            _infoCardText.raycastTarget = false;
            _infoCardText.text = "";

            textGo.SetActive(false);
        }

        private RectTransform CreateNodeHighlightRing(string name, Color color, float size, float thickness)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_mapBGRect, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(size, size);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            AddEdge(go.transform, "Top", new Vector2(0f, size * 0.5f - thickness * 0.5f), new Vector2(size, thickness), color);
            AddEdge(go.transform, "Bot", new Vector2(0f, -size * 0.5f + thickness * 0.5f), new Vector2(size, thickness), color);
            AddEdge(go.transform, "Left", new Vector2(-size * 0.5f + thickness * 0.5f, 0f), new Vector2(thickness, size - thickness * 2f), color);
            AddEdge(go.transform, "Right", new Vector2(size * 0.5f - thickness * 0.5f, 0f), new Vector2(thickness, size - thickness * 2f), color);

            go.SetActive(false);
            return rt;
        }

        private static void AddEdge(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
        {
            var e = new GameObject(name);
            e.transform.SetParent(parent, false);
            var ert = e.AddComponent<RectTransform>();
            ert.anchoredPosition = pos;
            ert.sizeDelta = size;
            var img = e.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private void SetupClickSound()
        {
            _clickAudio = _mapPropRoot.AddComponent<AudioSource>();
            _clickAudio.spatialBlend = 1f;
            _clickAudio.minDistance = 0.2f;
            _clickAudio.maxDistance = 3f;
            _clickAudio.volume = 0.35f;
            _clickAudio.playOnAwake = false;

            const int sr = 22050;
            int len = sr / 50;
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                data[i] = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 180f) * 0.6f;
            }
            _clickClip = AudioClip.Create("MapNodeClick", len, 1, sr, false);
            _clickClip.SetData(data, 0);
        }

        private void LateUpdate()
        {
            if (_mapGroup != null && _mapGroup.alpha < 0.99f)
            {
                _mapGroup.alpha = 1f;
            }

            if (_pinnedMarker != null && _pinnedMarker.Status)
            {
                _pinnedMarker.ClearText();
                _pinnedMarker = null;
                UpdateMarkerVisuals();
            }

            MapMarkerScript activeHover = _rightHover ?? _leftHover;
            if (_hoverRing != null && _hoverRing.gameObject.activeSelf && activeHover != null)
            {
                PositionRingOnMarker(_hoverRing, activeHover);
            }

            if (_infoCardRect != null && _infoCardRect.gameObject.activeSelf)
            {
                _infoCardRect.SetAsLastSibling();
            }
        }

        public bool TryFingertipHover(Vector3 fingertipWorldPos, out MapMarkerScript hitMarker)
        {
            hitMarker = null;
            if (_mapBGRect == null) return false;

            Vector3 localInMap = _mapBGRect.InverseTransformPoint(fingertipWorldPos);
            float planeDist = Mathf.Abs(localInMap.z * _mapBGRect.lossyScale.z);
            if (planeDist > 0.065f) return false;

            if (!_mapBGRect.rect.Contains(new Vector2(localInMap.x, localInMap.y))) return false;

            hitMarker = FindMarkerNearWorldPoint(fingertipWorldPos, 30f);
            return true;
        }

        public bool TryRayHover(Vector3 origin, Vector3 dir, float maxDist, out MapMarkerScript hitMarker)
        {
            hitMarker = null;
            if (_mapBGRect == null) return false;

            Plane plane = new Plane(_mapBGRect.forward, _mapBGRect.position);
            Ray ray = new Ray(origin, dir);
            if (!plane.Raycast(ray, out float enter) || enter <= 0.03f || enter > maxDist) return false;

            Vector3 worldHit = ray.GetPoint(enter);
            Vector3 localInMap = _mapBGRect.InverseTransformPoint(worldHit);
            if (!_mapBGRect.rect.Contains(new Vector2(localInMap.x, localInMap.y))) return false;

            hitMarker = FindMarkerNearWorldPoint(worldHit, 34f);
            return hitMarker != null;
        }

        private MapMarkerScript FindMarkerNearWorldPoint(Vector3 worldPoint, float padPixels)
        {
            MapMarkerScript best = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m == null || m.IsPlayer || m.Status || !m.gameObject.activeInHierarchy) continue;
                var rt = m.GetComponent<RectTransform>();
                if (rt == null) continue;

                Vector3 mLocal = rt.InverseTransformPoint(worldPoint);
                Rect expanded = rt.rect;
                expanded.xMin -= padPixels;
                expanded.xMax += padPixels;
                expanded.yMin -= padPixels;
                expanded.yMax += padPixels;
                if (expanded.Contains(new Vector2(mLocal.x, mLocal.y)))
                {
                    float dSq = mLocal.x * mLocal.x + mLocal.y * mLocal.y;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        best = m;
                    }
                }
            }
            return best;
        }

        public void SetHoverMarker(VRHandSide side, MapMarkerScript marker)
        {
            if (side == VRHandSide.Left) _leftHover = marker;
            else _rightHover = marker;
            UpdateMarkerVisuals();
        }

        public void TogglePinMarker(MapMarkerScript marker)
        {
            if (marker == null) return;
            _pinnedMarker = (_pinnedMarker == marker) ? null : marker;
            if (_clickAudio != null && _clickClip != null) _clickAudio.PlayOneShot(_clickClip);
            UpdateMarkerVisuals();
        }

        private void UpdateMarkerVisuals()
        {
            MapMarkerScript activeHover = _rightHover ?? _leftHover;

            if (_hoverRing != null)
            {
                bool showHover = activeHover != null && !activeHover.Status;
                _hoverRing.gameObject.SetActive(showHover);
                if (showHover) PositionRingOnMarker(_hoverRing, activeHover);
            }

            if (_pinnedMarker != null && !_pinnedMarker.Status)
            {
                if (_infoCardRect != null && _infoCardText != null)
                {
                    _infoCardText.text = $"x_{_pinnedMarker.MyCoors.x:000}\ny_{_pinnedMarker.MyCoors.y:000}\na_{_pinnedMarker.MyAngle:000}";
                    _infoCardRect.gameObject.SetActive(true);
                    _infoCardRect.SetAsLastSibling();
                }
            }
            else
            {
                if (_infoCardRect != null)
                {
                    _infoCardRect.gameObject.SetActive(false);
                }
                if (_infoCardText != null)
                {
                    _infoCardText.text = "";
                }
            }
        }

        private void PositionRingOnMarker(RectTransform ring, MapMarkerScript marker)
        {
            var mrt = marker.GetComponent<RectTransform>();
            if (mrt == null || _mapBGRect == null) return;
            Vector3 worldCenter = mrt.TransformPoint(mrt.rect.center);
            Vector3 localInBg = _mapBGRect.InverseTransformPoint(worldCenter);
            ring.localPosition = new Vector3(localInBg.x, localInBg.y, -0.5f);
            ring.SetAsLastSibling();
        }

        private void ApplyColor(GameObject go, Color c)
        {
            var r = go.GetComponent<Renderer>();
            if (r == null) return;
            var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            if (shader != null)
            {
                _paperMat = new Material(shader) { color = c };
                r.sharedMaterial = _paperMat;
            }
        }

        private void OnDestroy()
        {
            if (_clickClip != null) Destroy(_clickClip);
            if (_mapPropRoot != null) Destroy(_mapPropRoot);
            if (_paperMat != null) Destroy(_paperMat);
            if (Instance == this) Instance = null;
        }
    }
}
