using System;
using IronLungVR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronLungVR.UI
{
    public class VRKeyboardKey : MonoBehaviour
    {
        public string Label { get; private set; }
        public Transform KeyboardRoot { get; private set; }
        private Action _onPress;
        private Material _mat;
        private Color _baseColor;
        private Color _hoverColor;
        private Color _pressedColor;
        private Vector3 _restLocalPos;
        private float _pressAnimTimer;
        private bool _isHighlighted;

        public void Setup(string label, Color baseColor, Transform keyboardRoot, Shader keyShader, Action onPress)
        {
            Label = label;
            KeyboardRoot = keyboardRoot;
            _baseColor = baseColor;
            _hoverColor = Color.Lerp(baseColor, new Color(0.85f, 1f, 0.80f, 1f), 0.55f);
            _pressedColor = new Color(0.95f, 0.72f, 0.35f, 1f);
            _onPress = onPress;
            _restLocalPos = transform.localPosition;

            var rend = GetComponent<Renderer>();
            if (rend != null && keyShader != null)
            {
                _mat = new Material(keyShader) { color = _baseColor };
                rend.sharedMaterial = _mat;
            }
        }

        public void SetHighlighted(bool highlighted)
        {
            if (_isHighlighted == highlighted) return;
            _isHighlighted = highlighted;
            if (_pressAnimTimer <= 0f)
            {
                ApplyColor(_isHighlighted ? _hoverColor : _baseColor);
            }
        }

        public void Press()
        {
            _pressAnimTimer = 0.12f;
            transform.localPosition = _restLocalPos + new Vector3(0f, 0f, 0.007f);
            ApplyColor(_pressedColor);
            _onPress?.Invoke();
        }

        private void Update()
        {
            if (_pressAnimTimer > 0f)
            {
                _pressAnimTimer -= Time.unscaledDeltaTime;
                if (_pressAnimTimer <= 0f)
                {
                    transform.localPosition = _restLocalPos;
                    ApplyColor(_isHighlighted ? _hoverColor : _baseColor);
                }
            }
        }

        private void ApplyColor(Color c)
        {
            if (_mat != null) _mat.color = c;
        }

        private void OnDestroy()
        {
            if (_mat != null) Destroy(_mat);
        }
    }

    public class DiegeticTerminal : MonoBehaviour
    {
        public static DiegeticTerminal Instance { get; private set; }

        public bool IsPlayerNearTerminal { get; private set; }

        private TerminalScript _terminal;
        private Canvas _terminalCanvas;
        private CanvasGroup _terminalGroup;
        private GameObject _keyboardRoot;
        private Material _frameMat;
        private Shader _keyShader;
        private TMP_FontAsset _keyFont;
        private AudioSource _keyClickAudio;
        private AudioClip _keyClickClip;
        private Vector3 _terminalAnchorPos;
        private readonly System.Collections.Generic.List<VRKeyboardKey> _allKeys = new System.Collections.Generic.List<VRKeyboardKey>();

        public Transform KeyboardTransform => _keyboardRoot != null ? _keyboardRoot.transform : null;
        public System.Collections.Generic.IReadOnlyList<VRKeyboardKey> AllKeys => _allKeys;

        public static void Setup(Canvas terminalCanvas, TerminalScript terminalScript)
        {
            if (terminalCanvas == null || terminalScript == null) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("IronLungVR_DiegeticTerminal");
            Instance = go.AddComponent<DiegeticTerminal>();
            Instance.Initialize(terminalCanvas, terminalScript);
        }

        private void Initialize(Canvas terminalCanvas, TerminalScript terminalScript)
        {
            _terminalCanvas = terminalCanvas;
            _terminal = terminalScript;
            _terminalGroup = terminalCanvas.GetComponent<CanvasGroup>();

            _terminalCanvas.renderMode = RenderMode.WorldSpace;
            if (VRRig.Instance != null && VRRig.Instance.MainCamera != null)
                _terminalCanvas.worldCamera = VRRig.Instance.MainCamera;

            var scaler = _terminalCanvas.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.enabled = false;

            VRUIManager.SetLayerRecursive(_terminalCanvas.gameObject, 0);

            Canvas.ForceUpdateCanvases();

            MeshRenderer termMR = null;
            var terminalObj = GameObject.Find("Terminal");
            if (terminalObj != null) termMR = terminalObj.GetComponent<MeshRenderer>();
            if (termMR == null)
            {
                foreach (var r in FindObjectsOfType<MeshRenderer>())
                {
                    if (r != null && r.name == "Terminal")
                    {
                        termMR = r;
                        break;
                    }
                }
            }

            Bounds tb = termMR != null
                ? termMR.bounds
                : new Bounds(new Vector3(67.9f, -10.0f, -122.0f), new Vector3(0.98f, 0.90f, 0.70f));

            Vector3 screenPos = new Vector3(
                tb.center.x,
                tb.max.y - tb.size.y * 0.405f,
                tb.min.z + 0.335f);
            _terminalAnchorPos = screenPos;

            Quaternion screenRot = Quaternion.Euler(352.5f, 0f, 0f);

            RectTransform canvasRect = _terminalCanvas.GetComponent<RectTransform>();
            RectTransform contentRect = FindTerminalContentRect(canvasRect);
            float contentW = Mathf.Max(contentRect.rect.width, 100f);
            float contentH = Mathf.Max(contentRect.rect.height, 100f);

            float targetW = Mathf.Clamp(tb.size.x * 0.90f, 0.78f, 0.92f);
            float targetH = Mathf.Clamp(tb.size.y * 0.68f, 0.54f, 0.66f);
            float scaleX = targetW / contentW;
            float scaleY = targetH / contentH;

            _terminalCanvas.transform.rotation = screenRot;
            _terminalCanvas.transform.localScale = new Vector3(scaleX, scaleY, scaleX);

            _terminalCanvas.transform.position = screenPos;
            Vector3 currentContentWorldCenter = contentRect.TransformPoint(contentRect.rect.center);
            _terminalCanvas.transform.position += (screenPos - currentContentWorldCenter);

            if (_terminal.Text != null && _terminal.Text.fontSize < 36f)
                _terminal.Text.fontSize *= 1.35f;
            if (_terminal.Console != null && _terminal.Console.fontSize < 36f)
                _terminal.Console.fontSize *= 1.35f;

            // i miss having an engine so bad i had to be in and out like ten times to get this angle right fml
            Vector3 kbPos = new Vector3(
                tb.center.x,
                tb.min.y + 0.115f,
                tb.min.z + 0.214f);
            Quaternion kbRot = Quaternion.Euler(60f, 0f, 0f);

            BuildVRKeyboard(kbPos, kbRot);

            if (_terminalGroup != null) _terminalGroup.alpha = 1f;
            _terminal.ClearText();
            _terminal.ClearConsole();
        }

        private static RectTransform FindTerminalContentRect(RectTransform canvasRect)
        {
            RectTransform bestPanel = null;
            float bestArea = 0f;
            foreach (var img in canvasRect.GetComponentsInChildren<Image>(true))
            {
                if (img == null || !img.enabled) continue;
                var rt = img.GetComponent<RectTransform>();
                if (rt == null || rt == canvasRect) continue;
                float area = rt.rect.width * rt.rect.height;
                if (area > bestArea)
                {
                    bestArea = area;
                    bestPanel = rt;
                }
            }
            if (bestPanel != null) return bestPanel;
            return canvasRect;
        }

        private void BuildVRKeyboard(Vector3 kbPos, Quaternion kbRot)
        {
            _allKeys.Clear();
            _keyboardRoot = new GameObject("IronLungVR_TerminalKeyboard");
            _keyboardRoot.transform.position = kbPos;
            _keyboardRoot.transform.rotation = kbRot;

            _keyboardRoot.transform.localScale = Vector3.one;

            _keyClickAudio = _keyboardRoot.AddComponent<AudioSource>();
            _keyClickAudio.spatialBlend = 1f;
            _keyClickAudio.minDistance = 0.2f;
            _keyClickAudio.maxDistance = 3.5f;
            _keyClickAudio.volume = 0.45f;
            _keyClickAudio.playOnAwake = false;
            _keyClickClip = CreateMechanicalClickClip();

            var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
            frame.name = "KeyboardFrame";
            frame.transform.SetParent(_keyboardRoot.transform, false);
            frame.transform.localScale = new Vector3(0.86f, 0.305f, 0.010f);
            frame.transform.localPosition = new Vector3(0f, 0f, 0.008f);
            Destroy(frame.GetComponent<Collider>());
            _keyShader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");
            _keyFont = _terminal.Console?.font ?? _terminal.Text?.font ?? TMP_Settings.defaultFontAsset;
            var frameRend = frame.GetComponent<Renderer>();
            if (frameRend != null && _keyShader != null)
            {
                _frameMat = new Material(_keyShader) { color = new Color(0.06f, 0.09f, 0.08f, 1f) };
                frameRend.sharedMaterial = _frameMat;
            }

            Color subGreenKey = new Color(0.11f, 0.23f, 0.20f, 1f);
            Color subRedEnter = new Color(0.44f, 0.14f, 0.14f, 1f);
            Color subAmberKey = new Color(0.30f, 0.21f, 0.13f, 1f);

            float keyW = 0.064f;
            float keyH = 0.048f;
            float spacingX = 0.072f;
            float spacingY = 0.056f;
            float leftEdge = -0.370f;
            float startY = 0.112f;

            string[] rows =
            {
                "1234567890",
                "QWERTYUIOP",
                "ASDFGHJKL",
                "ZXCVBNM"
            };
            float[] rowStagger = { 0.00f, 0.32f, 0.56f, 0.92f };

            for (int r = 0; r < rows.Length; r++)
            {
                string row = rows[r];
                float y = startY - r * spacingY;
                float x0 = leftEdge + rowStagger[r] * spacingX;

                for (int c = 0; c < row.Length; c++)
                {
                    char ch = row[c];
                    float x = x0 + c * spacingX;
                    CreateKey(ch.ToString(), new Vector3(x, y, 0f), new Vector3(keyW, keyH, 0.012f),
                        subGreenKey, () => TypeChar(char.ToLower(ch)));
                }
            }

            CreateKey("BKSP", new Vector3(leftEdge + 10.35f * spacingX, startY, 0f), new Vector3(0.105f, keyH, 0.012f),
                subAmberKey, DoBackspace);
            CreateKey("ENTER", new Vector3(leftEdge + 10.12f * spacingX, startY - 2f * spacingY, 0f), new Vector3(0.132f, keyH, 0.012f),
                subRedEnter, DoEnter);

            float bottomY = startY - 4f * spacingY;
            CreateKey("CLR", new Vector3(-0.315f, bottomY, 0f), new Vector3(0.118f, keyH, 0.012f),
                subAmberKey, DoClear);
            CreateKey("SPACE", new Vector3(0.020f, bottomY, 0f), new Vector3(0.420f, keyH, 0.012f),
                subGreenKey, () => TypeChar(' '));
        }

        private void CreateKey(string label, Vector3 localPos, Vector3 size, Color color, Action onPress)
        {
            var keyObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            keyObj.name = "VRKey_" + label;
            keyObj.transform.SetParent(_keyboardRoot.transform, false);
            keyObj.transform.localPosition = localPos;
            keyObj.transform.localScale = size;

            var col = keyObj.GetComponent<BoxCollider>();
            if (col != null)
            {
                col.isTrigger = true;
                col.size = new Vector3(0.84f, 0.84f, 1.0f);
            }

            var keyComp = keyObj.AddComponent<VRKeyboardKey>();
            keyComp.Setup(label, color, _keyboardRoot.transform, _keyShader, () =>
            {
                PlayKeyClick();
                onPress?.Invoke();
            });
            _allKeys.Add(keyComp);

            var textGo = new GameObject("Label");
            textGo.transform.SetParent(keyObj.transform, false);
            textGo.transform.localPosition = new Vector3(0f, 0f, -0.58f);
            textGo.transform.localRotation = Quaternion.identity;
            textGo.transform.localScale = new Vector3(1f / size.x, 1f / size.y, 1f / size.z);

            var tmp = textGo.AddComponent<TextMeshPro>();
            if (_keyFont != null) tmp.font = _keyFont;
            tmp.text = label;
            tmp.fontSize = label.Length > 1 ? 0.16f : 0.26f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(0.84f, 0.96f, 0.86f, 1f);
            tmp.rectTransform.sizeDelta = new Vector2(size.x, size.y);
        }

        private void Update()
        {
            if (_terminal == null) return;

            if (_terminalGroup != null && _terminalGroup.alpha < 0.99f)
            {
                _terminalGroup.alpha = 1f;
            }

            if (VRRig.Instance != null && VRRig.Instance.MainCamera != null)
            {
                float dist = Vector3.Distance(VRRig.Instance.MainCamera.transform.position, _terminalAnchorPos);
                IsPlayerNearTerminal = dist < 1.35f;
                if (_terminal.CanType) _terminal.CanType = false;

                if (IsPlayerNearTerminal)
                {
                    _terminal.GetInput();
                }
            }
        }

        private void TypeChar(char c)
        {
            if (_terminal == null || _terminal.Console == null) return;
            string txt = _terminal.Console.text;
            if (txt.Length >= 1 && txt.EndsWith("_"))
            {
                txt = txt.Substring(0, txt.Length - 1);
            }
            _terminal.Console.text = txt + c + "_";
        }

        private void DoBackspace()
        {
            if (_terminal == null || _terminal.Console == null) return;
            if (_terminal.Console.text.Length > "query>_".Length)
            {
                _terminal.Console.text = _terminal.Console.text.Substring(0, _terminal.Console.text.Length - 2) + "_";
            }
        }

        private void DoClear()
        {
            if (_terminal == null) return;
            _terminal.ClearText();
            _terminal.ClearConsole();
        }

        private void DoEnter()
        {
            if (_terminal == null) return;
            _terminal.CheckQuery();
            _terminal.ClearConsole();
        }

        public void PlayKeyClick()
        {
            if (_keyClickAudio != null && _keyClickClip != null)
            {
                _keyClickAudio.pitch = UnityEngine.Random.Range(0.92f, 1.08f);
                _keyClickAudio.PlayOneShot(_keyClickClip);
            }
        }

        private static AudioClip CreateMechanicalClickClip()
        {
            const int sampleRate = 22050;
            int samples = sampleRate / 40;
            var data = new float[samples];
            var rng = new System.Random(1337);
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float env = Mathf.Exp(-t * 10f);
                float click = Mathf.Sin(2f * Mathf.PI * 1150f * (i / (float)sampleRate)) * 0.5f;
                float noise = ((float)rng.NextDouble() * 2f - 1f) * 0.5f;
                data[i] = (click + noise) * env * 0.6f;
            }
            var clip = AudioClip.Create("VRKeyClick", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void OnDestroy()
        {
            if (_keyClickClip != null) Destroy(_keyClickClip);
            if (_frameMat != null) Destroy(_frameMat);
            if (_keyboardRoot != null) Destroy(_keyboardRoot);
            if (Instance == this) Instance = null;
        }
    }
}
