using IronLungVR.VR;
using UnityEngine;

namespace IronLungVR.Interactions
{
    public enum ExtinguisherMode
    {
        Mounted,
        Held,
        Dropped
    }

    public class VRFireExtinguisher : MonoBehaviour
    {
        public static VRFireExtinguisher Instance { get; private set; }

        public ExtinguisherMode State { get; private set; } = ExtinguisherMode.Mounted;
        public VRHandInteractor HoldingHand { get; private set; }
        public bool IsSpraying { get; private set; }
        public bool IsInWorld => State == ExtinguisherMode.Held || State == ExtinguisherMode.Dropped;
        public bool IsDropped => State == ExtinguisherMode.Dropped;
        public bool IsNearWallMount { get; private set; }

        private const float MountSnapRadius = 0.42f;

        private InteractScript _interact;
        private ExtinguisherManagerScript _wallMount;
        private Transform _extinguisherModel;
        private Transform _originalParent;
        private Vector3 _originalLocalPos;
        private Quaternion _originalLocalRot;
        private Vector3 _originalLocalScale;

        private Rigidbody _rb;
        private BoxCollider _physicsCollider;
        private ParticleSystem _particles;
        private AudioSource _sound;
        private Transform _nozzlePoint;

        private float _nextSprayHapticTime;
        private bool _wasNearMount;
        private float _clankEchoTime = -1f;
        private VRHandSide _clankEchoSide;

        public static void GrabFromMount(VRHandInteractor hand, ExtinguisherManagerScript mount)
        {
            if (hand == null || mount == null) return;
            var rig = VRRig.Instance;
            if (rig == null || rig.Interact == null) return;

            if (Instance == null)
            {
                var go = new GameObject("IronLungVR_FireExtinguisherController");
                Instance = go.AddComponent<VRFireExtinguisher>();
                Instance.Initialize(rig.Interact, mount);
            }

            Instance.AttachToHand(hand, mount, playGrabSound: true);
        }

        private void Initialize(InteractScript interact, ExtinguisherManagerScript mount)
        {
            _interact = interact;
            _wallMount = mount;
            _particles = interact.ExtinguisherParts;
            _sound = interact.ExtinguisherSound;

            if (interact.Extinguisher != null)
            {
                _extinguisherModel = interact.Extinguisher.transform;
                _originalParent = _extinguisherModel.parent;
                _originalLocalPos = _extinguisherModel.localPosition;
                _originalLocalRot = _extinguisherModel.localRotation;
                _originalLocalScale = _extinguisherModel.localScale;
                SetupDropPhysics(_extinguisherModel.gameObject);
            }
        }

        private void SetupDropPhysics(GameObject extObj)
        {
            extObj.layer = 0;

            _physicsCollider = extObj.GetComponent<BoxCollider>();
            if (_physicsCollider == null)
            {
                _physicsCollider = extObj.AddComponent<BoxCollider>();

                var mfs = extObj.GetComponentsInChildren<MeshFilter>(true);
                bool hasBounds = false;
                Bounds localBounds = default;
                foreach (var mf in mfs)
                {
                    if (mf == null || mf.sharedMesh == null) continue;
                    Bounds mb = mf.sharedMesh.bounds;
                    if (mf.transform == extObj.transform)
                    {
                        if (!hasBounds) { localBounds = mb; hasBounds = true; }
                        else localBounds.Encapsulate(mb);
                    }
                    else
                    {
                        Vector3 min = mb.min;
                        Vector3 max = mb.max;
                        for (int ix = 0; ix < 2; ix++)
                            for (int iy = 0; iy < 2; iy++)
                                for (int iz = 0; iz < 2; iz++)
                                {
                                    Vector3 corner = new Vector3(ix == 0 ? min.x : max.x, iy == 0 ? min.y : max.y, iz == 0 ? min.z : max.z);
                                    Vector3 worldCorner = mf.transform.TransformPoint(corner);
                                    Vector3 extLocal = extObj.transform.InverseTransformPoint(worldCorner);
                                    if (!hasBounds) { localBounds = new Bounds(extLocal, Vector3.zero); hasBounds = true; }
                                    else localBounds.Encapsulate(extLocal);
                                }
                    }
                }
                if (hasBounds && localBounds.size.sqrMagnitude > 0.0001f)
                {
                    _physicsCollider.center = localBounds.center;
                    _physicsCollider.size = localBounds.size;
                }
                else
                {
                    _physicsCollider.center = new Vector3(0f, 0f, 0.22f);
                    _physicsCollider.size = new Vector3(0.16f, 0.16f, 0.48f);
                }
            }

            var player = VRRig.Instance?.PlayerController != null ? VRRig.Instance.PlayerController.gameObject : GameObject.Find("Player");
            if (player != null)
            {
                var cc = player.GetComponent<Collider>();
                if (cc != null) Physics.IgnoreCollision(_physicsCollider, cc, true);
            }
            _physicsCollider.enabled = false;

            _rb = extObj.GetComponent<Rigidbody>();
            if (_rb == null) _rb = extObj.AddComponent<Rigidbody>();
            _rb.mass = 2.2f;
            _rb.drag = 0.8f;
            _rb.angularDrag = 2.5f;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.isKinematic = true;
            _rb.useGravity = false;
        }

