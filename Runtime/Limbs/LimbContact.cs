using UnityEngine;

namespace TARS.Limbs
{
    internal class LimbContact : MonoBehaviour
    {
        private LimbChain _chain;

        private void OnCollisionEnter(Collision collision)
        {
            _chain.Hit(collision);
        }

        private void OnCollisionStay(Collision collision)
        {
            _chain.Hit(collision);
        }

        public void Bind(LimbChain chain)
        {
            _chain = chain;
        }
    }
}
