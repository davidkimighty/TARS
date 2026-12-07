using UnityEngine;
using UnityEngine.InputSystem;

namespace TARS.ProceduralAnimation.Samples
{
    [RequireComponent(typeof(LegRig))]
    public class SampleSurfaceMovement : MonoBehaviour
    {
        private const float MinUpSqr = 1e-6f;

        [SerializeField] private InputAction _moveAction;
        [SerializeField] private InputAction _turnAction;
        [SerializeField] private InputAction _runAction;
        [SerializeField, Min(0f)] private float _moveSpeed = 1f;
        [SerializeField, Min(0f)] private float _runSpeed = 2f;
        [SerializeField, Min(0f)] private float _acceleration = 3f;
        [SerializeField, Min(0f)] private float _turnSpeed = 90f;
        [SerializeField, Min(0f)] private float _alignSharpness = 8f;
        [SerializeField, Min(0f)] private float _stickSharpness = 10f;
        [SerializeField, Min(0f)] private float _height;
        [SerializeField, Min(0f)] private float _probeRadius = 0.05f;
        [SerializeField] private LayerMask _groundMask = ~0;

        private LegRig _rig;
        private Vector3 _velocity;

        private void Awake()
        {
            _rig = GetComponent<LegRig>();
        }

        private void OnEnable()
        {
            _moveAction.Enable();
            _turnAction.Enable();
            _runAction.Enable();
        }

        private void Start()
        {
            if (_height <= 0f && Physics.Raycast(transform.position, -transform.up, out RaycastHit hit, float.MaxValue, _groundMask, QueryTriggerInteraction.Ignore))
                _height = hit.distance;
        }

        private void Update()
        {
            float deltaTime = Time.deltaTime;
            Vector3 up = _rig.SurfaceUp.sqrMagnitude > MinUpSqr ? _rig.SurfaceUp : transform.up;
            Quaternion aligned = Quaternion.FromToRotation(transform.up, up) * transform.rotation;
            transform.rotation = Quaternion.Slerp(transform.rotation, aligned, 1f - Mathf.Exp(-_alignSharpness * deltaTime));
            transform.Rotate(0f, _turnAction.ReadValue<float>() * _turnSpeed * deltaTime, 0f, Space.Self);
            Vector2 move = _moveAction.ReadValue<Vector2>();
            float speed = _runAction.IsPressed() ? _runSpeed : _moveSpeed;
            Vector3 targetVelocity = transform.TransformDirection(new Vector3(move.x, 0f, move.y)) * speed;
            _velocity = Vector3.MoveTowards(_velocity, targetVelocity, _acceleration * deltaTime);
            Vector3 position = transform.position + _velocity * deltaTime;
            Vector3 bodyUp = transform.up;
            if (Physics.SphereCast(position + bodyUp * _height, _probeRadius, -bodyUp, out RaycastHit hit, _height * 3f, _groundMask, QueryTriggerInteraction.Ignore))
            {
                float offset = hit.distance + _probeRadius - 2f * _height;
                position -= bodyUp * (offset * (1f - Mathf.Exp(-_stickSharpness * deltaTime)));
            }
            Vector3 velocity = (position - transform.position) / deltaTime;
            transform.position = position;
            _rig.SetMotion(velocity, targetVelocity);
        }

        private void OnDisable()
        {
            _moveAction.Disable();
            _turnAction.Disable();
            _runAction.Disable();
        }

        private void Reset()
        {
            _moveAction = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            _moveAction.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _turnAction = new InputAction("Turn", InputActionType.Value, expectedControlType: "Axis");
            _turnAction.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/q").With("Positive", "<Keyboard>/e");
            _runAction = new InputAction("Run", InputActionType.Button, "<Keyboard>/leftShift");
        }
    }
}
