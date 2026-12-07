namespace TARS.Core
{
    public enum JumpEvent { None, Launch, Cut }

    public class JumpState
    {
        private float _sinceGrounded = float.MaxValue;
        private float _sincePressed = float.MaxValue;
        private float _crouchTime = -1f;
        private bool _isRising;
        private bool _released;

        public bool IsRising => _isRising;
        public bool IsCrouching => _crouchTime >= 0f;
        public bool IsJumping => _isRising || IsCrouching;
        public float CrouchTime => _crouchTime;

        public void Press()
        {
            _sincePressed = 0f;
            _released = false;
        }

        public void Release()
        {
            _released = true;
        }

        public bool IsBuffered(float buffer)
        {
            return _sincePressed <= buffer;
        }

        public void Reset()
        {
            _sinceGrounded = float.MaxValue;
            _sincePressed = float.MaxValue;
            _crouchTime = -1f;
            _isRising = false;
            _released = false;
        }

        public JumpEvent Step(bool grounded, bool able, float rise, float buffer, float coyoteTime, float crouchTime, float deltaTime)
        {
            JumpEvent result = JumpEvent.None;
            if (_isRising && rise <= 0f)
                _isRising = false;
            if (_isRising && _released)
            {
                _released = false;
                result = JumpEvent.Cut;
            }
            _sinceGrounded = grounded && !_isRising ? 0f : _sinceGrounded + deltaTime;
            _sincePressed += deltaTime;
            if (!able)
                _crouchTime = -1f;
            if (able && _crouchTime < 0f && !_isRising && _sincePressed <= buffer && _sinceGrounded <= coyoteTime)
            {
                _crouchTime = 0f;
                _sincePressed = float.MaxValue;
            }
            if (_crouchTime >= crouchTime)
            {
                _crouchTime = -1f;
                _isRising = true;
                return JumpEvent.Launch;
            }
            if (_crouchTime >= 0f)
                _crouchTime += deltaTime;
            return result;
        }
    }
}
