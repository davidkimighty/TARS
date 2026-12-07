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
        private const float RodInertia = 1f / 12f;
        private const string ShapeName = "Shape";

        private readonly LimbHost _host;
        private readonly Transform[] _bones;
        private readonly Transform[] _proxies;
        private readonly Rigidbody[] _bodies;
        private readonly Collider[] _colliders;
        private readonly Vector3[] _restPositions;
        private readonly Vector3[] _posePositions;
        private readonly Quaternion[] _poseRotations;
        private readonly Vector3[] _velocities;
        private readonly Vector3[] _spins;
        private readonly ConfigurableJoint _root;
        private readonly ConfigurableJointMotion _rootSwing;
        private readonly ConfigurableJointMotion _rootTwist;
        private readonly ConfigurableJointMotion _rootSpread;
        private readonly Quaternion _rootRest;
        private readonly bool _collideWithBody;
        private Vector3 _anchor;
        private bool _kinematic;
        private bool _hasPose;
        private bool _gravityOverridden;

        public ReadOnlySpan<Rigidbody> Bodies => _bodies;
        public ReadOnlySpan<Collider> Colliders => _colliders;

        public LimbChain(LimbHost host, Transform container, ReadOnlySpan<Transform> bones, ReadOnlySpan<LimbJoint> joints, float mass, float radius, Vector3 tipAxis, float tipLength, float tipRadius, float damping, bool collideWithBody)
        {
            int count = bones.Length;
            int last = count - 1;
            _host = host;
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
            for (int i = 0; i < count; i++)
                centers[i] = bones[i].position + bones[i].rotation * axes[i] * (lengths[i] * 0.5f);
            int layer = container.gameObject.layer;
            Rigidbody parent = host.Body;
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
                _proxies[i] = proxy.transform;
                _bodies[i] = body;
                _colliders[i] = capsule;
                _restPositions[i] = bone.localPosition;
                parent = body;
            }
            _root = root;
            _rootSwing = _root.angularXMotion;
            _rootTwist = _root.angularYMotion;
            _rootSpread = _root.angularZMotion;
            _rootRest = Quaternion.Inverse(host.Body.transform.rotation) * bones[0].rotation;
            _anchor = _root.connectedAnchor;
        }

        public static Vector3 SegmentAxis(ReadOnlySpan<Transform> bones, int index)
        {
            return bones[index].InverseTransformDirection(bones[index + 1].position - bones[index].position).normalized;
        }

        public void SetKinematic(bool kinematic)
        {
            _kinematic = kinematic;
            _hasPose = false;
            if (kinematic)
            {
                _root.connectedBody = null;
            }
            else if (_root.connectedBody == null)
            {
                Transform root = _proxies[0];
                Quaternion rotation = root.rotation;
                root.rotation = _host.Body.transform.rotation * _rootRest;
                _root.connectedBody = _host.Body;
                root.rotation = rotation;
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

        public void Capture(Transform frame)
        {
            Quaternion inverse = Quaternion.Inverse(frame.rotation);
            Vector3 origin = frame.position;
            for (int i = 0; i < _bones.Length; i++)
            {
                _posePositions[i] = inverse * (_bones[i].position - origin);
                _poseRotations[i] = inverse * _bones[i].rotation;
            }
            _hasPose = true;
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
            Vector3 anchor = _host.Body.transform.InverseTransformPoint(_bones[0].parent.TransformPoint(_restPositions[0]));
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
            if (!_kinematic) return;
            Rigidbody other = collision.rigidbody;
            if (other == null || other.isKinematic || collision.contactCount == 0) return;
            Vector3 impulse = collision.impulse;
            if (impulse.sqrMagnitude < MinImpulseSqr) return;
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
