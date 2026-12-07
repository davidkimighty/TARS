using System;
using TARS.Core;
using TARS.ProceduralAnimation;
using UnityEngine;

namespace TARS.Limbs
{
    public class LegRagdoll : MonoBehaviour, IFixedStep, IFrameStep
    {
        private const float MinMass = 0.01f;
        private const float MinRadius = 0.01f;
        private const float MaxLimit = 177f;
        private const float MaxAnkle = 90f;
        private const string ContainerSuffix = " Legs";

        [SerializeField] private LegRig _rig;
        [SerializeField] private LimbHost _host;
        [SerializeField, Min(MinMass)] private float _legMass = 4f;
        [SerializeField, Min(MinRadius)] private float _radius = 0.05f;
        [SerializeField, Min(MinRadius)] private float _tipRadius = 0.065f;
        [SerializeField, Min(0f)] private float _damping = 2f;
        [SerializeField, Range(0f, MaxLimit)] private float _hipSwing = 80f;
        [SerializeField, Range(0f, MaxLimit)] private float _hipSpread = 40f;
        [SerializeField, Range(0f, MaxLimit)] private float _hipTwist = 25f;
        [SerializeField, Range(0f, MaxAnkle)] private float _ankle = 30f;
        [SerializeField, Min(0f)] private float _recoverTime = 0.4f;

        private LimbChain[] _chains;
        private GameObject _container;
        private bool _ragdoll;

        public bool IsRagdoll => _ragdoll;
        internal ReadOnlySpan<LimbChain> Chains => _chains;

        private void OnEnable()
        {
            _host.Relocated += Relocate;
            if (_container == null) return;
            _container.SetActive(true);
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].Register();
            JoinLoop();
        }

        private void Start()
        {
            ReadOnlySpan<Leg> legs = _rig.Legs;
            _container = new GameObject(_host.name + ContainerSuffix) { layer = gameObject.layer };
            _chains = new LimbChain[legs.Length];
            ReadOnlySpan<Collider> hostColliders = _host.Colliders;
            for (int i = 0; i < hostColliders.Length; i++)
                _rig.IgnoreCollider(hostColliders[i]);
            for (int i = 0; i < legs.Length; i++)
            {
                _chains[i] = Build(legs[i]);
                ReadOnlySpan<Collider> colliders = _chains[i].Colliders;
                for (int j = 0; j < colliders.Length; j++)
                    _rig.IgnoreCollider(colliders[j]);
            }
            _rig.LimitStanceToReach = true;
            _rig.Teleport();
            SetRagdoll(!_host.IsBalanced);
            JoinLoop();
        }

        private void OnDisable()
        {
            _host.Relocated -= Relocate;
            SimulationLoop.Remove(FixedPhase.Limb, this);
            SimulationLoop.Remove(FramePhase.Feed, this);
            SimulationLoop.Remove(FramePhase.Present, this);
            if (_container != null)
                _container.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_container != null)
                Destroy(_container);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            bool ragdoll = !_host.IsBalanced;
            if (ragdoll != _ragdoll)
                SetRagdoll(ragdoll);
            if (ragdoll)
            {
                Vector3? gravity = _host.GravityOverride;
                for (int i = 0; i < _chains.Length; i++)
                {
                    _chains[i].UpdateAnchor();
                    _chains[i].ApplyGravity(gravity);
                }
                return;
            }
            if (_rig.IsResting) return;
            _host.Predict(deltaTime, out Vector3 position, out Quaternion rotation);
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].Follow(position, rotation, deltaTime);
        }

        void IFrameStep.FrameStep(FramePhase phase, float deltaTime)
        {
            if (phase == FramePhase.Feed)
                Feed();
            else
                Present();
        }

        private void JoinLoop()
        {
            SimulationLoop.Add(FixedPhase.Limb, this);
            SimulationLoop.Add(FramePhase.Feed, this);
            SimulationLoop.Add(FramePhase.Present, this);
        }

        private void Feed()
        {
            if (_ragdoll) return;
            _rig.GravityOverride = _host.GravityOverride;
            _rig.SetMotion(_host.Velocity, _host.IntendedVelocity);
        }

        private void Present()
        {
            if (_ragdoll)
            {
                for (int i = 0; i < _chains.Length; i++)
                    _chains[i].WriteBones();
                return;
            }
            if (_rig.IsResting) return;
            Transform frame = _host.Body.transform;
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].Capture(frame);
        }

        private LimbChain Build(Leg leg)
        {
            ReadOnlySpan<Transform> bones = leg.Bones;
            ReadOnlySpan<LegJoint> ranges = leg.Joints;
            ReadOnlySpan<Vector3> axes = leg.SegmentAxes;
            ReadOnlySpan<Vector3> normals = leg.SegmentNormals;
            int last = bones.Length - 1;
            Span<LimbJoint> joints = stackalloc LimbJoint[bones.Length];
            joints[0] = new LimbJoint { Axis = normals[0], Secondary = axes[0], Low = -_hipSwing, High = _hipSwing, Twist = _hipTwist, Spread = _hipSpread };
            for (int i = 1; i < last; i++)
            {
                float bend = Vector3.SignedAngle(bones[i].position - bones[i - 1].position, bones[i + 1].position - bones[i].position, bones[i].rotation * normals[i]);
                Vector2 range = ranges[i].Swing;
                joints[i] = new LimbJoint { Axis = normals[i], Secondary = axes[i], Low = range.x - bend, High = range.y - bend };
            }
            Quaternion toTip = Quaternion.Inverse(leg.RestTipRotation);
            joints[last] = new LimbJoint { Axis = toTip * Vector3.right, Secondary = toTip * Vector3.up, Low = -_ankle, High = _ankle };
            float tipLength = leg.HasFoot ? leg.Foot.Length : 0f;
            return new LimbChain(_host, _container.transform, bones, joints, _legMass, _radius, toTip * Vector3.forward, tipLength, _tipRadius, _damping, false);
        }

        private void Relocate(Relocation relocation)
        {
            if (_chains == null) return;
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].Relocate(relocation);
            _rig.Teleport();
        }

        private void SetRagdoll(bool ragdoll)
        {
            _ragdoll = ragdoll;
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].SetKinematic(!ragdoll);
            _rig.SetActive(!ragdoll, ragdoll ? 0f : _recoverTime);
        }
    }
}
