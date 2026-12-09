using System;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    public class LimbRagdoll : MonoBehaviour, IFixedStep, IFrameStep, ILimbPart
    {
        private const float MinMass = 0.01f;
        private const float MinRadius = 0.01f;
        private const float MaxLimit = 177f;
        private const string ContainerSeparator = " ";

        [SerializeField] private LimbHost _host;
        [SerializeField] private Transform[] _bones = Array.Empty<Transform>();
        [SerializeField] private Vector3 _bendAxis = Vector3.left;
        [SerializeField] private Vector2 _bend = new Vector2(0f, 140f);
        [SerializeField, Min(MinMass)] private float _mass = 2f;
        [SerializeField, Min(MinRadius)] private float _radius = 0.05f;
        [SerializeField, Min(MinRadius)] private float _tipRadius = 0.065f;
        [SerializeField, Min(0f)] private float _damping = 3f;
        [SerializeField, Range(0f, MaxLimit)] private float _swing = 90f;
        [SerializeField, Range(0f, MaxLimit)] private float _spread = 60f;
        [SerializeField, Range(0f, MaxLimit)] private float _twist = 40f;
        [SerializeField, Range(0f, MaxLimit)] private float _tip = 20f;
        [SerializeField] private bool _collideWithBody = true;
        [SerializeField] private LimbMuscle _muscle = new LimbMuscle { DampingRatio = 1f, MaxAcceleration = 500f, LimpTone = 0.1f };
        [SerializeField, Min(0f)] private float _recoverTime = 0.4f;

        private LimbChain _chain;
        private ILimbPart _parent;
        private GameObject _container;
        private float _tone;
        private int _presented;
        private bool _built;
        private bool _joined;
        private bool _tracking;

        public LimbMuscle Muscle { get => _muscle; set => _muscle = value; }
        internal LimbChain Chain => _chain;

        private void Awake()
        {
            _host.Add(this);
        }

        private void OnEnable()
        {
            _host.Relocated += Relocate;
            if (_container == null) return;
            _container.SetActive(true);
            _chain.Register();
            _chain.SetActive(true);
            _host.Reattach(this);
            JoinLoop();
        }

        private void Start()
        {
            Build();
            _tone = _host.IsBalanced ? 1f : _muscle.LimpTone;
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
            _chain.SetActive(false);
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
            _chain.UpdateAnchor();
            _chain.ApplyGravity(_host.GravityOverride);
            bool active = _muscle.IsActive;
            float target = _host.IsBalanced ? 1f : _muscle.LimpTone;
            _tone = target > _tone && _recoverTime > 0f ? Mathf.MoveTowards(_tone, target, deltaTime / _recoverTime) : target;
            _chain.SetMuscle(active ? _tone : 0f, _muscle);
            if (active)
                _chain.Drive();
        }

        void IFrameStep.FrameStep(FramePhase phase, float deltaTime)
        {
            if (phase == FramePhase.Present)
            {
                Present(deltaTime);
                return;
            }
            _tracking = _muscle.IsActive;
            if (_tracking)
                _chain.RestoreBones();
        }

        LimbChain ILimbPart.ChainFor(Transform bone, out int index)
        {
            index = Array.IndexOf(_bones, bone);
            if (index < 0 || !isActiveAndEnabled) return null;
            Build();
            return _chain;
        }

        void ILimbPart.Present(float deltaTime)
        {
            Present(deltaTime);
        }

        void ILimbPart.Reattach(ILimbPart parent)
        {
            if (parent == _parent && _chain != null)
                _chain.Reattach();
        }

        private void Build()
        {
            if (_built) return;
            _built = true;
            ReadOnlySpan<Transform> bones = _bones;
            int last = bones.Length - 1;
            Span<LimbJoint> joints = stackalloc LimbJoint[bones.Length];
            joints[0] = new LimbJoint { Axis = _bendAxis, Secondary = LimbChain.SegmentAxis(bones, 0), Low = -_swing, High = _swing, Twist = _twist, Spread = _spread };
            for (int i = 1; i < last; i++)
            {
                float bend = Vector3.SignedAngle(bones[i].position - bones[i - 1].position, bones[i + 1].position - bones[i].position, bones[i].rotation * _bendAxis);
                joints[i] = new LimbJoint { Axis = _bendAxis, Secondary = LimbChain.SegmentAxis(bones, i), Low = _bend.x - bend, High = _bend.y - bend };
            }
            Vector3 tipAxis = bones[last].InverseTransformDirection(bones[last].position - bones[last - 1].position).normalized;
            joints[last] = new LimbJoint { Axis = _bendAxis, Secondary = tipAxis, Low = -_tip, High = _tip };
            LimbParent link = _host.ParentFor(this, bones[0]);
            _parent = link.Part;
            _container = new GameObject(_host.name + ContainerSeparator + name) { layer = gameObject.layer };
            _chain = new LimbChain(_host, link, _container.transform, bones, joints, _mass, _radius, tipAxis, 0f, _tipRadius, _damping, _collideWithBody);
        }

        private void Present(float deltaTime)
        {
            int frame = Time.frameCount;
            if (frame == _presented || !_joined) return;
            _presented = frame;
            if (_parent != null)
                _parent.Present(deltaTime);
            if (_tracking)
            {
                _chain.SaveBones();
                _chain.Track(deltaTime);
            }
            _chain.WriteBones();
        }

        private void JoinLoop()
        {
            _joined = true;
            SimulationLoop.Add(FixedPhase.Limb, this);
            SimulationLoop.Add(FramePhase.Feed, this);
            SimulationLoop.Add(FramePhase.Present, this);
        }

        private void Relocate(Relocation relocation)
        {
            if (_chain != null)
                _chain.Relocate(relocation);
        }
    }
}
