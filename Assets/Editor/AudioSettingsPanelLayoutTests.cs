using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P7 音量设置面板的静态布局检查：
/// 「音乐音量 / 音效音量」标签是 24 号 4 个大字（约 96 宽，左起点 48 → 右边界 144），
/// 滑条左边界必须在其右侧留出间距（不能像旧版 x=0 时滑条左边界 120 —— 压住「量」字 22 单位）。
/// </summary>
public class AudioSettingsPanelLayoutTests
{
    private const string PrefabPath = "Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab";

    private static Rect RectInSpace(RectTransform rt, Transform space)
    {
        var c = new Vector3[4];
        rt.GetWorldCorners(c);
        Vector3 p0 = space.InverseTransformPoint(c[0]);
        Vector3 p2 = space.InverseTransformPoint(c[2]);
        return Rect.MinMaxRect(Mathf.Min(p0.x, p2.x), Mathf.Min(p0.y, p2.y),
            Mathf.Max(p0.x, p2.x), Mathf.Max(p0.y, p2.y));
    }

    [Test]
    public void VolumeLabels_DoNotOverlapSliders()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Assert.IsNotNull(prefab, "AudioSettingsPanel.prefab 缺失");
        Transform box = prefab.transform.Find("Box");
        Assert.IsNotNull(box, "Box 缺失");

        var pairs = new[] { ("BgmLabel", "BgmSlider"), ("SfxLabel", "SfxSlider") };
        foreach (var pair in pairs)
        {
            string labelName = pair.Item1, sliderName = pair.Item2;
            Transform label = box.Find(labelName);
            Transform slider = box.Find(sliderName);
            Assert.IsNotNull(label, labelName + " 缺失");
            Assert.IsNotNull(slider, sliderName + " 缺失");

            var tmp = label.GetComponent<TextMeshProUGUI>();
            Assert.IsNotNull(tmp, labelName + " 缺 TextMeshProUGUI");
            float textWidth = tmp.GetPreferredValues(tmp.text).x;
            Assert.Greater(textWidth, 0f, labelName + " 字宽算出来是 0（字体没绑？）");

            Rect lr = RectInSpace(label.GetComponent<RectTransform>(), box);
            Rect sr = RectInSpace(slider.GetComponent<RectTransform>(), box);

            // 左对齐文本：文字右边界 = 标签左边界 + 首选宽度
            float textRight = lr.xMin + textWidth;
            Assert.LessOrEqual(textRight + 8f, sr.xMin,
                labelName + " 文字右边界 " + textRight.ToString("0.0") + " 与 " + sliderName +
                " 左边界 " + sr.xMin.ToString("0.0") + " 间距不足 8（会压字）");
            Assert.LessOrEqual(sr.xMax, lr.xMin + 620f, sliderName + " 超出 Box 右边界");
        }
    }
}
