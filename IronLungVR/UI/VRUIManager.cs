using System;
using System.Collections.Generic;
using IronLungVR.Interactions;
using IronLungVR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class VRUIManager : MonoBehaviour
    {
        public static VRUIManager Instance { get; private set; }

        public static VRGrabbableProp NoteProp { get; private set; }

        private string _sceneName;
        private readonly List<Canvas> _interactiveWorldCanvases = new List<Canvas>();
        private readonly Dictionary<Canvas, Selectable[]> _selectableCache = new Dictionary<Canvas, Selectable[]>();

        private CanvasGroup _noteGroup;
        private GameObject _notePaperProp;
        private Mesh _noteMesh;
        private Material _noteMat;
        private NoteScript _noteScript;

        public Transform MenuAnchor { get; private set; }
        private bool _hasMenuAnchorPose;
        private float _menuAnchorYaw;
        private float _menuTargetYaw;
        private bool _isLazyFollowAnchor;

        public static void SetupForScene(string sceneName)
        {
            if (!OpenXRBootstrap.IsRunning) return;

            if (Instance != null)
            {
                Destroy(Instance.gameObject);
                Instance = null;
            }

            NoteProp = null;

            var go = new GameObject("IronLungVR_UIManager");
            Instance = go.AddComponent<VRUIManager>();
            Instance.Initialize(sceneName);
        }

        private void Initialize(string sceneName)
        {
            _sceneName = sceneName;
            _interactiveWorldCanvases.Clear();
            _selectableCache.Clear();

            Invoke(nameof(ConfigureSceneCanvases), 0.05f);
        }

        private void ConfigureSceneCanvases()
        {
            Camera cam = VRRig.Instance != null ? VRRig.Instance.MainCamera : Camera.main;
            var canvases = FindObjectsOfType<Canvas>(true);

            if (_sceneName == "Menu")
            {
                SetupMenuSceneCanvases(canvases, cam);
            }
            else if (_sceneName == "IntroScene")
            {
                SetupIntroSceneCanvases(canvases, cam);
            }
            else if (_sceneName == "MainScene")
            {
                SetupMainSceneCanvases(canvases, cam);
            }
            else
            {
                SetupGenericWorldCanvases(canvases, cam);
            }

            VRFadeOverlay.Setup(cam, _sceneName);
            if (_sceneName == "Menu")
            {
                VRStartupCalibration.TryStartOnLaunch(cam);
            }
        }

        private void SetupMenuSceneCanvases(Canvas[] canvases, Camera cam)
        {
            var anchorGo = new GameObject("IronLungVR_MenuAnchor");
            anchorGo.transform.SetParent(transform, false);
            MenuAnchor = anchorGo.transform;
            _isLazyFollowAnchor = true;
            _hasMenuAnchorPose = false;
            SnapMenuAnchorToHead(cam);

            var sorted = new List<Canvas>();
            foreach (var c in canvases)
            {
                if (c != null && c.renderMode != RenderMode.WorldSpace) sorted.Add(c);
            }
            sorted.Sort((a, b) =>
            {
                int cmp = a.sortingOrder.CompareTo(b.sortingOrder);
                if (cmp != 0) return cmp;
                bool aIsBase = a.name == "Canvas";
                bool bIsBase = b.name == "Canvas";
                if (aIsBase != bIsBase) return aIsBase ? -1 : 1;
                return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
            });

            float zStep = 0f;
            Canvas vanillaMainCanvas = null;
            Canvas vanillaSettingsCanvas = null;
            foreach (var c in sorted)
            {
                ConvertCanvasToWorldSpace(c, cam, 1.28f);
                c.transform.SetParent(MenuAnchor, false);
                c.transform.localPosition = new Vector3(0f, -0.02f, 0.88f - zStep);
                c.transform.localRotation = Quaternion.identity;
                zStep += 0.025f;

                if (c.name == "Canvas") vanillaMainCanvas = c;
                else if (c.name == "SettingsCanvas") vanillaSettingsCanvas = c;

                _interactiveWorldCanvases.Add(c);
            }

            if (vanillaSettingsCanvas != null)
            {
                CenterMenuSettings(vanillaSettingsCanvas, MenuAnchor.TransformPoint(new Vector3(0f, -0.02f, 0.82f)), MenuAnchor.rotation, 0.78f);
            }

            VRSettingsMenu.Setup(cam, _sceneName, vanillaMainCanvas, vanillaSettingsCanvas);
        }

        public static void SnapMenuAnchorToHead(Camera cam = null)
        {
            if (Instance == null || Instance.MenuAnchor == null) return;
            Camera c = cam ?? (VRRig.Instance != null ? VRRig.Instance.MainCamera : Camera.main);
            if (c == null) return;

            float yaw = VRRig.GetFlatYaw(c.transform);
            Instance._menuAnchorYaw = yaw;
            Instance._menuTargetYaw = yaw;
            Instance.MenuAnchor.position = c.transform.position;
            Instance.MenuAnchor.rotation = Quaternion.Euler(0f, yaw, 0f);
            Instance._hasMenuAnchorPose = true;
        }

        private static void CenterMenuSettings(Canvas settingsCanvas, Vector3 targetCenter, Quaternion targetRot, float desiredBoxWidth)
        {
            if (settingsCanvas == null) return;
            Canvas.ForceUpdateCanvases();

            RectTransform backRect = null;
            foreach (var t in settingsCanvas.GetComponentsInChildren<RectTransform>(true))
            {
                if (t == null) continue;
                if (t.name.Equals("SettingsBack", StringComparison.OrdinalIgnoreCase) ||
                    t.name.Equals("SettingsBack2", StringComparison.OrdinalIgnoreCase))
                {
                    backRect = t;
                    break;
                }
            }

            float boxPixelW = backRect != null && backRect.rect.width > 50f ? backRect.rect.width : 480f;
            float scale = desiredBoxWidth / boxPixelW;

            settingsCanvas.transform.localScale = new Vector3(scale, scale, scale);
            settingsCanvas.transform.rotation = targetRot;
            settingsCanvas.transform.position = targetCenter;

            if (backRect != null)
            {
                Vector3 backWorldCenter = backRect.TransformPoint(backRect.rect.center);
                settingsCanvas.transform.position += (targetCenter - backWorldCenter);
            }
        }

        private void SetupIntroSceneCanvases(Canvas[] canvases, Camera cam)
        {
            var anchorGo = new GameObject("IronLungVR_IntroAnchor");
            anchorGo.transform.SetParent(transform, false);
            MenuAnchor = anchorGo.transform;
            _isLazyFollowAnchor = true;
            _hasMenuAnchorPose = false;
            SnapMenuAnchorToHead(cam);

            float zStep = 0f;
            foreach (var c in canvases)
            {
                if (c.renderMode == RenderMode.WorldSpace) continue;
                ConvertCanvasToWorldSpace(c, cam, 1.32f);
                c.transform.SetParent(MenuAnchor, false);
                c.transform.localPosition = new Vector3(0f, -0.02f, 0.68f - zStep);
                c.transform.localRotation = Quaternion.identity;
                zStep += 0.015f;

                foreach (var img in c.GetComponentsInChildren<Image>(true))
                {
                    if (img.sprite == null || (img.color.r < 0.08f && img.color.g < 0.08f && img.color.b < 0.08f))
                    {
                        img.enabled = false;
                    }
                }
            }
        }

        private void SetupMainSceneCanvases(Canvas[] canvases, Camera cam)
        {
            _noteScript = FindObjectOfType<NoteScript>();

            foreach (var c in canvases)
            {
                if (c.renderMode == RenderMode.WorldSpace) continue;

                string n = c.name;

                if (n.IndexOf("Map", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    DiegeticMapClipboard.Setup(c);
                    continue;
                }

                var termScript = c.GetComponent<TerminalScript>();
                if (termScript != null || n.IndexOf("Terminal", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (termScript == null) termScript = FindObjectOfType<TerminalScript>();
                    DiegeticTerminal.Setup(c, termScript);
                    continue;
                }

                if (n.IndexOf("Briefing", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var cg = c.GetComponent<CanvasGroup>();
                    if (cg != null) cg.alpha = 0f;
                    c.gameObject.SetActive(false);
                    var ev = FindObjectOfType<PlayerEventScript>();
                    if (ev != null) ev.MyData.PressedBriefing = true;
                    continue;
                }

                if (n.IndexOf("Note", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (_noteScript != null && _noteScript.Group != null && c.gameObject == _noteScript.Group.gameObject))
                {
                    _noteGroup = _noteScript != null && _noteScript.Group != null ? _noteScript.Group : c.GetComponent<CanvasGroup>();

                    Vector3 notePos = new Vector3(68.6f, -11.42f, -122.8f);
                    if (_noteScript != null)
                    {
                        notePos = _noteScript.transform.position + new Vector3(0f, 0.03f, 0f);
                        foreach (var r in _noteScript.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                        foreach (var col in _noteScript.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                    }

                    Quaternion noteRot = Quaternion.Euler(90f, 25f, 0f);
                    _notePaperProp = MakeWorldPaper(
                        c, cam, "NotePaperProp",
                        new Color(0.86f, 0.80f, 0.66f, 1f),
                        notePos, noteRot, 0.30f,
                        "NoteImage",
                        out var grab);
                    NoteProp = grab;
                    grab.OnGrabbed += () =>
                    {
                        if (_noteScript != null)
                        {
                            if (_noteScript.Sound != null) _noteScript.Sound.Play();
                            var steam = GameObject.Find("SteamObject")?.GetComponent<SteamScript>();
                            if (steam != null) steam.UnlockCheevo("read_note");
                        }
                    };
                    continue;
                }

                ConvertCanvasToWorldSpace(c, cam, 0.64f);

                if (n.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _interactiveWorldCanvases.Add(c);
                    AttachHeadFollowCanvas(c, 0.60f, 0f);
                }
                else if (n.IndexOf("Final", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("End", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    AttachHeadFollowCanvas(c, 0.64f, 0f);
                }
                else
                {
                    AttachHeadFollowCanvas(c, 0.62f, 0f);
                }
            }

            VRSettingsMenu.Setup(cam, _sceneName, null, null);
        }

        private void SetupGenericWorldCanvases(Canvas[] canvases, Camera cam)
        {
            foreach (var c in canvases)
            {
                if (c.renderMode == RenderMode.WorldSpace) continue;
                ConvertCanvasToWorldSpace(c, cam, 1.6f);
                AttachHeadFollowCanvas(c, 1.6f, 0f);
                _interactiveWorldCanvases.Add(c);
            }
        }

        private GameObject MakeWorldPaper(
            Canvas c, Camera cam, string propName, Color backingColor,
            Vector3 homePos, Quaternion homeRot, float targetLongestSideMeters,
            string preferredContentName,
            out VRGrabbableProp grabbable)
        {
            var prop = new GameObject(propName);

            c.renderMode = RenderMode.WorldSpace;
            if (cam != null) c.worldCamera = cam;
            var scaler = c.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            Canvas.ForceUpdateCanvases();

            var canvasRect = c.GetComponent<RectTransform>();
            RectTransform contentRect = null;

            if (!string.IsNullOrEmpty(preferredContentName))
            {
                foreach (var t in c.GetComponentsInChildren<RectTransform>(true))
                {
                    if (t.name.Equals(preferredContentName, StringComparison.OrdinalIgnoreCase))
                    {
                        contentRect = t;
                        break;
                    }
                }
            }

            if (contentRect == null)
            {
                float bestArea = 0f;
                foreach (var img in c.GetComponentsInChildren<Image>(true))
                {
                    if (img == null || !img.enabled) continue;
                    var rt = img.GetComponent<RectTransform>();
                    if (rt == null) continue;
                    bool isDimmerBackdrop = img.sprite == null && img.color.r < 0.15f && img.color.g < 0.15f && img.color.b < 0.15f &&
                                            rt.rect.width >= canvasRect.rect.width * 0.85f;
                    if (isDimmerBackdrop) continue;

                    float area = rt.rect.width * rt.rect.height;
                    if (area > bestArea)
                    {
                        bestArea = area;
                        contentRect = rt;
                    }
                }
            }

            if (contentRect == null)
            {
                var tmp = c.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (tmp != null) contentRect = tmp.GetComponent<RectTransform>();
            }
            if (contentRect == null) contentRect = canvasRect;

            foreach (var img in c.GetComponentsInChildren<Image>(true))
            {
                if (img == null || img.transform == contentRect || img.transform.IsChildOf(contentRect)) continue;
                var rt = img.GetComponent<RectTransform>();
                if (rt != null && (rt.rect.width > contentRect.rect.width * 1.15f || (img.sprite == null && img.color.a < 0.95f)))
                {
                    img.enabled = false;
                }
            }

            float contentW = Mathf.Max(contentRect.rect.width, 80f);
            float contentH = Mathf.Max(contentRect.rect.height, 80f);
            float scale = targetLongestSideMeters / Mathf.Max(contentW, contentH);
            float propW = contentW * scale;
            float propH = contentH * scale;

            Image noteImg = contentRect.GetComponent<Image>() ?? contentRect.GetComponentInChildren<Image>(true);
            Sprite noteSprite = noteImg != null ? noteImg.sprite : null;

            if (noteSprite != null && noteSprite.texture != null)
            {
                var mesh = MakeNoteQuad(propW, propH, noteSprite);
                _noteMesh = mesh;
                var meshGo = new GameObject("NoteMesh");
                meshGo.transform.SetParent(prop.transform, false);
                meshGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = meshGo.AddComponent<MeshRenderer>();

                Shader std = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Transparent/Cutout/Diffuse");
                var mat = new Material(std);
                _noteMat = mat;
                mat.mainTexture = noteSprite.texture;
                mat.color = noteImg.color;
                if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 1f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.25f);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.05f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetInt("_ZWrite", 1);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 2450;
                mr.sharedMaterial = mat;

                c.gameObject.SetActive(false);
                _noteGroup = null;
            }
            else
            {
                c.additionalShaderChannels |= AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
                c.transform.SetParent(prop.transform, false);
                c.transform.localRotation = Quaternion.identity;
                c.transform.localScale = new Vector3(scale, scale, scale);
                Vector3 contentCenterInCanvas = c.transform.InverseTransformPoint(contentRect.TransformPoint(contentRect.rect.center));
                c.transform.localPosition = new Vector3(-contentCenterInCanvas.x * scale, -contentCenterInCanvas.y * scale, 0f);
                var cg = c.GetComponent<CanvasGroup>();
                if (cg != null) cg.alpha = 1f;
            }

            grabbable = prop.AddComponent<VRGrabbableProp>();
            grabbable.Initialize(propName, homePos, homeRot, new Vector3(propW + 0.006f, propH + 0.006f, 0.004f));
            SetLayerRecursive(prop, 0);

            return prop;
        }

        private static Mesh MakeNoteQuad(float w, float h, Sprite sprite)
        {
            float hw = w * 0.5f;
            float hh = h * 0.5f;

            Rect tr = sprite.textureRect;
            float tw = sprite.texture.width;
            float th = sprite.texture.height;
            float u0 = tr.xMin / tw;
            float u1 = tr.xMax / tw;
            float v0 = tr.yMin / th;
            float v1 = tr.yMax / th;

            var mesh = new Mesh { name = "LitNoteQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-hw, -hh, -0.0005f),
                new Vector3(-hw,  hh, -0.0005f),
                new Vector3( hw,  hh, -0.0005f),
                new Vector3( hw, -hh, -0.0005f),
                new Vector3(-hw, -hh,  0.0005f),
                new Vector3(-hw,  hh,  0.0005f),
                new Vector3( hw,  hh,  0.0005f),
                new Vector3( hw, -hh,  0.0005f),
            };
            mesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back,
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward
            };
            mesh.uv = new[]
            {
                new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0),
                new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1), new Vector2(u0, v0)
            };
            mesh.triangles = new[]
            {
                0, 1, 2, 0, 2, 3,
                4, 6, 5, 4, 7, 6
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static void SetLayerRecursive(GameObject obj, int layer)
        {
            if (obj == null) return;
            obj.layer = layer;
            foreach (Transform child in obj.transform) SetLayerRecursive(child.gameObject, layer);
        }

        private void ConvertCanvasToWorldSpace(Canvas c, Camera cam, float targetWorldWidth)
        {
            c.renderMode = RenderMode.WorldSpace;
            if (cam != null) c.worldCamera = cam;

            var scaler = c.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            var rt = c.GetComponent<RectTransform>();
            Vector2 size = rt.sizeDelta;
            if (size.x < 10f || size.y < 10f)
            {
                size = new Vector2(1280f, 720f);
                rt.sizeDelta = size;
            }

            float scale = targetWorldWidth / size.x;
            rt.localScale = new Vector3(scale, scale, scale);
        }

        private void AttachHeadFollowCanvas(Canvas c, float distance, float verticalOffset)
        {
            if (VRRig.Instance == null || VRRig.Instance.MainCamera == null) return;
            c.transform.SetParent(VRRig.Instance.MainCamera.transform, false);
            c.transform.localPosition = new Vector3(0f, verticalOffset, distance);
            c.transform.localRotation = Quaternion.identity;
        }

        private void LateUpdate()
        {
            if (_noteGroup != null && _noteGroup.alpha < 0.99f)
            {
                _noteGroup.alpha = 1f;
            }

            if (_isLazyFollowAnchor && MenuAnchor != null && !VRStartupCalibration.IsActive &&
                VRRig.Instance != null && VRRig.Instance.MainCamera != null)
            {
                Transform camT = VRRig.Instance.MainCamera.transform;
                float headYaw = VRRig.GetFlatYaw(camT);

                if (!_hasMenuAnchorPose)
                {
                    _menuAnchorYaw = headYaw;
                    _menuTargetYaw = headYaw;
                    MenuAnchor.position = camT.position;
                    MenuAnchor.rotation = Quaternion.Euler(0f, headYaw, 0f);
                    _hasMenuAnchorPose = true;
                }
                else
                {
                    float dt = Time.unscaledDeltaTime;
                    if (Mathf.Abs(Mathf.DeltaAngle(_menuTargetYaw, headYaw)) > 34f)
                    {
                        _menuTargetYaw = headYaw;
                    }
                    _menuAnchorYaw = Mathf.LerpAngle(_menuAnchorYaw, _menuTargetYaw, 1f - Mathf.Exp(-5.0f * dt));
                    MenuAnchor.position = Vector3.Lerp(MenuAnchor.position, camT.position, 1f - Mathf.Exp(-7.0f * dt));
                    MenuAnchor.rotation = Quaternion.Euler(0f, _menuAnchorYaw, 0f);
                }
            }
        }

        public static void RegisterInteractiveCanvas(Canvas canvas)
        {
            if (Instance == null || canvas == null) return;
            if (!Instance._interactiveWorldCanvases.Contains(canvas))
            {
                Instance._interactiveWorldCanvases.Add(canvas);
            }
            Instance._selectableCache.Remove(canvas);
        }

        public static void UnregisterInteractiveCanvas(Canvas canvas)
        {
            if (Instance == null || canvas == null) return;
            Instance._interactiveWorldCanvases.Remove(canvas);
            Instance._selectableCache.Remove(canvas);
        }

        public static void InvalidateSelectableCache(Canvas canvas)
        {
            if (Instance == null || canvas == null) return;
            Instance._selectableCache.Remove(canvas);
        }

        public static bool ShouldShowLaser()
        {
            if (Instance == null) return false;

            if (Instance._sceneName == "Menu")
                return true;

            if (VRSettingsMenu.IsOpen)
                return true;

            if (VRRig.Instance != null && VRRig.Instance.Interact != null &&
                VRRig.Instance.Interact.ExitPrompt != null && VRRig.Instance.Interact.ExitPrompt.alpha >= 0.99f)
                return true;

            return false;
        }

        public static bool RaycastWorldCanvases(Vector3 origin, Vector3 dir, float maxDist, out Vector3 hitPoint, out GameObject hitUIObject)
        {
            hitPoint = origin + dir * maxDist;
            hitUIObject = null;

            if (Instance == null) return false;
            Ray ray = new Ray(origin, dir);

            float closestDist = maxDist;
            bool found = false;
            bool calibrationModal = VRStartupCalibration.IsActive;
            bool controlsModal = !calibrationModal && VRSettingsMenu.IsControlsOpen;
            bool settingsModal = !calibrationModal && !controlsModal && VRSettingsMenu.IsOpen;

            foreach (var canvas in Instance._interactiveWorldCanvases)
            {
                if (canvas == null || !canvas.isActiveAndEnabled) continue;
                if (calibrationModal && !canvas.name.StartsWith("VRCalibration_", StringComparison.Ordinal)) continue;
                if (controlsModal && !canvas.name.StartsWith("VRControls_", StringComparison.Ordinal)) continue;
                if (settingsModal && !canvas.name.StartsWith("VRSettings_", StringComparison.Ordinal)) continue;

                var cg = canvas.GetComponent<CanvasGroup>();
                if (cg != null && (cg.alpha < 0.05f || !cg.blocksRaycasts)) continue;

                var canvasRect = canvas.GetComponent<RectTransform>();
                if (canvasRect == null) continue;

                Plane plane = new Plane(canvas.transform.forward, canvas.transform.position);
                if (!plane.Raycast(ray, out float enter) || enter <= 0f || enter >= closestDist) continue;

                Vector3 worldHit = ray.GetPoint(enter);
                Vector3 localInCanvas = canvas.transform.InverseTransformPoint(worldHit);
                if (!canvasRect.rect.Contains(new Vector2(localInCanvas.x, localInCanvas.y))) continue;

                GameObject bestSelectable = Instance.FindSelectableUnderPoint(canvas, worldHit);
                closestDist = enter;
                hitPoint = worldHit;
                hitUIObject = bestSelectable;
                found = true;
            }

            return found;
        }

        private GameObject FindSelectableUnderPoint(Canvas canvas, Vector3 worldPoint)
        {
            if (!_selectableCache.TryGetValue(canvas, out var selectables) || selectables == null)
            {
                selectables = canvas.GetComponentsInChildren<Selectable>(true);
                _selectableCache[canvas] = selectables;
            }

            GameObject best = null;
            int bestHierarchyDepth = -1;

            for (int i = 0; i < selectables.Length; i++)
            {
                var sel = selectables[i];
                if (sel == null || !sel.IsActive() || !sel.interactable) continue;

                bool blocked = false;
                Transform t = sel.transform;
                while (t != null)
                {
                    var cg = t.GetComponent<CanvasGroup>();
                    if (cg != null && (cg.alpha < 0.05f || !cg.interactable))
                    {
                        blocked = true;
                        break;
                    }
                    t = t.parent;
                }
                if (blocked) continue;

                var rt = sel.GetComponent<RectTransform>();
                bool hit = false;
                if (rt != null)
                {
                    Vector3 local = rt.InverseTransformPoint(worldPoint);
                    hit = rt.rect.Contains(new Vector2(local.x, local.y));
                }
                if (!hit && sel.targetGraphic != null && sel.targetGraphic.rectTransform != null)
                {
                    var grt = sel.targetGraphic.rectTransform;
                    Vector3 glocal = grt.InverseTransformPoint(worldPoint);
                    hit = grt.rect.Contains(new Vector2(glocal.x, glocal.y));
                }
                if (hit)
                {
                    int depth = GetDepth(sel.transform);
                    if (depth >= bestHierarchyDepth)
                    {
                        bestHierarchyDepth = depth;
                        best = sel.gameObject;
                    }
                }
            }

            return best;
        }

        private static int GetDepth(Transform t)
        {
            int d = 0;
            while (t != null)
            {
                d++;
                t = t.parent;
            }
            return d;
        }

        private void OnDestroy()
        {
            if (_notePaperProp != null) Destroy(_notePaperProp);
            if (_noteMesh != null) Destroy(_noteMesh);
            if (_noteMat != null) Destroy(_noteMat);
            if (Instance == this) Instance = null;
        }
    }
}