        public bool IsExtinguisherCollider(Collider col)
        {
            if (col == null) return false;
            if (_physicsCollider != null && col == _physicsCollider) return true;
            if (_extinguisherModel != null && col.transform.IsChildOf(_extinguisherModel)) return true;
            return false;
        }

        public bool IsNearDroppedExtinguisher(Vector3 worldPoint, float radius)
        {
            if (State != ExtinguisherMode.Dropped || _extinguisherModel == null) return false;
            if (_physicsCollider != null && _physicsCollider.enabled)
            {
                Vector3 closest = _physicsCollider.ClosestPoint(worldPoint);
                return (closest - worldPoint).sqrMagnitude <= radius * radius;
            }
            return (_extinguisherModel.position - worldPoint).sqrMagnitude <= (radius + 0.18f) * (radius + 0.18f);
        }

        public bool IsColliderDroppedExtinguisher(Collider col)
        {
            return State == ExtinguisherMode.Dropped && IsExtinguisherCollider(col);
        }

        public void GrabFromWorld(VRHandInteractor hand)
        {
            if (hand == null || _extinguisherModel == null) return;
            SetSpraying(false);
            AttachToHand(hand, _wallMount, playGrabSound: true);
        }

        private void AttachToHand(VRHandInteractor hand, ExtinguisherManagerScript mount, bool playGrabSound)
        {
            if (mount != null) _wallMount = mount;
            HoldingHand = hand;
            State = ExtinguisherMode.Held;
            _wasNearMount = false;
            IsNearWallMount = false;

            if (_wallMount != null)
            {
                _wallMount.ExtinguisherState = false;
                if (_wallMount.Extinguisher != null) _wallMount.Extinguisher.SetActive(false);
                if (playGrabSound && _wallMount.GrabSound != null) _wallMount.GrabSound.Play();
            }
            if (_interact != null) _interact.HasExtinguisher = true;

            if (_extinguisherModel != null)
            {
                if (_rb != null)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                    _rb.velocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
                if (_physicsCollider != null) _physicsCollider.enabled = false;

                _extinguisherModel.gameObject.SetActive(true);
                _extinguisherModel.SetParent(hand.transform, false);

                _extinguisherModel.localPosition = new Vector3(0f, -0.27f, 0.08f);
                _extinguisherModel.localRotation = Quaternion.Euler(270f, 180f, 0f);
                _extinguisherModel.localScale = _originalLocalScale;

                if (_nozzlePoint == null)
                {
                    var np = new GameObject("VRNozzle");
                    np.transform.SetParent(hand.transform, false);
                    np.transform.localPosition = new Vector3(0f, 0.04f, 0.22f);
                    np.transform.localRotation = Quaternion.identity;
                    _nozzlePoint = np.transform;
                }
                else
                {
                    _nozzlePoint.SetParent(hand.transform, false);
                    _nozzlePoint.localPosition = new Vector3(0f, 0.04f, 0.22f);
                    _nozzlePoint.localRotation = Quaternion.identity;
                }

                if (_particles != null && !_particles.transform.IsChildOf(_extinguisherModel))
                {
                    _particles.transform.SetParent(_nozzlePoint, false);
                    _particles.transform.localPosition = Vector3.zero;
                    _particles.transform.localRotation = Quaternion.identity;
                }
            }

            VRInput.SendHaptic(hand.Side, 0.45f, 0.055f);
        }

        public void SetSpraying(bool spray)
        {
            if (HoldingHand == null || State != ExtinguisherMode.Held) spray = false;

            if (spray && !IsSpraying)
            {
                IsSpraying = true;
                if (_particles != null) _particles.Play();
                if (_sound != null && !_sound.isPlaying) _sound.Play();
            }
            else if (!spray && IsSpraying)
            {
                IsSpraying = false;
                if (_particles != null) _particles.Stop();
                if (_sound != null && _sound.isPlaying) _sound.Stop();
            }
        }

        public void ReleaseFromHand(Vector3 throwWorldVel, Vector3 throwWorldAngVel)
        {
            if (State != ExtinguisherMode.Held || HoldingHand == null) return;

            VRHandSide releasedSide = HoldingHand.Side;
            bool snapToWall = CheckNearWallMount();
            SetSpraying(false);

            if (snapToWall)
            {
                ReturnToMount(playSound: true);
                VRInput.SendHaptic(releasedSide, 0.48f, 0.045f);
                _clankEchoSide = releasedSide;
                _clankEchoTime = Time.unscaledTime + 0.075f;
            }
            else
            {
                DropInWorld(releasedSide, throwWorldVel, throwWorldAngVel);
            }
        }

