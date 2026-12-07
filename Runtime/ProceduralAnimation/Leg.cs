using System;
using UnityEngine;

namespace TARS.ProceduralAnimation
{
    public class Leg : MonoBehaviour, ISerializationCallbackReceiver
    {
        public const float MaxSwing = 180f;
        public const float MaxSide = 90f;
        private const int MinBones = 3;
        private const float GroundProbeLift = 0.05f;
        private const float GroundProbeDepth = 1f;
        private const float MinAimSqr = 1e-8f;

        [SerializeField] private LegJoint[] _joints = Array.Empty<LegJoint>();
        [SerializeField] private Transform _pole;
        [SerializeField, Range(0f, 1f)] private float _kneeFollow = 0.5f;
        [SerializeField, Range(0f, 0.2f)] private float _softReach = 0.02f;
        [SerializeField] private bool _keepAnimatedTwist = true;
        [SerializeField] private string _weightParameter;
        [SerializeField] private LegSide _side;
        [SerializeField, Min(0)] private int _segment;
        [SerializeField] private bool _overridePhase;
        [SerializeField, Range(0f, 1f)] private float _phaseOffset;
        [SerializeField] private Foot _foot;
        [SerializeField, Min(0f)] private float _tipHeight;
        [SerializeField, HideInInspector] private Vector3 _restFootPosition;
        [SerializeField, HideInInspector] private Quaternion _restFootRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Vector3[] _segmentAxes = Array.Empty<Vector3>();
        [SerializeField, HideInInspector] private Vector3[] _segmentNormals = Array.Empty<Vector3>();
        [SerializeField, HideInInspector] private Vector3 _restAim;
        [SerializeField, HideInInspector] private Vector3 _restBendNormal;

        [NonSerialized] private Transform[] _bones = Array.Empty<Transform>();
        [NonSerialized] private float[] _lengths;
        [NonSerialized] private Quaternion[] _segmentFrames;
        [NonSerialized] private Vector2[] _bends;
        [NonSerialized] private float[] _twists;
        [NonSerialized] private bool[] _directParent;
        [NonSerialized] private Quaternion[] _writtenLocal;
        [NonSerialized] private bool _written;
        [NonSerialized] private float _chainLength = -1f;
        [NonSerialized] private ChainReach _reach;
        [NonSerialized] private float _curl;
        [NonSerialized] private Quaternion[] _poseRotations;
        [NonSerialized] private Vector3[] _posePositions;
        [NonSerialized] private bool _rootLimited;
        [NonSerialized] private int _revision;

