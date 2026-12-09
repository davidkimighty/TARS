using System;
using TARS.Core;
using UnityEngine;

namespace TARS.Limbs
{
    internal struct LimbJoint
    {
        public Vector3 Axis;
        public Vector3 Secondary;
        public float Low;
        public float High;
        public float Twist;
        public float Spread;
    }

    internal struct LimbParent
    {
        public ILimbPart Part;
        public LimbChain Chain;
        public Rigidbody Body;
        public Transform Frame;
        public int Index;
    }

    internal interface ILimbPart
    {
        LimbChain ChainFor(Transform bone, out int index);

        void Present(float deltaTime);

        void Reattach(ILimbPart parent);
    }

    internal sealed class LimbChain
    {
        private const int SolverIterations = 12;
        private const int SolverVelocityIterations = 4;
        private const int CapsuleAxisY = 1;
        private const float MaxLimit = 177f;
        private const float MaxDepenetrationSpeed = 2f;
        private const float JointSign = -1f;
        private const float MinAngle = 1e-3f;
        private const float MinImpulseSqr = 1e-8f;
        private const float MinAnchorMoveSqr = 1e-8f;
        private const float SameTargetDot = 0.999999f;
        private const float MinDriveInertia = 0.05f;
        private const float RodInertia = 1f / 12f;
        private const string ShapeName = "Shape";

        private readonly LimbHost _host;
        private readonly LimbChain _parentChain;
        private readonly Rigidbody _parent;
        private readonly Transform _frame;
        private readonly int _parentIndex;
        private readonly bool _hosted;
        private readonly Transform[] _bones;
        private readonly Transform[] _proxies;
        private readonly Rigidbody[] _bodies;
        private readonly Collider[] _colliders;
        private readonly Vector3[] _restPositions;
        private readonly Vector3[] _posePositions;
        private readonly Quaternion[] _poseRotations;
        private readonly Vector3[] _velocities;
        private readonly Vector3[] _spins;
        private readonly Vector3[] _localPositions;
        private readonly Quaternion[] _localRotations;
        private readonly Quaternion[] _restRotations;
        private readonly ConfigurableJoint[] _joints;
        private readonly Quaternion[] _jointFrames;
        private readonly Quaternion[] _jointRests;
        private readonly Quaternion[] _targets;
        private readonly Quaternion[] _poseLocals;
        private readonly Vector3[] _poseSpins;
        private readonly Vector3[] _targetSpins;
        private readonly float[] _inertias;
        private readonly ConfigurableJoint _root;
        private readonly ConfigurableJointMotion _rootSwing;
        private readonly ConfigurableJointMotion _rootTwist;
        private readonly ConfigurableJointMotion _rootSpread;
        private readonly Quaternion _rootRest;
        private readonly Vector3 _inertia;
        private readonly float _mass;
        private readonly float _damping;
        private readonly bool _collideWithBody;
        private Vector3 _anchor;
        private float _spring;
        private float _damper;
        private float _maxAcceleration;
        private bool _kinematic;
        private bool _carried;
        private bool _hasPose;
        private bool _gravityOverridden;

        public ReadOnlySpan<Rigidbody> Bodies => _bodies;
        public ReadOnlySpan<Collider> Colliders => _colliders;
        public bool IsHosted => _hosted;

