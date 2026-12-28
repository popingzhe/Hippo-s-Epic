using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// P7 音量设置面板构建器：纯代码生成 AudioSettingsPanel.prefab（两条 Slider + 关闭按钮 + 组件引用），
/// 并在主菜单 MainMenuPanel 上加一个「设置」按钮（保存到 MainMenuPanel.prefab）。
/// 入口：Tools/UI/Build AudioSettingsPanel，或 batchmode -executeMethod AudioSettingsPanelBuilder.Build。
/// </summary>
public static class AudioSettingsPanelBuilder
{
    private const string PrefabPath = "Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab";
    private const string MainMenuPath = "Assets/Prefabs/UI/Global/MainMenuPanel.prefab";
    private const string FontPath = "Assets/Fonts/DreamHanSans-W24 SDF.asset";
    private const string UiSprite = "UI/Skin/UISprite.psd";

    [MenuItem("Tools/UI/Build AudioSettingsPanel")]
    public static void Build()
    {
        BuildPanelPrefab();
        AddMainMenuSettingsButton();
        AddressableAutoSetup.Setup();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[AudioSettingsPanelBuilder] 完成");
    }

    private static Sprite GetUISprite() => AssetDatabase.GetBuiltinExtraResource<Sprite>(UiSprite);
    private static TMP_FontAsset GetFont() => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);

    private static RectTransform CreateRect(string name, Transform parent,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
        return rt;
    }

    private static TextMeshProUGUI CreateText(string name, Transform parent, string content, int fontSize,
        TextAlignmentOptions align, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var rt = CreateRect(name, parent, anchorMin, anchorMax, offsetMin, offsetMax);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = GetFont();
        text.text = content;
        text.fontSize = fontSize;
        text.alignment = align;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static Button CreateButton(string name, Transform parent, string label, int fontSize,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var rt = CreateRect(name, parent, anchorMin, anchorMax, offsetMin, offsetMax);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = GetUISprite();
        img.type = Image.Type.Sliced;
        img.color = new Color(0.3f, 0.5f, 0.9f, 1f);
        var btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;

        CreateText("Text", rt, label, fontSize, TextAlignmentOptions.Center,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        return btn;
    }

    private static Slider CreateSlider(string name, Transform parent, Vector2 anchoredPosition, Vector2 size)
    {
        var root = new GameObject(name, typeof(RectTransform));
        var rt = root.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = anchoredPosition;
        rt.sizeDelta = size;

        var slider = root.AddComponent<Slider>();

        // Background
        var bg = CreateRect("Background", root.transform, new Vector2(0f, 0.25f), new Vector2(1f, 0.75f),
            Vector2.zero, Vector2.zero);
        var bgImg = bg.gameObject.AddComponent<Image>();
        bgImg.sprite = GetUISprite();
        bgImg.type = Image.Type.Sliced;
        bgImg.color = new Color(0.12f, 0.12f, 0.16f, 1f);

        // Fill Area + Fill
        var fillArea = CreateRect("Fill Area", root.transform, new Vector2(0f, 0.25f), new Vector2(1f, 0.75f),
            new Vector2(5f, 0f), new Vector2(-15f, 0f));
        var fill = CreateRect("Fill", fillArea, new Vector2(0f, 0f), new Vector2(0f, 1f),
            Vector2.zero, new Vector2(10f, 0f));
        var fillImg = fill.gameObject.AddComponent<Image>();
        fillImg.sprite = GetUISprite();
        fillImg.type = Image.Type.Sliced;
        fillImg.color = new Color(0.3f, 0.6f, 1f, 1f);

        // Handle Slide Area + Handle
        var handleArea = CreateRect("Handle Slide Area", root.transform, new Vector2(0f, 0f), new Vector2(1f, 1f),
            new Vector2(10f, 0f), new Vector2(-10f, 0f));
        var handle = CreateRect("Handle", handleArea, new Vector2(0f, 0f), new Vector2(0f, 1f),
            Vector2.zero, new Vector2(20f, 0f));
        var handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.sprite = GetUISprite();
        handleImg.type = Image.Type.Sliced;
        handleImg.color = Color.white;

        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImg;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.value = 1f;
        return slider;
    }

    private static void BuildPanelPrefab()
    {
        var root = new GameObject("AudioSettingsPanel", typeof(RectTransform));
        var rt = root.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        // 全屏半透明遮罩：挡住后面的面板点击
        var mask = root.AddComponent<Image>();
        mask.sprite = GetUISprite();
        mask.type = Image.Type.Sliced;
        mask.color = new Color(0f, 0f, 0f, 0.6f);

        var panel = root.AddComponent<AudioSettingsPanel>();

        // 中央面板
        var box = CreateRect("Box", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero);
        box.sizeDelta = new Vector2(620, 400);
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.sprite = GetUISprite();
        boxImg.type = Image.Type.Sliced;
        boxImg.color = new Color(0.16f, 0.16f, 0.20f, 1f);

        CreateText("Title", box, "音量设置", 32, TextAlignmentOptions.Center,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -70f), new Vector2(-20f, -16f));

        // 标签「音乐音量」24 号 4 个字约 96 宽（左起点 48 → 右边界 144）；
        // 滑条中心 x 从 0 改 40 → 左边界 160（与文字留 16 间距），否则「量」字会压进滑条范围。
        CreateText("BgmLabel", box, "音乐音量", 24, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(48f, 40f), new Vector2(248f, 84f));
        Slider bgmSlider = CreateSlider("BgmSlider", box, new Vector2(40f, 62f), new Vector2(380f, 28f));

        CreateText("SfxLabel", box, "音效音量", 24, TextAlignmentOptions.Left,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(48f, -84f), new Vector2(248f, -40f));
        Slider sfxSlider = CreateSlider("SfxSlider", box, new Vector2(40f, -62f), new Vector2(380f, 28f));

        Button closeBtn = CreateButton("CloseButton", box, "关 闭", 24,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-120f, 32f), new Vector2(120f, 92f));

        // 序列化引用
        var so = new SerializedObject(panel);
        so.FindProperty("bgmSlider").objectReferenceValue = bgmSlider;
        so.FindProperty("sfxSlider").objectReferenceValue = sfxSlider;
        so.FindProperty("closeButton").objectReferenceValue = closeBtn;
        so.ApplyModifiedPropertiesWithoutUndo();

        EnsureFolder("Assets/Prefabs/UI/Global");
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        if (prefab == null)
            throw new System.Exception("[AudioSettingsPanelBuilder] 保存 prefab 失败: " + PrefabPath);
        Debug.Log("[AudioSettingsPanelBuilder] prefab 已保存: " + PrefabPath);
    }

    private static void AddMainMenuSettingsButton()
    {
        var root = PrefabUtility.LoadPrefabContents(MainMenuPath);
        try
        {
            var panel = root.GetComponent<MainMenuPanel>();
            if (panel == null) throw new System.Exception("MainMenuPanel 组件缺失");
            if (root.GetComponent<PunchMenuController>() != null)
            {
                // 主菜单已换成 PSD 拳击菜单（MainMenuPsdBuilder 生成），「出生设置」模块就是设置入口
                Debug.Log("[AudioSettingsPanelBuilder] 主菜单为 PSD 拳击菜单，已自带设置模块，跳过");
                return;
            }

            Button quitBtn = null;
            foreach (var b in root.GetComponentsInChildren<Button>(true))
            {
                if (b.name == "Button (1)") { quitBtn = b; break; }
            }
            if (quitBtn == null) throw new System.Exception("MainMenuPanel 中找不到退出按钮 Button (1)");

            Transform parent = quitBtn.transform.parent;
            if (parent.Find("ButtonSettings") != null)
            {
                Debug.Log("[AudioSettingsPanelBuilder] 主菜单设置按钮已存在，跳过");
                return;
            }

            var clone = Object.Instantiate(quitBtn.gameObject, parent);
            clone.name = "ButtonSettings";
            var crt = clone.GetComponent<RectTransform>();
            var qrt = quitBtn.GetComponent<RectTransform>();

            // 放到「开始」和「退出」两按钮之间的空隙正中：两按钮中心距 252、高 117.37，
            // 中间正好能放下第三个等高按钮（与两侧各留 8.6 单位），不能再用固定偏移（+100 会重叠 17.37）。
            Button startBtn = null;
            foreach (var b in root.GetComponentsInChildren<Button>(true))
            {
                if (b.name == "Button") { startBtn = b; break; }
            }
            float y = startBtn != null
                ? (startBtn.GetComponent<RectTransform>().anchoredPosition.y + qrt.anchoredPosition.y) * 0.5f
                : qrt.anchoredPosition.y - (qrt.sizeDelta.y + 10f);
            crt.anchoredPosition = new Vector2(qrt.anchoredPosition.x, y);

            if (startBtn != null)
            {
                float h = qrt.sizeDelta.y;
                float startY = startBtn.GetComponent<RectTransform>().anchoredPosition.y;
                if (Mathf.Abs(y - startY) < h || Mathf.Abs(y - qrt.anchoredPosition.y) < h)
                    throw new System.Exception("设置按钮位置与其它按钮重叠: y=" + y);
            }

            var label = clone.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.text = "设 置";

            var btn = clone.GetComponent<Button>();
            for (int i = btn.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEventTools.RemovePersistentListener(btn.onClick, i);
            UnityEventTools.AddPersistentListener(btn.onClick, panel.OnClickSettings);

            PrefabUtility.SaveAsPrefabAsset(root, MainMenuPath);
            Debug.Log("[AudioSettingsPanelBuilder] 主菜单已加设置按钮");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void EnsureFolder(string path)
    {
        string current = "Assets";
        foreach (var seg in path.Substring("Assets/".Length).Split('/'))
        {
            current += "/" + seg;
            if (!AssetDatabase.IsValidFolder(current))
                AssetDatabase.CreateFolder(current.Substring(0, current.LastIndexOf('/')), seg);
        }
    }
}
