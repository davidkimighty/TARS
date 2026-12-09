using System;
using TARS.Core;
using TARS.ProceduralAnimation;
using UnityEngine;

namespace TARS.Limbs
{
    public enum LegRagdollMode
    {
        Kinematic,
        Driven
    }

    public class LegRagdoll : MonoBehaviour, IFixedStep, IFrameStep, ILimbPart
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
        [SerializeField] private LegRagdollMode _mode;
        [SerializeField] private LimbMuscle _muscle = new LimbMuscle { Frequency = 7f, DampingRatio = 1f, MaxAcceleration = 500f, LimpTone = 0.1f };

        private LimbChain[] _chains;
        private ILimbPart[] _parents;
        private GameObject _container;
        private float _tone;
        private int _presented;
        private bool _built;
        private bool _joined;
        private bool _ragdoll;
        private bool _tracking;

        public bool IsRagdoll => _ragdoll;
        public LimbMuscle Muscle { get => _muscle; set => _muscle = value; }
        internal ReadOnlySpan<LimbChain> Chains => _chains;

        public LegRagdollMode Mode
        {
            get => _mode;
            set
            {
                if (value == _mode) return;
                _mode = value;
                if (_chains != null)
                    SetRagdoll(_ragdoll);
            }
        }

        private void Awake()
        {
            _host.Add(this);
        }

        private void OnEnable()
        {
            _host.Relocated += Relocate;
            if (_container == null) return;
            _container.SetActive(true);
            for (int i = 0; i < _chains.Length; i++)
            {
                _chains[i].Register();
                _chains[i].SetActive(true);
            }
            _host.Reattach(this);
            JoinLoop();
        }

        private void Start()
        {
            Build();
            _rig.LimitStanceToReach = true;
            _rig.Teleport();
            SetRagdoll(!_host.IsBalanced);
            _tone = _ragdoll ? _muscle.LimpTone : 1f;
            JoinLoop();
        }