        public LimbChain(LimbHost host, in LimbParent link, Transform container, ReadOnlySpan<Transform> bones, ReadOnlySpan<LimbJoint> joints, float mass, float radius, Vector3 tipAxis, float tipLength, float tipRadius, float damping, bool collideWithBody)
        {
            int count = bones.Length;
            int last = count - 1;
            _host = host;
            _parentChain = link.Chain;
            _parent = link.Body;
            _frame = link.Frame;
            _parentIndex = link.Index;
            _hosted = link.Chain == null;
            _mass = mass;
            _damping = damping;
            _damper = damping;
            _collideWithBody = collideWithBody;
            _bones = bones.ToArray();
            _proxies = new Transform[count];
            _bodies = new Rigidbody[count];
            _colliders = new Collider[count];
            _restPositions = new Vector3[count];
            _posePositions = new Vector3[count];
            _poseRotations = new Quaternion[count];
            _velocities = new Vector3[count];
            _spins = new Vector3[count];
            _localPositions = new Vector3[count];
            _localRotations = new Quaternion[count];
            _restRotations = new Quaternion[count];
            _joints = new ConfigurableJoint[count];
            _jointFrames = new Quaternion[count];
            _jointRests = new Quaternion[count];
            _targets = new Quaternion[count];
            _poseLocals = new Quaternion[count];
            _poseSpins = new Vector3[count];
            _targetSpins = new Vector3[count];
            _inertias = new float[count];
            float tipSize = Mathf.Max(tipLength, tipRadius * 2f);
            float chainLength = tipSize;
            Span<Vector3> axes = stackalloc Vector3[count];
            Span<Vector3> centers = stackalloc Vector3[count];
            Span<float> lengths = stackalloc float[count];
            Span<float> spans = stackalloc float[count];
            axes[last] = tipAxis;
            lengths[last] = tipLength;
            spans[last] = tipSize;
            for (int i = 0; i < last; i++)
            {
                axes[i] = SegmentAxis(bones, i);
                lengths[i] = Vector3.Distance(bones[i].position, bones[i + 1].position);
                spans[i] = lengths[i];
                chainLength += lengths[i];
            }
            Vector3 center = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                centers[i] = bones[i].position + bones[i].rotation * axes[i] * (lengths[i] * 0.5f);
                center += centers[i] * (spans[i] / chainLength);
            }
            int layer = container.gameObject.layer;
            Rigidbody parent = link.Body;
            Transform reference = link.Frame;
            ConfigurableJoint root = null;
            for (int i = 0; i < count; i++)
            {
                Transform bone = bones[i];
                bool tip = i == last;
                Vector3 axis = axes[i];
                float length = lengths[i];
                float size = tip ? tipRadius : radius;
                float inertia = 0f;
                for (int j = i; j < count; j++)
                    inertia += mass * spans[j] / chainLength * ((centers[j] - bone.position).sqrMagnitude + spans[j] * spans[j] * RodInertia);
                GameObject proxy = new GameObject(bone.name) { layer = layer };
                proxy.transform.SetParent(container, false);
                proxy.transform.SetPositionAndRotation(bone.position, bone.rotation);
                Rigidbody body = proxy.AddComponent<Rigidbody>();
                body.mass = mass * spans[i] / chainLength;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                body.solverIterations = SolverIterations;
                body.solverVelocityIterations = SolverVelocityIterations;
                body.maxDepenetrationVelocity = MaxDepenetrationSpeed;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                GameObject shape = new GameObject(ShapeName) { layer = layer };
                shape.transform.SetParent(proxy.transform, false);
                shape.transform.SetLocalPositionAndRotation(axis * (length * 0.5f), Quaternion.FromToRotation(Vector3.up, axis));
                CapsuleCollider capsule = shape.AddComponent<CapsuleCollider>();
                capsule.direction = CapsuleAxisY;
                capsule.radius = size;
                capsule.height = length + size * 2f;
                ConfigurableJoint joint = proxy.AddComponent<ConfigurableJoint>();
                Configure(joint, parent, joints[i], damping * inertia);
                if (i == 0)
                    root = joint;
                proxy.AddComponent<LimbContact>().Bind(this);
                host.Register(capsule, collideWithBody && i > 0);
                Quaternion frame = JointFrame(joints[i]);
                Quaternion rest = Quaternion.Inverse(reference.rotation) * bone.rotation;
                bone.GetLocalPositionAndRotation(out Vector3 localPosition, out Quaternion localRotation);
                _proxies[i] = proxy.transform;
                _bodies[i] = body;
                _colliders[i] = capsule;
                _joints[i] = joint;
                _inertias[i] = inertia;
                _jointFrames[i] = Quaternion.Inverse(frame);
                _jointRests[i] = rest * frame;
                _targets[i] = Quaternion.Inverse(rest);
                _restPositions[i] = localPosition;
                _restRotations[i] = localRotation;
                _localPositions[i] = localPosition;
                _localRotations[i] = localRotation;
                parent = body;
                reference = bone;
            }
            if (_parentChain != null)
                _parentChain.AddLoad(_parentIndex, mass, center);
            Vector3 offset = Quaternion.Inverse(host.Body.rotation) * (center - host.Body.worldCenterOfMass);
            _inertia = new Vector3(offset.y * offset.y + offset.z * offset.z, offset.x * offset.x + offset.z * offset.z, offset.x * offset.x + offset.y * offset.y) * mass;
            Carry(true);
            _root = root;
            _rootSwing = _root.angularXMotion;
            _rootTwist = _root.angularYMotion;
            _rootSpread = _root.angularZMotion;
            _rootRest = Quaternion.Inverse(link.Frame.rotation) * bones[0].rotation;
            _anchor = _root.connectedAnchor;
        }