        public ReadOnlySpan<LegJoint> Joints => _joints;
        public ReadOnlySpan<Transform> Bones => _bones;
        public Transform Upper => _bones[0];
        public Transform Lower => _bones[_bones.Length - 2];
        public Transform Tip => _bones[_bones.Length - 1];
        public Transform Pole => _pole;
        public LegSide Side => _side;
        public int Segment => _segment;
        public bool OverridePhase => _overridePhase;
        public float PhaseOffset => _phaseOffset;
        public float TipHeight => _tipHeight;
        public string WeightParameter => _weightParameter;
        public bool SolveOnly { get; set; }
        public float PoseWeight { get; set; } = 1f;
        public Quaternion PoseLower => _poseRotations[_bones.Length - 2];
        public Quaternion PoseTip => _poseRotations[_bones.Length - 1];
        public ReadOnlySpan<Quaternion> PoseRotations => _poseRotations;
        public ReadOnlySpan<Vector3> PosePositions => _posePositions;
        public ReadOnlySpan<Vector3> SegmentAxes => _segmentAxes;
        public ReadOnlySpan<Vector3> SegmentNormals => _segmentNormals;
        public Vector3 RestTipPosition => transform.TransformPoint(_restFootPosition);
        public Vector3 RestAim => _restAim != Vector3.zero ? _restAim : CurrentAim();
        public Vector3 RestBendNormal => _restBendNormal != Vector3.zero ? _restBendNormal : CurrentBendNormal();
        public Quaternion RestTipRotation => _restFootRotation;
        public bool HasFoot => _foot != null && _foot.isActiveAndEnabled;
        public Foot Foot { get => _foot; set => _foot = value; }
        public float ChainLength
        {
            get
            {
                if (_chainLength < 0f)
                    MeasureBones();
                return _chainLength;
            }
        }
        public float MaxReach
        {
            get
            {
                if (_chainLength < 0f)
                    MeasureBones();
                return _reach.Max - Softness;
            }
        }
        internal int Revision => _revision;
        internal ReadOnlySpan<float> Lengths => _lengths;
        internal ReadOnlySpan<Quaternion> SegmentFrames => _segmentFrames;
        internal ReadOnlySpan<Vector2> Bends => _bends;
        internal ChainReach Reach => _reach;
        internal float Softness => _softReach * _reach.Max;
        internal bool RootLimited => _rootLimited;
        internal bool KeepAnimatedTwist => _keepAnimatedTwist;
        internal Vector2 RootSwing => _joints[0].Swing;
        internal Vector2 RootSide => _joints[0].Side;
        public bool IsValid => HasChain && _segmentAxes.Length == _bones.Length - 1 && _segmentNormals.Length == _bones.Length - 1;
        private bool HasChain
        {
            get
            {
                if (_bones.Length < MinBones) return false;
                for (int i = 0; i < _bones.Length; i++)
                {
                    if (_bones[i] == null) return false;
                }
                return true;
            }
        }

        private void OnValidate()
        {
            _chainLength = -1f;
            int tip = _joints.Length - 1;
            for (int i = 0; i < tip; i++)
            {
                LegJoint joint = _joints[i];
                if (i == 0)
                    _joints[i] = new LegJoint(joint.Bone, ValidRange(joint.Swing, MaxSwing), ValidRange(joint.Side, MaxSide));
                else
                    _joints[i] = new LegJoint(joint.Bone, joint.Swing == Vector2.zero ? new Vector2(0f, LegIK.MaxBend) : ClampRange(joint.Swing, LegIK.MaxBend), Vector2.zero);
            }
        }

        private void Reset()
        {
            if (HasChain)
                CaptureRestPose();
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            if (_bones.Length != _joints.Length)
                _bones = new Transform[_joints.Length];
            for (int i = 0; i < _joints.Length; i++)
                _bones[i] = _joints[i].Bone;
            _chainLength = -1f;
        }

        [ContextMenu("Capture Rest Pose")]
        public void CaptureRestPose()
        {
            _restFootPosition = transform.InverseTransformPoint(Tip.position);
            _restFootRotation = Quaternion.Inverse(transform.rotation) * Tip.rotation;
            int segments = _bones.Length - 1;
            _segmentAxes = new Vector3[segments];
            _segmentNormals = new Vector3[segments];
            Span<float> restBends = stackalloc float[segments - 1];
            LegIK.Capture(_bones, _pole != null ? _pole.position : _bones[1].position, _segmentAxes, _segmentNormals, restBends);
            for (int i = 0; i < restBends.Length; i++)
            {
                LegJoint joint = _joints[i + 1];
                if (IsOpenFold(joint.Swing) && restBends[i] * joint.Fold < 0f)
                    _joints[i + 1] = new LegJoint(joint.Bone, new Vector2(-joint.Swing.y, -joint.Swing.x), joint.Side);
            }
            if (_tipHeight <= 0f)
                _tipHeight = MeasureTipHeight();
            _restAim = CurrentAim();
            _restBendNormal = CurrentBendNormal();
            MeasureBones();
        }

        public void SetJoint(int index, LegJoint joint)
        {
            _joints[index] = joint;
            _bones[index] = joint.Bone;
            _chainLength = -1f;
        }

        public void Solve(Vector3 target)
        {
            SolveChain(target, false, Quaternion.identity);
        }

