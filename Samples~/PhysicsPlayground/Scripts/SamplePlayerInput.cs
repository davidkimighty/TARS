using System.Collections.Generic;
using TARS.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TARS.PhysicsPlayground.Samples
{
    public class SamplePlayerInput : MonoBehaviour
    {
        [SerializeField] private InputAction _moveAction;
        [SerializeField] private InputAction _jumpAction;
        [SerializeField] private InputAction _runAction;
        [SerializeField] private InputAction _crouchAction;
        [SerializeField] private InputAction _switchAction;
        [SerializeField] private MonoBehaviour[] _characters;
        [SerializeField] private SampleCamera _camera;
        [SerializeField, Range(0f, 1f)] private float _walkScale = 0.4f;

        private readonly List<ILocomotion> _locomotions = new List<ILocomotion>();
        private readonly List<Behaviour> _paused = new List<Behaviour>();
        private ILocomotion _possessed;
        private int _index = -1;

        public ILocomotion Possessed => _possessed;

        private void Awake()
        {
            if (_camera == null && Camera.main != null)
                _camera = Camera.main.GetComponent<SampleCamera>();
            foreach (MonoBehaviour character in _characters)
            {
                if (character is ILocomotion locomotion)
                    _locomotions.Add(locomotion);
            }
        }

        private void OnEnable()
        {
            _moveAction.Enable();
            _jumpAction.Enable();
            _runAction.Enable();
            _crouchAction.Enable();
            _switchAction.Enable();
        }

        private void Start()
        {
            Possess(0);
        }

        private void Update()
        {
            if (_switchAction.WasPressedThisFrame())
                Possess(_index + 1);
            if (_possessed == null) return;
            Vector2 input = Vector2.ClampMagnitude(_moveAction.ReadValue<Vector2>(), 1f);
            Transform view = _camera != null ? _camera.transform : null;
            Vector3 forward = view != null ? Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float speed = _possessed.MaxSpeed * (_runAction.IsPressed() ? 1f : _walkScale);
            _possessed.Move((forward * input.y + right * input.x) * speed);
            if (_jumpAction.WasPressedThisFrame())
                _possessed.Jump();
            if (_jumpAction.WasReleasedThisFrame())
                _possessed.ReleaseJump();
            _possessed.Crouch(_crouchAction.IsPressed());
        }

        private void OnDisable()
        {
            _moveAction.Disable();
            _jumpAction.Disable();
            _runAction.Disable();
            _crouchAction.Disable();
            _switchAction.Disable();
            Release();
        }

        private void Reset()
        {
            _moveAction = CreateMoveAction();
            _jumpAction = CreateJumpAction();
            _runAction = new InputAction("Run", InputActionType.Button, "<Keyboard>/leftShift");
            _crouchAction = CreateCrouchAction();
            _switchAction = CreateSwitchAction();
        }

        public void Possess(int index)
        {
            Release();
            if (_locomotions.Count == 0) return;
            _index = (index % _locomotions.Count + _locomotions.Count) % _locomotions.Count;
            _possessed = _locomotions[_index];
            if (_possessed is Component component)
                PauseDrivers(component);
            if (_camera != null)
                _camera.Follow(_possessed);
        }

        private void Release()
        {
            if (_possessed is Component component && component != null)
            {
                _possessed.Move(Vector3.zero);
                _possessed.ReleaseJump();
                _possessed.Crouch(false);
            }
            _possessed = null;
            foreach (Behaviour behaviour in _paused)
            {
                if (behaviour != null)
                    behaviour.enabled = true;
            }
            _paused.Clear();
        }

        private void PauseDrivers(Component character)
        {
            Pause(character.GetComponent<MoveToTarget>());
            Pause(character.GetComponent<SampleHop>());
            Pause(character.GetComponent<SampleSoftBodyTopple>());
        }

        private void Pause(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled) return;
            behaviour.enabled = false;
            _paused.Add(behaviour);
        }

        private static InputAction CreateMoveAction()
        {
            InputAction action = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
            action.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            action.AddBinding("<Gamepad>/leftStick");
            return action;
        }

        private static InputAction CreateCrouchAction()
        {
            InputAction action = new InputAction("Crouch", InputActionType.Button, "<Keyboard>/c");
            action.AddBinding("<Keyboard>/leftCtrl");
            action.AddBinding("<Gamepad>/buttonEast");
            return action;
        }

        private static InputAction CreateJumpAction()
        {
            InputAction action = new InputAction("Jump", InputActionType.Button, "<Keyboard>/space");
            action.AddBinding("<Gamepad>/buttonSouth");
            return action;
        }

        private static InputAction CreateSwitchAction()
        {
            InputAction action = new InputAction("Switch", InputActionType.Button, "<Keyboard>/tab");
            action.AddBinding("<Gamepad>/rightShoulder");
            return action;
        }
    }
}
