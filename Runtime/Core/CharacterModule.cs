using UnityEngine;

namespace TARS.Core
{
    [RequireComponent(typeof(PhysicsCharacter))]
    public abstract class CharacterModule : MonoBehaviour
    {
        private PhysicsCharacter _character;

        protected PhysicsCharacter Character => _character;
        protected internal virtual bool CanRest => true;

        protected virtual void Awake()
        {
            _character = GetComponent<PhysicsCharacter>();
        }

        protected virtual void OnEnable()
        {
            _character.Add(this);
        }

        protected virtual void OnDisable()
        {
            if (_character != null)
                _character.Remove(this);
        }

        protected internal abstract void Step(PhysicsCharacter character, float deltaTime);

        protected internal virtual void Restart()
        {
        }
    }
}
