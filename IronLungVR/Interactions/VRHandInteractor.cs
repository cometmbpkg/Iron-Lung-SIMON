using IronLungVR.UI;
using IronLungVR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace IronLungVR.Interactions
{
    public class VRHandInteractor : MonoBehaviour
    {
        public VRHandSide Side { get; private set; }
        public VRRig Rig { get; private set; }
        public Transform AimTransform { get; private set; }
        public bool IsHoldingExtinguisher => VRFireExtinguisher.Instance != null && VRFireExtinguisher.Instance.HoldingHand == this;
        public VRGrabbableProp HeldProp { get; private set; }

        private Transform _pokePoint;
        private GameObject _laserBeamObj;
        private RectTransform _laserBeamRect;
        private Image _laserBeamImage;
        private GameObject _laserDot;
        private Image _laserDotImage;
        private Image _laserDotOuterImage;

        private ImportantObjectClass _physicallyTouchedObj;
        private ImportantObjectClass _lastPhysicalTriggerObj;
        private VRGrabbableProp _hoveredProp;
        private float _nextConstantHapticTime;

        private GameObject _hoveredUIObject;
        private Slider _draggingSlider;
        private PointerEventData _cachedPointerData;
        private MapMarkerScript _hoveredMapMarker;
        private VRKeyboardKey _hoveredKey;
        private bool _keyPressLatched;
        private float _nextKeyPressAllowedTime;
        private static float _nextCameraButtonTime;

        private static readonly Collider[] _overlapBuffer = new Collider[32];
        private const float PhysicalTouchRadius = 0.065f;
        private const float GrabRadius = 0.13f;
        private const float LaserMaxDistance = 4.5f;

        public Vector3 PokeWorldPosition
        {
            get
            {
                if (Rig != null && Rig.FullBodyAvatar != null && Rig.FullBodyAvatar.TryGetFingertipWorldPos(Side, out Vector3 tipPos))
                    return tipPos;
                return _pokePoint != null ? _pokePoint.position : transform.position + transform.forward * 0.09f;
            }
        }
        public Vector3 AimOrigin => AimTransform != null ? AimTransform.position : PokeWorldPosition;
        public Vector3 AimDirection => AimTransform != null ? AimTransform.forward : transform.forward;

        public void Initialize(VRHandSide side, VRRig rig, Transform aimTransform)
        {
            Side = side;
            Rig = rig;
            AimTransform = aimTransform;

            var pokeGo = new GameObject("PokePoint");
            pokeGo.transform.SetParent(transform, false);
            pokeGo.transform.localPosition = new Vector3(0f, 0.01f, 0.095f);
            _pokePoint = pokeGo.transform;

            CreateLaserVisual();
        }

        public void ClearHeldProp(VRGrabbableProp prop)
        {
            if (HeldProp == prop) HeldProp = null;
        }

        public void SetVisualLayer(int layer)
        {
            if (_laserBeamObj != null) VRUIManager.SetLayerRecursive(_laserBeamObj, layer);
            if (_laserDot != null) VRUIManager.SetLayerRecursive(_laserDot, layer);
        }

        private void CreateLaserVisual()
        {
            _laserBeamObj = new GameObject("LaserBeamCanvas");
            var beamCanvas = _laserBeamObj.AddComponent<Canvas>();
            beamCanvas.renderMode = RenderMode.WorldSpace;
            beamCanvas.overrideSorting = true;
            beamCanvas.sortingOrder = 499;
            if (Rig != null && Rig.MainCamera != null) beamCanvas.worldCamera = Rig.MainCamera;

            _laserBeamRect = _laserBeamObj.GetComponent<RectTransform>();
            _laserBeamRect.sizeDelta = new Vector2(1f, 1f);
            _laserBeamRect.localScale = Vector3.one;

            var beamImgGo = new GameObject("BeamStrip");
            beamImgGo.transform.SetParent(_laserBeamObj.transform, false);
            _laserBeamImage = beamImgGo.AddComponent<Image>();
            _laserBeamImage.color = new Color(1f, 0.38f, 0.20f, 0.88f);
            _laserBeamImage.raycastTarget = false;
            var beamImgRt = beamImgGo.GetComponent<RectTransform>();
            beamImgRt.anchorMin = Vector2.zero;
            beamImgRt.anchorMax = Vector2.one;
            beamImgRt.offsetMin = Vector2.zero;
            beamImgRt.offsetMax = Vector2.zero;

            _laserBeamObj.SetActive(false);

            _laserDot = new GameObject("LaserReticleCanvas");
            var dotCanvas = _laserDot.AddComponent<Canvas>();
            dotCanvas.renderMode = RenderMode.WorldSpace;
            dotCanvas.overrideSorting = true;
            dotCanvas.sortingOrder = 500;
            if (Rig != null && Rig.MainCamera != null) dotCanvas.worldCamera = Rig.MainCamera;

            var dotCanvasRt = _laserDot.GetComponent<RectTransform>();
            dotCanvasRt.sizeDelta = new Vector2(32f, 32f);
            dotCanvasRt.localScale = Vector3.one * 0.0008f;

            var outerGo = new GameObject("OuterRing");
            outerGo.transform.SetParent(_laserDot.transform, false);
            _laserDotOuterImage = outerGo.AddComponent<Image>();
            _laserDotOuterImage.color = new Color(0.05f, 0.02f, 0.02f, 0.9f);
            _laserDotOuterImage.raycastTarget = false;
            var outerRt = outerGo.GetComponent<RectTransform>();
            outerRt.anchorMin = Vector2.zero;
            outerRt.anchorMax = Vector2.one;
            outerRt.offsetMin = Vector2.zero;
            outerRt.offsetMax = Vector2.zero;

            var innerGo = new GameObject("InnerDot");
            innerGo.transform.SetParent(_laserDot.transform, false);
            _laserDotImage = innerGo.AddComponent<Image>();
            _laserDotImage.color = new Color(1f, 0.45f, 0.25f, 1f);
            _laserDotImage.raycastTarget = false;
            var innerRt = innerGo.GetComponent<RectTransform>();
            innerRt.anchorMin = new Vector2(0.18f, 0.18f);
            innerRt.anchorMax = new Vector2(0.82f, 0.82f);
            innerRt.offsetMin = Vector2.zero;
            innerRt.offsetMax = Vector2.zero;

            _laserDot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_laserBeamObj != null) Destroy(_laserBeamObj);
            if (_laserDot != null) Destroy(_laserDot);
        }

        private void Update()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            var hand = VRInput.GetHand(Side);
            if (!hand.IsValid)
            {
                SetLaserVisible(false);
                return;
            }

            bool hitUI = UpdateWorldSpaceUI(hand);

            if (VRSettingsMenu.IsOpen)
            {
                if (IsHoldingExtinguisher) VRFireExtinguisher.Instance?.SetSpraying(false);
                return;
            }

            if (Rig.IsMainScene)
            {
                if (IsHoldingExtinguisher)
                {
                    UpdateHeldExtinguisher(hand);
                    SetLaserVisible(false);
                }
                else if (HeldProp != null)
                {
                    UpdateHeldProp(hand);
                    SetLaserVisible(false);
                }
                else
                {
                    UpdatePhysicalInteractions(hand, hitUI);
                }
            }
        }

        private void UpdateHeldProp(VRHandState hand)
        {
            bool shouldRelease = Plugin.ToggleGrip.Value
                ? (hand.GripDown || hand.SecondaryButtonDown)
                : (hand.GripUp || !hand.GripHeld);

            if (shouldRelease)
            {
                Vector3 worldVel = Rig.VROrigin != null ? Rig.VROrigin.TransformDirection(hand.Velocity) : hand.Velocity;
                Vector3 worldAngVel = Rig.VROrigin != null ? Rig.VROrigin.TransformDirection(hand.AngularVelocity) : hand.AngularVelocity;
                HeldProp.Release(worldVel, worldAngVel);
                HeldProp = null;
            }
        }

        private void UpdateHeldExtinguisher(VRHandState hand)
        {
            var ext = VRFireExtinguisher.Instance;
            if (ext == null) return;

            ext.SetSpraying(hand.TriggerHeld);

            bool shouldRelease = Plugin.ToggleGrip.Value
                ? (hand.GripDown || hand.SecondaryButtonDown)
                : (hand.GripUp || !hand.GripHeld);

            if (shouldRelease)
            {
                Vector3 worldVel = Rig.VROrigin != null ? Rig.VROrigin.TransformDirection(hand.Velocity) : hand.Velocity;
                Vector3 worldAngVel = Rig.VROrigin != null ? Rig.VROrigin.TransformDirection(hand.AngularVelocity) : hand.AngularVelocity;
                ext.ReleaseFromHand(worldVel, worldAngVel);
            }
        }

        private void UpdatePhysicalInteractions(VRHandState hand, bool hitUI)
        {
            if (Rig.Interact == null) return;

            if (Rig.PlayerEvent != null && Rig.PlayerEvent.MyData.DoingFirstPause) return;
            if (Rig.Interact.ExitPrompt != null && Rig.Interact.ExitPrompt.alpha >= 0.99f) return;

            var extInst = VRFireExtinguisher.Instance;
            if (extInst != null)
            {
                if (extInst.IsDropped && extInst.IsNearDroppedExtinguisher(transform.position, GrabRadius + 0.05f))
                {
                    if (hand.GripDown)
                    {
                        extInst.GrabFromWorld(this);
                        return;
                    }
                }
                else if (extInst.State == ExtinguisherMode.Held && extInst.HoldingHand != null && extInst.HoldingHand != this)
                {
                    if (hand.GripDown && Vector3.Distance(transform.position, extInst.HoldingHand.transform.position) <= 0.17f)
                    {
                        extInst.GrabFromWorld(this);
                        return;
                    }
                }
            }

            VRGrabbableProp nearProp = FindNearestGrabbableProp(transform.position, GrabRadius);
            if (nearProp != _hoveredProp)
            {
                _hoveredProp = nearProp;
                if (_hoveredProp != null) VRInput.SendHaptic(Side, 0.14f, 0.02f);
            }

            if (nearProp != null && hand.GripDown)
            {
                nearProp.Grab(this);
                HeldProp = nearProp;
                return;
            }

            ImportantObjectClass touched = FindNearestInteractableAtPoint(PokeWorldPosition, PhysicalTouchRadius);

            if (Plugin.PhysicalButtonPress.Value && touched != null)
            {
                if (touched is SubMovementButtonScript subBtn)
                {
                    if (_physicallyTouchedObj != touched)
                    {
                        VRInput.SendHaptic(Side, 0.45f, 0.04f);
                    }
                    touched.DoConstantInteraction();
                    _physicallyTouchedObj = touched;

                    if (Time.unscaledTime >= _nextConstantHapticTime)
                    {
                        float vib = VRSubmarineHaptics.Instance != null
                            ? VRSubmarineHaptics.Instance.GetConsoleButtonVibration(subBtn)
                            : 0.14f;
                        VRInput.SendHaptic(Side, vib, 0.045f);
                        _nextConstantHapticTime = Time.unscaledTime + 0.05f;
                    }
                    return;
                }
                else if (touched is CameraButtonScript camBtn)
                {
                    if (_lastPhysicalTriggerObj != touched && Time.unscaledTime >= _nextCameraButtonTime)
                    {
                        TryPressCameraButton(camBtn, 0.55f, 0.06f);
                        _lastPhysicalTriggerObj = touched;
                    }
                    _physicallyTouchedObj = touched;
                    return;
                }
                else if (touched is ExtinguisherManagerScript extMount)
                {
                    if (_physicallyTouchedObj != touched)
                    {
                        VRInput.SendHaptic(Side, 0.18f, 0.03f);
                    }
                    _physicallyTouchedObj = touched;

                    if (hand.GripDown)
                    {
                        VRFireExtinguisher.GrabFromMount(this, extMount);
                        VRInput.SendHaptic(Side, 0.5f, 0.07f);
                        return;
                    }
                }
            }
            else
            {
                _physicallyTouchedObj = null;
                _lastPhysicalTriggerObj = null;
            }

            if (!hitUI && Plugin.RemoteInteractRange.Value > 0.05f)
            {
                if (hand.GripDown && Physics.Raycast(AimOrigin, AimDirection, out RaycastHit propHit, Plugin.RemoteInteractRange.Value, ~0, QueryTriggerInteraction.Collide))
                {
                    if (extInst != null && extInst.IsColliderDroppedExtinguisher(propHit.collider))
                    {
                        extInst.GrabFromWorld(this);
                        return;
                    }
                    var prop = propHit.collider.GetComponent<VRGrabbableProp>() ?? propHit.collider.GetComponentInParent<VRGrabbableProp>();
                    if (prop != null)
                    {
                        prop.Grab(this, propHit.point);
                        HeldProp = prop;
                        return;
                    }
                }

                ImportantObjectClass aimed = RaycastInteractable(AimOrigin, AimDirection, Plugin.RemoteInteractRange.Value);
                if (aimed != null)
                {
                    if (aimed is ExtinguisherManagerScript extMount && hand.GripDown)
                    {
                        VRFireExtinguisher.GrabFromMount(this, extMount);
                        VRInput.SendHaptic(Side, 0.5f, 0.07f);
                        return;
                    }

                    if (aimed is CameraButtonScript aimedCamBtn && hand.TriggerDown && Time.unscaledTime >= _nextCameraButtonTime)
                    {
                        TryPressCameraButton(aimedCamBtn, 0.35f, 0.05f);
                    }
                    else if (aimed is SubMovementButtonScript aimedSubBtn && hand.TriggerHeld)
                    {
                        aimed.DoConstantInteraction();
                        if (Time.unscaledTime >= _nextConstantHapticTime)
                        {
                            float vib = VRSubmarineHaptics.Instance != null
                                ? VRSubmarineHaptics.Instance.GetConsoleButtonVibration(aimedSubBtn)
                                : 0.12f;
                            VRInput.SendHaptic(Side, vib, 0.04f);
                            _nextConstantHapticTime = Time.unscaledTime + 0.05f;
                        }
                    }
                }
            }
        }

        private void TryPressCameraButton(CameraButtonScript camBtn, float hapticAmp, float hapticDur)
        {
            if (camBtn == null) return;
            camBtn.DoInteraction();
            VRInput.SendHaptic(Side, hapticAmp, hapticDur);
            float cooldown = camBtn.TakePictureButton && camBtn.Comp != null
                ? Mathf.Max(camBtn.Comp.PictureDelay + 0.35f, 1.1f)
                : 0.35f;
            _nextCameraButtonTime = Time.unscaledTime + cooldown;
        }

        private VRGrabbableProp FindNearestGrabbableProp(Vector3 point, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(point, radius, _overlapBuffer, ~0, QueryTriggerInteraction.Collide);
            VRGrabbableProp best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                var col = _overlapBuffer[i];
                if (col == null) continue;
                var prop = col.GetComponent<VRGrabbableProp>() ?? col.GetComponentInParent<VRGrabbableProp>();
                if (prop == null || !prop.gameObject.activeInHierarchy) continue;

                float d = Vector3.SqrMagnitude(col.ClosestPoint(point) - point);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = prop;
                }
            }

            return best;
        }

        private ImportantObjectClass FindNearestInteractableAtPoint(Vector3 point, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(point, radius, _overlapBuffer, ~0, QueryTriggerInteraction.Collide);
            ImportantObjectClass best = null;
            float bestDist = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                var col = _overlapBuffer[i];
                if (col == null) continue;
                var obj = col.GetComponent<ImportantObjectClass>() ?? col.GetComponentInParent<ImportantObjectClass>();
                if (obj == null || obj is InteractScript || obj is TerminalComputerScript || obj is NoteScript) continue;
                if (!obj.gameObject.activeInHierarchy) continue;

                float d = Vector3.SqrMagnitude(col.ClosestPoint(point) - point);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = obj;
                }
            }

            return best;
        }

        private ImportantObjectClass RaycastInteractable(Vector3 origin, Vector3 direction, float maxDist)
        {
            if (Physics.Raycast(origin, direction, out RaycastHit hit, maxDist, ~0, QueryTriggerInteraction.Collide))
            {
                var obj = hit.collider.GetComponent<ImportantObjectClass>() ?? hit.collider.GetComponentInParent<ImportantObjectClass>();
                if (obj != null && !(obj is InteractScript) && !(obj is TerminalComputerScript) && !(obj is NoteScript))
                {
                    return obj;
                }
            }
            return null;
        }

        private bool UpdateWorldSpaceUI(VRHandState hand)
        {
            bool inIntroCutscene = Rig != null && Rig.PlayerEvent != null && Rig.PlayerEvent.MyData.DoingFirstPause;

            if (!inIntroCutscene && !VRSettingsMenu.IsOpen && HeldProp == null && !IsHoldingExtinguisher && DiegeticTerminal.Instance != null && DiegeticTerminal.Instance.KeyboardTransform != null)
            {
                if (UpdateTerminalKeyboardInteraction(hand))
                {
                    SetLaserVisible(false);
                    return true;
                }
            }
            else if (_hoveredKey != null)
            {
                _hoveredKey.SetHighlighted(false);
                _hoveredKey = null;
                _keyPressLatched = false;
            }

            if (!inIntroCutscene && !VRSettingsMenu.IsOpen && DiegeticMapClipboard.Instance != null && HeldProp != DiegeticMapClipboard.Instance.Grabbable && !IsHoldingExtinguisher)
            {
                var map = DiegeticMapClipboard.Instance;
                bool onMap = map.TryFingertipHover(PokeWorldPosition, out MapMarkerScript marker);
                if (!onMap && map.TryRayHover(AimOrigin, AimDirection, 0.85f, out marker))
                {
                    onMap = true;
                }

                if (onMap)
                {
                    if (_hoveredMapMarker != marker)
                    {
                        _hoveredMapMarker = marker;
                        map.SetHoverMarker(Side, _hoveredMapMarker);
                        if (_hoveredMapMarker != null)
                        {
                            VRInput.SendHaptic(Side, 0.14f, 0.02f);
                        }
                    }

                    if (_hoveredMapMarker != null && hand.TriggerDown)
                    {
                        map.TogglePinMarker(_hoveredMapMarker);
                        VRInput.SendHaptic(Side, 0.35f, 0.04f);
                    }

                    SetLaserVisible(false);
                    return true;
                }
                else if (_hoveredMapMarker != null)
                {
                    _hoveredMapMarker = null;
                    map.SetHoverMarker(Side, null);
                }
            }
            else if (_hoveredMapMarker != null && DiegeticMapClipboard.Instance != null)
            {
                _hoveredMapMarker = null;
                DiegeticMapClipboard.Instance.SetHoverMarker(Side, null);
            }

            bool shouldShowLaser = VRUIManager.ShouldShowLaser();
            if (!shouldShowLaser)
            {
                ClearUIHover();
                SetLaserVisible(false);
                return false;
            }

            Vector3 rayOrigin = AimOrigin;
            Vector3 rayDir = AimDirection;
            Vector3 hitPoint = rayOrigin + rayDir * LaserMaxDistance;
            bool hitSomething = false;

            if (VRUIManager.RaycastWorldCanvases(rayOrigin, rayDir, LaserMaxDistance, out Vector3 uiHitPoint, out GameObject uiTarget))
            {
                hitSomething = true;
                hitPoint = uiHitPoint;

                if (uiTarget != _hoveredUIObject)
                {
                    var ped = GetPointerData();
                    if (_hoveredUIObject != null && ped != null)
                        ExecuteEvents.Execute(_hoveredUIObject, ped, ExecuteEvents.pointerExitHandler);
                    _hoveredUIObject = uiTarget;
                    if (_hoveredUIObject != null && ped != null)
                    {
                        ExecuteEvents.Execute(_hoveredUIObject, ped, ExecuteEvents.pointerEnterHandler);
                        EventSystem.current.SetSelectedGameObject(_hoveredUIObject);
                        VRInput.SendHaptic(Side, 0.08f, 0.015f);
                    }
                }

                if (_hoveredUIObject != null)
                {
                    var slider = _hoveredUIObject.GetComponentInParent<Slider>();
                    if (hand.TriggerDown)
                    {
                        if (slider != null && slider.interactable)
                        {
                            _draggingSlider = slider;
                            UpdateSliderFromWorldPoint(slider, uiHitPoint);
                            VRInput.SendHaptic(Side, 0.2f, 0.03f);
                        }
                        else
                        {
                            var btn = _hoveredUIObject.GetComponentInParent<Button>();
                            if (btn != null && btn.interactable)
                            {
                                btn.onClick.Invoke();
                                VRInput.SendHaptic(Side, 0.35f, 0.04f);
                            }
                            else
                            {
                                var ped = GetPointerData();
                                if (ped != null)
                                {
                                    ped.button = PointerEventData.InputButton.Left;
                                    ExecuteEvents.ExecuteHierarchy(_hoveredUIObject, ped, ExecuteEvents.pointerClickHandler);
                                }
                                VRInput.SendHaptic(Side, 0.3f, 0.04f);
                            }
                        }
                    }
                }
            }
            else
            {
                ClearUIHover();
            }

            if (_draggingSlider != null)
            {
                if (hand.TriggerHeld)
                {
                    var rt = _draggingSlider.GetComponent<RectTransform>();
                    Plane plane = new Plane(rt.forward, rt.position);
                    Ray r = new Ray(rayOrigin, rayDir);
                    if (plane.Raycast(r, out float enter) && enter > 0f && enter < LaserMaxDistance)
                    {
                        hitPoint = r.GetPoint(enter);
                        hitSomething = true;
                        UpdateSliderFromWorldPoint(_draggingSlider, hitPoint);
                    }
                }
                else
                {
                    _draggingSlider = null;
                }
            }

            Vector3 displayEnd = hitSomething ? (hitPoint - rayDir * 0.015f) : hitPoint;
            UpdateLaserVisual(rayOrigin, displayEnd, hitSomething || shouldShowLaser, _hoveredUIObject != null);
            return hitSomething;
        }

        private bool UpdateTerminalKeyboardInteraction(VRHandState hand)
        {
            var term = DiegeticTerminal.Instance;
            Transform kb = term.KeyboardTransform;
            if (kb == null) return false;

            Vector3 localFinger = kb.InverseTransformPoint(PokeWorldPosition);

            if (Mathf.Abs(localFinger.x) > 0.52f || Mathf.Abs(localFinger.y) > 0.24f || localFinger.z < -0.09f || localFinger.z > 0.06f)
            {
                if (_hoveredKey != null)
                {
                    _hoveredKey.SetHighlighted(false);
                    _hoveredKey = null;
                }
                _keyPressLatched = false;
                return false;
            }

            if (_keyPressLatched && localFinger.z < -0.018f)
            {
                _keyPressLatched = false;
            }

            VRKeyboardKey bestKey = null;
            float bestDistSq = float.MaxValue;
            var keys = term.AllKeys;
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                if (k == null || !k.gameObject.activeInHierarchy) continue;

                Vector3 kp = k.transform.localPosition;
                Vector3 ks = k.transform.localScale;

                float halfW = ks.x * 0.46f;
                float halfH = ks.y * 0.46f;
                float dx = localFinger.x - kp.x;
                float dy = localFinger.y - kp.y;
                if (Mathf.Abs(dx) <= halfW && Mathf.Abs(dy) <= halfH)
                {
                    float dSq = dx * dx + dy * dy;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestKey = k;
                    }
                }
            }

            if (bestKey != _hoveredKey)
            {
                if (_hoveredKey != null) _hoveredKey.SetHighlighted(false);
                _hoveredKey = bestKey;
                if (_hoveredKey != null)
                {
                    _hoveredKey.SetHighlighted(true);
                    VRInput.SendHaptic(Side, 0.06f, 0.012f);
                }
            }

            if (_hoveredKey != null && Time.unscaledTime >= _nextKeyPressAllowedTime)
            {
                bool pushedIn = !_keyPressLatched && localFinger.z >= -0.004f;
                bool triggerTap = hand.TriggerDown;

                if (pushedIn || triggerTap)
                {
                    _hoveredKey.Press();
                    VRInput.SendHaptic(Side, 0.35f, 0.032f);
                    _nextKeyPressAllowedTime = Time.unscaledTime + 0.16f;
                    if (pushedIn) _keyPressLatched = true;
                }
            }

            return true;
        }

        private void UpdateSliderFromWorldPoint(Slider slider, Vector3 worldPoint)
        {
            var rt = slider.GetComponent<RectTransform>();
            if (rt == null) return;
            Vector3 local = rt.InverseTransformPoint(worldPoint);
            float t = Mathf.InverseLerp(rt.rect.xMin, rt.rect.xMax, local.x);
            slider.normalizedValue = Mathf.Clamp01(t);
        }

        private PointerEventData GetPointerData()
        {
            if (EventSystem.current == null) return null;
            if (_cachedPointerData == null) _cachedPointerData = new PointerEventData(EventSystem.current);
            return _cachedPointerData;
        }

        private void ClearUIHover()
        {
            if (_hoveredUIObject != null)
            {
                var ped = GetPointerData();
                if (ped != null)
                    ExecuteEvents.Execute(_hoveredUIObject, ped, ExecuteEvents.pointerExitHandler);
                _hoveredUIObject = null;
            }
        }

        private void UpdateLaserVisual(Vector3 start, Vector3 end, bool visible, bool isHoveringInteractable)
        {
            if (_laserBeamObj != null)
            {
                _laserBeamObj.SetActive(visible);
                if (visible)
                {
                    Vector3 delta = end - start;
                    float len = delta.magnitude;
                    if (len > 0.001f)
                    {
                        Vector3 dir = delta / len;
                        Vector3 mid = (start + end) * 0.5f;
                        Vector3 camPos = (Rig != null && Rig.MainCamera != null) ? Rig.MainCamera.transform.position : (mid - Vector3.forward);
                        Vector3 toCam = (camPos - mid).normalized;

                        Vector3 normalAway = Vector3.ProjectOnPlane(-toCam, dir).normalized;
                        if (normalAway.sqrMagnitude < 0.001f) normalAway = Vector3.forward;

                        _laserBeamObj.transform.position = mid;
                        _laserBeamObj.transform.rotation = Quaternion.LookRotation(normalAway, dir);
                        _laserBeamRect.sizeDelta = new Vector2(isHoveringInteractable ? 0.0045f : 0.0035f, len);
                        if (_laserBeamImage != null)
                        {
                            _laserBeamImage.color = isHoveringInteractable
                                ? new Color(1f, 0.72f, 0.42f, 0.92f)
                                : new Color(1f, 0.38f, 0.20f, 0.85f);
                        }
                    }
                }
            }
            if (_laserDot != null)
            {
                _laserDot.SetActive(visible);
                if (visible)
                {
                    _laserDot.transform.position = end;
                    if (Rig != null && Rig.MainCamera != null)
                    {
                        _laserDot.transform.rotation = Quaternion.LookRotation(_laserDot.transform.position - Rig.MainCamera.transform.position, Vector3.up);
                    }
                    _laserDot.transform.localScale = Vector3.one * (isHoveringInteractable ? 0.00095f : 0.0007f);
                    if (_laserDotImage != null)
                    {
                        _laserDotImage.color = isHoveringInteractable
                            ? new Color(1f, 0.96f, 0.78f, 1f)
                            : new Color(1f, 0.45f, 0.22f, 1f);
                    }
                }
            }
        }

        private void SetLaserVisible(bool visible)
        {
            if (_laserBeamObj != null && _laserBeamObj.activeSelf != visible) _laserBeamObj.SetActive(visible);
            if (_laserDot != null && _laserDot.activeSelf != visible) _laserDot.SetActive(visible);
        }
    }
}
