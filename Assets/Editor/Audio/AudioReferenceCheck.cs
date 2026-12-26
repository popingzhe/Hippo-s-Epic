using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;

/// <summary>
/// 改号 / 删除 / 改分类前扫描音频编号的业务引用：
/// 场景表 bgmId、场景与预制体里的 bgmOverrideId / bgmId、按钮 UIAudioButton.sfxOverrideId、
/// CommonAudioConfig 的各个通用事件字段。
/// </summary>
internal static class AudioReferenceCheck
{
    private const string SceneJson = "Assets/StreamingAssets/Gen/json/cfg_scene_tbscene.json";
    public const string CommonAudioConfigPath = "Assets/Configs/Audio/CommonAudioConfig.asset";

    public static List<string> FindReferences(int audioId)
    {
        var refs = new List<string>();
        if (audioId <= 0) return refs;

        // 1) 场景表（Luban 调试 json，与 scene.xlsx 同步）
        if (File.Exists(SceneJson))
        {
            string text = File.ReadAllText(SceneJson);
            foreach (Match block in Regex.Matches(text, @"\{[^{}]*\}"))
            {
                if (!Regex.IsMatch(block.Value, "\"bgmId\"\\s*:\\s*" + audioId + @"\b")) continue;
                Match nm = Regex.Match(block.Value, "\"name\"\\s*:\\s*\"([^\"]+)\"");
                refs.Add("scene.xlsx: " + (nm.Success ? nm.Groups[1].Value : "?") + " 的 bgmId");
            }
        }

        // 2) 场景 / 预制体 YAML 里的 bgmOverrideId / bgmId
        var seen = new HashSet<string>();
        foreach (string filter in new[] { "t:Scene", "t:Prefab" })
        {
            foreach (string guid in AssetDatabase.FindAssets(filter))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;

                string text;
                try { text = File.ReadAllText(path); }
                catch { continue; }

                if (Regex.IsMatch(text, @"\b(?:bgm(?:Id|OverrideId)|sfxOverrideId)\s*:\s*" + audioId + @"\b"))
                    refs.Add(path + " 的 bgm/bgmOverrideId/sfxOverrideId");

                // Prefab 实例覆盖写法：propertyPath: xxx.sfxOverrideId / bgmOverrideId / bgmId + 下一行 value: <编号>
                // （含嵌套数组路径，例如 entries.Array.data[0].sfxOverrideId）
                foreach (Match m in Regex.Matches(text,
                    @"propertyPath:[ \t]*([^\r\n]*)[\r\n]+[ \t]*value:[ \t]*" + audioId + @"[ \t]*(?:[\r\n]|$)"))
                {
                    string pp = m.Groups[1].Value.Trim();
                    if (pp.Contains("sfxOverrideId") || pp.Contains("bgmOverrideId") || pp.Contains("bgmId"))
                        refs.Add(path + " 的 prefab 覆盖 " + pp);
                }
            }
        }

        // 3) CommonAudioConfig 的各通用事件字段
        if (File.Exists(CommonAudioConfigPath))
        {
            string text = File.ReadAllText(CommonAudioConfigPath);
            foreach (Match line in Regex.Matches(text, @"^\s*(\w+)\s*:\s*" + audioId + @"\s*$", RegexOptions.Multiline))
                refs.Add("CommonAudioConfig." + line.Groups[1].Value + " 通用事件");
        }

        return refs;
    }
}