        private void OnDisable()
        {
            _host.Relocated -= Relocate;
            _joined = false;
            SimulationLoop.Remove(FixedPhase.Limb, this);
            SimulationLoop.Remove(FramePhase.Feed, this);
            SimulationLoop.Remove(FramePhase.Present, this);
            if (_container == null) return;
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].SetActive(false);
            _container.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_host != null)
                _host.Remove(this);
            if (_container != null)
                Destroy(_container);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            bool ragdoll = !_host.IsBalanced;
            if (ragdoll != _ragdoll)
                SetRagdoll(ragdoll);
            bool driven = _mode == LegRagdollMode.Driven;
            if (ragdoll || driven)
            {
                Vector3? gravity = _host.GravityOverride;
                float target = ragdoll ? _muscle.LimpTone : 1f;
                _tone = target > _tone && _recoverTime > 0f ? Mathf.MoveTowards(_tone, target, deltaTime / _recoverTime) : target;
                for (int i = 0; i < _chains.Length; i++)
                {
                    _chains[i].UpdateAnchor();
                    _chains[i].ApplyGravity(gravity);
                    if (!driven) continue;
                    _chains[i].SetMuscle(_tone, _muscle);
                    _chains[i].Drive();
                }
                return;
            }
            if (_rig.IsResting) return;
            _host.Predict(deltaTime, out Vector3 position, out Quaternion rotation);
            for (int i = 0; i < _chains.Length; i++)
            {
                if (_chains[i].IsHosted)
                    _chains[i].Follow(position, rotation, deltaTime);
                else
                    _chains[i].Follow(deltaTime);
            }
        }

        void IFrameStep.FrameStep(FramePhase phase, float deltaTime)
        {
            if (phase == FramePhase.Feed)
                Feed();
            else
                Present(deltaTime);
        }

        LimbChain ILimbPart.ChainFor(Transform bone, out int index)
        {
            index = -1;
            if (!isActiveAndEnabled) return null;
            ReadOnlySpan<Leg> legs = _rig.Legs;
            for (int i = 0; i < legs.Length; i++)
            {
                ReadOnlySpan<Transform> bones = legs[i].Bones;
                for (int j = 0; j < bones.Length; j++)
                {
                    if (bones[j] != bone) continue;
                    index = j;
                    Build();
                    return _chains[i];
                }
            }
            return null;
        }

        void ILimbPart.Present(float deltaTime)
        {
            Present(deltaTime);
        }

        void ILimbPart.Reattach(ILimbPart parent)
        {
            if (_parents == null) return;
            for (int i = 0; i < _parents.Length; i++)
            {
                if (_parents[i] == parent && _chains[i] != null)
                    _chains[i].Reattach();
            }
        }

        private void Build()
        {
            if (_built) return;
            _built = true;
            ReadOnlySpan<Leg> legs = _rig.Legs;
            _container = new GameObject(_host.name + ContainerSuffix) { layer = gameObject.layer };
            _chains = new LimbChain[legs.Length];
            _parents = new ILimbPart[legs.Length];
            ReadOnlySpan<Collider> hostColliders = _host.Colliders;
            for (int i = 0; i < hostColliders.Length; i++)
                _rig.IgnoreCollider(hostColliders[i]);
            for (int i = 0; i < legs.Length; i++)
            {
                LimbParent link = _host.ParentFor(this, legs[i].Bones[0]);
                _parents[i] = link.Part;
                _chains[i] = BuildChain(legs[i], link);
                ReadOnlySpan<Collider> colliders = _chains[i].Colliders;
                for (int j = 0; j < colliders.Length; j++)
                    _rig.IgnoreCollider(colliders[j]);
            }
        }

        private void JoinLoop()
        {
            _joined = true;
            SimulationLoop.Add(FixedPhase.Limb, this);
            SimulationLoop.Add(FramePhase.Feed, this);
            SimulationLoop.Add(FramePhase.Present, this);
        }

        private void Feed()
        {
            _tracking = _mode == LegRagdollMode.Driven;
            for (int i = 0; _tracking && i < _chains.Length; i++)
            {
                if (_ragdoll)
                    _chains[i].ResetBones();
                else
                    _chains[i].RestoreBones();
            }
            if (_ragdoll) return;
            _rig.GravityOverride = _host.GravityOverride;
            _rig.SetMotion(_host.Velocity, _host.IntendedVelocity);
        }

        private void Present(float deltaTime)
        {
            int frame = Time.frameCount;
            if (frame == _presented || !_joined) return;
            _presented = frame;
            for (int i = 0; i < _parents.Length; i++)
            {
                if (_parents[i] != null)
                    _parents[i].Present(deltaTime);
            }
            if (_tracking)
            {
                for (int i = 0; i < _chains.Length; i++)
                {
                    _chains[i].SaveBones();
                    _chains[i].Track(deltaTime);
                    _chains[i].WriteBones();
                }
                return;
            }
            if (_ragdoll)
            {
                for (int i = 0; i < _chains.Length; i++)
                    _chains[i].WriteBones();
                return;
            }
            if (_rig.IsResting) return;
            for (int i = 0; i < _chains.Length; i++)
                _chains[i].Capture();
        }

        private LimbChain BuildChain(Leg leg, in LimbParent link)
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
            return new LimbChain(_host, link, _container.transform, bones, joints, _legMass, _radius, toTip * Vector3.forward, tipLength, _tipRadius, _damping, false);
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
            bool driven = _mode == LegRagdollMode.Driven;
            for (int i = 0; i < _chains.Length; i++)
            {
                _chains[i].SetKinematic(!ragdoll && !driven);
                if (!driven)
                    _chains[i].SetMuscle(0f, _muscle);
            }
            _rig.SetActive(!ragdoll, ragdoll ? 0f : _recoverTime);
        }
    }
}
