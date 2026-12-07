using System;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    public class LimbRagdoll : MonoBehaviour, IFixedStep, IFrameStep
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

        private LimbChain _chain;
        private GameObject _container;

        internal LimbChain Chain => _chain;

        private void OnEnable()
        {
            _host.Relocated += Relocate;
            if (_container == null) return;
            _container.SetActive(true);
            _chain.Register();
            JoinLoop();
        }

        private void Start()
        {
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
            _container = new GameObject(_host.name + ContainerSeparator + name) { layer = gameObject.layer };
            _chain = new LimbChain(_host, _container.transform, bones, joints, _mass, _radius, tipAxis, 0f, _tipRadius, _damping, _collideWithBody);
            _chain.SetKinematic(false);
            JoinLoop();
        }

        private void OnDisable()
        {
            _host.Relocated -= Relocate;
            SimulationLoop.Remove(FixedPhase.Limb, this);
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
            _chain.UpdateAnchor();
            _chain.ApplyGravity(_host.GravityOverride);
        }

        void IFrameStep.FrameStep(FramePhase phase, float deltaTime)
        {
            _chain.WriteBones();
        }

        private void JoinLoop()
        {
            SimulationLoop.Add(FixedPhase.Limb, this);
            SimulationLoop.Add(FramePhase.Present, this);
        }

        private void Relocate(Relocation relocation)
        {
            if (_chain != null)
                _chain.Relocate(relocation);
        }
    }
}
