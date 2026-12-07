using System;
using TARS.SoftBody;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    [RequireComponent(typeof(SoftBodyCluster))]
    public class SampleSoftBodyLaunch : MonoBehaviour
    {
        [SerializeField] private Vector3 _velocity = new Vector3(5f, 0f, 0f);

        private void Start()
        {
            ReadOnlySpan<Rigidbody> bodies = GetComponent<SoftBodyCluster>().Bodies;
            for (int i = 0; i < bodies.Length; i++)
                bodies[i].linearVelocity = _velocity;
        }
    }
}
