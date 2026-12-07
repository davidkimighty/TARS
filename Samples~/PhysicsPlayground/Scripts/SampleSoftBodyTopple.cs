using System;
using TARS.SoftBody;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    [RequireComponent(typeof(SoftBodyCluster), typeof(SoftBodyPosture))]
    public class SampleSoftBodyTopple : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float _interval = 5f;
        [SerializeField, Min(0f)] private float _limpTime = 1.5f;
        [SerializeField] private Vector3 _push = new Vector3(3f, 0f, 0f);

        private SoftBodyCluster _cluster;
        private SoftBodyPosture _posture;
        private float _time;

        private void Awake()
        {
            _cluster = GetComponent<SoftBodyCluster>();
            _posture = GetComponent<SoftBodyPosture>();
        }

        private void FixedUpdate()
        {
            _time += Time.fixedDeltaTime;
            if (_time < (_posture.IsActive ? _interval : _limpTime)) return;
            _time = 0f;
            if (_posture.IsActive)
                Topple();
            else
                _posture.SetActive(true);
        }

        private void OnDisable()
        {
            _time = 0f;
            if (_posture != null)
                _posture.SetActive(true);
        }

        private void Topple()
        {
            _posture.SetActive(false);
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            float lowest = float.MaxValue;
            for (int i = 0; i < bodies.Length; i++)
                lowest = Mathf.Min(lowest, bodies[i].position.y);
            for (int i = 0; i < bodies.Length; i++)
                bodies[i].AddForce(_push * (bodies[i].position.y - lowest), ForceMode.VelocityChange);
            _push = -_push;
        }
    }
}
