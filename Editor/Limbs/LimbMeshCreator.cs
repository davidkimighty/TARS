using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TARS.Limbs
{
    public class LimbMeshCreator : EditorWindow
    {
        private const int MinBones = 2;
        private const int MaxBones = 32;
        private const float MinLength = 0.01f;
        private const float MinPreviewHeight = 160f;
        private const float FieldOfView = 30f;
        private const float ClipMargin = 2f;
        private const float OrbitSpeed = 0.5f;
        private const float MaxPitch = 89f;
        private const float JointSize = 6f;
        private const string DefaultName = "Limb";
        private const string BoneName = "Bone";
        private const string MeshSuffix = " Mesh";
        private const string PrefabExtension = "prefab";
        private const string MeshExtension = "asset";
        private const string BuiltinMaterial = "Default-Material.mat";

        private static readonly Vector2 DefaultOrbit = new Vector2(-30f, 15f);
        private static readonly Vector3 LightAngles = new Vector3(40f, 40f, 0f);
        private static readonly Color AmbientColor = new Color(0.25f, 0.25f, 0.25f);
        private static readonly Color JointColor = new Color(1f, 0.6f, 0.1f);

        [SerializeField, Range(MinBones, MaxBones)] private int _boneCount = 3;
        [SerializeField, Min(MinLength)] private float _length = 0.8f;
        [SerializeField] private LimbMeshShape _shape = new LimbMeshShape();
        [SerializeField] private Material _material;

        private SerializedObject _serialized;
        private SerializedProperty _boneCountProperty;
        private SerializedProperty _lengthProperty;
        private SerializedProperty _shapeProperty;
        private SerializedProperty _materialProperty;
        private PreviewRenderUtility _preview;
        private Mesh _mesh;
        private Vector3[] _joints = Array.Empty<Vector3>();
        private Vector3[] _markers = Array.Empty<Vector3>();
        private Vector2 _orbit = DefaultOrbit;

        private Material LimbMaterial => _material != null ? _material : DefaultMaterial();

        private void OnEnable()
        {
            _serialized = new SerializedObject(this);
            _boneCountProperty = _serialized.FindProperty("_boneCount");
            _lengthProperty = _serialized.FindProperty("_length");
            _shapeProperty = _serialized.FindProperty("_shape");
            _materialProperty = _serialized.FindProperty("_material");
            _mesh = new Mesh { name = DefaultName, hideFlags = HideFlags.HideAndDontSave };
            _preview = new PreviewRenderUtility();
            _preview.camera.fieldOfView = FieldOfView;
            _preview.ambientColor = AmbientColor;
            _preview.lights[0].transform.rotation = Quaternion.Euler(LightAngles);
            Undo.undoRedoPerformed += OnUndoRedo;
            Rebuild();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            _preview.Cleanup();
            DestroyImmediate(_mesh);
        }

        private void OnGUI()
        {
            _serialized.Update();
            EditorGUILayout.PropertyField(_boneCountProperty);
            EditorGUILayout.PropertyField(_lengthProperty);
            SerializedProperty child = _shapeProperty.Copy();
            SerializedProperty end = _shapeProperty.GetEndProperty();
            for (bool more = child.NextVisible(true); more && !SerializedProperty.EqualContents(child, end); more = child.NextVisible(false))
                EditorGUILayout.PropertyField(child);
            EditorGUILayout.PropertyField(_materialProperty);
            if (_serialized.ApplyModifiedProperties())
                Rebuild();
            EditorGUILayout.HelpBox($"{_boneCount} bones, {_mesh.vertexCount} vertices, {_mesh.GetIndexCount(0) / 3} triangles", MessageType.Info);
            Rect rect = GUILayoutUtility.GetRect(0f, MinPreviewHeight, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            Orbit(rect);
            if (Event.current.type == EventType.Repaint)
                DrawPreview(rect);
            if (GUILayout.Button("Create..."))
            {
                Create();
                GUIUtility.ExitGUI();
            }
        }

        [MenuItem("Tools/TARS/Limb Mesh Creator")]
        public static void Open()
        {
            GetWindow<LimbMeshCreator>("Limb Mesh Creator");
        }

        private static Material DefaultMaterial()
        {
            RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
            return pipeline != null ? pipeline.defaultMaterial : AssetDatabase.GetBuiltinExtraResource<Material>(BuiltinMaterial);
        }

        private void OnUndoRedo()
        {
            _serialized.Update();
            Rebuild();
            Repaint();
        }

        private void Rebuild()
        {
            if (_joints.Length != _boneCount)
            {
                _joints = new Vector3[_boneCount];
                _markers = new Vector3[_boneCount];
            }
            Span<Matrix4x4> bindposes = stackalloc Matrix4x4[_boneCount];
            float segment = _length / (_boneCount - 1);
            for (int i = 0; i < _boneCount; i++)
            {
                _joints[i] = Vector3.down * (segment * i);
                bindposes[i] = Matrix4x4.Translate(-_joints[i]);
            }
            LimbMeshBuilder.Build(_joints, bindposes, Matrix4x4.identity, _shape, _mesh);
        }

        private void Orbit(Rect rect)
        {
            Event current = Event.current;
            if (current.type != EventType.MouseDrag || !rect.Contains(current.mousePosition)) return;
            _orbit += current.delta * OrbitSpeed;
            _orbit.y = Mathf.Clamp(_orbit.y, -MaxPitch, MaxPitch);
            current.Use();
            Repaint();
        }

        private void DrawPreview(Rect rect)
        {
            Bounds bounds = _mesh.bounds;
            float radius = bounds.extents.magnitude;
            float distance = radius / Mathf.Sin(FieldOfView * 0.5f * Mathf.Deg2Rad);
            Quaternion rotation = Quaternion.Euler(_orbit.y, _orbit.x, 0f);
            Camera camera = _preview.camera;
            camera.transform.SetPositionAndRotation(bounds.center - rotation * Vector3.forward * distance, rotation);
            camera.nearClipPlane = distance - radius * ClipMargin;
            camera.farClipPlane = distance + radius * ClipMargin;
            _preview.BeginPreview(rect, GUIStyle.none);
            _preview.DrawMesh(_mesh, Matrix4x4.identity, LimbMaterial, 0);
            _preview.Render(true);
            for (int i = 0; i < _joints.Length; i++)
                _markers[i] = camera.WorldToViewportPoint(_joints[i]);
            GUI.DrawTexture(rect, _preview.EndPreview(), ScaleMode.StretchToFill, false);
            for (int i = 0; i < _markers.Length; i++)
                EditorGUI.DrawRect(new Rect(rect.x + _markers[i].x * rect.width - JointSize * 0.5f, rect.y + (1f - _markers[i].y) * rect.height - JointSize * 0.5f, JointSize, JointSize), JointColor);
        }

        private void Create()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create Limb", DefaultName, PrefabExtension, "Choose where to save the limb. Its mesh is saved next to it.");
            if (string.IsNullOrEmpty(path)) return;
            GameObject prefab = Save(path);
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
        }

        private GameObject Save(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            string meshPath = Path.ChangeExtension(path, null) + MeshSuffix + "." + MeshExtension;
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject root = new GameObject(name);
                SceneManager.MoveGameObjectToScene(root, scene);
                Transform[] bones = new Transform[_boneCount];
                for (int i = 0; i < _boneCount; i++)
                {
                    bones[i] = new GameObject($"{BoneName} {i + 1}").transform;
                    bones[i].SetParent(i > 0 ? bones[i - 1] : root.transform, false);
                    bones[i].localPosition = i > 0 ? _joints[i] - _joints[i - 1] : _joints[i];
                }
                SkinnedMeshRenderer renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMaterial = LimbMaterial;
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                bool exists = mesh != null;
                if (!exists)
                    mesh = new Mesh { name = name + MeshSuffix };
                LimbMeshBuilder.Skin(renderer, bones, _shape, mesh);
                if (exists)
                    EditorUtility.SetDirty(mesh);
                else
                    AssetDatabase.CreateAsset(mesh, meshPath);
                AssetDatabase.SaveAssets();
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
