using System;
using IronLungVR.VR;
using UnityEngine;

namespace IronLungVR.Interactions
{
    public class VRGrabbableProp : MonoBehaviour
    {
        public string PropName { get; private set; }
        public VRHandInteractor HoldingHand { get; private set; }
        public bool IsHeld => HoldingHand != null;

        public Action OnGrabbed;
        public Action OnReleased;

        private Rigidbody _rb;
        private Collider _grabCollider;
        private Vector3 _homePos;
        private Quaternion _homeRot;

        public void Initialize(string propName, Vector3 homePos, Quaternion homeRot, Vector3 colliderSize)
        {
            PropName = propName;
            _homePos = homePos;
            _homeRot = homeRot;

            transform.position = homePos;
            transform.rotation = homeRot;

            var box = gameObject.AddComponent<BoxCollider>();
            box.size = colliderSize;
            box.center = Vector3.zero;
            _grabCollider = box;

            var player = GameObject.Find("Player");
            if (player != null)
            {
                var cc = player.GetComponent<Collider>();
                if (cc != null) Physics.IgnoreCollision(_grabCollider, cc, true);
            }

            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.mass = 0.4f;
            _rb.drag = 2.5f;
            _rb.angularDrag = 4.0f;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            _rb.isKinematic = true;
            _rb.useGravity = false;
        }

        public void Grab(VRHandInteractor hand, Vector3? remoteGrabWorldPoint = null)
        {
            if (hand == null) return;

            if (HoldingHand != null && HoldingHand != hand)
            {
                HoldingHand.ClearHeldProp(this);
            }

            HoldingHand = hand;
            if (_rb != null)
            {
                _rb.isKinematic = true;
                _rb.useGravity = false;
                _rb.velocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }

            if (remoteGrabWorldPoint.HasValue)
            {
                Vector3 delta = hand.transform.position - remoteGrabWorldPoint.Value;
                transform.position += delta;
            }

            transform.SetParent(hand.transform, true);

            VRInput.SendHaptic(hand.Side, 0.35f, 0.045f);
            OnGrabbed?.Invoke();
        }

        public void Release(Vector3 throwWorldVel, Vector3 throwWorldAngVel)
        {
            if (HoldingHand == null) return;
            var prevHand = HoldingHand;
            HoldingHand = null;

            transform.SetParent(null, true);

            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
                _rb.velocity = Vector3.ClampMagnitude(throwWorldVel, 3.5f);
                _rb.angularVelocity = Vector3.ClampMagnitude(throwWorldAngVel, 6f);
            }

            VRInput.SendHaptic(prevHand.Side, 0.18f, 0.03f);
            OnReleased?.Invoke();
        }

        public void ReturnHome()
        {
            if (HoldingHand != null)
            {
                HoldingHand.ClearHeldProp(this);
                HoldingHand = null;
            }
            transform.SetParent(null, true);
            if (_rb != null)
            {
                _rb.isKinematic = true;
                _rb.useGravity = false;
                _rb.velocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            transform.position = _homePos;
            transform.rotation = _homeRot;
        }

        private void FixedUpdate()
        {
            if (!IsHeld && transform.position.y < -12.6f)
            {
                ReturnHome();
            }
        }
    }
}
