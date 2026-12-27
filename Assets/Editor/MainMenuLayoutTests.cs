using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>P7：主菜单面板按钮不得相互重叠（设置按钮是后加的，按退出按钮 +100 会压住 17.37 单位）。</summary>
public class MainMenuLayoutTests
{
    private const string PrefabPath = "Assets/Prefabs/UI/Global/MainMenuPanel.prefab";

    private static Rect RectOf(Button b)
    {
        var rt = (RectTransform)b.transform;
        Assert.AreEqual(rt.anchorMin, rt.anchorMax, b.name + " 需要点锚点才能用 anchoredPosition 当中心");
        Vector2 size = rt.rect.size;
        return new Rect(rt.anchoredPosition - size * 0.5f, size);
    }

    [Test]
    public void MainMenuButtons_DoNotOverlap()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        Assert.IsNotNull(prefab, "缺少 prefab: " + PrefabPath);

        var buttons = prefab.GetComponentsInChildren<Button>(true);
        Assert.GreaterOrEqual(buttons.Length, 3, "主菜单应有开始/退出/设置三个按钮");

        var sb = new StringBuilder("[MainMenuLayout] ");
        foreach (var b in buttons)
        {
            var r = RectOf(b);
            sb.Append(b.name).Append("=(").Append(r.center.x.ToString("0.0")).Append(",").Append(r.center.y.ToString("0.0"))
              .Append(" ").Append(r.width.ToString("0.0")).Append("x").Append(r.height.ToString("0.0")).Append(") ");
        }
        Debug.Log(sb.ToString());

        for (int i = 0; i < buttons.Length; i++)
        {
            for (int j = i + 1; j < buttons.Length; j++)
            {
                Rect a = RectOf(buttons[i]);
                Rect b = RectOf(buttons[j]);
                bool overlap = a.xMin < b.xMax && a.xMax > b.xMin && a.yMin < b.yMax && a.yMax > b.yMin;
                Assert.IsFalse(overlap,
                    $"按钮重叠: {buttons[i].name} 与 {buttons[j].name}（{sb}）");
            }
        }
    }
}
