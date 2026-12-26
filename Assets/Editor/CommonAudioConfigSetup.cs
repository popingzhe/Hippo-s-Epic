using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>创建（或补建）通用操作音效配置资产：Assets/Configs/Audio/CommonAudioConfig.asset（默认全 0 = 未配置）。</summary>
public static class CommonAudioConfigSetup
{
    private const string AssetPath = "Assets/Configs/Audio/CommonAudioConfig.asset";

    [MenuItem("Tools/Audio/创建 CommonAudioConfig")]
    public static void Run()
    {
        CommonAudioConfig cfg = AssetDatabase.LoadAssetAtPath<CommonAudioConfig>(AssetPath);
        if (cfg != null)
        {
            Debug.Log("[CommonAudioConfigSetup] 已存在: " + AssetPath + " guid=" + AssetDatabase.AssetPathToGUID(AssetPath));
            return;
        }

        Directory.CreateDirectory("Assets/Configs/Audio");
        cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        AssetDatabase.CreateAsset(cfg, AssetPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[CommonAudioConfigSetup] 已创建: " + AssetPath + " guid=" + AssetDatabase.AssetPathToGUID(AssetPath));
    }
}
