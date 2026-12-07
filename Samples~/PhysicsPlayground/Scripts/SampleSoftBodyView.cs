using System;
using TARS.SoftBody;
using UnityEngine;
using UnityEngine.Rendering;

namespace TARS.PhysicsPlayground.Samples
{
    [ExecuteAlways]
    [RequireComponent(typeof(SoftBodyCluster))]
    public class SampleSoftBodyView : MonoBehaviour
    {
        [SerializeField] private Mesh _mesh;
        [SerializeField] private Material _material;
        [SerializeField] private SoftBodyCluster _cluster;

        private void OnEnable()
        {
            if (!Application.isPlaying)
                RenderPipelineManager.beginCameraRendering += DrawPreview;
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            ReadOnlySpan<Rigidbody> bodies = _cluster.Bodies;
            for (int i = 0; i < bodies.Length; i++)
                CreateView(bodies[i].transform, _cluster.Radius);
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= DrawPreview;
        }

        private static float LargestScale(Vector3 scale)
        {
            return Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private void DrawPreview(ScriptableRenderContext context, Camera camera)
        {
            if (_cluster == null || _cluster.Shape == null || _mesh == null || _material == null) return;
            ReadOnlySpan<Vector3> slots = _cluster.Shape.Slots;
            float scale = LargestScale(transform.lossyScale);
            Vector3 size = Vector3.one * (_cluster.Shape.Radius * 2f * scale);
            RenderParams parameters = new RenderParams(_material) { layer = gameObject.layer, camera = camera };
            for (int i = 0; i < slots.Length; i++)
                Graphics.RenderMesh(parameters, _mesh, 0, Matrix4x4.TRS(transform.position + transform.rotation * (slots[i] * scale), Quaternion.identity, size));
        }

        private void CreateView(Transform body, float radius)
        {
            GameObject view = new GameObject("View");
            view.transform.SetParent(body, false);
            view.transform.localScale = Vector3.one * (radius * 2f / LargestScale(body.lossyScale));
            view.AddComponent<MeshFilter>().sharedMesh = _mesh;
            view.AddComponent<MeshRenderer>().sharedMaterial = _material;
        }
    }
}
