using UnityEditor;
using UnityEngine;

namespace TARS.Ropes
{
    public class ChainLinkMeshCreator : EditorWindow
    {
        private const float MinSize = 0.001f;
        private const int MinSegments = 3;
        private const int MaxSegments = 32;
        private const int Arcs = 2;
        private const int QuadIndices = 6;
        private const string DefaultName = "Chain Link Mesh";
        private const string MeshExtension = "asset";

        [SerializeField, Min(MinSize)] private float _length = 0.12f;
        [SerializeField, Min(MinSize)] private float _width = 0.07f;
        [SerializeField, Min(MinSize)] private float _wireRadius = 0.01f;
        [SerializeField, Range(MinSegments, MaxSegments)] private int _arcSegments = 8;
        [SerializeField, Range(MinSegments, MaxSegments)] private int _wireSegments = 8;

        private SerializedObject _serialized;

        private void OnEnable()
        {
            _serialized = new SerializedObject(this);
        }

        private void OnGUI()
        {
            _serialized.Update();
            EditorGUILayout.PropertyField(_serialized.FindProperty(nameof(_length)));
            EditorGUILayout.PropertyField(_serialized.FindProperty(nameof(_width)));
            EditorGUILayout.PropertyField(_serialized.FindProperty(nameof(_wireRadius)));
            EditorGUILayout.PropertyField(_serialized.FindProperty(nameof(_arcSegments)));
            EditorGUILayout.PropertyField(_serialized.FindProperty(nameof(_wireSegments)));
            _serialized.ApplyModifiedProperties();
            EditorGUILayout.HelpBox($"Chain renderer pitch: {Pitch(_length, _wireRadius):0.###}", MessageType.Info);
            if (!GUILayout.Button("Create...")) return;
            string path = EditorUtility.SaveFilePanelInProject("Create Chain Link Mesh", DefaultName, MeshExtension, "Choose where to save the chain link mesh.");
            if (string.IsNullOrEmpty(path)) return;
            Mesh mesh = Build(_length, _width, _wireRadius, _arcSegments, _wireSegments);
            AssetDatabase.CreateAsset(mesh, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = mesh;
            EditorGUIUtility.PingObject(mesh);
            GUIUtility.ExitGUI();
        }

        [MenuItem("Tools/TARS/Chain Link Mesh Creator")]
        public static void Open()
        {
            GetWindow<ChainLinkMeshCreator>("Chain Link Mesh Creator");
        }

        public static float Pitch(float length, float wireRadius)
        {
            return length - 4f * wireRadius;
        }

        public static Mesh Build(float length, float width, float wireRadius, int arcSegments, int wireSegments)
        {
            float bend = Mathf.Max(0.5f * width - wireRadius, MinSize);
            float reach = Mathf.Max(0.5f * length - wireRadius - bend, 0f);
            int steps = Arcs * (arcSegments + 1);
            int ring = wireSegments + 1;
            Vector3[] vertices = new Vector3[(steps + 1) * ring];
            Vector3[] normals = new Vector3[vertices.Length];
            Vector2[] uvs = new Vector2[vertices.Length];
            int[] triangles = new int[steps * wireSegments * QuadIndices];
            for (int i = 0; i <= steps; i++)
            {
                int step = i % steps;
                int arc = step / (arcSegments + 1);
                float angle = Mathf.PI * (arc + (float)(step % (arcSegments + 1)) / arcSegments);
                Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 center = outward * bend + Vector3.forward * (arc == 0 ? reach : -reach);
                for (int j = 0; j < ring; j++)
                {
                    float around = 2f * Mathf.PI * j / wireSegments;
                    Vector3 normal = outward * Mathf.Cos(around) + Vector3.up * Mathf.Sin(around);
                    int index = i * ring + j;
                    vertices[index] = center + normal * wireRadius;
                    normals[index] = normal;
                    uvs[index] = new Vector2((float)i / steps, (float)j / wireSegments);
                }
            }
            int next = 0;
            for (int i = 0; i < steps; i++)
            {
                for (int j = 0; j < wireSegments; j++)
                {
                    int near = i * ring + j;
                    int far = near + ring;
                    triangles[next++] = near;
                    triangles[next++] = near + 1;
                    triangles[next++] = far;
                    triangles[next++] = near + 1;
                    triangles[next++] = far + 1;
                    triangles[next++] = far;
                }
            }
            Mesh mesh = new Mesh { name = DefaultName, vertices = vertices, normals = normals, uv = uvs, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
