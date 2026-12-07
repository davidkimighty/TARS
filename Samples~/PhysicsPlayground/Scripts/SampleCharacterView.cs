using System;
using UnityEngine;

namespace TARS.PhysicsPlayground.Samples
{
    [RequireComponent(typeof(CapsuleCollider))]
    public class SampleCharacterView : MonoBehaviour
    {
        [SerializeField] private Transform _body;
        [SerializeField] private Transform _head;
        [SerializeField] private Transform[] _shoulders = Array.Empty<Transform>();

        private CapsuleCollider _capsule;
        private float _headDepth;
        private float[] _shoulderDepths;

        private void Awake()
        {
            _capsule = GetComponent<CapsuleCollider>();
            _headDepth = Top() - _head.localPosition.y;
            _shoulderDepths = new float[_shoulders.Length];
            for (int i = 0; i < _shoulders.Length; i++)
                _shoulderDepths[i] = Top() - _shoulders[i].localPosition.y;
        }

        private void LateUpdate()
        {
            float diameter = _capsule.radius * 2f;
            _body.localPosition = _capsule.center;
            _body.localScale = new Vector3(diameter, _capsule.height * 0.5f, diameter);
            Vector3 head = _head.localPosition;
            head.y = Top() - _headDepth;
            _head.localPosition = head;
            for (int i = 0; i < _shoulders.Length; i++)
            {
                Vector3 shoulder = _shoulders[i].localPosition;
                shoulder.y = Top() - _shoulderDepths[i];
                _shoulders[i].localPosition = shoulder;
            }
        }

        private float Top()
        {
            return _capsule.center.y + _capsule.height * 0.5f;
        }
    }
}
