using UnityEditor;
using UnityEngine;

namespace TARS.SoftBody
{
    [CustomEditor(typeof(SoftBodyShape))]
    public class SoftBodyShapeEditor : Editor
    {
        private SoftBodyShapeError _error;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            SoftBodyShape shape = (SoftBodyShape)target;
            if (GUILayout.Button("Generate"))
                Generate(shape);
            if (_error != SoftBodyShapeError.None)
                EditorGUILayout.HelpBox(Describe(_error), MessageType.Error);
            string summary = shape.Slots.Length > 0 ? $"{shape.Slots.Length} bodies, {shape.Links.Length} links, radius {shape.Radius:0.###}" : "Not generated";
            EditorGUILayout.HelpBox(summary, MessageType.Info);
        }

        private void Generate(SoftBodyShape shape)
        {
            Undo.RecordObject(shape, "Generate Soft Body Shape");
            _error = shape.Generate();
            if (_error == SoftBodyShapeError.None)
                EditorUtility.SetDirty(shape);
        }

        private static string Describe(SoftBodyShapeError error)
        {
            return error == SoftBodyShapeError.Disconnected
                ? "Some bodies are not linked to the rest. Increase the link range. The previous shape was kept."
                : "There are too few links to hold the shape. Increase the link range. The previous shape was kept.";
        }
    }
}
