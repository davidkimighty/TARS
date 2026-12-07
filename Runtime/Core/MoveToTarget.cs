using System;
using UnityEngine;

namespace TARS.Core
{
    public class MoveToTarget : MonoBehaviour, IFixedStep
    {
        public enum RouteMode
        {
            Once,
            Loop,
            PingPong
        }

        private const float FollowSlack = 2f;

        [SerializeField] private Transform[] _waypoints = Array.Empty<Transform>();
        [SerializeField] private RouteMode _mode = RouteMode.Loop;
        [SerializeField, Min(0f)] private float _speed;
        [SerializeField, Min(0.01f)] private float _arriveDistance = 0.3f;
        [SerializeField, Min(0f)] private float _slowDistance = 1.5f;
        [SerializeField, Min(0f)] private float _waitTime;

        private ILocomotion _locomotion;
        private Transform _follow;
        private Vector3 _point;
        private bool _hasPoint;
        private bool _isFollowing;
        private bool _isStopped;
        private bool _hasArrived;
        private int _index;
        private int _step = 1;
        private float _waiting;

        public event Action<int> Arrived;

        public ILocomotion Locomotion => _locomotion;
        public RouteMode Mode => _mode;
        public int Index => _index;
        public bool IsStopped => _isStopped;
        public bool HasArrived => _hasArrived;
        public bool IsWaiting => _waiting > 0f;
        public float Speed
        {
            get => _speed;
            set => _speed = Mathf.Max(0f, value);
        }
        private bool HasRoute => _waypoints != null && _waypoints.Length > 0;
        private bool IsStopAhead => _hasPoint || _isFollowing || _waitTime > 0f || _mode == RouteMode.Once && _index == _waypoints.Length - 1 || _mode == RouteMode.PingPong && (_index + _step < 0 || _index + _step >= _waypoints.Length);

        private void Awake()
        {
            _locomotion = GetComponent<ILocomotion>();
        }

        private void OnEnable()
        {
            SimulationLoop.Add(FixedPhase.Steer, this);
        }

        private void OnDisable()
        {
            SimulationLoop.Remove(FixedPhase.Steer, this);
            if (_locomotion is Component component && component != null)
                _locomotion.Move(Vector3.zero);
        }

        void IFixedStep.FixedStep(float deltaTime)
        {
            if (_locomotion == null || _isStopped) return;
            _locomotion.Move(Steer(deltaTime));
        }

        public void SetTarget(Vector3 point)
        {
            _point = point;
            _hasPoint = true;
            _isFollowing = false;
            _follow = null;
            _hasArrived = false;
            _waiting = 0f;
        }

        public void SetTarget(Transform target)
        {
            _follow = target;
            _isFollowing = target != null;
            _hasPoint = false;
            _hasArrived = false;
            _waiting = 0f;
        }

        public void SetRoute(Transform[] waypoints, RouteMode mode)
        {
            _waypoints = waypoints ?? Array.Empty<Transform>();
            _mode = mode;
            ClearTarget();
        }

        public void ClearTarget()
        {
            _hasPoint = false;
            _isFollowing = false;
            _follow = null;
            Restart();
        }

        public void Restart()
        {
            _index = 0;
            _step = 1;
            _waiting = 0f;
            _hasArrived = false;
        }

        public void Stop()
        {
            _isStopped = true;
            if (_locomotion != null)
                _locomotion.Move(Vector3.zero);
        }

        public void Resume()
        {
            _isStopped = false;
        }

        private Vector3 Steer(float deltaTime)
        {
            if (_waiting > 0f)
            {
                _waiting -= deltaTime;
                return Vector3.zero;
            }
            Vector3 up = _locomotion.Up;
            if (!TryGetOffset(up, out Vector3 offset)) return Vector3.zero;
            float arrive = _arriveDistance * _arriveDistance;
            if (_hasArrived && _isFollowing)
            {
                if (offset.sqrMagnitude <= arrive * FollowSlack * FollowSlack) return Vector3.zero;
                _hasArrived = false;
            }
            if (offset.sqrMagnitude <= arrive)
            {
                Reach();
                if (_waiting > 0f || !TryGetOffset(up, out offset) || offset.sqrMagnitude <= arrive) return Vector3.zero;
            }
            float distance = offset.magnitude;
            float speed = _speed > 0f ? _speed : _locomotion.MaxSpeed;
            if (_slowDistance > 0f && IsStopAhead)
                speed *= Mathf.Min(1f, distance / _slowDistance);
            return offset * (speed / distance);
        }

        private bool TryGetOffset(Vector3 up, out Vector3 offset)
        {
            offset = Vector3.zero;
            Vector3 goal;
            if (_isFollowing)
            {
                if (_follow == null) return false;
                goal = _follow.position;
            }
            else if (_hasPoint)
            {
                if (_hasArrived) return false;
                goal = _point;
            }
            else
            {
                if (_hasArrived || !HasRoute || _waypoints[_index] == null) return false;
                goal = _waypoints[_index].position;
            }
            offset = Vector3.ProjectOnPlane(goal - _locomotion.Position, up);
            return true;
        }

        private void Reach()
        {
            if (_hasPoint || _isFollowing)
            {
                _hasArrived = true;
                Arrived?.Invoke(-1);
                return;
            }
            int reached = _index;
            int next = _index + _step;
            if (next < 0 || next >= _waypoints.Length)
            {
                if (_mode == RouteMode.Once)
                    _hasArrived = true;
                else if (_mode == RouteMode.Loop)
                    next = 0;
                else
                    _step = -_step;
                if (_mode == RouteMode.PingPong)
                    next = Mathf.Clamp(_index + _step, 0, _waypoints.Length - 1);
            }
            if (!_hasArrived)
            {
                _index = next;
                _waiting = _waitTime;
            }
            Arrived?.Invoke(reached);
        }
    }
}
