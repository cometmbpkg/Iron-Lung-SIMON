using IronLungVR.Interactions;
using IronLungVR.UI;
using UnityEngine;

namespace IronLungVR.VR
{
    public class VRHeadClipGuard : MonoBehaviour
    {
        public static VRHeadClipGuard Instance { get; private set; }

        private VRRig _rig;
        private CharacterController _playerCC;
        private float _currentAlpha;

        private static readonly Collider[] _overlapBuf = new Collider[24];
        private static readonly RaycastHit[] _rayBuf = new RaycastHit[16];
        private static readonly Vector3[] _radialDirs =
        {
            Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up, Vector3.down,
            new Vector3(0.707f, 0f, 0.707f), new Vector3(-0.707f, 0f, 0.707f),
            new Vector3(0.707f, 0f, -0.707f), new Vector3(-0.707f, 0f, -0.707f),
            new Vector3(0f, 0.707f, 0.707f), new Vector3(0f, 0.707f, -0.707f)
        };

        private static readonly string[] IgnoredClipKeywords =
        {
            "pipe", "tube", "wire", "cable", "hose", "valve", "rail", "rib", "strut",
            "bar", "handle", "gauge", "lamp", "bulb", "desk", "table", "console",
            "monitor", "screen", "terminal", "shelf", "chair", "box", "crate"
        };

        public static void Setup(VRRig rig)
        {
            if (rig == null || !rig.IsMainScene) return;
            if (Instance != null) Destroy(Instance.gameObject);

            var go = new GameObject("IronLungVR_HeadClipGuard");
            Instance = go.AddComponent<VRHeadClipGuard>();
            Instance._rig = rig;
            if (rig.PlayerController != null)
            {
                Instance._playerCC = rig.PlayerController.GetComponent<CharacterController>();
            }
        }

        private void LateUpdate()
        {
            var fade = VRFadeOverlay.Instance;
            if (fade == null) return;

            if (!Plugin.HeadClipProtection.Value || _rig == null || !_rig.IsMainScene ||
                _rig.MainCamera == null || _rig.PlayerController == null)
            {
                if (_currentAlpha > 0.001f)
                {
                    _currentAlpha = 0f;
                    fade.SetHeadClipAlpha(0f);
                }
                return;
            }

            float targetAlpha = ComputeHeadClipAlpha();
            float speed = targetAlpha > _currentAlpha ? 16f : 11f;
            _currentAlpha = Mathf.MoveTowards(_currentAlpha, targetAlpha, Time.unscaledDeltaTime * speed);
            fade.SetHeadClipAlpha(_currentAlpha);
        }

        private float ComputeHeadClipAlpha()
        {
            Vector3 headPos = _rig.MainCamera.transform.position;
            Vector3 playerPos = _rig.PlayerController.transform.position;
            Vector3 safeAnchor = new Vector3(playerPos.x, headPos.y, playerPos.z);

            float maxAlpha = 0f;

            Vector3 toHead = headPos - safeAnchor;
            float dist = toHead.magnitude;
            if (dist > 0.05f)
            {
                Vector3 dir = toHead / dist;
                int hitCount = Physics.SphereCastNonAlloc(safeAnchor, 0.012f, dir, _rayBuf, dist, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hitCount; i++)
                {
                    var hit = _rayBuf[i];
                    if (ShouldIgnoreCollider(hit.collider, headPos.y)) continue;

                    float pen = dist - hit.distance;
                    if (pen > 0.060f)
                    {
                        float a = Mathf.InverseLerp(0.060f, 0.140f, pen);
                        if (a > maxAlpha) maxAlpha = a;
                    }
                }
            }

            if (maxAlpha < 0.99f)
            {
                int overlapCount = Physics.OverlapSphereNonAlloc(headPos, 0.020f, _overlapBuf, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < overlapCount; i++)
                {
                    var col = _overlapBuf[i];
                    if (ShouldIgnoreCollider(col, headPos.y)) continue;

                    if (col is MeshCollider mc && !mc.convex) continue;

                    Vector3 closest = col.ClosestPoint(headPos);
                    float d = Vector3.Distance(headPos, closest);

                    if (d < 0.016f)
                    {
                        float a = Mathf.InverseLerp(0.016f, 0.004f, d);
                        if (a > maxAlpha) maxAlpha = a;
                    }
                }
            }

            if (maxAlpha < 0.99f)
            {
                for (int r = 0; r < _radialDirs.Length; r++)
                {
                    int rCount = Physics.RaycastNonAlloc(headPos, _radialDirs[r], _rayBuf, 0.020f, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < rCount; i++)
                    {
                        var hit = _rayBuf[i];
                        if (ShouldIgnoreCollider(hit.collider, headPos.y)) continue;
                        if (hit.distance < 0.016f)
                        {
                            float a = Mathf.InverseLerp(0.016f, 0.004f, hit.distance);
                            if (a > maxAlpha) maxAlpha = a;
                        }
                    }
                }
            }

            return Mathf.Clamp01(maxAlpha);
        }

        private bool ShouldIgnoreCollider(Collider col, float headY)
        {
            if (col == null || !col.enabled || col.isTrigger) return true;
            if (col == _playerCC) return true;

            Transform t = col.transform;
            if (_rig.PlayerController != null && t.IsChildOf(_rig.PlayerController.transform)) return true;
            if (_rig.VROrigin != null && t.IsChildOf(_rig.VROrigin)) return true;
            if (_rig.FullBodyAvatar != null && t.IsChildOf(_rig.FullBodyAvatar.transform)) return true;

            if (t.GetComponentInParent<VRGrabbableProp>() != null) return true;
            if (t.GetComponentInParent<VRKeyboardKey>() != null) return true;
            if (t.GetComponentInParent<ImportantObjectClass>() != null) return true;
            if (VRFireExtinguisher.Instance != null && VRFireExtinguisher.Instance.IsExtinguisherCollider(col)) return true;

            Bounds b = col.bounds;
            if (b.max.y < headY - 0.02f) return true;

            Vector3 sz = b.size;
            float secondAxis = sz.x + sz.y + sz.z - Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) - Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
            if (secondAxis < 0.45f) return true;

            string lower = col.gameObject.name.ToLowerInvariant();
            for (int i = 0; i < IgnoredClipKeywords.Length; i++)
            {
                if (lower.Contains(IgnoredClipKeywords[i])) return true;
            }

            return false;
        }

        private void OnDestroy()
        {
            VRFadeOverlay.Instance?.SetHeadClipAlpha(0f);
            if (Instance == this) Instance = null;
        }
    }
}