        public void Solve(Vector3 target, Quaternion footRotation)
        {
            SolveChain(target, true, footRotation);
        }

        internal void Prepare()
        {
            if (_chainLength < 0f)
                MeasureBones();
        }

        internal Vector3 HintOffset(Vector3 target, bool followFoot, Quaternion footRotation)
        {
            Vector3 root = _bones[0].position;
            Vector3 offset = _pole != null ? _pole.position - root : ParentRotation(_bones[0]) * Vector3.Cross(RestAim, RestBendNormal);
            if (!followFoot || _kneeFollow <= 0f)
                return offset;
            Vector3 axis = target - root;
            if (axis.sqrMagnitude < MinAimSqr)
                return offset;
            Vector3 rest = Vector3.ProjectOnPlane(transform.forward, axis);
            Vector3 foot = Vector3.ProjectOnPlane(footRotation * Vector3.forward, axis);
            if (rest.sqrMagnitude < MinAimSqr || foot.sqrMagnitude < MinAimSqr)
                return offset;
            return Quaternion.AngleAxis(Vector3.SignedAngle(rest, foot, axis) * _kneeFollow, axis) * offset;
        }

        internal void ReceivePose(ReadOnlySpan<Quaternion> rotations, ReadOnlySpan<Vector3> positions)
        {
            rotations.CopyTo(_poseRotations);
            positions.CopyTo(_posePositions);
        }

        public void SetPoseTip(Quaternion rotation)
        {
            _poseRotations[_bones.Length - 1] = rotation;
        }

        public void BlendPose(float weight)
        {
            Quaternion parent = ParentRotation(_bones[0]);
            Quaternion targetParent = parent;
            for (int i = 0; i < _bones.Length; i++)
            {
                Quaternion target = _poseRotations[i];
                Quaternion local = Quaternion.Slerp(_bones[i].localRotation, Quaternion.Inverse(targetParent) * target, weight);
                targetParent = target;
                parent *= local;
                _poseRotations[i] = parent;
            }
        }

        public void WritePose()
        {
            Quaternion parent = ParentRotation(_bones[0]);
            for (int i = 0; i < _bones.Length; i++)
            {
                if (i > 0)
                    parent = _directParent[i] ? _poseRotations[i - 1] : ParentRotation(_bones[i]);
                Quaternion local = Quaternion.Inverse(parent) * _poseRotations[i];
                _bones[i].localRotation = local;
                _writtenLocal[i] = local;
            }
            _written = true;
        }

        private static Vector2 ClampRange(Vector2 range, float max)
        {
            float low = Mathf.Clamp(range.x, -max, max);
            return new Vector2(low, Mathf.Clamp(range.y, low, max));
        }

        private static Vector2 ValidRange(Vector2 range, float max)
        {
            return range == Vector2.zero ? new Vector2(-max, max) : ClampRange(range, max);
        }

        private static bool IsOpenFold(Vector2 range)
        {
            return range == new Vector2(0f, LegIK.MaxBend) || range == new Vector2(-LegIK.MaxBend, 0f);
        }

        private static bool IsOpen(Vector2 range, float max)
        {
            return range.x <= -max && range.y >= max;
        }

        private static Quaternion ParentRotation(Transform bone)
        {
            Transform parent = bone.parent;
            return parent != null ? parent.rotation : Quaternion.identity;
        }

        private void SolveChain(Vector3 target, bool followFoot, Quaternion footRotation)
        {
            Prepare();
            int tip = _bones.Length - 1;
            Vector3 root = _bones[0].position;
            Vector3 hint = root + HintOffset(target, followFoot, footRotation);
            if (_rootLimited)
                target = LegIK.LimitAim(root, target, ParentRotation(_bones[0]), _restAim, _restBendNormal, _joints[0].Swing, _joints[0].Side);
            MeasureTwists();
            _curl = LegIK.Solve(root, _lengths, _segmentFrames, _bends, _twists, _reach, Softness, _curl, target, hint, _poseRotations, _posePositions);
            _poseRotations[tip] = _poseRotations[tip - 1] * _bones[tip].localRotation;
        }