        public static Vector3 SegmentAxis(ReadOnlySpan<Transform> bones, int index)
        {
            return bones[index].InverseTransformDirection(bones[index + 1].position - bones[index].position).normalized;
        }

        public void SetKinematic(bool kinematic)
        {
            if (kinematic == _kinematic) return;
            _kinematic = kinematic;
            _hasPose = false;
            Carry(!kinematic);
            if (kinematic)
            {
                _root.connectedBody = null;
            }
            else if (_root.connectedBody == null)
            {
                Connect();
            }
            for (int i = 0; i < _bodies.Length; i++)
            {
                Rigidbody body = _bodies[i];
                body.isKinematic = kinematic;
                body.interpolation = kinematic ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
                if (kinematic)
                {
                    _bones[i].localPosition = _restPositions[i];
                }
                else
                {
                    body.linearVelocity = _velocities[i];
                    body.angularVelocity = _spins[i];
                }
            }
            ConfigurableJointMotion linear = kinematic ? ConfigurableJointMotion.Free : ConfigurableJointMotion.Locked;
            _root.xMotion = linear;
            _root.yMotion = linear;
            _root.zMotion = linear;
            _root.angularXMotion = kinematic ? ConfigurableJointMotion.Free : _rootSwing;
            _root.angularYMotion = kinematic ? ConfigurableJointMotion.Free : _rootTwist;
            _root.angularZMotion = kinematic ? ConfigurableJointMotion.Free : _rootSpread;
        }

        public void Reattach()
        {
            if (_kinematic) return;
            Vector3 offset = _parent.transform.TransformPoint(_anchor) - _bodies[0].position;
            for (int i = 0; i < _bodies.Length; i++)
            {
                Vector3 position = _bodies[i].position + offset;
                _proxies[i].position = position;
                _bodies[i].position = position;
            }
            _root.connectedBody = null;
            Connect();
        }

        public void SetActive(bool active)
        {
            Carry(active && !_kinematic);
        }

        public void SetMuscle(float weight, in LimbMuscle muscle)
        {
            float omega = 2f * Mathf.PI * muscle.Frequency;
            float spring = omega * omega * weight;
            float stiff = 2f * muscle.DampingRatio * omega;
            float damper = Mathf.Lerp(_damping, stiff, weight);
            if (spring == _spring && damper == _damper && muscle.MaxAcceleration == _maxAcceleration) return;
            _spring = spring;
            _damper = damper;
            _maxAcceleration = muscle.MaxAcceleration;
            for (int i = 0; i < _joints.Length; i++)
            {
                float inertia = Mathf.Max(_inertias[i], _inertias[0] * MinDriveInertia);
                JointDrive drive = new JointDrive { positionSpring = spring * inertia, positionDamper = Mathf.Lerp(_damping * _inertias[i], stiff * inertia, weight), maximumForce = spring > 0f ? muscle.MaxAcceleration * inertia : float.MaxValue };
                _joints[i].angularXDrive = drive;
                _joints[i].angularYZDrive = drive;
                if (spring > 0f || _targetSpins[i] == Vector3.zero) continue;
                _targetSpins[i] = Vector3.zero;
                _joints[i].targetAngularVelocity = Vector3.zero;
            }
        }

        public void Drive()
        {
            if (!_hasPose) return;
            for (int i = 0; i < _joints.Length; i++)
            {
                Vector3 spin = _poseSpins[i];
                if (spin != _targetSpins[i])
                {
                    _targetSpins[i] = spin;
                    _joints[i].targetAngularVelocity = spin;
                }
                Quaternion target = Quaternion.Inverse(_poseLocals[i]);
                if (Mathf.Abs(Quaternion.Dot(target, _targets[i])) > SameTargetDot) continue;
                _targets[i] = target;
                _joints[i].targetRotation = _jointFrames[i] * target * _jointRests[i];
            }
        }

