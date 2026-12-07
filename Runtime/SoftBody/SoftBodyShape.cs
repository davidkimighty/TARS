using System;
using UnityEngine;

namespace TARS.SoftBody
{
    [CreateAssetMenu(menuName = "TARS/Soft Body/Shape", fileName = "SoftBodyShape")]
    public class SoftBodyShape : ScriptableObject
    {
        private const int MinBodyCount = 4;
        private const int MaxBodyCount = 64;
        private const float MinLinkRange = 1f;
        private const float MaxLinkRange = 3f;
        private const float MinRadiusScale = 0.5f;
        private const float MaxRadiusScale = 1f;
        private const float MinSize = 0.01f;

        [SerializeField, Range(MinBodyCount, MaxBodyCount)] private int _bodyCount = 26;
        [SerializeField] private Vector3 _size = new Vector3(1f, 1.6f, 1f);
        [SerializeField, Range(MinLinkRange, MaxLinkRange)] private float _linkRange = 2.4f;
        [SerializeField, Range(MinRadiusScale, MaxRadiusScale)] private float _radiusScale = 0.75f;
        [SerializeField, HideInInspector] private Vector3[] _slots = Array.Empty<Vector3>();
        [SerializeField, HideInInspector] private SoftBodyLink[] _links = Array.Empty<SoftBodyLink>();
        [SerializeField, HideInInspector] private float _spacing;
        [SerializeField, HideInInspector] private float _radius;

        public ReadOnlySpan<Vector3> Slots => _slots;
        public ReadOnlySpan<SoftBodyLink> Links => _links;
        public float Spacing => _spacing;
        public float Radius => _radius;

        private void OnValidate()
        {
            _size = Vector3.Max(_size, Vector3.one * MinSize);
        }

        public SoftBodyShapeError Generate()
        {
            Vector3[] slots = SoftBodyShapeBuilder.PlaceSlots(_bodyCount, _size);
            SoftBodyShapeBuilder.FitHeight(slots, _size.y, _radiusScale);
            float spacing = SoftBodyShapeBuilder.MeasureSpacing(slots);
            SoftBodyLink[] links = SoftBodyShapeBuilder.Connect(slots, spacing * _linkRange);
            SoftBodyShapeError error = SoftBodyShapeBuilder.Validate(slots.Length, links);
            if (error != SoftBodyShapeError.None)
                return error;
            _slots = slots;
            _links = links;
            _spacing = spacing;
            _radius = spacing * _radiusScale;
            return SoftBodyShapeError.None;
        }
    }
}