        private void MeasureTwists()
        {
            Array.Clear(_twists, 0, _twists.Length);
            if (!_keepAnimatedTwist || SolveOnly || _segmentAxes.Length != _twists.Length || !Reposed()) return;
            Span<Quaternion> rotations = stackalloc Quaternion[_twists.Length];
            for (int i = 0; i < rotations.Length; i++)
                rotations[i] = _bones[i].rotation;
            LegIK.MeasureTwists(rotations, _segmentAxes, _segmentNormals, _twists);
        }

        private bool Reposed()
        {
            if (!_written)
                return true;
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i].localRotation != _writtenLocal[i]) return true;
            }
            return false;
        }

        private Quaternion ParentInverse()
        {
            return Quaternion.Inverse(ParentRotation(_bones[0]));
        }

        private Vector3 CurrentAim()
        {
            return ParentInverse() * (Tip.position - Upper.position).normalized;
        }

        private Vector3 CurrentBendNormal()
        {
            if (_segmentNormals.Length == 0)
                return Vector3.zero;
            Vector3 aim = CurrentAim();
            return Vector3.ProjectOnPlane(ParentInverse() * (Upper.rotation * _segmentNormals[0]), aim).normalized;
        }

        private float MeasureTipHeight()
        {
            Vector3 up = transform.root.up;
            RaycastHit[] hits = Physics.RaycastAll(Tip.position + up * GroundProbeLift, -up, GroundProbeLift + GroundProbeDepth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float height = 0f;
            float nearest = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].distance >= nearest || hits[i].collider.transform.IsChildOf(transform.root)) continue;
                nearest = hits[i].distance;
                height = Mathf.Max(nearest - GroundProbeLift, 0f);
            }
            return height;
        }

        private void MeasureBones()
        {
            int segments = _bones.Length - 1;
            if (_poseRotations == null || _poseRotations.Length != _bones.Length)
            {
                _poseRotations = new Quaternion[_bones.Length];
                _posePositions = new Vector3[_bones.Length];
                _writtenLocal = new Quaternion[_bones.Length];
                _directParent = new bool[_bones.Length];
                for (int i = 0; i < _bones.Length; i++)
                {
                    _poseRotations[i] = _bones[i].rotation;
                    _posePositions[i] = _bones[i].position;
                }
            }
            if (_lengths == null || _lengths.Length != segments)
            {
                _lengths = new float[segments];
                _segmentFrames = new Quaternion[segments];
                _twists = new float[segments];
                _bends = new Vector2[segments - 1];
            }
            for (int i = 1; i < _bones.Length; i++)
                _directParent[i] = _bones[i].parent == _bones[i - 1];
            _written = false;
            for (int i = 0; i < _bends.Length; i++)
                _bends[i] = _joints[i + 1].Swing * Mathf.Deg2Rad;
            bool captured = _segmentAxes.Length == segments && _segmentNormals.Length == segments;
            _chainLength = 0f;
            for (int i = 0; i < segments; i++)
            {
                _lengths[i] = Vector3.Distance(_bones[i].position, _bones[i + 1].position);
                _chainLength += _lengths[i];
                _segmentFrames[i] = captured ? LegIK.SegmentFrame(_segmentAxes[i], _segmentNormals[i]) : Quaternion.identity;
            }
            _curl = 0f;
            if (_restAim == Vector3.zero && captured)
            {
                _restAim = CurrentAim();
                _restBendNormal = CurrentBendNormal();
            }
            _revision++;
            _rootLimited = captured && (!IsOpen(_joints[0].Swing, MaxSwing) || !IsOpen(_joints[0].Side, MaxSide));
            _reach = LegIK.MeasureReach(_lengths, _bends);
        }
    }
}
