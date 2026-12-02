using UnityEditor;
using UnityEngine;

namespace RebornFrame.Spell.Editor
{
    /// <summary>
    ///     选择输出目录和程序集名，再打包当前项目的自定义效果。
    /// </summary>
    public sealed class BuffEffectExportWindow : EditorWindow
    {
        const string NameKey = "Reborn.BuffEffect.AssemblyName";
        const string DirectoryKey = "Reborn.BuffEffect.OutputDirectory";

        string _assemblyName = BuffEffectDllBuilder.DefaultAssemblyName;
        string _directory = "";

        /// <summary>打开导出面板。</summary>
        [MenuItem("Reborn/导出项目效果 DLL")]
        public static void Open()
        {
            var window = GetWindow<BuffEffectExportWindow>(true, "导出项目效果", true);
            window.minSize = new Vector2(480, 160);
        }

        void OnEnable()
        {
            _assemblyName = EditorPrefs.GetString(NameKey, BuffEffectDllBuilder.DefaultAssemblyName);
            _directory = EditorPrefs.GetString(DirectoryKey, "");
        }

        void OnGUI()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("把当前项目的自定义 Buff 效果打成 DLL。", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space(8);
            _assemblyName = EditorGUILayout.TextField("程序集名", _assemblyName);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.TextField("输出目录", _directory);
            if (GUILayout.Button("选择", GUILayout.Width(64)))
            {
                var picked = EditorUtility.OpenFolderPanel("选择输出目录", _directory, "");
                if (!string.IsNullOrEmpty(picked))
                    _directory = picked;
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(12);
            if (GUILayout.Button("导出", GUILayout.Height(28)))
            {
                EditorPrefs.SetString(NameKey, _assemblyName ?? "");
                EditorPrefs.SetString(DirectoryKey, _directory ?? "");
                BuffEffectDllBuilder.ExportTo(_directory, (_assemblyName ?? "").Trim());
            }
        }
    }
}
