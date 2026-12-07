using UnityEngine;

namespace TARS.SoftBody
{
    public abstract class SoftBodyController : MonoBehaviour
    {
        internal abstract bool CanSleep { get; }

        internal abstract void Step(SoftBodyState state, float deltaTime);

        internal virtual void Restart()
        {
        }
    }
}