        public void Track(float deltaTime)
        {
            bool moving = _hasPose && deltaTime > 0f;
            Capture();
            Quaternion parent = Quaternion.identity;
            for (int i = 0; i < _joints.Length; i++)
            {
                Quaternion pose = _poseRotations[i];
                Quaternion local = Quaternion.Inverse(parent) * pose;
                parent = pose;
                _poseSpins[i] = moving ? _jointFrames[i] * (Quaternion.Inverse(local) * AngularVelocity(_poseLocals[i], local, deltaTime)) : Vector3.zero;
                _poseLocals[i] = local;
            }
        }

        public void SaveBones()
        {
            for (int i = 0; i < _bones.Length; i++)
                _bones[i].GetLocalPositionAndRotation(out _localPositions[i], out _localRotations[i]);
        }

        public void RestoreBones()
        {
            for (int i = 0; i < _bones.Length; i++)
                _bones[i].SetLocalPositionAndRotation(_localPositions[i], _localRotations[i]);
        }

        public void ResetBones()
        {
            for (int i = 0; i < _bones.Length; i++)
                _bones[i].SetLocalPositionAndRotation(_restPositions[i], _restRotations[i]);
        }

        public void Capture()
        {
            Quaternion inverse = Quaternion.Inverse(_frame.rotation);
            Vector3 origin = _frame.position;
            for (int i = 0; i < _bones.Length; i++)
            {
                _posePositions[i] = inverse * (_bones[i].position - origin);
                _poseRotations[i] = inverse * _bones[i].rotation;
            }
            _hasPose = true;
        }

        public void Follow(float deltaTime)
        {
            Vector3 turn = _parent.angularVelocity * deltaTime;
            float angle = turn.magnitude;
            Quaternion rotation = angle > MinAngle * Mathf.Deg2Rad ? Quaternion.AngleAxis(angle * Mathf.Rad2Deg, turn / angle) * _parent.rotation : _parent.rotation;
            Follow(_parent.position + _parent.linearVelocity * deltaTime, rotation, deltaTime);
        }

        public void Follow(Vector3 origin, Quaternion rotation, float deltaTime)
        {
            if (!_hasPose) return;
            for (int i = 0; i < _bodies.Length; i++)
            {
                Rigidbody body = _bodies[i];
                Vector3 position = origin + rotation * _posePositions[i];
                Quaternion boneRotation = rotation * _poseRotations[i];
                _velocities[i] = (position - body.position) / deltaTime;
                _spins[i] = AngularVelocity(body.rotation, boneRotation, deltaTime);
                body.MovePosition(position);
                body.MoveRotation(boneRotation);
            }
        }

