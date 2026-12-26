using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

/// <summary>音频配置初始化：创建 AudioCatalog.asset 并在 Scene_Init 的 AudioManager 上接线。</summary>
public static class AudioCatalogSetup
{
    public const string CatalogPath = "Assets/Configs/Audio/AudioCatalog.asset";
    private const string InitScenePath = "Assets/Scenes/Scene_Init.unity";

    [MenuItem("Tools/Audio/初始化 AudioCatalog 并接线")]
    public static void Setup()
    {
        Directory.CreateDirectory("Assets/Configs/Audio");
        AudioCatalog catalog = AssetDatabase.LoadAssetAtPath<AudioCatalog>(CatalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<AudioCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[AudioCatalogSetup] 创建 {CatalogPath}");
        }

        Scene scene = EditorSceneManager.OpenScene(InitScenePath, OpenSceneMode.Single);
        AudioManager manager = Object.FindObjectOfType<AudioManager>();
        if (manager == null)
        {
            Debug.LogError("[AudioCatalogSetup] Scene_Init 中未找到 AudioManager");
            return;
        }

        SerializedObject so = new SerializedObject(manager);
        SerializedProperty prop = so.FindProperty("catalog");
        if (prop == null)
        {
            Debug.LogError("[AudioCatalogSetup] AudioManager 没有 catalog 字段");
            return;
        }
        prop.objectReferenceValue = catalog;

        SerializedProperty mixerProp = so.FindProperty("audioMixer");
        if (mixerProp != null)
        {
            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(AudioMixerSetup.MixerPath);
            if (mixer != null) mixerProp.objectReferenceValue = mixer;
        }

        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[AudioCatalogSetup] 已把 AudioCatalog / GameAudio Mixer 接到 Scene_Init 的 AudioManager");
    }
}
