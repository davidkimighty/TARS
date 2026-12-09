using TARS.Limbs;
using UnityEngine;

namespace TARS.ActiveRagdoll.Samples
{
    public class SampleFace : MonoBehaviour
    {
        [SerializeField] private CharacterKnockdown _knockdown;
        [SerializeField] private GameObject _normal;
        [SerializeField] private GameObject _hurt;

        private void OnEnable()
        {
            _knockdown.Fell += ShowHurt;
            _knockdown.Recovered += ShowNormal;
        }

        private void OnDisable()
        {
            _knockdown.Fell -= ShowHurt;
            _knockdown.Recovered -= ShowNormal;
        }

        private void ShowHurt()
        {
            Show(true);
        }

        private void ShowNormal()
        {
            Show(false);
        }

        private void Show(bool hurt)
        {
            _normal.SetActive(!hurt);
            _hurt.SetActive(hurt);
        }
    }
}