        public void Relocate(in Relocation relocation)
        {
            for (int i = 0; i < _bodies.Length; i++)
            {
                Rigidbody body = _bodies[i];
                Vector3 position = relocation.Move(body.position);
                Quaternion rotation = relocation.Rotate(body.rotation);
                _proxies[i].SetPositionAndRotation(position, rotation);
                body.position = position;
                body.rotation = rotation;
                _velocities[i] = Vector3.zero;
                _spins[i] = Vector3.zero;
                if (body.isKinematic) continue;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        public void WriteBones()
        {
            for (int i = 0; i < _bones.Length; i++)
                _bones[i].SetPositionAndRotation(_proxies[i].position, _proxies[i].rotation);
        }

        public void UpdateAnchor()
        {
            Vector3 point = _bones[0].parent.TransformPoint(_restPositions[0]);
            Vector3 anchor = _hosted ? _frame.InverseTransformPoint(point) : Quaternion.Inverse(_frame.rotation) * (point - _frame.position);
            if ((anchor - _anchor).sqrMagnitude < MinAnchorMoveSqr) return;
            _anchor = anchor;
            _root.connectedAnchor = anchor;
        }

        public void ApplyGravity(Vector3? gravityOverride)
        {
            bool overridden = gravityOverride.HasValue;
            if (overridden != _gravityOverridden)
            {
                _gravityOverridden = overridden;
                for (int i = 0; i < _bodies.Length; i++)
                    _bodies[i].useGravity = !overridden;
            }
            if (!overridden || _kinematic) return;
            Vector3 gravity = gravityOverride.Value;
            for (int i = 0; i < _bodies.Length; i++)
            {
                if (!_bodies[i].IsSleeping())
                    _bodies[i].AddForce(gravity, ForceMode.Acceleration);
            }
        }

        public void Register()
        {
            for (int i = 0; i < _colliders.Length; i++)
                _host.Register(_colliders[i], _collideWithBody && i > 0);
        }

        public void Hit(Collision collision)
        {
            Rigidbody other = collision.rigidbody;
            if (other == null || other.isKinematic || collision.contactCount == 0) return;
            Vector3 impulse = collision.impulse;
            if (impulse.sqrMagnitude < MinImpulseSqr) return;
            if (!_kinematic)
            {
                _host.ReportContact(impulse);
                return;
            }
            ContactPoint contact = collision.GetContact(0);
            if (Vector3.Dot(impulse, contact.normal) < 0f)
                impulse = -impulse;
            _host.ReportHit(impulse, contact.point);
        }

        private static void Configure(ConfigurableJoint joint, Rigidbody parent, in LimbJoint limits, float damping)
        {
            float low = Mathf.Clamp(Mathf.Min(limits.Low, 0f) * JointSign, -MaxLimit, MaxLimit);
            float high = Mathf.Clamp(Mathf.Max(limits.High, 0f) * JointSign, -MaxLimit, MaxLimit);
            JointDrive drive = new JointDrive { positionDamper = damping, maximumForce = float.MaxValue };
            joint.axis = limits.Axis;
            joint.secondaryAxis = limits.Secondary;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = Vector3.zero;
            joint.connectedBody = parent;
            joint.connectedAnchor = parent.transform.InverseTransformPoint(joint.transform.position);
            joint.xMotion = ConfigurableJointMotion.Locked;
            joint.yMotion = ConfigurableJointMotion.Locked;
            joint.zMotion = ConfigurableJointMotion.Locked;
            joint.angularXMotion = limits.High > limits.Low ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
            joint.angularYMotion = limits.Twist > 0f ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
            joint.angularZMotion = limits.Spread > 0f ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
            joint.lowAngularXLimit = new SoftJointLimit { limit = Mathf.Min(low, high) };
            joint.highAngularXLimit = new SoftJointLimit { limit = Mathf.Max(low, high) };
            joint.angularYLimit = new SoftJointLimit { limit = Mathf.Min(limits.Twist, MaxLimit) };
            joint.angularZLimit = new SoftJointLimit { limit = Mathf.Min(limits.Spread, MaxLimit) };
            joint.rotationDriveMode = RotationDriveMode.XYAndZ;
            joint.angularXDrive = drive;
            joint.angularYZDrive = drive;
            joint.enableCollision = false;
        }

        private static Quaternion JointFrame(in LimbJoint limits)
        {
            Vector3 forward = Vector3.Cross(limits.Axis, limits.Secondary);
            return Quaternion.LookRotation(forward, Vector3.Cross(forward, limits.Axis));
        }

        private void Connect()
        {
            Transform root = _proxies[0];
            Quaternion rotation = root.rotation;
            root.rotation = _parent.transform.rotation * _rootRest;
            _root.connectedBody = _parent;
            root.rotation = rotation;
        }

        private void AddLoad(int index, float mass, Vector3 point)
        {
            for (int i = 0; i <= index; i++)
                _inertias[i] += mass * (point - _proxies[i].position).sqrMagnitude;
            _spring = -1f;
            if (_parentChain != null)
                _parentChain.AddLoad(_parentIndex, mass, point);
        }

        private void Carry(bool carried)
        {
            if (carried == _carried) return;
            _carried = carried;
            _host.Carry(carried ? _mass : -_mass, carried ? _inertia : -_inertia);
        }

        private static Vector3 AngularVelocity(Quaternion from, Quaternion to, float deltaTime)
        {
            Quaternion delta = to * Quaternion.Inverse(from);
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            return angle > MinAngle ? axis * (angle * Mathf.Deg2Rad / deltaTime) : Vector3.zero;
        }
    }
}