        private void DropInWorld(VRHandSide releasedSide, Vector3 throwWorldVel, Vector3 throwWorldAngVel)
        {
            HoldingHand = null;
            State = ExtinguisherMode.Dropped;
            IsNearWallMount = false;
            _wasNearMount = false;

            if (_interact != null) _interact.HasExtinguisher = false;
            if (_wallMount != null)
            {
                _wallMount.ExtinguisherState = false;
                if (_wallMount.Extinguisher != null) _wallMount.Extinguisher.SetActive(false);
            }

            if (_extinguisherModel != null)
            {
                _extinguisherModel.SetParent(null, true);
                _extinguisherModel.gameObject.SetActive(true);
                if (_physicsCollider != null) _physicsCollider.enabled = true;
                if (_rb != null)
                {
                    _rb.isKinematic = false;
                    _rb.useGravity = true;
                    _rb.velocity = Vector3.ClampMagnitude(throwWorldVel, 3.2f);
                    _rb.angularVelocity = Vector3.ClampMagnitude(throwWorldAngVel, 6.0f);
                }
            }

            VRInput.SendHaptic(releasedSide, 0.20f, 0.035f);
        }

        public void ReturnToMount(bool playSound = true)
        {
            SetSpraying(false);
            HoldingHand = null;
            State = ExtinguisherMode.Mounted;
            IsNearWallMount = false;
            _wasNearMount = false;

            if (_wallMount != null)
            {
                _wallMount.ExtinguisherState = true;
                if (_wallMount.Extinguisher != null) _wallMount.Extinguisher.SetActive(true);
                if (playSound && _wallMount.GrabSound != null) _wallMount.GrabSound.Play();
            }

            if (_interact != null)
            {
                _interact.HasExtinguisher = false;
            }

            if (_extinguisherModel != null)
            {
                if (_rb != null)
                {
                    _rb.isKinematic = true;
                    _rb.useGravity = false;
                    _rb.velocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
                if (_physicsCollider != null) _physicsCollider.enabled = false;

                _extinguisherModel.gameObject.SetActive(false);
                if (_originalParent != null)
                {
                    _extinguisherModel.SetParent(_originalParent, false);
                    _extinguisherModel.localPosition = _originalLocalPos;
                    _extinguisherModel.localRotation = _originalLocalRot;
                    _extinguisherModel.localScale = _originalLocalScale;
                }
            }
        }

        private bool CheckNearWallMount()
        {
            if (_wallMount == null || HoldingHand == null) return false;
            Vector3 mountPos = _wallMount.transform.position;
            float handDist = Vector3.Distance(HoldingHand.transform.position, mountPos);
            float modelDist = _extinguisherModel != null ? Vector3.Distance(_extinguisherModel.position, mountPos) : handDist;
            return Mathf.Min(handDist, modelDist) <= MountSnapRadius;
        }

        private void Update()
        {
            if (_clankEchoTime > 0f && Time.unscaledTime >= _clankEchoTime)
            {
                VRInput.SendHaptic(_clankEchoSide, 0.28f, 0.035f);
                _clankEchoTime = -1f;
            }

            if (State == ExtinguisherMode.Held && HoldingHand != null)
            {
                IsNearWallMount = CheckNearWallMount();
                if (IsNearWallMount && !_wasNearMount)
                {
                    VRInput.SendHaptic(HoldingHand.Side, 0.24f, 0.03f);
                }
                _wasNearMount = IsNearWallMount;
            }
            else
            {
                IsNearWallMount = false;
                _wasNearMount = false;
            }
        }

        private void FixedUpdate()
        {
            if (State == ExtinguisherMode.Dropped && _extinguisherModel != null && _extinguisherModel.position.y < -12.6f)
            {
                ReturnToMount(playSound: false);
                return;
            }

            if (!IsSpraying || HoldingHand == null || _interact == null || State != ExtinguisherMode.Held) return;

            Transform aim = _nozzlePoint != null ? _nozzlePoint : HoldingHand.transform;
            bool hitFire = false;

            if (Physics.SphereCast(aim.position, 0.3f, aim.forward, out RaycastHit hit, 50f, _interact.ExtinguishLayers))
            {
                var fire = hit.transform.GetComponent<FireScript>() ?? hit.transform.GetComponentInParent<FireScript>();
                if (fire != null)
                {
                    fire.Extinguish();
                    hitFire = true;
                }
            }

            if (Time.unscaledTime >= _nextSprayHapticTime)
            {
                VRInput.SendHaptic(HoldingHand.Side, hitFire ? 0.42f : 0.24f, 0.055f);
                _nextSprayHapticTime = Time.unscaledTime + 0.05f;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
